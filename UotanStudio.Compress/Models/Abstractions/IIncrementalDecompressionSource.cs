namespace UotanStudio.Compress.Models.Abstractions;

/// <summary>Creates an incremental decoder stream over a caller-owned encoded stream.
/// <para>在调用方持有的编码流上创建增量解码流。</para></summary>
public interface IIncrementalDecompressionSource
{
    /// <summary>Creates a readable incremental decoder. Disposing it leaves the source open.
    /// <para>创建可读增量解码器；释放时不关闭来源流。</para></summary>
    /// <param name="input">Readable encoded stream positioned at the first byte.<para>定位在首字节处的可读编码流。</para></param>
    /// <returns>A readable decoder stream.<para>可读解码流。</para></returns>
    Stream CreateDecompressionStream(Stream input);
}