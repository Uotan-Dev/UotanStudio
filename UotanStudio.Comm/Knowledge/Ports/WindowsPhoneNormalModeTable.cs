namespace UotanStudio.Comm.Knowledge.Ports;

internal static class WindowsPhoneNormalModeTable
{
    internal const string ProtocolToken = "windowsphone";

    internal const string IpOverUsbProtocolToken = "ipoverusb";

    internal const byte IpOverUsbInterfaceNumber = 1;

    internal const byte OldCombiInterfaceNumber = 2;

    internal readonly record struct Entry(ushort VendorId, ushort ProductId, byte InterfaceNumber,
        byte? OldCombiInterfaceNumber);

    internal static readonly Entry[] Entries =
    [
        new(0x0421, 0x0661, 3, 2),
        new(0x0421, 0x06FC, 3, 2),
        new(0x045E, 0x0A00, 3, 2),
        new(0x0421, 0x0660, 4, null),
        new(0x0421, 0x0713, 4, null),
        new(0x045E, 0x0A01, 4, null),
    ];

    private static readonly (ushort VendorId, ushort ProductId)[] IpOverUsbPairs =
    [
        (0x0421, 0x0661),
        (0x0421, 0x06FC),
        (0x045E, 0x0A00),
    ];

    /// <summary>Resolves the NewCombi interface number of one vendor/product pair.
    /// <para>解析某个厂商/产品组合的 NewCombi 接口号。</para>
    /// </summary>
    /// <param name="vendorId">USB vendor id. <para>USB 厂商 ID。</para></param>
    /// <param name="productId">USB product id, or <see langword="null"/> when unknown.
    /// <para>USB 产品 ID；未知时为 <see langword="null"/>。</para></param>
    /// <param name="interfaceNumber">Receives the NewCombi interface number when the pair is known.
    /// <para>组合已知时接收 NewCombi 接口号。</para></param>
    /// <returns><see langword="true"/> when the pair is a known normal-mode Lumia pair.
    /// <para>组合为已知正常模式 Lumia 组合时为 <see langword="true"/>。</para></returns>
    internal static bool TryGetNewCombiInterface(ushort vendorId, ushort? productId, out byte interfaceNumber)
    {
        if (productId is ushort product)
        {
            foreach (var entry in Entries)
            {
                if (entry.VendorId == vendorId && entry.ProductId == product)
                {
                    interfaceNumber = entry.InterfaceNumber;
                    return true;
                }
            }
        }

        interfaceNumber = 0;
        return false;
    }

    /// <summary>Reports whether one observed interface number is the NewCombi interface of a known pair.
    /// <para>报告某个观测到的接口号是否为某个已知组合的 NewCombi 接口。</para>
    /// </summary>
    /// <param name="vendorId">USB vendor id. <para>USB 厂商 ID。</para></param>
    /// <param name="productId">USB product id, or <see langword="null"/> when unknown.
    /// <para>USB 产品 ID；未知时为 <see langword="null"/>。</para></param>
    /// <param name="interfaceNumber">Observed interface number, or <see langword="null"/> when unknown.
    /// <para>已观测的接口号；未知时为 <see langword="null"/>。</para></param>
    /// <returns><see langword="true"/> only for the exact NewCombi interface of a table row.
    /// <para>仅为表内行的精确 NewCombi 接口时返回 <see langword="true"/>。</para></returns>
    internal static bool IsNewCombiInterface(ushort vendorId, ushort? productId, byte? interfaceNumber)
        => interfaceNumber is byte number
            && TryGetNewCombiInterface(vendorId, productId, out var expected)
            && number == expected;

    /// <summary>
    /// Resolves the IpOverUsb interface number of one verified vendor/product pair.
    /// <para>解析一个已验证厂商/产品组合的 IpOverUsb 接口号。</para>
    /// </summary>
    /// <param name="vendorId">USB vendor id. <para>USB 厂商 ID。</para></param>
    /// <param name="productId">USB product id, or <see langword="null"/> when unknown.
    /// <para>USB 产品 ID；未知时为 <see langword="null"/>。</para></param>
    /// <param name="interfaceNumber">Receives <c>MI_01</c> when the pair is claimed. <para>组合被认领时接收 <c>MI_01</c>。</para></param>
    /// <returns><see langword="true"/> only for a pair whose IpOverUsb interface is verified.
    /// <para>仅为已验证 IpOverUsb 接口的组合时返回 <see langword="true"/>。</para></returns>
    internal static bool TryGetIpOverUsbInterface(ushort vendorId, ushort? productId, out byte interfaceNumber)
    {
        if (productId is ushort product)
        {
            foreach (var pair in IpOverUsbPairs)
            {
                if (pair.VendorId == vendorId && pair.ProductId == product)
                {
                    interfaceNumber = IpOverUsbInterfaceNumber;
                    return true;
                }
            }
        }

        interfaceNumber = 0;
        return false;
    }

    /// <summary>
    /// Reports whether one observed interface number is the IpOverUsb interface of a verified pair.
    /// <para>报告某个观测到的接口号是否为已验证组合的 IpOverUsb 接口。</para>
    /// </summary>
    /// <param name="vendorId">USB vendor id. <para>USB 厂商 ID。</para></param>
    /// <param name="productId">USB product id, or <see langword="null"/> when unknown.
    /// <para>USB 产品 ID；未知时为 <see langword="null"/>。</para></param>
    /// <param name="interfaceNumber">Observed interface number, or <see langword="null"/> when unknown.
    /// <para>已观测的接口号；未知时为 <see langword="null"/>。</para></param>
    /// <returns><see langword="true"/> only for the <c>MI_01</c> interface of a verified pair.
    /// <para>仅为已验证组合的 <c>MI_01</c> 接口时返回 <see langword="true"/>。</para></returns>
    internal static bool IsIpOverUsbInterface(ushort vendorId, ushort? productId, byte? interfaceNumber)
        => interfaceNumber is byte number
            && number == IpOverUsbInterfaceNumber
            && TryGetIpOverUsbInterface(vendorId, productId, out _);

    /// <summary>
    /// Resolves the old Combi interface number of one vendor/product pair that claims one.
    /// <para>解析一个认领旧 Combi 接口的厂商/产品组合的旧 Combi 接口号。</para>
    /// </summary>
    /// <param name="vendorId">USB vendor id. <para>USB 厂商 ID。</para></param>
    /// <param name="productId">USB product id, or <see langword="null"/> when unknown.
    /// <para>USB 产品 ID；未知时为 <see langword="null"/>。</para></param>
    /// <param name="interfaceNumber">Receives <c>MI_02</c> when the pair claims an old Combi interface.
    /// <para>组合认领旧 Combi 接口时接收 <c>MI_02</c>。</para></param>
    /// <returns><see langword="true"/> only for a pair with an old Combi interface.
    /// <para>仅为带旧 Combi 接口的组合时返回 <see langword="true"/>。</para></returns>
    internal static bool TryGetOldCombiInterface(ushort vendorId, ushort? productId, out byte interfaceNumber)
    {
        if (productId is ushort product)
        {
            foreach (var entry in Entries)
            {
                if (entry.VendorId == vendorId && entry.ProductId == product
                    && entry.OldCombiInterfaceNumber is byte oldCombi)
                {
                    interfaceNumber = oldCombi;
                    return true;
                }
            }
        }

        interfaceNumber = 0;
        return false;
    }

    /// <summary>
    /// Reports whether one observed interface number is the old Combi interface of a claiming pair.
    /// <para>报告某个观测到的接口号是否为某个认领组合的旧 Combi 接口。</para>
    /// </summary>
    /// <param name="vendorId">USB vendor id. <para>USB 厂商 ID。</para></param>
    /// <param name="productId">USB product id, or <see langword="null"/> when unknown.
    /// <para>USB 产品 ID；未知时为 <see langword="null"/>。</para></param>
    /// <param name="interfaceNumber">Observed interface number, or <see langword="null"/> when unknown.
    /// <para>已观测的接口号；未知时为 <see langword="null"/>。</para></param>
    /// <returns><see langword="true"/> only for the <c>MI_02</c> old Combi interface of a claiming pair.
    /// <para>仅为认领组合的 <c>MI_02</c> 旧 Combi 接口时返回 <see langword="true"/>。</para></returns>
    internal static bool IsOldCombiInterface(ushort vendorId, ushort? productId, byte? interfaceNumber)
        => interfaceNumber is byte number
            && number == OldCombiInterfaceNumber
            && TryGetOldCombiInterface(vendorId, productId, out _);
}