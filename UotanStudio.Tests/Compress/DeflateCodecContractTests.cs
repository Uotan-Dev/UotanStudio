using UotanStudio.Compress;
using UotanStudio.Compress.Models.Definitions;
using Xunit;

namespace UotanStudio.Tests.Compress;

/// <summary>
/// Pins the DEFLATE contract after the decoder moved to the BCL: one member is written, one member is read back, the
/// output never depends on whether a caller asked for parallel chunking, and both the array and stream entry points
/// agree. The previous SharpCompress decoder walked concatenated members, which the BCL decoder cannot do, so the
/// writer had to stop emitting them; these cases are what keeps the two sides from drifting apart again.
/// <para>固定解码器改用 BCL 之后的 DEFLATE 契约：只写一个成员、只读回一个成员、输出不因调用方是否要求并行分块而改变，
/// 且数组与流入口一致。此前的 SharpCompress 解码器会遍历串接成员，而 BCL 解码器无法做到，因此写入端必须停止产出多成员；
/// 这些用例正是防止两侧再次漂移的约束。</para>
/// </summary>
public sealed class DeflateCodecContractTests
{
    private static byte[] BuildPayload(int length)
    {
        var payload = new byte[length];
        var state = 0x9E37_79B9u;
        for (var index = 0; index < length; index++)
        {
            state = (state * 1664525u) + 1013904223u;
            payload[index] = (byte)((state >> 24) & 0x7F);
        }

        return payload;
    }

    [Theory]
    [InlineData(0)]
    [InlineData(1)]
    [InlineData(4096)]
    [InlineData(1 << 20)]
    [InlineData(5 << 20)]
    public void Compress_ThenDecompress_RoundTripsAtEverySize(int length)
    {
        var payload = BuildPayload(length);

        var encoded = CompressionService.Compress(payload, CompressionFormat.Deflate);

        Assert.Equal(payload, CompressionService.Decompress(encoded, CompressionFormat.Deflate));
    }

    [Fact]
    public void Compress_ParallelRequested_ProducesTheSameSingleMemberBytes()
    {
        var payload = BuildPayload(5 << 20);

        var serial = CompressionService.Compress(payload, CompressionFormat.Deflate);

        var parallel = CompressionService.Compress(payload, CompressionFormat.Deflate,
            new CompressionOptions { MaxDegreeOfParallelism = 8 });

        Assert.Equal(serial, parallel);
        Assert.Equal(payload, CompressionService.Decompress(parallel, CompressionFormat.Deflate));
    }

    [Fact]
    public void Decompress_StreamOverload_MatchesTheArrayOverload()
    {
        var payload = BuildPayload(3 << 20);
        var encoded = CompressionService.Compress(payload, CompressionFormat.Deflate);

        using var source = new MemoryStream(encoded, writable: false);
        using var destination = new MemoryStream();
        CompressionService.Decompress(source, destination, CompressionFormat.Deflate);

        Assert.Equal(payload, destination.ToArray());
    }

    [Fact]
    public void Compress_StreamOverload_RoundTripsThroughTheArrayDecoder()
    {
        var payload = BuildPayload(3 << 20);

        using var source = new MemoryStream(payload, writable: false);
        using var destination = new MemoryStream();
        CompressionService.Compress(source, destination, CompressionFormat.Deflate);

        Assert.Equal(payload, CompressionService.Decompress(destination.ToArray(), CompressionFormat.Deflate));
    }

    [Fact]
    public void Decompress_NonPositiveOutputBudget_ThrowsArgumentOutOfRange()
    {
        var encoded = CompressionService.Compress(BuildPayload(1024), CompressionFormat.Deflate);

        using var source = new MemoryStream(encoded, writable: false);
        using var destination = new MemoryStream();

        Assert.Throws<ArgumentOutOfRangeException>(
            () => CompressionService.Decompress(source, destination, CompressionFormat.Deflate, -1, cancellationToken: TestContext.Current.CancellationToken));
    }
}