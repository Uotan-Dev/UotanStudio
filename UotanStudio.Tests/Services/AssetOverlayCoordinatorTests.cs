using UotanStudio.Assets;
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
    public void DescribeUpdate_UpdatedOutcome_ReportsRemoteAndInstalledVersions()
    {
        var result = CreateResult(AssetUpdateOutcome.Updated, "2026.12.03", 5, "2026.12.01", 2);

        var message = AssetOverlayCoordinator.DescribeUpdate(result);

        Assert.Contains("remote catalog version 2026.12.03 revision 5", message, StringComparison.Ordinal);
        Assert.Contains("installed version 2026.12.01 revision 2", message, StringComparison.Ordinal);
        Assert.StartsWith("Applied the runtime asset overlay", message, StringComparison.Ordinal);
    }

    [Fact]
    public void DescribeUpdate_UpToDateOutcome_StillReportsRemoteVersion()
    {
        var result = CreateResult(AssetUpdateOutcome.UpToDate, "2026.12.03", 5, "2026.12.03", 5);

        var message = AssetOverlayCoordinator.DescribeUpdate(result);

        Assert.Contains("remote catalog version 2026.12.03 revision 5", message, StringComparison.Ordinal);
        Assert.StartsWith("The runtime asset overlay is unchanged", message, StringComparison.Ordinal);
    }

    private static AssetUpdateResult CreateResult(AssetUpdateOutcome outcome, string remoteVersion,
        int remoteRevision, string installedVersion, int installedRevision)
        => new(outcome,
            new AssetUpdateState
            {
                SourceVersion = installedVersion,
                SourceRevision = installedRevision,
                SourceCommit = "pending",
                IndexSha256 = new string('0', 64),
                SyncedAt = DateTimeOffset.UnixEpoch,
            },
            new AssetUpdateState
            {
                SourceVersion = installedVersion,
                SourceRevision = installedRevision,
                SourceCommit = "pending",
                IndexSha256 = new string('0', 64),
                SyncedAt = DateTimeOffset.UnixEpoch,
            },
            synchronization: null,
            remoteVersion,
            remoteRevision);

    [Fact]
    public void StateFile_SitsInTheStateDirectoryBesideThePayloadDirectory()
    {
        var expected = Path.Combine(AssetOverlayCoordinator.RuntimeDirectory, "state.json");

        Assert.Equal(expected, AssetOverlayCoordinator.StateFilePath);
        Assert.Equal(AssetOverlayCoordinator.RuntimeDirectory, Path.GetDirectoryName(AssetOverlayCoordinator.StateFilePath));
        Assert.Equal(AssetOverlayCoordinator.RuntimeDirectory, Path.GetDirectoryName(AssetOverlayCoordinator.PayloadDirectory));
    }
}