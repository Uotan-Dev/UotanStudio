using UotanStudio.Comm.Protocols.Hdc;

namespace UotanStudio.Comm.Devices.Streams;

/// <summary>
/// Adapts an HDС task channel to the byte-oriented shape a stream borrower expects, so HarmonyOS channels reach the
/// same <see cref="IDeviceStreamSession"/> surface as ADB services.
/// <para>把 HDC 任务通道适配为借用方期待的面向字节形态，使鸿蒙通道与 ADB 服务落到同一个
/// <see cref="IDeviceStreamSession"/> 面上。</para>
/// </summary>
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