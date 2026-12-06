using UotanStudio.Tests.TestInfrastructure;
using UotanStudio.WindowsImage.Drivers;
using Xunit;

namespace UotanStudio.Tests.WindowsImage;

public sealed class DriverInjectionPlannerTests
{
    [Fact]
    public void Create_ValidInf_ProducesSafeDriverStorePlan()
    {
        using var temp = new TempDirectory();
        var inf = Path.Combine(temp.Path, "sample.inf");
        var sys = Path.Combine(temp.Path, "sample.sys");
        File.WriteAllText(inf, "[Version]\nProvider=Uotan\nClass=System\nClassGuid={00000000-0000-0000-0000-000000000000}\n[DefaultInstall.Services]\nAddService=SampleService\n[CopyFiles]\nsample.sys\n");
        File.WriteAllBytes(sys, [1, 2, 3]);

        var plan = DriverInjectionPlanner.Create(new DriverInjectionRequest { ImageRoot = temp.Path, DriverPackages = [inf] });

        Assert.Single(plan.Packages);
        Assert.Single(plan.Copies);
        Assert.Contains("Windows/System32/DriverStore/FileRepository/", plan.Copies[0].DestinationRelativePath, StringComparison.Ordinal);
        Assert.Equal("SampleService", plan.Services[0].Name);
    }

    [Fact]
    public void Create_MissingCopyFile_RejectsPlan()
    {
        using var temp = new TempDirectory();
        var inf = Path.Combine(temp.Path, "sample.inf");
        File.WriteAllText(inf, "[Version]\nProvider=Uotan\n[CopyFiles]\nmissing.sys\n");

        Assert.Throws<FileNotFoundException>(() => DriverInjectionPlanner.Create(new DriverInjectionRequest { ImageRoot = temp.Path, DriverPackages = [inf] }));
    }
}
