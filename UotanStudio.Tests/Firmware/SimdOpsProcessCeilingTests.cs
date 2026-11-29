using UotanStudio.Hash.Simd;
using Xunit;

namespace UotanStudio.Tests.Firmware;

[CollectionDefinition("SIMD process ceiling", DisableParallelization = true)]
public sealed class SimdProcessCeilingCollection;

/// <summary>
/// Pins the process-wide instruction-set ceiling to report exactly the family it selected, to skip families the
/// processor does not report, and to preserve byte-block results for every usable target.
/// <para>钉住进程级指令族上限：准确报告所选指令族、跳过处理器未报告的族，并保证每个可用目标下字节块结果不变。</para>
/// </summary>
/// <remarks>
/// The ceiling is process-wide, so this class runs in its own non-parallel collection and restores both switches in a
/// finally block.
/// <para>上限作用于整个进程，因此本类在独立的非并行 collection 中运行，并在 finally 中恢复两个开关。</para>
/// </remarks>
[Collection("SIMD process ceiling")]
public sealed class SimdOpsProcessCeilingTests
{
    [Fact]
    public void ProcessIsaCeiling_EachUsableFamily_ReportsItselfAndKeepsResults()
    {
        var data = Pattern(512, 37, 11);
        var source = Pattern(512, 91, 203);
        var expectedXor = new byte[data.Length];
        for (var index = 0; index < data.Length; index++)
        {
            expectedXor[index] = (byte)(data[index] ^ source[index]);
        }

        ulong expectedSum = 0;
        foreach (var value in data)
        {
            expectedSum += value;
        }

        var previousCeiling = SimdOps.ProcessIsaCeiling;
        var previousFallback = SimdOps.ProcessSoftwareFallback;
        try
        {
            foreach (var isa in SimdOps.DispatchOrder)
            {
                if (!SimdCapabilities.IsUsable(isa))
                {
                    continue;
                }

                SimdOps.ProcessSoftwareFallback = false;
                SimdOps.ProcessIsaCeiling = isa;
                Assert.Equal(isa, SimdCapabilities.EffectiveIsa);

                var expectedWidth = isa switch
                {
                    SimdIsa.Scalar => 1,
                    SimdIsa.Sse2 or SimdIsa.Ssse3 or SimdIsa.Sse41 or SimdIsa.Sse42
                        or SimdIsa.AdvSimd or SimdIsa.ArmCrc or SimdIsa.ArmCrypto
                        or SimdIsa.LoongArchLsx => 16,
                    SimdIsa.Avx2 or SimdIsa.LoongArchLasx => 32,
                    SimdIsa.Avx512 or SimdIsa.Avx10 => 64,
                    _ => SimdCapabilities.EffectiveVectorWidthBytes,
                };
                Assert.Equal(expectedWidth, SimdCapabilities.EffectiveVectorWidthBytes);

                var actual = (byte[])data.Clone();
                SimdOps.XorInPlace(actual, source);
                Assert.Equal(expectedXor, actual);
                Assert.Equal((uint)expectedSum, SimdOps.SumBytes(data));
            }
        }
        finally
        {
            SimdOps.ProcessSoftwareFallback = previousFallback;
            SimdOps.ProcessIsaCeiling = previousCeiling;
        }
    }

    [Fact]
    public void ProcessIsaCeiling_UnreportedFamily_SkipsToNextReportedFamily()
    {
        var order = System.Linq.Enumerable.ToArray(SimdOps.DispatchOrder);
        var previousCeiling = SimdOps.ProcessIsaCeiling;
        var previousFallback = SimdOps.ProcessSoftwareFallback;
        try
        {
            SimdOps.ProcessSoftwareFallback = false;
            for (var index = 0; index < order.Length; index++)
            {
                var isa = order[index];
                if ((SimdCapabilities.SupportedIsas & isa) != 0)
                {
                    continue;
                }

                SimdOps.ProcessIsaCeiling = isa;
                var effective = SimdCapabilities.EffectiveIsa;
                var effectiveIndex = Array.IndexOf(order, effective);
                Assert.True(effective == SimdIsa.Scalar || effectiveIndex > index);
                Assert.True(effective == SimdIsa.Scalar || SimdCapabilities.IsUsable(effective));
            }
        }
        finally
        {
            SimdOps.ProcessSoftwareFallback = previousFallback;
            SimdOps.ProcessIsaCeiling = previousCeiling;
        }
    }

    [Fact]
    public void SimdCapabilities_IsUsable_ImpliesReportedFamily()
    {
        foreach (var isa in Enum.GetValues<SimdIsa>())
        {
            if (SimdCapabilities.IsUsable(isa))
            {
                Assert.True((SimdCapabilities.SupportedIsas & isa) != 0, isa.ToString());
            }
        }
    }

    private static byte[] Pattern(int length, int multiplier, int seed)
    {
        var data = new byte[length];
        for (var index = 0; index < length; index++)
        {
            data[index] = (byte)((index * multiplier + seed) & 0xFF);
        }

        return data;
    }
}