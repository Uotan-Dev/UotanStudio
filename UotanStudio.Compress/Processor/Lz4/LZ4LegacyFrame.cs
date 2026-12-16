using System.Buffers;

namespace UotanStudio.Compress.Processor.Lz4;

/// <summary>
/// LZ4 legacy frame format: the old <c>0x184C2102</c> container made of a magic number followed by independent
/// 8 MiB blocks, each prefixed with its little-endian 4-byte compressed length. The format has no frame descriptor,
/// block checksum, content checksum or footer; a zero block length is an end marker and end of input also ends the
/// stream. This is the layout the <c>lz4 -l</c> command writes and Android boot ramdisks carry.
/// <para>LZ4 传统帧格式：旧的 <c>0x184C2102</c> 容器，由魔数与若干独立的 8 MiB 块组成，每块前置 4 字节小端压缩长度。
/// 该格式没有帧描述符、块校验和、内容校验和与页脚；零长度块是结束标记，输入结束同样结束该流。这正是 <c>lz4 -l</c>
/// 写出、Android 启动 ramdisk 携带的布局。</para>
/// </summary>
/// <remarks>
/// The blocks are independent: no history crosses a block boundary, so one block is one <c>LZ4_compress_fast</c> /
/// <c>LZ4_compress_HC</c> call. Levels <c>0</c> and <c>1</c> use the fast searcher at acceleration one, and levels
/// <c>2</c> to <c>12</c> select the HC searcher, matching the native legacy writer's <c>LZ4HC_CLEVEL_MIN</c> switch.
/// <para>块之间相互独立：没有跨块历史，因此一块就是一次 <c>LZ4_compress_fast</c> / <c>LZ4_compress_HC</c> 调用。
/// 等级 <c>0</c> 与 <c>1</c> 使用加速度为 1 的快速搜索，<c>2</c> 到 <c>12</c> 选择 HC 搜索，与原生传统写入器的
/// <c>LZ4HC_CLEVEL_MIN</c> 分界一致。</para>
/// </remarks>
public static class LZ4LegacyFrame
{
    /// <summary>The legacy magic number, stored little-endian as <c>02 21 4C 18</c>.
    /// <para>传统格式魔数，按小端存储为 <c>02 21 4C 18</c>。</para></summary>
    public const int MagicNumber = 0x184C2102;

    /// <summary>Legacy block size: 8 MiB, the value <c>lz4 -l</c> uses.
    /// <para>传统块尺寸：8 MiB，即 <c>lz4 -l</c> 使用的值。</para></summary>
    public const int BlockSize = 8 * 1024 * 1024;

    /// <summary>Size of the little-endian compressed-length prefix before every block.
    /// <para>每块之前的小端压缩长度前缀字节数。</para></summary>
    public const int BlockHeaderSize = 4;

    /// <summary>Largest compressed block the decoder accepts, <c>LZ4_COMPRESSBOUND(8 MiB)</c>.
    /// <para>解码器接受的最大压缩块，即 <c>LZ4_COMPRESSBOUND(8 MiB)</c>。</para></summary>
    public static int MaxCompressedBlockSize => LZ4Codec.CompressBound(BlockSize);

    /// <summary>Compresses one payload into a complete legacy frame.
    /// <para>把一段载荷压缩为完整的传统帧。</para></summary>
    /// <param name="source">Plaintext; an empty payload yields the magic alone.
    /// <para>明文；空载荷只产生魔数。</para></param>
    /// <param name="level">Compression level: <c>0</c>/<c>1</c> fast, <c>2</c>..<c>12</c> HC; values outside are clamped.
    /// <para>压缩等级：<c>0</c>/<c>1</c> 快速，<c>2</c>..<c>12</c> 为 HC；区间外的值被夹取。</para></param>
    /// <param name="maxDegreeOfParallelism">Blocks encoded concurrently; <c>0</c> or <c>1</c> is sequential and the
    /// value is capped at four so the 8 MiB buffers stay bounded. The output bytes do not depend on it.
    /// <para>并发编码的块数；<c>0</c> 或 <c>1</c> 为串行，且该值最多取 4 以限制 8 MiB 缓冲。输出字节与它无关。</para></param>
    /// <returns>The complete legacy frame.
    /// <para>完整的传统帧。</para></returns>
    /// <exception cref="InvalidOperationException">A block encoder rejected a block that fits the bound.
    /// <para>块编码器拒绝了本应放进上界的块。</para></exception>
    public static byte[] Compress(ReadOnlySpan<byte> source, int level = 0, int maxDegreeOfParallelism = 1)
    {
        var bound = MaxCompressedBlockSize;
        using var output = new MemoryStream(source.Length + (source.Length / 255) + 16);
        WriteMagic(output);

        var destination = ArrayPool<byte>.Shared.Rent(bound);
        try
        {
            for (var offset = 0; offset < source.Length; offset += BlockSize)
            {
                var block = source.Slice(offset, Math.Min(BlockSize, source.Length - offset));
                var written = EncodeBlock(block, destination.AsSpan(0, bound), level);
                WriteHeader(output, written);
                output.Write(destination, 0, written);
            }
        }
        finally
        {
            ArrayPool<byte>.Shared.Return(destination);
        }

        return output.ToArray();
    }

    /// <summary>Compresses a stream into a complete legacy frame, reading one 8 MiB block at a time.
    /// <para>把流压缩为完整的传统帧，每次读取一个 8 MiB 块。</para></summary>
    /// <param name="input">Readable source drained to its end; the stream stays open.
    /// <para>读到末尾的可读源；流保持打开。</para></param>
    /// <param name="output">Writable destination; the frame starts at its current position and the stream stays open.
    /// <para>可写目标；帧从其当前位置开始，流保持打开。</para></param>
    /// <param name="level">Compression level: <c>0</c>/<c>1</c> fast, <c>2</c>..<c>12</c> HC; values outside are clamped.
    /// <para>压缩等级：<c>0</c>/<c>1</c> 快速，<c>2</c>..<c>12</c> 为 HC；区间外的值被夹取。</para></param>
    /// <param name="maxDegreeOfParallelism">Blocks encoded concurrently; <c>0</c> or <c>1</c> is sequential and the
    /// value is capped at four. The output bytes do not depend on it.
    /// <para>并发编码的块数；<c>0</c> 或 <c>1</c> 为串行，且该值最多取 4。输出字节与它无关。</para></param>
    /// <exception cref="ArgumentNullException"><paramref name="input"/> or <paramref name="output"/> is
    /// <see langword="null"/>. <para><paramref name="input"/> 或 <paramref name="output"/> 为 <see langword="null"/>。</para></exception>
    public static void Compress(Stream input, Stream output, int level = 0, int maxDegreeOfParallelism = 1)
    {
        ArgumentNullException.ThrowIfNull(input);
        ArgumentNullException.ThrowIfNull(output);

        WriteMagic(output);
        var slots = Math.Clamp(maxDegreeOfParallelism <= 1 ? 1 : maxDegreeOfParallelism, 1, 4);
        if (slots == 1)
        {
            CompressSequential(input, output, level);
            return;
        }

        CompressParallel(input, output, level, slots);
    }

    /// <summary>Decompresses one complete legacy frame held in memory.
    /// <para>解压内存中的完整传统帧。</para></summary>
    /// <param name="source">Complete legacy frame, treated as untrusted input.
    /// <para>完整的传统帧，按不可信输入处理。</para></param>
    /// <returns>The concatenated plaintext of every block.
    /// <para>各块解码后的明文拼接。</para></returns>
    /// <exception cref="InvalidDataException">The magic is missing, a header or block is truncated, a length exceeds
    /// <see cref="MaxCompressedBlockSize"/>, or a block does not decode.
    /// <para>魔数缺失、头或块被截断、长度超过 <see cref="MaxCompressedBlockSize"/>，或块无法解码。</para></exception>
    public static byte[] Decompress(ReadOnlySpan<byte> source)
    {
        using var input = new MemoryStream(source.ToArray(), writable: false);
        using var output = new MemoryStream();
        Decompress(input, output);
        return output.ToArray();
    }

    /// <summary>Decompresses a legacy frame from a stream, one block at a time, leaving both streams open.
    /// <para>从流中逐块解压传统帧，两个流都保持打开。</para></summary>
    /// <param name="input">Readable frame positioned at its magic; consumed through the last block or a zero block
    /// length. <para>定位在魔数处的可读帧；消费到最后一个块或零长度块为止。</para></param>
    /// <param name="output">Writable destination fed block by block; bytes of earlier blocks remain if a later block
    /// fails. <para>逐块写入的目标；后续块失败时前面块的字节已写出。</para></param>
    /// <exception cref="ArgumentNullException"><paramref name="input"/> or <paramref name="output"/> is
    /// <see langword="null"/>. <para><paramref name="input"/> 或 <paramref name="output"/> 为 <see langword="null"/>。</para></exception>
    /// <exception cref="InvalidDataException">The magic is missing, a header or block is truncated, a length exceeds
    /// <see cref="MaxCompressedBlockSize"/>, or a block does not decode.
    /// <para>魔数缺失、头或块被截断、长度超过 <see cref="MaxCompressedBlockSize"/>，或块无法解码。</para></exception>
    public static void Decompress(Stream input, Stream output)
    {
        ArgumentNullException.ThrowIfNull(input);
        ArgumentNullException.ThrowIfNull(output);

        Span<byte> magic = stackalloc byte[4];
        if (ReadUpTo(input, magic) != 4)
        {
            throw new InvalidDataException("Legacy LZ4 data is invalid: the magic is truncated.");
        }

        if (ReadLe32(magic) != MagicNumber)
        {
            throw new InvalidDataException("Legacy LZ4 data is invalid: the magic is missing.");
        }

        var maximum = MaxCompressedBlockSize;
        var compressed = ArrayPool<byte>.Shared.Rent(maximum);
        var plain = ArrayPool<byte>.Shared.Rent(BlockSize);
        try
        {
            Span<byte> header = stackalloc byte[BlockHeaderSize];
            while (true)
            {
                var read = ReadUpTo(input, header);
                if (read == 0)
                {
                    break;
                }

                if (read != BlockHeaderSize)
                {
                    throw new InvalidDataException("Legacy LZ4 data is invalid: the block header is truncated.");
                }

                var blockLength = ReadLe32(header);
                if (blockLength == 0)
                {
                    break;
                }

                if (blockLength > maximum)
                {
                    throw new InvalidDataException(
                        $"Legacy LZ4 data is invalid: the block length {blockLength} exceeds {maximum}.");
                }

                if (ReadExactly(input, compressed.AsSpan(0, blockLength)) != blockLength)
                {
                    throw new InvalidDataException("Legacy LZ4 data is invalid: the block data is truncated.");
                }

                var decoded = LZ4Codec.Decompress(compressed.AsSpan(0, blockLength), plain.AsSpan(0, BlockSize));
                if (decoded < 0)
                {
                    throw new InvalidDataException("Legacy LZ4 data is invalid: the block could not be decoded.");
                }

                output.Write(plain, 0, decoded);
            }
        }
        finally
        {
            ArrayPool<byte>.Shared.Return(compressed);
            ArrayPool<byte>.Shared.Return(plain);
        }
    }

    private static void CompressSequential(Stream input, Stream output, int level)
    {
        var bound = MaxCompressedBlockSize;
        var source = ArrayPool<byte>.Shared.Rent(BlockSize);
        var destination = ArrayPool<byte>.Shared.Rent(bound);
        try
        {
            while (true)
            {
                var read = ReadUpTo(input, source.AsSpan(0, BlockSize));
                if (read == 0)
                {
                    break;
                }

                var written = EncodeBlock(source.AsSpan(0, read), destination.AsSpan(0, bound), level);
                WriteHeader(output, written);
                output.Write(destination, 0, written);
            }
        }
        finally
        {
            ArrayPool<byte>.Shared.Return(source);
            ArrayPool<byte>.Shared.Return(destination);
        }
    }

    private static void CompressParallel(Stream input, Stream output, int level, int slots)
    {
        var bound = MaxCompressedBlockSize;
        var sources = new byte[slots][];
        var destinations = new byte[slots][];
        var lengths = new int[slots];
        var sizes = new int[slots];
        for (var slot = 0; slot < slots; slot++)
        {
            sources[slot] = ArrayPool<byte>.Shared.Rent(BlockSize);
            destinations[slot] = ArrayPool<byte>.Shared.Rent(bound);
        }

        try
        {
            while (true)
            {
                var staged = 0;
                while (staged < slots)
                {
                    var read = ReadUpTo(input, sources[staged].AsSpan(0, BlockSize));
                    if (read == 0)
                    {
                        break;
                    }

                    lengths[staged] = read;
                    staged++;
                }

                if (staged == 0)
                {
                    break;
                }

                if (staged == 1)
                {
                    sizes[0] = EncodeBlock(sources[0].AsSpan(0, lengths[0]), destinations[0].AsSpan(0, bound), level);
                }
                else
                {
                    Parallel.For(0, staged, new ParallelOptions { MaxDegreeOfParallelism = staged }, index =>
                    {
                        sizes[index] = EncodeBlock(
                            sources[index].AsSpan(0, lengths[index]), destinations[index].AsSpan(0, bound), level);
                    });
                }

                for (var index = 0; index < staged; index++)
                {
                    WriteHeader(output, sizes[index]);
                    output.Write(destinations[index], 0, sizes[index]);
                }
            }
        }
        finally
        {
            for (var slot = 0; slot < slots; slot++)
            {
                ArrayPool<byte>.Shared.Return(sources[slot]);
                ArrayPool<byte>.Shared.Return(destinations[slot]);
            }
        }
    }

    private static int EncodeBlock(ReadOnlySpan<byte> source, Span<byte> destination, int level)
    {
        var written = level < 2
            ? LZ4Codec.Compress(source, destination, acceleration: 1)
            : LZ4Codec.CompressHC(source, destination, Math.Clamp(level, 2, 12));
        if (written <= 0)
        {
            throw new InvalidOperationException("The LZ4 legacy block encoder rejected a block that fits the bound.");
        }

        return written;
    }

    private static void WriteMagic(Stream output)
    {
        Span<byte> magic = stackalloc byte[4];
        WriteLe32(magic, MagicNumber);
        output.Write(magic);
    }

    private static void WriteHeader(Stream output, int length)
    {
        Span<byte> header = stackalloc byte[BlockHeaderSize];
        WriteLe32(header, length);
        output.Write(header);
    }

    private static int ReadLe32(ReadOnlySpan<byte> value)
        => value[0] | (value[1] << 8) | (value[2] << 16) | (value[3] << 24);

    private static void WriteLe32(Span<byte> destination, int value)
    {
        destination[0] = (byte)value;
        destination[1] = (byte)(value >> 8);
        destination[2] = (byte)(value >> 16);
        destination[3] = (byte)(value >> 24);
    }

    private static int ReadUpTo(Stream input, Span<byte> destination)
    {
        var read = 0;
        while (read < destination.Length)
        {
            var count = input.Read(destination[read..]);
            if (count <= 0)
            {
                break;
            }

            read += count;
        }

        return read;
    }

    private static int ReadExactly(Stream input, Span<byte> destination)
        => ReadUpTo(input, destination);
}