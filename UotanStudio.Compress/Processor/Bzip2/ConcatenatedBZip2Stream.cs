using UotanStudio.Compress.Processor.Bzip2.Internal;

namespace UotanStudio.Compress.Processor.Bzip2;

/// <summary>
/// Readable stream that walks every concatenated bzip2 stream in a source, so one decoder instance hides the
/// per-chunk stream boundaries the parallel encoder produces.
/// <para>可读流，遍历源中所有串接的 bzip2 流，使单个解码器实例对并行编码器产生的分块流边界保持透明。</para>
/// </summary>
/// <remarks>
/// The vendored <see cref="BZip2InputStream"/> decodes exactly one stream and stops at its trailer. Each time it
/// ends, this wrapper asks the source whether further bytes exist and, when they do, attaches a fresh decoder to the
/// same source, which is the layout the parallel encoder writes. Buffer ownership stays here: disposing this stream
/// disposes the source, which in turn is the buffering layer the facade created.
/// <para>vendored 的 <see cref="BZip2InputStream"/> 只解码一个流并在其尾部停止。每当它结束，本包装就会询问源是否
/// 还有后续字节，若有则在同一源上接上新解码器，这正是并行编码器写出的布局。缓冲区所有权留在本类型：释放本流会
/// 释放源，而源正是门面创建的缓冲层。</para>
/// </remarks>
internal sealed class ConcatenatedBZip2Stream : Stream
{
    /// <summary>Size of the read buffer handed to callers.
    /// <para>交给调用方的读取缓冲区大小。</para></summary>
    private const int BufferSize = 64 * 1024;

    private readonly Stream _source;
    private readonly bool _followConcatenation;
    private BZip2InputStream? _decoder;
    private bool _disposed;
    private bool _exhausted;

    /// <summary>
    /// Initializes the reader over a source positioned at the first stream's magic.
    /// <para>在定位到首个流魔数的源上初始化读取器。</para>
    /// </summary>
    /// <param name="source">Readable bzip2 payload; ownership transfers to this instance.
    /// <para>可读的 bzip2 数据；所有权转移给本实例。</para></param>
    /// <param name="followConcatenation"><see langword="true"/> to keep decoding following streams, which is what the
    /// parallel encoder writes; <see langword="false"/> to end after the first stream so trailing bytes stay visible to
    /// the caller, which is the strict framing untrusted patch streams require.
    /// <para>为 <see langword="true"/> 时继续解码后续流，即并行编码器写出的形态；为 <see langword="false"/> 时在首个流
    /// 结束处停止，使尾随字节对调用方可见，这是不可信补丁流所需的严格成帧。</para></param>
    internal ConcatenatedBZip2Stream(Stream source, bool followConcatenation = true)
    {
        _source = source;
        _followConcatenation = followConcatenation;
    }

    /// <inheritdoc/>
    public override bool CanRead => !_disposed;

    /// <inheritdoc/>
    public override bool CanSeek => false;

    /// <inheritdoc/>
    public override bool CanWrite => false;

    /// <inheritdoc/>
    public override long Length => throw new NotSupportedException("A concatenated bzip2 stream has no known length.");

    /// <inheritdoc/>
    public override long Position
    {
        get => throw new NotSupportedException("A concatenated bzip2 stream has no seekable position.");
        set => throw new NotSupportedException("A concatenated bzip2 stream has no seekable position.");
    }

    /// <inheritdoc/>
    public override void Flush()
    {
    }

    /// <inheritdoc/>
    public override int Read(byte[] buffer, int offset, int count)
    {
        ArgumentNullException.ThrowIfNull(buffer);
        ArgumentOutOfRangeException.ThrowIfNegative(offset);
        ArgumentOutOfRangeException.ThrowIfNegative(count);
        ArgumentOutOfRangeException.ThrowIfGreaterThan(count, buffer.Length - offset);
        return Read(buffer.AsSpan(offset, count));
    }

    /// <inheritdoc/>
    public override int Read(Span<byte> buffer)
    {
        ObjectDisposedException.ThrowIf(_disposed, this);
        if (buffer.IsEmpty)
        {
            return 0;
        }

        var total = 0;
        while (total < buffer.Length)
        {
            if (_decoder is null)
            {
                var opened = _exhausted ? false : TryOpenNextStream();
                if (!opened)
                {
                    break;
                }
            }

            var read = _decoder!.Read(buffer[total..]);
            if (read > 0)
            {
                total += read;
                continue;
            }

            _decoder!.Dispose();
            _decoder = null;
            if (!_followConcatenation)
            {
                _exhausted = true;
            }
        }

        return total;
    }

    /// <inheritdoc/>
    public override long Seek(long offset, SeekOrigin origin) => throw new NotSupportedException("A concatenated bzip2 stream cannot seek.");

    /// <inheritdoc/>
    public override void SetLength(long value) => throw new NotSupportedException("A concatenated bzip2 stream cannot resize.");

    /// <inheritdoc/>
    public override void Write(byte[] buffer, int offset, int count) => throw new NotSupportedException("A concatenated bzip2 stream is read-only.");

    /// <inheritdoc/>
    protected override void Dispose(bool disposing)
    {
        if (!_disposed)
        {
            _disposed = true;
            if (disposing)
            {
                _decoder?.Dispose();
                _source.Dispose();
            }
        }

        base.Dispose(disposing);
    }

    /// <summary>
    /// Attaches a decoder to the next concatenated stream, or reports that the payload is finished.
    /// <para>为下一个串接流接上解码器，或报告载荷已结束。</para>
    /// </summary>
    /// <returns><see langword="true"/> when a decoder was attached; <see langword="false"/> at end of payload.
    /// <para>接上解码器时为 <see langword="true"/>；载荷结束时为 <see langword="false"/>。</para></returns>
    /// <exception cref="BZip2Exception">The next stream's magic is malformed.
    /// <para>下一个流的魔数格式错误。</para></exception>
    private bool TryOpenNextStream()
    {
        var probe = new byte[4];
        var read = 0;
        while (read < probe.Length)
        {
            var got = _source.Read(probe, read, probe.Length - read);
            if (got <= 0)
            {
                break;
            }

            read += got;
        }

        if (read == 0)
        {
            _exhausted = true;
            return false;
        }

        if (read < probe.Length || probe[0] != 0x42 || probe[1] != 0x5A || probe[2] != 0x68)
        {
            throw new BZip2Exception("BZip2 input stream bad block header");
        }

        var replay = new PrefixedReadStream(probe.AsSpan(0, read).ToArray(), _source);
        _decoder = new BZip2InputStream(replay) { IsStreamOwner = false };
        return true;
    }
}