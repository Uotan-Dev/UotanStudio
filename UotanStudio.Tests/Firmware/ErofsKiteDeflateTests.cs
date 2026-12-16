using UotanStudio.Compress.Processor.KiteDeflate;
using UotanStudio.FileSystem.Erofs;
using UotanStudio.FileSystem.Erofs.Parser;
using UotanStudio.Tests.TestInfrastructure;
using Xunit;

namespace UotanStudio.Tests.Firmware;

/// <summary>Checks that the EROFS DEFLATE build path defaults to the <c>kite_deflate</c> encoder, keeps the
/// explicit zlib fallback working, and preserves the planner's no-fit signal.
/// <para>检查 EROFS 的 DEFLATE 构建路径默认使用 <c>kite_deflate</c> 编码器、保留显式 zlib 回退，
/// 并维持规划器的「放不下」信号。</para></summary>
public sealed class ErofsKiteDeflateTests
{
    private const int BlockSize = 4096;

    private const ulong BuildEpoch = 1_700_000_000;

    /// <summary>Verifies that the codec-dispatched DEFLATE path encodes with the kite encoder when the selection names it.
    /// <para>验证编解码器分派的 DEFLATE 路径在选择指定 kite 时使用该编码器。</para></summary>
    /// <remarks><para>The destination bound is the encoder's own documented bound, so one call must consume the whole source.
    /// <para>目标容量取编码器自身文档化的上界，因此单次调用必须消耗全部源数据。</para></remarks>
    [Fact]
    public void AlgorithmCompress_DeflateKiteCodec_MatchesKiteCodecByteForByte()
    {
        var payload = CompressiblePayload(3 * BlockSize);
        var codec = new ErofsCodec(ErofsCompressionAlgorithm.Deflate, 9, false, 0, 15, ErofsDeflateEncoder.Kite);
        var target = new byte[KiteDeflateCodec.MaximumOutputSize(payload.Length)];
        var expected = new byte[target.Length];

        var written = ErofsCompression.AlgorithmCompress(codec, CreateDeflateOptions(), null, payload, 0,
            payload.Length, target, 0, target.Length);

        var expectedWritten = KiteDeflateCodec.Compress(payload, expected, 9, 32768, out var consumed);

        Assert.Equal(payload.Length, consumed);
        Assert.Equal(expectedWritten, written);
        Assert.Equal(expected.AsSpan(0, expectedWritten).ToArray(), target.AsSpan(0, written).ToArray());
    }

    /// <summary>Verifies the default encoder of a fresh option object.
    /// <para>验证全新选项对象的默认编码器。</para></summary>
    [Fact]
    public void Options_DefaultDeflateEncoder_IsKite()
        => Assert.Equal(ErofsDeflateEncoder.Kite, new ErofsOptions().DeflateEncoder);

    /// <summary>Verifies that a DEFLATE build with default options still reads back the stored payload.
    /// <para>验证使用默认选项的 DEFLATE 构建仍能读回原始负载。</para></summary>
    [Fact]
    public void Build_DefaultDeflateEncoder_RoundTrips()
    {
        using var source = new TempDirectory();
        var payload = CompressiblePayload(24 * 1024);
        source.WriteBytes("data.bin", payload);
        var options = CreateDeflateOptions();

        var image = InMemoryImage.Erofs(source.Path, options);

        using var parser = new ErofsParser(image);
        Assert.Equal(ErofsDeflateEncoder.Kite, options.DeflateEncoder);
        Assert.Equal(payload, parser.ReadFileBytes("data.bin"));
    }

    /// <summary>Verifies that an explicit zlib build round-trips and does not emit the kite encoder's bytes.
    /// <para>验证显式 zlib 构建可读回，且不输出 kite 编码器的字节。</para></summary>
    /// <remarks><para>Two payload shapes are probed because a single payload could coincidentally encode identically in both
    /// encoders; the assertion only requires one of them to differ. <para>探测两种负载形态，因为单段负载可能被两种编码器
    /// 碰巧编成相同字节；断言只要求其中一段不同。</para></remarks>
    [Fact]
    public void Build_ExplicitZlibEncoder_RoundTripsAndDiffersFromKite()
    {
        using var source = new TempDirectory();
        var compressible = CompressiblePayload(24 * 1024);
        var random = RandomPayload(24 * 1024);
        source.WriteBytes("compressible.bin", compressible);
        source.WriteBytes("random.bin", random);
        var options = CreateDeflateOptions();
        options.DeflateEncoder = ErofsDeflateEncoder.Zlib;

        var image = InMemoryImage.Erofs(source.Path, options);

        using var parser = new ErofsParser(image);
        Assert.Equal(compressible, parser.ReadFileBytes("compressible.bin"));
        Assert.Equal(random, parser.ReadFileBytes("random.bin"));
        Assert.True(EncodersDiffer(compressible) || EncodersDiffer(random),
            "the zlib and kite encoders must not agree on every probe payload.");
    }

    /// <summary>Verifies a DEFLATE level outside the supported 1..9 range is refused before any byte is written.
    /// <para>验证超出 1..9 范围的 DEFLATE 等级在写出任何字节之前被拒绝。</para></summary>
    [Fact]
    public void Build_DeflateLevelZero_IsRejectedLikeUpstream()
    {
        using var source = new TempDirectory();
        source.WriteBytes("data.bin", CompressiblePayload(48 * 1024));
        var options = CreateDeflateOptions(compressionLevel: 0, windowBits: 13);

        Assert.Throws<ArgumentOutOfRangeException>(() => InMemoryImage.Erofs(source.Path, options));
    }

    /// <summary>Verifies the selector tokens that name a DEFLATE build and the encoder each one resolves to.
    /// <para>验证指名 DEFLATE 构建的选择器令牌及其解析出的编码器。</para></summary>
    [Fact]
    public void ParseSelection_DeflateKiteAndLibDeflateTokens_MapToTheirEncoders()
    {
        var deflate = ErofsAlgorithmSelectors.ParseSelection("deflate");
        var kite = ErofsAlgorithmSelectors.ParseSelection("kite");
        var libDeflate = ErofsAlgorithmSelectors.ParseSelection("libdeflate");

        Assert.Equal(ErofsCompressionAlgorithm.Deflate, deflate.Algorithm);
        Assert.Equal(ErofsDeflateEncoder.Kite, deflate.DeflateEncoder);
        Assert.Equal(ErofsCompressionAlgorithm.Deflate, kite.Algorithm);
        Assert.Equal(ErofsDeflateEncoder.Kite, kite.DeflateEncoder);
        Assert.Equal(ErofsCompressionAlgorithm.Deflate, libDeflate.Algorithm);
        Assert.Equal(ErofsDeflateEncoder.LibDeflate, libDeflate.DeflateEncoder);
    }

    /// <summary>Verifies that the pooled kite encoder a planner context hands out emits the bytes a freshly constructed
    /// encoder emits, and that one level maps onto one retained instance. <para>验证规划器上下文借出的池化 kite 编码器输出的
    /// 字节与新构造的编码器一致，且同一级别对应同一个保留实例。</para></summary>
    /// <remarks><para>The two probes deliberately use different payload shapes, because the kite encoder carries its match
    /// finder across calls and a reuse bug would only surface when the second frame does not repeat the first.
    /// <para>两次探测刻意使用不同形态的负载，因为 kite 编码器会跨调用携带匹配器，复用缺陷只在第二帧不重复第一帧时暴露。</para></remarks>
    [Fact]
    public void AlgorithmCompress_PooledKiteEncoder_MatchesFreshInstancesByteForByte()
    {
        var compressible = CompressiblePayload(2 * BlockSize);
        var random = RandomPayload(2 * BlockSize);
        var codec = new ErofsCodec(ErofsCompressionAlgorithm.Deflate, 6, false, 0, 15, ErofsDeflateEncoder.Kite);
        var options = CreateDeflateOptions();

        using var context = new ErofsEncoderContext();
        var pooled = context.RentKite(6);
        var firstEncoded = EncodeWith(context, options, codec, compressible);
        var secondEncoded = EncodeWith(context, options, codec, random);

        Assert.Same(pooled, context.RentKite(6));
        Assert.Equal(Encode(compressible, ErofsDeflateEncoder.Kite, level: 6), firstEncoded);
        Assert.Equal(Encode(random, ErofsDeflateEncoder.Kite, level: 6), secondEncoded);
    }

    /// <summary>Verifies that the options overload honours the DEFLATE encoder identity instead of silently falling back
    /// to the kite encoder. <para>验证选项重载会兑现 DEFLATE 编码器身份，而不是静默退回 kite 编码器。</para></summary>
    /// <remarks><para>The expected bytes come from the codec overload with the same level, window and encoder, which is the
    /// internal zlib path. Two payload shapes are probed so the kite comparison cannot pass on an accidental match.
    /// <para>期望字节取自等级、窗口与编码器都相同的编解码器重载，即内部 zlib 路径。探测两种负载形态，使与 kite 的对比
    /// 不会因偶然相同而通过。</para></remarks>
    [Fact]
    public void AlgorithmCompress_OptionsZlibEncoder_EmitsZlibBytes()
    {
        var payloads = new[] { CompressiblePayload(2 * BlockSize), RandomPayload(2 * BlockSize) };
        var options = CreateDeflateOptions(compressionLevel: 9);
        options.DeflateEncoder = ErofsDeflateEncoder.Zlib;
        var differsFromKite = false;

        foreach (var payload in payloads)
        {
            var target = new byte[KiteDeflateCodec.MaximumOutputSize(payload.Length)];
            var written = ErofsCompression.AlgorithmCompress(options, payload, 0, payload.Length, target, 0,
                target.Length);

            var zlib = Encode(payload, ErofsDeflateEncoder.Zlib);
            Assert.InRange(written, 1, target.Length);
            Assert.Equal(zlib, target.AsSpan(0, written).ToArray());
            differsFromKite |= !zlib.AsSpan().SequenceEqual(Encode(payload, ErofsDeflateEncoder.Kite));
        }

        Assert.True(differsFromKite, "the zlib encoder selected by the options must not emit kite bytes.");
    }

    /// <summary>Verifies that a kite encode which cannot finish reports the planner's no-fit signal instead of a partial
    /// frame. <para>验证无法编完的 kite 编码报告规划器的「放不下」信号，而不是返回不完整的帧。</para></summary>
    /// <remarks><para>One case exercises the documented two-byte minimum destination, the other a destination far below the
    /// incompressible payload, where the encoder runs out of output budget before consuming the source.
    /// <para>一个用例覆盖文档化的 2 字节最小目标，另一个覆盖远小于不可压缩负载的目标，此时编码器在消耗完源数据前
    /// 就用尽输出预算。</para></remarks>
    [Theory]
    [InlineData(1)]
    [InlineData(BlockSize)]
    public void AlgorithmCompress_KiteDestinationTooSmall_ReturnsZero(int targetLength)
    {
        var payload = RandomPayload(2 * BlockSize);
        var codec = new ErofsCodec(ErofsCompressionAlgorithm.Deflate, 6, false, 0, 15, ErofsDeflateEncoder.Kite);
        var target = new byte[targetLength];

        var written = ErofsCompression.AlgorithmCompress(codec, CreateDeflateOptions(), null, payload, 0,
            payload.Length, target, 0, target.Length);

        Assert.Equal(0, written);
    }

    private static ErofsOptions CreateDeflateOptions(int compressionLevel = 1, int windowBits = 0)
    {
        var options = new ErofsOptions
        {
            BlockSize = BlockSize,
            Algorithm = ErofsCompressionAlgorithm.Deflate,
            CompressionLevel = compressionLevel,
            WindowBits = windowBits,
            BuildTime = BuildEpoch,
            SuperblockChecksum = false,
        };
        options.Validate();
        return options;
    }

    private static byte[] Encode(byte[] payload, ErofsDeflateEncoder encoder, int level = 9)
    {
        var target = new byte[KiteDeflateCodec.MaximumOutputSize(payload.Length)];
        var written = ErofsCompression.AlgorithmCompress(
            new ErofsCodec(ErofsCompressionAlgorithm.Deflate, level, false, 0, 15, encoder),
            new ErofsOptions { BlockSize = BlockSize, Algorithm = ErofsCompressionAlgorithm.Deflate },
            null, payload, 0, payload.Length, target, 0, target.Length);

        Assert.InRange(written, 1, target.Length);
        return target.AsSpan(0, written).ToArray();
    }

    private static byte[] EncodeWith(ErofsEncoderContext context, ErofsOptions options, ErofsCodec codec,
        byte[] payload)
    {
        var target = new byte[KiteDeflateCodec.MaximumOutputSize(payload.Length)];
        var written = ErofsCompression.AlgorithmCompress(codec, options, context, payload, 0, payload.Length,
            target, 0, target.Length);

        Assert.InRange(written, 1, target.Length);
        return target.AsSpan(0, written).ToArray();
    }

    private static bool EncodersDiffer(byte[] payload)
        => !Encode(payload, ErofsDeflateEncoder.Kite).AsSpan()
            .SequenceEqual(Encode(payload, ErofsDeflateEncoder.Zlib));

    private static byte[] CompressiblePayload(int length)
    {
        var payload = new byte[length];
        for (var offset = 0; offset < length; offset += BlockSize)
        {
            Array.Fill(payload, (byte)(0x30 + offset / BlockSize % 4), offset,
                Math.Min(BlockSize, length - offset));
        }

        return payload;
    }

    private static byte[] RandomPayload(int length)
    {
        var payload = new byte[length];
        new Random(20261214 + length).NextBytes(payload);
        return payload;
    }
}