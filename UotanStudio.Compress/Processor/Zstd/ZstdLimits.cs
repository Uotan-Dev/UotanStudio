namespace UotanStudio.Compress.Processor.Zstd;

/// <summary>
/// The one place that states which zstd levels and window sizes this repository accepts, so the facade, the block
/// primitives, the file-system format contexts and the benchmarks cannot drift apart.
/// <para>本仓库接受的 zstd 级别与窗口尺寸的唯一事实来源，使门面、块原语、文件系统格式上下文与基准不会各自漂移。</para>
/// </summary>
/// <remarks>
/// The bounds are the engine's, not a repository preference: <see cref="System.IO.Compression.ZstandardCompressionOptions"/>
/// exposes <c>MinQuality</c> far below zero and <c>MaxQuality</c> at <see cref="MaximumLevel"/>, and its window range
/// starts at <see cref="MinimumWindowLog"/> because zstd cannot encode a smaller window. Callers use these constants
/// instead of restating the values.
/// <para>这些边界属于引擎而非本仓库的偏好：<see cref="System.IO.Compression.ZstandardCompressionOptions"/> 暴露的
/// <c>MinQuality</c> 远低于零、<c>MaxQuality</c> 等于 <see cref="MaximumLevel"/>，窗口区间从
/// <see cref="MinimumWindowLog"/> 起，因为 zstd 无法编码更小的窗口。调用方引用本类型而不是重述取值。</para>
/// </remarks>
internal static class ZstdLimits
{
    /// <summary>
    /// Lowest level the facade accepts through <see cref="UotanStudio.Compress.Models.Definitions.CompressionOptions.Level"/>.
    /// <para>门面经 <see cref="UotanStudio.Compress.Models.Definitions.CompressionOptions.Level"/> 接受的最低级别。</para>
    /// </summary>
    /// <value>
    /// <c>-5</c>. The engine reaches further down, but the levels below this one trade ratio for speed on shapes this
    /// repository never encodes, so the facade keeps the narrower documented range.
    /// <para><c>-5</c>。引擎还能更低，但再往下的级别所换取的、本仓库从不编码的形态上的速度没有价值，因此门面保持这份
    /// 更窄的公开区间。</para>
    /// </value>
    internal const int MinimumLevel = -5;

    /// <summary>Highest level the facade accepts, the engine's own maximum. <para>门面接受的最高级别，即引擎自身的上限。</para></summary>
    internal const int MaximumLevel = 22;

    /// <summary>
    /// The level compressors apply when a caller supplies no <see cref="UotanStudio.Compress.Models.Definitions.CompressionOptions.Level"/>.
    /// <para>调用方未提供 <see cref="UotanStudio.Compress.Models.Definitions.CompressionOptions.Level"/> 时压缩器应用的级别。</para>
    /// </summary>
    /// <value>
    /// <c>19</c>, which is the smallest output the managed engine produced on every payload class this repository
    /// measured: <c>UotanStudio.dll</c>, the 8 MiB executable corpus and the 8 MiB binary corpus all bottom out at
    /// <c>19</c>, and on text <c>18</c> is 0.05% smaller while <c>19</c> is still 14% smaller than the engine default
    /// <c>3</c>. Levels above <c>19</c> do not help: <c>20</c> and <c>21</c> emit identical bytes, and <c>22</c> is
    /// larger than <c>19</c> on text. Callers that need a fast write pass still pass an explicit level; this value
    /// only governs the default.
    /// <para><c>19</c>，即托管引擎在本仓库度量过的每一种载荷类别上产出的最小体积：<c>UotanStudio.dll</c>、8 MiB
    /// 可执行语料与 8 MiB 二进制语料都在 <c>19</c> 触底；文本上 <c>18</c> 小 0.05%，而 <c>19</c> 仍比引擎默认的
    /// <c>3</c> 小 14%。更高的级别没有帮助：<c>20</c> 与 <c>21</c> 产出完全相同的字节，而 <c>22</c> 在文本上比
    /// <c>19</c> 更大。需要快速写入的调用方仍自行传入显式级别；本值只决定默认。</para>
    /// </value>
    internal const int DefaultLevel = 19;

    /// <summary>
    /// The level the <see cref="UotanStudio.Compress.Models.Definitions.CompressionOptions.Level"/> documentation calls the fallback for
    /// hot paths that write a frame while a caller waits.
    /// <para><see cref="UotanStudio.Compress.Models.Definitions.CompressionOptions.Level"/> 文档所述、供调用方等待写入的热路径使用的回退级别。</para>
    /// </summary>
    /// <value>
    /// <c>3</c>, the engine's own <c>DefaultQuality</c>. It is exposed so an interactive writer can opt into the old
    /// default explicitly instead of relying on it being implicit.
    /// <para><c>3</c>，即引擎自身的 <c>DefaultQuality</c>。公开它是为了让交互式写入器可以显式选择旧默认，而不必依赖它
    /// 被隐式采用。</para>
    /// </value>
    internal const int InteractiveLevel = 3;

    /// <summary>Smallest window log the engine can encode. <para>引擎可编码的最小窗口对数。</para></summary>
    internal const int MinimumWindowLog = 10;

    /// <summary>Largest window log the engine accepts. <para>引擎接受的最大窗口对数。</para></summary>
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