using System.Buffers.Binary;
using System.Text;
using UotanStudio.FileSystem.Erofs.Models;
using UotanStudio.FileSystem.Erofs.Models.Inodes;
using UotanStudio.Hash.Digests;
using UotanStudio.Hash.Xxh32;

namespace UotanStudio.FileSystem.Erofs.Planner;

/// <summary>
/// Plans the extended-attribute areas of one image: the inline body that follows each inode record, the shared
/// attribute area, and the long name-prefix table. Decisions and their timing stay as the format requires, because
/// both the record width and the block positions depend on them: the body is sized before the record is reserved,
/// serialized afterwards, the shared area is reserved before any inode exists, and the prefix table is reserved
/// right after it.
/// <para>规划单个镜像的扩展属性区：每个 inode 记录之后的内联体、共享属性区，以及长名称前缀表。判定与时序保持格式
/// 要求：内联体在记录预留之前定出尺寸、之后序列化，共享区在任何 inode 存在之前预留，前缀表紧随其后预留。</para>
/// </summary>
/// <remarks>
/// <para>The call order is: <see cref="RegisterNamePrefix"/> / <see cref="SetIshareXattrPrefix"/> first, then
/// <see cref="LoadSharedXattrs"/> and <see cref="FlushNamePrefixes"/> before the tree is walked,
/// <see cref="WriteXattrAreas"/> right after them to persist both byte areas, and finally
/// <see cref="PrepareXattrIbody"/> and <see cref="ExportXattrIbody"/> per inode. The planner device only pads blocks,
/// so this class implements <see cref="IErofsPlannerXattrAreaWriter"/> and writes both areas at their reserved offsets
/// through <see cref="IErofsPlannerByteSink"/>. A fragment build is the exception: the prefix table is appended to the
/// staged packed data there and later enters the image as the packed inode's payload, so
/// <see cref="WriteXattrAreas"/> writes the shared area only.</para>
/// <para>调用顺序为：先 <see cref="RegisterNamePrefix"/> / <see cref="SetIshareXattrPrefix"/>，再在建树之前
/// <see cref="LoadSharedXattrs"/> 与 <see cref="FlushNamePrefixes"/>，紧随其后 <see cref="WriteXattrAreas"/> 落盘
/// 这两段字节，最后逐 inode 调用 <see cref="PrepareXattrIbody"/> 与 <see cref="ExportXattrIbody"/>。规划器设备只
/// 负责块填充，因此本类实现 <see cref="IErofsPlannerXattrAreaWriter"/>，经 <see cref="IErofsPlannerByteSink"/> 把
/// 两段字节写到各自的预留偏移。fragment 构建是例外：前缀表那时被追加进暂存的 packed 数据，随后作为 packed inode
/// 的负载进入镜像，因此 <see cref="WriteXattrAreas"/> 只写共享区。</para>
/// <para>The shared-area census counts by path: the root itself does not count, and every hard-link alias counts
/// once. The walk order does not affect the result, only the counts compared against
/// <c>inlinexattr_tolerance</c>.</para>
/// <para>共享区普查按“路径”计数：根目录自身不计入，硬链接的每个别名各计一次。遍历顺序不影响结果，只有与
/// <c>inlinexattr_tolerance</c> 比较的计数影响结果。</para>
/// </remarks>
internal sealed class ErofsXattrPlanner : IErofsXattrPlanner, IErofsPlannerXattrAreaWriter
{
    /// <summary>Default <c>inlinexattr_tolerance</c> (<c>mkfs/main.c:291</c>): an attribute must appear on at
    /// least three paths before it is moved into the shared area.
    /// <para>默认的 <c>inlinexattr_tolerance</c>（<c>mkfs/main.c:291</c>）：属性至少出现在三条路径上才会被移入
    /// 共享区。</para></summary>
    internal const long DefaultInlineXattrTolerance = 2;

    /// <summary>Bytes digested per read while a fingerprint is computed, the 32 KiB buffer
    /// <c>erofs_set_inode_fingerprint()</c> fills (inode.c:2005).
    /// <para>计算指纹时每次读取的字节数，即 <c>erofs_set_inode_fingerprint()</c> 填充的 32 KiB 缓冲区
    /// （inode.c:2005）。</para></summary>
    private const int FingerprintChunkBytes = 32768;

    /// <summary>Value prefix every fingerprint carries, the literal <c>sha256:</c> that precedes the raw digest
    /// (<c>erofs_set_inode_fingerprint()</c>, inode.c:1998 and 2016-2019).
    /// <para>每个指纹携带的值前缀，即原始摘要之前的字面量 <c>sha256:</c>（<c>erofs_set_inode_fingerprint()</c>，
    /// inode.c:1998 与 2016-2019）。</para></summary>
    private static readonly byte[] FingerprintValuePrefix = "sha256:"u8.ToArray();

    private readonly ErofsXattrManager _manager = new();

    private readonly IEnumerable<ErofsInode> _paths;

    private readonly long _inlineXattrTolerance;

    private readonly bool _nameFilter;

    private readonly bool _plainPrefixes;

    private readonly bool _fragments;

    private readonly ErofsMetaboxPlanner? _metadata;

    private readonly Dictionary<ErofsInode, ErofsXattrIbodyPlan> _plans = new(ReferenceEqualityComparer.Instance);

    private readonly HashSet<ErofsInode> _fingerprinted = new(ReferenceEqualityComparer.Instance);

    private byte[] _sharedArea = [];

    private byte[] _prefixTable = [];

    private IErofsPlannerByteSink? _prefixSink;

    private ErofsPackedInode? _packedInode;

    private bool _prefixHostedInPackedInode;

    /// <summary>Creates the planner for one image.
    /// <para>为单个镜像创建规划器。</para>
    /// </summary>
    /// <param name="paths">Every path of the tree in the order the driver collected it, one element per
    /// filesystem path with hardlink aliases repeated; the root itself is skipped by the shared-attribute census.
    /// The sequence is enumerated only when <see cref="LoadSharedXattrs"/> runs, so it must be complete by then.
    /// <para>驱动收集顺序下的整棵树路径，每个文件系统路径一个元素，硬链接别名重复出现；共享属性普查会跳过根
    /// 自身。该序列只在 <see cref="LoadSharedXattrs"/> 运行时枚举，因此到那时必须完整。</para></param>
    /// <param name="nameFilter">Whether each ibody carries an <c>h_name_filter</c> word
    /// (<c>cfg.c_xattr_name_filter</c>). The switch has no default here on purpose: a caller that silently kept a
    /// default would emit non-matching images, and the filter is part of the on-disk body.
    /// <para>每个 ibody 是否携带 <c>h_name_filter</c> 字（<c>cfg.c_xattr_name_filter</c>）。此开关故意不给默认值：
    /// 若调用方沿用某个默认值就会写出不匹配的镜像，而该过滤字是盘上内联体的一部分。</para></param>
    /// <param name="inlineXattrTolerance">Attribute reference count above which an attribute is shared
    /// (<c>mkfscfg.inlinexattr_tolerance</c>); negative or at least <see cref="int.MaxValue"/> disables sharing.
    /// <para>属性被共享所需超过的引用计数（<c>mkfscfg.inlinexattr_tolerance</c>）；为负数或不小于
    /// <see cref="int.MaxValue"/> 时关闭共享。</para></param>
    /// <param name="plainPrefixes">Whether the long-prefix table is forced into the main image
    /// (<c>mkfs_plain_xattr_pfx</c>). With no metadata box and no fragments the plain branch wins anyway.
    /// <para>是否强制把长前缀表放进主镜像（<c>mkfs_plain_xattr_pfx</c>）。没有元数据盒也没有 fragments 时本来就落到
    /// 普通分支。</para></param>
    /// <param name="fragments">Whether the build enables fragments, which makes the packed inode the second carrier
    /// of the prefix table before the plain main-image branch is considered (<c>params-&gt;fragments</c>). The packed
    /// inode must be attached through <see cref="AttachPackedInode"/> before <see cref="FlushNamePrefixes"/> runs, and
    /// must exist by then. <para>构建是否启用 fragments，它使 packed inode 成为前缀表在普通主镜像分支之前的第二个
    /// 承载者（<c>params-&gt;fragments</c>）。packed inode 必须在 <see cref="FlushNamePrefixes"/> 运行前经
    /// <see cref="AttachPackedInode"/> 附着，且那时必须已存在。</para></param>
    /// <param name="metadata">Metadata module that hosts the prefix table in the container when the image has a
    /// metadata box, or <see langword="null"/> for a plain image.
    /// <para>镜像拥有元数据盒时承载前缀表的元数据模块；普通镜像为 <see langword="null"/>。</para></param>
    /// <exception cref="ArgumentNullException">Thrown when <paramref name="paths"/> is <see langword="null"/>.
    /// <para><paramref name="paths"/> 为 <see langword="null"/> 时抛出。</para></exception>
    internal ErofsXattrPlanner(
        IEnumerable<ErofsInode> paths,
        bool nameFilter,
        long inlineXattrTolerance = DefaultInlineXattrTolerance,
        bool plainPrefixes = false,
        bool fragments = false,
        ErofsMetaboxPlanner? metadata = null)
    {
        ArgumentNullException.ThrowIfNull(paths);
        _paths = paths;
        _inlineXattrTolerance = inlineXattrTolerance;
        _nameFilter = nameFilter;
        _plainPrefixes = plainPrefixes;
        _fragments = fragments;
        _metadata = metadata;
    }

    /// <summary>First block of the shared xattr area (<c>sbi-&gt;xattr_blkaddr</c>), or zero while no area was
    /// reserved. <para>共享 xattr 区的首个块（<c>sbi-&gt;xattr_blkaddr</c>）；尚未预留任何区时为零。</para></summary>
    internal uint SharedXattrBlockAddress { get; private set; }

    /// <summary>Absolute byte position the shared xattr area starts at, which is where the caller writes
    /// <see cref="SharedXattrArea"/> (<c>erofs_btell(bh, false)</c> of the dropped head).
    /// <para>共享 xattr 区起始的绝对字节位置，即调用方写入 <see cref="SharedXattrArea"/> 的位置（被丢弃的头的
    /// <c>erofs_btell(bh, false)</c>）。</para></summary>
    internal ulong SharedXattrByteOffset { get; private set; }

    /// <summary>Serialized shared xattr entries, empty when nothing is shared.
    /// <para>序列化后的共享 xattr 条目；没有共享项时为空。</para></summary>
    internal ReadOnlyMemory<byte> SharedXattrArea => _sharedArea;

    /// <summary>Superblock <c>xattr_prefix_start</c>, the absolute table byte position in four-byte units
    /// (<c>sbi-&gt;xattr_prefix_start</c>). <para>超级块的 <c>xattr_prefix_start</c>，即以四字节为单位的表绝对
    /// 字节位置（<c>sbi-&gt;xattr_prefix_start</c>）。</para></summary>
    internal uint PrefixStartDword { get; private set; }

    /// <summary>Superblock <c>xattr_prefix_count</c>, the number of long-prefix records.
    /// <para>超级块的 <c>xattr_prefix_count</c>，即长前缀记录数。</para></summary>
    internal byte PrefixCount { get; private set; }

    /// <summary>Absolute byte position the long-prefix table starts at, which is where the caller writes
    /// <see cref="PrefixTableBytes"/>. <para>长前缀表起始的绝对字节位置，即调用方写入
    /// <see cref="PrefixTableBytes"/> 的位置。</para></summary>
    internal ulong PrefixTableByteOffset { get; private set; }

    /// <summary>Serialized long-prefix table, empty when no prefix was registered.
    /// <para>序列化后的长前缀表；未登记任何前缀时为空。</para></summary>
    internal ReadOnlyMemory<byte> PrefixTableBytes => _prefixTable;

    /// <summary>Whether an exported ibody raised the compat <c>xattr_filter</c> bit
    /// (<c>erofs_sb_set_xattr_filter()</c>). <para>是否有已导出的 ibody 置起了 compat <c>xattr_filter</c> 位
    /// （<c>erofs_sb_set_xattr_filter()</c>）。</para></summary>
    internal bool RaisedXattrFilter { get; private set; }

    /// <summary>Whether the prefix table went through the plain branch and therefore advertised the compat
    /// <c>plain_xattr_pfx</c> bit (<c>erofs_sb_set_plain_xattr_pfx()</c>).
    /// <para>前缀表是否走了普通分支，并因此声明 compat <c>plain_xattr_pfx</c> 位
    /// （<c>erofs_sb_set_plain_xattr_pfx()</c>）。</para></summary>
    internal bool MarkedPlainXattrPrefix { get; private set; }

    /// <summary>Whether a prefix table was written and therefore advertised the incompat
    /// <c>xattr_prefixes</c> bit (<c>erofs_sb_set_xattr_prefixes()</c>).
    /// <para>是否写出了前缀表，并因此声明 incompat <c>xattr_prefixes</c> 位
    /// （<c>erofs_sb_set_xattr_prefixes()</c>）。</para></summary>
    internal bool MarkedXattrPrefixes { get; private set; }

    /// <summary>Whether the prefix table was appended to the packed inode's staged data and therefore required the
    /// incompat <c>fragments</c> bit (<c>erofs_sb_set_fragments()</c>, xattr.c:898). The bit itself lives on the
    /// compression module, which owns the packed inode (<c>erofs_flush_packed_inode()</c>, fragments.c:374), so the
    /// caller raises it there once this property is set.
    /// <para>前缀表是否被追加进 packed inode 的暂存数据，并因此需要 incompat <c>fragments</c> 位
    /// （<c>erofs_sb_set_fragments()</c>，xattr.c:898）。该位本身属于拥有 packed inode 的压缩模块
    /// （<c>erofs_flush_packed_inode()</c>，fragments.c:374），因此调用方在本属性置起后到那里补置该位。</para></summary>
    internal bool RaisedFragments { get; private set; }

    /// <summary>Whether the ishare prefix was registered and therefore advertised the compat
    /// <c>ishare_xattrs</c> bit (<c>erofs_sb_set_ishare_xattrs()</c>), i.e. the on-disk id assigned to it.
    /// <para>是否登记了 ishare 前缀并因此声明 compat <c>ishare_xattrs</c> 位
    /// （<c>erofs_sb_set_ishare_xattrs()</c>），即分配给它的盘上 id。</para></summary>
    internal uint? IshareXattrPrefixId { get; private set; }

    /// <summary>Whole text of the ishare prefix registered by <see cref="SetIshareXattrPrefix"/>, which is also the
    /// attribute name each fingerprint is written under (<c>sbi-&gt;ishare_xattr_prefix_id</c> resolved back to its
    /// prefix text), or <see langword="null"/> while no fingerprints are recorded.
    /// <para><see cref="SetIshareXattrPrefix"/> 登记的 ishare 前缀全文，同时也是每个指纹写出的属性名
    /// （由 <c>sbi-&gt;ishare_xattr_prefix_id</c> 反解出的前缀文本）；尚未记录指纹时为 <see langword="null"/>。</para></summary>
    private string? IsharePrefixText { get; set; }

    /// <summary>Registers a long name prefix (<c>erofs_xattr_insert_name_prefix()</c>, xattr.c:1508); call this
    /// while the build options are read, before <see cref="LoadSharedXattrs"/>.
    /// <para>登记一条长名称前缀（<c>erofs_xattr_insert_name_prefix()</c>，xattr.c:1508）；在读取构建选项时调用，
    /// 早于 <see cref="LoadSharedXattrs"/>。</para>
    /// </summary>
    /// <param name="prefix">Whole prefix text, e.g. <c>user.mydata.</c>.
    /// <para>完整前缀文本，例如 <c>user.mydata.</c>。</para></param>
    /// <returns>The zero-based table position, or <c>-EOVERFLOW</c> when the table is full or the text exceeds
    /// 255 bytes. <para>从零起的表内位置；表已满或文本超过 255 字节时为 <c>-EOVERFLOW</c>。</para></returns>
    internal int RegisterNamePrefix(string prefix) => _manager.RegisterNamePrefix(prefix);

    /// <summary>Registers the ishare prefix and records the id entries use.
    /// <para>登记 ishare 前缀并记录条目使用的 id。</para>
    /// </summary>
    /// <param name="prefix">Whole prefix text; the digest prefix is passed here.
    /// <para>完整前缀文本；这里传入摘要前缀。</para></param>
    /// <returns>Zero on success, or the negative status of
    /// <see cref="RegisterNamePrefix"/>. <para>成功为零，否则为 <see cref="RegisterNamePrefix"/> 的负状态。</para></returns>
    internal int SetIshareXattrPrefix(string prefix)
    {
        var index = _manager.RegisterNamePrefix(prefix);
        if (ErofsPlannerStatus.Failed(index))
        {
            return index;
        }

        IshareXattrPrefixId = ErofsXattrManager.LongPrefixFlag | (uint)index;
        IsharePrefixText = prefix;
        return ErofsPlannerStatus.Success;
    }

    /// <summary>
    /// Gives one regular file its content fingerprint attribute: the attribute is named by the ishare prefix itself,
    /// so the stored name is empty, and its value is <c>sha256:</c> followed by the raw 32-byte digest of the source
    /// bytes. The digest covers the file's data exactly, which makes it a property of the content and not of the layout
    /// this build chooses. Only a regular file with a nonzero size that the walk reads from the host qualifies; a
    /// directory, a symlink, a device and a zero-length file carry none.
    /// <para>
    /// 为一个常规文件写出其内容指纹属性：属性名由 ishare 前缀本身给出，因此存储名为空，值为 <c>sha256:</c> 加源
    /// 字节的 32 字节原始摘要。摘要精确覆盖文件数据，使它成为内容的属性而不是本次构建所选布局的属性。只有本次遍历
    /// 从宿主读取的非空常规文件符合条件；目录、符号链接、设备与空文件都不携带指纹。</para>
    /// </summary>
    /// <remarks>The fingerprint is added during the walk, after the shared-xattr census, so it never enters the shared
    /// area even when several files share one content.
    /// <para>指纹在遍历中添加，晚于共享 xattr 普查，因此即使多个文件共享同一内容，它也绝不会进入共享区。</para></remarks>
    /// <param name="inode">Node the attribute is attached to. <para>被挂上该属性的节点。</para></param>
    /// <returns><see cref="ErofsPlannerStatus.Success"/>, or <see cref="ErofsPlannerStatus.InputOutput"/> when the
    /// source bytes cannot be read. <para><see cref="ErofsPlannerStatus.Success"/>；源字节无法读取时为
    /// <see cref="ErofsPlannerStatus.InputOutput"/>。</para></returns>
    /// <exception cref="ArgumentNullException">Thrown when <paramref name="inode"/> is <see langword="null"/>.
    /// <para><paramref name="inode"/> 为 <see langword="null"/> 时抛出。</para></exception>
    internal int PrepareInodeFingerprint(ErofsInode inode)
    {
        ArgumentNullException.ThrowIfNull(inode);
        if (IsharePrefixText is null || !inode.IsRegularFile || inode.Size == 0)
        {
            return ErofsPlannerStatus.Success;
        }

        // The attribute is added once per inode object; a hard link reuses the inode instance and is skipped by the
        // walk's visited set, so this guard only keeps a repeated call from writing the entry twice.
        // 每个 inode 对象只添加一次属性；硬链接复用同一 inode 实例并被遍历的已访问集合跳过，因此本守卫只是避免重复
        // 调用把条目写两遍。
        if (!_fingerprinted.Add(inode))
        {
            return ErofsPlannerStatus.Success;
        }

        var status = DigestHostFile(inode, out var digest);
        if (ErofsPlannerStatus.Failed(status))
        {
            return status;
        }

        var value = new byte[FingerprintValuePrefix.Length + digest.Length];
        FingerprintValuePrefix.CopyTo(value, 0);
        digest.CopyTo(value, FingerprintValuePrefix.Length);
        var entries = inode.XattrEntries ??= [];
        entries.Add(new ErofsXattrEntry { Name = IsharePrefixText, Value = value });
        return ErofsPlannerStatus.Success;
    }

    /// <summary>Digests exactly the file's data with SHA-256, streaming it so a large file is never buffered whole
    /// (<c>erofs_set_inode_fingerprint()</c> reads <c>i_size</c> bytes in 32 KiB steps, inode.c:2004-2015).
    /// <para>对文件数据本身精确计算 SHA-256 并流式读取，因此大文件不会整块驻留内存
    /// （<c>erofs_set_inode_fingerprint()</c> 以 32 KiB 步长读取 <c>i_size</c> 字节，inode.c:2004-2015）。</para></summary>
    /// <param name="inode">File whose bytes are digested. <para>待摘要其字节的文件。</para></param>
    /// <param name="digest">Receives the 32-byte digest. <para>接收 32 字节摘要。</para></param>
    /// <returns><see cref="ErofsPlannerStatus.Success"/>, or <see cref="ErofsPlannerStatus.InputOutput"/> when the
    /// file cannot be read or is shorter than the size the walk recorded.
    /// <para><see cref="ErofsPlannerStatus.Success"/>；文件无法读取或短于遍历记录的大小时为
    /// <see cref="ErofsPlannerStatus.InputOutput"/>。</para></returns>
    private static int DigestHostFile(ErofsInode inode, out byte[] digest)
    {
        digest = [];
        var buffer = System.Buffers.ArrayPool<byte>.Shared.Rent(FingerprintChunkBytes);
        try
        {
            using var stream = new FileStream(inode.FullPath, FileMode.Open, FileAccess.Read, FileShare.Read,
                FingerprintChunkBytes, FileOptions.SequentialScan);
            using var accumulator = Sha256.CreateAccumulator();
            var remaining = inode.Size;
            while (remaining > 0)
            {
                var wanted = (int)Math.Min((ulong)FingerprintChunkBytes, remaining);
                var read = stream.Read(buffer, 0, wanted);
                if (read <= 0)
                {
                    return ErofsPlannerStatus.InputOutput;
                }

                accumulator.Append(buffer.AsSpan(0, read));
                remaining -= (ulong)read;
            }

            digest = accumulator.GetHashAndReset();
            return ErofsPlannerStatus.Success;
        }
        catch (Exception exception) when (exception is IOException or UnauthorizedAccessException)
        {
            return ErofsPlannerStatus.InputOutput;
        }
        finally
        {
            System.Buffers.ArrayPool<byte>.Shared.Return(buffer);
        }
    }

    /// <summary>Computes <c>i_xattr_icount</c> and the inline body size for one node
    /// (<c>erofs_prepare_xattr_ibody()</c>, xattr.c:747): a twelve-byte header, four bytes per shared id up to
    /// <c>UCHAR_MAX</c> of them, and one entry-aligned record per remaining attribute, then grown towards the
    /// node's pre-existing <c>xattr_isize</c> when a rebuild replays a larger source body.
    /// <para>为单个节点计算 <c>i_xattr_icount</c> 与内联体尺寸（<c>erofs_prepare_xattr_ibody()</c>，xattr.c:747）：
    /// 十二字节头、每个共享 id 四字节（最多 <c>UCHAR_MAX</c> 个），其余属性各一条按条目对齐的记录；重建回放更大的
    /// 源内联体时再向节点既有的 <c>xattr_isize</c> 增长。</para>
    /// </summary>
    /// <param name="context">Planning context. <para>规划上下文。</para></param>
    /// <param name="inode">Node whose inline body is sized; it keeps <see cref="ErofsInode.XattrISize"/> and
    /// <see cref="ErofsInode.XattrICount"/> afterwards. <para>待定内联体尺寸的节点；调用后它保存
    /// <see cref="ErofsInode.XattrISize"/> 与 <see cref="ErofsInode.XattrICount"/>。</para></param>
    /// <param name="incrementalRoot">Whether the node is an incremental build's root, where a source body that
    /// no longer fits is a hard error (<c>noroom</c>). <para>该节点是否为增量构建的根；此时放不下的源内联体是硬
    /// 错误（<c>noroom</c>）。</para></param>
    /// <returns>The inline body size in bytes, or <c>-ENOSPC</c> for a root whose body cannot keep its source
    /// size. <para>以字节计的内联体尺寸；根节点的内联体保不住源尺寸时为 <c>-ENOSPC</c>。</para></returns>
    /// <exception cref="ArgumentNullException">Thrown when <paramref name="context"/> or
    /// <paramref name="inode"/> is <see langword="null"/>. <para><paramref name="context"/> 或
    /// <paramref name="inode"/> 为 <see langword="null"/> 时抛出。</para></exception>
    public int PrepareXattrIbody(ErofsPlanContext context, ErofsInode inode, bool incrementalRoot)
    {
        ArgumentNullException.ThrowIfNull(context);
        ArgumentNullException.ThrowIfNull(inode);
        if (_plans.TryGetValue(inode, out var prepared))
        {
            return prepared.Size;
        }

        // erofs_mkfs_begin_nondirectory() adds the fingerprint before the job that sizes and writes the inline
        // body, so the ibody that this method plans already contains it; the shared-xattr census ran earlier and
        // therefore never shared it (inode.c:2030-2054, then inode.c:1553).
        // erofs_mkfs_begin_nondirectory() 在定尺寸并写出内联体的作业之前添加指纹，因此本方法规划的内联体已包含它；
        // 共享 xattr 普查更早运行，因此绝不会共享它（inode.c:2030-2054，随后 inode.c:1553）。
        var fingerprint = PrepareInodeFingerprint(inode);
        if (ErofsPlannerStatus.Failed(fingerprint))
        {
            return fingerprint;
        }

        // The source xattr_isize is kept as the target and the computed size grows towards it, which is how an
        // incremental rebuild preserves room for entries that are no longer registered today.
        // 保留源 xattr_isize 作为目标，并把算出的尺寸向它增长，增量重建由此保住今日不再登记的条目空间。
        var target = inode.XattrISize;
        var items = ResolveInodeItems(inode);
        var shared = new List<ErofsXattrItem>();
        var inline = new List<ErofsXattrItem>();
        var size = 0;
        if (items.Count != 0)
        {
            size = ErofsXattrFormat.IbodyHeaderSize;
            foreach (var item in items)
            {
                if (item.SharedXattrId >= 0 && shared.Count < ErofsXattrFormat.MaxSharedCount)
                {
                    shared.Add(item);
                    size += ErofsXattrFormat.EntrySize;
                    continue;
                }

                inline.Add(item);
                size = ErofsXattrFormat.NextAlign(size, item);
            }
        }

        while (size < target)
        {
            size += ErofsXattrFormat.EntrySize;
            if (size < target)
            {
                size = ErofsXattrFormat.Align(size + Math.Min(target - size, ushort.MaxValue));
            }
        }

        if (incrementalRoot && target != 0 && size > target)
        {
            return ErofsPlannerStatus.NoSpace;
        }

        var nameFilter = _nameFilter ? ComputeNameFilter(items) : 0u;
        if (size != 0 && nameFilter != 0)
        {
            RaisedXattrFilter = true;
        }

        inode.XattrISize = size;
        inode.XattrICount = ErofsXattrFormat.IcountForSize(size);
        _plans[inode] = new ErofsXattrIbodyPlan(size, nameFilter, shared, inline);
        return size;
    }

    /// <summary>Serializes the inline body into its reserved slot: the optional name filter word, <c>h_shared_count</c>,
    /// the shared ids in list order, then the remaining entries in list order. Bytes the planned size leaves unused stay
    /// zero, which is what a replayed source body looks like.
    /// <para>把内联体序列化进已预留的位置：可选的名称过滤字、<c>h_shared_count</c>、按表序排列的共享 id，随后是其余
    /// 条目（同样按表序）。规划尺寸未用完的字节保持为零，这正是回放源内联体时的形态。</para>
    /// </summary>
    /// <param name="context">Planning context. <para>规划上下文。</para></param>
    /// <param name="inode">Node whose inline body is written. <para>待写内联体的节点。</para></param>
    /// <param name="destination">Buffer of at least the size <see cref="PrepareXattrIbody"/> returned; only that
    /// many bytes are written. <para>尺寸不小于 <see cref="PrepareXattrIbody"/> 返回值的缓冲区；只写出那么多
    /// 字节。</para></param>
    /// <returns>Zero on success, or <c>-EINVAL</c> when the node was never prepared or the buffer is too short.
    /// <para>成功为零；节点从未准备过或缓冲区过短时为 <c>-EINVAL</c>。</para></returns>
    /// <exception cref="ArgumentNullException">Thrown when <paramref name="context"/> or
    /// <paramref name="inode"/> is <see langword="null"/>. <para><paramref name="context"/> 或
    /// <paramref name="inode"/> 为 <see langword="null"/> 时抛出。</para></exception>
    /// <exception cref="InvalidOperationException">Thrown when the serialized bytes would outgrow the planned size,
    /// which is a broken planning invariant. <para>序列化字节超出规划尺寸时抛出，那属于被破坏的规划不变式。</para></exception>
    public int ExportXattrIbody(ErofsPlanContext context, ErofsInode inode, Span<byte> destination)
    {
        ArgumentNullException.ThrowIfNull(context);
        ArgumentNullException.ThrowIfNull(inode);
        if (!_plans.TryGetValue(inode, out var plan) || destination.Length < plan.Size)
        {
            return ErofsPlannerStatus.InvalidArgument;
        }

        if (plan.Size == 0)
        {
            // Only a non-zero xattr_isize has a body; a node without xattrs owns none.
            // 只有非零 xattr_isize 才有内联体；没有属性的节点没有内联体。
            return ErofsPlannerStatus.Success;
        }

        var buffer = destination[..plan.Size];
        buffer.Clear();
        BinaryPrimitives.WriteUInt32LittleEndian(buffer, plan.NameFilter);
        buffer[4] = (byte)plan.Shared.Count;
        var position = ErofsXattrFormat.IbodyHeaderSize;
        foreach (var item in plan.Shared)
        {
            BinaryPrimitives.WriteUInt32LittleEndian(buffer[position..], (uint)item.SharedXattrId);
            position += ErofsXattrFormat.EntrySize;
        }

        foreach (var item in plan.Inline)
        {
            ErofsXattrFormat.WriteEntry(buffer, position, item);
            position = ErofsXattrFormat.NextAlign(position, item);
        }

        if (position > plan.Size)
        {
            throw new InvalidOperationException(
                "The serialized xattr body outgrew the size erofs_prepare_xattr_ibody() planned for it.");
        }

        if (plan.Size != 0 && plan.NameFilter != 0)
        {
            RaisedXattrFilter = true;
        }

        return ErofsPlannerStatus.Success;
    }

    /// <summary>Counts, sorts, reserves and fills the shared xattr area. Every path except the root registers its
    /// attributes; attributes whose reference count exceeds the tolerance survive into the shared area in byte order, and
    /// each receives its four-byte slot id relative to the area's first block. The reservation is dropped after the
    /// position is recorded, so the blocks stay consumed without a pending buffer.
    /// <para>统计、排序、预留并填充共享 xattr 区。除根之外的每条路径都登记其属性；引用计数超过容差的属性按字节序留在
    /// 共享区，并按该区首块起算获得四字节槽位 id。记录位置之后预留即被丢弃，块因此保持已占用而不再有挂起的缓冲。</para>
    /// </summary>
    /// <param name="context">Planning context; its manager must already exist.
    /// <para>规划上下文；其管理器必须已创建。</para></param>
    /// <returns>Zero on success, a negative <see cref="ErofsPlannerStatus"/> value when the area cannot be
    /// reserved, or <c>-EOVERFLOW</c> when the first block address does not fit the superblock field.
    /// <para>成功为零；共享区无法预留时为负的 <see cref="ErofsPlannerStatus"/> 值；首块地址放不进超级块字段时
    /// 为 <c>-EOVERFLOW</c>。</para></returns>
    /// <exception cref="ArgumentNullException">Thrown when <paramref name="context"/> is <see langword="null"/>.
    /// <para><paramref name="context"/> 为 <see langword="null"/> 时抛出。</para></exception>
    /// <exception cref="InvalidOperationException">Thrown when the context owns no buffer manager.
    /// <para>上下文未持有缓冲管理器时抛出。</para></exception>
    public int LoadSharedXattrs(ErofsPlanContext context)
    {
        ArgumentNullException.ThrowIfNull(context);

        // Nothing is counted when sharing is switched off by the option value.
        // 选项值关闭共享时，统计任何东西之前就直接返回。
        if (_inlineXattrTolerance < 0 || _inlineXattrTolerance >= int.MaxValue)
        {
            return ErofsPlannerStatus.Success;
        }

        CensusPaths();
        var shared = _manager.CleanXattrs(_inlineXattrTolerance);
        if (shared.Count == 0)
        {
            return ErofsPlannerStatus.Success;
        }

        shared.Sort(ErofsXattrManager.Compare);
        var total = 0;
        foreach (var item in shared)
        {
            total = ErofsXattrFormat.NextAlign(total, item);
        }

        var manager = context.Manager
            ?? throw new InvalidOperationException("The shared xattr area needs a buffer manager on the context.");
        var head = manager.Allocate(ErofsBufferType.Xattr, (ulong)total, 0, out var status);
        if (head is null)
        {
            return status;
        }

        head.Operations = ErofsBufferOps.SkipWrite;
        manager.MapBlock(head.Block);
        var position = manager.Tell(head, false);
        var blockAddress = position / (ulong)context.BlockSize;
        var inBlock = position % (ulong)context.BlockSize;
        if (blockAddress > uint.MaxValue)
        {
            manager.Drop(head, false);
            return ErofsXattrFormat.StatusOverflow;
        }

        var buffer = new byte[total];
        var offset = 0;
        foreach (var item in shared)
        {
            ErofsXattrFormat.WriteEntry(buffer, offset, item);
            item.SharedXattrId = checked((int)((inBlock + (ulong)offset) / ErofsXattrFormat.EntrySize));
            offset = ErofsXattrFormat.NextAlign(offset, item);
        }

        // The bytes are kept for the caller instead of being written straight to the device, because the planner
        // device only pads; the position is recorded here.
        // 字节保留给调用方而不是直接写入设备，因为规划器设备只负责填充；此处只记录位置。
        head.Operations = ErofsBufferOps.DropDirectly;
        manager.Drop(head, false);
        _sharedArea = buffer;
        SharedXattrByteOffset = position;
        SharedXattrBlockAddress = (uint)blockAddress;
        return ErofsPlannerStatus.Success;
    }

    /// <summary>Attaches the packed inode a fragment build stages its payload in (<c>sbi-&gt;packedinode</c>). The
    /// reference must be attached before <see cref="FlushNamePrefixes"/> runs, because the staged packed file exists
    /// long before the prefix table is flushed.
    /// <para>附着 fragment 构建暂存其负载的 packed inode（<c>sbi-&gt;packedinode</c>）。该引用必须在
    /// <see cref="FlushNamePrefixes"/> 运行前附着，因为暂存的 packed 文件早在前缀表刷出之前就已存在。</para></summary>
    /// <param name="packed">Staged packed data of this build, or <see langword="null"/> when the build has none,
    /// which makes the packed carrier unavailable. <para>本次构建暂存的 packed 数据；构建没有它时为
    /// <see langword="null"/>，packed 承载方式因此不可用。</para></param>
    internal void AttachPackedInode(ErofsPackedInode? packed) => _packedInode = packed;

    /// <summary>Emits the long name-prefix table: each record is an <c>le16</c> length, the built-in base index and the
    /// infix, padded to four bytes, and the table's first byte is published as <c>xattr_prefix_start</c> in four-byte
    /// units. The area is reserved through the same buffer manager as the shared attributes, so an early call lands
    /// inside block zero and a late one gets its own blocks.
    /// <para>写出长名称前缀表：每条记录为 <c>le16</c> 长度、内置基座索引与 infix，补齐到四字节；表首字节按四字节
    /// 单位发布为 <c>xattr_prefix_start</c>。该区经与共享属性相同的缓冲管理器预留，因此靠前的调用会落在块 0 内，
    /// 靠后的调用另占若干块。</para>
    /// <para>The carrier is chosen in a fixed order: a metadata-box build puts the table in the container, a fragment
    /// build appends it to the staged packed data, and everything else falls back to the main image, which is also where
    /// an explicit plain request lands.</para>
    /// <para>承载者按固定顺序选择：元数据盒构建把表放进容器，fragment 构建把它追加进暂存的 packed 数据，其余构建
    /// 回落到主镜像，显式的普通请求也落在那里。</para>
    /// </summary>
    /// <param name="context">Planning context; its manager must already exist.
    /// <para>规划上下文；其管理器必须已创建。</para></param>
    /// <returns>Zero on success; <c>-EOPNOTSUPP</c> when the carrier the build selected is unavailable, which is a
    /// fragment build whose packed inode was never attached; a negative status when the area cannot be reserved or
    /// the staged packed data cannot grow; <c>-EOVERFLOW</c> when the table offset does not fit
    /// <c>xattr_prefix_start</c>. <para>成功为零；构建所选的承载者不可用时为 <c>-EOPNOTSUPP</c>，即从未附着 packed
    /// inode 的 fragment 构建；无法预留该区或暂存 packed 数据无法增长时为负状态；表偏移放不进
    /// <c>xattr_prefix_start</c> 时为 <c>-EOVERFLOW</c>。</para></returns>
    /// <exception cref="ArgumentNullException">Thrown when <paramref name="context"/> is <see langword="null"/>.
    /// <para><paramref name="context"/> 为 <see langword="null"/> 时抛出。</para></exception>
    /// <exception cref="InvalidOperationException">Thrown when the plain branch needs a buffer manager the
    /// context does not own. <para>普通分支需要一个上下文并未持有的缓冲管理器时抛出。</para></exception>
    public int FlushNamePrefixes(ErofsPlanContext context)
    {
        ArgumentNullException.ThrowIfNull(context);
        if (_manager.NamePrefixes.Count == 0)
        {
            return ErofsPlannerStatus.Success;
        }

        var plain = _plainPrefixes;
        if (!plain)
        {
            if (context.HasMetadataBox)
            {
                // The table is allocated through the metadata-box manager and written into that manager's vfile, so
                // the table is container-relative.
                // 该表经元数据盒管理器分配并写进该管理器的 vfile，因此表相对容器定位。
                if (_metadata?.MetaboxManager is not { } boxManager)
                {
                    return ErofsPlannerStatus.NotSupported;
                }

                return WritePrefixTable(context, boxManager);
            }

            if (_fragments)
            {
                // The table is appended to the packed file and the position seeks back past it, so the packed inode's
                // payload starts with the table and every later fragment offset lands behind it.
                // 表被追加到 packed 文件并定位回表尾，packed inode 的负载因此以表开头，之后每个 fragment 偏移都落在
                // 它之后。
                return _packedInode is { } packed
                    ? HostPrefixTableInPackedInode(packed)
                    : ErofsPlannerStatus.NotSupported;
            }

            plain = true;
        }

        if (plain)
        {
            MarkedPlainXattrPrefix = true;
        }

        var manager = context.Manager
            ?? throw new InvalidOperationException("The xattr prefix table needs a buffer manager on the context.");
        return WritePrefixTable(context, manager);
    }

    /// <summary>Reserves the long-prefix table in one manager and writes it into that manager's store
    /// (<c>erofs_xattr_flush_name_prefixes()</c>, <c>lib/xattr.c:912-960</c>).
    /// <para>在某个管理器中预留长前缀表并写入该管理器的存储（<c>erofs_xattr_flush_name_prefixes()</c>，
    /// <c>lib/xattr.c:912-960</c>）。</para></summary>
    /// <param name="context">Planning state of the image. <para>镜像的规划状态。</para></param>
    /// <param name="manager">Manager the table is reserved from. <para>用于预留该表的管理器。</para></param>
    /// <returns><see cref="ErofsPlannerStatus.Success"/> or a negative status.
    /// <para><see cref="ErofsPlannerStatus.Success"/> 或负状态。</para></returns>
    private int WritePrefixTable(ErofsPlanContext context, ErofsBufferManager manager)
    {
        var head = manager.Allocate(ErofsBufferType.Xattr, 0, 0, out var status);
        if (head is null)
        {
            return status;
        }

        manager.MapBlock(head.Block);
        var start = manager.Tell(head, false);
        if ((start >> 2) > uint.MaxValue)
        {
            manager.Drop(head, false);
            return ErofsXattrFormat.StatusOverflow;
        }

        var buffer = BuildPrefixTable(start);
        var offset = start + (ulong)buffer.Length;

        // The published value is (u32)offset >> 2: the cast truncates first, then the shift publishes four-byte units.
        // 发布值为 (u32)offset >> 2：先截断再右移，从而以四字节为单位发布。
        PrefixStartDword = (uint)start >> 2;
        PrefixCount = checked((byte)_manager.NamePrefixes.Count);
        var ballooned = manager.Balloon(head, offset - start);
        if (ErofsPlannerStatus.Failed(ballooned))
        {
            return ballooned;
        }

        head.Operations = ErofsBufferOps.DropDirectly;
        manager.Drop(head, false);
        MarkedXattrPrefixes = true;
        PrefixTableByteOffset = start;
        _prefixTable = buffer;
        _prefixSink = ErofsMetaboxPlanner.SinkOf(manager);
        return ErofsPlannerStatus.Success;
    }

    /// <summary>Measures the registered long-prefix records: the write position after the final
    /// <c>round_up()</c> and the end of the last record's bytes, which differs by that final padding
    /// (<c>xattr.c:944-950</c>). <para>度量已登记的长前缀记录：最后一条记录补齐后的写位置，以及该记录字节的末尾；
    /// 二者相差的正是末尾那段补齐（<c>xattr.c:944-950</c>）。</para></summary>
    /// <param name="start">Byte position the table begins at inside its carrier.
    /// <para>表在其承载者内起始的字节位置。</para></param>
    /// <returns>The rounded end and the exact end. <para>补齐后的末尾与精确末尾。</para></returns>
    private (ulong Rounded, ulong Exact) PrefixTableExtent(ulong start)
    {
        var cursor = start;
        var exact = start;
        foreach (var prefix in _manager.NamePrefixes)
        {
            exact = cursor + 2u + (ulong)(1 + prefix.Infix.Length);
            cursor = ErofsPlannerMath.RoundUpPowerOfTwo(exact, ErofsXattrFormat.EntrySize);
        }

        return (cursor, exact);
    }

    /// <summary>Serializes the registered long-prefix records, each padded to
    /// <see cref="ErofsXattrFormat.EntrySize"/>, the block <c>erofs_xattr_flush_name_prefixes()</c> runs at
    /// xattr.c:927-951. The padding stays zero, which is what the file hole after a short <c>erofs_io_pwrite()</c>
    /// reads back as. <para>序列化已登记的长前缀记录，每条补齐到 <see cref="ErofsXattrFormat.EntrySize"/>，即
    /// <c>erofs_xattr_flush_name_prefixes()</c> 在 xattr.c:927-951 执行的代码块。补齐字节保持为零，正是短
    /// <c>erofs_io_pwrite()</c> 留下的空洞读回时的内容。</para></summary>
    /// <param name="start">Byte position the table begins at inside its carrier; it only shifts where each record
    /// lands and never changes the bytes. <para>表在其承载者内起始的字节位置；它只决定每条记录落点，从不改变字节
    /// 本身。</para></param>
    /// <returns>The records including their padding. <para>含补齐字节的记录。</para></returns>
    private byte[] BuildPrefixTable(ulong start)
    {
        var (rounded, _) = PrefixTableExtent(start);
        var buffer = new byte[(int)(rounded - start)];
        var cursor = start;
        foreach (var prefix in _manager.NamePrefixes)
        {
            var infix = prefix.Infix;
            var length = 1 + infix.Length;
            var position = (int)(cursor - start);
            BinaryPrimitives.WriteUInt16LittleEndian(buffer.AsSpan(position), checked((ushort)length));
            buffer[position + 2] = checked((byte)prefix.BaseIndex);
            infix.CopyTo(buffer.AsSpan(position + 3));
            cursor = ErofsPlannerMath.RoundUpPowerOfTwo(cursor + 2u + (ulong)length, ErofsXattrFormat.EntrySize);
        }

        return buffer;
    }

    /// <summary>Appends the long-prefix table to the staged packed data and publishes its offset. The table starts at
    /// the current packed-file position, which is zero for a build that staged nothing yet and is why
    /// <c>xattr_prefix_start</c> becomes packed-relative; the rounded end of the last record is the position later
    /// fragments are written from.
    /// <para>把长前缀表追加进暂存的 packed 数据并发布其偏移。表从当前 packed 文件位置开始——尚未暂存任何内容的构建为零，
    /// 这正是 <c>xattr_prefix_start</c> 成为“相对 packed”的原因；最后一条记录补齐后的末尾就是之后写入 fragment 的
    /// 位置。</para></summary>
    /// <param name="packed">Staged packed data that later becomes the packed inode's payload.
    /// <para>随后成为 packed inode 负载的暂存 packed 数据。</para></param>
    /// <returns><see cref="ErofsPlannerStatus.Success"/>; <see cref="ErofsXattrFormat.StatusOverflow"/> when the
    /// offset does not fit <c>xattr_prefix_start</c>; the status the staging area reports when it cannot grow.
    /// <para>成功；偏移放不进 <c>xattr_prefix_start</c> 时为 <see cref="ErofsXattrFormat.StatusOverflow"/>；暂存区
    /// 无法增长时为该区报告的状态。</para></returns>
    private int HostPrefixTableInPackedInode(ErofsPackedInode packed)
    {
        // xattr.c:901 takes the current file position, not its length: a build that already staged fragments
        // appends the table behind them. xattr.c:901 取的是当前文件位置而非文件长度：已经暂存过 fragment 的构建
        // 把表追加在它们之后。
        var start = (ulong)packed.Staging.Position;
        if ((start >> 2) > uint.MaxValue)
        {
            return ErofsXattrFormat.StatusOverflow;
        }

        var buffer = BuildPrefixTable(start);
        var (rounded, exact) = PrefixTableExtent(start);
        // Each record's exact bytes are written and the position then moves to its rounded offset, while the reported
        // length is the bytes actually written: the padding after the final record is a hole the file only gains once
        // something is written there. A packed inode carrying nothing but the table is therefore shorter than the
        // rounded end, and that is the length to read.
        // 每条记录按精确字节写出，随后位置移到补齐后的偏移，而可报告的长度是实际已写字节：最后一条记录之后的补齐字节是
        // 一个空洞，只有往里写东西之后文件才得到它。因此只承载该表的 packed inode 比补齐后的末尾更短，读到的正是该长度。
        var appended = packed.Staging.Append(buffer.AsSpan(0, (int)(exact - start)));
        if (ErofsPlannerStatus.Failed(appended))
        {
            return appended;
        }

        // lseek(vf->fd, offset, SEEK_SET) at xattr.c:962 leaves the position on the rounded end without extending
        // the file, so the next fragment starts behind a zero hole.
        // xattr.c:962 的 lseek(vf->fd, offset, SEEK_SET) 把位置留在补齐后的末尾而不扩展文件，因此下一个 fragment
        // 从零洞之后开始。
        packed.Staging.Seek((long)rounded);
        // Upstream is (u32)offset >> 2: the cast truncates first, then the shift publishes four-byte units.
        // 以 (u32)offset >> 2 发布：先截断再右移，从而以四字节为单位。
        PrefixStartDword = (uint)start >> 2;
        PrefixCount = checked((byte)_manager.NamePrefixes.Count);
        PrefixTableByteOffset = start;
        _prefixTable = buffer;
        _prefixHostedInPackedInode = true;
        MarkedXattrPrefixes = true;
        RaisedFragments = true;
        return ErofsPlannerStatus.Success;
    }

    /// <summary>Writes the shared-xattr area and the long-prefix table at the offsets <see cref="LoadSharedXattrs"/> and
    /// <see cref="FlushNamePrefixes"/> reserved, through the device's optional
    /// <see cref="IErofsPlannerByteSink"/>. A table hosted in the packed inode is skipped, because it already reached
    /// the image as the head of that inode's payload. The planner device only pads blocks, so the bytes leave the
    /// planner through this seam instead of being lost.
    /// <para>把共享 xattr 区与长前缀表写到 <see cref="LoadSharedXattrs"/> 与 <see cref="FlushNamePrefixes"/> 预留的
    /// 偏移，经设备的可选 <see cref="IErofsPlannerByteSink"/> 写出。承载在 packed inode 中的表被跳过，因为它已作为
    /// 该 inode 负载的开头进入镜像。规划器设备只负责块填充，因此字节改由本接缝离开规划器，而不是被丢弃。</para>
    /// </summary>
    /// <param name="context">Planning state whose device receives the bytes.
    /// <para>其设备接收字节的规划状态。</para></param>
    /// <returns>Zero on success, or the first negative status a write reported. A null device is a dry run and
    /// writes nothing, exactly like the sibling directory module.
    /// <para>成功为零；否则为首次写失败返回的负状态。设备为空表示试运行，不写任何字节，与相邻的目录模块一致。</para></returns>
    /// <exception cref="ArgumentNullException">Thrown when <paramref name="context"/> is <see langword="null"/>.
    /// <para><paramref name="context"/> 为 <see langword="null"/> 时抛出。</para></exception>
    /// <exception cref="InvalidOperationException">Thrown when a device is attached but does not implement
    /// <see cref="IErofsPlannerByteSink"/>, which would leave the reserved areas empty.
    /// <para>已附着设备但未实现 <see cref="IErofsPlannerByteSink"/> 时抛出，否则预留区会保持为空。</para></exception>
    public int WriteXattrAreas(ErofsPlanContext context)
    {
        ArgumentNullException.ThrowIfNull(context);
        if (context.Device is null)
        {
            // A dry run plans the areas without touching an image.
            // 试运行只规划区域，不触碰镜像。
            return ErofsPlannerStatus.Success;
        }

        var sink = context.Device as IErofsPlannerByteSink
            ?? throw new InvalidOperationException(
                "The attached planning device must implement IErofsPlannerByteSink to receive the xattr areas.");

        if (_sharedArea.Length != 0)
        {
            var status = sink.Write(SharedXattrByteOffset, _sharedArea);
            if (ErofsPlannerStatus.Failed(status))
            {
                return status;
            }
        }

        // A table hosted in the packed inode reached the image as the head of that inode's payload already, so there
        // is nothing left to write here (xattr.c:899 writes it into the packed file instead of the main device).
        // 承载于 packed inode 的表已作为该 inode 负载的开头进入镜像，因此这里无需再写
        // （xattr.c:899 把它写进 packed 文件而不是主设备）。
        if (_prefixTable.Length == 0 || _prefixHostedInPackedInode)
        {
            return ErofsPlannerStatus.Success;
        }

        return (_prefixSink ?? sink).Write(PrefixTableByteOffset, _prefixTable);
    }

    /// <summary>Registers every attribute of every path except the root
    /// (<c>erofs_count_all_xattrs_from_path()</c>, xattr.c:789, which starts at the root's children).
    /// <para>登记除根之外每条路径的所有属性（<c>erofs_count_all_xattrs_from_path()</c>，xattr.c:789，它从根的
    /// 子项开始）。</para>
    /// </summary>
    /// <exception cref="InvalidOperationException">Thrown when a registered entry cannot be represented, as
    /// reported by <see cref="ErofsXattrManager.GetOrAddItem"/>. <para>已登记条目无法表示时抛出，由
    /// <see cref="ErofsXattrManager.GetOrAddItem"/> 报告。</para></exception>
    private void CensusPaths()
    {
        foreach (var path in _paths)
        {
            if (path is null || path.Parent is null || path.XattrEntries is not { Count: > 0 } entries)
            {
                continue;
            }

            foreach (var entry in entries)
            {
                _ = _manager.GetOrAddItem(Encoding.UTF8.GetBytes(entry.Name), entry.Value);
            }
        }
    }

    /// <summary>Builds one node's attribute list in the order <c>erofs_inode_xattr_add()</c> produces: every
    /// entry resolved through the registry, inserted before the first attribute it sorts ahead of.
    /// <para>按 <c>erofs_inode_xattr_add()</c> 的产出顺序构造单个节点的属性表：每个条目经登记表解析后插到它排在其
    /// 前的第一个属性之前。</para>
    /// </summary>
    /// <param name="inode">Node whose entries are resolved. <para>待解析条目的节点。</para></param>
    /// <returns>The attribute list, empty when the node carries none.
    /// <para>属性表；节点没有属性时为空。</para></returns>
    private List<ErofsXattrItem> ResolveInodeItems(ErofsInode inode)
    {
        var items = new List<ErofsXattrItem>(inode.XattrEntries?.Count ?? 0);
        if (inode.XattrEntries is not { Count: > 0 } entries)
        {
            return items;
        }

        foreach (var entry in entries)
        {
            var item = _manager.GetOrAddItem(Encoding.UTF8.GetBytes(entry.Name), entry.Value);
            var insertAt = items.Count;
            for (var i = 0; i < items.Count; i++)
            {
                if (ErofsXattrManager.Compare(item, items[i]) < 0)
                {
                    insertAt = i;
                    break;
                }
            }

            items.Insert(insertAt, item);
        }

        return items;
    }

    /// <summary>Computes the <c>h_name_filter</c> word for one node: each attribute raises the bit its name hashes to,
    /// and the word is the complement, because a raised bit means "definitely absent".
    /// <para>为单个节点计算 <c>h_name_filter</c> 字：每个属性按其名称哈希置一位，最终字取反，因为置起的位表示
    /// “一定不存在”。</para>
    /// </summary>
    /// <param name="items">The node's attributes in list order. <para>按表序排列的节点属性。</para></param>
    /// <returns>The filter word, all ones when the node has no attribute.
    /// <para>过滤字；节点没有任何属性时为全一。</para></returns>
    private static uint ComputeNameFilter(List<ErofsXattrItem> items)
    {
        var bits = 0u;
        foreach (var item in items)
        {
            var baseLength = (int)ErofsXattrManager.BasePrefixLength(item.BaseIndex);
            var name = item.Key[baseLength..];
            var hash = Xxh32.Compute(name, unchecked(ErofsXattrFormat.FilterSeed + item.BaseIndex));
            bits |= 1u << (int)(hash & ErofsXattrFormat.FilterMask);
        }

        return ~bits;
    }

    /// <summary>
    /// One prepared inline body: the size and name filter the record reservation needs, plus the attribute split
    /// <see cref="ExportXattrIbody"/> writes out.
    /// <para>一个已准备的内联体：记录预留所需的尺寸与名称过滤字，以及 <see cref="ExportXattrIbody"/> 写出的属性
    /// 划分。</para>
    /// </summary>
    private sealed class ErofsXattrIbodyPlan
    {
        /// <summary>Creates a plan for one node.
        /// <para>为单个节点创建计划。</para>
        /// </summary>
        /// <param name="size">Inline body size in bytes. <para>以字节计的内联体尺寸。</para></param>
        /// <param name="nameFilter"><c>h_name_filter</c> word. <para><c>h_name_filter</c> 字。</para></param>
        /// <param name="shared">Attributes written as four-byte shared ids.
        /// <para>写为四字节共享 id 的属性。</para></param>
        /// <param name="inline">Attributes written as inline entries.
        /// <para>写为内联条目的属性。</para></param>
        internal ErofsXattrIbodyPlan(
            int size,
            uint nameFilter,
            List<ErofsXattrItem> shared,
            List<ErofsXattrItem> inline)
        {
            Size = size;
            NameFilter = nameFilter;
            Shared = shared;
            Inline = inline;
        }

        /// <summary>Inline body size in bytes.
        /// <para>以字节计的内联体尺寸。</para></summary>
        internal int Size { get; }

        /// <summary><c>h_name_filter</c> word, zero when filtering is off.
        /// <para><c>h_name_filter</c> 字；未启用过滤时为零。</para></summary>
        internal uint NameFilter { get; }

        /// <summary>Attributes written as four-byte shared ids, in list order.
        /// <para>写为四字节共享 id 的属性，按表序。</para></summary>
        internal List<ErofsXattrItem> Shared { get; }

        /// <summary>Attributes written as inline entries, in list order.
        /// <para>写为内联条目的属性，按表序。</para></summary>
        internal List<ErofsXattrItem> Inline { get; }
    }
}