using UotanStudio.Comm.Protocols.Edl;
using UotanStudio.Comm.Protocols.Edl.FlashBundle;
using Xunit;

namespace UotanStudio.Tests.Protocols;

public sealed class EdlWipeConfirmationGateTests
{
    private static readonly FirehoseStorageGeometry Geometry = new(0, 512, 1024);

    [Theory]
    [InlineData(null)]
    [InlineData("")]
    [InlineData("wipe")]
    [InlineData("WIPE ")]
    public void TryPrepare_WithoutExactWipeConfirmation_RefusesBeforeAnyCommand(string? phrase)
    {
        var entry = RangedWipe();
        var options = new FlashBundleOptions
        {
            WipeConfirmation = phrase is null ? null : new WipeConfirmation(phrase)
        };

        var prepared = FlashBundleWipeCommand.TryPrepare(entry, options, Geometry,
            out var command, out var refusal);

        Assert.False(prepared);
        Assert.Null(command);
        Assert.Equal(FlashBundleWipeCommand.MissingConfirmationReason, refusal);
    }

    [Fact]
    public void TryPrepare_EntireStorageWithoutAllowFlag_RefusesBeforeAnyCommand()
    {
        var entry = new WipeManifestEntry { EntireStorage = true };
        var options = new FlashBundleOptions { WipeConfirmation = new WipeConfirmation("WIPE") };

        var prepared = FlashBundleWipeCommand.TryPrepare(entry, options, Geometry,
            out var command, out var refusal);

        Assert.False(prepared);
        Assert.Null(command);
        Assert.Equal(FlashBundleWipeCommand.AmbiguousEntireStorageReason, refusal);
    }

    [Fact]
    public void TryPrepare_ConfirmedRangedWipe_BuildsCommand()
    {
        var options = new FlashBundleOptions { WipeConfirmation = new WipeConfirmation("WIPE") };

        var prepared = FlashBundleWipeCommand.TryPrepare(RangedWipe(), options, Geometry,
            out var command, out var refusal);

        Assert.True(prepared);
        Assert.Null(refusal);
        Assert.NotNull(command);
        Assert.Contains("<program SECTOR_SIZE_IN_BYTES=\"512\"", command.CommandXml, StringComparison.Ordinal);
        Assert.Contains("num_partition_sectors=\"8\"", command.CommandXml, StringComparison.Ordinal);
    }

    [Fact]
    public void Preview_NoConfirmation_LeavesCommandXmlNull()
    {
        var preview = FlashBundleWipeCommand.Preview(RangedWipe(), new FlashBundleOptions(), Geometry);

        Assert.Null(preview.CommandXml);
        Assert.Equal(FlashBundleWipeCommand.MissingConfirmationReason, preview.RefusalReason);
    }

    private static WipeManifestEntry RangedWipe() => new()
    {
        SectorSizeInBytes = 512,
        NumPartitionSectors = 8,
        StartSector = "0"
    };
}