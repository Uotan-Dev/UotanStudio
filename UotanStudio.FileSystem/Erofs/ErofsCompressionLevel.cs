namespace UotanStudio.FileSystem.Erofs;

/// <summary>
/// Per-codec compression level rules. The level is a codec property rather than an image-format property, so
/// one shared range cannot describe every algorithm: LZ4HC accepts 0..12 and maps a negative request to
/// <c>LZ4HC_CLEVEL_DEFAULT</c> (9); plain LZ4 has no level axis, so the value is ignored and the fast searcher
/// always runs at acceleration 1; MicroLZMA follows liblzma presets, where a negative value selects preset 6,
/// 0..9 select the preset directly and 100..109 select it in extreme mode; DEFLATE accepts 0..9 with a negative
/// value selecting level 1; and Zstandard accepts up to <c>ZSTD_maxCLevel()</c> (22) with any negative value
/// passed to the engine, which clamps it to <c>ZSTD_minCLevel()</c> (−131072) and selects the fast strategy. A
/// level above a codec's ceiling is an error; the 10..99 MicroLZMA gap is an error because it names no preset.
/// <para>逐编解码器的压缩等级规则。等级属于编解码器而非镜像格式属性，因此单一区间无法描述所有算法：LZ4HC 接受
/// 0..12，负值映射到 <c>LZ4HC_CLEVEL_DEFAULT</c>（9）；纯 LZ4 没有等级轴，该值被忽略且快速搜索器恒以加速度 1
/// 运行；MicroLZMA 跟随 liblzma 预设，负值选择预设 6，0..9 直接选择预设，100..109 以 extreme 模式选择；
/// DEFLATE 接受 0..9，负值选择等级 1；Zstandard 接受至 <c>ZSTD_maxCLevel()</c>（22），任意负值交给引擎，
/// 由引擎截断到 <c>ZSTD_minCLevel()</c>（−131072）并选择快速策略。超过编解码器上限的等级属于错误；
/// MicroLZMA 的 10..99 空档不指名任何预设，同样属于错误。</para>
/// </summary>
internal static class ErofsCompressionLevel
{
    /// <summary>Highest LZ4HC level (<c>LZ4HC_CLEVEL_MAX</c>).
    /// <para>LZ4HC 的最高等级（<c>LZ4HC_CLEVEL_MAX</c>）。</para></summary>
    internal const int Lz4HighCompressionBest = 12;

    /// <summary>LZ4HC level a negative request resolves to, <c>LZ4HC_CLEVEL_DEFAULT</c> (9).
    /// <para>负请求解析出的 LZ4HC 等级，即 <c>LZ4HC_CLEVEL_DEFAULT</c>（9）。</para></summary>
    internal const int Lz4HighCompressionDefault = 9;

    /// <summary>Highest MicroLZMA level; 100..109 select a preset in extreme mode.
    /// <para>MicroLZMA 的最高等级；100..109 选择 extreme 模式下的预设。</para></summary>
    internal const int LzmaBest = 109;

    /// <summary>Highest DEFLATE level.<para>DEFLATE 的最高等级。</para></summary>
    internal const int DeflateBest = 9;

    /// <summary>Lowest Zstandard level libzstd accepts, <c>ZSTD_minCLevel()</c>; negative levels select the fast
    /// strategy and a more negative value is faster and less dense.
    /// <para>libzstd 接受的最低 Zstandard 等级，即 <c>ZSTD_minCLevel()</c>；负值选择快速策略，越负越快、密度越低。</para></summary>
    internal const int ZstdLowest = -131072;

    /// <summary>Highest Zstandard level.<para>Zstandard 的最高等级。</para></summary>
    internal const int ZstdBest = 22;

    /// <summary>Preset a negative MicroLZMA level resolves to, matching liblzma's <c>LZMA_PRESET_DEFAULT</c>.
    /// <para>负的 MicroLZMA 等级解析出的预设，对应 liblzma 的 <c>LZMA_PRESET_DEFAULT</c>。</para></summary>
    internal const int DefaultLzmaPreset = 6;

    /// <summary>Highest preset index on the 0-9 liblzma scale.
    /// <para>liblzma 0-9 预设标度的最大索引。</para></summary>
    internal const int MaximumPreset = 9;

    /// <summary>
    /// Validates a requested level against the selected codec and returns the level the EROFS encoder applies.
    /// A level above the codec's ceiling is an error. A negative level is accepted everywhere: MicroLZMA and
    /// DEFLATE map it to their codec defaults (preset 6 and level 1), Zstandard passes it through and the engine
    /// clamps it to <c>ZSTD_minCLevel()</c>, and LZ4HC maps it to <c>LZ4HC_CLEVEL_DEFAULT</c> (9). Plain LZ4 has no
    /// level axis, so the value is returned unchanged and ignored by the fast searcher, which always runs at
    /// acceleration 1. MicroLZMA additionally rejects the 10..99 gap because it names no preset.
    /// <para>按所选编解码器的规则校验请求的等级并返回 EROFS 编码器实际应用的等级。超过编解码器上限属于错误。
    /// 负值在所有编解码器上都被接受：MicroLZMA 与 DEFLATE 映射到各自的编解码器默认值（预设 6 与等级 1），
    /// Zstandard 原样传递并由引擎截断到 <c>ZSTD_minCLevel()</c>，LZ4HC 映射到 <c>LZ4HC_CLEVEL_DEFAULT</c>（9）。
    /// 纯 LZ4 没有等级轴，因此该值原样返回并被快速搜索器忽略（加速度恒为 1）。MicroLZMA 还拒绝不指名任何预设的
    /// 10..99 空档。</para>
    /// </summary>
    /// <param name="algorithm">Codec whose rules apply; an undefined value raises rather than guessing.
    /// <para>适用规则的编解码器；未定义值直接抛错而不是猜测。</para></param>
    /// <param name="level">Requested level.<para>请求的等级。</para></param>
    /// <param name="highCompression">Whether the LZ4 payload selects the HC searcher; the LZ4 family takes its
    /// level only through the HC encoder.<para>LZ4 数据是否选择 HC 搜索器；LZ4 族的等级只由 HC 编码器承载。</para></param>
    /// <returns>The level the EROFS encoder applies, or the unchanged value for plain LZ4.
    /// <para>EROFS 编码器实际应用的等级；纯 LZ4 时返回原值。</para></returns>
    /// <exception cref="ArgumentOutOfRangeException">The level exceeds the codec's ceiling, lies in the
    /// MicroLZMA 10..99 gap, or the algorithm is not defined.
    /// <para>等级超过编解码器上限、落在 MicroLZMA 10..99 空档，或算法未定义。</para></exception>
    internal static int Validate(ErofsCompressionAlgorithm algorithm, int level, bool highCompression = false)
    {
        if (!Enum.IsDefined(algorithm))
        {
            throw new ArgumentOutOfRangeException(nameof(algorithm), algorithm, "Unknown EROFS compression algorithm.");
        }

        switch (algorithm)
        {
            case ErofsCompressionAlgorithm.Lz4:
                if (!highCompression)
                {
                    return level;
                }

                if (level > Lz4HighCompressionBest)
                {
                    throw new ArgumentOutOfRangeException(
                        nameof(level),
                        level,
                        $"EROFS LZ4HC compression level must not exceed {Lz4HighCompressionBest} (LZ4HC_CLEVEL_MAX).");
                }

                return level < 0 ? Lz4HighCompressionDefault : level;
            case ErofsCompressionAlgorithm.Lzma:
                if (level > LzmaBest)
                {
                    throw new ArgumentOutOfRangeException(
                        nameof(level),
                        level,
                        $"EROFS MicroLZMA compression level must not exceed {LzmaBest}; 100..109 select extreme presets.");
                }

                if (level is > MaximumPreset and < 100)
                {
                    throw new ArgumentOutOfRangeException(
                        nameof(level),
                        level,
                        "EROFS MicroLZMA levels 10..99 name no preset; use 0..9, or 100..109 for an extreme preset.");
                }

                return level;
            case ErofsCompressionAlgorithm.Deflate:
                if (level > DeflateBest)
                {
                    throw new ArgumentOutOfRangeException(
                        nameof(level),
                        level,
                        $"EROFS DEFLATE compression level must not exceed {DeflateBest}; a negative value selects level 1.");
                }

                return level;
            case ErofsCompressionAlgorithm.Zstd:
                if (level > ZstdBest)
                {
                    throw new ArgumentOutOfRangeException(
                        nameof(level),
                        level,
                        $"EROFS Zstandard compression level must not exceed {ZstdBest}; a negative value selects the fast strategy.");
                }

                return level;
            default:
                throw new ArgumentOutOfRangeException(nameof(algorithm), algorithm, "Unknown EROFS compression algorithm.");
        }
    }

    /// <summary>MicroLZMA preset and extreme flag resolved from an EROFS level.
    /// <para>由 EROFS 等级解析出的 MicroLZMA 预设与 extreme 标志。</para>
    /// </summary>
    /// <param name="Preset">Preset index on the 0-9 liblzma scale; the dictionary size is supplied separately.
    /// <para>liblzma 0-9 标度上的预设索引；字典大小另行提供。</para></param>
    /// <param name="Extreme">Whether the preset runs in extreme mode.
    /// <para>预设是否以 extreme 模式运行。</para></param>
    internal readonly record struct LzmaPreset(int Preset, bool Extreme);

    /// <summary>
    /// Resolves an EROFS MicroLZMA level into the liblzma preset semantics the encoder applies: a negative
    /// level selects preset 6, 0..9 select the preset directly, and 100..109 select the preset named by the
    /// low two digits in extreme mode. The managed encoder exposes no separate algorithm or fast-byte axis,
    /// so the preset is the axis this mapping feeds.
    /// <para>把 EROFS MicroLZMA 等级解析成编码器采用的 liblzma 预设语义：负值选择预设 6，0..9 直接选择该预设，
    /// 100..109 选择低两位命名的预设并以 extreme 模式运行。托管编码器不暴露独立的算法或 fast-bytes 轴，因此该映射
    /// 喂给它的轴是预设。</para>
    /// </summary>
    /// <param name="level">EROFS level already validated by <see cref="Validate"/> or supplied directly.
    /// <para>已由 <see cref="Validate"/> 校验或直接提供的 EROFS 等级。</para></param>
    /// <returns>The preset and extreme flag to apply.<para>要应用的预设与 extreme 标志。</para></returns>
    internal static LzmaPreset ResolveLzmaPreset(int level)
    {
        if (level < 0)
        {
            return new LzmaPreset(DefaultLzmaPreset, false);
        }

        return level >= 100
            ? new LzmaPreset(Math.Clamp(level - 100, 0, MaximumPreset), true)
            : new LzmaPreset(Math.Clamp(level, 0, MaximumPreset), false);
    }

    /// <summary>
    /// Resolves a DEFLATE level: a negative value selects the codec default 1, any other value is capped at 9.
    /// <para>解析 DEFLATE 等级：负值选择编解码器默认值 1，其余取值截到 9。</para>
    /// </summary>
    /// <param name="level">EROFS level already validated. <para>已经校验的 EROFS 等级。</para></param>
    /// <returns>The level handed to the DEFLATE encoder.
    /// <para>交给 DEFLATE 编码器的等级。</para></returns>
    internal static int ResolveDeflateLevel(int level)
        => level < 0 ? 1 : Math.Clamp(level, 0, DeflateBest);

    /// <summary>
    /// Reports the highest level a codec accepts, used by the settings-facing surfaces that need to bound a
    /// user-supplied value without knowing the codec internals.
    /// <para>返回编解码器接受的最高等级，供需要在不了解编解码器内部实现的前提下约束用户输入的界面使用。</para>
    /// </summary>
    /// <param name="algorithm">Codec to describe.<para>待描述的编解码器。</para></param>
    /// <param name="highCompression">Whether the LZ4 payload uses the HC encoder, which is what carries the
    /// level for the LZ4 family.<para>LZ4 数据是否使用 HC 编码器，LZ4 族的等级正是由它承载。</para></param>
    /// <returns>The codec's highest accepted level.<para>该编解码器接受的最高等级。</para></returns>
    internal static int Best(ErofsCompressionAlgorithm algorithm, bool highCompression) => algorithm switch
    {
        ErofsCompressionAlgorithm.Lz4 => Lz4HighCompressionBest,
        ErofsCompressionAlgorithm.Lzma => LzmaBest,
        ErofsCompressionAlgorithm.Deflate => DeflateBest,
        ErofsCompressionAlgorithm.Zstd => ZstdBest,
        _ => 0,
    };
}