namespace UotanStudio.FileSystem.Metadata;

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

internal sealed record FileSystemSourceEntry
{
    internal required string Path { get; init; }

    internal required FileSystemSourceEntryKind Kind { get; init; }

    internal ushort Mode { get; init; }

    internal uint Uid { get; init; }

    internal uint Gid { get; init; }

    internal long MtimeSeconds { get; init; }

    internal uint MtimeNanoseconds { get; init; }

    internal string? SymlinkTarget { get; init; }

    internal uint Rdev { get; init; }

    internal int? HardlinkGroup { get; init; }

    internal IReadOnlyDictionary<string, byte[]>? Xattrs { get; init; }

    internal ushort Permissions => (ushort)(Mode & 0xFFF);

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
    /// only when they contradict each other: the mode word stays authoritative, and the recorded name is the
    /// fallback when the mode word carries no kind bits.
    /// <para>由模式字与记录名称解析一个已采集条目的类型，仅当两者矛盾时拒绝：模式字仍为权威，记录名称是模式字
    /// 不含类型位时的回退。</para></summary>
    /// <param name="mode">Recorded mode word, which may carry no kind bits.
    /// <para>记录的模式字，可能不含类型位。</para></param>
    /// <param name="recordedType">Recorded kind name, or <see langword="null"/> when the field is absent.
    /// <para>记录的类型名；字段缺失时为 <see langword="null"/>。</para></param>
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