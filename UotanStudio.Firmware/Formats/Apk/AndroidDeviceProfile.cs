using System.Globalization;

namespace UotanStudio.Firmware.Formats.Apk;

/// <summary>
/// Target Android device capabilities used to prune resource and split APK configurations.
/// <para>用于裁剪资源与 split APK 配置的目标 Android 设备能力画像。</para>
/// </summary>
public sealed record AndroidDeviceProfile
{
    /// <summary>Supported ABI names in device preference order, for example <c>arm64-v8a</c>.
    /// <para>按设备优先级排列的受支持 ABI 名称，例如 <c>arm64-v8a</c>。</para>
    /// </summary>
    /// <value>The ABI list; empty when unknown. <para>ABI 列表；未知时为空。</para></value>
    public IReadOnlyList<string> SupportedAbis { get; init; } = [];

    /// <summary>Screen density in dots per inch (dpi).
    /// <para>屏幕密度（每英寸点数）。</para>
    /// </summary>
    /// <value>The density; 0 when unknown. <para>密度；未知时为 0。</para></value>
    public int DensityDpi { get; init; }

    /// <summary>Device locales and primary languages, lower-case, as produced by <see cref="ParseGetpropOutput"/>.
    /// <para>设备区域设置与主语言（小写），由 <see cref="ParseGetpropOutput"/> 生成。</para>
    /// </summary>
    /// <value>The locale list; empty when unknown. <para>区域设置列表；未知时为空。</para></value>
    public IReadOnlyList<string> Languages { get; init; } = [];

    /// <summary>Android SDK level of the device.
    /// <para>设备的 Android SDK 级别。</para>
    /// </summary>
    /// <value>The SDK level; 0 when unknown. <para>SDK 级别；未知时为 0。</para></value>
    public int SdkVersion { get; init; }

    /// <summary>A profile with no known capabilities; pruning keeps every configuration.
    /// <para>没有任何已知能力的画像；裁剪时保留全部配置。</para>
    /// </summary>
    /// <value>An empty profile with defaults. <para>使用默认值的空画像。</para></value>
    public static AndroidDeviceProfile Unknown { get; } = new();

    /// <summary>Shell probe command whose six output lines are parsed by <see cref="ParseGetpropOutput"/>.
    /// <para>探测命令；其六行输出由 <see cref="ParseGetpropOutput"/> 解析。</para></summary>
    /// <value>The fixed semicolon-separated getprop command. <para>固定的分号分隔 getprop 命令。</para></value>
    public const string GetpropProbeCommand = "getprop ro.product.cpu.abilist; getprop ro.product.cpu.abi; getprop ro.sf.lcd_density; getprop ro.build.version.sdk; getprop persist.sys.locale; getprop ro.product.locale";

    /// <summary>
    /// Parses the six-line output of <see cref="GetpropProbeCommand"/> into a profile, accepting CRLF line endings and empty
    /// property lines; the ABI list falls back to the single ABI line, and locales contribute their lower-case full form and
    /// primary language in order without duplicates.
    /// <para>解析 <see cref="GetpropProbeCommand"/> 的六行输出为设备画像：接受 CRLF 与空属性行；ABI 列表为空时回退到单个 ABI 行；
    /// 区域设置按顺序生成小写完整形式与主语言并去重。</para>
    /// </summary>
    /// <param name="output">Raw command output; <see langword="null"/>, blank, fewer than six lines or non-numeric density/SDK yields <see cref="Unknown"/>.
    /// <para>原始命令输出；为 <see langword="null"/>、空白、不足六行或密度/SDK 非数字时返回 <see cref="Unknown"/>。</para></param>
    /// <returns>The parsed profile, or <see cref="Unknown"/> when nothing usable can be parsed.
    /// <para>解析后的画像；无法解析出任何有效内容时返回 <see cref="Unknown"/>。</para></returns>
    public static AndroidDeviceProfile ParseGetpropOutput(string? output)
    {
        if (string.IsNullOrWhiteSpace(output))
        {
            return Unknown;
        }

        var normalized = output.Replace("\r\n", "\n", StringComparison.Ordinal).Replace('\r', '\n');
        var lines = normalized.Split('\n');
        var count = lines.Length;
        while (count > 6 && lines[count - 1].Length == 0)
        {
            count--;
        }
        while (count > 6 && string.IsNullOrWhiteSpace(lines[count - 1]))
        {
            count--;
        }
        if (count != 6)
        {
            return Unknown;
        }

        var abiListLine = lines[0].Trim();
        var abiLine = lines[1].Trim();
        var densityLine = lines[2].Trim();
        var sdkLine = lines[3].Trim();
        var localeLine = lines[4].Trim();
        var productLocaleLine = lines[5].Trim();

        var abis = new List<string>();
        if (abiListLine.Length > 0)
        {
            foreach (var part in abiListLine.Split(',', StringSplitOptions.RemoveEmptyEntries | StringSplitOptions.TrimEntries))
            {
                if (part.Length > 0 && !abis.Contains(part, StringComparer.OrdinalIgnoreCase))
                {
                    abis.Add(part);
                }
            }
        }
        if (abis.Count == 0 && abiLine.Length > 0)
        {
            abis.Add(abiLine);
        }

        var density = 0;
        if (densityLine.Length > 0
            && (!int.TryParse(densityLine, NumberStyles.Integer, CultureInfo.InvariantCulture, out density) || density < 0))
        {
            return Unknown;
        }
        var sdk = 0;
        if (sdkLine.Length > 0
            && (!int.TryParse(sdkLine, NumberStyles.Integer, CultureInfo.InvariantCulture, out sdk) || sdk < 0))
        {
            return Unknown;
        }

        var languages = new List<string>();
        var seen = new HashSet<string>(StringComparer.Ordinal);
        AddLocale(localeLine);
        AddLocale(productLocaleLine);
        if (abis.Count == 0 && density == 0 && sdk == 0 && languages.Count == 0)
        {
            return Unknown;
        }
        return new AndroidDeviceProfile
        {
            SupportedAbis = abis,
            DensityDpi = density,
            Languages = languages,
            SdkVersion = sdk
        };

        void AddLocale(string value)
        {
            if (string.IsNullOrWhiteSpace(value))
            {
                return;
            }
            var locale = value.Trim().Replace('_', '-').ToLowerInvariant();
            if (locale.Length == 0)
            {
                return;
            }
            if (seen.Add(locale))
            {
                languages.Add(locale);
            }
            var separator = locale.IndexOf('-');
            var primary = separator > 0 ? locale[..separator] : locale;
            if (primary.Length > 0 && seen.Add(primary))
            {
                languages.Add(primary);
            }
        }
    }
}