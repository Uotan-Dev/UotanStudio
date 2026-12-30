using System.Buffers.Binary;
using System.Text;
using UotanStudio.Firmware.Formats.UpdateApp;
using UotanStudio.Hash.Crc16CcittReversed;
using UotanStudio.Tests.TestInfrastructure;
using Xunit;

namespace UotanStudio.Tests.Firmware;

[Collection("Workspace state")]
public class UpdateAppTests
{
    private const int CanonicalHeaderSize = 98;
    private const int NameOffset = 60;
    private const int HeaderCrcOffset = 92;
    private const int BlockSizeOffset = 94;
    private const int UnlockCodeOffset = 12;
    private const int UnlockCodeLength = 8;
    private const int UnlockWindowLength = 20;

    private static readonly byte[] Magic = [0x55, 0xAA, 0x5A, 0xA5];

    [Fact]
    public void Build_CanonicalEntryWith32ByteName_StoresFullNameAndRoundTrips()
    {
        using var temp = new TempDirectory();
        const string name = "abcdefghijklmnopqrstuvwxyz012345";
        byte[] payload = [1, 2, 3, 4, 5];
        var input = Path.Combine(temp.Path, "input");
        Directory.CreateDirectory(input);
        File.WriteAllBytes(Path.Combine(input, name + ".img"), payload);
        var output = Path.Combine(temp.Path, "update.app");

        var count = UpdateAppBuilder.Build(input, output, cancellationToken: TestContext.Current.CancellationToken);

        Assert.Equal(1, count);
        var entry = Assert.Single(UpdateAppProcessor.GetEntries(output));
        Assert.Equal(name, entry.Name);
        var header = File.ReadAllBytes(output)[..CanonicalHeaderSize];
        Assert.Equal(Encoding.ASCII.GetBytes(name), header[NameOffset..(NameOffset + 32)]);
        Assert.Equal(UpdateAppFlavor.HuaweiVerified, UpdateAppProcessor.DetectFlavor(output));
    }

    [Fact]
    public void Build_EntryNameLongerThan32Bytes_ThrowsInvalidDataException()
    {
        using var temp = new TempDirectory();
        var input = Path.Combine(temp.Path, "input");
        Directory.CreateDirectory(input);
        var name = new string('a', 33);
        File.WriteAllBytes(Path.Combine(input, name + ".img"), [1]);
        var output = Path.Combine(temp.Path, "update.app");

        var exception = Assert.Throws<InvalidDataException>(() =>
            UpdateAppBuilder.Build(input, output, cancellationToken: TestContext.Current.CancellationToken));

        Assert.Contains("32-byte", exception.Message, StringComparison.Ordinal);
        Assert.False(File.Exists(output));
    }

    [Fact]
    public void GetEntries_CanonicalHeaderWith32ByteName_ReturnsFullName()
    {
        using var temp = new TempDirectory();
        const string name = "abcdefghijklmnopqrstuvwxyz012345";
        byte[] payload = [1, 2, 3, 4];
        var header = BuildCanonicalHeader(name, payload);
        var container = AlignToFour([.. header, .. payload]);
        var path = temp.WriteBytes("update.app", container);

        var entry = Assert.Single(UpdateAppProcessor.GetEntries(path));

        Assert.Equal(name, entry.Name);
        Assert.Equal((uint)header.Length, entry.HeaderSize);
        Assert.Equal((uint)payload.Length, entry.FileSize);
        Assert.Equal((long)header.Length, entry.DataOffset);
        Assert.Equal((ushort)4096, entry.BlockSize);
        Assert.Equal(new ushort[] { Crc16CcittReversed.Compute(payload) }, entry.ChecksumTable);
        Assert.Equal(UpdateAppFlavor.HuaweiVerified, UpdateAppProcessor.DetectFlavor(path));
    }

    [Fact]
    public void GetEntries_CanonicalHeaderWithNulPaddedName_ReturnsTrimmedName()
    {
        using var temp = new TempDirectory();
        var header = BuildCanonicalHeader("system", []);
        var path = temp.WriteBytes("update.app", AlignToFour(header));

        var entry = Assert.Single(UpdateAppProcessor.GetEntries(path));

        Assert.Equal("system", entry.Name);
        Assert.Equal(UpdateAppFlavor.HuaweiVerified, UpdateAppProcessor.DetectFlavor(path));
    }

    [Fact]
    public void GetEntries_LegacyShortHeader_KeepsSixteenByteNameWindow()
    {
        using var temp = new TempDirectory();
        var header = BuildLegacyHeader("legacy_partition", 76);
        var path = temp.WriteBytes("update.app", AlignToFour(header));

        var entry = Assert.Single(UpdateAppProcessor.GetEntries(path));

        Assert.Equal("legacy_partition", entry.Name);
        Assert.Equal((uint)76, entry.HeaderSize);
        Assert.Equal((ushort)0, entry.BlockSize);
        Assert.Empty(entry.ChecksumTable);
        Assert.Equal(UpdateAppFlavor.UnisocLegacy, UpdateAppProcessor.DetectFlavor(path));
    }

    [Fact]
    public void GetEntries_LegacyHeaderWithBytesAfterName_IgnoresThoseBytes()
    {
        using var temp = new TempDirectory();
        var header = BuildLegacyHeader("legacy_partition", 90);
        "ZZZZZZZZZZZZZZ"u8.CopyTo(header.AsSpan(76));
        var path = temp.WriteBytes("update.app", AlignToFour(header));

        var entry = Assert.Single(UpdateAppProcessor.GetEntries(path));

        Assert.Equal("legacy_partition", entry.Name);
    }

    [Fact]
    public void DetectFlavor_MixedHeaderGenerations_ReturnsMixed()
    {
        using var temp = new TempDirectory();
        var canonical = AlignToFour(BuildCanonicalHeader("first", []));
        var legacy = AlignToFour(BuildLegacyHeader("second", 76));
        var path = temp.WriteBytes("update.app", [.. canonical, .. legacy]);

        var entries = UpdateAppProcessor.GetEntries(path).ToList();

        Assert.Equal(2, entries.Count);
        Assert.Equal(["first", "second"], entries.Select(entry => entry.Name).ToArray());
        Assert.Equal(UpdateAppFlavor.Mixed, UpdateAppProcessor.DetectFlavor(path));
    }

    [Fact]
    public void GetRawEntries_CanonicalHeaderWith32ByteName_PreservesHeaderBytes()
    {
        using var temp = new TempDirectory();
        const string name = "abcdefghijklmnopqrstuvwxyz012345";
        byte[] payload = [9, 8, 7];
        var header = BuildCanonicalHeader(name, payload);
        var path = temp.WriteBytes("update.app", AlignToFour([.. header, .. payload]));

        var raw = Assert.Single(UpdateAppProcessor.GetRawEntries(path));

        Assert.Equal(name, raw.Entry.Name);
        Assert.Equal(header, raw.HeaderBytes);
    }

    [Fact]
    public void Extract_CanonicalHeaderWith32ByteName_WritesNamedPayload()
    {
        using var temp = new TempDirectory();
        const string name = "abcdefghijklmnopqrstuvwxyz012345";
        byte[] payload = [9, 8, 7, 6, 5];
        var header = BuildCanonicalHeader(name, payload);
        var path = temp.WriteBytes("update.app", AlignToFour([.. header, .. payload]));
        var outputDirectory = Path.Combine(temp.Path, "out");
        Directory.CreateDirectory(outputDirectory);

        var count = UpdateAppProcessor.Extract(path, outputDirectory,
            cancellationToken: TestContext.Current.CancellationToken);

        Assert.Equal(1, count);
        Assert.Equal(payload, File.ReadAllBytes(Path.Combine(outputDirectory, name + ".img")));
    }

    [Fact]
    public void Find_StreamWithHuaweiMarker_ReturnsCodeAndOffset()
    {
        var data = new byte[7 + UnlockWindowLength];
        BuildUnlockCandidate("hw123456").CopyTo(data, 7);

        var result = UpdateAppUnlockCodeReader.Find(new MemoryStream(data), TestContext.Current.CancellationToken);

        Assert.NotNull(result);
        Assert.Equal(Encoding.ASCII.GetBytes("hw123456"), result.Code);
        Assert.Equal(7, result.HeaderOffset);
    }

    [Fact]
    public void Find_StreamWithMultipleCandidates_ReturnsFirstHuaweiMatch()
    {
        var data = Concat(
            BuildUnlockCandidate("xx123456"),
            BuildUnlockCandidate("h123456w"),
            BuildUnlockCandidate("abHwCd09"));

        var result = UpdateAppUnlockCodeReader.Find(new MemoryStream(data), TestContext.Current.CancellationToken);

        Assert.NotNull(result);
        Assert.Equal(Encoding.ASCII.GetBytes("abHwCd09"), result.Code);
        Assert.Equal(2 * UnlockWindowLength, result.HeaderOffset);
    }

    [Fact]
    public void Find_StreamWithOnlyNonMatchingCodes_ReturnsNull()
    {
        var data = Concat(
            BuildUnlockCandidate("xx123456"),
            BuildUnlockCandidate("h123456w"));

        Assert.Null(UpdateAppUnlockCodeReader.Find(new MemoryStream(data), TestContext.Current.CancellationToken));
    }

    [Fact]
    public void Find_MarkerMustStartAtOffsetTwelve()
    {
        var data = new byte[UnlockWindowLength];
        Magic.CopyTo(data, 0);
        "hw123456"u8.CopyTo(data.AsSpan(4));
        "12345678"u8.CopyTo(data.AsSpan(UnlockCodeOffset));

        Assert.Null(UpdateAppUnlockCodeReader.Find(new MemoryStream(data), TestContext.Current.CancellationToken));
    }

    [Fact]
    public void Find_MarkerMustStayInsideEightByteCodeField()
    {
        var data = new byte[UnlockWindowLength + 1];
        Magic.CopyTo(data, 0);
        "1234567h"u8.CopyTo(data.AsSpan(UnlockCodeOffset));
        data[UnlockWindowLength] = (byte)'w';

        Assert.Null(UpdateAppUnlockCodeReader.Find(new MemoryStream(data), TestContext.Current.CancellationToken));
    }

    [Fact]
    public void Find_TruncatedCandidate_ReturnsNull()
    {
        var complete = BuildUnlockCandidate("hw123456");
        foreach (var length in new[] { 4, 16, 19 })
        {
            var data = complete[..length];
            Assert.Null(UpdateAppUnlockCodeReader.Find(new MemoryStream(data), TestContext.Current.CancellationToken));
        }
    }

    [Fact]
    public void Find_CandidateSpanningChunkBoundary_ReturnsCodeAndOffset()
    {
        const int offset = 65530;
        var data = new byte[offset + UnlockWindowLength];
        BuildUnlockCandidate("hw000001").CopyTo(data, offset);

        var result = UpdateAppUnlockCodeReader.Find(new MemoryStream(data), TestContext.Current.CancellationToken);

        Assert.NotNull(result);
        Assert.Equal(Encoding.ASCII.GetBytes("hw000001"), result.Code);
        Assert.Equal(offset, result.HeaderOffset);
    }

    [Fact]
    public void Find_ForwardOnlyStreamWithPartialReads_ReturnsRelativeOffset()
    {
        var data = new byte[3 + UnlockWindowLength];
        BuildUnlockCandidate("hw000002").CopyTo(data, 3);
        using var stream = new ForwardOnlyStream(data);

        var result = UpdateAppUnlockCodeReader.Find(stream, TestContext.Current.CancellationToken);

        Assert.NotNull(result);
        Assert.Equal(Encoding.ASCII.GetBytes("hw000002"), result.Code);
        Assert.Equal(3, result.HeaderOffset);
    }

    [Fact]
    public void Find_SeekableStreamAtNonZeroPosition_ReportsAbsoluteOffset()
    {
        var data = new byte[10 + UnlockWindowLength];
        BuildUnlockCandidate("hw000003").CopyTo(data, 10);
        using var stream = new MemoryStream(data);
        stream.Position = 10;

        var result = UpdateAppUnlockCodeReader.Find(stream, TestContext.Current.CancellationToken);

        Assert.NotNull(result);
        Assert.Equal(Encoding.ASCII.GetBytes("hw000003"), result.Code);
        Assert.Equal(10, result.HeaderOffset);
    }

    [Fact]
    public void Find_CandidateBeyondMaximumScanBytes_ReturnsNullWithoutReadingFurther()
    {
        var data = new byte[4096];
        BuildUnlockCandidate("hw000004").CopyTo(data, 1024);
        using var bounded = new MemoryStream(data);

        Assert.Null(UpdateAppUnlockCodeReader.Find(bounded, 512, 64, TestContext.Current.CancellationToken));
        Assert.Equal(512, bounded.Position);

        bounded.Position = 0;
        var found = UpdateAppUnlockCodeReader.Find(bounded, 2048, 64, TestContext.Current.CancellationToken);
        Assert.NotNull(found);
        Assert.Equal(1024, found.HeaderOffset);
    }

    [Fact]
    public void Find_ExceedingMaximumCandidates_ReturnsNull()
    {
        var data = Concat(
            BuildUnlockCandidate("aa123456"),
            BuildUnlockCandidate("bb123456"),
            BuildUnlockCandidate("hw000005"));

        Assert.Null(UpdateAppUnlockCodeReader.Find(new MemoryStream(data), data.Length, 2,
            TestContext.Current.CancellationToken));
        var found = UpdateAppUnlockCodeReader.Find(new MemoryStream(data), data.Length, 3,
            TestContext.Current.CancellationToken);
        Assert.NotNull(found);
        Assert.Equal(2 * UnlockWindowLength, found.HeaderOffset);
    }

    [Fact]
    public void Find_PreCancelledToken_ThrowsOperationCanceledException()
    {
        var data = BuildUnlockCandidate("hw000006");
        using var cts = new CancellationTokenSource();
        cts.Cancel();

        Assert.Throws<OperationCanceledException>(() =>
            UpdateAppUnlockCodeReader.Find(new MemoryStream(data), cts.Token));
    }

    [Fact]
    public void Find_TokenCancelledDuringRead_ThrowsOperationCanceledException()
    {
        var data = BuildUnlockCandidate("hw000007");
        using var cts = new CancellationTokenSource();
        using var stream = new ForwardOnlyStream(data, cts.Cancel);

        Assert.Throws<OperationCanceledException>(() =>
            UpdateAppUnlockCodeReader.Find(stream, cts.Token));
    }

    [Fact]
    public void Find_FileWithHuaweiMarker_ReturnsCodeAndOffset()
    {
        using var temp = new TempDirectory();
        var data = new byte[5 + UnlockWindowLength];
        BuildUnlockCandidate("hw000008").CopyTo(data, 5);
        var path = temp.WriteBytes("update.app", data);

        var result = UpdateAppUnlockCodeReader.Find(path, TestContext.Current.CancellationToken);

        Assert.NotNull(result);
        Assert.Equal(Encoding.ASCII.GetBytes("hw000008"), result.Code);
        Assert.Equal(5, result.HeaderOffset);
    }

    [Fact]
    public void Find_MissingFile_ReturnsNull()
    {
        using var temp = new TempDirectory();

        Assert.Null(UpdateAppUnlockCodeReader.Find(Path.Combine(temp.Path, "missing.app"),
            TestContext.Current.CancellationToken));
    }

    [Fact]
    public void Find_ZeroBounds_DoNotReadAndReturnNull()
    {
        var data = BuildUnlockCandidate("hw000009");
        using var stream = new MemoryStream(data);

        Assert.Null(UpdateAppUnlockCodeReader.Find(stream, 0, 10, TestContext.Current.CancellationToken));
        Assert.Equal(0, stream.Position);
        Assert.Null(UpdateAppUnlockCodeReader.Find(stream, data.Length, 0, TestContext.Current.CancellationToken));
        Assert.Equal(0, stream.Position);
    }

    [Fact]
    public void Normalize_LongHeader_ZeroesHeaderCrcAndAppendsZero()
    {
        var header = new byte[100];
        for (var index = 0; index < header.Length; index++)
            header[index] = (byte)(index + 1);
        header[HeaderCrcOffset] = 0xAA;
        header[HeaderCrcOffset + 1] = 0xBB;
        header[^1] = 0xCC;
        var original = (byte[])header.Clone();

        var result = UpdateAppUsbHeader.Normalize(header);

        Assert.Equal(header.Length + 1, result.Length);
        Assert.Equal(original.AsSpan(0, HeaderCrcOffset).ToArray(), result.AsSpan(0, HeaderCrcOffset).ToArray());
        Assert.Equal(0, result[HeaderCrcOffset]);
        Assert.Equal(0, result[HeaderCrcOffset + 1]);
        Assert.Equal(original[HeaderCrcOffset + 2], result[HeaderCrcOffset + 2]);
        Assert.Equal(original[^1], result[^2]);
        Assert.Equal(0, result[^1]);
        Assert.Equal(original, header);
    }

    [Fact]
    public void Normalize_HeaderOf94Bytes_ZeroesHeaderCrc()
    {
        var header = new byte[94];
        Array.Fill(header, (byte)0x11);
        header[HeaderCrcOffset] = 0xAA;
        header[HeaderCrcOffset + 1] = 0xBB;

        var result = UpdateAppUsbHeader.Normalize(header);

        Assert.Equal(95, result.Length);
        Assert.Equal(0, result[HeaderCrcOffset]);
        Assert.Equal(0, result[HeaderCrcOffset + 1]);
        Assert.Equal(0, result[^1]);
    }

    [Fact]
    public void Normalize_HeaderOf93Bytes_KeepsOffset92AndAppendsZero()
    {
        var header = new byte[93];
        Array.Fill(header, (byte)0x22);
        header[^1] = 0xAA;

        var result = UpdateAppUsbHeader.Normalize(header);

        Assert.Equal(94, result.Length);
        Assert.Equal(0xAA, result[92]);
        Assert.Equal(0, result[93]);
        Assert.Equal(0xAA, header[92]);
    }

    [Fact]
    public void Normalize_RawEntry_UsesCapturedHeaderBytes()
    {
        var header = new byte[100];
        Array.Fill(header, (byte)0x33);
        header[HeaderCrcOffset] = 0xAA;
        var entry = new UpdateAppRawEntry
        {
            Entry = new UpdateAppEntry(),
            HeaderBytes = header
        };

        var result = UpdateAppUsbHeader.Normalize(entry);

        Assert.Equal(UpdateAppUsbHeader.Normalize(header.AsSpan()), result);
        Assert.Equal(0, result[HeaderCrcOffset]);
        Assert.Equal(0, result[HeaderCrcOffset + 1]);
        Assert.Equal(0, result[^1]);
    }

    [Fact]
    public void Normalize_EmptyHeader_ThrowsArgumentException()
    {
        Assert.Throws<ArgumentException>(() => UpdateAppUsbHeader.Normalize(ReadOnlySpan<byte>.Empty));
    }

    private static byte[] BuildCanonicalHeader(string name, byte[] payload)
    {
        const ushort blockSize = 4096;
        var blockCount = payload.Length == 0 ? 0 : (payload.Length + blockSize - 1) / blockSize;
        var header = new byte[CanonicalHeaderSize + blockCount * 2];
        Magic.CopyTo(header, 0);
        BinaryPrimitives.WriteUInt32LittleEndian(header.AsSpan(4), (uint)header.Length);
        BinaryPrimitives.WriteUInt32LittleEndian(header.AsSpan(24), (uint)payload.Length);
        Encoding.ASCII.GetBytes(name).CopyTo(header.AsSpan(NameOffset));
        BinaryPrimitives.WriteUInt16LittleEndian(header.AsSpan(BlockSizeOffset), blockSize);
        var computed = new ushort[blockCount];
        for (var block = 0; block < blockCount; block++)
        {
            var start = block * blockSize;
            var count = Math.Min(blockSize, payload.Length - start);
            computed[block] = Crc16CcittReversed.Compute(payload.AsSpan(start, count));
            BinaryPrimitives.WriteUInt16LittleEndian(header.AsSpan(CanonicalHeaderSize + block * 2), computed[block]);
        }

        BinaryPrimitives.WriteUInt16LittleEndian(header.AsSpan(HeaderCrcOffset), 0);
        BinaryPrimitives.WriteUInt16LittleEndian(header.AsSpan(HeaderCrcOffset),
            Crc16CcittReversed.Compute(header.AsSpan(0, CanonicalHeaderSize)));
        return header;
    }

    private static byte[] BuildLegacyHeader(string name, int headerLength)
    {
        var header = new byte[headerLength];
        Magic.CopyTo(header, 0);
        BinaryPrimitives.WriteUInt32LittleEndian(header.AsSpan(4), (uint)headerLength);
        BinaryPrimitives.WriteUInt32LittleEndian(header.AsSpan(24), 0);
        Encoding.ASCII.GetBytes(name).CopyTo(header.AsSpan(NameOffset));
        return header;
    }

    private static byte[] BuildUnlockCandidate(string code)
    {
        if (code.Length != UnlockCodeLength)
            throw new ArgumentException("A candidate code must be eight ASCII characters.", nameof(code));
        var candidate = new byte[UnlockWindowLength];
        Magic.CopyTo(candidate, 0);
        Encoding.ASCII.GetBytes(code).CopyTo(candidate, UnlockCodeOffset);
        return candidate;
    }

    private static byte[] AlignToFour(byte[] bytes)
    {
        var remainder = bytes.Length % 4;
        return remainder == 0 ? bytes : [.. bytes, .. new byte[4 - remainder]];
    }

    private static byte[] Concat(params byte[][] parts)
    {
        var result = new byte[parts.Sum(part => part.Length)];
        var offset = 0;
        foreach (var part in parts)
        {
            part.CopyTo(result, offset);
            offset += part.Length;
        }

        return result;
    }

    private sealed class ForwardOnlyStream : Stream
    {
        private readonly byte[] _data;
        private readonly Action? _onRead;
        private int _position;

        public ForwardOnlyStream(byte[] data, Action? onRead = null)
        {
            _data = data;
            _onRead = onRead;
        }

        public override bool CanRead => true;
        public override bool CanSeek => false;
        public override bool CanWrite => false;
        public override long Length => throw new NotSupportedException();
        public override long Position { get => _position; set => throw new NotSupportedException(); }

        public override void Flush()
        {
        }

        public override int Read(byte[] buffer, int offset, int count)
        {
            var remaining = _data.Length - _position;
            if (remaining <= 0)
                return 0;
            var take = Math.Min(Math.Min(count, 7), remaining);
            Buffer.BlockCopy(_data, _position, buffer, offset, take);
            _position += take;
            _onRead?.Invoke();
            return take;
        }

        public override long Seek(long offset, SeekOrigin origin) => throw new NotSupportedException();
        public override void SetLength(long value) => throw new NotSupportedException();
        public override void Write(byte[] buffer, int offset, int count) => throw new NotSupportedException();
    }
}