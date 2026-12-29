namespace UotanStudio.FileSystem.Erofs;

internal static class ErofsCompressionLevel
{
    internal const int Lz4HighCompressionBest = 12;

    internal const int Lz4HighCompressionDefault = 9;

    internal const int LzmaBest = 109;

    internal const int DeflateBest = 9;

    internal const int ZstdLowest = -131072;

    internal const int ZstdBest = 22;

    internal const int DefaultLzmaPreset = 6;

    internal const int MaximumPreset = 9;

    /// <summary>
    /// Validates a requested level against the selected codec and returns the level the EROFS encoder applies.
    /// A level above the codec's ceiling is an error. A negative level is accepted everywhere: MicroLZMA and
    /// DEFLATE map it to their codec defaults (preset 6 and level 1), Zstandard passes it through and the engine
    /// clamps it to its lowest accepted level, and LZ4HC maps it to level 9. Plain LZ4 has no
    /// level axis, so the value is returned unchanged and ignored by the fast searcher, which always runs at
    /// acceleration 1. MicroLZMA additionally rejects the 10..99 gap because it names no preset.
    /// <para>按所选编解码器的规则校验请求的等级并返回 EROFS 编码器实际应用的等级。超过编解码器上限属于错误。
    /// 负值在所有编解码器上都被接受：MicroLZMA 与 DEFLATE 映射到各自的编解码器默认值（预设 6 与等级 1），
    /// Zstandard 原样传递并由引擎截断到其最低可用等级，LZ4HC 映射到等级 9。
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

    internal readonly record struct LzmaPreset(int Preset, bool Extreme);

    /// <summary>
    /// Resolves the MicroLZMA preset. Negative levels select preset 6, levels 0–9 select the corresponding preset,
    /// and levels 100–109 enable extreme mode for presets 0–9.
    /// <para>解析 MicroLZMA 预设。负值选择预设 6，0–9 选择对应预设，100–109 对预设 0–9 启用极限模式。</para>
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