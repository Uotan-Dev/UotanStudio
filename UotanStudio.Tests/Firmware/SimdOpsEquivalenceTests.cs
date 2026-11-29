using System.Runtime.Intrinsics;
using System.Runtime.Intrinsics.X86;
using UotanStudio.Hash.Simd;
using UotanStudio.Hash.Sums;
using Xunit;

namespace UotanStudio.Tests.Firmware;

/// <summary>
/// Pins every byte-block kernel, including the forced scalar software fallback, to one byte-wise oracle across the
/// 16/32/64-byte vector boundaries and large buffers.
/// <para>把每个字节块内核（含强制标量软件回退）在 16/32/64 字节向量边界与大缓冲上都钉到同一个逐字节预言。</para>
/// </summary>
/// <remarks>
/// A single machine only executes its preferred kernel in production, so each kernel is invoked explicitly here.
/// Unsupported kernels must quietly fall back to the scalar loop, which is what makes this suite meaningful on x64,
/// ARM64 and RISC-V hosts alike.
/// <para>生产环境在一台机器上只执行首选内核，因此这里显式调用每一个内核。不可用的内核必须静默回退到标量循环，
/// 这正是本套测试在 x64、ARM64 与 RISC-V 主机上都有意义的原因。</para>
/// </remarks>
public class SimdOpsEquivalenceTests
{
    private static readonly int[] BoundaryLengths =
    [
        0, 1, 2, 3, 7, 15, 16, 17, 31, 32, 33, 47, 48, 63, 64, 65, 95, 96,
        127, 128, 129, 255, 256, 257, 511, 512, 513, 1023, 1024, 4096, 4097,
        65535, 65536, 300_000
    ];

    [Theory]
    [MemberData(nameof(LengthCases))]
    public void XorInPlace_EveryKernelAndFallback_MatchesByteWiseOracle(int length)
    {
        var left = Pattern(length, 37, 11);
        var right = Pattern(length, 91, 203);
        var expected = new byte[length];
        for (var index = 0; index < length; index++)
        {
            expected[index] = (byte)(left[index] ^ right[index]);
        }

        foreach (var kernel in Enum.GetValues<SimdOps.SimdKernel>())
        {
            var actual = (byte[])left.Clone();
            SimdOps.XorKernel(actual, right, kernel);
            Assert.Equal(expected, actual);
        }

        var dispatched = (byte[])left.Clone();
        SimdOps.XorInPlace(dispatched, right);
        Assert.Equal(expected, dispatched);

        var previous = SimdOps.ForceSoftwareFallback;
        try
        {
            SimdOps.ForceSoftwareFallback = true;
            var fallback = (byte[])left.Clone();
            SimdOps.XorInPlace(fallback, right);
            Assert.Equal(expected, fallback);
        }
        finally
        {
            SimdOps.ForceSoftwareFallback = previous;
        }
    }

    [Theory]
    [MemberData(nameof(LengthCases))]
    public void XorConstantInPlace_EveryKernelAndFallback_MatchesByteWiseOracle(int length)
    {
        var data = Pattern(length, 37, 11);
        const byte value = 0xA5;
        var expected = new byte[length];
        for (var index = 0; index < length; index++)
        {
            expected[index] = (byte)(data[index] ^ value);
        }

        foreach (var kernel in Enum.GetValues<SimdOps.SimdKernel>())
        {
            var actual = (byte[])data.Clone();
            SimdOps.XorConstantKernel(actual, value, kernel);
            Assert.Equal(expected, actual);
        }

        var dispatched = (byte[])data.Clone();
        SimdOps.XorConstantInPlace(dispatched, value);
        Assert.Equal(expected, dispatched);

        var previous = SimdOps.ForceSoftwareFallback;
        try
        {
            SimdOps.ForceSoftwareFallback = true;
            var fallback = (byte[])data.Clone();
            SimdOps.XorConstantInPlace(fallback, value);
            Assert.Equal(expected, fallback);
        }
        finally
        {
            SimdOps.ForceSoftwareFallback = previous;
        }
    }

    [Theory]
    [MemberData(nameof(LengthCases))]
    public void SumBytes_EveryKernelAndFallback_MatchesByteWiseOracle(int length)
    {
        var data = Pattern(length, 37, 11);
        var oracle = ByteWiseSum(data);

        foreach (var kernel in Enum.GetValues<SimdOps.SimdKernel>())
        {
            Assert.Equal(oracle, SimdOps.SumBytesKernel(data, kernel));
        }

        Assert.Equal(oracle, SimdOps.SumBytes(data));

        var previous = SimdOps.ForceSoftwareFallback;
        try
        {
            SimdOps.ForceSoftwareFallback = true;
            Assert.Equal(oracle, SimdOps.SumBytes(data));
        }
        finally
        {
            SimdOps.ForceSoftwareFallback = previous;
        }
    }

    [Theory]
    [MemberData(nameof(LengthCases))]
    public void ByteSum8And16_Compute_ReturnLowBitsOfSharedSum(int length)
    {
        var data = Pattern(length, 37, 11);
        var shared = SimdOps.SumBytes(data);

        Assert.Equal((byte)shared, ByteSum8.Compute(data));
        Assert.Equal((ushort)shared, ByteSum16.Compute(data));
        Assert.Equal(shared, ByteSum32.Compute(data));
    }

    [Theory]
    [MemberData(nameof(LengthCases))]
    public void XorFoldWords_EveryKernelAndFallback_MatchesWordWiseOracle(int length)
    {
        var data = Pattern(length, 37, 11);
        var words = System.Runtime.InteropServices.MemoryMarshal.Cast<byte, ushort>(data);
        ushort oracle = 0;
        foreach (var word in words)
        {
            oracle ^= word;
        }

        foreach (var kernel in Enum.GetValues<SimdOps.SimdKernel>())
        {
            Assert.Equal(oracle, SimdOps.XorFoldWordsKernel(words, kernel));
        }

        Assert.Equal(oracle, SimdOps.XorFoldWords(words));

        var previous = SimdOps.ForceSoftwareFallback;
        try
        {
            SimdOps.ForceSoftwareFallback = true;
            Assert.Equal(oracle, SimdOps.XorFoldWords(words));
        }
        finally
        {
            SimdOps.ForceSoftwareFallback = previous;
        }
    }

    [Fact]
    public void XorInPlace_LengthMismatch_ThrowsArgumentException()
    {
        Assert.Throws<ArgumentException>(() => SimdOps.XorInPlace(new byte[65], new byte[64]));

        var previous = SimdOps.ForceSoftwareFallback;
        try
        {
            SimdOps.ForceSoftwareFallback = true;
            Assert.Throws<ArgumentException>(() => SimdOps.XorInPlace(new byte[65], new byte[64]));
        }
        finally
        {
            SimdOps.ForceSoftwareFallback = previous;
        }
    }

    [Fact]
    public void SimdCapabilities_Describe_ReportsSupportedFamiliesAndActiveWidth()
    {
        var report = SimdCapabilities.Describe();

        Assert.Contains("arch=", report);
        Assert.Contains("supported=", report);
        Assert.Contains("active=", report);
        Assert.Contains("width=", report);
        Assert.True((SimdCapabilities.SupportedIsas & SimdIsa.Scalar) != 0);
        Assert.True(SimdCapabilities.ActiveVectorWidthBytes >= 1);
        Assert.Equal(SimdCapabilities.HardwareAccelerated, SimdCapabilities.ActiveIsa != SimdIsa.Scalar);
    }

    [Fact]
    public void SimdCapabilities_ActiveKernel_MatchesReportedActiveIsa()
    {
        var activeKernel = SimdOps.ActiveKernel;

        Assert.Equal(SimdCapabilities.ActiveIsa, SimdCapabilities.ToIsa(activeKernel));
        Assert.Equal(SimdCapabilities.ActiveVectorWidthBytes, SimdCapabilities.WidthOf(activeKernel));
    }


    [Theory]
    [InlineData(0)]
    [InlineData(15)]
    [InlineData(16)]
    [InlineData(17)]
    [InlineData(31)]
    [InlineData(32)]
    [InlineData(33)]
    [InlineData(1024)]
    public void X86IntrinsicKernels_AllPrimitives_MatchScalarOracle(int length)
    {
        var left = Pattern(length, 37, 11);
        var right = Pattern(length, 91, 203);
        const byte value = 0xA5;
        var expectedXor = new byte[length];
        var expectedConstant = new byte[length];
        for (var index = 0; index < length; index++)
        {
            expectedXor[index] = (byte)(left[index] ^ right[index]);
            expectedConstant[index] = (byte)(left[index] ^ value);
        }

        var words = System.Runtime.InteropServices.MemoryMarshal.Cast<byte, ushort>(Pattern(length, 37, 11));
        ushort expectedFold = 0;
        foreach (var word in words)
        {
            expectedFold ^= word;
        }

        SimdOps.SimdKernel[] kernels =
        [
            SimdOps.SimdKernel.Sse2,
            SimdOps.SimdKernel.Sse41,
            SimdOps.SimdKernel.Sse42,
            SimdOps.SimdKernel.Avx2,
        ];

        foreach (var kernel in kernels)
        {
            var xored = (byte[])left.Clone();
            SimdOps.XorKernel(xored, right, kernel);
            Assert.Equal(expectedXor, xored);

            var constant = (byte[])left.Clone();
            SimdOps.XorConstantKernel(constant, value, kernel);
            Assert.Equal(expectedConstant, constant);

            Assert.Equal(ByteWiseSum(left), SimdOps.SumBytesKernel(left, kernel));
            Assert.Equal(expectedFold, SimdOps.XorFoldWordsKernel(words, kernel));
        }
    }

    [Fact]
    public void SimdCapabilities_SupportedIsas_TrackX86IntrinsicSupport()
    {
        Assert.Equal(Sse2.IsSupported, (SimdCapabilities.SupportedIsas & SimdIsa.Sse2) != 0);
        Assert.Equal(Sse41.IsSupported, (SimdCapabilities.SupportedIsas & SimdIsa.Sse41) != 0);
        Assert.Equal(Sse42.IsSupported, (SimdCapabilities.SupportedIsas & SimdIsa.Sse42) != 0);
        Assert.Equal(Avx2.IsSupported, (SimdCapabilities.SupportedIsas & SimdIsa.Avx2) != 0);
    }

    [Fact]
    public void SimdCapabilities_X86Kernels_MapToTheirIsaAndWidth()
    {
        Assert.Equal(SimdIsa.Sse2, SimdCapabilities.ToIsa(SimdOps.SimdKernel.Sse2));
        Assert.Equal(SimdIsa.Sse41, SimdCapabilities.ToIsa(SimdOps.SimdKernel.Sse41));
        Assert.Equal(SimdIsa.Sse42, SimdCapabilities.ToIsa(SimdOps.SimdKernel.Sse42));
        Assert.Equal(SimdIsa.Avx2, SimdCapabilities.ToIsa(SimdOps.SimdKernel.Avx2));

        Assert.Equal(Vector128<byte>.Count, SimdCapabilities.WidthOf(SimdOps.SimdKernel.Sse2));
        Assert.Equal(Vector128<byte>.Count, SimdCapabilities.WidthOf(SimdOps.SimdKernel.Sse41));
        Assert.Equal(Vector128<byte>.Count, SimdCapabilities.WidthOf(SimdOps.SimdKernel.Sse42));
        Assert.Equal(Vector256<byte>.Count, SimdCapabilities.WidthOf(SimdOps.SimdKernel.Avx2));
    }

    [Fact]
    public void SimdOps_DispatchOrder_PlacesX86FamiliesWidestFirst()
    {
        var order = System.Linq.Enumerable.ToArray(SimdOps.DispatchOrder);
        var avx2 = Array.IndexOf(order, SimdIsa.Avx2);
        var sse42 = Array.IndexOf(order, SimdIsa.Sse42);
        var sse41 = Array.IndexOf(order, SimdIsa.Sse41);
        var sse3 = Array.IndexOf(order, SimdIsa.Ssse3);
        var sse2 = Array.IndexOf(order, SimdIsa.Sse2);

        Assert.True(avx2 >= 0 && sse42 > avx2 && sse41 > sse42 && sse3 > sse41 && sse2 > sse3);
        Assert.True(SimdOps.IsIsaUsable(SimdIsa.Ssse3) == Ssse3.IsSupported);
        Assert.True(SimdOps.IsIsaUsable(SimdIsa.Sse41) == Sse41.IsSupported);
        Assert.True(SimdOps.IsIsaUsable(SimdIsa.Sse42) == Sse42.IsSupported);
        Assert.True(SimdOps.IsIsaUsable(SimdIsa.Avx2) == Avx2.IsSupported);
    }

    public static TheoryData<int> LengthCases()
    {
        var cases = new TheoryData<int>();
        foreach (var length in BoundaryLengths)
        {
            cases.Add(length);
        }

        return cases;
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

    private static uint ByteWiseSum(ReadOnlySpan<byte> data)
    {
        ulong sum = 0;
        foreach (var value in data)
        {
            sum += value;
        }

        return (uint)sum;
    }
}