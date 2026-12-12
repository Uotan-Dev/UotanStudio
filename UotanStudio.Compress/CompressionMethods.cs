using UotanStudio.Compress.Models.Abstractions;
using UotanStudio.Compress.Models.Definitions;
using UotanStudio.Compress.Processor;

namespace UotanStudio.Compress;

/// <summary>
/// Registry that resolves a <see cref="CompressionFormat"/> to the compression method implementing it.
/// <para>把 <see cref="CompressionFormat"/> 解析为实现它的压缩方法的注册表。</para>
/// </summary>
public static class CompressionMethods
{
    /// <summary>Gets the method for a format, or <see langword="null"/> when the format has no method.
    /// <para>获取格式对应的方法；格式没有对应方法时返回 <see langword="null"/>。</para></summary>
    /// <param name="format">The format to resolve.<para>要解析的格式。</para></param>
    /// <returns>The implementing method, or <see langword="null"/>.<para>实现该格式的方法，或 <see langword="null"/>。</para></returns>
    public static ICompressionMethod? Get(CompressionFormat format) => Registry.Get(format);
}