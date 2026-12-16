namespace UotanStudio.FileSystem.Erofs.Planner;

/// <summary>
/// Layout limits and fixed on-disk sizes the block allocator depends on: the block-size window, the superblock
/// offset, the nid slot geometry and the fixed record alignments the layout derives from them.
/// <para>块分配器依赖的布局上限与固定盘上尺寸：块大小窗口、超级块偏移、nid 槽几何，以及布局据其推导的
/// 固定记录对齐。</para>
/// </summary>
internal static class ErofsLayoutConstants
{
    /// <summary>Largest filesystem block the allocator accepts (<c>EROFS_MAX_BLOCK_SIZE</c>).
    /// <para>分配器接受的最大文件系统块（<c>EROFS_MAX_BLOCK_SIZE</c>）。</para></summary>
    internal const int MaxBlockSize = 4096;

    /// <summary>Smallest block size the format defines, as a bit shift: 512 bytes.
    /// <para>格式约定的最小块大小，以位移表示：512 字节。</para></summary>
    internal const int MinBlockBits = 9;

    /// <summary>Largest block size the format defines, as a bit shift: 4096 bytes.
    /// <para>格式约定的最大块大小，以位移表示：4096 字节。</para></summary>
    internal const int MaxBlockBits = 12;

    /// <summary>Byte offset of the superblock inside block 0 (<c>EROFS_SUPER_OFFSET</c>).
    /// <para>超级块在块 0 内的字节偏移（<c>EROFS_SUPER_OFFSET</c>）。</para></summary>
    internal const int SuperOffset = 1024;

    /// <summary>Bit shift of one inode slot (<c>EROFS_ISLOTBITS</c>); a nid addresses 32-byte slots.
    /// <para>单个 inode 槽的位移（<c>EROFS_ISLOTBITS</c>）；一个 nid 按 32 字节槽寻址。</para></summary>
    internal const int SlotBits = 5;

    /// <summary>Bytes covered by one nid (<c>EROFS_SLOTSIZE</c>).
    /// <para>一个 nid 覆盖的字节数（<c>EROFS_SLOTSIZE</c>）。</para></summary>
    internal const int SlotSize = 1 << SlotBits;

    /// <summary>Bit that marks a nid as living in the metadata box (<c>EROFS_DIRENT_NID_METABOX_BIT</c>).
    /// <para>标记 nid 位于元数据盒中的位（<c>EROFS_DIRENT_NID_METABOX_BIT</c>）。</para></summary>
    internal const int NidMetaboxBit = 63;

    /// <summary>Mask selecting the slot number of a nid (<c>EROFS_DIRENT_NID_MASK</c>).
    /// <para>选择 nid 槽号的掩码（<c>EROFS_DIRENT_NID_MASK</c>）。</para></summary>
    internal const ulong NidMask = (1UL << NidMetaboxBit) - 1;

    /// <summary>Value that represents an undecided block address (<c>EROFS_NULL_ADDR</c>).
    /// <para>表示块地址尚未决定的值（<c>EROFS_NULL_ADDR</c>）。</para></summary>
    internal const ulong NullAddress = ulong.MaxValue;

    /// <summary>Value that represents an inode whose nid is not assigned yet (<c>EROFS_NID_UNALLOCATED</c>).
    /// <para>表示尚未分配 nid 的 inode 的值（<c>EROFS_NID_UNALLOCATED</c>）。</para></summary>
    internal const ulong UnallocatedNid = ulong.MaxValue;

    /// <summary>Size of <c>struct erofs_inode_compact</c>, the alignment of an <c>INODE</c> buffer.
    /// <para><c>struct erofs_inode_compact</c> 的大小，即 <c>INODE</c> 缓冲的对齐。</para></summary>
    internal const int CompactInodeSize = 32;

    /// <summary>Size of <c>struct erofs_xattr_entry</c>, the alignment of shared xattr data.
    /// <para><c>struct erofs_xattr_entry</c> 的大小，即共享 xattr 数据的对齐。</para></summary>
    internal const int XattrEntrySize = 4;

    /// <summary>Size of <c>struct erofs_deviceslot</c> (<c>EROFS_DEVT_SLOT_SIZE</c>).
    /// <para><c>struct erofs_deviceslot</c> 的大小（<c>EROFS_DEVT_SLOT_SIZE</c>）。</para></summary>
    internal const int DeviceSlotSize = 128;

    /// <summary>Highest nid a non-48-bit superblock can address (the on-disk field is 16 bits).
    /// <para>非 48 位超级块可寻址的最大 nid（盘上该字段为 16 位）。</para></summary>
    internal const ulong MaxCompactRootNid = 0xffff;
}