using UotanStudio.Assets;
using UotanStudio.Services.Toolbox;
using Xunit;

namespace UotanStudio.Tests.Services;

/// <summary>
/// Verifies that the settings toolbox shows only the platform's driver-management content: Windows keeps the
/// staged-driver rows and the WinUSB coinstaller bundle, while Linux and macOS hide both and Linux alone adds the
/// single udev rule row.
/// <para>验证设置页工具箱只呈现本平台的驱动管理内容：Windows 保留驱动暂存行与 WinUSB coinstaller 包；Linux
/// 与 macOS 隐藏二者，且仅 Linux 增加唯一的 udev 规则行。</para>
/// </summary>
public sealed class ToolboxPlatformVisibilityTests
{
    [Fact]
    public void Enumerate_FiltersDriverContentByPlatform()
    {
        var rows = ToolboxContentService.Enumerate();
        var driverRows = rows.Where(row => row.Kind == ToolboxContentKind.DriverPackage).ToList();
        var udevRows = rows.Where(row => row.Kind == ToolboxContentKind.UdevRule).ToList();
        var coinstallerRow = rows.Any(row =>
            string.Equals(row.Id, AssetNames.Bundles.WinUsbCoinstaller, StringComparison.Ordinal));

        if (OperatingSystem.IsWindows())
        {
            Assert.NotEmpty(driverRows);
            Assert.Empty(udevRows);
            Assert.True(coinstallerRow);
        }
        else
        {
            Assert.Empty(driverRows);
            Assert.False(coinstallerRow);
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
}