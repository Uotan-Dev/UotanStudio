using UotanStudio.Comm.Protocols.Diag;
using UotanStudio.Comm.Protocols.SpacemiT;
using UotanStudio.Comm.Protocols.Sunxi;
using UotanStudio.Comm.Protocols.Tegra;
using UotanStudio.Comm.Protocols.Unisoc;
using Xunit;

namespace UotanStudio.Tests.Protocols;

/// <summary>
/// Pins the offline-orchestration boundary: the FlashPlan/package types of the remaining protocol
/// families are internal offline markers and never device sessions, and the two Tegra wire sessions
/// keep distinct identities.
/// <para>钉住离线编排边界：其余协议族的 FlashPlan/包类型是内部离线标记，绝不是设备会话；
/// Tegra 的两条线上会话保持不同身份。</para>
/// </summary>
public sealed class OfflineFlashPlanBoundaryTests
{
    [Fact]
    public void SunxiFlashPlan_IsOfflinePlanMarker()
    {
        Assert.True(typeof(UotanStudio.Comm.Protocols.Sunxi.IOfflineFlashPlan).IsAssignableFrom(typeof(SunxiFlashPlan)));
    }

    [Fact]
    public void UnisocFlashPlan_IsOfflinePlanMarker()
    {
        Assert.True(typeof(UotanStudio.Comm.Protocols.Unisoc.IOfflineFlashPlan).IsAssignableFrom(typeof(UnisocFlashPlan)));
    }

    [Fact]
    public void TegraFlashPlan_IsOfflinePlanMarker()
    {
        Assert.True(typeof(UotanStudio.Comm.Protocols.Tegra.IOfflineFlashPlan).IsAssignableFrom(typeof(TegraFlashPlan)));
    }

    [Fact]
    public void SpacemiTFlashPackage_IsOfflinePlanMarker()
    {
        Assert.True(typeof(UotanStudio.Comm.Protocols.SpacemiT.IOfflineFlashPlan).IsAssignableFrom(typeof(SpacemiTFlashPackage)));
    }

    [Fact]
    public void TegraRcmAndNv3pSessions_AreDistinctMarkedSessions()
    {
        var transport = new ScriptedDiagTransport();
        using var rcm = new TegraRcmSession(transport);
        using var nv3p = new TegraNv3pSession(transport);

        Assert.True(typeof(ITegraDistinctSession).IsAssignableFrom(typeof(TegraRcmSession)));
        Assert.True(typeof(ITegraDistinctSession).IsAssignableFrom(typeof(TegraNv3pSession)));
        var rcmIdentity = ((ITegraDistinctSession)rcm).SessionIdentity;
        var nv3pIdentity = ((ITegraDistinctSession)nv3p).SessionIdentity;
        Assert.NotEqual(rcmIdentity, nv3pIdentity);
    }

    [Fact]
    public void TegraPlan_MarkerAndSessions_DoNotShareIdentity()
    {
        var plan = TegraFlashPlan.CreateUnvalidated(TegraChip.Tegra114,
            [new TegraFlashStep(TegraFlashStage.RcmHandshake, "rcm", null, null, true)]);
        var transport = new ScriptedDiagTransport();
        using var rcm = new TegraRcmSession(transport);
        using var nv3p = new TegraNv3pSession(transport);

        Assert.IsAssignableFrom<UotanStudio.Comm.Protocols.Tegra.IOfflineFlashPlan>(plan);
        Assert.NotEqual(((ITegraDistinctSession)rcm).SessionIdentity, ((ITegraDistinctSession)nv3p).SessionIdentity);
    }
}