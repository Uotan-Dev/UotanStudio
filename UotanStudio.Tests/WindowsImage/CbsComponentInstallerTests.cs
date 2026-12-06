using UotanStudio.Tests.TestInfrastructure;
using UotanStudio.WindowsImage.Cbs;
using Xunit;

namespace UotanStudio.Tests.WindowsImage;

public sealed class CbsComponentInstallerTests
{
    [Fact]
    public async Task InstallAsync_CopiesManifestFileToOfflineRoot()
    {
        using var temp = new TempDirectory();
        var package = Path.Combine(temp.Path, "package");
        var image = Path.Combine(temp.Path, "image");
        Directory.CreateDirectory(package);
        Directory.CreateDirectory(image);
        File.WriteAllText(Path.Combine(package, "component.mum"), "<package><assemblyIdentity name=\"Test\"/><file name=\"test.dll\" sourceName=\"payload\\test.dll\" destinationPath=\"Windows\\System32\"/></package>");
        Directory.CreateDirectory(Path.Combine(package, "payload"));
        File.WriteAllBytes(Path.Combine(package, "payload", "test.dll"), [7, 8, 9]);

        await new CbsComponentInstaller().InstallAsync(new CbsComponentInstallRequest { ImageRoot = image, PackageRoot = package, ManifestPath = "component.mum" }, TestContext.Current.CancellationToken);

        var target = Path.Combine(image, "Windows", "System32", "test.dll");
        Assert.Equal([7, 8, 9], await File.ReadAllBytesAsync(target, TestContext.Current.CancellationToken));
    }
}
