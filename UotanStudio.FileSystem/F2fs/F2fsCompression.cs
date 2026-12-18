using System.Buffers;
using UotanStudio.Compress.Processor.Lz4;
using UotanStudio.Compress.Processor.Lzop;
using UotanStudio.Compress.Processor.Zstd;

namespace UotanStudio.FileSystem.F2fs;

/// <summary>
/// Cluster compression codecs selectable for F2FS file data. The numeric values are library
/// identifiers, not the on-disk ids stored in inodes, which are translated separately.
/// <para>F2FS 文件数据可选的簇压缩编解码器。数值为库内部标识，并非 inode 中存储的磁盘 ID，两者另行换算。</para>
/// </summary>
public enum CompressionAlgorithm : byte
{
    /// <summary>LZ4 block codec, the default cluster compression. <para>LZ4 块编解码器，默认的簇压缩算法。</para></summary>
    Lz4 = 0,

    /// <summary>Zstandard block compression. <para>Zstandard 块压缩。</para></summary>
    Zstd = 1,

    /// <summary>LZO-1x compression. <para>LZO-1x 压缩。</para></summary>
    Lzo = 2,

    /// <summary>LZO-RLE compression: a versioned LZO-1x bitstream with zero-run encoding; decompression is supported and compression is refused.
    /// <para>LZO-RLE 压缩：带零行程编码的版本化 LZO-1x 位流；支持解压，拒绝压缩。</para></summary>
    Lzorle = 3,
}

internal static class F2fsCompression
{
    public const int ClusterHeaderSize = F2fsCompressedCluster.HeaderSize;

    public const int ClusterPages = F2fsCompressedCluster.ClusterSizePages;

    public const int ClusterBytes = F2fsCompressedCluster.ClusterSizeBytes;

    /// <summary>
    /// Compresses a data cluster.
    /// <para>压缩一个数据簇。</para>
    /// </summary>
    /// <param name="data">Cluster payload bytes, at most 1 MiB; an empty span yields no cluster and is not an error.
    /// <para>簇载荷字节，最多 1 MiB；空区间不产出簇，也不算错误。</para></param>
    /// <param name="algorithm">Codec used for the payload; a value outside <see cref="CompressionAlgorithm"/> is rejected, and <see cref="CompressionAlgorithm.Lzorle"/> has no encoder.
    /// <para>用于载荷的编解码器；超出 <see cref="CompressionAlgorithm"/> 定义的值会被拒绝，<see cref="CompressionAlgorithm.Lzorle"/> 没有编码器。</para></param>
    /// <param name="level">Codec level. LZ4 reads 0, 1, 3, 5 and 9 as fast through maximum effort and maps any other value to the fast path; Zstd uses the value when positive and falls back to level 3 otherwise; LZO-1x ignores it. Defaults to 0.
    /// <para>编解码等级。LZ4 将 0、1、3、5、9 视为从快速到最高压缩强度，其他取值走快速路径；Zstd 在取值为正时使用该等级，否则用等级 3；LZO-1x 忽略该参数。默认为 0。</para></param>
    /// <returns>Cluster header followed by the compressed payload, or <see langword="null"/> when the input is empty, the codec reports a failure, or the output is not smaller than the input, all of which leave the cluster stored uncompressed. A <see cref="NotSupportedException"/> from the codec or for LZO-RLE is rethrown.
    /// <para>压缩簇头部紧跟压缩后的载荷；输入为空、编解码器报错或输出不比输入小时返回 <see langword="null"/>，这三种情况都按未压缩存储该簇。编解码器抛出的 <see cref="NotSupportedException"/> 以及 LZO-RLE 的拒绝异常会继续向外抛出。</para></returns>
    /// <exception cref="ArgumentOutOfRangeException"><paramref name="data"/> is longer than 1 MiB or <paramref name="algorithm"/> is not a defined codec.
    /// <para><paramref name="data"/> 超过 1 MiB，或 <paramref name="algorithm"/> 不是已定义的编解码器。</para></exception>
    /// <exception cref="NotSupportedException"><paramref name="algorithm"/> is <see cref="CompressionAlgorithm.Lzorle"/>.
    /// <para><paramref name="algorithm"/> 为 <see cref="CompressionAlgorithm.Lzorle"/>。</para></exception>
    public static byte[]? CompressCluster(ReadOnlySpan<byte> data, CompressionAlgorithm algorithm, int level = 0)
    {
        if (data.Length > 1024 * 1024)
        {
            throw new ArgumentOutOfRangeException(nameof(data), $"Cluster data exceeds {ClusterBytes} bytes.");
        }

        if (!Enum.IsDefined(algorithm))
        {
            throw new ArgumentOutOfRangeException(nameof(algorithm));
        }

        if (data.IsEmpty)
        {
            return null;
        }

        if (algorithm == CompressionAlgorithm.Lzorle)
        {
            throw new NotSupportedException("F2FS LZO-RLE cluster compression is not supported; only decompression is available.");
        }

        byte[] compressed;
        try
        {
            compressed = algorithm switch
            {
                CompressionAlgorithm.Lz4 => CompressLz4(data, level),
                CompressionAlgorithm.Zstd => CompressZstd(data, level),
                CompressionAlgorithm.Lzo => Lzo1x.Compress(data),
                _ => throw new ArgumentOutOfRangeException(nameof(algorithm)),
            };
        }
        catch (NotSupportedException)
        {
            throw;
        }
        catch (Exception ex)
        {
            System.Diagnostics.Trace.TraceWarning($"F2FS compression failed ({algorithm}): {ex.Message}");
            return null;
        }

        if (compressed.Length >= data.Length)
        {
            return null;
        }

        var cluster = new F2fsCompressedCluster
        {
            Algorithm = algorithm,
            UncompressedSize = data.Length,
            CompressedSize = compressed.Length,
        };

        var result = new byte[F2fsCompressedCluster.HeaderSize + compressed.Length];
        cluster.WriteHeaderTo(result);
        compressed.AsSpan().CopyTo(result.AsSpan(F2fsCompressedCluster.HeaderSize));
        return result;
    }

    /// <summary>Decompresses a data cluster.<para>解压缩一个数据簇。</para></summary>
    /// <param name="compressedData">Codec payload following the 24-byte cluster header; it is passed to the decoder unchanged.
    /// <para>24 字节簇头部之后的编解码载荷，原样交给解码器。</para></param>
    /// <param name="algorithm">Codec that produced the payload; a value outside <see cref="CompressionAlgorithm"/> is rejected.
    /// <para>生成该载荷所使用的编解码器；超出 <see cref="CompressionAlgorithm"/> 定义的值会被拒绝。</para></param>
    /// <param name="expectedSize">Uncompressed cluster size the caller expects, which must be between 0 and 1 MiB and serves as the decode capacity unless <paramref name="maxOutputSize"/> is smaller.
    /// <para>调用方预期的解压后大小，取值必须在 0 到 1 MiB 之间；当 <paramref name="maxOutputSize"/> 更小时以后者作为解码容量。</para></param>
    /// <param name="maxOutputSize">Hard ceiling on produced bytes; a bound of 0 returns an empty array without calling the codec.
    /// <para>产出字节的硬上限；上限为 0 时直接返回空数组，不会调用编解码器。</para></param>
    /// <returns>Decoded bytes limited to the smaller of the two sizes; a decoder that produces fewer bytes than its capacity returns exactly the bytes it produced.
    /// <para>解压得到的字节，长度上限为两个容量中的较小者；产出少于容量的解码器只返回实际产出的字节。</para></returns>
    /// <exception cref="ArgumentOutOfRangeException"><paramref name="expectedSize"/> is outside 0 to 1 MiB, <paramref name="maxOutputSize"/> is negative, or <paramref name="algorithm"/> is not a defined codec.
    /// <para><paramref name="expectedSize"/> 不在 0 到 1 MiB 之间、<paramref name="maxOutputSize"/> 为负，或 <paramref name="algorithm"/> 不是已定义的编解码器。</para></exception>
    public static byte[] DecompressCluster(
        ReadOnlySpan<byte> compressedData,
        CompressionAlgorithm algorithm,
        int expectedSize,
        int maxOutputSize)
    {
        if (expectedSize < 0 || expectedSize > 1024 * 1024)
        {
            throw new ArgumentOutOfRangeException(nameof(expectedSize));
        }

        if (maxOutputSize < 0)
        {
            throw new ArgumentOutOfRangeException(nameof(maxOutputSize));
        }

        if (!Enum.IsDefined(algorithm))
        {
            throw new ArgumentOutOfRangeException(nameof(algorithm));
        }

        var bound = Math.Min(expectedSize, maxOutputSize);
        if (bound == 0)
        {
            return [];
        }

        return algorithm switch
        {
            CompressionAlgorithm.Lz4 => DecompressLz4(compressedData, bound),
            CompressionAlgorithm.Zstd => DecompressZstd(compressedData, bound),
            CompressionAlgorithm.Lzo or CompressionAlgorithm.Lzorle => DecompressLzo(compressedData, bound),
            _ => throw new ArgumentOutOfRangeException(nameof(algorithm)),
        };
    }

    /// <summary>
    /// Parses metadata from a compressed cluster header.
    /// <para>从压缩簇头部解析元数据。</para>
    /// </summary>
    /// <param name="data">Cluster header bytes, at least <see cref="ClusterHeaderSize"/> long, read from the start of a stored cluster.
    /// <para>簇头部字节，长度至少为 <see cref="ClusterHeaderSize"/>，取自存储簇的起始处。</para></param>
    /// <returns>Cluster metadata holding the stored compressed size and checksum with the uncompressed size set to the full cluster size.
    /// <para>压缩簇元数据，含存储的压缩后大小与校验和，解压后大小按整簇大小填充。</para></returns>
    public static F2fsCompressedCluster ParseHeader(ReadOnlySpan<byte> data)
        => F2fsCompressedCluster.FromBytes(data);

    private static byte[] CompressLz4(ReadOnlySpan<byte> data, int level)
    {
        var lz4Level = level switch
        {
            0 => 0,
            1 => 3,
            3 => 6,
            5 => 9,
            9 => 12,
            _ => 0,
        };

        var maxOutput = Lz4BlockCodec.MaximumOutputSize(data.Length);
        var target = ArrayPool<byte>.Shared.Rent(maxOutput);
        try
        {
            var written = Lz4BlockCodec.Encode(data, target.AsSpan(0, maxOutput), lz4Level);
            if (written <= 0)
            {
                throw new InvalidOperationException("LZ4 compression produced no output.");
            }

            return target.AsSpan(0, written).ToArray();
        }
        finally
        {
            ArrayPool<byte>.Shared.Return(target);
        }
    }

    private static byte[] DecompressLz4(ReadOnlySpan<byte> compressed, int expectedSize)
    {
        var result = new byte[expectedSize];
        var decoded = Lz4BlockCodec.Decode(compressed, result);
        if (decoded < 0)
        {
            throw new FileSystemCorruptedException("LZ4 decompression failed.");
        }

        return decoded == expectedSize ? result : result.AsSpan(0, Math.Min(decoded, expectedSize)).ToArray();
    }

    private static byte[] DecompressLzo(ReadOnlySpan<byte> compressed, int expectedSize)
    {
        var result = new byte[expectedSize];
        var status = Lzo1x.TryDecompress(compressed, result, out var written);
        if (status != LzoStatus.Ok)
        {
            throw new InvalidDataException($"LZO decompression failed ({status}, wrote {written} of {expectedSize} bytes).");
        }

        return written == expectedSize ? result : result.AsSpan(0, Math.Clamp(written, 0, expectedSize)).ToArray();
    }

    private static byte[] CompressZstd(ReadOnlySpan<byte> data, int level)
    {
        var maxOutput = ZstdBlockCodec.MaximumCompressedSize(data.Length);
        var target = ArrayPool<byte>.Shared.Rent(maxOutput);
        try
        {
            var written = ZstdBlockCodec.Compress(data, target.AsSpan(0, maxOutput), level > 0 ? level : 3);
            return target.AsSpan(0, written).ToArray();
        }
        finally
        {
            ArrayPool<byte>.Shared.Return(target);
        }
    }

    /// <summary>
    /// Decompresses one zstd frame into a result array whose length is the number of bytes the frame produced, at most <paramref name="expectedSize"/>.
    /// <para>把一个 zstd 帧解压到结果数组，数组长度为该帧实际产出的字节数，最多为 <paramref name="expectedSize"/>。</para>
    /// </summary>
    /// <param name="compressed">Complete frame bytes following the cluster header.
    /// <para>簇头部之后的完整帧字节。</para></param>
    /// <param name="expectedSize">Decode capacity in bytes; the pool-backed context decodes into a buffer of that length and a shorter frame returns only the bytes it produced.
    /// <para>解码容量（字节）；池化上下文解码到该长度的缓冲区，较短的帧只返回其实际产出的字节。</para></param>
    /// <returns>The decoded bytes, with a length between 0 and <paramref name="expectedSize"/>.
    /// <para>解码后的字节，长度在 0 到 <paramref name="expectedSize"/> 之间。</para></returns>
    /// <exception cref="UotanStudio.Compress.Models.Definitions.CompressionException">The frame is malformed or expands beyond the capacity.
    /// <para>帧无效或展开后超出容量。</para></exception>
    private static byte[] DecompressZstd(ReadOnlySpan<byte> compressed, int expectedSize)
    {
        var result = GC.AllocateUninitializedArray<byte>(expectedSize);
        var decompressor = new ZstdDecoder();
        try
        {
            var written = decompressor.Decompress(compressed, result);
            if (written < 0 || written > expectedSize)
            {
                throw new FileSystemCorruptedException($"Zstandard decoder produced {written} bytes for a {expectedSize}-byte capacity.");
            }

            return written == expectedSize ? result : result.AsSpan(0, written).ToArray();
        }
        finally
        {
            decompressor.Dispose();
        }
    }
}