using UotanStudio.WindowsImage.Cbs;
using Xunit;

namespace UotanStudio.Tests.WindowsImage;

public sealed class CbsComponentPlannerTests
{
    [Fact]
    public void Order_PlacesDependenciesBeforeConsumers()
    {
        var basePackage = new CbsManifest { Name = "Base" };
        var consumer = new CbsManifest { Name = "Consumer", Dependencies = [new CbsPackageDependency("Base", null, null, null)] };

        var result = CbsComponentPlanner.Order([consumer, basePackage]);

        Assert.Equal(["Base", "Consumer"], result.Select(item => item.Name).ToArray());
    }

    [Fact]
    public void Order_Cycle_Throws()
    {
        var left = new CbsManifest { Name = "Left", Dependencies = [new CbsPackageDependency("Right", null, null, null)] };
        var right = new CbsManifest { Name = "Right", Dependencies = [new CbsPackageDependency("Left", null, null, null)] };

        Assert.Throws<InvalidDataException>(() => CbsComponentPlanner.Order([left, right]));
    }
}
