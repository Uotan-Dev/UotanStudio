using System.Buffers.Binary;
using UotanStudio.Comm.Transports.Abstractions;
using UotanStudio.Diagnostics;
using UotanStudio.Hash.Crc16Xmodem;
using UotanStudio.Hash.Digests;

namespace UotanStudio.Comm.Protocols.Hisi;

/// <summary>
/// Identifies a fixed first-stage image slot, never inferred from the USB product ID.
/// <para>标识固定的首阶段镜像目标，不能根据 USB 产品 ID 推断。</para>
/// </summary>
public enum HisiImageTarget
{
    /// <summary>HiKey960 secure USB xloader. <para>HiKey960 安全 USB xloader。</para></summary>
    HiKey960Xloader = 1
}

/// <summary>
/// Transfers trusted first-stage images over an already opened Kirin VCOM lease.
/// <para>通过已打开的麒麟 VCOM 租约传输受信首阶段镜像。</para>
/// </summary>
public sealed class HisiSession : IDisposable
{
    private const int MaxPayload = 1024;
    private readonly ICommTransport _transport;
    private Action<CancellationToken>? _prepare;
    private int _busy;
    private volatile bool _disposed;
    private bool _faulted;

    internal HisiSession(ICommTransport transport, Action<CancellationToken>? prepare = null)
    {
        _transport = transport ?? throw new ArgumentNullException(nameof(transport));
        _prepare = prepare;
    }

    /// <summary>
    /// Checks an exact, bounded image against a trusted digest before preparing the link and sending frames.
    /// Acknowledgement confirms transfer only, not signature acceptance or successful boot.
    /// <para>准备链路、发送帧之前，按受信摘要核验长度严格受限的完整镜像。应答只表示传输确认，不表示验签或启动成功。</para>
    /// </summary>
    /// <param name="target">The caller-verified board and slot. <para>调用方已核实的板型和目标。</para></param>
    /// <param name="image">Readable stream from its current position to EOF; left open. <para>从当前位置读到结尾的可读流，不由会话关闭。</para></param>
    /// <param name="length">Exact byte count, 1 through 1 MiB. <para>精确字节数，1 字节至 1 MiB。</para></param>
    /// <param name="expectedSha256">The 32-byte SHA-256 from an independently trusted source for this target.
    /// <para>从独立可信来源获得的对应目标的 32 字节 SHA-256。</para></param>
    /// <param name="confirmed">Explicit authorization for this transfer. <para>明确授权本次传输。</para></param>
    /// <param name="timeoutMs">Timeout per transport operation, 1–60000 ms. <para>每次传输读写超时，1 至 60000 毫秒。</para></param>
    /// <param name="cancellationToken">Cancellation for loading and transfer. <para>读取镜像与传输的取消令牌。</para></param>
    /// <returns>A task completing after the final acknowledgement. <para>最后一帧收到确认后完成的任务。</para></returns>
    /// <exception cref="ArgumentException">Invalid input or target. <para>参数或目标无效。</para></exception>
    /// <exception cref="InvalidOperationException">Missing authorization, busy, disposed or faulted session.
    /// <para>未授权、正忙、已释放或会话已失效。</para></exception>
    /// <exception cref="InvalidDataException">Trailing data, wrong digest or invalid reply. <para>存在多余数据、摘要不匹配或应答无效。</para></exception>
    /// <exception cref="IOException">Truncated input or link failure. <para>输入截断或链路失败。</para></exception>
    /// <exception cref="TimeoutException">The transport timed out. <para>传输超时。</para></exception>
    /// <exception cref="OperationCanceledException">Cancellation was requested. <para>请求已取消。</para></exception>
    public async Task DownloadImageAsync(HisiImageTarget target, Stream image, int length, ReadOnlyMemory<byte> expectedSha256,
        bool confirmed, int timeoutMs = 10000, CancellationToken cancellationToken = default)
    {
        ObjectDisposedException.ThrowIf(_disposed, this);
        if (!confirmed)
        {
            throw ErrorCodeTag.Tag(new InvalidOperationException("Kirin VCOM download requires explicit confirmation."),
                new ErrorCode("comm.hisi.unconfirmed"));
        }

        var address = target switch
        {
            HisiImageTarget.HiKey960Xloader => 0x00020000u,
            _ => throw new ArgumentOutOfRangeException(nameof(target))
        };
        ArgumentNullException.ThrowIfNull(image);
        if (!image.CanRead || expectedSha256.Length != Sha256.HashSizeInBytes)
        {
            throw new ArgumentException("A readable image and a 32-byte SHA-256 digest are required.");
        }

        ArgumentOutOfRangeException.ThrowIfNegativeOrZero(length);
        ArgumentOutOfRangeException.ThrowIfGreaterThan(length, 1024 * 1024);
        ArgumentOutOfRangeException.ThrowIfNegativeOrZero(timeoutMs);
        ArgumentOutOfRangeException.ThrowIfGreaterThan(timeoutMs, 60000);
        cancellationToken.ThrowIfCancellationRequested();
        if (Interlocked.Exchange(ref _busy, 1) != 0)
        {
            throw new InvalidOperationException("Another Kirin VCOM download is in progress.");
        }

        try
        {
            if (_faulted)
            {
                throw new InvalidOperationException("The Kirin VCOM session failed. Open a new lease.");
            }

            var digest = expectedSha256.ToArray();
            var snapshot = new byte[length];
            var frame = new byte[MaxPayload + 5];
            await image.ReadExactlyAsync(snapshot, cancellationToken).ConfigureAwait(false);
            if (await image.ReadAsync(frame.AsMemory(0, 1), cancellationToken).ConfigureAwait(false) != 0 ||
                !Sha256.ComputeHash(snapshot).AsSpan().SequenceEqual(digest))
            {
                throw ErrorCodeTag.Tag(new InvalidDataException("Image length or SHA-256 does not match the trusted manifest."),
                    new ErrorCode("comm.hisi.image_invalid"));
            }

            CheckActive(cancellationToken);
            _faulted = true;
            _prepare?.Invoke(cancellationToken);
            _prepare = null;
            var reply = new byte[1024];
            frame[3] = 1;
            BinaryPrimitives.WriteUInt32BigEndian(frame.AsSpan(4), (uint)length);
            BinaryPrimitives.WriteUInt32BigEndian(frame.AsSpan(8), address);
            await SendFrameAsync(frame, 0xFE, 0, 9, reply, timeoutMs, cancellationToken).ConfigureAwait(false);

            var sequence = 1;
            for (var offset = 0; offset < length; offset += MaxPayload)
            {
                var count = Math.Min(MaxPayload, length - offset);
                snapshot.AsSpan(offset, count).CopyTo(frame.AsSpan(3));
                await SendFrameAsync(frame, 0xDA, sequence++, count, reply, timeoutMs, cancellationToken).ConfigureAwait(false);
            }

            await SendFrameAsync(frame, 0xED, sequence, 0, reply, timeoutMs, cancellationToken).ConfigureAwait(false);
            _faulted = false;
        }
        catch (EndOfStreamException error) when (!_faulted)
        {
            ErrorCodeTag.Tag(error, new ErrorCode("comm.hisi.image_invalid"));
            throw;
        }
        catch (TimeoutException error) when (_faulted)
        {
            ErrorCodeTag.Tag(error, new ErrorCode("comm.hisi.timeout"));
            throw;
        }
        finally
        {
            Volatile.Write(ref _busy, 0);
        }
    }

    private async Task SendFrameAsync(byte[] frame, byte kind, int sequence, int payloadLength, byte[] reply,
        int timeoutMs, CancellationToken cancellationToken)
    {
        CheckActive(cancellationToken);
        frame[0] = kind;
        frame[1] = unchecked((byte)sequence);
        frame[2] = unchecked((byte)~sequence);
        var bodyLength = 3 + payloadLength;
        BinaryPrimitives.WriteUInt16BigEndian(frame.AsSpan(bodyLength), Crc16Xmodem.Compute(frame.AsSpan(0, bodyLength)));
        var length = bodyLength + 2;
        long written;
        try
        {
            written = await _transport.WriteAsync(frame, 0, length, timeoutMs, cancellationToken).ConfigureAwait(false);
        }
        catch (IOException error) when (ErrorCodeTag.Resolve(error) is null)
        {
            ErrorCodeTag.Tag(error, new ErrorCode("comm.hisi.write_failed"));
            throw;
        }

        CheckActive(cancellationToken);
        if (written != length)
        {
            throw ErrorCodeTag.Tag(new IOException($"Kirin VCOM wrote {written} of {length} bytes."), new ErrorCode("comm.hisi.write_failed"));
        }

        var read = await _transport.ReadAsync(reply, 0, reply.Length, timeoutMs, cancellationToken).ConfigureAwait(false);
        CheckActive(cancellationToken);
        if (read == 0)
        {
            throw ErrorCodeTag.Tag(new TimeoutException("Kirin VCOM acknowledgement timed out."), new ErrorCode("comm.hisi.timeout"));
        }

        if (read != 1 || reply[0] != 0xAA)
        {
            throw ErrorCodeTag.Tag(new InvalidDataException($"Invalid Kirin VCOM acknowledgement for frame 0x{kind:X2}, sequence {frame[1]}."),
                new ErrorCode("comm.hisi.ack_invalid"));
        }
    }

    private void CheckActive(CancellationToken cancellationToken)
    {
        cancellationToken.ThrowIfCancellationRequested();
        ObjectDisposedException.ThrowIf(_disposed, this);
        if (!_transport.IsConnected)
        {
            throw new IOException("Kirin VCOM transport is disconnected.");
        }
    }

    /// <summary>Invalidates this session without closing the lease-owned transport.
    /// <para>使会话失效，不关闭租约所有的传输。</para></summary>
    public void Dispose() => _disposed = true;
}