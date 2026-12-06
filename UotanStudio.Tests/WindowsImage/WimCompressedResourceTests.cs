using System.Buffers.Binary;
using UotanStudio.Hash.Digests;
using UotanStudio.WindowsImage.Iso;
using UotanStudio.WindowsImage.Wim;
using Xunit;

namespace UotanStudio.Tests.WindowsImage;

public sealed class WimCompressedResourceTests
{
    private const int ChunkSize = 64;
    private const int HeaderSize = 208;
    private const int ResourceEntrySize = 50;
    private const int ResourceOffset = HeaderSize + ResourceEntrySize;

    [Fact]
    public async Task OpenResource_MixedXpressAndStoredChunks_DecompressesBothAndVerifiesHash()
    {
        var plain = new byte[ChunkSize];
        for (var i = 0; i < plain.Length; i++) { plain[i] = (byte)(i * 7 + 3); }
        var compressed = XpressCompressLiteralRun(plain);
        var decompressed = plain.AsSpan(0, 32).ToArray().Concat(plain.AsSpan(0, 32).ToArray()).ToArray();
        var stored = new byte[ChunkSize];
        for (var i = 0; i < stored.Length; i++) { stored[i] = (byte)(0x80 + i); }
        var expected = decompressed.Concat(stored).ToArray();
        var image = BuildImage(
            1,
            new ChunkSpec(compressed, decompressed, false),
            new ChunkSpec(stored, stored, true));

        using var source = new MemoryStream(image, writable: false);
        await using var container = WimContainer.Open(source, isEsd: false, leaveOpen: true);
        var resource = Assert.Single(container.ReadResourceTable());
        await using var resourceStream = container.OpenResource(resource, TestContext.Current.CancellationToken);

        Assert.Equal(expected, ReadAll(resourceStream));
    }

    [Fact]
    public async Task OpenResource_TamperedHash_ThrowsInvalidDataException()
    {
        var plain = new byte[ChunkSize];
        Array.Fill(plain, (byte)0x5A);
        var image = BuildImage(1, new ChunkSpec(plain, plain, true));
        var wrongHash = Sha1.ComputeHash("wrong"u8);
        wrongHash.AsSpan().CopyTo(image.AsSpan(ResourceOffset + 30, Sha1.HashSizeInBytes));

        using var source = new MemoryStream(image, writable: false);
        await using var container = WimContainer.Open(source, isEsd: false, leaveOpen: true);
        var resource = Assert.Single(container.ReadResourceTable());
        await using var resourceStream = container.OpenResource(resource, TestContext.Current.CancellationToken);

        var exception = await Assert.ThrowsAsync<InvalidDataException>(async () => await ReadAllAsync(resourceStream));
        Assert.Contains("hash", exception.Message);
    }

    [Fact]
    public async Task OpenResource_ChunkLengthLargerThanChunkSize_ThrowsInvalidDataException()
    {
        var image = BuildImage(1, new ChunkSpec(new byte[ChunkSize], new byte[ChunkSize], true));
        var truncatedEntry = image.AsSpan(ResourceOffset, ResourceEntrySize);
        BinaryPrimitives.WriteUInt32LittleEndian(truncatedEntry, (uint)(ChunkSize + 1));
        truncatedEntry[7] = 0x04;

        using var source = new MemoryStream(image, writable: false);
        await using var container = WimContainer.Open(source, isEsd: false, leaveOpen: true);
        var resource = Assert.Single(container.ReadResourceTable());
        await using var resourceStream = container.OpenResource(resource, TestContext.Current.CancellationToken);

        await Assert.ThrowsAsync<InvalidDataException>(async () => await ReadAllAsync(resourceStream));
    }

    [Fact]
    public async Task OpenResource_TruncatedChunkPayload_ThrowsInvalidDataException()
    {
        var first = new byte[ChunkSize];
        Array.Fill(first, (byte)0x66);
        var second = new byte[ChunkSize];
        Array.Fill(second, (byte)0x77);
        var image = BuildImage(
            1,
            new ChunkSpec(first, first, true),
            new ChunkSpec(second, second, true));
        BinaryPrimitives.WriteUInt32LittleEndian(image.AsSpan(ResourceOffset), (uint)(image.Length * 2));

        using var source = new MemoryStream(image, writable: false);
        await using var container = WimContainer.Open(source, isEsd: false, leaveOpen: true);
        var resource = Assert.Single(container.ReadResourceTable());

        Assert.Throws<InvalidDataException>(() => container.OpenResource(resource, TestContext.Current.CancellationToken));
    }

    [Fact]
    public async Task OpenResource_CanceledToken_ThrowsOperationCanceledException()
    {
        var plain = new byte[ChunkSize];
        Array.Fill(plain, (byte)0x11);
        var image = BuildImage(1, new ChunkSpec(plain, plain, true));
        using var cancellation = new CancellationTokenSource();
        cancellation.Cancel();

        using var source = new MemoryStream(image, writable: false);
        await using var container = WimContainer.Open(source, isEsd: false, leaveOpen: true);
        var resource = Assert.Single(container.ReadResourceTable());

        Assert.Throws<OperationCanceledException>(() => container.OpenResource(resource, cancellation.Token));
    }

    [Fact]
    public async Task OpenResource_CancelDuringRead_ThrowsOperationCanceledException()
    {
        var first = new byte[ChunkSize];
        Array.Fill(first, (byte)0x44);
        var second = new byte[ChunkSize];
        Array.Fill(second, (byte)0x55);
        var image = BuildImage(
            1,
            new ChunkSpec(first, first, true),
            new ChunkSpec(second, second, true));
        using var cancellation = new CancellationTokenSource();

        using var source = new MemoryStream(image, writable: false);
        await using var container = WimContainer.Open(source, isEsd: false, leaveOpen: true);
        var resource = Assert.Single(container.ReadResourceTable());
        await using var resourceStream = container.OpenResource(resource, cancellation.Token);
        var buffer = new byte[16];
        Assert.Equal(buffer.Length, resourceStream.Read(buffer));
        cancellation.Cancel();

        Assert.Throws<OperationCanceledException>(() => resourceStream.Read(buffer));
    }

    [Fact]
    public async Task OpenResource_EsdLzmsSolidChunks_ThrowsNotSupportedException()
    {
        var plain = new byte[ChunkSize];
        Array.Fill(plain, (byte)0x22);
        var image = BuildImage(0x24, new ChunkSpec(plain, plain, true));

        using var source = new MemoryStream(image, writable: false);
        await using var container = WimContainer.Open(source, isEsd: true, leaveOpen: true);
        var resource = Assert.Single(container.ReadResourceTable());

        Assert.Throws<NotSupportedException>(() => container.OpenResource(resource, TestContext.Current.CancellationToken));
    }

    [Fact]
    public async Task OpenUncompressedResource_UncompressedResource_ReadsOriginalBytes()
    {
        var plain = new byte[ChunkSize];
        Array.Fill(plain, (byte)0x33);
        var image = BuildImage(0, new ChunkSpec(plain, plain, true));
        var entry = image.AsSpan(HeaderSize, ResourceEntrySize);
        entry[7] = 0;

        using var source = new MemoryStream(image, writable: false);
        await using var container = WimContainer.Open(source, isEsd: false, leaveOpen: true);
        var resource = Assert.Single(container.ReadResourceTable());
        await using var resourceStream = container.OpenResource(resource, TestContext.Current.CancellationToken);

        Assert.Equal(plain, ReadAll(resourceStream));
    }

    [Fact]
    public async Task OpenResource_RealInstallWim_ReadsBoundedCompressedPrefix()
    {
        const string isoPath = @"D:\Firmware\Win11_25H2_Chinese_Simplified_x64_v2.iso";
        if (!File.Exists(isoPath)) { return; }
        using var isoFile = File.Open(isoPath, FileMode.Open, FileAccess.Read, FileShare.Read);
        await using var iso = WindowsImageFileSystem.Open(isoFile, leaveOpen: true);
        await using var wimStream = iso.OpenRead("/sources/install.wim");
        await using var container = WimContainer.Open(wimStream, isEsd: false, leaveOpen: true);
        var resource = container.ReadResourceTable().FirstOrDefault(item => item.IsCompressed && item.Size > 0 && item.Size <= (1 << 20));
        Assert.NotNull(resource);

        await using var resourceStream = container.OpenResource(resource!, TestContext.Current.CancellationToken);
        var buffer = new byte[4096];
        var read = await resourceStream.ReadAsync(buffer, TestContext.Current.CancellationToken);

        Assert.True(read > 0);
    }

    private static byte[] XpressCompressLiteralRun(byte[] plain)
    {
        var literals = plain.AsSpan(0, 32);
        var output = new byte[48];
        BinaryPrimitives.WriteUInt32LittleEndian(output.AsSpan(0), 0x00000000);
        literals.CopyTo(output.AsSpan(4));
        BinaryPrimitives.WriteUInt32LittleEndian(output.AsSpan(36), 0xFC000000);
        for (var i = 0; i < 4; i++)
        {
            BinaryPrimitives.WriteUInt16LittleEndian(output.AsSpan(40 + i * 2), 0x00FD);
        }
        return output;
    }

    private static byte[] BuildImage(uint flags, params ChunkSpec[] chunks)
    {
        using var encoded = new MemoryStream();
        using var plain = new MemoryStream();
        var tableLength = chunks.Length > 1 ? 4 * (chunks.Length - 1) : 0;
        encoded.Write(new byte[tableLength]);
        var offsets = new long[chunks.Length];
        for (var i = 0; i < chunks.Length; i++)
        {
            if (i > 0) { offsets[i] = encoded.Position; }
            encoded.Write(chunks[i].Encoded);
            plain.Write(chunks[i].Plain);
        }
        for (var i = 1; i < chunks.Length; i++)
        {
            BinaryPrimitives.WriteUInt32LittleEndian(encoded.GetBuffer().AsSpan((i - 1) * 4), (uint)offsets[i]);
        }
        var payload = encoded.ToArray();
        var expected = plain.ToArray();
        var image = new byte[Math.Max(ResourceOffset + payload.Length, 512)];
        "MSWIM"u8.CopyTo(image);
        BinaryPrimitives.WriteUInt32LittleEndian(image.AsSpan(8), HeaderSize);
        BinaryPrimitives.WriteUInt32LittleEndian(image.AsSpan(12), 0x00010D00);
        BinaryPrimitives.WriteUInt32LittleEndian(image.AsSpan(16), flags);
        BinaryPrimitives.WriteUInt32LittleEndian(image.AsSpan(20), ChunkSize);
        BinaryPrimitives.WriteUInt16LittleEndian(image.AsSpan(42), 1);
        BinaryPrimitives.WriteUInt32LittleEndian(image.AsSpan(44), 1);
        image[55] = 0x02;
        BinaryPrimitives.WriteUInt64LittleEndian(image.AsSpan(56), HeaderSize);
        BinaryPrimitives.WriteUInt64LittleEndian(image.AsSpan(64), ResourceEntrySize);
        var entry = image.AsSpan(HeaderSize, ResourceEntrySize);
        BinaryPrimitives.WriteUInt32LittleEndian(entry, (uint)payload.Length);
        entry[7] = 0x04;
        BinaryPrimitives.WriteUInt64LittleEndian(entry[8..], ResourceOffset);
        BinaryPrimitives.WriteUInt64LittleEndian(entry[16..], (ulong)expected.Length);
        BinaryPrimitives.WriteUInt16LittleEndian(entry[24..], 1);
        BinaryPrimitives.WriteUInt32LittleEndian(entry[26..], 1);
        Sha1.ComputeHash(expected).AsSpan().CopyTo(entry[30..]);
        payload.CopyTo(image.AsSpan(ResourceOffset));
        return image;
    }

    private static byte[] ReadAll(Stream stream)
    {
        using var output = new MemoryStream();
        var buffer = new byte[4096];
        int read;
        while ((read = stream.Read(buffer)) > 0) { output.Write(buffer.AsSpan(0, read)); }
        return output.ToArray();
    }

    private static async Task<byte[]> ReadAllAsync(Stream stream)
    {
        using var output = new MemoryStream();
        var buffer = new byte[4096];
        int read;
        while ((read = await stream.ReadAsync(buffer, TestContext.Current.CancellationToken)) > 0) { output.Write(buffer.AsSpan(0, read)); }
        return output.ToArray();
    }

    private sealed record ChunkSpec(byte[] Encoded, byte[] Plain, bool IsStored);
}