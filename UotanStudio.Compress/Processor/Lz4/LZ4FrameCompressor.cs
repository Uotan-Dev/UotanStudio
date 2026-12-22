using System.Buffers;
using UotanStudio.Compress.Processor.Lz4.Internal;
using UotanStudio.Hash.Xxh32;
using static UotanStudio.Compress.Processor.Lz4.Internal.LZ4FrameEncoder;

namespace UotanStudio.Compress.Processor.Lz4;

/// <summary>
/// Compresses content received in pieces into an LZ4 frame, written into spans the caller provides
/// (as <see cref="System.IO.Compression.BrotliEncoder"/>) : the building block of <see cref="LZ4FrameEncoderStream"/>, and of
/// any other destination (buffer writers, pipes, ref struct buffers...).
/// </summary>
/// <remarks>
/// <para>The frame is byte-identical to <see cref="LZ4Frame.Compress(ReadOnlySpan{byte}, LZ4FrameOptions?)"/>
/// (and native LZ4F_compressFrame()) of the whole content with the same options, however the content is split.
/// Blocks are compressed once complete, with the previous 64 KB as history (linked blocks) : memory use is about twice the
/// block size. A full block is only compressed once more content follows, or at the end, since a frame of a single block
/// is compressed differently.</para>
/// <para>Output comes block by block : a call needs room for a block (and the header before the first one, the footer
/// after the last one), at most <see cref="OutputBound"/> bytes. Otherwise it returns
/// <see cref="OperationStatus.DestinationTooSmall"/>, having consumed what it could : call it again with the rest of the
/// content and a new destination.</para>
/// <para>Buffers come from <see cref="ArrayPool{T}.Shared"/>, the LZ4 state (pinned hash tables) from a pool of its own.
/// They are returned when the frame is complete, or on <see cref="Dispose"/>. <see cref="Reset"/> starts a new frame.</para>
/// </remarks>
public sealed class LZ4FrameCompressor : IDisposable
{
    private LZ4FrameOptions _options = LZ4FrameOptions.Default;
    private long _declaredSize;      // -1 : unknown
    private int _blockSize;          // requested block size (frames of more than one block)

    // input window : _window[0] is at frame position _windowPos ; the block being filled starts at _blockStart
    private byte[] _window = [];
    private int _windowLength;
    private long _windowPos;
    private long _blockStart;
    private long _totalIn;
    private readonly Xxh32Accumulator _contentHash = new();

    // frame state, once the header is written (more than one block)
    private bool _headerWritten;
    private Prefs _prefs;
    private BlockEncoder _encoder;
    private FrameEncoderResources? _resources;   // pinned LZ4 state, pooled
    private bool _finished;
    private bool _disposed;

    /// <summary>Creates a compressor of one frame : see <see cref="Reset"/> for the parameters.</summary>
    public LZ4FrameCompressor(LZ4FrameOptions? options = null, long contentSize = -1)
    {
        Reset(options, contentSize);
    }

    /// <summary>
    /// Size of a destination with which a call always makes progress : the bound of the header, a block and the footer.
    /// </summary>
    public int OutputBound => HeaderSizeMax + BlockHeaderSize + _blockSize + BlockChecksumSize + BlockHeaderSize + BlockChecksumSize;

    /// <summary>Content received so far.</summary>
    public long BytesConsumed => _totalIn;

    /// <summary>Starts a new frame, abandoning the current one if it isn't complete.</summary>
    /// <param name="options">Frame options (default : <see cref="LZ4FrameOptions.Default"/>).</param>
    /// <param name="contentSize">Size of the content of the frame, or -1 if unknown.
    /// Required with <see cref="LZ4FrameOptions.ContentSize"/> ; otherwise, only verified.</param>
    /// <exception cref="ArgumentException">Invalid options, or missing content size.</exception>
    public void Reset(LZ4FrameOptions? options = null, long contentSize = -1)
    {
        ObjectDisposedException.ThrowIf(_disposed, this);
        options ??= LZ4FrameOptions.Default;
        if (!IsValidBlockSizeId((int)options.BlockSize))
        {
            throw new ArgumentException($"Invalid block size {options.BlockSize}.", nameof(options));
        }

        ArgumentOutOfRangeException.ThrowIfLessThan(contentSize, -1);
        if (options.ContentSize && contentSize < 0)
        {
            throw new ArgumentException("The content size must be declared when LZ4FrameOptions.ContentSize is set.", nameof(contentSize));
        }

        ReturnResources();
        _options = options;
        _declaredSize = contentSize;
        _blockSize = GetBlockSize((int)options.BlockSize);
        _windowLength = 0;
        _windowPos = 0;
        _blockStart = 0;
        _totalIn = 0;
        _contentHash.Reset();
        _headerWritten = false;
        _prefs = default;
        _encoder = default;
        _finished = false;
    }

    /// <summary>
    /// Compresses <paramref name="source"/>, the next piece of content, into <paramref name="destination"/>.
    /// </summary>
    /// <param name="isFinalBlock">true if source ends the content : the frame is then completed.</param>
    /// <returns>
    /// <see cref="OperationStatus.Done"/> : the frame is complete (final block only) ;
    /// <see cref="OperationStatus.NeedMoreData"/> : all of source is consumed, the frame waits for more content ;
    /// <see cref="OperationStatus.DestinationTooSmall"/> : output is pending, call again with a new destination
    /// (of <see cref="OutputBound"/> bytes at least to be sure of progress) and the rest of source.
    /// </returns>
    /// <exception cref="InvalidOperationException">The frame is complete already, or the content doesn't have the declared size.</exception>
    public OperationStatus Compress(ReadOnlySpan<byte> source, Span<byte> destination, out int bytesConsumed, out int bytesWritten,
        bool isFinalBlock)
    {
        ObjectDisposedException.ThrowIf(_disposed, this);
        if (_finished)
        {
            throw new InvalidOperationException("The frame is complete : call Reset() to start another one.");
        }

        bytesConsumed = 0;
        bytesWritten = 0;
        while (bytesConsumed < source.Length)
        {
            bytesConsumed += Fill(source.Slice(bytesConsumed), out bool blockReady);
            if (blockReady)
            {
                if (destination.Length - bytesWritten < PendingBlockBound)
                {
                    return OperationStatus.DestinationTooSmall;
                }

                bytesWritten += CompressPendingBlock(destination.Slice(bytesWritten));
            }
        }

        if (!isFinalBlock)
        {
            return OperationStatus.NeedMoreData;
        }

        if (destination.Length - bytesWritten < FinishBound)
        {
            return OperationStatus.DestinationTooSmall;
        }

        bytesWritten += FinishFrame(destination.Slice(bytesWritten));
        _finished = true;
        ReturnResources();
        return OperationStatus.Done;
    }

    /// <summary>
    /// Compresses <paramref name="source"/>, the next piece of content, appending the output to <paramref name="destination"/>
    /// (asked for <see cref="OutputBound"/> bytes at a time).
    /// </summary>
    /// <param name="isFinalBlock">true if source ends the content : the frame is then completed.</param>
    /// <returns>Number of bytes appended.</returns>
    public long Compress(ReadOnlySpan<byte> source, IBufferWriter<byte> destination, bool isFinalBlock)
    {
        ArgumentNullException.ThrowIfNull(destination);
        long total = 0;
        while (true)
        {
            OperationStatus status = Compress(source, BufferWriterHelper.GetSpan(destination, OutputBound),
                out int consumed, out int written, isFinalBlock);
            destination.Advance(written);
            total += written;
            source = source.Slice(consumed);
            if (status != OperationStatus.DestinationTooSmall)
            {
                return total;
            }
        }
    }

    /// <summary>Gives the buffers and the LZ4 state back to their pools ; the compressor can no longer be used.</summary>
    public void Dispose()
    {
        if (!_disposed)
        {
            _disposed = true;
            ReturnResources();
        }
    }

    // ------------------------------------------------------------------ frame construction

    private int PendingSize => (int)(_windowPos + _windowLength - _blockStart);

    /// <summary>Room needed to compress the pending block : the header first, if not written yet.</summary>
    private int PendingBlockBound => (_headerWritten ? 0 : HeaderSizeMax) + BlockHeaderSize + _blockSize + BlockChecksumSize;

    /// <summary>Room needed to complete the frame.</summary>
    private int FinishBound => _headerWritten
        ? BlockHeaderSize + PendingSize + BlockChecksumSize + BlockHeaderSize + BlockChecksumSize
        : (int)CompressFrameBound(_windowLength, _options);

    /// <summary>
    /// Appends content to the block being filled. A full block is compressed only once more content follows :
    /// <paramref name="blockReady"/> is then set (and nothing consumed), see <see cref="CompressPendingBlock"/>.
    /// </summary>
    private int Fill(ReadOnlySpan<byte> data, out bool blockReady)
    {
        int pending = PendingSize;
        if (pending == _blockSize)
        {
            blockReady = true;
            return 0;
        }

        blockReady = false;
        if (_window.Length == 0)
        {
            _window = ArrayPool<byte>.Shared.Rent(_blockSize + Math.Max(_blockSize, 64 * 1024));
        }

        int n = Math.Min(_blockSize - pending, data.Length);
        if (_declaredSize >= 0 && _totalIn + n > _declaredSize)
        {
            throw new InvalidOperationException($"More content than the declared content size ({_declaredSize} bytes).");
        }

        data.Slice(0, n).CopyTo(_window.AsSpan(_windowLength));
        _windowLength += n;
        _totalIn += n;
        if (_options.ContentChecksum)
        {
            _contentHash.Append(data.Slice(0, n));
        }

        return n;
    }

    /// <summary>
    /// Compresses the pending block (full, or the last one) into <paramref name="dst"/>, after the frame header
    /// when it's the first block, then slides the window. Returns the number of bytes written.
    /// </summary>
    private int CompressPendingBlock(Span<byte> dst)
    {
        int headerSize = 0;
        if (!_headerWritten)
        {
            // more than one block : the preferences are those of LZ4F_compressFrame() for any input larger than a block
            _prefs = Prefs.ForOnePass(_options, _declaredSize >= 0 ? _declaredSize : _blockSize + 1L);
            _resources = FrameEncoderResources.Rent(_prefs.CompressionLevel >= LZ4HC.CLEVEL_MIN);
            _encoder = CreateEncoder(in _prefs, _resources.FastTable, _resources.HcWorkspace);
            headerSize = WriteHeader(dst, in _prefs);
            _headerWritten = true;
        }

        int size = PendingSize;
        int written = _encoder.CompressBlock(ref _window[0], _windowPos, _blockStart, size, dst.Slice(headerSize));
        _blockStart += size;

        // slide : keep the history needed by the next block
        long keepFrom = _encoder.HistoryStart(_blockStart);
        int drop = (int)(keepFrom - _windowPos);
        if (drop > 0)
        {
            _window.AsSpan(drop, _windowLength - drop).CopyTo(_window);
            _windowLength -= drop;
            _windowPos = keepFrom;
        }

        if (_windowLength + _blockSize > _window.Length)
        {
            byte[] larger = ArrayPool<byte>.Shared.Rent(_windowLength + _blockSize);
            _window.AsSpan(0, _windowLength).CopyTo(larger);
            ArrayPool<byte>.Shared.Return(_window);
            _window = larger;
        }

        return headerSize + written;
    }

    /// <summary>The block encoder of the frame, on the pinned table (pinned object heap : its address remains valid).</summary>
    private static unsafe BlockEncoder CreateEncoder(in Prefs prefs, ulong[] fastTable, LZ4HC.Workspace? workspace)
    {
        fixed (ulong* table = fastTable)
        {
            return BlockEncoder.Create(in prefs, table, workspace);
        }
    }

    /// <summary>Completes the frame into <paramref name="dst"/> : returns the number of bytes written.</summary>
    private int FinishFrame(Span<byte> dst)
    {
        if (_declaredSize >= 0 && _totalIn != _declaredSize)
        {
            throw new InvalidOperationException($"{_totalIn} bytes of content, while the declared content size is {_declaredSize} bytes.");
        }

        if (!_headerWritten)
        {
            // a single block (or none) : the whole frame, compressed in one pass
            return LZ4FrameEncoder.CompressFrame(_window.AsSpan(0, _windowLength), dst, _options);
        }

        int size = PendingSize > 0 ? CompressPendingBlock(dst) : 0;
        return size + WriteFooter(dst.Slice(size), in _prefs, _contentHash.GetCurrentHash());
    }

    /// <summary>Gives the buffers and the LZ4 state back to their pools (the frame is completed or abandoned).</summary>
    private void ReturnResources()
    {
        if (_window.Length > 0)
        {
            ArrayPool<byte>.Shared.Return(_window);
            _window = [];
        }

        if (_resources != null)
        {
            FrameEncoderResources.Return(_resources);
            _resources = null;
        }

        _encoder = default;   // its pointers referred to the returned tables
    }
}