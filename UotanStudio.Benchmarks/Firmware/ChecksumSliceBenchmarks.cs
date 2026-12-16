using BenchmarkDotNet.Attributes;
using UotanStudio.Hash.Crc32c;
using UotanStudio.Hash.Crc32Register;

namespace UotanStudio.Benchmarks.Firmware;

/// <summary>
/// Measures the slice-by-8 CRC implementations against the byte-at-a-time implementation to decide whether the
/// checksum fast path pays for itself.
/// <para>度量 slice-by-8 CRC 实现与逐字节实现的差异，用于判断校验和快路径是否划算。</para>
/// </summary>
[MemoryDiagnoser]
[SimpleJob(warmupCount: 1, iterationCount: 3)]
public class ChecksumSliceBenchmarks
{
    private byte[] _data = [];

    [Params(16, 64, 256)]
    public int TotalMebibytes { get; set; }

    [GlobalSetup]
    public void Setup()
    {
        _data = new byte[TotalMebibytes * 1024 * 1024];
        Random.Shared.NextBytes(_data);
    }

    /// <summary>
    /// Measures the current <see cref="Crc32c"/> implementation over the whole buffer.
    /// <para>度量当前 <see cref="Crc32c"/> 实现在整个缓冲上的表现。</para>
    /// </summary>
    /// <returns>The checksum register value. <para>校验和寄存器值。</para></returns>
    [Benchmark(Baseline = true)]
    public uint Crc32cCurrent() => Crc32c.Compute(_data);

    /// <summary>
    /// Measures the byte-at-a-time <see cref="Crc32c"/> implementation over the whole buffer.
    /// <para>度量逐字节实现 <see cref="Crc32c"/> 在整个缓冲上的表现。</para>
    /// </summary>
    /// <returns>The checksum register value. <para>校验和寄存器值。</para></returns>
    [Benchmark]
    public uint Crc32cByteWise() => Crc32cByteWiseReference(_data);

    /// <summary>
    /// Measures the current <see cref="Crc32Register"/> implementation over the whole buffer.
    /// <para>度量当前 <see cref="Crc32Register"/> 实现在整个缓冲上的表现。</para>
    /// </summary>
    /// <returns>The checksum register value. <para>校验和寄存器值。</para></returns>
    [Benchmark]
    public uint Crc32Current() => Crc32Register.Compute(_data, 0xFFFF_FFFFu);

    /// <summary>
    /// Measures the byte-at-a-time <see cref="Crc32Register"/> implementation over the whole buffer.
    /// <para>度量逐字节实现 <see cref="Crc32Register"/> 在整个缓冲上的表现。</para>
    /// </summary>
    /// <returns>The checksum register value. <para>校验和寄存器值。</para></returns>
    [Benchmark]
    public uint Crc32ByteWise() => Crc32ByteWiseReference(_data, 0xFFFF_FFFFu);

    private static uint Crc32cByteWiseReference(ReadOnlySpan<byte> data, uint seed = 0xFFFF_FFFFu)
    {
        var crc = seed;
        foreach (var b in data)
        {
            crc ^= b;
            for (var j = 0; j < 8; j++)
            {
                crc = (crc & 1) != 0 ? (crc >> 1) ^ 0x82F63B78u : crc >> 1;
            }
        }

        return crc;
    }

    private static uint Crc32ByteWiseReference(ReadOnlySpan<byte> data, uint seed)
    {
        var crc = seed;
        foreach (var b in data)
        {
            crc ^= b;
            for (var j = 0; j < 8; j++)
            {
                crc = (crc & 1) != 0 ? (crc >> 1) ^ 0xEDB88320u : crc >> 1;
            }
        }

        return crc;
    }
}