using System.Buffers;
using System.Buffers.Binary;
using System.Runtime.InteropServices;
using UotanStudio.Compress.Processor.Lz4.Internal;
using UotanStudio.Hash.Xxh32;
using static UotanStudio.Compress.Processor.Lz4.Internal.LZ4FrameEncoder;

namespace UotanStudio.Compress.Processor.Lz4;

/// <summary>
/// Decompresses LZ4 frames read from an underlying stream : all frames until its end (concatenated frames,
/// skippable frames skipped), with the validations of <see cref="LZ4Frame.Decompress(ReadOnlySpan{byte}, LZ4Dictionary?)"/>.
/// Linked blocks use a sliding history buffer. Independent uncompressed blocks can be read straight into the caller's
/// buffer. Internal buffers come from <see cref="System.Buffers.ArrayPool{T}.Shared"/> and are returned on dispose.
/// </summary>
/// <remarks>
/// Invalid input throws <see cref="InvalidDataException"/> when reached, after any data returned by earlier reads.
/// A failure while decoding or an interruption of an underlying read leaves the decoder unusable. Dispose it before reusing the input.
/// </remarks>
public sealed class LZ4FrameDecoderStream : Stream
{
    private const int HistorySize = 64 * 1024;
    private const int EndOfInput = -1;

    private readonly Stream _input;
    private readonly bool _leaveOpen;
    private bool _disposed;
    private bool _endOfInput;
    private bool _failed;

    // current frame
    private bool _inFrame;
    private LZ4FrameDecoder.Header _header;
    private int _maxBlockSize;
    private ulong _remaining;          // content size not decoded yet (frames with a content size)
    private Xxh32Accumulator? _contentHash;

    // compressed block, and decoded data : _output[0.._readPos) history of linked blocks, [_readPos.._outputEnd) not read yet
    private byte[] _block = [];
    private byte[] _output = [];
    private int _readPos;
    private int _outputEnd;
    private readonly byte[] _small = new byte[LZ4FrameEncoder.HeaderSizeMax];

    private readonly LZ4Dictionary? _dictionary;

    /// <summary>Creates a stream decompressing the frames of <paramref name="input"/>.</summary>
    /// <param name="input">Stream holding LZ4 frames.</param>
    /// <param name="leaveOpen">true to leave <paramref name="input"/> open once this stream is disposed.</param>
    /// <param name="dictionary">The dictionary the frames were compressed with, if any (each frame uses it).</param>
    public LZ4FrameDecoderStream(Stream input, bool leaveOpen = false, LZ4Dictionary? dictionary = null)
    {
        _dictionary = dictionary;
        ArgumentNullException.ThrowIfNull(input);
        if (!input.CanRead)
        {
            throw new ArgumentException("The input stream must be readable.", nameof(input));
        }

        _input = input;
        _leaveOpen = leaveOpen;
    }

    public override bool CanRead => !_disposed && !_failed;

    public override bool CanSeek => false;

    public override bool CanWrite => false;

    public override long Length => throw new NotSupportedException();

    public override long Position
    {
        get => throw new NotSupportedException();
        set => throw new NotSupportedException();
    }

    public override void Flush()
    {
    }

    public override long Seek(long offset, SeekOrigin origin) => throw new NotSupportedException();

    public override void SetLength(long value) => throw new NotSupportedException();

    public override void Write(byte[] buffer, int offset, int count) => throw new NotSupportedException();

    public override int Read(byte[] buffer, int offset, int count)
    {
        ValidateBufferArguments(buffer, offset, count);
        return Read(buffer.AsSpan(offset, count));
    }

    public override int Read(Span<byte> buffer)
    {
        CheckReadable();
        if (buffer.IsEmpty)
        {
            return 0;
        }

        try
        {
            var reader = new SyncReader(_input);
            while (_readPos == _outputEnd)
            {
                int directSize = DecodeNext(reader, buffer.Length).GetAwaiter().GetResult();
                if (directSize == EndOfInput)
                {
                    return 0;
                }

                if (directSize > 0)
                {
                    ReadIndependentBlock(buffer.Slice(0, directSize), reader);
                    return directSize;
                }
            }
        }
        catch
        {
            _failed = true;
            throw;
        }

        return CopyOut(buffer);
    }

    public override int ReadByte()
    {
        Span<byte> one = stackalloc byte[1];
        return Read(one) == 1 ? one[0] : -1;
    }

    public override Task<int> ReadAsync(byte[] buffer, int offset, int count, CancellationToken cancellationToken)
    {
        ValidateBufferArguments(buffer, offset, count);
        return ReadAsync(buffer.AsMemory(offset, count), cancellationToken).AsTask();
    }

    public override async ValueTask<int> ReadAsync(Memory<byte> buffer, CancellationToken cancellationToken = default)
    {
        CheckReadable();
        cancellationToken.ThrowIfCancellationRequested();
        if (buffer.IsEmpty)
        {
            return 0;
        }

        try
        {
            var reader = new AsyncReader(_input, cancellationToken);
            while (_readPos == _outputEnd)
            {
                int directSize = await DecodeNext(reader, buffer.Length).ConfigureAwait(false);
                if (directSize == EndOfInput)
                {
                    return 0;
                }

                if (directSize > 0)
                {
                    await ReadIndependentBlockAsync(buffer.Slice(0, directSize), reader).ConfigureAwait(false);
                    return directSize;
                }
            }
        }
        catch
        {
            _failed = true;
            throw;
        }

        return CopyOut(buffer.Span);
    }

    private void CheckReadable()
    {
        ObjectDisposedException.ThrowIf(_disposed, this);
        if (_failed)
        {
            throw new InvalidOperationException("Decoding failed. Dispose the LZ4 decoder stream.");
        }
    }

    protected override void Dispose(bool disposing)
    {
        if (!_disposed && disposing)
        {
            _disposed = true;
            ReturnBuffers();
            if (!_leaveOpen)
            {
                _input.Dispose();
            }
        }

        base.Dispose(disposing);
    }

    public override async ValueTask DisposeAsync()
    {
        if (!_disposed)
        {
            _disposed = true;
            ReturnBuffers();
            if (!_leaveOpen)
            {
                await _input.DisposeAsync().ConfigureAwait(false);
            }
        }

        GC.SuppressFinalize(this);
    }

    /// <summary>Replaces <paramref name="buffer"/> by a pooled one of at least <paramref name="size"/> bytes (content not kept).</summary>
    private static void Rent(ref byte[] buffer, int size)
    {
        byte[] replacement = ArrayPool<byte>.Shared.Rent(size);
        if (buffer.Length > 0)
        {
            ArrayPool<byte>.Shared.Return(buffer);
        }

        buffer = replacement;
    }

    /// <summary>Gives the buffers back to the pool.</summary>
    private void ReturnBuffers()
    {
        if (_block.Length > 0)
        {
            ArrayPool<byte>.Shared.Return(_block);
            _block = [];
        }

        if (_output.Length > 0)
        {
            ArrayPool<byte>.Shared.Return(_output);
            _output = [];
        }

        _readPos = 0;
        _outputEnd = 0;
    }

    private int CopyOut(Span<byte> buffer)
    {
        int n = Math.Min(buffer.Length, _outputEnd - _readPos);
        _output.AsSpan(_readPos, n).CopyTo(buffer);
        _readPos += n;
        return n;
    }

    // ------------------------------------------------------------------ input

    /// <summary>Reads exactly buffer.Length bytes, sync or async : returns the number of bytes read (less at end of input).</summary>
    private interface IReader
    {
        ValueTask<int> ReadAtLeast(Memory<byte> buffer);
    }

    private readonly struct SyncReader(Stream input) : IReader
    {
        public ValueTask<int> ReadAtLeast(Memory<byte> buffer) =>
            ValueTask.FromResult(input.ReadAtLeast(buffer.Span, buffer.Length, throwOnEndOfStream: false));
    }

    private readonly struct AsyncReader(Stream input, CancellationToken cancellationToken) : IReader
    {
        public ValueTask<int> ReadAtLeast(Memory<byte> buffer) =>
            input.ReadAtLeastAsync(buffer, buffer.Length, throwOnEndOfStream: false, cancellationToken);
    }

    /// <summary>Reads exactly buffer.Length bytes : end of input within a frame is an error.</summary>
    private static async ValueTask ReadExactly<TReader>(TReader reader, Memory<byte> buffer)
        where TReader : IReader
    {
        if (await reader.ReadAtLeast(buffer).ConfigureAwait(false) < buffer.Length)
        {
            throw Truncated();
        }
    }

    private void ReadIndependentBlock(Span<byte> block, SyncReader reader)
    {
        if (_input.ReadAtLeast(block, block.Length, throwOnEndOfStream: false) < block.Length)
        {
            throw Truncated();
        }

        if (_header.BlockChecksum)
        {
            ReadExactly(reader, _small.AsMemory(0, BlockChecksumSize)).GetAwaiter().GetResult();
            CheckBlockChecksum(block, _small);
        }

        AccountBlock(block);
    }

    private async ValueTask ReadIndependentBlockAsync(Memory<byte> block, AsyncReader reader)
    {
        await ReadExactly(reader, block).ConfigureAwait(false);
        if (_header.BlockChecksum)
        {
            await ReadExactly(reader, _small.AsMemory(0, BlockChecksumSize)).ConfigureAwait(false);
            CheckBlockChecksum(block.Span, _small);
        }

        AccountBlock(block.Span);
    }

    // ------------------------------------------------------------------ decoding

    /// <summary>
    /// Decodes the next element into internal buffers. Returns the size of an independent uncompressed block
    /// that the caller can read directly, zero if this method handled the element, or EndOfInput.
    /// </summary>
    private async ValueTask<int> DecodeNext<TReader>(TReader reader, int directCapacity)
        where TReader : IReader
    {
        if (_endOfInput)
        {
            return EndOfInput;
        }

        if (!_inFrame)
        {
            // magic number, or end of input
            int n = await reader.ReadAtLeast(_small.AsMemory(0, 4)).ConfigureAwait(false);
            if (n == 0)
            {
                _endOfInput = true;
                return EndOfInput;
            }

            if (n < 4)
            {
                throw Truncated();
            }

            uint magic = BinaryPrimitives.ReadUInt32LittleEndian(_small);
            if ((magic & 0xFFFFFFF0U) == MagicSkippableStart)
            {
                await ReadExactly(reader, _small.AsMemory(4, 4)).ConfigureAwait(false);
                await Skip(reader, BinaryPrimitives.ReadUInt32LittleEndian(_small.AsSpan(4))).ConfigureAwait(false);
                return 0;
            }

            await ReadExactly(reader, _small.AsMemory(4, HeaderSizeMin - 4)).ConfigureAwait(false);
            int headerSize = HeaderSizeMin + (((_small[4] >> 3) & 1) != 0 ? 8 : 0) + ((_small[4] & 1) != 0 ? 4 : 0);
            if (headerSize > HeaderSizeMin)
            {
                await ReadExactly(reader, _small.AsMemory(HeaderSizeMin, headerSize - HeaderSizeMin)).ConfigureAwait(false);
            }

            Check(LZ4FrameDecoder.DecodeHeader(_small.AsSpan(0, headerSize), out _header));
            StartFrame();
        }

        // block header
        await ReadExactly(reader, _small.AsMemory(0, BlockHeaderSize)).ConfigureAwait(false);
        uint blockHeader = BinaryPrimitives.ReadUInt32LittleEndian(_small);
        if (blockHeader == 0)
        {
            await EndFrame(reader).ConfigureAwait(false);
            return 0;
        }

        int blockSize = (int)(blockHeader & 0x7FFFFFFFU);
        if (blockSize > _maxBlockSize)
        {
            throw new InvalidDataException("Invalid block size in the LZ4 frame.");
        }

        bool uncompressed = (blockHeader & BlockUncompressedFlag) != 0;
        if (uncompressed && _header.ContentSize != 0 && (ulong)blockSize > _remaining)
        {
            throw FrameSizeWrong();
        }

        if (uncompressed && _header.Independent && blockSize > 0 && blockSize <= directCapacity)
        {
            return blockSize;
        }

        int pos = PrepareOutput(uncompressed ? blockSize : _maxBlockSize);
        int decoded;
        if (uncompressed)
        {
            await ReadExactly(reader, _output.AsMemory(pos, blockSize)).ConfigureAwait(false);
            if (_header.BlockChecksum)
            {
                await ReadExactly(reader, _small.AsMemory(0, BlockChecksumSize)).ConfigureAwait(false);
                CheckBlockChecksum(_output.AsSpan(pos, blockSize), _small);
            }

            decoded = blockSize;
        }
        else
        {
            int crcSize = _header.BlockChecksum ? BlockChecksumSize : 0;
            if (_block.Length < blockSize + crcSize)
            {
                Rent(ref _block, _maxBlockSize + crcSize);
            }

            await ReadExactly(reader, _block.AsMemory(0, blockSize + crcSize)).ConfigureAwait(false);
            decoded = DecodeBlock(blockSize, pos);
        }

        EndBlock(pos, decoded);
        return 0;
    }

    private async ValueTask Skip<TReader>(TReader reader, uint size)
        where TReader : IReader
    {
        if (_block.Length == 0)
        {
            _block = ArrayPool<byte>.Shared.Rent(4096);   // before the first frame : a small buffer, replaced by StartFrame()
        }

        byte[] buffer = _block;
        while (size > 0)
        {
            int n = (int)Math.Min(size, (uint)buffer.Length);
            await ReadExactly(reader, buffer.AsMemory(0, n)).ConfigureAwait(false);
            size -= (uint)n;
        }
    }

    private void StartFrame()
    {
        _inFrame = true;
        _maxBlockSize = GetBlockSize(_header.BlockSizeId);
        _remaining = _header.ContentSize;
        if (_header.ContentChecksum)
        {
            _contentHash ??= new Xxh32Accumulator();
            _contentHash.Reset();
        }

        _readPos = 0;
        _outputEnd = 0;
    }

    /// <summary>
    /// Position of the next block within <see cref="_output"/>. Independent blocks : the start. Linked blocks : right after
    /// the previous output (all of it is history, contiguous), or, when no block fits there anymore, after the last 64 KB
    /// of output moved to the start (offsets can't reach beyond 64 KB).
    /// </summary>
    private int PrepareOutput(int blockCapacity)
    {
        int bufferSize = _header.Independent ? blockCapacity : Math.Max(HistorySize + (2 * _maxBlockSize), 1 << 20);
        if (_output.Length < bufferSize)
        {
            Rent(ref _output, bufferSize);
        }

        if (_header.Independent)
        {
            return 0;
        }

        if (_outputEnd + _maxBlockSize <= _output.Length)
        {
            return _outputEnd;
        }

        int history = Math.Min(HistorySize, _outputEnd);
        _output.AsSpan(_outputEnd - history, history).CopyTo(_output);
        return history;
    }

    /// <summary>Decodes the compressed block read into <see cref="_block"/> at <paramref name="pos"/> : returns its size.</summary>
    private int DecodeBlock(int blockSize, int pos)
    {
        ReadOnlySpan<byte> block = _block.AsSpan(0, blockSize);
        if (_header.BlockChecksum)
        {
            CheckBlockChecksum(block, _block.AsSpan(blockSize));
        }

        // linked blocks : the output before pos is the history of the frame (prefix)
        int decoded = LZ4Decoder.DecompressSafe(ref MemoryMarshal.GetReference(block), ref _output[pos],
            blockSize, _maxBlockSize, _header.Independent ? 0 : pos, _dictionary is null ? default : _dictionary.Span);
        if (decoded < 0)
        {
            throw new InvalidDataException("Corrupted LZ4 block.");
        }

        if (_header.ContentSize != 0 && (ulong)decoded > _remaining)
        {
            throw FrameSizeWrong();
        }

        return decoded;
    }

    /// <summary>Accounts the block decoded at <paramref name="pos"/>, which becomes readable.</summary>
    private void EndBlock(int pos, int decoded)
    {
        AccountBlock(_output.AsSpan(pos, decoded));
        _readPos = pos;
        _outputEnd = pos + decoded;
    }

    private void AccountBlock(ReadOnlySpan<byte> block)
    {
        if (_header.ContentSize != 0)
        {
            _remaining -= (ulong)block.Length;
        }

        if (_header.ContentChecksum)
        {
            _contentHash!.Append(block);
        }
    }

    private static void CheckBlockChecksum(ReadOnlySpan<byte> data, ReadOnlySpan<byte> checksum)
    {
        if (Xxh32.Compute(data, 0) != BinaryPrimitives.ReadUInt32LittleEndian(checksum))
        {
            throw new InvalidDataException("LZ4 frame block checksum mismatch.");
        }
    }

    private static InvalidDataException FrameSizeWrong() =>
        new("The decompressed size doesn't match the LZ4 frame content size.");

    private static InvalidDataException Truncated() => new("The LZ4 frame is truncated.");

    private async ValueTask EndFrame<TReader>(TReader reader)
        where TReader : IReader
    {
        if (_remaining != 0)
        {
            throw new InvalidDataException("The decompressed size doesn't match the LZ4 frame content size.");
        }

        if (_header.ContentChecksum)
        {
            await ReadExactly(reader, _small.AsMemory(0, 4)).ConfigureAwait(false);
            if (BinaryPrimitives.ReadUInt32LittleEndian(_small) != _contentHash!.GetCurrentHash())
            {
                throw new InvalidDataException("LZ4 frame content checksum mismatch.");
            }
        }

        _inFrame = false;
    }

    private static void Check(LZ4FrameStatus status)
    {
        if (status != LZ4FrameStatus.Ok)
        {
            throw new InvalidDataException(status switch
            {
                LZ4FrameStatus.FrameTruncated => "The LZ4 frame is truncated.",
                LZ4FrameStatus.FrameTypeUnknown => "Unknown frame type : not an LZ4 frame.",
                LZ4FrameStatus.HeaderVersionWrong => "Unsupported LZ4 frame version.",
                LZ4FrameStatus.ReservedFlagSet => "Reserved flag set in the LZ4 frame header.",
                LZ4FrameStatus.MaxBlockSizeInvalid => "Invalid block size in the LZ4 frame.",
                LZ4FrameStatus.HeaderChecksumInvalid => "LZ4 frame header checksum mismatch.",
                _ => "Invalid LZ4 frame.",
            });
        }
    }
}