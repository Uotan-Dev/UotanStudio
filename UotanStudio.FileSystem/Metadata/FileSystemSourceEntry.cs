namespace UotanStudio.FileSystem.Metadata;

/// <summary>Kind of directory entry a source manifest records.
/// <para>源清单记录的目录条目类型。</para></summary>
internal enum FileSystemSourceEntryKind
{
    /// <summary>A directory. <para>目录。</para></summary>
    Directory = 0,

    /// <summary>A regular file whose content lives in the extracted tree.
    /// <para>内容位于解包目录树中的常规文件。</para></summary>
    RegularFile = 1,

    /// <summary>A symbolic link whose target is recorded in the manifest, not read from the host.
    /// <para>目标记录在清单中而不是从宿主读取的符号链接。</para></summary>
    Symlink = 2,

    /// <summary>A character device identified by <see cref="FileSystemSourceEntry.Rdev"/>.
    /// <para>由 <see cref="FileSystemSourceEntry.Rdev"/> 标识的字符设备。</para></summary>
    CharacterDevice = 3,

    /// <summary>A block device identified by <see cref="FileSystemSourceEntry.Rdev"/>.
    /// <para>由 <see cref="FileSystemSourceEntry.Rdev"/> 标识的块设备。</para></summary>
    BlockDevice = 4,

    /// <summary>A FIFO (named pipe). <para>FIFO（命名管道）。</para></summary>
    Fifo = 5,

    /// <summary>A socket. <para>套接字。</para></summary>
    Socket = 6,
}

/// <summary>
/// One entry of a filesystem source manifest: everything about an image path that the extracted host tree does not
/// carry itself. A manifest is the authority for the kind, identity, permissions, timestamp, link target, device
/// number, hard-link grouping and extended attributes of every path, so a host that cannot create symbolic links,
/// device nodes or FIFOs still rebuilds the exact same filesystem; the host supplies only the name and, for a
/// regular file, the content bytes.
/// <para>文件系统源清单的一个条目：镜像路径上宿主目录树自身不携带的一切信息。清单是每条路径的类型、身份、权限、
/// 时间戳、链接目标、设备号、硬链接归组与扩展属性的权威来源，因此无法创建符号链接、设备节点或 FIFO 的宿主仍可
/// 重建出完全相同的文件系统；宿主只提供名称，常规文件另提供内容字节。</para>
/// </summary>
/// <remarks>
/// <para>Paths are image-relative with no leading <c>/</c>, and the root is the empty string. <see cref="Mode"/>
/// is the authoritative POSIX mode word including the kind bits, and <see cref="Kind"/> repeats it so a consumer
/// that never touches the mode still knows the kind. <see cref="MtimeSeconds"/> and
/// <see cref="MtimeNanoseconds"/> carry the modification time as the source recorded it instead of relying on the
/// host file time, which may have a lower resolution or none at all.</para>
/// <para>路径为不含前导 <c>/</c> 的镜像相对路径，根为空字符串。<see cref="Mode"/> 是含类型位的权威 POSIX 模式字，
/// <see cref="Kind"/> 复述该类型，使从不读取模式的消费方也知道类型。<see cref="MtimeSeconds"/> 与
/// <see cref="MtimeNanoseconds"/> 按源镜像记录携带修改时间，而不是依赖分辨率可能更低、甚至不存在的宿主文件时间。</para>
/// </remarks>
internal sealed record FileSystemSourceEntry
{
    /// <summary>Gets the image-relative path with no leading <c>/</c>; the root is the empty string.
    /// <para>获取不含前导 <c>/</c> 的镜像相对路径；根为空字符串。</para></summary>
    internal required string Path { get; init; }

    /// <summary>Gets the entry kind, which is authoritative over how the host represents the path.
    /// <para>获取条目类型，它优先于宿主对该路径的表示。</para></summary>
    internal required FileSystemSourceEntryKind Kind { get; init; }

    /// <summary>Gets the full POSIX mode word, including the kind bits.
    /// <para>获取完整 POSIX 模式字，含类型位。</para></summary>
    internal ushort Mode { get; init; }

    /// <summary>Gets the owner user identifier. <para>获取所有者用户 ID。</para></summary>
    internal uint Uid { get; init; }

    /// <summary>Gets the owner group identifier. <para>获取所有者组 ID。</para></summary>
    internal uint Gid { get; init; }

    /// <summary>Gets the modification time in Unix epoch seconds.
    /// <para>获取 Unix 纪元秒表示的修改时间。</para></summary>
    internal long MtimeSeconds { get; init; }

    /// <summary>Gets the sub-second part of the modification time in nanoseconds.
    /// <para>获取修改时间的亚秒纳秒部分。</para></summary>
    internal uint MtimeNanoseconds { get; init; }

    /// <summary>Gets the symbolic link target for a <see cref="FileSystemSourceEntryKind.Symlink"/> entry, or
    /// <see langword="null"/> for every other kind. <para>获取符号链接条目的目标；其余类型为
    /// <see langword="null"/>。</para></summary>
    internal string? SymlinkTarget { get; init; }

    /// <summary>Gets the on-disk device identifier for a character or block device, or zero for every other kind.
    /// <para>获取字符或块设备的盘上设备号；其余类型为零。</para></summary>
    internal uint Rdev { get; init; }

    /// <summary>Gets the group shared by every path naming one inode, or <see langword="null"/> when the entry has
    /// no hard-link sibling. <para>获取同一 inode 的各路径共享的分组；条目没有硬链接同级时为
    /// <see langword="null"/>。</para></summary>
    internal int? HardlinkGroup { get; init; }

    /// <summary>Gets the extended attributes to publish for this path, or <see langword="null"/> when it carries
    /// none. <para>获取该路径要发布的扩展属性；不携带时为 <see langword="null"/>。</para></summary>
    internal IReadOnlyDictionary<string, byte[]>? Xattrs { get; init; }

    /// <summary>Gets the permission bits of <see cref="Mode"/> without the kind bits.
    /// <para>获取 <see cref="Mode"/> 中不含类型位的权限位。</para></summary>
    internal ushort Permissions => (ushort)(Mode & 0xFFF);

    /// <summary>Reports whether the entry names a file whose content the host provides.
    /// <para>判断该条目是否指名一个由宿主提供内容的文件。</para></summary>
    internal bool HasHostContent => Kind == FileSystemSourceEntryKind.RegularFile;

    /// <summary>Maps one POSIX mode word to the manifest kind it names.
    /// <para>把一个 POSIX 模式字映射为其指名的清单类型。</para></summary>
    /// <param name="mode">Mode word whose high nibble selects the kind. <para>以高半字节选择类型的模式字。</para></param>
    /// <returns>The kind the word names. <para>该模式字指名的类型。</para></returns>
    /// <exception cref="InvalidDataException">The mode names no kind a filesystem entry can carry.
    /// <para>该模式指名了文件系统条目不携带的类型。</para></exception>
    internal static FileSystemSourceEntryKind KindOf(ushort mode) => (mode & 0xF000) switch
    {
        0x4000 => FileSystemSourceEntryKind.Directory,
        0x8000 => FileSystemSourceEntryKind.RegularFile,
        0xA000 => FileSystemSourceEntryKind.Symlink,
        0x2000 => FileSystemSourceEntryKind.CharacterDevice,
        0x6000 => FileSystemSourceEntryKind.BlockDevice,
        0x1000 => FileSystemSourceEntryKind.Fifo,
        0xC000 => FileSystemSourceEntryKind.Socket,
        _ => throw new InvalidDataException(
            $"Filesystem manifest entry names no entry kind: mode 0x{mode:X4}."),
    };

    /// <summary>Maps one manifest kind back to the mode type bits it is stored with.
    /// <para>把一个清单类型映射回其存储所用的模式类型位。</para></summary>
    /// <param name="kind">Manifest kind. <para>清单类型。</para></param>
    /// <returns>The <c>S_IFMT</c> value of the kind. <para>该类型的 <c>S_IFMT</c> 取值。</para></returns>
    internal static ushort TypeBitsOf(FileSystemSourceEntryKind kind) => kind switch
    {
        FileSystemSourceEntryKind.Directory => 0x4000,
        FileSystemSourceEntryKind.RegularFile => 0x8000,
        FileSystemSourceEntryKind.Symlink => 0xA000,
        FileSystemSourceEntryKind.CharacterDevice => 0x2000,
        FileSystemSourceEntryKind.BlockDevice => 0x6000,
        FileSystemSourceEntryKind.Fifo => 0x1000,
        FileSystemSourceEntryKind.Socket => 0xC000,
        _ => throw new InvalidDataException($"Filesystem manifest names no entry kind: {kind}."),
    };

    /// <summary>Resolves the kind of one captured entry from the mode word and the recorded name, refusing the two
    /// only when they contradict each other: the mode word stays authoritative, the recorded name is the fallback a
    /// document written before modes carried kind bits needs.
    /// <para>由模式字与记录名称解析一个已采集条目的类型，仅当两者矛盾时拒绝：模式字仍为权威，记录名称是模式字
    /// 尚未携带类型位之前写出的文档所需的回退。</para></summary>
    /// <param name="mode">Recorded mode word, which may carry no kind bits.
    /// <para>记录的模式字，可能不含类型位。</para></param>
    /// <param name="recordedType">Recorded kind name, or <see langword="null"/> when the document predates it.
    /// <para>记录的类型名；早于该字段的文档为 <see langword="null"/>。</para></param>
    /// <returns>The resolved kind. <para>解析出的类型。</para></returns>
    /// <exception cref="InvalidDataException">The mode carries kind bits that contradict the recorded name, or
    /// neither source names a kind. <para>模式字携带的类型位与记录名称矛盾，或两个来源都未指名类型。</para></exception>
    internal static FileSystemSourceEntryKind ResolveKind(ushort mode, string? recordedType)
    {
        FileSystemSourceEntryKind? recorded = null;
        if (!string.IsNullOrEmpty(recordedType)
            && Enum.TryParse<FileSystemSourceEntryKind>(recordedType, ignoreCase: false, out var parsed)
            && Enum.IsDefined(parsed))
        {
            recorded = parsed;
        }

        if ((mode & 0xF000) == 0)
        {
            return recorded ?? throw new InvalidDataException(
                $"Filesystem manifest entry names no entry kind: mode 0x{mode:X4} and no recorded kind.");
        }

        var kind = KindOf(mode);
        if (recorded is { } declared && declared != kind)
        {
            throw new InvalidDataException(
                $"Filesystem manifest entry records kind {declared} but its mode 0x{mode:X4} names {kind}.");
        }

        return kind;
    }

    /// <summary>Checks the entry for the contradictions a consumer cannot resolve, so a manifest that disagrees
    /// with itself is refused instead of being applied partially.
    /// <para>校验条目中消费方无法化解的矛盾，使自相矛盾的清单被整体拒绝而不是被部分应用。</para></summary>
    /// <exception cref="InvalidDataException">The path is absolute, carries a separator at either end or a
    /// <c>.</c>/<c>..</c> segment; the kind contradicts the mode word; a link target, a device number or
    /// extended attribute names a kind that cannot carry it; a timestamp is out of range.
    /// <para>路径为绝对路径、任一端带分隔符，或含 <c>.</c>/<c>..</c> 段；类型与模式字矛盾；链接目标、设备号或
    /// 扩展属性落在无法承载它的类型上；时间戳超出范围。</para></exception>
    internal void Validate()
    {
        if (Path.Contains('\\') || Path.Contains('\0') || Path.StartsWith('/') || Path.EndsWith('/')
            || Path.Split('/').Any(segment => segment is "." or ".."))
        {
            throw new InvalidDataException($"Filesystem manifest entry path is not image-relative: '{Path}'.");
        }

        if ((Mode & 0xF000) != 0 && KindOf(Mode) != Kind)
        {
            throw new InvalidDataException(
                $"Filesystem manifest entry '{Path}' names kind {Kind} but its mode 0x{Mode:X4} names {KindOf(Mode)}.");
        }

        if (Kind == FileSystemSourceEntryKind.Symlink && SymlinkTarget is null)
        {
            throw new InvalidDataException($"Filesystem manifest symlink '{Path}' carries no target.");
        }

        if (Kind is FileSystemSourceEntryKind.CharacterDevice or FileSystemSourceEntryKind.BlockDevice
            && Rdev == 0)
        {
            throw new InvalidDataException($"Filesystem manifest device '{Path}' carries no device number.");
        }

        if (MtimeNanoseconds >= 1_000_000_000)
        {
            throw new InvalidDataException($"Filesystem manifest entry '{Path}' has an out-of-range timestamp.");
        }
    }
}