using System.Buffers;
using System.Buffers.Binary;
using System.Runtime.InteropServices;
using UotanStudio.Compress.Processor.Lz4.Internal;
using UotanStudio.Hash.Xxh32;
using static UotanStudio.Compress.Processor.Lz4.Internal.LZ4FrameEncoder;

namespace UotanStudio.Compress.Processor.Lz4;

/// <summary>
/// Decompresses LZ4 frames received in pieces, into spans the caller provides (as
/// <see cref="System.IO.Compression.BrotliDecoder"/>) : for input from pipes, sockets, sequences of segments...
/// It checks everything <see cref="LZ4Frame.Decompress(ReadOnlySpan{byte}, LZ4Dictionary?)"/> checks : the result is the same however the
/// input and the destinations are split.
/// </summary>
/// <remarks>
/// <para>Each call consumes input and writes output until the end of a frame (<see cref="OperationStatus.Done"/> : the
/// next call starts the next frame), the end of the input (<see cref="OperationStatus.NeedMoreData"/>), or a full
/// destination (<see cref="OperationStatus.DestinationTooSmall"/>). Skippable frames are skipped, and count as frames.</para>
/// <para>Blocks are decoded once complete : directly into the destination when they're independent and it has room for
/// a block, otherwise into a buffer holding the 64 KB of history of linked blocks, then copied out. Blocks received
/// whole in one piece are decoded from the input in place ; others are gathered first.</para>
/// <para>Invalid input throws <see cref="InvalidDataException"/> when reached (the output before it has been delivered),
/// and the decompressor must be <see cref="Reset"/> to be used again. Input ending within a frame is not an error :
/// <see cref="FrameInProgress"/> tells whether it is truncated, if it doesn't continue.</para>
/// <para>Buffers come from <see cref="ArrayPool{T}.Shared"/> : they are returned on <see cref="Dispose"/>.</para>
/// </remarks>
public sealed class LZ4FrameDecompressor : IDisposable
{
    private const int HistorySize = 64 * 1024;

    private enum Stage
    {
        Magic,
        Header,
        SkippableSize,
        Skip,
        BlockHeader,
        BlockData,
        ContentChecksum,
        FrameEnd,
        Failed,
    }

    private readonly LZ4Dictionary? _dictionary;
    private readonly long _maxDecompressedSize;
    private bool _disposed;
    private Stage _stage;

    // fields gathered across calls : magic number, header, block header, checksums
    private readonly byte[] _small = new byte[HeaderSizeMax];
    private int _smallCount;

    // current frame
    private LZ4FrameDecoder.Header _header;
    private LZ4FrameInfo? _frameInfo;
    private bool _hasFrameInfo;
    private int _maxBlockSize;
    private ulong _remaining;          // content size not decoded yet (frames with a content size)
    private Xxh32Accumulator? _contentHash;
    private uint _skipRemaining;

    // current block : header, then data and checksum, gathered into _block unless received whole
    private uint _blockHeader;
    private int _blockSize;
    private int _blockNeeded;
    private int _blockFill;
    private byte[] _block = [];

    // decoded data : _output[0.._outputEnd) is the history of linked blocks, [_pendingStart.._outputEnd) not delivered yet
    private byte[] _output = [];
    private int _outputEnd;
    private int _pendingStart;
    private long _totalOut;

    /// <summary>Creates a decompressor.</summary>
    /// <param name="dictionary">The dictionary the frames were compressed with, if any (each frame uses it).</param>
    /// <param name="maxDecompressedSize">Limit of the content decompressed in total (decompression bomb guard) :
    /// a frame declaring more is refused from its header, other content stops there.</param>
    public LZ4FrameDecompressor(LZ4Dictionary? dictionary = null, long maxDecompressedSize = long.MaxValue)
    {
        ArgumentOutOfRangeException.ThrowIfNegative(maxDecompressedSize);
        _dictionary = dictionary;
        _maxDecompressedSize = maxDecompressedSize;
    }

    /// <summary>
    /// true from the first byte of a frame until its end (all its output delivered) : if the input ends then, the frame
    /// is truncated.
    /// </summary>
    public bool FrameInProgress => _stage is not (Stage.Magic or Stage.Failed) || _smallCount > 0;

    /// <summary>Header of the current frame, once read (null between frames, and for skippable frames).</summary>
    public LZ4FrameInfo? FrameInfo => _hasFrameInfo ? _frameInfo ??= LZ4Frame.ToInfo(in _header) : null;

    /// <summary>Content decompressed in total, delivered or not.</summary>
    public long TotalDecompressed => _totalOut;

    /// <summary>Starts again, as new : before a new sequence of frames, or after an error. Keeps the buffers.</summary>
    public void Reset()
    {
        ObjectDisposedException.ThrowIf(_disposed, this);
        _stage = Stage.Magic;
        _smallCount = 0;
        _frameInfo = null;
        _hasFrameInfo = false;
        _outputEnd = 0;
        _pendingStart = 0;
        _totalOut = 0;
    }

    /// <summary>Decompresses <paramref name="source"/>, the next piece of input, into <paramref name="destination"/>.</summary>
    /// <returns>
    /// <see cref="OperationStatus.Done"/> : a frame (or skippable frame) ends at <paramref name="bytesConsumed"/>, its output
    /// all delivered ; the rest of source is the next frame.
    /// <see cref="OperationStatus.NeedMoreData"/> : all of source is consumed, and its output delivered.
    /// <see cref="OperationStatus.DestinationTooSmall"/> : more output space is needed. Call again with a new destination
    /// and the unconsumed source.
    /// </returns>
    /// <exception cref="InvalidDataException">The input is not valid LZ4 frames, or its content is larger than the limit.</exception>
    public OperationStatus Decompress(ReadOnlySpan<byte> source, Span<byte> destination, out int bytesConsumed, out int bytesWritten)
    {
        CheckReady();
        bytesConsumed = 0;
        bytesWritten = 0;
        try
        {
            return Run(source, destination, null, ref bytesConsumed, ref bytesWritten);
        }
        catch
        {
            _stage = Stage.Failed;
            throw;
        }
    }

    /// <summary>
    /// Decompresses all of <paramref name="source"/>, the next piece of input (any number of frames), appending its
    /// output to <paramref name="destination"/>.
    /// </summary>
    /// <returns>Number of bytes appended.</returns>
    /// <exception cref="InvalidDataException">The input is not valid LZ4 frames, or its content is larger than the limit.</exception>
    public long Decompress(ReadOnlySpan<byte> source, IBufferWriter<byte> destination)
    {
        ArgumentNullException.ThrowIfNull(destination);
        CheckReady();
        long deliveredBefore = Delivered;
        int consumed = 0;
        int spanWritten = 0;
        try
        {
            while (Run(source, default, destination, ref consumed, ref spanWritten) == OperationStatus.Done)
            {
                // A complete frame ends the current run. Continue with the next frame in the same input.
            }

            return Delivered - deliveredBefore;
        }
        catch
        {
            _stage = Stage.Failed;
            throw;
        }
    }

    private long Delivered => _totalOut - (_outputEnd - _pendingStart);

    private void CheckReady()
    {
        ObjectDisposedException.ThrowIf(_disposed, this);
        if (_stage == Stage.Failed)
        {
            throw new InvalidOperationException("Decoding failed. Call Reset() to start again.");
        }
    }

    /// <summary>Gives the buffers back to the pool ; the decompressor can no longer be used.</summary>
    public void Dispose()
    {
        if (!_disposed)
        {
            _disposed = true;
            Return(ref _block);
            Return(ref _output);
        }
    }

    private static void Return(ref byte[] buffer)
    {
        if (buffer.Length > 0)
        {
            ArrayPool<byte>.Shared.Return(buffer);
            buffer = [];
        }
    }

    // ------------------------------------------------------------------ state machine

    private OperationStatus Run(ReadOnlySpan<byte> source, Span<byte> destination, IBufferWriter<byte>? writer,
        ref int consumed, ref int written)
    {
        while (true)
        {
            // output first : nothing else progresses while some is pending
            if (_pendingStart < _outputEnd)
            {
                ReadOnlySpan<byte> pending = _output.AsSpan(_pendingStart, _outputEnd - _pendingStart);
                if (writer is not null)
                {
                    pending.CopyTo(BufferWriterHelper.GetSpan(writer, pending.Length));
                    writer.Advance(pending.Length);
                    _pendingStart = _outputEnd;
                }
                else
                {
                    int n = Math.Min(pending.Length, destination.Length - written);
                    pending.Slice(0, n).CopyTo(destination.Slice(written));
                    written += n;
                    _pendingStart += n;
                    if (_pendingStart < _outputEnd)
                    {
                        return OperationStatus.DestinationTooSmall;
                    }
                }
            }

            switch (_stage)
            {
                case Stage.FrameEnd:
                    _stage = Stage.Magic;
                    _frameInfo = null;
                    _hasFrameInfo = false;
                    return OperationStatus.Done;

                case Stage.Magic:
                    if (!Gather(source, ref consumed, 4))
                    {
                        return OperationStatus.NeedMoreData;
                    }

                    uint magic = BinaryPrimitives.ReadUInt32LittleEndian(_small);
                    if ((magic & 0xFFFFFFF0U) == MagicSkippableStart)
                    {
                        _stage = Stage.SkippableSize;
                    }
                    else if (magic == MagicNumber)
                    {
                        _stage = Stage.Header;
                    }
                    else
                    {
                        throw Error(LZ4FrameStatus.FrameTypeUnknown);
                    }

                    break;

                case Stage.Header:
                    if (!Gather(source, ref consumed, HeaderSizeMin))
                    {
                        return OperationStatus.NeedMoreData;
                    }

                    int headerSize = HeaderSizeMin + (((_small[4] >> 3) & 1) != 0 ? 8 : 0) + ((_small[4] & 1) != 0 ? 4 : 0);
                    if (!Gather(source, ref consumed, headerSize))
                    {
                        return OperationStatus.NeedMoreData;
                    }

                    StartFrame(headerSize);
                    break;

                case Stage.SkippableSize:
                    if (!Gather(source, ref consumed, 8))
                    {
                        return OperationStatus.NeedMoreData;
                    }

                    _skipRemaining = BinaryPrimitives.ReadUInt32LittleEndian(_small.AsSpan(4));
                    _smallCount = 0;
                    _stage = Stage.Skip;
                    break;

                case Stage.Skip:
                    {
                        int n = (int)Math.Min(_skipRemaining, (uint)(source.Length - consumed));
                        consumed += n;
                        _skipRemaining -= (uint)n;
                        if (_skipRemaining > 0)
                        {
                            return OperationStatus.NeedMoreData;
                        }

                        _stage = Stage.FrameEnd;
                        break;
                    }

                case Stage.BlockHeader:
                    if (!Gather(source, ref consumed, BlockHeaderSize))
                    {
                        return OperationStatus.NeedMoreData;
                    }

                    _smallCount = 0;
                    StartBlock(BinaryPrimitives.ReadUInt32LittleEndian(_small));
                    break;

                case Stage.BlockData:
                    {
                        ReadOnlySpan<byte> data;
                        if (_blockFill == 0 && source.Length - consumed >= _blockNeeded)
                        {
                            // Leave the next independent block available to decode directly into a fresh destination.
                            // An empty block or an exhausted output limit still needs to be checked in this call.
                            if (written > 0 && written == destination.Length && _header.Independent
                                && _totalOut < _maxDecompressedSize && BlockCanProduceOutput())
                            {
                                return OperationStatus.DestinationTooSmall;
                            }

                            data = source.Slice(consumed, _blockNeeded);   // received whole : decoded in place
                            consumed += _blockNeeded;
                        }
                        else
                        {
                            int n = Math.Min(_blockNeeded - _blockFill, source.Length - consumed);
                            if (n == 0)
                            {
                                return OperationStatus.NeedMoreData;
                            }

                            if (_block.Length < _blockNeeded)
                            {
                                Return(ref _block);
                                _block = ArrayPool<byte>.Shared.Rent(_maxBlockSize + BlockChecksumSize);
                            }

                            source.Slice(consumed, n).CopyTo(_block.AsSpan(_blockFill));
                            consumed += n;
                            _blockFill += n;
                            if (_blockFill < _blockNeeded)
                            {
                                return OperationStatus.NeedMoreData;
                            }

                            data = _block.AsSpan(0, _blockNeeded);
                        }

                        DecodeBlock(data, destination, writer, ref written);
                        _stage = Stage.BlockHeader;
                        break;
                    }

                case Stage.ContentChecksum:
                    if (!Gather(source, ref consumed, 4))
                    {
                        return OperationStatus.NeedMoreData;
                    }

                    _smallCount = 0;
                    if (BinaryPrimitives.ReadUInt32LittleEndian(_small) != _contentHash!.GetCurrentHash())
                    {
                        throw Error(LZ4FrameStatus.ContentChecksumInvalid);
                    }

                    _stage = Stage.FrameEnd;
                    break;
            }
        }
    }

    private bool BlockCanProduceOutput() =>
        _blockSize > 1 || (_blockSize == 1 && (_blockHeader & BlockUncompressedFlag) != 0);

    /// <summary>
    /// Gathers input into <see cref="_small"/> up to <paramref name="needed"/> bytes : true once there (or beyond : the
    /// header is gathered in two steps, its minimum size first, a previous call may have gathered more).
    /// </summary>
    private bool Gather(ReadOnlySpan<byte> source, ref int consumed, int needed)
    {
        if (_smallCount >= needed)
        {
            return true;
        }

        int n = Math.Min(needed - _smallCount, source.Length - consumed);
        if (n > 0)
        {
            source.Slice(consumed, n).CopyTo(_small.AsSpan(_smallCount));
            consumed += n;
            _smallCount += n;
        }

        return _smallCount == needed;
    }

    private void StartFrame(int headerSize)
    {
        Check(LZ4FrameDecoder.DecodeHeader(_small.AsSpan(0, headerSize), out _header));
        _smallCount = 0;
        _hasFrameInfo = true;
        if (_header.ContentSize > (ulong)(_maxDecompressedSize - _totalOut))
        {
            throw Error(LZ4FrameStatus.ContentTooLarge);   // refused before decoding anything
        }

        _maxBlockSize = GetBlockSize(_header.BlockSizeId);
        _remaining = _header.ContentSize;
        if (_header.ContentChecksum)
        {
            _contentHash ??= new Xxh32Accumulator();
            _contentHash.Reset();
        }

        _outputEnd = 0;   // a new history
        _pendingStart = 0;
        _stage = Stage.BlockHeader;
    }

    private void StartBlock(uint blockHeader)
    {
        if (blockHeader == 0)
        {
            // endMark
            if (_remaining != 0)
            {
                throw Error(LZ4FrameStatus.FrameSizeWrong);
            }

            _stage = _header.ContentChecksum ? Stage.ContentChecksum : Stage.FrameEnd;
            return;
        }

        _blockHeader = blockHeader;
        _blockSize = (int)(blockHeader & 0x7FFFFFFFU);
        if (_blockSize > _maxBlockSize)
        {
            throw Error(LZ4FrameStatus.MaxBlockSizeInvalid);
        }

        _blockNeeded = _blockSize + (_header.BlockChecksum ? BlockChecksumSize : 0);
        _blockFill = 0;
        _stage = Stage.BlockData;
    }

    /// <summary>
    /// Decodes the block <paramref name="data"/> (with its checksum) : into destination if possible (independent blocks,
    /// room for a block), otherwise into the history buffer, as pending output.
    /// </summary>
    private void DecodeBlock(ReadOnlySpan<byte> data, Span<byte> destination, IBufferWriter<byte>? writer, ref int written)
    {
        ReadOnlySpan<byte> block = data.Slice(0, _blockSize);
        if (_header.BlockChecksum && Xxh32.Compute(block, 0) != BinaryPrimitives.ReadUInt32LittleEndian(data.Slice(_blockSize)))
        {
            throw Error(LZ4FrameStatus.BlockChecksumInvalid);
        }

        long room = _maxDecompressedSize - _totalOut;
        int capacity = (int)Math.Min(_maxBlockSize, room);
        bool uncompressed = (_blockHeader & BlockUncompressedFlag) != 0;
        if (uncompressed)
        {
            if (_header.ContentSize != 0 && (ulong)_blockSize > _remaining)
            {
                throw Error(LZ4FrameStatus.FrameSizeWrong);
            }

            if (_blockSize > capacity)
            {
                throw Error(LZ4FrameStatus.ContentTooLarge);   // a block size fits : only the limit can be smaller
            }

            capacity = _blockSize;
        }

        bool direct = _header.Independent && (writer is not null || destination.Length - written >= capacity);
        int pos = direct ? 0 : PrepareOutput(capacity);
        Span<byte> target = direct ? GetDirectTarget(destination, writer, written, capacity) : _output.AsSpan(pos, capacity);
        int prefixSize = _header.Independent ? 0 : pos;

        int decoded;
        if (uncompressed)
        {
            block.CopyTo(target);
            decoded = _blockSize;
        }
        else
        {
            decoded = LZ4Decoder.DecompressSafe(ref MemoryMarshal.GetReference(block),
                ref MemoryMarshal.GetReference(target), _blockSize, capacity, prefixSize,
                _dictionary is null ? default : _dictionary.Span);
            if (decoded < 0)
            {
                throw Error(decoded == -2 && capacity < _maxBlockSize ? LZ4FrameStatus.ContentTooLarge : LZ4FrameStatus.DecompressionFailed);
            }

            if (_header.ContentSize != 0 && (ulong)decoded > _remaining)
            {
                throw Error(LZ4FrameStatus.FrameSizeWrong);
            }
        }

        if (_header.ContentSize != 0)
        {
            _remaining -= (ulong)decoded;
        }

        if (_header.ContentChecksum)
        {
            _contentHash!.Append(target.Slice(0, decoded));
        }

        _totalOut += decoded;
        if (direct)
        {
            if (writer is null)
            {
                written += decoded;
            }
            else if (decoded > 0)
            {
                writer.Advance(decoded);
            }
        }
        else
        {
            _pendingStart = pos;
            _outputEnd = pos + decoded;
        }
    }

    private static Span<byte> GetDirectTarget(Span<byte> destination, IBufferWriter<byte>? writer, int written, int capacity)
    {
        if (writer is null)
        {
            return destination.Slice(written, capacity);
        }

        return capacity == 0 ? default : BufferWriterHelper.GetSpan(writer, capacity).Slice(0, capacity);
    }

    /// <summary>
    /// Position of the next block within <see cref="_output"/> : independent blocks, the start ; linked blocks, after the
    /// history (all of the frame's output so far, contiguous), or after its last 64 KB moved to the start, once full.
    /// </summary>
    private int PrepareOutput(int capacity)
    {
        int bufferSize = _header.Independent ? _maxBlockSize : Math.Max(HistorySize + (2 * _maxBlockSize), 1 << 20);
        if (_output.Length < bufferSize)
        {
            byte[] larger = ArrayPool<byte>.Shared.Rent(bufferSize);
            _output.AsSpan(0, _outputEnd).CopyTo(larger);
            Return(ref _output);
            _output = larger;
        }

        if (_header.Independent)
        {
            return 0;
        }

        if (_outputEnd + capacity <= _output.Length)
        {
            return _outputEnd;
        }

        int history = Math.Min(HistorySize, _outputEnd);
        _output.AsSpan(_outputEnd - history, history).CopyTo(_output);
        return history;
    }

    private static void Check(LZ4FrameStatus status)
    {
        if (status != LZ4FrameStatus.Ok)
        {
            throw Error(status);
        }
    }

    private static InvalidDataException Error(LZ4FrameStatus status) => LZ4Frame.Error(status);
}