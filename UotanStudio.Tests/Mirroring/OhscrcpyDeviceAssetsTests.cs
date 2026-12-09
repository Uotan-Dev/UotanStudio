using UotanStudio.Assets;
using UotanStudio.Mirroring.Ohscrcpy;
using Xunit;

namespace UotanStudio.Tests.Mirroring;

/// <summary>
/// Guards the shipped <c>mirroring</c> pack: the OpenHarmony capture libraries and UI Test agents materialize into a real
/// directory whose files the existing selection and push code can consume by name. The bundle arrives through the prepare
/// cache, so a checkout without it reports an empty catalog bundle rather than failing.
/// <para>守护随包的 <c>mirroring</c> 资源包：OpenHarmony 采集库与 UI Test 代理必须物化成真实目录，现有选择与推送代码可按
/// 文件名消费。该资源包经 prepare 缓存进入程序集，因此未准备缓存的检出只会得到空资源包而不是失败。</para>
/// </summary>
public class OhscrcpyDeviceAssetsTests
{
    private const int DeviceLibraryCount = 20;

    [Fact]
    public void RuntimeDirectory_ShippedBundle_MaterializesEveryDeviceLibrary()
    {
        if (!AssetCatalog.Mirroring.IsPresent)
        {
            return;
        }

        var directory = OhscrcpyDeviceAssets.RuntimeDirectory;
        var libraries = Directory.GetFiles(directory, "*.so");

        Assert.Equal(DeviceLibraryCount, AssetCatalog.Mirroring.Entries.Count);
        Assert.True(Directory.Exists(directory));
        Assert.Equal(DeviceLibraryCount, libraries.Length);
        Assert.All(libraries, path => Assert.True(new FileInfo(path).Length > 0));
    }

    [Fact]
    public void RuntimeDirectory_ShippedBundle_KeepsTheOriginalFileNames()
    {
        if (!AssetCatalog.Mirroring.IsPresent)
        {
            return;
        }

        var directory = OhscrcpyDeviceAssets.RuntimeDirectory;

        Assert.True(File.Exists(Path.Combine(directory, "libscrcpy_server1.z.so")));
        Assert.True(File.Exists(Path.Combine(directory, "uitest_agent_1.1.12.so")));
        Assert.True(File.Exists(Path.Combine(directory, "uitest_agent_1.2.6.so")));
        Assert.True(File.Exists(Path.Combine(directory, "uitest_agent_x86_1.1.12.so")));
    }

    [Fact]
    public void RuntimeDirectory_RepeatedAccess_ReturnsTheSameMaterializedDirectory()
    {
        if (!AssetCatalog.Mirroring.IsPresent)
        {
            return;
        }

        Assert.Equal(OhscrcpyDeviceAssets.RuntimeDirectory, OhscrcpyDeviceAssets.RuntimeDirectory);
    }
}