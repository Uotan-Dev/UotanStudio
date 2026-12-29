using System.Diagnostics;
using System.Runtime.CompilerServices;
using System.Text;
using UotanStudio.Paths;

namespace UotanStudio.Views.Shell.ScreenMirror;

internal static class MirrorTrace
{
    internal const string EnvironmentVariable = "UOTAN_MIRROR_TRACE";

    internal const long MaximumBytes = 4L * 1024 * 1024;

    private static readonly Lock Gate = new();
    private static readonly Stopwatch Clock = Stopwatch.StartNew();
    private static long _written;

    internal static readonly string? FilePath = ResolvePath();

    internal static bool Enabled => FilePath is not null;

    /// <summary>Writes one line, formatting nothing when the trace is disabled.
    /// <para>写入一行；trace 关闭时不做任何格式化。</para></summary>
    /// <param name="message">Interpolated message; no text is built when the trace is off.
    /// <para>插值消息；trace 关闭时不构建文本。</para></param>
    internal static void Write([InterpolatedStringHandlerArgument] ref MirrorTraceMessage message)
    {
        if (!message.IsEnabled)
        {
            return;
        }

        Append(message.ToStringAndClear());
    }

    /// <summary>Writes one already-rendered line.
    /// <para>写入一行已渲染完成的文本。</para></summary>
    /// <param name="message">The line text. <para>行文本。</para></param>
    internal static void Write(string message)
    {
        if (!Enabled)
        {
            return;
        }

        Append(message);
    }

    private static void Append(string message)
    {
        lock (Gate)
        {
            var path = FilePath;
            if (path is null)
            {
                return;
            }

            if (_written >= MaximumBytes)
            {
                return;
            }

            var line = $"{Clock.ElapsedMilliseconds,8} {message}{Environment.NewLine}";
            var bytes = Encoding.UTF8.GetByteCount(line);
            if (_written + bytes > MaximumBytes)
            {
                _written = MaximumBytes;
                line += $"       trace truncated at {MaximumBytes} bytes{Environment.NewLine}";
            }
            else
            {
                _written += bytes;
            }

            try
            {
                File.AppendAllText(path, line);
            }
            catch
            {
            }
        }
    }

    /// <summary>Resolves the destination, or null when the trace is not requested.
    /// <para>解析目标路径；未请求 trace 时返回 null。</para></summary>
    private static string? ResolvePath()
    {
        var value = Environment.GetEnvironmentVariable(EnvironmentVariable);
        if (string.IsNullOrWhiteSpace(value))
        {
            return null;
        }

        return value.Trim().ToLowerInvariant() switch
        {
            "1" or "true" or "yes" or "on" or "all" =>
                Path.Combine(PathRoots.TempRoot, "uotan-mirror-trace.log"),
            "0" or "false" or "no" or "off" or "none" => null,
            _ => Path.GetFullPath(value),
        };
    }

    [InterpolatedStringHandler]
    internal ref struct MirrorTraceMessage
    {
        private DefaultInterpolatedStringHandler _builder;
        private readonly bool _enabled;

        public MirrorTraceMessage(int literalLength, int formattedCount)
        {
            _enabled = Enabled;
            _builder = _enabled ? new DefaultInterpolatedStringHandler(literalLength, formattedCount) : default;
        }

        internal readonly bool IsEnabled => _enabled;

        public void AppendLiteral(string value)
        {
            if (_enabled)
            {
                _builder.AppendLiteral(value);
            }
        }

        public void AppendFormatted<T>(T value)
        {
            if (_enabled)
            {
                _builder.AppendFormatted(value);
            }
        }

        public void AppendFormatted<T>(T value, int alignment)
        {
            if (_enabled)
            {
                _builder.AppendFormatted(value, alignment);
            }
        }

        public void AppendFormatted<T>(T value, string? format)
        {
            if (_enabled)
            {
                _builder.AppendFormatted(value, format);
            }
        }

        public void AppendFormatted<T>(T value, int alignment, string? format)
        {
            if (_enabled)
            {
                _builder.AppendFormatted(value, alignment, format);
            }
        }

        public void AppendFormatted(string? value)
        {
            if (_enabled)
            {
                _builder.AppendFormatted(value);
            }
        }

        public void AppendFormatted(object? value, int alignment = 0, string? format = null)
        {
            if (_enabled)
            {
                _builder.AppendFormatted(value, alignment, format);
            }
        }

        internal string ToStringAndClear() => _enabled ? _builder.ToStringAndClear() : string.Empty;
    }
}