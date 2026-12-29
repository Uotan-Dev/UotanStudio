namespace UotanStudio.FileSystem.Erofs.Planner;

internal sealed class ErofsPlannerImageSink : IErofsPlannerDevice, IErofsPlannerByteSink
{
    private readonly byte[] _zeros;

    /// <summary>Creates the sink over the stream that receives the image.
    /// <para>在接收镜像的流之上创建出口。</para></summary>
    /// <param name="stream">Writable, seekable staging stream. <para>可写且可定位的暂存流。</para></param>
    /// <exception cref="ArgumentNullException">Thrown when <paramref name="stream"/> is <see langword="null"/>.
    /// <para><paramref name="stream"/> 为 <see langword="null"/> 时抛出。</para></exception>
    internal ErofsPlannerImageSink(Stream stream)
    {
        ArgumentNullException.ThrowIfNull(stream);
        Stream = stream;
        _zeros = new byte[ErofsLayoutConstants.MaxBlockSize];
    }

    internal Stream Stream { get; }

    internal ulong Length => (ulong)Stream.Length;

    /// <summary>Pads a tail region with zeros.
    /// <para>用零填充尾部区域。</para></summary>
    /// <param name="offset">Byte offset of the region to pad. <para>待填充区域的字节偏移。</para></param>
    /// <param name="length">Length in bytes to pad. <para>待填充的字节长度。</para></param>
    /// <param name="zeroOut">Whether zeros must be stored. <para>是否必须写入零。</para></param>
    /// <returns><see cref="ErofsPlannerStatus.Success"/> or a negative status.
    /// <para>成功为 <see cref="ErofsPlannerStatus.Success"/>，否则为负状态。</para></returns>
    public int Fallocate(ulong offset, int length, bool zeroOut)
    {
        ArgumentOutOfRangeException.ThrowIfNegative(length);
        if (length == 0)
        {
            return ErofsPlannerStatus.Success;
        }

        var remaining = length;
        var position = offset;
        while (remaining > 0)
        {
            var chunk = remaining < _zeros.Length ? remaining : _zeros.Length;
            var written = WriteAt(position, _zeros.AsSpan(0, chunk));
            if (ErofsPlannerStatus.Failed(written))
            {
                return written;
            }

            position += (ulong)chunk;
            remaining -= chunk;
        }

        return ErofsPlannerStatus.Success;
    }

    /// <summary>Writes bytes at an absolute position, extending the image when needed.
    /// <para>在绝对位置写出字节，必要时扩展镜像。</para></summary>
    /// <param name="position">Absolute byte position to write at. <para>写入的绝对字节位置。</para></param>
    /// <param name="data">Bytes to write. <para>待写出的字节。</para></param>
    /// <returns><see cref="ErofsPlannerStatus.Success"/> or a negative status.
    /// <para>成功为 <see cref="ErofsPlannerStatus.Success"/>，否则为负状态。</para></returns>
    public int Write(ulong position, ReadOnlySpan<byte> data) => WriteAt(position, data);

    /// <summary>Extends the image to a whole number of blocks without rewriting existing bytes.
    /// <para>把镜像扩展到整块而不重写既有字节。</para></summary>
    /// <param name="minimumLength">Length the image must reach. <para>镜像必须达到的长度。</para></param>
    /// <returns><see cref="ErofsPlannerStatus.Success"/> or a negative status.
    /// <para>成功为 <see cref="ErofsPlannerStatus.Success"/>，否则为负状态。</para></returns>
    internal int EnsureLength(ulong minimumLength)
    {
        if (Length >= minimumLength)
        {
            return ErofsPlannerStatus.Success;
        }

        var padding = minimumLength - Length;
        return padding > int.MaxValue
            ? ErofsPlannerStatus.InvalidArgument
            : Fallocate(Length, (int)padding, true);
    }

    private int WriteAt(ulong position, ReadOnlySpan<byte> data)
    {
        try
        {
            Stream.Seek((long)position, SeekOrigin.Begin);
            Stream.Write(data);
        }
        catch (IOException)
        {
            return ErofsPlannerStatus.InputOutput;
        }
        catch (NotSupportedException)
        {
            return ErofsPlannerStatus.NotSupported;
        }

        return ErofsPlannerStatus.Success;
    }
}