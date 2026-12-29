using UotanStudio.Assets;
using UotanStudio.Mirroring.Ohscrcpy;
using Xunit;

namespace UotanStudio.Tests.Mirroring;

/// <summary>
/// Checks the capture libraries and UI test agents in the <c>mirroring</c> runtime directory when the bundle is present.
/// <para>在 <c>mirroring</c> 资源包存在时，检查运行目录中的采集库与界面测试代理。</para>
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