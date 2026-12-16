namespace UotanStudio.Comm.Devices.Settling;

/// <summary>
/// Why a settled device stopped being held, so the release path can log and react without guessing.
/// <para>已稳定设备不再被持有的原因，使释放路径能够记录并据以反应而不必猜测。</para>
/// </summary>
public enum DeviceReleaseReason
{
    /// <summary>The physical device was removed. <para>物理设备已被移除。</para></summary>
    Removed,

    /// <summary>The device changed mode, so the old interface's session is stale.
    /// <para>设备切换了模式，旧接口的会话已过期。</para></summary>
    ModeChanged,

    /// <summary>A caller asked for the release. <para>调用方请求释放。</para></summary>
    Explicit,

    /// <summary>The device stayed unused past the idle bound.
    /// <para>设备超过空闲上限未被使用。</para></summary>
    Idle,

    /// <summary>The controller was disposed. <para>控制器已释放。</para></summary>
    Disposed,
}