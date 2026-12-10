using System.Buffers.Binary;
using System.Text;

namespace UotanStudio.Services.Terminal;

/// <summary>
/// Binary framing shared by <see cref="TerminalCliBridgeServer"/> and
/// <see cref="TerminalCliBridgeClient"/> over a local named pipe. Every frame is bounded so
/// untrusted or truncated pipe traffic cannot exhaust memory.
/// <para><see cref="TerminalCliBridgeServer"/> 与 <see cref="TerminalCliBridgeClient"/> 在本地命名管道上共用的
/// 二进制帧格式。所有帧均设有长度上限，防止不可信或截断的管道数据耗尽内存。</para>
/// </summary>
internal static class TerminalCliBridgeProtocol
{
    internal const int ProtocolVersion = 1;
    internal const string BridgeFlag = "--terminal-cli-bridge";
    internal const string PipeEnvVar = "UOTAN_CLI_PIPE";
    internal const string TokenEnvVar = "UOTAN_CLI_TOKEN";
    internal const string HostExeEnvVar = "UOTAN_CLI_HOST";
    internal const string PsBridgeScriptEnvVar = "UOTAN_CLI_PS1";

    internal const int MaxArgs = 512;
    internal const int MaxStringBytes = 256 * 1024;
    internal const int MaxFramePayloadBytes = 1024 * 1024;

    internal const byte FrameStdout = 1;
    internal const byte FrameStderr = 2;
    internal const byte FrameExit = 3;
    internal const byte FrameStdin = 16;
    internal const byte FrameStdinEof = 17;
    internal const byte FrameCancel = 18;

    internal sealed record BridgeRequest(
        string Token,
        string Tool,
        string WorkingDirectory,
        IReadOnlyList<string> Arguments);

    internal static async Task WriteRequestAsync(Stream stream, BridgeRequest request, CancellationToken cancellationToken)
    {
        await WriteInt32Async(stream, ProtocolVersion, cancellationToken).ConfigureAwait(false);
        await WriteStringAsync(stream, request.Token, cancellationToken).ConfigureAwait(false);
        await WriteStringAsync(stream, request.Tool, cancellationToken).ConfigureAwait(false);
        await WriteStringAsync(stream, request.WorkingDirectory, cancellationToken).ConfigureAwait(false);
        await WriteInt32Async(stream, request.Arguments.Count, cancellationToken).ConfigureAwait(false);
        foreach (var arg in request.Arguments)
        {
            await WriteStringAsync(stream, arg, cancellationToken).ConfigureAwait(false);
        }

        await stream.FlushAsync(cancellationToken).ConfigureAwait(false);
    }

    internal static async Task<BridgeRequest?> ReadRequestAsync(Stream stream, CancellationToken cancellationToken)
    {
        if (await ReadInt32Async(stream, cancellationToken).ConfigureAwait(false) != ProtocolVersion)
        {
            return null;
        }

        var token = await ReadStringAsync(stream, cancellationToken).ConfigureAwait(false);
        var tool = await ReadStringAsync(stream, cancellationToken).ConfigureAwait(false);
        var cwd = await ReadStringAsync(stream, cancellationToken).ConfigureAwait(false);
        if (token is null || tool is null || cwd is null)
        {
            return null;
        }

        var argCount = await ReadInt32Async(stream, cancellationToken).ConfigureAwait(false);
        if (argCount is < 0 or > MaxArgs)
        {
            return null;
        }

        var args = new string[argCount];
        for (var index = 0; index < argCount; index++)
        {
            var arg = await ReadStringAsync(stream, cancellationToken).ConfigureAwait(false);
            if (arg is null)
            {
                return null;
            }

            args[index] = arg;
        }

        return new BridgeRequest(token, tool, cwd, args);
    }

    internal static async Task WriteFrameAsync(Stream stream, byte frameType, ReadOnlyMemory<byte> payload,
        CancellationToken cancellationToken)
    {
        var header = new byte[5];
        header[0] = frameType;
        BinaryPrimitives.WriteInt32LittleEndian(header.AsSpan(1, 4), payload.Length);
        await stream.WriteAsync(header, cancellationToken).ConfigureAwait(false);
        if (!payload.IsEmpty)
        {
            await stream.WriteAsync(payload, cancellationToken).ConfigureAwait(false);
        }

        await stream.FlushAsync(cancellationToken).ConfigureAwait(false);
    }

    internal static Task WriteExitFrameAsync(Stream stream, int exitCode, CancellationToken cancellationToken)
    {
        var payload = new byte[sizeof(int)];
        BinaryPrimitives.WriteInt32LittleEndian(payload, exitCode);
        return WriteFrameAsync(stream, FrameExit, payload, cancellationToken);
    }

    internal static async Task<(byte FrameType, byte[] Payload)?> ReadFrameAsync(
        Stream stream, CancellationToken cancellationToken)
    {
        var header = new byte[5];
        var read = 0;
        while (read < header.Length)
        {
            var chunk = await stream.ReadAsync(header.AsMemory(read), cancellationToken).ConfigureAwait(false);
            if (chunk == 0)
            {
                return read == 0 ? null : throw new EndOfStreamException("Truncated CLI bridge frame header.");
            }

            read += chunk;
        }

        var frameType = header[0];
        var length = BinaryPrimitives.ReadInt32LittleEndian(header.AsSpan(1, 4));
        if (length is < 0 or > MaxFramePayloadBytes)
        {
            throw new InvalidDataException($"CLI bridge frame length {length} is out of bounds.");
        }

        if (length == 0)
        {
            return (frameType, []);
        }

        var payload = new byte[length];
        await stream.ReadExactlyAsync(payload, cancellationToken).ConfigureAwait(false);
        return (frameType, payload);
    }

    private static async Task WriteInt32Async(Stream stream, int value, CancellationToken cancellationToken)
    {
        var buffer = new byte[sizeof(int)];
        BinaryPrimitives.WriteInt32LittleEndian(buffer, value);
        await stream.WriteAsync(buffer, cancellationToken).ConfigureAwait(false);
    }

    private static async Task WriteStringAsync(Stream stream, string value, CancellationToken cancellationToken)
    {
        var bytes = Encoding.UTF8.GetBytes(value);
        if (bytes.Length > MaxStringBytes)
        {
            throw new InvalidDataException($"CLI bridge string length {bytes.Length} exceeds limit.");
        }

        await WriteInt32Async(stream, bytes.Length, cancellationToken).ConfigureAwait(false);
        if (bytes.Length > 0)
        {
            await stream.WriteAsync(bytes, cancellationToken).ConfigureAwait(false);
        }
    }

    private static async Task<int> ReadInt32Async(Stream stream, CancellationToken cancellationToken)
    {
        var buffer = new byte[sizeof(int)];
        await stream.ReadExactlyAsync(buffer, cancellationToken).ConfigureAwait(false);
        return BinaryPrimitives.ReadInt32LittleEndian(buffer);
    }

    private static async Task<string?> ReadStringAsync(Stream stream, CancellationToken cancellationToken)
    {
        var length = await ReadInt32Async(stream, cancellationToken).ConfigureAwait(false);
        if (length is < 0 or > MaxStringBytes)
        {
            return null;
        }

        if (length == 0)
        {
            return string.Empty;
        }

        var bytes = new byte[length];
        await stream.ReadExactlyAsync(bytes, cancellationToken).ConfigureAwait(false);
        return Encoding.UTF8.GetString(bytes);
    }
}