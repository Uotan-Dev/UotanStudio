using System.Globalization;
using System.Text;

namespace UotanStudio.Services;

/// <summary>
/// Renders the bytes around a failure offset as a bounded hexadecimal excerpt for diagnostic logs. Nothing here is
/// shown to users: the log keeps the raw evidence, the dialog keeps the localized sentence.
/// <para>把失败偏移附近的字节渲染为有界的十六进制片段，供诊断日志使用。该内容从不展示给用户：日志保留原始证据，
/// 弹窗保留本地化文案。</para>
/// </summary>
internal static class DiagnosticBytes
{
    /// <summary>Number of bytes rendered on each side of the reported offset.
    /// <para>所报偏移两侧各自渲染的字节数。</para></summary>
    internal const int Radius = 32;

    /// <summary>Hard ceiling on the rendered bytes, so one huge buffer can never flood the log.
    /// <para>渲染字节数的硬上限，使单个超大的缓冲区不会淹没日志。</para></summary>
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

/// <summary>
/// A rendered, log-only diagnostic excerpt for one failure: the byte offset that failed and the bounded hexadecimal
/// text around it. It never reaches a dialog.
/// <para>单个失败的、仅用于日志的诊断片段：失败的字节偏移及其附近有界的十六进制文本。它从不进入弹窗。</para>
/// </summary>
/// <param name="Offset">Byte offset the failure was detected at. <para>检测到失败的字节偏移。</para></param>
/// <param name="Text">The bounded hexadecimal excerpt, empty when there was nothing to render.
/// <para>有界的十六进制片段；没有可渲染内容时为空串。</para></param>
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