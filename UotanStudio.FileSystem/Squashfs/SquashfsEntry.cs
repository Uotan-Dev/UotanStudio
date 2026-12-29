namespace UotanStudio.FileSystem.Squashfs;

internal enum SquashfsEntryKind
{
    /// <summary>Directory. <para>目录。</para></summary>
    Directory,

    /// <summary>Regular file. <para>常规文件。</para></summary>
    RegularFile,

    /// <summary>Symbolic link. <para>符号链接。</para></summary>
    SymbolicLink,

    /// <summary>Block device. <para>块设备。</para></summary>
    BlockDevice,

    /// <summary>Character device. <para>字符设备。</para></summary>
    CharDevice,

    /// <summary>Named pipe (FIFO). <para>命名管道（FIFO）。</para></summary>
    Fifo,

    /// <summary>Socket. <para>套接字。</para></summary>
    Socket,
}

internal sealed class SquashfsInode
{
    internal SquashfsEntryKind Kind { get; set; }
    internal ushort RawType { get; set; }
    internal ushort Mode { get; set; }
    internal ushort UidIndex { get; set; }
    internal ushort GidIndex { get; set; }
    internal uint ModifiedTime { get; set; }
    internal uint InodeNumber { get; set; }
    internal long XattrIndex { get; set; } = -1;

    internal ulong DataStart { get; set; }

    internal uint[] BlockSizes { get; set; } = [];

    internal long Size { get; set; }
    internal int FragmentIndex { get; set; } = -1;
    internal int FragmentOffset { get; set; }
    internal bool Sparse { get; set; }

    internal long DirectoryBlock { get; set; }
    internal int DirectoryOffset { get; set; }
    internal long DirectorySize { get; set; }
    internal uint ParentInode { get; set; }

    internal byte[]? Target { get; set; }
    internal uint DeviceNumber { get; set; }
}

internal sealed class SquashfsEntry
{
    internal required string Path { get; init; }
    internal required SquashfsInode Inode { get; init; }
    internal SquashfsEntryKind Kind => Inode.Kind;
    internal long Size => Inode.Size;
}