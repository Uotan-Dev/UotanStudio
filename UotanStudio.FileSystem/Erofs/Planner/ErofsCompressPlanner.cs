using System.Buffers.Binary;
using System.Numerics;
using UotanStudio.FileSystem.Erofs.Models;
using UotanStudio.FileSystem.Erofs.Models.Inodes;

namespace UotanStudio.FileSystem.Erofs.Planner;

/// <summary>
/// Kind of data stored in a compressed inode's inline tail (<c>EROFS_IDATA_TYPE_*</c>).
/// <para>压缩 inode 内联尾部存放的数据种类（<c>EROFS_IDATA_TYPE_*</c>）。</para>
/// </summary>
internal enum ErofsCompressIdataType
{
    /// <summary>Uncompressed bytes stored verbatim (<c>EROFS_IDATA_TYPE_RAW</c>).
    /// <para>原样存放的未压缩字节（<c>EROFS_IDATA_TYPE_RAW</c>）。</para></summary>
    Raw = 0,

    /// <summary>Encoded frame whose length is recorded in the map header (<c>EROFS_IDATA_TYPE_COMPRESSED_DEFAULT</c>).
    /// <para>长度记录在映射头中的编码帧（<c>EROFS_IDATA_TYPE_COMPRESSED_DEFAULT</c>）。</para></summary>
    CompressedDefault = 1,

    /// <summary>Encoded frame that follows the final 2-byte compacted pack, whose length the reader derives instead
    /// (<c>EROFS_IDATA_TYPE_COMPRESSED_END_OF_2B</c>). <para>跟随最后一个 2 字节紧凑包之后的编码帧，其长度由读取方推导
    /// （<c>EROFS_IDATA_TYPE_COMPRESSED_END_OF_2B</c>）。</para></summary>
    CompressedEndOf2B = 2,
}

/// <summary>
/// One logical extent of a compressed inode (<c>struct z_erofs_inmem_extent</c>) plus the list node kept beside it.
/// <see cref="Length"/> is the decoded length, <see cref="Plen"/> the accepted physical length (zero for a fragment
/// reference) and <see cref="Pstart"/> the first physical byte of the frame.
/// <para>压缩 inode 的一个逻辑 extent（<c>struct z_erofs_inmem_extent</c>）加上并列保存的链表节点。
/// <see cref="Length"/> 是解码长度，<see cref="Plen"/> 是已接受的物理长度（fragment 引用为零），
/// <see cref="Pstart"/> 是帧的首个物理字节。</para>
/// </summary>
internal sealed class ErofsInMemExtent
{
    /// <summary>Decoded length in bytes (<c>e-&gt;length</c>). <para>以字节计的解码长度（<c>e-&gt;length</c>）。</para></summary>
    internal int Length { get; set; }

    /// <summary>Accepted physical length in bytes, already rounded for block storage (<c>e-&gt;plen</c>).
    /// <para>已按块存储取整的接受物理长度，以字节计（<c>e-&gt;plen</c>）。</para></summary>
    internal int Plen { get; set; }

    /// <summary>Whether the extent stores its payload verbatim (<c>e-&gt;raw</c>).
    /// <para>该 extent 是否原样存放负载（<c>e-&gt;raw</c>）。</para></summary>
    internal bool Raw { get; set; }

    /// <summary>Whether the extent refers to part of an earlier pcluster (<c>e-&gt;partial</c>).
    /// <para>该 extent 是否引用较早 pcluster 的一部分（<c>e-&gt;partial</c>）。</para></summary>
    internal bool Partial { get; set; }

    /// <summary>Whether the payload lives in the inode's inline tail (<c>e-&gt;inlined</c>).
    /// <para>负载是否位于 inode 的内联尾部（<c>e-&gt;inlined</c>）。</para></summary>
    internal bool Inlined { get; set; }

    /// <summary>First physical byte position of the extent (<c>e-&gt;pstart</c>).
    /// <para>该 extent 的首个物理字节位置（<c>e-&gt;pstart</c>）。</para></summary>
    internal ulong Pstart { get; set; }
}

/// <summary>
/// Build switches of the compression planner: the subset of <c>erofs_importer_params</c> plus the feature switches
/// that decide pcluster geometry, index form and inline-tail policy.
/// <para>压缩规划器的构建开关：<c>erofs_importer_params</c> 的子集，加上决定 pcluster 几何、索引形态与内联尾部策略的
/// 特性开关。</para>
/// </summary>
internal sealed class ErofsCompressOptions
{
    /// <summary>Largest pcluster the image may hold, in blocks (<c>params-&gt;pclusterblks_max</c>, from <c>-C</c>).
    /// <para>镜像可持有的最大 pcluster 块数（<c>params-&gt;pclusterblks_max</c>，来自 <c>-C</c>）。</para></summary>
    internal int PclusterBlocksMax { get; init; } = 1;

    /// <summary>Pcluster size every file starts with, in blocks (<c>params-&gt;pclusterblks_def</c>).
    /// <para>每个文件起始使用的 pcluster 块数（<c>params-&gt;pclusterblks_def</c>）。</para></summary>
    internal int PclusterBlocksDefault { get; init; } = 1;

    /// <summary>Largest encoded extent in bytes, or zero for <c>EROFS_COMPRESSED_EXTENT_UNSPECIFIED</c>
    /// (<c>params-&gt;max_compressed_extent_size</c>). <para>最大编码 extent 字节数；零表示
    /// <c>EROFS_COMPRESSED_EXTENT_UNSPECIFIED</c>（<c>params-&gt;max_compressed_extent_size</c>）。</para></summary>
    internal int MaxCompressedExtentSize { get; init; }

    /// <summary>Whether the full 8-byte index form is forced (<c>params-&gt;no_zcompact</c>, <c>-E legacy-compress</c>).
    /// <para>是否强制使用完整 8 字节索引形态（<c>params-&gt;no_zcompact</c>，<c>-E legacy-compress</c>）。</para></summary>
    internal bool NoZCompact { get; init; }

    /// <summary>Whether the final compressed cluster may be stored beside the inode record
    /// (<c>params-&gt;ztailpacking</c>, <c>-E ztailpacking</c>). <para>最后一个压缩簇是否可存放在 inode 记录旁
    /// （<c>params-&gt;ztailpacking</c>，<c>-E ztailpacking</c>）。</para></summary>
    internal bool Ztailpacking { get; init; }

    /// <summary>Whether regular files go through this module at all (<c>sbi-&gt;available_compr_algs</c> non-zero).
    /// <para>常规文件是否经过本模块（<c>sbi-&gt;available_compr_algs</c> 非零）。</para></summary>
    internal bool CompressFiles { get; init; }

    /// <summary>Whether directory payloads go through this module (<c>params-&gt;compress_dir</c>).
    /// <para>目录负载是否经过本模块（<c>params-&gt;compress_dir</c>）。</para></summary>
    internal bool CompressDirectories { get; init; }

    /// <summary>Whether whole-file fragments are enabled (<c>params-&gt;fragments</c>).
    /// <para>是否启用整文件 fragment（<c>params-&gt;fragments</c>）。</para></summary>
    internal bool Fragments { get; init; }

    /// <summary>Whether a file smaller than one block is packed whole (<c>params-&gt;all_fragments</c>).
    /// <para>不足一块的文件是否整份打包（<c>params-&gt;all_fragments</c>）。</para></summary>
    internal bool AllFragments { get; init; }

    /// <summary>Whether encoded pclusters are deduplicated (<c>params-&gt;dedupe == EROFS_DEDUPE_FORCE_ON</c>).
    /// <para>是否对编码后的 pcluster 去重（<c>params-&gt;dedupe == EROFS_DEDUPE_FORCE_ON</c>）。</para></summary>
    internal bool DedupePclusters { get; init; }

    /// <summary>Pcluster size of the packed inode in blocks (<c>params-&gt;pclusterblks_packed</c>); zero takes
    /// <see cref="PclusterBlocksDefault"/>. <para>packed inode 的 pcluster 块数
    /// （<c>params-&gt;pclusterblks_packed</c>）；零表示取 <see cref="PclusterBlocksDefault"/>。</para></summary>
    internal int PclusterBlocksPacked { get; init; }

    /// <summary>Whether a tail fragment is reused when an earlier one ends with the same bytes
    /// (<c>params-&gt;fragdedupe != EROFS_FRAGDEDUPE_OFF</c>, whose default keeps the reuse on).
    /// <para>较早 fragment 的尾部字节相同时是否复用（<c>params-&gt;fragdedupe != EROFS_FRAGDEDUPE_OFF</c>，
    /// 其默认值保持复用开启）。</para></summary>
    internal bool FragmentDedupe { get; init; } = true;

    /// <summary>Compiled per-file compression hints (<c>cfg.c_compress_hints_file</c> rules).
    /// <para>已编译的逐文件压缩提示（<c>cfg.c_compress_hints_file</c> 规则）。</para></summary>
    internal ErofsCompressHintTable Hints { get; init; } = ErofsCompressHintTable.Empty;

    /// <summary>Host directory the image is built from (<c>cfg.c_src_path</c>), which is the prefix a node's host
    /// path is stripped of before a hint rule is matched (<c>erofs_fspath()</c>).
    /// <para>镜像的宿主源目录（<c>cfg.c_src_path</c>）：命中提示规则之前先剥掉节点宿主路径的这个前缀
    /// （<c>erofs_fspath()</c>）。</para></summary>
    internal string SourceRoot { get; init; } = string.Empty;
}

/// <summary>
/// Mutable per-inode compression fields, mirroring the subset of <c>struct erofs_inode</c> that
/// <c>lib/compress.c</c> reads and writes: the data layout, the advise word, the logical cluster bits, the
/// inline tail, the extent metadata size and the compressed block count.
/// <para>逐 inode 的可变压缩字段，对应 <c>lib/compress.c</c> 读写的 <c>struct erofs_inode</c> 子集：数据布局、
/// advise 字、逻辑簇位数、内联尾部、extent 元数据尺寸与压缩块数。</para>
/// </summary>
internal sealed class ErofsCompressInodeState
{
    /// <summary>Uncompressed payload length (<c>inode-&gt;i_size</c>).
    /// <para>未压缩负载长度（<c>inode-&gt;i_size</c>）。</para></summary>
    internal ulong Size { get; set; }

    /// <summary>Bytes moved into the packed inode (<c>inode-&gt;fragment_size</c>), always zero here.
    /// <para>搬进 packed inode 的字节数（<c>inode-&gt;fragment_size</c>），此处恒为零。</para></summary>
    internal ulong FragmentSize { get; set; }

    /// <summary>Packed-inode offset of the fragment (<c>inode-&gt;fragmentoff</c>).
    /// <para>fragment 在 packed inode 中的偏移（<c>inode-&gt;fragmentoff</c>）。</para></summary>
    internal ulong FragmentOff { get; set; }

    /// <summary>The recorded fragment item, or <see langword="null"/> without one (<c>inode-&gt;fragment</c>).
    /// <para>已登记的 fragment 条目；没有条目时为 <see langword="null"/>（<c>inode-&gt;fragment</c>）。</para></summary>
    internal ErofsFragmentItem? Fragment { get; set; }

    /// <summary>Width of the inode record (<c>inode-&gt;inode_isize</c>).
    /// <para>inode 记录宽度（<c>inode-&gt;inode_isize</c>）。</para></summary>
    internal int InodeIsize { get; set; }

    /// <summary>Inline xattr body size (<c>inode-&gt;xattr_isize</c>).
    /// <para>内联 xattr 体尺寸（<c>inode-&gt;xattr_isize</c>）。</para></summary>
    internal int XattrIsize { get; set; }

    /// <summary>On-disk data layout (<c>inode-&gt;datalayout</c>).
    /// <para>盘上数据布局（<c>inode-&gt;datalayout</c>）。</para></summary>
    internal ErofsDataLayout DataLayout { get; set; }

    /// <summary>Compression advise word (<c>inode-&gt;z_advise</c>).
    /// <para>压缩 advise 字（<c>inode-&gt;z_advise</c>）。</para></summary>
    internal ushort Advise { get; set; }

    /// <summary>Logical cluster size as a bit shift (<c>inode-&gt;z_lclusterbits</c>).
    /// <para>以位移表示的逻辑簇大小（<c>inode-&gt;z_lclusterbits</c>）。</para></summary>
    internal byte LclusterBits { get; set; }

    /// <summary>Inline tail bytes (<c>inode-&gt;idata</c>). <para>内联尾部字节（<c>inode-&gt;idata</c>）。</para></summary>
    internal byte[]? Idata { get; set; }

    /// <summary>Inline tail length (<c>inode-&gt;idata_size</c>).
    /// <para>内联尾部长度（<c>inode-&gt;idata_size</c>）。</para></summary>
    internal int IdataSize { get; set; }

    /// <summary>Kind of bytes in the inline tail (<c>inode-&gt;idata_type</c>).
    /// <para>内联尾部中的字节种类（<c>inode-&gt;idata_type</c>）。</para></summary>
    internal ErofsCompressIdataType IdataType { get; set; }

    /// <summary>Primary on-disk algorithm id (<c>inode-&gt;z_algorithmtype[0]</c>).
    /// <para>主磁盘算法 id（<c>inode-&gt;z_algorithmtype[0]</c>）。</para></summary>
    internal byte AlgorithmHead1 { get; set; }

    /// <summary>Secondary on-disk algorithm id (<c>inode-&gt;z_algorithmtype[1]</c>).
    /// <para>次磁盘算法 id（<c>inode-&gt;z_algorithmtype[1]</c>）。</para></summary>
    internal byte AlgorithmHead2 { get; set; }

    /// <summary>Bytes of compression metadata behind the record (<c>inode-&gt;extent_isize</c>).
    /// <para>记录之后的压缩元数据字节数（<c>inode-&gt;extent_isize</c>）。</para></summary>
    internal int ExtentIsize { get; set; }

    /// <summary>Compressed block count the record advertises (<c>inode-&gt;u.i_blocks</c>).
    /// <para>记录声明的压缩块数（<c>inode-&gt;u.i_blocks</c>）。</para></summary>
    internal ulong CompressedBlocks { get; set; }

    /// <summary>Number of extent index rows (<c>inode-&gt;z_extents</c>).
    /// <para>extent 索引行数量（<c>inode-&gt;z_extents</c>）。</para></summary>
    internal ulong ZExtents { get; set; }
}

/// <summary>
/// One inode's compression context (<c>struct z_erofs_compress_ictx</c>): the per-file switches the preparation step
/// resolves, the accumulated extent list and the host file the segment loop reads.
/// <para>单个 inode 的压缩上下文（<c>struct z_erofs_compress_ictx</c>）：准备步骤解析的逐文件开关、累积的 extent
/// 链表，以及段循环读取的宿主文件。</para>
/// </summary>
internal sealed class ErofsCompressedFilePlan
{
    /// <summary>Inode the plan belongs to (<c>ictx-&gt;inode</c>).
    /// <para>本计划所属的 inode（<c>ictx-&gt;inode</c>）。</para></summary>
    internal ErofsInode Inode { get; init; } = null!;

    /// <summary>Caller-configured compression switches (<c>ictx-&gt;im-&gt;params</c>).
    /// <para>调用方配置的压缩开关（<c>ictx-&gt;im-&gt;params</c>）。</para></summary>
    internal ErofsCompressOptions Options { get; init; } = null!;

    /// <summary>Configured algorithm and encoder (<c>ictx-&gt;ccfg-&gt;handle</c>).
    /// <para>已配置的算法与编码器（<c>ictx-&gt;ccfg-&gt;handle</c>）。</para></summary>
    internal ErofsPclusterCompressor Compressor { get; init; } = null!;

    /// <summary>Largest encoded extent in bytes (<c>ictx-&gt;max_compressed_extent_size</c>).
    /// <para>最大编码 extent 字节数（<c>ictx-&gt;max_compressed_extent_size</c>）。</para></summary>
    internal int MaxCompressedExtentSize { get; set; }

    /// <summary>Whether frames are laid out at unaligned physical positions (<c>ictx-&gt;data_unaligned</c>).
    /// <para>帧是否按非对齐物理位置布局（<c>ictx-&gt;data_unaligned</c>）。</para></summary>
    internal bool DataUnaligned { get; set; }

    /// <summary>Per-file compression fields (<c>inode</c> fields). <para>逐文件压缩字段（<c>inode</c> 字段）。</para></summary>
    internal ErofsCompressInodeState State { get; } = new();

    /// <summary>Extents committed so far (<c>ictx-&gt;extents</c>).
    /// <para>已提交的 extent（<c>ictx-&gt;extents</c>）。</para></summary>
    internal List<ErofsInMemExtent> Extents { get; } = [];

    /// <summary>Number of segments this file is split into (<c>ictx-&gt;seg_num</c>): one for the serialized writer
    /// and <c>ceil((i_size - fragment_size) / 16 MiB)</c> for the multi-threaded writer.
    /// <para>该文件被切分的段数（<c>ictx-&gt;seg_num</c>）：串行写出方为一段，多线程写出方为
    /// <c>ceil((i_size - fragment_size) / 16 MiB)</c> 段。</para></summary>
    internal int SegmentCount { get; set; }

    /// <summary>Packed-inode slot of the file, or <c>~0</c> without fragments (<c>ictx-&gt;tofh</c>).
    /// <para>文件的 packed inode 槽位；无 fragment 时为 <c>~0</c>（<c>ictx-&gt;tofh</c>）。</para></summary>
    internal uint FragmentSlot { get; set; } = uint.MaxValue;

    /// <summary>Whether a deduplicated fragment is being corrected (<c>ictx-&gt;fix_dedupedfrag</c>).
    /// <para>是否正在修正去重后的 fragment（<c>ictx-&gt;fix_dedupedfrag</c>）。</para></summary>
    internal bool FixDedupedFragment { get; set; }

    /// <summary>Whether a fragment was emitted (<c>ictx-&gt;fragemitted</c>).
    /// <para>是否已发出 fragment（<c>ictx-&gt;fragemitted</c>）。</para></summary>
    internal bool FragmentEmitted { get; set; }

    /// <summary>Whether any extent was deduplicated (<c>ictx-&gt;dedupe</c>), which forbids the compacted form.
    /// <para>是否有 extent 被去重（<c>ictx-&gt;dedupe</c>），它禁止紧凑形态。</para></summary>
    internal bool Deduplicated { get; set; }

    /// <summary>Uncompressed copy of the final inline tail to restore when the frame cannot be kept
    /// (<c>inode-&gt;eof_tailraw</c>). <para>帧无法保留时用于还原的未压缩尾部副本（<c>inode-&gt;eof_tailraw</c>）。</para></summary>
    internal byte[]? EndOfFileRawTail { get; set; }

    /// <summary>Length of <see cref="EndOfFileRawTail"/> (<c>inode-&gt;eof_tailrawsize</c>).
    /// <para><see cref="EndOfFileRawTail"/> 的长度（<c>inode-&gt;eof_tailrawsize</c>）。</para></summary>
    internal int EndOfFileRawTailSize { get; set; }

    /// <summary>Host file the segment loop reads (<c>ictx-&gt;vf</c>), or <see langword="null"/> for the packed inode,
    /// whose payload is the staged packed data. <para>段循环读取的宿主文件（<c>ictx-&gt;vf</c>）；packed inode 为
    /// <see langword="null"/>，其负载是暂存的 packed 数据。</para></summary>
    internal Stream? Source { get; set; }

    /// <summary>Random-access source the fragment matcher and packer read (<c>ictx-&gt;vf</c> plus
    /// <c>ictx-&gt;fpos</c>). <para>fragment 匹配器与打包器读取的随机访问源（<c>ictx-&gt;vf</c> 加
    /// <c>ictx-&gt;fpos</c>）。</para></summary>
    internal IErofsFragmentSource? FragmentSource { get; set; }

    /// <summary>Whether this plan belongs to the synthetic packed inode (<c>erofs_is_packed_inode()</c>), which is
    /// never a fragment source itself and uses the packed pcluster size.
    /// <para>本计划是否属于合成的 packed inode（<c>erofs_is_packed_inode()</c>）；它自身绝不是 fragment 来源，并使用
    /// packed pcluster 尺寸。</para></summary>
    internal bool IsPackedInode { get; init; }

    /// <summary>Whether this plan belongs to the synthetic metabox container (<c>erofs_is_metabox_inode()</c>), which
    /// is never a fragment source and uses its own pcluster size. <para>本计划是否属于合成的 metabox 容器
    /// （<c>erofs_is_metabox_inode()</c>）；它自身绝不是 fragment 来源，并使用自己的 pcluster 尺寸。</para></summary>
    internal bool IsMetaboxInode { get; init; }

    /// <summary>Pcluster size this plan uses in blocks (<c>params-&gt;pclusterblks_metabox</c>), or zero for the
    /// build's default. <para>本计划使用的 pcluster 块数（<c>params-&gt;pclusterblks_metabox</c>）；为零表示取本次构建的
    /// 默认值。</para></summary>
    internal int PclusterBlocksOverride { get; init; }

    /// <summary>Pcluster size in blocks a compress hint selected for this file, or zero when no rule matched and
    /// the build default applies (<c>inode-&gt;z_physical_clusterblks</c>).
    /// <para>压缩提示为本文件选定的 pcluster 块数；没有规则命中而为零时使用本次构建的默认值
    /// （<c>inode-&gt;z_physical_clusterblks</c>）。</para></summary>
    internal int HintPclusterBlocks { get; init; }

    /// <summary>Base file offset the payload starts at (<c>ictx-&gt;fpos</c>).
    /// <para>负载起始的基准文件偏移（<c>ictx-&gt;fpos</c>）。</para></summary>
    internal long FilePosition { get; set; }

    /// <summary>Head reserving the data blocks this file's frames live in (<c>inode-&gt;bh_data</c>).
    /// <para>预留该文件各帧所在数据块的缓冲头（<c>inode-&gt;bh_data</c>）。</para></summary>
    internal ErofsBufferHead? DataHead { get; set; }
}

/// <summary>
/// One compression segment (<c>struct z_erofs_compress_sctx</c>): the sliding queue the file is read into, the
/// destination buffer the encoder writes into, the pcluster window and the extents the segment commits.
/// <para>单个压缩段（<c>struct z_erofs_compress_sctx</c>）：文件读入的滑动队列、编码器写入的目标缓冲、
/// pcluster 窗口以及该段提交的 extent。</para>
/// </summary>
internal sealed class ErofsCompressSegment
{
    /// <summary>File whose payload this segment compresses (<c>sctx-&gt;ictx</c>).
    /// <para>本段压缩其负载的文件（<c>sctx-&gt;ictx</c>）。</para></summary>
    internal ErofsCompressedFilePlan Plan { get; init; } = null!;

    /// <summary>Read queue shared by every segment (<c>sctx-&gt;queue</c>).
    /// <para>所有段共用的读队列（<c>sctx-&gt;queue</c>）。</para></summary>
    internal byte[] Queue { get; init; } = null!;

    /// <summary>Destination buffer holding the zero-padding area and the encoded frame (<c>sctx-&gt;destbuf</c>).
    /// <para>存放零填充区与编码帧的目标缓冲（<c>sctx-&gt;destbuf</c>）。</para></summary>
    internal byte[] DestBuffer { get; init; } = null!;

    /// <summary>Bytes still to read from the file (<c>sctx-&gt;remaining</c>).
    /// <para>仍需从文件读取的字节数（<c>sctx-&gt;remaining</c>）。</para></summary>
    internal ulong Remaining { get; set; }

    /// <summary>First unprocessed byte in the queue (<c>sctx-&gt;head</c>).
    /// <para>队列中首个未处理字节（<c>sctx-&gt;head</c>）。</para></summary>
    internal int Head { get; set; }

    /// <summary>End of the bytes read into the queue (<c>sctx-&gt;tail</c>).
    /// <para>已读入队列字节的末尾（<c>sctx-&gt;tail</c>）。</para></summary>
    internal int Tail { get; set; }

    /// <summary>Current pcluster size in bytes (<c>sctx-&gt;pclustersize</c>).
    /// <para>当前 pcluster 字节数（<c>sctx-&gt;pclustersize</c>）。</para></summary>
    internal int Pclustersize { get; set; }

    /// <summary>Next free physical byte position (<c>sctx-&gt;pstart</c>).
    /// <para>下一个空闲物理字节位置（<c>sctx-&gt;pstart</c>）。</para></summary>
    internal ulong Pstart { get; set; }

    /// <summary>Bytes of this segment already staged (<c>sctx-&gt;poff</c>).
    /// <para>本段已暂存的字节数（<c>sctx-&gt;poff</c>）。</para></summary>
    internal ulong Poff { get; set; }

    /// <summary>Logical offset where the pending head lcluster starts (<c>sctx-&gt;clusterofs</c>).
    /// <para>待定头逻辑簇起点的逻辑偏移（<c>sctx-&gt;clusterofs</c>）。</para></summary>
    internal int ClusterOfs { get; set; }

    /// <summary>Index of this segment (<c>sctx-&gt;seg_idx</c>).
    /// <para>本段的序号（<c>sctx-&gt;seg_idx</c>）。</para></summary>
    internal int SegmentIndex { get; set; }

    /// <summary>Extents committed by this segment (<c>sctx-&gt;extents</c>).
    /// <para>本段提交的 extent（<c>sctx-&gt;extents</c>）。</para></summary>
    internal List<ErofsInMemExtent> Extents { get; } = [];

    /// <summary>The extent whose trailing non-head rows are still open (<c>sctx-&gt;pivot</c>).
    /// <para>尾部 non-head 行仍未闭合的 extent（<c>sctx-&gt;pivot</c>）。</para></summary>
    internal ErofsInMemExtent? Pivot { get; set; }

    /// <summary>Buffer the frames are staged in before they reach the image (<c>sctx-&gt;membuf</c>), or
    /// <see langword="null"/> when every frame is written straight to its final position.
    /// <para>各帧在写入镜像之前暂存的缓冲区（<c>sctx-&gt;membuf</c>）；为 <see langword="null"/> 时每个帧都直接写到
    /// 最终位置。</para></summary>
    internal byte[]? MemBuffer { get; set; }
}

/// <summary>
/// Seam through which the inode module obtains the compression metadata bytes it reserved behind a record
/// (<c>inode-&gt;compressmeta</c> and <c>inode-&gt;extent_isize</c>). <para>inode 模块据此取得它已在记录之后预留的压缩
/// 元数据字节（<c>inode-&gt;compressmeta</c> 与 <c>inode-&gt;extent_isize</c>）。</para>
/// </summary>
internal interface IErofsPlannerCompressMetaSource
{
    /// <summary>Copies the compression metadata of one inode into its reserved slot.
    /// <para>把一个 inode 的压缩元数据复制进其预留位置。</para></summary>
    /// <param name="context">Planning state of the image. <para>镜像的规划状态。</para></param>
    /// <param name="inode">Inode whose metadata is wanted. <para>需要其元数据的 inode。</para></param>
    /// <param name="destination">Buffer of exactly the inode's extent metadata size.
    /// <para>尺寸恰为该 inode extent 元数据尺寸的缓冲区。</para></param>
    /// <returns><see cref="ErofsPlannerStatus.Success"/> or a negative status.
    /// <para><see cref="ErofsPlannerStatus.Success"/> 或负状态。</para></returns>
    int CopyCompressMeta(ErofsPlanContext context, ErofsInode inode, System.Span<byte> destination);
}

/// <summary>
/// The compression planner: it plans and indexes compressed files and writes the compression configuration records.
/// The frames themselves are produced by the configured compressor; every decision that fixes the on-disk structure
/// (pcluster split, accepted lengths, index form, block accounting) is taken here.
/// <para>压缩规划器：规划并索引压缩文件，并写出压缩配置记录。帧本身由已配置的压缩器产生；所有决定盘上结构的判断
/// （pcluster 切分、接受长度、索引形态、块计数）都在这里作出。</para>
/// </summary>
/// <remarks>
/// <para>Fragments are planned through <see cref="ErofsFragmentPlanner"/>, whose staged packed data becomes the
/// synthetic packed inode after the whole tree was walked. Encoded-pcluster reuse (<c>-E dedupe</c>) and the
/// cross-file reuse of encoded extents a fragment build performs are both decided here, and both forbid the compacted
/// index form.</para>
/// <para>fragment 经 <see cref="ErofsFragmentPlanner"/> 规划，其暂存的 packed 数据在整棵树遍历之后成为合成的 packed
/// inode。编码后 pcluster 复用（<c>-E dedupe</c>）与 fragment 构建的跨文件编码 extent 复用都在这里决定，
/// 二者都禁止紧凑索引形态。</para>
/// </remarks>
internal sealed class ErofsCompressPlanner : IErofsPlannerCompressMetaSource
{
    /// <summary>The compressed plan was not profitable, so the caller writes the payload uncompressed instead
    /// (<c>EROFS_RETVAL_FALLBACK</c>).
    /// <para>压缩方案不划算，调用方改为未压缩写出负载（<c>EROFS_RETVAL_FALLBACK</c>）。</para></summary>
    internal const int Fallback = 4095;

    /// <summary>Soft ceiling of the read queue before it is compacted (<c>EROFS_CONFIG_COMPR_MAX_SZ</c>).
    /// <para>压缩前读队列的软上限（<c>EROFS_CONFIG_COMPR_MAX_SZ</c>）。</para></summary>
    private const int ConfigCompressMaxSize = 4000 * 1024;

    /// <summary>Capacity of the read queue (<c>Z_EROFS_COMPR_QUEUE_SZ</c>).
    /// <para>读队列容量（<c>Z_EROFS_COMPR_QUEUE_SZ</c>）。</para></summary>
    private const int QueueSize = ConfigCompressMaxSize * 2;

    /// <summary>Largest encoded pcluster the format names (<c>Z_EROFS_PCLUSTER_MAX_SIZE</c>).
    /// <para>格式能够表明的最大编码 pcluster（<c>Z_EROFS_PCLUSTER_MAX_SIZE</c>）。</para></summary>
    private const int PclusterMaxSize = 1024 * 1024;

    /// <summary>File bytes one compression segment covers (<c>cfg.c_mkfs_segment_size</c>, mkfs/main.c:1622): the
    /// multi-threaded writer slices every compressed file into 16 MiB segments.
    /// <para>单个压缩段覆盖的文件字节数（<c>cfg.c_mkfs_segment_size</c>，mkfs/main.c:1622）：多线程写出方把每个
    /// 压缩文件切成 16 MiB 段。</para></summary>
    private const int SegmentSize = 16 * 1024 * 1024;

    /// <summary>Size of the encoder destination buffer (<c>Z_EROFS_DESTBUF_SZ</c>).
    /// <para>编码器目标缓冲尺寸（<c>Z_EROFS_DESTBUF_SZ</c>）。</para></summary>
    private const int DestBufferSize = PclusterMaxSize + (2 * ErofsLayoutConstants.MaxBlockSize);

    private readonly ErofsPlanContext _context;
    private readonly ErofsCompressOptions _options;
    private readonly ErofsPclusterCompressor _compressor;
    private readonly Dictionary<ErofsInode, byte[]> _compressMeta = new(ReferenceEqualityComparer.Instance);
    private readonly Dictionary<ErofsInode, ErofsCompressIdataType> _idataTypes = new(ReferenceEqualityComparer.Instance);
    private readonly ErofsPackedInode? _packed;
    private readonly ErofsFragmentPlanner? _fragments;
    private readonly ErofsDedupeTable? _dedupe;

    /// <summary>Placeholder pivot the segment starts with (<c>dummy_pivot</c>, compress.c:277): the first encoded
    /// extent of a file still gets its dedupe lookup, but nothing is committed for the placeholder itself.
    /// <para>段起始使用的占位 pivot（<c>dummy_pivot</c>，compress.c:277）：文件的首个编码 extent 仍获得去重查找，
    /// 但占位本身不提交任何内容。</para></summary>
    private static readonly ErofsInMemExtent DummyPivot = new() { Length = 0 };

    private byte[]? _queue;
    private byte[]? _destBuffer;

    /// <summary>Creates the planner for one image.
    /// <para>为单个镜像创建压缩规划器。</para></summary>
    /// <param name="context">Planning state owning the buffer manager. <para>持有缓冲管理器的规划状态。</para></param>
    /// <param name="options">Resolved compression switches. <para>已解析的压缩开关。</para></param>
    /// <param name="compressor">Configured algorithm and encoder. <para>已配置的算法与编码器。</para></param>
    /// <exception cref="ArgumentNullException">Thrown when an argument is <see langword="null"/>.
    /// <para>任一参数为 <see langword="null"/> 时抛出。</para></exception>
    internal ErofsCompressPlanner(ErofsPlanContext context, ErofsCompressOptions options,
        ErofsPclusterCompressor compressor)
    {
        ArgumentNullException.ThrowIfNull(context);
        ArgumentNullException.ThrowIfNull(options);
        ArgumentNullException.ThrowIfNull(compressor);
        _context = context;
        _options = options;
        _compressor = compressor;
        if (_options.Fragments || _options.CompressDirectories)
        {
            // erofs_importer_init() creates the staged packed file for fragment builds and for compressed
            // directories; only the fragment table depends on params->fragments.
            // erofs_importer_init() 为 fragment 构建与压缩目录创建暂存的 packed 文件；只有 fragment 表取决于
            // params->fragments。
            _packed = new ErofsPackedInode(_options.Fragments || _options.CompressDirectories);
            _fragments = new ErofsFragmentPlanner(_packed, _options.Fragments);
        }

        if (_options.DedupePclusters)
        {
            // z_erofs_dedupe_init() runs for -E dedupe regardless of the packed file, with the block size as the
            // window. z_erofs_dedupe_init() 在 -E dedupe 下运行，与 packed 文件无关，窗口为块大小。
            _dedupe = new ErofsDedupeTable();
            _dedupe.Init(context.BlockSize);
        }
    }

    /// <summary>Incompat bits this build raised so far (<c>sbi-&gt;feature_incompat</c>).
    /// <para>本次构建至今置起的 incompat 位（<c>sbi-&gt;feature_incompat</c>）。</para></summary>
    internal uint FeatureIncompat { get; private set; }

    /// <summary>Algorithms the image declares (<c>sbi-&gt;available_compr_algs</c>).
    /// <para>镜像声明的算法（<c>sbi-&gt;available_compr_algs</c>）。</para></summary>
    internal ushort AvailableComprAlgorithms => (ushort)(1 << _compressor.AlgorithmId);

    /// <summary>Match distance LZ4 records (<c>sbi-&gt;lz4.max_distance</c>); only meaningful for an LZ4-only image.
    /// <para>LZ4 记录的匹配距离（<c>sbi-&gt;lz4.max_distance</c>）；仅对只含 LZ4 的镜像有意义。</para></summary>
    internal ushort Lz4MaxDistance => (ushort)ErofsLz4PclusterCompressor.MaximumDistance;

    /// <summary>Bytes of the image that deduplication saved (<c>sbi-&gt;saved_by_deduplication</c>).
    /// <para>去重为镜像节省的字节数（<c>sbi-&gt;saved_by_deduplication</c>）。</para></summary>
    internal ulong SavedByDeduplication { get; private set; }

    /// <summary>Raises the feature bits <c>z_erofs_compress_init()</c> decides before any inode is planned.
    /// <para>置起 <c>z_erofs_compress_init()</c> 在任何 inode 规划之前决定的特性位。</para></summary>
    /// <returns><see cref="ErofsPlannerStatus.Success"/> or a negative status.
    /// <para><see cref="ErofsPlannerStatus.Success"/> 或负状态。</para></returns>
    internal int InitializeFeatures()
    {
        var pclusterSizeMax = (long)_options.PclusterBlocksMax << _context.BlockBits;
        if (_options.PclusterBlocksMax > 1 && pclusterSizeMax > PclusterMaxSize)
        {
            return ErofsPlannerStatus.InvalidArgument;
        }

        if (_options.PclusterBlocksPacked > _options.PclusterBlocksMax)
        {
            // compress.c:2286: the packed inode may not outgrow the declared pcluster maximum.
            // compress.c:2286：packed inode 的 pcluster 不得超过声明的上限。
            return ErofsPlannerStatus.InvalidArgument;
        }

        var available = AvailableComprAlgorithms;
        FeatureIncompat |= ErofsSuperblock.IncompatLz4_0Padding;
        if ((available & ~(1 << 0)) != 0)
        {
            // A codec other than LZ4 needs the configuration records that name it.
            // LZ4 之外的编解码器需要指名它的配置记录。
            FeatureIncompat |= ErofsSuperblock.IncompatCompressCfgs;
        }

        if (_options.PclusterBlocksMax > 1)
        {
            // Z_EROFS_ADVISE_BIG_PCLUSTER_1 shares the COMPR_CFGS bit, which is why an LZ4 build with -C still
            // writes a configuration record.
            // Z_EROFS_ADVISE_BIG_PCLUSTER_1 与 COMPR_CFGS 共用同一位，这正是带 -C 的 LZ4 构建仍会写出配置记录的原因。
            FeatureIncompat |= ErofsSuperblock.IncompatBigPcluster;
        }

        return ErofsPlannerStatus.Success;
    }

    /// <summary>Raises <c>Z_EROFS_FEATURE_INCOMPAT_ZTAILPACKING</c> once an inline compressed tail is used
    /// (<c>erofs_prepare_inode_buffer()</c>). <para>一旦使用内联压缩尾部就置起
    /// <c>Z_EROFS_FEATURE_INCOMPAT_ZTAILPACKING</c>（<c>erofs_prepare_inode_buffer()</c>）。</para></summary>
    internal void MarkZtailpacking() => FeatureIncompat |= ErofsSuperblock.IncompatZtailpacking;

    /// <summary>Raises the fragments feature once a fragment is committed or a directory is packed
    /// (<c>erofs_sb_set_fragments()</c>). <para>一旦提交 fragment 或打包目录就置起 fragments 特性
    /// （<c>erofs_sb_set_fragments()</c>）。</para></summary>
    internal void MarkFragments() => FeatureIncompat |= ErofsSuperblock.IncompatFragments;

    /// <summary>Raises the dedupe feature once an encoded pcluster or extent is reused
    /// (<c>erofs_sb_set_dedupe()</c>, whose bit shares its value with the fragments feature).
    /// <para>一旦复用编码 pcluster 或 extent 就置起 dedupe 特性（<c>erofs_sb_set_dedupe()</c>，其位与 fragments
    /// 特性同值）。</para></summary>
    internal void MarkDedupe() => FeatureIncompat |= ErofsSuperblock.IncompatDedupe;

    /// <summary>Nid of the packed inode (<c>sbi-&gt;packed_nid</c>), zero when no packed inode was written.
    /// <para>packed inode 的 nid（<c>sbi-&gt;packed_nid</c>）；未写出 packed inode 时为零。</para></summary>
    internal ulong PackedNid { get; private set; }

    /// <summary>Staged packed data of this build (<c>sbi-&gt;packedinode</c>), or <see langword="null"/> when the
    /// build has neither fragments nor compressed directories. It is where the long-prefix table enters the packed
    /// inode. <para>本次构建暂存的 packed 数据（<c>sbi-&gt;packedinode</c>）；既无 fragments 也无压缩目录时为
    /// <see langword="null"/>。长前缀表正是由此进入 packed inode。</para></summary>
    internal ErofsPackedInode? PackedInode => _packed;

    /// <summary>Writes the compression configuration records behind the superblock
    /// (<c>z_erofs_build_compr_cfgs()</c>, <c>compress.c:2094</c>). <para>在超级块之后写出压缩配置记录
    /// （<c>z_erofs_build_compr_cfgs()</c>，<c>compress.c:2094</c>）。</para></summary>
    /// <param name="superBlockHead">Head reserving the superblock (<c>sbi-&gt;bh_sb</c>).
    /// <para>预留超级块的缓冲头（<c>sbi-&gt;bh_sb</c>）。</para></param>
    /// <returns><see cref="ErofsPlannerStatus.Success"/> or a negative status.
    /// <para><see cref="ErofsPlannerStatus.Success"/> 或负状态。</para></returns>
    internal int BuildCompressionConfigs(ErofsBufferHead superBlockHead)
    {
        ArgumentNullException.ThrowIfNull(superBlockHead);
        if ((FeatureIncompat & ErofsSuperblock.IncompatCompressCfgs) == 0)
        {
            return ErofsPlannerStatus.Success;
        }

        var manager = _context.Manager
            ?? throw new InvalidOperationException("Compression records need the buffer manager.");
        var head = superBlockHead;
        var available = AvailableComprAlgorithms;
        if ((available & 1) != 0)
        {
            var record = new byte[16];
            BinaryPrimitives.WriteUInt16LittleEndian(record, 14);
            BinaryPrimitives.WriteUInt16LittleEndian(record.AsSpan(2), Lz4MaxDistance);
            BinaryPrimitives.WriteUInt16LittleEndian(record.AsSpan(4), (ushort)_options.PclusterBlocksMax);
            var attached = AttachConfigurationRecord(manager, head, record, out var status);
            if (attached is null)
            {
                return status;
            }

            head = attached;
        }

        if ((available & (1 << 2)) != 0)
        {
            var record = new byte[8];
            BinaryPrimitives.WriteUInt16LittleEndian(record, 6);
            record[2] = (byte)BitOperations.Log2((uint)_compressor.DictionarySize);
            var attached = AttachConfigurationRecord(manager, head, record, out var status);
            if (attached is null)
            {
                return status;
            }
        }

        if ((available & (1 << 1)) != 0)
        {
            var attached = AppendMicroLzmaRecord(manager, head, out var status);
            if (attached is null)
            {
                return status;
            }

            head = attached;
        }

        if ((available & (1 << 3)) != 0)
        {
            var attached = AppendZstdRecord(manager, head, out var status);
            if (attached is null)
            {
                return status;
            }
        }

        return ErofsPlannerStatus.Success;
    }

    /// <summary>Appends the MicroLZMA configuration record (<c>struct z_erofs_lzma_cfgs</c>): the resolved
    /// dictionary size followed by the format field, which is recorded as zero.
    /// <para>追加 MicroLZMA 配置记录（<c>struct z_erofs_lzma_cfgs</c>）：已解析的字典大小，随后是记为零的 format
    /// 字段。</para></summary>
    /// <returns>The buffer head after the record, or <see langword="null"/> on failure.
    /// <para>追加记录之后的缓冲头；失败时为 <see langword="null"/>。</para></returns>
    private ErofsBufferHead? AppendMicroLzmaRecord(ErofsBufferManager manager, ErofsBufferHead head, out int status)
    {
        // 14 bytes of record plus the 2-byte length field, which z_erofs_build_compr_cfgs() writes as the size of
        // the payload struct; the format field and the reserved tail stay zero.
        // 记录本体 14 字节加 2 字节长度字段，z_erofs_build_compr_cfgs() 写入的正是负载结构体大小；format 字段与保留
        // 尾部保持为零。
        var record = new byte[16];
        BinaryPrimitives.WriteUInt16LittleEndian(record, 14);
        BinaryPrimitives.WriteUInt32LittleEndian(record.AsSpan(2), (uint)_compressor.DictionarySize);
        return AttachConfigurationRecord(manager, head, record, out status);
    }

    /// <summary>Appends the Zstandard configuration record (<c>struct z_erofs_zstd_cfgs</c>): the format field,
    /// recorded as zero, and the window log relative to <c>ZSTD_WINDOWLOG_ABSOLUTEMIN</c>.
    /// <para>追加 Zstandard 配置记录（<c>struct z_erofs_zstd_cfgs</c>）：记为零的 format 字段，以及相对于
    /// <c>ZSTD_WINDOWLOG_ABSOLUTEMIN</c> 的窗口对数。</para></summary>
    /// <returns>The buffer head after the record, or <see langword="null"/> on failure.
    /// <para>追加记录之后的缓冲头；失败时为 <see langword="null"/>。</para></returns>
    private ErofsBufferHead? AppendZstdRecord(ErofsBufferManager manager, ErofsBufferHead head, out int status)
    {
        // 6 bytes of record plus the 2-byte length field; windowlog is ilog2(dict_size) - 10.
        // 记录本体 6 字节加 2 字节长度字段；windowlog 为 ilog2(dict_size) - 10。
        var record = new byte[8];
        BinaryPrimitives.WriteUInt16LittleEndian(record, 6);
        record[3] = (byte)Math.Max(0,
            BitOperations.Log2((uint)_compressor.DictionarySize) - ErofsZstdPclusterCompressor.WindowLogMinimum);
        return AttachConfigurationRecord(manager, head, record, out status);
    }

    /// <summary>Appends one configuration record to the superblock buffer and writes it
    /// (<c>compress.c:2114-2122</c>). <para>把一条配置记录追加到超级块缓冲并写出（<c>compress.c:2114-2122</c>）。</para></summary>
    private ErofsBufferHead? AttachConfigurationRecord(ErofsBufferManager manager, ErofsBufferHead head,
        ReadOnlySpan<byte> record, out int status)
    {
        var attached = manager.Attach(head, ErofsBufferType.Meta, (uint)record.Length, out status);
        if (attached is null)
        {
            return null;
        }

        manager.MapBlock(attached.Block);
        status = WriteImage(manager.Tell(attached, false), record);
        attached.Operations = ErofsBufferOps.DropDirectly;
        return status < 0 ? null : attached;
    }

    /// <inheritdoc/>
    public int CopyCompressMeta(ErofsPlanContext context, ErofsInode inode, System.Span<byte> destination)
    {
        ArgumentNullException.ThrowIfNull(context);
        ArgumentNullException.ThrowIfNull(inode);
        if (!_compressMeta.TryGetValue(inode, out var metadata))
        {
            throw new InvalidOperationException("A compressed inode must have its metadata before it is written.");
        }

        if (metadata.Length != destination.Length)
        {
            throw new InvalidOperationException("The reserved compression metadata size differs from the planned one.");
        }

        metadata.CopyTo(destination);
        return ErofsPlannerStatus.Success;
    }

    /// <summary>Compresses one regular file and applies the resulting layout to its record state, falling back to
    /// the plain writer when the plan does not save space (<c>erofs_mkfs_job_write_file()</c>, inode.c:1501).
    /// <para>压缩一个常规文件并把结果布局写入其记录状态；方案不能节省空间时回退到平坦写出
    /// （<c>erofs_mkfs_job_write_file()</c>，inode.c:1501）。</para></summary>
    /// <param name="context">Planning state of the image. <para>镜像的规划状态。</para></param>
    /// <param name="inode">Regular file handed to the compression module. <para>交给压缩模块的常规文件。</para></param>
    /// <param name="state">Record state updated on success. <para>成功时更新的记录状态。</para></param>
    /// <returns><see cref="ErofsPlannerStatus.Success"/>, <see cref="Fallback"/> or a negative status.
    /// <para><see cref="ErofsPlannerStatus.Success"/>、<see cref="Fallback"/> 或负状态。</para></returns>
    internal int WriteCompressedFile(ErofsPlanContext context, ErofsInode inode, ErofsInodeRecordState state)
    {
        ArgumentNullException.ThrowIfNull(context);
        ArgumentNullException.ThrowIfNull(inode);
        ArgumentNullException.ThrowIfNull(state);
        // erofs_file_is_compressible() runs before the compression context exists (inode.c:625, 2058): a rule
        // whose pcluster size is zero keeps this file out of the module altogether, so the caller writes it
        // plainly instead, and a rule that names a size replaces the build default for this one file.
        // erofs_file_is_compressible() 在压缩上下文存在之前运行（inode.c:625、2058）：pcluster 为零的规则让该文件
        // 完全不进入本模块，由调用方按平坦写出；指名大小的规则只为这一个文件替换构建默认值。
        // The synthetic packed inode and the metabox container are built by
        // erofs_mkfs_build_special_from_fd(), which never asks the rule table, so they keep their own geometry.
        // 合成的 packed inode 与元数据盒容器由 erofs_mkfs_build_special_from_fd() 构建，它从不查规则表，因此二者
        // 保持各自的几何。
        var hintBlocks = 0;
        if (!_options.Hints.IsEmpty && !inode.IsPacked && !inode.IsMetaboxContainer
            && _options.Hints.TryMatch(ImagePathOf(inode), out var hint))
        {
            if (hint.Disabled)
            {
                return Fallback;
            }

            hintBlocks = hint.PclusterBlocks;
        }

        var status = PrepareCompressedFile(inode, 0, hintBlocks, out var plan);
        if (ErofsPlannerStatus.Failed(status) || plan is null)
        {
            return status;
        }

        try
        {
            status = BindCompressedFile(plan);
            if (ErofsPlannerStatus.Failed(status))
            {
                return status;
            }

            status = BeginCompressedFile(plan);
            if (ErofsPlannerStatus.Failed(status))
            {
                return status;
            }

            status = WriteCompressedFileCore(plan);
        }
        finally
        {
            plan.Source?.Dispose();
            plan.Source = null;
        }

        if (status == Fallback)
        {
            return Fallback;
        }

        if (ErofsPlannerStatus.Failed(status))
        {
            return status;
        }

        state.Layout = plan.State.DataLayout;
        state.IsCompressed = true;
        state.ExtentIsize = plan.State.ExtentIsize;
        state.Blocks = plan.State.CompressedBlocks;
        state.InlineSize = plan.State.IdataSize;
        state.DataHead = plan.DataHead;
        inode.DataLayout = plan.State.DataLayout;
        inode.ExtentISize = plan.State.ExtentIsize;
        inode.ZAdvise = plan.State.Advise;
        inode.ZLclusterBits = plan.State.LclusterBits;
        inode.ZAlgorithmTypeHead1 = plan.State.AlgorithmHead1;
        inode.ZAlgorithmTypeHead2 = plan.State.AlgorithmHead2;
        inode.ZExtents = plan.State.ZExtents;
        inode.InlineData = plan.State.Idata ?? [];
        if (plan.State.IdataSize != 0)
        {
            _idataTypes[inode] = plan.State.IdataType;
        }

        return ErofsPlannerStatus.Success;
    }

    /// <summary>Compresses the metadata box container from a backing stream. The container is a regular compressed
    /// file whose source is the flushed box, encoded with the metadata-box algorithm and pcluster size, and it never
    /// takes part in fragments.
    /// <para>从后备流压缩元数据盒容器。容器就是普通压缩文件，源为已刷出的盒，以元数据盒算法与 pcluster 大小编码，
    /// 且从不参与 fragment。</para>
    /// </summary>
    /// <param name="context">Planning state of the image. <para>镜像的规划状态。</para></param>
    /// <param name="inode">Container inode being planned. <para>正在规划的容器 inode。</para></param>
    /// <param name="state">Record state updated on success. <para>成功时更新的记录状态。</para></param>
    /// <param name="body">Seekable stream holding the flushed container body.
    /// <para>持有已刷出容器本体的可定位流。</para></param>
    /// <param name="pclusterBlocks">Container pcluster size in blocks (<c>pclusterblks_metabox</c>).
    /// <para>容器的 pcluster 块数（<c>pclusterblks_metabox</c>）。</para></param>
    /// <returns><see cref="ErofsPlannerStatus.Success"/>, <see cref="Fallback"/> when the encoding does not save
    /// space, or a negative status. <para><see cref="ErofsPlannerStatus.Success"/>、编码不节省空间时的
    /// <see cref="Fallback"/>，或负状态。</para></returns>
    internal int WriteMetaboxContainer(ErofsPlanContext context, ErofsInode inode, ErofsInodeRecordState state,
        Stream body, int pclusterBlocks)
    {
        ArgumentNullException.ThrowIfNull(context);
        ArgumentNullException.ThrowIfNull(inode);
        ArgumentNullException.ThrowIfNull(state);
        ArgumentNullException.ThrowIfNull(body);
        if (pclusterBlocks <= 0)
        {
            return ErofsPlannerStatus.InvalidArgument;
        }

        var status = PrepareCompressedFile(inode, pclusterBlocks, 0, out var plan);
        if (ErofsPlannerStatus.Failed(status) || plan is null)
        {
            return status;
        }

        plan.FragmentSource = new ErofsStreamFragmentSource(body, 0, (long)inode.Size);
        try
        {
            status = BeginCompressedFile(plan);
            if (ErofsPlannerStatus.Failed(status))
            {
                return status;
            }

            status = WriteCompressedFileCore(plan);
        }
        finally
        {
            plan.Source?.Dispose();
            plan.Source = null;
        }

        if (status == Fallback)
        {
            return Fallback;
        }

        if (ErofsPlannerStatus.Failed(status))
        {
            return status;
        }

        state.Layout = plan.State.DataLayout;
        state.IsCompressed = true;
        state.ExtentIsize = plan.State.ExtentIsize;
        state.Blocks = plan.State.CompressedBlocks;
        state.InlineSize = plan.State.IdataSize;
        state.DataHead = plan.DataHead;
        inode.DataLayout = plan.State.DataLayout;
        inode.ExtentISize = plan.State.ExtentIsize;
        inode.ZAdvise = plan.State.Advise;
        inode.ZLclusterBits = plan.State.LclusterBits;
        inode.ZAlgorithmTypeHead1 = plan.State.AlgorithmHead1;
        inode.ZAlgorithmTypeHead2 = plan.State.AlgorithmHead2;
        inode.ZExtents = plan.State.ZExtents;
        inode.InlineData = plan.State.Idata ?? [];
        if (plan.State.IdataSize != 0)
        {
            _idataTypes[inode] = plan.State.IdataType;
        }

        return ErofsPlannerStatus.Success;
    }

    /// <summary>Resolves the per-file switches (<c>erofs_prepare_compressed_file()</c>, compress.c:1816).
    /// <para>解析逐文件开关（<c>erofs_prepare_compressed_file()</c>，compress.c:1816）。</para></summary>
    /// <param name="inode">Regular file about to be compressed. <para>即将压缩的常规文件。</para></param>
    /// <param name="pclusterBlocks">Pcluster size in blocks for a metadata-box container, or zero to use the
    /// build's default (<c>params-&gt;pclusterblks_metabox</c>). <para>元数据盒容器的 pcluster 块数；为零表示取本次
    /// 构建的默认值（<c>params-&gt;pclusterblks_metabox</c>）。</para></param>
    /// <param name="hintPclusterBlocks">Pcluster size in blocks a compress hint selected, or zero when no rule
    /// matched (<c>inode-&gt;z_physical_clusterblks</c>). <para>压缩提示选定的 pcluster 块数；没有规则命中时为零
    /// （<c>inode-&gt;z_physical_clusterblks</c>）。</para></param>
    /// <param name="plan">New plan, or <see langword="null"/> on failure. <para>新计划；失败时为 <see langword="null"/>。</para></param>
    /// <returns><see cref="ErofsPlannerStatus.Success"/> or a negative status.
    /// <para><see cref="ErofsPlannerStatus.Success"/> 或负状态。</para></returns>
    private int PrepareCompressedFile(ErofsInode inode, int pclusterBlocks, int hintPclusterBlocks,
        out ErofsCompressedFilePlan? plan)
    {
        plan = null;
        if ((_options.Fragments || _options.AllFragments) && (_fragments is null || _packed is null))
        {
            return ErofsPlannerStatus.NotSupported;
        }

        var resolved = new ErofsCompressedFilePlan
        {
            Inode = inode,
            Options = _options,
            Compressor = _compressor,
            IsPackedInode = inode.IsPacked,
            IsMetaboxInode = inode.IsMetaboxContainer,
            PclusterBlocksOverride = pclusterBlocks,
            HintPclusterBlocks = hintPclusterBlocks,
        };
        resolved.State.Size = inode.Size;
        resolved.State.InodeIsize = inode.InodeISize;
        resolved.State.XattrIsize = inode.XattrISize;
        resolved.State.DataLayout = inode.DataLayout;
        resolved.State.Advise = 0;
        resolved.State.LclusterBits = (byte)_context.BlockBits;
        resolved.State.AlgorithmHead1 = _compressor.AlgorithmId;
        resolved.State.AlgorithmHead2 = 0;

        var blockSize = _context.BlockSize;
        var pclusterSize = GetPclusterSize(resolved);
        var requested = _options.MaxCompressedExtentSize;
        if (requested == 0)
        {
            if (_context.Has48Bit && _compressor.SupportsUnalignedExtents)
            {
                resolved.MaxCompressedExtentSize = pclusterSize;
                resolved.DataUnaligned = true;
            }
            else
            {
                resolved.MaxCompressedExtentSize = int.MaxValue;
                resolved.DataUnaligned = false;
            }
        }
        else if (requested <= pclusterSize)
        {
            if (requested < 0)
            {
                resolved.MaxCompressedExtentSize = -requested;
                if (!_context.Has48Bit)
                {
                    return ErofsPlannerStatus.InvalidArgument;
                }

                resolved.DataUnaligned = true;
            }
            else
            {
                resolved.MaxCompressedExtentSize = requested;
                if (_context.Has48Bit)
                {
                    resolved.DataUnaligned = true;
                }
            }

            if (resolved.MaxCompressedExtentSize < blockSize)
            {
                return ErofsPlannerStatus.InvalidArgument;
            }
        }
        else
        {
            resolved.MaxCompressedExtentSize = requested;
            resolved.DataUnaligned = false;
        }

        if (_options.Fragments && !_options.DedupePclusters && !resolved.DataUnaligned)
        {
            resolved.State.Advise |= ZErofsMapHeader.AdviseInterlacedPcluster;
        }

        resolved.FixDedupedFragment = false;
        resolved.FragmentEmitted = false;
        resolved.Deduplicated = false;
        plan = resolved;
        return ErofsPlannerStatus.Success;
    }

    /// <summary>Opens the host file the segment loop reads (<c>erofs_bind_compressed_file_with_fd()</c>).
    /// <para>打开段循环读取的宿主文件（<c>erofs_bind_compressed_file_with_fd()</c>）。</para></summary>
    /// <param name="plan">Plan to bind. <para>待绑定的计划。</para></param>
    /// <returns><see cref="ErofsPlannerStatus.Success"/> or a negative status.
    /// <para><see cref="ErofsPlannerStatus.Success"/> 或负状态。</para></returns>
    private int BindCompressedFile(ErofsCompressedFilePlan plan)
    {
        plan.FilePosition = 0;
        if (plan.IsPackedInode)
        {
            var packed = _packed
                ?? throw new InvalidOperationException("The packed inode needs the staged packed data.");
            plan.FragmentSource = packed.Staging.OpenSource();
            return ErofsPlannerStatus.Success;
        }

        try
        {
            var stream = new FileStream(plan.Inode.FullPath, FileMode.Open, FileAccess.Read, FileShare.Read,
                1 << 16, FileOptions.SequentialScan);
            plan.Source = stream;
            stream.Seek(plan.FilePosition, SeekOrigin.Begin);
            plan.FragmentSource = new ErofsStreamFragmentSource(stream, plan.FilePosition, (long)plan.State.Size);
        }
        catch (Exception exception) when (exception is IOException or UnauthorizedAccessException)
        {
            plan.Source?.Dispose();
            plan.Source = null;
            return ErofsPlannerStatus.InputOutput;
        }

        return ErofsPlannerStatus.Success;
    }

    /// <summary>Runs the fragment phase of a file (<c>erofs_begin_compressed_file()</c>, compress.c:1929).
    /// <para>执行文件的 fragment 阶段（<c>erofs_begin_compressed_file()</c>，compress.c:1929）。</para></summary>
    /// <param name="plan">Plan to begin. <para>待开始的计划。</para></param>
    /// <returns><see cref="ErofsPlannerStatus.Success"/> or a negative status.
    /// <para><see cref="ErofsPlannerStatus.Success"/> 或负状态。</para></returns>
    private int BeginCompressedFile(ErofsCompressedFilePlan plan)
    {
        if (!_options.Fragments || plan.IsPackedInode || plan.IsMetaboxInode)
        {
            return ErofsPlannerStatus.Success;
        }

        var planner = _fragments
            ?? throw new InvalidOperationException("A fragment build needs the fragment planner.");
        var source = plan.FragmentSource
            ?? throw new InvalidOperationException("A fragment build needs a source to read the file from.");
        plan.FragmentSlot = planner.FragmentsTofh(plan.State.Size, source, plan.FilePosition);
        if (SerializedCompression(plan) && _options.FragmentDedupe)
        {
            // erofs_begin_compressed_file() only looks tails up here when the file is compressed on the calling
            // thread (no multi-threaded build, or all-fragments); the multi-threaded path defers it to the segment.
            // erofs_begin_compressed_file() 只在调用线程压缩文件时在此查找尾部（无多线程构建或 all-fragments）；
            // 多线程路径把它推迟到段。
            var status = planner.FindMatch(plan.State, source, plan.FilePosition, plan.FragmentSlot);
            if (ErofsPlannerStatus.Failed(status))
            {
                return status;
            }

        }

        if (_options.AllFragments && plan.State.FragmentSize == 0)
        {
            var status = planner.PackFileFromFd(plan.State, source, plan.FilePosition, plan.FragmentSlot);
            if (ErofsPlannerStatus.Failed(status))
            {
                return status;
            }
        }

        return ErofsPlannerStatus.Success;
    }

    /// <summary>Compresses the file into a freshly reserved data block
    /// (<c>erofs_write_compressed_file()</c>, compress.c:1986).
    /// <para>把文件压缩进新预留的数据块（<c>erofs_write_compressed_file()</c>，compress.c:1986）。</para></summary>
    /// <param name="plan">Plan whose payload is encoded. <para>待编码其负载的计划。</para></param>
    /// <returns><see cref="ErofsPlannerStatus.Success"/>, <see cref="Fallback"/> or a negative status.
    /// <para><see cref="ErofsPlannerStatus.Success"/>、<see cref="Fallback"/> 或负状态。</para></returns>
    private int WriteCompressedFileCore(ErofsCompressedFilePlan plan)
    {
        var manager = _context.Manager
            ?? throw new InvalidOperationException("Compression needs the buffer manager.");
        var head = manager.Allocate(ErofsBufferType.Data, 0, 0, out var status);
        if (head is null)
        {
            FreeInlineData(plan);
            return status;
        }

        var start = _context.Position(manager.MapBlock(head.Block));
        plan.SegmentCount = CountSegments(plan);
        EnsureBuffers();
        // A fragment build stages the frames of one segment in memory before they are merged, because an encoded
        // extent may only be reused after that segment was compressed.
        // fragment 构建把单个段的帧先暂存在内存中再合并，因为只有该段全部压缩之后才能复用编码 extent。
        var buffered = UsesBufferedDataArea();
        var pstart = start;
        var total = 0UL;
        for (var index = 0; index < plan.SegmentCount; index++)
        {
            // The last segment takes whatever the fragment phase left of the file, exactly like the schedule
            // z_erofs_mt_compress() builds. 最后一段承担 fragment 阶段之后剩余的文件字节，与
            // z_erofs_mt_compress() 排出的分段计划一致。
            var remaining = index + 1 == plan.SegmentCount
                ? plan.State.Size - plan.State.FragmentSize - ((ulong)index * SegmentSize)
                : (ulong)SegmentSize;
            var segment = new ErofsCompressSegment
            {
                Plan = plan,
                Queue = _queue!,
                DestBuffer = _destBuffer!,
                Remaining = remaining,
                SegmentIndex = index,
                Pclustersize = GetPclusterSize(plan),
                Pstart = buffered ? ErofsLayoutConstants.NullAddress : pstart,
                MemBuffer = buffered ? AllocateSegmentBuffer(remaining) : null,
                Pivot = DummyPivot,
            };
            status = CompressSegment(segment, (long)index * SegmentSize, segment.Pstart);
            if (ErofsPlannerStatus.Failed(status))
            {
                manager.Drop(head, true);
                FreeInlineData(plan);
                return status;
            }

            plan.Extents.AddRange(segment.Extents);
            if (buffered)
            {
                // Merge starts where the reserved data area currently ends, exactly like
                // erofs_mt_write_compressed_file() seeds cur->ctx.pstart before z_erofs_merge_segment().
                // 合并从预留数据区当前的末尾开始，与 erofs_mt_write_compressed_file() 在 z_erofs_merge_segment()
                // 之前设置 cur->ctx.pstart 一致。
                segment.Pstart = pstart;
                status = MergeSegment(plan, segment, segment.MemBuffer!);
                segment.MemBuffer = null;
                if (ErofsPlannerStatus.Failed(status))
                {
                    manager.Drop(head, true);
                    FreeInlineData(plan);
                    return status;
                }
            }

            total += segment.Pstart - pstart;
            pstart = segment.Pstart;
        }

        return CommitCompressedFile(plan, head, start, total);
    }

    /// <summary>Number of segments a compressed file is split into (<c>ictx-&gt;seg_num</c>, compress.c:1631).
    /// <para>一个压缩文件被切分的段数（<c>ictx-&gt;seg_num</c>，compress.c:1631）。</para></summary>
    /// <param name="plan">Plan whose payload length decides the count. <para>其负载长度决定段数的计划。</para></param>
    /// <returns>The segment count, at least one. <para>段数，至少为一。</para></returns>
    private int CountSegments(ErofsCompressedFilePlan plan)
    {
        // Only the multi-threaded writer slices a file; the serialized writer always uses one segment. An
        // all-fragments build packs every regular file whole, so only the synthetic packed inode still reaches the
        // multi-threaded writer and keeps its segments.
        // 只有多线程写出方切分文件；串行写出方始终使用一个段。all-fragments 构建把每个常规文件整份打包，因此只有
        // 合成的 packed inode 仍进入多线程写出方并保留分段。
        if (_options.DedupePclusters || (_options.AllFragments && !plan.IsPackedInode && !plan.IsMetaboxInode))
        {
            return 1;
        }

        var payload = plan.State.Size - plan.State.FragmentSize;
        if (payload == 0)
        {
            return 1;
        }

        var count = (payload + (ulong)(SegmentSize - 1)) / (ulong)SegmentSize;
        return count > int.MaxValue ? int.MaxValue : (int)count;
    }

    /// <summary>Allocates the staging buffer of one segment (<c>malloc(round_up(sctx-&gt;remaining, blksz))</c>,
    /// compress.c:1524). <para>为单个段分配暂存缓冲（<c>malloc(round_up(sctx-&gt;remaining, blksz))</c>，
    /// compress.c:1524）。</para></summary>
    /// <param name="remaining">File bytes the segment reads. <para>该段读取的文件字节数。</para></param>
    /// <returns>The staging buffer sized in whole blocks. <para>按整块取整尺寸的暂存缓冲。</para></returns>
    private byte[] AllocateSegmentBuffer(ulong remaining)
        => new byte[(int)(_context.BlockRoundUp(remaining) * (ulong)_context.BlockSize)];

    /// <summary>Writes the indexes, decides the final layout and accounts the blocks
    /// (<c>erofs_commit_compressed_file()</c>, compress.c:1344).
    /// <para>写出索引、决定最终布局并结算块数（<c>erofs_commit_compressed_file()</c>，compress.c:1344）。</para></summary>
    /// <param name="plan">Plan being committed. <para>待提交的计划。</para></param>
    /// <param name="head">Head reserving the frames. <para>预留各帧的缓冲头。</para></param>
    /// <param name="pstart">First physical byte of the frames. <para>各帧的首个物理字节。</para></param>
    /// <param name="ptotal">Bytes the segment produced. <para>该段产生的字节数。</para></param>
    /// <returns><see cref="ErofsPlannerStatus.Success"/>, <see cref="Fallback"/> or a negative status.
    /// <para><see cref="ErofsPlannerStatus.Success"/>、<see cref="Fallback"/> 或负状态。</para></returns>
    private int CommitCompressedFile(ErofsCompressedFilePlan plan, ErofsBufferHead head, ulong pstart, ulong ptotal)
    {
        var manager = _context.Manager
            ?? throw new InvalidOperationException("Compression needs the buffer manager.");
        if (plan.State.FragmentSize != 0)
        {
            var fragmentStatus = _fragments!.Commit(plan.State, plan.FragmentSlot);
            if (ErofsPlannerStatus.Failed(fragmentStatus))
            {
                manager.Drop(head, true);
                FreeInlineData(plan);
                return fragmentStatus;
            }

            plan.State.Advise |= ZErofsMapHeader.AdviseFragmentPcluster;
            MarkFragments();
        }

        if (plan.State.IdataSize != 0)
        {
            // The final pcluster's block is not part of the data area: its bytes were kept inline.
            // 最后一个 pcluster 的块不属于数据区：其字节已内联保存。
            ptotal -= (ulong)_context.BlockSize;
        }

        var indexes = ErofsCompressIndexWriter.WriteIndexes(plan.State, plan.Extents, Geometry,
            _options.NoZCompact, plan.Deduplicated);
        var legacyMetaSize = indexes.LegacySize;

        // The compressed form must save space over the plain one, or the caller writes the payload plainly.
        // 压缩形态必须比平坦形态更省空间，否则调用方按平坦负载写出。
        if (plan.State.FragmentSize == 0
            && ptotal + (ulong)plan.State.IdataSize + (ulong)legacyMetaSize >= plan.State.Size)
        {
            _fragments?.DedupeExt?.Commit(true);
            _dedupe?.Commit(true);
            manager.Drop(head, true);
            FreeInlineData(plan);
            return Fallback;
        }

        _fragments?.DedupeExt?.Commit(false);
        _dedupe?.Commit(false);

        if (!plan.FragmentEmitted)
        {
            SavedByDeduplication += plan.State.FragmentSize;
        }

        if (ptotal != 0)
        {
            var occupied = manager.Balloon(head, ptotal);
            if (occupied < 0)
            {
                return occupied;
            }
        }
        else if (!_options.Fragments && !_options.DedupePclusters && plan.State.IdataSize == 0)
        {
            throw new InvalidOperationException("An empty compressed plan must carry an inline tail.");
        }

        if (plan.State.IdataSize != 0)
        {
            head.Operations = ErofsBufferOps.SkipWrite;
            plan.DataHead = head;
        }
        else
        {
            manager.Drop(head, false);
        }

        plan.State.CompressedBlocks = _context.BlockRoundUp(ptotal);
        if (plan.State.FragmentSize != 0 && plan.State.Size <= plan.State.FragmentSize)
        {
            // The whole file is one fragment: a single 64-bit packed offset with bit 63 raised replaces the map
            // header and its indexes (compress.c:1392-1399). 整个文件就是一段 fragment：一个置起第 63 位的 64 位
            // packed 偏移取代映射头及其索引（compress.c:1392-1399）。
            if (plan.State.Size < plan.State.FragmentSize)
            {
                return ErofsPlannerStatus.Corrupted;
            }

            // Only the first eight bytes of the buffer the index writer just produced are overwritten, so the bytes
            // behind them (the extent prefix a 48-bit build may have written there) stay in the image.
            // 索引写出方刚产出的缓冲只有前八字节被覆写，因此其后的字节（48 位构建可能写在那里的 extent 前缀）
            // 仍会进入镜像。
            var metadata = new byte[ErofsCompressIndexWriter.LegacyMapHeaderSize];
            indexes.Buffer.AsSpan(0, Math.Min(indexes.Buffer.Length, metadata.Length)).CopyTo(metadata);
            BinaryPrimitives.WriteUInt64LittleEndian(metadata, plan.State.FragmentOff | (1UL << 63));
            plan.State.DataLayout = ErofsDataLayout.Compressed;
            plan.State.ExtentIsize = metadata.Length;
            _compressMeta[plan.Inode] = metadata;
            return ErofsPlannerStatus.Success;
        }

        if (plan.State.DataLayout == ErofsDataLayout.Compressed)
        {
            plan.State.ExtentIsize = legacyMetaSize;
            _compressMeta[plan.Inode] = indexes.Buffer[..legacyMetaSize];
        }
        else
        {
            var size = ErofsCompressIndexWriter.ConvertToCompactedFormat(plan.State, Geometry, pstart,
                legacyMetaSize, indexes.Buffer);
            if (ErofsPlannerStatus.Failed(size))
            {
                return size;
            }

            plan.State.ExtentIsize = size;
            _compressMeta[plan.Inode] = indexes.Buffer[..size];
        }

        return ErofsPlannerStatus.Success;
    }

    /// <summary>Reads one segment and commits its extents (<c>z_erofs_compress_segment()</c>, compress.c:1269).
    /// <para>读取一个段并提交其 extent（<c>z_erofs_compress_segment()</c>，compress.c:1269）。</para></summary>
    /// <param name="segment">Segment being compressed. <para>待压缩的段。</para></param>
    /// <param name="offset">First file byte the segment reads, or <c>-1</c> for the serialized writer that reads
    /// sequentially. <para>该段读取的首个文件字节；<c>-1</c> 表示串行写出方顺序读取。</para></param>
    /// <param name="pstart">First physical byte of the segment. <para>该段的首个物理字节。</para></param>
    /// <returns><see cref="ErofsPlannerStatus.Success"/> or a negative status.
    /// <para><see cref="ErofsPlannerStatus.Success"/> 或负状态。</para></returns>
    private int CompressSegment(ErofsCompressSegment segment, long offset, ulong pstart)
    {
        var plan = segment.Plan;
        var fragments = _options.Fragments && !plan.IsPackedInode && !plan.IsMetaboxInode
            && segment.SegmentIndex >= plan.SegmentCount - 1;
        if (fragments && !SerializedCompression(plan) && plan.State.FragmentSize == 0 && _options.FragmentDedupe)
        {
            // The multi-threaded writer looks the tail up while it compresses the last segment
            // (compress.c:1282-1291). 多线程写出方在压缩最后一段时查找尾部（compress.c:1282-1291）。
            var found = _fragments!.FindMatch(plan.State, plan.FragmentSource!, plan.FilePosition, plan.FragmentSlot);
            if (ErofsPlannerStatus.Failed(found))
            {
                return found;
            }

            if (plan.State.FragmentSize > segment.Remaining)
            {
                plan.State.FragmentSize = segment.Remaining;
            }

            segment.Remaining -= plan.State.FragmentSize;
        }

        segment.Pstart = pstart;
        segment.Poff = 0;
        // A segment of a multi-threaded build reads its own window of the file, while the single-threaded writer
        // keeps reading sequentially; both reach the same bytes. 多线程构建的段读取自己的文件窗口，单线程写出方则
        // 顺序读取；两者读到相同字节。
        var readPosition = offset < 0 ? 0L : offset;
        while (segment.Remaining != 0)
        {
            var count = (int)Math.Min((long)segment.Remaining, QueueSize - segment.Tail);
            if (count <= 0)
            {
                return ErofsPlannerStatus.InvalidArgument;
            }

            if (ReadSource(plan, readPosition, segment.Queue, segment.Tail, count) != count)
            {
                return ErofsPlannerStatus.InputOutput;
            }

            readPosition += count;
            segment.Remaining -= (ulong)count;
            segment.Tail += count;

            var status = CompressOne(segment);
            if (status != 0)
            {
                return status;
            }
        }

        if (segment.Head != segment.Tail)
        {
            return ErofsPlannerStatus.Corrupted;
        }

        if (segment.Pivot is { } pivot)
        {
            CommitExtent(segment, pivot);
            segment.Pivot = null;
        }

        if (fragments && plan.State.FragmentSize != 0 && !plan.FragmentEmitted)
        {
            // Generate an extra extent for the tail fragment the lookup matched (compress.c:1323-1340).
            // 为查找命中的尾部 fragment 生成额外 extent（compress.c:1323-1340）。
            CommitExtent(segment, new ErofsInMemExtent
            {
                Length = (int)plan.State.FragmentSize,
                Plen = 0,
                Raw = false,
                Partial = false,
                Pstart = segment.Pstart,
            });
        }

        return ErofsPlannerStatus.Success;
    }

    /// <summary>Consumes the queue until it is empty, the encoder asks for more data or the queue must be
    /// compacted (<c>z_erofs_compress_one()</c>, compress.c:760).
    /// <para>消费队列直到其为空、编码器要求更多数据或需要压缩队列（<c>z_erofs_compress_one()</c>，compress.c:760）。</para></summary>
    private int CompressOne(ErofsCompressSegment segment)
    {
        var plan = segment.Plan;
        var isLastSegment = segment.SegmentIndex + 1 >= plan.SegmentCount;
        while (segment.Tail > segment.Head)
        {
            var ret = CompressDedupe(segment);
            if (ret < 0)
            {
                return ret;
            }

            if (ret > 0)
            {
                break;
            }

            var extent = new ErofsInMemExtent();
            ret = CompressOneExtent(segment, extent);
            if (ret != 0)
            {
                if (ret > 0)
                {
                    break;
                }

                return ret;
            }

            segment.Pivot = extent;
            if (isLastSegment && plan.FixDedupedFragment && !plan.FragmentEmitted
                && FixupDedupedFragment(segment))
            {
                break;
            }

            if (NeedRefill(segment))
            {
                break;
            }
        }

        return ErofsPlannerStatus.Success;
    }

    /// <summary>Commits the pending extent and looks for a deduplicated continuation
    /// (<c>z_erofs_compress_dedupe()</c>, compress.c:292). <para>提交待定 extent 并查找去重后的延续
    /// （<c>z_erofs_compress_dedupe()</c>，compress.c:292）。</para></summary>
    /// <returns>Zero, one when the queue must be refilled, or a negative status.
    /// <para>零、需要重新填充队列时为一，或负状态。</para></returns>
    private int CompressDedupe(ErofsCompressSegment segment)
    {
        var plan = segment.Plan;
        var pivot = segment.Pivot;
        if (pivot is null)
        {
            return 0;
        }

        if (_options.DedupePclusters && !plan.IsPackedInode && _dedupe is { } dedupe)
        {
            var lclusterMask = (1 << plan.State.LclusterBits) - 1;
            var blockSize = _context.BlockSize;
            var extent = pivot;
            var match = new ErofsInMemExtent();
            while (true)
            {
                var rewind = extent.Length <= blockSize
                    ? 0
                    : extent.Length - blockSize >= segment.Head
                        ? segment.Head
                        : extent.Length - blockSize;
                var current = segment.Head;
                if (!dedupe.Match(segment.Queue, segment.Head - rewind, segment.Tail, ref current, match))
                {
                    break;
                }

                var delta = segment.Head - current;
                if (match.Plen > blockSize
                    && ((segment.ClusterOfs + extent.Length - delta) & lclusterMask) + match.Length
                    < 2 * (lclusterMask + 1))
                {
                    break;
                }

                if (delta != 0)
                {
                    // A big pcluster must keep room for the block count of the shortened extent.
                    // 大 pcluster 必须为被缩短 extent 的块计数留出空间。
                    if (extent.Plen > blockSize
                        && (segment.ClusterOfs & lclusterMask) + extent.Length - delta < 2 * (lclusterMask + 1))
                    {
                        break;
                    }

                    extent.Partial = true;
                    extent.Length -= delta;
                }

                plan.Deduplicated = true;
                MarkDedupe();
                SavedByDeduplication += (ulong)match.Plen;
                CommitExtent(segment, extent);
                extent = new ErofsInMemExtent
                {
                    Length = match.Length,
                    Plen = match.Plen,
                    Raw = match.Raw,
                    Partial = match.Partial,
                    Inlined = match.Inlined,
                    Pstart = match.Pstart,
                };
                segment.Pivot = extent;
                segment.Head += match.Length - delta;
                if (segment.Head > segment.Tail)
                {
                    return ErofsPlannerStatus.Corrupted;
                }

                if (NeedRefill(segment))
                {
                    return 1;
                }

                if (segment.Tail <= segment.Head)
                {
                    break;
                }
            }

            CommitExtent(segment, extent);
            segment.Pivot = null;
            return 0;
        }

        // Without encoded-pcluster reuse, or for the packed inode whose fragments are already deduplicated, the
        // pending extent is simply committed. 未启用编码 pcluster 复用，或对 fragment 已去重的 packed inode，
        // 直接提交待定 extent。
        CommitExtent(segment, pivot);
        segment.Pivot = null;
        return 0;
    }

    /// <summary>Commits one extent into the segment list and advances the logical cluster offset
    /// (<c>z_erofs_commit_extent()</c>, compress.c:281). <para>把一个 extent 提交进段链表并推进逻辑簇偏移
    /// （<c>z_erofs_commit_extent()</c>，compress.c:281）。</para></summary>
    private void CommitExtent(ErofsCompressSegment segment, ErofsInMemExtent extent)
    {
        if (ReferenceEquals(extent, DummyPivot))
        {
            return;
        }

        segment.Extents.Add(extent);
        segment.ClusterOfs = (segment.ClusterOfs + extent.Length) & (_context.BlockSize - 1);
    }

    /// <summary>Compacts the queue once its consumed prefix exceeds the soft ceiling
    /// (<c>z_erofs_need_refill()</c>, compress.c:260). <para>队列已消费前缀超过软上限时压缩它
    /// （<c>z_erofs_need_refill()</c>，compress.c:260）。</para></summary>
    private bool NeedRefill(ErofsCompressSegment segment)
    {
        var final = segment.Remaining == 0;
        if (final || segment.Head < ConfigCompressMaxSize)
        {
            return false;
        }

        var aligned = ErofsPlannerMath.RoundDownPowerOfTwo(segment.Head, _context.BlockSize);
        Buffer.BlockCopy(segment.Queue, aligned, segment.Queue, 0, segment.Tail - aligned);
        segment.Tail -= aligned;
        segment.Head -= aligned;
        return true;
    }

    /// <summary>Shrinks the fragment so the file's tail still fits it
    /// (<c>z_erofs_fixup_deduped_fragment()</c>, compress.c:535).
    /// <para>收缩 fragment 以使文件尾部仍能放进去（<c>z_erofs_fixup_deduped_fragment()</c>，compress.c:535）。</para></summary>
    private bool FixupDedupedFragment(ErofsCompressSegment segment)
    {
        var plan = segment.Plan;
        var newsize = segment.Remaining + (ulong)(segment.Tail - segment.Head);
        if (plan.State.FragmentSize < newsize)
        {
            var excess = ErofsPlannerMath.RoundUpMultiple(newsize - plan.State.FragmentSize,
                (ulong)_context.BlockSize);
            segment.Pclustersize = (int)Math.Min((ulong)GetPclusterSize(plan), excess);
            return false;
        }

        plan.State.FragmentSize = newsize;
        segment.Head = segment.Tail;
        segment.Remaining = 0;
        return true;
    }

    /// <summary>Pcluster size one file starts with (<c>z_erofs_get_pclustersize()</c>, compress.c:461).
    /// <para>单个文件起始使用的 pcluster 大小（<c>z_erofs_get_pclustersize()</c>，compress.c:461）。</para></summary>
    /// <param name="plan">Plan whose inode selects the size. <para>其 inode 决定该尺寸的计划。</para></param>
    /// <returns>The pcluster size in bytes. <para>以字节计的 pcluster 大小。</para></returns>
    private int GetPclusterSize(ErofsCompressedFilePlan plan)
    {
        if (plan.IsMetaboxInode)
        {
            // erofs_is_metabox_inode() selects params->pclusterblks_metabox (compress.c:469).
            // erofs_is_metabox_inode() 选择 params->pclusterblks_metabox（compress.c:469）。
            var metaboxBlocks = plan.PclusterBlocksOverride > 0
                ? plan.PclusterBlocksOverride
                : _options.PclusterBlocksDefault;
            return metaboxBlocks << _context.BlockBits;
        }

        // A packed inode compresses with its own pcluster size (params->pclusterblks_packed).
        // packed inode 用它自己的 pcluster 尺寸压缩（params->pclusterblks_packed）。
        if (plan.IsPackedInode && _options.PclusterBlocksPacked > 0)
        {
            return _options.PclusterBlocksPacked << _context.BlockBits;
        }

        // The hint table is consulted only after the packed inode and the metabox container were decided, which
        // is the order z_erofs_get_pclustersize() tests them (compress.c:467-480).
        // 只有在 packed inode 与元数据盒容器都已决定之后才查提示表，这正是 z_erofs_get_pclustersize() 测试它们的
        // 顺序（compress.c:467-480）。
        if (plan.HintPclusterBlocks > 0)
        {
            return plan.HintPclusterBlocks << _context.BlockBits;
        }

        return _options.PclusterBlocksDefault << _context.BlockBits;
    }

    /// <summary>Image-relative path a hint rule is matched against (<c>erofs_fspath(inode-&gt;i_srcpath)</c>,
    /// compress_hints.c:60): the host path with the build's source root stripped and separators normalized.
    /// <para>提示规则所比较的镜像内相对路径（<c>erofs_fspath(inode-&gt;i_srcpath)</c>，compress_hints.c:60）：剥掉
    /// 本次构建源根之后、分隔符已规范化的宿主路径。</para></summary>
    /// <param name="inode">Node whose path is wanted. <para>需要其路径的节点。</para></param>
    /// <returns>The relative path, or an empty string when the node carries no host path.
    /// <para>相对路径；节点没有宿主路径时为空字符串。</para></returns>
    private string ImagePathOf(ErofsInode inode)
    {
        var source = inode.SourcePath;
        if (string.IsNullOrEmpty(source) || _options.SourceRoot.Length == 0)
        {
            return string.Empty;
        }

        return ErofsExclusions.Normalize(Path.GetRelativePath(_options.SourceRoot, source));
    }

    /// <summary>Encodes one pcluster and classifies the result (<c>__z_erofs_compress_one()</c>, compress.c:563).
    /// <para>编码一个 pcluster 并归类结果（<c>__z_erofs_compress_one()</c>，compress.c:563）。</para></summary>
    /// <returns>Zero when an extent was produced, one when more data is needed, or a negative status.
    /// <para>产出 extent 时为零，需要更多数据时为一，否则为负状态。</para></returns>
    private int CompressOneExtent(ErofsCompressSegment segment, ErofsInMemExtent extent)
    {
        var plan = segment.Plan;
        var blockSize = _context.BlockSize;
        var destination = segment.DestBuffer.AsSpan(blockSize);
        var length = segment.Tail - segment.Head;
        var isLastSegment = segment.SegmentIndex + 1 >= plan.SegmentCount;
        var final = segment.Remaining == 0;
        // erofs_prepare_compressed_file() clears the fragment flag for the metabox inode (compress.c:1822), so its
        // tail is never packed into the shared fragment area. erofs_prepare_compressed_file() 对 metabox inode 清除
        // fragment 标志（compress.c:1822），因此它的尾部永不打包进共享 fragment 区。
        var mayPacking = _options.Fragments && isLastSegment && final && !plan.IsPackedInode && !plan.IsMetaboxInode;
        var dataUnaligned = plan.DataUnaligned;
        var mayInline = _options.Ztailpacking && !dataUnaligned && isLastSegment && final && !mayPacking;
        var compressedSize = 0;
        int ret;

        extent.Length = 0;
        if (length <= segment.Pclustersize)
        {
            if (!final || length == 0)
            {
                return 1;
            }

            if (mayPacking && plan.State.FragmentSize != 0 && !plan.FixDedupedFragment)
            {
                // The remaining bytes fit one pcluster, so the matched fragment is read back and recompressed
                // together with them (compress.c:591-594). 剩余字节能装进一个 pcluster，因此把已匹配的 fragment
                // 读回并与它们一起重压（compress.c:591-594）。
                segment.Pclustersize = RoundUpToBlock(length);
                return RefillDedupedFragment(segment);
            }

            extent.Length = length;
            if (mayPacking)
            {
                var packed = PackFragment(segment, extent, length);
                return ErofsPlannerStatus.Failed(packed) ? packed : FinishExtent(segment, extent, false);
            }

            if (!mayInline && length <= blockSize)
            {
                var plain = WriteUncompressedExtent(segment, extent, length, destination);
                return plain < 0 ? plain : FinishExtent(segment, extent, true);
            }
        }

        extent.Length = Math.Min(length, plan.MaxCompressedExtentSize);
        var sourceSize = extent.Length;
        int written;
        if (dataUnaligned && _compressor is IErofsWholeBufferPclusterCompressor wholeBuffer)
        {
            // A codec with a whole-buffer encoder records the exact frame length, so the span is offered whole
            // and a frame that does not fit becomes -ENOSPC, which the no-gain branch below turns into an
            // uncompressed extent (compress.c:603-625). 带整缓冲编码器的编解码器记录精确帧长度，因此整段一次性
            // 提供，放不下的帧成为 -ENOSPC，由下方的无收益分支写成未压缩 extent（compress.c:603-625）。
            written = wholeBuffer.Compress(segment.Queue.AsSpan(segment.Head, sourceSize),
                destination[..segment.Pclustersize]);
        }
        else
        {
            // A codec without a whole-buffer encoder answers with the unsupported status and the loop retries with
            // the aligned path, so the local flag is cleared exactly at that point.
            // 没有整缓冲编码器时返回不支持状态，循环改以对齐路径重试，因此本地标志就在该处清除。
            dataUnaligned = false;
            written = _compressor.CompressDestSize(
                segment.Queue.AsSpan(segment.Head, sourceSize), destination[..segment.Pclustersize],
                ref sourceSize);
            extent.Length = sourceSize;
        }
        if (written > 0)
        {
            compressedSize = written;
            // Even a smaller frame is no real gain unless it stays inside one block for the inline tail.
            // 即使帧更小，除非能留在一个块内供内联尾部使用，也算不上真实收益。
            ret = !dataUnaligned && !(mayInline && extent.Length == length && written < blockSize)
                ? RoundUpToBlock(written)
                : written;
        }
        else if (written == ErofsPlannerStatus.NoSpace)
        {
            ret = written;
        }
        else
        {
            return written;
        }

        if (ret < 0 || ret >= extent.Length)
        {
            if (mayInline && length < blockSize)
            {
                var filled = FillInlineData(plan, segment.Queue.AsSpan(segment.Head, length), raw: true);
                if (filled < 0)
                {
                    return filled;
                }

                extent.Inlined = true;
                extent.Length = filled;
                extent.Plen = blockSize;
                extent.Raw = true;
                return FinishExtent(segment, extent, false);
            }

            mayInline = false;
            mayPacking = false;
            var plain = WriteUncompressedExtent(segment, extent, length, destination);
            return plain < 0 ? plain : FinishExtent(segment, extent, true);
        }

        if (mayPacking && length == extent.Length && compressedSize < segment.Pclustersize
            && (plan.State.FragmentSize == 0 || plan.FixDedupedFragment))
        {
            var packed = PackFragment(segment, extent, length);
            return ErofsPlannerStatus.Failed(packed) ? packed : FinishExtent(segment, extent, false);
        }

        if (mayInline && length == extent.Length && compressedSize < blockSize)
        {
            if (segment.ClusterOfs + length <= blockSize)
            {
                plan.EndOfFileRawTail = segment.Queue.AsSpan(segment.Head, length).ToArray();
                plan.EndOfFileRawTailSize = length;
            }

            var filled = FillInlineData(plan, destination[..compressedSize], raw: false);
            if (filled < 0)
            {
                return filled;
            }

            extent.Inlined = true;
            extent.Plen = blockSize;
            extent.Raw = false;
            return FinishExtent(segment, extent, false);
        }

        if (!dataUnaligned && mayPacking && length == extent.Length && (compressedSize & (blockSize - 1)) != 0
            && segment.Tail < QueueSize)
        {
            // Space is left for the last round: read the fragment back and top the pcluster up.
            // 最后一轮仍有余量：把 fragment 读回并补齐该 pcluster。
            segment.Pclustersize = RoundUpToBlock(compressedSize);
            return RefillDedupedFragment(segment);
        }

        if (mayInline && length == extent.Length)
        {
            var recompressedLength = extent.Length;
            var status = TryRecompressTrailing(segment,
                segment.Queue.AsSpan(segment.Head, recompressedLength), ref recompressedLength,
                destination, ref compressedSize);
            if (status != 0)
            {
                return status;
            }

            extent.Length = recompressedLength;
        }

        extent.Plen = dataUnaligned ? compressedSize : RoundUpToBlock(compressedSize);
        if (extent.Plen >= extent.Length)
        {
            return ErofsPlannerStatus.Corrupted;
        }

        // Zero padding goes in front of the frame when the image declares lz4 0padding, and behind it
        // otherwise; both spellings fill exactly e->plen bytes.
        // 镜像声明 lz4 0padding 时零填充在帧前，否则在帧后；两种写法都正好填满 e->plen 字节。
        var leading = HasLz4ZeroPadding() ? extent.Plen - compressedSize : 0;
        var trailing = extent.Plen - compressedSize - leading;
        var stored = StoreCompressedFrame(segment, destination, compressedSize, leading, trailing, extent.Plen);
        if (ErofsPlannerStatus.Failed(stored))
        {
            return stored;
        }

        extent.Raw = false;
        return FinishExtent(segment, extent, true);
    }

    /// <summary>Places one finished extent and advances the segment cursor
    /// (<c>__z_erofs_compress_one()</c>, compress.c:744-751).
    /// <para>放置一个已完成 extent 并推进段游标（<c>__z_erofs_compress_one()</c>，compress.c:744-751）。</para></summary>
    /// <param name="segment">Segment the extent belongs to. <para>该 extent 所属的段。</para></param>
    /// <param name="extent">Extent that was produced. <para>刚产出的 extent。</para></param>
    /// <param name="insertDedupe">Whether the accepted frame may be offered to the dedupe table.
    /// <para>已接受的帧是否可交给去重表。</para></param>
    /// <returns>Zero, or a negative status. <para>零，或负状态。</para></returns>
    private int FinishExtent(ErofsCompressSegment segment, ErofsInMemExtent extent, bool insertDedupe)
    {
        extent.Partial = false;
        extent.Pstart = segment.Pstart;
        if (segment.Pstart != ErofsLayoutConstants.NullAddress)
        {
            segment.Pstart += (ulong)extent.Plen;
        }

        if (insertDedupe && !segment.Plan.IsPackedInode && _dedupe is { } dedupe)
        {
            var inserted = dedupe.Insert(extent, segment.Queue.AsSpan(segment.Head, extent.Length));
            if (ErofsPlannerStatus.Failed(inserted))
            {
                return inserted;
            }
        }

        segment.Head += extent.Length;
        return 0;
    }

    /// <summary>Stores one span verbatim and records the extent that describes it
    /// (<c>write_uncompressed_extents()</c>, compress.c:423).
    /// <para>原样存放一个跨度并记录描述它的 extent（<c>write_uncompressed_extents()</c>，compress.c:423）。</para></summary>
    private int WriteUncompressedExtent(ErofsCompressSegment segment, ErofsInMemExtent extent, int length,
        Span<byte> destination)
    {
        extent.Length = Math.Min(extent.Length, segment.Pclustersize);
        var written = _options.DedupePclusters
            ? WriteUncompressedBlock(segment, length, destination)
            : WriteUncompressedExtents(segment, length, extent.Length, destination);
        if (written < 0)
        {
            return written;
        }

        extent.Length = written;
        extent.Plen = _context.BlockSize;
        extent.Raw = true;
        return 0;
    }

    /// <summary>Writes one uncompressed block, rotating it when the interlaced layout is declared
    /// (<c>write_uncompressed_block()</c>, compress.c:387). <para>写出一个未压缩块；声明交错布局时按交错旋转
    /// （<c>write_uncompressed_block()</c>，compress.c:387）。</para></summary>
    /// <returns>The number of source bytes written, or a negative status.
    /// <para>写入的源字节数，或负状态。</para></returns>
    private int WriteUncompressedBlock(ErofsCompressSegment segment, int length, Span<byte> destination)
    {
        var blockSize = _context.BlockSize;
        var count = Math.Min(blockSize, length);
        var interlacedOffset = (segment.Plan.State.Advise & ZErofsMapHeader.AdviseInterlacedPcluster) != 0
            ? segment.ClusterOfs
            : 0;
        var rightPart = Math.Min(blockSize - interlacedOffset, count);
        destination[..blockSize].Clear();
        var source = segment.Queue.AsSpan(segment.Head);
        source[..rightPart].CopyTo(destination[interlacedOffset..]);
        source.Slice(rightPart, count - rightPart).CopyTo(destination);
        var status = StoreBlock(segment, destination[..blockSize]);
        if (ErofsPlannerStatus.Failed(status))
        {
            return status;
        }

        segment.Poff += (ulong)blockSize;
        return count;
    }

    /// <summary>Stores an uncompressed span, splitting it at logical cluster boundaries
    /// (<c>write_uncompressed_extents()</c>, compress.c:423).
    /// <para>原样存放一个未压缩跨度，并在逻辑簇边界处切开（<c>write_uncompressed_extents()</c>，compress.c:423）。</para></summary>
    /// <returns>The bytes of the final extent, or a negative status.
    /// <para>最后一个 extent 的字节数，或负状态。</para></returns>
    private int WriteUncompressedExtents(ErofsCompressSegment segment, int size, int processed,
        Span<byte> destination)
    {
        var lclusterSize = 1 << segment.Plan.State.LclusterBits;
        while (true)
        {
            var count = WriteUncompressedBlock(segment, size, destination);
            if (count < 0)
            {
                return count;
            }

            size -= count;
            if (processed < lclusterSize + count)
            {
                return count;
            }

            processed -= count;
            var extent = new ErofsInMemExtent
            {
                Length = count,
                Plen = RoundUpToBlock(count),
                Raw = true,
                Pstart = segment.Pstart,
            };
            if (segment.Pstart != ErofsLayoutConstants.NullAddress)
            {
                segment.Pstart += (ulong)extent.Plen;
            }

            CommitExtent(segment, extent);
            segment.Head += count;
        }
    }

    /// <summary>Records the compressed tail beside the inode and raises the inline-pcluster advise
    /// (<c>z_erofs_fill_inline_data()</c>, compress.c:483).
    /// <para>把压缩尾部记录在 inode 旁并置起内联 pcluster 的 advise（<c>z_erofs_fill_inline_data()</c>，compress.c:483）。</para></summary>
    /// <returns>The recorded length, or a negative status. <para>记录的长度，或负状态。</para></returns>
    private static int FillInlineData(ErofsCompressedFilePlan plan, ReadOnlySpan<byte> data, bool raw)
    {
        plan.State.Advise |= ZErofsMapHeader.AdviseInlinePcluster;
        plan.State.IdataSize = data.Length;
        plan.State.IdataType = raw ? ErofsCompressIdataType.Raw : ErofsCompressIdataType.CompressedDefault;
        plan.State.Idata = data.ToArray();
        return data.Length;
    }

    /// <summary>Re-encodes a trailing pcluster with a smaller destination so a partially filled block can be
    /// topped up (<c>tryrecompress_trailing()</c>, compress.c:500).
    /// <para>用更小的目标重编码尾部 pcluster，使未填满的块能被补齐（<c>tryrecompress_trailing()</c>，compress.c:500）。</para></summary>
    /// <returns>Zero in every non-fatal case, or a negative status. <para>非致命情形恒为零，否则为负状态。</para></returns>
    private int TryRecompressTrailing(ErofsCompressSegment segment, ReadOnlySpan<byte> input,
        ref int inputSize, Span<byte> output, ref int compressedSize)
    {
        var blockSize = _context.BlockSize;
        if ((compressedSize & (blockSize - 1)) == 0)
        {
            return 0;
        }

        var scratch = new byte[PclusterMaxSize];
        var count = inputSize;
        var limit = ErofsPlannerMath.RoundDownMultiple(compressedSize, blockSize);
        var ret = _compressor.CompressDestSize(input[..count], scratch.AsSpan(0, Math.Max(limit, 1)), ref count);
        if (ret <= 0 || ret + (inputSize - count) >= RoundUpToBlock(compressedSize))
        {
            return 0;
        }

        scratch.AsSpan(0, ret).CopyTo(output);
        inputSize = count;
        compressedSize = ret;
        return 0;
    }

    /// <summary>Writes a compressed tail into its dedicated block when it did not fit beside the record
    /// (<c>erofs_write_tail_end()</c>, inode.c:1103). <para>压缩尾部没能放在记录旁时，把它写进专用块
    /// （<c>erofs_write_tail_end()</c>，inode.c:1103）。</para></summary>
    /// <param name="context">Planning state of the image. <para>镜像的规划状态。</para></param>
    /// <param name="inode">Inode whose tail is written. <para>待写尾部的 inode。</para></param>
    /// <param name="state">Record state whose inline size is cleared. <para>其内联尺寸被清除的记录状态。</para></param>
    /// <returns><see cref="ErofsPlannerStatus.Success"/> or a negative status.
    /// <para><see cref="ErofsPlannerStatus.Success"/> 或负状态。</para></returns>
    internal int WriteCompressedTailEnd(ErofsPlanContext context, ErofsInode inode, ErofsInodeRecordState state)
    {
        ArgumentNullException.ThrowIfNull(context);
        ArgumentNullException.ThrowIfNull(inode);
        ArgumentNullException.ThrowIfNull(state);
        if (state.InlineSize == 0 || state.InlineHead is not null)
        {
            return ErofsPlannerStatus.Success;
        }

        var manager = context.Manager
            ?? throw new InvalidOperationException("A compressed tail can only be written while a buffer manager owns the image.");
        var head = state.DataHead
            ?? throw new InvalidOperationException("A compressed tail needs the data block it was reserved with.");
        var blockSize = context.BlockSize;
        if (state.LazyTailBlock)
        {
            var ballooned = manager.Balloon(head, (ulong)blockSize);
            if (ballooned != blockSize)
            {
                return ErofsPlannerStatus.InputOutput;
            }

            state.LazyTailBlock = false;
        }

        manager.MapBlock(head.Block);
        var position = manager.Tell(head, true) - (ulong)blockSize;
        var payload = inode.InlineData;
        if (payload.Length > blockSize)
        {
            return ErofsPlannerStatus.Corrupted;
        }

        var padding = blockSize - payload.Length;
        var zeroPadding = HasLz4ZeroPadding()
            && (!_idataTypes.TryGetValue(inode, out var idataType) || idataType != ErofsCompressIdataType.Raw);
        var status = zeroPadding
            ? WriteZeros(position, padding)
            : WriteImage(position, payload);
        if (status < 0)
        {
            return status;
        }

        status = zeroPadding
            ? WriteImage(position + (ulong)padding, payload)
            : WriteZeros(position + (ulong)payload.Length, padding);
        if (status < 0)
        {
            return status;
        }

        inode.InlineData = [];
        state.InlineSize = 0;
        return ErofsPlannerStatus.Success;
    }

    /// <summary>Switches a prepared directory to the compressed layout (<c>erofs_begin_compress_dir()</c>,
    /// compress.c:2051). <para>把已准备的目录切换到压缩布局（<c>erofs_begin_compress_dir()</c>，compress.c:2051）。</para></summary>
    /// <param name="context">Planning state of the image. <para>镜像的规划状态。</para></param>
    /// <param name="inode">Directory being prepared. <para>正在准备的目录。</para></param>
    /// <returns><see cref="Fallback"/> to keep the directory plain, or a negative status.
    /// <para>保持目录平坦时为 <see cref="Fallback"/>，否则为负状态。</para></returns>
    internal int BeginCompressDirectory(ErofsPlanContext context, ErofsInode inode)
    {
        ArgumentNullException.ThrowIfNull(context);
        ArgumentNullException.ThrowIfNull(inode);
        if (!_options.CompressDirectories || inode.Size < ErofsCompressIndexWriter.LegacyMapHeaderSize)
        {
            return Fallback;
        }

        if (_fragments is null || _packed is null)
        {
            return ErofsPlannerStatus.NotSupported;
        }

        // The whole directory payload becomes one fragment, so the inode claims the fragment advise and the
        // image declares fragments before any byte of the payload is written.
        // 整个目录负载成为一段 fragment，因此 inode 先声明 fragment advise，镜像在写出任何负载字节之前就声明
        // fragments。
        inode.ZAdvise |= ZErofsMapHeader.AdviseFragmentPcluster;
        MarkFragments();
        inode.DataLayout = ErofsDataLayout.Compressed;
        inode.ExtentISize = ErofsCompressIndexWriter.LegacyMapHeaderSize;
        return ErofsPlannerStatus.Success;
    }

    /// <summary>Packs a directory into the shared compressed directory fragment
    /// (<c>erofs_write_compress_dir()</c>, compress.c:2067). <para>把目录打包进共享的压缩目录 fragment
    /// （<c>erofs_write_compress_dir()</c>，compress.c:2067）。</para></summary>
    /// <param name="context">Planning state of the image. <para>镜像的规划状态。</para></param>
    /// <param name="inode">Directory being written. <para>待写出的目录。</para></param>
    /// <param name="state">Record state of the directory. <para>该目录的记录状态。</para></param>
    /// <param name="payload">Seam that serialises the directory payload, or <see langword="null"/> when the
    /// directory module cannot hand the bytes over. <para>序列化目录负载的接缝；目录模块无法交出字节时为
    /// <see langword="null"/>。</para></param>
    /// <returns><see cref="ErofsPlannerStatus.Success"/> or a negative status.
    /// <para><see cref="ErofsPlannerStatus.Success"/> 或负状态。</para></returns>
    internal int WriteCompressDirectory(ErofsPlanContext context, ErofsInode inode, ErofsInodeRecordState state,
        IErofsDirectoryPayloadSource? payload)
    {
        ArgumentNullException.ThrowIfNull(context);
        ArgumentNullException.ThrowIfNull(inode);
        ArgumentNullException.ThrowIfNull(state);
        if (inode.DataLayout != ErofsDataLayout.Compressed
            || state.ExtentIsize < ErofsCompressIndexWriter.LegacyMapHeaderSize)
        {
            return ErofsPlannerStatus.InvalidArgument;
        }

        if (payload is null || _fragments is null)
        {
            // erofs_write_compress_dir() starts from the dirwriter stream, which the directory module has to hand
            // over as bytes; without that seam the payload cannot be packed faithfully.
            // erofs_write_compress_dir() 从 dirwriter 流开始，目录模块必须以字节交出；没有该接缝就无法忠实打包负载。
            return ErofsPlannerStatus.NotSupported;
        }

        var read = payload.GetDirectoryPayload(context, inode, out var bytes);
        if (ErofsPlannerStatus.Failed(read))
        {
            return read;
        }

        var fragmentState = new ErofsCompressInodeState { Size = inode.Size };
        var source = new ErofsMemoryFragmentSource(bytes, 0, bytes.Length);
        var status = _fragments.PackFileFromFd(fragmentState, source, 0, uint.MaxValue);
        if (ErofsPlannerStatus.Failed(status))
        {
            return status;
        }

        if (fragmentState.FragmentSize == 0)
        {
            return ErofsPlannerStatus.Success;
        }

        status = _fragments.Commit(fragmentState, uint.MaxValue);
        if (ErofsPlannerStatus.Failed(status))
        {
            return status;
        }

        // A whole-file fragment writes the packed offset with bit 63 raised (compress.c:2088-2089).
        // 整文件 fragment 把 packed 偏移连同第 63 位一起写出（compress.c:2088-2089）。
        var metadata = new byte[ErofsCompressIndexWriter.LegacyMapHeaderSize];
        BinaryPrimitives.WriteUInt64LittleEndian(metadata, fragmentState.FragmentOff | (1UL << 63));
        _compressMeta[inode] = metadata;
        state.ExtentIsize = metadata.Length;
        inode.FragmentOff = (long)fragmentState.FragmentOff;
        MarkFragments();
        return ErofsPlannerStatus.Success;
    }

    /// <summary>Whether the image declares lz4 0padding (<c>erofs_sb_has_lz4_0padding(sbi)</c>).
    /// <para>镜像是否声明 lz4 0padding（<c>erofs_sb_has_lz4_0padding(sbi)</c>）。</para></summary>
    private bool HasLz4ZeroPadding() => (FeatureIncompat & ErofsSuperblock.IncompatLz4_0Padding) != 0;

    /// <summary>Byte geometry the index writer needs. <para>索引写出方所需的字节几何。</para></summary>
    /// <remarks>
    /// <para><c>erofs_sb_has_big_pcluster()</c> tests the incompat bit itself, and
    /// <c>Z_EROFS_FEATURE_INCOMPAT_BIG_PCLUSTER</c> shares its value with <c>COMPR_CFGS</c>: any non-LZ4
    /// algorithm therefore reports the big-pcluster advise bits on every compressed inode even when the pcluster
    /// is one block wide.</para>
    /// <para><c>erofs_sb_has_big_pcluster()</c> 直接测试该 incompat 位，而 <c>Z_EROFS_FEATURE_INCOMPAT_BIG_PCLUSTER</c>
    /// 与 <c>COMPR_CFGS</c> 同值：因此任何非 LZ4 算法都会在每个压缩 inode 上报告 big-pcluster advise 位，即使
    /// pcluster 只有一块宽。</para>
    /// </remarks>
    private ErofsCompressGeometry Geometry
        => new(_context.BlockBits, _context.BlockSize, _context.Has48Bit,
            (FeatureIncompat & ErofsSuperblock.IncompatBigPcluster) != 0);

    /// <summary>Allocates the reusable queue and destination buffer once per build.
    /// <para>每次构建分配一次可复用的队列与目标缓冲。</para></summary>
    private void EnsureBuffers()
    {
        _queue ??= new byte[QueueSize];
        _destBuffer ??= new byte[DestBufferSize];
    }

    /// <summary>Drops the inline tail after a failed commit (<c>free(inode-&gt;idata)</c>).
    /// <para>提交失败后丢弃内联尾部（<c>free(inode-&gt;idata)</c>）。</para></summary>
    private static void FreeInlineData(ErofsCompressedFilePlan plan)
    {
        plan.State.Idata = null;
        plan.State.IdataSize = 0;
    }

    /// <summary>Rounds a length up to a whole block (<c>round_up(len, erofs_blksiz)</c>).
    /// <para>把长度向上取整到整块（<c>round_up(len, erofs_blksiz)</c>）。</para></summary>
    private int RoundUpToBlock(int value) => ((value + _context.BlockSize - 1) / _context.BlockSize) * _context.BlockSize;

    /// <summary>Reads exactly a number of bytes of the source at a relative position (<c>erofs_io_read()</c> for a
    /// sequential segment and <c>erofs_io_pread()</c> for an additive one).
    /// <para>在相对位置从源读满指定字节数（顺序段用 <c>erofs_io_read()</c>，增量段用 <c>erofs_io_pread()</c>）。</para></summary>
    private static int ReadSource(ErofsCompressedFilePlan plan, long position, byte[] buffer, int offset, int count)
        => plan.FragmentSource is null
            ? -1
            : plan.FragmentSource.ReadAt(plan.FilePosition + position, buffer.AsSpan(offset, count));

    /// <summary>Writes bytes at an absolute image position (<c>erofs_dev_write()</c>).
    /// <para>在绝对镜像位置写出字节（<c>erofs_dev_write()</c>）。</para></summary>
    private int WriteImage(ulong position, ReadOnlySpan<byte> data)
    {
        if (data.IsEmpty || _context.Device is not IErofsPlannerByteSink sink)
        {
            return ErofsPlannerStatus.Success;
        }

        return sink.Write(position, data);
    }

    /// <summary>Writes zero padding at an absolute image position.
    /// <para>在绝对镜像位置写出零填充。</para></summary>
    private int WriteZeros(ulong position, int count)
    {
        if (count <= 0)
        {
            return ErofsPlannerStatus.Success;
        }

        var device = _context.Device;
        if (device is null)
        {
            return ErofsPlannerStatus.Success;
        }

        return device.Fallocate(position, count, true);
    }

    /// <summary>Stores one whole block, either in the staging buffer or at its final position
    /// (<c>write_uncompressed_block()</c> and the <c>sctx-&gt;membuf</c> branch of the writer).
    /// <para>存放一个整块，或写进暂存缓冲，或写到最终位置（<c>write_uncompressed_block()</c> 与写出方的
    /// <c>sctx-&gt;membuf</c> 分支）。</para></summary>
    private int StoreBlock(ErofsCompressSegment segment, ReadOnlySpan<byte> block)
    {
        if (segment.MemBuffer is { } buffer)
        {
            block.CopyTo(buffer.AsSpan((int)segment.Poff, block.Length));
            return ErofsPlannerStatus.Success;
        }

        return WriteImage(segment.Pstart, block);
    }

    /// <summary>Stores one padded compressed frame, either in the staging buffer or at its final position
    /// (<c>memcpy(ctx-&gt;membuf + ctx-&gt;poff, dst - padding, e-&gt;plen)</c>).
    /// <para>存放一个带填充的压缩帧，或写进暂存缓冲，或写到最终位置
    /// （<c>memcpy(ctx-&gt;membuf + ctx-&gt;poff, dst - padding, e-&gt;plen)</c>）。</para></summary>
    private int StoreCompressedFrame(ErofsCompressSegment segment, ReadOnlySpan<byte> destination,
        int compressedSize, int leading, int trailing, int physicalLength)
    {
        if (segment.MemBuffer is { } buffer)
        {
            var target = buffer.AsSpan((int)segment.Poff, physicalLength);
            target.Clear();
            destination[..compressedSize].CopyTo(target[leading..]);
            segment.Poff += (ulong)physicalLength;
            return ErofsPlannerStatus.Success;
        }

        var status = WriteZeros(segment.Pstart, leading);
        if (ErofsPlannerStatus.Failed(status))
        {
            return status;
        }

        status = WriteImage(segment.Pstart + (ulong)leading, destination[..compressedSize]);
        if (ErofsPlannerStatus.Failed(status))
        {
            return status;
        }

        segment.Poff += (ulong)physicalLength;
        return WriteZeros(segment.Pstart + (ulong)leading + (ulong)compressedSize, trailing);
    }

    /// <summary>Records one fragment straight from the queue (<c>goto frag_packing</c>, compress.c:660).
    /// <para>直接从队列登记一段 fragment（<c>goto frag_packing</c>，compress.c:660）。</para></summary>
    /// <returns><see cref="ErofsPlannerStatus.Success"/> or a negative status.
    /// <para><see cref="ErofsPlannerStatus.Success"/> 或负状态。</para></returns>
    private int PackFragment(ErofsCompressSegment segment, ErofsInMemExtent extent, int length)
    {
        var plan = segment.Plan;
        var status = _fragments!.Pack(plan.State, segment.Queue.AsSpan(segment.Head, length), -1, length,
            plan.FragmentSlot, false);
        if (ErofsPlannerStatus.Failed(status))
        {
            return status;
        }

        extent.Plen = 0;
        extent.Raw = false;
        plan.FragmentEmitted = true;
        return ErofsPlannerStatus.Success;
    }

    /// <summary>Reads the matched fragment back into the stream and asks for another round
    /// (<c>fix_dedupedfrag</c>, compress.c:753). <para>把已匹配的 fragment 读回流中并要求再来一轮
    /// （<c>fix_dedupedfrag</c>，compress.c:753）。</para></summary>
    /// <returns>One, so the segment loop reads the fragment bytes, or <see cref="ErofsPlannerStatus.Corrupted"/>.
    /// <para>一，使段循环读取 fragment 字节；或 <see cref="ErofsPlannerStatus.Corrupted"/>。</para></returns>
    private static int RefillDedupedFragment(ErofsCompressSegment segment)
    {
        var plan = segment.Plan;
        if (plan.State.FragmentSize == 0)
        {
            return ErofsPlannerStatus.Corrupted;
        }

        segment.Remaining += plan.State.FragmentSize;
        plan.FixDedupedFragment = true;
        return 1;
    }

    /// <summary>Whether the encoded extents cross-file reuse is possible, which forces the frame staging path
    /// (<c>dedupe_ext = params-&gt;fragments</c> in <c>z_erofs_merge_segment()</c>).
    /// <para>是否可能进行跨文件编码 extent 复用；它强制启用帧暂存路径（<c>z_erofs_merge_segment()</c> 中的
    /// <c>dedupe_ext = params-&gt;fragments</c>）。</para></summary>
    private bool UsesBufferedDataArea() => _options.Fragments && !_options.DedupePclusters;

    /// <summary>Whether this file is compressed on the calling thread instead of a worker: the multi-threaded writer
    /// is disabled for <c>-E dedupe</c>, and all-fragments always uses the global context.
    /// <para>本文件是否在调用线程而非工作者上压缩：<c>-E dedupe</c> 会关闭多线程写出方，而 all-fragments 总是
    /// 使用全局上下文。</para></summary>
    private bool SerializedCompression(ErofsCompressedFilePlan plan)
        => _options.DedupePclusters || (_options.AllFragments && !plan.IsPackedInode && !plan.IsMetaboxInode);

    /// <summary>Assigns physical addresses to the staged frames and writes them, reusing an earlier identical
    /// frame when it exists (<c>z_erofs_merge_segment()</c>, compress.c:1566).
    /// <para>为暂存的帧分配物理地址并写出，若存在完全相同的既有帧则复用之（<c>z_erofs_merge_segment()</c>，
    /// compress.c:1566）。</para></summary>
    /// <param name="plan">Plan whose data area is being filled. <para>正在填充数据区的计划。</para></param>
    /// <param name="segment">Segment whose extents are merged. <para>待合并其 extent 的段。</para></param>
    /// <param name="data">Buffer the segment staged its frames in (<c>sctx-&gt;membuf</c>).
    /// <para>该段暂存其帧的缓冲区（<c>sctx-&gt;membuf</c>）。</para></param>
    /// <returns><see cref="ErofsPlannerStatus.Success"/> or a negative status.
    /// <para><see cref="ErofsPlannerStatus.Success"/> 或负状态。</para></returns>
    private int MergeSegment(ErofsCompressedFilePlan plan, ErofsCompressSegment segment, byte[] data)
    {
        var dedupeExt = _options.Fragments && _fragments?.DedupeExt is not null;
        var offset = 0;
        var pstart = segment.Pstart;
        foreach (var extent in segment.Extents)
        {
            if (extent.Pstart != ErofsLayoutConstants.NullAddress)
            {
                // An extent that already carries a physical address was deduplicated by the rolling-hash table.
                // 已带物理地址的 extent 由滚动哈希表去重。
                continue;
            }

            extent.Pstart = pstart;
            pstart += (ulong)extent.Plen;
            if (extent.Inlined || extent.Plen == 0)
            {
                // No staged bytes belong to this extent: an inline tail or a fragment reference.
                // 暂存缓冲中没有属于该 extent 的字节：内联尾部或 fragment 引用。
                continue;
            }

            var encoded = data.AsSpan(offset, extent.Plen);
            offset += extent.Plen;
            if (dedupeExt)
            {
                var reuse = _fragments!.DedupeExt!.Match(encoded, extent.Raw, out var hash);
                if (reuse != 0)
                {
                    extent.Pstart = reuse;
                    pstart -= (ulong)extent.Plen;
                    plan.Deduplicated = true;
                    MarkDedupe();
                    SavedByDeduplication += (ulong)extent.Plen;
                    continue;
                }

                var status = WriteImage(extent.Pstart, encoded);
                if (ErofsPlannerStatus.Failed(status))
                {
                    return status;
                }

                _fragments.DedupeExt.Insert(extent, encoded, hash);
                continue;
            }

            var written = WriteImage(extent.Pstart, encoded);
            if (ErofsPlannerStatus.Failed(written))
            {
                return written;
            }
        }

        segment.Pstart = pstart;
        return ErofsPlannerStatus.Success;
    }

    /// <summary>Writes the synthetic packed inode once the tree is complete (<c>erofs_flush_packed_inode()</c>,
    /// fragments.c:374, which drives <c>erofs_mkfs_build_special_from_fd()</c>, inode.c:2354).
    /// <para>整棵树完成后写出合成的 packed inode（<c>erofs_flush_packed_inode()</c>，fragments.c:374，它驱动
    /// <c>erofs_mkfs_build_special_from_fd()</c>，inode.c:2354）。</para></summary>
    /// <param name="context">Planning state of the image. <para>镜像的规划状态。</para></param>
    /// <param name="inodePlanner">Record module that reserves and writes the packed inode.
    /// <para>预留并写出 packed inode 的记录模块。</para></param>
    /// <returns><see cref="ErofsPlannerStatus.Success"/> or a negative status.
    /// <para><see cref="ErofsPlannerStatus.Success"/> 或负状态。</para></returns>
    internal int FlushPackedInode(ErofsPlanContext context, IErofsInodePlanner inodePlanner)
    {
        ArgumentNullException.ThrowIfNull(context);
        ArgumentNullException.ThrowIfNull(inodePlanner);
        if (_packed is null || (FeatureIncompat & ErofsSuperblock.IncompatFragments) == 0)
        {
            return ErofsPlannerStatus.Success;
        }

        if (_packed.Staging.Length <= 0)
        {
            return ErofsPlannerStatus.Success;
        }

        var inode = ErofsPackedInodePlanner.CreateInode(context, _packed);
        var state = new ErofsInodeRecordState
        {
            Owner = inode,
            IsDirectory = false,
            IsCompressed = false,
            Layout = ErofsDataLayout.Flat,
        };
        var status = inodePlanner.ResolveRecordWidth(context, inode, state);
        if (ErofsPlannerStatus.Failed(status))
        {
            return status;
        }

        inode.InodeISize = state.InodeIsize;
        if (_options.CompressFiles)
        {
            status = WriteCompressedFile(context, inode, state);
            if (status == Fallback)
            {
                // erofs_mkfs_build_special_from_fd() rewinds the staging file and stores it verbatim.
                // erofs_mkfs_build_special_from_fd() 会把暂存文件倒回开头并按明文存放。
                status = ErofsPackedInodePlanner.WritePlain(context, _packed, inode, state);
            }
        }
        else
        {
            status = ErofsPackedInodePlanner.WritePlain(context, _packed, inode, state);
        }

        if (ErofsPlannerStatus.Failed(status))
        {
            return status;
        }

        status = inodePlanner.PrepareInodeBuffer(context, inode, state);
        if (ErofsPlannerStatus.Failed(status))
        {
            return status;
        }

        if (state.IsCompressed && state.InlineHead is not null)
        {
            // erofs_prepare_inode_buffer() raises ztailpacking for every compressed inode that keeps its final
            // pcluster inline, the packed inode included; a plain packed inode that stores its tail inline uses
            // the flat-inline layout instead and raises nothing.
            // erofs_prepare_inode_buffer() 为每个保留末尾 pcluster 内联的压缩 inode 置起 ztailpacking，packed
            // inode 也不例外；但把尾部内联存放的明文 packed inode 改用平坦内联布局，不置起任何特性位。
            MarkZtailpacking();
        }

        status = inodePlanner.WriteTailEnd(context, inode, state);
        if (ErofsPlannerStatus.Failed(status))
        {
            return status;
        }

        // sbi->packed_nid = erofs_lookupnid(inode) fixes the packed inode the moment it is fully reserved.
        // sbi->packed_nid = erofs_lookupnid(inode) 在 packed inode 完全预留时立即固定它。
        var nid = ErofsNidAllocator.LookupNid(context, state.Head, state.Nid, state.InMetabox, false);
        state.Nid = nid;
        inode.Nid = nid;
        _packed.Nid = nid;
        PackedNid = nid;
        return ErofsPlannerStatus.Success;
    }
}

/// <summary>
/// Seam through which the compression module obtains a directory's serialized payload so it can be packed as one
/// fragment (<c>erofs_write_compress_dir()</c> reads the dirwriter stream). The directory module owns the dentry
/// ordering, so it is the only module that can produce these bytes.
/// <para>压缩模块据此取得目录已序列化负载、从而把它打包成一段 fragment 的接缝（<c>erofs_write_compress_dir()</c> 读取
/// dirwriter 流）。目录模块拥有 dentry 排序，因此它是唯一能产出这些字节的模块。</para>
/// </summary>
internal interface IErofsDirectoryPayloadSource
{
    /// <summary>Serializes a directory payload without allocating any data block.
    /// <para>在不分配任何数据块的前提下序列化目录负载。</para></summary>
    /// <param name="context">Planning state of the image. <para>镜像的规划状态。</para></param>
    /// <param name="directory">Directory whose payload is wanted. <para>需要其负载的目录。</para></param>
    /// <param name="payload">Serialized payload of exactly <c>i_size</c> bytes.
    /// <para>恰好 <c>i_size</c> 字节的已序列化负载。</para></param>
    /// <returns><see cref="ErofsPlannerStatus.Success"/> or a negative status.
    /// <para><see cref="ErofsPlannerStatus.Success"/> 或负状态。</para></returns>
    int GetDirectoryPayload(ErofsPlanContext context, ErofsInode directory, out byte[] payload);
}