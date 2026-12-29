using System.Buffers;

namespace UotanStudio.Compress.Shared.Streams;

internal sealed class PooledWriteStream : Stream
{
    private const int InitialCapacity = 16 * 1024;

    private readonly int _softLimit;
    private byte[] _buffer;
    private int _length;

    /// <summary>
    /// Initializes a stream holding a pooled buffer sized for short outputs.
    /// <para>初始化持有池化缓冲的流，缓冲初始容量按短输出设定。</para>
    /// </summary>
    /// <param name="softLimit">Capacity the growth policy aims at once the initial buffer is exceeded; a limit
    /// below the initial capacity is raised to it, and a write that needs more still grows past it.
    /// <para>初始缓冲被超越后增长策略瞄准的容量；小于初始容量时提升到初始容量，写入需要更多空间时仍会越过它增长。</para>
    /// </param>
    internal PooledWriteStream(int softLimit)
    {
        _softLimit = Math.Max(softLimit, InitialCapacity);
        _buffer = ArrayPool<byte>.Shared.Rent(InitialCapacity);
    }

    internal byte[] Buffer => _buffer;

    internal int WrittenLength => _length;

    /// <inheritdoc/>
    public override bool CanRead => false;

    /// <inheritdoc/>
    public override bool CanSeek => false;

    /// <inheritdoc/>
    public override bool CanWrite => true;

    /// <inheritdoc/>
    public override long Length => _length;

    /// <inheritdoc/>
    public override long Position
    {
        get => _length;
        set => throw new NotSupportedException();
    }

    /// <inheritdoc/>
    public override void Flush()
    {
    }

    /// <inheritdoc/>
    public override void Write(byte[] buffer, int offset, int count)
        => Write(new ReadOnlySpan<byte>(buffer, offset, count));

    /// <inheritdoc/>
    public override void Write(ReadOnlySpan<byte> buffer)
    {
        EnsureCapacity(buffer.Length);
        buffer.CopyTo(_buffer.AsSpan(_length));
        _length += buffer.Length;
    }

    /// <inheritdoc/>
    public override void WriteByte(byte value)
    {
        EnsureCapacity(1);
        _buffer[_length++] = value;
    }

    /// <inheritdoc/>
    public override int Read(byte[] buffer, int offset, int count) => throw new NotSupportedException();

    /// <inheritdoc/>
    public override long Seek(long offset, SeekOrigin origin) => throw new NotSupportedException();

    /// <inheritdoc/>
    public override void SetLength(long value) => throw new NotSupportedException();

    /// <inheritdoc/>
    protected override void Dispose(bool disposing)
    {
        if (disposing && _buffer.Length > 0)
        {
            ArrayPool<byte>.Shared.Return(_buffer);
            _buffer = [];
        }

        base.Dispose(disposing);
    }

    private void EnsureCapacity(int additional)
    {
        if (additional > int.MaxValue - _length)
        {
            throw new InvalidDataException("The chunk output exceeds the supported size.");
        }

        var required = _length + additional;
        if (required <= _buffer.Length)
        {
            return;
        }

        var target = Math.Max(required, Math.Min(_softLimit, _buffer.Length * 2));
        var replacement = ArrayPool<byte>.Shared.Rent(target);
        _buffer.AsSpan(0, _length).CopyTo(replacement);
        ArrayPool<byte>.Shared.Return(_buffer);
        _buffer = replacement;
    }
}