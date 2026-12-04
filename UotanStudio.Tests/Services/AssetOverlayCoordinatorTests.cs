using UotanStudio.Services;
using UotanStudio.Services.Assets;
using Xunit;

namespace UotanStudio.Tests.Services;

public class AssetOverlayCoordinatorTests
{
    [Fact]
    public void RuntimeDirectory_ResolvesUnderTheWritableApplicationRoot()
    {
        var expected = Path.Combine(AppPaths.Root, "assets", "runtime", "main");

        Assert.Equal(expected, AssetOverlayCoordinator.RuntimeDirectory);
        Assert.StartsWith(AppPaths.Root + Path.DirectorySeparatorChar, AssetOverlayCoordinator.RuntimeDirectory,
            StringComparison.Ordinal);
    }

    [Fact]
    public void PayloadDirectory_IsThePayloadChildOfTheRuntimeDirectory()
    {
        var expected = Path.Combine(AssetOverlayCoordinator.RuntimeDirectory, "payload");

        Assert.Equal(expected, AssetOverlayCoordinator.PayloadDirectory);
        Assert.StartsWith(AssetOverlayCoordinator.RuntimeDirectory + Path.DirectorySeparatorChar,
            AssetOverlayCoordinator.PayloadDirectory, StringComparison.Ordinal);
    }

    [Fact]
    public void StateFile_SitsInTheStateDirectoryBesideThePayloadDirectory()
    {
        var expected = Path.Combine(AssetOverlayCoordinator.RuntimeDirectory, "state.json");

        Assert.Equal(expected, AssetOverlayCoordinator.StateFilePath);
        Assert.Equal(AssetOverlayCoordinator.RuntimeDirectory, Path.GetDirectoryName(AssetOverlayCoordinator.StateFilePath));
        Assert.Equal(AssetOverlayCoordinator.RuntimeDirectory, Path.GetDirectoryName(AssetOverlayCoordinator.PayloadDirectory));
    }
}