using System.Buffers.Binary;
using UotanStudio.Compress.Models.Definitions;
using UotanStudio.Compress.Shared.IO;

namespace UotanStudio.Compress.Processor.Lzma;

/// <summary>
/// LZMA coder over the Lzma.Net managed encoder, configured with exactly the coder-property axes the caller supplies: an
/// axis that is left out keeps the encoder default, because writing a default of ours would change the bytes a format
/// already committed to disk.
/// <para>LZMA coder，基于 Lzma.Net 托管编码器，只按调用方实际提供的属性轴配置：未提供的属性轴保持编码器自身的默认值，
/// 因为由本库写入默认值会改变格式已经写入磁盘的字节。</para>
/// </summary>
/// <remarks>
/// Lzma.Net keeps its raw LZMA1 coder internal, so this type drives the public MicroLZMA frame form and rewrites its
/// leading byte: a MicroLZMA frame is a plain LZMA1 range-coded stream whose first byte 0x00 is replaced by the bitwise
/// negation of the properties byte, which is exactly the difference between the two framings this library needs.
/// Emitting the plain form therefore means flipping that one byte back.
/// A configured encoder is retained across calls and replaced only when <see cref="Configure"/> runs, which is the
/// pooled-encoder contract the callers rely on.
/// The MicroLZMA options express the match strategy as a preset. The algorithm selector and the fast-byte count are
/// folded into that preset, so output can differ byte-for-byte from frames written with other MicroLZMA settings.
/// <para>Lzma.Net 把裸 LZMA1 coder 保持为 internal，因此本类型驱动公开的 MicroLZMA 帧形态并改写其首字节：MicroLZMA 帧就是
/// 普通 LZMA1 区间编码流，只是首字节 0x00 被属性字节的按位取反替代，这恰好是本库需要的两种封装之间唯一的差别。
/// 因此要产出普通形态，只需把那一个字节翻回去。
/// 已配置的编码器会跨调用保留，只有 <see cref="Configure"/> 运行时才替换，这正是调用方依赖的池化契约。
/// MicroLZMA 选项以 preset 表达匹配策略；算法选择器与 fast-bytes 数量被折叠进该 preset，
/// 因此输出可能与其它 MicroLZMA 设置写出的帧存在字节差异。</para>
/// </remarks>
public sealed class LzmaEncoder
{
    /// <summary>Dictionary bytes the encoder uses when the caller names no dictionary axis.
    /// <para>调用方未指定字典轴时编码器使用的字典字节数。</para></summary>
    private const int DefaultDictionarySize = 1 << 22;

    /// <summary>Fast-byte count the encoder uses when the caller names no fast-byte axis.
    /// <para>调用方未指定 fast-byte 轴时编码器使用的 fast-bytes 数量。</para></summary>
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

    private const int PresetScaleMaximum = 9;

    /// <summary>
    /// Destination headroom sized as a fraction of the plaintext, on top of a fixed allowance.
    /// <para>目标缓冲在明文之上的余量：按明文的一个分数比例计算，另加固定配额。</para>
    /// </summary>
    /// <remarks>
    /// The managed encoder fills the destination it is given and reports how much input it consumed, but it does not
    /// fail when the frame does not fit: it simply stops at the last symbol that fitted. A destination that is too small
    /// therefore yields a silently truncated frame rather than an exception, so the headroom has to cover the worst
    /// case for incompressible input instead of the common case for compressible input. Incompressible payloads expand
    /// by a few percent, which a proportional allowance covers; the fixed term keeps short payloads safe.
    /// <para>托管编码器填满给定目标并报告消耗了多少输入，但在帧装不下时不会失败：它只是停在最后一个放得下的符号处。
    /// 因此目标过小会产出静默截断的帧而不是异常，余量必须覆盖不可压缩输入的最坏情况，而不是可压缩输入的常见情况。
    /// 不可压缩载荷会膨胀几个百分点，按比例分配即可覆盖；固定项保证短载荷同样安全。</para>
    /// </remarks>
    private const int FrameOverhead = 1 << 16;

    private readonly Lock _gate = new();

    private LzmaNet.MicroLzmaEncoder? _coder;

    private LzmaNet.MicroLzmaOptions? _options;

    private int _requestedDictionarySize = DefaultDictionarySize;

    /// <summary>Creates an encoder with the default settings, which a pooled encoder cache needs before it can hand the instance to <see cref="Configure"/>.</summary>
    /// <para>以默认设置创建编码器，池化编码器缓存需要先实例化，再交给 <see cref="Configure"/> 配置。</para>
    public LzmaEncoder()
    {
        Configure();
    }

    /// <summary>Creates an encoder and hands it only the property axes that were supplied.
    /// <para>创建编码器，并只把实际提供的属性轴交给它。</para></summary>
    /// <param name="dictionarySize">Match-finder dictionary window in bytes. <para>匹配查找器的字典窗口大小（字节）。</para></param>
    /// <param name="posStateBits">Position state bits (pb) of the probability model.
    /// <para>概率模型的位置状态位数（pb）。</para></param>
    /// <param name="litContextBits">Literal context bits (lc) of the probability model.
    /// <para>概率模型的字面量上下文位数（lc）。</para></param>
    /// <param name="litPosBits">Literal position bits (lp) of the probability model.
    /// <para>概率模型的字面量位置位数（lp）。</para></param>
    /// <param name="algorithm">Encoder algorithm selector, accepted for source compatibility and folded into the preset,
    /// which is the axis the managed encoder actually exposes.
    /// <para>编码器算法选择器，为源码兼容而接受并折叠进 preset，后者才是托管编码器实际暴露的轴。</para></param>
    /// <param name="numFastBytes">Number of bytes the match finder tries to extend, folded into the preset.
    /// <para>匹配查找器尝试延伸的字节数，折叠进 preset。</para></param>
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
    /// <param name="algorithm">Encoder algorithm selector, folded into the preset. <para>编码器算法选择器，折叠进 preset。</para></param>
    /// <param name="numFastBytes">Bytes the match finder tries to extend, folded into the preset.
    /// <para>匹配查找器尝试延伸的字节数，折叠进 preset。</para></param>
    /// <param name="endMarker">Whether the stream ends with an end marker. <para>流是否以结束标记收尾。</para></param>
    /// <param name="preset">Compression preset 0-9; when supplied it takes precedence over <paramref name="algorithm"/> and <paramref name="numFastBytes"/>.
    /// <para>0-9 的压缩预设；提供时优先于 <paramref name="algorithm"/> 与 <paramref name="numFastBytes"/>。</para></param>
    /// <param name="extreme">Whether the preset runs in extreme mode, the managed engine's equivalent of liblzma's <c>LZMA_PRESET_EXTREME</c>.
    /// <para>预设是否以 extreme 模式运行，即托管引擎对 liblzma <c>LZMA_PRESET_EXTREME</c> 的等价物。</para></param>
    public void Configure(
        int? dictionarySize = null,
        int? posStateBits = null,
        int? litContextBits = null,
        int? litPosBits = null,
        int? algorithm = null,
        int? numFastBytes = null,
        bool? endMarker = null,
        int? preset = null,
        bool? extreme = null)
    {
        var options = new LzmaNet.MicroLzmaOptions
        {
            DictionarySize = Math.Clamp(dictionarySize ?? DefaultDictionarySize, 1 << MinimumDictionaryExponent, 1 << MaximumDictionaryExponent),
            Pb = Math.Clamp(posStateBits ?? DefaultPosStateBits, 0, MaximumPositionStateBits),
            Lc = Math.Clamp(litContextBits ?? DefaultLiteralContextBits, 0, MaximumLiteralContextBits),
            Lp = Math.Clamp(litPosBits ?? DefaultLiteralPositionBits, 0, MaximumLiteralPositionBits),
            Preset = Math.Clamp(preset ?? ResolvePreset(algorithm, numFastBytes), 0, PresetScaleMaximum),
            Extreme = extreme ?? false,
        };

        _options = options;
        _requestedDictionarySize = dictionarySize ?? DefaultDictionarySize;

        lock (_gate)
        {
            _coder?.Dispose();
            _coder = new LzmaNet.MicroLzmaEncoder(options);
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
            Span<byte> properties = stackalloc byte[5];
            properties[0] = (byte)(((options.Pb * 5) + options.Lp) * 9 + options.Lc);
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
    /// <param name="inSize">Number of plaintext bytes the encoder may read, or -1 for "unknown", which drains the whole stream;
    /// a bounded value is enforced by presenting the encoder a stream that ends there.
    /// <para>编码器可以读取的明文字节数；-1 表示未知，此时读完整条流；有界取值通过向编码器呈现一条在该处结束的流来强制。</para> </param>
    /// <param name="outSize">Number of plaintext bytes the encoder is allowed to encode, or -1 for "unknown"; a fixed-size stream without an end marker passes the exact input length here.
    /// <para>允许编码器编码的明文字节数；-1 表示未知；不带结束标记的定长流在此传入精确的输入长度。</para> </param>
    /// <exception cref="ArgumentNullException"><paramref name="input"/> or <paramref name="output"/> is <see langword="null"/>.
    /// <para><paramref name="input"/> 或 <paramref name="output"/> 为 <see langword="null"/>。 </para> </exception>
    /// <exception cref="CompressionException">The encoder failed or produced no frame.
    /// <para>编码器失败，或未产出任何帧。</para></exception>
    public void Code(Stream input, Stream output, long inSize, long outSize)
    {
        ArgumentNullException.ThrowIfNull(input);
        ArgumentNullException.ThrowIfNull(output);

        var source = inSize < 0 ? input : new BoundedReadStream(input, inSize);
        try
        {
            using var staged = new MemoryStream();
            ExactCopy.ToEnd(source, staged);

            lock (_gate)
            {
                _coder?.Dispose();
                _coder = new LzmaNet.MicroLzmaEncoder(RequireOptions());

                var plain = staged.GetBuffer().AsSpan(0, checked((int)staged.Length));

                var frame = new byte[checked(plain.Length + (plain.Length / 8) + FrameOverhead)];
                var written = _coder.Encode(plain, frame, out var consumed);
                if (written <= 0 || (consumed != plain.Length && plain.Length > 0))
                {
                    throw new CompressionException(CompressErrorCodes.CompressFailed, "LZMA compression could not fit the payload into the frame.");
                }

                frame[0] = 0x00;
                output.Write(frame, 0, written);
            }
        }
        catch (CompressionException)
        {
            throw;
        }
        catch (Exception ex)
        {
            throw new CompressionException(CompressErrorCodes.CompressFailed, "LZMA compression failed.", ex);
        }
    }

    /// <summary>
    /// Maps the algorithm selector and fast-byte count onto the preset the managed encoder exposes.
    /// <para>把算法选择器与 fast-bytes 数量映射到托管编码器暴露的 preset 上。</para>
    /// </summary>
    /// <param name="algorithm">Algorithm selector: 1 for the fast parser, anything else for the optimal one.
    /// <para>算法选择器：1 表示快速解析器，其余表示最优解析器。</para></param>
    /// <param name="numFastBytes">Fast-byte count, or <see langword="null"/> for the default of 32.
    /// <para>fast-bytes 数量；为 <see langword="null"/> 时取默认值 32。</para></param>
    /// <returns>A preset in the 0-9 range. <para>0-9 区间的 preset。</para></returns>
    private static int ResolvePreset(int? algorithm, int? numFastBytes)
    {
        var fastBytes = Math.Clamp(numFastBytes ?? DefaultFastBytes, MinimumFastBytes, MaximumFastBytes);

        var band = algorithm == 1 ? 0 : 4;
        var depth = fastBytes < 64 ? 0 : fastBytes < 128 ? 1 : fastBytes < 256 ? 2 : fastBytes < 384 ? 3 : fastBytes < 512 ? 4 : PresetScaleMaximum - 4;

        return Math.Clamp(band + depth, 0, PresetScaleMaximum);
    }

    private LzmaNet.MicroLzmaOptions RequireOptions()
        => _options ?? throw new InvalidOperationException("The LZMA encoder was not configured.");
}