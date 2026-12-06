namespace UotanStudio.WindowsImage.Boot;

/// <summary>Edits offline SafeBoot registry settings without Windows APIs. <para>不调用 Windows API 编辑离线 SafeBoot 注册表设置。</para></summary>
public sealed class OfflineBootEditor : IOfflineBootOperations
{
    private readonly string _systemHivePath;

    /// <summary>Creates an editor for one SYSTEM hive. <para>为一个 SYSTEM hive 创建编辑器。</para></summary>
    public OfflineBootEditor(string systemHivePath)
    {
        ArgumentException.ThrowIfNullOrWhiteSpace(systemHivePath);
        _systemHivePath = Path.GetFullPath(systemHivePath);
    }

    /// <inheritdoc />
    public void SetSafeMode(bool enabled, SafeModeKind mode = SafeModeKind.Minimal)
    {
        using var hive = OfflineRegistryHive.Open(_systemHivePath, writable: true);
        var optionPath = string.Join((char)92, "ControlSet001", "Control", "SafeBoot", "Option");
        using var option = hive.Root.CreateSubKey(optionPath);
        option.SetValue("OptionValue", enabled ? (int)mode + 1 : 0, DiscUtils.Registry.RegistryValueType.Dword);
        if (enabled && mode == SafeModeKind.CommandPrompt)
        {
            option.SetValue("AlternateShell", "cmd.exe", DiscUtils.Registry.RegistryValueType.String);
        }
        else
        {
            option.DeleteValue("AlternateShell");
        }
    }

    /// <inheritdoc />
    public void SetEspBootFlags(Guid diskId, Guid partitionId, bool bootable)
    {
        if (diskId == Guid.Empty || partitionId == Guid.Empty) { throw new ArgumentException("Disk and partition identifiers are required."); }
        throw new NotSupportedException("ESP flag writes require a GPT image editor and a selected partition entry; use GptImageEditor with the EFI System Partition type GUID.");
    }

    /// <summary>Gets the standard EFI System Partition type GUID. <para>获取标准 EFI 系统分区类型 GUID。</para></summary>
    public static Guid EfiSystemPartitionTypeGuid => new("C12A7328-F81F-11D2-BA4B-00A0C93EC93B");

    /// <summary>Checks whether a GPT type GUID identifies an EFI System Partition. <para>检查 GPT 类型 GUID 是否标识 EFI 系统分区。</para></summary>
    public static bool IsEfiSystemPartition(Guid typeGuid) => typeGuid == EfiSystemPartitionTypeGuid;
}