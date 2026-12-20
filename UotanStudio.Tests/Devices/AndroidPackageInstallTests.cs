using System.IO.Compression;
using System.Text;
using UotanStudio.Comm.Contracts;
using UotanStudio.Comm.Devices.Operations;
using UotanStudio.Firmware.Formats.Apk;
using UotanStudio.Tests.Firmware;
using UotanStudio.Tests.TestInfrastructure;
using Xunit;
using AdbShellResult = UotanStudio.Comm.Protocols.Adb.ShellResult;
using AdbSyncCompression = UotanStudio.Comm.Protocols.Adb.AdbSyncCompression;
using SyncEntry = UotanStudio.Comm.Protocols.Adb.SyncEntry;
using SyncEntry64 = UotanStudio.Comm.Protocols.Adb.SyncEntry64;

namespace UotanStudio.Tests.Devices;

public class AndroidPackageInstallTests
{
    [Fact(Timeout = 20000)]
    public async Task InstallOnlineAsync_ApkFile_PushesAndRunsPmInstall()
    {
        using var temp = new TempDirectory();
        var apkPath = CreateApk(Path.Combine(temp.Path, "demo.apk"));
        var session = new RecordingAdbSession();
        var progress = new RecordingProgress();

        await FlashServiceOperations.InstallOnlineAsync(
            session, apkPath, progress, TestContext.Current.CancellationToken);

        var push = Assert.Single(session.Pushes);
        Assert.Equal(apkPath, push.LocalPath);
        Assert.True(push.LocalExisted);
        Assert.Equal("/data/local/tmp/demo.apk", push.RemotePath);
        var command = Assert.Single(session.Commands);
        Assert.Equal("pm install -r \"/data/local/tmp/demo.apk\"", command.Command);
        Assert.False(command.Cancelled);
        Assert.Contains(progress.Entries, entry => entry.Stage == FlashServiceStage.AdbPush);
        Assert.Contains(progress.Entries, entry => entry.Stage == FlashServiceStage.AdbCommand
            && entry.Detail == command.Command);
    }

    [Fact(Timeout = 20000)]
    public async Task InstallOnlineAsync_XapkFile_ExtractsPushesInstallMultipleAndCleans()
    {
        using var temp = new TempDirectory();
        var xapkPath = CreateXapk(temp, "demo.xapk");
        var session = new RecordingAdbSession();
        var progress = new RecordingProgress();

        await FlashServiceOperations.InstallOnlineAsync(
            session, xapkPath, progress, TestContext.Current.CancellationToken);

        Assert.Equal(2, session.Pushes.Count);
        var first = session.Pushes[0];
        var second = session.Pushes[1];
        Assert.True(first.LocalExisted);
        Assert.True(second.LocalExisted);
        Assert.Matches(@"^/data/local/tmp/uotan_[0-9a-f]{32}_0\.apk$", first.RemotePath);
        Assert.Matches(@"^/data/local/tmp/uotan_[0-9a-f]{32}_1\.apk$", second.RemotePath);
        Assert.NotEqual(first.LocalPath, second.LocalPath);
        var stagingDirectory = Path.GetDirectoryName(first.LocalPath)!;
        Assert.Equal(stagingDirectory, Path.GetDirectoryName(second.LocalPath));
        Assert.False(Directory.Exists(stagingDirectory));
        var install = Assert.Single(session.Commands, command =>
            command.Command.StartsWith("pm install-multiple -r ", StringComparison.Ordinal));
        Assert.Equal(
            $"pm install-multiple -r \"{first.RemotePath}\" \"{second.RemotePath}\"",
            install.Command);
        Assert.False(install.Cancelled);
        var cleanup = Assert.Single(session.Commands, command =>
            command.Command.StartsWith("rm -f ", StringComparison.Ordinal));
        Assert.Equal($"rm -f \"{first.RemotePath}\" \"{second.RemotePath}\"", cleanup.Command);
        Assert.False(cleanup.Cancelled);
        Assert.Contains(progress.Entries, entry => entry.Stage == FlashServiceStage.AdbPush);
        Assert.Contains(progress.Entries, entry => entry.Stage == FlashServiceStage.AdbCommand
            && entry.Detail == install.Command);
    }

    [Fact(Timeout = 20000)]
    public async Task InstallOnlineAsync_InvalidXapkContent_ThrowsBeforePush()
    {
        using var temp = new TempDirectory();
        var invalidPath = temp.Write("broken.xapk", "not an android package set");
        var session = new RecordingAdbSession();

        var exception = await Assert.ThrowsAsync<FlashServiceOperationException>(() =>
            FlashServiceOperations.InstallOnlineAsync(
                session, invalidPath, null, TestContext.Current.CancellationToken));

        Assert.Equal(FlashServiceFailure.DeviceCommandRejected, exception.Failure);
        Assert.Empty(session.Pushes);
        Assert.Empty(session.Commands);
    }

    [Fact(Timeout = 20000)]
    public async Task InstallOnlineAsync_ZipFile_PushesAndAppliesUpdate()
    {
        using var temp = new TempDirectory();
        var zipPath = CreateZip(Path.Combine(temp.Path, "update.zip"));
        var session = new RecordingAdbSession();

        await FlashServiceOperations.InstallOnlineAsync(
            session, zipPath, null, TestContext.Current.CancellationToken);

        var push = Assert.Single(session.Pushes);
        Assert.Equal("/data/local/tmp/update.zip", push.RemotePath);
        var command = Assert.Single(session.Commands);
        Assert.Equal("apply update \"/data/local/tmp/update.zip\"", command.Command);
    }

    [Fact(Timeout = 20000)]
    public async Task InstallOnlineAsync_XapkInstallRejected_CleansRemoteAndStaging()
    {
        using var temp = new TempDirectory();
        var xapkPath = CreateXapk(temp, "demo.xapk");
        var session = new RecordingAdbSession
        {
            FailCommand = "pm install-multiple",
            FailureExitCode = 1,
            FailureStderr = "Failure [INSTALL_FAILED_VERSION_DOWNGRADE]"
        };

        var exception = await Assert.ThrowsAsync<FlashServiceOperationException>(() =>
            FlashServiceOperations.InstallOnlineAsync(
                session, xapkPath, null, TestContext.Current.CancellationToken));

        Assert.Equal(FlashServiceFailure.DeviceCommandRejected, exception.Failure);
        Assert.Equal(1, exception.Code);
        Assert.Contains("INSTALL_FAILED_VERSION_DOWNGRADE", exception.Diagnostic);
        Assert.Single(session.Commands, command => command.Command.StartsWith("pm install-multiple -r ", StringComparison.Ordinal));
        Assert.Single(session.Commands, command => command.Command.StartsWith("rm -f ", StringComparison.Ordinal));
        Assert.Equal(2, session.Pushes.Count);
        var stagingDirectory = Path.GetDirectoryName(session.Pushes[0].LocalPath)!;
        Assert.False(Directory.Exists(stagingDirectory));
    }

    [Fact(Timeout = 20000)]
    public async Task InstallOnlineAsync_ApksFile_InstallsOnlySplitApks()
    {
        using var temp = new TempDirectory();
        var apksPath = CreateApks(temp, "demo.apks");
        var session = new RecordingAdbSession();

        await FlashServiceOperations.InstallOnlineAsync(
            session, apksPath, null, TestContext.Current.CancellationToken);

        Assert.Equal(2, session.Pushes.Count);
        var install = Assert.Single(session.Commands, command =>
            command.Command.StartsWith("pm install-multiple -r ", StringComparison.Ordinal));
        Assert.Contains($"\"{session.Pushes[0].RemotePath}\"", install.Command);
        Assert.Contains($"\"{session.Pushes[1].RemotePath}\"", install.Command);
        Assert.NotEqual(session.Pushes[0].RemotePath, session.Pushes[1].RemotePath);
        Assert.Single(session.Commands, command =>
            command.Command.StartsWith("rm -f ", StringComparison.Ordinal));
        var stagingDirectory = Path.GetDirectoryName(session.Pushes[0].LocalPath)!;
        Assert.False(Directory.Exists(stagingDirectory));
    }

    [Fact(Timeout = 20000)]
    public async Task InstallOnlineAsync_CancelledToken_ThrowsBeforePush()
    {
        using var temp = new TempDirectory();
        var apkPath = CreateApk(Path.Combine(temp.Path, "demo.apk"));
        var session = new RecordingAdbSession();
        using var cancellation = CancellationTokenSource.CreateLinkedTokenSource(
            TestContext.Current.CancellationToken);
        cancellation.Cancel();

        await Assert.ThrowsAnyAsync<OperationCanceledException>(() =>
            FlashServiceOperations.InstallOnlineAsync(session, apkPath, null, cancellation.Token));

        Assert.Empty(session.Pushes);
        Assert.Empty(session.Commands);
    }

    private static string CreateApk(string path)
    {
        Directory.CreateDirectory(Path.GetDirectoryName(path)!);
        File.WriteAllBytes(path, AndroidPackageTestFixtures.CreateApkBytes(packageName: "com.example.demo"));
        return path;
    }

    private static string CreateZip(string path)
    {
        Directory.CreateDirectory(Path.GetDirectoryName(path)!);
        using var archive = ZipFile.Open(path, ZipArchiveMode.Create);
        using (var entry = archive.CreateEntry("payload.bin").Open())
        {
            entry.Write([1, 2, 3, 4]);
        }

        return path;
    }

    private static string CreateXapk(TempDirectory temp, string fileName)
    {
        var baseApk = Path.Combine(temp.Path, "inner-base.apk");
        File.WriteAllBytes(baseApk, AndroidPackageTestFixtures.CreateApkBytes(
            packageName: "com.example.demo", versionName: "1.0", versionCode: 1));
        var splitApk = Path.Combine(temp.Path, "inner-split.apk");
        File.WriteAllBytes(splitApk, AndroidPackageTestFixtures.CreateApkBytes(
            packageName: "com.example.demo", versionName: "1.0", versionCode: 1,
            splitName: "config.arm64_v8a", abi: "arm64-v8a"));
        var path = Path.Combine(temp.Path, fileName);
        using var archive = ZipFile.Open(path, ZipArchiveMode.Create);
        using (var writer = new StreamWriter(archive.CreateEntry("manifest.json").Open(), new UTF8Encoding(false)))
        {
            writer.Write("""
            {
              "xapk_version": 2,
              "package_name": "com.example.demo",
              "name": "Demo",
              "version_code": "1",
              "version_name": "1.0",
              "split_apks": [
                {"file": "com.example.demo.apk", "id": "base"},
                {"file": "config.arm64_v8a.apk", "id": "config.arm64_v8a"}
              ]
            }
            """);
        }

        archive.CreateEntryFromFile(baseApk, "com.example.demo.apk");
        archive.CreateEntryFromFile(splitApk, "config.arm64_v8a.apk");
        return path;
    }

    private static string CreateApks(TempDirectory temp, string fileName)
    {
        var baseApk = Path.Combine(temp.Path, "apks-base.apk");
        File.WriteAllBytes(baseApk, AndroidPackageTestFixtures.CreateApkBytes(
            packageName: "com.example.apks", versionName: "1.0", versionCode: 1));
        var splitApk = Path.Combine(temp.Path, "apks-split.apk");
        File.WriteAllBytes(splitApk, AndroidPackageTestFixtures.CreateApkBytes(
            packageName: "com.example.apks", versionName: "1.0", versionCode: 1,
            splitName: "config.arm64_v8a", abi: "arm64-v8a"));
        var instantApk = Path.Combine(temp.Path, "apks-instant.apk");
        File.WriteAllBytes(instantApk, AndroidPackageTestFixtures.CreateApkBytes(
            packageName: "com.example.apks", versionName: "1.0", versionCode: 1,
            splitName: "instant-master"));
        var standaloneApk = Path.Combine(temp.Path, "apks-standalone.apk");
        File.WriteAllBytes(standaloneApk, AndroidPackageTestFixtures.CreateApkBytes(
            packageName: "com.example.apks", versionName: "1.0", versionCode: 1));
        var path = Path.Combine(temp.Path, fileName);
        using var archive = ZipFile.Open(path, ZipArchiveMode.Create);
        using (var entry = archive.CreateEntry("toc.pb").Open())
        {
            entry.Write([0x0A, 0x00]);
        }

        archive.CreateEntryFromFile(baseApk, "splits/base-master.apk");
        archive.CreateEntryFromFile(splitApk, "splits/base-arm64_v8a.apk");
        archive.CreateEntryFromFile(instantApk, "instant/instant-master.apk");
        archive.CreateEntryFromFile(standaloneApk, "standalones/standalone-arm64_v8a.apk");
        return path;
    }

    private sealed record PushRecord(string LocalPath, string RemotePath, bool LocalExisted);

    private sealed record CommandRecord(string Command, bool Cancelled);

    private sealed class RecordingProgress : IProgress<FlashServiceProgress>
    {
        public List<FlashServiceProgress> Entries { get; } = [];

        public void Report(FlashServiceProgress value) => Entries.Add(value);
    }

    private sealed class RecordingAdbSession : IAdbDeviceSession
    {
        public List<PushRecord> Pushes { get; } = [];

        public List<CommandRecord> Commands { get; } = [];

        public string? FailCommand { get; init; }

        public int FailureExitCode { get; init; }

        public string FailureStderr { get; init; } = string.Empty;

        public string ProbeOutput { get; init; } = AabTestFixtures.StandardProbeOutput;

        public int ProbeExitCode { get; init; }

        public int ProbeCalls { get; private set; }

        public string ProtocolName => "adb";

        public bool IsConnected => true;

        public bool UsesServer => false;

        public uint PeerVersion => 0;

        public void Connect()
        {
        }

        public Task ConnectAsync(CancellationToken cancellationToken = default) => Task.CompletedTask;

        public IAdbStream OpenStream(string service) => throw new NotSupportedException();

        public Stream OpenServiceStream(string service) => throw new NotSupportedException();

        public IAdbShellClient CreateShellClient(string command, string? term = null, bool pty = false)
            => throw new NotSupportedException();

        public IAdbSyncClient CreateSyncClient(uint maxChunk = 64 * 1024) => new RecordingSyncClient(this);

        public IAdbDeviceServices CreateDeviceServices() => throw new NotSupportedException();

        public AdbShellResult ExecuteCommand(string command, int timeoutMs = 30000)
            => throw new NotSupportedException();

        public ValueTask<AdbShellResult> ExecuteCommandAsync(string command,
            CancellationToken cancellationToken = default)
        {
            cancellationToken.ThrowIfCancellationRequested();
            if (string.Equals(command, AndroidDeviceProfile.GetpropProbeCommand, StringComparison.Ordinal))
            {
                ProbeCalls++;
                var stdout = ProbeExitCode == 0 ? Encoding.UTF8.GetBytes(ProbeOutput) : [];
                return ValueTask.FromResult(new AdbShellResult(stdout, [], ProbeExitCode));
            }

            Commands.Add(new CommandRecord(command, cancellationToken.IsCancellationRequested));
            if (FailCommand is { } fragment && command.Contains(fragment, StringComparison.Ordinal))
            {
                return ValueTask.FromResult(new AdbShellResult(
                    [], Encoding.UTF8.GetBytes(FailureStderr), FailureExitCode));
            }

            return ValueTask.FromResult(new AdbShellResult([], [], 0));
        }

        public void Dispose()
        {
        }
    }

    private sealed class RecordingSyncClient(RecordingAdbSession session) : IAdbSyncClient
    {
        public ValueTask<SyncEntry?> StatAsync(string remotePath, CancellationToken cancellationToken = default)
            => throw new NotSupportedException();

        public ValueTask<IReadOnlyList<SyncEntry>> ListAsync(string remotePath,
            CancellationToken cancellationToken = default) => throw new NotSupportedException();

        public ValueTask<SyncEntry64?> Stat64Async(string remotePath, CancellationToken cancellationToken = default)
            => throw new NotSupportedException();

        public ValueTask<IReadOnlyList<SyncEntry64>> List64Async(string remotePath,
            CancellationToken cancellationToken = default) => throw new NotSupportedException();

        public ValueTask PushAsync(string localPath, string remotePath, uint mode = 0x81A4, uint mtime = 0,
            CancellationToken cancellationToken = default, AdbSyncCompression compression = AdbSyncCompression.Auto,
            bool dryRun = false)
        {
            cancellationToken.ThrowIfCancellationRequested();
            session.Pushes.Add(new PushRecord(localPath, remotePath, File.Exists(localPath)));
            return ValueTask.CompletedTask;
        }

        public ValueTask PushStreamAsync(Stream source, string remotePath, uint mode = 0x81A4, uint mtime = 0,
            CancellationToken cancellationToken = default, AdbSyncCompression compression = AdbSyncCompression.Auto,
            bool dryRun = false) => throw new NotSupportedException();

        public ValueTask PullAsync(string remotePath, string localPath,
            CancellationToken cancellationToken = default, AdbSyncCompression compression = AdbSyncCompression.Auto)
            => throw new NotSupportedException();

        public ValueTask PullStreamAsync(string remotePath, Stream destination,
            CancellationToken cancellationToken = default, AdbSyncCompression compression = AdbSyncCompression.Auto)
            => throw new NotSupportedException();

        public ValueTask DisposeAsync() => ValueTask.CompletedTask;
    }
}