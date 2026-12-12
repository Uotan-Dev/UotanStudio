using System.Text;
using System.Text.Json;

using UotanStudio.Assets;
using UotanStudio.Compress;
using UotanStudio.Compress.Models.Definitions;
using UotanStudio.Hash.Digests;
using Xunit;

namespace UotanStudio.Tests.Assets;

/// <summary>
/// Drives the synchronization service with an in-memory transport: a valid catalog lands verified files, every contract
/// violation is rejected with its stable code, and a failed frame never replaces an existing destination.
/// <para>用内存传输驱动同步服务：合法目录落地已校验文件，每种契约违规都以稳定错误码拒绝，失败的帧绝不替换既有目标。</para>
/// </summary>
public sealed class AssetSyncServiceTests : IDisposable
{
    private readonly string _root;

    private readonly string _target;

    public AssetSyncServiceTests()
    {
        _root = Path.Combine(Path.GetTempPath(), "UotanStudio.Tests.Assets", Guid.NewGuid().ToString("N"));
        _target = Path.Combine(_root, "target");
        Directory.CreateDirectory(_root);
    }

    public void Dispose()
    {
        if (Directory.Exists(_root))
        {
            Directory.Delete(_root, recursive: true);
        }
    }

    [Fact]
    public async Task Synchronize_ValidCatalogAndFrames_WritesVerifiedFilesAndReportsCounts()
    {
        var token = TestContext.Current.CancellationToken;
        var transport = new FakeTransport();
        var alpha = Encoding.UTF8.GetBytes("alpha-payload");
        var beta = Encoding.UTF8.GetBytes("beta-payload");
        var gamma = Encoding.UTF8.GetBytes("gamma-payload");
        FileSpec[] files =
        [
            Declare("demo/bundle", "alpha.bin", alpha, transport),
            Declare("demo/bundle", "beta.bin", beta, transport),
            Declare("other", "gamma.bin", gamma, transport),
        ];
        transport.Catalog = Encoding.UTF8.GetBytes(BuildCatalog(1, "2026.12.03", 1, files));
        var service = new AssetSyncService(transport, new AssetSourceOptions());

        var report = await service.SynchronizeAsync(_target, cancellationToken: token);

        Assert.Equal("2026.12.03", report.SourceVersion);
        Assert.Equal(1, report.SourceRevision);
        Assert.Empty(report.RequestedBundles);
        Assert.Equal(3, report.Added);
        Assert.Equal(0, report.Updated);
        Assert.Equal(0, report.Unchanged);
        Assert.Equal(0, report.Skipped);
        Assert.Equal(alpha.LongLength + beta.LongLength + gamma.LongLength, report.TotalBytes);
        Assert.Equal("fake.local", report.UsedHost);
        Assert.True(report.Duration > TimeSpan.Zero);
        Assert.Equal(alpha, await File.ReadAllBytesAsync(Path.Combine(_target, "demo", "bundle", "alpha.bin"), token));
        Assert.Equal(beta, await File.ReadAllBytesAsync(Path.Combine(_target, "demo", "bundle", "beta.bin"), token));
        Assert.Equal(gamma, await File.ReadAllBytesAsync(Path.Combine(_target, "other", "gamma.bin"), token));
        Assert.Empty(Directory.GetFiles(_target, "*.tmp-*", SearchOption.AllDirectories));
    }

    [Fact]
    public async Task Synchronize_CalledTwice_SecondRunReportsUnchangedWithoutRefetchingFrames()
    {
        var token = TestContext.Current.CancellationToken;
        var transport = new FakeTransport();
        var payload = Encoding.UTF8.GetBytes("alpha-payload");
        transport.Catalog = Encoding.UTF8.GetBytes(BuildCatalog(1, "2026.12.03", 1,
            Declare("demo/bundle", "alpha.bin", payload, transport)));
        var service = new AssetSyncService(transport, new AssetSourceOptions());

        var first = await service.SynchronizeAsync(_target, cancellationToken: token);
        var requestsAfterFirst = transport.FrameRequests;
        var second = await service.SynchronizeAsync(_target, cancellationToken: token);

        Assert.Equal(1, first.Added);
        Assert.Equal(1, requestsAfterFirst);
        Assert.Equal(0, second.Added);
        Assert.Equal(0, second.Updated);
        Assert.Equal(1, second.Unchanged);
        Assert.Equal(requestsAfterFirst, transport.FrameRequests);
        Assert.Equal(payload, await File.ReadAllBytesAsync(Path.Combine(_target, "demo", "bundle", "alpha.bin"), token));
    }

    [Theory]
    [InlineData(0)]
    [InlineData(2)]
    public async Task Synchronize_UnsupportedSchemaVersion_ThrowsSchemaUnsupported(int schemaVersion)
    {
        var token = TestContext.Current.CancellationToken;
        var transport = new FakeTransport();
        var payload = Encoding.UTF8.GetBytes("alpha-payload");
        transport.Catalog = Encoding.UTF8.GetBytes(BuildCatalog(schemaVersion, "2026.12.03", 1,
            Declare("demo/bundle", "alpha.bin", payload, transport)));
        var service = new AssetSyncService(transport, new AssetSourceOptions());

        var error = await Assert.ThrowsAsync<AssetSyncException>(
            () => service.SynchronizeAsync(_target, cancellationToken: token));

        Assert.Equal(AssetErrorCodes.SchemaUnsupported, error.ErrorCode);
        Assert.Equal(0, transport.FrameRequests);
        Assert.False(Directory.Exists(_target));
    }

    [Fact]
    public async Task Synchronize_ExpectedSourceVersionDiffers_ThrowsVersionMismatch()
    {
        var token = TestContext.Current.CancellationToken;
        var transport = new FakeTransport();
        var payload = Encoding.UTF8.GetBytes("alpha-payload");
        transport.Catalog = Encoding.UTF8.GetBytes(BuildCatalog(1, "2026.12.03", 1,
            Declare("demo/bundle", "alpha.bin", payload, transport)));
        var options = new AssetSourceOptions { ExpectedSourceVersion = "2026.12.04", ExpectedSourceRevision = 1 };
        var service = new AssetSyncService(transport, options);

        var error = await Assert.ThrowsAsync<AssetSyncException>(
            () => service.SynchronizeAsync(_target, cancellationToken: token));

        Assert.Equal(AssetErrorCodes.VersionMismatch, error.ErrorCode);
        Assert.Equal(0, transport.FrameRequests);
        Assert.False(Directory.Exists(_target));
    }

    [Fact]
    public async Task Synchronize_ExpectedSourceRevisionDiffers_ThrowsVersionMismatch()
    {
        var token = TestContext.Current.CancellationToken;
        var transport = new FakeTransport();
        var payload = Encoding.UTF8.GetBytes("alpha-payload");
        transport.Catalog = Encoding.UTF8.GetBytes(BuildCatalog(1, "2026.12.03", 2,
            Declare("demo/bundle", "alpha.bin", payload, transport)));
        var options = new AssetSourceOptions { ExpectedSourceRevision = 1 };
        var service = new AssetSyncService(transport, options);

        var error = await Assert.ThrowsAsync<AssetSyncException>(
            () => service.SynchronizeAsync(_target, cancellationToken: token));

        Assert.Equal(AssetErrorCodes.VersionMismatch, error.ErrorCode);
        Assert.Equal(0, transport.FrameRequests);
    }

    [Fact]
    public void Parse_DuplicateBundleAndPath_ThrowsInvalidDataWithCatalogInvalidCode()
    {
        var file = new FileSpec("demo/bundle", "alpha.bin", 16, Digest("alpha"), Digest("frame"), "frames/demo/bundle/alpha.bin.zst");
        var json = BuildCatalog(1, "2026.12.03", 1, [file, file]);

        var error = Assert.Throws<InvalidDataException>(() => AssetSourceCatalog.Parse(json));

        Assert.Equal(AssetErrorCodes.CatalogInvalid, AssetSourceErrors.ResolveErrorCode(error, "missing"));
        Assert.Contains("重复声明", error.Message, StringComparison.Ordinal);
    }

    [Theory]
    [InlineData("frames/../escape.zst")]
    [InlineData("frames/..\\escape.zst")]
    [InlineData("frames/C:/escape.zst")]
    [InlineData("frames//escape.zst")]
    [InlineData("/etc/passwd")]
    public void Parse_UnsafeFramePath_ThrowsInvalidDataWithPathRejectedCode(string framePath)
    {
        var file = new FileSpec("demo/bundle", "alpha.bin", 16, Digest("alpha"), Digest("frame"), framePath);
        var json = BuildCatalog(1, "2026.12.03", 1, file);

        var error = Assert.Throws<InvalidDataException>(() => AssetSourceCatalog.Parse(json));

        Assert.Equal(AssetErrorCodes.PathRejected, AssetSourceErrors.ResolveErrorCode(error, "missing"));
    }

    [Fact]
    public void Parse_ValidCatalog_FlattensBundlesAndKeepsEntryFields()
    {
        var file = new FileSpec("delivery", "update-binary-arm64", 12, Digest("driver"), Digest("frame"),
            "frames/delivery/update-binary-arm64.zst", "generated");
        var json = BuildCatalog(1, "2026.12.03", 7, file);

        var catalog = AssetSourceCatalog.Parse(Encoding.UTF8.GetBytes(json));

        Assert.Equal(1, catalog.SchemaVersion);
        Assert.Equal("2026.12.03", catalog.SourceVersion);
        Assert.Equal(7, catalog.SourceRevision);
        Assert.Equal("pending", catalog.SourceCommit);
        var entry = Assert.Single(catalog.Entries);
        Assert.Equal("delivery", entry.Bundle);
        Assert.Equal("update-binary-arm64", entry.Path);
        Assert.Equal("frames/delivery/update-binary-arm64.zst", entry.FramePath);
        Assert.Equal(AssetEncoding.Zstd, entry.Encoding);
        Assert.Equal("generated", entry.Origin);
        Assert.Equal(12L, entry.UncompressedLength);
        Assert.Equal(Digest("driver"), entry.Sha256);
        Assert.Equal(Digest("frame"), entry.FrameSha256);
    }

    [Fact]
    public async Task Synchronize_FrameDigestDiffers_ThrowsDigestMismatchAndLeavesExistingFileUntouched()
    {
        var token = TestContext.Current.CancellationToken;
        var transport = new FakeTransport();
        var payload = Encoding.UTF8.GetBytes("alpha-payload");
        var frame = CompressionService.Compress(payload, CompressionFormat.Zstd);
        transport.Register("demo/bundle", "alpha.bin", frame);
        var declared = new FileSpec("demo/bundle", "alpha.bin", payload.LongLength, Sha256.ComputeHexLower(payload),
            Digest("another-frame"), "frames/demo/bundle/alpha.bin.zst");
        transport.Catalog = Encoding.UTF8.GetBytes(BuildCatalog(1, "2026.12.03", 1, declared));
        var existingDirectory = Path.Combine(_target, "demo", "bundle");
        Directory.CreateDirectory(existingDirectory);
        var existingPath = Path.Combine(existingDirectory, "alpha.bin");
        var keep = Encoding.UTF8.GetBytes("keep-me");
        await File.WriteAllBytesAsync(existingPath, keep, token);
        var service = new AssetSyncService(transport, new AssetSourceOptions());

        var error = await Assert.ThrowsAsync<AssetSyncException>(
            () => service.SynchronizeAsync(_target, cancellationToken: token));

        Assert.Equal(AssetErrorCodes.DigestMismatch, error.ErrorCode);
        Assert.Equal(keep, await File.ReadAllBytesAsync(existingPath, token));
        Assert.Empty(Directory.GetFiles(existingDirectory, "*.tmp-*", SearchOption.TopDirectoryOnly));
    }

    [Fact]
    public async Task Synchronize_FrameDecodesToMoreThanDeclaredLength_ThrowsLengthMismatch()
    {
        var token = TestContext.Current.CancellationToken;
        var transport = new FakeTransport();
        var payload = Encoding.UTF8.GetBytes("alpha-payload");
        var frame = CompressionService.Compress(payload, CompressionFormat.Zstd);
        transport.Register("demo/bundle", "alpha.bin", frame);
        var declared = new FileSpec("demo/bundle", "alpha.bin", payload.LongLength - 3,
            Sha256.ComputeHexLower(payload), Sha256.ComputeHexLower(frame), "frames/demo/bundle/alpha.bin.zst");
        transport.Catalog = Encoding.UTF8.GetBytes(BuildCatalog(1, "2026.12.03", 1, declared));
        var service = new AssetSyncService(transport, new AssetSourceOptions());

        var error = await Assert.ThrowsAsync<AssetSyncException>(
            () => service.SynchronizeAsync(_target, cancellationToken: token));

        Assert.Equal(AssetErrorCodes.LengthMismatch, error.ErrorCode);
        Assert.False(File.Exists(Path.Combine(_target, "demo", "bundle", "alpha.bin")));
        Assert.Empty(Directory.GetFiles(_target, "*.tmp-*", SearchOption.AllDirectories));
    }

    [Fact]
    public async Task Synchronize_FrameDecodesToFewerThanDeclaredLength_ThrowsLengthMismatch()
    {
        var token = TestContext.Current.CancellationToken;
        var transport = new FakeTransport();
        var payload = Encoding.UTF8.GetBytes("alpha-payload");
        var frame = CompressionService.Compress(payload, CompressionFormat.Zstd);
        transport.Register("demo/bundle", "alpha.bin", frame);
        var declared = new FileSpec("demo/bundle", "alpha.bin", payload.LongLength + 5,
            Sha256.ComputeHexLower(payload), Sha256.ComputeHexLower(frame), "frames/demo/bundle/alpha.bin.zst");
        transport.Catalog = Encoding.UTF8.GetBytes(BuildCatalog(1, "2026.12.03", 1, declared));
        var service = new AssetSyncService(transport, new AssetSourceOptions());

        var error = await Assert.ThrowsAsync<AssetSyncException>(
            () => service.SynchronizeAsync(_target, cancellationToken: token));

        Assert.Equal(AssetErrorCodes.LengthMismatch, error.ErrorCode);
        Assert.False(File.Exists(Path.Combine(_target, "demo", "bundle", "alpha.bin")));
        Assert.Empty(Directory.GetFiles(_target, "*.tmp-*", SearchOption.AllDirectories));
    }

    [Fact]
    public async Task Synchronize_BundleFilter_WritesRequestedBundleAndReportsSkippedEntries()
    {
        var token = TestContext.Current.CancellationToken;
        var transport = new FakeTransport();
        var alpha = Encoding.UTF8.GetBytes("alpha-payload");
        var gamma = Encoding.UTF8.GetBytes("gamma-payload");
        transport.Catalog = Encoding.UTF8.GetBytes(BuildCatalog(1, "2026.12.03", 1,
            Declare("demo/bundle", "alpha.bin", alpha, transport),
            Declare("other", "gamma.bin", gamma, transport)));
        var service = new AssetSyncService(transport, new AssetSourceOptions());

        var report = await service.SynchronizeAsync(_target, [" demo/bundle "], token);

        Assert.Equal(["demo/bundle"], report.RequestedBundles.ToArray());
        Assert.Equal(1, report.Added);
        Assert.Equal(1, report.Skipped);
        Assert.Equal(alpha, await File.ReadAllBytesAsync(Path.Combine(_target, "demo", "bundle", "alpha.bin"), token));
        Assert.False(File.Exists(Path.Combine(_target, "other", "gamma.bin")));
        Assert.Equal(1, transport.FrameRequests);
    }

    private static string Digest(string seed) => Sha256.ComputeHexLower(Encoding.UTF8.GetBytes(seed));

    private static string EncodeJson(string value) => JsonEncodedText.Encode(value).ToString();

    private static FileSpec Declare(string bundle, string path, byte[] payload, FakeTransport transport)
    {
        var frame = CompressionService.Compress(payload, CompressionFormat.Zstd);
        transport.Register(bundle, path, frame);
        return new FileSpec(bundle, path, payload.LongLength, Sha256.ComputeHexLower(payload),
            Sha256.ComputeHexLower(frame), $"frames/{bundle}/{path}.zst");
    }

    private static string BuildCatalog(int schemaVersion, string sourceVersion, int sourceRevision, params FileSpec[] files)
    {
        var builder = new StringBuilder();
        builder.Append("{\"schemaVersion\":").Append(schemaVersion)
            .Append(",\"sourceVersion\":\"").Append(EncodeJson(sourceVersion))
            .Append("\",\"sourceRevision\":").Append(sourceRevision)
            .Append(",\"sourceCommit\":\"pending\",\"bundles\":[");
        var firstBundle = true;
        foreach (var group in files.GroupBy(static file => file.Bundle, StringComparer.Ordinal))
        {
            if (!firstBundle)
            {
                builder.Append(',');
            }

            firstBundle = false;
            builder.Append("{\"bundle\":\"").Append(EncodeJson(group.Key)).Append("\",\"files\":[");
            var firstFile = true;
            foreach (var file in group)
            {
                if (!firstFile)
                {
                    builder.Append(',');
                }

                firstFile = false;
                builder.Append("{\"path\":\"").Append(EncodeJson(file.Path))
                    .Append("\",\"framePath\":\"").Append(EncodeJson(file.FramePath))
                    .Append("\",\"encoding\":\"zstd\",\"origin\":\"").Append(EncodeJson(file.Origin))
                    .Append("\",\"uncompressedLength\":").Append(file.Length)
                    .Append(",\"sha256\":\"").Append(file.Sha256)
                    .Append("\",\"frameSha256\":\"").Append(file.FrameSha256)
                    .Append("\",\"license\":\"test\"}");
            }

            builder.Append("]}");
        }

        builder.Append("]}");
        return builder.ToString();
    }

    private sealed record FileSpec(string Bundle, string Path, long Length, string Sha256, string FrameSha256,
        string FramePath, string Origin = "source");

    private sealed class FakeTransport : IAssetSourceTransport
    {
        private readonly Dictionary<string, byte[]> _frames = new(StringComparer.Ordinal);

        internal byte[] Catalog { get; set; } = [];

        internal int FrameRequests { get; private set; }

        public string? UsedHost => "fake.local";

        internal void Register(string bundle, string path, byte[] frame) => _frames[bundle + "/" + path] = frame;

        public Task<byte[]> GetCatalogAsync(AssetSourceOptions options, CancellationToken cancellationToken)
        {
            ArgumentNullException.ThrowIfNull(options);
            cancellationToken.ThrowIfCancellationRequested();
            return Task.FromResult(Catalog);
        }

        public Task<byte[]> GetFrameAsync(AssetSourceOptions options, AssetSourceEntry entry,
            CancellationToken cancellationToken)
        {
            ArgumentNullException.ThrowIfNull(options);
            ArgumentNullException.ThrowIfNull(entry);
            cancellationToken.ThrowIfCancellationRequested();
            FrameRequests++;
            if (!_frames.TryGetValue(entry.Bundle + "/" + entry.Path, out var frame))
            {
                throw new AssetSyncException(AssetErrorCodes.FrameMissing,
                    $"The fake source has no frame for '{entry.Bundle}/{entry.Path}'.");
            }

            return Task.FromResult(frame);
        }
    }
}