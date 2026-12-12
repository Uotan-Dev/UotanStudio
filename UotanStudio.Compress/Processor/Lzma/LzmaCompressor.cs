using UotanStudio.Compress.Models.Abstractions;
using UotanStudio.Compress.Models.Definitions;
using UotanStudio.Compress.Shared.Streams;
namespace UotanStudio.Compress.Processor.Lzma;

/// <summary>
/// LZMA-alone codec built on the Lzma.Net managed codec: a five-byte coder-properties header, an eight-byte little-endian uncompressed size, then the encoded stream.
/// <para>基于 Lzma.Net 托管编解码器的 LZMA-alone 编解码器：五字节编码器属性头、八字节小端未压缩大小，随后是编码流。</para>
/// </summary>
public sealed class LzmaCompressor : ICompressionMethod, IByteArrayCompressor, IByteArrayDecompressor, IStreamCompressor, IStreamDecompressor
{
    /// <summary>Singleton instance of this compression method.<para>该压缩方法的单例实例。</para></summary>
    public static readonly LzmaCompressor Instance = new();

    /// <inheritdoc/>
    public CompressionFormat Format => CompressionFormat.Lzma;

    /// <inheritdoc/>
    public string Name => "lzma";

    private const uint EncoderDefaultDictionarySize = 1u << 23;

    /// <summary>
    /// Growth soft limit for the pooled output buffer of the array-returning overloads: the buffer doubles until this
    /// size and grows by the required amount afterwards, so a short payload never rents a large block.
    /// <para>返回数组的重载所用池化输出缓冲的增长软上限：缓冲倍增到该尺寸后按需增长，因此短载荷不会租用大块。</para>
    /// </summary>
    private const int ArrayOutputSoftLimit = 4 * 1024 * 1024;

    /// <summary>
    /// Marks the cache holding encoders used by the array overload, whose coder properties stay at the SDK defaults for
    /// the lifetime of the instance.
    /// <para>标记「数组重载所用、属性在整个实例生命周期内保持 SDK 默认值」的编码器缓存。</para>
    /// </summary>
    private sealed class DefaultEncoderProfile;

    /// <summary>
    /// Marks the cache holding encoders used by the stream overload, which sets explicit coder properties on every call.
    /// <para>标记「流重载所用、每次调用都显式设置编码属性」的编码器缓存。</para>
    /// </summary>
    private sealed class ExplicitEncoderProfile;

    /// <summary>
    /// Marks the cache holding decoders, whose properties are supplied per call from the payload header.
    /// <para>标记解码器缓存；其属性每次由载荷头部提供。</para>
    /// </summary>
    private sealed class DecoderProfile;

    /// <summary>
    /// Hands out one idle coder per profile with an exclusive-rental contract: a caller arriving while one is checked out
    /// constructs its own, so no caller ever waits on another and no coder is observed half-consumed.
    /// <para>按 profile 借出空闲编解码器，采用独占借用契约：借用期间到来的第二个调用方自行新建，因此不会有调用方等待他人，
    /// 也不会观测到处于半消费状态的实例。</para>
    /// </summary>
    /// <remarks>
    /// Two encoder profiles exist because the array overload relies on the SDK's default properties while the stream
    /// overload sets its own; pooling them together would leak one profile's properties into the other and change the
    /// encoded bytes.
    /// <para>之所以分成两个编码器 profile，是因为数组重载依赖 SDK 默认属性而流重载自带属性；若合池，一个 profile 的属性会
    /// 泄漏到另一个，从而改变编码字节。</para>
    /// </remarks>
    private static class CoderCache<TProfile, TCoder>
        where TProfile : class
        where TCoder : class, new()
    {
        private static readonly Lock Gate = new();
        private static TCoder? Idle;

        internal static TCoder Rent()
        {
            lock (Gate)
            {
                var idle = Idle;
                if (idle is not null)
                {
                    Idle = null;
                    return idle;
                }
            }

            return new TCoder();
        }

        internal static void Return(TCoder coder)
        {
            lock (Gate)
            {
                Idle = coder;
            }
        }
    }

    /// <summary>LZMA compression (outputs .lzma format: 5-byte properties + 8-byte uncompressed size + compressed data).
    /// <para>LZMA 压缩（输出 .lzma 格式：5 字节属性 + 8 字节未压缩大小 + 压缩数据）。</para></summary>
    /// <param name="data">Plaintext compressed in one pass with the SDK default coder properties; an empty array produces a header with a zero size field.
    /// <para>使用 SDK 默认编码器属性一次性压缩的明文字节；空数组生成大小字段为 0 的头部。</para></param>
    /// <returns>The <c>.lzma</c> encoding, whose size field records the exact input length and which carries no end marker.
    /// <para><c>.lzma</c> 编码结果：大小字段记录精确的输入长度，且不含结束标记。</para></returns>
    /// <exception cref="ArgumentNullException"><paramref name="data"/> is <see langword="null"/>.
    /// <para><paramref name="data"/> 为 <see langword="null"/>。</para></exception>
    /// <exception cref="CompressionException">The encoder failed.<para>编码器执行失败。</para></exception>
    public byte[] Compress(byte[] data)
    {
        if (data == null)
        {
            throw new ArgumentNullException(nameof(data));
        }

        var encoder = CoderCache<DefaultEncoderProfile, LzmaEncoder>.Rent();
        try
        {
            using var input = new MemoryStream(data);
            using var output = new PooledWriteStream(ArrayOutputSoftLimit);

            encoder.WriteCoderProperties(output);

            long dataSize = data.Length;
            for (var i = 0; i < 8; i++)
            {
                output.WriteByte((byte)(dataSize >> (8 * i)));
            }

            encoder.Code(input, output, data.Length, -1);
            return output.Buffer.AsSpan(0, output.WrittenLength).ToArray();
        }
        catch (Exception ex)
        {
            throw new CompressionException(CompressErrorCodes.CompressFailed, "LZMA compression failed.", ex);
        }
        finally
        {
            CoderCache<DefaultEncoderProfile, LzmaEncoder>.Return(encoder);
        }
    }

    /// <summary>Streaming LZMA compression: the managed encoder fills a caller-sized destination, so the plaintext is staged
    /// internally before the frame is written; peak memory therefore grows with the input.
    /// <para>流式 LZMA 压缩：托管编码器填满调用方给定大小的目标缓冲，因此明文会先在内部暂存再写出帧；峰值内存随输入增长。</para></summary>
    /// <param name="input">Readable source starting at the bytes to encode; the header size field records <c>Length - Position</c> for a seekable stream and <c>-1</c> otherwise. Ownership stays with the caller.
    /// <para>从待编码字节开始的可读源流；可定位流的头部大小字段记录 <c>Length - Position</c>，否则写入 <c>-1</c>。所有权归调用方。</para></param>
    /// <param name="output">Writable destination left open by this call, receiving the properties, the size field and an end-marker-terminated stream encoded with an 8 MiB dictionary.
    /// <para>不会被本调用关闭的写入目标，依次收到属性字节、大小字段以及以结束标记收尾的编码流，字典大小为 8 MiB。</para></param>
    /// <exception cref="ArgumentNullException"><paramref name="input"/> or <paramref name="output"/> is <see langword="null"/>.
    /// <para><paramref name="input"/> 或 <paramref name="output"/> 为 <see langword="null"/>。</para></exception>
    /// <exception cref="CompressionException">Reading, encoding or writing failed.
    /// <para>读取、编码或写入失败。</para></exception>
    public void Compress(Stream input, Stream output)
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
            var encoder = CoderCache<ExplicitEncoderProfile, LzmaEncoder>.Rent();
            try
            {
                encoder.Configure(
                    dictionarySize: (int)EncoderDefaultDictionarySize,
                    posStateBits: 2,
                    litPosBits: 0,
                    litContextBits: 3,
                    endMarker: true);

                encoder.WriteCoderProperties(output);


                var dataSize = input.CanSeek ? input.Length - input.Position : -1;
                for (var i = 0; i < 8; i++)
                {
                    output.WriteByte((byte)((ulong)dataSize >> (8 * i)));
                }


                encoder.Code(input, output, -1, -1);
            }
            finally
            {
                CoderCache<ExplicitEncoderProfile, LzmaEncoder>.Return(encoder);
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

    /// <summary>LZMA decompression.<para>LZMA 解压。</para></summary>
    /// <param name="data">Complete <c>.lzma</c> payload, treated as untrusted input; the whole expansion is buffered in memory and its length is driven by the eight-byte size field, so a size of <c>-1</c> relies on the end marker instead.
    /// <para>完整的 <c>.lzma</c> 数据，按不可信输入处理；解压结果整体驻留内存，长度由八字节大小字段决定，因此大小为 <c>-1</c> 时依赖结束标记。</para></param>
    /// <returns>The decoded bytes, with no output cap applied.<para>解码后的字节，不施加输出上限。</para></returns>
    /// <exception cref="ArgumentNullException"><paramref name="data"/> is <see langword="null"/>.
    /// <para><paramref name="data"/> 为 <see langword="null"/>。</para></exception>
    /// <exception cref="CompressionException">The properties or size header is truncated, or the encoded stream is corrupt.
    /// <para>属性或大小头被截断，或编码流损坏。</para></exception>
    public byte[] Decompress(byte[] data)
    {
        if (data == null)
        {
            throw new ArgumentNullException(nameof(data));
        }

        try
        {
            using var input = new MemoryStream(data);
            using var output = new PooledWriteStream(ArrayOutputSoftLimit);
            Decompress(input, output);
            return output.Buffer.AsSpan(0, output.WrittenLength).ToArray();
        }
        catch (CompressionException)
        {
            throw;
        }
        catch (Exception ex)
        {
            throw new CompressionException(CompressErrorCodes.DecompressFailed, "LZMA decompression failed.", ex);
        }
    }

    /// <summary>Streaming LZMA decompression over the Lzma.Net managed decoder, which presents the payload as a legacy
    /// LZMA-alone frame without copying it.
    /// <para>基于 Lzma.Net 托管解码器的流式 LZMA 解压，它把载荷呈现为 legacy LZMA-alone 封装而不复制载荷。</para></summary>
    /// <param name="input">Readable payload positioned at its first properties byte; thirteen header bytes are consumed up front and the decoder then reads only as far as the declared size or the end marker requires. The stream is not closed.
    /// <para>定位在首个属性字节处的可读数据；先消费 13 字节的头，随后解码器只读到声明大小或结束标记为止，不会关闭该流。</para></param>
    /// <param name="output">Writable destination fed as blocks are decoded, with no cap on the total size; a failure partway leaves the bytes already written in place. It is not closed.
    /// <para>随块解码即写入的写入目标，总大小不设上限；中途失败时已写字节会保留。不会被本调用关闭。</para></param>
    /// <exception cref="ArgumentNullException"><paramref name="input"/> or <paramref name="output"/> is <see langword="null"/>.
    /// <para><paramref name="input"/> 或 <paramref name="output"/> 为 <see langword="null"/>。</para></exception>
    /// <exception cref="CompressionException">Fewer than five properties bytes or eight size bytes are available, the properties are invalid, or the encoded stream is corrupt.
    /// <para>可用属性字节不足 5 个或大小字节不足 8 个、属性非法，或编码流损坏。</para></exception>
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
            var decoder = CoderCache<DecoderProfile, LzmaDecoder>.Rent();
            try
            {
                var properties = new byte[5];
                if (ReadExactly(input, properties, 5) != 5)
                {
                    throw new CompressionException(CompressErrorCodes.HeaderInvalid, "LZMA data is invalid: the properties byte is missing.");
                }

                decoder.SetProperties(properties);

                var fileSizeBytes = new byte[8];
                if (ReadExactly(input, fileSizeBytes, 8) != 8)
                {
                    throw new CompressionException(CompressErrorCodes.HeaderInvalid, "LZMA data is invalid: the size field is missing.");
                }

                long fileSize = 0;
                for (var i = 0; i < 8; i++)
                {
                    fileSize |= (long)fileSizeBytes[i] << (8 * i);
                }

                decoder.Code(input, output, -1, fileSize);
            }
            finally
            {
                CoderCache<DecoderProfile, LzmaDecoder>.Return(decoder);
            }
        }
        catch (CompressionException)
        {
            throw;
        }
        catch (Exception ex)
        {
            throw new CompressionException(CompressErrorCodes.DecompressFailed, "LZMA decompression failed.", ex);
        }
    }

    private static int ReadExactly(Stream stream, byte[] buffer, int count)
    {
        var read = 0;
        while (read < count)
        {
            var n = stream.Read(buffer, read, count - read);
            if (n <= 0)
            {
                break;
            }

            read += n;
        }
        return read;
    }

    byte[] IByteArrayCompressor.Compress(byte[] data, CompressionOptions? options) => Compress(data);
    void IStreamCompressor.Compress(Stream input, Stream output, CompressionOptions? options) => Compress(input, output);
}