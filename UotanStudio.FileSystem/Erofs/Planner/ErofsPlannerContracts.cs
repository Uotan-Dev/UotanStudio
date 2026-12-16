using UotanStudio.FileSystem.Erofs.Models.Inodes;

namespace UotanStudio.FileSystem.Erofs.Planner;

/// <summary>
/// Seam between the tree driver and the inode-record module. One instance per build; the driver calls these
/// methods in the order the record layout requires and owns nothing else of the record layout.
/// <para>树驱动与 inode 记录模块之间的接缝。每次构建一个实例；驱动按记录布局要求的顺序调用这些方法，
/// 记录布局的其余部分都归本接口的实现所有。</para>
/// </summary>
internal interface IErofsInodePlanner
{
    /// <summary>Decides the 32-byte compact or 64-byte extended record and stores the verdict on the state
    /// (<c>erofs_should_use_inode_extended</c> plus the caller in <c>erofs_mkfs_handle_inode</c>, inode.c:2087).
    /// <para>判定 32 字节紧凑记录还是 64 字节扩展记录，并把结论写入状态</para></summary>
    /// <param name="context">Planning context. <para>规划上下文。</para></param>
    /// <param name="inode">Node whose record width is decided. <para>待定宽的节点。</para></param>
    /// <param name="state">Per-node layout state updated in place. <para>就地更新的逐节点布局状态。</para></param>
    /// <returns>Zero on success, or a negative <see cref="ErofsPlannerStatus"/> value. <para>成功为 0，否则为负的
    /// <see cref="ErofsPlannerStatus"/> 值。</para></returns>
    int ResolveRecordWidth(ErofsPlanContext context, ErofsInode inode, ErofsInodeRecordState state);

    /// <summary>Reserves the record buffer, attaches the inline tail and takes the next serial number
    /// (<c>erofs_prepare_inode_buffer</c>, inode.c:980).
    /// <para>预留记录缓冲、附着内联尾部并领取下一个序号（<c>erofs_prepare_inode_buffer</c>，inode.c:980）。</para></summary>
    /// <param name="context">Planning context. <para>规划上下文。</para></param>
    /// <param name="inode">Node whose record is reserved. <para>待预留记录的节点。</para></param>
    /// <param name="state">Per-node layout state updated in place. <para>就地更新的逐节点布局状态。</para></param>
    /// <returns>Zero on success, or a negative <see cref="ErofsPlannerStatus"/> value. <para>成功为 0，否则为负的
    /// <see cref="ErofsPlannerStatus"/> 值。</para></returns>
    int PrepareInodeBuffer(ErofsPlanContext context, ErofsInode inode, ErofsInodeRecordState state);

    /// <summary>Writes the trailing bytes (inline payload or its own tail block) for one node
    /// (<c>erofs_write_tail_end</c>, inode.c:1103).
    /// <para>写出单个节点的尾部字节（内联负载或独立尾块）（<c>erofs_write_tail_end</c>，inode.c:1103）。</para></summary>
    /// <param name="context">Planning context. <para>规划上下文。</para></param>
    /// <param name="inode">Node whose tail is written. <para>待写尾部的节点。</para></param>
    /// <param name="state">Per-node layout state. <para>逐节点布局状态。</para></param>
    /// <returns>Zero on success, or a negative <see cref="ErofsPlannerStatus"/> value. <para>成功为 0，否则为负的
    /// <see cref="ErofsPlannerStatus"/> 值。</para></returns>
    int WriteTailEnd(ErofsPlanContext context, ErofsInode inode, ErofsInodeRecordState state);

    /// <summary>Serializes the record, its inline xattr body and its inline tail into the reserved buffer
    /// (<c>erofs_iflush</c>, inode.c:786).
    /// <para>把记录、其内联 xattr 体与内联尾部序列化进已预留的缓冲（<c>erofs_iflush</c>，inode.c:786）。</para></summary>
    /// <param name="context">Planning context. <para>规划上下文。</para></param>
    /// <param name="inode">Node whose record is flushed. <para>待刷出记录的节点。</para></param>
    /// <param name="state">Per-node layout state. <para>逐节点布局状态。</para></param>
    /// <returns>Zero on success, or a negative <see cref="ErofsPlannerStatus"/> value. <para>成功为 0，否则为负的
    /// <see cref="ErofsPlannerStatus"/> 值。</para></returns>
    int FlushInode(ErofsPlanContext context, ErofsInode inode, ErofsInodeRecordState state);
}

/// <summary>
/// Seam between the tree driver and the directory module: dot entries, the merged sort, the directory
/// <c>i_size</c>, the record reservation for a directory and the deferred directory data write.
/// <para>树驱动与目录模块之间的接缝：点项、归并排序、目录 <c>i_size</c>、目录记录预留，以及延后的目录数据写出。</para>
/// </summary>
internal interface IErofsDirectoryPlanner
{
    /// <summary>Fills the subdirectory list, the link count and the entry count of one directory
    /// (<c>erofs_prepare_dir_inode</c>, inode.c:1922).
    /// <para>填装单个目录的子目录表、链接数与子项计数（<c>erofs_prepare_dir_inode</c>，inode.c:1922）。</para></summary>
    /// <param name="context">Planning context. <para>规划上下文。</para></param>
    /// <param name="directory">Directory node being prepared. <para>正在准备的目录节点。</para></param>
    /// <returns>Zero on success, or a negative <see cref="ErofsPlannerStatus"/> value. <para>成功为 0，否则为负的
    /// <see cref="ErofsPlannerStatus"/> 值。</para></returns>
    int PrepareDirectoryInode(ErofsPlanContext context, ErofsInode directory);

    /// <summary>Adds the dot entries, sorts the table and computes the directory <c>i_size</c>
    /// (<c>erofs_prepare_dir_file</c>, inode.c:318).
    /// <para>加入点项、排序整表并计算目录 <c>i_size</c>（<c>erofs_prepare_dir_file</c>，inode.c:318）。</para></summary>
    /// <param name="context">Planning context. <para>规划上下文。</para></param>
    /// <param name="directory">Directory node whose table is finalized. <para>待定案目录表的目录节点。</para></param>
    /// <returns>Zero on success, or a negative <see cref="ErofsPlannerStatus"/> value. <para>成功为 0，否则为负的
    /// <see cref="ErofsPlannerStatus"/> 值。</para></returns>
    int PrepareDirectoryFile(ErofsPlanContext context, ErofsInode directory);

    /// <summary>Writes the directory payload into the blocks reserved for it, resolving each child nid lazily
    /// through <see cref="ErofsNidAllocator.LookupNid"/> (<c>erofs_write_dir_file</c>, inode.c:733).
    /// <para>把目录负载写进为它预留的块，并经 <see cref="ErofsNidAllocator.LookupNid"/> 惰性解析每个子项 nid
    /// （<c>erofs_write_dir_file</c>，inode.c:733）。</para></summary>
    /// <param name="context">Planning context. <para>规划上下文。</para></param>
    /// <param name="directory">Directory node whose data is written. <para>待写数据的目录节点。</para></param>
    /// <param name="state">Per-node layout state of <paramref name="directory"/>. <para>该目录的逐节点布局状态。</para></param>
    /// <returns>Zero on success, or a negative <see cref="ErofsPlannerStatus"/> value. <para>成功为 0，否则为负的
    /// <see cref="ErofsPlannerStatus"/> 值。</para></returns>
    int WriteDirectoryFile(ErofsPlanContext context, ErofsInode directory, ErofsInodeRecordState state);
}

/// <summary>
/// Seam between the tree driver and the extended-attribute module: the inline body size, its serialization,
/// the shared xattr area and the long name-prefix table.
/// <para>树驱动与扩展属性模块之间的接缝：内联体尺寸、其序列化、共享 xattr 区与长名字前缀表。</para>
/// </summary>
internal interface IErofsXattrPlanner
{
    /// <summary>Computes <c>i_xattr_icount</c> and the inline body size for one node
    /// (<c>erofs_prepare_xattr_ibody</c>, xattr.c:747).
    /// <para>为单个节点计算 <c>i_xattr_icount</c> 与内联体尺寸（<c>erofs_prepare_xattr_ibody</c>，xattr.c:747）。</para></summary>
    /// <param name="context">Planning context. <para>规划上下文。</para></param>
    /// <param name="inode">Node whose inline body is sized. <para>待定内联体尺寸的节点。</para></param>
    /// <param name="incrementalRoot">Whether the incremental root reservation applies. <para>是否应用增量根预留。</para></param>
    /// <returns>The inline body size in bytes, or a negative <see cref="ErofsPlannerStatus"/> value.
    /// <para>内联体字节尺寸；失败时为负的 <see cref="ErofsPlannerStatus"/> 值。</para></returns>
    int PrepareXattrIbody(ErofsPlanContext context, ErofsInode inode, bool incrementalRoot);

    /// <summary>Serializes the inline body into its reserved slot (<c>erofs_export_xattr_ibody</c>, xattr.c:1064).
    /// <para>把内联体序列化进已预留的位置（<c>erofs_export_xattr_ibody</c>，xattr.c:1064）。</para></summary>
    /// <param name="context">Planning context. <para>规划上下文。</para></param>
    /// <param name="inode">Node whose inline body is written. <para>待写内联体的节点。</para></param>
    /// <param name="destination">Buffer of exactly the size <see cref="PrepareXattrIbody"/> returned.
    /// <para>尺寸恰好为 <see cref="PrepareXattrIbody"/> 返回值的目标缓冲。</para></param>
    /// <returns>Zero on success, or a negative <see cref="ErofsPlannerStatus"/> value. <para>成功为 0，否则为负的
    /// <see cref="ErofsPlannerStatus"/> 值。</para></returns>
    int ExportXattrIbody(ErofsPlanContext context, ErofsInode inode, System.Span<byte> destination);

    /// <summary>Reserves and fills the shared xattr area from the collected shared entries
    /// (<c>erofs_load_shared_xattrs_from_path</c>, xattr.c:988).
    /// <para>按收集到的共享条目预留并填充共享 xattr 区（<c>erofs_load_shared_xattrs_from_path</c>，xattr.c:988）。</para></summary>
    /// <param name="context">Planning context. <para>规划上下文。</para></param>
    /// <returns>Zero on success, or a negative <see cref="ErofsPlannerStatus"/> value. <para>成功为 0，否则为负的
    /// <see cref="ErofsPlannerStatus"/> 值。</para></returns>
    int LoadSharedXattrs(ErofsPlanContext context);

    /// <summary>Emits the long name-prefix table into whichever area wins
    /// (<c>erofs_xattr_flush_name_prefixes</c>, xattr.c:877).
    /// <para>把长名字前缀表写进胜出的区域（<c>erofs_xattr_flush_name_prefixes</c>，xattr.c:877）。</para></summary>
    /// <param name="context">Planning context. <para>规划上下文。</para></param>
    /// <returns>Zero on success, or a negative <see cref="ErofsPlannerStatus"/> value. <para>成功为 0，否则为负的
    /// <see cref="ErofsPlannerStatus"/> 值。</para></returns>
    int FlushNamePrefixes(ErofsPlanContext context);
}

/// <summary>
/// Seam between the tree driver and the superblock module: reserving block 0, writing the superblock and the
/// extra-device table.
/// <para>树驱动与超级块模块之间的接缝：预留块 0、写超级块与额外设备表。</para>
/// </summary>
internal interface IErofsSuperBlockPlanner
{
    /// <summary>Pins the superblock buffer at block 0 and balloons it over the whole superblock area
    /// (<c>erofs_reserve_sb</c>, super.c:268).
    /// <para>把超级块缓冲钉在块 0 并把气球撑满整个超级块区（<c>erofs_reserve_sb</c>，super.c:268）。</para></summary>
    /// <param name="context">Planning context. <para>规划上下文。</para></param>
    /// <returns>Zero on success, or a negative <see cref="ErofsPlannerStatus"/> value. <para>成功为 0，否则为负的
    /// <see cref="ErofsPlannerStatus"/> 值。</para></returns>
    int ReserveSuperBlock(ErofsPlanContext context);

    /// <summary>Reserves the extra-device table block before the tree is walked (<c>erofs_mkfs_init_devices</c>,
    /// super.c:378). The reservation must happen before any inode record is placed, otherwise the table lands at the
    /// end of the image and every nid shifts. <para>在遍历树之前预留额外设备表块（<c>erofs_mkfs_init_devices</c>，
    /// super.c:378）。预留必须发生在任何 inode 记录落位之前，否则表会落到镜像末尾并让所有 nid 平移。</para></summary>
    /// <param name="context">Planning context. <para>规划上下文。</para></param>
    /// <returns>Zero on success, or a negative <see cref="ErofsPlannerStatus"/> value. <para>成功为 0，否则为负的
    /// <see cref="ErofsPlannerStatus"/> 值。</para></returns>
    int ReserveDeviceTable(ErofsPlanContext context);

    /// <summary>Serializes the superblock from the final planning state (<c>erofs_writesb</c>, super.c:206).
    /// <para>按最终规划状态序列化超级块（<c>erofs_writesb</c>，super.c:206）。</para></summary>
    /// <param name="context">Planning context. <para>规划上下文。</para></param>
    /// <returns>Zero on success, or a negative <see cref="ErofsPlannerStatus"/> value. <para>成功为 0，否则为负的
    /// <see cref="ErofsPlannerStatus"/> 值。</para></returns>
    int WriteSuperBlock(ErofsPlanContext context);

    /// <summary>Reserves and writes the extra-device table (<c>erofs_mkfs_init_devices</c> and
    /// <c>erofs_write_device_table</c>, super.c:378 and 405).
    /// <para>预留并写出额外设备表（<c>erofs_mkfs_init_devices</c> 与 <c>erofs_write_device_table</c>，super.c:378 与 405）。</para></summary>
    /// <param name="context">Planning context. <para>规划上下文。</para></param>
    /// <returns>Zero on success, or a negative <see cref="ErofsPlannerStatus"/> value. <para>成功为 0，否则为负的
    /// <see cref="ErofsPlannerStatus"/> 值。</para></returns>
    int WriteDeviceTable(ErofsPlanContext context);
}