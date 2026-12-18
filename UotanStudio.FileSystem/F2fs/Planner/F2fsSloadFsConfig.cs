namespace UotanStudio.FileSystem.F2fs.Planner;

/// <summary>
/// Built-in Android <c>fs_config</c> defaults used when the Android profile is enabled and no canned fs_config table is supplied.
/// <para>Android 配置档启用且未提供 canned fs_config 表时使用的内置 Android <c>fs_config</c> 默认表。</para>
/// </summary>
/// <remarks>
/// Patterns are matched in table order with first-match semantics; directory queries append a trailing slash and a <c>/*</c> suffix to the pattern, and logical partition aliases such as <c>system/product/...</c> fall back to the partition-relative path. Separate <c>fs_config_files</c>/<c>fs_config_dirs</c> files belong to target-output packaging and are not read here.
/// <para>模式按表顺序以首匹配规则匹配；目录查询追加尾斜杠与 <c>/*</c> 后缀，<c>system/product/...</c> 等逻辑分区别名回退到分区相对路径。独立的 <c>fs_config_files</c>/<c>fs_config_dirs</c> 文件属于目标输出打包职责，此处不读取。</para>
/// </remarks>
internal static class F2fsSloadDefaultFsConfig
{
    private const uint AidRoot = 0;

    private const uint AidSystem = 1000;

    private const uint AidDhcp = 1014;

    private const uint AidMediaRw = 1023;

    private const uint AidSdcardR = 1028;

    private const uint AidLogd = 1036;

    private const uint AidSharedRelro = 1037;

    private const uint AidShell = 2000;

    private const uint AidCache = 2001;

    private const uint AidMisc = 9998;

    private const uint AidApp = 10000;

    private const ulong CapSetGid = 1UL << 6;

    private const ulong CapSetUid = 1UL << 7;

    private const ulong CapBlockSuspend = 1UL << 36;

    private readonly record struct Rule(ushort Mode, ushort Uid, ushort Gid, ulong Capabilities, string Prefix);

    private static readonly Rule[] AndroidDirs =
    [
        new(0x1F8, (ushort)AidSystem, (ushort)AidCache, 0, "cache"),
        new(0x16D, (ushort)AidRoot, (ushort)AidRoot, 0, "config"),
        new(0x1F9, (ushort)AidSystem, (ushort)AidSystem, 0, "data/app"),
        new(0x1F9, (ushort)AidSystem, (ushort)AidSystem, 0, "data/app-private"),
        new(0x1F9, (ushort)AidSystem, (ushort)AidSystem, 0, "data/app-ephemeral"),
        new(0x1F9, (ushort)AidRoot, (ushort)AidRoot, 0, "data/dalvik-cache"),
        new(0x1F9, (ushort)AidSystem, (ushort)AidSystem, 0, "data/data"),
        new(0x1F9, (ushort)AidShell, (ushort)AidShell, 0, "data/local/tmp"),
        new(0x1F9, (ushort)AidShell, (ushort)AidShell, 0, "data/local"),
        new(0x1F8, (ushort)AidDhcp, (ushort)AidDhcp, 0, "data/misc/dhcp"),
        new(0x1F9, (ushort)AidSharedRelro, (ushort)AidSharedRelro, 0, "data/misc/shared_relro"),
        new(0x3F9, (ushort)AidSystem, (ushort)AidMisc, 0, "data/misc"),
        new(0x1FD, (ushort)AidMediaRw, (ushort)AidMediaRw, 0, "data/media/Music"),
        new(0x1FD, (ushort)AidMediaRw, (ushort)AidMediaRw, 0, "data/media"),
        new(0x1FD, (ushort)AidRoot, (ushort)AidRoot, 0, "data/preloads"),
        new(0x1F9, (ushort)AidSystem, (ushort)AidSystem, 0, "data"),
        new(0x1ED, (ushort)AidRoot, (ushort)AidSystem, 0, "mnt"),
        new(0x1E9, (ushort)AidRoot, (ushort)AidShell, 0, "product/bin"),
        new(0x1FF, (ushort)AidRoot, (ushort)AidRoot, 0, "sdcard"),
        new(0x1E9, (ushort)AidRoot, (ushort)AidSdcardR, 0, "storage"),
        new(0x1E9, (ushort)AidRoot, (ushort)AidShell, 0, "system/bin"),
        new(0x1ED, (ushort)AidRoot, (ushort)AidRoot, 0, "system/etc/ppp"),
        new(0x1ED, (ushort)AidRoot, (ushort)AidShell, 0, "system/vendor"),
        new(0x1E8, (ushort)AidRoot, (ushort)AidShell, 0, "system/xbin"),
        new(0x1E9, (ushort)AidRoot, (ushort)AidShell, 0, "system_ext/bin"),
        new(0x1E9, (ushort)AidRoot, (ushort)AidShell, 0, "vendor/bin"),
        new(0x1ED, (ushort)AidRoot, (ushort)AidShell, 0, "vendor"),
    ];

    private static readonly Rule[] AndroidFiles =
    [
        new(0x1A4, (ushort)AidSystem, (ushort)AidSystem, 0, "data/app/*"),
        new(0x1A4, (ushort)AidSystem, (ushort)AidSystem, 0, "data/app-ephemeral/*"),
        new(0x1A4, (ushort)AidSystem, (ushort)AidSystem, 0, "data/app-private/*"),
        new(0x1A4, (ushort)AidApp, (ushort)AidApp, 0, "data/data/*"),
        new(0x1A4, (ushort)AidMediaRw, (ushort)AidMediaRw, 0, "data/media/*"),
        new(0x180, (ushort)AidRoot, (ushort)AidRoot, 0, "default.prop"),
        new(0x180, (ushort)AidRoot, (ushort)AidRoot, 0, "system/etc/prop.default"),
        new(0x180, (ushort)AidRoot, (ushort)AidRoot, 0, "odm/build.prop"),
        new(0x180, (ushort)AidRoot, (ushort)AidRoot, 0, "odm/default.prop"),
        new(0x180, (ushort)AidRoot, (ushort)AidRoot, 0, "odm/etc/build.prop"),
        new(0x124, (ushort)AidRoot, (ushort)AidRoot, 0, "odm/etc/fs_config_dirs"),
        new(0x124, (ushort)AidRoot, (ushort)AidRoot, 0, "odm/etc/fs_config_files"),
        new(0x124, (ushort)AidRoot, (ushort)AidRoot, 0, "oem/etc/fs_config_dirs"),
        new(0x124, (ushort)AidRoot, (ushort)AidRoot, 0, "oem/etc/fs_config_files"),
        new(0x180, (ushort)AidRoot, (ushort)AidRoot, 0, "product/build.prop"),
        new(0x124, (ushort)AidRoot, (ushort)AidRoot, 0, "product/etc/fs_config_dirs"),
        new(0x124, (ushort)AidRoot, (ushort)AidRoot, 0, "product/etc/fs_config_files"),
        new(0x180, (ushort)AidRoot, (ushort)AidRoot, 0, "system_ext/build.prop"),
        new(0x124, (ushort)AidRoot, (ushort)AidRoot, 0, "system_ext/etc/fs_config_dirs"),
        new(0x124, (ushort)AidRoot, (ushort)AidRoot, 0, "system_ext/etc/fs_config_files"),
        new(0x1ED, (ushort)AidRoot, (ushort)AidShell, 0, "system/bin/crash_dump32"),
        new(0x1ED, (ushort)AidRoot, (ushort)AidShell, 0, "system/bin/crash_dump64"),
        new(0x1ED, (ushort)AidRoot, (ushort)AidShell, 0, "system/bin/debuggerd"),
        new(0x168, (ushort)AidLogd, (ushort)AidLogd, 0, "system/bin/logd"),
        new(0x1C0, (ushort)AidRoot, (ushort)AidRoot, 0, "system/bin/secilc"),
        new(0x1E8, (ushort)AidRoot, (ushort)AidRoot, 0, "system/bin/uncrypt"),
        new(0x180, (ushort)AidRoot, (ushort)AidRoot, 0, "system/build.prop"),
        new(0x124, (ushort)AidRoot, (ushort)AidRoot, 0, "system/etc/fs_config_dirs"),
        new(0x124, (ushort)AidRoot, (ushort)AidRoot, 0, "system/etc/fs_config_files"),
        new(0x120, (ushort)AidRoot, (ushort)AidShell, 0, "system/etc/init.goldfish.rc"),
        new(0x168, (ushort)AidRoot, (ushort)AidShell, 0, "system/etc/init.goldfish.sh"),
        new(0x168, (ushort)AidRoot, (ushort)AidShell, 0, "system/etc/init.ril"),
        new(0x16D, (ushort)AidRoot, (ushort)AidRoot, 0, "system/etc/ppp/*"),
        new(0x16D, (ushort)AidRoot, (ushort)AidRoot, 0, "system/etc/rc.*"),
        new(0x1E8, (ushort)AidRoot, (ushort)AidRoot, 0, "vendor/bin/install-recovery.sh"),
        new(0x180, (ushort)AidRoot, (ushort)AidRoot, 0, "vendor/build.prop"),
        new(0x180, (ushort)AidRoot, (ushort)AidRoot, 0, "vendor/default.prop"),
        new(0x120, (ushort)AidRoot, (ushort)AidRoot, 0, "vendor/etc/recovery.img"),
        new(0x124, (ushort)AidRoot, (ushort)AidRoot, 0, "vendor/etc/fs_config_dirs"),
        new(0x124, (ushort)AidRoot, (ushort)AidRoot, 0, "vendor/etc/fs_config_files"),
        new(0xDED, (ushort)AidRoot, (ushort)AidRoot, 0, "system/xbin/procmem"),
        new(0x9E8, (ushort)AidRoot, (ushort)AidShell, 0, "system/xbin/su"),
        new(0x1C0, (ushort)AidSystem, (ushort)AidShell, CapBlockSuspend, "system/bin/inputflinger"),
        new(0x1E8, (ushort)AidRoot, (ushort)AidShell, CapSetUid | CapSetGid, "system/bin/run-as"),
        new(0x1E8, (ushort)AidRoot, (ushort)AidShell, CapSetUid | CapSetGid, "system/bin/simpleperf_app_runner"),
        new(0x1ED, (ushort)AidRoot, (ushort)AidRoot, 0, "first_stage_ramdisk/system/bin/e2fsck"),
        new(0x1ED, (ushort)AidRoot, (ushort)AidRoot, 0, "first_stage_ramdisk/system/bin/linker64"),
        new(0x1ED, (ushort)AidRoot, (ushort)AidRoot, 0, "first_stage_ramdisk/system/bin/resize2fs"),
        new(0x1ED, (ushort)AidRoot, (ushort)AidRoot, 0, "first_stage_ramdisk/system/bin/snapuserd"),
        new(0x1ED, (ushort)AidRoot, (ushort)AidRoot, 0, "first_stage_ramdisk/system/bin/snapuserd_ramdisk"),
        new(0x1ED, (ushort)AidRoot, (ushort)AidRoot, 0, "first_stage_ramdisk/system/bin/tune2fs"),
        new(0x1ED, (ushort)AidRoot, (ushort)AidRoot, 0, "first_stage_ramdisk/system/bin/fsck.f2fs"),
        new(0x1ED, (ushort)AidRoot, (ushort)AidRoot, 0, "bin/*"),
        new(0x1ED, (ushort)AidRoot, (ushort)AidRoot, 0, "first_stage.sh"),
        new(0x1A0, (ushort)AidRoot, (ushort)AidShell, 0, "fstab.*"),
        new(0x1E8, (ushort)AidRoot, (ushort)AidShell, 0, "init*"),
        new(0x1A4, (ushort)AidRoot, (ushort)AidRoot, 0, "*.rc"),
        new(0x1ED, (ushort)AidRoot, (ushort)AidShell, 0, "odm/bin/*"),
        new(0x1A4, (ushort)AidRoot, (ushort)AidRoot, 0, "odm/framework/*"),
        new(0x1A4, (ushort)AidRoot, (ushort)AidRoot, 0, "odm/app/*"),
        new(0x1A4, (ushort)AidRoot, (ushort)AidRoot, 0, "odm/priv-app/*"),
        new(0x1ED, (ushort)AidRoot, (ushort)AidShell, 0, "product/bin/*"),
        new(0x1A4, (ushort)AidRoot, (ushort)AidRoot, 0, "product/framework/*"),
        new(0x1A4, (ushort)AidRoot, (ushort)AidRoot, 0, "product/app/*"),
        new(0x1A4, (ushort)AidRoot, (ushort)AidRoot, 0, "product/priv-app/*"),
        new(0x1ED, (ushort)AidRoot, (ushort)AidShell, 0, "system/bin/*"),
        new(0x1ED, (ushort)AidRoot, (ushort)AidShell, 0, "system/xbin/*"),
        new(0x1A4, (ushort)AidRoot, (ushort)AidRoot, 0, "system/framework/*"),
        new(0x1A4, (ushort)AidRoot, (ushort)AidRoot, 0, "system/app/*"),
        new(0x1A4, (ushort)AidRoot, (ushort)AidRoot, 0, "system/priv-app/*"),
        new(0x1ED, (ushort)AidRoot, (ushort)AidShell, 0, "system_ext/bin/*"),
        new(0x1A4, (ushort)AidRoot, (ushort)AidRoot, 0, "system_ext/framework/*"),
        new(0x1A4, (ushort)AidRoot, (ushort)AidRoot, 0, "system_ext/app/*"),
        new(0x1A4, (ushort)AidRoot, (ushort)AidRoot, 0, "system_ext/priv-app/*"),
        new(0x1ED, (ushort)AidRoot, (ushort)AidShell, 0, "vendor/bin/*"),
        new(0x1ED, (ushort)AidRoot, (ushort)AidShell, 0, "vendor/xbin/*"),
        new(0x1A4, (ushort)AidRoot, (ushort)AidRoot, 0, "vendor/framework/*"),
        new(0x1A4, (ushort)AidRoot, (ushort)AidRoot, 0, "vendor/app/*"),
        new(0x1A4, (ushort)AidRoot, (ushort)AidRoot, 0, "vendor/priv-app/*"),
    ];

    private static readonly string[] LogicalPartitions = ["system/product/", "system/system_ext/", "system/vendor/", "vendor/odm/"];

    private static readonly string[] PartitionPrefixes = ["odm/", "oem/", "product/", "system_ext/", "vendor/"];

    /// <summary>
    /// Resolves the default Android fs_config attributes for a path (without a leading slash) and directory flag; unmatched paths fall back to 0:0 with 0755 for directories and 0644 for files.
    /// <para>解析去除前导斜杠路径与目录标志的默认 Android fs_config 属性；未命中路径回退到 0:0，目录 0755、文件 0644。</para>
    /// </summary>
    internal static F2fsSloadFsConfigEntry Resolve(string path, bool isDirectory)
    {
        var input = isDirectory && !path.EndsWith('/') ? path + "/" : path;
        var rules = isDirectory ? AndroidDirs : AndroidFiles;
        foreach (var rule in rules)
        {
            var pattern = rule.Prefix;
            if (isDirectory && !pattern.EndsWith("/*", StringComparison.Ordinal))
            {
                pattern = pattern.EndsWith('/') ? pattern + "*" : pattern + "/*";
            }

            if (Matches(pattern, input))
            {
                return new F2fsSloadFsConfigEntry(rule.Uid, rule.Gid, rule.Mode, rule.Capabilities);
            }

            foreach (var logical in LogicalPartitions)
            {
                if (!input.StartsWith(logical, StringComparison.Ordinal))
                {
                    continue;
                }

                var inPartition = input[(input.IndexOf('/') + 1)..];
                var isPartition = false;
                foreach (var prefix in PartitionPrefixes)
                {
                    if (inPartition.StartsWith(prefix, StringComparison.Ordinal))
                    {
                        isPartition = true;
                        break;
                    }
                }

                if (isPartition && Matches(pattern, inPartition))
                {
                    return new F2fsSloadFsConfigEntry(rule.Uid, rule.Gid, rule.Mode, rule.Capabilities);
                }
            }
        }

        return new F2fsSloadFsConfigEntry(0, 0, (ushort)(isDirectory ? 0x1ED : 0x1A4), 0);
    }

    private static bool Matches(string pattern, string text)
    {
        var p = 0;
        var t = 0;
        var starP = -1;
        var starT = 0;
        while (t < text.Length)
        {
            if (p < pattern.Length && pattern[p] == '*')
            {
                starP = p++;
                starT = t;
                continue;
            }

            if (p < pattern.Length && (pattern[p] == '?' || pattern[p] == text[t]))
            {
                p++;
                t++;
                continue;
            }

            if (p < pattern.Length && pattern[p] == '[')
            {
                var end = FindClassEnd(pattern, p);
                if (end > p && ClassMatches(pattern.AsSpan(p + 1, end - p - 1), text[t]))
                {
                    p = end + 1;
                    t++;
                    continue;
                }
            }

            if (starP >= 0)
            {
                p = starP + 1;
                t = ++starT;
                continue;
            }

            return false;
        }

        while (p < pattern.Length && pattern[p] == '*')
        {
            p++;
        }

        return p == pattern.Length;
    }

    private static int FindClassEnd(string pattern, int start)
    {
        var index = start + 1;
        if (index < pattern.Length && (pattern[index] == '!' || pattern[index] == '^'))
        {
            index++;
        }

        if (index < pattern.Length && pattern[index] == ']')
        {
            index++;
        }

        for (; index < pattern.Length; index++)
        {
            if (pattern[index] == ']')
            {
                return index;
            }
        }

        return -1;
    }

    private static bool ClassMatches(ReadOnlySpan<char> cls, char value)
    {
        var negate = cls.Length > 0 && (cls[0] == '!' || cls[0] == '^');
        var index = negate ? 1 : 0;
        var matched = false;
        while (index < cls.Length)
        {
            if (index + 2 < cls.Length && cls[index + 1] == '-')
            {
                if (value >= cls[index] && value <= cls[index + 2])
                {
                    matched = true;
                }

                index += 3;
                continue;
            }

            if (cls[index] == value)
            {
                matched = true;
            }

            index++;
        }

        return negated(matched, negate);
        static bool negated(bool result, bool invert) => invert ? !result : result;
    }
}