using UotanStudio.Firmware.BootSecurity.Avb;
using UotanStudio.Hash.Simd;
using Xunit;

namespace UotanStudio.Tests.Firmware;

/// <summary>
/// Pins the GFNI and nibble-split constant multiplies used by AVB FEC to the byte-at-a-time reference for every
/// coefficient, row length and process instruction-set ceiling. The GFNI matrix encoding is bit-order sensitive: a
/// single reversed bit would silently corrupt FEC parity written to disk, so the full coefficient and byte domain is
/// compared rather than a handful of spot values.
/// <para>逐系数、逐长度、逐进程指令族上限把 AVB FEC 使用的 GFNI 与 nibble-split 常数乘法钉到逐字节参考实现上。GFNI 矩阵
/// 编码对位序敏感，一个位反转就会静默损坏落盘校验码，因此比较完整系数与字节域而不是少量抽样值。</para>
/// </summary>
/// <remarks>
/// The ceiling is process-wide, so the classes that change it share the non-parallel SIMD collection and restore both
/// switches in a finally block.
/// <para>指令族上限作用于整个进程，因此修改它的类共用非并行 SIMD collection，并在 finally 中恢复两个开关。</para>
/// </remarks>
[Collection("SIMD process ceiling")]
public sealed class AvbFecGfniTests
{
    private static readonly int[] RowLengths = [0, 1, 15, 16, 31, 32, 63, 64, 4096];

    private static readonly byte[] Coefficients = [0, 1, 2, 3, 0x53, 0xFF];

    [Theory]
    [MemberData(nameof(CoefficientLengthCases))]
    public void XorMultiplyConstant_EachCoefficientAndLength_MatchesScalarReference(int length, byte coefficient)
    {
        var source = Pattern(length, 17);
        var vectorPath = Pattern(length, 91);
        var scalarPath = (byte[])vectorPath.Clone();

        AvbFecCodec.XorMultiplyConstant(vectorPath, source, coefficient);
        AvbFecCodec.XorMultiplyConstantScalar(scalarPath, source, coefficient);

        Assert.Equal(scalarPath, vectorPath);
    }

    [Theory]
    [MemberData(nameof(CeilingCases))]
    public void XorMultiplyConstant_ProcessCeilingDowngrade_MatchesScalarReference(SimdIsa ceiling, int length, byte coefficient)
    {
        var previousCeiling = SimdOps.ProcessIsaCeiling;
        var previousFallback = SimdOps.ProcessSoftwareFallback;
        try
        {
            SimdOps.ProcessSoftwareFallback = false;
            SimdOps.ProcessIsaCeiling = ceiling;
            var source = Pattern(length, 37);
            var vectorPath = Pattern(length, 91);
            var scalarPath = (byte[])vectorPath.Clone();

            AvbFecCodec.XorMultiplyConstant(vectorPath, source, coefficient);
            AvbFecCodec.XorMultiplyConstantScalar(scalarPath, source, coefficient);

            Assert.Equal(scalarPath, vectorPath);
        }
        finally
        {
            SimdOps.ProcessSoftwareFallback = previousFallback;
            SimdOps.ProcessIsaCeiling = previousCeiling;
        }
    }

    [Theory]
    [InlineData(SimdIsa.None)]
    [InlineData(SimdIsa.Avx2)]
    [InlineData(SimdIsa.Ssse3)]
    [InlineData(SimdIsa.Scalar)]
    public void XorMultiplyConstant_AllCoefficientsAndBytesUnderCeiling_MatchesScalarReference(SimdIsa ceiling)
    {
        var previousCeiling = SimdOps.ProcessIsaCeiling;
        var previousFallback = SimdOps.ProcessSoftwareFallback;
        try
        {
            SimdOps.ProcessSoftwareFallback = false;
            SimdOps.ProcessIsaCeiling = ceiling;
            var source = new byte[256];
            for (var value = 0; value < source.Length; value++)
            {
                source[value] = (byte)value;
            }

            for (var coefficient = 1; coefficient <= 255; coefficient++)
            {
                var vectorPath = Pattern(source.Length, 11);
                var scalarPath = (byte[])vectorPath.Clone();

                AvbFecCodec.XorMultiplyConstant(vectorPath, source, (byte)coefficient);
                AvbFecCodec.XorMultiplyConstantScalar(scalarPath, source, (byte)coefficient);

                Assert.Equal(scalarPath, vectorPath);
            }
        }
        finally
        {
            SimdOps.ProcessSoftwareFallback = previousFallback;
            SimdOps.ProcessIsaCeiling = previousCeiling;
        }
    }

    [Fact]
    public void XorMultiplyConstant_ProcessSoftwareFallback_MatchesScalarReference()
    {
        var previousCeiling = SimdOps.ProcessIsaCeiling;
        var previousFallback = SimdOps.ProcessSoftwareFallback;
        try
        {
            SimdOps.ProcessIsaCeiling = SimdIsa.None;
            SimdOps.ProcessSoftwareFallback = true;
            var source = Pattern(4096, 23);
            var vectorPath = Pattern(4096, 71);
            var scalarPath = (byte[])vectorPath.Clone();

            AvbFecCodec.XorMultiplyConstant(vectorPath, source, 0x53);
            AvbFecCodec.XorMultiplyConstantScalar(scalarPath, source, 0x53);

            Assert.Equal(scalarPath, vectorPath);
        }
        finally
        {
            SimdOps.ProcessSoftwareFallback = previousFallback;
            SimdOps.ProcessIsaCeiling = previousCeiling;
        }
    }

    [Fact]
    public void XorMultiplyConstant_ForceSoftwareFallback_MatchesScalarReference()
    {
        var previousFallback = SimdOps.ForceSoftwareFallback;
        try
        {
            SimdOps.ForceSoftwareFallback = true;
            var source = Pattern(4096, 53);
            var vectorPath = Pattern(4096, 29);
            var scalarPath = (byte[])vectorPath.Clone();

            AvbFecCodec.XorMultiplyConstant(vectorPath, source, 0x53);
            AvbFecCodec.XorMultiplyConstantScalar(scalarPath, source, 0x53);

            Assert.Equal(scalarPath, vectorPath);
        }
        finally
        {
            SimdOps.ForceSoftwareFallback = previousFallback;
        }
    }

    public static TheoryData<int, byte> CoefficientLengthCases()
    {
        var cases = new TheoryData<int, byte>();
        foreach (var length in RowLengths)
        {
            foreach (var coefficient in Coefficients)
            {
                cases.Add(length, coefficient);
            }
        }

        return cases;
    }

    public static TheoryData<SimdIsa, int, byte> CeilingCases()
    {
        var ceilings = new[] { SimdIsa.None, SimdIsa.Avx512, SimdIsa.Avx2, SimdIsa.Ssse3, SimdIsa.Scalar };
        var cases = new TheoryData<SimdIsa, int, byte>();
        foreach (var ceiling in ceilings)
        {
            foreach (var length in RowLengths)
            {
                foreach (var coefficient in Coefficients)
                {
                    cases.Add(ceiling, length, coefficient);
                }
            }
        }

        return cases;
    }

    private static byte[] Pattern(int length, int salt)
    {
        var data = new byte[length];
        for (var index = 0; index < length; index++)
        {
            data[index] = (byte)((index * 31 + salt) & 0xFF);
        }

        return data;
    }
}