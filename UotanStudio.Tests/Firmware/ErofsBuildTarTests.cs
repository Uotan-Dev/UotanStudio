using System.Text;
using UotanStudio.Compress;
using UotanStudio.Compress.Models.Definitions;
using UotanStudio.FileSystem.Erofs;
using UotanStudio.FileSystem.Erofs.Builder;
using UotanStudio.FileSystem.Erofs.Parser;
using UotanStudio.FileSystem.Erofs.Planner;
using UotanStudio.FileSystem.Metadata;
using UotanStudio.Tests.TestInfrastructure;
using Xunit;

namespace UotanStudio.Tests.Firmware;

public sealed class ErofsBuildTarTests
{
    private const ulong PinnedBuildTime = 1_700_000_000UL;
    private static readonly byte[] PinnedUuid = Enumerable.Range(0, 16).Select(i => (byte)(0x20 + i)).ToArray();

    private static ErofsOptions Options() => new()
    {
        Compress = false,
        Uuid = PinnedUuid,
        BuildTime = PinnedBuildTime,
        TimestampPolicy = ErofsTimestampPolicy.None,
    };

    private static byte[] BuildTarBytes(byte[] tar, ErofsOptions options)
    {
        using var output = new MemoryStream();
        new ErofsBuilder().BuildFromTar(new MemoryStream(tar), output, options);
        return output.ToArray();
    }

    [Fact]
    public void BuildFromTar_RegularTreeAndMetadata_RoundTrips()
    {
        var longPath = "long/" + new string('a', 120) + ".txt";
        var tar = new TarBuilder()
            .AddVolume("testvol")
            .AddDirectory("dir", 493, 0, 0, 1_600_000_000)
            .AddFile("dir/a.txt", "hello", 420, 1000, 1001, 1_600_000_100, ("user.k", "v"))
            .AddSymlink("link", "dir/a.txt", 511, 0, 0, 1_600_000_200)
            .AddHardlink("hard", "dir/a.txt", 420, 1000, 1001, 1_600_000_100)
            .AddFile(longPath, "long", 420, 0, 0, 1_600_000_300)
            .AddDevice("chr", '3', 1, 3, 420, 0, 0, 1_600_000_400)
            .Build();

        var image = BuildTarBytes(tar, Options());
        using var parser = new ErofsParser(image);
        var entries = parser.EnumerateEntries().ToDictionary(entry => entry.Path, StringComparer.Ordinal);
        var files = parser.EnumerateFiles().ToDictionary(entry => entry.Path, StringComparer.Ordinal);

        Assert.Equal("testvol", parser.VolumeName);
        Assert.Equal("hello", Encoding.UTF8.GetString(parser.ReadFileBytes("dir/a.txt")));
        Assert.Equal("hello", Encoding.UTF8.GetString(parser.ReadFileBytes("hard")));
        Assert.Equal("long", Encoding.UTF8.GetString(parser.ReadFileBytes(longPath)));
        var a = entries["dir/a.txt"];
        Assert.Equal(0x81A4, a.Mode);
        Assert.Equal(1000u, a.Uid);
        Assert.Equal(1001u, a.Gid);
        Assert.Equal(1_600_000_100UL, a.MTime);
        Assert.Contains(a.Xattrs!, x => x.Name == "user.k" && Encoding.UTF8.GetString(x.Value) == "v");
        Assert.Equal("dir/a.txt", entries["link"].SymlinkTarget);
        var hard = entries["hard"];
        Assert.Equal(a.Nid, hard.Nid);
        Assert.Equal(2UL, a.LinkCount);
        Assert.Equal(0x0103u, entries["chr"].DeviceId);
        Assert.True(entries["chr"].IsCharacterDevice);
        Assert.True(entries["dir"].IsDirectory);
        Assert.Equal(1_600_000_000UL, entries["dir"].MTime);
        Assert.Equal(1_600_000_200UL, entries["link"].MTime);
        Assert.Equal(1_600_000_400UL, entries["chr"].MTime);
    }

    [Fact]
    public void BuildFromTar_NonSeekableStreamAndPathSource_ProduceSameBytes()
    {
        using var temp = new TempDirectory();
        var tar = new TarBuilder()
            .AddDirectory("d", 493, 0, 0, 1_500_000_000)
            .AddFile("d/file.txt", "payload", 420, 0, 0, 1_500_000_000)
            .AddFile("second.bin", "other", 420, 0, 0, 1_500_000_010)
            .Build();
        var tarPath = temp.WriteBytes("source.tar", tar);
        var outputPath = Path.Combine(temp.Path, "ascii.erofs");
        File.WriteAllBytes(outputPath, [1, 2, 3]);

        var options = Options();
        var fromStream = BuildTarBytes(tar, options);
        var fromNonSeekable = BuildTarBytes(tar, options);
        using var nonSeekable = new NonSeekableStream(new MemoryStream(tar));
        using var output = new MemoryStream();
        new ErofsBuilder().BuildFromTar(nonSeekable, output, options);
        var fromPath = Path.Combine(temp.Path, "from-path.erofs");
        new ErofsBuilder().BuildFromTar(tarPath, fromPath, options);
        new ErofsBuilder().BuildFromTar(tarPath, outputPath, options);

        Assert.Equal(fromStream, fromNonSeekable);
        Assert.Equal(fromStream, output.ToArray());
        Assert.Equal(fromStream, File.ReadAllBytes(fromPath));
        Assert.Equal(fromStream, File.ReadAllBytes(outputPath));
        Assert.NotEqual(new byte[] { 1, 2, 3 }, File.ReadAllBytes(outputPath));
    }

    [Fact]
    public void BuildFromTar_HardDereference_PublishesSeparateInodes()
    {
        var tar = new TarBuilder()
            .AddFile("dir/a.txt", "hello", 420, 0, 0, 1_500_000_000)
            .AddHardlink("hard", "dir/a.txt", 420, 0, 0, 1_500_000_000)
            .Build();
        var options = Options();
        options.HardDereference = true;
        var image = BuildTarBytes(tar, options);
        using var parser = new ErofsParser(image);
        var entries = parser.EnumerateFiles().ToDictionary(entry => entry.Path, StringComparer.Ordinal);
        Assert.NotEqual(entries["dir/a.txt"].Nid, entries["hard"].Nid);
        Assert.Equal(1UL, entries["dir/a.txt"].LinkCount);
        Assert.Equal(1UL, entries["hard"].LinkCount);
        Assert.Equal("hello", Encoding.UTF8.GetString(parser.ReadFileBytes("hard")));
    }

    [Fact]
    public void BuildFromTar_AufsWhiteouts_PreserveAndStripModes()
    {
        var tar = new TarBuilder()
            .AddFile("a", "target", 420, 0, 0, 1_500_000_000)
            .AddFile("d/old", "old", 420, 0, 0, 1_500_000_000)
            .AddWhiteout(".wh.a")
            .AddWhiteout("d/.wh..wh..opq")
            .Build();

        var preserve = Options();
        preserve.AufsWhiteouts = true;
        using (var temp = new TempDirectory())
        using (var manifestStream = new MemoryStream(tar))
        {
            var manifest = ErofsTarSource.Extract(manifestStream, Path.Combine(temp.Path, "tree"), false, true,
                TestContext.Current.CancellationToken, out _);
            Assert.True(manifest["a"].Kind == FileSystemSourceEntryKind.CharacterDevice,
                $"manifest kind={manifest["a"].Kind} mode=0x{manifest["a"].Mode:X4} rdev={manifest["a"].Rdev}");
        }

        var preserveImage = BuildTarBytes(tar, preserve);
        using (var parser = new ErofsParser(preserveImage))
        {
            var entries = parser.EnumerateEntries().ToDictionary(entry => entry.Path, StringComparer.Ordinal);
            Assert.True(entries["a"].IsCharacterDevice, $"mode=0x{entries["a"].Mode:X4} size={entries["a"].Size} paths={string.Join(',', entries.Keys)}");
            Assert.Equal(0u, entries["a"].DeviceId);
            Assert.Equal("old", Encoding.UTF8.GetString(parser.ReadFileBytes("d/old")));
            Assert.True(entries["d"].IsDirectory);
            Assert.Contains(entries["d"].Xattrs!, x => x.Name == "trusted.overlay.opaque"
                && Encoding.UTF8.GetString(x.Value) == "y");
            Assert.Contains(entries["."].Xattrs!, x => x.Name == "trusted.overlay.origin"
                && x.Value.Length == 0);
        }

        var strip = Options();
        strip.AufsWhiteouts = true;
        strip.StripOverlayMetadata = true;
        var stripImage = BuildTarBytes(tar, strip);
        using (var parser = new ErofsParser(stripImage))
        {
            var entries = parser.EnumerateEntries().ToDictionary(entry => entry.Path, StringComparer.Ordinal);
            Assert.False(entries.ContainsKey("a"));
            Assert.Equal("old", Encoding.UTF8.GetString(parser.ReadFileBytes("d/old")));
            Assert.True(entries["d"].IsDirectory);
            Assert.DoesNotContain(entries["d"].Xattrs ?? [], x => x.Name.StartsWith("trusted.overlay.", StringComparison.Ordinal));
            Assert.DoesNotContain(entries["."].Xattrs ?? [], x => x.Name.StartsWith("trusted.overlay.", StringComparison.Ordinal));
        }
    }

    [Fact]
    public void BuildFromTar_CompressedArchive_MatchesPlainImage()
    {
        var tar = new TarBuilder()
            .AddDirectory("d", 493, 0, 0, 1_500_000_000)
            .AddFile("d/file.txt", "compressed payload", 420, 0, 0, 1_500_000_000)
            .Build();
        var options = Options();
        options.Compress = true;
        var plain = BuildTarBytes(tar, options);
        var compressed = CompressionService.Compress(tar, CompressionFormat.Gzip);
        using var output = new MemoryStream();
        new ErofsBuilder().BuildFromTar(new MemoryStream(compressed), output, options);
        Assert.Equal(plain, output.ToArray());
        using var parser = new ErofsParser(output.ToArray());
        Assert.Equal("compressed payload", Encoding.UTF8.GetString(parser.ReadFileBytes("d/file.txt")));
    }

    [Fact]
    public void BuildFromTar_UnsupportedOrMalformedArchive_IsRejected()
    {
        var tar = new TarBuilder()
            .AddFile("a.txt", "hello", 420, 0, 0, 1_500_000_000)
            .Build();
        var corruptChecksum = (byte[])tar.Clone();
        corruptChecksum[0] ^= 0x01;
        Assert.Throws<InvalidDataException>(() => BuildTarBytes(corruptChecksum, Options()));

        var truncated = tar[..(512 + 2)];
        Assert.Throws<InvalidDataException>(() => BuildTarBytes(truncated, Options()));

        var sparseType = new TarBuilder()
            .AddFile("a.txt", "hello", 420, 0, 0, 1_500_000_000, typeFlagOverride: 'S')
            .Build();
        Assert.Throws<InvalidDataException>(() => BuildTarBytes(sparseType, Options()));

        using var temp = new TempDirectory();
        var error = Assert.Throws<FileNotFoundException>(() =>
            new ErofsBuilder().BuildFromTar(Path.Combine(temp.Path, "missing.tar"), Path.Combine(temp.Path, "out.erofs")));
        Assert.Contains("missing.tar", error.Message, StringComparison.Ordinal);
    }

    private sealed class NonSeekableStream(Stream inner) : Stream
    {
        public override bool CanRead => true;
        public override bool CanSeek => false;
        public override bool CanWrite => false;
        public override long Length => throw new NotSupportedException();
        public override long Position
        {
            get => throw new NotSupportedException();
            set => throw new NotSupportedException();
        }

        public override void Flush() => inner.Flush();
        public override int Read(byte[] buffer, int offset, int count) => inner.Read(buffer, offset, count);
        public override long Seek(long offset, SeekOrigin origin) => throw new NotSupportedException();
        public override void SetLength(long value) => throw new NotSupportedException();
        public override void Write(byte[] buffer, int offset, int count) => throw new NotSupportedException();
    }

    private sealed class TarBuilder
    {
        private readonly MemoryStream _output = new();

        public TarBuilder AddFile(string path, string content, int mode, int uid, int gid, long mtime,
            (string Key, string Value)? xattr = null, char? typeFlagOverride = null)
        {
            if (xattr is { } attribute)
            {
                WritePaxRecord($"SCHILY.xattr.{attribute.Key}", attribute.Value);
            }

            if (Encoding.UTF8.GetByteCount(path) > 100)
            {
                WritePaxRecord("path", path);
                WriteHeader("long-name", typeFlagOverride ?? '0', mode, uid, gid, content.Length, mtime, string.Empty, 0, 0, string.Empty);
            }
            else
            {
                WriteHeader(path, typeFlagOverride ?? '0', mode, uid, gid, content.Length, mtime, string.Empty, 0, 0, string.Empty);
            }

            WriteData(Encoding.UTF8.GetBytes(content));
            return this;
        }

        public TarBuilder AddDirectory(string path, int mode, int uid, int gid, long mtime)
        {
            WriteHeader(path, '5', mode, uid, gid, 0, mtime, string.Empty, 0, 0, string.Empty);
            return this;
        }

        public TarBuilder AddSymlink(string path, string target, int mode, int uid, int gid, long mtime)
        {
            WriteHeader(path, '2', mode, uid, gid, 0, mtime, target, 0, 0, string.Empty);
            return this;
        }

        public TarBuilder AddHardlink(string path, string target, int mode, int uid, int gid, long mtime)
        {
            WriteHeader(path, '1', mode, uid, gid, 0, mtime, target, 0, 0, string.Empty);
            return this;
        }

        public TarBuilder AddDevice(string path, char type, int major, int minor, int mode, int uid, int gid, long mtime)
        {
            WriteHeader(path, type, mode, uid, gid, 0, mtime, string.Empty, major, minor, string.Empty);
            return this;
        }

        public TarBuilder AddVolume(string name)
        {
            WriteHeader(name, 'V', 0, 0, 0, 0, 0, string.Empty, 0, 0, string.Empty);
            return this;
        }

        public TarBuilder AddWhiteout(string path)
        {
            WriteHeader(path, '0', 420, 0, 0, 0, 1_500_000_000, string.Empty, 0, 0, string.Empty);
            return this;
        }

        public byte[] Build()
        {
            _output.Write(new byte[1024]);
            return _output.ToArray();
        }

        private void WritePaxRecord(string key, string value)
        {
            var body = $" {key}={value}\n";
            var length = body.Length + 1;
            while (length.ToString(System.Globalization.CultureInfo.InvariantCulture).Length + body.Length != length)
            {
                length = length.ToString(System.Globalization.CultureInfo.InvariantCulture).Length + body.Length;
            }

            var record = length.ToString(System.Globalization.CultureInfo.InvariantCulture) + body;
            var data = Encoding.UTF8.GetBytes(record);
            WriteHeader("PaxHeader", 'x', 420, 0, 0, data.Length, 0, string.Empty, 0, 0, string.Empty);
            WriteData(data);
        }

        private void WriteHeader(string name, char type, int mode, int uid, int gid, long size, long mtime,
            string link, int major, int minor, string prefix)
        {
            var block = new byte[512];
            WriteTextField(block, 0, 100, name);
            WriteOctal(block, 100, 8, mode);
            WriteOctal(block, 108, 8, uid);
            WriteOctal(block, 116, 8, gid);
            WriteOctal(block, 124, 12, size);
            WriteOctal(block, 136, 12, mtime);
            block[156] = (byte)type;
            WriteTextField(block, 157, 100, link);
            Encoding.ASCII.GetBytes("ustar\0").CopyTo(block, 257);
            Encoding.ASCII.GetBytes("00").CopyTo(block, 263);
            WriteOctal(block, 329, 8, major);
            WriteOctal(block, 337, 8, minor);
            WriteTextField(block, 345, 155, prefix);
            for (var i = 148; i < 156; i++)
            {
                block[i] = (byte)' ';
            }

            var checksum = 0;
            foreach (var value in block)
            {
                checksum += value;
            }

            var checksumText = Convert.ToString(checksum, 8).PadLeft(6, '0');
            Encoding.ASCII.GetBytes(checksumText).CopyTo(block, 148);
            block[154] = 0;
            block[155] = (byte)' ';
            _output.Write(block);
        }

        private void WriteData(byte[] data)
        {
            _output.Write(data);
            var padding = (512 - (data.Length % 512)) % 512;
            _output.Write(new byte[padding]);
        }

        private static void WriteTextField(byte[] block, int offset, int length, string text)
        {
            var bytes = Encoding.UTF8.GetBytes(text);
            Array.Copy(bytes, 0, block, offset, Math.Min(bytes.Length, length));
        }

        private static void WriteOctal(byte[] block, int offset, int length, long value)
        {
            var text = Convert.ToString(value, 8).PadLeft(length - 1, '0');
            if (text.Length > length - 1)
            {
                throw new InvalidOperationException("Tar fixture value does not fit the field.");
            }

            Encoding.ASCII.GetBytes(text).CopyTo(block, offset);
            block[offset + length - 1] = 0;
        }
    }
}