using LZ4.Managed;
using UotanStudio.Compress.Processor.Lz4;
using Xunit;

namespace UotanStudio.Tests.Compress;

/// <summary>
/// Pins the frameless LZ4 block contract used by filesystem clusters and OTA LZ4DIFF patches: strict block decode,
/// destination-full prefix decode, and the negative-return predicates callers rely on.
/// <para>固定文件系统簇与 OTA LZ4DIFF 补丁使用的无帧 LZ4 块契约：严格块解码、目标填满时的前缀解码，以及调用方依赖的负值返回判定。</para>
/// </summary>
public sealed class Lz4BlockCodecTests
{
    [Fact]
    public void EncodeDecode_FastLevel_RoundTripsBlock()
    {
        var plain = BuildPayload();
        var encoded = new byte[Lz4BlockCodec.MaximumOutputSize(plain.Length)];

        var written = Lz4BlockCodec.Encode(plain, encoded, 0);
        Assert.True(written > 0 && written < plain.Length);

        var decoded = new byte[plain.Length];
        Assert.Equal(plain.Length, Lz4BlockCodec.Decode(encoded.AsSpan(0, written), decoded));
        Assert.Equal(plain, decoded);
    }

    [Fact]
    public void EncodeDecode_HighLevel_RoundTripsBlock()
    {
        var plain = BuildPayload();
        var encoded = new byte[Lz4BlockCodec.MaximumOutputSize(plain.Length)];

        var written = Lz4BlockCodec.Encode(plain, encoded, 9);
        Assert.True(written > 0 && written < plain.Length);

        var decoded = new byte[plain.Length];
        Assert.Equal(plain.Length, Lz4BlockCodec.Decode(encoded.AsSpan(0, written), decoded));
        Assert.Equal(plain, decoded);
    }

    [Fact]
    public void Decode_DestinationTooSmall_ReturnsNegative()
    {
        var plain = BuildPayload();
        var encoded = new byte[Lz4BlockCodec.MaximumOutputSize(plain.Length)];
        var written = Lz4BlockCodec.Encode(plain, encoded, 0);
        var truncated = new byte[plain.Length / 2];

        Assert.True(Lz4BlockCodec.Decode(encoded.AsSpan(0, written), truncated) < 0);
    }

    [Fact]
    public void PartialDecode_DestinationSmallerThanBlock_ReturnsPlaintextPrefix()
    {
        var plain = BuildPayload();
        var encoded = new byte[LZ4Codec.CompressBound(plain.Length)];
        var written = LZ4Codec.Compress(plain, encoded);
        var prefixLength = plain.Length / 3;
        var prefix = new byte[prefixLength];

        Assert.Equal(prefixLength, Lz4BlockCodec.PartialDecode(encoded.AsSpan(0, written), prefix));
        Assert.Equal(plain.AsSpan(0, prefixLength).ToArray(), prefix);
    }

    [Fact]
    public void PartialDecode_MalformedBitstream_ReturnsNegative()
    {
        byte[] malformed = [0xF0, 0x10, 0x11, 0x12, 0x01, 0x00];
        var destination = new byte[16];

        Assert.True(Lz4BlockCodec.PartialDecode(malformed, destination) < 0);
    }

    private static byte[] BuildPayload()
    {
        var payload = new byte[64 * 1024];
        for (var i = 0; i < payload.Length; i++)
        {
            payload[i] = (byte)(i % 37);
        }

        return payload;
    }
}