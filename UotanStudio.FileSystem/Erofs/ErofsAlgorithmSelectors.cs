namespace UotanStudio.FileSystem.Erofs;

/// <summary>
/// Canonical selector tokens the packing panel writes for the EROFS codec, and the mapping from a
/// token to the on-disk algorithm, the LZ4HC block-encoder flag and the DEFLATE encoder identity. EROFS
/// records no encoder identity, so <see cref="Lz4HighCompression"/> only trades build time for density
/// while the disk codec stays <see cref="ErofsCompressionAlgorithm.Lz4"/>. Among the DEFLATE tokens,
/// <see cref="Deflate"/> and its <see cref="Kite"/> alias select the in-house <c>kite_deflate</c>
/// encoder, while <see cref="LibDeflate"/> selects the alternative encoder name; the disk codec stays
/// <see cref="ErofsCompressionAlgorithm.Deflate"/> for all of them.
/// <para>打包面板写入的 EROFS 编解码器选择令牌，以及令牌到磁盘算法、LZ4HC 块编码器标志与 DEFLATE 编码器身份的映射。
/// EROFS 不记录编码器身份，因此 <see cref="Lz4HighCompression"/> 只用构建时间换取压缩率，磁盘编解码器
/// 仍是 <see cref="ErofsCompressionAlgorithm.Lz4"/>。在 DEFLATE 令牌中，<see cref="Deflate"/> 与其别名
/// <see cref="Kite"/> 选择内置的 <c>kite_deflate</c> 编码器，<see cref="LibDeflate"/> 选择另一种
/// 编码器名称；三者的磁盘编解码器仍是 <see cref="ErofsCompressionAlgorithm.Deflate"/>。</para>
/// </summary>
public static class ErofsAlgorithmSelectors
{
    /// <summary>Fast LZ4 block matcher.<para>快速 LZ4 块匹配器。</para></summary>
    public const string Lz4 = "lz4";

    /// <summary>LZ4 with the high-compression (HC) block search.<para>带 HC 高压缩搜索的 LZ4。</para></summary>
    public const string Lz4HighCompression = "lz4hc";

    /// <summary>MicroLZMA payload.<para>MicroLZMA 数据。</para></summary>
    public const string Lzma = "lzma";

    /// <summary>DEFLATE (zlib) payload.<para>DEFLATE（zlib）数据。</para></summary>
    public const string Deflate = "deflate";

    /// <summary>The in-house DEFLATE encoder name, accepted as an alias of <see cref="Deflate"/>.
    /// It selects the same on-disk algorithm and resolves to <see cref="ErofsDeflateEncoder.Kite"/>; it is kept out
    /// of <see cref="Ordered"/> because the picker displays the algorithm, not the encoder identity.
    /// <para>内置 DEFLATE 编码器的名称，作为 <see cref="Deflate"/> 的别名接受。它选择同一个磁盘算法，
    /// 并解析为 <see cref="ErofsDeflateEncoder.Kite"/>；不列入 <see cref="Ordered"/>，因为选项显示的是算法而非编码器身份。</para></summary>
    public const string Kite = "kite";

    /// <summary>DEFLATE through the alternative encoder named <c>libdeflate</c>. The on-disk
    /// algorithm stays DEFLATE; this token only selects the encoder identity.
    /// <para>经名为 <c>libdeflate</c> 的另一种编码器输出的 DEFLATE。磁盘算法仍是 DEFLATE；该令牌只选择
    /// 编码器身份。</para></summary>
    public const string LibDeflate = "libdeflate";

    /// <summary>Zstandard payload.<para>Zstandard 数据。</para></summary>
    public const string Zstd = "zstd";

    /// <summary>The picker choices in display order.<para>按显示顺序排列的选项。</para></summary>
    /// <value>Read-only list <c>lz4, lz4hc, lzma, deflate, libdeflate, zstd</c>, shared across threads.
    /// <para>只读列表 <c>lz4, lz4hc, lzma, deflate, libdeflate, zstd</c>，可跨线程共享。</para></value>
    public static IReadOnlyList<string> Ordered { get; } = [Lz4, Lz4HighCompression, Lzma, Deflate, LibDeflate, Zstd];

    /// <summary>Normalizes a free-form selector to one of <see cref="Ordered"/>, mapping the <see cref="Kite"/> alias
    /// onto <see cref="Deflate"/>, and falling back to <see cref="Lz4"/> for unknown or empty input so untrusted metadata
    /// never selects an unintended codec.
    /// <para>将自由形式的选择器规范化为 <see cref="Ordered"/> 之一：把 <see cref="Kite"/> 别名映射为
    /// <see cref="Deflate"/>，空或未知输入回退到 <see cref="Lz4"/>，使不可信元数据永远不会选到非预期编解码器。</para></summary>
    /// <param name="selector">Token matched case-insensitively against <see cref="Kite"/> and <see cref="Ordered"/>;
    /// <see langword="null"/> or any unmatched value maps to <see cref="Lz4"/>.
    /// <para>与 <see cref="Kite"/> 及 <see cref="Ordered"/> 逐项做忽略大小写匹配的令牌；<see langword="null"/> 或未匹配的值
    /// 映射为 <see cref="Lz4"/>。</para></param>
    /// <returns>The canonical token from <see cref="Ordered"/>.
    /// <para><see cref="Ordered"/> 中的规范令牌。</para></returns>
    public static string Normalize(string? selector)
    {
        if (string.Equals(selector, Kite, StringComparison.OrdinalIgnoreCase))
        {
            return Deflate;
        }

        return Ordered.FirstOrDefault(token => string.Equals(token, selector, StringComparison.OrdinalIgnoreCase)) ?? Lz4;
    }

    /// <summary>
    /// Resolves a selector into the disk algorithm and the LZ4HC encoder flag.
    /// <para>将选择器解析为磁盘算法与 LZ4HC 编码器标志。</para>
    /// </summary>
    /// <param name="selector">Free-form token normalized by <see cref="Normalize"/>; <see langword="null"/> or
    /// unknown input resolves to plain LZ4.
    /// <para>由 <see cref="Normalize"/> 规范化的自由形式令牌；<see langword="null"/> 或未知输入解析为普通 LZ4。</para></param>
    /// <returns>A pair of the on-disk <see cref="ErofsCompressionAlgorithm"/> and whether the LZ4 payload
    /// must use the HC encoder; the flag is only <see langword="true"/> for the <c>lz4hc</c> token.
    /// <para>磁盘 <see cref="ErofsCompressionAlgorithm"/> 与 LZ4 数据是否使用 HC 编码器的组合；该标志仅在
    /// <c>lz4hc</c> 令牌时为 <see langword="true"/>。</para></returns>
    public static (ErofsCompressionAlgorithm Algorithm, bool Lz4HighCompression) Parse(string? selector)
        => Normalize(selector) switch
        {
            Lz4HighCompression => (ErofsCompressionAlgorithm.Lz4, true),
            Lzma => (ErofsCompressionAlgorithm.Lzma, false),
            Deflate => (ErofsCompressionAlgorithm.Deflate, false),
            LibDeflate => (ErofsCompressionAlgorithm.Deflate, false),
            Zstd => (ErofsCompressionAlgorithm.Zstd, false),
            _ => (ErofsCompressionAlgorithm.Lz4, false),
        };

    /// <summary>
    /// Resolves a selector into the disk algorithm, the LZ4HC encoder flag and the DEFLATE encoder identity, which
    /// is the full selection a build needs. <see cref="Parse"/> keeps returning the first two axes for callers that
    /// predate the alternative DEFLATE encoder.
    /// <para>把选择器解析为磁盘算法、LZ4HC 编码器标志与 DEFLATE 编码器身份，即构建所需的完整选择。<see cref="Parse"/>
    /// 仍为早于替代 DEFLATE 编码器的调用方返回前两个轴。</para>
    /// </summary>
    /// <param name="selector">Free-form token normalized by <see cref="Normalize"/>; <see langword="null"/> or
    /// unknown input resolves to plain LZ4.
    /// <para>由 <see cref="Normalize"/> 规范化的自由形式令牌；<see langword="null"/> 或未知输入解析为普通 LZ4。</para></param>
    /// <returns>The complete codec selection; a DEFLATE token, including the <see cref="Kite"/> alias, resolves to
    /// <see cref="ErofsDeflateEncoder.Kite"/> and <see cref="LibDeflate"/> resolves to
    /// <see cref="ErofsDeflateEncoder.LibDeflate"/>. <para>完整的编解码器选择；DEFLATE 令牌（含 <see cref="Kite"/> 别名）
    /// 解析为 <see cref="ErofsDeflateEncoder.Kite"/>，<see cref="LibDeflate"/> 解析为
    /// <see cref="ErofsDeflateEncoder.LibDeflate"/>。</para></returns>
    public static ErofsSelectorSelection ParseSelection(string? selector)
    {
        var token = Normalize(selector);
        var (algorithm, highCompression) = Parse(token);
        return new ErofsSelectorSelection(algorithm, highCompression,
            token == LibDeflate ? ErofsDeflateEncoder.LibDeflate : ErofsDeflateEncoder.Kite);
    }
}

/// <summary>One fully resolved selector choice: the on-disk algorithm, the LZ4HC flag and the DEFLATE encoder.
/// <para>一次完整解析的选择器结果：磁盘算法、LZ4HC 标志与 DEFLATE 编码器。</para>
/// </summary>
/// <param name="Algorithm">On-disk algorithm the token names.<para>令牌指名的磁盘算法。</para></param>
/// <param name="Lz4HighCompression">Whether the LZ4 payload uses the HC encoder.
/// <para>LZ4 数据是否使用 HC 编码器。</para></param>
/// <param name="DeflateEncoder">DEFLATE encoder identity to honour.<para>要兑现的 DEFLATE 编码器身份。</para></param>
public readonly record struct ErofsSelectorSelection(
    ErofsCompressionAlgorithm Algorithm,
    bool Lz4HighCompression,
    ErofsDeflateEncoder DeflateEncoder);