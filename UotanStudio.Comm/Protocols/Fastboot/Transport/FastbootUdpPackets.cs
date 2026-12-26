using System.Buffers.Binary;
using System.Net;
using System.Net.Sockets;

namespace UotanStudio.Comm.Protocols.Fastboot.Transport;

internal sealed class FastbootUdpPackets(IPEndPoint endpoint, int maxAttempts, int perAttemptTimeoutMs = FastbootUdpTransport.DefaultAttemptTimeoutMs)
{
    private const int HeaderSize = 4;
    private const ushort HostMaxPacketSize = 8192;
    private const ushort MinPacketSize = 512;
    private const int ConnectAttempts = 4;
    private const int CancellationPollMs = 50;
    private const int MaxErrorPayloadBytes = 4096;

    private int _sequence;
    private int _maxDataLength;
    private byte[] _sendBuffer = new byte[HeaderSize];
    private readonly int _perAttemptTimeoutMs = perAttemptTimeoutMs;

    private enum PacketId : byte
    {
        Error = 0,
        DeviceQuery = 1,
        Initialization = 2,
        Fastboot = 3
    }

    private enum PacketFlag : byte
    {
        None = 0,
        Continuation = 1
    }

    internal void Reset() => _sequence = 0;

    internal void Handshake(UdpClient client)
    {
        var response = Exchange(client, PacketId.DeviceQuery, PacketFlag.None, 0, [], 0, 0, ConnectAttempts, false, null, 0, 0, out _, out _);
        if (response.Length < 2)
        {
            throw new IOException("Invalid query response from fastboot target.");
        }

        _sequence = BinaryPrimitives.ReadUInt16BigEndian(response.AsSpan(0, 2));
        var init = new byte[4];
        BinaryPrimitives.WriteUInt16BigEndian(init.AsSpan(0, 2), 1);
        BinaryPrimitives.WriteUInt16BigEndian(init.AsSpan(2, 2), HostMaxPacketSize);
        response = Exchange(client, PacketId.Initialization, PacketFlag.None, (ushort)_sequence, init, 0, 4, maxAttempts, false, null, 0, 0, out var nextSequence, out _);
        if (response.Length < 4)
        {
            throw new IOException("Invalid initialization response from fastboot target.");
        }

        var version = BinaryPrimitives.ReadUInt16BigEndian(response.AsSpan(0, 2));
        var size = BinaryPrimitives.ReadUInt16BigEndian(response.AsSpan(2, 2));
        if (version < 1)
        {
            throw new IOException($"Fastboot target reported invalid protocol version {version}.");
        }

        if (size < MinPacketSize)
        {
            throw new IOException($"Fastboot target reported invalid packet size {size}.");
        }

        _maxDataLength = Math.Min(HostMaxPacketSize, size) - HeaderSize;
        _sequence = nextSequence;
    }

    internal int Read(UdpClient client, byte[] output, int offset, int length, int timeoutBudgetMs = 0, CancellationToken cancellationToken = default)
    {
        Exchange(client, PacketId.Fastboot, PacketFlag.None, (ushort)_sequence, [], 0, 0, maxAttempts, false,
            output, offset, length, out var next, out var written, timeoutBudgetMs, cancellationToken);
        _sequence = next;
        return written;
    }

    internal void Write(UdpClient client, byte[] data, int offset, int length, int timeoutBudgetMs = 0, CancellationToken cancellationToken = default)
    {
        var deadline = timeoutBudgetMs is > 0 and < FastbootUdpTransport.DefaultPacketTimeoutMs
            ? Environment.TickCount64 + timeoutBudgetMs
            : long.MaxValue;
        var sent = 0;
        do
        {
            var chunk = Math.Min(length - sent, _maxDataLength);
            var flag = sent + chunk < length ? PacketFlag.Continuation : PacketFlag.None;
            Exchange(client, PacketId.Fastboot, flag, (ushort)_sequence, data, offset + sent, chunk, maxAttempts, true,
                null, 0, 0, out var next, out _, timeoutBudgetMs, cancellationToken, deadline);
            _sequence = next;
            sent += chunk;
        }
        while (sent < length);
    }

    private static string BuildErrorMessage(List<byte>? payload)
    {
        if (payload is not { Count: > 0 })
        {
            return "Fastboot target returned an error response.";
        }

        var message = System.Text.Encoding.ASCII.GetString(payload.ToArray())
            .TrimEnd('\0', '\r', '\n', ' ');
        return string.IsNullOrEmpty(message)
            ? "Fastboot target returned an error response."
            : $"Fastboot target reported an error: {message}";
    }

    private static bool WaitForReply(Socket socket, long attemptDeadline, CancellationToken cancellationToken)
    {
        while (true)
        {
            cancellationToken.ThrowIfCancellationRequested();
            var remaining = attemptDeadline - Environment.TickCount64;
            if (remaining <= 0)
            {
                return false;
            }

            var sliceMs = Math.Min(remaining, cancellationToken.CanBeCanceled ? CancellationPollMs : int.MaxValue / 1000);
            if (socket.Poll((int)sliceMs * 1000, SelectMode.SelectRead))
            {
                return true;
            }
        }
    }

    private byte[] Exchange(
        UdpClient client, PacketId id, PacketFlag flag, ushort sequence, byte[] data, int offset, int length,
        int attempts, bool requireEmpty, byte[]? output, int outputOffset, int outputLength,
        out ushort nextSequence, out int written, int timeoutBudgetMs = 0, CancellationToken cancellationToken = default,
        long writeDeadline = long.MaxValue)
    {
        List<byte>? collected = output is null && !requireEmpty ? [] : null;
        List<byte>? errorPayload = null;
        var deadline = timeoutBudgetMs > 0 ? Math.Min(writeDeadline, Environment.TickCount64 + timeoutBudgetMs) : long.MaxValue;
        written = 0;
        while (true)
        {
            var packetSize = HeaderSize + length;
            if (_sendBuffer.Length < packetSize)
            {
                _sendBuffer = new byte[packetSize];
            }

            var packet = _sendBuffer;
            packet[0] = (byte)id;
            packet[1] = (byte)flag;
            BinaryPrimitives.WriteUInt16BigEndian(packet.AsSpan(2, 2), sequence);
            if (length > 0)
            {
                Array.Copy(data, offset, packet, HeaderSize, length);
            }

            var valid = false;
            for (var attempt = 0; attempt < attempts; attempt++)
            {
                cancellationToken.ThrowIfCancellationRequested();
                var now = Environment.TickCount64;
                if (now >= deadline)
                {
                    break;
                }

                var attemptDeadline = Math.Min(deadline, now + _perAttemptTimeoutMs);
                client.Send(packet, packetSize, endpoint);
                try
                {
                    while (WaitForReply(client.Client, attemptDeadline, cancellationToken))
                    {
                        IPEndPoint from = new(IPAddress.Any, 0);
                        var response = client.Receive(ref from);
                        if (!from.Equals(endpoint))
                        {
                            continue;
                        }

                        if (response.Length < HeaderSize)
                        {
                            throw new IOException("UDP protocol error: incomplete header.");
                        }

                        if (BinaryPrimitives.ReadUInt16BigEndian(response.AsSpan(2, 2)) != sequence ||
                            (response[0] != (byte)id && response[0] != (byte)PacketId.Error))
                        {
                            continue;
                        }

                        var payloadLength = response.Length - HeaderSize;
                        if (response[0] == (byte)PacketId.Error)
                        {
                            if (payloadLength > 0)
                            {
                                if (payloadLength > MaxErrorPayloadBytes - (errorPayload?.Count ?? 0))
                                {
                                    throw new IOException("UDP protocol error: fastboot target reported an oversized error.");
                                }

                                errorPayload ??= new List<byte>(payloadLength);
                                for (var i = HeaderSize; i < response.Length; i++)
                                {
                                    errorPayload.Add(response[i]);
                                }
                            }

                            sequence = (ushort)((sequence + 1) & 0xFFFF);
                            if ((response[1] & (byte)PacketFlag.Continuation) == 0)
                            {
                                nextSequence = sequence;
                                throw new IOException(BuildErrorMessage(errorPayload));
                            }

                            id = PacketId.Error;
                            flag = PacketFlag.None;
                            offset = 0;
                            length = 0;
                            valid = true;
                            break;
                        }

                        if (payloadLength > 0)
                        {
                            if (requireEmpty)
                            {
                                throw new IOException("UDP protocol error: fastboot target sent data out-of-turn.");
                            }

                            if (output is not null)
                            {
                                if (written + payloadLength > outputLength)
                                {
                                    throw new IOException("UDP protocol error: receive overflow, fastboot target sent too much data.");
                                }

                                Buffer.BlockCopy(response, HeaderSize, output, outputOffset + written, payloadLength);
                                written += payloadLength;
                            }
                            else if (collected is not null)
                            {
                                if (collected.Count > HostMaxPacketSize - payloadLength)
                                {
                                    throw new IOException("UDP protocol error: handshake response exceeds the packet limit.");
                                }

                                for (var i = HeaderSize; i < response.Length; i++)
                                {
                                    collected.Add(response[i]);
                                }
                            }
                        }

                        valid = true;
                        sequence = (ushort)((sequence + 1) & 0xFFFF);
                        if ((response[1] & (byte)PacketFlag.Continuation) == 0)
                        {
                            nextSequence = sequence;
                            return collected is null ? [] : [.. collected];
                        }

                        id = (PacketId)response[0];
                        flag = PacketFlag.None;
                        offset = 0;
                        length = 0;
                        break;
                    }
                }
                catch (SocketException ex) when (ex.SocketErrorCode == SocketError.TimedOut)
                {
                }

                if (valid)
                {
                    break;
                }
            }

            if (!valid)
            {
                cancellationToken.ThrowIfCancellationRequested();
                if (Environment.TickCount64 >= deadline)
                {
                    throw new IOException($"Fastboot UDP exchange exceeded its {timeoutBudgetMs} ms timeout.");
                }

                throw new IOException($"Failed to receive a response after {attempts} transmission attempts.");
            }
        }
    }
}