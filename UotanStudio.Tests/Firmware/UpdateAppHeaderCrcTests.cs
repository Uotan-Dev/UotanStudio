using System.Buffers.Binary;
using System.Text;
using UotanStudio.Firmware.Formats.UpdateApp;
using UotanStudio.Hash.Crc16CcittReversed;
using Xunit;

namespace UotanStudio.Tests.Firmware;

public sealed class UpdateAppHeaderCrcTests : IDisposable
{
    private readonly string _root = Path.Combine(Path.GetTempPath(), "uotan-updateapp-crc-" + Guid.NewGuid().ToString("N"));

    public UpdateAppHeaderCrcTests() => Directory.CreateDirectory(_root);

    public void Dispose()
    {
        try { Directory.Delete(_root, recursive: true); } catch (IOException) { }
    }

    [Fact]
    public void GetEntries_HeaderCrcOverCanonicalHeader_AcceptsEntry()
    {
        var path = Write("huawei-standard.app", BuildEntry("boot", CrcCoverage.Canonical98));

        var entries = UpdateAppProcessor.GetEntries(path).ToList();

        var entry = Assert.Single(entries);
        Assert.Equal("boot", entry.Name);
        Assert.Equal(256u, entry.FileSize);
    }

    [Fact]
    public void GetEntries_HeaderCrcOverWholeHeader_AcceptsLegacyEntry()
    {
        var path = Write("uotan-legacy.app", BuildEntry("boot", CrcCoverage.WholeHeader));

        var entries = UpdateAppProcessor.GetEntries(path).ToList();

        Assert.Single(entries);
    }

    [Fact]
    public void GetEntries_CorruptedHeaderCrc_RejectsEntry()
    {
        var bytes = BuildEntry("boot", CrcCoverage.Canonical98);
        var stored = BinaryPrimitives.ReadUInt16LittleEndian(bytes.AsSpan(92));
        BinaryPrimitives.WriteUInt16LittleEndian(bytes.AsSpan(92), (ushort)(stored ^ 0x5A5A));
        var path = Write("corrupt.app", bytes);

        Assert.Throws<InvalidDataException>(() => UpdateAppProcessor.GetEntries(path).ToList());
    }

    private enum CrcCoverage
    {
        Canonical98,
        WholeHeader,
    }

    private static byte[] BuildEntry(string name, CrcCoverage coverage)
    {
        const int headerSize = 100;
        var payload = new byte[256];
        for (var index = 0; index < payload.Length; index++)
        {
            payload[index] = (byte)(index * 7 + 3);
        }

        var header = new byte[headerSize];
        UpdateAppProcessor.Magic.CopyTo(header, 0);
        BinaryPrimitives.WriteUInt32LittleEndian(header.AsSpan(4), headerSize);
        BinaryPrimitives.WriteUInt32LittleEndian(header.AsSpan(24), (uint)payload.Length);
        BinaryPrimitives.WriteUInt16LittleEndian(header.AsSpan(94), 4096);
        Encoding.ASCII.GetBytes(name).CopyTo(header, 60);
        BinaryPrimitives.WriteUInt16LittleEndian(header.AsSpan(98), Crc16CcittReversed.Compute(payload));
        BinaryPrimitives.WriteUInt16LittleEndian(header.AsSpan(92), 0);
        var coverageLength = coverage == CrcCoverage.Canonical98 ? 98 : headerSize;
        BinaryPrimitives.WriteUInt16LittleEndian(header.AsSpan(92),
            Crc16CcittReversed.Compute(header.AsSpan(0, coverageLength)));

        var bytes = new byte[headerSize + payload.Length];
        header.CopyTo(bytes, 0);
        payload.CopyTo(bytes, headerSize);
        return bytes;
    }

    private string Write(string name, byte[] bytes)
    {
        var path = Path.Combine(_root, name);
        File.WriteAllBytes(path, bytes);
        return path;
    }
}