using System.Buffers.Binary;
using UotanStudio.Compress.Processor.Lzms;
using UotanStudio.Hash.Digests;
using UotanStudio.WindowsImage.Wim;
using Xunit;

namespace UotanStudio.Tests.WindowsImage;

public sealed class EsdSolidTests
{
    private const int HeaderSize = 208;
    private const int EntrySize = 50;
    private const int ChunkSize = 64;
    private const int TableSize = 3 * EntrySize;
    private const int ResourceOffset = (HeaderSize + TableSize + 7) & ~7;
    private const uint WimVersion = 0x00010D00;
    private const uint LzmsHighFlag = 0x80000;
    private const uint CompressionFlag = 0x02;

    [Fact]
    public async Task OpenResource_SolidLzmsChunks_DecodesBothChunksAndVerifiesHash()
    {
        var plain = CreateSolidPayload(128);
        var image = BuildImage(plain, withIntegrity: false);

        using var source = new MemoryStream(image, writable: false);
        await using var container = WimContainer.Open(source, isEsd: true, leaveOpen: true);
        var blob = container.ReadResourceTable()[1];
        await using var resourceStream = container.OpenResource(blob, TestContext.Current.CancellationToken);

        Assert.Equal(plain, await ReadAllAsync(resourceStream));
    }

    [Fact]
    public async Task OpenResource_SolidWindowAtNonzeroOffset_DecodesFromStartAndReturnsWindow()
    {
        var plain = CreateSolidPayload(128);
        var image = BuildImage(plain, withIntegrity: false);

        using var source = new MemoryStream(image, writable: false);
        await using var container = WimContainer.Open(source, isEsd: true, leaveOpen: true);
        var blob = container.ReadResourceTable()[2];
        await using var resourceStream = container.OpenResource(blob, TestContext.Current.CancellationToken);

        Assert.Equal(plain.AsSpan(ChunkSize).ToArray(), await ReadAllAsync(resourceStream));
    }

    [Fact]
    public async Task VerifyIntegrity_ValidTable_ReturnsValid()
    {
        var plain = CreateSolidPayload(128);
        var image = BuildImage(plain, withIntegrity: true);

        using var source = new MemoryStream(image, writable: false);
        await using var container = WimContainer.Open(source, isEsd: true, leaveOpen: true);

        Assert.Equal(WimIntegrityStatus.Valid, container.VerifyIntegrity(TestContext.Current.CancellationToken));
    }

    [Fact]
    public async Task VerifyIntegrity_TamperedCoveredByte_ReturnsInvalid()
    {
        var plain = CreateSolidPayload(128);
        var image = BuildImage(plain, withIntegrity: true);
        image[HeaderSize + 7] ^= 0x01;

        using var source = new MemoryStream(image, writable: false);
        await using var container = WimContainer.Open(source, isEsd: true, leaveOpen: true);

        Assert.Equal(WimIntegrityStatus.Invalid, container.VerifyIntegrity(TestContext.Current.CancellationToken));
    }

    [Fact]
    public async Task VerifyIntegrity_AbsentTable_ReturnsNotPresent()
    {
        var plain = CreateSolidPayload(128);
        var image = BuildImage(plain, withIntegrity: false);

        using var source = new MemoryStream(image, writable: false);
        await using var container = WimContainer.Open(source, isEsd: true, leaveOpen: true);

        Assert.Equal(WimIntegrityStatus.NotPresent, container.VerifyIntegrity(TestContext.Current.CancellationToken));
    }

    [Fact]
    public async Task OpenResource_SolidChunkLengthAboveChunkSize_ThrowsInvalidDataException()
    {
        var plain = CreateSolidPayload(128);
        var image = BuildImage(plain, withIntegrity: false);
        BinaryPrimitives.WriteUInt32LittleEndian(image.AsSpan(ResourceOffset + 16), uint.MaxValue);

        using var source = new MemoryStream(image, writable: false);
        await using var container = WimContainer.Open(source, isEsd: true, leaveOpen: true);
        var blob = container.ReadResourceTable()[1];

        Assert.Throws<InvalidDataException>(() => container.OpenResource(blob, TestContext.Current.CancellationToken));
    }

    [Fact]
    public async Task OpenResource_SolidUnsupportedCompression_ThrowsNotSupportedException()
    {
        var plain = CreateSolidPayload(128);
        var image = BuildImage(plain, withIntegrity: false);
        BinaryPrimitives.WriteUInt32LittleEndian(image.AsSpan(ResourceOffset + 12), 0);

        using var source = new MemoryStream(image, writable: false);
        await using var container = WimContainer.Open(source, isEsd: true, leaveOpen: true);
        var blob = container.ReadResourceTable()[1];

        Assert.Throws<NotSupportedException>(() => container.OpenResource(blob, TestContext.Current.CancellationToken));
    }

    [Fact]
    public async Task OpenResource_SolidCanceledToken_ThrowsOperationCanceledException()
    {
        var plain = CreateSolidPayload(128);
        var image = BuildImage(plain, withIntegrity: false);
        using var cancellation = new CancellationTokenSource();
        cancellation.Cancel();

        using var source = new MemoryStream(image, writable: false);
        await using var container = WimContainer.Open(source, isEsd: true, leaveOpen: true);
        var blob = container.ReadResourceTable()[1];

        Assert.Throws<OperationCanceledException>(() => container.OpenResource(blob, cancellation.Token));
    }

    private static byte[] CreateSolidPayload(int length)
    {
        var data = new byte[length];
        for (var i = 0; i < data.Length; i++)
        {
            data[i] = (byte)((i * 7) + (i / ChunkSize * 11) + 3);
        }
        return data;
    }

    private static byte[] BuildImage(byte[] plain, bool withIntegrity)
    {
        var encoder = new LzmsEncoder();
        using var encoded = new MemoryStream();
        var tableLength = 4 * 2;
        encoded.Write(new byte[tableLength]);
        var lengths = new int[2];
        for (var i = 0; i < 2; i++)
        {
            var chunk = encoder.Compress(plain.AsSpan(i * ChunkSize, ChunkSize));
            lengths[i] = chunk.Length;
            encoded.Write(chunk);
        }
        for (var i = 0; i < 2; i++)
        {
            BinaryPrimitives.WriteUInt32LittleEndian(encoded.GetBuffer().AsSpan(i * 4), (uint)lengths[i]);
        }
        var solid = new byte[16 + tableLength + (int)encoded.Length - tableLength];
        BinaryPrimitives.WriteUInt64LittleEndian(solid, (ulong)plain.Length);
        BinaryPrimitives.WriteUInt32LittleEndian(solid.AsSpan(8), ChunkSize);
        BinaryPrimitives.WriteUInt32LittleEndian(solid.AsSpan(12), 3);
        encoded.ToArray().CopyTo(solid.AsSpan(16));

        var image = new byte[Math.Max(ResourceOffset + solid.Length, 512)];
        "MSWIM"u8.CopyTo(image);
        BinaryPrimitives.WriteUInt32LittleEndian(image.AsSpan(8), HeaderSize);
        BinaryPrimitives.WriteUInt32LittleEndian(image.AsSpan(12), WimVersion);
        BinaryPrimitives.WriteUInt32LittleEndian(image.AsSpan(16), LzmsHighFlag | CompressionFlag);
        BinaryPrimitives.WriteUInt32LittleEndian(image.AsSpan(20), ChunkSize);
        BinaryPrimitives.WriteUInt16LittleEndian(image.AsSpan(40), 1);
        BinaryPrimitives.WriteUInt16LittleEndian(image.AsSpan(42), 1);
        BinaryPrimitives.WriteUInt32LittleEndian(image.AsSpan(44), 1);
        WriteShortHeader(image.AsSpan(48, 24), HeaderSize, TableSize, 0x02);
        WriteShortHeader(image.AsSpan(72, 24), 0, 0, 0x02);
        WriteShortHeader(image.AsSpan(96, 24), 0, 0, 0x02);
        BinaryPrimitives.WriteUInt32LittleEndian(image.AsSpan(120), 1);
        WriteEntry(image.AsSpan(HeaderSize), 0x14, ResourceOffset, 0x1_0000_0000L, solid.Length, Sha1.ComputeHash(solid));
        WriteEntry(image.AsSpan(HeaderSize + EntrySize), 0x10, 0, plain.Length, plain.Length, Sha1.ComputeHash(plain));
        WriteEntry(image.AsSpan(HeaderSize + 2 * EntrySize), 0x10, ChunkSize, ChunkSize, ChunkSize, Sha1.ComputeHash(plain.AsSpan(ChunkSize)));
        solid.CopyTo(image.AsSpan(ResourceOffset));

        if (!withIntegrity)
        {
            return image;
        }

        var digest = Sha1.ComputeHash(image.AsSpan(HeaderSize, TableSize));
        var integrity = new byte[12 + Sha1.HashSizeInBytes];
        BinaryPrimitives.WriteUInt32LittleEndian(integrity, (uint)integrity.Length);
        BinaryPrimitives.WriteUInt32LittleEndian(integrity.AsSpan(4), 1);
        BinaryPrimitives.WriteUInt32LittleEndian(integrity.AsSpan(8), 4096);
        digest.CopyTo(integrity.AsSpan(12));
        var result = new byte[image.Length + integrity.Length];
        image.CopyTo(result, 0);
        integrity.CopyTo(result.AsSpan(image.Length));
        WriteShortHeader(result.AsSpan(124, 24), image.Length, integrity.Length, 0x02);
        return result;
    }

    private static void WriteShortHeader(Span<byte> destination, long offset, long size, byte flags)
    {
        BinaryPrimitives.WriteUInt64LittleEndian(destination, (ulong)size | ((ulong)flags << 56));
        BinaryPrimitives.WriteUInt64LittleEndian(destination[8..], (ulong)offset);
        BinaryPrimitives.WriteUInt64LittleEndian(destination[16..], (ulong)size);
    }

    private static void WriteEntry(Span<byte> entry, byte flags, long offset, long size, long storedSize, byte[] hash)
    {
        BinaryPrimitives.WriteUInt32LittleEndian(entry, (uint)storedSize);
        entry[7] = flags;
        BinaryPrimitives.WriteUInt64LittleEndian(entry[8..], (ulong)offset);
        BinaryPrimitives.WriteUInt64LittleEndian(entry[16..], (ulong)size);
        BinaryPrimitives.WriteUInt16LittleEndian(entry[24..], 1);
        BinaryPrimitives.WriteUInt32LittleEndian(entry[26..], 1);
        hash.CopyTo(entry[30..]);
    }

    private static async Task<byte[]> ReadAllAsync(Stream stream)
    {
        using var output = new MemoryStream();
        var buffer = new byte[64];
        int read;
        while ((read = await stream.ReadAsync(buffer, TestContext.Current.CancellationToken)) > 0)
        {
            output.Write(buffer.AsSpan(0, read));
        }
        return output.ToArray();
    }
}