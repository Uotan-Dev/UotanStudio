using UotanStudio.Compress.Models.Definitions;

namespace UotanStudio.Compress.Models.Abstractions;

/// <summary>
/// Base contract for every compression method exposed by the repository-internal compression abstraction.
/// <para>仓库内压缩抽象向所有压缩方法暴露的基础契约。</para>
/// </summary>
public interface ICompressionMethod
{
    /// <summary>The format this method implements.<para>该方法实现的格式。</para></summary>
    CompressionFormat Format { get; }

    /// <summary>The canonical lowercase name of the method.<para>该方法的规范小写名称。</para></summary>
    string Name { get; }
}