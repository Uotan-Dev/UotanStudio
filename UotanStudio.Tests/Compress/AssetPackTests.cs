using System.Text;

using UotanStudio.Compress;
using UotanStudio.Compress.Application.Packs;
using UotanStudio.Compress.Models.Definitions;
using UotanStudio.Hash.Digests;
using Xunit;

namespace UotanStudio.Tests.Compress;

/// <summary>
/// Pins the single-frame pack contract in <see cref="AssetPack"/> and <see cref="AssetPackReader"/>: a pack round-trips
/// byte for byte, the decoded length the manifest declares is enforced before the archive is parsed, the ZIP layer
/// rejects truncation and unusable entry names, and opening a frame either yields the whole entry set or fails.
/// <para>固定 <see cref="AssetPack"/> 与 <see cref="AssetPackReader"/> 的单帧资源包契约：资源包逐字节往返，清单声明的解码
/// 长度在解析归档之前就被强制，ZIP 层拒绝截断与不可用条目名，打开帧要么交出全部条目要么失败。</para>
/// </summary>
public sealed class AssetPackTests
{
    private const string FirstEntry = "alpha.so";

    private const string SecondEntry = "beta.jar";

    private static readonly byte[] s_alpha = Encoding.UTF8.GetBytes("alpha-payload-for-the-pack");

    private static readonly byte[] s_beta = Encoding.UTF8.GetBytes("beta-payload-for-the-pack");

    [Fact]
    public void CreateFrame_ThenOpenFrame_RoundTripsEveryEntryByteForByte()
    {
        var frame = AssetPack.CreateFrame([new AssetPackFile(FirstEntry, s_alpha), new AssetPackFile(SecondEntry, s_beta)]);

        var files = AssetPack.OpenFrame(frame, ZipLength(frame));

        Assert.Equal([FirstEntry, SecondEntry], files.Select(static file => file.Path).ToArray());
        Assert.Equal(s_alpha, files[0].Payload);
        Assert.Equal(s_beta, files[1].Payload);
    }

    [Fact]
    public void CreateFrame_HeaderedFrame_DecodesToAStoredZipArchive()
    {
        var frame = AssetPack.CreateFrame([new AssetPackFile(FirstEntry, s_alpha)]);

        var archive = CompressionService.Decompress(frame, CompressionFormat.Zstd);

        Assert.True(archive.Length > 0);
        Assert.Equal((byte)'P', archive[0]);
        Assert.Equal((byte)'K', archive[1]);
        Assert.Equal(22, AssetPack.MaximumLevel);
        Assert.Equal(25, AssetPack.LongWindowLog);
        Assert.Equal(ZipLength(frame), archive.LongLength);
    }

    [Fact]
    public void CreateFrame_EmptyFileList_ProducesAnEmptyPackWithNoEntries()
    {
        var frame = AssetPack.CreateFrame([]);
        var zipLength = ZipLength(frame);

        Assert.Empty(AssetPack.OpenFrame(frame, zipLength));
        using var reader = AssetPackReader.Open(frame, zipLength);
        Assert.Empty(reader.Paths);
    }

    [Fact]
    public void CreateFrame_DuplicateEntryName_ThrowsArgumentException()
    {
        Assert.Throws<ArgumentException>(() => AssetPack.CreateFrame(
            [new AssetPackFile(FirstEntry, s_alpha), new AssetPackFile(FirstEntry, s_beta)]));
    }

    [Fact]
    public void CreateFrame_EmptyPayload_ThrowsArgumentException()
    {
        Assert.Throws<ArgumentException>(() => AssetPack.CreateFrame([new AssetPackFile(FirstEntry, [])]));
    }

    [Theory]
    [InlineData("/absolute.so")]
    [InlineData("nested/../escape.so")]
    [InlineData("nested/./dot.so")]
    [InlineData("nested//empty.so")]
    [InlineData("nested/trailing/")]
    [InlineData("drive:c.so")]
    public void CreateFrame_UnusableEntryName_ThrowsArgumentException(string path)
    {
        Assert.Throws<ArgumentException>(() => AssetPack.CreateFrame([new AssetPackFile(path, s_alpha)]));
    }

    [Fact]
    public void CreateFrame_NullFiles_ThrowsArgumentNullException()
    {
        Assert.Throws<ArgumentNullException>(() => AssetPack.CreateFrame(null!));
    }

    [Fact]
    public void OpenFrame_TruncatedFrame_ThrowsInvalidDataException()
    {
        var frame = AssetPack.CreateFrame([new AssetPackFile(FirstEntry, s_alpha)]);

        Assert.Throws<InvalidDataException>(() => AssetPack.OpenFrame(frame[..(frame.Length / 2)], ZipLength(frame)));
    }

    [Fact]
    public void OpenFrame_ExpectedLengthDiffersFromTheArchive_ThrowsInvalidDataException()
    {
        var frame = AssetPack.CreateFrame([new AssetPackFile(FirstEntry, s_alpha)]);

        var zipLength = ZipLength(frame);

        Assert.Throws<InvalidDataException>(() => AssetPack.OpenFrame(frame, zipLength + 1));
        Assert.Throws<InvalidDataException>(() => AssetPack.OpenFrame(frame, zipLength - 1));
    }

    [Theory]
    [InlineData(0)]
    [InlineData(-1)]
    public void OpenFrame_NonPositiveExpectedLength_ThrowsArgumentOutOfRangeException(int expectedLength)
    {
        var frame = AssetPack.CreateFrame([new AssetPackFile(FirstEntry, s_alpha)]);

        Assert.Throws<ArgumentOutOfRangeException>(() => AssetPack.OpenFrame(frame, expectedLength));
    }

    [Fact]
    public void OpenFrame_FrameThatIsNotZstd_ThrowsInvalidDataException()
    {
        var notAFrame = Encoding.UTF8.GetBytes("this is not a zstd frame at all, not even close");

        Assert.Throws<InvalidDataException>(() => AssetPack.OpenFrame(notAFrame, 64));
    }

    [Fact]
    public void OpenFrame_ArchiveThatIsNotAZip_ThrowsInvalidDataException()
    {
        var notAZip = CompressionService.Compress(Encoding.UTF8.GetBytes("decoded, but not a zip archive"),
            CompressionFormat.Zstd);

        var error = Assert.Throws<InvalidDataException>(() =>
            AssetPack.OpenFrame(notAZip, Encoding.UTF8.GetByteCount("decoded, but not a zip archive")));

        Assert.Contains("ZIP", error.Message, StringComparison.OrdinalIgnoreCase);
    }

    [Fact]
    public void ReadFile_KnownEntry_ReturnsOnlyThatPayloadAndRejectsUnknownNames()
    {
        var frame = AssetPack.CreateFrame([new AssetPackFile(FirstEntry, s_alpha), new AssetPackFile(SecondEntry, s_beta)]);
        var zipLength = ZipLength(frame);

        Assert.Equal(s_beta, AssetPack.ReadFile(frame, zipLength, SecondEntry));
        Assert.Throws<KeyNotFoundException>(() => AssetPack.ReadFile(frame, zipLength, "absent.so"));
        Assert.Throws<ArgumentNullException>(() => AssetPack.ReadFile(frame, zipLength, null!));
        Assert.Throws<ArgumentException>(() => AssetPack.ReadFile(frame, zipLength, "../escape.so"));
    }

    [Fact]
    public void Reader_OpenFrame_ExposesPathsLengthsAndPayloads()
    {
        var frame = AssetPack.CreateFrame([new AssetPackFile(FirstEntry, s_alpha), new AssetPackFile(SecondEntry, s_beta)]);

        using var reader = AssetPackReader.Open(frame, ZipLength(frame));

        Assert.Equal([FirstEntry, SecondEntry], reader.Paths.ToArray());
        Assert.Equal(s_alpha.LongLength, reader.GetLength(FirstEntry));
        Assert.Equal(s_beta.LongLength, reader.GetLength(SecondEntry));
        Assert.Equal(s_alpha, reader.ReadFile(FirstEntry));
        Assert.Throws<KeyNotFoundException>(() => reader.GetLength("absent.so"));
        Assert.Throws<KeyNotFoundException>(() => reader.ReadFile("absent.so"));
    }

    [Fact]
    public void Reader_CopyTo_WritesExactlyTheEntryBytes()
    {
        var frame = AssetPack.CreateFrame([new AssetPackFile(FirstEntry, s_alpha), new AssetPackFile(SecondEntry, s_beta)]);
        using var reader = AssetPackReader.Open(frame, ZipLength(frame));
        using var destination = new MemoryStream();

        reader.CopyTo(SecondEntry, destination);

        Assert.Equal(s_beta, destination.ToArray());
    }

    [Fact]
    public void Reader_Disposed_ThrowsObjectDisposedOnLaterReads()
    {
        var frame = AssetPack.CreateFrame([new AssetPackFile(FirstEntry, s_alpha)]);
        var reader = AssetPackReader.Open(frame, ZipLength(frame));
        reader.Dispose();

        Assert.Throws<ObjectDisposedException>(() => reader.ReadFile(FirstEntry));
        Assert.Throws<ObjectDisposedException>(() => reader.GetLength(FirstEntry));
        reader.Dispose();
    }

    [Fact]
    public void ExtractFrame_ExistingDirectory_WritesEveryEntryAndReturnsTheirNames()
    {
        var token = TestContext.Current.CancellationToken;
        var root = Path.Combine(Path.GetTempPath(), "UotanStudio.Tests.Compress", Guid.NewGuid().ToString("N"));
        Directory.CreateDirectory(root);
        try
        {
            var frame = AssetPack.CreateFrame([new AssetPackFile(FirstEntry, s_alpha), new AssetPackFile(SecondEntry, s_beta)]);

            var names = AssetPack.ExtractFrame(frame, ZipLength(frame), root, token);

            Assert.Equal([FirstEntry, SecondEntry], names.ToArray());
            Assert.Equal(s_alpha, File.ReadAllBytes(Path.Combine(root, FirstEntry)));
            Assert.Equal(s_beta, File.ReadAllBytes(Path.Combine(root, SecondEntry)));
            Assert.Empty(Directory.GetFiles(root, "*.tmp", SearchOption.AllDirectories));
        }
        finally
        {
            if (Directory.Exists(root))
            {
                Directory.Delete(root, recursive: true);
            }
        }
    }

    [Fact]
    public void ExtractFrame_MissingDirectory_ThrowsDirectoryNotFoundException()
    {
        var frame = AssetPack.CreateFrame([new AssetPackFile(FirstEntry, s_alpha)]);

        Assert.Throws<DirectoryNotFoundException>(() =>
            AssetPack.ExtractFrame(frame, ZipLength(frame), Path.Combine(Path.GetTempPath(),
                "UotanStudio.Tests.Compress", Guid.NewGuid().ToString("N")), TestContext.Current.CancellationToken));
    }

    [Fact]
    public void ExtractFrame_WhiteSpaceDirectory_ThrowsArgumentException()
    {
        var frame = AssetPack.CreateFrame([new AssetPackFile(FirstEntry, s_alpha)]);

        Assert.Throws<ArgumentException>(() => AssetPack.ExtractFrame(frame, ZipLength(frame), " ",
            TestContext.Current.CancellationToken));
    }

    [Fact]
    public void ExtractFrame_CancelledToken_ThrowsOperationCanceledException()
    {
        var frame = AssetPack.CreateFrame([new AssetPackFile(FirstEntry, s_alpha)]);
        var root = Path.Combine(Path.GetTempPath(), "UotanStudio.Tests.Compress", Guid.NewGuid().ToString("N"));
        Directory.CreateDirectory(root);
        try
        {
            Assert.Throws<OperationCanceledException>(() =>
                AssetPack.ExtractFrame(frame, ZipLength(frame), root, new CancellationToken(canceled: true)));
        }
        finally
        {
            Directory.Delete(root, recursive: true);
        }
    }

    [Fact]
    public void CreateFrame_DeterministicInput_ProducesTheSameFrameBytes()
    {
        var first = AssetPack.CreateFrame([new AssetPackFile(FirstEntry, s_alpha), new AssetPackFile(SecondEntry, s_beta)]);
        var second = AssetPack.CreateFrame([new AssetPackFile(FirstEntry, s_alpha), new AssetPackFile(SecondEntry, s_beta)]);

        Assert.Equal(first, second);
        Assert.Equal(Sha256.ComputeHexLower(first), Sha256.ComputeHexLower(second));
    }

    private static int ZipLength(byte[] frame) => checked((int)CompressionService.Decompress(frame,
        CompressionFormat.Zstd).LongLength);
}