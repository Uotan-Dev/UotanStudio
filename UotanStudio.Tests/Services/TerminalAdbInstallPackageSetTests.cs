using System.Text;
using UotanStudio.Comm.Protocols.Fastboot;
using UotanStudio.Firmware.Formats.Apk;
using UotanStudio.Services.Devices;
using UotanStudio.Services.Terminal;
using UotanStudio.Tests.Firmware;
using Xunit;

namespace UotanStudio.Tests.Services;

public sealed class TerminalAdbInstallPackageSetTests
{
    [Fact]
    public async Task Install_Apk_PushesSingleFileAndRunsPmInstall()
    {
        var ct = TestContext.Current.CancellationToken;
        using var temp = new TempDirectory();
        var apkPath = Path.Combine(temp.Root, "app.apk");
        await File.WriteAllBytesAsync(apkPath, AndroidPackageTestFixtures.CreateApkBytes(packageName: "com.example.app"), ct);
        var gateway = new RecordingTerminalDeviceGateway
        {
            InstallStdout = "Success\n",
            InstallStderr = "Failure [INSTALL_FAILED_TEST]\n",
            InstallExitCode = 7
        };

        var result = await RunDispatchAsync(gateway, temp.Root, ["install", "-r", "-g", "app.apk"], ct);

        Assert.Equal(7, result.ExitCode);
        Assert.Equal("Success\n", result.Stdout);
        Assert.Equal("Failure [INSTALL_FAILED_TEST]\n", result.Stderr);
        var push = Assert.Single(gateway.Pushes);
        Assert.Equal(apkPath, push.LocalPath);
        Assert.Matches(@"^/data/local/tmp/uotan_[0-9a-f]{32}\.apk$", push.RemotePath);
        Assert.Equal(ct, push.Token);
        Assert.Equal(2, gateway.ShellCalls.Count);
        Assert.Equal($"pm install -r -g '{push.RemotePath}'", gateway.ShellCalls[0].Command);
        Assert.Equal(ct, gateway.ShellCalls[0].Token);
        Assert.Equal($"rm -f '{push.RemotePath}'", gateway.ShellCalls[1].Command);
        Assert.False(gateway.ShellCalls[1].Token.CanBeCanceled);
    }

    [Fact]
    public async Task Install_Xapk_ExtractsSplitsPushesEachAndInstallsMultiple()
    {
        var ct = TestContext.Current.CancellationToken;
        using var temp = new TempDirectory();
        var baseBytes = AndroidPackageTestFixtures.CreateApkBytes(packageName: "com.example.xapk");
        var splitBytes = AndroidPackageTestFixtures.CreateApkBytes(packageName: "com.example.xapk", splitName: "config.arm64_v8a", abi: "arm64-v8a");
        var xapkPath = Path.Combine(temp.Root, "bundle.xapk");
        AndroidPackageTestFixtures.CreateZipFile(xapkPath,
            ("manifest.json", """{"split_apks":[{"file":"base.apk","id":"base"},{"file":"config.arm64_v8a.apk","id":"config.arm64_v8a"}]}"""u8.ToArray()),
            ("base.apk", baseBytes),
            ("config.arm64_v8a.apk", splitBytes));
        var gateway = new RecordingTerminalDeviceGateway
        {
            InstallStdout = "Success\n",
            InstallStderr = "stream-output\n"
        };

        var result = await RunDispatchAsync(gateway, temp.Root, ["install", "-r", "-d", "-g", "-t", "bundle.xapk"], ct);

        Assert.Equal(0, result.ExitCode);
        Assert.Equal("Success\n", result.Stdout);
        Assert.Equal("stream-output\n", result.Stderr);
        Assert.Single(gateway.ProbeCalls);
        Assert.Equal(2, gateway.Pushes.Count);
        var first = gateway.Pushes[0];
        var second = gateway.Pushes[1];
        Assert.Equal(baseBytes, first.Content);
        Assert.Equal(splitBytes, second.Content);
        Assert.Matches(@"^/data/local/tmp/uotan_[0-9a-f]{32}_0\.apk$", first.RemotePath);
        Assert.Matches(@"^/data/local/tmp/uotan_[0-9a-f]{32}_1\.apk$", second.RemotePath);
        Assert.Equal(first.StagingDirectory, second.StagingDirectory);
        Assert.NotNull(first.StagingDirectory);
        Assert.StartsWith(Path.GetTempPath(), first.StagingDirectory);
        Assert.False(Directory.Exists(first.StagingDirectory));
        Assert.Equal(ct, first.Token);
        Assert.Equal(ct, second.Token);
        Assert.Equal(2, gateway.ShellCalls.Count);
        Assert.Equal($"pm install-multiple -r -d -g -t '{first.RemotePath}' '{second.RemotePath}'", gateway.ShellCalls[0].Command);
        Assert.Equal(ct, gateway.ShellCalls[0].Token);
        Assert.Equal($"rm -f '{first.RemotePath}' '{second.RemotePath}'", gateway.ShellCalls[1].Command);
        Assert.False(gateway.ShellCalls[1].Token.CanBeCanceled);
    }

    [Fact]
    public async Task Install_Apks_SelectsSplitsWithoutInstantAndInstallsMultiple()
    {
        var ct = TestContext.Current.CancellationToken;
        using var temp = new TempDirectory();
        var baseBytes = AndroidPackageTestFixtures.CreateApkBytes(packageName: "com.example.apks");
        var splitBytes = AndroidPackageTestFixtures.CreateApkBytes(packageName: "com.example.apks", splitName: "config.arm64_v8a", abi: "arm64-v8a");
        var instantBytes = AndroidPackageTestFixtures.CreateApkBytes(packageName: "com.example.apks", splitName: "instant-base");
        var apksPath = Path.Combine(temp.Root, "bundle.apks");
        AndroidPackageTestFixtures.CreateZipFile(apksPath,
            ("toc.pb", [1, 2, 3]),
            ("splits/base-master.apk", baseBytes),
            ("splits/config.arm64_v8a.apk", splitBytes),
            ("instant/instant-base.apk", instantBytes));
        var gateway = new RecordingTerminalDeviceGateway();

        var result = await RunDispatchAsync(gateway, temp.Root, ["install", "-r", "bundle.apks"], ct);

        Assert.Equal(0, result.ExitCode);
        Assert.Equal(2, gateway.Pushes.Count);
        Assert.Equal(baseBytes, gateway.Pushes[0].Content);
        Assert.Equal(splitBytes, gateway.Pushes[1].Content);
        Assert.DoesNotContain(gateway.Pushes, push => push.Content.SequenceEqual(instantBytes));
        Assert.Matches(@"^/data/local/tmp/uotan_[0-9a-f]{32}_0\.apk$", gateway.Pushes[0].RemotePath);
        Assert.Matches(@"^/data/local/tmp/uotan_[0-9a-f]{32}_1\.apk$", gateway.Pushes[1].RemotePath);
        Assert.Equal($"pm install-multiple -r '{gateway.Pushes[0].RemotePath}' '{gateway.Pushes[1].RemotePath}'", gateway.ShellCalls[0].Command);
        Assert.Equal($"rm -f '{gateway.Pushes[0].RemotePath}' '{gateway.Pushes[1].RemotePath}'", gateway.ShellCalls[1].Command);
        Assert.False(Directory.Exists(gateway.Pushes[0].StagingDirectory));
    }

    [Fact(Timeout = 20000)]
    public async Task Install_Xapk_ProfileFiltersNonMatchingSplits()
    {
        var ct = TestContext.Current.CancellationToken;
        using var temp = new TempDirectory();
        var xapkPath = AabTestFixtures.CreateProfileXapk(Path.Combine(temp.Root, "bundle.xapk"));
        var gateway = new RecordingTerminalDeviceGateway();

        var result = await RunDispatchAsync(gateway, temp.Root, ["install", "-r", "bundle.xapk"], ct);

        Assert.Equal(0, result.ExitCode);
        Assert.Single(gateway.ProbeCalls);
        Assert.Equal(
            ["base.apk", "config.arm64_v8a.apk", "config.armeabi_v7a.apk", "config.xxhdpi.apk", "config.zh.apk", "config.v34.apk"],
            gateway.Pushes.Select(push => Path.GetFileName(push.LocalPath)).ToArray());
        Assert.Equal(2, gateway.ShellCalls.Count);
        var install = gateway.ShellCalls[0];
        Assert.StartsWith("pm install-multiple -r ", install.Command, StringComparison.Ordinal);
        Assert.All(gateway.Pushes, push => Assert.Contains($"'{push.RemotePath}'", install.Command));
        Assert.StartsWith("rm -f ", gateway.ShellCalls[1].Command, StringComparison.Ordinal);
    }

    [Fact(Timeout = 20000)]
    public async Task Install_Apks_ProfileFiltersSplitsAndKeepsMasters()
    {
        var ct = TestContext.Current.CancellationToken;
        using var temp = new TempDirectory();
        var apksPath = AabTestFixtures.CreateProfileApks(Path.Combine(temp.Root, "bundle.apks"));
        var gateway = new RecordingTerminalDeviceGateway();

        var result = await RunDispatchAsync(gateway, temp.Root, ["install", "bundle.apks"], ct);

        Assert.Equal(0, result.ExitCode);
        Assert.Single(gateway.ProbeCalls);
        Assert.Equal(
            ["base-master.apk", "base-arm64_v8a.apk", "base-xxhdpi.apk", "base-zh.apk", "feature-master.apk"],
            gateway.Pushes.Select(push => Path.GetFileName(push.LocalPath)).ToArray());
        Assert.Equal(2, gateway.ShellCalls.Count);
        Assert.StartsWith("pm install-multiple ", gateway.ShellCalls[0].Command, StringComparison.Ordinal);
        Assert.StartsWith("rm -f ", gateway.ShellCalls[1].Command, StringComparison.Ordinal);
    }

    [Fact(Timeout = 20000)]
    public async Task Install_Xapk_ProfileProbeFailure_UsesUnknownProfileAndKeepsAllSplits()
    {
        var ct = TestContext.Current.CancellationToken;
        using var temp = new TempDirectory();
        var xapkPath = AabTestFixtures.CreateProfileXapk(Path.Combine(temp.Root, "bundle.xapk"));
        var gateway = new RecordingTerminalDeviceGateway { ProbeExitCode = 1, ProbeOutput = string.Empty };

        var result = await RunDispatchAsync(gateway, temp.Root, ["install", "bundle.xapk"], ct);

        Assert.Equal(0, result.ExitCode);
        Assert.Single(gateway.ProbeCalls);
        Assert.Equal(10, gateway.Pushes.Count);
        Assert.StartsWith("pm install-multiple ", gateway.ShellCalls[0].Command, StringComparison.Ordinal);
    }

    [Fact]
    public async Task Install_InvalidXapk_ReportsErrorWithoutPushingOrRunningCommands()
    {
        var ct = TestContext.Current.CancellationToken;
        using var temp = new TempDirectory();
        await File.WriteAllTextAsync(Path.Combine(temp.Root, "broken.xapk"), "not an android package", ct);
        var gateway = new RecordingTerminalDeviceGateway();

        var result = await RunDispatchAsync(gateway, temp.Root, ["install", "broken.xapk"], ct);

        Assert.NotEqual(0, result.ExitCode);
        Assert.Contains("not a valid", result.Stderr);
        Assert.Empty(gateway.Pushes);
        Assert.Empty(gateway.ShellCalls);
    }

    [Fact]
    public async Task Install_ApksWithOnlyInstantEntries_ReportsNoInstallableApkWithoutPushing()
    {
        var ct = TestContext.Current.CancellationToken;
        using var temp = new TempDirectory();
        var apksPath = Path.Combine(temp.Root, "instant-only.apks");
        AndroidPackageTestFixtures.CreateZipFile(apksPath,
            ("toc.pb", [1, 2, 3]),
            ("instant/instant-base.apk", AndroidPackageTestFixtures.CreateApkBytes(packageName: "com.example.instant", splitName: "instant-base")));
        var gateway = new RecordingTerminalDeviceGateway();

        var result = await RunDispatchAsync(gateway, temp.Root, ["install", "instant-only.apks"], ct);

        Assert.NotEqual(0, result.ExitCode);
        Assert.Contains("no installable APK", result.Stderr);
        Assert.Empty(gateway.Pushes);
        Assert.Empty(gateway.ShellCalls);
    }

    [Fact]
    public async Task Install_Xapk_WhenPushIsCancelled_CleansRemoteAndStagingWithUncancelableToken()
    {
        var ct = TestContext.Current.CancellationToken;
        using var temp = new TempDirectory();
        var xapkPath = Path.Combine(temp.Root, "cancel.xapk");
        AndroidPackageTestFixtures.CreateZipFile(xapkPath,
            ("manifest.json", """{"split_apks":[{"file":"base.apk","id":"base"},{"file":"config.arm64_v8a.apk","id":"config.arm64_v8a"}]}"""u8.ToArray()),
            ("base.apk", AndroidPackageTestFixtures.CreateApkBytes(packageName: "com.example.cancel")),
            ("config.arm64_v8a.apk", AndroidPackageTestFixtures.CreateApkBytes(packageName: "com.example.cancel", splitName: "config.arm64_v8a", abi: "arm64-v8a")));
        var gateway = new RecordingTerminalDeviceGateway { ThrowOnPushIndex = 1 };

        await Assert.ThrowsAnyAsync<OperationCanceledException>(() =>
            RunDispatchAsync(gateway, temp.Root, ["install", "-r", "cancel.xapk"], ct));

        Assert.Equal(2, gateway.Pushes.Count);
        var stagingDirectory = gateway.Pushes[0].StagingDirectory;
        Assert.NotNull(stagingDirectory);
        Assert.False(Directory.Exists(stagingDirectory));
        var cleanup = Assert.Single(gateway.ShellCalls);
        Assert.Equal($"rm -f '{gateway.Pushes[0].RemotePath}' '{gateway.Pushes[1].RemotePath}'", cleanup.Command);
        Assert.False(cleanup.Token.CanBeCanceled);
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

    private sealed class TempDirectory : IDisposable
    {
        public TempDirectory()
        {
            Root = Path.Combine(Path.GetTempPath(), "uotan-terminal-install-tests-" + Guid.NewGuid().ToString("N"));
            Directory.CreateDirectory(Root);
        }

        public string Root { get; }

        public void Dispose()
        {
            try
            {
                if (Directory.Exists(Root))
                {
                    Directory.Delete(Root, recursive: true);
                }
            }
            catch (Exception)
            {
            }
        }
    }

    private sealed record PushRecord(
        string LocalPath,
        string RemotePath,
        CancellationToken Token,
        byte[] Content,
        string? StagingDirectory);

    private sealed record ShellCall(string Command, CancellationToken Token);

    private sealed class RecordingTerminalDeviceGateway : ITerminalDeviceGateway
    {
        public IReadOnlyList<DetectedDevice> Devices { get; } =
        [
            new DetectedDevice
            {
                Key = "usb:adb-install",
                Serial = "INSTALL1",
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

        public string InstallStdout { get; set; } = string.Empty;

        public string InstallStderr { get; set; } = string.Empty;

        public int InstallExitCode { get; set; }

        public int? ThrowOnPushIndex { get; set; }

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

            ShellCalls.Add(new ShellCall(command, cancellationToken));
            if (command.StartsWith("rm -f ", StringComparison.Ordinal))
            {
                return Task.FromResult((string.Empty, string.Empty, 0));
            }

            return Task.FromResult((InstallStdout, InstallStderr, InstallExitCode));
        }

        public Task PushAdbFileAsync(
            DetectedDevice device, string localPath, string remotePath, CancellationToken cancellationToken)
        {
            var index = Pushes.Count;
            var content = File.ReadAllBytes(localPath);
            Pushes.Add(new PushRecord(localPath, remotePath, cancellationToken, content, Path.GetDirectoryName(localPath)));
            if (ThrowOnPushIndex == index)
            {
                throw new OperationCanceledException(cancellationToken);
            }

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