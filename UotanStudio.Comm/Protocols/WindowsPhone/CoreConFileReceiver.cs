using System.Buffers.Binary;
using System.Text;

namespace UotanStudio.Comm.Protocols.WindowsPhone;

internal static class CoreConFileReceiver
{
    private const int StartReplySize = 0x38;
    private const int PacketSize = 0x838;
    private const int DataState = 2;
    private const int EndState = 3;
    private const string AppData = @"\Data\Users\DefaultAppAccount\APPDATA\";
    private static readonly UnicodeEncoding PathEncoding = new(false, false, true);

    internal static byte[] BuildStartRequest(string remotePath)
    {
        ArgumentException.ThrowIfNullOrWhiteSpace(remotePath);
        if (remotePath.Length > 32767 || !IsAllowedPath(remotePath))
        {
            throw new ArgumentException("Expected a file under an allowed CoreCon phone directory.", nameof(remotePath));
        }

        var body = new byte[12 + ((remotePath.Length + 1) * 2)];
        BinaryPrimitives.WriteUInt32LittleEndian(body.AsSpan(8), (uint)(body.Length - 12));
        PathEncoding.GetBytes(remotePath.AsSpan(), body.AsSpan(12));
        return CoreConProtocol.BuildMessage(CoreConProtocol.ReceiveFileCommand, body);
    }

    private static bool IsAllowedPath(string path)
    {
        var appData = path.StartsWith(AppData, StringComparison.OrdinalIgnoreCase);
        var parts = (appData ? path[AppData.Length..] : path).Split('\\');
        var first = appData ? 0 : 1;
        var isolated = parts[0].Equals("%FOLDERID_APPID_ISOROOT%", StringComparison.OrdinalIgnoreCase);
        if (!appData && !parts[0].Equals("%FOLDERID_SharedData%", StringComparison.OrdinalIgnoreCase))
        {
            if ((!isolated && !parts[0].Equals("%FOLDERID_APPID_INSTALL%", StringComparison.OrdinalIgnoreCase))
                || parts.Length < 3 || parts[1].Length != 38 || !Guid.TryParseExact(parts[1], "B", out _))
            {
                return false;
            }

            first = 2;
            if (isolated && parts[first] is "%LOCL%" or "%ROAM%" or "%TEMP%")
            {
                first++;
            }
        }

        for (var i = first; i < parts.Length; i++)
        {
            var part = parts[i];
            if (part.Length == 0 || part.EndsWith('.') || part.EndsWith(' ')
                || part.AsSpan().ContainsAny("/:*?\"<>|%") || part.Any(char.IsControl))
            {
                return false;
            }
        }

        return first < parts.Length;
    }

    internal static async Task<long> ReceiveAsync(Stream stream, byte[] request, string destination, long maximumBytes,
        CancellationToken cancellationToken)
    {
        await stream.WriteAsync(request, cancellationToken).ConfigureAwait(false);
        var packet = new byte[PacketSize];
        await ReadReplyAsync(stream, packet.AsMemory(0, StartReplySize), cancellationToken).ConfigureAwait(false);
        if (BinaryPrimitives.ReadUInt32LittleEndian(packet.AsSpan(28)) == 4)
        {
            throw new InvalidDataException("CoreCon rejected the file request.");
        }

        var expected = BinaryPrimitives.ReadUInt32LittleEndian(packet.AsSpan(36));
        if (expected > maximumBytes)
        {
            throw new InvalidDataException($"CoreCon announced {expected} bytes; the limit is {maximumBytes}.");
        }

        var temporary = Path.Combine(Path.GetDirectoryName(destination)!, Path.GetRandomFileName());
        var created = false;
        try
        {
            await using (var output = new FileStream(temporary, FileMode.CreateNew, FileAccess.Write, FileShare.None,
                65536, FileOptions.Asynchronous | FileOptions.SequentialScan))
            {
                created = true;
                var readBody = new byte[12];
                readBody[0] = 1;
                var readRequest = CoreConProtocol.BuildMessage(CoreConProtocol.ReceiveFileCommand, readBody);
                await stream.WriteAsync(readRequest, cancellationToken).ConfigureAwait(false);
                var remaining = expected;
                while (true)
                {
                    cancellationToken.ThrowIfCancellationRequested();
                    await ReadReplyAsync(stream, packet, cancellationToken).ConfigureAwait(false);
                    var state = BinaryPrimitives.ReadUInt32LittleEndian(packet.AsSpan(28));
                    var count = BinaryPrimitives.ReadUInt32LittleEndian(packet.AsSpan(52));
                    if (state == EndState && remaining == 0 && count == 0)
                    {
                        break;
                    }

                    if (state != DataState || count == 0 || count > PacketSize - StartReplySize || count > remaining)
                    {
                        throw new InvalidDataException(
                            $"Invalid CoreCon file state {state} with {count} data bytes and {remaining} remaining.");
                    }

                    await output.WriteAsync(packet.AsMemory(StartReplySize, (int)count), cancellationToken).ConfigureAwait(false);
                    remaining -= count;
                }

                await output.FlushAsync(cancellationToken).ConfigureAwait(false);
            }

            cancellationToken.ThrowIfCancellationRequested();
            File.Move(temporary, destination, overwrite: true);
            created = false;
            return expected;
        }
        finally
        {
            if (created)
            {
                File.Delete(temporary);
            }
        }
    }

    private static async Task ReadReplyAsync(Stream stream, Memory<byte> packet, CancellationToken cancellationToken)
    {
        await stream.ReadExactlyAsync(packet[..CoreConProtocol.HeaderLength], cancellationToken).ConfigureAwait(false);
        var header = CoreConProtocol.ParseHeader(packet.Span);
        if (header.Command != CoreConProtocol.ReceiveFileCommand)
        {
            throw new InvalidDataException($"Unexpected CoreCon file reply command {header.Command}.");
        }

        CoreConProtocol.ThrowIfFailed(header.Command, header.HResult);
        if (header.Length != packet.Length && header.Length != packet.Length - CoreConProtocol.HeaderLength)
        {
            throw new InvalidDataException($"Unexpected CoreCon file reply length {header.Length} for {packet.Length} bytes.");
        }

        await stream.ReadExactlyAsync(packet[CoreConProtocol.HeaderLength..], cancellationToken).ConfigureAwait(false);
    }
}