using System.Runtime.InteropServices;

namespace UotanStudio.Comm.Transports.Usb.Backend.Harmony;

/// <summary>
/// <c>OH_UsbManager_UsbEndpoint</c> from <c>BasicServicesKit/ohusb_manager.h</c>.
/// <para><c>BasicServicesKit/ohusb_manager.h</c> 中的 <c>OH_UsbManager_UsbEndpoint</c>。</para>
/// </summary>
[StructLayout(LayoutKind.Sequential)]
internal struct HarmonyUsbManagerUsbEndpoint
{
    /// <summary>Endpoint address. <para>端点地址。</para></summary>
    public byte Address;

    /// <summary>Endpoint attributes. <para>端点属性。</para></summary>
    public byte Attributes;

    /// <summary>Polling interval. <para>轮询间隔。</para></summary>
    public byte Interval;

    /// <summary>Maximum packet size. <para>最大包长度。</para></summary>
    public ushort MaxPacketSize;

    /// <summary>The interface id that owns this endpoint. <para>拥有本端点的接口 ID。</para></summary>
    public byte InterfaceId;
}

/// <summary>
/// <c>OH_UsbManager_UsbInterface</c> from <c>BasicServicesKit/ohusb_manager.h</c>.
/// <para><c>BasicServicesKit/ohusb_manager.h</c> 中的 <c>OH_UsbManager_UsbInterface</c>。</para>
/// </summary>
[StructLayout(LayoutKind.Sequential)]
internal struct HarmonyUsbManagerUsbInterface
{
    /// <summary>The unique interface id. <para>接口唯一 ID。</para></summary>
    public byte Id;

    /// <summary>Interface class. <para>接口类代码。</para></summary>
    public byte Class;

    /// <summary>Interface subclass. <para>接口子类代码。</para></summary>
    public byte SubClass;

    /// <summary>Interface protocol. <para>接口协议代码。</para></summary>
    public byte Protocol;

    /// <summary>Alternate setting. <para>备用设置。</para></summary>
    public byte AlternateSetting;

    /// <summary>Endpoint count. <para>端点数量。</para></summary>
    public uint EndpointCount;

    /// <summary>The endpoint array. <para>端点数组。</para></summary>
    public IntPtr Endpoints;
}

/// <summary>
/// <c>OH_UsbManager_UsbConfig</c> from <c>BasicServicesKit/ohusb_manager.h</c>.
/// <para><c>BasicServicesKit/ohusb_manager.h</c> 中的 <c>OH_UsbManager_UsbConfig</c>。</para>
/// </summary>
[StructLayout(LayoutKind.Sequential)]
internal struct HarmonyUsbManagerUsbConfig
{
    /// <summary>The configuration id. <para>配置 ID。</para></summary>
    public byte Id;

    /// <summary>Configuration attributes. <para>配置属性。</para></summary>
    public byte Attributes;

    /// <summary>Maximum power draw. <para>最大取电。</para></summary>
    public byte MaxPower;

    /// <summary>The configuration name. <para>配置名称。</para></summary>
    public IntPtr Name;

    /// <summary>Whether the device may remote-wake. <para>设备是否可远程唤醒。</para></summary>
    public byte IsRemoteWakeup;

    /// <summary>Whether the device is self-powered. <para>设备是否自供电。</para></summary>
    public byte IsSelfPowered;

    /// <summary>Interface count. <para>接口数量。</para></summary>
    public uint InterfaceCount;

    /// <summary>The interface array. <para>接口数组。</para></summary>
    public IntPtr Interfaces;
}

/// <summary>
/// <c>OH_UsbManager_UsbDevice</c> from <c>BasicServicesKit/ohusb_manager.h</c>.
/// <para><c>BasicServicesKit/ohusb_manager.h</c> 中的 <c>OH_UsbManager_UsbDevice</c>。</para>
/// </summary>
[StructLayout(LayoutKind.Sequential)]
internal struct HarmonyUsbManagerUsbDevice
{
    /// <summary>Bus number. <para>总线号。</para></summary>
    public byte BusNum;

    /// <summary>Device address. <para>设备地址。</para></summary>
    public byte DevAddress;

    /// <summary>The serial string. <para>序列号字符串。</para></summary>
    public IntPtr Serial;

    /// <summary>The device name, in <c>bus-devAddress</c> form. <para>设备名，形式为 <c>总线号-设备地址</c>。</para></summary>
    public IntPtr Name;

    /// <summary>The manufacturer string. <para>厂商字符串。</para></summary>
    public IntPtr ManufacturerName;

    /// <summary>The product string. <para>产品字符串。</para></summary>
    public IntPtr ProductName;

    /// <summary>The version string. <para>版本字符串。</para></summary>
    public IntPtr Version;

    /// <summary>The vendor id. <para>厂商 ID。</para></summary>
    public ushort VendorId;

    /// <summary>The product id. <para>产品 ID。</para></summary>
    public ushort ProductId;

    /// <summary>The device class. <para>设备类代码。</para></summary>
    public byte Class;

    /// <summary>The device subclass. <para>设备子类代码。</para></summary>
    public byte SubClass;

    /// <summary>The device protocol. <para>设备协议代码。</para></summary>
    public byte Protocol;

    /// <summary>The configuration count. <para>配置数量。</para></summary>
    public uint ConfigCount;

    /// <summary>The configuration array. <para>配置数组。</para></summary>
    public IntPtr Configs;
}