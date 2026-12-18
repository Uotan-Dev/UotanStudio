using UotanStudio.FileSystem.Erofs.Models.Inodes;

namespace UotanStudio.FileSystem.Erofs.Planner;

/// <summary>
/// The fields of an inode the record allocation reads or writes. The inode module keeps the real model; it
/// passes one of these states to the allocator and copies the two numbers that must be decided together: the
/// record head (which fixes the nid) and <see cref="InodeNumber"/>.
/// <para>inode 记录分配所读写的一组 inode 字段。inode 模块持有真实模型；它把这样的状态交给分配器，并取回
/// 必须同时决定的两个编号：记录头（决定 nid）与 <see cref="InodeNumber"/>。</para>
/// </summary>
internal sealed class ErofsInodeRecordState
{
    /// <summary>Head reserving the inode record; set by the allocator.
    /// <para>预留 inode 记录的缓冲头，由分配器设置。</para></summary>
    internal ErofsBufferHead? Head { get; set; }

    /// <summary>Head reserving the inline tail data attached behind the record.
    /// <para>附着在记录之后的内联尾部数据缓冲头。</para></summary>
    internal ErofsBufferHead? InlineHead { get; set; }

    /// <summary>Head reserving the inode's data blocks, when one is still pending.
    /// <para>预留 inode 数据块的缓冲头，在仍需待定时提供。</para></summary>
    internal ErofsBufferHead? DataHead { get; set; }

    /// <summary>Width of the record itself, 32 for the compact form or 64 for the extended form.
    /// <para>记录本身的宽度，紧凑形为 32、扩展形为 64。</para></summary>
    internal int InodeIsize { get; set; } = ErofsLayoutConstants.CompactInodeSize;

    /// <summary>Bytes of xattrs stored inside the record.
    /// <para>存放在记录内的 xattr 字节数。</para></summary>
    internal int XattrIsize { get; set; }

    /// <summary>Bytes of extent metadata stored behind the record.
    /// <para>存放在记录之后的 extent 元数据字节数。</para></summary>
    internal int ExtentIsize { get; set; }

    /// <summary>Bytes of tail-end data that would be inlined.
    /// <para>将被内联的尾部数据字节数。</para></summary>
    internal int InlineSize { get; set; }

    /// <summary>Whether the record goes into the metadata box.
    /// <para>记录是否进入元数据盒。</para></summary>
    internal bool InMetabox { get; set; }

    /// <summary>Whether the tail block must still be ballooned later.
    /// <para>尾部块是否仍需稍后气球扩张。</para></summary>
    internal bool LazyTailBlock { get; set; }

    /// <summary>Whether the inode is a directory, which selects the directory placement kind for data blocks
    /// and exempts it from the no-datainline rule. <para>该 inode 是否为目录，决定数据块使用目录放置种类，
    /// 并使其不受禁止数据内联规则约束。</para></summary>
    internal bool IsDirectory { get; set; }

    /// <summary>Whether the payload uses a compressed layout, which keeps the compressed-tail-packing setting in
    /// charge of the inline tail. <para>负载是否使用压缩布局；压缩时内联尾部交由压缩尾内联设置决定。</para></summary>
    internal bool IsCompressed { get; set; }

    /// <summary>Whether the build forbids data inlining for this inode.
    /// <para>本次构建是否禁止该 inode 内联数据。</para></summary>
    internal bool NoDataInline { get; set; }

    /// <summary>Current on-disk data layout, updated by the allocator when it forces the plain or inline form.
    /// <para>当前盘上数据布局，分配器在强制使用平坦或内联形态时更新它。</para></summary>
    internal ErofsDataLayout Layout { get; set; } = ErofsDataLayout.Flat;

    /// <summary>Nid of the record, left unallocated until a dentry needs it.
    /// <para>记录的 nid，在目录项需要之前保持未分配。</para></summary>
    internal ulong Nid { get; set; } = ErofsLayoutConstants.UnallocatedNid;

    /// <summary>Inode serial number taken from the shared counter (<c>inode-&gt;i_ino[0]</c>).
    /// <para>取自共享计数器的 inode 序号（<c>inode-&gt;i_ino[0]</c>）。</para></summary>
    internal ulong InodeNumber { get; set; }

    /// <summary>Data block count the record advertises (<c>inode-&gt;u.i_blocks</c>).
    /// <para>记录声明的数据块数（<c>inode-&gt;u.i_blocks</c>）。</para></summary>
    internal ulong Blocks { get; set; }

    /// <summary>Owner handed to the record's flush handler (<c>inode-&gt;bh-&gt;fsprivate</c>): the inode that
    /// owns the record. <para>交给记录刷出处理器的所有者（<c>inode-&gt;bh-&gt;fsprivate</c>）：拥有该记录的 inode。</para></summary>
    internal object? Owner { get; set; }
}