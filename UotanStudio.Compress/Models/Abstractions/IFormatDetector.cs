namespace UotanStudio.Compress.Models.Abstractions;

/// <summary>Recognizes a compression format from leading bytes.
/// <para>根据前导字节识别压缩格式。</para></summary>
public interface IFormatDetector
{
    /// <summary>Tests whether a buffer begins with this method's magic bytes.
    /// <para>测试缓冲区是否以该方法的魔数字节开头。</para></summary>
    /// <param name="data">Candidate leading bytes; may be <see langword="null"/>.<para>候选前导字节；可以为 <see langword="null"/>。</para></param>
    /// <returns><see langword="true"/> when the magic matches.<para>魔数匹配时返回 <see langword="true"/>。</para></returns>
    bool IsFormat(byte[]? data);
}