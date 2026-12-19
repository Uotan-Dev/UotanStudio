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

public class AabInstallTests
{
    [Fact(Timeout = 30000)]
    public async Task InstallOnlineAsync_AabFile_ConvertsPushesSplitApksAndInstallsMultiple()
    {
        using var temp = new TempDirectory();
        var aabPath = Path.Combine(temp.Path, "bundle.aab");
        AabTestFixtures.CreateAabFile(aabPath);
        var session = new RecordingAdbSession();

        await FlashServiceOperations.InstallOnlineAsync(
            session, aabPath, null, TestContext.Current.CancellationToken);

        Assert.Equal(1, session.ProbeCalls);
        Assert.Equal(2, session.Pushes.Count);
        var basePush = session.Pushes[0];
        var runtimePush = session.Pushes[1];
        Assert.Equal("com.example.bundle-base.apk", Path.GetFileName(basePush.LocalPath));
        Assert.Equal("com.example.bundle-runtime.apk", Path.GetFileName(runtimePush.LocalPath));
        Assert.DoesNotContain(".aab", basePush.LocalPath, StringComparison.OrdinalIgnoreCase);
        Assert.Matches(@"^/data/local/tmp/uotan_[0-9a-f]{32}_0\.apk$", basePush.RemotePath);
        Assert.Matches(@"^/data/local/tmp/uotan_[0-9a-f]{32}_1\.apk$", runtimePush.RemotePath);
        using (var converted = new ZipArchive(new MemoryStream(basePush.Content), ZipArchiveMode.Read))
        {
            var entries = converted.Entries.Select(entry => entry.FullName).ToArray();
            Assert.Contains("AndroidManifest.xml", entries);
            Assert.Contains("lib/arm64-v8a/libfixture.so", entries);
            Assert.DoesNotContain("lib/x86_64/libfixture.so", entries);
        }

        var stagingDirectory = Path.GetDirectoryName(basePush.LocalPath)!;
        Assert.Equal(stagingDirectory, Path.GetDirectoryName(runtimePush.LocalPath));
        Assert.False(Directory.Exists(stagingDirectory));
        var install = Assert.Single(session.Commands, command =>
            command.Command.StartsWith("pm install-multiple -r ", StringComparison.Ordinal));
        Assert.Equal(
            $"pm install-multiple -r \"{basePush.RemotePath}\" \"{runtimePush.RemotePath}\"",
            install.Command);
        Assert.Single(session.Commands, command =>
            command.Command.StartsWith("rm -f ", StringComparison.Ordinal));
        Assert.DoesNotContain(session.Commands, command =>
            command.Command.StartsWith("apply update", StringComparison.Ordinal));
    }

    [Fact(Timeout = 30000)]
    public async Task InstallOnlineAsync_RenamedAabContent_ConvertsAndInstallsMultiple()
    {
        using var temp = new TempDirectory();
        var renamedPath = Path.Combine(temp.Path, "bundle.bin");
        AabTestFixtures.CreateAabFile(renamedPath);
        var session = new RecordingAdbSession();

        await FlashServiceOperations.InstallOnlineAsync(
            session, renamedPath, null, TestContext.Current.CancellationToken);

        Assert.Equal(1, session.ProbeCalls);
        Assert.Equal(2, session.Pushes.Count);
        Assert.Single(session.Commands, command =>
            command.Command.StartsWith("pm install-multiple -r ", StringComparison.Ordinal));
        Assert.Single(session.Commands, command =>
            command.Command.StartsWith("rm -f ", StringComparison.Ordinal));
    }

    [Fact(Timeout = 20000)]
    public async Task InstallOnlineAsync_InvalidAabExtension_RejectsBeforePushAndProbe()
    {
        using var temp = new TempDirectory();
        var invalidPath = temp.Write("broken.aab", "not an android app bundle");
        var session = new RecordingAdbSession();

        var exception = await Assert.ThrowsAsync<FlashServiceOperationException>(() =>
            FlashServiceOperations.InstallOnlineAsync(
                session, invalidPath, null, TestContext.Current.CancellationToken));

        Assert.Equal(FlashServiceFailure.DeviceCommandRejected, exception.Failure);
        Assert.Contains("AAB", exception.Diagnostic);
        Assert.Equal(0, session.ProbeCalls);
        Assert.Empty(session.Pushes);
        Assert.Empty(session.Commands);
    }

    [Fact(Timeout = 20000)]
    public async Task InstallOnlineAsync_InvalidXapkContent_RejectsBeforePushAndProbe()
    {
        using var temp = new TempDirectory();
        var invalidPath = temp.Write("broken.xapk", "not an android package set");
        var session = new RecordingAdbSession();

        var exception = await Assert.ThrowsAsync<FlashServiceOperationException>(() =>
            FlashServiceOperations.InstallOnlineAsync(
                session, invalidPath, null, TestContext.Current.CancellationToken));

        Assert.Equal(FlashServiceFailure.DeviceCommandRejected, exception.Failure);
        Assert.Equal(0, session.ProbeCalls);
        Assert.Empty(session.Pushes);
        Assert.Empty(session.Commands);
    }

    [Fact(Timeout = 20000)]
    public async Task InstallOnlineAsync_ApkFile_DoesNotProbeProfileAndRunsPmInstall()
    {
        using var temp = new TempDirectory();
        var apkPath = Path.Combine(temp.Path, "demo.apk");
        await File.WriteAllBytesAsync(apkPath,
            AndroidPackageTestFixtures.CreateApkBytes(packageName: "com.example.apk"),
            TestContext.Current.CancellationToken);
        var session = new RecordingAdbSession();

        await FlashServiceOperations.InstallOnlineAsync(
            session, apkPath, null, TestContext.Current.CancellationToken);

        Assert.Equal(0, session.ProbeCalls);
        var push = Assert.Single(session.Pushes);
        Assert.Equal(apkPath, push.LocalPath);
        Assert.Equal("/data/local/tmp/demo.apk", push.RemotePath);
        var command = Assert.Single(session.Commands);
        Assert.Equal("pm install -r \"/data/local/tmp/demo.apk\"", command.Command);
    }

    [Fact(Timeout = 20000)]
    public async Task InstallOnlineAsync_ZipFile_DoesNotProbeProfileAndAppliesUpdate()
    {
        using var temp = new TempDirectory();
        var zipPath = Path.Combine(temp.Path, "update.zip");
        AndroidPackageTestFixtures.CreateZipFile(zipPath, ("payload.bin", [1, 2, 3, 4]));
        var session = new RecordingAdbSession();

        await FlashServiceOperations.InstallOnlineAsync(
            session, zipPath, null, TestContext.Current.CancellationToken);

        Assert.Equal(0, session.ProbeCalls);
        var push = Assert.Single(session.Pushes);
        Assert.Equal("/data/local/tmp/update.zip", push.RemotePath);
        var command = Assert.Single(session.Commands);
        Assert.Equal("apply update \"/data/local/tmp/update.zip\"", command.Command);
    }

    [Fact(Timeout = 20000)]
    public async Task InstallOnlineAsync_XapkFile_ProfileFiltersSplits()
    {
        using var temp = new TempDirectory();
        var xapkPath = AabTestFixtures.CreateProfileXapk(Path.Combine(temp.Path, "bundle.xapk"));
        var session = new RecordingAdbSession();

        await FlashServiceOperations.InstallOnlineAsync(
            session, xapkPath, null, TestContext.Current.CancellationToken);

        Assert.Equal(1, session.ProbeCalls);
        Assert.Equal(
            ["base.apk", "config.arm64_v8a.apk", "config.armeabi_v7a.apk", "config.xxhdpi.apk", "config.zh.apk", "config.v34.apk"],
            session.Pushes.Select(push => Path.GetFileName(push.LocalPath)).ToArray());
        var install = Assert.Single(session.Commands, command =>
            command.Command.StartsWith("pm install-multiple -r ", StringComparison.Ordinal));
        Assert.All(session.Pushes, push => Assert.Contains($"\"{push.RemotePath}\"", install.Command));
        Assert.Single(session.Commands, command =>
            command.Command.StartsWith("rm -f ", StringComparison.Ordinal));
    }

    [Fact(Timeout = 20000)]
    public async Task InstallOnlineAsync_ApksFile_ProfileFiltersSplitsAndKeepsMasters()
    {
        using var temp = new TempDirectory();
        var apksPath = AabTestFixtures.CreateProfileApks(Path.Combine(temp.Path, "bundle.apks"));
        var session = new RecordingAdbSession();

        await FlashServiceOperations.InstallOnlineAsync(
            session, apksPath, null, TestContext.Current.CancellationToken);

        Assert.Equal(1, session.ProbeCalls);
        Assert.Equal(
            ["base-master.apk", "base-arm64_v8a.apk", "base-xxhdpi.apk", "base-zh.apk", "feature-master.apk"],
            session.Pushes.Select(push => Path.GetFileName(push.LocalPath)).ToArray());
        var install = Assert.Single(session.Commands, command =>
            command.Command.StartsWith("pm install-multiple -r ", StringComparison.Ordinal));
        Assert.All(session.Pushes, push => Assert.Contains($"\"{push.RemotePath}\"", install.Command));
        Assert.Single(session.Commands, command =>
            command.Command.StartsWith("rm -f ", StringComparison.Ordinal));
    }

    [Fact(Timeout = 20000)]
    public async Task InstallOnlineAsync_ApksStandalone_ProfileSelectsMatchingAbi()
    {
        using var temp = new TempDirectory();
        var apksPath = AabTestFixtures.CreateStandaloneApks(Path.Combine(temp.Path, "standalone.apks"));
        var session = new RecordingAdbSession();

        await FlashServiceOperations.InstallOnlineAsync(
            session, apksPath, null, TestContext.Current.CancellationToken);

        Assert.Equal(1, session.ProbeCalls);
        var push = Assert.Single(session.Pushes);
        Assert.Equal("standalone-armeabi_v7a.apk", Path.GetFileName(push.LocalPath));
    }

    [Fact(Timeout = 20000)]
    public async Task InstallOnlineAsync_ProfileProbeFailure_UsesUnknownProfileAndKeepsAllSplits()
    {
        using var temp = new TempDirectory();
        var xapkPath = AabTestFixtures.CreateProfileXapk(Path.Combine(temp.Path, "bundle.xapk"));
        var session = new RecordingAdbSession
        {
            ProbeExitCode = 1,
            ProbeOutput = string.Empty
        };

        await FlashServiceOperations.InstallOnlineAsync(
            session, xapkPath, null, TestContext.Current.CancellationToken);

        Assert.Equal(1, session.ProbeCalls);
        Assert.Equal(10, session.Pushes.Count);
        Assert.Single(session.Commands, command =>
            command.Command.StartsWith("pm install-multiple -r ", StringComparison.Ordinal));
    }

    private sealed record PushRecord(string LocalPath, string RemotePath, byte[] Content);

    private sealed record CommandRecord(string Command, bool Cancelled);

    private sealed class RecordingAdbSession : IAdbDeviceSession
    {
        public List<PushRecord> Pushes { get; } = [];

        public List<CommandRecord> Commands { get; } = [];

        public int ProbeCalls { get; private set; }

        public string ProbeOutput { get; init; } = AabTestFixtures.StandardProbeOutput;

        public int ProbeExitCode { get; init; }

        public bool ProbeThrows { get; init; }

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
                if (ProbeThrows)
                {
                    throw new IOException("probe failed");
                }

                var stdout = ProbeExitCode == 0 ? Encoding.UTF8.GetBytes(ProbeOutput) : [];
                return ValueTask.FromResult(new AdbShellResult(stdout, [], ProbeExitCode));
            }

            Commands.Add(new CommandRecord(command, cancellationToken.IsCancellationRequested));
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
            var content = File.ReadAllBytes(localPath);
            session.Pushes.Add(new PushRecord(localPath, remotePath, content));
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