using System.Diagnostics;
using System.Text;
using UotanStudio.Comm.Protocols.Fastboot;
using UotanStudio.Services.Devices;
using UotanStudio.Services.Terminal;
using Xunit;

namespace UotanStudio.Tests.Services;

public sealed class TerminalCliBridgeTests
{
    [Fact]
    public async Task BridgeClientAndServer_ValidToken_RelaysStdoutStderrStdinAndExitCode()
    {
        var ct = TestContext.Current.CancellationToken;
        using var server = new TerminalCliBridgeServer(async (invocation, token) =>
        {
            using var reader = new StreamReader(invocation.StandardInput, Encoding.UTF8, leaveOpen: true);
            var stdinText = await reader.ReadToEndAsync(token);
            await invocation.WriteStdoutLineAsync($"tool={invocation.Tool};cwd={invocation.WorkingDirectory};args={string.Join(',', invocation.Arguments)};in={stdinText}", token);
            await invocation.WriteStderrLineAsync("warn-line", token);
            return 42;
        });

        using var stdin = new MemoryStream(Encoding.UTF8.GetBytes("hello-stdin"));
        using var stdout = new MemoryStream();
        using var stderr = new MemoryStream();

        var exitCode = await TerminalCliBridgeClient.RunAsync(
            server.PipeName,
            server.Token,
            "adb",
            "/work/dir",
            ["shell", "id"],
            stdin,
            stdout,
            stderr,
            forwardStdin: true,
            ct);

        Assert.Equal(42, exitCode);
        Assert.Contains("tool=adb;cwd=/work/dir;args=shell,id;in=hello-stdin", Encoding.UTF8.GetString(stdout.ToArray()));
        Assert.Contains("warn-line", Encoding.UTF8.GetString(stderr.ToArray()));
    }

    [Fact]
    public async Task BridgeClientAndServer_InvalidToken_DropsConnectionAndReturnsFailure()
    {
        var ct = TestContext.Current.CancellationToken;
        var invoked = false;
        using var server = new TerminalCliBridgeServer((_, _) =>
        {
            invoked = true;
            return Task.FromResult(0);
        });

        using var stdout = new MemoryStream();
        using var stderr = new MemoryStream();
        var exitCode = await TerminalCliBridgeClient.RunAsync(
            server.PipeName,
            "wrong-token",
            "adb",
            Environment.CurrentDirectory,
            ["devices"],
            Stream.Null,
            stdout,
            stderr,
            forwardStdin: false,
            ct);

        Assert.NotEqual(0, exitCode);
        Assert.False(invoked);
    }

    [Fact]
    public async Task Dispatcher_AdbDevicesAndShellAndPush_RoutesToGateway()
    {
        var ct = TestContext.Current.CancellationToken;
        var gateway = new FakeTerminalDeviceGateway
        {
            Devices =
            [
                new DetectedDevice
                {
                    Key = "usb:adb-1",
                    Serial = "SER123",
                    Protocol = DeviceProtocolKind.Adb,
                    Transport = DeviceTransportKind.Usb,
                    State = "device"
                }
            ]
        };

        var devicesResult = await RunDispatchAsync(gateway, "adb", "/tmp/work", ["devices"], ct);
        Assert.Equal(0, devicesResult.ExitCode);
        Assert.Contains("List of devices attached", devicesResult.Stdout);
        Assert.Contains("SER123\tdevice", devicesResult.Stdout);

        var shellResult = await RunDispatchAsync(gateway, "adb", "/tmp/work", ["-s", "SER123", "shell", "getprop", "ro.product.model"], ct);
        Assert.Equal(0, shellResult.ExitCode);
        Assert.Equal("SER123", gateway.LastSerial);
        Assert.Equal("getprop ro.product.model", gateway.LastCommand);
        Assert.Contains("ok:getprop ro.product.model", shellResult.Stdout);

        var workDir = Path.Combine(Path.GetTempPath(), "uotan-term-work");
        var pushResult = await RunDispatchAsync(gateway, "adb", workDir, ["push", "boot.img", "/sdcard/boot.img"], ct);
        Assert.Equal(0, pushResult.ExitCode);
        Assert.Equal(Path.GetFullPath(Path.Combine(workDir, "boot.img")), gateway.LastLocalPath);
        Assert.Equal("/sdcard/boot.img", gateway.LastRemotePath);
    }

    [Fact]
    public async Task Dispatcher_AdbMultipleDevicesWithoutSelector_ReturnsError()
    {
        var ct = TestContext.Current.CancellationToken;
        var gateway = new FakeTerminalDeviceGateway
        {
            Devices =
            [
                new DetectedDevice { Key = "usb:1", Serial = "A1", Protocol = DeviceProtocolKind.Adb, Transport = DeviceTransportKind.Usb, State = "device" },
                new DetectedDevice { Key = "usb:2", Serial = "A2", Protocol = DeviceProtocolKind.Adb, Transport = DeviceTransportKind.Usb, State = "device" }
            ]
        };

        var error = await Assert.ThrowsAsync<IOException>(() =>
            RunDispatchAsync(gateway, "adb", Environment.CurrentDirectory, ["get-state"], ct));
        Assert.Contains("more than one adb device", error.Message);
    }

    [Fact]
    public async Task Dispatcher_FastbootDevicesGetVarAndFlash_RoutesToGateway()
    {
        var ct = TestContext.Current.CancellationToken;
        var gateway = new FakeTerminalDeviceGateway
        {
            Devices =
            [
                new DetectedDevice
                {
                    Key = "usb:fb-1",
                    Serial = "FB001",
                    Protocol = DeviceProtocolKind.Fastboot,
                    Transport = DeviceTransportKind.Usb,
                    State = "fastboot"
                }
            ]
        };

        var listResult = await RunDispatchAsync(gateway, "fastboot", Environment.CurrentDirectory, ["devices"], ct);
        Assert.Equal(0, listResult.ExitCode);
        Assert.Contains("FB001\tfastboot", listResult.Stdout);

        var varResult = await RunDispatchAsync(gateway, "fastboot", Environment.CurrentDirectory, ["getvar", "product"], ct);
        Assert.Equal(0, varResult.ExitCode);
        Assert.Contains("product: mock-product", varResult.Stdout);

        var workDir = Path.Combine(Path.GetTempPath(), "uotan-fb-work");
        var flashResult = await RunDispatchAsync(gateway, "fastboot", workDir, ["flash", "boot", "boot.img"], ct);
        Assert.Equal(0, flashResult.ExitCode);
        Assert.Equal("boot", gateway.LastPartition);
        Assert.Equal(Path.GetFullPath(Path.Combine(workDir, "boot.img")), gateway.LastLocalPath);
        Assert.Contains("OKAY", flashResult.Stdout);
    }

    [Fact]
    public async Task Dispatcher_HdcListTargetsShellAndFileSend_RoutesToGateway()
    {
        var ct = TestContext.Current.CancellationToken;
        var gateway = new FakeTerminalDeviceGateway
        {
            Devices =
            [
                new DetectedDevice
                {
                    Key = "usb:hdc-1",
                    Serial = "HDC999",
                    Protocol = DeviceProtocolKind.Hdc,
                    Transport = DeviceTransportKind.Usb,
                    State = "Connected"
                }
            ]
        };

        var listResult = await RunDispatchAsync(gateway, "hdc", Environment.CurrentDirectory, ["list", "targets"], ct);
        Assert.Equal(0, listResult.ExitCode);
        Assert.Contains("HDC999", listResult.Stdout);

        var shellResult = await RunDispatchAsync(gateway, "hdc", Environment.CurrentDirectory, ["-t", "HDC999", "shell", "param", "get"], ct);
        Assert.Equal(0, shellResult.ExitCode);
        Assert.Equal("param get", gateway.LastCommand);
        Assert.Contains("hdc:param get", shellResult.Stdout);

        var workDir = Path.Combine(Path.GetTempPath(), "uotan-hdc-work");
        var sendResult = await RunDispatchAsync(gateway, "hdc", workDir, ["file", "send", "app.hap", "/data/local/tmp/app.hap"], ct);
        Assert.Equal(0, sendResult.ExitCode);
        Assert.Equal(Path.GetFullPath(Path.Combine(workDir, "app.hap")), gateway.LastLocalPath);
        Assert.Equal("/data/local/tmp/app.hap", gateway.LastRemotePath);
    }

    [Fact]
    public void ShimInjector_WindowsPowerShellAndUnixProfiles_GeneratesShimsAndPrependsPath()
    {
        var tempRoot = Path.Combine(Path.GetTempPath(), "uotan-shim-test-" + Guid.NewGuid().ToString("N"));
        try
        {
            var winDir = Path.Combine(tempRoot, "win");
            var pwshProfile = new TerminalProfile("PowerShell", @"C:\Program Files\PowerShell\7\pwsh.exe", ["-NoLogo"]);
            var winPlan = TerminalCliShimInjector.PrepareForSpawn(
                pwshProfile, "pipe-win", "tok-win", winDir, @"C:\App\UotanStudio.Desktop.exe", isWindowsOverride: true);

            Assert.True(File.Exists(Path.Combine(winDir, "uotan-cli-bridge.ps1")));
            Assert.True(File.Exists(Path.Combine(winDir, "uotan-profile-init.ps1")));
            Assert.True(File.Exists(Path.Combine(winDir, "adb.cmd")));
            Assert.True(File.Exists(Path.Combine(winDir, "fastboot.cmd")));
            Assert.True(File.Exists(Path.Combine(winDir, "hdc.cmd")));
            Assert.Contains("-NoExit", winPlan.Arguments);
            Assert.StartsWith(winDir, winPlan.Environment["PATH"], StringComparison.OrdinalIgnoreCase);
            Assert.Equal("pipe-win", winPlan.Environment[TerminalCliBridgeProtocol.PipeEnvVar]);
            Assert.Equal("tok-win", winPlan.Environment[TerminalCliBridgeProtocol.TokenEnvVar]);

            var unixDir = Path.Combine(tempRoot, "unix");
            var bashProfile = new TerminalProfile("bash", "/bin/bash", ["-l", "-i"]);
            var unixPlan = TerminalCliShimInjector.PrepareForSpawn(
                bashProfile, "pipe-unix", "tok-unix", unixDir, "/opt/uotan/UotanStudio.Desktop", isWindowsOverride: false);

            Assert.True(File.Exists(Path.Combine(unixDir, "adb")));
            Assert.True(File.Exists(Path.Combine(unixDir, "fastboot")));
            Assert.True(File.Exists(Path.Combine(unixDir, "hdc")));
            Assert.Contains("--terminal-cli-bridge adb", File.ReadAllText(Path.Combine(unixDir, "adb")));
            Assert.Equal(["-l", "-i"], unixPlan.Arguments);
            Assert.StartsWith(unixDir, unixPlan.Environment["PATH"], StringComparison.Ordinal);
        }
        finally
        {
            if (Directory.Exists(tempRoot))
            {
                Directory.Delete(tempRoot, recursive: true);
            }
        }
    }

    [Fact]
    public async Task PowerShellBridgeScript_WindowsLivePipe_StreamsOutputAndReturnsExitCode()
    {
        if (!OperatingSystem.IsWindows())
        {
            return;
        }

        var ct = TestContext.Current.CancellationToken;
        var tempRoot = Path.Combine(Path.GetTempPath(), "uotan-ps-bridge-" + Guid.NewGuid().ToString("N"));
        try
        {
            using var server = new TerminalCliBridgeServer(async (invocation, token) =>
            {
                await invocation.WriteStdoutLineAsync($"PS_OK:{invocation.Tool}:{string.Join('|', invocation.Arguments)}", token);
                await invocation.WriteStderrLineAsync("PS_ERR_LINE", token);
                return 7;
            });

            var pwsh = Path.Combine(Environment.SystemDirectory, "WindowsPowerShell", "v1.0", "powershell.exe");
            var profile = new TerminalProfile("Windows PowerShell", pwsh, ["-NoLogo"]);
            var plan = TerminalCliShimInjector.PrepareForSpawn(
                profile, server.PipeName, server.Token, tempRoot, Environment.ProcessPath, isWindowsOverride: true);

            var initScript = Path.Combine(tempRoot, "uotan-profile-init.ps1").Replace("'", "''", StringComparison.Ordinal);
            var startInfo = new ProcessStartInfo
            {
                FileName = pwsh,
                UseShellExecute = false,
                RedirectStandardOutput = true,
                RedirectStandardError = true,
                CreateNoWindow = true,
                WorkingDirectory = tempRoot
            };
            startInfo.ArgumentList.Add("-NoProfile");
            startInfo.ArgumentList.Add("-NonInteractive");
            startInfo.ArgumentList.Add("-ExecutionPolicy");
            startInfo.ArgumentList.Add("Bypass");
            startInfo.ArgumentList.Add("-Command");
            startInfo.ArgumentList.Add($". '{initScript}'; adb devices -l; exit $LASTEXITCODE");

            foreach (var pair in plan.Environment)
            {
                startInfo.Environment[pair.Key] = pair.Value;
            }

            using var process = Process.Start(startInfo);
            Assert.NotNull(process);
            var stdoutTask = process.StandardOutput.ReadToEndAsync(ct);
            var stderrTask = process.StandardError.ReadToEndAsync(ct);
            await process.WaitForExitAsync(ct);
            var stdout = await stdoutTask;
            var stderr = await stderrTask;

            Assert.True(process.ExitCode == 7, $"Expected exit 7, got {process.ExitCode}. stdout=[{stdout}] stderr=[{stderr}]");
            Assert.Contains("PS_OK:adb:devices|-l", stdout);
            Assert.Contains("PS_ERR_LINE", stderr);
        }
        finally
        {
            if (Directory.Exists(tempRoot))
            {
                Directory.Delete(tempRoot, recursive: true);
            }
        }
    }

    private static async Task<(int ExitCode, string Stdout, string Stderr)> RunDispatchAsync(
        ITerminalDeviceGateway gateway,
        string tool,
        string workingDirectory,
        string[] args,
        CancellationToken cancellationToken)
    {
        var stdout = new StringBuilder();
        var stderr = new StringBuilder();
        var invocation = new TerminalCliInvocation(
            tool,
            workingDirectory,
            args,
            Stream.Null,
            (frameType, payload, _) =>
            {
                var text = Encoding.UTF8.GetString(payload.Span);
                if (frameType == TerminalCliBridgeProtocol.FrameStdout)
                {
                    stdout.Append(text);
                }
                else if (frameType == TerminalCliBridgeProtocol.FrameStderr)
                {
                    stderr.Append(text);
                }

                return Task.CompletedTask;
            });

        var exitCode = await TerminalCliCommandDispatcher.ExecuteAsync(gateway, invocation, cancellationToken);
        return (exitCode, stdout.ToString(), stderr.ToString());
    }

    private sealed class FakeTerminalDeviceGateway : ITerminalDeviceGateway
    {
        public IReadOnlyList<DetectedDevice> Devices { get; set; } = [];
        public string? LastSerial { get; private set; }
        public string? LastCommand { get; private set; }
        public string? LastLocalPath { get; private set; }
        public string? LastRemotePath { get; private set; }
        public string? LastPartition { get; private set; }

        public IReadOnlyList<DetectedDevice> ScanDevices() => Devices;

        public Task<(string Stdout, string Stderr, int ExitCode)> RunAdbShellCommandAsync(
            DetectedDevice device, string command, CancellationToken cancellationToken)
        {
            LastSerial = device.Serial;
            LastCommand = command;
            return Task.FromResult(($"ok:{command}\n", string.Empty, 0));
        }

        public Task RunInteractiveShellAsync(
            DetectedDevice device, Stream input, Stream output, CancellationToken cancellationToken)
            => Task.CompletedTask;

        public Task PushAdbFileAsync(
            DetectedDevice device, string localPath, string remotePath, CancellationToken cancellationToken)
        {
            LastSerial = device.Serial;
            LastLocalPath = localPath;
            LastRemotePath = remotePath;
            return Task.CompletedTask;
        }

        public Task PullAdbFileAsync(
            DetectedDevice device, string remotePath, string localPath, CancellationToken cancellationToken)
        {
            LastSerial = device.Serial;
            LastRemotePath = remotePath;
            LastLocalPath = localPath;
            return Task.CompletedTask;
        }

        public Task ClearAdbLogcatAsync(DetectedDevice device, CancellationToken cancellationToken) => Task.CompletedTask;

        public Task<bool> RebootAsync(DetectedDevice device, string mode, CancellationToken cancellationToken)
            => Task.FromResult(true);

        public Task ConnectNetworkDeviceAsync(
            DeviceProtocolKind protocol, string address, CancellationToken cancellationToken) => Task.CompletedTask;

        public Task DisconnectAdbAsync(DetectedDevice device, CancellationToken cancellationToken) => Task.CompletedTask;

        public Task<string> PairAdbWithCodeAsync(string address, string code, CancellationToken cancellationToken)
            => Task.FromResult("paired");

        public Task StopAdbServerAsync(CancellationToken cancellationToken) => Task.CompletedTask;

        public Task<string> GetFastbootVariableAsync(
            DetectedDevice device, string name, CancellationToken cancellationToken)
            => Task.FromResult($"mock-{name}");

        public Task<IReadOnlyDictionary<string, string>> GetAllFastbootVariablesAsync(
            DetectedDevice device, CancellationToken cancellationToken)
            => Task.FromResult<IReadOnlyDictionary<string, string>>(new Dictionary<string, string> { ["product"] = "mock" });

        public Task<FastbootResponse> FlashFastbootPartitionAsync(
            DetectedDevice device, string partition, string imagePath, CancellationToken cancellationToken)
        {
            LastSerial = device.Serial;
            LastPartition = partition;
            LastLocalPath = imagePath;
            return Task.FromResult(new FastbootResponse { State = FastbootResponseState.Success, Info = "OKAY" });
        }

        public Task<FastbootResponse> EraseFastbootPartitionAsync(
            DetectedDevice device, string partition, CancellationToken cancellationToken)
            => Task.FromResult(new FastbootResponse { State = FastbootResponseState.Success, Info = "OKAY" });

        public Task<FastbootResponse> BootFastbootImageAsync(
            DetectedDevice device, string imagePath, CancellationToken cancellationToken)
            => Task.FromResult(new FastbootResponse { State = FastbootResponseState.Success, Info = "OKAY" });

        public Task<FastbootResponse> RunFastbootCommandAsync(
            DetectedDevice device, Func<FastbootSession, FastbootResponse> operation, CancellationToken cancellationToken)
            => Task.FromResult(new FastbootResponse { State = FastbootResponseState.Success, Info = "OKAY" });

        public Task<string> RunHdcShellAsync(DetectedDevice device, string command, CancellationToken cancellationToken)
        {
            LastSerial = device.Serial;
            LastCommand = command;
            return Task.FromResult($"hdc:{command}");
        }

        public Task<string> HdcSendFileAsync(
            DetectedDevice device, string localPath, string remotePath, CancellationToken cancellationToken)
        {
            LastSerial = device.Serial;
            LastLocalPath = localPath;
            LastRemotePath = remotePath;
            return Task.FromResult("FileTransfer finish");
        }

        public Task<string> HdcReceiveFileAsync(
            DetectedDevice device, string remotePath, string localPath, CancellationToken cancellationToken)
            => Task.FromResult("FileTransfer finish");

        public Task<string> HdcInstallAsync(DetectedDevice device, string localPath, CancellationToken cancellationToken)
            => Task.FromResult("AppMod finish");

        public Task<string> HdcUninstallAsync(DetectedDevice device, string bundle, CancellationToken cancellationToken)
            => Task.FromResult("AppMod finish");

        public Task<string> HdcDisconnectAsync(DetectedDevice device, CancellationToken cancellationToken)
            => Task.FromResult("Disconnected");

        public Task StopHdcServerAsync(CancellationToken cancellationToken) => Task.CompletedTask;
    }
}