using Xunit;

namespace UotanStudio.Tests.Views;

/// <summary>
/// Guards the flash page markup after the remaining sections were audited: EDL read-back and erase, the Rockchip
/// partition-table read and the Tegra readout moved to the shared controls, while the protocol-specific actions stay
/// in their own sections.
/// <para>守护其余分类审查后的烧录页标记：EDL 回读与擦除、瑞芯微分区表读取与 Tegra 读数并入通用控件，协议专属动作仍留在
/// 各自分类中。</para>
/// </summary>
public sealed class FlashProtocolSectionAuditTests
{
    [Fact]
    public void OtherSections_UseSharedControlsForDuplicatedActions()
    {
        var view = File.ReadAllText(Path.Combine(
            RepositoryRoot(), "UotanStudio", "Views", "Flash", "FlashView.axaml"));

        Assert.Contains("Name=\"ReadbackSelectedButton\"", view, StringComparison.Ordinal);
        Assert.Contains("Name=\"EraseSelectedButton\"", view, StringComparison.Ordinal);
        Assert.Contains("Name=\"ReadPartitionTableButton\"", view, StringComparison.Ordinal);
        Assert.Contains("Name=\"ReadInfoButton\"", view, StringComparison.Ordinal);
        Assert.Contains("ItemsSource=\"{Binding DeviceStatus}\"", view, StringComparison.Ordinal);
        Assert.DoesNotContain("Name=\"EdlReadbackButton\"", view, StringComparison.Ordinal);
        Assert.DoesNotContain("Name=\"EdlEraseButton\"", view, StringComparison.Ordinal);
        Assert.DoesNotContain("Name=\"RkReadPartitionsButton\"", view, StringComparison.Ordinal);
        Assert.DoesNotContain("Name=\"NvidiaStatusText\"", view, StringComparison.Ordinal);
        Assert.Contains("Name=\"EdlReadLunButton\"", view, StringComparison.Ordinal);
        Assert.Contains("Name=\"EdlResetButton\"", view, StringComparison.Ordinal);
        Assert.Contains("Name=\"RkLbaReadButton\"", view, StringComparison.Ordinal);
        Assert.DoesNotContain("Click=\"OnEdlReadbackClick\"", view, StringComparison.Ordinal);
        Assert.DoesNotContain("Click=\"OnEdlEraseClick\"", view, StringComparison.Ordinal);
        Assert.DoesNotContain("Click=\"OnRkReadPartitionsClick\"", view, StringComparison.Ordinal);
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