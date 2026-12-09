using System.Text;
using UotanStudio.Assets;
using UotanStudio.Hash.Digests;
using Xunit;

namespace UotanStudio.Tests.Assets;

[CollectionDefinition("Asset overlay", DisableParallelization = true)]
public sealed class AssetOverlayCollection;

/// <summary>
/// Exercises the runtime overlay and its integration with <see cref="AssetStore"/>: a committed state and snapshot expose
/// verified entries, reads validate length and digest before returning bytes, covered pairs win over the bundle's pack
/// frame, uncovered pairs fall back, and a corrupt overlay file fails loudly instead of silently using the pack frame.
/// <para>覆盖运行期覆盖层及其与 <see cref="AssetStore"/> 的集成：已提交的状态与快照暴露已校验条目，读取在返回字节前校验
/// 长度与摘要，被覆盖的组合优先于资源包帧，未覆盖的组合回落，损坏的覆盖文件必须报错而不是静默使用资源包帧。</para>
/// </summary>
[Collection("Asset overlay")]
public sealed class AssetOverlayTests : IDisposable
{
    private const string BundleKey = "demo/bundle";

    private const string Header = "# <bundle>\t<path>\t<length>\t<sha256>\t<encoding>\t<origin>";

    private readonly string _root;

    public AssetOverlayTests()
    {
        _root = Path.Combine(Path.GetTempPath(), "UotanStudio.Tests.Assets", Guid.NewGuid().ToString("N"));
        Directory.CreateDirectory(_root);
        AssetStore.SetOverlay(null);
    }

    public void Dispose()
    {
        AssetStore.SetOverlay(null);
        if (Directory.Exists(_root))
        {
            Directory.Delete(_root, recursive: true);
        }
    }

    [Fact]
    public void Load_MissingState_ReturnsNull()
    {
        var payloadDirectory = Path.Combine(_root, "payload");
        var stateDirectory = Path.Combine(_root, "state");
        Directory.CreateDirectory(payloadDirectory);
        Directory.CreateDirectory(stateDirectory);

        Assert.Null(AssetOverlay.Load(payloadDirectory, stateDirectory));
    }

    [Fact]
    public void Load_MatchingStateAndSnapshot_ReturnsSortedEntries()
    {
        var payload = Encoding.UTF8.GetBytes("overlay-alpha");
        var (payloadDirectory, stateDirectory) = WriteOverlay("2026.12.03", 1,
            new OverlayFile(BundleKey, "alpha.bin", payload));

        var overlay = AssetOverlay.Load(payloadDirectory, stateDirectory);

        Assert.NotNull(overlay);
        Assert.Equal("2026.12.03", overlay.State.SourceVersion);
        var entry = Assert.Single(overlay.Entries);
        Assert.Equal(BundleKey, entry.Bundle);
        Assert.Equal("alpha.bin", entry.Path);
        Assert.Equal(payload.LongLength, entry.Length);
        Assert.Equal(Sha256.ComputeHexLower(payload), entry.Sha256);
        Assert.Equal(Path.Combine(payloadDirectory, "demo", "bundle", "alpha.bin"), entry.LocalPath);
    }

    [Fact]
    public void Load_CorruptState_ThrowsInvalidDataException()
    {
        var (payloadDirectory, stateDirectory) = WriteOverlay("2026.12.03", 1,
            new OverlayFile(BundleKey, "alpha.bin", Encoding.UTF8.GetBytes("overlay-alpha")));
        File.WriteAllText(Path.Combine(stateDirectory, "state.json"), "not-json");

        var error = Assert.Throws<InvalidDataException>(() => AssetOverlay.Load(payloadDirectory, stateDirectory));

        Assert.Equal(AssetErrorCodes.UpdateStateInvalid, AssetSourceErrors.ResolveErrorCode(error, "missing"));
    }

    [Fact]
    public void Load_SnapshotDigestMismatch_ReturnsNull()
    {
        var (payloadDirectory, stateDirectory) = WriteOverlay("2026.12.03", 1,
            new OverlayFile(BundleKey, "alpha.bin", Encoding.UTF8.GetBytes("overlay-alpha")));
        var snapshotPath = Path.Combine(stateDirectory, "index.json");
        byte[] snapshot = [.. File.ReadAllBytes(snapshotPath), (byte)' '];
        File.WriteAllBytes(snapshotPath, snapshot);

        Assert.Null(AssetOverlay.Load(payloadDirectory, stateDirectory));
    }

    [Fact]
    public void Load_SnapshotVersionDiffers_ReturnsNull()
    {
        var payload = Encoding.UTF8.GetBytes("overlay-alpha");
        var (payloadDirectory, stateDirectory) = WriteOverlay("2026.12.03", 1,
            new OverlayFile(BundleKey, "alpha.bin", payload));
        var snapshot = Encoding.UTF8.GetBytes(AssetTestCatalog.Build(1, "2026.12.04", 1,
            new AssetTestFile(BundleKey, "alpha.bin", payload.LongLength, Sha256.ComputeHexLower(payload),
                AssetTestCatalog.Digest("alpha-frame"), $"frames/{BundleKey}/alpha.bin.zst")));
        File.WriteAllBytes(Path.Combine(stateDirectory, "index.json"), snapshot);
        AssetUpdateState.Save(Path.Combine(stateDirectory, "state.json"), new AssetUpdateState
        {
            SourceVersion = "2026.12.03",
            SourceRevision = 1,
            SourceCommit = "pending",
            IndexSha256 = Sha256.ComputeHexLower(snapshot),
            SyncedAt = DateTimeOffset.UtcNow,
        });

        Assert.Null(AssetOverlay.Load(payloadDirectory, stateDirectory));
    }

    [Fact]
    public void TryRead_CoveredEntry_ReturnsVerifiedPayload()
    {
        var payload = Encoding.UTF8.GetBytes("overlay-alpha");
        var (payloadDirectory, stateDirectory) = WriteOverlay("2026.12.03", 1,
            new OverlayFile(BundleKey, "alpha.bin", payload));
        var overlay = AssetOverlay.Load(payloadDirectory, stateDirectory);

        var found = overlay!.TryRead(BundleKey, "alpha.bin", out var bytes);

        Assert.True(found);
        Assert.Equal(payload, bytes);
    }

    [Fact]
    public void TryRead_UncoveredPair_ReturnsFalse()
    {
        var (payloadDirectory, stateDirectory) = WriteOverlay("2026.12.03", 1,
            new OverlayFile(BundleKey, "alpha.bin", Encoding.UTF8.GetBytes("overlay-alpha")));
        var overlay = AssetOverlay.Load(payloadDirectory, stateDirectory);

        var found = overlay!.TryRead("other", "missing.bin", out var bytes);

        Assert.False(found);
        Assert.Empty(bytes);
    }

    [Fact]
    public void TryRead_CorruptPayload_ThrowsInvalidDataException()
    {
        var payload = Encoding.UTF8.GetBytes("overlay-alpha");
        var (payloadDirectory, stateDirectory) = WriteOverlay("2026.12.03", 1,
            new OverlayFile(BundleKey, "alpha.bin", payload));
        var overlay = AssetOverlay.Load(payloadDirectory, stateDirectory);
        File.WriteAllBytes(Path.Combine(payloadDirectory, "demo", "bundle", "alpha.bin"),
            Encoding.UTF8.GetBytes("corrupted-payload"));

        var error = Assert.Throws<InvalidDataException>(() => overlay!.TryRead(BundleKey, "alpha.bin", out _));

        Assert.Equal(AssetErrorCodes.OverlayPayloadInvalid, AssetSourceErrors.ResolveErrorCode(error, "missing"));
    }

    [Fact]
    public void TryRead_MissingPayload_ThrowsInvalidDataException()
    {
        var (payloadDirectory, stateDirectory) = WriteOverlay("2026.12.03", 1,
            new OverlayFile(BundleKey, "alpha.bin", Encoding.UTF8.GetBytes("overlay-alpha")));
        var overlay = AssetOverlay.Load(payloadDirectory, stateDirectory);
        File.Delete(Path.Combine(payloadDirectory, "demo", "bundle", "alpha.bin"));

        var error = Assert.Throws<InvalidDataException>(() => overlay!.TryRead(BundleKey, "alpha.bin", out _));

        Assert.Equal(AssetErrorCodes.OverlayPayloadInvalid, AssetSourceErrors.ResolveErrorCode(error, "missing"));
    }

    [Fact]
    public void AssetStoreSetOverlay_CoveredEntry_ReturnsOverlayPayload()
    {
        var entry = AssetCatalog.MiSans[AssetNames.Fonts.Variable];
        var payload = Encoding.UTF8.GetBytes("overlay-font");
        var (payloadDirectory, stateDirectory) = WriteOverlay("2026.12.03", 1,
            new OverlayFile(entry.Bundle, entry.Path, payload));
        var overlay = AssetOverlay.Load(payloadDirectory, stateDirectory);
        Assert.NotNull(overlay);

        AssetStore.SetOverlay(overlay);

        Assert.Equal(payload, AssetStore.Read(entry));
        Assert.Equal(payload, AssetStore.Read(AssetCatalog.MiSans, entry.Path));
    }

    [Fact]
    public void AssetStoreSetOverlay_UncoveredEntry_FallsBackToEmbeddedPackFrame()
    {
        var entry = AssetCatalog.MiSans[AssetNames.Fonts.Variable];
        var embedded = AssetStore.Read(entry);
        var (payloadDirectory, stateDirectory) = WriteOverlay("2026.12.03", 1,
            new OverlayFile("other/bundle", "unrelated.bin", Encoding.UTF8.GetBytes("unrelated")));
        var overlay = AssetOverlay.Load(payloadDirectory, stateDirectory);
        Assert.NotNull(overlay);

        AssetStore.SetOverlay(overlay);

        Assert.Equal(embedded, AssetStore.Read(entry));
        Assert.Equal(embedded, AssetStore.Read(AssetCatalog.MiSans, entry.Path));
    }

    [Fact]
    public void AssetStoreSetOverlay_CorruptCoveredEntry_ThrowsInsteadOfFallingBack()
    {
        var entry = AssetCatalog.MiSans[AssetNames.Fonts.Variable];
        var (payloadDirectory, stateDirectory) = WriteOverlay("2026.12.03", 1,
            new OverlayFile(entry.Bundle, entry.Path, Encoding.UTF8.GetBytes("overlay-font")));
        var overlay = AssetOverlay.Load(payloadDirectory, stateDirectory);
        File.WriteAllBytes(Path.Combine(payloadDirectory, "fonts", "misans", entry.Path),
            Encoding.UTF8.GetBytes("corrupted-overlay-font"));
        AssetStore.SetOverlay(overlay);

        var error = Assert.Throws<InvalidDataException>(() => AssetStore.Read(entry));

        Assert.Equal(AssetErrorCodes.OverlayPayloadInvalid, AssetSourceErrors.ResolveErrorCode(error, "missing"));
    }

    [Fact]
    public async Task AssetStoreSetOverlay_CorruptCoveredEntry_ThrowsAsyncInsteadOfFallingBack()
    {
        var entry = AssetCatalog.MiSans[AssetNames.Fonts.Variable];
        var (payloadDirectory, stateDirectory) = WriteOverlay("2026.12.03", 1,
            new OverlayFile(entry.Bundle, entry.Path, Encoding.UTF8.GetBytes("overlay-font")));
        var overlay = AssetOverlay.Load(payloadDirectory, stateDirectory);
        File.WriteAllBytes(Path.Combine(payloadDirectory, "fonts", "misans", entry.Path),
            Encoding.UTF8.GetBytes("corrupted-overlay-font"));
        AssetStore.SetOverlay(overlay);

        var error = await Assert.ThrowsAsync<InvalidDataException>(
            () => Task.FromResult(AssetStore.Read(entry)));

        Assert.Equal(AssetErrorCodes.OverlayPayloadInvalid, AssetSourceErrors.ResolveErrorCode(error, "missing"));
    }

    [Fact]
    public void MaterializeAndExtract_OverlayOverridesEmbeddedAndAddsNewEntries()
    {
        var token = TestContext.Current.CancellationToken;
        var bundle = AssetPackTestHarness.BuildBundle(BundleKey, ("alpha.bin", "embedded-alpha"), ("beta.bin", "embedded-beta"));
        var source = new RecordingPayloadSource();
        source.Register(AssetPackTestHarness.FrameResourceName(BundleKey),
            AssetPackTestHarness.BuildFrame(("alpha.bin", "embedded-alpha"), ("beta.bin", "embedded-beta")));
        var store = CreateStore(source, bundle);
        var overlayAlpha = Encoding.UTF8.GetBytes("overlay-alpha");
        var overlayGamma = Encoding.UTF8.GetBytes("overlay-gamma");
        var (payloadDirectory, stateDirectory) = WriteOverlay("2026.12.03", 1,
            new OverlayFile(BundleKey, "alpha.bin", overlayAlpha),
            new OverlayFile(BundleKey, "gamma.bin", overlayGamma));
        var overlay = AssetOverlay.Load(payloadDirectory, stateDirectory);
        Assert.NotNull(overlay);

        var directory = store.Materialize(bundle, token, overlay);

        Assert.Equal(overlayAlpha, File.ReadAllBytes(Path.Combine(directory, "alpha.bin")));
        Assert.Equal("embedded-beta", File.ReadAllText(Path.Combine(directory, "beta.bin")));
        Assert.Equal(overlayGamma, File.ReadAllBytes(Path.Combine(directory, "gamma.bin")));
        var destination = Path.Combine(_root, "extract");
        Directory.CreateDirectory(destination);
        var names = store.Extract(bundle, destination, token, overlay);
        Assert.Equal(["alpha.bin", "beta.bin", "gamma.bin"], names.ToArray());
        Assert.Equal(overlayAlpha, File.ReadAllBytes(Path.Combine(destination, "alpha.bin")));
        Assert.Equal("embedded-beta", File.ReadAllText(Path.Combine(destination, "beta.bin")));
        Assert.Equal(overlayGamma, File.ReadAllBytes(Path.Combine(destination, "gamma.bin")));
    }

    [Fact]
    public void Materialize_BundleAbsentFromBuildButCoveredByOverlay_WritesOverlayFiles()
    {
        var token = TestContext.Current.CancellationToken;
        var bundle = AssetBundle.Empty(AssetNames.Bundles.Mirroring);
        var payload = Encoding.UTF8.GetBytes("overlay-server");
        var (payloadDirectory, stateDirectory) = WriteOverlay("2026.12.03", 1,
            new OverlayFile(AssetNames.Bundles.Mirroring, AssetNames.Mirroring.ServerJar, payload));
        var overlay = AssetOverlay.Load(payloadDirectory, stateDirectory);
        Assert.NotNull(overlay);
        var store = new AssetStoreInstance(new Dictionary<string, AssetBundle>(StringComparer.Ordinal),
            new RecordingPayloadSource(), Path.Combine(_root, "cache"));

        var directory = store.Materialize(bundle, token, overlay);

        Assert.Equal(payload, File.ReadAllBytes(Path.Combine(directory, AssetNames.Mirroring.ServerJar)));
    }

    private (string PayloadDirectory, string StateDirectory) WriteOverlay(string version, int revision,
        params OverlayFile[] files)
    {
        var payloadDirectory = Path.Combine(_root, "payload-" + Guid.NewGuid().ToString("N"));
        var stateDirectory = Path.Combine(_root, "state-" + Guid.NewGuid().ToString("N"));
        Directory.CreateDirectory(payloadDirectory);
        Directory.CreateDirectory(stateDirectory);
        var specs = new List<AssetTestFile>();
        foreach (var file in files)
        {
            var localPath = Path.Combine(payloadDirectory, file.Bundle.Replace('/', Path.DirectorySeparatorChar),
                file.Path);
            Directory.CreateDirectory(Path.GetDirectoryName(localPath)!);
            File.WriteAllBytes(localPath, file.Payload);
            specs.Add(new AssetTestFile(file.Bundle, file.Path, file.Payload.LongLength,
                Sha256.ComputeHexLower(file.Payload), AssetTestCatalog.Digest(file.Path + "-frame"),
                $"frames/{file.Bundle}/{file.Path}.zst"));
        }

        var snapshot = Encoding.UTF8.GetBytes(AssetTestCatalog.Build(1, version, revision, [.. specs]));
        File.WriteAllBytes(Path.Combine(stateDirectory, "index.json"), snapshot);
        AssetUpdateState.Save(Path.Combine(stateDirectory, "state.json"), new AssetUpdateState
        {
            SourceVersion = version,
            SourceRevision = revision,
            SourceCommit = "pending",
            IndexSha256 = Sha256.ComputeHexLower(snapshot),
            SyncedAt = DateTimeOffset.UtcNow,
        });
        return (payloadDirectory, stateDirectory);
    }

    private AssetStoreInstance CreateStore(IAssetPayloadSource source, params AssetBundle[] bundles)
    {
        var map = bundles.ToDictionary(static bundle => bundle.Key, static bundle => bundle, StringComparer.Ordinal);
        return new AssetStoreInstance(map, source, Path.Combine(_root, "cache"));
    }

    private sealed record OverlayFile(string Bundle, string Path, byte[] Payload);

    private sealed class RecordingPayloadSource : IAssetPayloadSource
    {
        private readonly Dictionary<string, byte[]> _frames = new(StringComparer.Ordinal);

        internal void Register(string resourceName, byte[] frame) => _frames[resourceName] = frame;

        public byte[] Read(string resourceName) =>
            _frames.TryGetValue(resourceName, out var frame)
                ? frame
                : throw new InvalidDataException(
                    $"The asset resource '{resourceName}' is missing from the test source. "
                    + $"测试源中缺少资源 '{resourceName}'。");
    }
}