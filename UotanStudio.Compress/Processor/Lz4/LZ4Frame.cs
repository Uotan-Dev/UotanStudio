using System.Buffers;
using System.Diagnostics.CodeAnalysis;
using UotanStudio.Compress.Processor.Lz4.Internal;

namespace UotanStudio.Compress.Processor.Lz4;

/// <summary>
/// LZ4 frame format (lz4_Frame_format.md), the format of .lz4 files. A frame is deterministic for the same input and options.
/// </summary>
public static class LZ4Frame
{
    /// <summary>
    /// Maximum size of a frame compressed from <paramref name="sourceSize"/> bytes with <paramref name="options"/>
    /// (LZ4F_compressFrameBound()) : <see cref="Compress(ReadOnlySpan{byte}, Span{byte}, LZ4FrameOptions?)"/> succeeds
    /// with a destination of at least this size.
    /// </summary>
    public static int MaxCompressedSize(int sourceSize, LZ4FrameOptions? options = null)
    {
        options = Validate(options);
        ArgumentOutOfRangeException.ThrowIfNegative(sourceSize);
        ArgumentOutOfRangeException.ThrowIfGreaterThan(sourceSize, LZ4Codec.MaxInputSize);
        return checked((int)LZ4FrameEncoder.CompressFrameBound(sourceSize, options));
    }

    /// <summary>Compresses <paramref name="source"/> into a single LZ4 frame (LZ4F_compressFrame()).</summary>
    /// <returns>Size of the frame written into destination, or 0 if it doesn't fit.</returns>
    /// <exception cref="ArgumentException">Invalid options, or source larger than <see cref="LZ4Codec.MaxInputSize"/>.</exception>
    public static int Compress(ReadOnlySpan<byte> source, Span<byte> destination, LZ4FrameOptions? options = null)
    {
        options = Validate(options);
        ArgumentOutOfRangeException.ThrowIfGreaterThan(source.Length, LZ4Codec.MaxInputSize, nameof(source));
        return LZ4FrameEncoder.CompressFrame(source, destination, options);
    }

    /// <summary>
    /// Compresses <paramref name="source"/> into a single LZ4 frame appended to <paramref name="destination"/>,
    /// the same frame as <see cref="Compress(ReadOnlySpan{byte}, Span{byte}, LZ4FrameOptions?)"/>.
    /// The frame is written block by block : the writer is asked for at most a block size (plus 8 bytes) at a time.
    /// </summary>
    /// <returns>Size of the frame written.</returns>
    /// <exception cref="ArgumentException">Invalid options, or source larger than <see cref="LZ4Codec.MaxInputSize"/>.</exception>
    public static int Compress(ReadOnlySpan<byte> source, IBufferWriter<byte> destination, LZ4FrameOptions? options = null)
    {
        ArgumentNullException.ThrowIfNull(destination);
        options = Validate(options);
        ArgumentOutOfRangeException.ThrowIfGreaterThan(source.Length, LZ4Codec.MaxInputSize, nameof(source));
        return LZ4FrameEncoder.CompressFrame(source, destination, options);
    }

    /// <summary>Compresses <paramref name="source"/> into a new array holding a single LZ4 frame.</summary>
    public static byte[] Compress(ReadOnlySpan<byte> source, LZ4FrameOptions? options = null)
    {
        byte[] buffer = GC.AllocateUninitializedArray<byte>(MaxCompressedSize(source.Length, options));
        int size = Compress(source, buffer, options);
        return buffer.AsSpan(0, size).ToArray();
    }

    /// <summary>
    /// Decompresses all frames of <paramref name="source"/> (LZ4 frames and skippable frames, concatenated).
    /// </summary>
    /// <param name="bytesWritten">Number of bytes decompressed into destination.</param>
    /// <returns>false if destination is too small.</returns>
    /// <exception cref="InvalidDataException">The input is not valid LZ4 frames (truncated, corrupted, checksum mismatch...).</exception>
    public static bool TryDecompress(ReadOnlySpan<byte> source, Span<byte> destination, out int bytesWritten) =>
        TryDecompress(source, destination, null, out bytesWritten);

    /// <summary>
    /// Decompresses all frames of <paramref name="source"/>, compressed with <paramref name="dictionary"/>
    /// (LZ4F_decompress_usingDict()) : each frame uses it.
    /// </summary>
    /// <inheritdoc cref="TryDecompress(ReadOnlySpan{byte}, Span{byte}, out int)"/>
    public static bool TryDecompress(ReadOnlySpan<byte> source, Span<byte> destination, LZ4Dictionary? dictionary, out int bytesWritten)
    {
        LZ4FrameStatus status = LZ4FrameDecoder.Decode(source, destination, out bytesWritten, DictionarySpan(dictionary));
        if (status == LZ4FrameStatus.DestinationTooSmall)
        {
            return false;
        }

        ThrowIfError(status);
        return true;
    }

    /// <summary>Decompresses all frames of <paramref name="source"/> into <paramref name="destination"/>.</summary>
    /// <param name="dictionary">The dictionary the frames were compressed with, if any.</param>
    /// <returns>Number of bytes decompressed into destination.</returns>
    /// <exception cref="ArgumentException">destination is too small.</exception>
    /// <exception cref="InvalidDataException">The input is not valid LZ4 frames.</exception>
    public static int Decompress(ReadOnlySpan<byte> source, Span<byte> destination, LZ4Dictionary? dictionary = null)
    {
        if (!TryDecompress(source, destination, dictionary, out int bytesWritten))
        {
            throw new ArgumentException("Destination is too small for the decompressed content.", nameof(destination));
        }

        return bytesWritten;
    }

    /// <summary>
    /// Decompresses all frames of <paramref name="source"/>, appending the content to <paramref name="destination"/>.
    /// A frame with a content size in its header is decoded in place into one span of that size, committed once the frame
    /// is checked. Other frames are committed block by block : the writer is asked for at most a block size at a time,
    /// and linked blocks go through a pooled buffer holding their 64 KB history.
    /// </summary>
    /// <param name="maxDecompressedSize">Limit of the content appended (decompression bomb guard) : a frame whose header
    /// declares more is refused before anything is decoded or requested from the writer ; otherwise, decoding stops at the
    /// limit.</param>
    /// <param name="dictionary">The dictionary the frames were compressed with, if any.</param>
    /// <returns>Number of bytes appended to destination.</returns>
    /// <exception cref="InvalidDataException">The input is not valid LZ4 frames, or its content is larger than
    /// <paramref name="maxDecompressedSize"/>. The content decoded before the error (previous frames, previous blocks of a
    /// frame without content size) has been appended to destination already.</exception>
    public static long Decompress(ReadOnlySpan<byte> source, IBufferWriter<byte> destination, long maxDecompressedSize = long.MaxValue,
        LZ4Dictionary? dictionary = null)
    {
        ArgumentNullException.ThrowIfNull(destination);
        ArgumentOutOfRangeException.ThrowIfNegative(maxDecompressedSize);
        ThrowIfError(LZ4FrameDecoder.Decode(source, destination, maxDecompressedSize, out long written, DictionarySpan(dictionary)));
        return written;
    }

    /// <summary>
    /// <see cref="Decompress(ReadOnlySpan{byte}, IBufferWriter{byte}, long, LZ4Dictionary?)"/> of frames held by a sequence.
    /// A sequence of several segments is decoded by an <see cref="LZ4FrameDecompressor"/>, segment by segment : blocks
    /// spanning segments are gathered, others decoded in place, and frames are committed block by block.
    /// </summary>
    public static long Decompress(in ReadOnlySequence<byte> source, IBufferWriter<byte> destination, long maxDecompressedSize = long.MaxValue,
        LZ4Dictionary? dictionary = null)
    {
        if (source.IsSingleSegment)
        {
            return Decompress(source.FirstSpan, destination, maxDecompressedSize, dictionary);
        }

        ArgumentNullException.ThrowIfNull(destination);
        using var decompressor = new LZ4FrameDecompressor(dictionary, maxDecompressedSize);
        long total = 0;
        foreach (ReadOnlyMemory<byte> segment in source)
        {
            total += decompressor.Decompress(segment.Span, destination);
        }

        if (decompressor.FrameInProgress)
        {
            throw Error(LZ4FrameStatus.FrameTruncated);
        }

        return total;
    }

    /// <summary>
    /// Compresses the content of <paramref name="source"/> into a single LZ4 frame appended to <paramref name="destination"/> :
    /// the same frame as <see cref="Compress(ReadOnlySpan{byte}, Span{byte}, LZ4FrameOptions?)"/> of the whole content,
    /// whatever the segments (compressed through an <see cref="LZ4FrameCompressor"/> when there are several).
    /// </summary>
    /// <returns>Size of the frame written.</returns>
    /// <exception cref="ArgumentException">Invalid options.</exception>
    public static long Compress(in ReadOnlySequence<byte> source, IBufferWriter<byte> destination, LZ4FrameOptions? options = null)
    {
        ArgumentNullException.ThrowIfNull(destination);
        if (source.IsSingleSegment && source.Length <= LZ4Codec.MaxInputSize)
        {
            return Compress(source.FirstSpan, destination, options);
        }

        options = Validate(options);
        using var compressor = new LZ4FrameCompressor(options, options.ContentSize ? source.Length : -1);
        long total = 0;
        foreach (ReadOnlyMemory<byte> segment in source)
        {
            total += compressor.Compress(segment.Span, destination, isFinalBlock: false);
        }

        return total + compressor.Compress([], destination, isFinalBlock: true);
    }

    /// <summary>
    /// Finds the end of the frame at the start of <paramref name="buffer"/>, from its headers (no decoding, no checksum
    /// verification) : for framing protocols, which need to know when a whole frame has been received.
    /// A skippable frame counts as a frame.
    /// </summary>
    /// <param name="position">0 for a new frame. Kept between calls on the same frame (buffer grown at its end), it lets
    /// the walk resume where it stopped : finding the end of a frame then costs one walk of its block headers in total.</param>
    /// <param name="length">If complete : the frame size. Otherwise : the smallest size the frame can still have.</param>
    /// <returns>true if buffer holds the whole frame.</returns>
    /// <exception cref="InvalidDataException">Not an LZ4 frame, or an invalid header or block size.</exception>
    public static bool TryFindFrameEnd(in ReadOnlySequence<byte> buffer, ref long position, out long length)
    {
        ArgumentOutOfRangeException.ThrowIfNegative(position);
        ThrowIfError(LZ4FrameDecoder.FindFrameEnd(in buffer, ref position, out length, out bool complete));
        return complete;
    }

    /// <inheritdoc cref="TryFindFrameEnd(in ReadOnlySequence{byte}, ref long, out long)"/>
    public static bool TryFindFrameEnd(in ReadOnlySequence<byte> buffer, out long length)
    {
        long position = 0;
        return TryFindFrameEnd(in buffer, ref position, out length);
    }

    /// <summary>
    /// Decompresses all frames of <paramref name="source"/> into a new array.
    /// </summary>
    /// <exception cref="InvalidDataException">The input is not valid LZ4 frames.</exception>
    public static byte[] Decompress(ReadOnlySpan<byte> source, LZ4Dictionary? dictionary = null) =>
        Decompress(source, Array.MaxLength, dictionary);

    /// <summary>Decompresses all frames of <paramref name="source"/> into a new array with a size limit.</summary>
    /// <param name="maxDecompressedSize">Maximum total output size in bytes, across all frames.</param>
    /// <exception cref="ArgumentOutOfRangeException"><paramref name="maxDecompressedSize"/> is negative.</exception>
    /// <exception cref="InvalidDataException">The input is invalid or its output exceeds the limit or array size.</exception>
    public static byte[] Decompress(ReadOnlySpan<byte> source, int maxDecompressedSize, LZ4Dictionary? dictionary = null)
    {
        ArgumentOutOfRangeException.ThrowIfNegative(maxDecompressedSize);
        int limit = Math.Min(maxDecompressedSize, Array.MaxLength);
        ThrowIfError(LZ4FrameDecoder.DecodeToArray(source, limit, DictionarySpan(dictionary), out byte[] result));
        return result;
    }

    /// <summary>Reads the header of the LZ4 frame at the start of <paramref name="source"/> (LZ4F_getFrameInfo()).</summary>
    /// <exception cref="InvalidDataException">source doesn't start with a valid LZ4 frame header.</exception>
    public static LZ4FrameInfo GetFrameInfo(ReadOnlySpan<byte> source)
    {
        ThrowIfError(LZ4FrameDecoder.DecodeHeader(source, out LZ4FrameDecoder.Header header));
        return ToInfo(in header);
    }

    /// <summary>
    /// <see cref="GetFrameInfo"/> without exception : false if <paramref name="source"/> doesn't start with a valid
    /// LZ4 frame header (or a whole one), as for a skippable frame or other data.
    /// </summary>
    public static bool TryGetFrameInfo(ReadOnlySpan<byte> source, [NotNullWhen(true)] out LZ4FrameInfo? info)
    {
        if (LZ4FrameDecoder.DecodeHeader(source, out LZ4FrameDecoder.Header header) != LZ4FrameStatus.Ok)
        {
            info = null;
            return false;
        }

        info = ToInfo(in header);
        return true;
    }

    internal static LZ4FrameInfo ToInfo(in LZ4FrameDecoder.Header header) =>
        new(
            header.HeaderSize,
            (LZ4FrameBlockSize)header.BlockSizeId,
            header.Independent,
            header.ContentChecksum,
            header.BlockChecksum,
            header.HasContentSize ? header.ContentSize : null,
            header.DictId);

    private static LZ4FrameOptions Validate(LZ4FrameOptions? options)
    {
        options ??= LZ4FrameOptions.Default;
        if (!LZ4FrameEncoder.IsValidBlockSizeId((int)options.BlockSize))
        {
            throw new ArgumentException($"Invalid block size {options.BlockSize}.", nameof(options));
        }

        return options;
    }

    private static ReadOnlySpan<byte> DictionarySpan(LZ4Dictionary? dictionary) => dictionary is null ? default : dictionary.Span;

    private static void ThrowIfError(LZ4FrameStatus status)
    {
        if (status != LZ4FrameStatus.Ok)
        {
            throw Error(status);
        }
    }

    /// <summary>The exception of a failed decoding.</summary>
    internal static InvalidDataException Error(LZ4FrameStatus status)
    {
        string message = status switch
        {
            LZ4FrameStatus.FrameTruncated => "The LZ4 frame is truncated.",
            LZ4FrameStatus.FrameTypeUnknown => "Unknown frame type : not an LZ4 frame.",
            LZ4FrameStatus.HeaderVersionWrong => "Unsupported LZ4 frame version.",
            LZ4FrameStatus.ReservedFlagSet => "Reserved flag set in the LZ4 frame header.",
            LZ4FrameStatus.MaxBlockSizeInvalid => "Invalid block size in the LZ4 frame.",
            LZ4FrameStatus.HeaderChecksumInvalid => "LZ4 frame header checksum mismatch.",
            LZ4FrameStatus.BlockChecksumInvalid => "LZ4 frame block checksum mismatch.",
            LZ4FrameStatus.DecompressionFailed => "Corrupted LZ4 block.",
            LZ4FrameStatus.FrameSizeWrong => "The decompressed size doesn't match the LZ4 frame content size.",
            LZ4FrameStatus.ContentChecksumInvalid => "LZ4 frame content checksum mismatch.",
            LZ4FrameStatus.ContentTooLarge => "The LZ4 content is larger than the maximum decompressed size.",
            _ => "Invalid LZ4 frame.",
        };
        return new InvalidDataException(message);
    }
}