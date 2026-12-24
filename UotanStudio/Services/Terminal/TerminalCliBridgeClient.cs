using System.Buffers.Binary;
using System.IO.Pipes;

namespace UotanStudio.Services.Terminal;

/// <summary>
/// Early-startup CLI bridge client invoked when the host executable is launched with
/// <c>--terminal-cli-bridge &lt;tool&gt; [args...]</c> from a Unix terminal shim. Connects to the
/// running host's <see cref="TerminalCliBridgeServer"/>, relays stdio and cancellation, and returns
/// the remote exit code without initializing the UI framework or logging.
/// <para>当 Unix 终端垫片以 <c>--terminal-cli-bridge &lt;tool&gt; [args...]</c> 启动宿主可执行文件时调用的
/// 启动早期 CLI 桥接客户端：连接运行中宿主的 <see cref="TerminalCliBridgeServer"/>，转发标准输入输出与取消信号，
/// 并在不初始化 UI 框架或日志系统的情况下返回远端退出码。</para>
/// </summary>
public static class TerminalCliBridgeClient
{
    private const int ConnectTimeoutMilliseconds = 3000;

    /// <summary>Reports whether the launch arguments request the terminal CLI bridge client mode.
    /// <para>报告启动参数是否请求进入终端 CLI 桥接客户端模式。</para></summary>
    /// <param name="args">Process launch arguments.<para>进程启动参数。</para></param>
    /// <returns><see langword="true"/> when the first argument is <c>--terminal-cli-bridge</c>.
    /// <para>首参数为 <c>--terminal-cli-bridge</c> 时为 <see langword="true"/>。</para></returns>
    public static bool IsRequested(string[] args)
        => args.Length >= 2 && string.Equals(args[0], TerminalCliBridgeProtocol.BridgeFlag, StringComparison.Ordinal);

    /// <summary>Executes the bridge client using the inherited environment variables and console streams.
    /// <para>使用继承的环境变量与控制台流执行桥接客户端。</para></summary>
    /// <param name="args">Process launch arguments.<para>进程启动参数。</para></param>
    /// <returns>The remote exit code, or 1 on connection/protocol failure.<para>远端退出码；连接或协议失败时为 1。</para></returns>
    public static int Run(string[] args)
    {
        if (!IsRequested(args))
        {
            return 1;
        }

        var pipeName = Environment.GetEnvironmentVariable(TerminalCliBridgeProtocol.PipeEnvVar);
        var token = Environment.GetEnvironmentVariable(TerminalCliBridgeProtocol.TokenEnvVar);
        if (string.IsNullOrWhiteSpace(pipeName) || string.IsNullOrWhiteSpace(token))
        {
            Console.Error.WriteLine("UotanStudio terminal bridge is not configured in this shell.");
            return 1;
        }

        var tool = args[1];
        var toolArgs = args.Length > 2 ? args[2..] : [];
        using var cts = new CancellationTokenSource();
        Console.CancelKeyPress += (_, e) =>
        {
            e.Cancel = true;
            cts.Cancel();
        };

        return RunAsync(
            pipeName,
            token,
            tool,
            Environment.CurrentDirectory,
            toolArgs,
            Console.OpenStandardInput(),
            Console.OpenStandardOutput(),
            Console.OpenStandardError(),
            forwardStdin: Console.IsInputRedirected || IsInteractiveSubcommand(tool, toolArgs),
            cts.Token).GetAwaiter().GetResult();
    }

    internal static async Task<int> RunAsync(
        string pipeName,
        string token,
        string tool,
        string workingDirectory,
        IReadOnlyList<string> arguments,
        Stream stdin,
        Stream stdout,
        Stream stderr,
        bool forwardStdin,
        CancellationToken cancellationToken)
    {
        try
        {
            await using var client = new NamedPipeClientStream(
                ".", pipeName, PipeDirection.InOut, PipeOptions.Asynchronous);
            await client.ConnectAsync(ConnectTimeoutMilliseconds, cancellationToken).ConfigureAwait(false);

            await TerminalCliBridgeProtocol.WriteRequestAsync(
                client,
                new TerminalCliBridgeProtocol.BridgeRequest(token, tool, workingDirectory, arguments),
                cancellationToken).ConfigureAwait(false);

            using var writeGate = new SemaphoreSlim(1, 1);
            using var doneCts = CancellationTokenSource.CreateLinkedTokenSource(cancellationToken);

            using var cancelRegistration = cancellationToken.Register(() =>
            {
                _ = Task.Run(async () =>
                {
                    try
                    {
                        await writeGate.WaitAsync(CancellationToken.None).ConfigureAwait(false);
                        try
                        {
                            await TerminalCliBridgeProtocol.WriteFrameAsync(
                                client, TerminalCliBridgeProtocol.FrameCancel, ReadOnlyMemory<byte>.Empty, CancellationToken.None)
                                .ConfigureAwait(false);
                        }
                        finally
                        {
                            writeGate.Release();
                        }
                    }
                    catch (Exception)
                    {
                    }
                });
            });

            Task? stdinPump = null;
            if (forwardStdin)
            {
                stdinPump = Task.Run(async () =>
                {
                    var buffer = new byte[4096];
                    try
                    {
                        while (!doneCts.IsCancellationRequested)
                        {
                            var read = await stdin.ReadAsync(buffer, doneCts.Token).ConfigureAwait(false);
                            await writeGate.WaitAsync(doneCts.Token).ConfigureAwait(false);
                            try
                            {
                                if (read <= 0)
                                {
                                    await TerminalCliBridgeProtocol.WriteFrameAsync(
                                        client, TerminalCliBridgeProtocol.FrameStdinEof, ReadOnlyMemory<byte>.Empty, doneCts.Token)
                                        .ConfigureAwait(false);
                                    break;
                                }

                                await TerminalCliBridgeProtocol.WriteFrameAsync(
                                    client, TerminalCliBridgeProtocol.FrameStdin, buffer.AsMemory(0, read), doneCts.Token)
                                    .ConfigureAwait(false);
                            }
                            finally
                            {
                                writeGate.Release();
                            }
                        }
                    }
                    catch (Exception)
                    {
                    }
                }, CancellationToken.None);
            }

            var exitCode = 1;
            while (true)
            {
                var frame = await TerminalCliBridgeProtocol.ReadFrameAsync(client, CancellationToken.None).ConfigureAwait(false);
                if (frame is null)
                {
                    break;
                }

                var (frameType, payload) = frame.Value;
                if (frameType == TerminalCliBridgeProtocol.FrameStdout)
                {
                    await stdout.WriteAsync(payload, CancellationToken.None).ConfigureAwait(false);
                    await stdout.FlushAsync(CancellationToken.None).ConfigureAwait(false);
                }
                else if (frameType == TerminalCliBridgeProtocol.FrameStderr)
                {
                    await stderr.WriteAsync(payload, CancellationToken.None).ConfigureAwait(false);
                    await stderr.FlushAsync(CancellationToken.None).ConfigureAwait(false);
                }
                else if (frameType == TerminalCliBridgeProtocol.FrameExit)
                {
                    exitCode = payload.Length >= sizeof(int)
                        ? BinaryPrimitives.ReadInt32LittleEndian(payload)
                        : 0;
                    break;
                }
            }

            await doneCts.CancelAsync().ConfigureAwait(false);
            if (stdinPump is not null)
            {
                try
                {
                    await stdinPump.WaitAsync(TimeSpan.FromMilliseconds(100), CancellationToken.None).ConfigureAwait(false);
                }
                catch (Exception)
                {
                }
            }

            return exitCode;
        }
        catch (OperationCanceledException) when (cancellationToken.IsCancellationRequested)
        {
            return 130;
        }
        catch (Exception ex)
        {
            var message = System.Text.Encoding.UTF8.GetBytes($"{tool}: UotanStudio bridge error: {ex.Message}{Environment.NewLine}");
            try
            {
                await stderr.WriteAsync(message, CancellationToken.None).ConfigureAwait(false);
                await stderr.FlushAsync(CancellationToken.None).ConfigureAwait(false);
            }
            catch (IOException)
            {
            }

            return 1;
        }
    }

    private static bool IsInteractiveSubcommand(string tool, IReadOnlyList<string> args)
    {
        if (!string.Equals(tool, "adb", StringComparison.OrdinalIgnoreCase)
            && !string.Equals(tool, "hdc", StringComparison.OrdinalIgnoreCase))
        {
            return false;
        }

        var index = 0;
        while (index < args.Count)
        {
            var arg = args[index];
            if (arg is "-s" or "-t")
            {
                index += 2;
                continue;
            }

            if (arg.StartsWith('-'))
            {
                index++;
                continue;
            }

            return string.Equals(arg, "shell", StringComparison.OrdinalIgnoreCase) && index == args.Count - 1;
        }

        return false;
    }
}