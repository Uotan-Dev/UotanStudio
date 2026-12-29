namespace UotanStudio.FileSystem.Romfs;

internal enum RomfsEntryKind
{
    /// <summary>Hard link pointing at another file header. <para>指向另一文件头的硬链接。</para></summary>
    HardLink,

    /// <summary>Directory. <para>目录。</para></summary>
    Directory,

    /// <summary>Regular file. <para>常规文件。</para></summary>
    RegularFile,

    /// <summary>Symbolic link whose data bytes are the target path. <para>数据字节即目标路径的符号链接。</para></summary>
    SymbolicLink,

    /// <summary>Block device; the spec field carries major/minor numbers. <para>块设备；spec 字段承载主/次设备号。</para></summary>
    BlockDevice,

    /// <summary>Character device; the spec field carries major/minor numbers. <para>字符设备；spec 字段承载主/次设备号。</para></summary>
    CharDevice,

    /// <summary>Socket placeholder. <para>套接字占位条目。</para></summary>
    Socket,

    /// <summary>FIFO placeholder. <para>FIFO 占位条目。</para></summary>
    Fifo,
}

internal sealed class RomfsEntry
{
    internal RomfsEntryKind Kind { get; init; }

    internal required string Name { get; init; }

    internal required string Path { get; init; }

    internal long Size { get; init; }

    internal long HeaderOffset { get; init; }

    internal long DataOffset { get; init; } = -1;

    internal long LinkTargetOffset { get; init; } = -1;

    internal (uint Major, uint Minor) Device { get; init; }

    internal List<RomfsEntry> Children { get; } = [];
}