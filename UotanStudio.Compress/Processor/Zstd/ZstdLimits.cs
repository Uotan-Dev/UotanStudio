namespace UotanStudio.Compress.Processor.Zstd;

internal static class ZstdLimits
{
    internal const int MinimumLevel = -5;

    internal const int MaximumLevel = 22;

    internal const int DefaultLevel = 19;

    internal const int InteractiveLevel = 3;

    internal const int MinimumWindowLog = 10;

    internal const int MaximumWindowLog = 31;

    /// <summary>
    /// Clamps a requested level into the range this repository accepts.
    /// <para>把请求的级别夹取到本仓库接受的区间。</para>
    /// </summary>
    /// <param name="level">Requested level. <para>请求的级别。</para></param>
    /// <returns>The level inside <see cref="MinimumLevel"/> to <see cref="MaximumLevel"/>.
    /// <para>落入 <see cref="MinimumLevel"/> 至 <see cref="MaximumLevel"/> 的级别。</para></returns>
    internal static int ClampLevel(int level) => Math.Clamp(level, MinimumLevel, MaximumLevel);

    /// <summary>
    /// Resolves the window log a compressor should hand the engine for a requested value.
    /// <para>为请求的取值解析压缩器应交给引擎的窗口对数。</para>
    /// </summary>
    /// <param name="windowLog">Requested window log, or a value below <see cref="MinimumWindowLog"/> to keep the
    /// engine default. <para>请求的窗口对数；低于 <see cref="MinimumWindowLog"/> 时保持引擎默认窗口。</para></param>
    /// <returns>The requested log when it is at least <see cref="MinimumWindowLog"/> and at most
    /// <see cref="MaximumWindowLog"/>; otherwise <see cref="System.IO.Compression.ZstandardCompressionOptions.DefaultWindowLog2"/>.
    /// <para>请求的对数处于 <see cref="MinimumWindowLog"/> 至 <see cref="MaximumWindowLog"/> 时即该值，否则为
    /// <see cref="System.IO.Compression.ZstandardCompressionOptions.DefaultWindowLog2"/>。</para></returns>
    internal static int ResolveWindowLog(int windowLog) => windowLog is >= MinimumWindowLog and <= MaximumWindowLog
        ? windowLog
        : System.IO.Compression.ZstandardCompressionOptions.DefaultWindowLog2;
}