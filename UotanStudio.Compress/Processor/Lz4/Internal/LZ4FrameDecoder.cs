using System.Buffers;
using System.Buffers.Binary;
using System.IO.Hashing;
using System.Runtime.CompilerServices;
using System.Runtime.InteropServices;
using static UotanStudio.Compress.Processor.Lz4.Internal.LZ4FrameEncoder;

namespace UotanStudio.Compress.Processor.Lz4.Internal;

/// <summary>Result of frame decoding (subset of LZ4F_errorCodes).</summary>
internal enum LZ4FrameStatus
{
    Ok = 0,
    DestinationTooSmall,
    FrameTruncated,             // input ends within a frame (LZ4F_decompress() would wait for more input)
    FrameTypeUnknown,
    HeaderVersionWrong,
    ReservedFlagSet,
    MaxBlockSizeInvalid,
    HeaderChecksumInvalid,
    BlockChecksumInvalid,
    DecompressionFailed,
    FrameSizeWrong,
    ContentChecksumInvalid,
    ContentTooLarge,            // beyond the maximum decompressed size of the caller (not an LZ4F error)
}

/// <summary>
/// One-shot decoder of LZ4 frames (lz4_Frame_format.md), with the validations of LZ4F_decompress() :
/// any sequence of LZ4 frames and skippable frames, linked or independent blocks, block and content checksums, content size.
/// The output is contiguous : linked blocks are decoded with all previous output of their frame as prefix.
/// </summary>
internal static class LZ4FrameDecoder
{
    /// <summary>Parsed frame header (LZ4F_decodeHeader()).</summary>
    internal struct Header
    {
        public int HeaderSize;
        public int BlockSizeId;
        public bool Independent;
        public bool BlockChecksum;
        public bool ContentChecksum;
        public bool HasContentSize;
        public ulong ContentSize;
        public uint DictId;
    }

    /// <summary>LZ4F_decodeHeader() : <paramref name="src"/> starts with the magic number of an LZ4 frame.</summary>
    public static LZ4FrameStatus DecodeHeader(ReadOnlySpan<byte> src, out Header header)
    {
        header = default;
        if (src.Length < HeaderSizeMin)
        {
            return LZ4FrameStatus.FrameTruncated;
        }

        if (BinaryPrimitives.ReadUInt32LittleEndian(src) != MagicNumber)
        {
            return LZ4FrameStatus.FrameTypeUnknown;
        }

        // Flags
        uint flg = src[4];
        uint version = (flg >> 6) & 3;
        header.BlockChecksum = ((flg >> 4) & 1) != 0;
        header.Independent = ((flg >> 5) & 1) != 0;
        header.HasContentSize = ((flg >> 3) & 1) != 0;
        header.ContentChecksum = ((flg >> 2) & 1) != 0;
        bool dictIdFlag = (flg & 1) != 0;
        if (((flg >> 1) & 1) != 0)
        {
            return LZ4FrameStatus.ReservedFlagSet;
        }

        if (version != 1)
        {
            return LZ4FrameStatus.HeaderVersionWrong;
        }

        // Frame Header Size
        header.HeaderSize = HeaderSizeMin + (header.HasContentSize ? 8 : 0) + (dictIdFlag ? 4 : 0);
        if (src.Length < header.HeaderSize)
        {
            return LZ4FrameStatus.FrameTruncated;
        }

        uint bd = src[5];
        header.BlockSizeId = (int)((bd >> 4) & 7);
        if (((bd >> 7) & 1) != 0)
        {
            return LZ4FrameStatus.ReservedFlagSet;
        }

        if (header.BlockSizeId < 4)
        {
            return LZ4FrameStatus.MaxBlockSizeInvalid;
        }

        if ((bd & 0x0F) != 0)
        {
            return LZ4FrameStatus.ReservedFlagSet;
        }

        // check header
        byte hc = (byte)(XxHash32.HashToUInt32(src.Slice(4, header.HeaderSize - 5), 0) >> 8);
        if (hc != src[header.HeaderSize - 1])
        {
            return LZ4FrameStatus.HeaderChecksumInvalid;
        }

        if (header.HasContentSize)
        {
            header.ContentSize = BinaryPrimitives.ReadUInt64LittleEndian(src.Slice(6));
        }

        if (dictIdFlag)
        {
            header.DictId = BinaryPrimitives.ReadUInt32LittleEndian(src.Slice(header.HeaderSize - 5));
        }

        return LZ4FrameStatus.Ok;
    }

    /// <summary>
    /// Decodes all frames of <paramref name="src"/> into <paramref name="dst"/>, each with <paramref name="dictionary"/>
    /// (empty : none) as history of its first block (linked blocks) or of each block (independent blocks).
    /// </summary>
    public static LZ4FrameStatus Decode(ReadOnlySpan<byte> src, Span<byte> dst, out int written, ReadOnlySpan<byte> dictionary = default)
    {
        var output = new SpanFrameOutput(dst);
        LZ4FrameStatus status = DecodeAll(src, ref output, dictionary);
        written = output.Written;
        return status;
    }

    internal static LZ4FrameStatus DecodeToArray(ReadOnlySpan<byte> src, int maxSize, ReadOnlySpan<byte> dictionary, out byte[] result)
    {
        var output = new ArrayFrameOutput(maxSize);
        try
        {
            LZ4FrameStatus status = DecodeAll(src, ref output, dictionary);
            result = status == LZ4FrameStatus.Ok ? output.ToArray() : [];
            return status == LZ4FrameStatus.DestinationTooSmall
                ? (output.LimitReached ? LZ4FrameStatus.ContentTooLarge : LZ4FrameStatus.FrameSizeWrong)
                : status;
        }
        finally
        {
            output.Dispose();
        }
    }

    internal static LZ4FrameStatus CheckOutputSize(ulong declaredSize, long room, int frameInputSize)
    {
        if (declaredSize > (ulong)room)
        {
            return LZ4FrameStatus.ContentTooLarge;
        }

        // Match length extensions add at most 255 bytes of output per input byte.
        // The input size includes subsequent frames, so this is a conservative bound.
        return declaredSize > 256UL * (ulong)frameInputSize ? LZ4FrameStatus.FrameSizeWrong : LZ4FrameStatus.Ok;
    }

    /// <summary>
    /// Decodes all frames of <paramref name="src"/> into <paramref name="dst"/>, at most <paramref name="maxSize"/> bytes
    /// (<see cref="LZ4FrameStatus.ContentTooLarge"/> beyond). Never returns <see cref="LZ4FrameStatus.DestinationTooSmall"/> :
    /// the writer grows as needed. On error, the data of the frames (and of the blocks of unknown-size frames) decoded
    /// before it is committed already.
    /// </summary>
    public static LZ4FrameStatus Decode(ReadOnlySpan<byte> src, IBufferWriter<byte> dst, long maxSize, out long written,
        ReadOnlySpan<byte> dictionary = default)
    {
        var output = new BufferWriterFrameOutput(dst, maxSize);
        try
        {
            LZ4FrameStatus status = DecodeAll(src, ref output, dictionary);
            written = output.Written;
            if (status == LZ4FrameStatus.DestinationTooSmall)
            {
                // a block doesn't fit : beyond the limit, or (frames of known size, decoded into a span of exactly their
                // content size) beyond the content size
                status = output.LimitReached ? LZ4FrameStatus.ContentTooLarge : LZ4FrameStatus.FrameSizeWrong;
            }

            return status;
        }
        finally
        {
            output.Dispose();
        }
    }

    /// <summary>
    /// Finds the end of the frame (or skippable frame) at the start of <paramref name="buffer"/>, from its headers, without
    /// decoding : <paramref name="complete"/> if buffer holds all of it (<paramref name="length"/> bytes) ; otherwise,
    /// <paramref name="length"/> is the smallest size it can still have. <paramref name="position"/> : 0 for a new frame,
    /// then where the walk stopped (the next block header), to resume from there once more input is buffered.
    /// </summary>
    [SkipLocalsInit]
    public static LZ4FrameStatus FindFrameEnd(in ReadOnlySequence<byte> buffer, ref long position, out long length, out bool complete)
    {
        Span<byte> bytes = stackalloc byte[HeaderSizeMax];
        long available = buffer.Length;
        complete = false;
        length = 4;
        if (available < 4)
        {
            return LZ4FrameStatus.Ok;
        }

        buffer.Slice(0, 4).CopyTo(bytes);
        uint magic = BinaryPrimitives.ReadUInt32LittleEndian(bytes);
        if ((magic & 0xFFFFFFF0U) == MagicSkippableStart)
        {
            length = 8;
            if (available >= 8)
            {
                buffer.Slice(4, 4).CopyTo(bytes);
                length = 8L + BinaryPrimitives.ReadUInt32LittleEndian(bytes);
                complete = available >= length;
            }

            return LZ4FrameStatus.Ok;
        }

        if (magic != MagicNumber)
        {
            return LZ4FrameStatus.FrameTypeUnknown;
        }

        length = HeaderSizeMin;
        if (available < HeaderSizeMin)
        {
            return LZ4FrameStatus.Ok;
        }

        buffer.Slice(4, 1).CopyTo(bytes.Slice(4));
        int headerSize = HeaderSizeMin + (((bytes[4] >> 3) & 1) != 0 ? 8 : 0) + ((bytes[4] & 1) != 0 ? 4 : 0);
        length = headerSize;
        if (available < headerSize)
        {
            return LZ4FrameStatus.Ok;
        }

        buffer.Slice(0, headerSize).CopyTo(bytes);
        LZ4FrameStatus status = DecodeHeader(bytes.Slice(0, headerSize), out Header header);
        if (status != LZ4FrameStatus.Ok)
        {
            return status;
        }

        int maxBlockSize = GetBlockSize(header.BlockSizeId);
        int crcSize = header.BlockChecksum ? BlockChecksumSize : 0;
        long pos = Math.Max(position, headerSize);
        while (true)
        {
            length = pos + BlockHeaderSize;
            if (available < length)
            {
                position = pos;
                return LZ4FrameStatus.Ok;
            }

            buffer.Slice(pos, BlockHeaderSize).CopyTo(bytes);
            uint blockHeader = BinaryPrimitives.ReadUInt32LittleEndian(bytes);
            if (blockHeader == 0)
            {
                position = pos;
                length = pos + BlockHeaderSize + (header.ContentChecksum ? 4 : 0);   // endMark, content checksum
                complete = available >= length;
                return LZ4FrameStatus.Ok;
            }

            int blockSize = (int)(blockHeader & 0x7FFFFFFFU);
            if (blockSize > maxBlockSize)
            {
                return LZ4FrameStatus.MaxBlockSizeInvalid;
            }

            pos += BlockHeaderSize + blockSize + crcSize;
        }
    }

    private static LZ4FrameStatus DecodeAll<TOutput>(ReadOnlySpan<byte> src, ref TOutput output, ReadOnlySpan<byte> dictionary)
        where TOutput : IFrameOutput, allows ref struct
    {
        int ip = 0;
        LZ4FrameStatus status = LZ4FrameStatus.Ok;
        while (ip < src.Length && status == LZ4FrameStatus.Ok)
        {
            status = DecodeFrame(src.Slice(ip), ref output, dictionary, out int consumed);
            ip += consumed;
        }

        return status;
    }

    /// <summary>Decodes one frame (or skips one skippable frame) at the start of <paramref name="src"/>, into <paramref name="output"/>.</summary>
    private static LZ4FrameStatus DecodeFrame<TOutput>(ReadOnlySpan<byte> src, ref TOutput output, ReadOnlySpan<byte> dictionary,
        out int consumed)
        where TOutput : IFrameOutput, allows ref struct
    {
        consumed = 0;
        if (src.Length < 4)
        {
            return LZ4FrameStatus.FrameTruncated;
        }

        // special case : skippable frames
        if ((BinaryPrimitives.ReadUInt32LittleEndian(src) & 0xFFFFFFF0U) == MagicSkippableStart)
        {
            if (src.Length < 8)
            {
                return LZ4FrameStatus.FrameTruncated;
            }

            uint frameSize = BinaryPrimitives.ReadUInt32LittleEndian(src.Slice(4));
            if ((ulong)(src.Length - 8) < frameSize)
            {
                return LZ4FrameStatus.FrameTruncated;
            }

            consumed = 8 + (int)frameSize;
            return LZ4FrameStatus.Ok;
        }

        LZ4FrameStatus status = DecodeHeader(src, out Header header);
        if (status != LZ4FrameStatus.Ok)
        {
            return status;
        }

        int maxBlockSize = GetBlockSize(header.BlockSizeId);
        int crcSize = header.BlockChecksum ? BlockChecksumSize : 0;
        bool checkSize = header.ContentSize != 0;   // 0 : unknown size, as native
        ulong remaining = header.ContentSize;
        int ip = header.HeaderSize;
        status = output.BeginFrame(in header, maxBlockSize, src.Length);
        if (status != LZ4FrameStatus.Ok)
        {
            return status;
        }

        while (true)
        {
            if (src.Length - ip < BlockHeaderSize)
            {
                return LZ4FrameStatus.FrameTruncated;
            }

            uint blockHeader = BinaryPrimitives.ReadUInt32LittleEndian(src.Slice(ip));
            ip += BlockHeaderSize;
            if (blockHeader == 0)
            {
                break;   // endMark
            }

            int blockSize = (int)(blockHeader & 0x7FFFFFFFU);
            if (blockSize > maxBlockSize)
            {
                return LZ4FrameStatus.MaxBlockSizeInvalid;
            }

            if (src.Length - ip < blockSize + crcSize)
            {
                return LZ4FrameStatus.FrameTruncated;
            }

            ReadOnlySpan<byte> block = src.Slice(ip, blockSize);
            if (header.BlockChecksum
                && XxHash32.HashToUInt32(block, 0) != BinaryPrimitives.ReadUInt32LittleEndian(src.Slice(ip + blockSize)))
            {
                return LZ4FrameStatus.BlockChecksumInvalid;
            }

            int decoded;
            Span<byte> target = output.GetBlockTarget(out int prefixSize);
            if ((blockHeader & BlockUncompressedFlag) != 0)
            {
                if (checkSize && (ulong)blockSize > remaining)
                {
                    return LZ4FrameStatus.FrameSizeWrong;
                }

                if (target.Length < blockSize)
                {
                    return LZ4FrameStatus.DestinationTooSmall;
                }

                block.CopyTo(target);
                decoded = blockSize;
            }
            else
            {
                // an empty target gives a reference to its end (dst[dst.Length] : nothing is written there)
                int capacity = Math.Min(maxBlockSize, target.Length);
                // the dictionary precedes the frame's history (prefix) : independent blocks have none, only the dictionary
                decoded = LZ4Decoder.DecompressSafe(ref MemoryMarshal.GetReference(block),
                    ref MemoryMarshal.GetReference(target), blockSize, capacity, prefixSize, dictionary);
                if (decoded < 0)
                {
                    // output full with input left : the block would decode beyond dst, unless dst can hold a whole block
                    return decoded == -2 && capacity < maxBlockSize
                        ? LZ4FrameStatus.DestinationTooSmall
                        : LZ4FrameStatus.DecompressionFailed;
                }

                if (checkSize && (ulong)decoded > remaining)
                {
                    return LZ4FrameStatus.FrameSizeWrong;
                }
            }

            if (checkSize)
            {
                remaining -= (ulong)decoded;
            }

            output.Commit(decoded);
            ip += blockSize + crcSize;
        }

        // suffix
        if (remaining != 0)
        {
            return LZ4FrameStatus.FrameSizeWrong;
        }

        if (header.ContentChecksum)
        {
            if (src.Length - ip < 4)
            {
                return LZ4FrameStatus.FrameTruncated;
            }

            if (BinaryPrimitives.ReadUInt32LittleEndian(src.Slice(ip)) != output.ContentChecksum())
            {
                return LZ4FrameStatus.ContentChecksumInvalid;
            }

            ip += 4;
        }

        output.EndFrame();
        consumed = ip;
        return LZ4FrameStatus.Ok;
    }
}