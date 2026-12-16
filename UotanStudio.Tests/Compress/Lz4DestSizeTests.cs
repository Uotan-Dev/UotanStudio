using System.Security.Cryptography;
using System.Text;
using UotanStudio.Compress.Processor.Lz4;
using Xunit;

namespace UotanStudio.Tests.Compress;

/// <summary>
/// Pins the fillOutput contract of <see cref="LZ4Codec.CompressDestSize"/> and <see cref="LZ4Codec.CompressHCDestSize"/>:
/// frame bytes, written length and consumed input prefix must match the stored vectors exactly, and the emitted prefix
/// must decode back to the consumed input.
/// <para>固定 <see cref="LZ4Codec.CompressDestSize"/> 与 <see cref="LZ4Codec.CompressHCDestSize"/>
/// 的 fillOutput 契约：帧字节、写入长度与被消费的输入前缀必须与存储向量逐字节一致，且发出的前缀必须能解回被消费的输入。</para>
/// </summary>
public sealed class Lz4DestSizeTests
{
    private const int BlockLength = 64 * 1024;

    private const string Sentence =
        "The quick brown fox jumps over the lazy dog. UotanStudio EROFS LZ4 block oracle, level ";

    [Theory]
    [InlineData(16, 16, 1554, "88230C4EF7A1A2D9305DBE266AD42B76B37547EBCF29F25C51C3198F56B0A811")]
    [InlineData(64, 64, 13794, "50A959D4B052CD2BC585569A10B42C1D303E73058ABB47F4712CA09B16263347")]
    [InlineData(256, 256, 62754, "F942876621CED3DD1C4B80FCFC7271C1B778427389397B9DCD1693CD3CDAA2BF")]
    public void CompressDestSize_HighlyCompressibleInput_FillsDestinationAndConsumesMatchPrefix(
        int capacity, int expectedSize, int expectedConsumed, string expectedFrame)
    {
        var source = BuildAllA();
        var destination = new byte[capacity];

        var written = LZ4Codec.CompressDestSize(source, destination, out var consumed);

        Assert.Equal(expectedSize, written);
        Assert.Equal(expectedConsumed, consumed);
        Assert.Equal(expectedFrame, Hash(destination.AsSpan(0, written)));
        AssertPrefixRoundTrips(source, destination.AsSpan(0, written), consumed);
    }

    [Theory]
    [InlineData(65536, 267, 65536, "7048C972606D7B35E2B514A0325850F2F87086FFE236F4D6B87A20FE420F4043")]
    [InlineData(65809, 267, 65536, "7048C972606D7B35E2B514A0325850F2F87086FFE236F4D6B87A20FE420F4043")]
    public void CompressDestSize_DestinationHoldsWholeFrame_CompressesWholeInput(
        int capacity, int expectedSize, int expectedConsumed, string expectedFrame)
    {
        var source = BuildAllA();
        Assert.Equal("156C38442089C1323D3E3BA549A6AC24341C47E8B6367BEC4740C9B8C865826E", Hash(source));
        var destination = new byte[capacity];

        var written = LZ4Codec.CompressDestSize(source, destination, out var consumed);

        Assert.Equal(expectedSize, written);
        Assert.Equal(expectedConsumed, consumed);
        Assert.Equal(expectedFrame, Hash(destination.AsSpan(0, written)));
    }

    [Theory]
    [InlineData(9, 16, 16, 1554, "88230C4EF7A1A2D9305DBE266AD42B76B37547EBCF29F25C51C3198F56B0A811")]
    [InlineData(9, 64, 64, 13794, "50A959D4B052CD2BC585569A10B42C1D303E73058ABB47F4712CA09B16263347")]
    [InlineData(9, 256, 256, 62754, "F942876621CED3DD1C4B80FCFC7271C1B778427389397B9DCD1693CD3CDAA2BF")]
    [InlineData(9, 65536, 267, 65536, "7048C972606D7B35E2B514A0325850F2F87086FFE236F4D6B87A20FE420F4043")]
    [InlineData(12, 65536, 267, 65536, "7048C972606D7B35E2B514A0325850F2F87086FFE236F4D6B87A20FE420F4043")]
    public void CompressHCDestSize_HighlyCompressibleInput_MatchesReferenceVectors(
        int level, int capacity, int expectedSize, int expectedConsumed, string expectedFrame)
    {
        var source = BuildAllA();
        var destination = new byte[capacity];

        var written = LZ4Codec.CompressHCDestSize(source, destination, out var consumed, level);

        Assert.Equal(expectedSize, written);
        Assert.Equal(expectedConsumed, consumed);
        Assert.Equal(expectedFrame, Hash(destination.AsSpan(0, written)));
        AssertPrefixRoundTrips(source, destination.AsSpan(0, written), consumed);
    }

    [Theory]
    [InlineData(353, 353, 65390, "B3A1618EDF9C0E9822CA293794F4FA6385989E3CB1D6D136CCA83B9B22D5B494")]
    [InlineData(354, 354, 65536, "B56081D0224D5A82D0063C0DAB6E55D00C76A66A3375EB740B64D551E13D688F")]
    [InlineData(65536, 354, 65536, "B56081D0224D5A82D0063C0DAB6E55D00C76A66A3375EB740B64D551E13D688F")]
    [InlineData(65809, 354, 65536, "B56081D0224D5A82D0063C0DAB6E55D00C76A66A3375EB740B64D551E13D688F")]
    public void CompressDestSize_TextInput_TruncatesAtDestinationBoundary(
        int capacity, int expectedSize, int expectedConsumed, string expectedFrame)
    {
        var source = BuildText();
        Assert.Equal("0270E1936BDCDBCA0CBB5E9B0499481CB4996BD45C1A61BAA0CDC9F16098DC2A", Hash(source));
        var destination = new byte[capacity];

        var written = LZ4Codec.CompressDestSize(source, destination, out var consumed);

        Assert.Equal(expectedSize, written);
        Assert.Equal(expectedConsumed, consumed);
        Assert.Equal(expectedFrame, Hash(destination.AsSpan(0, written)));
        AssertPrefixRoundTrips(source, destination.AsSpan(0, written), consumed);
    }

    [Theory]
    [InlineData(9, 100, 100, 875, "101B862DFF468381294D512D51179575081C20EB4834EBC389861E7DA41F6218")]
    [InlineData(9, 65536, 354, 65536, "B56081D0224D5A82D0063C0DAB6E55D00C76A66A3375EB740B64D551E13D688F")]
    [InlineData(12, 65536, 354, 65536, "B56081D0224D5A82D0063C0DAB6E55D00C76A66A3375EB740B64D551E13D688F")]
    public void CompressHCDestSize_TextInput_MatchesReferenceVectors(
        int level, int capacity, int expectedSize, int expectedConsumed, string expectedFrame)
    {
        var source = BuildText();
        var destination = new byte[capacity];

        var written = LZ4Codec.CompressHCDestSize(source, destination, out var consumed, level);

        Assert.Equal(expectedSize, written);
        Assert.Equal(expectedConsumed, consumed);
        Assert.Equal(expectedFrame, Hash(destination.AsSpan(0, written)));
        AssertPrefixRoundTrips(source, destination.AsSpan(0, written), consumed);
    }

    [Fact]
    public void CompressDestSize_MixedPseudorandomInput_MatchesReferenceVectors()
    {
        var source = BuildMixedPseudorandom();
        Assert.Equal("680EE1BE9BF74BA9B8131911659497A08F52EA940480B5603AA4DDA40AA6A310", Hash(source));
        var destination = new byte[BlockLength];

        var written = LZ4Codec.CompressDestSize(source, destination, out var consumed);

        Assert.Equal(47837, written);
        Assert.Equal(BlockLength, consumed);
        Assert.Equal("03EFFCD774009AA87C40B56633F6B34571161C5E25B838559387D22EC50C9940", Hash(destination.AsSpan(0, written)));
        AssertPrefixRoundTrips(source, destination.AsSpan(0, written), consumed);
    }

    [Theory]
    [InlineData(2, 46366, "11ED99CF06204D6DF9CE28D38AB0D2C2B60774818699CF3FC34A932336F2E3AD")]
    [InlineData(9, 43358, "A81135408F48C2389D431CC9DC322F43BCD25ADC0DCD3690B6C0B4EDD18390C0")]
    [InlineData(12, 43338, "FFC71C3AC0E0416F78B0E1172412666F702F9EBCA68CA16E6C3DA578A1FD7101")]
    public void CompressHCDestSize_MixedPseudorandomInput_MatchesReferenceVectors(int level, int expectedSize, string expectedFrame)
    {
        var source = BuildMixedPseudorandom();
        var destination = new byte[BlockLength];

        var written = LZ4Codec.CompressHCDestSize(source, destination, out var consumed, level);

        Assert.Equal(expectedSize, written);
        Assert.Equal(BlockLength, consumed);
        Assert.Equal(expectedFrame, Hash(destination.AsSpan(0, written)));
        AssertPrefixRoundTrips(source, destination.AsSpan(0, written), consumed);
    }

    [Theory]
    [InlineData(65536, 65536, 65279, "D3E9836635D0A524536DD09639328B5D4E50BA5E38D66A50DEF62D9F9357B500")]
    [InlineData(4096, 4096, 4079, "6397EC94C3BB2D7DED18A1572C23DE6EC5D10AA072271BFA8E35094CC6C4A6F3")]
    public void CompressDestSize_IncompressibleInput_FillsDestinationWithLiteralPrefix(
        int capacity, int expectedSize, int expectedConsumed, string expectedFrame)
    {
        var source = BuildIncompressible();
        Assert.Equal("B6F5D23DE2C871A2CCB67E8D451312ACD2DBE950A43162CD6F98E4241B5696CF", Hash(source));
        var destination = new byte[capacity];

        var written = LZ4Codec.CompressDestSize(source, destination, out var consumed);

        Assert.Equal(expectedSize, written);
        Assert.Equal(expectedConsumed, consumed);
        Assert.Equal(expectedFrame, Hash(destination.AsSpan(0, written)));
        AssertPrefixRoundTrips(source, destination.AsSpan(0, written), consumed);
    }

    [Fact]
    public void CompressHCDestSize_IncompressibleInput_MatchesReferenceVectors()
    {
        var source = BuildIncompressible();
        var destination = new byte[BlockLength];

        var written = LZ4Codec.CompressHCDestSize(source, destination, out var consumed, 9);

        Assert.Equal(65536, written);
        Assert.Equal(65279, consumed);
        Assert.Equal("D3E9836635D0A524536DD09639328B5D4E50BA5E38D66A50DEF62D9F9357B500", Hash(destination.AsSpan(0, written)));
    }

    [Fact]
    public void CompressDestSize_DestinationHoldsBound_EqualsWholeBlockCompression()
    {
        var source = BuildText();
        var expected = new byte[LZ4Codec.CompressBound(source.Length)];
        var expectedSize = LZ4Codec.Compress(source, expected);
        var destination = new byte[LZ4Codec.CompressBound(source.Length)];

        var written = LZ4Codec.CompressDestSize(source, destination, out var consumed);

        Assert.Equal(expectedSize, written);
        Assert.Equal(source.Length, consumed);
        Assert.Equal(expected.AsSpan(0, expectedSize).ToArray(), destination.AsSpan(0, written).ToArray());
    }

    [Theory]
    [InlineData(9)]
    [InlineData(12)]
    public void CompressHCDestSize_DestinationHoldsBound_EqualsWholeBlockCompression(int level)
    {
        var source = BuildMixedPseudorandom();
        var expected = new byte[LZ4Codec.CompressBound(source.Length)];
        var expectedSize = LZ4Codec.CompressHC(source, expected, level);
        var destination = new byte[LZ4Codec.CompressBound(source.Length)];

        var written = LZ4Codec.CompressHCDestSize(source, destination, out var consumed, level);

        Assert.Equal(expectedSize, written);
        Assert.Equal(source.Length, consumed);
        Assert.Equal(expected.AsSpan(0, expectedSize).ToArray(), destination.AsSpan(0, written).ToArray());
    }

    [Fact]
    public void CompressDestSize_DestinationShorterThanOneByte_StoresNothing()
    {
        var source = BuildAllA();

        Assert.Equal(0, LZ4Codec.CompressDestSize(source, Span<byte>.Empty, out var consumed));
        Assert.Equal(0, consumed);

        Assert.Equal(0, LZ4Codec.CompressHCDestSize(source, Span<byte>.Empty, out var highConsumed, 9));
        Assert.Equal(0, highConsumed);
    }

    [Theory]
    [InlineData(1)]
    [InlineData(16)]
    public void CompressDestSize_EmptySource_WritesEmptyBlock(int capacity)
    {
        var destination = new byte[capacity];

        var written = LZ4Codec.CompressDestSize([], destination, out var consumed);

        Assert.Equal(1, written);
        Assert.Equal(0, consumed);
        Assert.Equal("6E340B9CFFB37A989CA544E6BB780A2C78901D3FB33738768511A30617AFA01D", Hash(destination.AsSpan(0, written)));
    }

    [Fact]
    public void CompressHCDestSize_EmptySource_WritesEmptyBlock()
    {
        var destination = new byte[1];

        var written = LZ4Codec.CompressHCDestSize([], destination, out var consumed, 9);

        Assert.Equal(1, written);
        Assert.Equal(0, consumed);
        Assert.Equal("6E340B9CFFB37A989CA544E6BB780A2C78901D3FB33738768511A30617AFA01D", Hash(destination.AsSpan(0, written)));
    }

    [Theory]
    [InlineData(1, 1, 0, "6E340B9CFFB37A989CA544E6BB780A2C78901D3FB33738768511A30617AFA01D")]
    [InlineData(12, 12, 11, "BA71CE086CCB749CEF9FC50EC337B157A85EB94D0DD99CB3F9B84274C5752FFB")]
    [InlineData(13, 10, 13, "C17D71BFB6DF1C006A912123F71D350235EADA871581F6B80164039F85446A44")]
    public void CompressDestSize_InputAtOrBelowMinLength_MatchesReferenceVectors(
        int capacity, int expectedSize, int expectedConsumed, string expectedFrame)
    {
        var source = BuildRun(13, 0x41);
        var destination = new byte[capacity];

        var written = LZ4Codec.CompressDestSize(source, destination, out var consumed);

        Assert.Equal(expectedSize, written);
        Assert.Equal(expectedConsumed, consumed);
        Assert.Equal(expectedFrame, Hash(destination.AsSpan(0, written)));
        AssertPrefixRoundTrips(source, destination.AsSpan(0, written), consumed);
    }

    [Theory]
    [InlineData(1, 1, 0, "6E340B9CFFB37A989CA544E6BB780A2C78901D3FB33738768511A30617AFA01D")]
    [InlineData(16, 2, 1, "4E5071A28EBDE7076A7AEF877826B5C19707EDEB962408B686026CDF706C4CBF")]
    [InlineData(17, 2, 1, "4E5071A28EBDE7076A7AEF877826B5C19707EDEB962408B686026CDF706C4CBF")]
    public void CompressDestSize_SingleByteSource_MatchesReferenceVectors(
        int capacity, int expectedSize, int expectedConsumed, string expectedFrame)
    {
        var source = BuildRun(1, 0x41);
        var destination = new byte[capacity];

        var written = LZ4Codec.CompressDestSize(source, destination, out var consumed);

        Assert.Equal(expectedSize, written);
        Assert.Equal(expectedConsumed, consumed);
        Assert.Equal(expectedFrame, Hash(destination.AsSpan(0, written)));
    }

    [Fact]
    public void CompressDestSize_AccelerationBelowOne_SelectsDefaultAcceleration()
    {
        var source = BuildMixedPseudorandom();
        var baseline = new byte[BlockLength];
        var clamped = new byte[BlockLength];

        var baselineSize = LZ4Codec.CompressDestSize(source, baseline, out _, LZ4Codec.DefaultAcceleration);
        var clampedSize = LZ4Codec.CompressDestSize(source, clamped, out _, 0);

        Assert.Equal(baselineSize, clampedSize);
        Assert.Equal(baseline.AsSpan(0, baselineSize).ToArray(), clamped.AsSpan(0, clampedSize).ToArray());
    }

    [Fact]
    public void CompressHCDestSize_FavoringDecompressionSpeed_ProducesValidFrame()
    {
        var source = BuildText();
        var destination = new byte[4096];

        var written = LZ4Codec.CompressHCDestSize(source, destination, out var consumed, 12, true);

        Assert.InRange(written, 1, destination.Length);
        Assert.InRange(consumed, 1, source.Length);
        AssertPrefixRoundTrips(source, destination.AsSpan(0, written), consumed);
    }

    private static void AssertPrefixRoundTrips(byte[] source, ReadOnlySpan<byte> frame, int consumed)
    {
        if (consumed == 0)
        {
            return;
        }

        var decoded = new byte[consumed];
        Assert.Equal(consumed, LZ4Codec.Decompress(frame, decoded));
        Assert.Equal(source.AsSpan(0, consumed).ToArray(), decoded);
    }

    private static string Hash(ReadOnlySpan<byte> bytes)
    {
        return Convert.ToHexString(SHA256.HashData(bytes));
    }

    private static byte[] BuildRun(int length, byte value)
    {
        var buffer = new byte[length];
        Array.Fill(buffer, value);
        return buffer;
    }

    private static byte[] BuildAllA() => BuildRun(BlockLength, 0x41);

    private static byte[] BuildText()
    {
        var sentence = Encoding.ASCII.GetBytes(Sentence);
        var buffer = new byte[BlockLength];
        for (var i = 0; i < buffer.Length; i++)
        {
            buffer[i] = sentence[i % sentence.Length];
        }

        return buffer;
    }

    private static byte[] BuildMixedPseudorandom()
    {
        var alphabet = Encoding.ASCII.GetBytes("abcdefghijklmnop");
        var buffer = BuildRun(BlockLength, 0x41);
        var state = 12345L;
        for (var i = 4096; i < buffer.Length; i++)
        {
            state = NextRandom(state);
            buffer[i] = (i % 256) < 48 ? (byte)0x41 : alphabet[(int)((state >> 16) % alphabet.Length)];
        }

        return buffer;
    }

    private static byte[] BuildIncompressible()
    {
        var buffer = new byte[BlockLength];
        var state = 987654321L;
        for (var i = 0; i < buffer.Length; i++)
        {
            state = NextRandom(state);
            buffer[i] = (byte)((state >> 16) % 256);
        }

        return buffer;
    }

    private static long NextRandom(long state) => (state * 1103515245L + 12345L) % 2147483648L;
}