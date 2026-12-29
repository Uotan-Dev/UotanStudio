using System.Text;
using UotanStudio.Firmware.Formats.Mtk;
using Xunit;

namespace UotanStudio.Tests.Firmware;

public class MtkScatterWriterTests
{
    [Fact]
    public void Write_FlatDocument_RoundTripsSpecialScalarsAndExtras()
    {
        var original = Read(FlatDocument);
        using var output = new MemoryStream();
        MtkScatterWriter.Write(original, output, TestContext.Current.CancellationToken);
        Assert.True(output.CanWrite);
        var bytes = output.ToArray();
        Assert.False(bytes.Length >= 3 && bytes[0] == 0xEF && bytes[1] == 0xBB && bytes[2] == 0xBF);
        using var input = new MemoryStream(bytes);
        var roundTripped = MtkScatterReader.Read(input, TestContext.Current.CancellationToken);
        AssertEquivalent(original, roundTripped);
        var storage = Assert.Single(roundTripped.Storages);
        Assert.Equal("dandelion", roundTripped.Project);
        Assert.Equal("EMMC", storage.Name);
        var special = Find(storage, "special");
        Assert.Equal("""my file #1 "quoted".img""", special.FileName);
        Assert.Equal("""colon: space, slash/back\slash""", special.Fields["note"]);
        Assert.Equal(string.Empty, special.Fields["empty_value"]);
        Assert.Equal("0x8000", special.Fields["linear_start_addr"]);
    }

    [Fact]
    public void Write_GroupedDocument_RoundTripsBothStorages()
    {
        var original = Read(GroupedDocument);
        using var output = new MemoryStream();
        MtkScatterWriter.Write(original, output, TestContext.Current.CancellationToken);
        Assert.True(output.CanWrite);
        using var input = new MemoryStream(output.ToArray());
        var roundTripped = MtkScatterReader.Read(input, TestContext.Current.CancellationToken);
        AssertEquivalent(original, roundTripped);
        Assert.Equal(2, roundTripped.Storages.Count);
        Assert.Equal("EMMC", roundTripped.Storages[0].Name);
        Assert.Equal("UFS", roundTripped.Storages[1].Name);
        Assert.Equal("UFS_LU2", roundTripped.Storages[1].Partitions[0].Region);
    }

    [Fact]
    public void Write_PreCancelledToken_ThrowsWithoutWriting()
    {
        var document = Read(FlatDocument);
        using var output = new MemoryStream();
        using var cancellation = new CancellationTokenSource();
        cancellation.Cancel();
        Assert.ThrowsAny<OperationCanceledException>(() => MtkScatterWriter.Write(document, output, cancellation.Token));
        Assert.Equal(0L, output.Length);
    }

    private static MtkScatterDocument Read(string text)
    {
        using var stream = new MemoryStream(Encoding.UTF8.GetBytes(text));
        return MtkScatterReader.Read(stream, TestContext.Current.CancellationToken);
    }

    private static MtkScatterPartition Find(MtkScatterStorage storage, string name)
    {
        foreach (var partition in storage.Partitions)
        {
            if (partition.Name == name)
            {
                return partition;
            }
        }
        throw new InvalidOperationException($"Partition '{name}' was not found.");
    }

    private static void AssertEquivalent(MtkScatterDocument expected, MtkScatterDocument actual)
    {
        Assert.Equal(expected.ConfigVersion, actual.ConfigVersion);
        Assert.Equal(expected.Platform, actual.Platform);
        Assert.Equal(expected.Project, actual.Project);
        AssertFields(expected.PlatformFields, actual.PlatformFields);
        Assert.Equal(expected.Storages.Count, actual.Storages.Count);
        for (var index = 0; index < expected.Storages.Count; index++)
        {
            var left = expected.Storages[index];
            var right = actual.Storages[index];
            Assert.Equal(left.Name, right.Name);
            Assert.Equal(left.BootChannel, right.BootChannel);
            Assert.Equal(left.BlockSize, right.BlockSize);
            AssertFields(left.Fields, right.Fields);
            Assert.Equal(left.Partitions.Count, right.Partitions.Count);
            for (var partitionIndex = 0; partitionIndex < left.Partitions.Count; partitionIndex++)
            {
                var expectedPartition = left.Partitions[partitionIndex];
                var actualPartition = right.Partitions[partitionIndex];
                Assert.Equal(expectedPartition.Index, actualPartition.Index);
                Assert.Equal(expectedPartition.Name, actualPartition.Name);
                Assert.Equal(expectedPartition.FileName, actualPartition.FileName);
                Assert.Equal(expectedPartition.IsDownload, actualPartition.IsDownload);
                Assert.Equal(expectedPartition.Type, actualPartition.Type);
                Assert.Equal(expectedPartition.LinearStartAddress, actualPartition.LinearStartAddress);
                Assert.Equal(expectedPartition.PhysicalStartAddress, actualPartition.PhysicalStartAddress);
                Assert.Equal(expectedPartition.Size, actualPartition.Size);
                Assert.Equal(expectedPartition.Region, actualPartition.Region);
                Assert.Equal(expectedPartition.Storage, actualPartition.Storage);
                Assert.Equal(expectedPartition.BoundaryCheck, actualPartition.BoundaryCheck);
                Assert.Equal(expectedPartition.IsReserved, actualPartition.IsReserved);
                Assert.Equal(expectedPartition.OperationType, actualPartition.OperationType);
                AssertFields(expectedPartition.Fields, actualPartition.Fields);
            }
        }
    }

    private static void AssertFields(IReadOnlyDictionary<string, string> expected, IReadOnlyDictionary<string, string> actual)
    {
        Assert.Equal(expected.Count, actual.Count);
        foreach (var pair in expected)
        {
            Assert.True(actual.ContainsKey(pair.Key));
            Assert.Equal(pair.Value, actual[pair.Key]);
        }
    }

    private const string FlatDocument = """
        - general: MTK_PLATFORM_CFG
          info:
            - config_version: V1.1.2
              platform: MT6765
              project: dandelion
              storage: EMMC
              boot_channel: MSDC_0
              block_size: 0x20000
        - partition_index: SYS0
          partition_name: preloader
          file_name: NONE
          is_download: false
          type: SV5_BL_BIN
          linear_start_addr: 0x0
          physical_start_addr: 0x0
          partition_size: 0x40000
          region: EMMC_BOOT1_BOOT2
          storage: HW_STORAGE_EMMC
          boundary_check: true
          is_reserved: false
          operation_type: BOOTLOADERS
          is_upgradable: true
          empty_boot_needed: false
          reserve: 0x00
        - partition_index: SYS1
          partition_name: special
          file_name: "my file #1 \"quoted\".img"
          is_download: true
          type: NORMAL_ROM
          linear_start_addr: 0x8000
          physical_start_addr: 0x8000
          partition_size: 0x100000
          region: EMMC_USER
          storage: HW_STORAGE_EMMC
          boundary_check: true
          is_reserved: false
          operation_type: UPDATE
          is_upgradable: false
          empty_boot_needed: false
          reserve: 0x00
          note: "colon: space, slash/back\\slash"
          empty_value: ""
        """;

    private const string GroupedDocument = """
        - general: MTK_PLATFORM_CFG
          info:
            - config_version: V2.1.0
              platform: MT6785
              project: test
        - storage_type: EMMC
          description:
            - general: MTK_STORAGE_CFG
              info:
                - storage: EMMC
                  boot_channel: MSDC_0
                  block_size: 0x20000
            - partition_index: SYS0
              partition_name: preloader
              file_name: NONE
              is_download: false
              type: SV5_BL_BIN
              linear_start_addr: 0x0
              physical_start_addr: 0x0
              partition_size: 0x40000
              region: EMMC_BOOT1_BOOT2
              storage: HW_STORAGE_EMMC
              boundary_check: true
              is_reserved: false
              operation_type: BOOTLOADERS
              empty_boot_needed: false
        - storage_type: UFS
          description:
            - general: MTK_STORAGE_CFG
              info:
                - storage: UFS
                  boot_channel: MSDC_0
                  block_size: 0x1000
            - partition_index: SYS0
              partition_name: boot
              file_name: boot.img
              is_download: true
              type: NORMAL_ROM
              linear_start_addr: 0x8000
              physical_start_addr: 0x8000
              partition_size: 0x4000000
              region: UFS_LU2
              storage: HW_STORAGE_UFS
              boundary_check: true
              is_reserved: false
              operation_type: UPDATE
              empty_boot_needed: false
        """;
}