using UotanStudio.ViewModels.Flash;
using Xunit;

namespace UotanStudio.Tests.Devices;

/// <summary>
/// Flash-page control gating for the sections consolidating into the shared controls: Rockchip offers the shared
/// partition-table read unless it is proven mask ROM, its LBA read stays a section action so the shared read-back
/// stays closed, and the Tegra APX/RCM readout uses the shared read-info entry.
/// <para>并入通用控件后各分类的烧录页面门控：瑞芯微在未被证实为 mask ROM 时提供通用分区表读取，其 LBA 读取仍是分类动作
/// 因此通用回读保持关闭，Tegra 的 APX/RCM 读数使用通用读取设备信息入口。</para>
/// </summary>
public class FlashControlGateSectionAuditTests
{
    private static FlashGateContext Rockchip(RockchipStage stage) => new(
        Mode: FlashDeviceMode.Rkdl,
        Kind: FlashDeviceKind.Unknown,
        Stage: stage,
        IsSpacemiTFastboot: false,
        HasAdbSu: false);

    private static FlashGateContext Tegra() => new(
        Mode: FlashDeviceMode.Tegra,
        Kind: FlashDeviceKind.Tegra,
        Stage: RockchipStage.Unknown,
        IsSpacemiTFastboot: false,
        HasAdbSu: false);

    [Fact]
    public void PartitionTableRead_RockchipLoader_IsOffered()
    {
        var gate = FlashControlGate.PartitionTableRead("ReadPartitionTableButton");

        Assert.True(gate.IsOffered(Rockchip(RockchipStage.Loader)));
        Assert.True(gate.IsOffered(Rockchip(RockchipStage.Unknown)));
    }

    [Fact]
    public void PartitionTableRead_RockchipMaskrom_IsClosed()
    {
        var gate = FlashControlGate.PartitionTableRead("ReadPartitionTableButton");

        Assert.False(gate.IsOffered(Rockchip(RockchipStage.Maskrom)));
    }

    [Fact]
    public void Readback_Rockchip_IsClosed()
    {
        var gate = FlashControlGate.Readback("ReadbackSelectedButton");

        Assert.False(gate.IsOffered(Rockchip(RockchipStage.Loader)));
    }

    [Fact]
    public void InfoRead_Tegra_IsOffered()
    {
        var gate = FlashControlGate.InfoRead("ReadInfoButton");

        Assert.True(gate.IsOffered(Tegra()));
    }
}