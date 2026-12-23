using Xunit;

namespace UotanStudio.Tests.Views;

/// <summary>
/// Guards the flash page markup after the Amlogic section was reduced to its protocol options: the device status
/// table, the shared read-info button and the shared flash button stay on the page, while the duplicated section
/// controls are gone.
/// <para>守护晶晨分类收敛为协议选项后的烧录页标记：设备状态表、通用读取设备信息按钮与通用烧录按钮保留在页面上，
/// 而分类内重复的控件已移除。</para>
/// </summary>
public sealed class FlashAmlogicSectionTests
{
    [Fact]
    public void AmlogicSection_ShowsOnlyProtocolOptions()
    {
        var view = File.ReadAllText(Path.Combine(
            RepositoryRoot(), "UotanStudio", "Views", "Flash", "FlashView.axaml"));

        Assert.Contains("ItemsSource=\"{Binding DeviceStatus}\"", view, StringComparison.Ordinal);
        Assert.Contains("Name=\"ReadInfoButton\"", view, StringComparison.Ordinal);
        Assert.Contains("Name=\"FlashSelectedButton\"", view, StringComparison.Ordinal);
        Assert.Contains("Name=\"AmlogicEraseBox\"", view, StringComparison.Ordinal);
        Assert.Contains("Name=\"AmlogicVerifyBox\"", view, StringComparison.Ordinal);
        Assert.Contains("Name=\"AmlogicRebootBox\"", view, StringComparison.Ordinal);
        Assert.DoesNotContain("AmlogicRefreshStatusButton", view, StringComparison.Ordinal);
        Assert.DoesNotContain("AmlogicStatusBox", view, StringComparison.Ordinal);
        Assert.DoesNotContain("AmlogicChoosePackageButton", view, StringComparison.Ordinal);
        Assert.DoesNotContain("AmlogicPackageBox", view, StringComparison.Ordinal);
        Assert.DoesNotContain("AmlogicPlanList", view, StringComparison.Ordinal);
        Assert.DoesNotContain("AmlogicSelectAllBox", view, StringComparison.Ordinal);
        Assert.DoesNotContain("AmlogicStartFlashButton", view, StringComparison.Ordinal);
    }

    private static string RepositoryRoot()
    {
        var directory = new DirectoryInfo(AppContext.BaseDirectory);
        while (directory is not null && !File.Exists(Path.Combine(directory.FullName, "UotanStudio.slnx")))
        {
            directory = directory.Parent;
        }

        Assert.NotNull(directory);
        return directory!.FullName;
    }
}