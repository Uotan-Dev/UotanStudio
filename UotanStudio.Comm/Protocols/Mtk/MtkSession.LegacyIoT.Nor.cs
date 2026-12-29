using System.Buffers.Binary;
using UotanStudio.Comm.Protocols.Mtk.Profile;

namespace UotanStudio.Comm.Protocols.Mtk;

public sealed partial class MtkSession
{
    private const int IoTNorPacketSize = 4096;

    /// <summary>Reads a Legacy IoT NOR range, verifying each packet before publishing it. Failure may leave partial output.
    /// <para>逐包校验后输出 Legacy IoT NOR 范围。失败时可能留下部分输出。</para></summary>
    /// <param name="offset">Nonnegative byte offset.<para>非负字节偏移。</para></param>
    /// <param name="length">Positive byte count within capacity.<para>容量内的正数字节数。</para></param>
    /// <param name="destination">Caller-owned writable stream.<para>调用方持有的可写流。</para></param>
    /// <param name="timeoutMs">Transfer deadline from 1 ms to 24 hours.<para>1 毫秒至 24 小时的传输期限。</para></param>
    /// <param name="progress">Cumulative verified and acknowledged bytes.<para>已校验并确认的累计字节数。</para></param>
    /// <param name="cancellationToken">Operation cancellation.<para>操作取消令牌。</para></param>
    /// <returns>A task completing after the last acknowledgement.<para>最后一次确认后完成的任务。</para></returns>
    public Task ReadLegacyIoTNorAsync(long offset, long length, Stream destination, int timeoutMs = 120000,
        IProgress<long>? progress = null, CancellationToken cancellationToken = default) =>
        TransferLegacyIoTNorAsync(false, offset, length, destination, timeoutMs, progress, cancellationToken);

    /// <summary>Writes an explicitly confirmed Legacy IoT NOR range without padding, erase, retry or readback.
    /// <para>写入明确确认的 Legacy IoT NOR 范围，不填充、擦除、重试或回读。</para></summary>
    /// <param name="offset">Nonnegative byte offset aligned to 512.<para>按 512 字节对齐的非负偏移。</para></param>
    /// <param name="length">Positive multiple of 512 within capacity.<para>容量内 512 字节的正整数倍。</para></param>
    /// <param name="source">Caller-owned readable, seekable stream at the first byte to write.
    /// <para>定位到首个待写字节的调用方可读、可定位流。</para></param>
    /// <param name="confirmed">Explicit consent to overwrite this range.<para>明确同意覆盖此范围。</para></param>
    /// <param name="timeoutMs">Transfer deadline from 1 ms to 24 hours.<para>1 毫秒至 24 小时的传输期限。</para></param>
    /// <param name="progress">Cumulative bytes acknowledged by the agent.<para>代理已确认的累计字节数。</para></param>
    /// <param name="cancellationToken">Operation cancellation.<para>操作取消令牌。</para></param>
    /// <returns>A task completing after the last CONT response.<para>最后一次 CONT 应答后完成的任务。</para></returns>
    /// <exception cref="InvalidOperationException">The write was not confirmed or the session is not ready.
    /// <para>写入未确认或会话未就绪。</para></exception>
    public Task WriteLegacyIoTNorAsync(long offset, long length, Stream source, bool confirmed, int timeoutMs = 120000,
        IProgress<long>? progress = null, CancellationToken cancellationToken = default)
    {
        if (!confirmed)
        {
            throw new InvalidOperationException("Legacy IoT NOR writes require explicit confirmation.");
        }
        return TransferLegacyIoTNorAsync(true, offset, length, source, timeoutMs, progress, cancellationToken);
    }

    private async Task TransferLegacyIoTNorAsync(bool write, long offset, long length, Stream stream, int timeoutMs,
        IProgress<long>? progress, CancellationToken cancellationToken)
    {
        ArgumentNullException.ThrowIfNull(stream);
        ArgumentOutOfRangeException.ThrowIfNegative(offset);
        ArgumentOutOfRangeException.ThrowIfNegativeOrZero(length);
        ValidateXmlSetupTimeout(timeoutMs);
        await _operation.WaitAsync(cancellationToken).ConfigureAwait(false);
        try
        {
            RequireState(MtkSessionState.LegacyIoTStorageReady);
            var storage = LegacyIoTStorage;
            if (storage is null || !MtkChipCatalog.SupportsLegacyIoT(storage.HardwareCode)
                || storage.CapacityBytes is <= 0 or > uint.MaxValue)
            {
                throw new InvalidOperationException("The Legacy IoT NOR inventory is unavailable or unsupported.");
            }
            if (offset >= storage.CapacityBytes || (write && offset % 512 != 0))
            {
                throw new ArgumentOutOfRangeException(nameof(offset));
            }
            if (length > storage.CapacityBytes - offset || (write && length % 512 != 0))
            {
                throw new ArgumentOutOfRangeException(nameof(length));
            }
            if (write ? !stream.CanRead || !stream.CanSeek : !stream.CanWrite)
            {
                throw new ArgumentException("A readable seekable source or a writable destination is required.", nameof(stream));
            }
            if (write)
            {
                var position = stream.Position;
                var size = stream.Length;
                if (position < 0 || position > size || length > size - position)
                {
                    throw new EndOfStreamException("The source cannot supply the requested NOR range.");
                }
            }
            var header = BuildIoTNorHeader(write, storage.HardwareCode, offset, length);
            cancellationToken.ThrowIfCancellationRequested();
            using var deadline = CancellationTokenSource.CreateLinkedTokenSource(cancellationToken);
            deadline.CancelAfter(timeoutMs);
            try
            {
                await WriteAsync(header, _timeoutMs, deadline.Token).ConfigureAwait(false);
                await RequireLegacyByteAsync(0x5A, "IoT NOR header", deadline.Token).ConfigureAwait(false);
                await ExchangeIoTNorPacketsAsync(write, stream, length, progress, deadline.Token).ConfigureAwait(false);
            }
            catch (OperationCanceledException error) when (deadline.IsCancellationRequested && !cancellationToken.IsCancellationRequested)
            {
                FaultLegacyIoT();
                throw new TimeoutException("The Legacy IoT NOR transfer deadline expired.", error);
            }
            catch
            {
                FaultLegacyIoT();
                throw;
            }
        }
        finally
        {
            _operation.Release();
        }
    }

    private static byte[] BuildIoTNorHeader(bool write, ushort hardwareCode, long offset, long length)
    {
        var header = new byte[write ? 23 : hardwareCode == 0x6261 ? 14 : 13];
        if (write)
        {
            header[0] = 0x62;
            header[1] = 0x20;
            header[2] = 8;
            BinaryPrimitives.WriteUInt64BigEndian(header.AsSpan(3), (ulong)offset);
            BinaryPrimitives.WriteUInt64BigEndian(header.AsSpan(11), (ulong)length);
        }
        else
        {
            header[0] = 0xD6;
            BinaryPrimitives.WriteUInt32BigEndian(header.AsSpan(^12), (uint)offset);
            BinaryPrimitives.WriteUInt32BigEndian(header.AsSpan(^8), (uint)length);
        }
        BinaryPrimitives.WriteUInt32BigEndian(header.AsSpan(^4), IoTNorPacketSize);
        return header;
    }

    private async Task ExchangeIoTNorPacketsAsync(bool write, Stream stream, long length, IProgress<long>? progress,
        CancellationToken token)
    {
        var buffer = new byte[IoTNorPacketSize];
        var checksum = new byte[2];
        byte[] ack = [0x5A];
        long completed = 0;
        while (completed < length)
        {
            token.ThrowIfCancellationRequested();
            var count = (int)Math.Min(buffer.Length, length - completed);
            if (write)
            {
                await stream.ReadExactlyAsync(buffer.AsMemory(0, count), token).ConfigureAwait(false);
                BinaryPrimitives.WriteUInt16BigEndian(checksum, LegacySum(buffer.AsSpan(0, count)));
                await WriteAsync(ack, _timeoutMs, token).ConfigureAwait(false);
                await WriteAsync(buffer, count, _timeoutMs, token).ConfigureAwait(false);
                await WriteAsync(checksum, _timeoutMs, token).ConfigureAwait(false);
                await RequireLegacyByteAsync(0x69, "IoT NOR write packet", token).ConfigureAwait(false);
            }
            else
            {
                await ReadIntoAsync(buffer, count, _timeoutMs, token).ConfigureAwait(false);
                await ReadIntoAsync(checksum, 2, _timeoutMs, token).ConfigureAwait(false);
                if (BinaryPrimitives.ReadUInt16BigEndian(checksum) != LegacySum(buffer.AsSpan(0, count)))
                {
                    throw new MtkProtocolException("The Legacy IoT NOR packet checksum does not match.");
                }
                await stream.WriteAsync(buffer.AsMemory(0, count), token).ConfigureAwait(false);
                await WriteAsync(ack, _timeoutMs, token).ConfigureAwait(false);
            }
            completed += count;
            progress?.Report(completed);
            token.ThrowIfCancellationRequested();
            ThrowIfDisposed();
        }
    }
}