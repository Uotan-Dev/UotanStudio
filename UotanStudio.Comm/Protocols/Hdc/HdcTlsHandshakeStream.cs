namespace UotanStudio.Comm.Protocols.Hdc;

/// <summary>Groups TLS handshake flights in AUTH_SSL_TLS_PSK envelopes, then carries raw TLS records.
/// <para>以 AUTH_SSL_TLS_PSK 包络承载每轮握手，完成后改传原始 TLS 记录。</para></summary>
internal sealed class HdcTlsHandshakeStream(Stream wire, uint sessionId) : Stream
{
    internal const byte AuthState = 6;
    private const int MaxFlight = 256 * 1024;
    private readonly MemoryStream _flight = new();
    private ReadOnlyMemory<byte> _pending;
    private int _rounds;
    private bool _established;

    public override bool CanRead => true;
    public override bool CanWrite => true;
    public override bool CanSeek => false;
    public override long Length => throw new NotSupportedException();
    public override long Position
    {
        get => throw new NotSupportedException();
        set => throw new NotSupportedException();
    }

    internal async Task FinishAsync(CancellationToken cancellationToken)
    {
        await SendFlightAsync(cancellationToken).ConfigureAwait(false);
        if (!_pending.IsEmpty)
        {
            throw new InvalidDataException("Unexpected trailing HDC handshake bytes.");
        }

        var header = new byte[HdcConstants.HeaderSize];
        await wire.ReadExactlyAsync(header.AsMemory(0, 1), cancellationToken).ConfigureAwait(false);
        if (header[0] == (byte)'H')
        {
            await ReceiveFlightAsync(header, 1, cancellationToken).ConfigureAwait(false);
        }
        else
        {
            _pending = header.AsMemory(0, 1);
        }

        _established = true;
    }

    private async Task SendFlightAsync(CancellationToken cancellationToken)
    {
        if (_flight.Length == 0)
        {
            return;
        }

        var payload = HdcDaemonCodec.Handshake(AuthState, sessionId, string.Empty,
            _flight.GetBuffer().AsSpan(0, (int)_flight.Length), HdcConnection.ClientVersion);
        var packet = HdcDaemonCodec.Encode(new HdcMessage(HdcCommand.Handshake, 0, sessionId, payload));
        await wire.WriteAsync(packet, cancellationToken).ConfigureAwait(false);
        _flight.SetLength(0);
    }

    private async Task ReceiveFlightAsync(byte[] header, int prefixLength, CancellationToken cancellationToken)
    {
        if (++_rounds > 4)
        {
            throw new InvalidDataException("Too many HDC TLS handshake flights.");
        }

        await wire.ReadExactlyAsync(header.AsMemory(prefixLength), cancellationToken).ConfigureAwait(false);
        var (metadata, payload) = HdcDaemonCodec.ReadHeader(header);
        var body = new byte[metadata + payload];
        await wire.ReadExactlyAsync(body, cancellationToken).ConfigureAwait(false);
        var message = HdcDaemonCodec.Decode(header, body);
        if (message.Command != HdcCommand.Handshake || message.ChannelId != 0)
        {
            throw new InvalidDataException("Expected an HDC TLS handshake on channel zero.");
        }

        var handshake = HdcDaemonCodec.ReadHandshake(message.Payload ?? []);
        if (handshake.State != AuthState || handshake.SessionId != sessionId
            || handshake.Buffer.Length is 0 or > MaxFlight)
        {
            throw new InvalidDataException("Invalid HDC TLS handshake flight.");
        }

        _pending = handshake.Buffer;
    }

    public override async ValueTask<int> ReadAsync(Memory<byte> buffer, CancellationToken cancellationToken = default)
    {
        if (buffer.IsEmpty)
        {
            return 0;
        }

        if (_pending.IsEmpty)
        {
            if (_established)
            {
                return await wire.ReadAsync(buffer, cancellationToken).ConfigureAwait(false);
            }

            await SendFlightAsync(cancellationToken).ConfigureAwait(false);
            await ReceiveFlightAsync(new byte[HdcConstants.HeaderSize], 0, cancellationToken).ConfigureAwait(false);
        }

        var count = Math.Min(buffer.Length, _pending.Length);
        _pending[..count].CopyTo(buffer);
        _pending = _pending[count..];
        return count;
    }

    public override ValueTask WriteAsync(ReadOnlyMemory<byte> buffer, CancellationToken cancellationToken = default)
    {
        if (_established)
        {
            return wire.WriteAsync(buffer, cancellationToken);
        }

        cancellationToken.ThrowIfCancellationRequested();
        if (buffer.Length > MaxFlight - _flight.Length)
        {
            throw new InvalidDataException("HDC TLS handshake flight is too large.");
        }

        _flight.Write(buffer.Span);
        return ValueTask.CompletedTask;
    }

    public override int Read(byte[] buffer, int offset, int count)
        => ReadAsync(buffer.AsMemory(offset, count)).AsTask().GetAwaiter().GetResult();

    public override void Write(byte[] buffer, int offset, int count)
        => WriteAsync(buffer.AsMemory(offset, count)).AsTask().GetAwaiter().GetResult();

    public override void Flush() { }
    public override long Seek(long offset, SeekOrigin origin) => throw new NotSupportedException();
    public override void SetLength(long value) => throw new NotSupportedException();

    protected override void Dispose(bool disposing)
    {
        if (disposing)
        {
            _flight.Dispose();
            wire.Dispose();
        }

        base.Dispose(disposing);
    }
}