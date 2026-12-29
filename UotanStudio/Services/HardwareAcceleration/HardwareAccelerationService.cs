using System.Runtime.InteropServices;
using UotanStudio.Hash.Simd;

namespace UotanStudio.Services.HardwareAcceleration;

internal sealed record HardwareAccelerationTarget
{
    /// <summary>Initializes one dispatch target.
    /// <para>初始化一个分派目标。</para>
    /// </summary>
    /// <param name="isa">The instruction family.<para>指令族。</para></param>
    /// <param name="titleKey">The localized title key.<para>本地化标题键。</para></param>
    /// <param name="descriptionKey">The localized description key.<para>本地化说明键。</para></param>
    /// <param name="widthBytes">Bytes consumed per vector iteration.<para>每轮向量迭代消费的字节数。</para></param>
    internal HardwareAccelerationTarget(SimdIsa isa, string titleKey, string descriptionKey, int widthBytes)
    {
        Isa = isa;
        TitleKey = titleKey;
        DescriptionKey = descriptionKey;
        WidthBytes = widthBytes;
    }

    internal SimdIsa Isa { get; }

    internal string TitleKey { get; }

    internal string DescriptionKey { get; }

    internal int WidthBytes { get; }
}

internal static class HardwareAccelerationService
{
    internal const string AutoTitleKey = "Settings_HardwareAccelerationPathAuto";

    internal static SimdIsa DowngradeTarget => SimdOps.ProcessIsaCeiling;

    /// <summary>
    /// Publishes the process-wide dispatch policy to every SIMD facade, including the media converter's gate that
    /// cannot reference the hash library.
    /// <para>把进程级分派策略发布到所有 SIMD 门面，包括无法引用哈希库的媒体转换器门控。</para>
    /// </summary>
    /// <param name="ceiling">The instruction-family ceiling.<para>指令族上限。</para></param>
    /// <param name="softwareFallback">Whether the scalar fallback is forced.<para>是否强制标量回退。</para></param>
    internal static void ApplyPolicy(SimdIsa ceiling, bool softwareFallback)
    {
        SimdOps.ProcessSoftwareFallback = softwareFallback;
        SimdOps.ProcessIsaCeiling = ceiling;

        UotanStudio.Media.Decoding.Nv12ToBgraConverter.SimdGate.SoftwareFallback = softwareFallback;
        UotanStudio.Media.Decoding.Nv12ToBgraConverter.SimdGate.AllowAvx2 = Allowed(SimdIsa.Avx2, ceiling, softwareFallback);
        UotanStudio.Media.Decoding.Nv12ToBgraConverter.SimdGate.AllowSsse3 = Allowed(SimdIsa.Avx2, ceiling, softwareFallback);
        UotanStudio.Media.Decoding.Nv12ToBgraConverter.SimdGate.AllowSse2 = Allowed(SimdIsa.Avx2, ceiling, softwareFallback);
        UotanStudio.Media.Decoding.Nv12ToBgraConverter.SimdGate.AllowVector128 =
            RuntimeInformation.ProcessArchitecture == System.Runtime.InteropServices.Architecture.Arm64
                ? Allowed(SimdIsa.AdvSimd, ceiling, softwareFallback)
                : Allowed(SimdIsa.Avx2, ceiling, softwareFallback);
    }

    private static bool Allowed(SimdIsa family, SimdIsa ceiling, bool softwareFallback)
    {
        if (softwareFallback || ceiling == SimdIsa.None)
        {
            return !softwareFallback;
        }

        var order = SimdOps.DispatchOrder;
        var familyIndex = -1;
        var ceilingIndex = -1;
        for (var index = 0; index < order.Count; index++)
        {
            if (order[index] == family)
            {
                familyIndex = index;
            }

            if (order[index] == ceiling)
            {
                ceilingIndex = index;
            }
        }

        return familyIndex >= 0 && ceilingIndex >= 0 && familyIndex >= ceilingIndex;
    }

    internal static SimdIsa ActiveIsa => SimdCapabilities.EffectiveIsa;

    internal static SimdIsa DetectedIsa => SimdCapabilities.ActiveIsa;

    internal static bool LacksVectorSupport => !SimdCapabilities.HardwareAccelerated;

    /// <summary>
    /// Gets the number of bytes one vector iteration consumes on the given family.
    /// <para>获取给定指令族每轮向量迭代消费的字节数。</para>
    /// </summary>
    /// <param name="isa">The instruction family.<para>指令族。</para></param>
    /// <returns>The block width in bytes, <c>1</c> for the scalar loop.
    /// <para>块宽（字节），标量循环为 <c>1</c>。</para></returns>
    internal static int WidthOf(SimdIsa isa) => isa switch
    {
        SimdIsa.Scalar => 1,
        SimdIsa.AdvSimd or SimdIsa.ArmCrc or SimdIsa.ArmCrypto or SimdIsa.LoongArchLsx => 16,
        SimdIsa.Avx2 or SimdIsa.LoongArchLasx => 32,
        SimdIsa.Avx512 or SimdIsa.Avx10 => 64,
        _ => SimdCapabilities.ActiveVectorWidthBytes,
    };

    /// <summary>
    /// Builds the selectable dispatch targets of the running machine: the automatic entry, then every family this
    /// processor actually reports, widest first, ending with the scalar software loop.
    /// <para>构建当前机器可选的派发目标：自动项、当前处理器实际报告的全部指令族（从宽到窄），并以标量软件循环
    /// 收尾。</para>
    /// </summary>
    /// <returns>The targets in display order; the first entry is the automatic choice and the last one is always
    /// <see cref="SimdIsa.Scalar"/>.
    /// <para>按显示顺序排列的目标；首项是自动选择，末项始终是 <see cref="SimdIsa.Scalar"/>。</para></returns>
    /// <remarks>
    /// Families are filtered by <see cref="SimdCapabilities.IsUsable"/>, which requires both processor detection and
    /// a runnable byte-block kernel, so ARM families are not offered on x64 through their shared 128-bit kernel.
    /// <para>指令族按 <see cref="SimdCapabilities.IsUsable"/> 过滤，它同时要求处理器报告与可运行的字节块内核，
    /// 因此 ARM 系列不会因共用 128 位内核而被错误列在 x64 上。</para>
    /// </remarks>
    internal static IReadOnlyList<HardwareAccelerationTarget> Targets()
    {
        List<HardwareAccelerationTarget> targets =
        [
            new HardwareAccelerationTarget(SimdIsa.None, AutoTitleKey, AutoTitleKey, SimdCapabilities.ActiveVectorWidthBytes),
        ];

        foreach (var isa in SimdOps.DispatchOrder)
        {
            if (isa != SimdIsa.Scalar && IsUsableTarget(isa))
            {
                targets.Add(new HardwareAccelerationTarget(isa, TitleKeyOf(isa), DescriptionKeyOf(isa), WidthOf(isa)));
            }
        }

        targets.Add(new HardwareAccelerationTarget(
            SimdIsa.Scalar,
            "Settings_HardwareAccelerationPathScalar",
            "Settings_HardwareAccelerationPathScalarHint",
            1));
        return targets;
    }

    /// <summary>
    /// Reports whether one instruction family is both detected on the running processor and backed by a runnable
    /// byte-block kernel, so the settings page only lists targets this machine can honour.
    /// <para>报告某个指令族是否既被当前处理器检测到，又有可运行的字节块内核，使设置页只列出本机能够兑现的目标。</para>
    /// </summary>
    /// <param name="isa">The instruction family to test.<para>待检测的指令族。</para></param>
    /// <returns><see langword="true"/> when <see cref="SimdCapabilities.IsUsable"/> accepts the family.
    /// <para><see cref="SimdCapabilities.IsUsable"/> 接受该指令族时为 <see langword="true"/>。</para></returns>
    private static bool IsUsableTarget(SimdIsa isa) => SimdCapabilities.IsUsable(isa);

    internal static string Architecture => RuntimeInformation.ProcessArchitecture switch
    {
        System.Runtime.InteropServices.Architecture.X64 => "x64",
        System.Runtime.InteropServices.Architecture.X86 => "x86",
        System.Runtime.InteropServices.Architecture.Arm64 => "Arm64",
        System.Runtime.InteropServices.Architecture.Arm => "Arm",
        System.Runtime.InteropServices.Architecture.LoongArch64 => "LoongArch64",
        System.Runtime.InteropServices.Architecture.RiscV64 => "RiscV64",
        System.Runtime.InteropServices.Architecture.Wasm => "Wasm",
        _ => RuntimeInformation.ProcessArchitecture.ToString(),
    };

    /// <summary>
    /// Gets the locale key naming one family.
    /// <para>获取命名某个指令族的语言资源键。</para>
    /// </summary>
    /// <param name="isa">The instruction family.<para>指令族。</para></param>
    /// <returns>The title key.<para>标题键。</para></returns>
    internal static string TitleKeyOf(SimdIsa isa) => isa switch
    {
        SimdIsa.Avx10 => "Settings_HardwareAccelerationPathAvx10",
        SimdIsa.Avx512 => "Settings_HardwareAccelerationPathAvx512",
        SimdIsa.Avx2 => "Settings_HardwareAccelerationPathAvx2",
        SimdIsa.Sve2 => "Settings_HardwareAccelerationPathSve2",
        SimdIsa.Sve => "Settings_HardwareAccelerationPathSve",
        SimdIsa.AdvSimd => "Settings_HardwareAccelerationPathAdvSimd",
        SimdIsa.ArmCrc => "Settings_HardwareAccelerationPathArmCrc",
        SimdIsa.ArmCrypto => "Settings_HardwareAccelerationPathArmCrypto",
        SimdIsa.LoongArchLsx => "Settings_HardwareAccelerationPathLoongArchLsx",
        SimdIsa.LoongArchLasx => "Settings_HardwareAccelerationPathLoongArchLasx",
        SimdIsa.RiscVVector => "Settings_HardwareAccelerationPathRiscVVector",
        SimdIsa.PortableVectors => "Settings_HardwareAccelerationPathPortableVectors",
        _ => "Settings_HardwareAccelerationPathScalar",
    };

    /// <summary>
    /// Gets the locale key describing one family.
    /// <para>获取描述某个指令族的语言资源键。</para>
    /// </summary>
    /// <param name="isa">The instruction family.<para>指令族。</para></param>
    /// <returns>The description key.<para>说明键。</para></returns>
    internal static string DescriptionKeyOf(SimdIsa isa) => isa switch
    {
        SimdIsa.Avx10 => "Settings_HardwareAccelerationPathAvx10Hint",
        SimdIsa.Avx512 => "Settings_HardwareAccelerationPathAvx512Hint",
        SimdIsa.Avx2 => "Settings_HardwareAccelerationPathAvx2Hint",
        SimdIsa.Sve2 => "Settings_HardwareAccelerationPathSve2Hint",
        SimdIsa.Sve => "Settings_HardwareAccelerationPathSveHint",
        SimdIsa.AdvSimd => "Settings_HardwareAccelerationPathAdvSimdHint",
        SimdIsa.ArmCrc => "Settings_HardwareAccelerationPathArmCrcHint",
        SimdIsa.ArmCrypto => "Settings_HardwareAccelerationPathArmCryptoHint",
        SimdIsa.LoongArchLsx => "Settings_HardwareAccelerationPathLoongArchLsxHint",
        SimdIsa.LoongArchLasx => "Settings_HardwareAccelerationPathLoongArchLasxHint",
        SimdIsa.RiscVVector => "Settings_HardwareAccelerationPathRiscVVectorHint",
        SimdIsa.PortableVectors => "Settings_HardwareAccelerationPathPortableVectorsHint",
        _ => "Settings_HardwareAccelerationPathScalarHint",
    };
}