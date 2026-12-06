using UotanStudio.Tests.TestInfrastructure;
using UotanStudio.WindowsImage.Drivers;
using Xunit;

namespace UotanStudio.Tests.WindowsImage;

public sealed class ManagedDriverInjectorTests
{
    [Fact]
    public async Task InjectAsync_ValidInf_CopiesDriverAndWritesSystemHiveService()
    {
        using var temp = new TempDirectory();
        var packageRoot = Path.Combine(temp.Path, "package");
        var imageRoot = Path.Combine(temp.Path, "image");
        var hive = Path.Combine(imageRoot, "Windows", "System32", "config", "SYSTEM");
        Directory.CreateDirectory(packageRoot);
        Directory.CreateDirectory(imageRoot);
        Directory.CreateDirectory(Path.GetDirectoryName(hive)!);
        var inf = Path.Combine(packageRoot, "sample.inf");
        var sys = Path.Combine(packageRoot, "sample.sys");
        File.WriteAllText(inf, "[Version]\nProvider=Uotan\n[DefaultInstall.Services]\nAddService=UotanSvc,0,UotanSvc_Install\n[UotanSvc_Install]\nServiceType=1\nStartType=3\nErrorControl=1\nServiceBinary=%12%\\sample.sys\n[CopyFiles]\nsample.sys\n");
        File.WriteAllBytes(sys, [4, 5, 6]);

        await new ManagedDriverInjector().InjectAsync(new DriverInjectionRequest { ImageRoot = imageRoot, DriverPackages = [inf], SystemHivePath = @"Windows\System32\config\SYSTEM" }, TestContext.Current.CancellationToken);

        var copied = Directory.GetFiles(imageRoot, "sample.sys", SearchOption.AllDirectories);
        Assert.Single(copied);
        Assert.Equal([4, 5, 6], await File.ReadAllBytesAsync(copied[0], TestContext.Current.CancellationToken));
        using var registry = UotanStudio.WindowsImage.Boot.OfflineRegistryHive.Open(hive);
        using var service = registry.Root.OpenSubKey(@"ControlSet001\Services\UotanSvc");
        Assert.NotNull(service);
        Assert.Equal(3, service!.GetValue("Start"));
        Assert.Equal(1, service.GetValue("Type"));
    }
}
