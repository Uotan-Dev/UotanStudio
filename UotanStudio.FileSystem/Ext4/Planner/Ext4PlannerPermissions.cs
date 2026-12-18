using System.Buffers.Binary;
using System.Text;
using UotanStudio.FileSystem.Metadata;

namespace UotanStudio.FileSystem.Ext4.Planner;

/// <summary>One parsed entry of a canned <c>fs_config</c> file. <para>canned <c>fs_config</c> 文件中解析出的一条记录。</para></summary>
/// <param name="Path">Path without a leading slash, as stored by the parser. <para>去掉前导斜杠后的路径，与解析器保存的形式一致。</para></param>
/// <param name="Uid">Owner id written to the inode. <para>写入 inode 的属主 ID。</para></param>
/// <param name="Gid">Group id written to the inode. <para>写入 inode 的属组 ID。</para></param>
/// <param name="Mode">Octal mode token without the file type bits. <para>八进制权限位，不含文件类型位。</para></param>
/// <param name="Capabilities">Capability mask from the optional <c>capabilities=</c> token. <para>可选 <c>capabilities=</c> 标记给出的能力掩码。</para></param>
internal readonly record struct Ext4PlannerFsConfigEntry(string Path, uint Uid, uint Gid, uint Mode, ulong Capabilities);

/// <summary>
/// Parses and resolves canned <c>fs_config</c> entries with whitespace tokenization, last-entry-wins lookup and
/// missing-entry failure semantics.
/// <para>按空白记号切分、后项覆盖查找与缺项失败语义解析并查询 canned <c>fs_config</c> 记录。</para>
/// </summary>
internal sealed class Ext4PlannerFsConfig
{
    private const int MaxLineLength = 65536;
    private const int MaxEntries = 1_000_000;
    private readonly Dictionary<string, Ext4PlannerFsConfigEntry> _entries;

    private Ext4PlannerFsConfig(Dictionary<string, Ext4PlannerFsConfigEntry> entries)
    {
        _entries = entries;
    }

    /// <summary>Number of distinct paths after later duplicates replaced earlier ones. <para>后出现的重复路径覆盖前者后不同路径的数量。</para></summary>
    internal int Count => _entries.Count;

    /// <summary>
    /// Parses every line of <paramref name="reader"/> as one canned <c>fs_config</c> entry; blank or short lines are
    /// ill-formed.
    /// <para>把 <paramref name="reader"/> 的每一行解析为一条 canned <c>fs_config</c> 记录；空行或字段不足的行视为畸形。</para>
    /// </summary>
    /// <param name="reader">Text source of the <c>fs_config</c> file. <para><c>fs_config</c> 文件的文本来源。</para></param>
    /// <param name="sourceName">File name included in malformed-line diagnostics. <para>写入畸形行诊断信息的文件名。</para></param>
    /// <returns>The loaded table; the last line for a duplicate path wins. <para>加载后的表；同一路径的重复行以后者为准。</para></returns>
    /// <exception cref="InvalidDataException">A line is longer than the supported bound, has fewer than four tokens, or exceeds the entry bound. <para>某行超过长度上限、少于四个记号或条目数超过上限。</para></exception>
    internal static Ext4PlannerFsConfig Parse(TextReader reader, string sourceName)
    {
        ArgumentNullException.ThrowIfNull(reader);
        ArgumentNullException.ThrowIfNull(sourceName);
        var entries = new Dictionary<string, Ext4PlannerFsConfigEntry>(StringComparer.Ordinal);
        while (true)
        {
            var line = reader.ReadLine();
            if (line is null)
            {
                break;
            }

            if (line.Length > MaxLineLength)
            {
                throw new InvalidDataException($"Ill-formed line: line exceeds {MaxLineLength} characters in {sourceName}");
            }

            var normalized = line.Length > 0 && line[0] == ' ' ? "/" + line : line;
            var tokens = Tokenize(normalized);
            if (tokens.Count < 4)
            {
                throw new InvalidDataException($"Ill-formed line: {line} in {sourceName}");
            }

            var rawPath = tokens[0];
            var path = rawPath.Length > 0 && rawPath[0] == '/' ? rawPath[1..] : rawPath;
            var uid = unchecked((uint)ParseCLong(tokens[1], 10));
            var gid = unchecked((uint)ParseCLong(tokens[2], 10));
            var mode = unchecked((uint)ParseCLong(tokens[3], 8));
            var capabilities = 0UL;
            for (var index = 4; index < tokens.Count; index++)
            {
                var token = tokens[index];
                const string CapabilityPrefix = "capabilities=";
                if (token.StartsWith(CapabilityPrefix, StringComparison.Ordinal))
                {
                    capabilities = unchecked((ulong)ParseCLong(token[CapabilityPrefix.Length..], 0));
                    break;
                }
            }

            if (!entries.ContainsKey(path) && entries.Count >= MaxEntries)
            {
                throw new InvalidDataException($"fs_config contains more than {MaxEntries} entries in {sourceName}");
            }

            entries[path] = new Ext4PlannerFsConfigEntry(path, uid, gid, mode, capabilities);
        }

        return new Ext4PlannerFsConfig(entries);
    }

    /// <summary>Parses canned <c>fs_config</c> text from a string. <para>从字符串解析 canned <c>fs_config</c> 文本。</para></summary>
    /// <param name="content">Full text content of the configuration. <para>配置的完整文本内容。</para></param>
    /// <param name="sourceName">File name included in malformed-line diagnostics. <para>写入畸形行诊断信息的文件名。</para></param>
    /// <returns>The loaded table. <para>加载后的表。</para></returns>
    internal static Ext4PlannerFsConfig Parse(string content, string sourceName)
    {
        using var reader = new StringReader(content);
        return Parse(reader, sourceName);
    }

    /// <summary>Looks up a filesystem path after stripping a single leading slash. <para>去掉一个前导斜杠后查询文件系统路径。</para></summary>
    /// <param name="path">Path such as <c>/system/bin/sh</c> or the empty root path. <para>诸如 <c>/system/bin/sh</c> 的路径，或表示根的空中。</para></param>
    /// <param name="entry">The matched entry when present. <para>命中时的记录。</para></param>
    /// <returns><see langword="true"/> when an entry exists. <para>存在对应记录时为 <see langword="true"/>。</para></returns>
    internal bool TryResolve(string path, out Ext4PlannerFsConfigEntry entry)
    {
        ArgumentNullException.ThrowIfNull(path);
        return _entries.TryGetValue(NormalizeLookupPath(path), out entry);
    }

    /// <summary>
    /// Looks up a path and fails when the entry is missing: a missing entry must not fall back to defaults.
    /// <para>查询路径并在缺失条目处失败：缺失条目不能回退到默认值。</para>
    /// </summary>
    /// <param name="path">Path such as <c>/system/bin/sh</c> or the empty root path. <para>诸如 <c>/system/bin/sh</c> 的路径，或表示根的空中。</para></param>
    /// <returns>The matched entry. <para>命中的记录。</para></returns>
    /// <exception cref="InvalidOperationException">No entry exists for the normalized path. <para>规范化路径没有对应记录。</para></exception>
    internal Ext4PlannerFsConfigEntry Resolve(string path)
    {
        ArgumentNullException.ThrowIfNull(path);
        var normalized = NormalizeLookupPath(path);
        if (_entries.TryGetValue(normalized, out var entry))
        {
            return entry;
        }

        throw new InvalidOperationException($"failed to find {normalized} in canned fs_config");
    }

    private static string NormalizeLookupPath(string path) => path.Length > 0 && path[0] == '/' ? path[1..] : path;

    private static List<string> Tokenize(string line)
    {
        var tokens = new List<string>();
        var position = 0;
        while (position < line.Length)
        {
            while (position < line.Length && line[position] == ' ')
            {
                position++;
            }

            if (position >= line.Length)
            {
                break;
            }

            var start = position;
            while (position < line.Length && line[position] != ' ')
            {
                position++;
            }

            tokens.Add(line[start..position]);
        }

        return tokens;
    }

    private static long ParseCLong(string token, int radix)
    {
        var index = 0;
        while (index < token.Length && IsCSpace(token[index]))
        {
            index++;
        }

        var negative = false;
        if (index < token.Length && (token[index] == '+' || token[index] == '-'))
        {
            negative = token[index] == '-';
            index++;
        }

        if (radix == 0)
        {
            if (index + 2 < token.Length && token[index] == '0' && (token[index + 1] == 'x' || token[index + 1] == 'X') && IsHexDigit(token[index + 2]))
            {
                radix = 16;
                index += 2;
            }
            else if (index < token.Length && token[index] == '0')
            {
                radix = 8;
            }
            else
            {
                radix = 10;
            }
        }

        return ParseDigits(token, index, radix, negative);
    }

    private static long ParseDigits(string token, int index, int radix, bool negative)
    {
        var limit = negative ? 0x8000000000000000UL : 0x7FFFFFFFFFFFFFFFUL;
        var value = 0UL;
        var any = false;
        var overflow = false;
        for (; index < token.Length; index++)
        {
            var digit = DigitValue(token[index]);
            if (digit < 0 || digit >= radix)
            {
                break;
            }

            any = true;
            if (value > (limit - (ulong)digit) / (ulong)radix)
            {
                overflow = true;
            }
            else
            {
                value = (value * (ulong)radix) + (ulong)digit;
            }
        }

        if (!any)
        {
            return 0;
        }

        if (negative)
        {
            if (overflow || value > 0x8000000000000000UL)
            {
                return long.MinValue;
            }

            return value == 0x8000000000000000UL ? long.MinValue : -(long)value;
        }

        if (overflow || value > 0x7FFFFFFFFFFFFFFFUL)
        {
            return long.MaxValue;
        }

        return (long)value;
    }

    private static bool IsCSpace(char value) => value is ' ' or '\t' or '\n' or '\v' or '\f' or '\r';

    private static bool IsHexDigit(char value) => DigitValue(value) is >= 0 and < 16;

    private static int DigitValue(char value)
    {
        if (value is >= '0' and <= '9')
        {
            return value - '0';
        }

        if (value is >= 'a' and <= 'f')
        {
            return value - 'a' + 10;
        }

        if (value is >= 'A' and <= 'F')
        {
            return value - 'A' + 10;
        }

        return -1;
    }
}

/// <summary>Encodes the <c>vfs_cap_data</c> revision 2 structure used for <c>security.capability</c>. <para>编码用于 <c>security.capability</c> 的 <c>vfs_cap_data</c> 第 2 版结构。</para></summary>
internal static class Ext4PlannerCapabilities
{
    /// <summary><c>VFS_CAP_REVISION_2</c>. <para><c>VFS_CAP_REVISION_2</c>。</para></summary>
    internal const uint VfsCapRevision2 = 0x02000000;

    /// <summary><c>VFS_CAP_FLAGS_EFFECTIVE</c>. <para><c>VFS_CAP_FLAGS_EFFECTIVE</c>。</para></summary>
    internal const uint VfsCapFlagsEffective = 0x000001;

    /// <summary>Byte size of a revision 2 capability value. <para>第 2 版能力值的字节数。</para></summary>
    internal const int VfsCapDataSize = 20;

    /// <summary>
    /// Encodes <paramref name="capabilities"/> as a little-endian revision 2 <c>vfs_cap_data</c> with the effective
    /// flag set.
    /// <para>把 <paramref name="capabilities"/> 编码为带生效标志的小端第 2 版 <c>vfs_cap_data</c>。</para>
    /// </summary>
    /// <param name="capabilities">64-bit capability mask from <c>fs_config</c>. <para>来自 <c>fs_config</c> 的 64 位能力掩码。</para></param>
    /// <returns>A 20-byte value containing the magic, effective flag and both permitted words. <para>包含魔数、生效标志与两个 permitted 字的 20 字节值。</para></returns>
    internal static byte[] EncodeVfsCapDataV2(ulong capabilities)
    {
        var data = new byte[VfsCapDataSize];
        BinaryPrimitives.WriteUInt32LittleEndian(data.AsSpan(0), VfsCapRevision2 | VfsCapFlagsEffective);
        BinaryPrimitives.WriteUInt32LittleEndian(data.AsSpan(4), (uint)capabilities);
        BinaryPrimitives.WriteUInt32LittleEndian(data.AsSpan(12), (uint)(capabilities >> 32));
        return data;
    }
}

/// <summary>
/// Bridges the file-contexts path list to <see cref="SelinuxFileContexts"/>: comma-separated paths bounded at eight,
/// the null handle used when no path is supplied, and fatal lookup failures.
/// <para>把 file_contexts 路径列表桥接到 <see cref="SelinuxFileContexts"/>：最多八个以逗号分隔的路径、未提供路径时
/// 使用的空句柄，以及失败的致命查找。</para>
/// </summary>
internal static class Ext4PlannerSelinux
{
    /// <summary>Maximum number of comma-separated file-context paths. <para>最大逗号分隔 file_contexts 路径数。</para></summary>
    internal const int MaxPaths = 8;

    /// <summary>
    /// Validates the file-contexts value by splitting it on commas and rejecting more than
    /// <see cref="MaxPaths"/> non-empty paths.
    /// <para>按逗号拆分 file_contexts 取值并拒绝超过 <see cref="MaxPaths"/> 个非空路径。</para>
    /// </summary>
    /// <param name="fileContexts">Raw file-contexts value, or <see langword="null"/> when absent. <para>原始 file_contexts 取值；未提供时为 <see langword="null"/>。</para></param>
    /// <exception cref="ArgumentException">More than <see cref="MaxPaths"/> paths were supplied. <para>提供的路径超过 <see cref="MaxPaths"/> 个。</para></exception>
    internal static void ValidatePathList(string? fileContexts)
    {
        if (fileContexts is not null)
        {
            _ = SplitPaths(fileContexts);
        }
    }

    /// <summary>
    /// Opens the label handle for the supplied file-contexts value; an absent value, or a value whose comma-separated tokens
    /// are all empty, yields <see langword="null"/> and writes no labels.
    /// <para>为给定的 file_contexts 取值打开标签句柄；未提供或逗号分隔的记号全为空时返回 <see langword="null"/> 且不写标签。</para>
    /// </summary>
    /// <param name="fileContexts">Raw file-contexts value, or <see langword="null"/> when absent. <para>原始 file_contexts 取值；未提供时为 <see langword="null"/>。</para></param>
    /// <returns>The loaded engine, or <see langword="null"/> when no path was supplied. <para>加载完成的引擎；未提供路径时为 <see langword="null"/>。</para></returns>
    /// <exception cref="ArgumentException">More than <see cref="MaxPaths"/> paths were supplied. <para>提供的路径超过 <see cref="MaxPaths"/> 个。</para></exception>
    /// <exception cref="FileNotFoundException">A supplied path and its <c>.bin</c> companion do not exist. <para>某个提供的路径与其 <c>.bin</c> 伴随文件均不存在。</para></exception>
    /// <exception cref="InvalidDataException">A supplied file is malformed or contains an unsupported pattern. <para>提供的文件格式错误或含有不支持的模式。</para></exception>
    internal static SelinuxFileContexts? Open(string? fileContexts)
    {
        if (fileContexts is null)
        {
            return null;
        }

        var paths = SplitPaths(fileContexts);
        if (paths.Count == 0)
        {
            return null;
        }

        foreach (var path in paths)
        {
            try
            {
                _ = SelinuxFileContexts.Open([path], new SelinuxFileContextsOptions { Validate = true, BaseOnly = true });
            }
            catch (InvalidDataException error) when (error.Message.Contains("Multiple specifications", StringComparison.Ordinal))
            {
                // Duplicate specifications stay accepted; later rules override earlier ones during lookup.
            }
        }

        return SelinuxFileContexts.Open(paths);
    }

    /// <summary>
    /// Resolves one label and returns the <c>security.selinux</c> xattr value: the UTF-8 label followed by its terminating
    /// NUL. A miss, <c>&lt;&lt;none&gt;&gt;</c> exclusion, invalid key or match error is fatal.
    /// <para>解析一条标签并返回 <c>security.selinux</c> 扩展属性值：UTF-8 标签加结尾 NUL。未命中、<c>&lt;&lt;none&gt;&gt;</c>
    /// 排除、非法键或匹配错误均为致命失败。</para>
    /// </summary>
    /// <param name="contexts">Opened label handle. <para>已打开的标签句柄。</para></param>
    /// <param name="filename">Lookup path including the mount point prefix. <para>含挂载点前缀的查找路径。</para></param>
    /// <param name="mode">Inode mode before <c>fs_config</c> permission rewriting. <para>权限改写前的 inode 模式。</para></param>
    /// <returns>The NUL-terminated label bytes. <para>以 NUL 结尾的标签字节。</para></returns>
    /// <exception cref="InvalidOperationException">The lookup did not produce a label. <para>查找未产生标签。</para></exception>
    internal static byte[] EncodeXattrValue(SelinuxFileContexts contexts, string filename, ushort mode)
    {
        var result = contexts.Lookup(filename, mode);
        if (!result.IsFound)
        {
            var diagnostic = result.Status == SelinuxLookupStatus.Error && !string.IsNullOrEmpty(result.Diagnostic)
                ? ": " + result.Diagnostic
                : string.Empty;
            var message = $"Failed to look up SELinux label for '{filename}': {result.Status} (errno {result.Errno}){diagnostic}.";
            if (result.Status == SelinuxLookupStatus.Error)
            {
                throw new InvalidDataException(message);
            }

            throw new InvalidOperationException(message);
        }

        var label = Encoding.UTF8.GetBytes(result.Label!);
        var value = new byte[label.Length + 1];
        label.CopyTo(value, 0);
        return value;
    }

    private static IReadOnlyList<string> SplitPaths(string fileContexts)
    {
        var paths = fileContexts.Split(',', StringSplitOptions.RemoveEmptyEntries);
        if (paths.Length > MaxPaths)
        {
            throw new ArgumentException($"The file-context option accepts at most {MaxPaths} paths.", nameof(fileContexts));
        }

        return paths;
    }
}

/// <summary>Encodes directory entry names as UTF-8 byte sequences for byte-oriented on-disk structures. <para>把目录项名称编码为 UTF-8 字节序列，供面向字节的磁盘结构使用。</para></summary>
internal static class Ext4PlannerNameEncoding
{
    /// <summary>Maximum directory entry name length in bytes. <para>目录项名称的最大字节长度。</para></summary>
    internal const int MaxNameLength = 255;

    /// <summary>Encodes a name and rejects names longer than the ext4 directory entry limit. <para>编码名称并拒绝超过 ext4 目录项上限的名称。</para></summary>
    /// <param name="name">Directory entry name without path separators. <para>不含路径分隔符的目录项名称。</para></param>
    /// <returns>The UTF-8 bytes stored in the entry. <para>写入目录项的 UTF-8 字节。</para></returns>
    /// <exception cref="ArgumentException">The encoded name exceeds 255 bytes or contains NUL. <para>编码后的名称超过 255 字节或包含 NUL。</para></exception>
    internal static byte[] Encode(string name)
    {
        ArgumentNullException.ThrowIfNull(name);
        if (name.Contains('\0', StringComparison.Ordinal))
        {
            throw new ArgumentException("Directory entry names cannot contain NUL.", nameof(name));
        }

        var bytes = Encoding.UTF8.GetBytes(name);
        if (bytes.Length > MaxNameLength)
        {
            throw new ArgumentException($"Directory entry name exceeds {MaxNameLength} UTF-8 bytes.", nameof(name));
        }

        return bytes;
    }
}

/// <summary>Compares directory names by the unsigned byte order of their UTF-8 encodings. <para>按 UTF-8 编码的无符号字节序比较目录名。</para></summary>
internal sealed class Ext4PlannerAlphasort : IComparer<string>
{
    /// <summary>Shared comparer instance. <para>共享比较器实例。</para></summary>
    internal static readonly Ext4PlannerAlphasort Instance = new();

    /// <summary>Compares two names byte by byte in UTF-8. <para>按 UTF-8 逐字节比较两个名称。</para></summary>
    /// <param name="x">First name. <para>第一个名称。</para></param>
    /// <param name="y">Second name. <para>第二个名称。</para></param>
    /// <returns>A negative value, zero or a positive value according to byte order. <para>按字节序返回负值、零或正值。</para></returns>
    public int Compare(string? x, string? y)
    {
        if (ReferenceEquals(x, y))
        {
            return 0;
        }

        if (x is null)
        {
            return -1;
        }

        if (y is null)
        {
            return 1;
        }

        var left = Encoding.UTF8.GetBytes(x);
        var right = Encoding.UTF8.GetBytes(y);
        var length = Math.Min(left.Length, right.Length);
        for (var index = 0; index < length; index++)
        {
            var difference = left[index] - right[index];
            if (difference != 0)
            {
                return difference;
            }
        }

        return left.Length - right.Length;
    }
}