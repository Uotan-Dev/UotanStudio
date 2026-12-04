using UotanStudio.Comm.Devices.Services;

namespace UotanStudio.Comm.Devices.Operations;

/// <summary>
/// A scoped loan of a Comm-owned device. Disposing it returns the device to Comm and never tears the device down;
/// Comm decides the device's lifetime, the caller only decides when its own work is done.
/// <para>Comm 持有设备的作用域借用。释放它只把设备归还 Comm，绝不拆除设备；设备生命周期由 Comm 决定，调用方只决定
/// 自己何时用完。</para>
/// </summary>
public interface IDeviceLoan : IDisposable
{
    /// <summary>The borrowed lease for the lifetime of this loan. <para>本借用存续期间借得的租约。</para></summary>
    /// <value>The live lease; disposing it directly is refused by the owning port.
    /// <para>在线租约；直接释放它会被所属端口拒绝。</para></value>
    DeviceLease Lease { get; }
}