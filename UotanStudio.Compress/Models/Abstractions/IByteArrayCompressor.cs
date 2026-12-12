using UotanStudio.Compress.Models.Definitions;

namespace UotanStudio.Compress.Models.Abstractions;

/// <summary>Compresses a complete plaintext buffer into a complete encoded buffer in one call.
/// <para>一次性把完整明文缓冲压缩为完整编码缓冲。</para></summary>
public interface IByteArrayCompressor
{
    /// <summary>Compresses a plaintext buffer.<para>压缩明文字节。</para></summary>
    /// <param name="data">Plaintext bytes; never <see langword="null"/>.<para>明文字节；不为 <see langword="null"/>。</para></param>
    /// <param name="options">Optional codec tuning; <see langword="null"/> keeps codec defaults.<para>可选调优；为 <see langword="null"/> 时采用编解码器默认值。</para></param>
    /// <returns>The encoded bytes.<para>编码后的字节。</para></returns>
    byte[] Compress(byte[] data, CompressionOptions? options = null);
}