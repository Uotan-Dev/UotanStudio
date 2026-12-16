using System.Buffers;
using System.IO.Compression;
using UotanStudio.Compress.Models.Definitions;

namespace UotanStudio.Compress.Processor.Zstd;

/// <summary>
/// Reusable Zstandard frame encoder that carries a compression level, an optional external dictionary and the
/// frame checksum flag, so a format that emits one frame per block does not build its own engine context.
/// <para>可复用的 Zstandard 帧编码器，承载压缩级别、可选外部字典与帧校验标志，使按块输出帧的格式无需自行构建
/// 引擎上下文。</para>
/// </summary>
/// <remarks>
/// Context parameters are fixed at construction, which is why the checksum flag lives here rather than on the
/// method: the payload writer records a checksum in every frame it emits, and a per-call parameter would let a later
/// call silently drop it. Each call writes one complete frame from a freshly reset session, so a reused encoder
/// emits the same bytes as a freshly created one and no frame inherits another frame's session. One instance is not
/// thread-safe; create one per worker.
/// <para>上下文参数在构造时固定，因此校验标志放在这里而不是方法上：载荷写入器在每帧中记录校验和，逐调用参数会让
/// 后续调用静默丢掉它。每次调用都从全新重置的会话写出一个完整帧，因此复用的编码器与新建的编码器产出相同的
/// 字节，也没有帧会继承其他帧的会话。单个实例并非线程安全，请按工作者各建一个。</para>
/// </remarks>
public sealed class ZstdEncoder : IDisposable
{
    /// <summary>Lowest compression quality libzstd accepts, <c>ZSTD_minCLevel()</c>; a lower request clamps here.
    /// <para>libzstd 接受的最低压缩质量，即 <c>ZSTD_minCLevel()</c>；更低的请求会截断到这里。</para></summary>
    public const int MinimumQuality = -131072;

    /// <summary>Highest compression quality, <c>ZSTD_maxCLevel()</c>.
    /// <para>最高压缩质量，即 <c>ZSTD_maxCLevel()</c>。</para></summary>
    public const int MaximumQuality = 22;

    private ZstandardEncoder? _encoder;
    private ZstandardDictionary? _dictionary;
    private bool _disposed;

    /// <summary>
    /// Creates an encoder with the given level, dictionary and checksum flag.
    /// <para>按给定级别、字典与校验标志创建编码器。</para>
    /// </summary>
    /// <param name="level">Zstandard level clamped into the <c>-131072</c> to <c>22</c> range, libzstd's
    /// <c>ZSTD_minCLevel()</c> through <c>ZSTD_maxCLevel()</c>; <c>0</c> selects the engine default <c>3</c>, and
    /// negative levels select the fast strategy with an acceleration of approximately <c>-level</c>.
    /// <para>夹取到 <c>-131072</c> 至 <c>22</c> 区间（libzstd 的 <c>ZSTD_minCLevel()</c> 到
    /// <c>ZSTD_maxCLevel()</c>）的 Zstandard 级别；<c>0</c> 选择引擎默认值 <c>3</c>，负值选择快速策略并以约
    /// <c>-level</c> 的加速度运行。</para></param>
    /// <param name="dictionary">External raw content dictionary, empty for dictionary-free frames.
    /// <para>外部原始内容字典；无字典帧时为空。</para></param>
    /// <param name="checksum">Whether every emitted frame records the content checksum.
    /// <para>是否在每帧中记录内容校验和。</para></param>
    /// <param name="windowLog">Window log written into every frame header when it is at least <c>10</c>, the
    /// smallest window zstd encodes; <c>0</c> keeps the engine default window.
    /// <para>不小于 <c>10</c>（zstd 可编码的最小窗口）时写入每个帧头的窗口对数；<c>0</c> 保持引擎默认窗口。</para></param>
    /// <exception cref="CompressionException">The engine rejected the level, the dictionary or the flag.
    /// <para>引擎拒绝了级别、字典或标志。</para></exception>
    public ZstdEncoder(int level = 3, ReadOnlyMemory<byte> dictionary = default, bool checksum = false, int windowLog = 0)
    {
        try
        {
            var options = new ZstandardCompressionOptions
            {
                Quality = Math.Clamp(level, MinimumQuality, MaximumQuality),
                AppendChecksum = checksum,
                WindowLog2 = windowLog >= 10 ? windowLog : ZstandardCompressionOptions.DefaultWindowLog2,
            };
            if (!dictionary.IsEmpty)
            {
                _dictionary = ZstandardDictionary.Create(dictionary.Span);
                options.Dictionary = _dictionary;
            }

            _encoder = new ZstandardEncoder(options);
        }
        catch (Exception ex)
        {
            _dictionary?.Dispose();
            _encoder?.Dispose();
            throw new CompressionException(CompressErrorCodes.CompressFailed, "ZSTD frame encoder construction failed.", ex);
        }
    }

    /// <summary>
    /// Upper bound on the bytes <see cref="Compress"/> can write for a source of the given length.
    /// <para>指定长度源数据经 <see cref="Compress"/> 可能写出的字节数上界。</para>
    /// </summary>
    /// <param name="sourceLength">Source length in bytes, already bounded by the calling format.
    /// <para>源数据的字节长度，已由调用方格式限定。</para></param>
    /// <returns>The zstd compress bound, including frame header and checksum overhead.
    /// <para>zstd 压缩上界，含帧头与校验和开销。</para></returns>
    public static int MaximumCompressedSize(int sourceLength)
        => checked((int)ZstandardEncoder.GetMaxCompressedLength(sourceLength));

    /// <summary>
    /// Compresses one block into a single standalone frame.
    /// <para>把一块数据压缩为一个独立帧。</para>
    /// </summary>
    /// <param name="source">Block payload; an empty payload produces an empty frame body of zero bytes.
    /// <para>块载荷；空载荷产出零字节的空帧体。</para></param>
    /// <param name="destination">Destination span sized from <see cref="MaximumCompressedSize"/>.
    /// <para>按 <see cref="MaximumCompressedSize"/> 分配的目标区间。</para></param>
    /// <returns>Number of frame bytes written at the start of <paramref name="destination"/>.
    /// <para>写入 <paramref name="destination"/> 起始处的帧字节数。</para></returns>
    /// <exception cref="ObjectDisposedException">This encoder was released.
    /// <para>本编码器已被释放。</para></exception>
    /// <exception cref="CompressionException">The frame did not fit or the encoder failed.
    /// <para>帧无法容纳或编码器出错。</para></exception>
    public int Compress(ReadOnlySpan<byte> source, Span<byte> destination)
    {
        ObjectDisposedException.ThrowIf(_disposed, this);
        if (source.IsEmpty)
        {
            return 0;
        }

        var encoder = _encoder!;
        encoder.Reset();
        encoder.SetSourceLength(source.Length);
        var status = encoder.Compress(source, destination, out var consumed, out var written, isFinalBlock: true);
        if (status != OperationStatus.Done || consumed != source.Length)
        {
            throw new CompressionException(
                $"ZSTD frame compression did not fit {destination.Length} bytes. "
                + $"ZSTD 帧压缩无法装入 {destination.Length} 字节。");
        }

        return written;
    }

    /// <summary>Releases the zstd encoder context and any dictionary copy it holds.
    /// <para>释放 zstd 编码器上下文及其持有的字典副本。</para></summary>
    public void Dispose()
    {
        if (_disposed)
        {
            return;
        }

        _disposed = true;
        _encoder?.Dispose();
        _encoder = null;
        _dictionary?.Dispose();
        _dictionary = null;
    }
}