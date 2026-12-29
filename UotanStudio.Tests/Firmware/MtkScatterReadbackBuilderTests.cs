using System.Text;
using UotanStudio.Firmware.Formats.Mtk;
using Xunit;

namespace UotanStudio.Tests.Firmware;

public class MtkScatterReadbackBuilderTests
{
    private static readonly MtkScatterReadbackPartition[] DevicePartitions =
    [
        new("boot_para", 0x8000UL, 0x140000UL),
        new("recovery", 0x108000UL, 0x4000000UL),
        new("cust", 0x6D88000UL, 0x34000000UL),
        new("userdata", 0x198800000UL, 0x1B828FBE00UL),
        new("otp", 0x1D1B0FBE00UL, 0x2B00000UL),
        new("flashinfo", 0x1D1DBFBE00UL, 0x1000000UL)
    ];

    private static readonly IReadOnlyDictionary<string, string> Images = new Dictionary<string, string>
    {
        ["Preloader"] = "preloader.bin",
        ["RECOVERY"] = "recovery.img",
        ["cust"] = "NONE",
        ["pgpt"] = "pgpt.img",
        ["boot_para"] = "boot_para.img",
        ["sgpt"] = "sgpt.img",
        ["otp"] = "otp.img",
        ["oldlog"] = "oldlog.img"
    };

    [Fact]
    public void Build_OfficialPolicyAndDeviceGeometry_UpdatesPartitionsAndReportsWarnings()
    {
        var template = Read(Template);
        var result = MtkScatterReadbackBuilder.Build(template, DevicePartitions, Images);
        var storage = Assert.Single(result.Document.Storages);
        Assert.Equal("MT6765", result.Document.Platform);
        Assert.Equal("dandelion", result.Document.Project);
        Assert.Equal("EMMC", storage.Name);
        Assert.Equal("MSDC_0", storage.BootChannel);
        Assert.Equal(0x20000UL, storage.BlockSize);
        Assert.Equal(10, storage.Partitions.Count);
        Assert.True(ReferenceEquals(result.Document.PlatformFields, storage.Fields));

        var preloader = Find(storage, "preloader");
        Assert.Equal(0UL, preloader.LinearStartAddress);
        Assert.Equal(0UL, preloader.PhysicalStartAddress);
        Assert.Equal(0x40000UL, preloader.Size);
        Assert.True(preloader.IsDownload);
        Assert.Equal("preloader.bin", preloader.FileName);
        Assert.Equal("SV5_BL_BIN", preloader.Type);
        Assert.Equal("EMMC_BOOT1_BOOT2", preloader.Region);
        Assert.Equal("BOOTLOADERS", preloader.OperationType);
        Assert.Equal("true", preloader.Fields["is_upgradable"]);
        Assert.Equal("false", preloader.Fields["empty_boot_needed"]);
        Assert.Equal("0x00", preloader.Fields["reserve"]);

        var pgpt = Find(storage, "pgpt");
        Assert.Equal(0UL, pgpt.LinearStartAddress);
        Assert.Equal(0x8000UL, pgpt.Size);
        Assert.False(pgpt.IsDownload);
        Assert.Equal("NONE", pgpt.FileName);

        var bootPara = Find(storage, "boot_para");
        Assert.Equal(0x8000UL, bootPara.LinearStartAddress);
        Assert.Equal(0x140000UL, bootPara.Size);
        Assert.Equal("0x140000", bootPara.Fields["partition_size"]);
        Assert.False(bootPara.IsDownload);
        Assert.Equal("NONE", bootPara.FileName);

        var recovery = Find(storage, "recovery");
        Assert.Equal(0x108000UL, recovery.LinearStartAddress);
        Assert.Equal(0x108000UL, recovery.PhysicalStartAddress);
        Assert.Equal(0x4000000UL, recovery.Size);
        Assert.True(recovery.IsDownload);
        Assert.Equal("recovery.img", recovery.FileName);
        Assert.Equal("0x108000", recovery.Fields["physical_start_addr"]);
        Assert.Equal("true", recovery.Fields["is_download"]);
        Assert.Equal("true", recovery.Fields["is_upgradable"]);

        var cust = Find(storage, "cust");
        Assert.Equal(0x6D88000UL, cust.LinearStartAddress);
        Assert.False(cust.IsDownload);
        Assert.Equal("NONE", cust.FileName);

        var userdata = Find(storage, "userdata");
        Assert.Equal(0x1B828FBE00UL, userdata.Size);
        Assert.Equal("0x1B828FBE00", userdata.Fields["partition_size"]);
        Assert.False(userdata.IsDownload);
        Assert.Equal("NONE", userdata.FileName);

        var otp = Find(storage, "otp");
        Assert.Equal(0xFFFF01D8UL, otp.LinearStartAddress);
        Assert.Equal(0xFFFF01D8UL, otp.PhysicalStartAddress);
        Assert.Equal(0x2B00000UL, otp.Size);
        Assert.False(otp.IsDownload);
        Assert.Equal("NONE", otp.FileName);

        var flashinfo = Find(storage, "flashinfo");
        Assert.Equal(0xFFFF0080UL, flashinfo.LinearStartAddress);
        Assert.Equal(0x1000000UL, flashinfo.Size);

        var sgpt = Find(storage, "sgpt");
        Assert.Equal(0xFFFF0000UL, sgpt.LinearStartAddress);
        Assert.Equal(0x4200UL, sgpt.Size);
        Assert.False(sgpt.IsDownload);
        Assert.Equal("NONE", sgpt.FileName);

        var oldlog = Find(storage, "oldlog");
        Assert.Equal(0x6D00000UL, oldlog.LinearStartAddress);
        Assert.Equal(0x100000UL, oldlog.Size);
        Assert.False(oldlog.IsDownload);
        Assert.Equal("NONE", oldlog.FileName);

        Assert.Equal(3, result.Warnings.Count);
        Assert.Equal("cust", result.Warnings[0].PartitionName);
        Assert.Equal("userdata", result.Warnings[1].PartitionName);
        Assert.Equal("oldlog", result.Warnings[2].PartitionName);
        foreach (var warning in result.Warnings)
        {
            Assert.False(string.IsNullOrWhiteSpace(warning.Message));
        }

        var sourceStorage = Assert.Single(template.Storages);
        Assert.False(ReferenceEquals(template.PlatformFields, result.Document.PlatformFields));
        var sourceBootPara = Find(sourceStorage, "boot_para");
        Assert.Equal(0x100000UL, sourceBootPara.Size);
        Assert.Equal("0x100000", sourceBootPara.Fields["partition_size"]);
        Assert.False(ReferenceEquals(sourceBootPara.Fields, bootPara.Fields));
        var sourceUserdata = Find(sourceStorage, "userdata");
        Assert.Equal(0xC0000000UL, sourceUserdata.Size);
        Assert.Equal("userdata.img", sourceUserdata.FileName);
        Assert.True(sourceUserdata.IsDownload);

        using var output = new MemoryStream();
        MtkScatterWriter.Write(result.Document, output, TestContext.Current.CancellationToken);
        using var input = new MemoryStream(output.ToArray());
        var written = MtkScatterReader.Read(input, TestContext.Current.CancellationToken);
        AssertEquivalent(result.Document, written);
    }

    [Fact]
    public void Build_UnknownDevicePartition_ThrowsAndListsName()
    {
        var template = Read(Template);
        var withUnknown = new MtkScatterReadbackPartition[DevicePartitions.Length + 1];
        DevicePartitions.CopyTo(withUnknown, 0);
        withUnknown[^1] = new MtkScatterReadbackPartition("mystery", 0x200000000UL, 0x1000UL);
        var exception = Assert.Throws<InvalidDataException>(() => MtkScatterReadbackBuilder.Build(template, withUnknown, Images));
        Assert.Contains("mystery", exception.Message);
    }

    [Fact]
    public void Build_DuplicateDevicePartitionName_Throws()
    {
        var template = Read(Template);
        var duplicated = new MtkScatterReadbackPartition[DevicePartitions.Length + 1];
        DevicePartitions.CopyTo(duplicated, 0);
        duplicated[^1] = new MtkScatterReadbackPartition("Recovery", 0x108000UL, 0x4000000UL);
        Assert.Throws<InvalidDataException>(() => MtkScatterReadbackBuilder.Build(template, duplicated, Images));
    }

    [Fact]
    public void Build_ZeroLengthDevicePartition_Throws()
    {
        var template = Read(Template);
        var zero = new[] { new MtkScatterReadbackPartition("recovery", 0x108000UL, 0UL) };
        Assert.Throws<InvalidDataException>(() => MtkScatterReadbackBuilder.Build(template, zero, Images));
    }

    [Fact]
    public void Build_MultipleStorageTemplate_ThrowsNotSupported()
    {
        var template = Read(TwoStorageTemplate);
        Assert.Throws<NotSupportedException>(() => MtkScatterReadbackBuilder.Build(template, [], Images));
    }

    [Fact]
    public void Build_PhysicalMarkerOnly_PreservesTemplateGeometry()
    {
        var template = Read(MarkerTemplate);
        var device = new[] { new MtkScatterReadbackPartition("marker", 0x200000000UL, 0x9000UL) };
        var result = MtkScatterReadbackBuilder.Build(template, device, new Dictionary<string, string>());
        var marker = Find(Assert.Single(result.Document.Storages), "marker");
        Assert.Equal(0x1000UL, marker.LinearStartAddress);
        Assert.Equal(0xFFFF0080UL, marker.PhysicalStartAddress);
        Assert.Equal(0x4200UL, marker.Size);
        Assert.False(marker.IsDownload);
        Assert.Equal("NONE", marker.FileName);
        Assert.Empty(result.Warnings);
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

    private const string Template = """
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
          is_download: true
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
          partition_name: pgpt
          file_name: NONE
          is_download: false
          type: NORMAL_ROM
          linear_start_addr: 0x0
          physical_start_addr: 0x0
          partition_size: 0x8000
          region: EMMC_USER
          storage: HW_STORAGE_EMMC
          boundary_check: true
          is_reserved: false
          operation_type: INVISIBLE
        - partition_index: SYS2
          partition_name: boot_para
          file_name: NONE
          is_download: false
          type: NORMAL_ROM
          linear_start_addr: 0x8000
          physical_start_addr: 0x8000
          partition_size: 0x100000
          region: EMMC_USER
          storage: HW_STORAGE_EMMC
          boundary_check: true
          is_reserved: false
          operation_type: INVISIBLE
        - partition_index: SYS3
          partition_name: recovery
          file_name: recovery.img
          is_download: true
          type: NORMAL_ROM
          linear_start_addr: 0x108000
          physical_start_addr: 0x108000
          partition_size: 0x4000000
          region: EMMC_USER
          storage: HW_STORAGE_EMMC
          boundary_check: true
          is_reserved: false
          operation_type: UPDATE
          is_upgradable: true
          empty_boot_needed: false
          reserve: 0x00
        - partition_index: SYS4
          partition_name: cust
          file_name: cust.img
          is_download: true
          type: EXT4_IMG
          linear_start_addr: 0x6D88000
          physical_start_addr: 0x6D88000
          partition_size: 0x34000000
          region: EMMC_USER
          storage: HW_STORAGE_EMMC
          boundary_check: true
          is_reserved: false
          operation_type: UPDATE
        - partition_index: SYS5
          partition_name: userdata
          file_name: userdata.img
          is_download: true
          type: EXT4_IMG
          linear_start_addr: 0x198800000
          physical_start_addr: 0x198800000
          partition_size: 0xC0000000
          region: EMMC_USER
          storage: HW_STORAGE_EMMC
          boundary_check: true
          is_reserved: false
          operation_type: UPDATE
        - partition_index: SYS6
          partition_name: otp
          file_name: NONE
          is_download: false
          type: NORMAL_ROM
          linear_start_addr: 0xFFFF01D8
          physical_start_addr: 0xFFFF01D8
          partition_size: 0x2B00000
          region: EMMC_USER
          storage: HW_STORAGE_EMMC
          boundary_check: true
          is_reserved: false
          operation_type: RESERVED
        - partition_index: SYS7
          partition_name: flashinfo
          file_name: NONE
          is_download: false
          type: NORMAL_ROM
          linear_start_addr: 0xFFFF0080
          physical_start_addr: 0xFFFF0080
          partition_size: 0x1000000
          region: EMMC_USER
          storage: HW_STORAGE_EMMC
          boundary_check: true
          is_reserved: false
          operation_type: RESERVED
        - partition_index: SYS8
          partition_name: sgpt
          file_name: NONE
          is_download: false
          type: NORMAL_ROM
          linear_start_addr: 0xFFFF0000
          physical_start_addr: 0xFFFF0000
          partition_size: 0x4200
          region: EMMC_USER
          storage: HW_STORAGE_EMMC
          boundary_check: true
          is_reserved: false
          operation_type: RESERVED
        - partition_index: SYS9
          partition_name: oldlog
          file_name: oldlog.img
          is_download: true
          type: NORMAL_ROM
          linear_start_addr: 0x6D00000
          physical_start_addr: 0x6D00000
          partition_size: 0x100000
          region: EMMC_USER
          storage: HW_STORAGE_EMMC
          boundary_check: true
          is_reserved: false
          operation_type: UPDATE
          is_upgradable: false
          empty_boot_needed: false
          reserve: 0x00
        """;

    private const string TwoStorageTemplate = """
        - general: MTK_PLATFORM_CFG
          info:
            - config_version: V1.1.2
              platform: MT6765
              project: dandelion
        - storage_type: EMMC
          description:
            - general: MTK_STORAGE_CFG
              info:
                - storage: EMMC
                  boot_channel: MSDC_0
                  block_size: 0x20000
            - partition_index: SYS0
              partition_name: boot
              file_name: NONE
              is_download: false
              type: NORMAL_ROM
              linear_start_addr: 0x0
              physical_start_addr: 0x0
              partition_size: 0x100000
              region: EMMC_USER
              storage: HW_STORAGE_EMMC
              boundary_check: true
              is_reserved: false
              operation_type: INVISIBLE
        - storage_type: UFS
          description:
            - general: MTK_STORAGE_CFG
              info:
                - storage: UFS
                  boot_channel: MSDC_0
                  block_size: 0x1000
            - partition_index: SYS0
              partition_name: boot
              file_name: NONE
              is_download: false
              type: NORMAL_ROM
              linear_start_addr: 0x0
              physical_start_addr: 0x0
              partition_size: 0x100000
              region: UFS_LU2
              storage: HW_STORAGE_UFS
              boundary_check: true
              is_reserved: false
              operation_type: INVISIBLE
        """;

    private const string MarkerTemplate = """
        - general: MTK_PLATFORM_CFG
          info:
            - config_version: V1.1.2
              platform: MT6765
              project: dandelion
              storage: EMMC
              boot_channel: MSDC_0
              block_size: 0x20000
        - partition_index: SYS0
          partition_name: marker
          file_name: NONE
          is_download: false
          type: NORMAL_ROM
          linear_start_addr: 0x1000
          physical_start_addr: 0xFFFF0080
          partition_size: 0x4200
          region: EMMC_USER
          storage: HW_STORAGE_EMMC
          boundary_check: true
          is_reserved: false
          operation_type: RESERVED
        """;
}