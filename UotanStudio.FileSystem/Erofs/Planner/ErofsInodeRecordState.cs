using UotanStudio.FileSystem.Erofs.Models.Inodes;

namespace UotanStudio.FileSystem.Erofs.Planner;

/// <summary>
/// The fields of an inode the record allocation reads or writes, mirroring the subset of
/// <c>struct erofs_inode</c> that <c>erofs_prepare_inode_buffer()</c> and <c>erofs_prepare_tail_block()</c> touch.
/// The inode module keeps the real model; it passes one of these states to the allocator and copies the two
/// numbers that must be decided together: the record head (which fixes the nid) and <see cref="InodeNumber"/>.
/// <para>inode 记录分配所读写的一组 inode 字段，对应 <c>struct erofs_inode</c> 中被
/// <c>erofs_prepare_inode_buffer()</c> 与 <c>erofs_prepare_tail_block()</c> 触碰的子集。inode 模块持有真实模型；
/// 它把这样的状态交给分配器，并取回必须同时决定的两个编号：记录头（决定 nid）与
/// <see cref="InodeNumber"/>。</para>
/// </summary>
internal sealed class ErofsInodeRecordState
{
    /// <summary>Head reserving the inode record (<c>inode-&gt;bh</c>); set by the allocator.
    /// <para>预留 inode 记录的缓冲头（<c>inode-&gt;bh</c>），由分配器设置。</para></summary>
    internal ErofsBufferHead? Head { get; set; }

    /// <summary>Head reserving the inline tail data attached behind the record
    /// (<c>inode-&gt;bh_inline</c>). <para>附着在记录之后的内联尾部数据缓冲头（<c>inode-&gt;bh_inline</c>）。</para></summary>
    internal ErofsBufferHead? InlineHead { get; set; }

    /// <summary>Head reserving the inode's data blocks (<c>inode-&gt;bh_data</c>), when one is still pending.
    /// <para>预留 inode 数据块的缓冲头（<c>inode-&gt;bh_data</c>），在仍需待定时提供。</para></summary>
    internal ErofsBufferHead? DataHead { get; set; }

    /// <summary>Width of the record itself, 32 for the compact form or 64 for the extended form
    /// (<c>inode-&gt;inode_isize</c>). <para>记录本身的宽度，紧凑形为 32、扩展形为 64
    /// （<c>inode-&gt;inode_isize</c>）。</para></summary>
    internal int InodeIsize { get; set; } = ErofsLayoutConstants.CompactInodeSize;

    /// <summary>Bytes of xattrs stored inside the record (<c>inode-&gt;xattr_isize</c>).
    /// <para>存放在记录内的 xattr 字节数（<c>inode-&gt;xattr_isize</c>）。</para></summary>
    internal int XattrIsize { get; set; }

    /// <summary>Bytes of extent metadata stored behind the record (<c>inode-&gt;extent_isize</c>).
    /// <para>存放在记录之后的 extent 元数据字节数（<c>inode-&gt;extent_isize</c>）。</para></summary>
    internal int ExtentIsize { get; set; }

    /// <summary>Bytes of tail-end data that would be inlined (<c>inode-&gt;idata_size</c>).
    /// <para>将被内联的尾部数据字节数（<c>inode-&gt;idata_size</c>）。</para></summary>
    internal int InlineSize { get; set; }

    /// <summary>Whether the record goes into the metadata box (<c>inode-&gt;in_metabox</c>).
    /// <para>记录是否进入元数据盒（<c>inode-&gt;in_metabox</c>）。</para></summary>
    internal bool InMetabox { get; set; }

    /// <summary>Whether the tail block must still be ballooned later (<c>inode-&gt;lazy_tailblock</c>).
    /// <para>尾部块是否仍需稍后气球扩张（<c>inode-&gt;lazy_tailblock</c>）。</para></summary>
    internal bool LazyTailBlock { get; set; }

    /// <summary>Whether the inode is a directory, which selects the directory placement kind for data blocks
    /// and exempts it from the <c>no_datainline</c> rule. <para>该 inode 是否为目录，决定数据块使用目录放置种类，
    /// 并使其不受 <c>no_datainline</c> 规则约束。</para></summary>
    internal bool IsDirectory { get; set; }

    /// <summary>Whether the payload uses a compressed layout, which keeps <c>ztailpacking</c> in charge of the
    /// inline tail (<c>is_inode_layout_compression()</c>). <para>负载是否使用压缩布局；压缩时内联尾部交由
    /// <c>ztailpacking</c> 决定（<c>is_inode_layout_compression()</c>）。</para></summary>
    internal bool IsCompressed { get; set; }

    /// <summary>Whether the build forbids data inlining for this inode (<c>params-&gt;no_datainline</c>).
    /// <para>本次构建是否禁止该 inode 内联数据（<c>params-&gt;no_datainline</c>）。</para></summary>
    internal bool NoDataInline { get; set; }

    /// <summary>Current on-disk data layout (<c>inode-&gt;datalayout</c>), updated by the allocator when it
    /// forces the plain or inline form. <para>当前盘上数据布局（<c>inode-&gt;datalayout</c>），分配器在强制使用
    /// 平坦或内联形态时更新它。</para></summary>
    internal ErofsDataLayout Layout { get; set; } = ErofsDataLayout.Flat;

    /// <summary>Nid of the record (<c>inode-&gt;nid</c>), left unallocated until a dentry needs it.
    /// <para>记录的 nid（<c>inode-&gt;nid</c>），在目录项需要之前保持未分配。</para></summary>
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