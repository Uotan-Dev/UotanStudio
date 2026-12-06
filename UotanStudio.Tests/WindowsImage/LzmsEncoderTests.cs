using UotanStudio.WindowsImage.Lzms;
using Xunit;

namespace UotanStudio.Tests.WindowsImage;

public sealed class LzmsEncoderTests
{
    [Fact]
    public void Compress_LiteralOnlyData_RoundTripsThroughDecoder()
    {
        var input = CreateLiteralOnlyData(48);
        var encoder = new LzmsEncoder();

        var compressed = encoder.Compress(input);
        var actual = new LzmsDecoder().Decompress(compressed, input.Length);

        Assert.Equal(input, actual);
    }

    [Fact]
    public void Compress_RepeatedData_UsesLzMatchesAndRoundTrips()
    {
        var input = Enumerable.Repeat((byte)0xAB, 8192).ToArray();
        var encoder = new LzmsEncoder();

        var compressed = encoder.Compress(input);
        var actual = new LzmsDecoder().Decompress(compressed, input.Length);

        Assert.Equal(input, actual);
        Assert.True(compressed.Length < input.Length);
    }

    [Fact]
    public void BufferCodec_CompressRoundTrip_PreservesInput()
    {
        var input = new byte[300_000];
        for (var index = 0; index < input.Length; index++)
        {
            input[index] = (byte)(index % 251 == 0 ? index : index % 7);
        }

        var compressed = LzmsBufferCodec.Compress(input, 65_536);
        var actual = LzmsBufferCodec.Decompress(compressed);

        Assert.Equal(input, actual);
    }

    [Fact]
    public void Compress_RepetitiveData_ProducesSmallerBufferThanStored()
    {
        var input = Enumerable.Range(0, 200_000).Select(index => (byte)(index % 3)).ToArray();

        var compressed = LzmsBufferCodec.Compress(input);
        var stored = LzmsBufferCodec.CompressStored(input);

        Assert.Equal(input, LzmsBufferCodec.Decompress(compressed));
        Assert.True(compressed.Length < stored.Length);
    }

    [Fact]
    public void Compress_EmptyInput_ReturnsValidEmptyBuffer()
    {
        var compressed = LzmsBufferCodec.Compress([]);

        Assert.Equal(Array.Empty<byte>(), LzmsBufferCodec.Decompress(compressed));
    }

    [Fact]
    public void Decompress_TruncatedBuffer_ThrowsInvalidDataException()
    {
        var input = Enumerable.Repeat((byte)0x5A, 4096).ToArray();
        var compressed = LzmsBufferCodec.Compress(input);

        Assert.Throws<InvalidDataException>(() => LzmsBufferCodec.Decompress(compressed.AsSpan(0, 12)));
    }

    [Fact]
    public void Compress_X86InstructionPatterns_RoundTrips()
    {
        var input = CreateX86PatternData(4096);
        var encoder = new LzmsEncoder();

        var compressed = encoder.Compress(input);
        var actual = new LzmsDecoder().Decompress(compressed, input.Length);

        Assert.Equal(input, actual);
    }

    [Fact]
    public void Compress_InvalidBlockSize_ThrowsArgumentOutOfRangeException()
    {
        Assert.Throws<ArgumentOutOfRangeException>(() => LzmsBufferCodec.Compress([1, 2, 3], 0));
        Assert.Throws<ArgumentOutOfRangeException>(() => LzmsBufferCodec.Compress([1, 2, 3], (1 << 26) + 1));
    }

    private static byte[] CreateLiteralOnlyData(int length)
    {
        var values = new List<byte>(length);
        var seen = new HashSet<int>();
        var candidate = 0;
        while (values.Count < length)
        {
            var value = (byte)(candidate++ % 6);
            values.Add(value);
            if (values.Count < 3)
            {
                continue;
            }
            var tail = values.Count - 1;
            var key = (values[tail - 2] << 16) | (values[tail - 1] << 8) | values[tail];
            if (!seen.Add(key))
            {
                values.RemoveAt(tail);
            }
        }
        return values.ToArray();
    }

    private static byte[] CreateX86PatternData(int length)
    {
        byte[][] patterns =
        [
            [0x48, 0x8B, 0x05, 0x10, 0x20, 0x30, 0x40],
            [0x48, 0x8B, 0x0D, 0x11, 0x22, 0x33, 0x44],
            [0xF0, 0x83, 0x05, 0x09, 0x08, 0x07, 0x06],
            [0x48, 0x8D, 0x05, 0x55, 0x66, 0x77, 0x88],
            [0x4C, 0x8D, 0x0D, 0x99, 0xAA, 0xBB, 0xCC],
            [0xE8, 0x01, 0x02, 0x03, 0x04],
            [0xFF, 0x15, 0x21, 0x43, 0x65, 0x87],
            [0xE9, 0x0F, 0x1E, 0x2D, 0x3C],
        ];
        var data = new byte[length];
        var offset = 0;
        var index = 0;
        while (offset + 8 <= length)
        {
            var pattern = patterns[index % patterns.Length];
            pattern.CopyTo(data, offset);
            offset += pattern.Length + 1;
            index++;
        }
        return data;
    }
}