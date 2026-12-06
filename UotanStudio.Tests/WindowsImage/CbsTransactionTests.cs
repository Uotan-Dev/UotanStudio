using DiscUtils.Registry;
using UotanStudio.Tests.TestInfrastructure;
using UotanStudio.WindowsImage.Boot;
using UotanStudio.WindowsImage.Cbs;
using Xunit;

namespace UotanStudio.Tests.WindowsImage;

public sealed class CbsTransactionTests
{
    [Fact]
    public async Task Commit_WritesFileRegistryAndService_RemovesJournalAndBackups()
    {
        using var temp = new TempDirectory();
        var package = Path.Combine(temp.Path, "package");
        var image = Path.Combine(temp.Path, "image");
        Directory.CreateDirectory(package);
        Directory.CreateDirectory(image);
        File.WriteAllBytes(Path.Combine(package, "new.bin"), [1, 2, 3]);
        var hive = Path.Combine(temp.Path, "SYSTEM.hive");
        using (OfflineRegistryHive.Open(hive, writable: true))
        {
        }

        var journal = Path.Combine(temp.Path, "txn.journal");
        var roots = new CbsTransactionRoots(image, package, temp.Path);
        var transaction = new CbsOfflineTransaction(journal, roots);
        transaction.Begin("commit test");
        await transaction.CopyFileAsync("new.bin", Path.Combine("Windows", "new.bin"), TestContext.Current.CancellationToken);
        transaction.SetRegistryValue("SYSTEM.hive", @"ControlSet001\Test", "Mode", "on", RegistryValueType.String);
        transaction.SetServiceConfig("SYSTEM.hive", "UotanSvc", new CbsServiceConfig { Start = 2, ImagePath = @"System32\svc.exe" });
        transaction.Commit();

        Assert.False(File.Exists(journal));
        Assert.Equal([1, 2, 3], await File.ReadAllBytesAsync(Path.Combine(image, "Windows", "new.bin"), TestContext.Current.CancellationToken));
        using var opened = OfflineRegistryHive.Open(hive);
        using var testKey = opened.Root.OpenSubKey(@"ControlSet001\Test");
        Assert.NotNull(testKey);
        Assert.Equal("on", testKey!.GetValue("Mode"));
        using var service = opened.Root.OpenSubKey(@"ControlSet001\Services\UotanSvc");
        Assert.NotNull(service);
        Assert.Equal(2, service!.GetValue("Start"));
        Assert.Equal(@"System32\svc.exe", service.GetValue("ImagePath"));
        Assert.Empty(Directory.GetFiles(image, "*.cbs-rollback-*", SearchOption.AllDirectories));
    }

    [Fact]
    public async Task Rollback_AfterMidTransactionFailure_RestoresFileAndRegistry()
    {
        using var temp = new TempDirectory();
        var package = Path.Combine(temp.Path, "package");
        var image = Path.Combine(temp.Path, "image");
        Directory.CreateDirectory(package);
        Directory.CreateDirectory(image);
        File.WriteAllBytes(Path.Combine(package, "new.bin"), [4, 5, 6]);
        var destination = Path.Combine(image, "Windows", "old.bin");
        Directory.CreateDirectory(Path.GetDirectoryName(destination)!);
        File.WriteAllBytes(destination, [9, 9]);
        var hive = Path.Combine(temp.Path, "SYSTEM.hive");
        using (var setup = OfflineRegistryHive.Open(hive, writable: true))
        {
            using var key = setup.Root.CreateSubKey(@"ControlSet001\Test");
            key.SetValue("Mode", "old", RegistryValueType.String);
        }

        var journal = Path.Combine(temp.Path, "txn.journal");
        var roots = new CbsTransactionRoots(image, package, temp.Path);
        var transaction = new CbsOfflineTransaction(journal, roots);
        transaction.Begin("failure test");
        await transaction.CopyFileAsync("new.bin", Path.Combine("Windows", "old.bin"), TestContext.Current.CancellationToken);
        transaction.SetRegistryValue("SYSTEM.hive", @"ControlSet001\Test", "Mode", "new", RegistryValueType.String);
        Assert.Throws<InvalidDataException>(() => transaction.SetRegistryValue("../escape.hive", "Legacy", "X", 1, RegistryValueType.Dword));
        transaction.Rollback();

        Assert.Equal([9, 9], await File.ReadAllBytesAsync(destination, TestContext.Current.CancellationToken));
        using var opened = OfflineRegistryHive.Open(hive);
        using var testKey = opened.Root.OpenSubKey(@"ControlSet001\Test");
        Assert.NotNull(testKey);
        Assert.Equal("old", testKey!.GetValue("Mode"));
        Assert.False(File.Exists(journal));
        Assert.Empty(Directory.GetFiles(image, "*.cbs-rollback-*", SearchOption.AllDirectories));
    }

    [Fact]
    public async Task Recover_IncompleteJournal_UndoesRecordedSteps()
    {
        using var temp = new TempDirectory();
        var package = Path.Combine(temp.Path, "package");
        var image = Path.Combine(temp.Path, "image");
        Directory.CreateDirectory(package);
        Directory.CreateDirectory(image);
        File.WriteAllBytes(Path.Combine(package, "new.bin"), [7, 8]);
        var destination = Path.Combine(image, "Windows", "old.bin");
        Directory.CreateDirectory(Path.GetDirectoryName(destination)!);
        File.WriteAllBytes(destination, [3, 3]);
        var hive = Path.Combine(temp.Path, "SYSTEM.hive");
        using (var setup = OfflineRegistryHive.Open(hive, writable: true))
        {
            using var key = setup.Root.CreateSubKey(@"ControlSet001\Test");
            key.SetValue("Mode", "before", RegistryValueType.String);
        }

        var journal = Path.Combine(temp.Path, "txn.journal");
        var roots = new CbsTransactionRoots(image, package, temp.Path);
        var transaction = new CbsOfflineTransaction(journal, roots);
        transaction.Begin("crash simulation");
        await transaction.CopyFileAsync("new.bin", Path.Combine("Windows", "old.bin"), TestContext.Current.CancellationToken);
        transaction.SetRegistryValue("SYSTEM.hive", @"ControlSet001\Test", "Mode", "after", RegistryValueType.String);

        var report = CbsOfflineTransaction.Recover(journal, roots);

        Assert.True(report.Found);
        Assert.Equal(2, report.UndoneSteps);
        Assert.Empty(report.Errors);
        Assert.False(File.Exists(journal));
        Assert.Equal([3, 3], await File.ReadAllBytesAsync(destination, TestContext.Current.CancellationToken));
        using var opened = OfflineRegistryHive.Open(hive);
        using var testKey = opened.Root.OpenSubKey(@"ControlSet001\Test");
        Assert.NotNull(testKey);
        Assert.Equal("before", testKey!.GetValue("Mode"));
    }

    [Fact]
    public async Task CopyFile_PathEscapingPackageRoot_IsRejectedWithoutMutation()
    {
        using var temp = new TempDirectory();
        var package = Path.Combine(temp.Path, "package");
        var image = Path.Combine(temp.Path, "image");
        Directory.CreateDirectory(package);
        Directory.CreateDirectory(image);
        File.WriteAllBytes(Path.Combine(temp.Path, "outside.bin"), [1]);
        var journal = Path.Combine(temp.Path, "txn.journal");
        var roots = new CbsTransactionRoots(image, package, temp.Path);
        var transaction = new CbsOfflineTransaction(journal, roots);
        transaction.Begin("traversal test");

        await Assert.ThrowsAsync<InvalidDataException>(async () =>
            await transaction.CopyFileAsync("../outside.bin", Path.Combine("Windows", "copy.bin"), TestContext.Current.CancellationToken));

        Assert.Equal(0, transaction.RecordCount);
        Assert.False(File.Exists(Path.Combine(image, "Windows", "copy.bin")));
        transaction.Rollback();
    }

    [Fact]
    public void Recover_JournalWithUnexpectedRoots_ReportsErrorWithoutUndo()
    {
        using var temp = new TempDirectory();
        var package = Path.Combine(temp.Path, "package");
        var image = Path.Combine(temp.Path, "image");
        Directory.CreateDirectory(package);
        Directory.CreateDirectory(image);
        var hive = Path.Combine(temp.Path, "SYSTEM.hive");
        using (OfflineRegistryHive.Open(hive, writable: true))
        {
        }

        var journal = Path.Combine(temp.Path, "txn.journal");
        var roots = new CbsTransactionRoots(image, package, temp.Path);
        var transaction = new CbsOfflineTransaction(journal, roots);
        transaction.Begin("root validation test");
        transaction.SetRegistryValue("SYSTEM.hive", @"ControlSet001\Test", "Mode", 1, RegistryValueType.Dword);

        var wrongRoots = new CbsTransactionRoots(
            Path.Combine(temp.Path, "other-image"),
            Path.Combine(temp.Path, "other-package"),
            Path.Combine(temp.Path, "other-hive"));
        var report = CbsOfflineTransaction.Recover(journal, wrongRoots);

        Assert.True(report.Found);
        Assert.Equal(0, report.UndoneSteps);
        Assert.NotEmpty(report.Errors);
        Assert.True(File.Exists(journal));
    }

    [Fact]
    public void Rollback_NewServiceKey_RemovesCreatedKey()
    {
        using var temp = new TempDirectory();
        var package = Path.Combine(temp.Path, "package");
        var image = Path.Combine(temp.Path, "image");
        Directory.CreateDirectory(package);
        Directory.CreateDirectory(image);
        var hive = Path.Combine(temp.Path, "SYSTEM.hive");
        using (OfflineRegistryHive.Open(hive, writable: true))
        {
        }

        var journal = Path.Combine(temp.Path, "txn.journal");
        var roots = new CbsTransactionRoots(image, package, temp.Path);
        var transaction = new CbsOfflineTransaction(journal, roots);
        transaction.Begin("service key test");
        transaction.SetServiceConfig("SYSTEM.hive", "UotanNew", new CbsServiceConfig { Start = 3 });
        transaction.Rollback();

        using var opened = OfflineRegistryHive.Open(hive);
        using var service = opened.Root.OpenSubKey(@"ControlSet001\Services\UotanNew");
        Assert.Null(service);
    }
}