using UotanStudio.Hash.Crc32c;
using UotanStudio.Hash.Crc32Register;
using UotanStudio.Hash.Simd;
using Xunit;

namespace UotanStudio.Tests.Firmware;

/// <summary>
/// Pins CRC32C and CRC32 register results to a bitwise reference across lengths, seeds, chunked continuation,
/// process instruction-set ceilings and the PCLMULQDQ-backed zero-matrix path.
/// <para>用逐位参考钉住 CRC32C 与 CRC32 寄存器在多种长度、seed、分块续算、进程指令族上限以及 PCLMULQDQ
/// 零矩阵路径下的结果。</para>
/// </summary>
/// <remarks>
/// The ceiling and software-fallback switches are process-wide, so this class joins the non-parallel SIMD ceiling
/// collection and restores every switch in a finally block.
/// <para>上限与软件回退开关作用于整个进程，因此本类加入非并行的 SIMD 上限 collection，并在 finally 中恢复所有开关。</para>
/// </remarks>
[Collection("SIMD process ceiling")]
public sealed class Crc32HardwarePathTests
{
    private static readonly int[] Lengths = [0, 1, 7, 8, 15, 16, 63, 64, 512, 4096, 64 * 1024];
    private static readonly uint[] Seeds = [0xFFFF_FFFFu, 0x1234_5678u, 0x0000_0000u];
    private static readonly SimdIsa[] Ceilings =
    [
        SimdIsa.None,
        SimdIsa.Scalar,
        SimdIsa.Sse2,
        SimdIsa.Sse41,
        SimdIsa.Sse42,
        SimdIsa.Avx2,
        SimdIsa.Avx512,
        SimdIsa.ArmCrc,
        SimdIsa.ArmCrypto,
    ];

    [Fact]
    public void Crc32cCompute_KnownLengthsAndSeeds_MatchesBitwiseReference()
    {
        foreach (var length in Lengths)
        {
            var data = Pattern(length, 11);
            foreach (var seed in Seeds)
            {
                Assert.Equal(Bitwise(data, seed, 0x82F63B78u), Crc32c.Compute(data, seed));
            }
        }
    }

    [Fact]
    public void Crc32RegisterCompute_KnownLengthsAndSeeds_MatchesBitwiseReference()
    {
        foreach (var length in Lengths)
        {
            var data = Pattern(length, 23);
            foreach (var seed in Seeds)
            {
                Assert.Equal(Bitwise(data, seed, 0xEDB88320u), Crc32Register.Compute(data, seed));
            }
        }
    }

    [Fact]
    public void Crc32cCompute_ChunkedContinuation_MatchesBitwiseReference()
    {
        foreach (var length in Lengths)
        {
            var data = Pattern(length, 37);
            foreach (var seed in Seeds)
            {
                var expected = Bitwise(data, seed, 0x82F63B78u);
                foreach (var chunkSize in new[] { 1, 7, 8, 64, 4096 })
                {
                    var crc = seed;
                    for (var offset = 0; offset < data.Length; offset += chunkSize)
                    {
                        var count = Math.Min(chunkSize, data.Length - offset);
                        crc = Crc32c.Compute(data.AsSpan(offset, count), crc);
                    }

                    Assert.Equal(expected, crc);
                }
            }
        }
    }

    [Fact]
    public void Crc32RegisterCompute_ChunkedContinuation_MatchesBitwiseReference()
    {
        foreach (var length in Lengths)
        {
            var data = Pattern(length, 53);
            foreach (var seed in Seeds)
            {
                var expected = Bitwise(data, seed, 0xEDB88320u);
                foreach (var chunkSize in new[] { 1, 7, 8, 64, 4096 })
                {
                    var crc = seed;
                    for (var offset = 0; offset < data.Length; offset += chunkSize)
                    {
                        var count = Math.Min(chunkSize, data.Length - offset);
                        crc = Crc32Register.Compute(data.AsSpan(offset, count), crc);
                    }

                    Assert.Equal(expected, crc);
                }
            }
        }
    }

    [Fact]
    public void Crc32RegisterCompute_LongContinuation_MatrixPathsMatchBitwiseReference()
    {
        const int length = 128 * 1024 + 1;
        const uint seed = 0xF2F52010u;
        var data = Pattern(length, 71);
        var expected = Bitwise(data, seed, 0xEDB88320u);
        var previousCeiling = SimdOps.ProcessIsaCeiling;
        var previousFallback = SimdOps.ProcessSoftwareFallback;
        try
        {
            SimdOps.ProcessSoftwareFallback = false;
            foreach (var ceiling in new[] { SimdIsa.None, SimdIsa.Sse42, SimdIsa.Scalar })
            {
                SimdOps.ProcessIsaCeiling = ceiling;
                Assert.Equal(expected, Crc32Register.Compute(data, seed));
            }
        }
        finally
        {
            SimdOps.ProcessSoftwareFallback = previousFallback;
            SimdOps.ProcessIsaCeiling = previousCeiling;
        }
    }

    [Fact]
    public void Compute_ProcessIsaCeiling_MatchesBitwiseReference()
    {
        var shortData = Pattern(4096, 89);
        var longData = Pattern(128 * 1024 + 1, 97);
        var shortCrc32c = Bitwise(shortData, 0x87654321u, 0x82F63B78u);
        var shortCrc32 = Bitwise(shortData, 0x87654321u, 0xEDB88320u);
        var longCrc32 = Bitwise(longData, 0x87654321u, 0xEDB88320u);
        var previousCeiling = SimdOps.ProcessIsaCeiling;
        var previousFallback = SimdOps.ProcessSoftwareFallback;
        try
        {
            SimdOps.ProcessSoftwareFallback = false;
            foreach (var ceiling in Ceilings)
            {
                SimdOps.ProcessIsaCeiling = ceiling;
                Assert.Equal(shortCrc32c, Crc32c.Compute(shortData, 0x87654321u));
                Assert.Equal(shortCrc32, Crc32Register.Compute(shortData, 0x87654321u));
                Assert.Equal(longCrc32, Crc32Register.Compute(longData, 0x87654321u));
            }
        }
        finally
        {
            SimdOps.ProcessSoftwareFallback = previousFallback;
            SimdOps.ProcessIsaCeiling = previousCeiling;
        }
    }

    [Fact]
    public void IsFamilyAllowed_CeilingRelativeToFamily_ReturnsExpectedDecision()
    {
        var previousCeiling = SimdOps.ProcessIsaCeiling;
        var previousFallback = SimdOps.ProcessSoftwareFallback;
        try
        {
            SimdOps.ProcessSoftwareFallback = false;
            foreach (var ceiling in new SimdIsa[] { SimdIsa.None, SimdIsa.Avx2, SimdIsa.Sse42 })
            {
                SimdOps.ProcessIsaCeiling = ceiling;
                Assert.True(SimdOps.IsFamilyAllowed(SimdIsa.Sse42));
            }

            foreach (var ceiling in new[] { SimdIsa.Sse41, SimdIsa.Scalar })
            {
                SimdOps.ProcessIsaCeiling = ceiling;
                Assert.False(SimdOps.IsFamilyAllowed(SimdIsa.Sse42));
            }

            foreach (var ceiling in new SimdIsa[] { SimdIsa.None, SimdIsa.AdvSimd, SimdIsa.ArmCrc })
            {
                SimdOps.ProcessIsaCeiling = ceiling;
                Assert.True(SimdOps.IsFamilyAllowed(SimdIsa.ArmCrc));
            }

            foreach (var ceiling in new[] { SimdIsa.ArmCrypto, SimdIsa.Scalar })
            {
                SimdOps.ProcessIsaCeiling = ceiling;
                Assert.False(SimdOps.IsFamilyAllowed(SimdIsa.ArmCrc));
            }
        }
        finally
        {
            SimdOps.ProcessSoftwareFallback = previousFallback;
            SimdOps.ProcessIsaCeiling = previousCeiling;
        }
    }

    [Fact]
    public void IsFamilyAllowed_SoftwareFallbackSwitches_ReturnFalse()
    {
        var previousCeiling = SimdOps.ProcessIsaCeiling;
        var previousProcessFallback = SimdOps.ProcessSoftwareFallback;
        var previousThreadFallback = SimdOps.ForceSoftwareFallback;
        try
        {
            SimdOps.ProcessIsaCeiling = SimdIsa.None;
            SimdOps.ProcessSoftwareFallback = true;
            Assert.False(SimdOps.IsFamilyAllowed(SimdIsa.Sse42));
            Assert.False(SimdOps.IsFamilyAllowed(SimdIsa.ArmCrc));

            SimdOps.ProcessSoftwareFallback = false;
            SimdOps.ForceSoftwareFallback = true;
            Assert.False(SimdOps.IsFamilyAllowed(SimdIsa.Sse42));
            Assert.False(SimdOps.IsFamilyAllowed(SimdIsa.ArmCrc));
        }
        finally
        {
            SimdOps.ForceSoftwareFallback = previousThreadFallback;
            SimdOps.ProcessSoftwareFallback = previousProcessFallback;
            SimdOps.ProcessIsaCeiling = previousCeiling;
        }
    }

    private static byte[] Pattern(int length, int salt)
    {
        var data = new byte[length];
        for (var index = 0; index < data.Length; index++)
        {
            data[index] = (byte)((index * 31 + salt * 17 + (index >> 5)) & 0xFF);
        }

        return data;
    }

    private static uint Bitwise(ReadOnlySpan<byte> data, uint seed, uint polynomial)
    {
        var crc = seed;
        foreach (var b in data)
        {
            crc ^= b;
            for (var bit = 0; bit < 8; bit++)
            {
                crc = (crc & 1) != 0 ? (crc >> 1) ^ polynomial : crc >> 1;
            }
        }

        return crc;
    }
}