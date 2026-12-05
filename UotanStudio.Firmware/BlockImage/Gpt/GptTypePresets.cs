namespace UotanStudio.Firmware.BlockImage.Gpt;

/// <summary>Provides standard GPT partition type GUID presets. <para>提供标准 GPT 分区类型 GUID 快捷预设。</para></summary>
public static class GptTypePresets
{
    /// <summary>EFI System Partition type GUID. <para>EFI 系统分区类型 GUID。</para></summary>
    public static readonly Guid EfiSystemPartition = new("C12A7328-F81F-11D2-BA4B-00A0C93EC93B");
    /// <summary>Microsoft basic data partition type GUID. <para>Microsoft 基本数据分区类型 GUID。</para></summary>
    public static readonly Guid MicrosoftBasicData = new("EBD0A0A2-B9E5-4433-87C0-68B6B72699C7");
    /// <summary>Microsoft reserved partition type GUID. <para>Microsoft 保留分区类型 GUID。</para></summary>
    public static readonly Guid MicrosoftReserved = new("E3C9E316-0B5C-4DB8-817D-F92DF00215AE");
    /// <summary>Windows recovery partition type GUID. <para>Windows 恢复分区类型 GUID。</para></summary>
    public static readonly Guid WindowsRecovery = new("DE94BBA4-06D1-4D40-A16A-BFD50179D6AC");
    /// <summary>Linux filesystem partition type GUID. <para>Linux 文件系统分区类型 GUID。</para></summary>
    public static readonly Guid LinuxFilesystem = new("0FC63DAF-8483-4772-8E79-3D69D8477DE4");
    /// <summary>Linux swap partition type GUID. <para>Linux swap 分区类型 GUID。</para></summary>
    public static readonly Guid LinuxSwap = new("0657FD6D-A4AB-43C4-84E5-0933C84B4F4F");
    /// <summary>Linux LVM partition type GUID. <para>Linux LVM 分区类型 GUID。</para></summary>
    public static readonly Guid LinuxLvm = new("E6D6D379-F507-44C2-A23C-238F2A3DF928");
    /// <summary>Linux RAID partition type GUID. <para>Linux RAID 分区类型 GUID。</para></summary>
    public static readonly Guid LinuxRaid = new("A19D880F-05FC-4D3B-A006-743F0F84911E");
    /// <summary>Apple APFS partition type GUID. <para>Apple APFS 分区类型 GUID。</para></summary>
    public static readonly Guid AppleApfs = new("7C3457EF-0000-11AA-AA11-00306543ECAC");
    /// <summary>Apple HFS+ partition type GUID. <para>Apple HFS+ 分区类型 GUID。</para></summary>
    public static readonly Guid AppleHfs = new("48465300-0000-11AA-AA11-00306543ECAC");
}
