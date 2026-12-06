using System.Buffers.Binary;
using System.Text;
using UotanStudio.Hash.Digests;
using UotanStudio.WindowsImage.Wim;
using UotanStudio.WindowsImage.Wim.Repack;
using Xunit;

namespace UotanStudio.Tests.WindowsImage;

public sealed class WimRepackTests
{
    private const int HeaderSize = 208;
    private const int ResourceEntrySize = 50;
    private const uint WimVersion = 0x00010D00;

    [Fact]
    public async Task RepackAsync_SingleImageUncompressed_RoundTripsContentAndPreservesManifest()
    {
        using var temp = new TempDirectory();
        var source = Path.Combine(temp.Root, "source.wim");
        var destination = Path.Combine(temp.Root, "output.wim");
        var content = "hello from wim"u8.ToArray();
        BuildWim(source, [new TestImage("First", [new TestFile("hello.txt", content)])]);
        string sourceManifest;
        await using (var sourceContainer = WimContainer.Open(source))
        {
            sourceManifest = sourceContainer.Manifest;
        }

        var result = await WimRepackService.RepackAsync(source, destination, cancellationToken: TestContext.Current.CancellationToken);

        Assert.Equal(1, result.ImageCount);
        Assert.Equal(1, result.BootIndex);
        Assert.Equal(2, result.InputResourceCount);
        Assert.Equal(2, result.OutputResourceCount);
        await using var output = WimContainer.Open(destination);
        var header = output.ReadHeader();
        Assert.Equal(1u, header.ImageCount);
        Assert.Equal(1u, header.BootIndex);
        Assert.Equal(0u, header.Flags & 0x2u);
        Assert.Equal(sourceManifest, output.Manifest);
        var table = output.ReadResourceTable();
        Assert.Equal(2, table.Count);
        Assert.Equal((byte)0x02, table[0].Flags);
        Assert.Equal((byte)0x00, table[1].Flags);
        Assert.All(table, static entry => Assert.False(entry.IsCompressed));
        using var image = output.OpenImage(1);
        Assert.Equal(content, await ReadBlobAsync(output, content, TestContext.Current.CancellationToken));
    }

    [Fact]
    public async Task RepackAsync_TwoImageContainer_RoundTripsBothImages()
    {
        using var temp = new TempDirectory();
        var source = Path.Combine(temp.Root, "source.wim");
        var destination = Path.Combine(temp.Root, "output.wim");
        var first = "first image"u8.ToArray();
        var second = "second image"u8.ToArray();
        BuildWim(
            source,
            [
                new TestImage("First", [new TestFile("first.txt", first)]),
                new TestImage("Second", [new TestFile("second.txt", second)]),
            ]);

        var result = await WimRepackService.RepackAsync(source, destination, cancellationToken: TestContext.Current.CancellationToken);

        Assert.Equal(2, result.ImageCount);
        Assert.Equal(1, result.BootIndex);
        await using var output = WimContainer.Open(destination);
        List<string?> names = [];
        await foreach (var image in output.EnumerateImagesAsync(TestContext.Current.CancellationToken))
        {
            names.Add(image.Name);
        }

        Assert.Equal<string?>(["First", "Second"], names);
        Assert.Equal(4, output.ReadResourceTable().Count);
        using var firstImage = output.OpenImage(1);
        using var secondImage = output.OpenImage(2);
        Assert.Equal(first, await ReadBlobAsync(output, first, TestContext.Current.CancellationToken));
        Assert.Equal(second, await ReadBlobAsync(output, second, TestContext.Current.CancellationToken));
    }

    [Fact]
    public async Task MergeAsync_TwoSourcesWithSharedBlob_DeduplicatesAndKeepsBothImages()
    {
        using var temp = new TempDirectory();
        var firstSource = Path.Combine(temp.Root, "first.wim");
        var secondSource = Path.Combine(temp.Root, "second.wim");
        var destination = Path.Combine(temp.Root, "merged.wim");
        var shared = "shared content"u8.ToArray();
        var extra = "extra content"u8.ToArray();
        BuildWim(firstSource, [new TestImage("First", [new TestFile("shared.txt", shared)])]);
        BuildWim(secondSource, [new TestImage("Second", [new TestFile("shared.txt", shared), new TestFile("extra.txt", extra)])]);

        var result = await WimRepackService.MergeAsync([firstSource, secondSource], destination, cancellationToken: TestContext.Current.CancellationToken);

        Assert.Equal(5, result.InputResourceCount);
        Assert.Equal(4, result.OutputResourceCount);
        Assert.Equal(2, result.ImageCount);
        Assert.Equal(1, result.BootIndex);
        await using var output = WimContainer.Open(destination);
        var table = output.ReadResourceTable();
        Assert.Equal(4, table.Count);
        Assert.Equal(2, table.Count(static entry => entry.IsMetadata));
        var sharedHash = Sha1.ComputeHash(shared);
        var sharedEntry = Assert.Single(table, entry => entry.Hash.AsSpan().SequenceEqual(sharedHash));
        Assert.Equal(2u, sharedEntry.ReferenceCount);
        using var firstImage = output.OpenImage(1);
        using var secondImage = output.OpenImage(2);
        Assert.Equal(shared, await ReadBlobAsync(output, shared, TestContext.Current.CancellationToken));
        Assert.Equal(extra, await ReadBlobAsync(output, extra, TestContext.Current.CancellationToken));
    }

    [Fact]
    public async Task MergeAsync_SecondSourceSelectedForBoot_MapsBootIndex()
    {
        using var temp = new TempDirectory();
        var firstSource = Path.Combine(temp.Root, "first.wim");
        var secondSource = Path.Combine(temp.Root, "second.wim");
        var destination = Path.Combine(temp.Root, "merged.wim");
        BuildWim(firstSource, [new TestImage("First", [new TestFile("a.txt", "a"u8.ToArray())])]);
        BuildWim(secondSource, [new TestImage("Second", [new TestFile("b.txt", "b"u8.ToArray())])]);
        var options = new WimRepackOptions { BootSourceIndex = 1 };

        var result = await WimRepackService.MergeAsync([firstSource, secondSource], destination, options, TestContext.Current.CancellationToken);

        Assert.Equal(2, result.BootIndex);
        await using var output = WimContainer.Open(destination);
        Assert.Equal(2u, output.ReadHeader().BootIndex);
    }

    [Fact]
    public async Task RepackAsync_TamperedHash_ThrowsInvalidDataExceptionAndPreservesDestination()
    {
        using var temp = new TempDirectory();
        var source = Path.Combine(temp.Root, "source.wim");
        var destination = Path.Combine(temp.Root, "output.wim");
        BuildWim(source, [new TestImage("First", [new TestFile("hello.txt", "hello"u8.ToArray())])]);
        var bytes = File.ReadAllBytes(source);
        Sha1.ComputeHash("wrong"u8).AsSpan().CopyTo(bytes.AsSpan(HeaderSize + ResourceEntrySize + 30, Sha1.HashSizeInBytes));
        File.WriteAllBytes(source, bytes);
        File.WriteAllText(destination, "keep me");

        await Assert.ThrowsAsync<InvalidDataException>(() => WimRepackService.RepackAsync(source, destination, cancellationToken: TestContext.Current.CancellationToken));

        Assert.Equal("keep me", File.ReadAllText(destination));
    }

    [Fact]
    public async Task RepackAsync_TruncatedResource_ThrowsAndPreservesDestination()
    {
        using var temp = new TempDirectory();
        var source = Path.Combine(temp.Root, "source.wim");
        var destination = Path.Combine(temp.Root, "output.wim");
        BuildWim(source, [new TestImage("First", [new TestFile("hello.txt", "hello"u8.ToArray())])]);
        var bytes = File.ReadAllBytes(source);
        File.WriteAllBytes(source, bytes.AsSpan(0, bytes.Length - 4).ToArray());
        File.WriteAllText(destination, "keep me");

        await Assert.ThrowsAnyAsync<Exception>(() => WimRepackService.RepackAsync(source, destination, cancellationToken: TestContext.Current.CancellationToken));

        Assert.Equal("keep me", File.ReadAllText(destination));
    }

    [Fact]
    public async Task RepackAsync_CanceledToken_ThrowsOperationCanceledExceptionAndPreservesDestination()
    {
        using var temp = new TempDirectory();
        var source = Path.Combine(temp.Root, "source.wim");
        var destination = Path.Combine(temp.Root, "output.wim");
        BuildWim(source, [new TestImage("First", [new TestFile("hello.txt", "hello"u8.ToArray())])]);
        File.WriteAllText(destination, "keep me");
        using var cancellation = new CancellationTokenSource();
        cancellation.Cancel();

        await Assert.ThrowsAnyAsync<OperationCanceledException>(() => WimRepackService.RepackAsync(source, destination, cancellationToken: cancellation.Token));

        Assert.Equal("keep me", File.ReadAllText(destination));
    }

    [Fact]
    public async Task RepackAsync_CompressedOutputRequested_ThrowsNotSupportedException()
    {
        using var temp = new TempDirectory();
        var source = Path.Combine(temp.Root, "source.wim");
        var destination = Path.Combine(temp.Root, "output.wim");
        BuildWim(source, [new TestImage("First", [new TestFile("hello.txt", "hello"u8.ToArray())])]);
        var options = new WimRepackOptions { OutputCompression = WimOutputCompression.Compressed };

        await Assert.ThrowsAsync<NotSupportedException>(() => WimRepackService.RepackAsync(source, destination, options, TestContext.Current.CancellationToken));

        Assert.False(File.Exists(destination));
    }

    [Fact]
    public async Task RepackAsync_SolidResource_ThrowsNotSupportedException()
    {
        using var temp = new TempDirectory();
        var source = Path.Combine(temp.Root, "source.wim");
        var destination = Path.Combine(temp.Root, "output.wim");
        BuildWim(source, [new TestImage("First", [new TestFile("hello.txt", "hello"u8.ToArray())])]);
        var bytes = File.ReadAllBytes(source);
        bytes[HeaderSize + ResourceEntrySize + 7] = 0x10;
        File.WriteAllBytes(source, bytes);

        await Assert.ThrowsAsync<NotSupportedException>(() => WimRepackService.RepackAsync(source, destination, cancellationToken: TestContext.Current.CancellationToken));

        Assert.False(File.Exists(destination));
    }

    private static void BuildWim(string path, IReadOnlyList<TestImage> images, int bootIndex = 1)
    {
        var manifest = new StringBuilder();
        manifest.Append("<?xml version=\"1.0\" encoding=\"utf-16\"?>");
        manifest.Append("<WIM>");
        for (var index = 0; index < images.Count; index++)
        {
            var total = images[index].Files.Sum(static file => (long)file.Content.Length);
            manifest.Append("<IMAGE INDEX=\"").Append(index + 1).Append("\"><NAME>").Append(images[index].Name).Append("</NAME><TOTALBYTES>").Append(total).Append("</TOTALBYTES></IMAGE>");
        }

        manifest.Append("</WIM>");
        var xmlBytes = Encoding.Unicode.GetPreamble().Concat(Encoding.Unicode.GetBytes(manifest.ToString())).ToArray();
        var metadata = images.Select(image => BuildMetadata(image.Files)).ToArray();
        List<(byte[] Hash, byte[] Content, uint ReferenceCount)> blobs = [];
        var blobIndexes = new Dictionary<string, int>(StringComparer.Ordinal);
        foreach (var image in images)
        {
            foreach (var file in image.Files)
            {
                var hash = Sha1.ComputeHash(file.Content);
                var key = Convert.ToHexString(hash);
                if (blobIndexes.TryGetValue(key, out var existing))
                {
                    var previous = blobs[existing];
                    blobs[existing] = (previous.Hash, previous.Content, previous.ReferenceCount + 1);
                }
                else
                {
                    blobIndexes.Add(key, blobs.Count);
                    blobs.Add((hash, file.Content, 1));
                }
            }
        }

        List<BuiltEntry> entries = [];
        for (var index = 0; index < metadata.Length; index++)
        {
            entries.Add(new BuiltEntry(0x02, Sha1.ComputeHash(metadata[index]), metadata[index], 1));
        }

        foreach (var blob in blobs)
        {
            entries.Add(new BuiltEntry(0x00, blob.Hash, blob.Content, blob.ReferenceCount));
        }

        var tableOffset = HeaderSize;
        var tableSize = entries.Count * ResourceEntrySize;
        var xmlOffset = tableOffset + tableSize;
        var dataOffset = (xmlOffset + xmlBytes.Length + 7) & ~7;
        var offsets = new long[entries.Count];
        var cursor = dataOffset;
        for (var index = 0; index < entries.Count; index++)
        {
            offsets[index] = cursor;
            cursor += entries[index].Content.Length;
        }

        var fileBytes = new byte[Math.Max(cursor, 512)];
        var header = fileBytes.AsSpan(0, 512);
        "MSWIM"u8.CopyTo(header);
        BinaryPrimitives.WriteUInt32LittleEndian(header[8..12], HeaderSize);
        BinaryPrimitives.WriteUInt32LittleEndian(header[12..16], WimVersion);
        BinaryPrimitives.WriteUInt16LittleEndian(header[40..42], 1);
        BinaryPrimitives.WriteUInt16LittleEndian(header[42..44], 1);
        BinaryPrimitives.WriteUInt32LittleEndian(header[44..48], (uint)images.Count);
        WriteShortHeader(header[48..72], tableOffset, tableSize, 0x02);
        WriteShortHeader(header[72..96], xmlOffset, xmlBytes.Length, 0x02);
        if (bootIndex > 0)
        {
            WriteShortHeader(header[96..120], offsets[bootIndex - 1], metadata[bootIndex - 1].Length, 0x02);
        }

        BinaryPrimitives.WriteUInt32LittleEndian(header[120..124], (uint)bootIndex);
        for (var index = 0; index < entries.Count; index++)
        {
            var entry = fileBytes.AsSpan(tableOffset + (index * ResourceEntrySize), ResourceEntrySize);
            BinaryPrimitives.WriteUInt64LittleEndian(entry, (ulong)(uint)entries[index].Content.Length | ((ulong)entries[index].Flags << 56));
            BinaryPrimitives.WriteUInt64LittleEndian(entry[8..16], (ulong)offsets[index]);
            BinaryPrimitives.WriteUInt64LittleEndian(entry[16..24], (ulong)entries[index].Content.Length);
            BinaryPrimitives.WriteUInt16LittleEndian(entry[24..26], 1);
            BinaryPrimitives.WriteUInt32LittleEndian(entry[26..30], entries[index].ReferenceCount);
            entries[index].Hash.CopyTo(entry[30..50]);
            entries[index].Content.CopyTo(fileBytes.AsSpan((int)offsets[index]));
        }

        xmlBytes.CopyTo(fileBytes.AsSpan((int)xmlOffset));
        File.WriteAllBytes(path, fileBytes);
    }

    private static byte[] BuildMetadata(IReadOnlyList<TestFile> files)
    {
        using var stream = new MemoryStream();
        using var writer = new BinaryWriter(stream, Encoding.Unicode, leaveOpen: true);
        writer.Write(8u);
        writer.Write(0u);
        foreach (var file in files)
        {
            var name = Encoding.Unicode.GetBytes(file.Path);
            writer.Write((long)(102 + name.Length + 2));
            writer.Write(0x80u);
            writer.Write(uint.MaxValue);
            writer.Write(0L);
            writer.Write(new byte[16]);
            writer.Write(0L);
            writer.Write(0L);
            writer.Write(0L);
            writer.Write(Sha1.ComputeHash(file.Content));
            writer.Write(0u);
            writer.Write(0u);
            writer.Write(1u);
            writer.Write((ushort)0);
            writer.Write((ushort)0);
            writer.Write((ushort)name.Length);
            writer.Write(name);
            writer.Write((ushort)0);
        }

        writer.Write(0L);
        writer.Flush();
        return stream.ToArray();
    }

    private static void WriteShortHeader(Span<byte> destination, long offset, long size, byte flags)
    {
        BinaryPrimitives.WriteUInt64LittleEndian(destination, (ulong)size | ((ulong)flags << 56));
        BinaryPrimitives.WriteUInt64LittleEndian(destination[8..16], (ulong)offset);
        BinaryPrimitives.WriteUInt64LittleEndian(destination[16..24], (ulong)size);
    }

    private static async Task<byte[]> ReadBlobAsync(WimContainer container, byte[] expected, CancellationToken cancellationToken)
    {
        var hash = Sha1.ComputeHash(expected);
        var entry = Assert.Single(container.ReadResourceTable(), item => item.Hash.AsSpan().SequenceEqual(hash));
        await using var stream = container.OpenResource(entry, cancellationToken);
        return await ReadAllAsync(stream, cancellationToken);
    }

    private static async Task<byte[]> ReadAllAsync(Stream stream, CancellationToken cancellationToken)
    {
        using var output = new MemoryStream();
        var buffer = new byte[4096];
        while (true)
        {
            var read = await stream.ReadAsync(buffer, cancellationToken);
            if (read == 0)
            {
                break;
            }

            output.Write(buffer.AsSpan(0, read));
        }

        return output.ToArray();
    }

    private sealed record TestFile(string Path, byte[] Content);

    private sealed record TestImage(string Name, IReadOnlyList<TestFile> Files);

    private sealed record BuiltEntry(byte Flags, byte[] Hash, byte[] Content, uint ReferenceCount);

    private sealed class TempDirectory : IDisposable
    {
        public TempDirectory()
        {
            Root = System.IO.Path.Combine(System.IO.Path.GetTempPath(), $"wim-repack-{Guid.NewGuid():N}");
            Directory.CreateDirectory(Root);
        }

        public string Root { get; }

        public void Dispose()
        {
            if (Directory.Exists(Root))
            {
                Directory.Delete(Root, recursive: true);
            }
        }
    }
}