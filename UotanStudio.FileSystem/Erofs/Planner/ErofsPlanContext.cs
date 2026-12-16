namespace UotanStudio.FileSystem.Erofs.Planner;

/// <summary>
/// Mutable planning state for one image: the subset of <c>struct erofs_sb_info</c> that the buffer manager,
/// the nid assignment and the flush path read or write, plus the block geometry helpers that take <c>sbi</c>.
/// A context is created before any block is allocated and owns at most one
/// <see cref="ErofsBufferManager"/>.
/// <para>单个镜像的可变规划状态：<c>struct erofs_sb_info</c> 中被缓冲管理器、nid 分配与刷出路径
/// 读取或写入的子集，外加以 <c>sbi</c> 为参数的块几何助手。上下文在任何块分配之前创建，最多拥有一个
/// <see cref="ErofsBufferManager"/>。</para>
/// </summary>
internal sealed class ErofsPlanContext
{
    private readonly int _blockBits;

    /// <summary>Creates the planning state for one image.
    /// <para>为单个镜像创建规划状态。</para></summary>
    /// <param name="blockBits">Block size as a bit shift, mirroring <c>sbi->blkszbits</c>.
    /// <para>以位移表示的块大小，对应 <c>sbi->blkszbits</c>。</para></param>
    /// <param name="device">Sink the flush path pads through, or <see langword="null"/> for a dry run that
    /// plans blocks without touching the image. <para>刷出路径用于填充的出口；为 <see langword="null"/> 时
    /// 表示只规划块而不触碰镜像的试运行。</para></param>
    /// <exception cref="ArgumentOutOfRangeException">Thrown when <paramref name="blockBits"/> is outside the
    /// sizes the format defines. <para><paramref name="blockBits"/> 超出格式定义的大小时抛出。</para></exception>
    internal ErofsPlanContext(int blockBits, IErofsPlannerDevice? device)
    {
        if (blockBits < ErofsLayoutConstants.MinBlockBits || blockBits > ErofsLayoutConstants.MaxBlockBits)
        {
            throw new ArgumentOutOfRangeException(nameof(blockBits), blockBits,
                "The EROFS block size must be between 512 and 4096 bytes.");
        }

        _blockBits = blockBits;
        Device = device;
    }

    /// <summary>Block size as a bit shift (<c>sbi->blkszbits</c>).
    /// <para>以位移表示的块大小（<c>sbi->blkszbits</c>）。</para></summary>
    internal int BlockBits => _blockBits;

    /// <summary>Block size in bytes (<c>erofs_blksiz(sbi)</c>).
    /// <para>以字节计的块大小（<c>erofs_blksiz(sbi)</c>）。</para></summary>
    internal int BlockSize => 1 << _blockBits;

    /// <summary>Sink that receives block padding (<c>sbi->bdev</c>), or <see langword="null"/> to plan only.
    /// <para>接收块填充的出口（<c>sbi->bdev</c>）；为 <see langword="null"/> 时只做规划。</para></summary>
    internal IErofsPlannerDevice? Device { get; }

    /// <summary>The buffer manager that owns this context's blocks (<c>sbi->bmgr</c>), once created.
    /// <para>拥有本上下文各块的缓冲管理器（<c>sbi->bmgr</c>），创建后可用。</para></summary>
    internal ErofsBufferManager? Manager { get; set; }

    /// <summary>First block of the metadata area (<c>sbi->meta_blkaddr</c>); <c>-1</c> until the root inode
    /// position decides it. <para>元数据区的首个块（<c>sbi->meta_blkaddr</c>）；在根 inode 位置决定之前为
    /// <c>-1</c>。</para></summary>
    internal int MetaBlockAddress { get; set; } = -1;

    /// <summary>First block of the metadata zone (<c>sbi->metazone_startblk</c>).
    /// <para>元数据区的首个块（<c>sbi->metazone_startblk</c>）。</para></summary>
    internal uint MetadataZoneStartBlock { get; set; }

    /// <summary>Whether a metadata zone buffer manager exists (<c>sbi-&gt;m2gr</c> non-null), which is what
    /// the nid guard and the metazone flush test. It is independent of <see cref="HasMetadataBox"/>: <c>--MZ=i</c>
    /// creates a zone without a box. <para>是否存在元数据区缓冲管理器（<c>sbi-&gt;m2gr</c> 非空），nid 守卫与
    /// 元数据区刷出都以它为准。它与 <see cref="HasMetadataBox"/> 相互独立：<c>--MZ=i</c> 会创建元数据区而没有
    /// 元数据盒。</para></summary>
    internal bool HasMetazone { get; set; }

    /// <summary>Whether inode metadata goes through a metadata box (<c>sbi-&gt;m2gr</c> non-null).
    /// <para>inode 元数据是否经元数据盒（<c>sbi-&gt;m2gr</c> 非空）。</para></summary>
    internal bool HasMetadataBox { get; set; }

    /// <summary>Whether the image uses the 48-bit layout (<c>erofs_sb_has_48bit(sbi)</c>).
    /// <para>镜像是否使用 48 位布局（<c>erofs_sb_has_48bit(sbi)</c>）。</para></summary>
    internal bool Has48Bit { get; private set; }

    /// <summary>Nid of the root directory (<c>sbi->root_nid</c>).
    /// <para>根目录的 nid（<c>sbi->root_nid</c>）。</para></summary>
    internal ulong RootNid { get; set; }

    /// <summary>Timestamp base of compact inodes (<c>sbi->epoch</c>).
    /// <para>紧凑 inode 的时间戳基准（<c>sbi->epoch</c>）。</para></summary>
    internal ulong Epoch { get; set; }

    /// <summary>Number of inode serial numbers handed out so far (<c>sbi->inos</c>); the next inode takes
    /// <c>++InodeSerial</c>. <para>已发放的 inode 序号数（<c>sbi->inos</c>）；下一个 inode 取
    /// <c>++InodeSerial</c>。</para></summary>
    internal ulong InodeSerial { get; set; }

    /// <summary>Image build timestamp stored in the superblock (<c>sbi->build_time</c>).
    /// <para>写入超级块的镜像构建时间（<c>sbi->build_time</c>）。</para></summary>
    internal uint BuildTime { get; set; }

    /// <summary>Byte position of a block address (<c>erofs_pos(sbi, nr)</c>).
    /// <para>块地址对应的字节位置（<c>erofs_pos(sbi, nr)</c>）。</para></summary>
    /// <param name="blockAddress">Block address to convert. <para>待转换的块地址。</para></param>
    /// <returns>The block's first byte offset. <para>该块的首字节偏移。</para></returns>
    internal ulong Position(ulong blockAddress) => blockAddress << _blockBits;

    /// <summary>Offset of a byte position inside its block (<c>erofs_blkoff(sbi, pos)</c>).
    /// <para>字节位置在其块内的偏移（<c>erofs_blkoff(sbi, pos)</c>）。</para></summary>
    /// <param name="position">Absolute byte position. <para>绝对字节位置。</para></param>
    /// <returns>The in-block offset. <para>块内偏移。</para></returns>
    internal ulong BlockOffset(ulong position) => position & (ulong)(BlockSize - 1);

    /// <summary>Block address holding a byte position (<c>erofs_blknr(sbi, pos)</c>).
    /// <para>包含该字节位置的块地址（<c>erofs_blknr(sbi, pos)</c>）。</para></summary>
    /// <param name="position">Absolute byte position. <para>绝对字节位置。</para></param>
    /// <returns>The block address. <para>块地址。</para></returns>
    internal ulong BlockNumber(ulong position) => position >> _blockBits;

    /// <summary>Number of blocks needed for a byte length (<c>BLK_ROUND_UP(sbi, addr)</c>).
    /// <para>一个字节长度所需的块数（<c>BLK_ROUND_UP(sbi, addr)</c>）。</para></summary>
    /// <param name="length">Byte length to round up. <para>待向上取整的字节长度。</para></param>
    /// <returns>The block count. <para>块数。</para></returns>
    internal ulong BlockRoundUp(ulong length) => (length + (ulong)(BlockSize - 1)) >> _blockBits;

    /// <summary>
    /// Switches the image to the 48-bit layout and rebases the compact-inode timestamp: the truncated epoch
    /// becomes the build time, the epoch is recomputed as the excess over <see cref="uint.MaxValue"/> and then
    /// subtracted again.
    /// <para>把镜像切换到 48 位布局并重定紧凑 inode 的时间戳：截断后的 epoch 成为构建时间，
    /// epoch 重新按超出 <see cref="uint.MaxValue"/> 的部分计算后再减回去。</para>
    /// </summary>
    internal void PromoteTo48Bit()
    {
        // Arithmetic: build_time = epoch; epoch = max(0, build_time - UINT32_MAX); build_time -= epoch.
        // 算术：build_time = epoch；epoch = max(0, build_time - UINT32_MAX)；build_time -= epoch。
        BuildTime = unchecked((uint)Epoch);
        var excess = (long)BuildTime - uint.MaxValue;
        Epoch = (ulong)(excess > 0 ? excess : 0);
        BuildTime = unchecked(BuildTime - (uint)Epoch);
        Has48Bit = true;
    }
}