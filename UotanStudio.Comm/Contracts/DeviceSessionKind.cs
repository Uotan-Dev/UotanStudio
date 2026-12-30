namespace UotanStudio.Comm.Contracts;

/// <summary>
/// Protocol session the controller builds on top of the leased transport.
/// <para>控制器在已租用的精确传输之上构建的协议会话类型。</para>
/// The kind never changes the route: discovery and the opener decide it and the factory wraps
/// the already-opened transport.
/// <para>会话类型不改变路由：路由由发现源与传输开启器决定，匹配的工厂只包装已打开的传输。</para>
/// </summary>
public enum DeviceSessionKind
{
    /// <summary>
    /// ADB session over an adb-server route or a direct USB interface.
    /// <para>经 adb-server 路由或直连 USB 接口的 ADB 会话。</para>
    /// </summary>
    Adb,
    /// <summary>
    /// HDC session over an hdc-server route or a direct USB interface.
    /// <para>经 hdc-server 路由或直连 USB 接口的 HDC 会话。</para>
    /// </summary>
    Hdc,
    /// <summary>
    /// Fastboot session on a direct USB flashing interface.
    /// <para>运行在直连 USB 刷写接口上的 fastboot 会话。</para>
    /// </summary>
    Fastboot,
    /// <summary>
    /// Qualcomm EDL session on a direct USB transport.
    /// <para>运行在直连 USB 传输上的高通 EDL 会话。</para>
    /// </summary>
    Edl,
    /// <summary>
    /// MTK boot-protocol session on a direct transport.
    /// <para>运行在直连传输上的 MTK boot 协议会话。</para>
    /// </summary>
    Mtk,
    /// <summary>
    /// Rockchip bootrom (RKDL) session on a direct USB transport.
    /// <para>运行在直连 USB 传输上的 Rockchip bootrom（RKDL）会话。</para>
    /// </summary>
    Bootrom,
    /// <summary>
    /// Qualcomm DIAG session on a direct USB diagnostic interface or a serial port.
    /// <para>运行在直连 USB 诊断接口或串口上的高通 DIAG 会话。</para>
    /// </summary>
    Diagnostic,
    /// <summary>
    /// Allwinner FEL or FES session on a direct USB transport; both modes share one vendor and product id, so the
    /// session resolves the mode from the identity handshake.
    /// <para>运行在直连 USB 传输上的全志 FEL 或 FES 会话；两种模式共用一个厂商与产品 id，因此会话通过身份握手
    /// 确定模式。</para>
    /// </summary>
    Sunxi,
    /// <summary>
    /// UNISOC BSL session on the vendor download serial port or an equivalent transport; the loader stage (Boot ROM,
    /// FDL1, FDL2) is resolved from the handshake.
    /// <para>运行在厂商下载串口或等价传输上的紫光展锐 BSL 会话；加载阶段（Boot ROM、FDL1、FDL2）由握手确定。</para>
    /// </summary>
    Unisoc,
    /// <summary>
    /// NVIDIA Tegra RCM session on a direct USB transport; the nv3p download uses a separate session transport.
    /// <para>运行在直连 USB 传输上的 NVIDIA Tegra RCM 会话；nv3p 下载使用独立的会话传输。</para>
    /// </summary>
    Tegra,
    /// <summary>
    /// Amlogic WorldCup USB burning session on the vendor request pipe; the burning stage (boot ROM, SPL or
    /// <c>v2_burning</c> u-boot) is resolved from the identify exchange.
    /// <para>运行在厂商请求管道上的 Amlogic WorldCup USB 烧录会话；烧录阶段（boot ROM、SPL 或 <c>v2_burning</c> u-boot）
    /// 由身份交互确定。</para>
    /// </summary>
    Amlogic,
    /// <summary>
    /// Read-only NewCombi JSON-RPC session on a Lumia normal-mode NewCombi USB interface (MI_03, or MI_04 on
    /// older combinations).
    /// <para>运行在 Lumia 正常模式 NewCombi USB 接口（MI_03，旧组合为 MI_04）上的只读 NewCombi JSON-RPC 会话。</para>
    /// </summary>
    WindowsPhone,
    /// <summary>
    /// Windows Phone IpOverUsb tunnel session on the Lumia normal-mode IpOverUsb USB function (MI_01), which carries
    /// the Sirep and CoreCon protocols over tunnelled SOCKS4 streams.
    /// <para>运行在 Lumia 正常模式 IpOverUsb USB 功能（MI_01）上的 Windows Phone IpOverUsb 隧道会话，它经隧道
    /// SOCKS4 流承载 Sirep 与 CoreCon 协议。</para>
    /// </summary>
    IpOverUsb,
    /// <summary>HiSilicon Kirin VCOM over serial or USB bulk.<para>串口或 USB 批量传输上的海思麒麟 VCOM 会话。</para></summary>
    Hisi,
    /// <summary>HiSilicon SEBOOT/Ymodem session over a serial or raw stream transport.
    /// <para>运行在串口或原始流传输上的海思 SEBOOT/Ymodem 会话。</para></summary>
    HisiSeboot,
    /// <summary>USB Device Firmware Upgrade session over a DFU class interface.
    /// <para>运行在 DFU 类接口上的 USB 设备固件升级会话。</para></summary>
    Dfu,
    /// <summary>HiSilicon USB Update session over the DBAdapter serial port or its direct USB bulk interface.
    /// <para>运行在 DBAdapter 串口或其直连 USB 批量接口上的海思 USB Update 会话。</para></summary>
    HisiUpdate
}