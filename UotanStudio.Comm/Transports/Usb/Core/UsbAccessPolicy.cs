using UotanStudio.Comm.Contracts;



namespace UotanStudio.Comm.Transports.Usb.Core;

/// <summary>Guards debug interfaces before a native USB handle is opened.</summary>
internal static class UsbAccessPolicy
{
    private static Action<byte?, byte?, byte?, string?>? _check;

    internal static void Configure(Action<byte?, byte?, byte?, string?> check)
        => Volatile.Write(ref _check, check ?? throw new ArgumentNullException(nameof(check)));

    internal static void RequireDirect(UsbDeviceInfo info)
        => RequireDirect(info.InterfaceClass, info.InterfaceSubClass, info.InterfaceProtocol, info.SerialNumber);

    internal static void RequireDirect(byte? interfaceClass, byte? subclass, byte? protocol, string? serial = null)
        => RequireDirect(interfaceClass, subclass, protocol, serial, Volatile.Read(ref _check));

    /// <summary>
    /// Applies the supplied ownership check, or fails closed on debug-bridge interfaces when no check is configured.
    /// The AOSP ADB Debug Cable interface (<c>0xDC/0x02/1</c>) is an ADB debug interface just like the ADB gadget
    /// (<c>0xff/0x42/1</c>) and HDC (<c>0xff/0x50/1</c>) triples.
    /// <para>应用传入的归属检查；未配置时对调试桥接口按失败关闭处理。AOSP ADB Debug Cable 接口
    /// （<c>0xDC/0x02/1</c>）与 ADB gadget（<c>0xff/0x42/1</c>）、HDC（<c>0xff/0x50/1</c>）一样都是调试接口。</para>
    /// </summary>
    internal static void RequireDirect(byte? interfaceClass, byte? subclass, byte? protocol, string? serial,
        Action<byte?, byte?, byte?, string?>? configuredCheck)
    {
        if (configuredCheck is { } check)
        {
            check(interfaceClass, subclass, protocol, serial);
            return;
        }

        if (IsDebugBridgeInterface(interfaceClass, subclass, protocol))
        {
            throw new IOException("Debug USB ownership cannot be checked before device services are initialized.");
        }
    }

    /// <summary>
    /// Reports whether the class/subclass/protocol triple is one of the debug-bridge interfaces that may only be
    /// opened after the ownership policy has run: ADB (<c>ff/42/01</c>), HDC (<c>ff/50/01</c>) and the AOSP ADB
    /// Debug Cable (<c>DC/02/01</c>).
    /// <para>报告类/子类/协议三元组是否属于必须在归属策略运行后才能打开的调试桥接口：ADB（<c>ff/42/01</c>）、
    /// HDC（<c>ff/50/01</c>）与 AOSP ADB Debug Cable（<c>DC/02/01</c>）。</para>
    /// </summary>
    internal static bool IsDebugBridgeInterface(byte? interfaceClass, byte? subclass, byte? protocol)
        => protocol == 1 && ((interfaceClass == 0xff && subclass is 0x42 or 0x50)
            || (interfaceClass == 0xDC && subclass == 0x02));
}