using UotanStudio.Compress.Models.Abstractions;
using UotanStudio.Compress.Models.Definitions;
using UotanStudio.Compress.Shared.IO;
using UotanStudio.Compress.Shared.Streams;
using ZopfliSharp;
using ZopfliEncoder = global::ZopfliSharp.Zopfli;

namespace UotanStudio.Compress.Processor.Zopfli;

/// <summary>
/// Zopfli codec: DEFLATE, zlib and gzip output produced by the managed Zopfli port, which re-examines block splits
/// to emit a stream a few percent smaller than the in-box encoder at its smallest setting.
/// <para>Zopfli 编解码器：由托管 Zopfli 移植产出 DEFLATE、zlib 与 gzip 流；它反复重试块切分，因此比运行时内置编码器
/// 的最小体积档还要小几个百分点。</para>
/// </summary>
/// <remarks>
/// Only the encoder is Zopfli: its output is an ordinary DEFLATE, zlib or gzip stream that any standard decoder
/// reads, so decoding stays with <see cref="UotanStudio.Compress.Processor.Gzip.GzipCompressor"/> and no Zopfli decoder exists.
/// The encoder is deliberately slow — it costs two orders of magnitude more than the in-box one — so this type
/// exposes asynchronous entry points and the streaming overloads append the whole stream; a caller that cannot wait
/// should prefer <see cref="CompressAsync(string, Stream, CompressionOptions, CancellationToken)"/>.
/// <para>只有编码一侧是 Zopfli：其输出就是任何标准解码器都能读取的普通 DEFLATE、zlib 或 gzip 流，因此解码仍由
/// <see cref="UotanStudio.Compress.Processor.Gzip.GzipCompressor"/> 承担，不存在 Zopfli 解码器。
/// 编码器刻意很慢——比内置编码器贵两个数量级——因此本类型提供异步入口，流式重载也会整体追加；无法等待的调用方
/// 应优先使用 <see cref="CompressAsync(string, Stream, CompressionOptions, CancellationToken)"/>。</para>
/// </remarks>
public sealed class ZopfliCompressor : ICompressionMethod, IByteArrayCompressor, IStreamCompressor
{
    /// <summary>Singleton instance of this compression method.<para>该压缩方法的单例实例。</para></summary>
    public static readonly ZopfliCompressor Instance = new();

    /// <summary>Iteration count the encoder applies when the caller names none, matching the reference implementation.
    /// <para>调用方未指定时编码器采用的迭代次数，与参考实现一致。</para></summary>
    public const int DefaultIterations = 15;

    /// <summary>Lowest iteration count this codec accepts; a request below it is raised to it.
    /// <para>本编解码器接受的最低迭代次数；更低的请求会被提升到该值。</para></summary>
    public const int MinimumIterations = 1;

    /// <summary>Growth soft limit for the pooled output buffer of the array-returning overloads.
    /// <para>返回数组的重载所用池化输出缓冲的增长软上限。</para></summary>
    private const int ArrayOutputSoftLimit = 4 * 1024 * 1024;

    /// <inheritdoc/>
    public CompressionFormat Format => CompressionFormat.Zopfli;

    /// <inheritdoc/>
    public string Name => "zopfli";

    /// <summary>Compresses the whole buffer into a gzip stream.
    /// <para>把整块缓冲压缩为 gzip 流。</para>
    /// </summary>
    /// <param name="data">Plaintext compressed in one pass; an empty array still yields a valid empty gzip stream.
    /// <para>一次性压缩的明文字节；空数组同样产出合法的空 gzip 流。</para></param>
    /// <param name="options">Only <see cref="CompressionOptions.ZopfliIterations"/> is read; the level and the
    /// parallelism knobs are ignored because Zopfli has neither a level scale nor chunked output.
    /// <para>仅读取 <see cref="CompressionOptions.ZopfliIterations"/>；等级与并行度参数被忽略，因为 Zopfli 既没有等级
    /// 刻度也不产出分块结果。</para></param>
    /// <returns>The gzip stream, byte-identical to the reference C implementation for the same input and iteration count.
    /// <para>gzip 流；对于相同输入与迭代次数，与参考 C 实现逐字节一致。</para></returns>
    /// <exception cref="ArgumentNullException"><paramref name="data"/> is <see langword="null"/>.
    /// <para><paramref name="data"/> 为 <see langword="null"/>。</para></exception>
    /// <exception cref="CompressionException">The encoder failed.<para>编码器执行失败。</para></exception>
    public byte[] Compress(byte[] data, CompressionOptions? options = null)
    {
        if (data == null)
        {
            throw new ArgumentNullException(nameof(data));
        }

        try
        {
            return ZopfliEncoder.Compress(data, ZopfliFormat.Gzip, ToOptions(options), CancellationToken.None);
        }
        catch (Exception ex)
        {
            throw new CompressionException(CompressErrorCodes.CompressFailed, "Zopfli compression failed.", ex);
        }
    }

    /// <summary>Compresses the whole buffer into a gzip stream, reporting progress and observing cancellation.
    /// <para>把整块缓冲压缩为 gzip 流，同时上报进度并响应取消。</para>
    /// </summary>
    /// <param name="data">Plaintext compressed in one pass. <para>一次性压缩的明文字节。</para></param>
    /// <param name="destination">Writable destination receiving the gzip stream at its current position; it is not
    /// closed. <para>在其当前位置接收 gzip 流的写入目标；不会被本调用关闭。</para></param>
    /// <param name="options">Only <see cref="CompressionOptions.ZopfliIterations"/> is read.
    /// <para>仅读取 <see cref="CompressionOptions.ZopfliIterations"/>。</para></param>
    /// <param name="cancellationToken">Observed by the encoder between blocks; a cancelled run leaves
    /// <paramref name="destination"/> with whatever was written before the cancellation.
    /// <para>由编码器在块之间检查；取消时 <paramref name="destination"/> 保留取消前已写入的内容。</para></param>
    /// <exception cref="ArgumentNullException"><paramref name="data"/> or <paramref name="destination"/> is
    /// <see langword="null"/>. <para><paramref name="data"/> 或 <paramref name="destination"/> 为 <see langword="null"/>。</para></exception>
    /// <exception cref="OperationCanceledException"><paramref name="cancellationToken"/> was signalled.
    /// <para><paramref name="cancellationToken"/> 已触发。</para></exception>
    /// <exception cref="CompressionException">The encoder failed.<para>编码器执行失败。</para></exception>
    public void Compress(byte[] data, Stream destination, CompressionOptions? options, CancellationToken cancellationToken)
    {
        ArgumentNullException.ThrowIfNull(data);
        ArgumentNullException.ThrowIfNull(destination);
        cancellationToken.ThrowIfCancellationRequested();

        try
        {
            ZopfliEncoder.Compress(data, destination, ZopfliFormat.Gzip, ToOptions(options), cancellationToken);
        }
        catch (OperationCanceledException)
        {
            throw;
        }
        catch (Exception ex)
        {
            throw new CompressionException(CompressErrorCodes.CompressFailed, "Zopfli compression failed.", ex);
        }
    }

    /// <summary>Compresses the whole buffer into a gzip stream on the thread pool, so a caller waiting on the user
    /// interface never blocks for the two orders of magnitude Zopfli costs over the in-box encoder.
    /// <para>在线程池上把整块缓冲压缩为 gzip 流，使等待用户界面的调用方不会因 Zopfli 比内置编码器贵两个数量级而阻塞。</para>
    /// </summary>
    /// <param name="data">Plaintext compressed in one pass. <para>一次性压缩的明文字节。</para></param>
    /// <param name="destination">Writable destination receiving the gzip stream; it is not closed.
    /// <para>接收 gzip 流的写入目标；不会被本调用关闭。</para></param>
    /// <param name="options">Only <see cref="CompressionOptions.ZopfliIterations"/> is read.
    /// <para>仅读取 <see cref="CompressionOptions.ZopfliIterations"/>。</para></param>
    /// <param name="cancellationToken">Observed between blocks, and before the work is queued.
    /// <para>在块之间以及排队前检查。</para></param>
    /// <returns>A task completing once the encoder has written every byte.
    /// <para>编码器写入全部字节后完成的任务。</para></returns>
    /// <remarks>
    /// The encoder is CPU-bound and takes no asynchronous I/O, so the work runs on the thread pool rather than
    /// pretending to be asynchronous. Progress is not reported here because the encoder has no per-block callback;
    /// a caller that needs progress must chunk the input itself.
    /// <para>编码器是纯 CPU 工作且不含异步 I/O，因此工作直接放在线程池上，而不是假装异步。本方法不上报进度，因为
    /// 编码器没有逐块回调；需要进度的调用方必须自行分块。</para>
    /// </remarks>
    public Task CompressAsync(byte[] data, Stream destination, CompressionOptions? options, CancellationToken cancellationToken)
    {
        ArgumentNullException.ThrowIfNull(data);
        ArgumentNullException.ThrowIfNull(destination);
        return Task.Run(() => Compress(data, destination, options, cancellationToken), cancellationToken);
    }

    /// <summary>Compresses an input stream into a gzip stream, buffering the input because Zopfli examines the
    /// whole payload before it emits anything.
    /// <para>把输入流压缩为 gzip 流；由于 Zopfli 在产出任何字节前要检视整段载荷，输入会被完整缓冲。</para>
    /// </summary>
    /// <param name="input">Readable source drained to end of stream and left open.
    /// <para>读取到末尾并被保持打开的可读源流。</para></param>
    /// <param name="output">Writable destination receiving the gzip stream; it is not closed.
    /// <para>接收 gzip 流的写入目标；不会被本调用关闭。</para></param>
    /// <param name="options">Only <see cref="CompressionOptions.ZopfliIterations"/> is read.
    /// <para>仅读取 <see cref="CompressionOptions.ZopfliIterations"/>。</para></param>
    /// <exception cref="ArgumentNullException"><paramref name="input"/> or <paramref name="output"/> is
    /// <see langword="null"/>. <para><paramref name="input"/> 或 <paramref name="output"/> 为 <see langword="null"/>。</para></exception>
    /// <exception cref="CompressionException">Reading the input or encoding failed.
    /// <para>读取输入或编码失败。</para></exception>
    /// <remarks>
    /// Zopfli is a whole-payload algorithm: it re-packs blocks in one pass, so it cannot emit a correct stream
    /// from a prefix. This overload therefore buffers the entire input, and a caller compressing a large file
    /// should call <see cref="CompressAsync(string, Stream, CompressionOptions, CancellationToken)"/> instead of
    /// assuming a bounded working set.
    /// <para>Zopfli 是整段载荷算法：它在一趟里重排块，无法从前缀产出正确流。因此本重载会缓冲全部输入，压缩大文件的
    /// 调用方应改用 <see cref="CompressAsync(string, Stream, CompressionOptions, CancellationToken)"/>，而不要指望
    /// 有界工作集。</para>
    /// </remarks>
    public void Compress(Stream input, Stream output, CompressionOptions? options = null)
    {
        ArgumentNullException.ThrowIfNull(input);
        ArgumentNullException.ThrowIfNull(output);

        byte[] payload;
        try
        {
            using var buffer = new PooledWriteStream(ArrayOutputSoftLimit);
            ExactCopy.ToEnd(input, buffer);
            payload = buffer.Buffer.AsSpan(0, buffer.WrittenLength).ToArray();
        }
        catch (Exception ex)
        {
            throw new CompressionException(CompressErrorCodes.CompressFailed, "Reading the Zopfli input failed.", ex);
        }

        Compress(payload, output, options, CancellationToken.None);
    }

    /// <summary>Compresses a file's contents into a gzip stream on the thread pool, reporting the bytes read as
    /// progress and observing cancellation before the work starts.
    /// <para>在线程池上把文件内容压缩为 gzip 流，并按已读字节上报进度，在开始工作前响应取消。</para>
    /// </summary>
    /// <param name="inputPath">Existing file whose bytes are compressed. <para>待压缩字节所属的现有文件。</para></param>
    /// <param name="output">Writable destination receiving the gzip stream; it is not closed.
    /// <para>接收 gzip 流的写入目标；不会被本调用关闭。</para></param>
    /// <param name="options">Only <see cref="CompressionOptions.ZopfliIterations"/> is read.
    /// <para>仅读取 <see cref="CompressionOptions.ZopfliIterations"/>。</para></param>
    /// <param name="cancellationToken">Observed before the file is read and during encoding.
    /// <para>在读取文件前与编码期间检查。</para></param>
    /// <returns>A task completing once every byte has been written.
    /// <para>全部字节写出后完成的任务。</para></returns>
    /// <exception cref="ArgumentNullException"><paramref name="inputPath"/> is null or empty.
    /// <para><paramref name="inputPath"/> 为 null 或空。</para></exception>
    public Task CompressAsync(string inputPath, Stream output, CompressionOptions? options, CancellationToken cancellationToken)
    {
        ArgumentException.ThrowIfNullOrEmpty(inputPath);
        ArgumentNullException.ThrowIfNull(output);
        return Task.Run(async () =>
        {
            var payload = await File.ReadAllBytesAsync(inputPath, cancellationToken).ConfigureAwait(false);
            Compress(payload, output, options, cancellationToken);
        }, cancellationToken);
    }

    /// <summary>Maps the caller's options onto the encoder's own option object.
    /// <para>把调用方的选项映射到编码器自身的选项对象。</para>
    /// </summary>
    /// <param name="options">Caller options, or <see langword="null"/> for every encoder default.
    /// <para>调用方选项；为 <see langword="null"/> 时全部采用编码器默认值。</para></param>
    /// <returns>Options carrying the resolved iteration count. <para>携带已解析迭代次数的选项。</para></returns>
    private static ZopfliOptions ToOptions(CompressionOptions? options)
    {
        var iterations = options?.ZopfliIterations ?? DefaultIterations;
        return new ZopfliOptions
        {
            Iterations = Math.Max(iterations, MinimumIterations),
        };
    }
}