namespace UotanStudio.FileSystem.Erofs.Planner;

internal sealed class ErofsPlanContext
{
    private readonly int _blockBits;

    /// <summary>Creates the planning state for one image.
    /// <para>为单个镜像创建规划状态。</para></summary>
    /// <param name="blockBits">Block size as a bit shift.
    /// <para>以位移表示的块大小。</para></param>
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

    internal int BlockBits => _blockBits;

    internal int BlockSize => 1 << _blockBits;

    internal IErofsPlannerDevice? Device { get; }

    internal ErofsBufferManager? Manager { get; set; }

    internal int MetaBlockAddress { get; set; } = -1;

    internal uint MetadataZoneStartBlock { get; set; }

    internal bool HasMetazone { get; set; }

    internal bool HasMetadataBox { get; set; }

    internal bool Has48Bit { get; private set; }

    internal ulong RootNid { get; set; }

    internal ulong Epoch { get; set; }

    internal ulong InodeSerial { get; set; }

    internal uint BuildTime { get; set; }

    /// <summary>Byte position of a block address.
    /// <para>块地址对应的字节位置。</para></summary>
    /// <param name="blockAddress">Block address to convert. <para>待转换的块地址。</para></param>
    /// <returns>The block's first byte offset. <para>该块的首字节偏移。</para></returns>
    internal ulong Position(ulong blockAddress) => blockAddress << _blockBits;

    /// <summary>Offset of a byte position inside its block.
    /// <para>字节位置在其块内的偏移。</para></summary>
    /// <param name="position">Absolute byte position. <para>绝对字节位置。</para></param>
    /// <returns>The in-block offset. <para>块内偏移。</para></returns>
    internal ulong BlockOffset(ulong position) => position & (ulong)(BlockSize - 1);

    /// <summary>Block address holding a byte position.
    /// <para>包含该字节位置的块地址。</para></summary>
    /// <param name="position">Absolute byte position. <para>绝对字节位置。</para></param>
    /// <returns>The block address. <para>块地址。</para></returns>
    internal ulong BlockNumber(ulong position) => position >> _blockBits;

    /// <summary>Number of blocks needed for a byte length.
    /// <para>一个字节长度所需的块数。</para></summary>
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
        BuildTime = unchecked((uint)Epoch);
        var excess = (long)BuildTime - uint.MaxValue;
        Epoch = (ulong)(excess > 0 ? excess : 0);
        BuildTime = unchecked(BuildTime - (uint)Epoch);
        Has48Bit = true;
    }
}