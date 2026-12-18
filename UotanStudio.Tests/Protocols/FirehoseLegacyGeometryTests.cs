using System.Text;
using System.Text.RegularExpressions;
using UotanStudio.Comm.Protocols.Edl;
using UotanStudio.Comm.Transports.Abstractions;
using UotanStudio.Tests.Firmware;
using Xunit;

namespace UotanStudio.Tests.Protocols;

public sealed class FirehoseLegacyGeometryTests
{
    private const int SectorSize = 4096;

    [Fact]
    public async Task ReadGptAsync_LegacyGetStorageInfoWithoutJson_DerivesGeometryFromGpt()
    {
        var disk = GptReaderTests.CreateDisk(SectorSize);
        var transport = new LegacyFirehoseTransport(disk, SectorSize);
        using var firehose = new FirehoseProtocol(transport);
        firehose.Configuration.SectorSize = SectorSize;

        var snapshot = await firehose.ReadGptAsync(0, TestContext.Current.CancellationToken);

        Assert.Equal(SectorSize, snapshot.Geometry.SectorSize);
        Assert.Equal(128, snapshot.Geometry.SectorCount);
        Assert.Equal("boot", Assert.Single(snapshot.Table.Partitions).Name);
        Assert.True(transport.GetStorageInfoCommands > 0);
        Assert.True(transport.ReadCommands > 0);
    }

    [Fact]
    public async Task GetStorageGeometryAsync_LegacyGetStorageInfoWithoutJson_UsesDerivedGeometry()
    {
        var disk = GptReaderTests.CreateDisk(SectorSize);
        var transport = new LegacyFirehoseTransport(disk, SectorSize);
        using var firehose = new FirehoseProtocol(transport);
        firehose.Configuration.SectorSize = SectorSize;

        var geometry = await firehose.GetStorageGeometryAsync(0, TestContext.Current.CancellationToken);

        Assert.Equal(SectorSize, geometry.SectorSize);
        Assert.Equal(128, geometry.SectorCount);
    }

    [Fact]
    public async Task GetStorageGeometryAsync_MalformedStorageInfoJson_UsesValidatedGptGeometry()
    {
        var disk = GptReaderTests.CreateDisk(SectorSize);
        var transport = new LegacyFirehoseTransport(disk, SectorSize) { MalformedStorageInfoJson = true };
        using var firehose = new FirehoseProtocol(transport);
        firehose.Configuration.SectorSize = SectorSize;

        var geometry = await firehose.GetStorageGeometryAsync(0, TestContext.Current.CancellationToken);

        Assert.Equal(SectorSize, geometry.SectorSize);
        Assert.Equal(128, geometry.SectorCount);
    }

    [Fact]
    public async Task GetStorageGeometryAsync_ActualLegacyUfsLogs_IssuesReadAndLogsDerivedGeometry()
    {
        var disk = GptReaderTests.CreateDisk(SectorSize);
        var transport = new LegacyFirehoseTransport(disk, SectorSize) { LegacyUfsLogs = true };
        using var firehose = new FirehoseProtocol(transport);
        firehose.Configuration.SectorSize = SectorSize;
        var logs = new List<string>();
        firehose.LogMessage += (_, message) => logs.Add(message);

        var geometry = await firehose.GetStorageGeometryAsync(0, TestContext.Current.CancellationToken);

        Assert.Equal(SectorSize, geometry.SectorSize);
        Assert.Equal(128, geometry.SectorCount);
        Assert.NotEmpty(transport.ReadCommandXmls);
        Assert.Contains("SECTOR_SIZE_IN_BYTES=\"4096\"", transport.ReadCommandXmls[0], StringComparison.Ordinal);
        Assert.Contains("physical_partition_number=\"0\"", transport.ReadCommandXmls[0], StringComparison.Ordinal);
        Assert.Contains("start_sector=\"1\"", transport.ReadCommandXmls[0], StringComparison.Ordinal);
        Assert.Contains(logs, entry => entry.Contains("no storage_info JSON", StringComparison.Ordinal));
    }

    [Fact]
    public async Task GetStorageGeometryAsync_LegacyTargetWithoutGpt_StillFailsWithoutFaulting()
    {
        var transport = new LegacyFirehoseTransport(new byte[SectorSize * 128], SectorSize);
        using var firehose = new FirehoseProtocol(transport);
        firehose.Configuration.SectorSize = SectorSize;

        await Assert.ThrowsAnyAsync<EdlException>(() =>
            firehose.GetStorageGeometryAsync(0, TestContext.Current.CancellationToken));

        Assert.False(firehose.RequiresReconnect);
    }

    [Fact]
    public async Task ReadGptAsync_NakOnEmptyLun_LeavesSessionReusableForNextLun()
    {
        var disk = GptReaderTests.CreateDisk(SectorSize);
        var transport = new LegacyFirehoseTransport(disk, SectorSize);
        transport.NakReadLuns.Add(1);
        using var firehose = new FirehoseProtocol(transport);
        firehose.Configuration.SectorSize = SectorSize;

        await Assert.ThrowsAnyAsync<EdlException>(() =>
            firehose.ReadGptAsync(1, TestContext.Current.CancellationToken));

        Assert.False(firehose.RequiresReconnect);
        var snapshot = await firehose.ReadGptAsync(0, TestContext.Current.CancellationToken);
        Assert.Equal(128, snapshot.Geometry.SectorCount);
    }

    private sealed class LegacyFirehoseTransport(byte[] disk, int sectorSize) : ICommTransport
    {
        private readonly Queue<byte[]> _responses = new();
        private byte[] _payload = [];
        private int _payloadOffset;
        private bool _completionPending;

        internal HashSet<int> NakReadLuns { get; } = [];

        internal bool MalformedStorageInfoJson { get; init; }

        internal bool LegacyUfsLogs { get; init; }

        internal List<string> ReadCommandXmls { get; } = [];

        internal int ReadCommands { get; private set; }

        internal int GetStorageInfoCommands { get; private set; }

        public bool IsConnected => true;

        public void Connect()
        {
        }

        public void Disconnect()
        {
        }

        public void Reset()
        {
        }

        public int Read(byte[] buffer, int offset, int length, int timeoutMs) => throw new NotSupportedException();

        public Task<int> ReadAsync(byte[] buffer, int offset, int length, int timeoutMs,
            CancellationToken cancellationToken = default)
        {
            cancellationToken.ThrowIfCancellationRequested();
            if (_responses.Count > 0)
            {
                var response = _responses.Dequeue();
                Buffer.BlockCopy(response, 0, buffer, offset, response.Length);
                return Task.FromResult(response.Length);
            }

            if (_payloadOffset < _payload.Length)
            {
                var count = Math.Min(length, _payload.Length - _payloadOffset);
                Buffer.BlockCopy(_payload, _payloadOffset, buffer, offset, count);
                _payloadOffset += count;
                if (_payloadOffset >= _payload.Length)
                {
                    _completionPending = true;
                }

                return Task.FromResult(count);
            }

            if (_completionPending)
            {
                _completionPending = false;
                var completion = Xml("<response value=\"ACK\" rawmode=\"false\" />");
                Buffer.BlockCopy(completion, 0, buffer, offset, completion.Length);
                return Task.FromResult(completion.Length);
            }

            throw new TimeoutException();
        }

        public long Write(byte[] data, int offset, int length, int timeoutMs) => throw new NotSupportedException();

        public Task<long> WriteAsync(byte[] data, int offset, int length, int timeoutMs,
            CancellationToken cancellationToken = default)
        {
            var xml = Encoding.UTF8.GetString(data, offset, length);
            if (xml.Contains("<getstorageinfo", StringComparison.Ordinal))
            {
                GetStorageInfoCommands++;
                if (LegacyUfsLogs)
                {
                    _responses.Enqueue(Encoding.UTF8.GetBytes(
                        "<?xml version=\"1.0\" encoding=\"UTF-8\" ?>"
                        + "<data><log value=\"UFS fInitialized: 0x1\" /></data>"
                        + "<data><log value=\"UFS Current LUN Number: = 0xd0\" /></data>"
                        + "<data><log value=\"UFS Total Active LU: 0x6\" /></data>"
                        + "<data><log value=\"UFS Raw Device Capacity: = 0x7734000\" /></data>"
                        + "<data><log value=\"UFS Logical Block Size: 0x0\" /></data>"
                        + "<data><log value=\"UFS LU Total Blocks: 0x0\" /></data>"
                        + "<data><log value=\"UFS Inquiry Command Output: SAMSUNG KLUCG2K1EA-B0C1 0100 \" /></data>"
                        + "<data><response value=\"ACK\" rawmode=\"false\" /></data>"));
                    return Task.FromResult((long)length);
                }

                var log = MalformedStorageInfoJson
                    ? "{&quot;storage_info&quot;: {&quot;total_blocks&quot;: 999, &quot;block_size&quot;: 4096, &quot;spec_version&quot;:ae80}}"
                    : "UFS Logical Block Size: 0x0";
                _responses.Enqueue(Encoding.UTF8.GetBytes(
                    "<?xml version=\"1.0\" encoding=\"UTF-8\" ?><data><log value=\"" + log + "\" /></data><data><response value=\"ACK\" rawmode=\"false\" /></data>"));
            }
            else if (xml.Contains("<read ", StringComparison.Ordinal))
            {
                ReadCommands++;
                ReadCommandXmls.Add(xml);
                var lun = int.Parse(Regex.Match(xml, "physical_partition_number=\"(\\d+)\"").Groups[1].Value,
                    System.Globalization.CultureInfo.InvariantCulture);
                if (NakReadLuns.Contains(lun))
                {
                    _responses.Enqueue(Xml("<response value=\"NAK\" rawmode=\"false\" />"));
                    return Task.FromResult((long)length);
                }

                var start = long.Parse(Regex.Match(xml, "start_sector=\"(\\d+)\"").Groups[1].Value,
                    System.Globalization.CultureInfo.InvariantCulture);
                var count = long.Parse(Regex.Match(xml, "num_partition_sectors=\"(\\d+)\"").Groups[1].Value,
                    System.Globalization.CultureInfo.InvariantCulture);
                _payload = disk.AsSpan(checked((int)(start * sectorSize)), checked((int)(count * sectorSize)))
                    .ToArray();
                _payloadOffset = 0;
                _responses.Enqueue(Xml("<response value=\"ACK\" rawmode=\"true\" />"));
            }
            else
            {
                _responses.Enqueue(Xml("<response value=\"ACK\" rawmode=\"false\" />"));
            }

            return Task.FromResult((long)length);
        }

        public Stream GetStream() => throw new NotSupportedException();

        public void Dispose()
        {
        }

        private static byte[] Xml(string response) => Encoding.UTF8.GetBytes(
            "<?xml version=\"1.0\" encoding=\"UTF-8\" ?><data>" + response + "</data>");
    }
}