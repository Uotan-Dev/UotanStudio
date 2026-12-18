using System.Text;
using UotanStudio.Core.Repacking;

namespace UotanStudio.FileSystem.F2fs.Planner;

/// <summary>
/// Entry kind of one tree-loading input node.
/// <para>目录树装载输入节点的类型。</para>
/// </summary>
internal enum F2fsSloadEntryKind
{
    RegularFile,

    Directory,

    SymbolicLink,

    Special,
}

/// <summary>
/// Orders names by their UTF-8 byte sequence.
/// <para>按 UTF-8 字节序列比较名称。</para>
/// </summary>
internal sealed class F2fsSloadUtf8NameComparer : IComparer<string>
{
    internal static readonly F2fsSloadUtf8NameComparer Instance = new();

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

        return Encoding.UTF8.GetBytes(x).AsSpan().SequenceCompareTo(Encoding.UTF8.GetBytes(y));
    }
}

/// <summary>
/// One node of an explicit tree-loading input tree: name, kind, POSIX metadata, content source, symlink target, extended attributes, casefold flag and optional hardlink group key.
/// <para>显式目录树装载输入树中的一个节点：名称、类型、POSIX 元数据、内容来源、符号链接目标、扩展属性、大小写折叠标志与可选硬链接组键。</para>
/// </summary>
internal sealed class F2fsSloadEntry
{
    internal const ushort DefaultFileMode = 0x1A4;

    internal const ushort DefaultDirectoryMode = 0x1ED;

    internal const ushort DefaultSymlinkMode = 0x1FF;

    /// <summary>Entry name as UTF-8 text; it must not be empty, dot, dot-dot or contain a slash or NUL. <para>UTF-8 文本形式的条目名；不得为空、点、双点，也不得包含斜杠或 NUL。</para></summary>
    public required string Name { get; init; }

    /// <summary>Entry kind; special files are skipped. <para>条目类型；特殊文件会被跳过。</para></summary>
    public F2fsSloadEntryKind Kind { get; init; }

    /// <summary>Permission bits including setuid, setgid and sticky (0x0FFF); the file type is added by the planner. <para>权限位，含 setuid、setgid 与 sticky（0x0FFF）；类型位由规划器补上。</para></summary>
    public ushort Mode { get; init; } = DefaultFileMode;

    /// <summary>Owner user id stored as the full 32-bit inode field. <para>属主用户 id，按完整 32 位写入 inode 字段。</para></summary>
    public uint Uid { get; init; }

    /// <summary>Owner group id stored as the full 32-bit inode field. <para>属组 id，按完整 32 位写入 inode 字段。</para></summary>
    public uint Gid { get; init; }

    /// <summary>Modification time in seconds used when the manifest does not fix the build time. <para>清单未固定构建时间时使用的秒级修改时间。</para></summary>
    public uint Mtime { get; init; }

    /// <summary>Nanosecond component of the modification time, below one second; zero when unknown.
    /// <para>修改时间的纳秒分量，小于一秒；未知时为零。</para></summary>
    public uint MtimeNanoseconds { get; init; }

    /// <summary>Access time in seconds, or <see langword="null"/> to use the resolved modification time.
    /// <para>访问时间（秒）；为 <see langword="null"/> 时使用解析后的修改时间。</para></summary>
    public long? AtimeSeconds { get; init; }

    /// <summary>Nanosecond component of the access time. <para>访问时间的纳秒分量。</para></summary>
    public uint AtimeNanoseconds { get; init; }

    /// <summary>Change time in seconds, or <see langword="null"/> to use the resolved modification time.
    /// <para>状态变更时间（秒）；为 <see langword="null"/> 时使用解析后的修改时间。</para></summary>
    public long? CtimeSeconds { get; init; }

    /// <summary>Nanosecond component of the change time. <para>状态变更时间的纳秒分量。</para></summary>
    public uint CtimeNanoseconds { get; init; }

    /// <summary>Creation time in seconds, or <see langword="null"/> when the source carried none.
    /// <para>创建时间（秒）；源未携带时为 <see langword="null"/>。</para></summary>
    public long? BirthTimeSeconds { get; init; }

    /// <summary>Nanosecond component of the creation time. <para>创建时间的纳秒分量。</para></summary>
    public uint BirthTimeNanoseconds { get; init; }

    /// <summary>In-memory content of a regular file. <para>常规文件的内存内容。</para></summary>
    public byte[]? Content { get; init; }

    /// <summary>Source path of a regular file read lazily when <see cref="Content"/> is null. <para><see cref="Content"/> 为空时惰性读取的常规文件源路径。</para></summary>
    public string? SourcePath { get; init; }

    /// <summary>Raw symlink target bytes. <para>符号链接目标原始字节。</para></summary>
    public byte[]? SymlinkTarget { get; init; }

    /// <summary>Explicit hardlink group key for regular files; equal keys share one inode and increment its link count. <para>常规文件的显式硬链接组键；相同键共享一个 inode 并累加链接数。</para></summary>
    public string? HardlinkKey { get; init; }

    /// <summary>
    /// Capability bitmask reported by the Android fs_config table; parsed and kept, but no <c>security.capability</c> xattr is written.
    /// <para>Android fs_config 表给出的 capability 位掩码；解析并保留，但不写入 <c>security.capability</c> 扩展属性。</para>
    /// </summary>
    public ulong Capabilities { get; init; }

    /// <summary>Raw direct <c>security.selinux</c> bytes written verbatim for this entry (application edit and preserved rebuild only); <see langword="null"/> lets the file-contexts engine resolve the label, and a non-null value overrides and skips that lookup. <para>为此条目原样写入的直接 <c>security.selinux</c> 原始字节（仅应用层编辑与保留重建）；为 <see langword="null"/> 时由 file-contexts 引擎解析标签，非空时覆盖并跳过该查找。</para></summary>
    public byte[]? SelinuxLabel { get; init; }

    /// <summary>Extended attributes keyed by prefixed name and written verbatim; a <c>security.selinux</c> entry overrides <see cref="SelinuxLabel"/>.
    /// <para>以前缀名称为键、原样写入的扩展属性；<c>security.selinux</c> 项覆盖 <see cref="SelinuxLabel"/>。</para></summary>
    public IReadOnlyDictionary<string, byte[]>? Xattrs { get; init; }

    /// <summary>Whether a directory carries the casefold flag; ignored for non-directory entries, which reject the flag.
    /// <para>目录是否携带大小写折叠标志；非目录条目忽略该标志，携带时会校验失败。</para></summary>
    public bool Casefold { get; init; }

    /// <summary>Child entries of a directory, in unspecified order. <para>目录子项，顺序任意。</para></summary>
    public IReadOnlyList<F2fsSloadEntry> Children { get; init; } = [];

    /// <summary>Effective content length of a regular file. <para>常规文件的有效内容长度。</para></summary>
    internal long ResolveSize()
    {
        if (Kind != F2fsSloadEntryKind.RegularFile)
        {
            return 0;
        }

        if (Content is not null)
        {
            return Content.LongLength;
        }

        if (SourcePath is not null)
        {
            return new FileInfo(SourcePath).Length;
        }

        return 0;
    }

    /// <summary>Creates a regular file entry backed by memory content. <para>创建以内存内容为后端的常规文件条目。</para></summary>
    internal static F2fsSloadEntry File(string name, ReadOnlySpan<byte> content, ushort mode = DefaultFileMode,
        uint uid = 0, uint gid = 0, uint mtime = 0, string? hardlinkKey = null, ulong capabilities = 0,
        byte[]? selinuxLabel = null, uint mtimeNanoseconds = 0, IReadOnlyDictionary<string, byte[]>? xattrs = null) => new()
        {
            Name = name,
            Kind = F2fsSloadEntryKind.RegularFile,
            Mode = mode,
            Uid = uid,
            Gid = gid,
            Mtime = mtime,
            MtimeNanoseconds = mtimeNanoseconds,
            Content = content.ToArray(),
            HardlinkKey = hardlinkKey,
            Capabilities = capabilities,
            SelinuxLabel = selinuxLabel,
            Xattrs = xattrs,
        };

    /// <summary>Creates a regular file entry backed by a source path. <para>创建以源路径为后端的常规文件条目。</para></summary>
    internal static F2fsSloadEntry FileFromPath(string name, string sourcePath, ushort mode = DefaultFileMode,
        uint uid = 0, uint gid = 0, uint mtime = 0, string? hardlinkKey = null, ulong capabilities = 0,
        byte[]? selinuxLabel = null, uint mtimeNanoseconds = 0, IReadOnlyDictionary<string, byte[]>? xattrs = null) => new()
        {
            Name = name,
            Kind = F2fsSloadEntryKind.RegularFile,
            Mode = mode,
            Uid = uid,
            Gid = gid,
            Mtime = mtime,
            MtimeNanoseconds = mtimeNanoseconds,
            SourcePath = sourcePath,
            HardlinkKey = hardlinkKey,
            Capabilities = capabilities,
            SelinuxLabel = selinuxLabel,
            Xattrs = xattrs,
        };

    /// <summary>Creates a directory entry with the given children. <para>创建带指定子项的目录条目。</para></summary>
    internal static F2fsSloadEntry Directory(string name, IReadOnlyList<F2fsSloadEntry> children,
        ushort mode = DefaultDirectoryMode, uint uid = 0, uint gid = 0, uint mtime = 0, ulong capabilities = 0,
        byte[]? selinuxLabel = null, uint mtimeNanoseconds = 0, bool casefold = false,
        IReadOnlyDictionary<string, byte[]>? xattrs = null) => new()
        {
            Name = name,
            Kind = F2fsSloadEntryKind.Directory,
            Mode = mode,
            Uid = uid,
            Gid = gid,
            Mtime = mtime,
            MtimeNanoseconds = mtimeNanoseconds,
            Children = children,
            Capabilities = capabilities,
            SelinuxLabel = selinuxLabel,
            Xattrs = xattrs,
            Casefold = casefold,
        };

    /// <summary>Creates a symbolic link entry with a UTF-8 target. <para>创建带 UTF-8 目标的符号链接条目。</para></summary>
    internal static F2fsSloadEntry Symlink(string name, string target, ushort mode = DefaultSymlinkMode,
        uint uid = 0, uint gid = 0, uint mtime = 0, ulong capabilities = 0, byte[]? selinuxLabel = null,
        uint mtimeNanoseconds = 0, IReadOnlyDictionary<string, byte[]>? xattrs = null) => new()
        {
            Name = name,
            Kind = F2fsSloadEntryKind.SymbolicLink,
            Mode = mode,
            Uid = uid,
            Gid = gid,
            Mtime = mtime,
            MtimeNanoseconds = mtimeNanoseconds,
            SymlinkTarget = Encoding.UTF8.GetBytes(target),
            Capabilities = capabilities,
            SelinuxLabel = selinuxLabel,
            Xattrs = xattrs,
        };

    /// <summary>Creates a special entry that the planner skips. <para>创建规划器跳过的特殊条目。</para></summary>
    internal static F2fsSloadEntry Special(string name, ushort mode = DefaultFileMode, uint mtime = 0) => new()
    {
        Name = name,
        Kind = F2fsSloadEntryKind.Special,
        Mode = mode,
        Mtime = mtime,
    };
}

/// <summary>
/// Per-path metadata override used by directory-backed manifests.
/// <para>目录型清单使用的按路径元数据覆盖。</para>
/// </summary>
internal sealed record F2fsSloadMetadataOverride(ushort Mode, uint Uid, uint Gid, uint? Mtime = null, uint? MtimeNanoseconds = null);

/// <summary>
/// One canned fs_config row: owner uid/gid, mode bits parsed as octal and the 64-bit capability mask.
/// <para>一条 canned fs_config 记录：属主 uid/gid、按八进制解析的模式位与 64 位 capability 掩码。</para>
/// </summary>
internal sealed record F2fsSloadFsConfigEntry(uint Uid, uint Gid, ushort Mode, ulong Capabilities);

/// <summary>
/// Loads an Android <c>canned_fs_config</c> file: space tokenization, optional leading slash stripping, octal mode, <c>capabilities=</c> token parsed with base 0 and last duplicate winning.
/// <para>加载 Android <c>canned_fs_config</c> 文件：空格分词、去除可选前导斜杠、八进制模式、<c>capabilities=</c> 标记按 0 进制解析、重复路径以后者为准。</para>
/// </summary>
internal static class F2fsSloadFsConfigLoader
{
    /// <summary>
    /// Reads and parses a canned fs_config file; malformed lines, unparsable numbers or empty input fail explicitly.
    /// <para>读取并解析 canned fs_config 文件；格式错误的行、无法解析的数字或空输入会明确失败。</para>
    /// </summary>
    internal static IReadOnlyDictionary<string, F2fsSloadFsConfigEntry> Load(string path)
    {
        ArgumentException.ThrowIfNullOrEmpty(path);
        var entries = new Dictionary<string, F2fsSloadFsConfigEntry>(StringComparer.Ordinal);
        var lineNumber = 0;
        foreach (var rawLine in File.ReadLines(path))
        {
            lineNumber++;
            var line = rawLine;
            if (line.StartsWith(' '))
            {
                line = "/" + line;
            }

            var tokens = line.Split(' ', StringSplitOptions.RemoveEmptyEntries);
            if (tokens.Length < 4)
            {
                throw new FormatException($"F2FS fs_config line {lineNumber} has fewer than four fields.");
            }

            foreach (var token in tokens)
            {
                if (token.Length == 0)
                {
                    throw new FormatException($"F2FS fs_config line {lineNumber} contains an empty field.");
                }
            }

            var entryPath = tokens[0][0] == '/' ? tokens[0][1..] : tokens[0];
            if (!uint.TryParse(tokens[1], System.Globalization.NumberStyles.Integer, System.Globalization.CultureInfo.InvariantCulture, out var uid) ||
                !uint.TryParse(tokens[2], System.Globalization.NumberStyles.Integer, System.Globalization.CultureInfo.InvariantCulture, out var gid))
            {
                throw new FormatException($"F2FS fs_config line {lineNumber} has an invalid uid or gid.");
            }

            if (!TryParseOctal(tokens[3], out var mode))
            {
                throw new FormatException($"F2FS fs_config line {lineNumber} has an invalid octal mode.");
            }

            ulong capabilities = 0;
            foreach (var token in tokens.Skip(4))
            {
                if (!token.StartsWith("capabilities=", StringComparison.Ordinal))
                {
                    continue;
                }

                if (!TryParseBaseZero(token[13..], out capabilities))
                {
                    throw new FormatException($"F2FS fs_config line {lineNumber} has an invalid capabilities value.");
                }

                break;
            }

            entries[entryPath] = new F2fsSloadFsConfigEntry(uid, gid, unchecked((ushort)mode), capabilities);
        }

        return entries;
    }

    private static bool TryParseOctal(string text, out ulong value)
    {
        value = 0;
        if (text.Length == 0)
        {
            return false;
        }

        foreach (var ch in text)
        {
            if (ch is < '0' or > '7')
            {
                return false;
            }

            value = (value << 3) | (uint)(ch - '0');
        }

        return true;
    }

    private static bool TryParseBaseZero(string text, out ulong value)
    {
        value = 0;
        if (text.Length == 0)
        {
            return false;
        }

        var index = 0;
        var radix = 10;
        if (text.Length > 2 && text[0] == '0' && (text[1] == 'x' || text[1] == 'X'))
        {
            radix = 16;
            index = 2;
        }
        else if (text.Length > 1 && text[0] == '0')
        {
            radix = 8;
            index = 1;
        }

        if (index >= text.Length)
        {
            return false;
        }

        for (; index < text.Length; index++)
        {
            var ch = text[index];
            int digit;
            if (ch is >= '0' and <= '9')
            {
                digit = ch - '0';
            }
            else if (ch is >= 'a' and <= 'f')
            {
                digit = ch - 'a' + 10;
            }
            else if (ch is >= 'A' and <= 'F')
            {
                digit = ch - 'A' + 10;
            }
            else
            {
                return false;
            }

            if (digit >= radix)
            {
                return false;
            }

            if (value > (ulong.MaxValue - (ulong)digit) / (ulong)radix)
            {
                return false;
            }

            value = value * (ulong)radix + (ulong)digit;
        }

        return true;
    }
}

/// <summary>
/// Options for scanning a source directory into a tree-loading manifest.
/// <para>把源目录扫描为目录树装载清单的选项。</para>
/// </summary>
internal sealed class F2fsSloadMetadataOptions
{
    /// <summary>Fixed build time overriding every entry timestamp; <see langword="null"/> uses source times. <para>覆盖每个条目时间戳的固定构建时间；为 <see langword="null"/> 时使用源时间。</para></summary>
    public long? FixedTime { get; init; }

    /// <summary>User id used when an entry has no override. <para>条目无覆盖时使用的用户 id。</para></summary>
    public uint DefaultUid { get; init; }

    /// <summary>Group id used when an entry has no override. <para>条目无覆盖时使用的组 id。</para></summary>
    public uint DefaultGid { get; init; }

    /// <summary>Overrides keyed by image-relative path with forward slashes and no leading slash. <para>以镜像内相对路径（正斜杠、无前导斜杠）为键的覆盖表。</para></summary>
    public IReadOnlyDictionary<string, F2fsSloadMetadataOverride>? Overrides { get; init; }

    /// <summary>Hardlink group keys keyed by image-relative path; only regular files consume them. <para>以镜像内相对路径为键的硬链接组键；仅常规文件使用。</para></summary>
    public IReadOnlyDictionary<string, string>? HardlinkKeys { get; init; }

    /// <summary>Paths excluded from the scan, either absolute or image-relative with forward slashes; whole excluded directories are skipped. <para>从扫描中排除的路径，可为绝对路径或带正斜杠的镜像内相对路径；被排除目录的整个子树都会被跳过。</para></summary>
    public IReadOnlyCollection<string>? ExcludedPaths { get; init; }

    /// <summary>Canned fs_config overrides keyed by image-relative path (no leading or trailing slash; root is empty) copied onto the manifest for the planner to apply. <para>以镜像内相对路径（无前导/尾随斜杠，root 为空）为键的 canned fs_config 覆盖表，复制到清单上供规划器应用。</para></summary>
    public IReadOnlyDictionary<string, F2fsSloadFsConfigEntry>? FsConfig { get; init; }

    /// <summary>Path of a canned fs_config file loaded when <see cref="FsConfig"/> is null. <para><see cref="FsConfig"/> 为空时加载的 canned fs_config 文件路径。</para></summary>
    public string? FsConfigPath { get; init; }

}

/// <summary>
/// Input for one tree-loading run: root children (the root inode itself comes from the formatted image) and the optional fixed build time.
/// <para>一次目录树装载运行的输入：根目录子项（根 inode 来自已格式化镜像）与可选固定构建时间。</para>
/// </summary>
internal sealed class F2fsSloadManifest
{
    /// <summary>Children of the source root; order is irrelevant and is normalized to UTF-8 byte order. <para>源根目录的子项；顺序无关，规划器按 UTF-8 字节序规范化。</para></summary>
    public required IReadOnlyList<F2fsSloadEntry> RootChildren { get; init; }

    /// <summary>Fixed build time overriding every created inode; <see langword="null"/> uses each entry time. <para>覆盖所有新建 inode 的固定构建时间；为 <see langword="null"/> 时使用各条目时间。</para></summary>
    public long? FixedTime { get; init; }

    /// <summary>Default canned fs_config table used when the run options do not supply one; keys are image-relative paths (root empty). <para>运行选项未提供时使用的默认 canned fs_config 表；键为镜像内相对路径（root 为空）。</para></summary>
    public IReadOnlyDictionary<string, F2fsSloadFsConfigEntry>? FsConfig { get; init; }

    /// <summary>Resolves the timestamp written for an entry. <para>解析写入条目的时间戳。</para></summary>
    internal uint ResolveMtime(F2fsSloadEntry entry) => FixedTime is { } fixedTime ? unchecked((uint)fixedTime) : entry.Mtime;

    /// <summary>
    /// Scans a source directory into an explicit manifest, mapping symlinks, regular files and directories and marking unsupported node types as special.
    /// Metadata files generated by repack and excluded paths are skipped; names are validated with the shared F2FS name guard.
    /// <para>把源目录扫描为显式清单：映射符号链接、常规文件与目录，并把不支持的文件类型标记为特殊文件。
    /// 重打包元数据文件与排除路径会被跳过；名称经共享 F2FS 名称守卫校验。</para>
    /// </summary>
    /// <param name="rootPath">Source directory scanned recursively. <para>递归扫描的源目录。</para></param>
    /// <param name="options">Metadata, hardlink and exclusion options; <see langword="null"/> uses defaults. <para>元数据、硬链接与排除选项；为 <see langword="null"/> 时使用默认值。</para></param>
    /// <returns>A manifest whose entries carry resolved metadata and lazily opened source paths. <para>条目携带已解析元数据与惰性打开的源路径的清单。</para></returns>
    internal static F2fsSloadManifest FromDirectory(string rootPath, F2fsSloadMetadataOptions? options = null)
    {
        ArgumentException.ThrowIfNullOrEmpty(rootPath);
        options ??= new F2fsSloadMetadataOptions();
        var fullRoot = Path.GetFullPath(rootPath);
        var children = ScanDirectory(fullRoot, string.Empty, options);
        var fsConfig = options.FsConfig;
        if (fsConfig is null && options.FsConfigPath is not null)
        {
            fsConfig = F2fsSloadFsConfigLoader.Load(options.FsConfigPath);
        }

        return new F2fsSloadManifest
        {
            RootChildren = children,
            FixedTime = options.FixedTime,
            FsConfig = fsConfig,
        };
    }

    /// <summary>
    /// Normalizes an image-relative path table key by converting backslashes to slashes and trimming leading and trailing slashes; the root path becomes empty.
    /// <para>规范化镜像内相对路径表键：反斜杠转正斜杠并去除前导/尾随斜杠；根路径变为空串。</para>
    /// </summary>
    internal static string NormalizeRelativePath(string path) => path.Replace('\\', '/').Trim('/');

    /// <summary>
    /// Enumerates regular-file payload sizes in the order the planner loads them (depth-first, directories entered at their sorted position).
    /// <para>按规划器加载顺序枚举常规文件载荷大小（深度优先，目录在其排序位置进入）。</para>
    /// </summary>
    internal IEnumerable<long> EnumeratePayloadSizes()
    {
        foreach (var child in SortChildren(RootChildren))
        {
            foreach (var size in EnumerateChildPayloadSizes(child))
            {
                yield return size;
            }
        }
    }

    private static IEnumerable<long> EnumerateChildPayloadSizes(F2fsSloadEntry entry)
    {
        if (entry.Kind == F2fsSloadEntryKind.RegularFile)
        {
            yield return entry.ResolveSize();
        }
        else if (entry.Kind == F2fsSloadEntryKind.Directory)
        {
            foreach (var child in SortChildren(entry.Children))
            {
                foreach (var size in EnumerateChildPayloadSizes(child))
                {
                    yield return size;
                }
            }
        }
    }

    internal static List<F2fsSloadEntry> SortChildren(IReadOnlyList<F2fsSloadEntry> children)
    {
        var sorted = new List<F2fsSloadEntry>(children);
        sorted.Sort(static (left, right) => F2fsSloadUtf8NameComparer.Instance.Compare(left.Name, right.Name));
        for (var i = 1; i < sorted.Count; i++)
        {
            if (F2fsSloadUtf8NameComparer.Instance.Compare(sorted[i - 1].Name, sorted[i].Name) == 0)
            {
                throw new InvalidOperationException($"F2FS directory contains duplicate entry name '{sorted[i].Name}'.");
            }
        }

        return sorted;
    }

    private static List<F2fsSloadEntry> ScanDirectory(string fullPath, string relativePrefix, F2fsSloadMetadataOptions options)
    {
        var entries = new List<F2fsSloadEntry>();
        foreach (var child in Directory.EnumerateFileSystemEntries(fullPath))
        {
            var name = Path.GetFileName(child);
            var relative = relativePrefix.Length == 0 ? name : relativePrefix + "/" + name;
            if (IsExcluded(child, relative, options))
            {
                continue;
            }

            FileSystemNameLimits.ValidateEntryName(name, "F2FS");
            var attributes = File.GetAttributes(child);
            F2fsSloadMetadataOverride? over = null;
            if (options.Overrides is not null && options.Overrides.TryGetValue(relative, out var foundOverride))
            {
                over = foundOverride;
            }

            var uid = over?.Uid ?? options.DefaultUid;
            var gid = over?.Gid ?? options.DefaultGid;
            var isSymlink = false;
            string? symlinkTarget = null;
            if ((attributes & FileAttributes.ReparsePoint) != 0)
            {
                symlinkTarget = new FileInfo(child).LinkTarget ?? new DirectoryInfo(child).LinkTarget;
                isSymlink = symlinkTarget is not null;
            }

            var isDirectory = !isSymlink && (attributes & FileAttributes.Directory) != 0;
            var host = F2fsPlannerHostInfo.Read(child, attributes, isDirectory, isSymlink);
            var entryTime = over?.Mtime
                ?? (options.FixedTime is { } fixedTime ? unchecked((uint)fixedTime) : ClampSeconds(host.Mtime));
            var entryNanoseconds = over?.MtimeNanoseconds
                ?? (options.FixedTime is null ? host.MtimeNanoseconds : 0u);
            var isFixed = options.FixedTime is not null;
            var atimeSeconds = isFixed ? (long?)null : host.Atime;
            var atimeNanoseconds = isFixed ? 0u : host.AtimeNanoseconds;
            var ctimeSeconds = isFixed ? (long?)null : host.Ctime;
            var ctimeNanoseconds = isFixed ? 0u : host.CtimeNanoseconds;
            var birthSeconds = isFixed ? (long?)null : host.BirthTime;
            var birthNanoseconds = isFixed ? 0u : host.BirthTimeNanoseconds;
            if (isSymlink)
            {
                entries.Add(new F2fsSloadEntry
                {
                    Name = name,
                    Kind = F2fsSloadEntryKind.SymbolicLink,
                    Mode = over?.Mode ?? F2fsSloadEntry.DefaultSymlinkMode,
                    Uid = uid,
                    Gid = gid,
                    Mtime = entryTime,
                    MtimeNanoseconds = entryNanoseconds,
                    AtimeSeconds = atimeSeconds,
                    AtimeNanoseconds = atimeNanoseconds,
                    CtimeSeconds = ctimeSeconds,
                    CtimeNanoseconds = ctimeNanoseconds,
                    BirthTimeSeconds = birthSeconds,
                    BirthTimeNanoseconds = birthNanoseconds,
                    SymlinkTarget = Encoding.UTF8.GetBytes(symlinkTarget!),
                    Xattrs = host.Xattrs,
                });
                continue;
            }

            if (isDirectory)
            {
                var mode = over?.Mode
                    ?? (host.Mode != 0 ? (ushort)(host.Mode & 0x0FFF) : ReadUnixMode(child, F2fsSloadEntry.DefaultDirectoryMode));
                entries.Add(new F2fsSloadEntry
                {
                    Name = name,
                    Kind = F2fsSloadEntryKind.Directory,
                    Mode = mode,
                    Uid = uid,
                    Gid = gid,
                    Mtime = entryTime,
                    MtimeNanoseconds = entryNanoseconds,
                    AtimeSeconds = atimeSeconds,
                    AtimeNanoseconds = atimeNanoseconds,
                    CtimeSeconds = ctimeSeconds,
                    CtimeNanoseconds = ctimeNanoseconds,
                    BirthTimeSeconds = birthSeconds,
                    BirthTimeNanoseconds = birthNanoseconds,
                    Children = ScanDirectory(child, relative, options),
                    Xattrs = host.Xattrs,
                });
                continue;
            }

            if (File.Exists(child))
            {
                if (RepackMetadata.IsMetadataFile(child))
                {
                    continue;
                }

                string? hardlinkKey = null;
                if (options.HardlinkKeys is not null && options.HardlinkKeys.TryGetValue(relative, out var foundKey))
                {
                    hardlinkKey = foundKey;
                }
                else if (host.LinkCount > 1 && (host.Device != 0 || host.Inode != 0))
                {
                    hardlinkKey = "host:" + host.Device.ToString(System.Globalization.CultureInfo.InvariantCulture)
                        + ":" + host.Inode.ToString(System.Globalization.CultureInfo.InvariantCulture);
                }

                var mode = over?.Mode
                    ?? (host.Mode != 0 ? (ushort)(host.Mode & 0x0FFF) : ReadUnixMode(child, F2fsSloadEntry.DefaultFileMode));
                entries.Add(new F2fsSloadEntry
                {
                    Name = name,
                    Kind = F2fsSloadEntryKind.RegularFile,
                    Mode = mode,
                    Uid = uid,
                    Gid = gid,
                    Mtime = entryTime,
                    MtimeNanoseconds = entryNanoseconds,
                    AtimeSeconds = atimeSeconds,
                    AtimeNanoseconds = atimeNanoseconds,
                    CtimeSeconds = ctimeSeconds,
                    CtimeNanoseconds = ctimeNanoseconds,
                    BirthTimeSeconds = birthSeconds,
                    BirthTimeNanoseconds = birthNanoseconds,
                    SourcePath = child,
                    HardlinkKey = hardlinkKey,
                    Xattrs = host.Xattrs,
                });
                continue;
            }

            entries.Add(new F2fsSloadEntry
            {
                Name = name,
                Kind = F2fsSloadEntryKind.Special,
                Mode = over?.Mode ?? F2fsSloadEntry.DefaultFileMode,
                Uid = uid,
                Gid = gid,
                Mtime = entryTime,
                MtimeNanoseconds = entryNanoseconds,
                AtimeSeconds = atimeSeconds,
                AtimeNanoseconds = atimeNanoseconds,
                CtimeSeconds = ctimeSeconds,
                CtimeNanoseconds = ctimeNanoseconds,
                BirthTimeSeconds = birthSeconds,
                BirthTimeNanoseconds = birthNanoseconds,
                Xattrs = host.Xattrs,
            });
        }

        return entries;
    }

    private static bool IsExcluded(string fullPath, string relative, F2fsSloadMetadataOptions options)
    {
        if (options.ExcludedPaths is null)
        {
            return false;
        }

        var comparison = OperatingSystem.IsWindows() ? StringComparison.OrdinalIgnoreCase : StringComparison.Ordinal;
        foreach (var excluded in options.ExcludedPaths)
        {
            if (string.IsNullOrEmpty(excluded))
            {
                continue;
            }

            if (Path.IsPathFullyQualified(excluded))
            {
                if (string.Equals(Path.GetFullPath(excluded), fullPath, comparison))
                {
                    return true;
                }
            }
            else if (string.Equals(excluded.Replace('\\', '/').TrimStart('/'), relative, comparison))
            {
                return true;
            }
        }

        return false;
    }

    private static uint ClampSeconds(long seconds) => unchecked((uint)Math.Max(0, seconds));

    private static ushort ReadUnixMode(string path, ushort fallback)
    {
        if (OperatingSystem.IsWindows())
        {
            return fallback;
        }

        try
        {
            return (ushort)((int)File.GetUnixFileMode(path) & 0x0FFF);
        }
        catch (PlatformNotSupportedException)
        {
            return fallback;
        }
    }
}