using System.Buffers;
using System.IO.Hashing;

namespace UotanStudio.Compress.Processor.Lz4.Internal;

/// <summary>
/// Destination of <see cref="LZ4FrameDecoder"/> : where each block of a frame is decoded, with the history linked blocks
/// refer to. Implemented by value types, so that the JIT specializes the decoder for each.
/// </summary>
internal interface IFrameOutput
{
    /// <summary>
    /// Starts a frame ; <paramref name="frameInputSize"/> : input left from the start of the frame.
    /// A status other than Ok refuses the frame.
    /// </summary>
    LZ4FrameStatus BeginFrame(in LZ4FrameDecoder.Header header, int maxBlockSize, int frameInputSize);

    /// <summary>
    /// Where the next block is decoded : capacity is the span length, possibly less than a block (destination too small).
    /// The <paramref name="prefixSize"/> bytes before it in memory are the history of linked blocks (0 : independent blocks).
    /// </summary>
    Span<byte> GetBlockTarget(out int prefixSize);

    /// <summary>The block decoded at the start of the last target is <paramref name="decoded"/> bytes long.</summary>
    void Commit(int decoded);

    /// <summary>XXH32 of the content of the frame, so far.</summary>
    uint ContentChecksum();

    /// <summary>The frame is valid.</summary>
    void EndFrame();
}

/// <summary>Output into a span : all frames contiguous, a frame being the history of its linked blocks.</summary>
internal ref struct SpanFrameOutput(Span<byte> destination) : IFrameOutput
{
    private readonly Span<byte> _dst = destination;
    private int _op;
    private int _frameStart;
    private bool _independent;

    public readonly int Written => _op;

    public LZ4FrameStatus BeginFrame(in LZ4FrameDecoder.Header header, int maxBlockSize, int frameInputSize)
    {
        _frameStart = _op;
        _independent = header.Independent;
        return LZ4FrameStatus.Ok;
    }

    public readonly Span<byte> GetBlockTarget(out int prefixSize)
    {
        prefixSize = _independent ? 0 : _op - _frameStart;
        return _dst.Slice(_op);
    }

    public void Commit(int decoded) => _op += decoded;

    public readonly uint ContentChecksum() => XxHash32.HashToUInt32(_dst.Slice(_frameStart, _op - _frameStart), 0);

    public readonly void EndFrame()
    {
    }
}

/// <summary>
/// Output into an <see cref="IBufferWriter{T}"/>, one of three ways per frame :
/// <list type="bullet">
/// <item>known content size : decoded in place into one span of that size, committed when the frame is valid ;</item>
/// <item>unknown size, independent blocks : each block decoded in place into a span of a block size, committed when decoded ;</item>
/// <item>unknown size, linked blocks : decoded into a pooled window holding the last 64 KB as history, then copied.</item>
/// </list>
/// The output is limited to <paramref name="maxSize"/> bytes : a frame declaring more is refused from its header,
/// others decode into targets clipped to the room left (a block that doesn't fit : <see cref="LimitReached"/>).
/// </summary>
internal ref struct BufferWriterFrameOutput(IBufferWriter<byte> writer, long maxSize) : IFrameOutput
{
    private const int HistorySize = 64 * 1024;

    private enum Mode
    {
        Whole,
        Direct,
        Window,
    }

    private readonly IBufferWriter<byte> _writer = writer;
    private Mode _mode;
    private bool _independent;
    private bool _checksum;
    private int _maxBlockSize;
    private XxHash32? _hash;

    private Span<byte> _target;   // Whole : the frame content ; Direct : the current block
    private int _op;              // Whole : decoded size ; Window : end of the decoded data in _window
    private byte[]? _window;

    private readonly long _maxSize = maxSize;

    public long Written { get; private set; }

    /// <summary>
    /// The last block target was clipped to the room left under the limit : a block that didn't fit exceeds it.
    /// (Frames of known size are decoded into a span of exactly their size : a block that doesn't fit there means a
    /// wrong content size instead.)
    /// </summary>
    public readonly bool LimitReached => _mode != Mode.Whole && _target.Length < _maxBlockSize;

    private readonly long Room => _maxSize - Written;

    public LZ4FrameStatus BeginFrame(in LZ4FrameDecoder.Header header, int maxBlockSize, int frameInputSize)
    {
        _independent = header.Independent;
        _checksum = header.ContentChecksum;
        _maxBlockSize = maxBlockSize;
        _op = 0;
        _target = default;
        LZ4FrameStatus status = LZ4FrameDecoder.CheckOutputSize(header.ContentSize, Room, frameInputSize);
        if (status != LZ4FrameStatus.Ok)
        {
            return status;
        }

        if (header.ContentSize != 0 && header.ContentSize <= (ulong)Array.MaxLength)
        {
            _mode = Mode.Whole;
            int size = (int)header.ContentSize;
            _target = GetSpan(_writer, size).Slice(0, size);
            return LZ4FrameStatus.Ok;
        }

        if (_checksum)
        {
            _hash ??= new XxHash32();
            _hash.Reset();
        }

        _mode = _independent ? Mode.Direct : Mode.Window;   // the window is rented on the first block
        return LZ4FrameStatus.Ok;
    }

    /// <summary>Capacity of the next block : a block size, or the room left under the limit.</summary>
    private readonly int BlockCapacity => (int)Math.Min(_maxBlockSize, Room);

    public Span<byte> GetBlockTarget(out int prefixSize)
    {
        switch (_mode)
        {
            case Mode.Whole:
                prefixSize = _independent ? 0 : _op;
                return _target.Slice(_op);
            case Mode.Direct:
                prefixSize = 0;
                int capacity = BlockCapacity;
                _target = capacity == 0 ? default : GetSpan(_writer, capacity).Slice(0, capacity);
                return _target;
            default:
                // room for several blocks after the history : it is moved back to the start only when the window is full
                int windowSize = Math.Max(HistorySize + (2 * _maxBlockSize), 1 << 20);
                if (_op == 0 && (_window == null || _window.Length < windowSize))
                {
                    ReturnWindow();
                    _window = ArrayPool<byte>.Shared.Rent(windowSize);
                }

                if (_op + _maxBlockSize > _window!.Length)
                {
                    int history = Math.Min(HistorySize, _op);
                    _window.AsSpan(_op - history, history).CopyTo(_window);
                    _op = history;
                }

                prefixSize = _op;
                _target = _window.AsSpan(_op, BlockCapacity);
                return _target;
        }
    }

    public void Commit(int decoded)
    {
        if (_mode == Mode.Whole)
        {
            _op += decoded;
            return;
        }

        if (decoded == 0)
        {
            return;
        }

        if (_mode == Mode.Direct)
        {
            if (_checksum)
            {
                _hash!.Append(_target.Slice(0, decoded));
            }

            _writer.Advance(decoded);
        }
        else
        {
            ReadOnlySpan<byte> block = _window.AsSpan(_op, decoded);
            if (_checksum)
            {
                _hash!.Append(block);
            }

            block.CopyTo(GetSpan(_writer, decoded));
            _writer.Advance(decoded);
            _op += decoded;
        }

        Written += decoded;
    }

    public readonly uint ContentChecksum() =>
        _mode == Mode.Whole ? XxHash32.HashToUInt32(_target.Slice(0, _op), 0) : _hash!.GetCurrentHashAsUInt32();

    public void EndFrame()
    {
        if (_mode == Mode.Whole)
        {
            _writer.Advance(_op);
            Written += _op;
        }

        _target = default;
    }

    public void Dispose() => ReturnWindow();

    private void ReturnWindow()
    {
        if (_window != null)
        {
            ArrayPool<byte>.Shared.Return(_window);
            _window = null;
        }
    }

    private static Span<byte> GetSpan(IBufferWriter<byte> writer, int size) => BufferWriterHelper.GetSpan(writer, size);
}

/// <summary>Contiguous output that also holds the history of linked blocks.</summary>
internal struct ArrayFrameOutput(int limit) : IFrameOutput
{
    private byte[]? _buffer;
    private bool _pooled;
    private int _written;
    private int _frameStart;
    private int _frameEnd;
    private int _maxBlockSize;
    private bool _knownSize;
    private bool _independent;

    public readonly bool LimitReached => !_knownSize;

    public LZ4FrameStatus BeginFrame(in LZ4FrameDecoder.Header header, int maxBlockSize, int frameInputSize)
    {
        LZ4FrameStatus status = LZ4FrameDecoder.CheckOutputSize(header.ContentSize, limit - _written, frameInputSize);
        if (status != LZ4FrameStatus.Ok)
        {
            return status;
        }

        _frameStart = _written;
        _maxBlockSize = maxBlockSize;
        _independent = header.Independent;
        _knownSize = header.ContentSize != 0;
        _frameEnd = _knownSize ? _written + (int)header.ContentSize : limit;
        if (_knownSize)
        {
            if (_buffer is null)
            {
                // For a typical single frame, decode into the array we will return.
                _buffer = GC.AllocateUninitializedArray<byte>(_frameEnd);
            }
            else
            {
                EnsureCapacity(_frameEnd);
            }
        }

        return LZ4FrameStatus.Ok;
    }

    public Span<byte> GetBlockTarget(out int prefixSize)
    {
        prefixSize = _independent ? 0 : _written - _frameStart;
        int capacity = Math.Min(_maxBlockSize, _frameEnd - _written);
        if (!_knownSize)
        {
            EnsureCapacity(_written + capacity);
        }

        return _buffer.AsSpan(_written, capacity);
    }

    public void Commit(int decoded) => _written += decoded;

    public readonly uint ContentChecksum() => XxHash32.HashToUInt32(_buffer.AsSpan(_frameStart, _written - _frameStart), 0);

    public readonly void EndFrame()
    {
    }

    public readonly byte[] ToArray() =>
        !_pooled && _buffer?.Length == _written ? _buffer : _buffer.AsSpan(0, _written).ToArray();

    public void Dispose()
    {
        if (_pooled)
        {
            ArrayPool<byte>.Shared.Return(_buffer!);
            _buffer = null;
            _pooled = false;
        }
    }

    private void EnsureCapacity(int needed)
    {
        int currentCapacity = _buffer?.Length ?? 0;
        if (needed <= currentCapacity)
        {
            return;
        }

        int capacity = (int)Math.Min(limit, Math.Max(needed, 2L * currentCapacity));
        byte[] buffer = ArrayPool<byte>.Shared.Rent(capacity);
        _buffer.AsSpan(0, _written).CopyTo(buffer);
        Dispose();
        _buffer = buffer;
        _pooled = true;
    }
}

internal static class BufferWriterHelper
{
    /// <summary>
    /// <see cref="IBufferWriter{T}.GetSpan"/>, checking the contract : a span of at least <paramref name="size"/> bytes.
    /// </summary>
    internal static Span<byte> GetSpan(IBufferWriter<byte> writer, int size)
    {
        Span<byte> span = writer.GetSpan(size);
        if (span.Length < size)
        {
            throw new InvalidOperationException($"The buffer writer returned {span.Length} bytes, less than the {size} requested.");
        }

        return span;
    }
}