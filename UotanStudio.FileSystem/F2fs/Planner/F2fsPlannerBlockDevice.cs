namespace UotanStudio.FileSystem.F2fs.Planner;

/// <summary>
/// Block-addressed view of a seekable image stream fixed at <c>F2FS_BLKSIZE</c> 4096-byte blocks, used for incremental metadata and data writes.
/// <para>固定为 4096 字节块的镜像流的块寻址视图，用于增量写入元数据与数据。</para>
/// </summary>
/// <remarks>
/// The planner expects a fresh, zero-filled image of <see cref="TotalBytes"/> bytes; the constructor normalizes the stream length with <see cref="System.IO.Stream.SetLength"/>.
/// Writes update the backing stream immediately so later stages (tree loading and post-load metadata rewrites) see prior writes through <see cref="ReadBlock"/>.
/// <para>规划器期望长度为 <see cref="TotalBytes"/> 的全零新镜像；构造函数用 <see cref="System.IO.Stream.SetLength"/> 归一化流长度。
/// 写入立即落到后备流，因此后续阶段（目录树装载与装载后元数据重写）可通过 <see cref="ReadBlock"/> 看到先前写入。</para>
/// </remarks>
internal sealed class F2fsPlannerBlockDevice
{
    private readonly Stream _stream;

    private readonly long _baseOffset;

    /// <summary>
    /// Wraps a writable, seekable stream, normalizing its length to <paramref name="imageBytes"/>.
    /// <para>包装可写可定位的流，并把长度归一化为 <paramref name="imageBytes"/>。</para>
    /// </summary>
    /// <param name="stream">Backing image stream. <para>后备镜像流。</para></param>
    /// <param name="imageBytes">Total image size in bytes. <para>镜像总字节数。</para></param>
    /// <param name="baseOffset">Byte offset in the stream where the image starts; the image occupies <c>[baseOffset, baseOffset + imageBytes)</c>.
    /// <para>镜像在流中的起始字节偏移；镜像占据 <c>[baseOffset, baseOffset + imageBytes)</c>。</para>
    /// </param>
    /// <exception cref="ArgumentException">The stream is not readable, writable and seekable. <para>流不可读、不可写或不可定位。</para></exception>
    internal F2fsPlannerBlockDevice(Stream stream, ulong imageBytes, long baseOffset = 0)
    {
        ArgumentNullException.ThrowIfNull(stream);
        ArgumentOutOfRangeException.ThrowIfNegative(baseOffset);
        if (!stream.CanRead || !stream.CanWrite || !stream.CanSeek)
        {
            throw new ArgumentException("F2FS planner image stream must be readable, writable and seekable.", nameof(stream));
        }

        _stream = stream;
        _baseOffset = baseOffset;
        TotalBytes = imageBytes;
        var requiredLength = checked(baseOffset + (long)imageBytes);
        if (_stream.Length < requiredLength)
        {
            _stream.SetLength(requiredLength);
        }
        else if (baseOffset == 0 && _stream.Length > requiredLength)
        {
            _stream.SetLength(requiredLength);
        }
    }

    /// <summary>Total image length in bytes. <para>镜像总字节数。</para></summary>
    internal ulong TotalBytes { get; }

    /// <summary>Byte offset in the backing stream where the image starts. <para>镜像在流中的起始字节偏移。</para></summary>
    internal long BaseOffset => _baseOffset;

    /// <summary>Number of complete 4096-byte blocks addressable in the image. <para>镜像中可寻址的完整 4096 字节块数。</para></summary>
    internal uint TotalBlocks => checked((uint)(TotalBytes / F2fsPlannerConstants.BlockSize));

    /// <summary>Backing stream. <para>后备流。</para></summary>
    internal Stream Stream => _stream;

    /// <summary>
    /// Reads one 4096-byte block into <paramref name="destination"/>.
    /// <para>读取一个 4096 字节块到 <paramref name="destination"/>。</para>
    /// </summary>
    /// <param name="blockAddress">Zero-based block address. <para>从零开始的块地址。</para></param>
    /// <param name="destination">Buffer of at least 4096 writable bytes. <para>至少 4096 可写字节的缓冲区。</para></param>
    internal void ReadBlock(uint blockAddress, Span<byte> destination)
    {
        ValidateBlock(blockAddress);
        if (destination.Length < F2fsPlannerConstants.BlockSize)
        {
            throw new ArgumentException("Block destination buffer is too small.", nameof(destination));
        }

        _stream.Seek(_baseOffset + (long)blockAddress * F2fsPlannerConstants.BlockSize, SeekOrigin.Begin);
        _stream.ReadExactly(destination[..F2fsPlannerConstants.BlockSize]);
    }

    /// <summary>
    /// Writes one 4096-byte block from <paramref name="source"/>.
    /// <para>从 <paramref name="source"/> 写入一个 4096 字节块。</para>
    /// </summary>
    /// <param name="blockAddress">Zero-based block address. <para>从零开始的块地址。</para></param>
    /// <param name="source">Buffer of at least 4096 readable bytes. <para>至少 4096 可读字节的缓冲区。</para></param>
    internal void WriteBlock(uint blockAddress, ReadOnlySpan<byte> source)
    {
        ValidateBlock(blockAddress);
        if (source.Length < F2fsPlannerConstants.BlockSize)
        {
            throw new ArgumentException("Block source buffer is too small.", nameof(source));
        }

        _stream.Seek(_baseOffset + (long)blockAddress * F2fsPlannerConstants.BlockSize, SeekOrigin.Begin);
        _stream.Write(source[..F2fsPlannerConstants.BlockSize]);
    }

    /// <summary>
    /// Writes <paramref name="blockCount"/> blocks of <paramref name="value"/> starting at <paramref name="startBlock"/>.
    /// <para>从 <paramref name="startBlock"/> 起写入 <paramref name="blockCount"/> 个填充为 <paramref name="value"/> 的块。</para>
    /// </summary>
    /// <param name="startBlock">First block address. <para>起始块地址。</para></param>
    /// <param name="blockCount">Number of blocks to fill. <para>要填充的块数。</para></param>
    /// <param name="value">Byte value written to every byte. <para>写入每个字节的值。</para></param>
    internal void FillBlocks(uint startBlock, uint blockCount, byte value = 0)
    {
        if (blockCount == 0)
        {
            return;
        }

        if ((ulong)startBlock + blockCount > TotalBlocks)
        {
            throw new ArgumentOutOfRangeException(nameof(blockCount), "Fill range exceeds the image.");
        }

        var buffer = new byte[F2fsPlannerConstants.BlockSize];
        if (value != 0)
        {
            buffer.AsSpan().Fill(value);
        }

        _stream.Seek(_baseOffset + (long)startBlock * F2fsPlannerConstants.BlockSize, SeekOrigin.Begin);
        for (var i = 0u; i < blockCount; i++)
        {
            _stream.Write(buffer);
        }
    }

    /// <summary>Flushes buffered writes to the backing stream. <para>把缓冲写入刷新到后备流。</para></summary>
    internal void Flush() => _stream.Flush();

    private void ValidateBlock(uint blockAddress)
    {
        if (blockAddress >= TotalBlocks)
        {
            throw new ArgumentOutOfRangeException(nameof(blockAddress), "Block address exceeds the image.");
        }
    }
}