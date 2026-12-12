namespace UotanStudio.Compress.Models.Abstractions;

/// <summary>Decompresses a complete encoded buffer into a complete plaintext buffer in one call.
/// <para>一次性把完整编码缓冲解压为完整明文缓冲。</para></summary>
public interface IByteArrayDecompressor
{
    /// <summary>Decompresses an encoded buffer.<para>解压编码字节。</para></summary>
    /// <param name="data">Encoded bytes; never <see langword="null"/>.<para>编码字节；不为 <see langword="null"/>。</para></param>
    /// <returns>The decoded plaintext bytes.<para>解码后的明文字节。</para></returns>
    byte[] Decompress(byte[] data);
}