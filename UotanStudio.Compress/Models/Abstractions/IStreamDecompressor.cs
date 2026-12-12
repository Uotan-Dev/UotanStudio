namespace UotanStudio.Compress.Models.Abstractions;

/// <summary>Decompresses from a readable stream into a writable stream in one streaming pass.
/// <para>单次流式过程从可读流解压到可写流。</para></summary>
public interface IStreamDecompressor
{
    /// <summary>Streaming decompression from <paramref name="input"/> into <paramref name="output"/>.
    /// <para>从 <paramref name="input"/> 流式解压到 <paramref name="output"/>。</para></summary>
    /// <param name="input">Readable encoded stream; ownership stays with the caller.<para>可读编码流；所有权归调用方。</para></param>
    /// <param name="output">Writable destination; ownership stays with the caller.<para>可写目标流；所有权归调用方。</para></param>
    void Decompress(Stream input, Stream output);
}