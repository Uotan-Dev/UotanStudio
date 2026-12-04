using UotanStudio.Services.Toolbox;
using Xunit;

namespace UotanStudio.Tests.Services;

/// <summary>
/// Verifies that the settings toolbox no longer offers vendor driver packages on any platform: only the Linux build
/// adds the single udev rule row, and no platform surfaces a driver bundle row.
/// <para>验证设置页工具箱在任何平台都不再提供厂商驱动包：只有 Linux 构建增加唯一的 udev 规则行，任何平台都不再出现
/// 驱动资源包行。</para>
/// </summary>
public sealed class ToolboxPlatformVisibilityTests
{
    [Fact]
    public void Enumerate_DriverBundlesAreGoneOnEveryPlatform()
    {
        var rows = ToolboxContentService.Enumerate();
        var udevRows = rows.Where(row => row.Kind == ToolboxContentKind.UdevRule).ToList();
        var driverBundleRows = rows
            .Where(row => row.Id.StartsWith("drivers/", StringComparison.Ordinal))
            .ToList();

        Assert.Empty(driverBundleRows);

        if (OperatingSystem.IsLinux())
        {
            Assert.Single(udevRows);
            Assert.True(udevRows[0].IsShipped);
            Assert.True(udevRows[0].CanInstall);
        }
        else
        {
            Assert.Empty(udevRows);
        }
    }
}