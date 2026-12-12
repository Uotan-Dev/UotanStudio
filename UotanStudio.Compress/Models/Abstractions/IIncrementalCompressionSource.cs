using UotanStudio.Compress.Models.Definitions;

namespace UotanStudio.Compress.Models.Abstractions;

/// <summary>Creates an incremental encoder stream that writes encoded bytes into a caller-owned destination.
/// <para>创建增量编码流，把编码字节写入调用方持有的目标流。</para></summary>
public interface IIncrementalCompressionSource
{
    /// <summary>Creates a writable incremental encoder. Disposing it finalizes the container without closing the destination.
    /// <para>创建可写增量编码器；释放它会收尾容器但不关闭目标流。</para></summary>
    /// <param name="output">Writable destination; ownership stays with the caller.<para>可写目标流；所有权归调用方。</para></param>
    /// <param name="options">Optional codec tuning; <see langword="null"/> keeps codec defaults.<para>可选调优；为 <see langword="null"/> 时采用编解码器默认值。</para></param>
    /// <returns>A writable encoder stream.<para>可写编码流。</para></returns>
    Stream CreateCompressionStream(Stream output, CompressionOptions? options = null);
}