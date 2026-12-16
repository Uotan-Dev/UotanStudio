using LzmaNet;
using UotanStudio.Compress.Models.Definitions;
using UotanStudio.Compress.Processor.Lzma;
using Xunit;

namespace UotanStudio.Tests.Compress;

/// <summary>
/// Pins the MicroLZMA prefix contract a partially referenced EROFS pcluster needs: one frame decodes to its whole
/// plaintext when that length is declared, decodes to exactly the declared prefix when the plaintext continues, and
/// rejects a destination that asks for more bytes than the frame carries.
/// <para>固定被部分引用的 EROFS pcluster 所需的 MicroLZMA 前缀契约：同一帧在声明完整明文长度时解出全文，在声明前缀长度时
/// 只解出该前缀，并拒绝要求超过帧实际内容的字节数。</para>
/// </summary>
public sealed class MicroLzmaCodecTests
{
    [Fact]
    public void DecodePrefix_ShorterThanFramePlaintext_ReturnsPlaintextPrefix()
    {
        var plain = BuildPayload();
        var frame = EncodeMicroLzma(plain);
        var prefixLength = 2 * 4096;
        var prefix = new byte[prefixLength];

        var written = MicroLzmaCodec.DecodePrefix(frame, prefix, MicroLzmaCodec.MaximumDictionarySize);

        Assert.Equal(prefixLength, written);
        Assert.Equal(plain.AsSpan(0, prefixLength).ToArray(), prefix);
    }

    [Fact]
    public void Decode_WholeFramePlaintext_ReturnsEveryByte()
    {
        var plain = BuildPayload();
        var frame = EncodeMicroLzma(plain);
        var decoded = new byte[plain.Length];

        var written = MicroLzmaCodec.Decode(frame, decoded, MicroLzmaCodec.MaximumDictionarySize);

        Assert.Equal(plain.Length, written);
        Assert.Equal(plain, decoded);
    }

    [Fact]
    public void DecodePrefix_DestinationLargerThanPlaintext_Throws()
    {
        var plain = BuildPayload();
        var frame = EncodeMicroLzma(plain);
        var destination = new byte[plain.Length + 4096];

        Assert.Throws<CompressionException>(
            () => MicroLzmaCodec.DecodePrefix(frame, destination, MicroLzmaCodec.MaximumDictionarySize));
    }

    private static byte[] EncodeMicroLzma(byte[] plain)
    {
        var encoded = new byte[plain.Length + 4096];
        var written = MicroLzma.Encode(plain, encoded, new MicroLzmaOptions { DictionarySize = 1 << 14 },
            out var consumed);
        Assert.Equal(plain.Length, consumed);
        Assert.True(written > 0 && written < plain.Length);

        return encoded.AsSpan(0, written).ToArray();
    }

    private static byte[] BuildPayload()
    {
        var payload = new byte[3 * 4096];
        var line = System.Text.Encoding.ASCII.GetBytes("UotanStudio EROFS pcluster dedupe frame alpha\n");
        for (var position = 0; position < payload.Length; position += line.Length)
        {
            line.AsSpan(0, Math.Min(line.Length, payload.Length - position)).CopyTo(payload.AsSpan(position));
        }

        return payload;
    }
}