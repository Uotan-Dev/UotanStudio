using System.Globalization;
using System.Text;

namespace UotanStudio.Services;

internal static class DiagnosticBytes
{
    internal const int Radius = 32;

    internal const int MaximumBytes = 64;

    /// <summary>
    /// Renders the bytes surrounding <paramref name="offset"/> as <c>0000012A: 1F 8B 08 00 | ..........</c>. The excerpt
    /// shows at most <see cref="MaximumBytes"/> bytes and never duplicates bytes beyond the buffer bounds.
    /// <para>把 <paramref name="offset"/> 附近的字节渲染为 <c>0000012A: 1F 8B 08 00 | ..........</c>。片段最多显示
    /// <see cref="MaximumBytes"/> 字节，绝不越过缓冲区边界复制。</para>
    /// </summary>
    /// <param name="data">Buffer the failure was detected in, possibly empty.
    /// <para>检测到失败的缓冲区，可能为空。</para></param>
    /// <param name="offset">Byte offset the failure was detected at; values outside the buffer are clamped.
    /// <para>检测到失败的字节偏移；超出缓冲区的值会被夹取。</para></param>
    /// <returns>The hexadecimal excerpt, or <see langword="null"/> when there is nothing to render.
    /// <para>十六进制片段；没有可渲染内容时为 <see langword="null"/>。</para></returns>
    internal static string? Render(ReadOnlySpan<byte> data, long offset)
    {
        if (data.IsEmpty)
        {
            return null;
        }

        var clamped = Math.Clamp(offset, 0, data.Length - 1);
        var start = Math.Max(0, (int)clamped - Radius);
        var count = Math.Min(Math.Min(data.Length - start, Radius * 2 + 1), MaximumBytes);
        if (count <= 0)
        {
            return null;
        }

        var slice = data.Slice(start, count);
        var builder = new StringBuilder(MaximumBytes * 3 + 16);
        builder.Append(start.ToString("X8", CultureInfo.InvariantCulture)).Append(": ");
        for (var i = 0; i < slice.Length; i++)
        {
            if (i > 0)
            {
                builder.Append(' ');
            }

            builder.Append(slice[i].ToString("X2", CultureInfo.InvariantCulture));
        }

        return builder.ToString();
    }

    /// <summary>
    /// Renders the bytes surrounding <paramref name="offset"/> and prefixes the marker reported to the offset itself.
    /// <para>渲染 <paramref name="offset"/> 附近的字节，并用标记指出该偏移本身的位置。</para>
    /// </summary>
    /// <param name="data">Buffer the failure was detected in, possibly empty.
    /// <para>检测到失败的缓冲区，可能为空。</para></param>
    /// <param name="offset">Byte offset the failure was detected at; values outside the buffer are clamped.
    /// <para>检测到失败的字节偏移；超出缓冲区的值会被夹取。</para></param>
    /// <returns>The excerpt with the offset marked, or <see langword="null"/> when there is nothing to render.
    /// <para>标出偏移的片段；没有可渲染内容时为 <see langword="null"/>。</para></returns>
    internal static string? RenderMarked(ReadOnlySpan<byte> data, long offset)
    {
        var excerpt = Render(data, offset);
        return excerpt is null ? null : $"offset {offset} (0x{Math.Clamp(offset, 0, Math.Max(0, data.Length - 1)).ToString("X", CultureInfo.InvariantCulture)}): {excerpt}";
    }
}

internal sealed record DiagnosticExcerpt(long Offset, string Text)
{
    /// <summary>
    /// Captures the bytes around <paramref name="offset"/>, or an empty excerpt when the buffer carries nothing.
    /// <para>捕获 <paramref name="offset"/> 附近的字节；缓冲区为空时返回空片段。</para>
    /// </summary>
    /// <param name="data">Buffer the failure was detected in. <para>检测到失败的缓冲区。</para></param>
    /// <param name="offset">Byte offset the failure was detected at.
    /// <para>检测到失败的字节偏移。</para></param>
    /// <returns>The captured excerpt. <para>捕获到的片段。</para></returns>
    internal static DiagnosticExcerpt Capture(ReadOnlySpan<byte> data, long offset)
        => new(offset, DiagnosticBytes.RenderMarked(data, offset) ?? string.Empty);
}