using UotanStudio.Comm.Devices.Services;

namespace UotanStudio.Comm.Devices.Settling;

/// <summary>
/// One scoped claim on a settled device. The device stays owned by Comm; the borrower only reaches the lease while
/// the claim is alive, and disposing the claim returns it.
/// <para>对已稳定设备的一次作用域内认领。设备仍由 Comm 持有；借用方仅在认领存活期间触及租约，释放认领即归还。</para>
/// </summary>
public interface IDeviceBorrow : IDisposable
{
    /// <summary>The leased device while the claim is alive. <para>认领存活期间的已租用设备。</para></summary>
    /// <value>The live lease; never <see langword="null"/> for a valid claim.
    /// <para>在线租约；有效认领下绝不为 <see langword="null"/>。</para></value>
    DeviceLease Lease { get; }
}