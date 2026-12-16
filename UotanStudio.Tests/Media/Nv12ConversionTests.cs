using UotanStudio.Media.Decoding;
using Xunit;

namespace UotanStudio.Tests.Media;

[CollectionDefinition("NV12 SIMD gate", DisableParallelization = true)]
public sealed class Nv12SimdGateCollection;

/// <summary>
/// Compares NV12 to BGRA conversion byte for byte against an independent scalar reference implementation and exercises
/// every dispatch gate the converter exposes.
/// <para>用独立的标量参考逐字节比较 NV12 转 BGRA 的结果，并覆盖转换器暴露的每一道分派门控。</para>
/// </summary>
/// <remarks>
/// The gate is process-wide, so the class runs in a non-parallel collection and restores every switch in a finally block.
/// <para>门控作用于整个进程，因此本类在禁用并行的 collection 中运行，并在 finally 中恢复全部开关。</para>
/// </remarks>
[Collection("NV12 SIMD gate")]
public sealed class Nv12ConversionTests
{
    private const byte PaddingByte = 0x5A;

    public static TheoryData<int, int, int, int, VideoColorMatrix, VideoColorRange> ConversionCases()
    {
        var data = new TheoryData<int, int, int, int, VideoColorMatrix, VideoColorRange>();
        (int Width, int Height)[] geometries =
        [
            (1, 1),
            (2, 2),
            (3, 3),
            (8, 8),
            (17, 9),
            (64, 32),
            (7, 5),
            (9, 3),
            (33, 17),
        ];
        (VideoColorMatrix Matrix, VideoColorRange Range)[] colors =
        [
            (VideoColorMatrix.Bt601, VideoColorRange.Limited),
            (VideoColorMatrix.Bt601, VideoColorRange.Full),
            (VideoColorMatrix.Bt709, VideoColorRange.Limited),
            (VideoColorMatrix.Bt709, VideoColorRange.Full),
            (VideoColorMatrix.Bt2020, VideoColorRange.Limited),
            (VideoColorMatrix.Bt2020, VideoColorRange.Full),
        ];

        foreach (var (width, height) in geometries)
        {
            var alignedStride = (width + 1) & ~1;
            (int Nv12Stride, int DestinationStride)[] strides =
            [
                (alignedStride, 0),
                (alignedStride + 8, checked(width * 4 + 8)),
                (alignedStride + 15, checked(width * 4 + 37)),
            ];

            foreach (var (nv12Stride, destinationStride) in strides)
            {
                foreach (var (matrix, range) in colors)
                {
                    data.Add(width, height, nv12Stride, destinationStride, matrix, range);
                }
            }
        }

        return data;
    }

    [Theory]
    [MemberData(nameof(ConversionCases))]
    public void Convert_GeometryStrideAndColorSet_MatchesScalarReference(
        int width, int height, int nv12Stride, int destinationStride, VideoColorMatrix matrix, VideoColorRange range)
    {
        var previous = SaveGate();
        try
        {
            ResetGate();
            var frame = BuildFrame(width, height, nv12Stride);
            var effectiveStride = destinationStride == 0 ? width * 4 : destinationStride;
            var expected = new byte[checked(height * effectiveStride)];
            Array.Fill(expected, PaddingByte);
            FillScalarReference(frame, width, height, nv12Stride, expected, effectiveStride, matrix, range);

            var actual = new byte[checked(height * effectiveStride)];
            Array.Fill(actual, PaddingByte);
            Nv12ToBgraConverter.Convert(frame, width, height, nv12Stride, actual, destinationStride, matrix, range);

            Assert.Equal(expected, actual);
        }
        finally
        {
            RestoreGate(previous);
        }
    }

    [Theory]
    [InlineData(true, true, true, true, false)]
    [InlineData(false, false, false, false, false)]
    [InlineData(false, true, true, true, false)]
    [InlineData(true, false, true, true, false)]
    [InlineData(true, true, false, true, false)]
    [InlineData(true, true, true, false, false)]
    [InlineData(false, false, false, false, true)]
    [InlineData(true, true, true, true, true)]
    public void Convert_EachSimdGateConfiguration_MatchesScalarReference(
        bool allowAvx2, bool allowSsse3, bool allowSse2, bool allowVector128, bool softwareFallback)
    {
        var previous = SaveGate();
        try
        {
            Nv12ToBgraConverter.SimdGate.SoftwareFallback = softwareFallback;
            Nv12ToBgraConverter.SimdGate.AllowAvx2 = allowAvx2;
            Nv12ToBgraConverter.SimdGate.AllowSsse3 = allowSsse3;
            Nv12ToBgraConverter.SimdGate.AllowSse2 = allowSse2;
            Nv12ToBgraConverter.SimdGate.AllowVector128 = allowVector128;

            (int Width, int Height)[] geometries = [(17, 9), (64, 32), (1, 1), (3, 3)];
            foreach (var (width, height) in geometries)
            {
                var nv12Stride = ((width + 1) & ~1) + 8;
                var destinationStride = checked(width * 4 + 13);
                var frame = BuildFrame(width, height, nv12Stride);
                var expected = new byte[checked(height * destinationStride)];
                Array.Fill(expected, PaddingByte);
                FillScalarReference(frame, width, height, nv12Stride, expected, destinationStride, VideoColorMatrix.Bt601, VideoColorRange.Limited);

                var actual = new byte[checked(height * destinationStride)];
                Array.Fill(actual, PaddingByte);
                Nv12ToBgraConverter.Convert(frame, width, height, nv12Stride, actual, destinationStride, VideoColorMatrix.Bt601, VideoColorRange.Limited);

                Assert.Equal(expected, actual);
            }
        }
        finally
        {
            RestoreGate(previous);
        }
    }

    private static GateState SaveGate()
    {
        return new GateState(Nv12ToBgraConverter.SimdGate.SoftwareFallback, Nv12ToBgraConverter.SimdGate.AllowAvx2, Nv12ToBgraConverter.SimdGate.AllowSsse3, Nv12ToBgraConverter.SimdGate.AllowSse2, Nv12ToBgraConverter.SimdGate.AllowVector128);
    }

    private static void ResetGate()
    {
        Nv12ToBgraConverter.SimdGate.SoftwareFallback = false;
        Nv12ToBgraConverter.SimdGate.AllowAvx2 = true;
        Nv12ToBgraConverter.SimdGate.AllowSsse3 = true;
        Nv12ToBgraConverter.SimdGate.AllowSse2 = true;
        Nv12ToBgraConverter.SimdGate.AllowVector128 = true;
    }

    private static void RestoreGate(GateState state)
    {
        Nv12ToBgraConverter.SimdGate.SoftwareFallback = state.SoftwareFallback;
        Nv12ToBgraConverter.SimdGate.AllowAvx2 = state.AllowAvx2;
        Nv12ToBgraConverter.SimdGate.AllowSsse3 = state.AllowSsse3;
        Nv12ToBgraConverter.SimdGate.AllowSse2 = state.AllowSse2;
        Nv12ToBgraConverter.SimdGate.AllowVector128 = state.AllowVector128;
    }

    private static byte[] BuildFrame(int width, int height, int stride)
    {
        var chromaRows = (height + 1) >> 1;
        var frame = new byte[checked(stride * (height + chromaRows))];
        for (var row = 0; row < height + chromaRows; row++)
        {
            for (var column = 0; column < stride; column++)
            {
                frame[checked(row * stride + column)] = (byte)((row * 53 + column * 37 + (row >> 1) * 11 + 17) & 0xFF);
            }
        }

        return frame;
    }

    private static void FillScalarReference(
        ReadOnlySpan<byte> frame,
        int width,
        int height,
        int frameStride,
        Span<byte> destination,
        int destinationStride,
        VideoColorMatrix matrix,
        VideoColorRange range)
    {
        var (lumaOffset, lumaScale, red, greenU, greenV, blue) = Coefficients(matrix, range);
        var chromaWidth = (width + 1) >> 1;
        var chromaRows = (height + 1) >> 1;
        var upperCb = new int[chromaWidth];
        var upperCr = new int[chromaWidth];
        var lowerCb = new int[chromaWidth];
        var lowerCr = new int[chromaWidth];
        var blendedCb = new int[chromaWidth];
        var blendedCr = new int[chromaWidth];
        var uvBase = checked(frameStride * height);

        for (var row = 0; row < height; row++)
        {
            var chromaRow = row >> 1;
            Interpolate(frame.Slice(uvBase + checked(chromaRow * frameStride), frameStride), chromaWidth, upperCb, upperCr);
            var rowCb = upperCb;
            var rowCr = upperCr;
            if ((row & 1) != 0)
            {
                var nextChromaRow = chromaRow + 1 < chromaRows ? chromaRow + 1 : chromaRow;
                Interpolate(frame.Slice(uvBase + checked(nextChromaRow * frameStride), frameStride), chromaWidth, lowerCb, lowerCr);
                for (var cell = 0; cell < chromaWidth; cell++)
                {
                    blendedCb[cell] = (upperCb[cell] + lowerCb[cell] + 1) >> 1;
                    blendedCr[cell] = (upperCr[cell] + lowerCr[cell] + 1) >> 1;
                }

                rowCb = blendedCb;
                rowCr = blendedCr;
            }

            for (var column = 0; column < width; column++)
            {
                var cell = column >> 1;
                var d = rowCb[cell] - 128;
                var e = rowCr[cell] - 128;
                var luma = frame[checked(row * frameStride + column)] - lumaOffset;
                var baseValue = lumaScale * luma;
                var b = Clamp((baseValue + blue * d + 128) >> 8);
                var g = Clamp((baseValue + greenU * d + greenV * e + 128) >> 8);
                var r = Clamp((baseValue + red * e + 128) >> 8);
                var index = checked(row * destinationStride + column * 4);
                destination[index] = b;
                destination[index + 1] = g;
                destination[index + 2] = r;
                destination[index + 3] = 255;
            }
        }
    }

    private static void Interpolate(ReadOnlySpan<byte> uvRow, int chromaWidth, int[] destinationCb, int[] destinationCr)
    {
        var last = chromaWidth - 1;
        for (var cell = 0; cell < chromaWidth; cell++)
        {
            var next = cell < last ? cell + 1 : cell;
            destinationCb[cell] = (uvRow[cell * 2] * 3 + uvRow[next * 2] + 2) >> 2;
            destinationCr[cell] = (uvRow[cell * 2 + 1] * 3 + uvRow[next * 2 + 1] + 2) >> 2;
        }
    }

    private static (int Offset, int Scale, int Red, int GreenU, int GreenV, int Blue) Coefficients(
        VideoColorMatrix matrix, VideoColorRange range)
        => (matrix, range) switch
        {
            (VideoColorMatrix.Bt601, VideoColorRange.Full) => (0, 256, 359, -88, -183, 454),
            (VideoColorMatrix.Bt601, _) => (16, 298, 409, -100, -208, 516),
            (VideoColorMatrix.Bt709, VideoColorRange.Full) => (0, 256, 403, -48, -120, 475),
            (VideoColorMatrix.Bt709, _) => (16, 298, 459, -55, -136, 541),
            (VideoColorMatrix.Bt2020, VideoColorRange.Full) => (0, 256, 378, -42, -146, 482),
            _ => (16, 298, 430, -48, -167, 548),
        };

    private static byte Clamp(int value)
        => (byte)(value < 0 ? 0 : (value > 255 ? 255 : value));

    private readonly record struct GateState(
        bool SoftwareFallback, bool AllowAvx2, bool AllowSsse3, bool AllowSse2, bool AllowVector128);
}