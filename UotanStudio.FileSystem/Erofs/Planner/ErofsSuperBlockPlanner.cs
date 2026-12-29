using System.Buffers.Binary;
using UotanStudio.FileSystem.Erofs.Models;
using UotanStudio.Hash.Crc32c;

namespace UotanStudio.FileSystem.Erofs.Planner;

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

internal sealed class ErofsSuperBlockPlanSettings
{
    internal static ErofsSuperBlockPlanSettings UpstreamDefault { get; } = new();

    internal uint FeatureCompat { get; set; } = ErofsSuperblock.CompatSbChecksum | ErofsSuperblock.CompatMtime;

    internal uint FeatureIncompat { get; set; }

    internal ReadOnlyMemory<byte> Uuid { get; init; }

    internal ReadOnlyMemory<byte> VolumeName { get; init; }

    internal uint FixedNanoseconds { get; init; }

    internal uint XattrBlockAddress { get; set; }

    internal byte XattrPrefixCount { get; set; }

    internal uint XattrPrefixStart { get; set; }

    internal ulong PackedNid { get; set; }

    internal byte IshareXattrPrefixId { get; set; }

    internal ushort AvailableComprAlgorithms { get; init; }

    internal ushort Lz4MaxDistance { get; init; }

    internal byte DirectoryBlockBits { get; init; }

    internal ulong MetaboxNid { get; set; }

    internal IReadOnlyList<ErofsDeviceTableSlot> Devices { get; init; } = [];

    internal ulong? PrimaryDeviceBlocks { get; init; }

    internal uint FileSystemAlignBlocks { get; init; } = 1;

    internal byte? SuperBlockExtSlotCount { get; init; }
}

internal sealed class ErofsSuperBlockPlanner : IErofsSuperBlockPlanner
{
    private const int DefaultFault = -14;

    private const int RegionMagicOffset = 0;

    private const int RegionChecksumOffset = 4;

    private const int RegionCompatOffset = 8;

    private const int MetaboxNidOffset = 128;

    private const int RootNidFieldOffset = 14;

    private const int UuidSize = 16;

    private const int VolumeNameSize = 16;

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

        if (_settings.SuperBlockExtSlotCount is { } slots)
        {
            _superBlockSize = SuperBlockSizeOf(slots);
        }
    }

    internal int SuperBlockSize => _superBlockSize;

    internal ErofsBufferHead? SuperBlockHead => _superBlockHead;

    internal ulong PrimaryDeviceBlocks => ResolvePrimaryDeviceBlocks();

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

        var head = manager.Allocate(ErofsBufferType.Meta, 0, 0, out var allocated);
        if (head is null)
        {
            return allocated;
        }

        head.Operations = ErofsBufferOps.SkipWrite;

        var ballooned = manager.Balloon(head, (ulong)(ErofsLayoutConstants.SuperOffset + size));
        if (ballooned < 0)
        {
            manager.Drop(head, true);
            return ballooned;
        }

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

        var wideRoot = (primaryDeviceBlocks > uint.MaxValue) || (context.RootNid > ushort.MaxValue);
        var sharedWord = wideRoot ? (ushort)(primaryDeviceBlocks >> 32) : (ushort)context.RootNid;
        var superblock = BuildSuperBlock(context, primaryDeviceBlocks, wideRoot);

        var body = new byte[_superBlockSize];
        superblock.WriteTo(body);

        BinaryPrimitives.WriteUInt16LittleEndian(body.AsSpan(RootNidFieldOffset), sharedWord);
        var buffer = new byte[ErofsLayoutConstants.SuperOffset + _superBlockSize];
        body.CopyTo(buffer, ErofsLayoutConstants.SuperOffset);

        var position = _superBlockHead is null ? 0UL : manager.Tell(_superBlockHead, false);
        if (position != 0)
        {
            return DefaultFault;
        }

        var written = ErofsPlannerImageIo.Write(_image, position, buffer);

        if (_superBlockHead is not null)
        {
            manager.Drop(_superBlockHead, false);
            _superBlockHead = null;
        }

        if (written < 0)
        {
            return written;
        }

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


        var uuid = new byte[UuidSize];
        CopyPadded(_settings.Uuid.Span, uuid);
        var volumeName = new byte[VolumeNameSize];
        CopyPadded(_settings.VolumeName.Span, volumeName);

        return new ErofsSuperblock
        {
            BlockSizeBits = (byte)context.BlockBits,
            SbExtSlots = (byte)((_superBlockSize - ErofsSuperblock.SuperblockSize) / ErofsSuperblock.ExtSlotSize),
            RootNid = (ushort)rootNid,
            BlocksHi = wideRoot ? (ushort)(primaryDeviceBlocks >> 32) : (ushort)0,

            FeatureCompat = _settings.FeatureCompat & ~ErofsSuperblock.CompatSbChecksum,

            Inos = context.InodeSerial,
            BuildTime = context.Epoch,
            BuildTimeNsec = _settings.FixedNanoseconds,
            Blocks = (uint)primaryDeviceBlocks,

            MetaBlkAddr = unchecked((uint)context.MetaBlockAddress),
            XattrBlkAddr = _settings.XattrBlockAddress,

            Uuid = uuid,
            VolumeName = string.Empty,
            VolumeNameBytes = volumeName,

            FeatureIncompat = featureIncompat,
            AvailableComprAlgs = hasCompressionConfigs ? _settings.AvailableComprAlgorithms : _settings.Lz4MaxDistance,

            ExtraDevices = (ushort)_deviceTable.ExtraDevices,
            DevtSlotoff = _deviceTable.SlotOffset,
            DirBlkBits = _settings.DirectoryBlockBits,
            XattrPrefixCount = _settings.XattrPrefixCount,
            XattrPrefixStart = _settings.XattrPrefixStart,
            PackedNid = _settings.PackedNid,
            IshareXattrPrefixId = (byte)(_settings.IshareXattrPrefixId & LongPrefixMask),
            BuildTime32 = context.BuildTime,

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

        var featureCompat = BinaryPrimitives.ReadUInt32LittleEndian(region.AsSpan(RegionCompatOffset))
            | ErofsSuperblock.CompatSbChecksum;
        BinaryPrimitives.WriteUInt32LittleEndian(region.AsSpan(RegionCompatOffset), featureCompat);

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