using System.Globalization;
using UotanStudio.Comm.Contracts;



namespace UotanStudio.Comm.Transports.Usb.Abstractions;

/// <summary>
/// Builds stable identity keys for USB devices.
/// <para>为 USB 设备构建稳定标识键。</para>
/// </summary>
internal static class UsbDeviceIdentity
{
    /// <summary>
    /// Index of the serial segment in a <see cref="BuildKey"/>-produced key.
    /// <para><see cref="BuildKey"/> 生成的键中序列号段的下标。</para>
    /// </summary>
    private const int SerialSegmentIndex = 7;

    /// <summary>
    /// Index of the device-path segment in a <see cref="BuildKey"/>-produced key.
    /// <para><see cref="BuildKey"/> 生成的键中设备路径段的下标。</para>
    /// </summary>
    private const int DevicePathSegmentIndex = 8;

    /// <summary>
    /// Number of segments in a <see cref="BuildKey"/>-produced key.
    /// <para><see cref="BuildKey"/> 生成的键的分段数。</para>
    /// </summary>
    private const int SegmentCount = 9;

    /// <summary>
    /// Matches a discovery key against the key of an opened session. The serial segment may
    /// differ in casing (Windows registry/device-instance casing vs the USB descriptor casing
    /// of the same serial — verified on real hardware), a discovery key with an absent
    /// serial matches an opened session whether that session left the serial absent or
    /// enriched it (Linux usbfs never reads the serial at discovery time; it is only read by
    /// a control transfer inside <c>CreateHandle</c>, so a device with no serial string
    /// descriptor stays absent on both sides), and a discovery key whose interface class,
    /// subclass or protocol segment is empty accepts whatever the opened session publishes,
    /// because the macOS IOUSBHost finder reads device-level properties only and learns the
    /// interface triple only when the interface is opened. The device path and VID/PID must
    /// always be identical.
    /// <para>匹配发现键与已打开会话的键。序列号段允许大小写差异（Windows 注册表大小写与
    /// USB 描述符大小写不同——真机验证），发现时缺序列号的键与已打开会话匹配时，
    /// 该会话的序列号既允许仍为空、也允许已被补全（Linux usbfs 在发现期从不读序列号，
    /// 只在 <c>CreateHandle</c> 内经控制传输读出，因此没有序列号字符串描述符的设备
    /// 在两侧都为空）；发现键中接口 class、subclass 或 protocol 段为空时，接受已打开会话
    /// 公布的任何值，因为 macOS IOUSBHost 查找器只读设备级属性，只有在接口被打开后才得知
    /// 接口三元组。设备路径与 VID/PID 必须始终一致。</para>
    /// Identity basis while the serial is absent: with no serial on either side the device
    /// path segment is the sole evidence that the opened handle is the enumerated device, so
    /// a discovery key that also lacks a device path matches nothing except a byte-identical
    /// key. Byte-identical keys are accepted by an ordinal short-circuit before any segment
    /// inspection, which is what keeps a backend that reports neither serial nor path usable.
    /// <para>序列号缺失时的身份依据：两侧都无序列号时，设备路径段是"已打开句柄就是被枚举
    /// 设备"的唯一证据，因此同时缺设备路径的发现键除逐字节相同的键之外不匹配任何键。
    /// 逐字节相同的键在检查任何分段之前由序数相等短路接受，这正是既不报序列号也不报路径
    /// 的后端仍可用的原因。</para>
    /// Residual risk: device paths are recycled by the operating system — Linux usbfs uses
    /// <c>/dev/bus/usb/BBB/DDD</c> and macOS IOKit uses <c>Bus X Device Y: VVVV:PPPP</c>, both of
    /// which the kernel reassigns after an unplug/replug or re-enumeration. While the serial
    /// is absent this matcher therefore cannot distinguish "same device" from "a different
    /// device now sitting on the recycled path"; the risk is inherent to path-based matching
    /// and is not introduced by accepting an absent serial, but an absent serial removes the
    /// only corroborating segment. The complete fix is to corroborate with best-evidence
    /// physical identity (container id first, physical port chain second, never VID/PID or
    /// enumeration order), which lives in the device-discovery layer above this transport
    /// abstraction and so is deliberately not referenced here.
    /// <para>残留风险：设备路径会被操作系统回收复用——Linux usbfs 使用
    /// <c>/dev/bus/usb/BBB/DDD</c>，macOS IOKit 使用 <c>Bus X Device Y: VVVV:PPPP</c>，
    /// 两者在拔插或重新枚举后都会被内核重新分配。因此序列号缺失时本匹配器无法区分
    /// "同一台设备"与"另一台设备恰好占用了被回收的路径"；该风险源自基于路径的匹配本身，
    /// 并非由接受空序列号引入，但空序列号移除了唯一可作佐证的段。彻底解法是用最优证据
    /// 物理身份（容器 ID 优先、物理端口链次之，绝不使用 VID/PID 或枚举顺序）加以佐证，
    /// 该原语位于本传输抽象之上的设备发现层，故此处有意不予引用。</para>
    /// </summary>
    /// <param name="requested">A discovery key produced by <see cref="BuildKey"/>. <para>由 <see cref="BuildKey"/> 生成的发现键。</para></param>
    /// <param name="opened">The key of an opened session, also produced by <see cref="BuildKey"/>. <para>已打开会话的键，同样由 <see cref="BuildKey"/> 生成。</para></param>
    /// <returns><see langword="true"/> when both keys denote the same device on the same physical path. <para>两键指向同一路径上的同一设备时返回 <see langword="true"/>。</para></returns>
    internal static bool MatchesOpenedKey(string requested, string opened)
    {
        if (string.Equals(requested, opened, StringComparison.Ordinal)) return true;
        var before = requested.Split('|', SegmentCount);
        var after = opened.Split('|', SegmentCount);
        if (before.Length != SegmentCount || after.Length != SegmentCount) return false;
        for (var i = 0; i < SegmentCount; i++)
        {
            if (i == SerialSegmentIndex)
            {
                if (!SerialSegmentsMatch(before, after)) return false;
            }
            else if (IsInterfaceSegment(i) && before[i].Length == 0)
            {
                continue;
            }
            else if (!string.Equals(before[i], after[i], StringComparison.Ordinal))
            {
                return false;
            }
        }

        return true;
    }

    /// <summary>
    /// Reports whether a key segment carries one of the interface class/subclass/protocol bytes.
    /// <para>判断键分段是否承载接口 class/subclass/protocol 之一。</para>
    /// </summary>
    /// <param name="index">Zero-based key segment index. <para>从零开始的键分段下标。</para></param>
    /// <returns><see langword="true"/> for the three interface-code segments.
    /// <para>三个接口代码分段时为 <see langword="true"/>。</para></returns>
    private static bool IsInterfaceSegment(int index) => index is 4 or 5 or 6;

    /// <summary>
    /// Compares the serial segments of two keys. A serial present at discovery must be
    /// re-found on the opened session, ignoring the casing difference between the Windows
    /// device-instance spelling and the USB descriptor spelling of the same serial. A serial
    /// absent at discovery accepts either state on the opened session, provided the discovery
    /// key carried a device path to anchor the identity; without that path there is no
    /// remaining evidence, so only the byte-identical short-circuit in
    /// <see cref="MatchesOpenedKey"/> can match.
    /// <para>比较两个键的序列号段。发现时存在的序列号必须在已打开会话上重新找到，
    /// 并忽略同一序列号在 Windows 设备实例拼写与 USB 描述符拼写之间的大小写差异。
    /// 发现时缺失的序列号接受已打开会话上的任一状态，前提是发现键携带了用于锚定身份的
    /// 设备路径；缺少该路径时已无任何剩余证据，只有 <see cref="MatchesOpenedKey"/>
    /// 中逐字节相同的短路才能匹配。</para>
    /// </summary>
    /// <param name="before">The discovery key segments. <para>发现键的分段。</para></param>
    /// <param name="after">The opened-session key segments. <para>已打开会话键的分段。</para></param>
    /// <returns><see langword="true"/> when the serial segments are consistent with one physical device. <para>序列号段与同一台物理设备一致时返回 <see langword="true"/>。</para></returns>
    private static bool SerialSegmentsMatch(string[] before, string[] after)
    {
        if (before[SerialSegmentIndex].Length != 0)
        {
            return string.Equals(before[SerialSegmentIndex], after[SerialSegmentIndex], StringComparison.OrdinalIgnoreCase);
        }

        return before[DevicePathSegmentIndex].Length != 0;
    }

    /// <summary>
    /// Creates a stable key that can be used for reopen, monitoring, or deduplication.
    /// <para>创建可用于重连、监视或去重的稳定键。</para>
    /// </summary>
    /// <param name="info">The device metadata. <para>设备元数据。</para></param>
    /// <returns>A stable identity string. <para>稳定标识字符串。</para></returns>
    public static string BuildKey(UsbDeviceInfo info)
    {
        ArgumentNullException.ThrowIfNull(info);

        var serial = info.SerialNumber ?? string.Empty;
        var devicePath = info.DevicePath ?? string.Empty;

        return string.Join("|",
        [
            info.ApiName,
            info.SourceApiKind.ToString(),
            info.VendorId.ToString("X4"),
            info.ProductId.ToString("X4"),
            FormatHexByte(info.InterfaceClass),
            FormatHexByte(info.InterfaceSubClass),
            FormatHexByte(info.InterfaceProtocol),
            serial,
            devicePath
        ]);
    }

    /// <summary>
    /// Builds a backend-independent physical identity key so the same physical device deduplicates across every native backend. Based on VID/PID, interface class, subclass and serial; the interface protocol is excluded so a mode change reports as metadata changed, not remove and add. A Windows composite interface path additionally contributes its <c>&amp;mi_XX</c> interface number, so sibling interfaces that share the class/subclass triple and serial keep distinct keys.
    /// <para>构建与后端无关的物理标识键，使同一物理设备在所有原生后端之间去重。依据 VID/PID、接口 class/subclass 与序列号；排除接口 PROTOCOL，使模式变化报告为元数据变更而非删除加新增。Windows 复合接口路径还会带上 <c>&amp;mi_XX</c> 接口号，使共享 class/subclass 三元组与序列号的同级接口保持不同键。</para>
    /// </summary>
    /// <param name="info">The device metadata. <para>设备元数据。</para></param>
    /// <returns>A backend-independent physical identity string. <para>与后端无关的物理标识字符串。</para></returns>
    public static string BuildPhysicalKey(UsbDeviceInfo info)
    {
        ArgumentNullException.ThrowIfNull(info);

        var serial = string.IsNullOrEmpty(info.SerialNumber) || info.SerialNumber == "UNKNOWN"
            ? info.ApiName + ":" + NormalizeInterfacePath(info.DevicePath) : info.SerialNumber;

        var key = string.Join("|",
        [
            info.VendorId.ToString("X4"),
            info.ProductId.ToString("X4"),
            FormatHexByte(info.InterfaceClass),
            FormatHexByte(info.InterfaceSubClass),
            serial
        ]);
        return ReadInterfaceNumber(info.DevicePath) is byte interfaceNumber
            ? key + "|MI" + interfaceNumber.ToString("X2", CultureInfo.InvariantCulture)
            : key;
    }

    /// <summary>
    /// Reads the composite interface number embedded in a Windows device interface path
    /// (<c>&amp;mi_XX</c>), so interfaces that share VID/PID, class/subclass and serial keep distinct
    /// physical keys; the interface class GUID suffix never takes part.
    /// <para>读取 Windows 设备接口路径中的复合接口号（<c>&amp;mi_XX</c>），使共享 VID/PID、class/subclass
    /// 与序列号的接口保持不同物理键；接口类 GUID 后缀不参与。</para>
    /// </summary>
    private static byte? ReadInterfaceNumber(string? devicePath)
    {
        if (string.IsNullOrEmpty(devicePath))
        {
            return null;
        }

        var marker = devicePath.IndexOf("&mi_", StringComparison.OrdinalIgnoreCase);
        if (marker < 0 || marker + 6 > devicePath.Length)
        {
            return null;
        }

        return byte.TryParse(devicePath.AsSpan(marker + 4, 2), NumberStyles.HexNumber, CultureInfo.InvariantCulture,
            out var interfaceNumber) ? interfaceNumber : null;
    }

    /// <summary>
    /// Renders one optional interface byte as two uppercase hexadecimal characters, so every
    /// identity segment keeps the exact width <see cref="TryParseKeyFilter"/> expects.
    /// <para>把一个可选的接口字节渲染为两个大写十六进制字符，使每个标识分段都保持
    /// <see cref="TryParseKeyFilter"/> 所要求的精确宽度。</para>
    /// </summary>
    /// <param name="value">The byte the backend reported, or <see langword="null"/> when absent.
    /// <para>后端上报的字节；缺失时为 <see langword="null"/>。</para></param>
    /// <returns>The two-character uppercase hex text, or an empty string when absent.
    /// <para>两个字符的大写十六进制文本；缺失时为空字符串。</para></returns>
    private static string FormatHexByte(byte? value) =>
        value is { } number
            ? string.Create(2, number, static (span, byteValue) => byteValue.TryFormat(span, out _, "X2"))
            : string.Empty;

    /// <summary>
    /// Collapses the per-driver <c>#{interface-class-guid}</c> suffix on Windows device
    /// interface paths so the same physical function registered under several interface
    /// GUIDs (e.g. a fastboot node without a serial exposing WinUSB under two GUIDs) maps
    /// to one physical identity. The instance id before the suffix (including the
    /// <c>&amp;mi_</c> interface number on composite devices) is preserved, so genuinely
    /// distinct devices or distinct interfaces never merge.
    /// <para>去除 Windows 设备接口路径末尾的 <c>#{接口类 GUID}</c> 后缀，使同一物理功能在同一
    /// 节点下注册多个接口 GUID（例如无序列号的 fastboot 节点在 WinUSB 下挂两个 GUID）映射为
    /// 单一物理标识。后缀之前的实例 ID（含复合设备上的 <c>&amp;mi_</c> 接口号）被保留，
    /// 因此真正不同的设备或不同接口不会被合并。</para>
    /// </summary>
    private static string NormalizeInterfacePath(string devicePath)
    {
        if (string.IsNullOrEmpty(devicePath)) return devicePath;
        var marker = devicePath.IndexOf("#{", StringComparison.OrdinalIgnoreCase);
        return marker < 0 ? devicePath : devicePath[..marker];
    }

    /// <summary>
    /// Rebuilds a device filter from a physical key, carrying the VID/PID and the interface triple forward so a by-key open binds the same interface the key was produced from. A key whose interface segment is FF|42|01 must not fall back to the first bulk interface of a composite device.
    /// <para>由物理键重建设备过滤器，把 VID/PID 与接口三元组原样带上，使按键打开时绑定生成该键的同一接口。接口段为 FF|42|01 的键不得回退到复合设备的首个 bulk 接口。</para>
    /// </summary>
    /// <param name="deviceKey">A key produced by <see cref="BuildKey"/>. <para>由 <see cref="BuildKey"/> 生成的键。</para></param>
    /// <returns>A filter, or <c>null</c> when the key cannot be parsed. <para>过滤器；无法解析时返回 <c>null</c>。</para></returns>
    public static UsbDeviceFilter? TryParseKeyFilter(string deviceKey)
    {
        if (string.IsNullOrWhiteSpace(deviceKey))
        {
            return null;
        }

        var parts = deviceKey.Split('|', 9);
        if (parts.Length < 7)
        {
            return null;
        }

        var filter = new UsbDeviceFilter();
        if (ushort.TryParse(parts[2], NumberStyles.HexNumber, CultureInfo.InvariantCulture, out var vid))
        {
            filter.VendorId = vid;
        }

        if (ushort.TryParse(parts[3], NumberStyles.HexNumber, CultureInfo.InvariantCulture, out var pid))
        {
            filter.ProductId = pid;
        }

        if (byte.TryParse(parts[4], NumberStyles.HexNumber, CultureInfo.InvariantCulture, out var ifClass))
        {
            filter.InterfaceClass = ifClass;
        }

        if (byte.TryParse(parts[5], NumberStyles.HexNumber, CultureInfo.InvariantCulture, out var ifSubClass))
        {
            filter.InterfaceSubClass = ifSubClass;
        }

        if (byte.TryParse(parts[6], NumberStyles.HexNumber, CultureInfo.InvariantCulture, out var ifProtocol))
        {
            filter.InterfaceProtocol = ifProtocol;
        }

        if (parts.Length == 9)
        {
            filter.DevicePathEquals = parts[8];
            filter.DevicePathContains = parts[8];
            if (!string.IsNullOrEmpty(parts[7]) && parts[7] != "UNKNOWN") filter.SerialNumber = parts[7];
        }
        return filter;
    }
}