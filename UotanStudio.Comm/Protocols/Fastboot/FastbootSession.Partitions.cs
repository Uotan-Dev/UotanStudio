using System.Collections.Frozen;
using System.Globalization;
using UotanStudio.Comm.Protocols.Fastboot.Images;


namespace UotanStudio.Comm.Protocols.Fastboot;

public sealed partial class FastbootSession
{
    /// <summary>
    /// Checks whether the specified partition has A/B slots.
    /// <para>检查指定分区是否具有 A/B 槽位。</para>
    /// Only a confirmed <c>yes</c> is cached; a transient failure (FAIL reply, timeout) leaves the entry
    /// uncached so a later call retries instead of permanently resolving the partition to its slot-less name.
    /// <para>只有确认的 <c>yes</c> 才会缓存；瞬态失败（FAIL 应答、超时）不会写入缓存，后续调用会重试，
    /// 而不会把分区永久解析为无槽位名称。</para>
    /// A name carrying a colon separator (for example <c>vendor_boot:default</c>) is probed by its first
    /// token, matching the bootloader's slot suffix placement before the separator.
    /// <para>带冒号分隔符的名称（如 <c>vendor_boot:default</c>）按首个词元探测，与 bootloader 把槽位后缀
    /// 放在分隔符之前的规则一致。</para>
    /// </summary>
    /// <param name="partition">Partition name to probe. <para>要探测的分区名。</para></param>
    /// <returns><see langword="true"/> when the device reports <c>yes</c>; empty <paramref name="partition"/> returns <see langword="false"/>. Positive results are cached per partition.
    /// <para>设备报告 <c>yes</c> 时返回 <see langword="true"/>；<paramref name="partition"/> 为空时返回 <see langword="false"/>。肯定结果按分区缓存。</para></returns>
    public bool HasSlot(string partition)
    {
        using var exchange = EnterExchange();
        if (string.IsNullOrEmpty(partition))
        {
            return false;
        }

        var token = FirstPartitionToken(partition);
        if (_hasSlotCache.TryGetValue(token, out var has))
        {
            return has;
        }

        if (GetVariable(FastbootConstants.VarHasSlotPrefix + token) == "yes")
        {
            _hasSlotCache[token] = true;
            return true;
        }

        return false;
    }

    /// <summary>
    /// Gets the current active slot suffix (e.g. "a" or "b").
    /// <para>获取当前活跃槽位后缀（如 "a" 或 "b"）。</para>
    /// </summary>
    /// <returns>The active slot suffix with any leading underscore removed; empty when the device reports none.
    /// <para>去除前导下划线后的活跃槽位后缀；设备未上报时为空。</para></returns>
    public string GetCurrentSlot()
    {
        using var exchange = EnterExchange();
        var slot = GetVariable(FastbootConstants.VarCurrentSlot);
        return slot.StartsWith('_') ? slot[1..] : slot;
    }

    /// <summary>
    /// Resolves a partition name against A/B slots with exactly the rules used by
    /// <see cref="FlashPartition"/>.
    /// <para>使用与 <see cref="FlashPartition"/> 完全相同的规则按 A/B 槽位解析分区名。</para>
    /// An explicit slot suffix is authoritative and returned unchanged, a slot-capable partition gets the
    /// current active slot appended, and any other name is returned as-is. Callers that issue several
    /// commands for the same target (for example <c>is-logical</c> / <c>resize-logical-partition</c> before
    /// <c>flash:</c>) use this so every command addresses the identical partition.
    /// <para>显式槽位后缀权威且原样返回，支持槽位的分区追加当前活跃槽位，其余名称原样返回。需要对同一
    /// 目标连发多条命令的调用方（如 <c>flash:</c> 前的 <c>is-logical</c> /
    /// <c>resize-logical-partition</c>）借此保证各条命令指向完全相同的分区。</para>
    /// </summary>
    /// <param name="partition">The partition name to resolve. <para>待解析的分区名。</para></param>
    /// <returns>The slot-resolved partition name. <para>槽位解析后的分区名。</para></returns>
    /// <exception cref="FastbootException">The partition is slot-capable but the device did not report the
    /// current slot, so the resolved name cannot be determined safely.
    /// <para>分区支持槽位但设备未上报当前槽位，无法安全确定解析后的名称。</para></exception>
    /// <exception cref="ObjectDisposedException">The session has been disposed. <para>会话已释放。</para></exception>
    public string ResolvePartition(string partition)
    {
        using var exchange = EnterExchange();
        ArgumentException.ThrowIfNullOrEmpty(partition);
        return ResolvePartitionWithSlot(partition);
    }

    /// <summary>
    /// Resolves the target partition name against A/B slots: a name that already carries an explicit
    /// slot suffix (e.g. <c>system_ext_a</c>) is flashed verbatim, so the compound base name is never
    /// re-split or re-suffixed; other slot-capable partitions get the current active slot appended.
    /// For a colon-qualified name only the first token receives the suffix (<c>vendor_boot_a:default</c>),
    /// matching AOSP's partition-name rule. Non-slot partitions are returned unchanged; a slot-capable
    /// partition whose current slot cannot be determined throws instead of silently losing its slot.
    /// <para>按 A/B 槽位解析目标分区名：已带显式槽位后缀的名（如 <c>system_ext_a</c>）按原样刷写，
    /// 绝不拆分或追加第二个后缀；其余支持槽位的分区追加当前活跃槽位；非槽位分区原样返回。</para>
    /// <para>带冒号限定名称只给首个词元追加后缀（<c>vendor_boot_a:default</c>），与 AOSP 分区名规则一致。
    /// 支持槽位但无法确定当前槽位的分区会抛出异常，而不是静默丢失槽位。</para>
    /// </summary>
    private string ResolvePartitionWithSlot(string partition)
    {
        if (string.IsNullOrEmpty(partition))
        {
            return partition;
        }

        var separator = partition.IndexOf(':');
        var token = separator >= 0 ? partition[..separator] : partition;
        if (HasSlotSuffix(token) || !HasSlot(token))
        {
            return partition;
        }

        var suffix = GetCurrentSlot();
        if (string.IsNullOrEmpty(suffix))
        {
            throw new FastbootException(FastbootResponseState.Fail,
                $"failed to identify the current slot for slot-capable partition '{token}'.");
        }

        return separator >= 0
            ? token + "_" + suffix + partition[separator..]
            : partition + "_" + suffix;
    }

    /// <summary>Returns the partition-name token before any colon qualifier. <para>返回任何冒号限定符之前的分区名词元。</para></summary>
    private static string FirstPartitionToken(string partition)
    {
        var separator = partition.IndexOf(':');
        return separator >= 0 ? partition[..separator] : partition;
    }

    /// <summary>
    /// Determines whether a partition name already ends with an A/B slot suffix (e.g. "boot_a").
    /// <para>判断分区名是否已带 A/B 槽位后缀（如 "boot_a"）。</para>
    /// </summary>
    private static bool HasSlotSuffix(string partition)
    {
        var underscore = partition.LastIndexOf('_');
        if (underscore <= 0 || underscore == partition.Length - 1)
        {
            return false;
        }

        var suffix = partition[(underscore + 1)..];
        return suffix.Length == 1 && (suffix[0] is 'a' or 'b' or 'A' or 'B');
    }

    /// <summary>
    /// Gets the size of the specified partition in bytes, parsed as hexadecimal with or without a
    /// <c>0x</c> prefix like AOSP's partition-size helper.
    /// <para>以字节获取指定分区大小：像 AOSP 的分区大小辅助函数一样按十六进制解析（可带或不带 <c>0x</c> 前缀）。</para>
    /// Returns 0 when the device does not report the partition size or reports a malformed value; device
    /// replies are untrusted, so a non-numeric answer never surfaces as a parsing exception from a fetch
    /// or flash path.
    /// <para>设备未报告或报告畸形值时返回 0；设备应答不可信，非数字应答不会在取回或刷写路径上以解析
    /// 异常的形式冒出。</para>
    /// </summary>
    /// <param name="partition">Partition name to size. <para>要获取大小的分区名。</para></param>
    /// <returns>The parsed size in bytes, or 0 when unavailable. <para>解析出的字节大小；不可用时为 0。</para></returns>
    public long GetPartitionSizeLong(string partition)
    {
        using var exchange = EnterExchange();
        return ParseDeviceSize(GetVariable(FastbootConstants.VarPartitionSizePrefix + partition));
    }

    /// <summary>
    /// Parses a byte count reported by the device as hexadecimal, with or without a <c>0x</c> prefix,
    /// matching the AOSP partition-size helper that treats a bare value as implicit hexadecimal.
    /// <para>将设备上报的字节数按十六进制解析（可带或不带 <c>0x</c> 前缀），与 AOSP 分区大小辅助函数
    /// 把裸值视为隐式十六进制的规则一致。</para>
    /// </summary>
    /// <param name="value">Raw getvar payload; device replies are untrusted. <para>原始 getvar 负载；设备应答不可信。</para></param>
    /// <returns>The parsed byte count, or 0 when the value is empty, whitespace or not a number.
    /// <para>解析出的字节数；值为空、全空白或非数字时为 0。</para></returns>
    internal static long ParseDeviceSize(string value)
    {
        if (string.IsNullOrWhiteSpace(value))
        {
            return 0;
        }

        value = value.Trim();
        if (value.StartsWith("0x", StringComparison.OrdinalIgnoreCase))
        {
            value = value[2..];
        }

        return value is { Length: > 0 } && long.TryParse(value, NumberStyles.AllowHexSpecifier, CultureInfo.InvariantCulture, out var parsed)
            ? parsed
            : 0;
    }

    /// <summary>
    /// Gets the maximum fetch size reported by the device (fastbootd max-fetch-size variable),
    /// or -1 when unavailable.
    /// <para>获取设备报告的最大 fetch 大小（fastbootd 的 max-fetch-size 变量），不可用时返回 -1。</para>
    /// </summary>
    private long GetMaxFetchSize()
    {
        var value = GetVariable(FastbootConstants.VarMaxFetchSize);
        if (string.IsNullOrEmpty(value))
        {
            return -1;
        }

        value = value.Trim();
        return value.StartsWith("0x", StringComparison.OrdinalIgnoreCase)
            ? long.TryParse(value[2..], NumberStyles.HexNumber, CultureInfo.InvariantCulture, out var hex) ? hex : -1
            : long.TryParse(value, NumberStyles.Integer, CultureInfo.InvariantCulture, out var dec) ? dec : -1;
    }

    private static readonly FrozenSet<string> VBMetaPartitionSet = new HashSet<string>(
        ["vbmeta", "vbmeta_system", "vbmeta_vendor", "vbmeta_custom"],
        StringComparer.OrdinalIgnoreCase).ToFrozenSet(StringComparer.OrdinalIgnoreCase);

    /// <summary>
    /// Queries a single device variable and returns a detailed result including error information.
    /// <para>按键查询单个设备变量并返回包含错误信息的详细结果。</para>
    /// </summary>
    /// <param name="key">The variable key. <para>变量名。</para></param>
    /// <param name="useCache">Whether to use the cached value; only an OKAY answer is cached.
    /// <para>是否使用缓存值；仅 OKAY 应答会写入缓存。</para></param>
    /// <returns>A tuple of value, success flag, and error message. Only an OKAY answer reports success
    /// with a value; Unknown/Data/Fail/Timeout return an empty value, <see langword="false"/>, and a
    /// description.
    /// <para>值、成功标志与错误信息的三元组。仅 OKAY 应答报告成功并携带值；
    /// Unknown/Data/Fail/Timeout 返回空值、<see langword="false"/> 与描述信息。</para></returns>
    public (string Value, bool Success, string? ErrorMessage) GetVarWithResult(string key, bool useCache = true)
    {
        using var exchange = EnterExchange();
        if (useCache && _varCache.TryGetValue(key, out var cached))
        {
            return (cached, true, null);
        }

        var response = ExecuteCommand(FastbootConstants.CommandGetVar + key);
        if (response.State != FastbootResponseState.Success)
        {
            if (response.State is FastbootResponseState.Fail)
            {
                return (string.Empty, false, response.Info);
            }

            if (response.State is FastbootResponseState.Timeout)
            {
                return (string.Empty, false, "Timeout waiting for device response");
            }

            return (string.Empty, false, $"Unexpected response state {response.State}: {response.Info}");
        }

        if (useCache)
        {
            _varCache[key] = response.Info;
        }

        return (response.Info, true, null);
    }

    /// <summary>
    /// Gets the number of A/B slots on the device.
    /// <para>获取设备上的 A/B 槽位数量。</para>
    /// </summary>
    /// <returns>The parsed slot count, or 0 when the device does not report a valid value, matching the
    /// AOSP slot count helper used by its A/B support check.
    /// <para>解析出的槽位数量；设备未报告有效值时返回 0，与 AOSP 的 A/B 支持判定所用槽位数量辅助函数一致。</para></returns>
    public int GetSlotCount()
    {
        using var exchange = EnterExchange();
        return int.TryParse(GetVariable(FastbootConstants.VarSlotCount), NumberStyles.Integer, CultureInfo.InvariantCulture, out var count)
            ? count
            : 0;
    }

    /// <summary>
    /// Checks whether the specified partition exists on the device.
    /// <para>检查指定分区在设备上是否存在。</para>
    /// </summary>
    /// <param name="partition">Partition name to probe. <para>要探测的分区名。</para></param>
    /// <returns><see langword="true"/> when the device reports a non-zero partition size. <para>设备上报非零分区大小时返回 <see langword="true"/>。</para></returns>
    public bool PartitionExists(string partition)
    {
        using var exchange = EnterExchange();
        return TryGetVar(FastbootConstants.VarPartitionSizePrefix + partition, out var res)
               && !string.IsNullOrEmpty(res) && res != "0" && res != "0x0";
    }

    /// <summary>
    /// Gets the raw partition size string reported by the device (e.g. "0x4000000").
    /// <para>获取设备上报的分区大小原始字符串（如 "0x4000000"）。</para>
    /// </summary>
    /// <param name="partition">Partition name to size. <para>要获取大小的分区名。</para></param>
    /// <returns>The trimmed size string, or empty when unavailable. <para>去除首尾空白后的大小字符串；不可用时为空。</para></returns>
    public string GetPartitionSize(string partition)
    {
        using var exchange = EnterExchange();
        return TryGetVar(FastbootConstants.VarPartitionSizePrefix + partition, out var v) ? v.Trim() : string.Empty;
    }

    /// <summary>
    /// Gets the filesystem type of the specified partition.
    /// <para>获取指定分区的文件系统类型。</para>
    /// </summary>
    /// <param name="partition">Partition name to classify. <para>要判定的分区名。</para></param>
    /// <returns>The trimmed filesystem type, or empty when the device does not report it.
    /// <para>去除首尾空白后的文件系统类型；设备未上报时为空。</para></returns>
    public string GetPartitionType(string partition)
    {
        using var exchange = EnterExchange();
        return TryGetVar(FastbootConstants.VarPartitionTypePrefix + partition, out var v) ? v.Trim() : string.Empty;
    }

    /// <summary>
    /// Checks whether the device is in userspace fastboot mode (fastbootd).
    /// <para>检查设备是否处于用户空间 fastboot 模式（fastbootd）。</para>
    /// </summary>
    /// <returns><see langword="true"/> when the is-userspace variable reports <c>yes</c>; any query error yields <see langword="false"/>.
    /// <para>is-userspace 变量报告 <c>yes</c> 时返回 <see langword="true"/>；查询出错一律返回 <see langword="false"/>。</para></returns>
    public bool IsUserspace()
    {
        using var exchange = EnterExchange();
        try
        {
            return GetVariable(FastbootConstants.VarIsUserspace, useCache: false) == "yes";
        }
        catch
        {
            return false;
        }
    }

    /// <summary>
    /// Checks whether a partition is a logical partition on the device.
    /// <para>检查指定分区是否为设备上的逻辑分区。</para>
    /// </summary>
    /// <param name="partition">Partition name to probe. <para>要探测的分区名。</para></param>
    /// <returns><see langword="true"/> when the is-logical variable reports <c>yes</c>. <para>is-logical 变量报告 <c>yes</c> 时返回 <see langword="true"/>。</para></returns>
    public bool IsLogical(string partition)
    {
        using var exchange = EnterExchange();
        return TryGetVar(FastbootConstants.VarIsLogicalPrefix + partition, out var v) && v == "yes";
    }

    /// <summary>
    /// Checks whether a partition is logical, using preloaded metadata when it carries evidence,
    /// otherwise querying the device.
    /// <para>检查分区是否为逻辑分区：预加载元数据含有证据时使用它，否则查询设备。</para>
    /// </summary>
    /// <remarks>
    /// A preloaded set that is null <em>or empty</em> is treated as "no evidence": super metadata
    /// parsing swallows every recognized failure into an empty result (see
    /// <see cref="SuperImageBuilder.GetLogicalPartitions(string, int)"/>), so an empty set cannot
    /// distinguish "this super has no logical partitions" from "the image could not be parsed". Trusting it
    /// would classify every logical partition as physical and suppress the <c>is-logical</c> query
    /// permanently.
    /// <para>预加载集合为 null <em>或空</em> 时都按“无证据”处理：super 元数据解析会把所有可识别的
    /// 失败吞成空结果（见 <see cref="SuperImageBuilder.GetLogicalPartitions(string, int)"/>），因此空
    /// 集合无法区分“该 super 没有逻辑分区”与“镜像无法解析”。信任它会把所有逻辑分区判为物理分区，
    /// 并永久抑制 <c>is-logical</c> 查询。</para>
    /// </remarks>
    /// <param name="partition">Partition name to probe. <para>要探测的分区名。</para></param>
    /// <returns><see langword="true"/> when the partition is known logical, answered from a non-empty preloaded set or, absent one, from a fresh <c>is-logical</c> query.
    /// <para>该分区为已知逻辑分区时返回 <see langword="true"/>；答案来自非空预加载集合，缺少此类集合时来自一次新的 <c>is-logical</c> 查询。</para></returns>
    public bool IsLogicalOptimized(string partition)
    {
        using var exchange = EnterExchange();
        return _logicalPartitionsFromMetadata is { Count: > 0 } preloaded
            ? preloaded.Contains(partition)
            : IsLogical(partition);
    }

    /// <summary>
    /// Loads logical partition names from a super image metadata file for optimized flashing.
    /// <para>从 super 镜像元数据文件加载逻辑分区名称，用于优化刷写。</para>
    /// </summary>
    /// <param name="superImagePath">
    /// Path to the super image. A missing or unreadable file clears the preloaded set, so later checks fall back to querying the device.
    /// <para>super 镜像路径。文件缺失或不可读时会清除预加载集合，后续检查回退到查询设备。</para>
    /// </param>
    public void LoadLogicalPartitionsFromMetadata(string superImagePath)
    {
        using var exchange = EnterExchange();
        if (!File.Exists(superImagePath))
        {
            _logicalPartitionsFromMetadata = null;
            return;
        }

        try
        {
            var partitions = new HashSet<string>(
                new SuperImageBuilder().GetLogicalPartitions(superImagePath)
                    .Select(p => p.Name)
                    .Where(n => !string.IsNullOrEmpty(n)),
                StringComparer.Ordinal);
            _logicalPartitionsFromMetadata = partitions;
        }
        catch
        {
            _logicalPartitionsFromMetadata = null;
        }
    }

    /// <summary>
    /// Checks whether the fastboot-info.txt version is supported (version ≤ 1, the AOSP host tool version).
    /// <para>检查 fastboot-info.txt 版本是否受支持（版本 ≤ 1，即 AOSP 宿主工具版本）。</para>
    /// </summary>
    /// <param name="version">Version string to test; must parse as an unsigned integer. <para>待测的版本字符串；必须能解析为无符号整数。</para></param>
    /// <returns><see langword="true"/> when <paramref name="version"/> parses and is at most 1. <para><paramref name="version"/> 可解析且不超过 1 时返回 <see langword="true"/>。</para></returns>
    public bool CheckFastbootInfoRequirements(string version)
        => uint.TryParse(version, NumberStyles.None, CultureInfo.InvariantCulture, out var v) && v <= 1;

    /// <summary>
    /// Checks whether the specified partition name is a known vbmeta partition.
    /// <para>检查指定分区名称是否为已知的 vbmeta 分区。</para>
    /// </summary>
    /// <param name="partition">Partition name, optionally carrying an <c>_a</c>/<c>_b</c> slot suffix. <para>分区名，可带 <c>_a</c>/<c>_b</c> 槽位后缀。</para></param>
    /// <returns><see langword="true"/> when the base name matches a known vbmeta partition (case-insensitive).
    /// <para>基础名匹配已知 vbmeta 分区（不区分大小写）时返回 <see langword="true"/>。</para></returns>
    public bool IsVBMetaPartition(string partition)
    {
        if (string.IsNullOrWhiteSpace(partition))
        {
            return false;
        }

        var partName = partition;
        var underscoreIndex = partition.LastIndexOf('_');
        if (underscoreIndex > 0)
        {
            var suffix = partition[(underscoreIndex + 1)..];
            if (suffix.Equals("a", StringComparison.OrdinalIgnoreCase) ||
                suffix.Equals("b", StringComparison.OrdinalIgnoreCase))
            {
                partName = partition[..underscoreIndex];
            }
        }

        return VBMetaPartitionSet.Contains(partName);
    }

}