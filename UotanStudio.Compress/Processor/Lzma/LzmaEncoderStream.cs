using UotanStudio.Compress.Models.Definitions;

namespace UotanStudio.Compress.Processor.Lzma;
/// <summary>
/// LZMA1 encoder stream over the managed LZMA codec encoder: plaintext written to it is encoded into the stream given to
/// the constructor, and the coder properties the engine chose stay readable through <see cref="Properties"/> so a
/// container can record them alongside the payload instead of guessing them back.
/// <para>LZMA1 编码器流，基于托管 LZMA 编解码器托管编码器：写入其中的明文会被编码并写入构造时给定的流，而引擎选定的编码器属性
/// 仍可通过 <see cref="Properties"/> 读取，因此容器可以把它们与载荷一起记录，而不必事后反推。</para>
/// </summary>
/// <remarks>
/// The managed LZMA1 coder fills a destination it can size up front, so this look writes the plaintext into a privately
/// managed buffer and produces the encoded bytes when the stream is disposed. Nothing is framed here: the five property
/// bytes are exposed for the caller to write where its container wants them, and disposal flushes the payload into the
/// output stream. Peak memory therefore grows with the payload written through this instance.
/// <para>托管 LZMA1 编码器需要可预先确定大小的目标缓冲，因此该外观先把明文写入私有缓冲，并在释放流时才产出编码字节。本类型
/// 不做封装：5 个属性字节暴露给调用方，由其写到容器需要的位置；释放时才把载荷刷入输出流。峰值内存因此随写入本实例的载荷增长。</para>
/// </remarks>
public sealed class LzmaEncoderStream : Stream
{
    private readonly Stream _output;
    /// <summary>Fixed destination allowance on top of the proportional headroom for the encoded frame.
    /// <para>在按比例的余量之外，为编码帧保留的固定目标配额。</para></summary>
    private const int FrameOverhead = 1 << 16;

    private readonly MemoryStream _plaintext = new();
    private readonly byte[] _properties;
    private bool _disposed;

    /// <summary>
    /// Creates an LZMA1 encoder stream over the destination that receives the encoded bytes.
    /// <para>在接收编码字节的目标流上创建 LZMA1 编码器流。</para>
    /// </summary>
    /// <param name="output">Writable destination fed at its current position; it is left open, and the encoded bytes
    /// only reach it once this instance is disposed. Ownership stays with the caller, which is why a container that
    /// reads the produced length afterwards can still query the stream after disposal.
    /// <para>在其当前位置接收写入的目标流，调用后保持打开；只有本实例被释放后编码字节才全部到达该流。
    /// 所有权仍归调用方，因此需要在释放之后读取产出长度的容器仍可查询该流。</para></param>
    /// <exception cref="ArgumentNullException"><paramref name="output"/> is <see langword="null"/>.
    /// <para><paramref name="output"/> 为 <see langword="null"/>。</para></exception>
    public LzmaEncoderStream(Stream output)
    {
        ArgumentNullException.ThrowIfNull(output);
        _output = output;

        var options = new LzmaNet.MicroLzmaOptions();
        var properties = new byte[5];
        properties[0] = (byte)(((options.Pb * 5) + options.Lp) * 9 + options.Lc);
        System.Buffers.Binary.BinaryPrimitives.WriteUInt32LittleEndian(properties.AsSpan(1), (uint)options.DictionarySize);
        _properties = properties;
    }

    /// <summary>
    /// The coder properties the engine encoded with, in the five-byte LZMA-alone layout.
    /// <para>引擎实际编码所用的编码器属性，采用 5 字节的 LZMA-alone 布局。</para>
    /// </summary>
    /// <value>The property bytes as reported by the engine, available as soon as the encoder is constructed and
    /// unchanged by writing or disposal, so a container may record them before the payload is flushed.
    /// <para>引擎报告的属性字节：编码器构造完成后即可读取，写入与释放都不会改变它，因此容器可以在载荷刷出之前就把它记录下来。</para></value>
    public byte[] Properties => _properties;

    /// <inheritdoc/>
    public override bool CanRead => false;

    /// <inheritdoc/>
    public override bool CanSeek => false;

    /// <inheritdoc/>
    public override bool CanWrite => !_disposed;

    /// <summary>
    /// The number of plaintext bytes accepted so far; the encoded length is not known until disposal, because the
    /// managed encoder produces the frame in one pass then. Callers that need the encoded length must read it from the
    /// destination stream after disposing this instance.
    /// <para>目前已接受的明文字节数；编码后长度要到释放时才知道，因为托管编码器届时一次性产出帧。需要编码长度的调用方
    /// 必须在本实例释放之后从目标流读取。</para>
    /// </summary>
    public override long Length => _plaintext.Length;

    /// <summary>
    /// The current write position inside the accepted plaintext; setting it is rejected because the encoder has no
    /// seekable output.
    /// <para>已接受明文中的当前写入位置；设置被拒绝，因为编码器没有可定位的输出。</para>
    /// </summary>
    public override long Position
    {
        get => _plaintext.Position;
        set => throw new NotSupportedException("An LZMA encoder stream has no seekable position.");
    }

    /// <inheritdoc/>
    public override void Flush()
    {
    }

    /// <inheritdoc/>
    public override int Read(byte[] buffer, int offset, int count) => throw new NotSupportedException("An LZMA encoder stream is write-only.");

    /// <inheritdoc/>
    public override void Write(byte[] buffer, int offset, int count)
    {
        ArgumentNullException.ThrowIfNull(buffer);
        ObjectDisposedException.ThrowIf(_disposed, this);
        _plaintext.Write(buffer, offset, count);
    }

    /// <inheritdoc/>
    public override void Write(ReadOnlySpan<byte> buffer)
    {
        ObjectDisposedException.ThrowIf(_disposed, this);
        _plaintext.Write(buffer);
    }

    /// <inheritdoc/>
    public override long Seek(long offset, SeekOrigin origin) => throw new NotSupportedException("An LZMA encoder stream cannot seek.");

    /// <inheritdoc/>
    public override void SetLength(long value) => throw new NotSupportedException("An LZMA encoder stream cannot resize.");

    /// <summary>
    /// Encodes everything written so far into the destination, which is what writes the LZMA1 payload.
    /// <para>把已写入的全部内容编码到目标流，也就是写出 LZMA1 载荷。</para>
    /// </summary>
    /// <param name="disposing">Set by <see cref="Stream.Dispose()"/> when the instance is released deliberately rather than finalized.
    /// <para>由 <see cref="Stream.Dispose()"/> 在实例被主动释放（而非由终结器回收）时设置。</para></param>
    protected override void Dispose(bool disposing)
    {
        if (disposing && !_disposed)
        {
            _disposed = true;

            var plain = _plaintext.GetBuffer().AsSpan(0, checked((int)_plaintext.Length));

            var frame = new byte[checked(plain.Length + (plain.Length / 8) + FrameOverhead)];
            var written = LzmaNet.MicroLzma.Encode(plain, frame, null, out var consumed);
            if (written <= 0 || (plain.Length > 0 && consumed != plain.Length))
            {
                throw new CompressionException(
                    CompressErrorCodes.CompressFailed,
                    "LZMA compression could not fit the payload into the frame.");
            }

            frame[0] = 0x00;
            _output.Write(frame, 0, written);

            _plaintext.Dispose();
        }

        base.Dispose(disposing);
    }
}