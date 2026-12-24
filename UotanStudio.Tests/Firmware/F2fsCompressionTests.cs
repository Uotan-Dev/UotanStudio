using System.Security.Cryptography;
using UotanStudio.Compress.Models.Definitions;
using UotanStudio.Compress.Processor.Zstd;
using UotanStudio.FileSystem.F2fs;
using UotanStudio.FileSystem.F2fs.Models;
using Xunit;

namespace UotanStudio.Tests.Firmware;

/// <summary>
/// F2FS 压缩与 checksum 单元测试。
/// <para>F2FS compression and checksum unit tests.</para>
/// </summary>
public class F2fsCompressionTests
{
    [Fact]
    public void ZstdBlockCodec_SpanDecompress_ReportsActualLengthAcrossCachedContextReuse()
    {
        var original = new byte[65536];
        for (var i = 0; i < original.Length; i++)
        {
            original[i] = (byte)(i * 31 + 7);
        }

        var frame = new byte[ZstdBlockCodec.MaximumCompressedSize(original.Length)];
        var written = ZstdBlockCodec.Compress(original, frame, 3);
        var destination = new byte[original.Length + 512];

        var first = ZstdBlockCodec.Decompress(frame.AsSpan(0, written), destination);
        Assert.Equal(original.Length, first);
        Assert.Equal(original, destination.AsSpan(0, first).ToArray());

        var second = ZstdBlockCodec.Decompress(frame.AsSpan(0, written), destination);
        Assert.Equal(first, second);
        Assert.Equal(original, destination.AsSpan(0, second).ToArray());

        Assert.Throws<CompressionException>(() =>
            ZstdBlockCodec.Decompress(frame.AsSpan(0, written), destination.AsSpan(0, original.Length / 2)));
    }

    [Fact]
    public void CompressAndDecompress_Lz4_RoundTrips()
    {
        var original = new byte[65536];
        for (var i = 0; i < original.Length; i++)
        {
            original[i] = (byte)(i * 31 + 7);
        }

        var compressed = F2fsCompression.CompressCluster(original, CompressionAlgorithm.Lz4);
        Assert.NotNull(compressed);
        Assert.True(compressed.Length < original.Length + F2fsCompression.ClusterHeaderSize);

        var header = F2fsCompression.ParseHeader(compressed);
        Assert.Equal(compressed.Length - 24, System.Buffers.Binary.BinaryPrimitives.ReadInt32LittleEndian(compressed));
        Assert.Equal(original.Length, header.UncompressedSize);

        var decompressed = F2fsCompression.DecompressCluster(
            compressed.AsSpan(F2fsCompression.ClusterHeaderSize),
            CompressionAlgorithm.Lz4,
            header.UncompressedSize,
            F2fsCompression.ClusterBytes);

        Assert.Equal(original.Length, decompressed.Length);
        Assert.Equal(original, decompressed);
    }

    [Fact]
    public void CompressAndDecompress_Zstd_RoundTrips()
    {
        var original = new byte[65536];
        for (var i = 0; i < original.Length; i++)
        {
            original[i] = (byte)(i * 17 + 3);
        }

        var compressed = F2fsCompression.CompressCluster(original, CompressionAlgorithm.Zstd, 3);
        Assert.NotNull(compressed);

        var header = F2fsCompression.ParseHeader(compressed);
        Assert.Equal(compressed.Length - 24, header.CompressedSize);

        var decompressed = F2fsCompression.DecompressCluster(
            compressed.AsSpan(F2fsCompression.ClusterHeaderSize),
            CompressionAlgorithm.Zstd,
            header.UncompressedSize,
            F2fsCompression.ClusterBytes);

        Assert.Equal(original, decompressed);
    }

    [Fact]
    public void CompressAndDecompress_Lzo_RoundTrips()
    {
        var original = new byte[65536];
        for (var i = 0; i < original.Length; i++)
        {
            original[i] = (byte)(i % 17);
        }

        var compressed = F2fsCompression.CompressCluster(original, CompressionAlgorithm.Lzo);
        Assert.NotNull(compressed);
        Assert.True(compressed.Length < original.Length + F2fsCompression.ClusterHeaderSize);

        var header = F2fsCompression.ParseHeader(compressed);
        Assert.Equal(compressed.Length - 24, header.CompressedSize);
        Assert.Equal(original.Length, header.UncompressedSize);

        var decompressed = F2fsCompression.DecompressCluster(
            compressed.AsSpan(F2fsCompression.ClusterHeaderSize),
            CompressionAlgorithm.Lzo,
            header.UncompressedSize,
            F2fsCompression.ClusterBytes);

        Assert.Equal(original, decompressed);
    }

    [Fact]
    public void Decompress_Lzo_GarbageData_ThrowsInvalidData()
    {
        Assert.ThrowsAny<InvalidDataException>(() =>
            F2fsCompression.DecompressCluster(
                new byte[100], CompressionAlgorithm.Lzo, 1024, F2fsCompression.ClusterBytes));
    }

    [Fact]
    public void Compress_UncompressibleData_ReturnsNull()
    {
        var data = new byte[65536];
        new Random(42).NextBytes(data);
        var result = F2fsCompression.CompressCluster(data, CompressionAlgorithm.Lz4);
        Assert.Null(result);
    }

    /// <summary>
    /// Pins the golden cluster bytes of each payload kind and codec level.
    /// <para>按载荷类型与编解码等级钉住金标簇字节。</para>
    /// </summary>
    /// <remarks>
    /// The LZ4 level axis maps the F2FS values 0/1/3/5/9 onto LZ4HC 0/3/6/9/12, so the rows asking for 9 run the
    /// optimal parser (LZ4HC level 12). The recorded vectors pin the resulting blocks; this payload compresses to a
    /// 30622-byte block at level 0 and a 19433-byte block at level 9.
    /// <para>LZ4 等级轴把 F2FS 的 0/1/3/5/9 映射到 LZ4HC 的 0/3/6/9/12，因此请求「9」的行跑的是最优解析器（LZ4HC 12 级）。
    /// 记录的向量固定其产出块；该载荷在 0 级下压缩为 30622 字节的块，在 9 级下压缩为 19433 字节的块。</para>
    /// </remarks>
    [Theory]
    [InlineData("ramp", CompressionAlgorithm.Lz4, 0, 546, "3dfbec526d6b5488711b00785613db7e7e6f12fac2070394a0573c239a1a876c")]
    [InlineData("ramp", CompressionAlgorithm.Lz4, 3, 546, "3dfbec526d6b5488711b00785613db7e7e6f12fac2070394a0573c239a1a876c")]
    [InlineData("ramp", CompressionAlgorithm.Lz4, 9, 546, "3dfbec526d6b5488711b00785613db7e7e6f12fac2070394a0573c239a1a876c")]
    [InlineData("ramp", CompressionAlgorithm.Zstd, 0, 301, "87755dc634cffc273ffaf8edf6eb68d5de99f200ae2b9b2ca0b692cbd93c6ef9")]
    [InlineData("ramp", CompressionAlgorithm.Zstd, 3, 301, "87755dc634cffc273ffaf8edf6eb68d5de99f200ae2b9b2ca0b692cbd93c6ef9")]
    [InlineData("ramp", CompressionAlgorithm.Zstd, 9, 301, "87755dc634cffc273ffaf8edf6eb68d5de99f200ae2b9b2ca0b692cbd93c6ef9")]
    [InlineData("mixed", CompressionAlgorithm.Lz4, 0, 30646, "c150ff59ed87c07bff87665d58b2efbe9c088890cb61331edf7ba9f0bf2cb2ad")]
    [InlineData("mixed", CompressionAlgorithm.Lz4, 3, 19495, "ba1b89b06e1cd8dbfc431ad953a2b94cb76274573a2ce01e88e26d2201439d81")]
    [InlineData("mixed", CompressionAlgorithm.Lz4, 9, 19457, "19532f085eb9d1903a0d8224f38d640fc13e8dbf823291260f1c0c428221e074")]
    [InlineData("mixed", CompressionAlgorithm.Zstd, 0, 9829, "63f8a5fe4ab3376a64bc73794fac2fd073c6e3d34b71106dba217c37a8a49e93")]
    [InlineData("mixed", CompressionAlgorithm.Zstd, 3, 9829, "63f8a5fe4ab3376a64bc73794fac2fd073c6e3d34b71106dba217c37a8a49e93")]
    [InlineData("mixed", CompressionAlgorithm.Zstd, 9, 10723, "4027677f490afaebc973bab392770651beeeacd9755dfb91b9fca0bf901b67f1")]
    public void CompressCluster_KnownPayloadAndLevel_ProducesGoldenClusterBytes(
        string payloadKind,
        CompressionAlgorithm algorithm,
        int level,
        int expectedLength,
        string expectedSha256)
    {
        var payload = BuildPayload(payloadKind);

        var cluster = F2fsCompression.CompressCluster(payload, algorithm, level);

        Assert.NotNull(cluster);
        Assert.Equal(expectedLength, cluster.Length);
        Assert.Equal(expectedSha256, Convert.ToHexStringLower(SHA256.HashData(cluster)));
    }

    [Fact]
    public void F2fsSummary_RoundTrips()
    {
        var summary = new F2fsSummary
        {
            Nid = 0x12345678,
            Version = 42,
            OfsInNode = 1000,
        };

        var buffer = new byte[F2fsSummary.Size];
        summary.WriteTo(buffer);

        var parsed = F2fsSummary.FromBytes(buffer);
        Assert.Equal(summary.Nid, parsed.Nid);
        Assert.Equal(summary.Version, parsed.Version);
        Assert.Equal(summary.OfsInNode, parsed.OfsInNode);
    }

    [Fact]
    public void F2fsCompressedCluster_RoundTrips()
    {
        var cluster = new F2fsCompressedCluster
        {
            Algorithm = CompressionAlgorithm.Lz4,
            UncompressedSize = 65536,
            CompressedSize = 32000,
        };

        var buffer = new byte[F2fsCompressedCluster.HeaderSize];
        cluster.WriteHeaderTo(buffer);

        var parsed = F2fsCompressedCluster.FromBytes(buffer);
        Assert.Equal(cluster.Algorithm, parsed.Algorithm);
        Assert.Equal(cluster.UncompressedSize, parsed.UncompressedSize);
        Assert.Equal(cluster.CompressedSize, parsed.CompressedSize);
    }

    private static byte[] BuildPayload(string payloadKind)
    {
        var payload = new byte[65536];
        if (payloadKind == "mixed")
        {
            var state = 0x12345678u;
            for (var i = 0; i < payload.Length; i++)
            {
                state = state * 1664525u + 1013904223u;
                payload[i] = (byte)((i % 7 == 0) ? (int)(state >> 24) : (97 + (i % 3)));
            }

            return payload;
        }

        for (var i = 0; i < payload.Length; i++)
        {
            payload[i] = (byte)(i * 17 + 3);
        }

        return payload;
    }
}