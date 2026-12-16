namespace UotanStudio.Compress.Processor.Lz4;

/// <summary>Maximum size of the blocks of an LZ4 frame (LZ4F_blockSizeID_t).</summary>
public enum LZ4FrameBlockSize
{
    /// <summary>Default : 64 KB.</summary>
    Default = 0,

    /// <summary>64 KB</summary>
    Max64KB = 4,

    /// <summary>256 KB</summary>
    Max256KB = 5,

    /// <summary>1 MB</summary>
    Max1MB = 6,

    /// <summary>4 MB</summary>
    Max4MB = 7,
}

/// <summary>
/// Options of LZ4 frame compression : fast compression, 64 KB linked blocks, no checksum, no content size.
/// </summary>
public sealed record LZ4FrameOptions
{
    /// <summary>Default options.</summary>
    public static LZ4FrameOptions Default { get; } = new();

    /// <summary>
    /// 0 or 1 : fast compression (default) ; negative values : fast compression with acceleration (-level + 1) ;
    /// 2 to 12 : high compression levels (see <see cref="LZ4Codec.CompressHC(ReadOnlySpan{byte}, Span{byte}, int, bool)"/>), larger values count as 12.
    /// </summary>
    public int CompressionLevel { get; init; }

    /// <summary>Maximum block size. Input smaller than the block size is compressed with smaller blocks.</summary>
    public LZ4FrameBlockSize BlockSize { get; init; } = LZ4FrameBlockSize.Default;

    /// <summary>
    /// false (default) : linked blocks, each block can reference the previous 64 KB of data (better ratio) ;
    /// true : independent blocks, which can be decoded separately.
    /// </summary>
    public bool IndependentBlocks { get; init; }

    /// <summary>Adds a 32-bit checksum (XXH32) of the decompressed content at the end of the frame.</summary>
    public bool ContentChecksum { get; init; }

    /// <summary>Adds a 32-bit checksum (XXH32) of the compressed data after each block.</summary>
    public bool BlockChecksum { get; init; }

    /// <summary>Stores the size of the decompressed content in the frame header (when the input is not empty).</summary>
    public bool ContentSize { get; init; }

    /// <summary>
    /// Dictionary ID stored in the frame header (0 : none), for readers to check they have the right dictionary.
    /// Informational : the dictionary used is <see cref="Dictionary"/>.
    /// </summary>
    public uint DictionaryId { get; init; }

    /// <summary>High compression levels 10 to 12 : favors decompression speed over compression ratio.</summary>
    public bool FavorDecompressionSpeed { get; init; }

    /// <summary>
    /// Dictionary the frame is compressed with (LZ4F_compressFrame_usingCDict()) : the decoder needs the same one. Its ID
    /// isn't written by itself : set <see cref="DictionaryId"/> to let readers check they have the right dictionary.
    /// Fast levels only (&lt; 2) for now.
    /// </summary>
    public LZ4Dictionary? Dictionary { get; init; }
}

/// <summary>Parameters of an LZ4 frame, read from its header (LZ4F_frameInfo_t).</summary>
/// <param name="HeaderSize">Size of the frame header, magic number included.</param>
/// <param name="BlockSize">Maximum block size.</param>
/// <param name="IndependentBlocks">Blocks are independent (otherwise linked).</param>
/// <param name="ContentChecksum">The frame ends with a checksum of its content.</param>
/// <param name="BlockChecksum">Each block is followed by a checksum.</param>
/// <param name="ContentSize">Size of the decompressed content, or null if not stored in the header.</param>
/// <param name="DictionaryId">Dictionary ID, or 0 if none.</param>
public sealed record LZ4FrameInfo(
    int HeaderSize,
    LZ4FrameBlockSize BlockSize,
    bool IndependentBlocks,
    bool ContentChecksum,
    bool BlockChecksum,
    ulong? ContentSize,
    uint DictionaryId);