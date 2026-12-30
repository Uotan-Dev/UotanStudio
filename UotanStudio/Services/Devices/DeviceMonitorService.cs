using UotanStudio.Comm.Contracts;
using UotanStudio.Comm.Devices.Services;
using UotanStudio.Comm.Knowledge.Ports;
using UotanStudio.Comm.Protocols.Edl;
using UotanStudio.Comm.Protocols.Mtk;
using UotanStudio.Comm.Protocols.SpacemiT;

namespace UotanStudio.Services.Devices;

/// <summary>
/// Device transport kind.
/// <para>设备传输类型。</para>
/// </summary>
public enum DeviceTransportKind
{
    /// <summary>Transport not recognized here.<para>未被识别出的传输类型。</para></summary>
    Unknown = -1,
    /// <summary>Direct USB connection.<para>USB 直连。</para></summary>
    Usb,
    /// <summary>Network transport through an adb server or TCP.<para>经 adb server 或 TCP 的网络传输。</para></summary>
    Tcp,
    /// <summary>Network transport over UDP, used by fastboot-over-UDP targets.<para>基于 UDP 的网络传输，用于 fastboot-over-UDP 目标。</para></summary>
    Udp,
    /// <summary>Serial port connection.<para>串口连接。</para></summary>
    Serial,
}

/// <summary>
/// Device protocol kind.
/// <para>设备协议类型。</para>
/// </summary>
public enum DeviceProtocolKind
{
    /// <summary>ADB mode (system, recovery or sideload).<para>ADB 模式（system、recovery、sideload）。</para></summary>
    Adb,
    /// <summary>Fastboot mode (bootloader or fastbootd).<para>Fastboot 模式（bootloader 或 fastbootd）。</para></summary>
    Fastboot,
    /// <summary>Qualcomm EDL (9008).<para>高通 EDL（9008）。</para></summary>
    Edl,
    /// <summary>Rockchip bootrom or loader (rockusb).<para>瑞芯微 bootrom/loader（rockusb）。</para></summary>
    Rkdl,
    /// <summary>MediaTek BootROM or download-agent mode.<para>联发科 BootROM/DA（mtk）模式。</para></summary>
    Mtk,
    /// <summary>OpenHarmony HDC, over direct USB or the local hdc server.<para>OpenHarmony HDC，USB 直连或经本机 hdc server。</para></summary>
    Hdc,
    /// <summary>Qualcomm DIAG baseband diagnostic port (for example PID 901D), not a download port.<para>高通 DIAG 基带诊断端口（例如 PID 901D），不是下载端口。</para></summary>
    Diagnostic,
    /// <summary>Allwinner FEL boot ROM or FES service; both share one VID/PID pair and are told apart by the identity handshake.<para>全志 FEL boot ROM 或 FES 服务；两者共用一组 VID/PID，由身份握手区分。</para></summary>
    Sunxi,
    /// <summary>UNISOC BSL download link (Boot ROM, FDL1 or FDL2), told apart by the handshake.<para>紫光展锐 BSL 下载链路（Boot ROM、FDL1 或 FDL2），由握手区分。</para></summary>
    Unisoc,
    /// <summary>NVIDIA Tegra RCM/APX download mode.<para>NVIDIA Tegra RCM/APX 下载模式。</para></summary>
    Tegra,
    /// <summary>
    /// Amlogic USB Burning Tool endpoint (worldcup burning service or the chip boot ROM stage); the two
    /// stages share the vendor id and are told apart by the session handshake.
    /// <para>晶晨 Amlogic USB 烧录工具端点（worldcup 烧录服务或芯片 boot ROM 阶段）；两个阶段共用厂商 ID，
    /// 由会话握手区分。</para>
    /// </summary>
    Amlogic,
    /// <summary>
    /// Windows Phone (Nokia Lumia) normal mode; the Nokia Care Suite USB information interface exposes the
    /// phone's identity, firmware versions, security state, SIM lock and network addresses.
    /// <para>Windows Phone（诺基亚 Lumia）正常模式；Nokia Care Suite USB 信息接口提供手机身份、固件版本、
    /// 安全状态、SIM 锁与网络地址。</para>
    /// </summary>
    WindowsPhone,
    /// <summary>
    /// Windows Phone (Nokia Lumia) normal-mode MI_01 interface; the IpOverUsb protocol exposes the phone's
    /// USB partner GUID, connection buffer, Sirep/CoreCon status and OS version.
    /// <para>Windows Phone（诺基亚 Lumia）正常模式的 MI_01 接口；IpOverUsb 协议提供手机的 USB 伙伴 GUID、
    /// 连接缓冲区、Sirep/CoreCon 状态与系统版本。</para>
    /// </summary>
    IpOverUsb,
    /// <summary>FTDI EEPROM-backed bridge chip; it carries no download protocol but exposes an editable configuration area.<para>FTDI EEPROM 型桥接芯片；不承载下载协议，但提供可编辑的配置区。</para></summary>
    Ftdi,
    /// <summary>Huawei Kirin VCOM download endpoint.<para>华为麒麟 VCOM 下载端点。</para></summary>
    Hisi,
    /// <summary>
    /// Huawei Kirin USB Update download endpoint (USB interface <c>ff/13/23</c> or the DBAdapter serial fallback).
    /// <para>华为麒麟 USB Update 下载端点（USB 接口 <c>ff/13/23</c> 或 DBAdapter 串口回退）。</para>
    /// </summary>
    HisiUpdate,
    /// <summary>USB Device Firmware Upgrade class endpoint.<para>USB 设备固件升级类端点。</para></summary>
    Dfu,
}

/// <summary>
/// A single device enumerated by the device monitor service.
/// <para>由设备监视服务枚举出的一台设备。</para>
/// </summary>
public sealed class DetectedDevice
{
    /// <summary>Stable key: the USB device key or <c>tcp:host:port</c>.<para>稳定键：USB 设备键或 <c>tcp:host:port</c>。</para></summary>
    /// <value>The key that re-opens this endpoint.<para>用于重新打开该端点的键。</para></value>
    public required string Key { get; init; }
    /// <summary>Serial number or display identity.<para>序列号或显示标识。</para></summary>
    /// <value>The serial text of this endpoint.<para>该端点的序列号文本。</para></value>
    public required string Serial { get; init; }
    /// <summary>Protocol kind.<para>协议类型。</para></summary>
    /// <value>The protocol this endpoint speaks.<para>该端点使用的协议。</para></value>
    public required DeviceProtocolKind Protocol { get; init; }
    /// <summary>Transport kind.<para>传输类型。</para></summary>
    /// <value>The transport this endpoint is reached over.<para>访问该端点所使用的传输。</para></value>
    public required DeviceTransportKind Transport { get; init; }
    /// <summary>Verified physical identity shared by protocol endpoints, or <c>null</c> when unavailable.<para>已核实的物理身份，由多个协议端点共享；不可得时为 <c>null</c>。</para></summary>
    /// <value>The shared physical device identity, or <c>null</c>.<para>共享的物理设备身份，或为 <c>null</c>。</para></value>
    public string? PhysicalId { get; init; }
    /// <summary>
    /// Controller endpoint this row was projected from; <c>null</c> for remembered manual targets that were
    /// never enumerated.
    /// <para>本行所投影的控制器端点；从未被枚举、仅由记忆保存的手动目标为 <c>null</c>。</para>
    /// </summary>
    /// <value>The exact route of this row, or <c>null</c>.<para>该行的精确路由；没有时为 <c>null</c>。</para></value>
    public DeviceEndpoint? Endpoint { get; init; }
    /// <summary>
    /// Network endpoint the server resolved for this endpoint, written on every transport that shares
    /// it so several routes to one device merge into one group; never inferred from address shape.
    /// <para>server 为该端点解析出的网络端点，共享同一别名的多条传输并入同一分组；绝不按地址形状推断。</para>
    /// </summary>
    /// <value>
    /// The resolved network alias, or <c>null</c>.
    /// <para>解析出的网络别名，或为 <c>null</c>。</para>
    /// </value>
    public string? NetworkAlias { get; init; }
    /// <summary>
    /// Stable grouping key for the device this row belongs to: the alias first, then the USB physical
    /// identity, then the endpoint's own key.
    /// <para>本行所属设备的稳定分组键：优先别名，其次 USB 物理身份，最后回退到端点自身键。</para>
    /// </summary>
    /// <value>
    /// The alias, physical identity or own key used to group endpoints.
    /// <para>用于归并端点的别名、物理身份或自身键。</para>
    /// </value>
    public string GroupId => NetworkAlias ?? PhysicalId ?? Key;
    /// <summary>State text (device, offline, fastboot, edl, maskrom, loader and so on).<para>状态文本（device、offline、fastboot、edl、maskrom、loader 等）。</para></summary>
    /// <value>The state string obtained from enumeration.<para>枚举得到的状态字符串。</para></value>
    public string State { get; set; } = string.Empty;
    /// <summary>The observed EDL protocol, independent of USB presence.<para>观察到的 EDL 协议，与 USB 在位状态无关。</para></summary>
    /// <value>The EDL protocol state observed for this device.<para>为该设备观察到的 EDL 协议状态。</para></value>
    public EdlProtocolState EdlProtocol { get; set; }
    /// <summary>
    /// Boot stage of a SpacemiT fastboot gadget, inferred from the reported serial at enumeration time;
    /// <see cref="SpacemiTBootStage.Unknown"/> for every other endpoint.
    /// <para>进迭时空 fastboot gadget 的启动阶段，在枚举时依据上报的序列号推断；其它端点为
    /// <see cref="SpacemiTBootStage.Unknown"/>。</para>
    /// </summary>
    /// <value>
    /// <see cref="SpacemiTBootStage.BromFdl"/> for the BootROM download mode,
    /// <see cref="SpacemiTBootStage.Uboot"/> for the U-Boot gadget, otherwise <see cref="SpacemiTBootStage.Unknown"/>.
    /// <para>BootROM 下载模式为 <see cref="SpacemiTBootStage.BromFdl"/>，U-Boot gadget 为
    /// <see cref="SpacemiTBootStage.Uboot"/>，其余为 <see cref="SpacemiTBootStage.Unknown"/>。</para>
    /// </value>
    public SpacemiTBootStage FastbootStage { get; init; }
    /// <summary>USB vendor ID, zero for non-USB endpoints.<para>USB 厂商 ID，非 USB 端点为 0。</para></summary>
    /// <value>The USB vendor identifier.<para>USB 厂商标识。</para></value>
    public ushort VendorId { get; init; }
    /// <summary>USB product ID, zero for non-USB endpoints.<para>USB 产品 ID，非 USB 端点为 0。</para></summary>
    /// <value>The USB product identifier.<para>USB 产品标识。</para></value>
    public ushort ProductId { get; init; }
    internal MtkDeviceInfo? MtkIdentity { get; set; }
    internal string? BoundSerialPort { get; init; }
    internal UsbDeviceInfo? ServerUsb { get; init; }
    internal UsbDeviceInfo? UsbInfo => ServerUsb ?? Endpoint?.UsbInfo;
    internal bool IsQualcommComposite => UsbProtocolClassifier.IsQualcommComposite(VendorId, ProductId);

    /// <summary>Display name of this endpoint.<para>该端点的显示名称。</para></summary>
    /// <value>The display text of this endpoint.<para>该端点的显示文本。</para></value>
    public string DisplayName => Transport is DeviceTransportKind.Tcp or DeviceTransportKind.Udp
        ? $"{Serial} (network)"
        : $"{Serial} ({State})";

    /// <summary>Connection choice for one physical device that exposes several protocols.<para>一台物理设备暴露多种协议时用于区分连接的标签。</para></summary>
    /// <value>The protocol, transport and serial label.<para>协议、传输与序列号组成的标签。</para></value>
    public string ConnectionLabel => BoundSerialPort is { Length: > 0 } port
        ? $"{ProtocolLabel} · {port} · {Serial}"
        : $"{ProtocolLabel} · {Transport} · {Serial}";

    /// <summary>Whether discovery identified a debug bridge server endpoint.<para>发现过程是否识别出调试桥 server 端点。</para></summary>
    /// <value><see langword="true"/> when the endpoint was found through a server.<para>端点经 server 发现时为 <see langword="true"/>。</para></value>
    public bool UsesServer => Protocol switch
    {
        DeviceProtocolKind.Adb => Key.StartsWith("adb:", StringComparison.Ordinal),
        DeviceProtocolKind.Hdc => Key.StartsWith("hdc:", StringComparison.Ordinal),
        _ => false
    };

    /// <summary>Protocol and route label, independent of the device's physical transport.<para>协议与路由标签，与设备的物理传输方式无关。</para></summary>
    /// <value>The protocol and route label text.<para>协议与路由标签文本。</para></value>
    public string ProtocolLabel => Protocol switch
    {
        DeviceProtocolKind.Adb => UsesServer ? "ADB server" : "ADB",
        DeviceProtocolKind.Hdc => UsesServer ? "HDC server" : "HDC",
        DeviceProtocolKind.Fastboot => "Fastboot",
        DeviceProtocolKind.Edl => "EDL",
        DeviceProtocolKind.Rkdl => "RKDL",
        DeviceProtocolKind.Mtk => "MediaTek",
        DeviceProtocolKind.Diagnostic => "DIAG",
        DeviceProtocolKind.Sunxi => "Sunxi",
        DeviceProtocolKind.Unisoc => "Unisoc",
        DeviceProtocolKind.Tegra => "Tegra",
        DeviceProtocolKind.Amlogic => "Amlogic",
        DeviceProtocolKind.WindowsPhone => "Windows Phone",
        DeviceProtocolKind.IpOverUsb => "IpOverUsb",
        DeviceProtocolKind.Ftdi => "FTDI",
        DeviceProtocolKind.Hisi => "Kirin VCOM",
        DeviceProtocolKind.HisiUpdate => "Kirin USB Update",
        DeviceProtocolKind.Dfu => "DFU",
        _ => throw new ArgumentOutOfRangeException(nameof(Protocol), Protocol, "Unexpected protocol kind.")
    };
}

/// <summary>
/// Device monitor service: performs a full USB scan on startup, then reacts to USB hotplug
/// events and adb-server device changes, plus a manual force-refresh.
/// <para>设备监视服务：启动时全量扫描 USB 设备，随后响应 USB 热插拔与 adb server 设备变更，并提供手动强制刷新。</para>
/// </summary>
public sealed partial class DeviceMonitorService : IDisposable
{
    /// <summary>
    /// Creates an independent monitor instance owned by the requesting code; the type exposes no
    /// global service-locator singleton.
    /// <para>创建一个由请求代码独立持有的监视实例；该类型不暴露全局服务定位单例。</para>
    /// </summary>
    /// <returns>A new monitor instance.<para>新建的监视实例。</para></returns>
    public static DeviceMonitorService Create() => new();

    private readonly DeviceController _controller;

    internal DeviceController Controller => _controller;

    /// <summary>Reads the device information of a selected DIAG endpoint with bounded read-only requests: the baseband
    /// build and version responses, a numbered NV readability probe, the IMEI and MEID items and a listing of the
    /// EFS2 root directory, all through one scoped Comm lease. Nothing is written to the device.
    /// <para>以有界的只读请求读取当前选中 DIAG 端点的设备信息：基带构建与版本应答、编号 NV 可读性探测、IMEI 与 MEID
    /// 条目以及 EFS2 根目录列出，全部经同一次 Comm 作用域租约完成。不向设备写入任何内容。</para></summary>
    /// <param name="device">The selected DIAG endpoint. <para>选中的 DIAG 端点。</para></param>
    /// <param name="cancellationToken">Cancels every request of the pass. <para>取消本轮的全部请求。</para></param>
    /// <returns>The observed information, empty for every value the device did not provide.
    /// <para>观察到的信息；设备未提供的值均为空。</para></returns>
    /// <exception cref="IOException">The endpoint could not be opened. <para>端点无法打开。</para></exception>
    /// <exception cref="OperationCanceledException"><paramref name="cancellationToken"/> was signaled.
    /// <para><paramref name="cancellationToken"/> 已触发。</para></exception>
    internal async Task<DiagInfoSnapshot> QueryDiagInfoAsync(DetectedDevice device, CancellationToken cancellationToken)
    {
        ArgumentNullException.ThrowIfNull(device);
        if (device.Protocol != DeviceProtocolKind.Diagnostic)
        {
            throw new ArgumentException("The endpoint must be a DIAG device.", nameof(device));
        }

        var info = await _controller.Diag.QueryDeviceInfoAsync(device.Key, cancellationToken).ConfigureAwait(false);
        var build = info.Build?.BuildInfo ?? string.Empty;
        return new DiagInfoSnapshot(info.NvReadable, info.Efs2Accessible)
        {
            ChipPlatform = info.Version?.ChipPlatform ?? string.Empty,
            ModemVersion = build,
            BuildId = info.Version?.CompiledAt is { Length: > 0 } compiled ? compiled : build,
            Imei = info.Imei ?? string.Empty,
            Meid = info.Meid ?? string.Empty,
        };
    }

    private static HdcDeviceService HdcOperations => HdcDeviceService.FromSettings();

}