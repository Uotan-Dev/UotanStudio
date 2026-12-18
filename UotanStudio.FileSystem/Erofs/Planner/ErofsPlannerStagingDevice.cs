namespace UotanStudio.FileSystem.Erofs.Planner;

/// <summary>
/// Zero-filling device that pads blocks by writing into a staging stream: the padding goes out of a reusable
/// zero buffer, and a punch-hole shortcut is unnecessary because padding bytes are always requested
/// zero-filled.
/// <para>通过写入暂存流来填充块的零填充设备：填充经复用的零缓冲写出；由于填充字节总被要求为零，
/// 打洞快捷路径并不需要。</para>
/// </summary>
internal sealed class ErofsPlannerStagingDevice : IErofsPlannerDevice
{
    private readonly Stream _stream;
    private readonly byte[] _zeros;

    /// <summary>Creates the device over the stream that receives the image.
    /// <para>在接收镜像的流之上创建设备。</para></summary>
    /// <param name="stream">Writable, seekable staging stream. <para>可写且可定位的暂存流。</para></param>
    /// <param name="zeroChunkSize">Size of the reusable zero buffer, which bounds each padding write.
    /// <para>复用的零缓冲大小，它限制每次填充写出的长度。</para></param>
    /// <exception cref="ArgumentNullException">Thrown when <paramref name="stream"/> is
    /// <see langword="null"/>. <para><paramref name="stream"/> 为 <see langword="null"/> 时抛出。</para></exception>
    /// <exception cref="ArgumentOutOfRangeException">Thrown when <paramref name="zeroChunkSize"/> is not
    /// positive. <para><paramref name="zeroChunkSize"/> 非正时抛出。</para></exception>
    internal ErofsPlannerStagingDevice(Stream stream, int zeroChunkSize = ErofsLayoutConstants.MaxBlockSize)
    {
        ArgumentNullException.ThrowIfNull(stream);
        if (zeroChunkSize <= 0)
        {
            throw new ArgumentOutOfRangeException(nameof(zeroChunkSize), zeroChunkSize,
                "The zero chunk size must be positive.");
        }

        _stream = stream;
        _zeros = new byte[zeroChunkSize];
    }

    /// <inheritdoc/>
    public int Fallocate(ulong offset, int length, bool zeroOut)
    {
        ArgumentOutOfRangeException.ThrowIfNegative(length);
        if (length == 0)
        {
            return ErofsPlannerStatus.Success;
        }

        try
        {
            _stream.Seek((long)offset, SeekOrigin.Begin);
        }
        catch (IOException)
        {
            return ErofsPlannerStatus.InputOutput;
        }

        // The whole padding is written through the zero buffer; a short write becomes the I/O failure status.
        // 全部填充经零缓冲写出；短写转为输入输出失败状态。
        var remaining = length;
        while (remaining > 0)
        {
            var chunk = remaining < _zeros.Length ? remaining : _zeros.Length;
            var before = _stream.Position;
            _stream.Write(_zeros, 0, chunk);
            var written = _stream.Position - before;
            if (written != chunk)
            {
                return ErofsPlannerStatus.InputOutput;
            }

            remaining -= chunk;
        }

        return ErofsPlannerStatus.Success;
    }
}