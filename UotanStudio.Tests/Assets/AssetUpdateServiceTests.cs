using System.Text;

using UotanStudio.Assets;
using UotanStudio.Compress;
using UotanStudio.Compress.Models.Definitions;
using UotanStudio.Hash.Digests;
using Xunit;

namespace UotanStudio.Tests.Assets;

/// <summary>
/// Drives the automatic update service with an in-memory transport: an unchanged catalog skips frame transfers, a
/// changed catalog commits new state and snapshot only after verified frames, a failed sync keeps the old state and
/// payload, and an older remote version never replaces a newer local one unless forced.
/// <para>用内存传输驱动自动更新服务：目录未变时跳过帧传输，目录变化时只有帧校验通过才提交新状态与快照，同步失败保留旧状态与
/// 旧负载，较旧的远程版本在未强制时不会替换较新的本地版本。</para>
/// </summary>
public sealed class AssetUpdateServiceTests : IDisposable
{
    private readonly string _root;

    private readonly string _payloadDirectory;

    private readonly string _stateDirectory;

    private readonly FakeTransport _transport = new();

    public AssetUpdateServiceTests()
    {
        _root = Path.Combine(Path.GetTempPath(), "UotanStudio.Tests.Assets", Guid.NewGuid().ToString("N"));
        _payloadDirectory = Path.Combine(_root, "payload");
        _stateDirectory = Path.Combine(_root, "state");
        Directory.CreateDirectory(_root);
    }

    public void Dispose()
    {
        if (Directory.Exists(_root))
        {
            Directory.Delete(_root, recursive: true);
        }
    }

    private string StatePath => Path.Combine(_stateDirectory, "state.json");

    private string SnapshotPath => Path.Combine(_stateDirectory, "index.json");

    private string PayloadPath(string bundle, string path) =>
        Path.Combine(_payloadDirectory, bundle.Replace('/', Path.DirectorySeparatorChar), path);

    [Fact]
    public async Task CheckAndUpdate_FirstRun_WritesPayloadStateAndSnapshot()
    {
        var token = TestContext.Current.CancellationToken;
        var payload = Encoding.UTF8.GetBytes("alpha-v1");
        var catalogBytes = Publish("2026.12.03", 1, Declare("alpha.bin", payload));
        _transport.Catalog = catalogBytes;
        var service = new AssetUpdateService(_transport, new AssetSourceOptions());

        var result = await service.CheckAndUpdateAsync(_payloadDirectory, _stateDirectory, token);

        Assert.Equal(AssetUpdateOutcome.Updated, result.Outcome);
        Assert.Null(result.PreviousState);
        Assert.NotNull(result.CurrentState);
        Assert.Equal("2026.12.03", result.CurrentState.SourceVersion);
        Assert.Equal(Sha256.ComputeHexLower(catalogBytes), result.CurrentState.IndexSha256);
        Assert.True(result.Downloaded);
        Assert.Equal(1, result.Synchronization!.Added);
        Assert.Equal(payload, await File.ReadAllBytesAsync(PayloadPath("demo/bundle", "alpha.bin"), token));
        Assert.Equal(catalogBytes, await File.ReadAllBytesAsync(SnapshotPath, token));
        var state = AssetUpdateState.Load(StatePath);
        Assert.NotNull(state);
        Assert.Equal(result.CurrentState.IndexSha256, state.IndexSha256);
        Assert.Equal(1, _transport.FrameRequests);
    }

    [Fact]
    public async Task CheckAndUpdate_CatalogUnchanged_ReturnsUpToDateWithoutDownloadingFrames()
    {
        var token = TestContext.Current.CancellationToken;
        var payload = Encoding.UTF8.GetBytes("alpha-v1");
        _transport.Catalog = Publish("2026.12.03", 1, Declare("alpha.bin", payload));
        var service = new AssetUpdateService(_transport, new AssetSourceOptions());
        var first = await service.CheckAndUpdateAsync(_payloadDirectory, _stateDirectory, token);
        var catalogRequestsBefore = _transport.CatalogRequests;
        var frameRequestsBefore = _transport.FrameRequests;
        var syncedAt = first.CurrentState!.SyncedAt;

        var second = await service.CheckAndUpdateAsync(_payloadDirectory, _stateDirectory, token);

        Assert.Equal(AssetUpdateOutcome.UpToDate, second.Outcome);
        Assert.False(second.Downloaded);
        Assert.Null(second.Synchronization);
        Assert.Equal(first.CurrentState.IndexSha256, second.CurrentState!.IndexSha256);
        Assert.Equal(syncedAt, second.CurrentState.SyncedAt);
        Assert.Equal(frameRequestsBefore, _transport.FrameRequests);
        Assert.Equal(catalogRequestsBefore + 1, _transport.CatalogRequests);
    }

    [Fact]
    public async Task CheckAndUpdate_NewCatalog_UpdatesPayloadAndState()
    {
        var token = TestContext.Current.CancellationToken;
        _transport.Catalog = Publish("2026.12.03", 1, Declare("alpha.bin", Encoding.UTF8.GetBytes("alpha-v1")));
        var service = new AssetUpdateService(_transport, new AssetSourceOptions());
        var first = await service.CheckAndUpdateAsync(_payloadDirectory, _stateDirectory, token);
        var changed = Encoding.UTF8.GetBytes("alpha-v2");
        var changedCatalog = Publish("2026.12.04", 1, Declare("alpha.bin", changed));
        _transport.Catalog = changedCatalog;

        var second = await service.CheckAndUpdateAsync(_payloadDirectory, _stateDirectory, token);

        Assert.Equal(AssetUpdateOutcome.Updated, second.Outcome);
        Assert.Equal(first.CurrentState!.IndexSha256, second.PreviousState!.IndexSha256);
        Assert.Equal(Sha256.ComputeHexLower(changedCatalog), second.CurrentState!.IndexSha256);
        Assert.Equal("2026.12.04", second.CurrentState.SourceVersion);
        Assert.True(second.Downloaded);
        Assert.Equal(1, second.Synchronization!.Updated);
        Assert.Equal(changed, await File.ReadAllBytesAsync(PayloadPath("demo/bundle", "alpha.bin"), token));
        Assert.Equal(changedCatalog, await File.ReadAllBytesAsync(SnapshotPath, token));
        Assert.Equal(2, _transport.FrameRequests);
    }

    [Fact]
    public async Task CheckAndUpdate_SyncFails_KeepsPreviousStateAndPayload()
    {
        var token = TestContext.Current.CancellationToken;
        var original = Encoding.UTF8.GetBytes("alpha-v1");
        var originalCatalog = Publish("2026.12.03", 1, Declare("alpha.bin", original));
        _transport.Catalog = originalCatalog;
        var service = new AssetUpdateService(_transport, new AssetSourceOptions());
        var first = await service.CheckAndUpdateAsync(_payloadDirectory, _stateDirectory, token);
        var recordedState = AssetUpdateState.Load(StatePath);
        var recordedSnapshot = await File.ReadAllBytesAsync(SnapshotPath, token);
        var changed = Encoding.UTF8.GetBytes("alpha-v2");
        var frame = CompressionService.Compress(changed, CompressionFormat.Zstd);
        _transport.Register("demo/bundle", "alpha.bin", frame);
        var mismatched = new AssetTestFile("demo/bundle", "alpha.bin", changed.LongLength,
            Sha256.ComputeHexLower(changed), AssetTestCatalog.Digest("another-frame"),
            "frames/demo/bundle/alpha.bin.zst");
        _transport.Catalog = Publish("2026.12.04", 1, mismatched);

        var error = await Assert.ThrowsAsync<AssetSyncException>(
            () => service.CheckAndUpdateAsync(_payloadDirectory, _stateDirectory, token));

        Assert.Equal(AssetErrorCodes.DigestMismatch, error.ErrorCode);
        var keptState = AssetUpdateState.Load(StatePath);
        Assert.NotNull(keptState);
        Assert.Equal(first.CurrentState!.IndexSha256, keptState.IndexSha256);
        Assert.Equal(recordedState!.SyncedAt, keptState.SyncedAt);
        Assert.Equal(recordedSnapshot, await File.ReadAllBytesAsync(SnapshotPath, token));
        Assert.Equal(original, await File.ReadAllBytesAsync(PayloadPath("demo/bundle", "alpha.bin"), token));
    }

    [Theory]
    [InlineData("2026.12.02", 9)]
    [InlineData("2026.12.03", 1)]
    public async Task CheckAndUpdate_RemoteVersionOlder_ReturnsUpToDateAndKeepsPayload(string remoteVersion,
        int remoteRevision)
    {
        var token = TestContext.Current.CancellationToken;
        var local = Encoding.UTF8.GetBytes("local-v2");
        _transport.Catalog = Publish("2026.12.03", 2, Declare("alpha.bin", local));
        var service = new AssetUpdateService(_transport, new AssetSourceOptions());
        await service.CheckAndUpdateAsync(_payloadDirectory, _stateDirectory, token);
        var frameRequestsBefore = _transport.FrameRequests;
        var remote = Encoding.UTF8.GetBytes("remote-older");
        _transport.Catalog = Publish(remoteVersion, remoteRevision, Declare("alpha.bin", remote));

        var result = await service.CheckAndUpdateAsync(_payloadDirectory, _stateDirectory, token);

        Assert.Equal(AssetUpdateOutcome.UpToDate, result.Outcome);
        Assert.False(result.Downloaded);
        Assert.Null(result.Synchronization);
        Assert.Equal(frameRequestsBefore, _transport.FrameRequests);
        Assert.Equal(local, await File.ReadAllBytesAsync(PayloadPath("demo/bundle", "alpha.bin"), token));
        Assert.Equal("2026.12.03", AssetUpdateState.Load(StatePath)!.SourceVersion);
    }

    [Fact]
    public async Task CheckAndUpdate_ForceDowngrade_ReplacesNewerPayload()
    {
        var token = TestContext.Current.CancellationToken;
        _transport.Catalog = Publish("2026.12.03", 2, Declare("alpha.bin", Encoding.UTF8.GetBytes("local-v2")));
        var service = new AssetUpdateService(_transport, new AssetSourceOptions());
        await service.CheckAndUpdateAsync(_payloadDirectory, _stateDirectory, token);
        var remote = Encoding.UTF8.GetBytes("remote-older");
        _transport.Catalog = Publish("2026.12.02", 9, Declare("alpha.bin", remote));
        var options = new AssetSourceOptions { ForceDowngrade = true };
        var forced = new AssetUpdateService(_transport, options);

        var result = await forced.CheckAndUpdateAsync(_payloadDirectory, _stateDirectory, token);

        Assert.Equal(AssetUpdateOutcome.Updated, result.Outcome);
        Assert.Equal("2026.12.02", result.CurrentState!.SourceVersion);
        Assert.Equal(9, result.CurrentState.SourceRevision);
        Assert.Equal(remote, await File.ReadAllBytesAsync(PayloadPath("demo/bundle", "alpha.bin"), token));
    }

    [Theory]
    [InlineData("not-json")]
    [InlineData("{}")]
    public async Task CheckAndUpdate_BadStateFile_ThrowsInvalidDataExceptionWithoutTransfer(string stateContent)
    {
        var token = TestContext.Current.CancellationToken;
        Directory.CreateDirectory(_stateDirectory);
        await File.WriteAllTextAsync(StatePath, stateContent, token);
        _transport.Catalog = Publish("2026.12.03", 1, Declare("alpha.bin", Encoding.UTF8.GetBytes("alpha-v1")));
        var service = new AssetUpdateService(_transport, new AssetSourceOptions());

        var error = await Assert.ThrowsAsync<InvalidDataException>(
            () => service.CheckAndUpdateAsync(_payloadDirectory, _stateDirectory, token));

        Assert.Equal(AssetErrorCodes.UpdateStateInvalid, AssetSourceErrors.ResolveErrorCode(error, "missing"));
        Assert.Equal(0, _transport.CatalogRequests);
        Assert.Equal(0, _transport.FrameRequests);
        Assert.False(File.Exists(SnapshotPath));
    }

    private AssetTestFile Declare(string path, byte[] payload)
    {
        var frame = CompressionService.Compress(payload, CompressionFormat.Zstd);
        _transport.Register("demo/bundle", path, frame);
        return new AssetTestFile("demo/bundle", path, payload.LongLength, Sha256.ComputeHexLower(payload),
            Sha256.ComputeHexLower(frame), $"frames/demo/bundle/{path}.zst");
    }

    private byte[] Publish(string version, int revision, params AssetTestFile[] files) =>
        Encoding.UTF8.GetBytes(AssetTestCatalog.Build(1, version, revision, files));

    private sealed class FakeTransport : IAssetSourceTransport
    {
        private readonly Dictionary<string, byte[]> _frames = new(StringComparer.Ordinal);

        internal byte[] Catalog { get; set; } = [];

        internal int CatalogRequests { get; private set; }

        internal int FrameRequests { get; private set; }

        public string? UsedHost => "fake.local";

        internal void Register(string bundle, string path, byte[] frame) => _frames[bundle + "/" + path] = frame;

        public Task<byte[]> GetCatalogAsync(AssetSourceOptions options, CancellationToken cancellationToken)
        {
            ArgumentNullException.ThrowIfNull(options);
            cancellationToken.ThrowIfCancellationRequested();
            CatalogRequests++;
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