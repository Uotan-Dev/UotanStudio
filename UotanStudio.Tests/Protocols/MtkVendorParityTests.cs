using System.Buffers.Binary;
using UotanStudio.Comm.Protocols.Mtk;
using UotanStudio.Comm.Protocols.Mtk.Profile;
using UotanStudio.Comm.Protocols.Mtk.Security;
using UotanStudio.Firmware.Formats.Mtk;
using UotanStudio.Tests.TestInfrastructure;
using Xunit;

namespace UotanStudio.Tests.Protocols;

public sealed class MtkVendorParityTests
{
    [Fact]
    public void EfuseTable_Hardware0788_ResolvesRelativeCellSixA0AndKeepsAbsoluteCells()
    {
        Assert.True(MtkEfuseFieldTable.TryGetCells(0x0788, out var cells));

        Assert.Equal(60, cells.Length);
        var relative = MtkEfuseAccess.ResolveCell(cells[8], 0x11C00000);
        Assert.Equal(0x11C006A0u, relative.Address);
        Assert.False(relative.IsReportedWithoutRead);
        var absolute = MtkEfuseAccess.ResolveCell(cells[20], 0x11C00000);
        Assert.Equal(0x08000000u, absolute.Address);
        Assert.False(absolute.IsReportedWithoutRead);
    }

    [Theory]
    [InlineData(0x1209, 118, 8, 0x11C00C3Cu)]
    [InlineData(0x1172, 77, 9, 0x11C00058u)]
    [InlineData(0x1471, 93, 3, 0x11C01000u)]
    [InlineData(0x0992, 53, 8, 0x08000000u)]
    public void EfuseTable_AddedReferenceChips_ExposeExpectedLengthAndCells(ushort hardwareCode, int length, int index, uint expected)
    {
        Assert.True(MtkEfuseFieldTable.TryGetCells(hardwareCode, out var cells));

        Assert.Equal(length, cells.Length);
        var reading = MtkEfuseAccess.ResolveCell(cells[index], 0x11C00000);
        Assert.Equal(expected, reading.Address);
    }

    [Fact]
    public void EfuseTable_Hardware1471_RelativeCellsAbovePageKeepAbsoluteMarkerLogic()
    {
        Assert.True(MtkEfuseFieldTable.TryGetCells(0x1471, out var cells));

        var relative = MtkEfuseAccess.ResolveCell(cells[3], 0x11C00000);
        var absolute = MtkEfuseAccess.ResolveCell(cells[11], 0x11C00000);
        Assert.Equal(0x11C01000u, relative.Address);
        Assert.False(MtkEfuseFieldTable.IsAbsolute(cells[3]));
        Assert.Equal(0x00F00008u, absolute.Address);
        Assert.True(MtkEfuseFieldTable.IsAbsolute(cells[11]));
    }

    [Theory]
    [InlineData(false, 0)]
    [InlineData(false, 1)]
    [InlineData(true, 0)]
    [InlineData(true, 1)]
    public async Task LoaderProfile_ModernThreeRegionContainer_SelectsDaRegionsOneAndTwo(bool v6, int entryRegionIndex)
    {
        using var directory = new TempDirectory();
        var path = directory.WriteBytes("MTK_DA.bin", CreateModernContainer(v6, (ushort)entryRegionIndex));

        var profile = await MtkLoaderProfile.FromFileAsync(path, TestContext.Current.CancellationToken);
        var descriptor = Assert.Single(profile.Entries);
        Assert.Equal((ushort)entryRegionIndex, descriptor.EntryRegionIndex);
        Assert.Equal(v6 ? MtkDaKind.V6 : MtkDaKind.V5, descriptor.Kind);
        var pair = descriptor.UsableRegionPair;
        Assert.True(pair.HasValue);
        Assert.Equal(1, pair.Value.StageOne);
        Assert.Equal(2, pair.Value.StageTwo);
        var device = new MtkDeviceInfo(0x0766, 0x8A00, 0xCA00, 2, 0);
        var selection = profile.SelectEntry(device);

        Assert.Equal(MtkProfileDecision.SingleMatch, selection.Decision);
        Assert.Equal(0, selection.EntryIndex ?? -1);
        Assert.Equal(1, selection.StageOneRegionIndex ?? -1);
        Assert.Equal(2, selection.StageTwoRegionIndex ?? -1);
        Assert.Equal((ushort)entryRegionIndex, selection.Descriptor!.EntryRegionIndex);
        var options = MtkBootstrapOptions.From(profile, selection, MtkXFlashStorageKind.Emmc);
        Assert.Equal(1, options.StageOneRegionIndex);
        Assert.Equal(2, options.StageTwoRegionIndex);
    }

    [Fact]
    public async Task LoaderProfile_LegacyThreeRegionContainer_PreservesEntryRegionIndexAndUsablePair()
    {
        using var directory = new TempDirectory();
        var path = directory.WriteBytes("MTK_AllInOne_DA.bin", CreateLegacyContainer());

        var profile = await MtkLoaderProfile.FromFileAsync(path, TestContext.Current.CancellationToken);
        var descriptor = Assert.Single(profile.Entries);

        Assert.Equal((ushort)0, descriptor.EntryRegionIndex);
        Assert.Null(descriptor.SoftwareVersion);
        var pair = descriptor.UsableRegionPair;
        Assert.True(pair.HasValue);
        Assert.Equal(1, pair.Value.StageOne);
        Assert.Equal(2, pair.Value.StageTwo);
    }

    [Fact]
    public void DaDescriptor_TwoRegionEntry_StartsAtZeroAndFindsNextStageTwo()
    {
        var descriptor = new MtkDaDescriptor(0, 0x0766, 0x8A00, 0xCA00, 2, 4096, 0, MtkDaKind.V5,
            [Region(0x20), Region(0x40)]);

        var pair = descriptor.UsableRegionPair;
        Assert.True(pair.HasValue);
        Assert.Equal(0, pair.Value.StageOne);
        Assert.Equal(1, pair.Value.StageTwo);
    }

    [Fact]
    public void DaDescriptor_StartRegionUnusable_ReturnsNullWithoutScanningEarlierRegions()
    {
        var descriptor = new MtkDaDescriptor(0, 0x0766, 0x8A00, 0xCA00, 2, 4096, 1, MtkDaKind.V5,
            [Region(0x20), Region(0, length: 0), Region(0x40)]);

        Assert.Null(descriptor.UsableRegionPair);
    }

    [Fact]
    public void DaDescriptor_NoStageTwoAfterEntryRegion_ReturnsNull()
    {
        var descriptor = new MtkDaDescriptor(0, 0x0766, 0x8A00, 0xCA00, 2, 4096, 1, MtkDaKind.V5,
            [Region(0x20), Region(0x40), Region(0, length: 0)]);

        Assert.Null(descriptor.UsableRegionPair);
    }

    private static MtkDaRegion Region(uint loadAddress, uint length = 64) => new(256, length, loadAddress, 0, 0);

    private static byte[] CreateModernContainer(bool v6, ushort entryRegionIndex)
    {
        var bytes = CreateContainer(v6, entryRegionIndex, legacy: false);
        return bytes;
    }

    private static byte[] CreateLegacyContainer() => CreateContainer(v6: false, entryRegionIndex: 0, legacy: true);

    private static byte[] CreateContainer(bool v6, ushort entryRegionIndex, bool legacy)
    {
        var bytes = new byte[640];
        "MTK_DOWNLOAD_AGENT"u8.CopyTo(bytes);
        if (v6)
        {
            "MTK_DA_v6"u8.CopyTo(bytes.AsSpan(32));
        }

        BinaryPrimitives.WriteUInt32LittleEndian(bytes.AsSpan(100), 0x22668899);
        BinaryPrimitives.WriteUInt32LittleEndian(bytes.AsSpan(104), 1);
        const int record = 108;
        var fixedLength = legacy ? 16 : 20;
        BinaryPrimitives.WriteUInt16LittleEndian(bytes.AsSpan(record), 0xDADA);
        BinaryPrimitives.WriteUInt16LittleEndian(bytes.AsSpan(record + 2), 0x0766);
        BinaryPrimitives.WriteUInt16LittleEndian(bytes.AsSpan(record + 4), 0x8A00);
        BinaryPrimitives.WriteUInt16LittleEndian(bytes.AsSpan(record + 6), 0xCA00);
        if (!legacy)
        {
            BinaryPrimitives.WriteUInt16LittleEndian(bytes.AsSpan(record + 8), 2);
        }

        BinaryPrimitives.WriteUInt16LittleEndian(bytes.AsSpan(record + fixedLength - 8), 4096);
        BinaryPrimitives.WriteUInt16LittleEndian(bytes.AsSpan(record + fixedLength - 4), entryRegionIndex);
        BinaryPrimitives.WriteUInt16LittleEndian(bytes.AsSpan(record + fixedLength - 2), 3);
        var firstRegion = record + fixedLength;
        WriteRegion(bytes, firstRegion, 256, 48, 0x50000000);
        WriteRegion(bytes, firstRegion + 20, 320, 64, 0x00200000);
        WriteRegion(bytes, firstRegion + 40, 400, 96, 0x40000000);
        return bytes;
    }

    private static void WriteRegion(byte[] bytes, int offset, uint fileOffset, uint length, uint loadAddress)
    {
        BinaryPrimitives.WriteUInt32LittleEndian(bytes.AsSpan(offset), fileOffset);
        BinaryPrimitives.WriteUInt32LittleEndian(bytes.AsSpan(offset + 4), length);
        BinaryPrimitives.WriteUInt32LittleEndian(bytes.AsSpan(offset + 8), loadAddress);
        BinaryPrimitives.WriteUInt32LittleEndian(bytes.AsSpan(offset + 12), 0);
        BinaryPrimitives.WriteUInt32LittleEndian(bytes.AsSpan(offset + 16), 0);
    }
}