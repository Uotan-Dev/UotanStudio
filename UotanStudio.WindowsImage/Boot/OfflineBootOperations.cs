namespace UotanStudio.WindowsImage.Boot;

/// <summary>Describes offline Windows boot-target operations. <para>描述离线 Windows 启动目标操作。</para></summary>
public interface IOfflineBootOperations
{
    /// <summary>Sets or clears the Windows safe-mode boot option in an offline store. <para>在离线存储中设置或清除 Windows 安全模式启动选项。</para></summary>
    void SetSafeMode(bool enabled, SafeModeKind mode = SafeModeKind.Minimal);
    /// <summary>Sets the active and bootable flags for an ESP partition entry. <para>设置 ESP 分区条目的活动和可启动标志。</para></summary>
    void SetEspBootFlags(Guid diskId, Guid partitionId, bool bootable);
}

/// <summary>Specifies a Windows safe-mode variant. <para>指定 Windows 安全模式变体。</para></summary>
public enum SafeModeKind
{
    /// <summary>Minimal safe mode. <para>最小安全模式。</para></summary>
    Minimal,
    /// <summary>Safe mode with networking. <para>带网络的安全模式。</para></summary>
    Network,
    /// <summary>Safe mode with command prompt. <para>带命令提示符的安全模式。</para></summary>
    CommandPrompt,
}
