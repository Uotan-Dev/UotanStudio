using System.Buffers.Binary;
using UotanStudio.Compress.Models.Definitions;
using UotanStudio.Compress.Processor.Lz4;
using UotanStudio.Compress.Processor.Lzop;
using UotanStudio.Compress.Processor.Zstd;

namespace UotanStudio.FileSystem.F2fs.Planner;

/// <summary>
/// Compression codec identifier carried by the planner; the numeric members map to the on-disk algorithm id
/// stored in compressed inodes.
/// <para>规划器使用的压缩编解码器标识；数值成员通过映射对应压缩 inode 中存储的磁盘算法 id。</para>
/// </summary>
internal enum F2fsSloadCompressionAlgorithm : byte
{
    Lz4 = 1,

    Lzo = 2,

    Zstd = 3,
}

/// <summary>
/// Compression inputs of the tree loader: algorithm, cluster size, minimum saving threshold, release marking and
/// extension filters.
/// <para>目录树加载器的压缩输入：算法、簇大小、最小节省阈值、释放标记与扩展名过滤器。</para>
/// </summary>
internal sealed class F2fsSloadCompressionOptions
{
    /// <summary>Enables cluster compression. <para>启用簇压缩。</para></summary>
    public bool Enabled { get; init; }

    /// <summary>Log2 blocks per compression cluster; valid values are 2 through 8, default 2.
    /// <para>每压缩簇的块数对数；有效值 2 到 8，默认 2。</para></summary>
    public int LogClusterSize { get; init; } = 2;

    /// <summary>Compression algorithm; default LZ4. <para>压缩算法；默认 LZ4。</para></summary>
    public F2fsSloadCompressionAlgorithm Algorithm { get; init; } = F2fsSloadCompressionAlgorithm.Lz4;

    /// <summary>Minimum blocks a cluster must save; default 1. <para>每簇至少节省的块数；默认 1。</para></summary>
    public int MinBlocks { get; init; } = 1;

    /// <summary>Marks compressed files as released: no padding blocks and no extra block accounting.
    /// <para>把压缩文件标为已释放：不写填充块，也不追加块计数。</para></summary>
    public bool ReadOnly { get; init; }

    /// <summary>Extensions selected as the compression allow-list; only listed extensions are compressed and the
    /// list is mutually exclusive with <see cref="ExcludeExtensions"/>.
    /// <para>作为压缩允许列表的扩展名：仅列表内的扩展名会被压缩；与 <see cref="ExcludeExtensions"/> 互斥。</para></summary>
    public IReadOnlyList<string> IncludeExtensions { get; init; } = [];

    /// <summary>Extensions excluded from compression; all extensions except those listed are compressed.
    /// <para>从压缩中排除的扩展名：除列表外均压缩。</para></summary>
    public IReadOnlyList<string> ExcludeExtensions { get; init; } = [];

    /// <summary>Maps the planner codec to the algorithm id stored in <c>i_compress_algorithm</c>.
    /// <para>把规划器编解码器映射为写入 <c>i_compress_algorithm</c> 的算法 id。</para></summary>
    /// <returns>The on-disk algorithm id. <para>磁盘算法 id。</para></returns>
    /// <exception cref="ArgumentOutOfRangeException">The algorithm is not one of the defined codecs.
    /// <para>算法不是已定义的编解码器。</para></exception>
    internal byte KernelAlgorithmId() => Algorithm switch
    {
        F2fsSloadCompressionAlgorithm.Lzo => 0,
        F2fsSloadCompressionAlgorithm.Lz4 => 1,
        F2fsSloadCompressionAlgorithm.Zstd => 2,
        _ => throw new ArgumentOutOfRangeException(nameof(Algorithm), "Unsupported F2FS compression algorithm."),
    };

    /// <summary>Validates the options and rejects sub-options that are set while compression is disabled.
    /// <para>校验选项，并拒绝压缩关闭时仍被设置的子选项。</para>
    /// </summary>
    internal void Validate()
    {
        if (!Enabled)
        {
            if (LogClusterSize != 2 || Algorithm != F2fsSloadCompressionAlgorithm.Lz4 || MinBlocks != 1 || ReadOnly
                || IncludeExtensions.Count != 0 || ExcludeExtensions.Count != 0)
            {
                throw new ArgumentException("F2FS compression sub-options require the compression option to be enabled.");
            }

            return;
        }

        if (LogClusterSize < 2 || LogClusterSize > 8)
        {
            throw new ArgumentOutOfRangeException(nameof(LogClusterSize), "F2FS log blocks per compression cluster must be in the range 2..8.");
        }

        if (!Enum.IsDefined(Algorithm))
        {
            throw new ArgumentOutOfRangeException(nameof(Algorithm), "Unsupported F2FS compression algorithm.");
        }

        if (MinBlocks <= 0)
        {
            throw new ArgumentOutOfRangeException(nameof(MinBlocks), "F2FS minimum compressed blocks per cluster must be positive.");
        }

        if (MinBlocks >= (1 << LogClusterSize))
        {
            throw new ArgumentOutOfRangeException(nameof(MinBlocks), "F2FS minimum reduced blocks per cluster must be at most one less than the cluster size.");
        }

        if (IncludeExtensions.Count != 0 && ExcludeExtensions.Count != 0)
        {
            throw new ArgumentException("F2FS compression include and exclude extension options cannot be combined.");
        }
    }

    /// <summary>Applies the extension filter to a source path; the extension is the text after the last dot, or the
    /// empty string when the path has no dot.
    /// <para>对源路径应用扩展名过滤；扩展名取最后一个点之后的文本，路径没有点时为空字符串。</para>
    /// </summary>
    /// <param name="path">Source path used for the filter decision. <para>用于过滤判定的源路径。</para></param>
    /// <returns><see langword="true"/> when the file may be compressed. <para>文件可以参与压缩时为 <see langword="true"/>。</para></returns>
    internal bool Accepts(string path)
    {
        var extension = ExtensionOf(path);
        if (IncludeExtensions.Count != 0)
        {
            for (var i = 0; i < IncludeExtensions.Count; i++)
            {
                if (string.Equals(IncludeExtensions[i], extension, StringComparison.Ordinal))
                {
                    return true;
                }
            }

            return false;
        }

        for (var i = 0; i < ExcludeExtensions.Count; i++)
        {
            if (string.Equals(ExcludeExtensions[i], extension, StringComparison.Ordinal))
            {
                return false;
            }
        }

        return true;
    }

    private static string ExtensionOf(string path)
    {
        var index = path.LastIndexOf('.');
        return index < 0 ? string.Empty : path[(index + 1)..];
    }
}

/// <summary>
/// Compresses one full cluster with the acceptance rule of the format: the aligned compressed size must leave at
/// least <c>min_blocks</c> blocks of the cluster free, otherwise the caller stores the cluster uncompressed.
/// <para>按格式接受规则压缩一个完整簇：对齐后的压缩尺寸必须让该簇至少空出 <c>min_blocks</c> 个块，否则调用方按未压缩存储。</para>
/// </summary>
internal sealed class F2fsSloadClusterCompressor
{
    private const int CompressHeaderSize = 24;

    private readonly F2fsSloadCompressionOptions _options;

    private readonly int _clusterSize;

    private readonly int _readLength;

    internal F2fsSloadClusterCompressor(F2fsSloadCompressionOptions options)
    {
        _options = options;
        _clusterSize = 1 << options.LogClusterSize;
        _readLength = _clusterSize * F2fsPlannerConstants.BlockSize;
    }

    internal int ClusterBlocks => _clusterSize;

    internal int ClusterBytes => _readLength;

    /// <summary>
    /// Tries to compress the first <paramref name="length"/> bytes of a cluster buffer that holds a full read; returns
    /// <see langword="false"/> when the cluster must be stored uncompressed.
    /// <para>尝试压缩持有完整读取内容的簇缓冲前 <paramref name="length"/> 字节；该簇必须按未压缩存储时返回
    /// <see langword="false"/>。</para>
    /// </summary>
    /// <param name="cluster">Cluster-sized read buffer. <para>簇大小的读取缓冲区。</para></param>
    /// <param name="length">Number of valid bytes; a short read is never compressed.
    /// <para>有效字节数；短读从不压缩。</para></param>
    /// <param name="compressed">Header and payload when the cluster is accepted, otherwise empty.
    /// <para>簇被接受时为头部与载荷，否则为空数组。</para></param>
    /// <returns><see langword="true"/> when a compressed cluster was produced.
    /// <para>产出压缩簇时为 <see langword="true"/>。</para></returns>
    internal bool TryCompress(ReadOnlySpan<byte> cluster, int length, out byte[] compressed)
    {
        compressed = [];
        if (length < _readLength)
        {
            return false;
        }

        byte[] payload;
        switch (_options.Algorithm)
        {
            case F2fsSloadCompressionAlgorithm.Lz4:
                {
                    var destinationCapacity = _readLength - F2fsPlannerConstants.BlockSize * _options.MinBlocks - CompressHeaderSize;
                    if (destinationCapacity <= 0)
                    {
                        return false;
                    }

                    var target = new byte[destinationCapacity];
                    var written = Lz4BlockCodec.EncodeFast(cluster[.._readLength], target, 1);
                    if (written <= 0)
                    {
                        return false;
                    }

                    payload = target.AsSpan(0, written).ToArray();
                    break;
                }
            case F2fsSloadCompressionAlgorithm.Lzo:
                {
                    try
                    {
                        payload = Lzo1x.Compress(cluster[.._readLength]);
                    }
                    catch (InvalidOperationException)
                    {
                        return false;
                    }

                    break;
                }
            case F2fsSloadCompressionAlgorithm.Zstd:
                {
                    try
                    {
                        var capacity = ZstdBlockCodec.MaximumCompressedSize(_readLength);
                        var target = new byte[capacity];
                        var written = ZstdBlockCodec.Compress(cluster[.._readLength], target, 3);
                        if (written <= 0)
                        {
                            return false;
                        }

                        payload = target.AsSpan(0, written).ToArray();
                    }
                    catch (CompressionException)
                    {
                        return false;
                    }

                    break;
                }
            default:
                return false;
        }

        var compressedLength = payload.Length;
        var compressedSize = (compressedLength + CompressHeaderSize + F2fsPlannerConstants.BlockSize - 1)
            / F2fsPlannerConstants.BlockSize * F2fsPlannerConstants.BlockSize;
        if (length < compressedSize + F2fsPlannerConstants.BlockSize * _options.MinBlocks)
        {
            return false;
        }

        var result = new byte[compressedSize];
        BinaryPrimitives.WriteUInt32LittleEndian(result, (uint)compressedLength);
        payload.CopyTo(result, CompressHeaderSize);
        compressed = result;
        return true;
    }
}