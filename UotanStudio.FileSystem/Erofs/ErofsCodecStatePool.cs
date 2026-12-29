using System.Collections.Concurrent;
using UotanStudio.Compress.Processor.KiteDeflate;
using UotanStudio.Compress.Processor.Zstd;
using ErofsLzmaDecoder = UotanStudio.Compress.Processor.Lzma.LzmaDecoder;
using ErofsLzmaEncoder = UotanStudio.Compress.Processor.Lzma.LzmaEncoder;

namespace UotanStudio.FileSystem.Erofs;

internal sealed class ErofsEncoderContext : IDisposable
{
    private const int RetainedZstdConfigurations = 2;

    internal const int KiteDictionarySize = 1 << 15;

    private const int RetainedKiteLevels = 2;

    private const int LzmaOutputRetentionLimit = 256 * 1024;

    private const int LargeLzmaDictionarySize = 256 * 1024;

    private readonly Dictionary<(int Level, int WindowLog), ZstdEncoder> _zstd = [];
    private readonly Queue<(int Level, int WindowLog)> _zstdOrder = new();
    private readonly Dictionary<int, KiteDeflateEncoder> _kite = [];
    private readonly Queue<int> _kiteOrder = new();
    private ErofsLzmaEncoder? _lzma;
    private int _lzmaLevel = int.MinValue;
    private int _lzmaDictionarySize = int.MinValue;
    private MemoryStream? _lzmaOutput;

    /// <summary>
    /// Returns the ZSTD compressor configured for the requested level and window log, keeping the compressors
    /// of the last few distinct pairs so switching between the compression options of two nodes does not
    /// rebuild them. A compressor is never reconfigured: the level is fixed for a compressor's lifetime and
    /// a window log left over from another level would silently change the emitted frame, so each pair gets
    /// its own instance and the least recently used one is disposed when the retained set is full.
    /// <para>返回按请求级别与窗口对数配置的 ZSTD 压缩器，并保留最近若干个不同组合的压缩器，使两个节点的压缩选项
    /// 交替时不致重建。压缩器从不被重新配置：级别在其生命周期内固定，且另一级别遗留的窗口对数会悄悄改变输出的帧，
    /// 因此每个组合各持一个实例，保留集满时释放最久未用的那个。</para>
    /// </summary>
    /// <param name="level">Compression level already clamped to the range the zstd engine accepts.
    /// <para>已截断到 zstd 引擎接受区间的压缩级别。</para></param>
    /// <param name="windowLog">Frame window log to apply, or <c>0</c> for the level's own default.
    /// <para>要写入的帧窗口对数；为 <c>0</c> 时使用该级别自身的默认值。</para></param>
    /// <returns>A compressor owned by this context. <para>由本上下文持有的压缩器。</para></returns>
    internal ZstdEncoder RentZstd(int level, int windowLog)
    {
        var key = (level, windowLog);
        if (_zstd.TryGetValue(key, out var retained))
        {
            return retained;
        }

        var compressor = new ZstdEncoder(level, windowLog: windowLog);

        _zstd[key] = compressor;
        _zstdOrder.Enqueue(key);
        if (_zstdOrder.Count > RetainedZstdConfigurations
            && _zstd.Remove(_zstdOrder.Dequeue(), out var evicted))
        {
            evicted.Dispose();
        }

        return compressor;
    }

    /// <summary>
    /// Returns a reusable DEFLATE encoder for the requested level. Each call resets the match state and uses a fixed <see cref="KiteDictionarySize"/> window.
    /// <para>返回指定等级的可复用 DEFLATE 编码器。每次调用重置匹配状态，并使用固定的 <see cref="KiteDictionarySize"/> 窗口。</para>
    /// </summary>
    /// <param name="level">Compression level already clamped to the 1-9 range the encoder accepts.
    /// <para>已截断到编码器接受区间 1-9 的压缩级别。</para></param>
    /// <returns>An encoder owned by this context. <para>由本上下文持有的编码器。</para></returns>
    internal KiteDeflateEncoder RentKite(int level)
    {
        if (_kite.TryGetValue(level, out var retained))
        {
            return retained;
        }

        var encoder = new KiteDeflateEncoder(level, KiteDictionarySize);

        _kite[level] = encoder;
        _kiteOrder.Enqueue(level);
        if (_kiteOrder.Count > RetainedKiteLevels)
        {
            _kite.Remove(_kiteOrder.Dequeue());
        }

        return encoder;
    }

    /// <summary>
    /// Returns the retained MicroLZMA encoder configured for the requested level and frame-capped dictionary
    /// size. The coder properties are re-applied only when that pair changes, because the planning loop
    /// probes spans that often share a dictionary size; re-applying unchanged values is equivalent to
    /// skipping the call, so this does not alter the emitted bytes. The managed LZMA match finder still rebuilds
    /// its dictionary-sized structures when the pair does change (the planner caps the dictionary to each
    /// frame, so alternating frame lengths do), which is the setup cost this reuse cannot remove without a
    /// native encoder.
    /// <para>返回按请求等级与按帧长封顶的字典大小配置的保留 MicroLZMA 编码器。仅当该组合变化时才重新应用编码属性，
    /// 因为规划循环探测的跨度往往共享同一字典大小；应用相同取值等价于跳过调用，因此不会改变输出字节。组合确实变化时
    /// 托管 LZMA 编解码器的匹配查找器仍会重建与字典等大的结构（规划器按每个帧封顶字典，因此帧长交替时就会发生），这是不留用
    /// 原生编码器时无法消除的准备成本。</para>
    /// </summary>
    /// <param name="compressionLevel">Level selecting the LZMA algorithm and fast-byte count.
    /// <para>选择 LZMA 算法与 fast-bytes 数量的等级。</para></param>
    /// <param name="dictionarySize">Dictionary size in bytes already capped to the frame length.
    /// <para>已按帧长封顶的字典字节数。</para></param>
    /// <returns>The encoder this context owns until it is disposed.
    /// <para>由本上下文持有至其被释放的编码器。</para></returns>
    internal ErofsLzmaEncoder RentLzma(int compressionLevel, int dictionarySize)
    {
        var encoder = _lzma;
        if (encoder is null)
        {
            encoder = new ErofsLzmaEncoder();
            ErofsCompression.ConfigureLzmaEncoder(encoder, compressionLevel, dictionarySize);
            _lzma = encoder;
            _lzmaLevel = compressionLevel;
            _lzmaDictionarySize = dictionarySize;
            return encoder;
        }

        if (compressionLevel != _lzmaLevel || dictionarySize != _lzmaDictionarySize)
        {
            ErofsCompression.ConfigureLzmaEncoder(encoder, compressionLevel, dictionarySize);
            _lzmaLevel = compressionLevel;
            _lzmaDictionarySize = dictionarySize;
        }

        return encoder;
    }

    internal MemoryStream LzmaOutput => _lzmaOutput ??= new MemoryStream();

    /// <summary>
    /// Releases the MicroLZMA intermediate buffer once it grew past <see cref="LzmaOutputRetentionLimit"/>, so
    /// a worker that encoded one large frame does not carry that allocation for the rest of its life. Smaller
    /// buffers are kept for reuse.
    /// <para>MicroLZMA 中间缓冲超过 <see cref="LzmaOutputRetentionLimit"/> 后将其释放，使编码过一次大帧的工作者
    /// 不会在余生一直携带该分配；更小的缓冲保留复用。</para>
    /// </summary>
    internal void TrimLzmaOutput()
    {
        var output = _lzmaOutput;
        if (output is null || output.Capacity <= LzmaOutputRetentionLimit)
        {
            return;
        }

        output.SetLength(0);
        output.Capacity = 0;
    }

    /// <summary>
    /// Drops the retained MicroLZMA encoder when its last dictionary was large enough to keep a multi-megabyte
    /// match-finder working set. The next encode creates a fresh encoder and applies that frame's own level and
    /// dictionary, so this changes only the retained working set, never the emitted bytes.
    /// <para>当保留 MicroLZMA 编码器上一次使用的字典大到会留下数兆字节的匹配查找器工作集时将其丢弃。下一次编码会新建
    /// 编码器并应用该帧自身的等级与字典，因此改变的只是保留的工作集，绝不会改变输出字节。</para>
    /// </summary>
    internal void TrimLargeLzmaState()
    {
        TrimLzmaOutput();
        if (_lzmaDictionarySize < LargeLzmaDictionarySize)
        {
            return;
        }

        _lzma = null;
        _lzmaLevel = int.MinValue;
        _lzmaDictionarySize = int.MinValue;
    }

    /// <inheritdoc />
    public void Dispose()
    {
        foreach (var compressor in _zstd.Values)
        {
            compressor.Dispose();
        }

        _zstd.Clear();
        _zstdOrder.Clear();
        _kite.Clear();
        _kiteOrder.Clear();
        _lzma = null;
        _lzmaLevel = int.MinValue;
        _lzmaDictionarySize = int.MinValue;
        _lzmaOutput?.Dispose();
        _lzmaOutput = null;
    }
}

internal sealed class ErofsCodecStatePool : IDisposable
{
    private readonly ConcurrentQueue<ErofsEncoderContext> _idle = new();

    /// <summary>
    /// Borrows an idle encoder context, or allocates one when the pool is empty.
    /// <para>借用空闲的编码器上下文；池为空时新建一个。</para>
    /// </summary>
    /// <returns>A context the caller owns until <see cref="Return"/>.
    /// <para>由调用方持有至 <see cref="Return"/> 为止的上下文。</para></returns>
    internal ErofsEncoderContext Rent() => _idle.TryDequeue(out var context) ? context : new ErofsEncoderContext();

    /// <summary>
    /// Returns a borrowed context, disposing it when the pool already holds one per worker. A context that
    /// grew a large MicroLZMA working set is trimmed first, so a payload with big frames cannot pin that
    /// allocation in the pool.
    /// <para>归还借出的上下文；池中已按工作者数量存满时直接释放。曾增长出大 MicroLZMA 工作集的上下文会先被裁剪，
    /// 因此含大帧的负载不会把该分配长期留在池中。</para>
    /// </summary>
    /// <param name="context">Context obtained from <see cref="Rent"/>.
    /// <para>由 <see cref="Rent"/> 取得的上下文。</para></param>
    internal void Return(ErofsEncoderContext context)
    {
        if (_idle.Count >= Core.FirmwareParallelism.MaximumWorkers)
        {
            context.Dispose();
            return;
        }

        context.TrimLargeLzmaState();
        _idle.Enqueue(context);
    }

    /// <inheritdoc />
    public void Dispose()
    {
        while (_idle.TryDequeue(out var context))
        {
            context.Dispose();
        }
    }
}

internal sealed class ErofsDecoderContext
{
    private ZstdDecoder? _zstd;
    private int _zstdWindowLog = int.MinValue;
    private ErofsLzmaDecoder? _lzma;

    /// <summary>
    /// Returns the ZSTD decompressor constrained to the requested window log, replacing the retained one when
    /// the log changes. A larger window log than the previous frame's would otherwise be clamped by the stale
    /// maximum and reject a valid frame.
    /// <para>返回按请求窗口对数约束的 ZSTD 解压器；对数变化时替换保留的解压器。否则上一次的过小上限会把新帧的窗口
    /// 截断并拒绝一个合法帧。</para>
    /// </summary>
    /// <param name="windowLog">Maximum window log to apply, or <c>0</c> for the decoder default.
    /// <para>要施加的最大窗口对数；为 <c>0</c> 时使用解码器默认值。</para></param>
    /// <returns>A decompressor owned by this context. <para>由本上下文持有的解压器。</para></returns>
    internal ZstdDecoder RentZstd(int windowLog)
    {
        if (_zstd is null || _zstdWindowLog != windowLog)
        {
            _zstd?.Dispose();
            _zstd = new ZstdDecoder(maximumWindowLog: windowLog);

            _zstdWindowLog = windowLog;
        }

        return _zstd;
    }

    internal ErofsLzmaDecoder LzmaDecoder => _lzma ??= new ErofsLzmaDecoder();

    internal byte[] LzmaProperties { get; } = new byte[5];

    /// <summary>Releases the retained ZSTD decompressor. <para>释放保留的 ZSTD 解压器。</para></summary>
    internal void Dispose()
    {
        _zstd?.Dispose();
        _zstd = null;
    }
}

internal sealed class ErofsDecoderStatePool : IDisposable
{
    private readonly ConcurrentQueue<ErofsDecoderContext> _idle = new();

    /// <summary>
    /// Borrows an idle decoder context, or allocates one when the pool is empty.
    /// <para>借用空闲的解码器上下文；池为空时新建一个。</para>
    /// </summary>
    /// <returns>A context the caller owns until <see cref="Return"/>.
    /// <para>由调用方持有至 <see cref="Return"/> 为止的上下文。</para></returns>
    internal ErofsDecoderContext Rent() => _idle.TryDequeue(out var context) ? context : new ErofsDecoderContext();

    /// <summary>
    /// Returns a borrowed context, disposing it when the pool already holds one per worker.
    /// <para>归还借出的上下文；池中已按工作者数量存满时直接释放。</para>
    /// </summary>
    /// <param name="context">Context obtained from <see cref="Rent"/>.
    /// <para>由 <see cref="Rent"/> 取得的上下文。</para></param>
    internal void Return(ErofsDecoderContext context)
    {
        if (_idle.Count >= Core.FirmwareParallelism.MaximumWorkers)
        {
            context.Dispose();
            return;
        }

        _idle.Enqueue(context);
    }

    /// <inheritdoc />
    public void Dispose()
    {
        while (_idle.TryDequeue(out var context))
        {
            context.Dispose();
        }
    }
}