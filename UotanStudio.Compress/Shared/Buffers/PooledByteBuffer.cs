using System.Buffers;

namespace UotanStudio.Compress.Shared.Buffers;

internal sealed class PooledByteBuffer : IDisposable
{
    private const int MinimumCapacity = 256 * 1024;

    private static readonly int MaximumCapacity = Array.MaxLength;

    private byte[]? _buffer;
    private int _length;
    private bool _disposed;

    /// <summary>Creates a buffer whose first rent is at least <paramref name="initialCapacity"/> bytes.
    /// <para>创建首租容量不小于 <paramref name="initialCapacity"/> 字节的缓冲。</para>
    /// </summary>
    /// <param name="initialCapacity">Expected decoded length, used only to pick the first rent; a wrong guess costs one
    /// extra growth and never changes the result. <para>预期解码长度，仅用于决定首次租用；估计错误只多一次增长，
    /// 不会改变结果。</para></param>
    /// <exception cref="ArgumentOutOfRangeException"><paramref name="initialCapacity"/> is negative.
    /// <para><paramref name="initialCapacity"/> 为负数。</para></exception>
    public PooledByteBuffer(int initialCapacity = 0)
    {
        ArgumentOutOfRangeException.ThrowIfNegative(initialCapacity);
        var capacity = Math.Clamp(initialCapacity, MinimumCapacity, MaximumCapacity);
        _buffer = ArrayPool<byte>.Shared.Rent(capacity);
    }

    /// <summary>
    /// Creates a buffer whose first rent is sized from the compressed length, so a decode that expands by the ratio the
    /// format usually shows reaches its final size in one rent.
    /// <para>创建首租容量由压缩长度推得的缓冲，使按该格式常见膨胀比展开的解码一次租用即达最终尺寸。</para>
    /// </summary>
    /// <param name="compressedLength">Length of the compressed frame being decoded.
    /// <para>正在解码的压缩帧长度。</para></param>
    /// <param name="expectedRatio">Assumed plaintext-to-compressed ratio; a wrong guess costs one or more growth steps and
    /// never changes the result. <para>假定的明文与压缩比；估计错误只多出若干次增长，不改变结果。</para></param>
    /// <returns>A buffer whose first capacity is roughly <paramref name="compressedLength"/> times
    /// <paramref name="expectedRatio"/>. <para>首租容量约为 <paramref name="compressedLength"/> 乘以
    /// <paramref name="expectedRatio"/> 的缓冲。</para></returns>
    /// <exception cref="ArgumentOutOfRangeException">Either argument is negative.
    /// <para>任一参数为负数。</para></exception>
    public static PooledByteBuffer ForCompressedLength(int compressedLength, double expectedRatio = 4.0)
    {
        ArgumentOutOfRangeException.ThrowIfNegative(compressedLength);
        ArgumentOutOfRangeException.ThrowIfNegativeOrZero(expectedRatio);
        var guess = compressedLength == 0
            ? MinimumCapacity
            : (int)Math.Min(compressedLength * expectedRatio, MaximumCapacity);
        return new PooledByteBuffer(Math.Max(guess, MinimumCapacity));
    }

    /// <summary>Bytes written into the buffer so far. <para>迄今写入缓冲的字节数。</para></summary>
    public int Length
    {
        get
        {
            ObjectDisposedException.ThrowIf(_disposed, this);
            return _length;
        }
    }

    /// <summary>
    /// Appends the readable remainder of <paramref name="source"/> to the buffer, growing it when it fills.
    /// <para>把 <paramref name="source"/> 可读的剩余内容追加到缓冲，写满时扩容。</para>
    /// </summary>
    /// <param name="source">Readable source drained to its end; it is not closed.
    /// <para>读取到末尾的可读源；不会被关闭。</para></param>
    /// <exception cref="ArgumentNullException"><paramref name="source"/> is <see langword="null"/>.
    /// <para><paramref name="source"/> 为 <see langword="null"/>。</para></exception>
    /// <exception cref="ObjectDisposedException">This buffer was already returned to the pool.
    /// <para>本缓冲已归还数组池。</para></exception>
    /// <exception cref="InvalidOperationException">The output would exceed <see cref="MaximumCapacity"/>.
    /// <para>输出将超出 <see cref="MaximumCapacity"/>。</para></exception>
    public void Drain(Stream source)
    {
        ArgumentNullException.ThrowIfNull(source);
        ObjectDisposedException.ThrowIf(_disposed, this);

        while (true)
        {
            EnsureWritable();
            var buffer = _buffer!;
            var read = source.Read(buffer, _length, buffer.Length - _length);
            if (read <= 0)
            {
                return;
            }

            _length += read;
        }
    }

    /// <summary>
    /// Returns the decoded bytes as an exact-size array, copying once out of the pooled storage, and returns that
    /// storage to the pool. <para>把解码字节作为尺寸恰好的数组返回（从池化存储拷贝一次），并把该存储归还数组池。</para>
    /// </summary>
    /// <returns>A new array of exactly <see cref="Length"/> bytes. <para>恰好 <see cref="Length"/> 字节的新数组。</para></returns>
    /// <exception cref="ObjectDisposedException">This buffer was already released.
    /// <para>本缓冲已释放。</para></exception>
    public byte[] ToExactArray()
    {
        ObjectDisposedException.ThrowIf(_disposed, this);
        var result = _length == 0
            ? []
            : GC.AllocateUninitializedArray<byte>(_length);
        if (_length > 0)
        {
            _buffer.AsSpan(0, _length).CopyTo(result);
        }

        Release();
        return result;
    }

    /// <summary>Returns the pooled storage without producing a result; safe to call more than once.
    /// <para>归还池化存储而不产出结果；可安全多次调用。</para>
    /// </summary>
    public void Dispose()
    {
        if (_disposed)
        {
            return;
        }

        Release();
    }

    private void EnsureWritable()
    {
        var buffer = _buffer!;
        if (_length < buffer.Length)
        {
            return;
        }

        if (buffer.Length >= MaximumCapacity)
        {
            throw new InvalidOperationException(
                $"The decoded output reached the {MaximumCapacity} byte ceiling this buffer can hold.");
        }

        var grown = ArrayPool<byte>.Shared.Rent(checked(Math.Min(buffer.Length * 2, MaximumCapacity)));
        buffer.AsSpan(0, _length).CopyTo(grown);
        ArrayPool<byte>.Shared.Return(buffer);
        _buffer = grown;
    }

    private void Release()
    {
        _disposed = true;
        var buffer = _buffer;
        _buffer = null;
        _length = 0;
        if (buffer is not null)
        {
            ArrayPool<byte>.Shared.Return(buffer);
        }
    }
}