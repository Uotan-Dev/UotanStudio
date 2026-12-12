namespace UotanStudio.Compress.Models.Abstractions;

/// <summary>Span-oriented raw block codec used by format-domain callers that need direct buffer control.
/// <para>面向 span 的裸块编解码器，供需要直接控制缓冲区的格式域调用方使用。</para></summary>
public interface IBlockCodec
{
    /// <summary>Upper bound on encoded size for a given source length.
    /// <para>给定源长度的编码尺寸上限。</para></summary>
    /// <param name="sourceLength">Source byte count.<para>源字节数。</para></param>
    /// <returns>Maximum encoded byte count.<para>最大编码字节数。</para></returns>
    int MaximumCompressedSize(int sourceLength);

    /// <summary>Encodes a source span into a destination span.
    /// <para>把源 span 编码到目标 span。</para></summary>
    /// <param name="source">Plaintext span.<para>明文 span。</para></param>
    /// <param name="destination">Destination span.<para>目标 span。</para></param>
    /// <returns>Number of encoded bytes written.<para>写入的编码字节数。</para></returns>
    int Encode(ReadOnlySpan<byte> source, Span<byte> destination);

    /// <summary>Decodes a source span into a destination span.
    /// <para>把源 span 解码到目标 span。</para></summary>
    /// <param name="source">Encoded span.<para>编码 span。</para></param>
    /// <param name="destination">Destination span.<para>目标 span。</para></param>
    /// <returns>Number of decoded bytes written.<para>写入的解码字节数。</para></returns>
    int Decode(ReadOnlySpan<byte> source, Span<byte> destination);
}