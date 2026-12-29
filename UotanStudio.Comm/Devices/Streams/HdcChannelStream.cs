using UotanStudio.Comm.Protocols.Hdc;

namespace UotanStudio.Comm.Devices.Streams;

internal sealed class HdcChannelStream(HdcStream channel) : Stream
{
    /// <inheritdoc/>
    public override bool CanRead => true;

    /// <inheritdoc/>
    public override bool CanSeek => false;

    /// <inheritdoc/>
    public override bool CanWrite => true;

    /// <inheritdoc/>
    public override long Length => throw new NotSupportedException("An HDC channel has no length.");

    /// <inheritdoc/>
    public override long Position
    {
        get => throw new NotSupportedException("An HDC channel is not seekable.");
        set => throw new NotSupportedException("An HDC channel is not seekable.");
    }

    /// <inheritdoc/>
    public override void Flush()
    {
    }

    /// <inheritdoc/>
    public override int Read(byte[] buffer, int offset, int count)
    {
        ArgumentNullException.ThrowIfNull(buffer);
        var payload = channel.Read();
        if (payload is null || payload.Length == 0)
        {
            return 0;
        }

        var length = Math.Min(count, payload.Length);
        Array.Copy(payload, 0, buffer, offset, length);
        return length;
    }

    /// <inheritdoc/>
    public override void Write(byte[] buffer, int offset, int count)
    {
        ArgumentNullException.ThrowIfNull(buffer);
        channel.Write(offset == 0 && count == buffer.Length
            ? buffer
            : buffer[offset..(offset + count)]);
    }

    /// <inheritdoc/>
    public override long Seek(long offset, SeekOrigin origin)
        => throw new NotSupportedException("An HDC channel is not seekable.");

    /// <inheritdoc/>
    public override void SetLength(long value)
        => throw new NotSupportedException("An HDC channel has no length.");

    /// <inheritdoc/>
    protected override void Dispose(bool disposing)
    {
        if (disposing)
        {
            channel.Dispose();
        }

        base.Dispose(disposing);
    }
}