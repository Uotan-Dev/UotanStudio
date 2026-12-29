using System.Buffers;

namespace UotanStudio.Services;

internal static class PathSearchValues
{
    internal static SearchValues<char> InvalidFileName { get; } = SearchValues.Create(Path.GetInvalidFileNameChars());

    internal static SearchValues<char> InvalidPath { get; } = SearchValues.Create(Path.GetInvalidPathChars());

    /// <summary>Checks whether a single character is rejected in file or path names.<para>判断单个字符是否为文件名或路径中的非法字符。</para></summary>
    /// <param name="value">The character to test.<para>要测试的字符。</para></param>
    /// <returns>True when the character is illegal.<para>字符非法时为 true。</para></returns>
    internal static bool IsInvalidFileNameChar(char value) => InvalidFileName.Contains(value);
}