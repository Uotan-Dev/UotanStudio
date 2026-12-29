using System.Buffers;

namespace UotanStudio.Compress.Shared.IO;

internal static class ExactCopy
{
    /// <summary>Copies exactly the specified byte count from <paramref name="source"/> to <paramref name="destination"/>.
    /// <para>从 <paramref name="source"/> 精确复制指定字节数到 <paramref name="destination"/>。</para></summary>
    /// <param name="source">Readable stream positioned at the first byte of the region; it is not closed.
    /// <para>定位到待复制区域首字节、可读的源流；不会被关闭。</para></param>
    /// <param name="destination">Writable stream receiving the copied bytes; it is not flushed and not closed.
    /// <para>接收复制字节的可写目标流；不会被刷新，也不会被关闭。</para></param>
    /// <param name="count">Exact number of bytes to copy; zero writes nothing and completes immediately.
    /// <para>需要复制的精确字节数；为 0 时不写入任何内容并立即完成。</para></param>
    /// <exception cref="ArgumentNullException"><paramref name="source"/> or <paramref name="destination"/> is <see langword="null"/>.
    /// <para><paramref name="source"/> 或 <paramref name="destination"/> 为 <see langword="null"/>。</para></exception>
    /// <exception cref="ArgumentOutOfRangeException"><paramref name="count"/> is negative.
    /// <para><paramref name="count"/> 为负数。</para></exception>
    /// <exception cref="EndOfStreamException"><paramref name="source"/> ended before <paramref name="count"/> bytes were copied.
    /// <para><paramref name="source"/> 在复制满 <paramref name="count"/> 字节之前已经结束。</para></exception>
    public static void Exactly(Stream source, Stream destination, long count)
    {
        ArgumentNullException.ThrowIfNull(source);
        ArgumentNullException.ThrowIfNull(destination);
        ArgumentOutOfRangeException.ThrowIfNegative(count);

        var buffer = ArrayPool<byte>.Shared.Rent(81920);
        try
        {
            while (count > 0)
            {
                var read = source.Read(buffer, 0, (int)Math.Min(count, buffer.Length));
                if (read == 0)
                {
                    throw new EndOfStreamException("The source stream ended before the requested byte count was copied.");
                }

                destination.Write(buffer, 0, read);
                count -= read;
            }
        }
        finally
        {
            ArrayPool<byte>.Shared.Return(buffer);
        }
    }

    internal const int BufferBytes = 128 * 1024;

    /// <summary>Reads <paramref name="source"/> to its end and writes every byte to <paramref name="destination"/>.
    /// <para>把 <paramref name="source"/> 读到末尾，并把每个字节写入 <paramref name="destination"/>。</para></summary>
    /// <param name="source">Readable source; not closed by this call.
    /// <para>可读源；本调用不会关闭它。</para></param>
    /// <param name="destination">Writable sink; not flushed and not closed by this call.
    /// <para>可写目标；本调用不会刷新也不会关闭它。</para></param>
    /// <param name="cancellationToken">Checked before each read; a pending decode stops between chunks.
    /// <para>每次读取前检查；挂起的解码在块之间停止。</para></param>
    /// <exception cref="ArgumentNullException"><paramref name="source"/> or <paramref name="destination"/> is <see langword="null"/>.
    /// <para><paramref name="source"/> 或 <paramref name="destination"/> 为 <see langword="null"/>。</para></exception>
    /// <exception cref="OperationCanceledException"><paramref name="cancellationToken"/> was cancelled.
    /// <para><paramref name="cancellationToken"/> 已被取消。</para></exception>
    internal static void ToEnd(Stream source, Stream destination, CancellationToken cancellationToken = default)
    {
        ArgumentNullException.ThrowIfNull(source);
        ArgumentNullException.ThrowIfNull(destination);
        var buffer = ArrayPool<byte>.Shared.Rent(BufferBytes);
        try
        {
            while (true)
            {
                cancellationToken.ThrowIfCancellationRequested();
                var read = source.Read(buffer, 0, buffer.Length);
                if (read == 0)
                {
                    return;
                }

                destination.Write(buffer, 0, read);
            }
        }
        finally
        {
            ArrayPool<byte>.Shared.Return(buffer);
        }
    }
}