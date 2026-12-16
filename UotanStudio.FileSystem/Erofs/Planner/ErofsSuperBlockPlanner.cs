using System.Buffers.Binary;
using UotanStudio.FileSystem.Erofs.Models;
using UotanStudio.Hash.Crc32c;

namespace UotanStudio.FileSystem.Erofs.Planner;

/// <summary>
/// Byte channel the superblock and the extra-device table read and write through, instead of going through a
/// buffer head.
/// <para>超级块与额外设备表读写所用的字节通道，不经缓冲头。</para>
/// </summary>
/// <remarks>
/// <para>The channel is the primary device in image coordinates: offset <c>0</c> is the first byte of the image.</para>
/// <para>该通道为镜像坐标下的主设备：偏移 <c>0</c> 即镜像首字节。</para>
/// </remarks>
internal static class ErofsPlannerImageIo
{
    /// <summary>Writes bytes at an absolute image offset.
    /// <para>在镜像绝对偏移处写出字节。</para></summary>
    /// <param name="image">Device to write into. <para>待写入的设备。</para></param>
    /// <param name="offset">Absolute byte offset of the first written byte.
    /// <para>首个被写字节的绝对偏移。</para></param>
    /// <param name="data">Bytes to write. <para>待写出的字节。</para></param>
    /// <returns><see cref="ErofsPlannerStatus.Success"/>, or <see cref="ErofsPlannerStatus.InputOutput"/> when the
    /// device refuses the seek or the write. <para>成功为 <see cref="ErofsPlannerStatus.Success"/>；设备拒绝定位或
    /// 写入时为 <see cref="ErofsPlannerStatus.InputOutput"/>。</para></returns>
    internal static int Write(Stream image, ulong offset, ReadOnlySpan<byte> data)
    {
        try
        {
            image.Seek((long)offset, SeekOrigin.Begin);
            image.Write(data);
        }
        catch (IOException)
        {
            return ErofsPlannerStatus.InputOutput;
        }
        catch (NotSupportedException)
        {
            return ErofsPlannerStatus.InputOutput;
        }

        return ErofsPlannerStatus.Success;
    }

    /// <summary>Reads bytes at an absolute image offset, treating a region that reaches past the current end of the
    /// device as zero-filled.
    /// <para>在镜像绝对偏移处读取字节，把越过设备当前末尾的区域视为零填充。</para></summary>
    /// <param name="image">Device to read from. <para>待读取的设备。</para></param>
    /// <param name="offset">Absolute byte offset of the first read byte.
    /// <para>首个被读字节的绝对偏移。</para></param>
    /// <param name="destination">Buffer receiving the bytes; the part the device does not reach is zeroed.
    /// <para>接收字节的缓冲；设备未覆盖的部分置零。</para></param>
    /// <returns><see cref="ErofsPlannerStatus.Success"/>, or <see cref="ErofsPlannerStatus.InputOutput"/> when the
    /// device refuses the seek or the read. <para>成功为 <see cref="ErofsPlannerStatus.Success"/>；设备拒绝定位或
    /// 读取时为 <see cref="ErofsPlannerStatus.InputOutput"/>。</para></returns>
    /// <remarks>
    /// <para>The window is read after the image has grown to its final block count, so every byte of the window is
    /// data or a zero hole. Reading past the end as zeros yields the same bytes without resizing here.</para>
    /// <para>该窗口在镜像增长到最终块数之后读取，因此窗口内每个字节都是数据或零洞。把越过末尾的部分按零读取得到
    /// 相同字节，且不必在本模块内做 resize。</para>
    /// </remarks>
    internal static int Read(Stream image, ulong offset, Span<byte> destination)
    {
        var filled = 0;
        try
        {
            image.Seek((long)offset, SeekOrigin.Begin);
            while (filled < destination.Length)
            {
                var read = image.Read(destination[filled..]);
                if (read <= 0)
                {
                    break;
                }

                filled += read;
            }
        }
        catch (IOException)
        {
            return ErofsPlannerStatus.InputOutput;
        }
        catch (NotSupportedException)
        {
            return ErofsPlannerStatus.InputOutput;
        }

        destination[filled..].Clear();
        return ErofsPlannerStatus.Success;
    }
}

/// <summary>
/// Superblock fields neither the buffer manager nor the planning context carries, transcribed one to one from the
/// <c>struct erofs_sb_info</c> members the superblock writer serializes, plus their defaults.
/// <para>缓冲管理器与规划上下文都不携带的超级块字段，逐项取自超级块写出方序列化的 <c>struct erofs_sb_info</c>
/// 成员及其默认值。</para>
/// </summary>
/// <remarks>
/// <para>Every member whose default is not zero starts out at that default: <c>feature_compat</c> advertises the
/// superblock checksum and the recorded inode mtime, the volume name is sixteen zero bytes when no <c>-L</c> is
/// given, and the UUID stays zero until the caller passes the generated value.</para>
/// <para>默认值非零的成员都从该默认值起步：<c>feature_compat</c> 声明超级块校验和与已记录的 inode mtime；未给
/// <c>-L</c> 时卷标为 16 个零字节；UUID 在调用方传入生成值之前保持为零。</para>
/// </remarks>
internal sealed class ErofsSuperBlockPlanSettings
{
    /// <summary>Settings of a clean build, i.e. every field at its default.
    /// <para>一次干净构建的设置，即每个字段都取默认值。</para></summary>
    internal static ErofsSuperBlockPlanSettings UpstreamDefault { get; } = new();

    /// <summary>Compatibility feature word (<c>sbi-&gt;feature_compat</c>); the superblock checksum bit is masked out
    /// while the superblock is written and set again when the checksum is stored.
    /// <para>兼容特性字（<c>sbi-&gt;feature_compat</c>）；写出超级块时校验和位被屏蔽，存储校验和时再置回。</para></summary>
    /// <remarks>
    /// <para>The default is <c>SB_CHKSUM | MTIME</c>; both bits are always set and no path clears either bit.</para>
    /// <para>默认值为 <c>SB_CHKSUM | MTIME</c>；两位始终置起，且没有路径清除任一位。</para>
    /// </remarks>
    internal uint FeatureCompat { get; set; } = ErofsSuperblock.CompatSbChecksum | ErofsSuperblock.CompatMtime;

    /// <summary>Incompatible feature word (<c>sbi-&gt;feature_incompat</c>); the device-table bit is OR-ed in while this
    /// build reserves a device table. <para>不兼容特性字（<c>sbi-&gt;feature_incompat</c>）；本次构建预留设备表时
    /// 会被或上设备表位。</para></summary>
    internal uint FeatureIncompat { get; set; }

    /// <summary>Volume UUID (<c>sbi-&gt;uuid</c>), at most 16 bytes and zero-padded; the driver supplies the value.
    /// <para>卷 UUID（<c>sbi-&gt;uuid</c>），最多 16 字节并补零；由驱动提供该值。</para></summary>
    internal ReadOnlyMemory<byte> Uuid { get; init; }

    /// <summary>Volume label bytes (<c>sbi-&gt;volume_name</c>), at most 16 bytes and zero-padded by the writer.
    /// <para>卷标字节（<c>sbi-&gt;volume_name</c>），最多 16 字节，由写入方补零。</para></summary>
    /// <remarks>
    /// <para>Empty means the field is sixteen zero bytes: the name is filled only for an explicit <c>-L</c> option,
    /// and the writer copies the whole array verbatim.</para>
    /// <para>空表示该字段为 16 个零字节：只有显式给出 <c>-L</c> 时才填名，写出方原样复制整个数组。</para>
    /// </remarks>
    internal ReadOnlyMemory<byte> VolumeName { get; init; }

    /// <summary>Fixed nanosecond part of compact inode timestamps (<c>sbi-&gt;fixed_nsec</c>).
    /// <para>紧凑 inode 时间戳的固定纳秒部分（<c>sbi-&gt;fixed_nsec</c>）。</para></summary>
    internal uint FixedNanoseconds { get; init; }

    /// <summary>First block of the shared xattr area (<c>sbi-&gt;xattr_blkaddr</c>); zero when the image shares no xattrs.
    /// <para>共享 xattr 区的首个块（<c>sbi-&gt;xattr_blkaddr</c>）；镜像不共享 xattr 时为零。</para></summary>
    internal uint XattrBlockAddress { get; set; }

    /// <summary>Number of long xattr name prefixes (<c>sbi-&gt;xattr_prefix_count</c>).
    /// <para>长 xattr 名字前缀的数量（<c>sbi-&gt;xattr_prefix_count</c>）。</para></summary>
    internal byte XattrPrefixCount { get; set; }

    /// <summary>Start of the long xattr name prefix table in four-byte units (<c>sbi-&gt;xattr_prefix_start</c>, stored
    /// as <c>offset &gt;&gt; 2</c>). <para>长 xattr 名字前缀表的起点，以 4 字节为单位
    /// （<c>sbi-&gt;xattr_prefix_start</c>，存为 <c>offset &gt;&gt; 2</c>）。</para></summary>
    internal uint XattrPrefixStart { get; set; }

    /// <summary>Nid of the packed inode (<c>sbi-&gt;packed_nid</c>); zero when fragments are not used.
    /// <para>打包 inode 的 nid（<c>sbi-&gt;packed_nid</c>）；不使用 fragment 时为零。</para></summary>
    internal ulong PackedNid { get; set; }

    /// <summary>Long-prefix id of the inode-shared xattr set (<c>sbi-&gt;ishare_xattr_prefix_id</c>); only the low seven
    /// bits are stored. <para>inode 间共享 xattr 集的长前缀 id（<c>sbi-&gt;ishare_xattr_prefix_id</c>）；盘上只存低
    /// 7 位。</para></summary>
    internal byte IshareXattrPrefixId { get; set; }

    /// <summary>Compressor bitmap stored in <c>s_u1</c> when the image declares compression configuration records
    /// (<c>sbi-&gt;available_compr_algs</c>). <para>镜像声明压缩配置记录时存入 <c>s_u1</c> 的压缩器位图
    /// （<c>sbi-&gt;available_compr_algs</c>）。</para></summary>
    internal ushort AvailableComprAlgorithms { get; init; }

    /// <summary>Customized LZ4 sliding window stored in <c>s_u1</c> when no compression configuration records follow the
    /// superblock (<c>sbi-&gt;lz4.max_distance</c>). <para>超级块后不跟随压缩配置记录时存入 <c>s_u1</c> 的自定义 LZ4
    /// 滑动窗口（<c>sbi-&gt;lz4.max_distance</c>）。</para></summary>
    internal ushort Lz4MaxDistance { get; init; }

    /// <summary>Directory block size in bit shift (<c>s_dirblkbits</c>); zero means the filesystem block size.
    /// <para>以位移表示的目录块大小（<c>s_dirblkbits</c>）；零表示等于文件系统块大小。</para></summary>
    internal byte DirectoryBlockBits { get; init; }

    /// <summary>Nid of the metabox container inode (<c>sbi-&gt;metabox_nid</c>); serialized only when the metabox feature is
    /// declared, because the field lives in the first extended slot.
    /// <para>元数据盒容器 inode 的 nid（<c>sbi-&gt;metabox_nid</c>）；仅在声明 metabox 特性时序列化，因为该字段位于首个
    /// 扩展槽内。</para></summary>
    internal ulong MetaboxNid { get; set; }

    /// <summary>Extra devices whose slots the device table carries (<c>sbi-&gt;devs</c>), in slot order.
    /// <para>设备表槽位所承载的额外设备（<c>sbi-&gt;devs</c>），按槽位顺序。</para></summary>
    internal IReadOnlyList<ErofsDeviceTableSlot> Devices { get; init; } = [];

    /// <summary>Block count of the primary device (<c>sbi-&gt;primarydevice_blocks</c>), or <see langword="null"/> to
    /// derive it from the buffer manager before writing the device table and the superblock.
    /// <para>主设备的块数（<c>sbi-&gt;primarydevice_blocks</c>）；为 <see langword="null"/> 时在写设备表与超级块之前
    /// 从缓冲管理器推导。</para></summary>
    /// <remarks>
    /// <para>Only a preserved or incremental build needs an explicit value: a fresh build must let the planner pin every
    /// pending block first, which is exactly what the derivation does.</para>
    /// <para>只有保留式或增量构建需要显式给出该值：全新构建必须让规划器先把所有待定块钉住，这正是推导所做的事。</para>
    /// </remarks>
    internal ulong? PrimaryDeviceBlocks { get; init; }

    /// <summary>Block multiple the primary device block count is rounded up to (<c>params-&gt;fsalignblks</c>);
    /// <c>1</c> disables the alignment. <para>主设备块数向上取整到的块倍数（<c>params-&gt;fsalignblks</c>）；
    /// <c>1</c> 表示不取整。</para></summary>
    internal uint FileSystemAlignBlocks { get; init; } = 1;

    /// <summary>Published <c>s_sb_extslots</c>, or <see langword="null"/> to derive it from the metabox feature.
    /// <para>发布的 <c>s_sb_extslots</c>；为 <see langword="null"/> 时由 metabox 特性推导。</para></summary>
    /// <remarks>
    /// <para>The base size is 128 bytes, raised to 136 and rounded up to 144 only when the metabox feature needs
    /// <c>s_metabox_nid</c> inside the first extended slot. The override exists for a preserved rebuild that must
    /// reproduce a recorded slot count.</para>
    /// <para>基础尺寸为 128 字节，只有当 metabox 特性需要在首个扩展槽内放置 <c>s_metabox_nid</c> 时才抬到 136 并向上
    /// 取整为 144。该覆盖项用于必须复现已记录槽数的保留式重建。</para>
    /// </remarks>
    internal byte? SuperBlockExtSlotCount { get; init; }
}

/// <summary>
/// The superblock module of the planner: it pins block 0, serializes the superblock and its CRC32c, and drives
/// the extra-device table. One instance per build, created before the first allocation.
/// <para>规划器的超级块模块：钉住块 0，序列化超级块与其 CRC32c，并驱动额外设备表。每次构建一个实例，在第一次
/// 分配之前创建。</para>
/// </summary>
/// <remarks>
/// <para>The superblock head is the one buffer whose reservation order is observable in the image: it is allocated
/// before any inode record, ballooned over the whole 1024 + <c>sb_size</c> bytes and pinned to block 0, which is why
/// every other metadata buffer lands behind it.</para>
/// <para>超级块头是预留顺序在镜像中可观测的那个缓冲：它在任何 inode 记录之前分配，被气球撑满
/// 1024 + <c>sb_size</c> 字节并钉在块 0，这正是其它每个元数据缓冲都落在它之后的原因。</para>
/// </remarks>
internal sealed class ErofsSuperBlockPlanner : IErofsSuperBlockPlanner
{
    /// <summary><c>-EFAULT</c>: the superblock is not pinned at block 0, or the region read back is not an EROFS
    /// superblock. <para><c>-EFAULT</c>：超级块未被钉在块 0，或读回的区域不是 EROFS 超级块。</para></summary>
    /// <remarks>
    /// <para><see cref="ErofsPlannerStatus"/> has no constant for it, so the errno value is repeated here rather than
    /// borrowing an unrelated one.</para>
    /// <para><see cref="ErofsPlannerStatus"/> 没有对应常量，因此这里直接重复该 errno 值，而不是借用无关常量。</para>
    /// </remarks>
    private const int DefaultFault = -14;

    /// <summary>Offset of the magic word inside the superblock, i.e. inside the checksum window.
    /// <para>魔数字在超级块内、也就是校验和窗口内的偏移。</para></summary>
    private const int RegionMagicOffset = 0;

    /// <summary>Offset of the checksum word inside the superblock.
    /// <para>校验和字在超级块内的偏移。</para></summary>
    private const int RegionChecksumOffset = 4;

    /// <summary>Offset of the compatibility feature word inside the superblock.
    /// <para>兼容特性字在超级块内的偏移。</para></summary>
    private const int RegionCompatOffset = 8;

    /// <summary>Offset of <c>s_metabox_nid</c>, i.e. the first extended superblock slot.
    /// <para><c>s_metabox_nid</c> 的偏移，即首个超级块扩展槽。</para></summary>
    private const int MetaboxNidOffset = 128;

    /// <summary>Offset of the word shared by <c>s_root_nid</c> and <c>s_blocks_hi</c>.
    /// <para><c>s_root_nid</c> 与 <c>s_blocks_hi</c> 共用字的偏移。</para></summary>
    private const int RootNidFieldOffset = 14;

    /// <summary>Width of the volume UUID field (<c>s_uuid</c>).
    /// <para>卷 UUID 字段的宽度（<c>s_uuid</c>）。</para></summary>
    private const int UuidSize = 16;

    /// <summary>Width of the volume name field (<c>s_volume_name</c>).
    /// <para>卷标字段的宽度（<c>s_volume_name</c>）。</para></summary>
    private const int VolumeNameSize = 16;

    /// <summary>Mask that keeps the long-prefix id of <c>s_ishare_xattr_prefix_id</c>
    /// (<c>EROFS_XATTR_LONG_PREFIX_MASK</c>). <para>保留 <c>s_ishare_xattr_prefix_id</c> 长前缀 id 的掩码
    /// （<c>EROFS_XATTR_LONG_PREFIX_MASK</c>）。</para></summary>
    private const byte LongPrefixMask = 0x7f;

    private readonly ErofsPlanContext _context;
    private readonly Stream _image;
    private readonly ErofsSuperBlockPlanSettings _settings;
    private readonly ErofsDeviceTablePlanner _deviceTable;
    private ErofsBufferHead? _superBlockHead;
    private int _superBlockSize;
    private ulong? _primaryDeviceBlocks;

    /// <summary>Creates the module for one image. <para>为单个镜像创建本模块。</para></summary>
    /// <param name="context">Planning state the superblock reads its geometry, root nid, serial and timestamps from.
    /// <para>超级块据此读取块几何、根 nid、序号与时间戳的规划状态。</para></param>
    /// <param name="image">Primary device in image coordinates, seekable and readable, receiving the superblock bytes.
    /// <para>镜像坐标下的主设备，可定位且可读，接收超级块字节。</para></param>
    /// <param name="settings">Fields outside the planning state, or <see langword="null"/> for the defaults of a clean
    /// build. <para>规划状态之外的字段；为 <see langword="null"/> 时取干净构建的默认值。</para></param>
    /// <exception cref="ArgumentNullException">Thrown when <paramref name="context"/> or <paramref name="image"/> is
    /// <see langword="null"/>. <para><paramref name="context"/> 或 <paramref name="image"/> 为
    /// <see langword="null"/> 时抛出。</para></exception>
    internal ErofsSuperBlockPlanner(ErofsPlanContext context, Stream image, ErofsSuperBlockPlanSettings? settings = null)
    {
        ArgumentNullException.ThrowIfNull(context);
        ArgumentNullException.ThrowIfNull(image);
        _context = context;
        _image = image;
        _settings = settings ?? ErofsSuperBlockPlanSettings.UpstreamDefault;
        _deviceTable = new ErofsDeviceTablePlanner(context, image);

        // An explicit slot count also decides the size before the reservation, which is how an incremental build
        // with no reserved superblock head can still write a superblock of the recorded size.
        // 显式槽数也决定预留之前的尺寸，这正是没有预留超级块头的增量构建仍能写出已记录尺寸超级块的方式。
        if (_settings.SuperBlockExtSlotCount is { } slots)
        {
            _superBlockSize = SuperBlockSizeOf(slots);
        }
    }

    /// <summary>Size of the superblock slot reserved in block 0 (<c>sbi-&gt;sb_size</c>); zero until
    /// <see cref="ReserveSuperBlock"/> or an explicit slot count decided it.
    /// <para>块 0 中预留的超级块槽尺寸（<c>sbi-&gt;sb_size</c>）；在 <see cref="ReserveSuperBlock"/> 或显式槽数决定它之前
    /// 为零。</para></summary>
    internal int SuperBlockSize => _superBlockSize;

    /// <summary>Head reserving the superblock, exposed so the compression configuration records can be attached
    /// behind it (<c>sbi-&gt;bh_sb</c>). <para>预留超级块的缓冲头，供压缩配置记录附着在其后（<c>sbi-&gt;bh_sb</c>）。</para></summary>
    internal ErofsBufferHead? SuperBlockHead => _superBlockHead;

    /// <summary>Block count of the primary device (<c>sbi-&gt;primarydevice_blocks</c>), derived on first use.
    /// <para>主设备的块数（<c>sbi-&gt;primarydevice_blocks</c>），在首次使用时推导。</para></summary>
    internal ulong PrimaryDeviceBlocks => ResolvePrimaryDeviceBlocks();

    /// <summary>Total block count published by the last <see cref="WriteDeviceTable"/> (<c>sbi-&gt;total_blocks</c>).
    /// <para>最近一次 <see cref="WriteDeviceTable"/> 发布的块总数（<c>sbi-&gt;total_blocks</c>）。</para></summary>
    internal ulong TotalBlocks => _deviceTable.TotalBlocks;

    /// <inheritdoc/>
    public int ReserveSuperBlock(ErofsPlanContext context)
    {
        ValidateContext(context);
        if (_superBlockHead is not null)
        {
            throw new InvalidOperationException("The superblock buffer may be reserved only once per image.");
        }

        var manager = ManagerOrThrow();
        var size = ResolveSuperBlockSize();
        EnsureSizeCoversFeatures(size);
        _superBlockSize = size;

        // Allocate a Meta buffer with no size and mark it skip-write.
        // 分配一个零尺寸的 Meta 缓冲并标记为跳过写出。
        var head = manager.Allocate(ErofsBufferType.Meta, 0, 0, out var allocated);
        if (head is null)
        {
            return allocated;
        }

        head.Operations = ErofsBufferOps.SkipWrite;

        // Balloon the buffer to EROFS_SUPER_OFFSET + sbi->sb_size.
        // 把缓冲气球扩张到 EROFS_SUPER_OFFSET + sbi->sb_size。
        var ballooned = manager.Balloon(head, (ulong)(ErofsLayoutConstants.SuperOffset + size));
        if (ballooned < 0)
        {
            manager.Drop(head, true);
            return ballooned;
        }

        // Map the block and require it to sit at tell position zero; otherwise fail with -EFAULT.
        // 映射该块并要求其位于位移零处；否则以 -EFAULT 失败。
        manager.MapBlock(head.Block);
        if (manager.Tell(head, false) != 0)
        {
            manager.Drop(head, true);
            return DefaultFault;
        }

        _superBlockHead = head;
        return ErofsPlannerStatus.Success;
    }

    /// <inheritdoc/>
    public int WriteSuperBlock(ErofsPlanContext context)
    {
        ValidateContext(context);
        if (_superBlockSize < ErofsSuperblock.SuperblockSize)
        {
            throw new InvalidOperationException(
                "The superblock size is unknown: reserve the superblock first, or pass an explicit extended-slot count.");
        }
        EnsureSizeCoversFeatures(_superBlockSize);

        var manager = ManagerOrThrow();
        var primaryDeviceBlocks = ResolvePrimaryDeviceBlocks();

        // The wide form is selected by the values, never by the declared feature.
        // 宽形由数值决定，绝不由已声明的特性决定。
        var wideRoot = (primaryDeviceBlocks > uint.MaxValue) || (context.RootNid > ushort.MaxValue);
        var sharedWord = wideRoot ? (ushort)(primaryDeviceBlocks >> 32) : (ushort)context.RootNid;
        var superblock = BuildSuperBlock(context, primaryDeviceBlocks, wideRoot);

        // Copy sbi->sb_size bytes of the struct into a block-sized zero buffer at EROFS_SUPER_OFFSET and write only
        // that prefix, so the rest of block 0 keeps whatever the device already holds.
        // 把结构体的 sbi->sb_size 字节复制进 EROFS_SUPER_OFFSET 处的块尺寸零缓冲，只写出该前缀，因此块 0 的其余部分
        // 保留设备原有内容。
        var body = new byte[_superBlockSize];
        superblock.WriteTo(body);

        // The shared word is the root nid until the block count or the root nid needs the wide form, then it becomes
        // the block-count high half. The declared 48bit feature does not decide the word on its own: an image that
        // declares 48bit while both values fit keeps the root nid here and leaves rootnid_8b zero. The shared
        // serializer picks the word from the feature flag, so the value is written explicitly here.
        // 共用字先是根 nid，仅当块数或根 nid 需要宽形时才替换为块计数高半。已声明的 48bit 特性本身不决定该字：声明了
        // 48bit 但两个值都装得下时，这里仍保留根 nid 并让 rootnid_8b 为零。共享序列化器按特性位选字，因此此处显式
        // 写出该值。
        BinaryPrimitives.WriteUInt16LittleEndian(body.AsSpan(RootNidFieldOffset), sharedWord);
        var buffer = new byte[ErofsLayoutConstants.SuperOffset + _superBlockSize];
        body.CopyTo(buffer, ErofsLayoutConstants.SuperOffset);

        // Write at the head's tell position, or at 0 when there is no head (incremental builds).
        // 写到缓冲头的位移处；没有头时（增量构建）写 0。
        var position = _superBlockHead is null ? 0UL : manager.Tell(_superBlockHead, false);
        if (position != 0)
        {
            return DefaultFault;
        }

        var written = ErofsPlannerImageIo.Write(_image, position, buffer);

        // Drop the superblock head even when the write failed, so the buffer never stays attached.
        // 即使写入失败也丢弃超级块头，因此该缓冲绝不保持附着。
        if (_superBlockHead is not null)
        {
            manager.Drop(_superBlockHead, false);
            _superBlockHead = null;
        }

        if (written < 0)
        {
            return written;
        }

        // Compute the checksum only when the compat word advertises it.
        // 只在 compat 字声明校验和时才计算校验和。
        return WriteSuperBlockChecksum();
    }

    /// <inheritdoc/>
    public int WriteDeviceTable(ErofsPlanContext context)
    {
        ValidateContext(context);
        var primaryDeviceBlocks = ResolvePrimaryDeviceBlocks();
        var reserved = _deviceTable.Reserve(_settings.Devices);
        if (reserved < 0)
        {
            return reserved;
        }

        var deviceTableDeclared = (ResolveFeatureIncompat() & ErofsSuperblock.IncompatDeviceTable) != 0;
        return _deviceTable.Write(primaryDeviceBlocks, deviceTableDeclared);
    }

    /// <summary>Reserves the extra-device table ahead of the tree.
    /// <para>在遍历树之前预留额外设备表。</para></summary>
    /// <param name="context">Planning context of this image. <para>本镜像的规划上下文。</para></param>
    /// <returns>Zero on success, or a negative <see cref="ErofsPlannerStatus"/> value.
    /// <para>成功为 0，否则为负的 <see cref="ErofsPlannerStatus"/> 值。</para></returns>
    /// <remarks>
    /// <para><see cref="WriteDeviceTable"/> reserves the table itself when the driver never did, which puts its block
    /// behind every data block instead of behind the superblock. A build that must fix the table's position calls this
    /// method ahead of the tree; the interface has no separate reserve step, which is why the phase is exposed
    /// here.</para>
    /// <para>若驱动从未预留，<see cref="WriteDeviceTable"/> 会自行预留该表，这会把它的块排到所有数据块之后而不是超级块
    /// 之后。需要固定该表位置的构建应在遍历树之前调用本方法；该接口没有独立的预留步骤，因此该阶段在此暴露。</para>
    /// </remarks>
    public int ReserveDeviceTable(ErofsPlanContext context)
    {
        ValidateContext(context);
        return _deviceTable.Reserve(_settings.Devices);
    }

    /// <summary>Fills the superblock structure for the current planning state.
    /// <para>为当前规划状态填充超级块结构。</para></summary>
    /// <param name="context">Planning context supplying the geometry and the counters.
    /// <para>提供块几何与各计数的规划上下文。</para></param>
    /// <param name="primaryDeviceBlocks">Block count of the primary device (<c>sbi-&gt;primarydevice_blocks</c>).
    /// <para>主设备的块数（<c>sbi-&gt;primarydevice_blocks</c>）。</para></param>
    /// <param name="wideRoot">Whether the root nid needs the 64-bit field, which is what decides the meaning of the
    /// word <c>s_root_nid</c> and <c>s_blocks_hi</c> share. <para>根 nid 是否需要 64 位字段，正是它决定
    /// <c>s_root_nid</c> 与 <c>s_blocks_hi</c> 共用字的含义。</para></param>
    /// <returns>The superblock structure ready to be serialized.
    /// <para>可供序列化的超级块结构。</para></returns>
    private ErofsSuperblock BuildSuperBlock(ErofsPlanContext context, ulong primaryDeviceBlocks, bool wideRoot)
    {
        var rootNid = context.RootNid;
        var featureIncompat = ResolveFeatureIncompat();
        var hasCompressionConfigs = (featureIncompat & ErofsSuperblock.IncompatCompressCfgs) != 0;

        // The wide root nid and the block-count high half are stored together only when one of the two fields would
        // overflow: `if (blocks > UINT32_MAX || root_nid > UINT16_MAX)`. A 16-bit root nid therefore leaves
        // rootnid_8b zero.
        // 宽根 nid 与块计数高半只在这两个字段之一会溢出时一起存储：
        // `if (blocks > UINT32_MAX || root_nid > UINT16_MAX)`。因此 16 位的根 nid 会让 rootnid_8b 保持为零。
        // The word shared by s_root_nid and s_blocks_hi is written explicitly in WriteSuperBlock, because the shared
        // serializer chooses it from the feature flag instead.
        // s_root_nid 与 s_blocks_hi 的共用字由 WriteSuperBlock 显式写入，因为共享序列化器改按特性位选择它。

        var uuid = new byte[UuidSize];
        CopyPadded(_settings.Uuid.Span, uuid);
        var volumeName = new byte[VolumeNameSize];
        CopyPadded(_settings.VolumeName.Span, volumeName);

        return new ErofsSuperblock
        {
            // `.magic`, `.blkszbits`, `.rb.rootnid_2b` and `.sb_extslots`.
            // `.magic`、`.blkszbits`、`.rb.rootnid_2b` 与 `.sb_extslots`。
            BlockSizeBits = (byte)context.BlockBits,
            SbExtSlots = (byte)((_superBlockSize - ErofsSuperblock.SuperblockSize) / ErofsSuperblock.ExtSlotSize),
            RootNid = (ushort)rootNid,
            BlocksHi = wideRoot ? (ushort)(primaryDeviceBlocks >> 32) : (ushort)0,

            // `.feature_compat` is written with the checksum bit masked out; the checksum step sets it again.
            // `.feature_compat` 写出时屏蔽校验和位；计算校验和时再置回。
            FeatureCompat = _settings.FeatureCompat & ~ErofsSuperblock.CompatSbChecksum,

            // `.inos`, `.epoch`, `.fixed_nsec` and `.blocks_lo`.
            // `.inos`、`.epoch`、`.fixed_nsec` 与 `.blocks_lo`。
            Inos = context.InodeSerial,
            BuildTime = context.Epoch,
            BuildTimeNsec = _settings.FixedNanoseconds,
            Blocks = (uint)primaryDeviceBlocks,

            // `.meta_blkaddr` (an s32, so an unfixed address reads back as 0xFFFFFFFF) and `.xattr_blkaddr`.
            // `.meta_blkaddr`（s32，因此尚未定址时读回 0xFFFFFFFF）与 `.xattr_blkaddr`。
            MetaBlkAddr = unchecked((uint)context.MetaBlockAddress),
            XattrBlkAddr = _settings.XattrBlockAddress,

            // `.uuid` and `.volume_name`.
            // `.uuid` 与 `.volume_name`。
            Uuid = uuid,
            VolumeName = string.Empty,
            VolumeNameBytes = volumeName,

            // `.feature_incompat` and the `.u1` union, which carries the compressor bitmap only when compilation
            // configuration records follow the superblock.
            // `.feature_incompat` 与 `.u1` 联合体；只有当超级块后跟随压缩配置记录时后者才承载压缩器位图。
            FeatureIncompat = featureIncompat,
            AvailableComprAlgs = hasCompressionConfigs ? _settings.AvailableComprAlgorithms : _settings.Lz4MaxDistance,

            // `.extra_devices`, `.devt_slotoff`, `.dirblkbits`, `.xattr_prefix_count`, `.xattr_prefix_start`,
            // `.packed_nid`, `.ishare_xattr_prefix_id` (masked to its low seven bits) and `.build_time`.
            // `.extra_devices`、`.devt_slotoff`、`.dirblkbits`、`.xattr_prefix_count`、`.xattr_prefix_start`、
            // `.packed_nid`、`.ishare_xattr_prefix_id`（截取低 7 位）与 `.build_time`。
            ExtraDevices = (ushort)_deviceTable.ExtraDevices,
            DevtSlotoff = _deviceTable.SlotOffset,
            DirBlkBits = _settings.DirectoryBlockBits,
            XattrPrefixCount = _settings.XattrPrefixCount,
            XattrPrefixStart = _settings.XattrPrefixStart,
            PackedNid = _settings.PackedNid,
            IshareXattrPrefixId = (byte)(_settings.IshareXattrPrefixId & LongPrefixMask),
            BuildTime32 = context.BuildTime,

            // `.rootnid_8b` and `.metabox_nid`, stored only when the wide-root and metabox fields are present.
            // `.rootnid_8b` 与 `.metabox_nid`，仅在宽根与 metabox 字段存在时存储。
            RootNid8b = wideRoot ? rootNid : 0,
            MetaBoxNid = _settings.MetaboxNid,
        };
    }

    /// <summary>Returns the incompat word this build publishes, with the device-table bit of a reserved table OR-ed in.
    /// <para>返回本次构建发布的不兼容字，并或上已预留设备表的设备表位。</para></summary>
    /// <returns>The effective <c>s_feature_incompat</c> value. <para>生效的 <c>s_feature_incompat</c> 值。</para></returns>
    private uint ResolveFeatureIncompat()
    {
        var featureIncompat = _settings.FeatureIncompat;
        if (_deviceTable.Reserved)
        {
            featureIncompat |= ErofsSuperblock.IncompatDeviceTable;
        }

        return featureIncompat;
    }

    /// <summary>Resolves <c>sbi-&gt;sb_size</c> from the slot count and the metabox feature.
    /// <para>按槽数与 metabox 特性解析 <c>sbi-&gt;sb_size</c>。</para></summary>
    /// <returns>The superblock size in bytes, a multiple of 16. <para>超级块字节尺寸，为 16 的倍数。</para></returns>
    private int ResolveSuperBlockSize()
    {
        if (_settings.SuperBlockExtSlotCount is { } slots)
        {
            return SuperBlockSizeOf(slots);
        }

        var size = ErofsSuperblock.SuperblockSize;
        if (HasMetabox && (size <= MetaboxNidOffset))
        {
            size = MetaboxNidOffset + 8;
        }

        return (int)ErofsPlannerMath.RoundUpMultiple((ulong)size, ErofsSuperblock.ExtSlotSize);
    }

    /// <summary>Rejects a superblock size that cannot carry a field the declared features require.
    /// <para>拒绝无法容纳已声明特性所需字段的超级块尺寸。</para></summary>
    /// <param name="superBlockSize">Size the reservation would publish. <para>预留将发布的尺寸。</para></param>
    /// <exception cref="InvalidOperationException">Thrown when the metabox feature is declared but the size stops before
    /// <c>s_metabox_nid</c>; that feature requires the superblock to grow to the first extended slot.
    /// <para>声明了 metabox 特性但尺寸止于 <c>s_metabox_nid</c> 之前时抛出；该特性要求超级块长到首个扩展槽。</para></exception>
    private void EnsureSizeCoversFeatures(int superBlockSize)
    {
        if (HasMetabox && (superBlockSize < MetaboxNidOffset + 8))
        {
            throw new InvalidOperationException(
                $"The metabox feature needs s_metabox_nid inside the first extended slot, but the superblock size is {superBlockSize} bytes.");
        }
    }

    /// <summary>Converts a published extended-slot count into the superblock size it covers.
    /// <para>把发布的扩展槽数量换算成它覆盖的超级块尺寸。</para></summary>
    /// <param name="slots">Extended slots following the 128-byte base block.
    /// <para>128 字节基础块之后的扩展槽数量。</para></param>
    /// <returns>The size in bytes. <para>字节尺寸。</para></returns>
    private static int SuperBlockSizeOf(byte slots)
        => ErofsSuperblock.SuperblockSize + (slots * ErofsSuperblock.ExtSlotSize);

    /// <summary>Whether the image declares the metabox feature, which is what makes the superblock grow past its base
    /// block. <para>镜像是否声明 metabox 特性，正是该特性让超级块越过基础块生长。</para></summary>
    private bool HasMetabox => (_settings.FeatureIncompat & ErofsSuperblock.IncompatMetabox) != 0;

    /// <summary>Resolves <c>sbi-&gt;primarydevice_blocks</c>, deriving it from the buffer manager when the caller did not
    /// supply it. <para>解析 <c>sbi-&gt;primarydevice_blocks</c>；调用方未提供时从缓冲管理器推导。</para></summary>
    /// <returns>The block count of the primary device, cached for the later superblock write.
    /// <para>主设备的块数，为随后的超级块写出缓存。</para></returns>
    private ulong ResolvePrimaryDeviceBlocks()
    {
        if (_primaryDeviceBlocks is { } cached)
        {
            return cached;
        }

        ulong blocks;
        if (_settings.PrimaryDeviceBlocks is { } provided)
        {
            blocks = provided;
        }
        else
        {
            // Derive it as roundup(the final block count, fsalignblks).
            // 按 roundup(最终块数, fsalignblks) 推导。
            var tail = ManagerOrThrow().MapBlock(null);
            var alignment = _settings.FileSystemAlignBlocks < 1 ? 1u : _settings.FileSystemAlignBlocks;
            blocks = ErofsPlannerMath.RoundUpMultiple(tail, alignment);
        }

        _primaryDeviceBlocks = blocks;
        return blocks;
    }

    /// <summary>Sets the checksum feature bit and stores the CRC32c of <c>[1024, blksz)</c>.
    /// <para>置位校验和特性位并存储 <c>[1024, blksz)</c> 的 CRC32c。</para></summary>
    /// <returns><see cref="ErofsPlannerStatus.Success"/>, or a negative status when the window cannot be read, is not an
    /// EROFS superblock, or cannot be written back. <para>成功为 <see cref="ErofsPlannerStatus.Success"/>；窗口无法读取、
    /// 不是 EROFS 超级块或无法写回时为负状态。</para></returns>
    private int WriteSuperBlockChecksum()
    {
        if ((_settings.FeatureCompat & ErofsSuperblock.CompatSbChecksum) == 0)
        {
            return ErofsPlannerStatus.Success;
        }

        // The first 1024 bytes are skipped so that boot sectors and other oddities can live there; when the block
        // itself is no wider than that offset the whole block size is used.
        // 跳过前 1024 字节，以便那里可以安放引导扇区等异物；块本身不比该偏移更宽时使用整个块尺寸。
        var blockSize = _context.BlockSize;
        var length = blockSize > ErofsLayoutConstants.SuperOffset
            ? blockSize - ErofsLayoutConstants.SuperOffset
            : blockSize;
        var region = new byte[length];
        var read = ErofsPlannerImageIo.Read(_image, ErofsLayoutConstants.SuperOffset, region);
        if (read < 0)
        {
            return read;
        }

        if (BinaryPrimitives.ReadUInt32LittleEndian(region.AsSpan(RegionMagicOffset)) != ErofsSuperblock.Magic)
        {
            return DefaultFault;
        }

        // The checksum feature is turned on before hashing, so the bit is part of the hashed bytes.
        // 先打开校验和特性再求哈希，因此该位参与被哈希的字节。
        var featureCompat = BinaryPrimitives.ReadUInt32LittleEndian(region.AsSpan(RegionCompatOffset))
            | ErofsSuperblock.CompatSbChecksum;
        BinaryPrimitives.WriteUInt32LittleEndian(region.AsSpan(RegionCompatOffset), featureCompat);

        // The CRC uses the crc32c_le convention whose register seed is ~0.
        // CRC 采用寄存器初值为 ~0 的 crc32c_le 约定。
        var crc = Crc32c.Compute(region, Crc32c.InitialSeed);
        BinaryPrimitives.WriteUInt32LittleEndian(region.AsSpan(RegionChecksumOffset), crc);

        return ErofsPlannerImageIo.Write(_image, ErofsLayoutConstants.SuperOffset, region);
    }

    /// <summary>Copies bytes into a fixed on-disk field, truncating an over-long value and zero-filling the rest.
    /// <para>把字节复制进固定盘上字段，过长值被截断，其余补零。</para></summary>
    /// <param name="source">Value to copy. <para>待复制的值。</para></param>
    /// <param name="destination">Field to fill; already zero. <para>待填充的字段；已为零。</para></param>
    private static void CopyPadded(ReadOnlySpan<byte> source, Span<byte> destination)
    {
        if (source.Length >= destination.Length)
        {
            source[..destination.Length].CopyTo(destination);
            return;
        }

        source.CopyTo(destination);
    }

    /// <summary>Ensures a method was handed the context this planner was created for.
    /// <para>确保方法收到的是创建本规划器时的那个上下文。</para></summary>
    /// <param name="context">Context passed by the driver. <para>驱动传入的上下文。</para></param>
    /// <exception cref="ArgumentNullException">Thrown when <paramref name="context"/> is <see langword="null"/>.
    /// <para><paramref name="context"/> 为 <see langword="null"/> 时抛出。</para></exception>
    /// <exception cref="InvalidOperationException">Thrown when a different context is passed.
    /// <para>传入了另一个上下文时抛出。</para></exception>
    private void ValidateContext(ErofsPlanContext context)
    {
        ArgumentNullException.ThrowIfNull(context);
        if (!ReferenceEquals(context, _context))
        {
            throw new InvalidOperationException(
                "A superblock planner serves exactly one planning context; create one instance per image.");
        }
    }

    /// <summary>Returns the buffer manager of this image. <para>返回本镜像的缓冲管理器。</para></summary>
    /// <returns>The manager the context owns. <para>上下文拥有的管理器。</para></returns>
    /// <exception cref="InvalidOperationException">Thrown when the context has no manager yet.
    /// <para>上下文尚无管理器时抛出。</para></exception>
    private ErofsBufferManager ManagerOrThrow()
        => _context.Manager
            ?? throw new InvalidOperationException(
                "The final block geometry is unknown: create the buffer manager before planning the superblock.");
}