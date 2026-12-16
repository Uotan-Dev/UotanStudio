using System.Buffers;

namespace UotanStudio.Compress.Processor.Lz4;

/// <summary>
/// Compresses data written to it into an LZ4 frame, written to an underlying stream.
/// The frame is completed when the stream is closed (disposed).
/// </summary>
/// <remarks>
/// <para>The frame is byte-identical to <see cref="LZ4Frame.Compress(ReadOnlySpan{byte}, LZ4FrameOptions?)"/>
/// (and native LZ4F_compressFrame()) of the whole content with the same options, whatever the sizes of the writes.
/// Blocks are compressed as soon as they are complete, with the previous 64 KB as history (linked blocks) :
/// memory use is bounded by about twice the block size. Buffers come from <see cref="System.Buffers.ArrayPool{T}.Shared"/>,
/// and the LZ4 state (pinned hash tables) from a pool of its own : they are reused by the next streams once disposed.</para>
/// <para>A full block is only compressed once more data follows (or at close), since a frame of a single block is
/// compressed differently. <see cref="Flush"/> flushes the underlying stream, but doesn't end the current block.</para>
/// <para>With <see cref="LZ4FrameOptions.ContentSize"/>, the header holds the content size, which must be declared
/// to the constructor ; closing the stream throws if the written size differs.</para>
/// <para>The frame is built by an <see cref="LZ4FrameCompressor"/>, which writes into spans : use it directly for
/// destinations other than streams.</para>
/// <para>If a write to the underlying stream fails or is canceled, the frame is abandoned and the encoder must be disposed.</para>
/// </remarks>
public sealed class LZ4FrameEncoderStream : Stream
{
    private readonly Stream _output;
    private readonly bool _leaveOpen;
    private readonly LZ4FrameCompressor _compressor;
    private byte[] _outBuffer = [];   // rented when the compressor first has output
    private bool _disposed;
    private bool _failed;

    /// <summary>Creates a stream compressing into <paramref name="output"/>.</summary>
    /// <param name="output">Stream receiving the frame.</param>
    /// <param name="options">Frame options (default : <see cref="LZ4FrameOptions.Default"/>).</param>
    /// <param name="contentSize">Size of the content that will be written, or -1 if unknown.
    /// Required with <see cref="LZ4FrameOptions.ContentSize"/> ; otherwise, only verified.</param>
    /// <param name="leaveOpen">true to leave <paramref name="output"/> open once this stream is disposed.</param>
    public LZ4FrameEncoderStream(Stream output, LZ4FrameOptions? options = null, long contentSize = -1, bool leaveOpen = false)
    {
        ArgumentNullException.ThrowIfNull(output);
        if (!output.CanWrite)
        {
            throw new ArgumentException("The output stream must be writable.", nameof(output));
        }

        _compressor = new LZ4FrameCompressor(options, contentSize);
        _output = output;
        _leaveOpen = leaveOpen;
    }

    public override bool CanRead => false;

    public override bool CanSeek => false;

    public override bool CanWrite => !_disposed && !_failed;

    public override long Length => throw new NotSupportedException();

    public override long Position
    {
        get => throw new NotSupportedException();
        set => throw new NotSupportedException();
    }

    public override int Read(byte[] buffer, int offset, int count) => throw new NotSupportedException();

    public override long Seek(long offset, SeekOrigin origin) => throw new NotSupportedException();

    public override void SetLength(long value) => throw new NotSupportedException();

    public override void Write(byte[] buffer, int offset, int count)
    {
        ValidateBufferArguments(buffer, offset, count);
        Write(buffer.AsSpan(offset, count));
    }

    public override void Write(ReadOnlySpan<byte> buffer)
    {
        CheckWritable();
        bool more;
        do
        {
            more = Step(ref buffer, isFinal: false, out int written);
            if (written > 0)
            {
                try
                {
                    _output.Write(_outBuffer, 0, written);
                }
                catch
                {
                    _failed = true;
                    throw;
                }
            }
        }
        while (more);
    }

    public override void WriteByte(byte value) => Write([value]);

    public override Task WriteAsync(byte[] buffer, int offset, int count, CancellationToken cancellationToken)
    {
        ValidateBufferArguments(buffer, offset, count);
        return WriteAsync(buffer.AsMemory(offset, count), cancellationToken).AsTask();
    }

    public override async ValueTask WriteAsync(ReadOnlyMemory<byte> buffer, CancellationToken cancellationToken = default)
    {
        CheckWritable();
        cancellationToken.ThrowIfCancellationRequested();
        bool more;
        do
        {
            ReadOnlySpan<byte> span = buffer.Span;
            more = Step(ref span, isFinal: false, out int written);
            buffer = buffer.Slice(buffer.Length - span.Length);
            if (written > 0)
            {
                try
                {
                    await _output.WriteAsync(_outBuffer.AsMemory(0, written), cancellationToken).ConfigureAwait(false);
                }
                catch
                {
                    _failed = true;
                    throw;
                }
            }
        }
        while (more);
    }

    /// <summary>Flushes the underlying stream. The block being filled is not ended (see remarks).</summary>
    public override void Flush()
    {
        CheckWritable();
        _output.Flush();
    }

    public override Task FlushAsync(CancellationToken cancellationToken)
    {
        CheckWritable();
        return _output.FlushAsync(cancellationToken);
    }

    private void CheckWritable()
    {
        ObjectDisposedException.ThrowIf(_disposed, this);
        if (_failed)
        {
            throw new InvalidOperationException("The underlying write failed. Dispose the LZ4 encoder stream.");
        }
    }

    protected override void Dispose(bool disposing)
    {
        if (!_disposed && disposing)
        {
            _disposed = true;
            try
            {
                if (!_failed)
                {
                    ReadOnlySpan<byte> none = default;
                    bool more;
                    do
                    {
                        more = Step(ref none, isFinal: true, out int written);
                        _output.Write(_outBuffer, 0, written);
                    }
                    while (more);

                    _output.Flush();
                }
            }
            finally
            {
                ReturnBuffers();
                if (!_leaveOpen)
                {
                    _output.Dispose();
                }
            }
        }

        base.Dispose(disposing);
    }

    public override async ValueTask DisposeAsync()
    {
        if (!_disposed)
        {
            _disposed = true;
            try
            {
                if (!_failed)
                {
                    bool more;
                    do
                    {
                        ReadOnlySpan<byte> none = default;
                        more = Step(ref none, isFinal: true, out int written);
                        await _output.WriteAsync(_outBuffer.AsMemory(0, written)).ConfigureAwait(false);
                    }
                    while (more);

                    await _output.FlushAsync().ConfigureAwait(false);
                }
            }
            finally
            {
                ReturnBuffers();
                if (!_leaveOpen)
                {
                    await _output.DisposeAsync().ConfigureAwait(false);
                }
            }
        }

        GC.SuppressFinalize(this);
    }

    /// <summary>
    /// Runs the compressor on <paramref name="data"/> (advanced past what is consumed) into <see cref="_outBuffer"/>,
    /// whose first <paramref name="written"/> bytes are then to write. Returns true if the compressor must be called
    /// again (it has more output), after that write.
    /// </summary>
    private bool Step(ref ReadOnlySpan<byte> data, bool isFinal, out int written)
    {
        OperationStatus status = _compressor.Compress(data, _outBuffer, out int consumed, out written, isFinal);
        data = data.Slice(consumed);
        if (status != OperationStatus.DestinationTooSmall)
        {
            return false;
        }

        if (_outBuffer.Length < _compressor.OutputBound)
        {
            // first output : the buffer for the frame's blocks (a block bound), nothing written yet
            _outBuffer = ArrayPool<byte>.Shared.Rent(_compressor.OutputBound);
        }

        return true;
    }

    private void ReturnBuffers()
    {
        _compressor.Dispose();
        if (_outBuffer.Length > 0)
        {
            ArrayPool<byte>.Shared.Return(_outBuffer);
            _outBuffer = [];
        }
    }
}