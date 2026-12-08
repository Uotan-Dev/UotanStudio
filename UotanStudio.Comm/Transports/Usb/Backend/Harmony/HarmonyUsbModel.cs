namespace UotanStudio.Comm.Transports.Usb.Backend.Harmony;

/// <summary>
/// One USB endpoint as the HarmonyOS surfaces describe it, in the field names both surfaces publish.
/// <para>鸿蒙各接口层所描述的一个 USB 端点，字段名取自两层共同公布的命名。</para>
/// </summary>
/// <remarks>
/// Both HarmonyOS surfaces expose the same endpoint shape: the ArkTS API calls it <c>USBEndpoint</c> and the C
/// API calls it <c>OH_UsbManager_UsbEndpoint</c>, but the fields and their meanings are identical. One model
/// therefore serves both forms.
/// <para>鸿蒙两层暴露的端点形状相同：ArkTS 称其为 <c>USBEndpoint</c>，C API 称其为 <c>OH_UsbManager_UsbEndpoint</c>，
/// 字段与含义一致。因此一个模型同时服务两种形态。</para>
/// </remarks>
/// <param name="Address">The endpoint address, including the direction bit.
/// <para>端点地址，含方向位。</para></param>
/// <param name="Attributes">The transfer type attributes. <para>传输类型属性。</para></param>
/// <param name="Interval">The polling interval. <para>轮询间隔。</para></param>
/// <param name="MaxPacketSize">The maximum packet size in bytes. <para>最大包长度（字节）。</para></param>
/// <param name="InterfaceId">The unique id of the interface that owns the endpoint.
/// <para>拥有该端点的接口的唯一 ID。</para></param>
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

/// <summary>
/// One USB interface as the HarmonyOS surfaces describe it.
/// <para>鸿蒙各接口层所描述的一个 USB 接口。</para>
/// </summary>
/// <param name="Id">The unique interface id. <para>接口唯一 ID。</para></param>
/// <param name="Class">The interface class. <para>接口类代码。</para></param>
/// <param name="SubClass">The interface subclass. <para>接口子类代码。</para></param>
/// <param name="Protocol">The interface protocol. <para>接口协议代码。</para></param>
/// <param name="AlternateSetting">The alternate setting. <para>备用设置。</para></param>
/// <param name="Endpoints">The endpoints of this interface. <para>本接口的端点。</para></param>
internal readonly record struct HarmonyUsbInterfaceRecord(
    byte Id,
    byte Class,
    byte SubClass,
    byte Protocol,
    byte AlternateSetting,
    IReadOnlyList<HarmonyUsbEndpointRecord> Endpoints);

/// <summary>
/// One USB device as the HarmonyOS surfaces describe it.
/// <para>鸿蒙各接口层所描述的一台 USB 设备。</para>
/// </summary>
/// <param name="BusNum">The bus the device sits on. <para>设备所在总线号。</para></param>
/// <param name="DevAddress">The device address on that bus. <para>该总线上的设备地址。</para></param>
/// <param name="Name">The device name, formatted as <c>bus-devAddress</c>.
/// <para>设备名，格式为 <c>总线号-设备地址</c>。</para></param>
/// <param name="VendorId">The vendor id. <para>厂商 ID。</para></param>
/// <param name="ProductId">The product id. <para>产品 ID。</para></param>
/// <param name="DeviceClass">The device-level class. <para>设备级类代码。</para></param>
/// <param name="DeviceSubClass">The device-level subclass. <para>设备级子类代码。</para></param>
/// <param name="DeviceProtocol">The device-level protocol. <para>设备级协议代码。</para></param>
/// <param name="ManufacturerName">The manufacturer string, when published.
/// <para>厂商字符串（若公布）。</para></param>
/// <param name="ProductName">The product string, when published.
/// <para>产品字符串（若公布）。</para></param>
/// <param name="Version">The device version string, when published.
/// <para>设备版本字符串（若公布）。</para></param>
/// <param name="Interfaces">Every interface of the device's configurations.
/// <para>设备各配置中的全部接口。</para></param>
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

/// <summary>
/// The surface a HarmonyOS form implements to enumerate devices, obtain permission and move bytes.
/// <para>鸿蒙某形态为实现设备枚举、权限获取与字节传输而实现的接口。</para>
/// </summary>
/// <remarks>
/// The mobile form obtains a file descriptor from the USB Manager service
/// from the USB Manager service and drives it. Both expose the same operations here so the device adapter does
/// not branch on the form.
/// <para>移动形态从 USB Manager 服务取得文件描述符后驱动它。两者在此暴露相同的操作，
/// 使设备适配器无需按形态分支。</para>
/// </remarks>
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

/// <summary>
/// An opened device session on one HarmonyOS surface.
/// <para>鸿蒙某接口层上已打开的设备会话。</para>
/// </summary>
/// <remarks>
/// The session owns the native handle the surface opened. Transfers report a negative value for a platform
/// failure, matching the convention the ArkTS and C surfaces both use.
/// <para>会话持有接口层打开的原生句柄。传输以负数报告平台失败，与 ArkTS 和 C 两层共同的约定一致。</para>
/// </remarks>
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