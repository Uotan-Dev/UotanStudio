namespace UotanStudio.FileSystem.Erofs.Planner;

/// <summary>
/// The single byte outlet of a planned build: a seekable staging stream that both pads flushed blocks
/// (<see cref="IErofsPlannerDevice"/>, <c>erofs_io_fallocate</c>) and receives the explicit byte areas the
/// superblock, inode, directory and xattr modules own (<see cref="IErofsPlannerByteSink"/>,
/// <c>erofs_io_pwrite</c>). One instance per build; the tree driver and the superblock planner share it so no
/// module can write through a different stream than the buffer manager pads.
/// <para>一次规划构建的唯一字节出口：既可定位的暂存流，既填充刷出的块（<see cref="IErofsPlannerDevice"/>，
/// <c>erofs_io_fallocate</c>），也接收超级块、inode、目录与 xattr 模块拥有的显式字节区
/// （<see cref="IErofsPlannerByteSink"/>，<c>erofs_io_pwrite</c>）。每次构建一个实例；树驱动与超级块规划器共用它，
/// 因此任何模块都不可能写到缓冲管理器填充之外的另一个流。</para>
/// </summary>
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

    /// <summary>Staging stream the image is written to, also handed to modules that need a stream.
    /// <para>镜像写入的暂存流，同时也交给需要流的模块。</para></summary>
    internal Stream Stream { get; }

    /// <summary>Current image length in bytes (<c>erofs_dev_resize</c> reads the same size).
    /// <para>当前镜像字节长度（<c>erofs_dev_resize</c> 读取同一尺寸）。</para></summary>
    internal ulong Length => (ulong)Stream.Length;

    /// <summary>Pads a tail region with zeros, mirroring <c>erofs_io_fallocate(..., zeroout=true)</c>.
    /// <para>用零填充尾部区域，对应 <c>erofs_io_fallocate(..., zeroout=true)</c>。</para></summary>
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

    /// <summary>Writes bytes at an absolute position, extending the image when needed
    /// (<c>erofs_io_pwrite</c>). <para>在绝对位置写出字节，必要时扩展镜像（<c>erofs_io_pwrite</c>）。</para></summary>
    /// <param name="position">Absolute byte position to write at. <para>写入的绝对字节位置。</para></param>
    /// <param name="data">Bytes to write. <para>待写出的字节。</para></param>
    /// <returns><see cref="ErofsPlannerStatus.Success"/> or a negative status.
    /// <para>成功为 <see cref="ErofsPlannerStatus.Success"/>，否则为负状态。</para></returns>
    public int Write(ulong position, ReadOnlySpan<byte> data) => WriteAt(position, data);

    /// <summary>Extends the image to a whole number of blocks without rewriting existing bytes
    /// (the zero-fill half of <c>erofs_dev_resize</c>).
    /// <para>把镜像扩展到整块而不重写既有字节（<c>erofs_dev_resize</c> 的零填充一半）。</para></summary>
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