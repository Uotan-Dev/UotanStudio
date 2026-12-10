using System.Buffers.Binary;

using ALT = System.IO.Compression;

namespace UotanStudio.Compress.Methods.Lzma;

/// <summary>
/// LZMA coder over the Altemiq managed encoder, configured with exactly the coder-property axes the caller supplies:
/// an axis that is left out keeps the encoder default, because writing a default of ours would change the bytes a
/// format already committed to disk.
/// <para>LZMA coder，基于 Altemiq 托管编码器，只按调用方实际提供的编码器属性轴配置：未提供的属性轴保持编码器自身的
/// 默认值，因为由本库写入默认值会改变格式已经写入磁盘的字节。</para>
/// </summary>
/// <remarks>
/// Container framing deliberately stays with the caller. The single property byte, the LZMA-alone eight-byte
/// size field, the negated property byte MicroLZMA stores and the properties-then-size order a container writes are
/// format contracts; this type produces only the payload those frames wrap, and it never rewrites a property the
/// caller did not name.
/// The options object is immutable once an encoder is built, so every <see cref="Configure"/> call rebuilds the
/// encoder; that is exactly the pooled-encoder contract the callers rely on, because a reused coder must emit the
/// bytes a freshly constructed one emits.
/// The encoder exposes a match-finder choice instead of the reference algorithm selector, and this type always uses
/// the four-way binary tree finder, which was measured to emit the same bytes as the reference selector on every
/// level EROFS configures. The <c>algorithm</c> argument is therefore accepted and ignored.
/// The omitted-axis defaults are the reference encoder's own defaults (4 MiB dictionary, 32 fast bytes), not the
/// values EROFS writes explicitly, because the callers that omit an axis rely on those defaults for their bytes.
/// <para>容器封装刻意留给调用方。单个属性字节、LZMA-alone 的 8 字节大小字段、MicroLZMA 存储的属性取反字节，
/// 以及容器先写属性再写大小的顺序都是格式契约；本类型只产出这些封装所包裹的载荷，也不会改写调用方未点名的属性。
/// 选项对象在编码器构建后不可变，因此每次 <see cref="Configure"/> 都会重建编码器；这正是调用方依赖的池化契约，
/// 因为复用编码器必须产出与新建编码器相同的字节。
/// 编码器提供匹配查找器选择而不是参考实现的算法选择器，本类型固定使用四路二叉查找器——实测它在 EROFS 配置的每个等级上
/// 都与参考选择器产出相同字节。因此 <c>algorithm</c> 参数被接受但忽略。
/// 未提供属性轴时的默认值取参考编码器自身的默认值（4 MiB 字典、32 fast bytes），而不是 EROFS 显式写入的取值，
/// 因为省略该轴的调用方正是依赖这些默认值来产出它们的字节。</para>
/// </remarks>
public sealed class LzmaEncoder
{
    /// <summary>Dictionary bytes the reference encoder keeps when the caller names no dictionary axis.
    /// <para>调用方未指定字典轴时参考编码器保留的字典字节数。</para></summary>
    private const int DefaultDictionarySize = 1 << 22;

    /// <summary>Fast-byte count the reference encoder keeps when the caller names no fast-byte axis.
    /// <para>调用方未指定 fast-byte 轴时参考编码器保留的 fast-bytes 数量。</para></summary>
    private const int DefaultFastBytes = 32;

    private const int DefaultPosStateBits = 2;

    private const int DefaultLiteralContextBits = 3;

    private const int DefaultLiteralPositionBits = 0;

    private const int MaximumPositionStateBits = 4;

    private const int MaximumLiteralContextBits = 8;

    private const int MaximumLiteralPositionBits = 4;

    private const int MinimumFastBytes = 5;

    private const int MaximumFastBytes = 273;

    private const int MinimumDictionaryExponent = 12;

    private const int MaximumDictionaryExponent = 30;

    private readonly Lock _gate = new();

    private ALT.LzmaEncoder? _coder;

    private ALT.LzmaCompressionOptions? _options;

    private int _requestedDictionarySize = DefaultDictionarySize;

    /// <summary>Creates an encoder with the reference encoder defaults, which a pooled encoder cache needs before it can hand the instance to <see cref="Configure"/>.</summary>
    /// <para>以参考编码器的默认值创建编码器，池化编码器缓存需要它先实例化，再交给 <see cref="Configure"/> 配置。</para>
    public LzmaEncoder()
    {
        Configure();
    }

    /// <summary>Creates an encoder and hands it only the property axes that were supplied.
    /// <para>创建编码器，并只把实际提供的属性轴交给它。</para></summary>
    /// <param name="dictionarySize">Match-finder dictionary window in bytes, carried to the encoder by the largest
    /// power of two that does not exceed it. <para>匹配查找器的字典窗口大小（字节），按不超过它且最大的 2 的幂交给编码器。</para></param>
    /// <param name="posStateBits">Position state bits (pb) of the probability model.
    /// <para>概率模型的位置状态位数（pb）。</para></param>
    /// <param name="litContextBits">Literal context bits (lc) of the probability model.
    /// <para>概率模型的字面量上下文位数（lc）。</para></param>
    /// <param name="litPosBits">Literal position bits (lp) of the probability model.
    /// <para>概率模型的字面量位置位数（lp）。</para></param>
    /// <param name="algorithm">Encoder algorithm selector, accepted for source compatibility and ignored because the
    /// managed encoder always uses the four-way binary tree match finder.
    /// <para>编码器算法选择器，为源码兼容而接受并被忽略，因为托管编码器固定使用四路二叉匹配查找器。</para></param>
    /// <param name="numFastBytes">Number of bytes the match finder tries to extend, bounded to the range the encoder accepts.
    /// <para>匹配查找器尝试延伸的字节数，限定在编码器接受的范围内。</para></param>
    /// <param name="endMarker">Whether the encoded stream terminates with an end marker instead of a size declared outside this coder.
    /// <para>编码流是否以结束标记收尾，而不是依赖本 coder 之外声明的大小。</para></param>
    public LzmaEncoder(
        int? dictionarySize = null,
        int? posStateBits = null,
        int? litContextBits = null,
        int? litPosBits = null,
        int? algorithm = null,
        int? numFastBytes = null,
        bool? endMarker = null)
    {
        Configure(dictionarySize, posStateBits, litContextBits, litPosBits, algorithm, numFastBytes, endMarker);
    }

    /// <summary>Re-applies the coder properties on a retained encoder, so a pooled encoder can serve the next frame's level and dictionary.
    /// <para>在保留的编码器上重新应用编码属性，使池化编码器可以服务下一帧的等级与字典。</para></summary>
    /// <param name="dictionarySize">Match-finder dictionary window in bytes. <para>匹配查找器的字典窗口字节数。</para></param>
    /// <param name="posStateBits">Position state bits (pb). <para>位置状态位数（pb）。</para></param>
    /// <param name="litContextBits">Literal context bits (lc). <para>字面量上下文位数（lc）。</para></param>
    /// <param name="litPosBits">Literal position bits (lp). <para>字面量位置位数（lp）。</para></param>
    /// <param name="algorithm">Encoder algorithm selector, accepted and ignored. <para>编码器算法选择器，接受但忽略。</para></param>
    /// <param name="numFastBytes">Bytes the match finder tries to extend. <para>匹配查找器尝试延伸的字节数。</para></param>
    /// <param name="endMarker">Whether the stream ends with an end marker. <para>流是否以结束标记收尾。</para></param>
    public void Configure(
        int? dictionarySize = null,
        int? posStateBits = null,
        int? litContextBits = null,
        int? litPosBits = null,
        int? algorithm = null,
        int? numFastBytes = null,
        bool? endMarker = null)
    {
        var options = new ALT.LzmaCompressionOptions
        {
            Dictionary = DictionaryExponent(dictionarySize ?? DefaultDictionarySize),
            PositionStateBits = Math.Clamp(posStateBits ?? DefaultPosStateBits, 0, MaximumPositionStateBits),
            LiteralContextBits = Math.Clamp(litContextBits ?? DefaultLiteralContextBits, 0, MaximumLiteralContextBits),
            LiteralPositionBits = Math.Clamp(litPosBits ?? DefaultLiteralPositionBits, 0, MaximumLiteralPositionBits),
            FastBytes = Math.Clamp(numFastBytes ?? DefaultFastBytes, MinimumFastBytes, MaximumFastBytes),
            MatchFinder = ALT.LzmaMatchFinder.BinaryTree4,
            EndMarker = endMarker ?? false,
        };

        _options = options;
        _requestedDictionarySize = dictionarySize ?? DefaultDictionarySize;

        lock (_gate)
        {
            _coder = new ALT.LzmaEncoder(options);
        }
    }

    /// <summary>
    /// Writes the five coder-properties byte the encoder derives from the configured axes.
    /// <para>写出编码器依据已配置属性轴得出的 5 字节编码器属性。</para>
    /// </summary>
    /// <param name="output">Stream receiving the five bytes at its current position and left open by this
    /// call. <para>在其当前位置接收这 5 个字节、且本调用不会关闭的流。</para></param>
    /// <exception cref="ArgumentNullException"><paramref name="output"/> is <see langword="null"/>.
    /// <para><paramref name="output"/> 为 <see langword="null"/>。</para></exception>
    public void WriteCoderProperties(Stream output)
    {
        ArgumentNullException.ThrowIfNull(output);
        lock (_gate)
        {
            var options = RequireOptions();
            if (IsPowerOfTwo(_requestedDictionarySize))
            {
                RequireCoder().WriteCoderProperties(output);
                return;
            }

            // The managed encoder can only express a power-of-two window, so a recorded dictionary that is not one keeps
            // its own exact value in the property byte while the encoder runs with the round-up window. A frame no longer
            // than the rounded-down window cannot reference past that extent, so its payload stays byte-identical to the
            // reference encoder; a frame that outgrows it is the one case this coder cannot reproduce, which is why every
            // frame-producing caller (EROFS) caps the dictionary to the frame first.
            Span<byte> properties = stackalloc byte[5];
            properties[0] = (byte)(((options.PositionStateBits * 5) + options.LiteralPositionBits) * 9 + options.LiteralContextBits);
            BinaryPrimitives.WriteUInt32LittleEndian(properties[1..], (uint)_requestedDictionarySize);
            output.Write(properties);
        }
    }

    /// <summary>Encodes the input stream into the output stream with the configured axes.
    /// <para>按已配置的属性轴把输入流编码写入输出流。</para> </summary>
    /// <param name="input">Stream supplying the plaintext; it is consumed from its current position and left open.
    /// <para>提供明文的流；从其当前位置开始消费，调用后保持打开。</para> </param>
    /// <param name="output">Stream receiving the encoded bytes at its current position and left open.
    /// <para>在其当前位置接收编码字节、且本调用不会关闭的流。</para> </param>
    /// <param name="inSize">Number of plaintext bytes the encoder may read, or <c>-1</c> for "unknown", which drains the whole stream;
    /// a bounded value is enforced by presenting the encoder a stream that ends there.
    /// <para>编码器可以读取的明文字节数；<c>-1</c> 表示未知，此时读完整条流；有界取值通过向编码器呈现一条在该处结束的流来强制。</para> </param>
    /// <param name="outSize">Number of plaintext bytes the encoder is allowed to encode, or <c>-1</c> for "unknown"; a fixed-size stream without an end marker passes the exact input length here.
    /// <para>允许编码器编码的明文字节数；<c>-1</c> 表示未知；不带结束标记的定长流在此传入精确的输入长度。</para> </param>
    /// <exception cref="ArgumentNullException"><paramref name="input"/> or <paramref name="output"/> is <see langword="null"/>.
    /// <para><paramref name="input"/> 或 <paramref name="output"/> 为 <see langword="null"/>。</para> </exception>
    public void Code(Stream input, Stream output, long inSize, long outSize)
    {
        ArgumentNullException.ThrowIfNull(input);
        ArgumentNullException.ThrowIfNull(output);

        // The managed encoder always drains the stream it is handed, so a bounded read is expressed by presenting a
        // stream that reports end of data at the declared byte count instead of by passing a size argument.
        var source = inSize < 0 ? input : new BoundedReadStream(input, inSize);
        lock (_gate)
        {
            // A reused managed encoder keeps internal match-finder state between runs, so every encode starts
            // from a fresh instance built from the same options; that is what makes a pooled encoder emit the
            // bytes a newly constructed one emits.
            _coder = new ALT.LzmaEncoder(RequireOptions());
            _coder.Compress(source, output, null);
        }
    }

    /// <summary>
    /// Maps a dictionary window in bytes to the encoder's logarithmic option: the smallest exponent whose power of two
    /// is at least the requested window, bounded to the range the encoder accepts. Rounding up keeps the match finder
    /// able to reach every position such a window permits, and reproduces the property byte a recorded
    /// non-power-of-two dictionary decodes back to.
    /// <para>把字典窗口字节数映射到编码器的对数选项：取其 2 的幂不小于请求窗口的最小指数，并限定在编码器接受的范围内。
    /// 向上取整才能让匹配查找器到达该窗口允许的全部位置，也才能复现非 2 的幂字典解码回来的属性字节。</para>
    /// </summary>
    /// <param name="dictionarySize">Requested dictionary window in bytes. <para>请求的字典窗口字节数。</para></param>
    /// <returns>The exponent handed to the encoder, within its accepted range. <para>交给编码器的指数，位于其接受范围内。</para></returns>
    private static int DictionaryExponent(int dictionarySize)
    {
        var exponent = 0;
        while (exponent < MaximumDictionaryExponent && (1L << exponent) < dictionarySize)
        {
            exponent++;
        }

        return Math.Clamp(exponent, MinimumDictionaryExponent, MaximumDictionaryExponent);
    }

    /// <summary>Reports whether a byte count is a power of two, which is when the encoder can express it directly.
    /// <para>判断字节数是否为 2 的幂；只有这时编码器才能直接表达它。</para></summary>
    /// <param name="value">Byte count to test. <para>待检查的字节数。</para></param>
    /// <returns><see langword="true"/> when the value is a power of two. <para>该值为 2 的幂时返回 <see langword="true"/>。</para></returns>
    private static bool IsPowerOfTwo(int value) => value > 0 && (value & (value - 1)) == 0;

    private ALT.LzmaEncoder RequireCoder()
        => _coder ?? throw new InvalidOperationException("The LZMA encoder was not configured.");

    private ALT.LzmaCompressionOptions RequireOptions()
        => _options ?? throw new InvalidOperationException("The LZMA encoder was not configured.");
}

/// <summary>
/// Read-only view that reports end of data after a fixed byte count, used to give the encoder the bounded input a
/// declared size describes without copying the bytes.
/// <para>在固定字节数之后报告数据结束的只读视图，用于在不复制字节的前提下，把声明大小所描述的有界输入交给编码器。</para>
/// </summary>
/// <remarks>
/// Disposing this view leaves the caller's stream open, because the stream is only borrowed for one encode.
/// <para>释放该视图不会关闭调用方的流，因为该流只在一次编码期间被借用。</para>
/// </remarks>
internal sealed class BoundedReadStream : Stream
{
    private readonly Stream _inner;

    private readonly long _limit;

    private long _read;

    /// <summary>Wraps the stream so it yields at most the given number of bytes.
    /// <para>包装该流，使其最多产出给定数量的字节。</para></summary>
    /// <param name="inner">Stream the bytes come from; it is not owned by this view.
    /// <para>提供字节的流；本视图不拥有它。</para></param>
    /// <param name="limit">Byte count after which this view reports end of data.
    /// <para>本视图报告数据结束的字节数。</para></param>
    public BoundedReadStream(Stream inner, long limit)
    {
        _inner = inner;
        _limit = limit;
    }

    /// <inheritdoc/>
    public override bool CanRead => true;

    /// <inheritdoc/>
    public override bool CanSeek => false;

    /// <inheritdoc/>
    public override bool CanWrite => false;

    /// <inheritdoc/>
    public override long Length => _limit;

    /// <inheritdoc/>
    public override long Position
    {
        get => _read;
        set => throw new NotSupportedException();
    }

    /// <inheritdoc/>
    public override void Flush()
    {
    }

    /// <inheritdoc/>
    public override int Read(byte[] buffer, int offset, int count) => Read(buffer.AsSpan(offset, count));

    /// <inheritdoc/>
    public override int Read(Span<byte> buffer)
    {
        var remaining = _limit - _read;
        if (remaining <= 0)
        {
            return 0;
        }

        var wanted = (int)Math.Min(buffer.Length, remaining);
        var read = _inner.Read(buffer[..wanted]);
        _read += read;
        return read;
    }

    /// <inheritdoc/>
    public override long Seek(long offset, SeekOrigin origin) => throw new NotSupportedException();

    /// <inheritdoc/>
    public override void SetLength(long value) => throw new NotSupportedException();

    /// <inheritdoc/>
    public override void Write(byte[] buffer, int offset, int count) => throw new NotSupportedException();
}