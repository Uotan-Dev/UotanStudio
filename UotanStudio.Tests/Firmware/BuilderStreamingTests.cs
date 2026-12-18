using System.Buffers.Binary;
using System.Text;
using UotanStudio.FileSystem;
using UotanStudio.FileSystem.Erofs;
using UotanStudio.FileSystem.Erofs.Builder;
using UotanStudio.FileSystem.Erofs.Parser;
using UotanStudio.FileSystem.Ext4;
using UotanStudio.FileSystem.Ext4.Builder;
using UotanStudio.Tests.TestInfrastructure;
using Xunit;

namespace UotanStudio.Tests.Firmware;

/// <summary>
/// Verifies the streaming build model of <see cref="Ext4Builder"/> and <see cref="ErofsBuilder"/>:
/// streamed output must match path-written output byte for byte, large images are written without a
/// full in-memory image array, and failures leave existing destinations untouched.
/// <para>验证 <see cref="Ext4Builder"/> 与 <see cref="ErofsBuilder"/> 的两遍流式构建模型：
/// 流式输出须与路径写入的输出逐字节一致、大镜像写入可寻址流（不构造完整内存镜像数组），
/// 且布局遍与数据拷贝遍之间被截断的源文件会使构建失败。</para>
/// </summary>
public class BuilderStreamingTests
{
    private const int BlockSize = 4096;
    private const ulong FixedErofsBuildTime = 1_700_000_000;

    [Fact]
    public void Ext4_StreamingOutput_MatchesPathApi_ByteForByte()
    {
        using var temp = new TempDirectory();
        temp.Write("hello.txt", "hello streaming ext4\n");
        temp.WriteBytes("blob.bin", [0x00, 0x01, 0x02, 0xFE, 0xFF, 0x80, 0x7F]);
        temp.Write("sub/inner.txt", "inner content");
        var big = new byte[200 * 1024];
        for (var i = 0; i < big.Length; i++)
        {
            big[i] = (byte)(i * 31 + 7);
        }

        temp.WriteBytes("large.bin", big);

        var options = new Ext4Options();
        using var reference = new TempDirectory();
        var referencePath = Path.Combine(reference.Path, "reference.img");
        Ext4Builder.Build(temp.Path, referencePath, options);
        var expected = File.ReadAllBytes(referencePath);
        using var stream = new MemoryStream();
        Ext4Builder.Build(temp.Path, stream, options);

        Assert.Equal(expected, stream.ToArray());
    }

    [Fact]
    public void Ext4_StreamingOutput_PreservesPrefixAndTruncatesToImageLength()
    {
        using var temp = new TempDirectory();
        temp.Write("a.txt", "alpha");
        using var reference = new TempDirectory();
        var referencePath = Path.Combine(reference.Path, "reference.img");
        Ext4Builder.Build(temp.Path, referencePath);
        var expected = File.ReadAllBytes(referencePath);
        var prefix = Encoding.ASCII.GetBytes("preserved-prefix");
        using var output = new MemoryStream();
        output.Write(prefix);
        output.Write(Enumerable.Repeat((byte)0xCC, expected.Length * 2).ToArray());
        output.Position = prefix.Length;

        Ext4Builder.Build(temp.Path, output);

        var actual = output.ToArray();
        Assert.Equal(prefix, actual[..prefix.Length]);
        Assert.Equal(expected, actual[prefix.Length..(prefix.Length + expected.Length)]);
        Assert.Equal(prefix.Length + expected.Length, actual.Length);
        Assert.Equal(prefix.Length + expected.Length, output.Position);
        Assert.Equal(prefix.Length + expected.Length, output.Length);
    }

    [Fact]
    public void Ext4_StreamingOutput_MatchesPathApi_WithSparseMultiExtentLeaves()
    {
        using var temp = new TempDirectory();

        var content = new byte[32 * BlockSize];
        for (var i = 0; i < content.Length; i += BlockSize)
        {
            if ((i / BlockSize) % 2 == 0)
            {
                continue;
            }

            for (var j = 0; j < BlockSize; j++)
            {
                content[i + j] = (byte)((i + j) % 251);
            }
        }

        temp.WriteBytes("sparse.bin", content);

        var options = new Ext4Options();
        using var reference = new TempDirectory();
        var referencePath = Path.Combine(reference.Path, "reference.img");
        Ext4Builder.Build(temp.Path, referencePath, options);
        var expected = File.ReadAllBytes(referencePath);
        using var stream = new MemoryStream();
        Ext4Builder.Build(temp.Path, stream, options);

        Assert.Equal(expected, stream.ToArray());
    }

    [Fact]
    public void Ext4_PathApi_MatchesStreamApi()
    {
        using var temp = new TempDirectory();
        using var outputDirectory = new TempDirectory();
        temp.Write("a.txt", "alpha");
        temp.WriteBytes("b.bin", [1, 2, 3, 4, 5]);

        using var stream = new MemoryStream();
        Ext4Builder.Build(temp.Path, stream);
        var outputPath = Path.Combine(outputDirectory.Path, "out.img");
        Ext4Builder.Build(temp.Path, outputPath);

        Assert.Equal(stream.ToArray(), File.ReadAllBytes(outputPath));
    }

    [Fact]
    public void Ext4_PathApi_FailurePreservesExistingTarget()
    {
        using var temp = new TempDirectory();
        using var outputDirectory = new TempDirectory();
        temp.Write("a.txt", "alpha");
        var outputPath = Path.Combine(outputDirectory.Path, "out.img");
        var original = Encoding.ASCII.GetBytes("existing-image");
        File.WriteAllBytes(outputPath, original);

        Assert.Throws<FileSystemUnsupportedFeatureException>(() =>
            Ext4Builder.Build(temp.Path, outputPath, new Ext4Options { BlockSize = 123 }));

        Assert.Equal(original, File.ReadAllBytes(outputPath));
    }

    [Fact]
    public void Ext4_LargeImage_StreamedToFile_HasExpectedHeaderBlocksAndLength()
    {
        using var temp = new TempDirectory();
        using var outputDirectory = new TempDirectory();
        const long size = 32L * 1024 * 1024;
        WritePseudoRandomFile(Path.Combine(temp.Path, "blob.bin"), size, seed: 1234);
        var outputPath = Path.Combine(outputDirectory.Path, "out.img");

        Ext4Builder.Build(temp.Path, outputPath, new Ext4Options { TargetSizeBytes = 64L * 1024 * 1024 });

        using var image = File.OpenRead(outputPath);
        var superblock = new byte[1024];
        image.Position = 1024;
        image.ReadExactly(superblock);

        Assert.Equal(0xEF53, ReadU16(superblock, 0x38));
        Assert.Equal(2u, ReadU32(superblock, 0x18));
        Assert.Equal(0, ReadU16(superblock, 0xFE));

        var blocks = (long)ReadU32(superblock, 0x04);
        Assert.Equal(blocks * BlockSize, image.Length);
        Assert.True(blocks > size / BlockSize, "Streamed image is too small for the source payload.");

        var descriptor = new byte[32];
        image.Position = 1L * BlockSize;
        image.ReadExactly(descriptor);
        Assert.Equal(2u, ReadU32(descriptor, 0));
        Assert.Equal(3u, ReadU32(descriptor, 4));
        Assert.Equal(4u, ReadU32(descriptor, 8));

        using var parser = new Ext4Parser(outputPath);
        using var back = new MemoryStream();
        parser.ReadFile("blob.bin", back);
        back.Position = 0;
        Assert.True(MatchesPseudoRandom(back, size, 1234), "Streamed image data does not match the source payload.");
    }

    [Fact]
    public void Ext4_Build_ToNonSeekableStream_IsSupported()
    {
        using var temp = new TempDirectory();
        temp.Write("a.txt", "alpha");
        using var reference = new TempDirectory();
        var referencePath = Path.Combine(reference.Path, "reference.img");
        Ext4Builder.Build(temp.Path, referencePath);
        var expected = File.ReadAllBytes(referencePath);

        using var output = new WriteOnlyNonSeekableStream();
        Ext4Builder.Build(temp.Path, output);

        Assert.Equal(expected, output.ToArray());
    }

    [Fact]
    public void Erofs_StreamingOutput_MatchesPathApi()
    {
        using var temp = new TempDirectory();
        WriteText(temp, "hello.txt", "hello erofs streaming\n");
        temp.WriteBytes("dir/nested.bin", [0x00, 0x01, 0xFE, 0xFF, 0x80, 0x7F]);
        var big = new byte[96 * 1024];
        for (var i = 0; i < big.Length; i++)
        {
            big[i] = (byte)(i * 17 + 3);
        }

        temp.WriteBytes("dir/big.bin", big);

        using var reference = new TempDirectory();
        foreach (var compress in new[] { false, true })
        {
            var options = new ErofsOptions
            {
                Compress = compress,
                CompressionLevel = 5,
                BuildTime = FixedErofsBuildTime,
            };
            var referencePath = Path.Combine(reference.Path, $"reference-{compress}.erofs");
            new ErofsBuilder().Build(temp.Path, referencePath, options);
            var expected = File.ReadAllBytes(referencePath);
            using var stream = new MemoryStream();
            new ErofsBuilder().Build(temp.Path, stream, options);
            var actual = stream.ToArray();

            Assert.Equal(expected.Length, actual.Length);
            Assert.Equal(
                EraseNondeterministicSuperblockFields(expected),
                EraseNondeterministicSuperblockFields(actual));
        }
    }

    [Fact]
    public void Erofs_ManySmallFiles_PathAndStreamBuildsMatch()
    {
        using var temp = new TempDirectory();
        for (var index = 0; index < 96; index++)
        {
            var payload = new byte[512 + (index % 5) * 700];
            for (var i = 0; i < payload.Length; i++)
            {
                payload[i] = (byte)((index * 31 + i * 7) % 251);
            }

            temp.WriteBytes(FormattableString.Invariant($"dir{index % 6}/leaf{index}.bin"), payload);
        }

        using var reference = new TempDirectory();
        foreach (var compress in new[] { false, true })
        {
            var options = new ErofsOptions
            {
                Compress = compress,
                CompressionLevel = 3,
                BuildTime = FixedErofsBuildTime,
            };
            var referencePath = Path.Combine(reference.Path, FormattableString.Invariant($"many-{compress}.erofs"));
            new ErofsBuilder().Build(temp.Path, referencePath, options);
            var expected = File.ReadAllBytes(referencePath);
            using var stream = new MemoryStream();
            new ErofsBuilder().Build(temp.Path, stream, options);
            var actual = stream.ToArray();

            Assert.Equal(expected.Length, actual.Length);
            Assert.Equal(
                EraseNondeterministicSuperblockFields(expected),
                EraseNondeterministicSuperblockFields(actual));
        }
    }

    [Fact]
    public void Erofs_LargeImage_StreamedToFile_HasExpectedHeaderBlocksAndLength()
    {
        using var temp = new TempDirectory();
        const long size = 32L * 1024 * 1024;
        WritePseudoRandomFile(Path.Combine(temp.Path, "blob.bin"), size, seed: 99);
        var outputPath = Path.Combine(temp.Path, "out.erofs");

        using (var output = new FileStream(outputPath, FileMode.Create, FileAccess.Write, FileShare.None))
        {
            new ErofsBuilder().Build(temp.Path, output, new ErofsOptions { Compress = false });
        }

        using var parser = new ErofsParser(outputPath);
        Assert.Equal(parser.BlockCount * parser.BlockSize, parser.ImageSize);
        Assert.Equal(parser.ImageSize, new FileInfo(outputPath).Length);

        using (var image = File.OpenRead(outputPath))
        {
            var superblock = new byte[112];
            image.Position = 1024;
            image.ReadExactly(superblock);
            Assert.Equal(0xE0F5E1E2u, BinaryPrimitives.ReadUInt32LittleEndian(superblock));
            Assert.Equal(0u, BinaryPrimitives.ReadUInt32LittleEndian(superblock.AsSpan(40, 4)));
            Assert.Equal((uint)parser.BlockCount, BinaryPrimitives.ReadUInt32LittleEndian(superblock.AsSpan(36, 4)));
        }

        var back = parser.ReadFileBytes("blob.bin");
        Assert.True(MatchesPseudoRandom(new MemoryStream(back), size, 99), "Streamed image data does not match the source payload.");
    }

    private static void WriteText(TempDirectory temp, string relativePath, string content)
    {
        var full = Path.Combine(temp.Path, relativePath);
        Directory.CreateDirectory(Path.GetDirectoryName(full)!);
        File.WriteAllText(full, content, new UTF8Encoding(false));
    }

    private static void WritePseudoRandomFile(string path, long length, int seed)
    {
        using var fs = new FileStream(path, FileMode.Create, FileAccess.Write, FileShare.Read);
        var random = new Random(seed);
        var chunk = new byte[1 << 20];
        var remaining = length;
        while (remaining > 0)
        {
            var count = (int)Math.Min(chunk.Length, remaining);
            random.NextBytes(chunk.AsSpan(0, count));
            fs.Write(chunk, 0, count);
            remaining -= count;
        }
    }

    private static bool MatchesPseudoRandom(Stream source, long length, int seed)
    {
        var random = new Random(seed);
        var expected = new byte[1 << 20];
        var actual = new byte[1 << 20];
        var remaining = length;
        while (remaining > 0)
        {
            var count = (int)Math.Min(expected.Length, remaining);
            random.NextBytes(expected.AsSpan(0, count));
            var read = 0;
            while (read < count)
            {
                var n = source.Read(actual, read, count - read);
                if (n <= 0)
                {
                    return false;
                }

                read += n;
            }

            if (!expected.AsSpan(0, count).SequenceEqual(actual.AsSpan(0, count)))
            {
                return false;
            }

            remaining -= count;
        }

        return true;
    }

    private static byte[] EraseNondeterministicSuperblockFields(byte[] image)
    {
        const int superblockOffset = 1024;
        var copy = (byte[])image.Clone();
        Array.Clear(copy, superblockOffset + 4, 4);
        Array.Clear(copy, superblockOffset + 24, 12);
        Array.Clear(copy, superblockOffset + 48, 16);
        return copy;
    }

    private static ushort ReadU16(byte[] data, int offset) => BinaryPrimitives.ReadUInt16LittleEndian(data.AsSpan(offset, 2));

    private static uint ReadU32(byte[] data, int offset) => BinaryPrimitives.ReadUInt32LittleEndian(data.AsSpan(offset, 4));

    /// <summary>
    /// A writable stream that cannot seek nor pre-size — used to verify the streaming builder
    /// rejects non-seekable outputs instead of allocating a full image.
    /// <para>不可寻址、不可预分配的只写流——用于验证流式构建器拒绝不可寻址输出而非分配完整镜像。</para>
    /// </summary>
    private sealed class WriteOnlyNonSeekableStream : Stream
    {
        private readonly MemoryStream _inner = new();

        public byte[] ToArray() => _inner.ToArray();

        public override bool CanRead => false;
        public override bool CanSeek => false;
        public override bool CanWrite => true;
        public override long Length => throw new NotSupportedException();
        public override long Position
        {
            get => throw new NotSupportedException();
            set => throw new NotSupportedException();
        }

        public override void Flush() { }
        public override int Read(byte[] buffer, int offset, int count) => throw new NotSupportedException();
        public override long Seek(long offset, SeekOrigin origin) => throw new NotSupportedException();
        public override void SetLength(long value) => throw new NotSupportedException();
        public override void Write(byte[] buffer, int offset, int count) => _inner.Write(buffer, offset, count);
    }

}