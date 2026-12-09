using System.Collections.Concurrent;
using System.Text;
using UotanStudio.Assets;
using Xunit;

namespace UotanStudio.Tests.Assets;

/// <summary>
/// Exercises the store against an in-memory payload source: every read opens the bundle's single pack frame and checks
/// the entry against the manifest, materialization reuses one cache directory and stops re-opening the frame,
/// extraction writes verified bytes, and each documented failure surfaces as its own exception type.
/// <para>用内存负载源驱动存储层：每次读取都打开资源包唯一的帧并对照清单校验条目，物化复用一个缓存目录且不再重开帧，
/// 抽取写出已校验字节，各类已记录的失败路径各自抛出对应异常类型。</para>
/// </summary>
public sealed class AssetStoreExtractionTests : IDisposable
{
    private const string BundleKey = "demo/bundle";

    private readonly string _root;

    public AssetStoreExtractionTests()
    {
        _root = Path.Combine(Path.GetTempPath(), "UotanStudio.Tests.Assets", Guid.NewGuid().ToString("N"));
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
    public void Read_RegisteredPackFrame_ReturnsTheOriginalPayload()
    {
        var payload = "uotan-asset-payload";
        var bundle = AssetPackTestHarness.BuildBundle(BundleKey, ("alpha.bin", payload));
        var source = new RecordingPayloadSource();
        source.Register(AssetPackTestHarness.FrameResourceName(BundleKey), AssetPackTestHarness.BuildFrame(("alpha.bin", payload)));
        var store = CreateStore(source, bundle);

        var decoded = store.Read(bundle["alpha.bin"]);

        Assert.Equal(payload, Encoding.UTF8.GetString(decoded));
        Assert.Equal(1, source.ReadCount(AssetPackTestHarness.FrameResourceName(BundleKey)));
    }

    [Fact]
    public void Read_FrameMissing_ThrowsInvalidDataException()
    {
        var bundle = AssetPackTestHarness.BuildBundle(BundleKey, ("alpha.bin", "uotan-asset-payload"));
        var store = CreateStore(new RecordingPayloadSource(), bundle);

        Assert.Throws<InvalidDataException>(() =>
        {
            store.Read(bundle["alpha.bin"]);
        });
    }

    [Fact]
    public void Read_FrameThatIsNotZstd_ThrowsInvalidDataException()
    {
        var bundle = AssetPackTestHarness.BuildBundle(BundleKey, ("alpha.bin", "uotan-asset-payload"));
        var source = new RecordingPayloadSource();
        source.Register(AssetPackTestHarness.FrameResourceName(BundleKey),
            Encoding.UTF8.GetBytes("this frame is not a zstd frame at all"));
        var store = CreateStore(source, bundle);

        Assert.Throws<InvalidDataException>(() =>
        {
            store.Read(bundle["alpha.bin"]);
        });
    }

    [Fact]
    public void Read_DeclaredLengthDiffersFromThePackEntry_ThrowsInvalidDataException()
    {
        var bundle = AssetPackTestHarness.BuildBundle(BundleKey, ("alpha.bin", "uotan-asset-payload"));
        var source = new RecordingPayloadSource();
        source.Register(AssetPackTestHarness.FrameResourceName(BundleKey),
            AssetPackTestHarness.BuildFrame(("alpha.bin", "uotan-asset-payloa")));
        var store = CreateStore(source, bundle);

        Assert.Throws<InvalidDataException>(() =>
        {
            store.Read(bundle["alpha.bin"]);
        });
    }

    [Fact]
    public void Read_DeclaredDigestDiffersFromDecodedBytes_ThrowsInvalidDataException()
    {
        var bundle = AssetPackTestHarness.BuildBundle(BundleKey, ("alpha.bin", "uotan-asset-payload"));
        var source = new RecordingPayloadSource();
        source.Register(AssetPackTestHarness.FrameResourceName(BundleKey),
            AssetPackTestHarness.BuildFrame(("alpha.bin", "some-other-payload")));
        var store = CreateStore(source, bundle);

        Assert.Throws<InvalidDataException>(() =>
        {
            store.Read(bundle["alpha.bin"]);
        });
    }

    [Fact]
    public void Read_PackHoldsNoSuchEntry_ThrowsKeyNotFoundException()
    {
        var bundle = AssetPackTestHarness.BuildBundleDeclaringMoreEntries(BundleKey,
            [("alpha.bin", "alpha-payload")], [("alpha.bin", "alpha-payload"), ("beta.bin", "beta-payload")]);
        var source = new RecordingPayloadSource();
        source.Register(AssetPackTestHarness.FrameResourceName(BundleKey),
            AssetPackTestHarness.BuildFrame(("alpha.bin", "alpha-payload")));
        var store = CreateStore(source, bundle);

        Assert.Throws<KeyNotFoundException>(() =>
        {
            store.Read(bundle["beta.bin"]);
        });
    }

    [Fact]
    public void Read_BundleWithoutDeclaredPackFrame_ThrowsInvalidDataException()
    {
        var bundle = AssetPackTestHarness.DeclareWithoutPack(BundleKey, ("alpha.bin", "alpha-payload"));
        var source = new RecordingPayloadSource();
        source.Register(AssetPackTestHarness.FrameResourceName(BundleKey),
            AssetPackTestHarness.BuildFrame(("alpha.bin", "alpha-payload")));
        var store = CreateStore(source, bundle);

        Assert.Null(bundle.Pack);
        var error = Assert.Throws<InvalidDataException>(() => store.Read(bundle["alpha.bin"]));

        Assert.Contains("declares no frame", error.Message, StringComparison.Ordinal);
    }

    [Fact]
    public void Materialize_CalledTwice_ReusesTheCacheDirectoryWithoutReopeningTheFrame()
    {
        var token = TestContext.Current.CancellationToken;
        var bundle = AssetPackTestHarness.BuildBundle(BundleKey, ("alpha.bin", "alpha-payload"), ("beta.bin", "beta-payload"));
        var source = new RecordingPayloadSource();
        source.Register(AssetPackTestHarness.FrameResourceName(BundleKey),
            AssetPackTestHarness.BuildFrame(("alpha.bin", "alpha-payload"), ("beta.bin", "beta-payload")));
        var store = CreateStore(source, bundle);

        var first = store.Materialize(bundle, token);
        var readsAfterFirst = source.TotalReadCount;
        var second = store.Materialize(bundle, token);

        Assert.Equal(first, second);
        Assert.Equal(Path.Combine(CacheRoot, "demo", "bundle", bundle.Digest[..16]), first);
        Assert.Equal(1, readsAfterFirst);
        Assert.Equal(readsAfterFirst, source.TotalReadCount);
        Assert.Equal("alpha-payload", File.ReadAllText(Path.Combine(first, "alpha.bin")));
        Assert.Equal("beta-payload", File.ReadAllText(Path.Combine(first, "beta.bin")));
    }

    [Fact]
    public async Task Materialize_ConcurrentCalls_ReturnTheSameCacheDirectory()
    {
        var token = TestContext.Current.CancellationToken;
        var bundle = AssetPackTestHarness.BuildBundle(BundleKey, ("alpha.bin", "alpha-payload"), ("beta.bin", "beta-payload"));
        var source = new RecordingPayloadSource();
        source.Register(AssetPackTestHarness.FrameResourceName(BundleKey),
            AssetPackTestHarness.BuildFrame(("alpha.bin", "alpha-payload"), ("beta.bin", "beta-payload")));
        var store = CreateStore(source, bundle);

        var directories = await Task.WhenAll(
            Enumerable.Range(0, 4).Select(_ => Task.Run(() => store.Materialize(bundle, token), token)));

        Assert.All(directories, directory =>
        {
            Assert.Equal(directories[0], directory);
        });
        Assert.Equal(1, source.TotalReadCount);
        Assert.Equal("alpha-payload", File.ReadAllText(Path.Combine(directories[0], "alpha.bin")));
        Assert.Equal("beta-payload", File.ReadAllText(Path.Combine(directories[0], "beta.bin")));
    }

    [Fact]
    public void Extract_ExistingDirectory_WritesVerifiedBytesAndReturnsManifestOrder()
    {
        var bundle = AssetPackTestHarness.BuildBundle(BundleKey, ("alpha.bin", "alpha-payload"), ("beta.bin", "beta-payload"));
        var source = new RecordingPayloadSource();
        source.Register(AssetPackTestHarness.FrameResourceName(BundleKey),
            AssetPackTestHarness.BuildFrame(("alpha.bin", "alpha-payload"), ("beta.bin", "beta-payload")));
        var store = CreateStore(source, bundle);
        var destination = Path.Combine(_root, "extract");
        Directory.CreateDirectory(destination);

        var names = store.Extract(bundle, destination, TestContext.Current.CancellationToken);

        Assert.Equal(["alpha.bin", "beta.bin"], names.ToArray());
        Assert.Equal("alpha-payload", File.ReadAllText(Path.Combine(destination, "alpha.bin")));
        Assert.Equal("beta-payload", File.ReadAllText(Path.Combine(destination, "beta.bin")));
        Assert.False(File.Exists(Path.Combine(destination, "alpha.bin.tmp")));
        Assert.False(File.Exists(Path.Combine(destination, "beta.bin.tmp")));
    }

    [Fact]
    public void Extract_MissingDestinationDirectory_ThrowsDirectoryNotFoundException()
    {
        var bundle = AssetPackTestHarness.BuildBundle(BundleKey, ("alpha.bin", "alpha-payload"));
        var source = new RecordingPayloadSource();
        source.Register(AssetPackTestHarness.FrameResourceName(BundleKey), AssetPackTestHarness.BuildFrame(("alpha.bin", "alpha-payload")));
        var store = CreateStore(source, bundle);

        Assert.Throws<DirectoryNotFoundException>(() =>
        {
            store.Extract(bundle, Path.Combine(_root, "absent"), TestContext.Current.CancellationToken);
        });
        Assert.Equal(0, source.TotalReadCount);
    }

    [Fact]
    public void Materialize_BundleWithoutEntries_ThrowsInvalidOperationException()
    {
        var bundle = AssetBundle.Empty("empty");
        var store = CreateStore(new RecordingPayloadSource(), bundle);

        Assert.Throws<InvalidOperationException>(() =>
        {
            store.Materialize(bundle, TestContext.Current.CancellationToken);
        });
    }

    [Fact]
    public void Materialize_CancelledToken_ThrowsOperationCanceledException()
    {
        var bundle = AssetPackTestHarness.BuildBundle(BundleKey, ("alpha.bin", "alpha-payload"));
        var source = new RecordingPayloadSource();
        source.Register(AssetPackTestHarness.FrameResourceName(BundleKey), AssetPackTestHarness.BuildFrame(("alpha.bin", "alpha-payload")));
        var store = CreateStore(source, bundle);

        Assert.Throws<OperationCanceledException>(() =>
        {
            store.Materialize(bundle, new CancellationToken(canceled: true));
        });
    }

    private string CacheRoot => Path.Combine(_root, "cache");

    private AssetStoreInstance CreateStore(IAssetPayloadSource source, params AssetBundle[] bundles) =>
        new(CreateStoreMap(bundles), source, CacheRoot);

    private static Dictionary<string, AssetBundle> CreateStoreMap(params AssetBundle[] bundles) =>
        bundles.ToDictionary(static bundle => bundle.Key, static bundle => bundle, StringComparer.Ordinal);

    private sealed class RecordingPayloadSource : IAssetPayloadSource
    {
        private readonly ConcurrentDictionary<string, byte[]> _frames = new(StringComparer.Ordinal);

        private readonly ConcurrentDictionary<string, int> _reads = new(StringComparer.Ordinal);

        private int _totalReadCount;

        internal int TotalReadCount => _totalReadCount;

        internal void Register(string resourceName, byte[] frame)
        {
            _frames[resourceName] = frame;
        }

        internal int ReadCount(string resourceName) => _reads.TryGetValue(resourceName, out var count) ? count : 0;

        public byte[] Read(string resourceName)
        {
            _reads.AddOrUpdate(resourceName, 1, static (_, existing) => existing + 1);
            Interlocked.Increment(ref _totalReadCount);
            if (!_frames.TryGetValue(resourceName, out var frame))
            {
                throw new InvalidDataException(
                    $"The asset resource '{resourceName}' is missing from the test source. "
                    + $"测试源中缺少资源 '{resourceName}'。");
            }

            return frame;
        }
    }
}