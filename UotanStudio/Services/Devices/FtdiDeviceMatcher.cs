namespace UotanStudio.Services.Devices;

/// <summary>
/// Maps a USB topology row or a detected-device card onto the live FTDI descriptor that owns its
/// configuration area. A descriptor is returned only when the reported vendor/product pair agrees and
/// either the serial or the instance id identifies one chip. A D2XX channel suffix on the descriptor
/// serial (for example FT2232HLA for the USB serial FT2232HL) is ignored, because both channels share one
/// EEPROM. The single-candidate fallback applies only when the row reported no identity at all: a row
/// that names a chip but matches nothing never claims a stranger's configuration.
/// <para>把 USB 拓扑行或已检测设备卡片映射到拥有其配置区的在线 FTDI 描述。仅当上报的厂商/产品组合一致，且
/// 序列号或实例 ID 指向某一颗芯片时才返回描述。描述序列号上的 D2XX 通道后缀（例如 USB 序列号为 FT2232HL 时的
/// FT2232HLA）会被忽略，因为两个通道共享同一 EEPROM。单候选兜底只在行完全未上报身份时适用：行指名了芯片却无人应答时，
/// 绝不认领其它芯片的配置。</para>
/// </summary>
public static class FtdiDeviceMatcher
{
    /// <summary>
    /// Finds the descriptor belonging to one topology row or device card.
    /// <para>查找属于某个拓扑行或设备卡片的描述。</para>
    /// </summary>
    /// <param name="devices">The reachable FTDI chips. <para>可到达的 FTDI 芯片。</para></param>
    /// <param name="vendorId">The vendor id reported by the row, when it has one.
    /// <para>行上报的厂商 ID（若有）。</para></param>
    /// <param name="productId">The product id reported by the row, when it has one.
    /// <para>行上报的产品 ID（若有）。</para></param>
    /// <param name="serialNumber">The serial reported by the row, when it has one.
    /// <para>行上报的序列号（若有）。</para></param>
    /// <param name="instanceId">The host instance id reported by the row, when it has one.
    /// <para>行上报的宿主实例 ID（若有）。</para></param>
    /// <returns>The matching descriptor, or <see langword="null"/> when none can be identified safely.
    /// A reported identity that matches no candidate is never replaced by the sole remaining chip.
    /// <para>匹配的描述；无法安全确定时为 <see langword="null"/>。已上报的身份无人匹配时，绝不用唯一候选替代。</para></returns>
    public static UotanStudio.Comm.Protocols.Ftdi.FtdiDeviceDescriptor? Match(
        IReadOnlyList<UotanStudio.Comm.Protocols.Ftdi.FtdiDeviceDescriptor> devices,
        ushort? vendorId,
        ushort? productId,
        string? serialNumber,
        string? instanceId)
    {
        if (devices.Count == 0)
        {
            return null;
        }

        List<UotanStudio.Comm.Protocols.Ftdi.FtdiDeviceDescriptor> candidates = [];
        foreach (var device in devices)
        {
            if (vendorId is ushort vendor && device.VendorId != vendor)
            {
                continue;
            }

            if (productId is ushort product && device.ProductId != product)
            {
                continue;
            }

            candidates.Add(device);
        }

        if (candidates.Count == 0)
        {
            return null;
        }

        var hasIdentity = false;
        if (serialNumber is { Length: > 0 } serial)
        {
            hasIdentity = true;
            foreach (var device in candidates)
            {
                if (string.Equals(device.SerialNumber, serial, StringComparison.OrdinalIgnoreCase))
                {
                    return device;
                }
            }

            foreach (var device in candidates)
            {
                var deviceSerial = device.SerialNumber;
                if (string.Equals(deviceSerial, serial, StringComparison.OrdinalIgnoreCase) ||
                    string.Equals(StripChannelSuffix(deviceSerial), serial, StringComparison.OrdinalIgnoreCase))
                {
                    return device;
                }
            }
        }

        if (instanceId is { Length: > 0 } instance)
        {
            hasIdentity = true;
            foreach (var device in candidates)
            {
                if (device.DeviceInstanceId is { Length: > 0 } id &&
                    string.Equals(id, instance, StringComparison.OrdinalIgnoreCase))
                {
                    return device;
                }
            }
        }

        return !hasIdentity && candidates.Count == 1 ? candidates[0] : null;
    }

    private static string StripChannelSuffix(string serial)
        => serial.Length > 1 && char.IsAsciiLetter(serial[^1]) ? serial[..^1] : serial;
}