using System.Buffers;
using System.IO.Compression;
using UotanStudio.Compress.Models.Abstractions;
using UotanStudio.Compress.Models.Definitions;
using UotanStudio.Compress.Shared.Codecs;
using UotanStudio.Compress.Shared.Concurrency;
using UotanStudio.Compress.Shared.IO;
using UotanStudio.Compress.Shared.Streams;

namespace UotanStudio.Compress.Processor.Zlib;

/// <summary>
/// ZLIB compression and decompression over byte arrays or streams, tolerant of concatenated zlib members.
/// <para>基于字节数组或流的 ZLIB 压缩解压，可容忍串联的多个 zlib 成员。</para>
/// </summary>
/// <remarks>
/// Both directions use the in-box <see cref="ZLibStream"/> and <see cref="ZLibDecoder"/> engines. The decoder reports
/// the exact number of compressed bytes it consumed, which is what lets the array entry point walk concatenated
/// members without relying on the source position.
/// <para>两个方向均使用运行时内置的 <see cref="ZLibStream"/> 与 <see cref="ZLibDecoder"/> 引擎。解码器上报其消耗的
/// 精确压缩字节数，数组入口据此逐个遍历串联成员，而不依赖源流位置。</para>
/// </remarks>
public sealed class ZlibCompressor : ICompressionMethod, IByteArrayCompressor, IByteArrayDecompressor, IStreamCompressor, IStreamDecompressor, IIncrementalCompressionSource, IIncrementalDecompressionSource
{
    /// <summary>Singleton instance of this compression method.<para>该压缩方法的单例实例。</para></summary>
    public static readonly ZlibCompressor Instance = new();

    /// <inheritdoc/>
    public CompressionFormat Format => CompressionFormat.Zlib;

    /// <inheritdoc/>
    public string Name => "zlib";

    /// <summary>
    /// ZLIB compression.
    /// <para>ZLIB 压缩。</para>
    /// </summary>
    /// <param name="data">Plaintext buffer to compress. <para>要压缩的明文缓冲区。</para></param>
    /// <param name="options">Optional compression level and parallel-chunking degree; <see langword="null"/>
    /// maps to the default level. <para>可选压缩级别与并行分块度；为 <see langword="null"/> 时采用默认级别。</para></param>
    /// <returns>A zlib stream, or concatenated per-chunk streams when parallel chunking applied.
    /// <para>zlib 流；启用并行分块时为逐块流的串联。</para></returns>
    /// <exception cref="ArgumentNullException"><paramref name="data"/> is null. <para><paramref name="data"/> 为 null。</para></exception>
    /// <exception cref="CompressionException">Compression failed; the codec error is the inner exception.
    /// <para>压缩失败；编解码器错误为内部异常。</para></exception>
    public byte[] Compress(byte[] data, CompressionOptions? options = null)
    {
        if (data == null)
        {
            throw new ArgumentNullException(nameof(data));
        }

        try
        {
            var parallel = ParallelCompression.TryCompressChunks(data, options?.MaxDegreeOfParallelism,
                (start, count, destination) => CompressChunk(data, start, count, options, destination));
            if (parallel != null)
            {
                return parallel;
            }

            using var output = new MemoryStream(Math.Min(data.Length, ParallelCompression.DefaultChunkSize));
            using (var zlib = new ZLibStream(new NonDisposingStream(output), CompressionLevelMapper.ToBclCompressionLevel(options?.Level), leaveOpen: true))
            {
                zlib.Write(data, 0, data.Length);
            }
            return output.ToArray();
        }
        catch (Exception ex)
        {
            throw new CompressionException(CompressErrorCodes.CompressFailed, "ZLIB compression failed.", ex);
        }
    }

    /// <summary>
    /// Compresses [start, start+count) into an independent zlib stream (for parallel chunking).
    /// <para>把 [start, start+count) 压缩为独立的 zlib 流（并行分块用）。</para>
    /// </summary>
    private static void CompressChunk(byte[] data, int start, int count, CompressionOptions? options, Stream destination)
    {
        using (var zlib = new ZLibStream(new NonDisposingStream(destination), CompressionLevelMapper.ToBclCompressionLevel(options?.Level), leaveOpen: true))
        {
            zlib.Write(data, start, count);
        }
    }

    /// <summary>
    /// ZLIB decompression.
    /// <para>ZLIB 解压。</para>
    /// </summary>
    /// <param name="data">Buffer holding one or more concatenated zlib members.
    /// <para>包含一个或多个串联 zlib 成员的缓冲区。</para></param>
    /// <returns>The decoded plaintext of all members concatenated. <para>全部成员解码明文按序拼接。</para></returns>
    /// <exception cref="ArgumentNullException"><paramref name="data"/> is null. <para><paramref name="data"/> 为 null。</para></exception>
    /// <exception cref="CompressionException">A member boundary cannot be located or decoding failed.
    /// <para>无法定位成员边界或解码失败。</para></exception>
    public byte[] Decompress(byte[] data)
    {
        if (data == null)
        {
            throw new ArgumentNullException(nameof(data));
        }

        try
        {
            using var output = new MemoryStream(Math.Min(data.Length * 2, ParallelCompression.DefaultChunkSize));
            using var decoder = new ZLibDecoder();
            var source = data.AsSpan();
            while (!source.IsEmpty)
            {
                var destination = ArrayPool<byte>.Shared.Rent(Math.Max(81920, source.Length));
                try
                {
                    OperationStatus status;
                    int consumed, written;
                    while (true)
                    {
                        status = decoder.Decompress(source, destination, out consumed, out written);
                        if (written > 0)
                        {
                            output.Write(destination, 0, written);
                        }
                        if (status == OperationStatus.Done)
                        {
                            break;
                        }
                        if (status == OperationStatus.DestinationTooSmall)
                        {
                            throw new CompressionException(CompressErrorCodes.LimitExceeded, "ZLIB output buffer is too small.");
                        }
                        if (status == OperationStatus.NeedMoreData)
                        {
                            throw new CompressionException(CompressErrorCodes.Truncated, "ZLIB data is invalid: a member is truncated.");
                        }
                        throw new CompressionException(CompressErrorCodes.DecompressFailed, "ZLIB data is invalid: the decoder rejected a member.");
                    }
                    if (consumed <= 0)
                    {
                        throw new CompressionException(CompressErrorCodes.StructureInvalid, "ZLIB data is invalid: the member boundary could not be located.");
                    }
                    source = source[consumed..];
                    decoder.Reset();
                }
                finally
                {
                    ArrayPool<byte>.Shared.Return(destination);
                }
            }
            return output.ToArray();
        }
        catch (CompressionException)
        {
            throw;
        }
        catch (Exception ex)
        {
            throw new CompressionException(CompressErrorCodes.DecompressFailed, "ZLIB decompression failed.", ex);
        }
    }

    /// <summary>Streaming ZLIB compression.<para>流式 ZLIB 压缩。</para></summary>
    /// <param name="input">Readable source stream, consumed to its end and left open.
    /// <para>可读源流，读取到末尾并保持打开。</para></param>
    /// <param name="output">Writable target stream; the zlib stream is flushed on completion but not closed.
    /// <para>可写目标流；完成时刷新 zlib 流但不关闭。</para></param>
    /// <param name="options">Optional compression level; <see langword="null"/> maps to the default level.
    /// <para>可选压缩级别；为 <see langword="null"/> 时采用默认级别。</para></param>
    /// <exception cref="ArgumentNullException"><paramref name="input"/> or <paramref name="output"/> is null.
    /// <para><paramref name="input"/> 或 <paramref name="output"/> 为 null。</para></exception>
    /// <exception cref="CompressionException">Compression or stream copying failed.
    /// <para>压缩或流复制失败。</para></exception>
    public void Compress(Stream input, Stream output, CompressionOptions? options = null)
    {
        if (input == null)
        {
            throw new ArgumentNullException(nameof(input));
        }

        if (output == null)
        {
            throw new ArgumentNullException(nameof(output));
        }

        try
        {
            using var zlib = new ZLibStream(new NonDisposingStream(output), CompressionLevelMapper.ToBclCompressionLevel(options?.Level), leaveOpen: true);
            ExactCopy.ToEnd(input, zlib);
        }
        catch (Exception ex)
        {
            throw new CompressionException(CompressErrorCodes.CompressFailed, "ZLIB compression failed.", ex);
        }
    }

    /// <summary>
    /// Creates the incremental zlib writer appending its member to a caller-owned destination.
    /// <para>在调用方持有的目标流上创建增量 zlib 写出器，成员追加到该流。</para>
    /// </summary>
    /// <param name="output">Writable destination; the member starts at its current position.
    /// <para>可写目标流；成员从其当前位置开始。</para></param>
    /// <param name="options">Only level is read; the other members have no effect because one incremental stream cannot be chunked.
    /// <para>仅读取等级；单个增量流无法分块，其他成员不生效。</para></param>
    /// <returns>A writable encoder stream whose dispose writes the zlib trailer and leaves <paramref name="output"/> open.
    /// <para>可写编码器流；释放时写出 zlib 尾部且不关闭 <paramref name="output"/>。</para></returns>
    public Stream CreateCompressionStream(Stream output, CompressionOptions? options)
        => new ZLibStream(new NonDisposingStream(output), CompressionLevelMapper.ToBclCompressionLevel(options?.Level), leaveOpen: true);

    /// <summary>Streaming ZLIB decompression.<para>流式 ZLIB 解压。</para></summary>
    /// <param name="input">Readable compressed stream, left open; seekable inputs decode every concatenated member, non-seekable inputs stop after the first. The decoded size is unbounded, so callers handling untrusted input must cap <paramref name="output"/> themselves.
    /// <para>可读压缩流并保持打开；可定位的输入会解码全部串联成员，不可定位的输入在首个成员后停止。解码大小无上限，处理不可信输入的调用方需自行限制 <paramref name="output"/>。</para></param>
    /// <param name="output">Writable target stream, not closed.<para>可写目标流，不会被关闭。</para></param>
    /// <exception cref="ArgumentNullException"><paramref name="input"/> or <paramref name="output"/> is null.
    /// <para><paramref name="input"/> 或 <paramref name="output"/> 为 null。</para></exception>
    /// <exception cref="CompressionException">Decompression or stream copying failed.
    /// <para>解压或流复制失败。</para></exception>
    public void Decompress(Stream input, Stream output)
    {
        if (input == null)
        {
            throw new ArgumentNullException(nameof(input));
        }

        if (output == null)
        {
            throw new ArgumentNullException(nameof(output));
        }

        try
        {
            if (input.CanSeek)
            {
                while (true)
                {
                    var memberStart = input.Position;
                    using (var zlib = new ZLibStream(new NonDisposingStream(input), CompressionMode.Decompress, leaveOpen: true))
                    {
                        ExactCopy.ToEnd(zlib, output);
                    }
                    if (input.Position > memberStart && input.Position < input.Length)
                    {
                        continue;
                    }
                    break;
                }
            }
            else
            {
                using var zlib = new ZLibStream(new NonDisposingStream(input), CompressionMode.Decompress, leaveOpen: true);
                ExactCopy.ToEnd(zlib, output);
            }
        }
        catch (Exception ex)
        {
            throw new CompressionException(CompressErrorCodes.DecompressFailed, "ZLIB decompression failed.", ex);
        }
    }

    /// <summary>
    /// Creates the incremental zlib reader over a caller-owned payload.
    /// <para>在调用方持有的数据流上创建增量 zlib 读取器。</para>
    /// </summary>
    /// <param name="input">Readable zlib payload positioned at its first byte, consumed only as far as the decoder reads.
    /// <para>定位在首字节处的可读 zlib 数据，解码器读到多少就消费多少。</para></param>
    /// <returns>A readable stream of decoded bytes stopping at the end of the first member, unlike the array overload that walks every concatenated member; disposing the stream leaves <paramref name="input"/> open.
    /// <para>解码字节的可读流，在首个成员末尾停止（与遍历全部串联成员的数组重载不同）；释放该流不会关闭 <paramref name="input"/>。</para></returns>
    public Stream CreateDecompressionStream(Stream input)
        => new ZLibStream(new NonDisposingStream(input), CompressionMode.Decompress, leaveOpen: true);

    /// <summary>
    /// Detects whether the data is in zlib format (heuristic: CM=8 and (CMF*256+FLG) % 31 == 0).
    /// <para>检测数据是否为 zlib 格式（启发式：CM=8 且 CMF/FLG 可被 31 整除）。</para>
    /// </summary>
    /// <param name="data">Buffer to inspect; <see langword="null"/> or shorter than two bytes never matches.
    /// <para>要检查的缓冲区；为 <see langword="null"/> 或少于两字节时永不匹配。</para></param>
    /// <returns><see langword="true"/> when the two header bytes pass the zlib checksum heuristic.
    /// <para>头部两字节通过 zlib 校验启发式时返回 <see langword="true"/>。</para></returns>
    public static bool IsZlibFormat(byte[] data)
    {
        return data is { Length: >= 2 } &&
               (data[0] & 0x0F) == 8 &&
               (data[0] >> 4) <= 7 &&
               (((data[0] << 8) | data[1]) % 31) == 0;
    }
}