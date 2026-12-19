using System.IO.Compression;
using System.Text;
using UotanStudio.Comm.Protocols.Fastboot;
using UotanStudio.Firmware.Formats.Apk;
using UotanStudio.Services.Devices;
using UotanStudio.Services.Terminal;
using UotanStudio.Tests.Firmware;
using UotanStudio.Tests.TestInfrastructure;
using Xunit;

namespace UotanStudio.Tests.Services;

public sealed class AabTerminalInstallTests
{
    [Fact(Timeout = 30000)]
    public async Task Install_AabExtension_ConvertsAndInstallsMultipleApks()
    {
        using var temp = new TempDirectory();
        var aabPath = Path.Combine(temp.Path, "app.aab");
        AabTestFixtures.CreateAabFile(aabPath);
        var gateway = new RecordingTerminalGateway();

        var result = await RunDispatchAsync(gateway, temp.Path, ["install", "-r", "app.aab"],
            TestContext.Current.CancellationToken);

        Assert.Equal(0, result.ExitCode);
        Assert.Single(gateway.ProbeCalls);
        Assert.Equal(2, gateway.Pushes.Count);
        var first = gateway.Pushes[0];
        var second = gateway.Pushes[1];
        Assert.Equal("com.example.bundle-base.apk", Path.GetFileName(first.LocalPath));
        Assert.Equal("com.example.bundle-runtime.apk", Path.GetFileName(second.LocalPath));
        using (var converted = new ZipArchive(new MemoryStream(first.Content), ZipArchiveMode.Read))
        {
            var entries = converted.Entries.Select(entry => entry.FullName).ToArray();
            Assert.Contains("lib/arm64-v8a/libfixture.so", entries);
            Assert.DoesNotContain("lib/x86_64/libfixture.so", entries);
        }

        var stagingDirectory = Path.GetDirectoryName(first.LocalPath)!;
        Assert.False(Directory.Exists(stagingDirectory));
        Assert.Equal(2, gateway.ShellCalls.Count);
        Assert.Equal(
            $"pm install-multiple -r '{first.RemotePath}' '{second.RemotePath}'",
            gateway.ShellCalls[0].Command);
        Assert.Equal($"rm -f '{first.RemotePath}' '{second.RemotePath}'", gateway.ShellCalls[1].Command);
    }

    [Fact(Timeout = 30000)]
    public async Task Install_RenamedAabContent_ConvertsAndInstallsMultipleApks()
    {
        using var temp = new TempDirectory();
        var renamedPath = Path.Combine(temp.Path, "app.bin");
        AabTestFixtures.CreateAabFile(renamedPath);
        var gateway = new RecordingTerminalGateway();

        var result = await RunDispatchAsync(gateway, temp.Path, ["install", "app.bin"],
            TestContext.Current.CancellationToken);

        Assert.Equal(0, result.ExitCode);
        Assert.Single(gateway.ProbeCalls);
        Assert.Equal(2, gateway.Pushes.Count);
        Assert.StartsWith("pm install-multiple ", gateway.ShellCalls[0].Command, StringComparison.Ordinal);
    }

    [Fact(Timeout = 20000)]
    public async Task Install_AabWithProbeFailure_UsesUnknownProfileAndStillConverts()
    {
        using var temp = new TempDirectory();
        var aabPath = Path.Combine(temp.Path, "app.aab");
        AabTestFixtures.CreateAabFile(aabPath);
        var gateway = new RecordingTerminalGateway { ProbeExitCode = 1, ProbeOutput = string.Empty };

        var result = await RunDispatchAsync(gateway, temp.Path, ["install", "app.aab"],
            TestContext.Current.CancellationToken);

        Assert.Equal(0, result.ExitCode);
        Assert.Single(gateway.ProbeCalls);
        Assert.Equal(2, gateway.Pushes.Count);
        Assert.StartsWith("pm install-multiple ", gateway.ShellCalls[0].Command, StringComparison.Ordinal);
    }

    [Fact(Timeout = 20000)]
    public async Task Install_InvalidAabExtension_ReportsErrorWithoutPushOrShell()
    {
        using var temp = new TempDirectory();
        var brokenPath = temp.Write("broken.aab", "not an android app bundle");
        var gateway = new RecordingTerminalGateway();

        var result = await RunDispatchAsync(gateway, temp.Path, ["install", "broken.aab"],
            TestContext.Current.CancellationToken);

        Assert.NotEqual(0, result.ExitCode);
        Assert.Contains("AAB", result.Stderr);
        Assert.Empty(gateway.Pushes);
        Assert.Empty(gateway.ShellCalls);
        Assert.Empty(gateway.ProbeCalls);
    }

    [Fact(Timeout = 20000)]
    public async Task Install_Apk_StillPushesAndRunsPmInstall()
    {
        var ct = TestContext.Current.CancellationToken;
        using var temp = new TempDirectory();
        var apkPath = Path.Combine(temp.Path, "app.apk");
        await File.WriteAllBytesAsync(apkPath,
            AndroidPackageTestFixtures.CreateApkBytes(packageName: "com.example.app"), ct);
        var gateway = new RecordingTerminalGateway();

        var result = await RunDispatchAsync(gateway, temp.Path, ["install", "-r", "app.apk"], ct);

        Assert.Equal(0, result.ExitCode);
        Assert.Empty(gateway.ProbeCalls);
        var push = Assert.Single(gateway.Pushes);
        Assert.Equal(apkPath, push.LocalPath);
        Assert.Matches(@"^/data/local/tmp/uotan_[0-9a-f]{32}\.apk$", push.RemotePath);
        Assert.Equal(2, gateway.ShellCalls.Count);
        Assert.Equal($"pm install -r '{push.RemotePath}'", gateway.ShellCalls[0].Command);
        Assert.Equal($"rm -f '{push.RemotePath}'", gateway.ShellCalls[1].Command);
    }

    private static async Task<(int ExitCode, string Stdout, string Stderr)> RunDispatchAsync(
        ITerminalDeviceGateway gateway,
        string workingDirectory,
        string[] args,
        CancellationToken cancellationToken)
    {
        var stdout = new StringBuilder();
        var stderr = new StringBuilder();
        var invocation = new TerminalCliInvocation(
            "adb",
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

    private sealed record PushRecord(string LocalPath, string RemotePath, byte[] Content);

    private sealed record ShellCall(string Command);

    private sealed class RecordingTerminalGateway : ITerminalDeviceGateway
    {
        public IReadOnlyList<DetectedDevice> Devices { get; } =
        [
            new DetectedDevice
            {
                Key = "usb:adb-aab-install",
                Serial = "AABINSTALL1",
                Protocol = DeviceProtocolKind.Adb,
                Transport = DeviceTransportKind.Usb,
                State = "device"
            }
        ];

        public List<PushRecord> Pushes { get; } = [];

        public List<ShellCall> ShellCalls { get; } = [];

        public List<string> ProbeCalls { get; } = [];

        public string ProbeOutput { get; set; } = AabTestFixtures.StandardProbeOutput;

        public int ProbeExitCode { get; set; }

        public bool ProbeThrows { get; set; }

        public IReadOnlyList<DetectedDevice> ScanDevices() => Devices;

        public Task<(string Stdout, string Stderr, int ExitCode)> RunAdbShellCommandAsync(
            DetectedDevice device, string command, CancellationToken cancellationToken)
        {
            if (string.Equals(command, AndroidDeviceProfile.GetpropProbeCommand, StringComparison.Ordinal))
            {
                ProbeCalls.Add(command);
                if (ProbeThrows)
                {
                    throw new IOException("probe failed");
                }

                return Task.FromResult((ProbeExitCode == 0 ? ProbeOutput : string.Empty, string.Empty, ProbeExitCode));
            }

            ShellCalls.Add(new ShellCall(command));
            if (command.StartsWith("rm -f ", StringComparison.Ordinal))
            {
                return Task.FromResult((string.Empty, string.Empty, 0));
            }

            return Task.FromResult(("Success\n", string.Empty, 0));
        }

        public Task PushAdbFileAsync(
            DetectedDevice device, string localPath, string remotePath, CancellationToken cancellationToken)
        {
            Pushes.Add(new PushRecord(localPath, remotePath, File.ReadAllBytes(localPath)));
            return Task.CompletedTask;
        }

        public Task RunInteractiveShellAsync(
            DetectedDevice device, Stream input, Stream output, CancellationToken cancellationToken)
            => throw new NotSupportedException();

        public Task PullAdbFileAsync(
            DetectedDevice device, string remotePath, string localPath, CancellationToken cancellationToken)
            => throw new NotSupportedException();

        public Task ClearAdbLogcatAsync(DetectedDevice device, CancellationToken cancellationToken)
            => throw new NotSupportedException();

        public Task<bool> RebootAsync(DetectedDevice device, string mode, CancellationToken cancellationToken)
            => throw new NotSupportedException();

        public Task ConnectNetworkDeviceAsync(
            DeviceProtocolKind protocol, string address, CancellationToken cancellationToken)
            => throw new NotSupportedException();

        public Task DisconnectAdbAsync(DetectedDevice device, CancellationToken cancellationToken)
            => throw new NotSupportedException();

        public Task<string> PairAdbWithCodeAsync(string address, string code, CancellationToken cancellationToken)
            => throw new NotSupportedException();

        public Task StopAdbServerAsync(CancellationToken cancellationToken)
            => throw new NotSupportedException();

        public Task<string> GetFastbootVariableAsync(
            DetectedDevice device, string name, CancellationToken cancellationToken)
            => throw new NotSupportedException();

        public Task<IReadOnlyDictionary<string, string>> GetAllFastbootVariablesAsync(
            DetectedDevice device, CancellationToken cancellationToken)
            => throw new NotSupportedException();

        public Task<FastbootResponse> FlashFastbootPartitionAsync(
            DetectedDevice device, string partition, string imagePath, CancellationToken cancellationToken)
            => throw new NotSupportedException();

        public Task<FastbootResponse> EraseFastbootPartitionAsync(
            DetectedDevice device, string partition, CancellationToken cancellationToken)
            => throw new NotSupportedException();

        public Task<FastbootResponse> BootFastbootImageAsync(
            DetectedDevice device, string imagePath, CancellationToken cancellationToken)
            => throw new NotSupportedException();

        public Task<FastbootResponse> RunFastbootCommandAsync(
            DetectedDevice device, Func<FastbootSession, FastbootResponse> operation, CancellationToken cancellationToken)
            => throw new NotSupportedException();

        public Task<string> RunHdcShellAsync(
            DetectedDevice device, string command, CancellationToken cancellationToken)
            => throw new NotSupportedException();

        public Task<string> HdcSendFileAsync(
            DetectedDevice device, string localPath, string remotePath, CancellationToken cancellationToken)
            => throw new NotSupportedException();

        public Task<string> HdcReceiveFileAsync(
            DetectedDevice device, string remotePath, string localPath, CancellationToken cancellationToken)
            => throw new NotSupportedException();

        public Task<string> HdcInstallAsync(
            DetectedDevice device, string localPath, CancellationToken cancellationToken)
            => throw new NotSupportedException();

        public Task<string> HdcUninstallAsync(
            DetectedDevice device, string bundle, CancellationToken cancellationToken)
            => throw new NotSupportedException();

        public Task<string> HdcDisconnectAsync(DetectedDevice device, CancellationToken cancellationToken)
            => throw new NotSupportedException();

        public Task StopHdcServerAsync(CancellationToken cancellationToken)
            => throw new NotSupportedException();
    }
}