namespace UotanStudio.Comm.Transports.Usb.Backend.Harmony;

internal readonly record struct HarmonyUsbEndpointRecord(
    byte Address,
    byte Attributes,
    byte Interval,
    ushort MaxPacketSize,
    byte InterfaceId)
{
    /// <summary>Gets whether the endpoint moves data device-to-host. <para>获取端点是否为设备到主机方向。</para></summary>
    public bool IsIn => (Address & 0x80) != 0;
}

internal readonly record struct HarmonyUsbInterfaceRecord(
    byte Id,
    byte Class,
    byte SubClass,
    byte Protocol,
    byte AlternateSetting,
    IReadOnlyList<HarmonyUsbEndpointRecord> Endpoints);

internal sealed record HarmonyUsbDeviceRecord(
    byte BusNum,
    byte DevAddress,
    string Name,
    ushort VendorId,
    ushort ProductId,
    byte DeviceClass,
    byte DeviceSubClass,
    byte DeviceProtocol,
    string? ManufacturerName,
    string? ProductName,
    string? Version,
    IReadOnlyList<HarmonyUsbInterfaceRecord> Interfaces)
{
    /// <summary>Gets the interface whose class/subclass/protocol triple identifies the device's protocol.
    /// <para>获取其类/子类/协议三元组标识设备协议的接口。</para>
    /// </summary>
    /// <value>The first interface, or <see langword="null"/> for a device that declares none.
    /// <para>首个接口；设备未声明任何接口时为 <see langword="null"/>。</para></value>
    public HarmonyUsbInterfaceRecord? PrimaryInterface => Interfaces.Count > 0 ? Interfaces[0] : null;
}

internal interface IHarmonyUsbSurface
{
    /// <summary>Gets the interface form this surface presents.
    /// <para>获取本接口层呈现的接口形态。</para>
    /// </summary>
    UsbHostForm Form { get; }

    /// <summary>Gets whether the surface can serve this process. <para>获取本接口层能否服务本进程。</para></summary>
    bool IsAvailable { get; }

    /// <summary>Enumerates the attached devices. <para>枚举已接入的设备。</para></summary>
    /// <returns>The devices; empty when the surface is unavailable.
    /// <para>设备列表；接口层不可用时为空。</para></returns>
    IReadOnlyList<HarmonyUsbDeviceRecord> Enumerate();

    /// <summary>Reports whether the process holds permission for a device.
    /// <para>报告进程是否持有某设备的权限。</para></summary>
    /// <param name="deviceName">The device name. <para>设备名。</para></param>
    /// <returns><see langword="true"/> when permission is held. <para>持有权限时返回 <see langword="true"/>。</para></returns>
    bool HasPermission(string deviceName);

    /// <summary>Asks the platform to grant permission for a device.
    /// <para>请求平台授予某设备的权限。</para>
    /// </summary>
    /// <param name="deviceName">The device name. <para>设备名。</para></param>
    /// <param name="cancellationToken">Cancels the wait. <para>取消等待。</para></param>
    /// <returns><see langword="true"/> when access was granted.
    /// <para>授予访问权时返回 <see langword="true"/>。</para></returns>
    ValueTask<bool> RequestPermissionAsync(string deviceName, CancellationToken cancellationToken);

    /// <summary>
    /// Opens a device for a caller that will drive bulk and control transfers.
    /// <para>为将驱动批量与控制传输的调用方打开设备。</para>
    /// </summary>
    /// <param name="record">The device to open. <para>要打开的设备。</para></param>
    /// <returns>The opened session, or <see langword="null"/> when the service refused.
    /// <para>已打开的会话；服务拒绝时为 <see langword="null"/>。</para></returns>
    IHarmonyUsbSession? Open(HarmonyUsbDeviceRecord record);
}

internal interface IHarmonyUsbSession : IDisposable
{
    /// <summary>Claims an interface so its endpoints can be used.
    /// <para>申请一个接口，使其端点可用。</para>
    /// </summary>
    /// <param name="interfaceId">The interface id. <para>接口 ID。</para></param>
    /// <param name="force">Whether to detach a kernel driver bound to the interface.
    /// <para>是否摘下绑定在该接口上的内核驱动。</para></param>
    /// <returns><see langword="true"/> when the interface was claimed.
    /// <para>接口申请成功时返回 <see langword="true"/>。</para></returns>
    bool ClaimInterface(byte interfaceId, bool force);

    /// <summary>Releases a claimed interface. <para>释放已申请的接口。</para></summary>
    /// <param name="interfaceId">The interface id. <para>接口 ID。</para></param>
    /// <returns><see langword="true"/> when the interface was released.
    /// <para>接口释放成功时返回 <see langword="true"/>。</para></returns>
    bool ReleaseInterface(byte interfaceId);

    /// <summary>Performs one bulk transfer. <para>执行一次批量传输。</para></summary>
    /// <param name="endpoint">The endpoint record. <para>端点记录。</para></param>
    /// <param name="buffer">The caller buffer. <para>调用方缓冲区。</para></param>
    /// <param name="offset">The offset inside <paramref name="buffer"/>.
    /// <para><paramref name="buffer"/> 内的偏移。</para></param>
    /// <param name="length">The transfer length. <para>传输长度。</para></param>
    /// <param name="timeoutMs">The timeout in milliseconds. <para>超时（毫秒）。</para></param>
    /// <returns>The bytes transferred, or a negative platform error.
    /// <para>传输字节数，或负数的平台错误码。</para></returns>
    int BulkTransfer(HarmonyUsbEndpointRecord endpoint, byte[] buffer, int offset, int length, int timeoutMs);

    /// <summary>Performs one control transfer. <para>执行一次控制传输。</para></summary>
    /// <param name="requestType">bmRequestType. <para>bmRequestType。</para></param>
    /// <param name="request">bRequest. <para>bRequest。</para></param>
    /// <param name="value">wValue. <para>wValue。</para></param>
    /// <param name="index">wIndex. <para>wIndex。</para></param>
    /// <param name="buffer">The data buffer, or <see langword="null"/> for a zero-length transfer.
    /// <para>数据缓冲区；零长度传输时为 <see langword="null"/>。</para></param>
    /// <param name="offset">The buffer offset. <para>缓冲区偏移。</para></param>
    /// <param name="length">The transfer length. <para>传输长度。</para></param>
    /// <param name="timeoutMs">The timeout in milliseconds. <para>超时（毫秒）。</para></param>
    /// <returns>The bytes transferred, or a negative platform error.
    /// <para>传输字节数，或负数的平台错误码。</para></returns>
    int ControlTransfer(byte requestType, byte request, ushort value, ushort index, byte[]? buffer, int offset, int length, int timeoutMs);
}