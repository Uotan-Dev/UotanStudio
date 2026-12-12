using System.Security.Cryptography;
using System.Text;
using System.Text.Json;

using UotanStudio.Assets;
using UotanStudio.Compress;
using UotanStudio.Compress.Models.Definitions;
using UotanStudio.Pipeline.Delivery;
using Xunit;

namespace UotanStudio.Tests.Delivery;

/// <summary>
/// Guards the downloaded native updater contract now that it is no longer embedded: the delivery tool service resolves
/// the <c>delivery</c> bundle through <see cref="AssetSyncService"/> from a local asset repository into its tool cache,
/// the published file is byte-identical to the catalog record, its SHA-256 matches, it passes the same Edify validation
/// the package builder applies, and a second call reuses the cached file without downloading again. No test performs
/// network I/O: the repository is a synthetic working copy created under the temporary directory.
/// <para>守护已不再内嵌的原生更新器下载契约：交付工具服务经 <see cref="AssetSyncService"/> 把 <c>delivery</c> 资源包从本地
/// 资源仓库解析到工具缓存，发布出的文件与目录记录逐字节一致、SHA-256 吻合，并通过打包器使用的同一套 Edify 校验，
/// 二次调用复用缓存不再下载。全部用例不产生网络 I/O：仓库是在临时目录下创建的合成工作副本。</para>
/// </summary>
public sealed class EmbeddedUpdaterAssetTests : IDisposable
{
    private const string UpdaterEntry = "update-binary-arm64";

    private readonly byte[] _updater;

    private readonly string _root;

    private readonly string _repositoryRoot;

    private readonly EnvironmentVariableScope _repository;

    public EmbeddedUpdaterAssetTests()
    {
        _root = Path.Combine(Path.GetTempPath(), "UotanStudio.Tests.Delivery", Guid.NewGuid().ToString("N"));
        Directory.CreateDirectory(_root);
        _updater = CreateUpdaterStub();
        _repositoryRoot = CreateAssetRepository(_root, _updater);
        _repository = EnvironmentVariableScope.Set(DeliveryToolService.AssetRepositoryVariable, _repositoryRoot);
    }

    public void Dispose()
    {
        _repository.Dispose();
        if (Directory.Exists(_root))
        {
            Directory.Delete(_root, recursive: true);
        }
    }

    [Fact]
    public async Task ResolveUpdaterAsync_LocalRepository_PublishesTheCatalogRecordedUpdater()
    {
        var token = TestContext.Current.CancellationToken;
        var service = new DeliveryToolService(new HttpClient(), Path.Combine(_root, "tools"));

        var path = await service.ResolveUpdaterAsync(token);

        Assert.True(File.Exists(path));
        var bytes = await File.ReadAllBytesAsync(path, token);
        var entry = UpdaterCatalogEntry(_updater);
        Assert.Equal(entry.UncompressedLength, bytes.LongLength);
        Assert.Equal(entry.Sha256, Convert.ToHexStringLower(SHA256.HashData(bytes)));
        Assert.Equal((byte)0x7F, bytes[0]);
        Assert.Equal((byte)'E', bytes[1]);
        Assert.Equal((byte)'L', bytes[2]);
        Assert.Equal((byte)'F', bytes[3]);
        Assert.Equal(2, bytes[4]);
        Assert.Equal(1, bytes[5]);
        Assert.Equal(_updater, bytes);
    }

    [Fact]
    public async Task ResolveUpdaterAsync_DownloadedUpdater_PassesTheEdifyValidation()
    {
        var token = TestContext.Current.CancellationToken;
        var service = new DeliveryToolService(new HttpClient(), Path.Combine(_root, "tools"));

        var path = await service.ResolveUpdaterAsync(token);

        Assert.Equal(Path.GetFullPath(path), DeliveryRecoveryUpdater.Validate(path));
        var bytes = await File.ReadAllBytesAsync(path, token);
        foreach (var required in (ReadOnlySpan<string>)["block_image_update", "block_image_verify",
                     "package_extract_file", "file_getprop", "updater-script"])
        {
            Assert.Contains(required, Encoding.ASCII.GetString(bytes), StringComparison.Ordinal);
        }
    }

    [Fact]
    public async Task ResolveUpdaterAsync_CalledTwice_ReusesTheCachedFileWithoutDownloadingAgain()
    {
        var token = TestContext.Current.CancellationToken;
        var cacheDirectory = Path.Combine(_root, "tools");
        var service = new DeliveryToolService(new HttpClient(), cacheDirectory);

        var first = await service.ResolveUpdaterAsync(token);
        var firstBytes = await File.ReadAllBytesAsync(first, token);
        var written = File.GetLastWriteTimeUtc(first);
        var second = await service.ResolveUpdaterAsync(token);

        Assert.Equal(first, second);
        Assert.Equal(written, File.GetLastWriteTimeUtc(second));
        Assert.Equal(firstBytes, await File.ReadAllBytesAsync(second, token));
        Assert.False(Directory.Exists(Path.Combine(cacheDirectory, "updater-staging"))
            && Directory.GetFiles(Path.Combine(cacheDirectory, "updater-staging"), "*", SearchOption.AllDirectories).Length > 0,
            "the staging copy is moved out of the way on success");
    }

    private static byte[] CreateUpdaterStub()
    {
        var bytes = new byte[1024];
        bytes[0] = 0x7F;
        bytes[1] = (byte)'E';
        bytes[2] = (byte)'L';
        bytes[3] = (byte)'F';
        bytes[4] = 2;
        bytes[5] = 1;
        BitConverter.TryWriteBytes(bytes.AsSpan(16, 2), (ushort)3);
        BitConverter.TryWriteBytes(bytes.AsSpan(18, 2), (ushort)62);
        foreach (var (text, offset) in new (string, int)[]
                 {
                     ("block_image_update", 64), ("block_image_verify", 128), ("package_extract_file", 192),
                     ("file_getprop", 256), ("updater-script", 320)
                 })
        {
            Encoding.ASCII.GetBytes(text).CopyTo(bytes, offset);
        }

        return bytes;
    }

    private static string CreateAssetRepository(string rootDirectory, byte[] updater)
    {
        var root = Path.Combine(rootDirectory, "assets");
        var framePath = "frames/delivery/update-binary-arm64.zst";
        var frame = CompressionService.Compress(updater, CompressionFormat.Zstd);
        var frameFile = Path.Combine(root, framePath.Replace('/', Path.DirectorySeparatorChar));
        Directory.CreateDirectory(Path.GetDirectoryName(frameFile)!);
        File.WriteAllBytes(frameFile, frame);

        var catalog = new
        {
            schemaVersion = 1,
            sourceVersion = "test",
            sourceRevision = 1,
            sourceCommit = "synthetic",
            bundles = new[]
            {
                new
                {
                    bundle = "delivery",
                    files = new[]
                    {
                        new
                        {
                            path = UpdaterEntry,
                            framePath,
                            encoding = "zstd",
                            origin = "test",
                            uncompressedLength = updater.LongLength,
                            sha256 = Convert.ToHexStringLower(SHA256.HashData(updater)),
                            frameSha256 = Convert.ToHexStringLower(SHA256.HashData(frame))
                        }
                    }
                }
            }
        };
        File.WriteAllText(Path.Combine(root, "index.json"), JsonSerializer.Serialize(catalog));
        return root;
    }

    private static AssetSourceEntry UpdaterCatalogEntry(byte[] updater)
    {
        var frame = CompressionService.Compress(updater, CompressionFormat.Zstd);
        return new AssetSourceEntry("delivery", UpdaterEntry, "frames/delivery/update-binary-arm64.zst",
            AssetEncoding.Zstd, "test", updater.LongLength,
            Convert.ToHexStringLower(SHA256.HashData(updater)),
            Convert.ToHexStringLower(SHA256.HashData(frame)));
    }

    private sealed class EnvironmentVariableScope : IDisposable
    {
        private const string Name = DeliveryToolService.AssetRepositoryVariable;

        private readonly string? _original;

        private EnvironmentVariableScope(string? original) => _original = original;

        internal static EnvironmentVariableScope Set(string name, string value)
        {
            var original = Environment.GetEnvironmentVariable(name);
            Environment.SetEnvironmentVariable(name, value);
            return new EnvironmentVariableScope(original);
        }

        public void Dispose() => Environment.SetEnvironmentVariable(Name, _original);
    }
}