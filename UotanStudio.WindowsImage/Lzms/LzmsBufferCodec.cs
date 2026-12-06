using System.Buffers.Binary;
using UotanStudio.Hash.Crc32Ieee;

namespace UotanStudio.WindowsImage.Lzms;

/// <summary>Reads and writes bounded Windows Compression API LZMS buffers. <para>读写有界 Windows Compression API LZMS 缓冲区。</para></summary>
public static class LzmsBufferCodec
{
    private const uint Signature = 0xC0E5510A;
    private const byte Algorithm = 5;
    private const int HeaderSize = 24;
    private const int MaximumBlockSize = 1 << 26;
    private const int MaximumOutputSize = 1 << 30;

    /// <summary>Decompresses a fixed or variable LZMS buffer. <para>解压固定块或可变块 LZMS 缓冲区。</para></summary>
    public static byte[] Decompress(ReadOnlySpan<byte> input, long maximumOutputBytes = MaximumOutputSize)
    {
        ArgumentOutOfRangeException.ThrowIfNegative(maximumOutputBytes);
        if (input.Length < HeaderSize + 4) { throw new InvalidDataException("The LZMS buffer header is truncated."); }
        if (BinaryPrimitives.ReadUInt32LittleEndian(input) != Signature) { throw new InvalidDataException("The LZMS buffer signature is invalid."); }
        var headerSize = BinaryPrimitives.ReadUInt16LittleEndian(input[4..]);
        if (headerSize < HeaderSize || headerSize > input.Length - 4 || input[7] != Algorithm) { throw new InvalidDataException("The LZMS buffer header is invalid."); }
        var expected = BinaryPrimitives.ReadUInt64LittleEndian(input[8..]);
        var blockSize = BinaryPrimitives.ReadUInt32LittleEndian(input[16..]);
        var variable = (BinaryPrimitives.ReadUInt16LittleEndian(input[20..]) & 1) != 0;
        if (blockSize == 0 || blockSize > MaximumBlockSize || expected > (ulong)maximumOutputBytes || expected > int.MaxValue) { throw new InvalidDataException("The LZMS buffer output limit is invalid."); }
        var output = new byte[(int)expected];
        var inputOffset = (int)headerSize;
        var outputOffset = 0;
        while (outputOffset < output.Length)
        {
            if (variable)
            {
                if (inputOffset > input.Length - 8) { throw new InvalidDataException("The LZMS variable block header is truncated."); }
                var compressed = BinaryPrimitives.ReadUInt32LittleEndian(input[inputOffset..]);
                var uncompressed = BinaryPrimitives.ReadUInt32LittleEndian(input[(inputOffset + 4)..]);
                inputOffset += 8;
                if (compressed == 0 || uncompressed == 0 || uncompressed > output.Length - outputOffset) { throw new InvalidDataException("The LZMS variable block size is invalid."); }
                if (compressed > input.Length - inputOffset) { throw new InvalidDataException("The LZMS variable block exceeds the input."); }
                new LzmsDecoder().DecompressInto(input.Slice(inputOffset, (int)compressed), output.AsSpan(outputOffset, (int)uncompressed));
                inputOffset += (int)compressed; outputOffset += (int)uncompressed;
            }
            else
            {
                if (inputOffset > input.Length - 4) { throw new InvalidDataException("The LZMS fixed block header is truncated."); }
                var compressed = BinaryPrimitives.ReadUInt32LittleEndian(input[inputOffset..]);
                inputOffset += 4;
                var uncompressed = Math.Min((int)blockSize, output.Length - outputOffset);
                if (compressed == 0 || compressed > input.Length - inputOffset) { throw new InvalidDataException("The LZMS fixed block size is invalid."); }
                new LzmsDecoder().DecompressInto(input.Slice(inputOffset, (int)compressed), output.AsSpan(outputOffset, uncompressed));
                inputOffset += (int)compressed; outputOffset += uncompressed;
            }
        }
        return output;
    }

    /// <summary>Compresses input into a valid LZMS buffer. <para>将输入压缩为合法 LZMS 缓冲区。</para></summary>
    /// <remarks>This release uses a bounded stored-block fallback. It is interoperable, but it does not reduce entropy size. The independent entropy encoder remains in development. <para>本版本使用有界 stored-block 回退，可互操作但不会降低熵编码后的大小；独立熵编码器仍在开发中。</para></remarks>
    public static byte[] Compress(ReadOnlySpan<byte> input, int blockSize = 1 << 20) => CompressStored(input, blockSize);

    /// <summary>Stores input in a valid LZMS buffer without entropy compression. <para>将输入写入合法 LZMS 缓冲区但不进行熵压缩。</para></summary>
    public static byte[] CompressStored(ReadOnlySpan<byte> input, int blockSize = 1 << 20)
    {
        if (blockSize <= 0 || blockSize > MaximumBlockSize) { throw new ArgumentOutOfRangeException(nameof(blockSize)); }
        var blockCount = checked((input.Length + blockSize - 1) / blockSize);
        var output = new byte[checked(HeaderSize + input.Length + blockCount * 4)];
        BinaryPrimitives.WriteUInt32LittleEndian(output, Signature);
        BinaryPrimitives.WriteUInt16LittleEndian(output.AsSpan(4), HeaderSize);
        output[7] = Algorithm;
        BinaryPrimitives.WriteUInt64LittleEndian(output.AsSpan(8), (ulong)input.Length);
        BinaryPrimitives.WriteUInt32LittleEndian(output.AsSpan(16), (uint)blockSize);
        var offset = HeaderSize;
        var source = 0;
        while (source < input.Length)
        {
            var length = Math.Min(blockSize, input.Length - source);
            BinaryPrimitives.WriteUInt32LittleEndian(output.AsSpan(offset), (uint)length);
            offset += 4;
            input.Slice(source, length).CopyTo(output.AsSpan(offset));
            offset += length; source += length;
        }
        Span<byte> header = stackalloc byte[HeaderSize - 1];
        output.AsSpan(0, 6).CopyTo(header);
        output.AsSpan(7, HeaderSize - 7).CopyTo(header[6..]);
        output[6] = (byte)Crc32Ieee.Compute(header);
        return output;
    }
}
