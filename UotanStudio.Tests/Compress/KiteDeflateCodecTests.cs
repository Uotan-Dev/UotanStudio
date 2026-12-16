using System.IO.Compression;

using UotanStudio.Compress.Processor.KiteDeflate;
using Xunit;

namespace UotanStudio.Tests.Compress;

/// <summary>
/// Byte-level golden tests for the <c>kite_deflate</c> encoder: every selected vector case must reproduce the stored
/// <c>consumed</c> and <c>produced</c> values together with the exact DEFLATE bytes, and every produced frame
/// must inflate back to the consumed input prefix.
/// <para><c>kite_deflate</c> 编码器的字节级黄金测试：每个选定向量用例都必须复现记录的
/// <c>consumed</c> 与 <c>produced</c> 以及完全相同的 DEFLATE 字节，并且每个产出帧都必须解压回被消费的输入前缀。</para>
/// </summary>
public sealed class KiteDeflateCodecTests
{
    /// <summary>Names of the single-call golden vectors. <para>单次调用黄金向量的 case 名。</para></summary>
    public static TheoryData<string> GoldenVectorNames { get; } = Names(KiteDeflateVectorFixture.Instance.Singles);

    /// <summary>Names of the sequential golden vectors. <para>连续调用黄金向量的 case 名。</para></summary>
    public static TheoryData<string> SequentialVectorNames { get; } = Names(KiteDeflateVectorFixture.Instance.Sequences);

    [Theory]
    [MemberData(nameof(GoldenVectorNames))]
    public void Compress_GoldenVectors_ProducesByteIdenticalFrame(string caseName)
    {
        var vector = KiteDeflateVectorFixture.Instance.Single(caseName);
        var destination = new byte[vector.DestinationSize];

        var produced = KiteDeflateCodec.Compress(
            vector.Input, destination, vector.Level, vector.DictionarySize, out var consumed);

        Assert.InRange(consumed, 0, vector.Input.Length);
        Assert.InRange(produced, 0, vector.DestinationSize);
        Assert.Equal(vector.ExpectedConsumed, consumed);
        Assert.Equal(vector.ExpectedProduced, produced);
        Assert.Equal(vector.ExpectedOutput, destination.AsSpan(0, produced).ToArray());
    }

    [Theory]
    [MemberData(nameof(SequentialVectorNames))]
    public void Compress_SequentialVectors_ReusesEncoderState(string caseName)
    {
        var vector = KiteDeflateVectorFixture.Instance.Sequence(caseName);
        Assert.Equal(vector.RecordCount, vector.Records.Count);

        var encoder = new KiteDeflateEncoder(vector.Level, vector.DictionarySize);
        for (var index = 0; index < vector.Records.Count; index++)
        {
            var record = vector.Records[index];
            var destination = new byte[vector.DestinationSize];

            var produced = encoder.Compress(record.Input, destination, out var consumed);

            Assert.Equal(record.Consumed, consumed);
            Assert.Equal(record.Produced, produced);
            Assert.Equal(record.Output, destination.AsSpan(0, produced).ToArray());
        }
    }

    [Theory]
    [MemberData(nameof(GoldenVectorNames))]
    public void Compress_GoldenVectors_RoundTripThroughBCLInflate(string caseName)
    {
        var vector = KiteDeflateVectorFixture.Instance.Single(caseName);
        var destination = new byte[vector.DestinationSize];

        var produced = KiteDeflateCodec.Compress(
            vector.Input, destination, vector.Level, vector.DictionarySize, out var consumed);
        var inflated = Inflate(destination.AsSpan(0, produced));

        Assert.Equal(vector.Input.AsSpan(0, consumed).ToArray(), inflated);
    }

    [Fact]
    public void Compress_DefaultDictionary_MatchesExplicitWindow()
    {
        var source = Payload("random", 4096);
        var implicitDestination = new byte[KiteDeflateCodec.MaximumOutputSize(source.Length)];

        var implicitProduced = KiteDeflateCodec.Compress(
            source, implicitDestination, 6, 0, out var implicitConsumed);

        var explicitDestination = new byte[implicitDestination.Length];
        var explicitProduced = KiteDeflateCodec.Compress(
            source, explicitDestination, 6, 32768, out var explicitConsumed);

        Assert.Equal(source.Length, implicitConsumed);
        Assert.Equal(explicitConsumed, implicitConsumed);
        Assert.Equal(explicitProduced, implicitProduced);
        Assert.Equal(
            explicitDestination.AsSpan(0, explicitProduced).ToArray(),
            implicitDestination.AsSpan(0, implicitProduced).ToArray());
    }

    [Theory]
    [InlineData(0)]
    [InlineData(1)]
    public void Compress_InvalidDestination_Throws(int destinationLength)
    {
        var source = Payload("repeat", 64);
        var destination = new byte[destinationLength];

        Assert.Throws<ArgumentException>(() => KiteDeflateCodec.Compress(source, destination, 6, 0, out _));

        var encoder = new KiteDeflateEncoder(6);
        Assert.Throws<ArgumentException>(() => encoder.Compress(source, destination, out _));
    }

    [Theory]
    [InlineData(0)]
    [InlineData(10)]
    [InlineData(-1)]
    public void Compress_InvalidLevel_Throws(int level)
    {
        var source = Payload("repeat", 64);
        var destination = new byte[64];

        Assert.Throws<ArgumentOutOfRangeException>(() => KiteDeflateCodec.Compress(source, destination, level, 0, out _));
        Assert.Throws<ArgumentOutOfRangeException>(() => _ = new KiteDeflateEncoder(level));
    }

    [Theory]
    [InlineData(-1)]
    [InlineData(3)]
    [InlineData(32769)]
    [InlineData(65536)]
    public void Compress_InvalidDictionary_Throws(int dictionarySize)
    {
        var source = Payload("repeat", 64);
        var destination = new byte[64];

        Assert.Throws<ArgumentOutOfRangeException>(
            () => KiteDeflateCodec.Compress(source, destination, 6, dictionarySize, out _));
        Assert.Throws<ArgumentOutOfRangeException>(() => _ = new KiteDeflateEncoder(6, dictionarySize));
    }

    [Fact]
    public void Compress_EmptySource_ReturnsZero()
    {
        var destination = new byte[16];

        var produced = KiteDeflateCodec.Compress(ReadOnlySpan<byte>.Empty, destination, 6, 0, out var consumed);

        Assert.Equal(0, produced);
        Assert.Equal(0, consumed);
        Assert.Equal(new byte[16], destination);

        var encoder = new KiteDeflateEncoder(9);
        Assert.Equal(0, encoder.Compress(ReadOnlySpan<byte>.Empty, destination, out var encoderConsumed));
        Assert.Equal(0, encoderConsumed);
    }

    [Fact]
    public void MaximumOutputSize_KnownLengths_MatchContract()
    {
        Assert.Equal(64, KiteDeflateCodec.MaximumOutputSize(0));
        Assert.Equal(100 + (100 >> 3) + 64, KiteDeflateCodec.MaximumOutputSize(100));
        Assert.Equal(4096 + (4096 >> 3) + 64, KiteDeflateCodec.MaximumOutputSize(4096));
        Assert.Equal(int.MaxValue, KiteDeflateCodec.MaximumOutputSize(int.MaxValue));
        Assert.Throws<ArgumentOutOfRangeException>(() => KiteDeflateCodec.MaximumOutputSize(-1));
    }

    [Theory]
    [InlineData("ones", 1)]
    [InlineData("ones", 6)]
    [InlineData("random", 6)]
    [InlineData("repeat", 9)]
    public void MaximumOutputSize_IncompressiblePayload_ConsumesWholeInput(string shape, int level)
    {
        var payload = Payload(shape, 65536);
        var bound = KiteDeflateCodec.MaximumOutputSize(payload.Length);
        var destination = new byte[bound];

        var produced = KiteDeflateCodec.Compress(payload, destination, level, 0, out var consumed);

        Assert.Equal(payload.Length, consumed);
        Assert.InRange(produced, 1, bound);
        Assert.Equal(payload, Inflate(destination.AsSpan(0, produced)));
    }

    [Fact]
    public void Compress_FreshEncoder_MatchesReusedEncoder()
    {
        var source = Payload("repeat", 32768);
        var bound = KiteDeflateCodec.MaximumOutputSize(source.Length);
        var reused = new KiteDeflateEncoder(6);

        var firstDestination = new byte[bound];
        var firstProduced = reused.Compress(source, firstDestination, out var firstConsumed);
        var firstFrame = firstDestination.AsSpan(0, firstProduced).ToArray();

        var freshDestination = new byte[bound];
        var freshProduced = new KiteDeflateEncoder(6).Compress(source, freshDestination, out var freshConsumed);
        var freshFrame = freshDestination.AsSpan(0, freshProduced).ToArray();

        var secondDestination = new byte[bound];
        var secondProduced = reused.Compress(source, secondDestination, out var secondConsumed);

        Assert.Equal(source.Length, firstConsumed);
        Assert.Equal(source.Length, freshConsumed);
        Assert.Equal(source.Length, secondConsumed);
        Assert.Equal(firstConsumed, freshConsumed);
        Assert.Equal(firstProduced, freshProduced);
        Assert.Equal(firstFrame, freshFrame);
        Assert.Equal(firstProduced, secondProduced);
        Assert.Equal(firstFrame, secondDestination.AsSpan(0, secondProduced).ToArray());
    }

    [Fact]
    public void Compress_ExactBudgetDestination_ProducesCompleteFrame()
    {
        var vector = KiteDeflateVectorFixture.Instance.Single("s_zeros_4096_l6_d32768_tight38");
        Assert.Equal(vector.ExpectedProduced, vector.DestinationSize);

        var destination = new byte[vector.DestinationSize];
        var produced = KiteDeflateCodec.Compress(
            vector.Input, destination, vector.Level, vector.DictionarySize, out var consumed);

        Assert.Equal(vector.Input.Length, consumed);
        Assert.Equal(vector.DestinationSize, produced);
        Assert.Equal(vector.ExpectedOutput, destination);
        Assert.Equal(vector.Input, Inflate(destination));
    }

    [Fact]
    public void Compress_OneByteShortBudget_StopsBeforeFullInput()
    {
        var exact = KiteDeflateVectorFixture.Instance.Single("s_zeros_4096_l6_d32768_tight38");
        var vector = KiteDeflateVectorFixture.Instance.Single("s_zeros_4096_l6_d32768_tight37");
        Assert.Equal(exact.DestinationSize - 1, vector.DestinationSize);

        var destination = new byte[vector.DestinationSize];
        var produced = KiteDeflateCodec.Compress(
            vector.Input, destination, vector.Level, vector.DictionarySize, out var consumed);

        Assert.True(consumed < vector.Input.Length, $"consumed {consumed} must stay below the {vector.Input.Length} byte input.");
        Assert.Equal(vector.ExpectedConsumed, consumed);
        Assert.Equal(vector.ExpectedProduced, produced);
        Assert.Equal(vector.ExpectedOutput, destination.AsSpan(0, produced).ToArray());
        Assert.Equal(
            vector.Input.AsSpan(0, consumed).ToArray(),
            Inflate(destination.AsSpan(0, produced)));
    }

    private static TheoryData<string> Names(IReadOnlyList<KiteDeflateSingleVector> vectors)
    {
        var data = new TheoryData<string>();

        foreach (var vector in vectors)
        {
            data.Add(vector.Name);
        }

        return data;
    }

    private static TheoryData<string> Names(IReadOnlyList<KiteDeflateSequenceVector> vectors)
    {
        var data = new TheoryData<string>();

        foreach (var vector in vectors)
        {
            data.Add(vector.Name);
        }

        return data;
    }

    private static byte[] Inflate(ReadOnlySpan<byte> frame)
    {
        if (frame.IsEmpty)
        {
            return [];
        }

        using var input = new MemoryStream(frame.ToArray());
        using var deflate = new DeflateStream(input, CompressionMode.Decompress);
        using var output = new MemoryStream();

        deflate.CopyTo(output);

        return output.ToArray();
    }

    private static byte[] Payload(string shape, int length)
    {
        var payload = new byte[length];

        switch (shape)
        {
            case "ones":
                {
                    Array.Fill(payload, (byte)0xFF);
                    break;
                }

            case "random":
                {
                    var state = 0x12345678U;

                    for (var index = 0; index < payload.Length; index++)
                    {
                        state ^= state << 13;
                        state ^= state >> 17;
                        state ^= state << 5;
                        payload[index] = (byte)state;
                    }

                    break;
                }

            case "repeat":
                {
                    ReadOnlySpan<byte> pattern = "abc"u8;

                    for (var index = 0; index < payload.Length; index++)
                    {
                        payload[index] = pattern[index % pattern.Length];
                    }

                    break;
                }

            default:
                throw new ArgumentOutOfRangeException(nameof(shape), shape, "Unknown payload shape.");
        }

        return payload;
    }
}