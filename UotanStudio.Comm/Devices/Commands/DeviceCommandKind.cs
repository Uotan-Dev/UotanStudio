namespace UotanStudio.Comm.Devices.Commands;

/// <summary>
/// A discrete command the host may submit without owning the device session.
/// <para>宿主无需拥有设备会话即可提交的离散指令。</para>
/// </summary>
public enum DeviceCommandKind
{
    /// <summary>Run one shell command line and capture its output. <para>执行一条 shell 命令行并捕获输出。</para></summary>
    Shell,

    /// <summary>Read one device property by name. <para>按名称读取一个设备属性。</para></summary>
    GetProperty,
}