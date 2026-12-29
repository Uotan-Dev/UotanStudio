using System.Buffers;
using System.Buffers.Binary;
using UotanStudio.Comm.Transports.Abstractions;

namespace UotanStudio.Comm.Protocols.Mtk;

internal sealed class MtkXFlashChannel
{
    private const uint Magic = 0xFEEEEEEF;
    private const int StreamChunkLength = 32 * 1024;
    private readonly ICommTransport _transport;
    private readonly int _timeoutMs;
    private readonly int _maximumPayload;

    internal MtkXFlashChannel(ICommTransport transport, int timeoutMs = 5000, int maximumPayload = 1024 * 1024)
    {
        ArgumentNullException.ThrowIfNull(transport);
        ArgumentOutOfRangeException.ThrowIfNegativeOrZero(timeoutMs);
        ArgumentOutOfRangeException.ThrowIfNegativeOrZero(maximumPayload);
        ArgumentOutOfRangeException.ThrowIfGreaterThan(maximumPayload, 16 * 1024 * 1024);
        _transport = transport;
        _timeoutMs = timeoutMs;
        _maximumPayload = maximumPayload;
    }

    internal bool IsFaulted { get; private set; }

    internal async Task SendStreamAsync(uint dataType, Stream source, int length,
        IProgress<long>? progress, CancellationToken cancellationToken)
    {
        ValidateSource(source, length);
        RequireReady(cancellationToken);
        var header = new byte[12];
        BinaryPrimitives.WriteUInt32LittleEndian(header, Magic);
        BinaryPrimitives.WriteUInt32LittleEndian(header.AsSpan(4), dataType);
        BinaryPrimitives.WriteUInt32LittleEndian(header.AsSpan(8), (uint)length);
        var buffer = ArrayPool<byte>.Shared.Rent(StreamChunkLength);
        try
        {
            await WriteAsync(header, Environment.TickCount64, cancellationToken).ConfigureAwait(false);
            var sent = 0;
            while (sent < length)
            {
                RequireReady(cancellationToken);
                var count = Math.Min(StreamChunkLength, length - sent);
                await source.ReadExactlyAsync(buffer.AsMemory(0, count), cancellationToken).ConfigureAwait(false);
                await WriteAsync(buffer, count, Environment.TickCount64, cancellationToken).ConfigureAwait(false);
                sent += count;
                progress?.Report(sent);
            }
        }
        catch
        {
            IsFaulted = true;
            throw;
        }
        finally
        {
            ArrayPool<byte>.Shared.Return(buffer);
        }
    }

    internal static void ValidateSource(Stream source, int length)
    {
        ArgumentNullException.ThrowIfNull(source);
        ArgumentOutOfRangeException.ThrowIfNegativeOrZero(length);
        ArgumentOutOfRangeException.ThrowIfGreaterThan(length, 64 * 1024 * 1024);
        if (!source.CanRead || (source.CanSeek && source.Length - source.Position < length))
        {
            throw new ArgumentException("The XFlash source is unreadable or shorter than the declared payload.", nameof(source));
        }
    }

    internal async Task SendAsync(uint dataType, byte[] payload, CancellationToken cancellationToken)
    {
        ArgumentNullException.ThrowIfNull(payload);
        ArgumentOutOfRangeException.ThrowIfGreaterThan(payload.Length, _maximumPayload);
        RequireReady(cancellationToken);
        var header = new byte[12];
        BinaryPrimitives.WriteUInt32LittleEndian(header, Magic);
        BinaryPrimitives.WriteUInt32LittleEndian(header.AsSpan(4), dataType);
        BinaryPrimitives.WriteUInt32LittleEndian(header.AsSpan(8), (uint)payload.Length);
        var started = Environment.TickCount64;
        try
        {
            await WriteAsync(header, started, cancellationToken).ConfigureAwait(false);
            if (payload.Length != 0)
            {
                await WriteAsync(payload, started, cancellationToken).ConfigureAwait(false);
            }
        }
        catch
        {
            IsFaulted = true;
            throw;
        }
    }

    internal Task<(uint DataType, byte[] Payload)> ReceiveAsync(CancellationToken cancellationToken)
        => ReceiveAsync(_maximumPayload, cancellationToken);

    internal Task<(uint DataType, byte[] Payload)> ReceiveAsync(int maximumPayload, CancellationToken cancellationToken)
        => ReceiveFrameAsync(maximumPayload, _maximumPayload, cancellationToken);

    internal Task<(uint DataType, byte[] Payload)> ReceiveStorageAsync(long remaining, int readPacketLength,
        CancellationToken cancellationToken)
    {
        ArgumentOutOfRangeException.ThrowIfNegativeOrZero(remaining);
        ArgumentOutOfRangeException.ThrowIfNegativeOrZero(readPacketLength);
        var limit = (int)Math.Min(_maximumPayload, Math.Max(4L, remaining));
        return ReceiveFrameAsync(limit, readPacketLength, cancellationToken);
    }

    private async Task<(uint DataType, byte[] Payload)> ReceiveFrameAsync(int maximumPayload, int readPacketLength,
        CancellationToken cancellationToken)
    {
        ArgumentOutOfRangeException.ThrowIfNegativeOrZero(maximumPayload);
        ArgumentOutOfRangeException.ThrowIfGreaterThan(maximumPayload, _maximumPayload);
        RequireReady(cancellationToken);
        var started = Environment.TickCount64;
        try
        {
            var header = new byte[12];
            await ReadExactlyAsync(header, started, cancellationToken).ConfigureAwait(false);
            if (BinaryPrimitives.ReadUInt32LittleEndian(header) != Magic)
            {
                throw new MtkProtocolException("Invalid XFlash frame magic.");
            }
            var length = BinaryPrimitives.ReadUInt32LittleEndian(header.AsSpan(8));
            if (length > maximumPayload)
            {
                throw new MtkProtocolException("XFlash payload exceeds the configured receive limit.");
            }
            var payload = new byte[(int)length];
            await ReadExactlyAsync(payload, started, cancellationToken, readPacketLength).ConfigureAwait(false);
            return (BinaryPrimitives.ReadUInt32LittleEndian(header.AsSpan(4)), payload);
        }
        catch
        {
            IsFaulted = true;
            throw;
        }
    }

    internal async Task<(uint DataType, byte[] Payload)?> TryReceiveAsync(int timeoutMs, CancellationToken cancellationToken)
    {
        ArgumentOutOfRangeException.ThrowIfNegativeOrZero(timeoutMs);
        RequireReady(cancellationToken);
        var started = Environment.TickCount64;
        var header = new byte[12];
        int first;
        try
        {
            first = await _transport.ReadAsync(header, 0, header.Length, timeoutMs, cancellationToken).ConfigureAwait(false);
        }
        catch (TimeoutException error)
        {
            if (!_transport.IsConnected)
            {
                IsFaulted = true;
                throw new InvalidOperationException("XFlash framing requires a synchronized connected transport.", error);
            }

            return null;
        }
        if (first <= 0)
        {
            if (!_transport.IsConnected)
            {
                IsFaulted = true;
                throw new InvalidOperationException("XFlash framing requires a synchronized connected transport.");
            }

            return null;
        }

        if (first > header.Length)
        {
            IsFaulted = true;
            throw new MtkProtocolException("Truncated XFlash frame.");
        }

        var headerOffset = first;
        while (headerOffset < header.Length)
        {
            var remaining = timeoutMs - (int)(Environment.TickCount64 - started);
            if (remaining <= 0)
            {
                IsFaulted = true;
                throw new MtkProtocolException("Truncated XFlash frame.");
            }

            int count;
            try
            {
                count = await _transport.ReadAsync(header, headerOffset, header.Length - headerOffset,
                    remaining, cancellationToken).ConfigureAwait(false);
            }
            catch (TimeoutException)
            {
                IsFaulted = true;
                throw new MtkProtocolException("Truncated XFlash frame.");
            }

            if (count <= 0 || count > header.Length - headerOffset)
            {
                IsFaulted = true;
                throw new MtkProtocolException("Truncated XFlash frame.");
            }

            headerOffset += count;
        }

        if (BinaryPrimitives.ReadUInt32LittleEndian(header) != Magic)
        {
            IsFaulted = true;
            throw new MtkProtocolException("Invalid XFlash frame magic.");
        }

        var length = BinaryPrimitives.ReadUInt32LittleEndian(header.AsSpan(8));
        if (length > _maximumPayload)
        {
            IsFaulted = true;
            throw new MtkProtocolException("XFlash payload exceeds the configured receive limit.");
        }

        var payload = new byte[(int)length];
        var position = 0;
        while (position < payload.Length)
        {
            var remaining = timeoutMs - (int)(Environment.TickCount64 - started);
            if (remaining <= 0)
            {
                IsFaulted = true;
                throw new MtkProtocolException("Truncated XFlash frame.");
            }

            int count;
            try
            {
                count = await _transport.ReadAsync(payload, position, payload.Length - position,
                    remaining, cancellationToken).ConfigureAwait(false);
            }
            catch (TimeoutException)
            {
                IsFaulted = true;
                throw new MtkProtocolException("Truncated XFlash frame.");
            }

            if (count <= 0 || count > payload.Length - position)
            {
                IsFaulted = true;
                throw new MtkProtocolException("Truncated XFlash frame.");
            }

            position += count;
        }

        return (BinaryPrimitives.ReadUInt32LittleEndian(header.AsSpan(4)), payload);
    }

    private async Task ReadExactlyAsync(byte[] buffer, long started, CancellationToken cancellationToken,
        int maximumRead = int.MaxValue)
    {
        var offset = 0;
        while (offset < buffer.Length)
        {
            RequireReady(cancellationToken);
            var requested = Math.Min(maximumRead, buffer.Length - offset);
            var count = await _transport.ReadAsync(buffer, offset, requested,
                RemainingTime(started), cancellationToken).ConfigureAwait(false);
            RequireReady(cancellationToken);
            if (count <= 0 || count > requested)
            {
                throw new MtkProtocolException("Truncated XFlash frame.");
            }
            offset += count;
        }
    }

    private Task WriteAsync(byte[] buffer, long started, CancellationToken cancellationToken)
        => WriteAsync(buffer, buffer.Length, started, cancellationToken);

    private async Task WriteAsync(byte[] buffer, int length, long started, CancellationToken cancellationToken)
    {
        RequireReady(cancellationToken);
        var count = await _transport.WriteAsync(buffer, 0, length,
            RemainingTime(started), cancellationToken).ConfigureAwait(false);
        RequireReady(cancellationToken);
        if (count != length)
        {
            throw new MtkProtocolException("Incomplete XFlash write; reconnect before continuing.");
        }
    }

    private int RemainingTime(long started)
    {
        var remaining = _timeoutMs - (Environment.TickCount64 - started);
        return remaining > 0 ? (int)remaining : throw new TimeoutException("XFlash frame deadline expired.");
    }

    private void RequireReady(CancellationToken cancellationToken)
    {
        cancellationToken.ThrowIfCancellationRequested();
        if (IsFaulted || !_transport.IsConnected)
        {
            throw new InvalidOperationException("XFlash framing requires a synchronized connected transport.");
        }
    }
}