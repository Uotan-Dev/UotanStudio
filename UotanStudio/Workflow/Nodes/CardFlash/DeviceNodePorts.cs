using UotanStudio.Workflow.Registry;

namespace UotanStudio.Workflow.Nodes;

/// <summary>
/// Declarative port table for the consolidated device-domain nodes. Each merged node publishes one dispatch selector
/// (a <c>Target</c> or <c>Operation</c> text port) plus the union of the ports its original nodes declared, so a merged
/// port keeps the title, type and required flag it had before the merge. Ports whose relevance depends on the selector
/// carry a <see cref="NodeInputDeclaration.VisibleWhen"/> rule composed from <see cref="NodePortVisibility"/>; ports
/// carrying a value stay visible and are evaluated at execution time.
/// <para>收敛后的设备域节点声明式端口表。每个合并节点只发布一个分派选择器（<c>Target</c> 或 <c>Operation</c> 文本端口），
/// 以及其原始节点所声明端口的并集，使合并后的端口保留原有的标题、类型与必填标记。相关性取决于选择器的端口携带由
/// <see cref="NodePortVisibility"/> 组合出的 <see cref="NodeInputDeclaration.VisibleWhen"/> 规则；承载取值的端口保持可见，
/// 并在执行期求值。</para>
/// </summary>
internal static class DeviceNodePorts
{
    /// <summary>Title of the target selector shared by the read and write nodes.<para>读取与写入节点共用的目标选择器标题。</para></summary>
    internal const string TargetTitle = "Target";

    /// <summary>Title of the operation selector shared by the power node.<para>电源节点共用的操作选择器标题。</para></summary>
    internal const string OperationTitle = "Operation";

    /// <summary>Read target that queries one device property.<para>读取设备属性的读取目标。</para></summary>
    internal const string ReadTargetProperty = "Property";

    /// <summary>Read target that lists the partition table.<para>列出分区表的读取目标。</para></summary>
    internal const string ReadTargetTable = "Table";

    /// <summary>Read target that pulls one partition image.<para>拉取分区镜像的读取目标。</para></summary>
    internal const string ReadTargetPartition = "Partition";

    /// <summary>Read target that pulls a remote file over ADB or HDC.<para>经 ADB 或 HDC 拉取远端文件的读取目标。</para></summary>
    internal const string ReadTargetFile = "File";

    /// <summary>Write target that flashes one partition image.<para>刷写分区镜像的写入目标。</para></summary>
    internal const string WriteTargetPartition = "Partition";

    /// <summary>Write target that pushes a local file over ADB or HDC.<para>经 ADB 或 HDC 推送本地文件的写入目标。</para></summary>
    internal const string WriteTargetFile = "File";

    /// <summary>Power operation that reboots the connected device.<para>重启已连接设备的电源操作。</para></summary>
    internal const string PowerReboot = "Reboot";

    /// <summary>Power operation that reads the active A/B slot.<para>读取活动 A/B 槽位的电源操作。</para></summary>
    internal const string PowerSlotQuery = "SlotQuery";

    /// <summary>Power operation that switches to the other A/B slot.<para>切换到另一 A/B 槽位的电源操作。</para></summary>
    internal const string PowerSlotSwitch = "SlotSwitch";

    /// <summary>Power operation that waits for a matching endpoint of any transport.<para>等待任意传输匹配端点的电源操作。</para></summary>
    internal const string PowerWait = "Wait";

    /// <summary>Power operation that disconnects one network HDC target.<para>断开一个网络 HDC 目标的电源操作。</para></summary>
    internal const string PowerHdcDisconnect = "HdcDisconnect";

    /// <summary>Power operation that requests the HDC remount service.<para>请求 HDC 重新挂载服务的电源操作。</para></summary>
    internal const string PowerHdcRemount = "HdcRemount";

    /// <summary>Power operation that creates one HDC TCP mapping.<para>创建一条 HDC TCP 映射的电源操作。</para></summary>
    internal const string PowerHdcForward = "HdcForward";

    /// <summary>Power operation that waits for a MediaTek endpoint.<para>等待联发科端点的电源操作。</para></summary>
    internal const string PowerMtkWait = "MtkWait";

    /// <summary>Power operation that waits for a Rockchip endpoint.<para>等待瑞芯微端点的电源操作。</para></summary>
    internal const string PowerRkdlWait = "RkdlWait";

    /// <summary>Title of the mode selector shared by the device source modes.<para>设备来源模式共用的模式选择器标题。</para></summary>
    internal const string SourceModeTitle = "Mode";

    /// <summary>Source mode that resolves a device from a serial or the first scanned device.<para>按序列号解析设备或取首台扫描设备的来源模式。</para></summary>
    internal const string SourceModeSelect = "Select";

    /// <summary>Source mode that matches a device by serial and protocol.<para>按序列号与协议匹配设备的来源模式。</para></summary>
    internal const string SourceModeMatch = "Match";

    /// <summary>Erase target that erases one named partition.<para>擦除一个具名分区的擦除目标。</para></summary>
    internal const string EraseTargetPartition = "Partition";

    /// <summary>Shared protocol value that accepts every transport.<para>接受任意传输的共享协议取值。</para></summary>
    /// <summary>Title of the transport selector shared by the command and power nodes.<para>命令与电源节点共用的传输选择器标题。</para></summary>
    internal const string ProtocolTitle = "Protocol";

    internal const string AnyProtocol = "any";

    /// <summary>MediaTek protocol used while the shared protocol port still carries the shell default.
    /// <para>共享协议端口仍承载 shell 默认值时使用的联发科协议。</para></summary>
    internal const string MtkXFlashProtocol = "XFlash";

    /// <summary>Command operation that runs a shell command over ADB or HDC.
    /// <para>经 ADB 或 HDC 执行一条 shell 命令的命令操作。</para></summary>
    internal const string CmdShell = "Shell";

    /// <summary>Command operation that reads one Fastboot variable by name.
    /// <para>按名称读取一个 Fastboot 变量的命令操作。</para></summary>
    internal const string CmdGetVariable = "GetVariable";

    /// <summary>Command operation that installs one HDC package.
    /// <para>安装一个 HDC 包的命令操作。</para></summary>
    internal const string CmdInstall = "Install";

    /// <summary>Command operation that uninstalls one HDC bundle.
    /// <para>卸载一个 HDC 包的命令操作。</para></summary>
    internal const string CmdUninstall = "Uninstall";

    /// <summary>MediaTek operation that flashes one partition.<para>刷写一个分区的联发科操作。</para></summary>
    internal const string CmdFlash = "Flash";

    /// <summary>MediaTek operation that erases one partition.<para>擦除一个分区的联发科操作。</para></summary>
    internal const string CmdErase = "Erase";

    /// <summary>MediaTek operation that reads one partition into a file.<para>把一个分区读入文件的联发科操作。</para></summary>
    internal const string CmdRead = "Read";

    /// <summary>MediaTek operation that backs up the whole storage.<para>备份整片存储的联发科操作。</para></summary>
    internal const string CmdBackup = "Backup";

    /// <summary>MediaTek operation that repairs the GUID partition table.<para>修复 GUID 分区表的联发科操作。</para></summary>
    internal const string CmdRepairGpt = "RepairGpt";

    /// <summary>MediaTek operation that captures a full dump.<para>捕获整片转储的联发科操作。</para></summary>
    internal const string CmdFullDump = "FullDump";

    /// <summary>MediaTek operation that returns the preloader to the Boot ROM.
    /// <para>把 preloader 返回 Boot ROM 的联发科操作。</para></summary>
    internal const string CmdReturnToBrom = "ReturnToBrom";

    /// <summary>Maintenance operation that backs up one EDL partition.
    /// <para>备份一个 EDL 分区的维护操作。</para></summary>
    internal const string ExecBackup = "Backup";

    /// <summary>Maintenance operation that repairs the GUID partition table through EDL.
    /// <para>经 EDL 修复 GUID 分区表的维护操作。</para></summary>
    internal const string ExecRepairGpt = "RepairGpt";

    /// <summary>Maintenance operation that provisions a UFS device.
    /// <para>配置 UFS 设备的维护操作。</para></summary>
    internal const string ExecUfsProvision = "UfsProvision";

    /// <summary>Maintenance operation that discards the pending UFS configuration.
    /// <para>丢弃待生效 UFS 配置的维护操作。</para></summary>
    internal const string ExecUfsReset = "UfsReset";

    /// <summary>Every read target, in dispatch order.<para>按分派顺序排列的全部读取目标。</para></summary>
    internal static readonly string[] ReadTargets = [ReadTargetProperty, ReadTargetTable, ReadTargetPartition, ReadTargetFile];

    /// <summary>Every write target, in dispatch order.<para>按分派顺序排列的全部写入目标。</para></summary>
    internal static readonly string[] WriteTargets = [WriteTargetPartition, WriteTargetFile];

    /// <summary>Every power operation, in dispatch order.<para>按分派顺序排列的全部电源操作。</para></summary>
    internal static readonly string[] PowerOperations =
    [
        PowerReboot, PowerSlotQuery, PowerSlotSwitch, PowerWait, PowerHdcDisconnect, PowerHdcRemount,
        PowerHdcForward, PowerMtkWait, PowerRkdlWait
    ];

    /// <summary>Every device source mode, in dispatch order.<para>按分派顺序排列的全部设备来源模式。</para></summary>
    internal static readonly string[] SourceModes = [SourceModeSelect, SourceModeMatch];

    /// <summary>Every erase target, in dispatch order.<para>按分派顺序排列的全部擦除目标。</para></summary>
    internal static readonly string[] EraseTargets = [EraseTargetPartition];

    /// <summary>Every device command operation, in dispatch order.
    /// <para>按分派顺序排列的全部设备命令操作。</para></summary>
    internal static readonly string[] CmdOperations =
    [
        CmdShell, CmdGetVariable, CmdInstall, CmdUninstall, CmdFlash, CmdErase, CmdRead, CmdBackup, CmdRepairGpt,
        CmdFullDump, CmdReturnToBrom
    ];

    /// <summary>Every command operation served by the shell and command delegates.
    /// <para>由 shell 与命令被委托节点服务的全部命令操作。</para></summary>
    internal static readonly string[] CmdShellOperations = [CmdShell, CmdGetVariable, CmdInstall, CmdUninstall];

    /// <summary>Every command operation served by the MediaTek delegate.
    /// <para>由联发科被委托节点服务的全部命令操作。</para></summary>
    internal static readonly string[] CmdMtkOperations =
    [
        CmdFlash, CmdErase, CmdRead, CmdBackup, CmdRepairGpt, CmdFullDump, CmdReturnToBrom
    ];

    /// <summary>Every device maintenance operation, in dispatch order.
    /// <para>按分派顺序排列的全部设备维护操作。</para></summary>
    internal static readonly string[] ExecOperations = [ExecBackup, ExecRepairGpt, ExecUfsProvision, ExecUfsReset];

    private static readonly NodeOutputDeclaration ValueOutput = new("Value", NodePortType.Text);
    private static readonly NodeOutputDeclaration CountOutput = new("Count", NodePortType.Number);
    private static readonly NodeOutputDeclaration PartitionsOutput = new("Partitions", NodePortType.Text);
    private static readonly NodeOutputDeclaration EntriesOutput = new("Entries", NodePortType.List);
    private static readonly NodeOutputDeclaration NamesOutput = new("Names", NodePortType.List);
    private static readonly NodeOutputDeclaration PathOutput = new("Path", NodePortType.Path);
    private static readonly NodeOutputDeclaration BytesOutput = new("Bytes", NodePortType.Number);
    private static readonly NodeOutputDeclaration ResultOutput = new("Result", NodePortType.Boolean);
    private static readonly NodeOutputDeclaration OutputTextOutput = new("Output", NodePortType.Text);
    private static readonly NodeOutputDeclaration StatusOutput = new("Status", NodePortType.Text);
    private static readonly NodeOutputDeclaration SlotOutput = new("Slot", NodePortType.Text);
    private static readonly NodeOutputDeclaration DeviceOutput = new("Device", NodePortType.Device);
    private static readonly NodeOutputDeclaration MatchedOutput = new("Matched", NodePortType.Boolean);
    private static readonly NodeOutputDeclaration ElapsedOutput = new("Elapsed", NodePortType.Number);

    /// <summary>
    /// Builds the read node port set. Every input group is hidden unless the selector may name the target that reads it,
    /// so the panel shows one target's fields at a time while the persisted values of the others survive.
    /// <para>构建读取节点端口集合。每个输入组只在选择器可能指向读取它的目标时可见，使面板一次只显示一个目标的字段，
    /// 同时保留其余端口的已持久化取值。</para>
    /// </summary>
    /// <returns>The declared port set.<para>声明的端口集合。</para></returns>
    internal static NodePortSet Read()
    {
        var target = new NodeInputDeclaration(TargetTitle, NodePortType.Text, ReadTargetProperty)
        {
            Required = true,
            Choices = ReadTargets
        };
        return new NodePortSet(
            [
                new NodeInputDeclaration("Device", NodePortType.Device) { Required = true },
                target,
                new NodeInputDeclaration("Name", NodePortType.Text)
                {
                    Required = true,
                    VisibleWhen = NodePortVisibility.MayEqualAny(target, ReadTargetProperty)
                },
                new NodeInputDeclaration("Serial", NodePortType.Text)
                {
                    VisibleWhen = NodePortVisibility.MayEqualAny(target, ReadTargetProperty)
                },
                new NodeInputDeclaration("Show All", NodePortType.Boolean, false)
                {
                    VisibleWhen = NodePortVisibility.MayEqualAny(target, ReadTargetTable)
                },
                new NodeInputDeclaration("Partition", NodePortType.Text)
                {
                    Required = true,
                    VisibleWhen = NodePortVisibility.MayEqualAny(target, ReadTargetPartition)
                },
                new NodeInputDeclaration("Output Path", NodePortType.Path)
                {
                    Required = true,
                    VisibleWhen = NodePortVisibility.MayEqualAny(target, ReadTargetPartition)
                },
                new NodeInputDeclaration("Programmer", NodePortType.Path)
                {
                    VisibleWhen = NodePortVisibility.MayEqualAny(target, ReadTargetPartition)
                },
                new NodeInputDeclaration("LUN", NodePortType.Number)
                {
                    VisibleWhen = NodePortVisibility.MayEqualAny(target, ReadTargetPartition)
                },
                new NodeInputDeclaration("Parameter", NodePortType.Path)
                {
                    VisibleWhen = NodePortVisibility.MayEqualAny(target, ReadTargetPartition)
                },
                new NodeInputDeclaration("Protocol", NodePortType.Text, "any")
                {
                    VisibleWhen = NodePortVisibility.MayEqualAny(target, ReadTargetFile)
                },
                new NodeInputDeclaration("Remote Path", NodePortType.Text)
                {
                    Required = true,
                    VisibleWhen = NodePortVisibility.MayEqualAny(target, ReadTargetFile)
                },
                new NodeInputDeclaration("Local Path", NodePortType.Path)
                {
                    Required = true,
                    VisibleWhen = NodePortVisibility.MayEqualAny(target, ReadTargetFile)
                }
            ],
            [ValueOutput, CountOutput, PartitionsOutput, EntriesOutput, NamesOutput, PathOutput, BytesOutput,
                ResultOutput, OutputTextOutput, StatusOutput]);
    }

    /// <summary>
    /// Builds the write node port set: one transportation-independent partition group and one ADB/HDC file group, each
    /// hidden unless the selector may name that target.
    /// <para>构建写入节点端口集合：一个与传输无关的分区组和一个 ADB/HDC 文件组，两组都只在选择器可能指向该目标时可见。</para>
    /// </summary>
    /// <returns>The declared port set.<para>声明的端口集合。</para></returns>
    internal static NodePortSet Write()
    {
        var target = new NodeInputDeclaration(TargetTitle, NodePortType.Text, WriteTargetPartition)
        {
            Required = true,
            Choices = WriteTargets
        };
        return new NodePortSet(
            [
                new NodeInputDeclaration("Device", NodePortType.Device) { Required = true },
                target,
                new NodeInputDeclaration("Partition", NodePortType.Text)
                {
                    Required = true,
                    VisibleWhen = NodePortVisibility.MayEqualAny(target, WriteTargetPartition)
                },
                new NodeInputDeclaration("Image", NodePortType.Path)
                {
                    Required = true,
                    VisibleWhen = NodePortVisibility.MayEqualAny(target, WriteTargetPartition)
                },
                new NodeInputDeclaration("Programmer", NodePortType.Path)
                {
                    VisibleWhen = NodePortVisibility.MayEqualAny(target, WriteTargetPartition)
                },
                new NodeInputDeclaration("Loader", NodePortType.Path)
                {
                    VisibleWhen = NodePortVisibility.MayEqualAny(target, WriteTargetPartition)
                },
                new NodeInputDeclaration("LUN", NodePortType.Number)
                {
                    VisibleWhen = NodePortVisibility.MayEqualAny(target, WriteTargetPartition)
                },
                new NodeInputDeclaration("Verify", NodePortType.Boolean, false)
                {
                    VisibleWhen = NodePortVisibility.MayEqualAny(target, WriteTargetPartition)
                },
                new NodeInputDeclaration("Protocol", NodePortType.Text, "any")
                {
                    VisibleWhen = NodePortVisibility.MayEqualAny(target, WriteTargetFile)
                },
                new NodeInputDeclaration("Local Path", NodePortType.Path)
                {
                    Required = true,
                    VisibleWhen = NodePortVisibility.MayEqualAny(target, WriteTargetFile)
                },
                new NodeInputDeclaration("Remote Path", NodePortType.Text)
                {
                    Required = true,
                    VisibleWhen = NodePortVisibility.MayEqualAny(target, WriteTargetFile)
                }
            ],
            [ResultOutput, StatusOutput, PathOutput]);
    }

    /// <summary>
    /// Builds the power node port set. The device port stays optional because the wait operations resolve their own
    /// endpoint, and the HDC mapping ports are hidden unless the selector names the forward operation.
    /// <para>构建电源节点端口集合。设备端口保持可选，因为等待操作自行解析端点；HDC 映射端口只在选择器指向转发操作时可见。</para>
    /// </summary>
    /// <returns>The declared port set.<para>声明的端口集合。</para></returns>
    internal static NodePortSet Power()
    {
        var operation = new NodeInputDeclaration(OperationTitle, NodePortType.Text, PowerReboot)
        {
            Required = true,
            Choices = PowerOperations
        };
        return new NodePortSet(
            [
                new NodeInputDeclaration("Device", NodePortType.Device),
                operation,
                new NodeInputDeclaration("Mode", NodePortType.Text)
                {
                    VisibleWhen = NodePortVisibility.MayEqualAny(operation, PowerReboot)
                },
                new NodeInputDeclaration("Serial", NodePortType.Text)
                {
                    VisibleWhen = NodePortVisibility.MayEqualAny(operation, PowerWait, PowerHdcDisconnect,
                        PowerHdcRemount, PowerHdcForward, PowerMtkWait, PowerRkdlWait)
                },
                new NodeInputDeclaration("Protocol", NodePortType.Text, "any")
                {
                    VisibleWhen = NodePortVisibility.MayEqualAny(operation, PowerWait)
                },
                new NodeInputDeclaration("Timeout", NodePortType.Number)
                {
                    VisibleWhen = NodePortVisibility.MayEqualAny(operation, PowerWait, PowerMtkWait, PowerRkdlWait)
                },
                new NodeInputDeclaration("Interval", NodePortType.Number, 1d)
                {
                    VisibleWhen = NodePortVisibility.MayEqualAny(operation, PowerWait, PowerRkdlWait)
                },
                new NodeInputDeclaration("Local Port", NodePortType.Number)
                {
                    Required = true,
                    VisibleWhen = NodePortVisibility.MayEqualAny(operation, PowerHdcForward)
                },
                new NodeInputDeclaration("Remote Port", NodePortType.Number)
                {
                    Required = true,
                    VisibleWhen = NodePortVisibility.MayEqualAny(operation, PowerHdcForward)
                },
                new NodeInputDeclaration("Reverse", NodePortType.Boolean, false)
                {
                    VisibleWhen = NodePortVisibility.MayEqualAny(operation, PowerHdcForward)
                }
            ],
            [StatusOutput, SlotOutput, DeviceOutput, ElapsedOutput, OutputTextOutput]);
    }

    /// <summary>
    /// Builds the device source node port set: one mode selector plus the union of the serial and protocol filters the
    /// two original nodes accepted. The node owns no device input because resolving a device is what it does.
    /// <para>构建设备来源节点端口集合：一个模式选择器，加上两个原始节点接受的序列号与协议过滤项的并集。
    /// 本节点不提供设备输入，因为解析设备正是它的职责。</para>
    /// </summary>
    /// <returns>The declared port set.<para>声明的端口集合。</para></returns>
    internal static NodePortSet Source()
    {
        var mode = new NodeInputDeclaration(SourceModeTitle, NodePortType.Text, SourceModeSelect)
        {
            Required = true,
            Choices = SourceModes
        };
        return new NodePortSet(
            [
                mode,
                new NodeInputDeclaration("Serial", NodePortType.Text)
                {
                    VisibleWhen = NodePortVisibility.MayEqualAny(mode, SourceModeSelect, SourceModeMatch)
                },
                new NodeInputDeclaration("Protocol", NodePortType.Text, "any")
                {
                    VisibleWhen = NodePortVisibility.MayEqualAny(mode, SourceModeMatch)
                }
            ],
            [DeviceOutput, MatchedOutput, StatusOutput]);
    }

    /// <summary>
    /// Builds the erase node port set. The partition group is the union of the transport-independent erase and the EDL
    /// erase, so the EDL-only programmer and LUN inputs appear next to the named partition and survive a switch between
    /// the two paths the node dispatches on.
    /// <para>构建擦除节点端口集合。分区组是与传输无关的擦除与 EDL 擦除的并集，因此仅 EDL 使用的 programmer 与 LUN 输入
    /// 与具名分区并列出现，并在节点分派的两条路径之间切换时保留取值。</para>
    /// </summary>
    /// <returns>The declared port set.<para>声明的端口集合。</para></returns>
    internal static NodePortSet Erase()
    {
        var target = new NodeInputDeclaration(TargetTitle, NodePortType.Text, EraseTargetPartition)
        {
            Required = true,
            Choices = EraseTargets
        };
        return new NodePortSet(
            [
                new NodeInputDeclaration("Device", NodePortType.Device) { Required = true },
                target,
                new NodeInputDeclaration("Partition", NodePortType.Text)
                {
                    Required = true,
                    VisibleWhen = NodePortVisibility.MayEqualAny(target, EraseTargetPartition)
                },
                new NodeInputDeclaration("Programmer", NodePortType.Path)
                {
                    VisibleWhen = NodePortVisibility.MayEqualAny(target, EraseTargetPartition)
                },
                new NodeInputDeclaration("LUN", NodePortType.Number)
                {
                    VisibleWhen = NodePortVisibility.MayEqualAny(target, EraseTargetPartition)
                }
            ],
            [ResultOutput, StatusOutput]);
    }

    /// <summary>
    /// Builds the device command node port set: one operation selector plus the union of the shell, command and MediaTek
    /// agent inputs. The selector is the only title the absorbed nodes shared, so it carries every operation the merged
    /// node can run and the dispatch branch decides which delegate receives the remaining values.
    /// <para>构建设备命令节点端口集合：一个操作选择器，加上 shell、命令与联发科代理输入的并集。选择器是被吸收节点之间
    /// 唯一共用的标题，因此它承载合并节点可执行的全部操作，并分派分支决定其余取值交给哪个被委托节点。</para>
    /// </summary>
    /// <returns>The declared port set.<para>声明的端口集合。</para></returns>
    internal static NodePortSet Cmd()
    {
        var operation = new NodeInputDeclaration(OperationTitle, NodePortType.Text, CmdShell)
        {
            Required = true,
            Choices = CmdOperations
        };
        return new NodePortSet(
            [
                new NodeInputDeclaration("Device", NodePortType.Device),
                operation,
                new NodeInputDeclaration("Protocol", NodePortType.Text, AnyProtocol),
                new NodeInputDeclaration("Command", NodePortType.Text)
                {
                    Required = true,
                    VisibleWhen = NodePortVisibility.MayEqualAny(operation, CmdShellOperations)
                },
                new NodeInputDeclaration("Target", NodePortType.Text)
                {
                    VisibleWhen = NodePortVisibility.MayEqualAny(operation, CmdGetVariable, CmdInstall, CmdUninstall)
                },
                new NodeInputDeclaration("Session", NodePortType.Any)
                {
                    VisibleWhen = NodePortVisibility.MayEqualAny(operation, CmdMtkOperations)
                },
                new NodeInputDeclaration("Port", NodePortType.Text)
                {
                    VisibleWhen = NodePortVisibility.MayEqualAny(operation, CmdMtkOperations)
                },
                new NodeInputDeclaration("Baud Rate", NodePortType.Number, MtkNodeSupport.DefaultBaudRate)
                {
                    VisibleWhen = NodePortVisibility.MayEqualAny(operation, CmdMtkOperations)
                },
                new NodeInputDeclaration("Loader", NodePortType.Path)
                {
                    VisibleWhen = NodePortVisibility.MayEqualAny(operation, CmdMtkOperations)
                },
                new NodeInputDeclaration("EMI Path", NodePortType.Path)
                {
                    VisibleWhen = NodePortVisibility.MayEqualAny(operation, CmdMtkOperations)
                },
                new NodeInputDeclaration("Storage", NodePortType.Text, "Emmc")
                {
                    VisibleWhen = NodePortVisibility.MayEqualAny(operation, CmdMtkOperations)
                },
                new NodeInputDeclaration("Physical Partition", NodePortType.Text, "0")
                {
                    VisibleWhen = NodePortVisibility.MayEqualAny(operation, CmdMtkOperations)
                },
                new NodeInputDeclaration("Partition", NodePortType.Text)
                {
                    VisibleWhen = NodePortVisibility.MayEqualAny(operation, CmdFlash, CmdErase, CmdRead)
                },
                new NodeInputDeclaration("Image", NodePortType.Path)
                {
                    VisibleWhen = NodePortVisibility.MayEqualAny(operation, CmdFlash)
                },
                new NodeInputDeclaration("Scatter", NodePortType.Path)
                {
                    VisibleWhen = NodePortVisibility.MayEqualAny(operation, CmdFlash)
                },
                new NodeInputDeclaration("Output Path", NodePortType.Path)
                {
                    VisibleWhen = NodePortVisibility.MayEqualAny(operation, CmdRead, CmdBackup, CmdFullDump)
                },
                new NodeInputDeclaration("Timeout", NodePortType.Number, 0d)
                {
                    VisibleWhen = NodePortVisibility.MayEqualAny(operation, CmdReturnToBrom)
                },
                new NodeInputDeclaration("Verify", NodePortType.Boolean, false)
                {
                    VisibleWhen = NodePortVisibility.MayEqualAny(operation, CmdFlash)
                },
                new NodeInputDeclaration("Confirm", NodePortType.Boolean, false)
                {
                    VisibleWhen = NodePortVisibility.MayEqualAny(operation, CmdFlash, CmdErase, CmdRepairGpt,
                        CmdReturnToBrom)
                }
            ],
            [OutputTextOutput, ResultOutput, StatusOutput, ValueOutput, PathOutput, BytesOutput]);
    }

    /// <summary>
    /// Builds the device maintenance node port set. Every input group is hidden unless the selector may name the
    /// operation that reads it, so one EDL maintenance path is configured at a time while the persisted values of the
    /// others survive; the destructive reset path keeps its own <c>Confirm</c> port.
    /// <para>构建设备维护节点端口集合。每个输入组只在选择器可能指向读取它的操作时可见，因此一次只配置一条 EDL 维护
    /// 路径，同时保留其余端口的已持久化取值；破坏性的复位路径保留自身的 <c>Confirm</c> 端口。</para>
    /// </summary>
    /// <returns>The declared port set.<para>声明的端口集合。</para></returns>
    internal static NodePortSet Exec()
    {
        var operation = new NodeInputDeclaration(OperationTitle, NodePortType.Text, ExecBackup)
        {
            Required = true,
            Choices = ExecOperations
        };
        return new NodePortSet(
            [
                new NodeInputDeclaration("Device", NodePortType.Device) { Required = true },
                operation,
                new NodeInputDeclaration("Partition", NodePortType.Text)
                {
                    Required = true,
                    VisibleWhen = NodePortVisibility.MayEqualAny(operation, ExecBackup)
                },
                new NodeInputDeclaration("Output Path", NodePortType.Path)
                {
                    Required = true,
                    VisibleWhen = NodePortVisibility.MayEqualAny(operation, ExecBackup)
                },
                new NodeInputDeclaration("Profile", NodePortType.Path)
                {
                    Required = true,
                    VisibleWhen = NodePortVisibility.MayEqualAny(operation, ExecUfsProvision)
                },
                new NodeInputDeclaration("Programmer", NodePortType.Path)
                {
                    VisibleWhen = NodePortVisibility.MayEqualAny(operation, ExecRepairGpt, ExecUfsProvision,
                        ExecUfsReset)
                },
                new NodeInputDeclaration("LUN", NodePortType.Number)
                {
                    VisibleWhen = NodePortVisibility.MayEqualAny(operation, ExecRepairGpt)
                },
                new NodeInputDeclaration("Preview", NodePortType.Boolean, false)
                {
                    VisibleWhen = NodePortVisibility.MayEqualAny(operation, ExecUfsProvision)
                },
                new NodeInputDeclaration("Confirm", NodePortType.Boolean, false)
                {
                    VisibleWhen = NodePortVisibility.MayEqualAny(operation, ExecUfsReset)
                }
            ],
            [PathOutput, BytesOutput, ResultOutput, StatusOutput]);
    }

    /// <summary>
    /// Attaches the declared required flags and visibility rules to a node's input ports.
    /// <para>把声明的必填标记与可见性规则附加到节点的输入端口。</para>
    /// </summary>
    /// <param name="node">The node whose ports receive the declared flags.<para>接收声明旗标的节点。</para></param>
    /// <param name="ports">The declaration table that owns the node's ports.<para>拥有该节点端口的声明表。</para></param>
    internal static void Apply(FlowNodeViewModel node, NodePortSet ports)
    {
        foreach (var declaration in ports.Inputs)
        {
            if (node.Input.FirstOrDefault(port => string.Equals(port.Title, declaration.Title, StringComparison.Ordinal))
                is not { } port)
            {
                continue;
            }
            port.IsRequired = declaration.Required;
            port.IsConfiguration = declaration.IsConfiguration;
            port.IsVisibleWhen = declaration.VisibleWhen;
        }
    }

    /// <summary>
    /// Creates a node with the given type key, fills it from the declared port set and attaches the declared panel flags.
    /// Every consolidated device node is built through this single path so port construction, choices and visibility rules
    /// cannot drift between the node classes.
    /// <para>按给定类型键创建节点，用声明的端口集合填充后附加声明的面板旗标。每个合并设备节点都经这条唯一路径构建，
    /// 使端口构造、选项与可见性规则不会在各个节点类之间漂移。</para>
    /// </summary>
    /// <typeparam name="TNode">Concrete node type created by <paramref name="factory"/>.<para>由 <paramref name="factory"/> 创建的具体节点类型。</para></typeparam>
    /// <param name="ports">The declaration table the node is built from.<para>用于构建节点的声明表。</para></param>
    /// <param name="factory">Creates the empty node for the type key.<para>为该类型键创建空节点。</para></param>
    /// <returns>The fully built node.<para>构建完成的节点。</para></returns>
    internal static TNode Build<TNode>(NodePortSet ports, Func<TNode> factory) where TNode : FlowNodeViewModel
    {
        var node = factory();
        foreach (var declaration in ports.Inputs)
        {
            node.Input.Add(new NodeConnectorViewModel
            {
                Title = declaration.Title,
                PortType = declaration.PortType,
                InitialValue = declaration.InitialValue,
                IsMultiline = declaration.Multiline,
                IsDirectoryPath = declaration.Directory,
                Choices = declaration.Choices?.Select(static value => new NodePortChoice(value)).ToArray() ?? []
            });
        }
        foreach (var declaration in ports.Outputs)
        {
            node.Output.Add(new NodeConnectorViewModel
            {
                Title = declaration.Title,
                PortType = declaration.PortType,
                ValueResourcePrefix = declaration.ValueResourcePrefix,
                FlowRole = declaration.FlowRole
            });
        }
        Apply(node, ports);
        return node;
    }
}