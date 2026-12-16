using System.IO.Compression;
using System.Security.Cryptography;
using System.Text.Json;

using UotanStudio.Compress.Processor.KiteDeflate;
using Xunit;

namespace UotanStudio.Tests.Compress;

/// <summary>
/// Pins the boundary where the encoder reaches the symbol-buffer limit at end of input: the slow path tallies the
/// pending lazy match at index 16384 and then emits it from the spare slot. The encoder must produce that stream
/// without throwing, so this case compares the full output hash against the captured bytes.
/// <para>固定编码器在输入末尾触及符号缓冲上限的边界：慢路径在 16384 号位记录待定惰性匹配，再从多出的槽位输出它。
/// 编码器必须产出该字节流而不是抛异常，因此本用例按捕获的字节比对完整输出哈希。</para>
/// </summary>
public sealed class KiteDeflateSymbolLimitTests
{
    /// <summary>Compresses the captured input at the recorded parameters and verifies consumed, produced and the exact
    /// DEFLATE bytes, then inflates the frame back to the input.
    /// <para>按记录的参数压缩捕获的输入，校验 consumed、produced 与完全相同的 DEFLATE 字节，并把帧解压回输入。</para></summary>
    [Fact]
    public void Compress_SymbolLimitAtEndOfInput_MatchesReferenceStream()
    {
        var fixture = Load();
        var destination = new byte[fixture.DestinationSize];

        var produced = KiteDeflateCodec.Compress(
            fixture.Input, destination, fixture.Level, fixture.DictionarySize, out var consumed);

        Assert.Equal(fixture.ExpectedConsumed, consumed);
        Assert.Equal(fixture.ExpectedProduced, produced);
        Assert.Equal(
            fixture.ExpectedOutputHash,
            Convert.ToHexString(SHA256.HashData(destination.AsSpan(0, produced))));
        Assert.Equal(fixture.Input, Inflate(destination.AsSpan(0, produced)));
    }

    private static Fixture Load()
    {
        var path = Path.Combine(AppContext.BaseDirectory, "TestData", "KiteDeflate", "symbol-limit-regression.json");
        using var document = JsonDocument.Parse(File.ReadAllBytes(path));
        var root = document.RootElement;
        return new Fixture(
            Convert.FromBase64String(root.GetProperty("inputBase64").GetString()!),
            root.GetProperty("level").GetInt32(),
            root.GetProperty("dictSize").GetInt32(),
            root.GetProperty("destinationSize").GetInt32(),
            root.GetProperty("expectedConsumed").GetInt32(),
            root.GetProperty("expectedProduced").GetInt32(),
            root.GetProperty("outputSha256").GetString()!.ToUpperInvariant());
    }

    private static byte[] Inflate(ReadOnlySpan<byte> frame)
    {
        using var input = new MemoryStream(frame.ToArray());
        using var inflater = new DeflateStream(input, CompressionMode.Decompress);
        using var output = new MemoryStream();
        inflater.CopyTo(output);
        return output.ToArray();
    }

    private sealed record Fixture(byte[] Input, int Level, int DictionarySize, int DestinationSize,
        int ExpectedConsumed, int ExpectedProduced, string ExpectedOutputHash);
}