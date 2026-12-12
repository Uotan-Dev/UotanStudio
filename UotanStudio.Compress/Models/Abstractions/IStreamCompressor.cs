using UotanStudio.Compress.Models.Definitions;

namespace UotanStudio.Compress.Models.Abstractions;

/// <summary>Compresses from a readable stream into a writable stream in one streaming pass.
/// <para>单次流式过程从可读流压缩到可写流。</para></summary>
public interface IStreamCompressor
{
    /// <summary>Streaming compression from <paramref name="input"/> into <paramref name="output"/>.
    /// <para>从 <paramref name="input"/> 流式压缩到 <paramref name="output"/>。</para></summary>
    /// <param name="input">Readable plaintext stream; ownership stays with the caller.<para>可读明文流；所有权归调用方。</para></param>
    /// <param name="output">Writable destination; ownership stays with the caller.<para>可写目标流；所有权归调用方。</para></param>
    /// <param name="options">Optional codec tuning; <see langword="null"/> keeps codec defaults.<para>可选调优；为 <see langword="null"/> 时采用编解码器默认值。</para></param>
    void Compress(Stream input, Stream output, CompressionOptions? options = null);
}