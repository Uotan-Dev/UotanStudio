using UotanStudio.Compress.Models.Abstractions;
using UotanStudio.Compress.Models.Definitions;
using UotanStudio.Compress.Processor.Bzip2.Internal;
using UotanStudio.Compress.Shared.Buffers;
using UotanStudio.Compress.Shared.Concurrency;
using UotanStudio.Compress.Shared.IO;
using UotanStudio.Compress.Shared.Streams;

namespace UotanStudio.Compress.Processor.Bzip2;

/// <summary>
/// BZip2 codec over the vendored <c>ICSharpCode.SharpZipLib.BZip2</c> sources, writing the standard <c>BZh9</c>
/// stream layout at the largest 900 kB block setting; concatenation of independent streams is supported on read.
/// <para>BZip2 编解码器，基于 vendored 的 <c>ICSharpCode.SharpZipLib.BZip2</c> 源码，按标准 <c>BZh9</c> 流布局
/// 以最大 900 kB 块设置写出；读取时支持独立流的串接。</para>
/// </summary>
/// <remarks>
/// The vendored tree replaces the previous <c>SharpCompress</c> dependency for bzip2 so compression can run one
/// independent stream per 1 MiB chunk on the thread pool. Every chunk is a self-contained bzip2 stream appended in
/// chunk order, which keeps the decode path unchanged: the reader already walks concatenated streams.
/// <para>vendored 实现使压缩可以在线程池上按 1 MiB 块各写一个独立流。
/// 每块都是自包含的 bzip2 流并按块序拼接，因此解码路径不变：读取端本就按串接流遍历。</para>
/// </remarks>
public sealed class Bzip2Compressor : ICompressionMethod, IByteArrayCompressor, IByteArrayDecompressor, IStreamCompressor, IStreamDecompressor, IIncrementalCompressionSource, IIncrementalDecompressionSource
{
    /// <summary>Singleton instance of this compression method.
    /// <para>该压缩方法的单例实例。</para></summary>
    public static readonly Bzip2Compressor Instance = new();

    /// <summary>Block setting of every stream this codec writes, fixed at the format maximum.
    /// <para>本编解码器写出的每个流所使用的块设置，固定为格式上限。</para></summary>
    private const int BlockSize100K = 9;

    /// <inheritdoc/>
    public CompressionFormat Format => CompressionFormat.Bzip2;

    /// <inheritdoc/>
    public string Name => "bzip2";

    /// <summary>BZIP2 compression.<para>BZIP2 压缩。</para></summary>
    /// <param name="data">Plaintext to compress, taken in full from the array.
    /// <para>待压缩的明文字节，整体取自该数组。</para></param>
    /// <param name="options">Only <see cref="CompressionOptions.MaxDegreeOfParallelism"/> is read: above 1 and with at least two 1 MiB chunks the input is split, each chunk encoded as an independent stream on the thread pool and the results concatenated in chunk order, which measures about 5x the sequential throughput on eight physical cores at roughly 1% larger output. <see cref="CompressionOptions.Level"/> is ignored because the block size is fixed.
    /// <para>仅读取 <see cref="CompressionOptions.MaxDegreeOfParallelism"/>：当值大于 1 且至少存在两个 1 MiB 块时，将输入切分，各块在线程池上独立编码并按块序拼接；在八个物理核心上约为串行的 5 倍吞吐，输出约大 1%。<see cref="CompressionOptions.Level"/> 被忽略，因为块大小固定。</para></param>
    /// <returns>One bzip2 stream, or several concatenated ones when the parallel chunk path was taken.
    /// <para>单个 bzip2 流；走并行分块路径时为多个串接的流。</para></returns>
    /// <exception cref="ArgumentNullException"><paramref name="data"/> is <see langword="null"/>.
    /// <para><paramref name="data"/> 为 <see langword="null"/>。</para></exception>
    /// <exception cref="CompressionException">The encoder failed.<para>编码器执行失败。</para></exception>
    public byte[] Compress(byte[] data, CompressionOptions? options = null)
    {
        ArgumentNullException.ThrowIfNull(data);

        try
        {
            var parallel = ParallelCompression.TryCompressChunks(data, options?.MaxDegreeOfParallelism,
                (start, count, destination) => CompressChunk(data, start, count, destination));
            if (parallel != null)
            {
                return parallel;
            }

            using var output = new MemoryStream(Math.Min(data.Length, ParallelCompression.DefaultChunkSize));
            CompressChunk(data, 0, data.Length, output);
            return output.ToArray();
        }
        catch (Exception ex)
        {
            throw new CompressionException(CompressErrorCodes.CompressFailed, "BZIP2 compression failed.", ex);
        }
    }

    /// <summary>
    /// Compresses [start, start+count) into one independent bzip2 stream.
    /// <para>把 [start, start+count) 压缩为独立的 bzip2 流。</para>
    /// </summary>
    /// <param name="data">Complete plaintext the range is taken from.
    /// <para>该区间所取自的完整明文。</para></param>
    /// <param name="start">Offset of the chunk in <paramref name="data"/>.
    /// <para>该块在 <paramref name="data"/> 中的偏移。</para></param>
    /// <param name="count">Length of the chunk, always positive. <para>该块长度，始终为正。</para></param>
    /// <param name="destination">Stream receiving the chunk's stream bytes; it is left open.
    /// <para>接收该块流字节的目标流；不会被关闭。</para></param>
    private static void CompressChunk(byte[] data, int start, int count, Stream destination)
    {
        using var encoder = new BZip2OutputStream(destination, BlockSize100K) { IsStreamOwner = false };
        encoder.Write(data, start, count);
    }

    /// <summary>BZIP2 decompression.<para>BZIP2 解压。</para></summary>
    /// <param name="data">Complete bzip2 payload; concatenated streams are decoded one after another and their output merged. The expansion size is unbounded.
    /// <para>完整的 bzip2 数据；串接的多个流会依次解码并合并输出，解压大小不设上限。</para></param>
    /// <returns>The decoded bytes of every concatenated stream.<para>所有串接流解码后的字节。</para></returns>
    /// <exception cref="ArgumentNullException"><paramref name="data"/> is <see langword="null"/>.
    /// <para><paramref name="data"/> 为 <see langword="null"/>。</para></exception>
    /// <exception cref="CompressionException">The payload is truncated, corrupt, or not bzip2 encoded.
    /// <para>数据被截断、损坏或并非 bzip2 编码。</para></exception>
    public byte[] Decompress(byte[] data)
    {
        ArgumentNullException.ThrowIfNull(data);

        try
        {
            using var input = new MemoryStream(data, writable: false);
            using var output = PooledByteBuffer.ForCompressedLength(data.Length);
            using (var decoder = CreateDecoder(input))
            {
                output.Drain(decoder);
            }

            return output.ToExactArray();
        }
        catch (Exception ex)
        {
            throw new CompressionException(CompressErrorCodes.DecompressFailed, "BZIP2 decompression failed.", ex);
        }
    }

    /// <summary>Streaming BZIP2 compression.<para>流式 BZIP2 压缩。</para></summary>
    /// <param name="input">Readable source piped through a 64 KiB buffer, so the plaintext is never held in memory as a whole; ownership stays with the caller.
    /// <para>经 64 KiB 缓冲逐块读取的可读源流，明文不会整体驻留内存；所有权归调用方。</para></param>
    /// <param name="output">Writable destination that is not closed by this call; the stream trailer is written when the encoder is disposed, so the call only returns after the payload is complete.
    /// <para>不会被本调用关闭的写入目标；流尾结构在编码器释放时写出，因此本调用返回时数据已完整。</para></param>
    /// <exception cref="ArgumentNullException"><paramref name="input"/> or <paramref name="output"/> is <see langword="null"/>.
    /// <para><paramref name="input"/> 或 <paramref name="output"/> 为 <see langword="null"/>。</para></exception>
    /// <exception cref="CompressionException">Reading, encoding or writing failed.
    /// <para>读取、编码或写入失败。</para></exception>
    public void Compress(Stream input, Stream output)
    {
        ArgumentNullException.ThrowIfNull(input);
        ArgumentNullException.ThrowIfNull(output);

        try
        {
            using var buffered = new BufferedStream(new NonDisposingStream(output), 64 * 1024);
            using var encoder = new BZip2OutputStream(buffered, BlockSize100K) { IsStreamOwner = false };
            ExactCopy.ToEnd(input, encoder);
        }
        catch (Exception ex)
        {
            throw new CompressionException(CompressErrorCodes.CompressFailed, "BZIP2 compression failed.", ex);
        }
    }

    /// <summary>
    /// Creates the incremental bzip2 writer appending its stream to a caller-owned destination through a 64 KiB buffer.
    /// <para>在调用方持有的目标流上创建增量 bzip2 写出器，经 64 KiB 缓冲追加。</para>
    /// </summary>
    /// <param name="output">Writable destination; the encoded stream starts at its current position.
    /// <para>可写目标流；编码流从其当前位置开始。</para></param>
    /// <returns>A writable encoder stream whose dispose writes the stream trailer, flushes the buffer and leaves <paramref name="output"/> open.
    /// <para>可写编码器流；释放时写出流尾部、刷新缓冲且不关闭 <paramref name="output"/>。</para></returns>
    public Stream CreateCompressionStream(Stream output)
        => new BZip2OutputStream(new BufferedStream(new NonDisposingStream(output), 64 * 1024), BlockSize100K) { IsStreamOwner = false };

    /// <summary>Streaming BZIP2 decompression.<para>流式 BZIP2 解压。</para></summary>
    /// <param name="input">Readable bzip2 payload consumed through a 64 KiB buffer; concatenated streams are followed and the stream is left open at the offset decoding stopped at.
    /// <para>经 64 KiB 缓冲读取的可读 bzip2 数据；会跟随串接的多个流，解码停在哪个偏移该流就处于哪个偏移且保持打开。</para></param>
    /// <param name="output">Writable destination for the decoded bytes, written in fixed buffers with no size cap; it is not closed.
    /// <para>解码字节的写入目标，按固定缓冲写出且不设大小上限，不会被本调用关闭。</para></param>
    /// <exception cref="ArgumentNullException"><paramref name="input"/> or <paramref name="output"/> is <see langword="null"/>.
    /// <para><paramref name="input"/> 或 <paramref name="output"/> 为 <see langword="null"/>。</para></exception>
    /// <exception cref="CompressionException">The payload is truncated or corrupt, or writing to <paramref name="output"/> failed.
    /// <para>数据被截断、损坏，或写入 <paramref name="output"/> 失败。</para></exception>
    public void Decompress(Stream input, Stream output)
    {
        ArgumentNullException.ThrowIfNull(input);
        ArgumentNullException.ThrowIfNull(output);

        try
        {
            using var buffered = new BufferedStream(new NonDisposingStream(input), 64 * 1024);
            using var decoder = new ConcatenatedBZip2Stream(buffered);
            ExactCopy.ToEnd(decoder, output);
        }
        catch (Exception ex)
        {
            throw new CompressionException(CompressErrorCodes.DecompressFailed, "BZIP2 decompression failed.", ex);
        }
    }

    /// <summary>
    /// Creates the incremental bzip2 reader over a caller-owned payload through a 64 KiB buffer.
    /// <para>在调用方持有的数据上创建增量 bzip2 读取器，经 64 KiB 缓冲读取。</para>
    /// </summary>
    /// <param name="input">Readable bzip2 payload positioned at its magic; the buffering layer reads ahead, so the caller's position can pass the offset decoding ended at.
    /// <para>定位在魔数处的可读 bzip2 数据；缓冲层会预读，因此调用方流上的位置可能超过解码实际结束处。</para></param>
    /// <returns>A readable stream of decoded bytes that follows concatenated streams and leaves <paramref name="input"/> open when disposed.
    /// <para>解码字节的可读流，会跟随串接的多个流并在释放时保持 <paramref name="input"/> 打开。</para></returns>
    public Stream CreateDecompressionStream(Stream input)
        => new ConcatenatedBZip2Stream(new BufferedStream(new NonDisposingStream(input), 64 * 1024));

    /// <summary>
    /// Detects whether the data is in bzip2 format (magic <c>42 5A 68</c>).
    /// <para>检测数据是否为 bzip2 格式（魔数 <c>42 5A 68</c>）。</para>
    /// </summary>
    /// <param name="data">Leading bytes of a candidate payload; fewer than three bytes are enough to rule the format out.
    /// <para>候选数据的前若干字节；不足三个字节即可判定不是该格式。</para></param>
    /// <returns><see langword="true"/> when the buffer starts with <c>BZh</c>; <see langword="false"/> for a <see langword="null"/> or short buffer. The block-size digit that follows is not checked.
    /// <para>缓冲区以 <c>BZh</c> 开头时为 <see langword="true"/>；<see langword="null"/> 或长度不足时为 <see langword="false"/>。其后表示块大小的数字字符不做校验。</para></returns>
    public static bool IsBzip2Format(byte[] data) => data is { Length: >= 3 } && data[0] == 0x42 && data[1] == 0x5A && data[2] == 0x68;

    /// <summary>
    /// Opens a reader that walks every concatenated bzip2 stream in the source.
    /// <para>打开遍历源中所有串接 bzip2 流的读取器。</para>
    /// </summary>
    /// <param name="source">Readable bzip2 payload at its first stream's magic.
    /// <para>位于首个流魔数处的可读 bzip2 数据。</para></param>
    /// <returns>A readable stream of decoded bytes; an empty payload yields a stream that immediately ends, because a
    /// zero-length payload carries no stream to decode, while a source whose first bytes are not a bzip2 magic fails
    /// inside the vendored reader.
    /// <para>解码字节的可读流；空载荷会产生立即结束的流，因为零长度载荷不含可解码的流；首字节不是 bzip2 魔数的源
    /// 会在 vendored 读取器内失败。</para></returns>
    private static Stream CreateDecoder(Stream source)
    {
        var probe = new byte[3];
        var read = ReadAtLeast(source, probe, 3);
        if (read == 0)
        {
            return new EmptyReadStream();
        }

        var replay = new PrefixedReadStream(probe.AsSpan(0, read).ToArray(), source);
        return new ConcatenatedBZip2Stream(replay);
    }

    /// <summary>Reads until the buffer is full or the source ends, tolerating short reads from buffered streams.
    /// <para>读到缓冲区填满或源结束为止，容忍缓冲流返回的短读。</para></summary>
    /// <param name="source">Readable source. <para>可读源。</para></param>
    /// <param name="buffer">Destination buffer. <para>目标缓冲区。</para></param>
    /// <param name="count">Bytes to read at most. <para>最多读取的字节数。</para></param>
    /// <returns>The number of bytes actually read. <para>实际读取的字节数。</para></returns>
    private static int ReadAtLeast(Stream source, byte[] buffer, int count)
    {
        var total = 0;
        while (total < count)
        {
            var read = source.Read(buffer, total, count - total);
            if (read <= 0)
            {
                break;
            }

            total += read;
        }

        return total;
    }

    /// <summary>
    /// Creates a strict, single-stream bzip2 reader that stops at the first stream's trailer, leaving any trailing
    /// bytes visible to the caller.
    /// <para>创建严格的单流 bzip2 读取器，在首个流尾部停止，使尾随字节对调用方可见。</para>
    /// </summary>
    /// <param name="input">Readable bzip2 payload at its stream magic; the reader does not close it, and reads exactly
    /// the bytes the stream consumes, so a caller can inspect what follows.
    /// <para>位于其流魔数处的可读 bzip2 数据；读取器不会关闭它，且只读取该流实际消耗的字节，
    /// 因此调用方可以检查其后的内容。</para></param>
    /// <returns>A readable stream of decoded bytes that ends at the first stream's trailer.
    /// <para>解码字节的可读流，在首个流尾部结束。</para></returns>
    /// <exception cref="ArgumentNullException"><paramref name="input"/> is <see langword="null"/>.
    /// <para><paramref name="input"/> 为 <see langword="null"/>。</para></exception>
    /// <exception cref="CompressionException">The payload is truncated, corrupt, or not bzip2 encoded.
    /// <para>数据被截断、损坏或并非 bzip2 编码。</para></exception>
    /// <remarks>
    /// Untrusted container streams use this instead of the concatenation-following overload: a segment that carries
    /// extra data after its stream must fail rather than silently decode a second stream.
    /// <para>不可信容器流使用本重载而不是跟随串接的重载：在自身流之后携带多余数据的段必须失败，
    /// 而不是静默解码出第二个流。</para>
    /// </remarks>
    public static Stream CreateStrictDecompressionStream(Stream input)
    {
        ArgumentNullException.ThrowIfNull(input);
        return new ConcatenatedBZip2Stream(input, followConcatenation: false);
    }

    byte[] IByteArrayCompressor.Compress(byte[] data, CompressionOptions? options) => Compress(data, options);
    void IStreamCompressor.Compress(Stream input, Stream output, CompressionOptions? options) => Compress(input, output);
    Stream IIncrementalCompressionSource.CreateCompressionStream(Stream output, CompressionOptions? options) => CreateCompressionStream(output);
}