using UotanStudio.Pipeline.Projects;
using UotanStudio.Tests.TestInfrastructure;
using Xunit;

namespace UotanStudio.Tests.Services;

public class ProjectSettingsPersistenceTests
{
    [Fact]
    public async Task LoadFirmwareProject_LegacyExt4Fields_IgnoresRemovedFieldsAndKeepsTargetSize()
    {
        using var temp = new TempDirectory();
        var path = temp.Write("Legacy.uotanfw", """
        {
          "FormatVersion": 1,
          "ProjectName": "Legacy",
          "Images": [],
          "Settings": {
            "ImageType": "EXT4",
            "ImageFormat": "RAW",
            "Ext4ReadWrite": false,
            "Ext4Compress": true,
            "Ext4CapacityPolicy": 2,
            "Ext4ReadOnly": true,
            "Ext4BlockSharingMode": "ShareDuplicateData",
            "Ext4TargetSizeBytes": 8388608
          }
        }
        """);

        var snapshot = await SolutionPersistenceService.LoadFirmwareProjectAsync(path, TestContext.Current.CancellationToken);

        Assert.NotNull(snapshot);
        Assert.NotNull(snapshot.Settings);
        Assert.Equal("EXT4", snapshot.Settings.ImageType);
        Assert.Equal<long?>(8388608, snapshot.Settings.Ext4TargetSizeBytes);
    }

    [Fact]
    public async Task SaveFirmwareProject_Ext4Settings_WritesOnlyTargetSizeField()
    {
        using var temp = new TempDirectory();
        var path = Path.Combine(temp.Path, "Current.uotanfw");
        var snapshot = new FirmwareProjectSnapshot
        {
            ProjectName = "Current",
            Settings = new ProjectSettingsDto
            {
                ImageType = "EXT4",
                Ext4TargetSizeBytes = 8388608,
            },
        };

        Assert.True(await SolutionPersistenceService.SaveFirmwareProjectAsync(
            path, snapshot, TestContext.Current.CancellationToken));
        var json = await File.ReadAllTextAsync(path, TestContext.Current.CancellationToken);

        Assert.Contains("\"Ext4TargetSizeBytes\": 8388608", json, StringComparison.Ordinal);
        Assert.DoesNotContain("Ext4ReadWrite", json, StringComparison.Ordinal);
        Assert.DoesNotContain("Ext4Compress", json, StringComparison.Ordinal);
        Assert.DoesNotContain("Ext4CapacityPolicy", json, StringComparison.Ordinal);
        Assert.DoesNotContain("Ext4ReadOnly", json, StringComparison.Ordinal);
        Assert.DoesNotContain("Ext4BlockSharingMode", json, StringComparison.Ordinal);
        var restored = await SolutionPersistenceService.LoadFirmwareProjectAsync(path, TestContext.Current.CancellationToken);
        Assert.NotNull(restored?.Settings);
        Assert.Equal<long?>(8388608, restored.Settings.Ext4TargetSizeBytes);
    }
}