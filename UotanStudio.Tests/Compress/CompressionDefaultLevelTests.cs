using System.Text;

using UotanStudio.Compress;
using UotanStudio.Compress.Models.Definitions;
using Xunit;

namespace UotanStudio.Tests.Compress;

/// <summary>
/// Pins the measured zstd level contract: leaving <see cref="CompressionOptions.Level"/> unset must pick the level that
/// produces the smallest output this repository measured, not the engine's own default, and asking for a level
/// explicitly must still give exactly that level's bytes.
/// <para>固定实测得到的 zstd 等级契约：不设置 <see cref="CompressionOptions.Level"/> 时必须选本仓库实测体积最小的等级而不是
/// 引擎自身默认，显式指定等级时仍须恰好产出该等级的字节。</para>
/// </summary>
public sealed class CompressionDefaultLevelTests
{
    /// <summary>
    /// A payload with enough repetition that the level differences are far above noise, but no single run of bytes large
    /// enough to make the encoder's window the dominant factor.
    /// <para>重复度足以让等级差异远高于噪声、又不含足以让窗口成为主导因素的超长字节串的载荷。</para>
    /// </summary>
    private static byte[] BuildPayload()
    {
        var builder = new StringBuilder(1 << 20);
        string[] units = ["payload", "sparse", "erofs", "ext4", "hash", "verify"];
        for (var line = 0; builder.Length < 1 << 20; line++)
        {
            builder.Append("<log unit=\"").Append(units[line % units.Length])
                .Append("\" seq=\"").Append(line)
                .Append("\" offset=\"0x").Append((line * 4099).ToString("X8"))
                .Append("\"/>\n");
        }

        return Encoding.UTF8.GetBytes(builder.ToString());
    }

    [Fact]
    public void Compress_UnsetLevel_ProducesSmallerOutputThanTheEngineDefault()
    {
        var payload = BuildPayload();

        var unset = CompressionService.Compress(payload, CompressionFormat.Zstd);

        var engineDefault = CompressionService.Compress(payload, CompressionFormat.Zstd, new CompressionOptions { Level = 3 });

        Assert.True(
            unset.Length < engineDefault.Length,
            $"The unset default produced {unset.Length} bytes, no smaller than level 3's {engineDefault.Length}.");
    }

    [Fact]
    public void Compress_UnsetLevel_MatchesExplicitLevel19()
    {
        var payload = BuildPayload();

        var unset = CompressionService.Compress(payload, CompressionFormat.Zstd);

        var level19 = CompressionService.Compress(payload, CompressionFormat.Zstd, new CompressionOptions { Level = 19 });

        Assert.Equal(level19, unset);
    }

    [Fact]
    public void Decompress_ExpectedLengthKnown_DecodesLz4FrameExactly()
    {
        var payload = BuildPayload();
        var frame = CompressionService.Compress(payload, CompressionFormat.Lz4, new CompressionOptions { Level = 1 });

        var decoded = CompressionService.Decompress(frame, CompressionFormat.Lz4, payload.Length);

        Assert.Equal(payload, decoded);
    }

    [Fact]
    public void Decompress_ExpectedLengthShorterThanTheFrame_IsRejected()
    {
        var payload = BuildPayload();
        var frame = CompressionService.Compress(payload, CompressionFormat.Lz4, new CompressionOptions { Level = 1 });

        Assert.Throws<CompressionException>(
            () => CompressionService.Decompress(frame, CompressionFormat.Lz4, payload.Length - 1));
    }
}