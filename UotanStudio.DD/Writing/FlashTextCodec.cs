using System.Text;

namespace UotanStudio.DD.Writing;

internal static class FlashTextCodec
{
    internal const string EmptyValue = "-";

    /// <summary>
    /// Escapes one value for a space-separated record.
    /// <para>为空格分隔的记录转义一个值。</para>
    /// </summary>
    /// <param name="value">Value to escape; <see langword="null"/> or empty becomes <see cref="EmptyValue"/>.
    /// <para>待转义的值；<see langword="null"/> 或空串写成 <see cref="EmptyValue"/>。</para></param>
    /// <returns>The escaped field.<para>转义后的字段。</para></returns>
    internal static string Escape(string? value)
    {
        if (string.IsNullOrEmpty(value))
        {
            return EmptyValue;
        }

        return value
            .Replace("\\", "\\\\", StringComparison.Ordinal)
            .Replace(" ", "\\s", StringComparison.Ordinal)
            .Replace("\n", "\\n", StringComparison.Ordinal)
            .Replace("\r", "\\r", StringComparison.Ordinal);
    }

    /// <summary>
    /// Reverses <see cref="Escape"/>.
    /// <para>逆转 <see cref="Escape"/>。</para>
    /// </summary>
    /// <param name="value">Escaped field.<para>转义后的字段。</para></param>
    /// <returns>The original value.<para>原始值。</para></returns>
    internal static string Unescape(string value)
    {
        if (value.Length == 0 || string.Equals(value, EmptyValue, StringComparison.Ordinal))
        {
            return string.Empty;
        }

        var builder = new StringBuilder(value.Length);
        for (var index = 0; index < value.Length; index++)
        {
            var current = value[index];
            if (current != '\\' || index + 1 >= value.Length)
            {
                builder.Append(current);
                continue;
            }

            index++;
            builder.Append(value[index] switch
            {
                'n' => '\n',
                'r' => '\r',
                's' => ' ',
                '\\' => '\\',
                var other => other,
            });
        }

        return builder.ToString();
    }
}