using UotanStudio.ViewModels.Flash;
using Xunit;

namespace UotanStudio.Tests.Devices;

/// <summary>
/// Flash-page control gating for the Amlogic section after its actions moved to the shared controls: the info read
/// answers on every AMLogic endpoint, the shared flash action waits for the loaded container, and the storage
/// actions stay closed because the protocol owns its own package write.
/// <para>晶晨分类动作并入通用控件后的烧录页面门控：信息读取在任何晶晨端点上应答，通用烧录动作等待已加载容器，
/// 存储动作保持关闭，因为该协议拥有自己的整包写入。</para>
/// </summary>
public class FlashControlGateAmlogicTests
{
    private static FlashGateContext Amlogic(bool hasPackage) => new(
        Mode: FlashDeviceMode.Amlogic,
        Kind: FlashDeviceKind.Amlogic,
        Stage: RockchipStage.Unknown,
        IsSpacemiTFastboot: false,
        HasAdbSu: false,
        HasAmlogicPackage: hasPackage);

    [Fact]
    public void InfoRead_Amlogic_IsOffered()
    {
        var gate = FlashControlGate.InfoRead("ReadInfoButton");

        Assert.True(gate.IsOffered(Amlogic(hasPackage: false)));
    }

    [Fact]
    public void SharedFlash_AmlogicNeedsLoadedPackage()
    {
        var gate = FlashControlGate.SharedFlash("FlashSelectedButton");

        Assert.False(gate.IsOffered(Amlogic(hasPackage: false)));
        Assert.True(gate.IsOffered(Amlogic(hasPackage: true)));
    }

    [Fact]
    public void SharedStorage_Amlogic_IsClosed()
    {
        var gate = FlashControlGate.SharedStorage("EraseSelectedButton");

        Assert.False(gate.IsOffered(Amlogic(hasPackage: true)));
    }
}