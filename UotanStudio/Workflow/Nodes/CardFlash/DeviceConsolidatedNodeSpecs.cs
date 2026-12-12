using UotanStudio.Workflow.Registry;

namespace UotanStudio.Workflow.Nodes;

/// <summary>
/// Catalog-independent specifications for the consolidated device-domain nodes. The specs feed the built-in catalog
/// through <see cref="CreateDescriptors"/> and do not register themselves.
/// <para>收敛后设备域节点的目录外规格。规格经 <see cref="CreateDescriptors"/> 进入内置目录，自身不执行注册。</para>
/// </summary>
/// <remarks>
/// Every specification narrows <see cref="DeviceRequiredState"/> to the transports its operations can actually reach
/// instead of declaring <see cref="DeviceRequiredState.AnyDevice"/> on every merged node: the execution path still
/// narrows further, because each delegate rejects an endpoint of the wrong protocol before it touches the device.
/// <para>每条规格都把 <see cref="DeviceRequiredState"/> 收窄到其操作实际可用的传输，而不是让每个合并节点都一律声明
/// <see cref="DeviceRequiredState.AnyDevice"/>：执行路径还会进一步收窄，因为每个被委托节点在触碰设备之前就拒绝协议不符的端点。</para>
/// </remarks>
public static class DeviceConsolidatedNodeSpecs
{
    /// <summary>
    /// Every consolidated device node spec, in toolbox order.
    /// <para>全部收敛设备节点规格，按工具箱顺序排列。</para>
    /// </summary>
    /// <remarks>
    /// <c>Device.Power</c> declares every transport because its <c>Wait</c> operation is transport-agnostic, exactly as the
    /// retired <c>Device.Wait.ForDevice</c> node was; the remaining operations narrow themselves at execution time.
    /// <para><c>Device.Power</c> 声明全部传输，因为其 <c>Wait</c> 操作与传输无关，与已停用的 <c>Device.Wait.ForDevice</c> 节点一致；
    /// 其余操作在执行期自行收窄。</para>
    /// <c>Device.Source</c> declares every transport too, because both of its modes resolve their device through the
    /// shared monitor, while <c>Device.Erase</c> narrows to the two transports its delegates actually serve.
    /// <para><c>Device.Source</c> 同样声明全部传输，因为其两种模式都经共享监视器解析设备；<c>Device.Erase</c> 则收窄到其
    /// 被委托节点实际服务的两种传输。</para>
    /// <c>Device.Cmd</c> narrows to the four transports its shell, Fastboot and MediaTek delegates reach, and
    /// <c>Device.Exec</c> narrows to EDL alone, because all four of its maintenance operations are EDL paths.
    /// <para><c>Device.Cmd</c> 收窄到其 shell、Fastboot 与联发科被委托节点可达的四种传输，<c>Device.Exec</c> 则收窄到
    /// 仅为 EDL，因为它的四个维护操作全部是 EDL 路径。</para>
    /// </remarks>
    public static IReadOnlyList<DeviceProtocolNodeSpec> All { get; } =
    [
        new("Device.Read", null, NodeCapability.RequiresDevice | NodeCapability.ReadsDevice | NodeCapability.PatchSafe,
            DeviceReadNodeViewModel.CreateReadNode,
            NameResourceKey: "Node_Device_Read",
            DescriptionResourceKey: "Node_Desc_Device_Read",
            RequiredStates: DeviceRequiredState.Adb | DeviceRequiredState.Fastboot | DeviceRequiredState.Edl
                | DeviceRequiredState.Rkdl | DeviceRequiredState.Hdc),
        new("Device.Write", null, NodeCapability.RequiresDevice | NodeCapability.MutatesDevice,
            DeviceWriteNodeViewModel.CreateWriteNode,
            NameResourceKey: "Node_Device_Write",
            DescriptionResourceKey: "Node_Desc_Device_Write",
            RequiredStates: DeviceRequiredState.Adb | DeviceRequiredState.Fastboot | DeviceRequiredState.Edl
                | DeviceRequiredState.Rkdl | DeviceRequiredState.Hdc),
        new("Device.Power", null, NodeCapability.RequiresDevice | NodeCapability.MutatesDevice,
            DevicePowerNodeViewModel.CreatePowerNode,
            NameResourceKey: "Node_Device_Power",
            DescriptionResourceKey: "Node_Desc_Device_Power",
            RequiredStates: DeviceRequiredState.AnyDevice),
        new("Device.Source", null, NodeCapability.RequiresDevice | NodeCapability.ReadsDevice | NodeCapability.PatchSafe,
            DeviceSourceNodeViewModel.CreateSourceNode,
            NameResourceKey: "Node_Device_Source",
            DescriptionResourceKey: "Node_Desc_Device_Source",
            RequiredStates: DeviceRequiredState.AnyDevice),
        new("Device.Erase", null, NodeCapability.RequiresDevice | NodeCapability.MutatesDevice,
            DeviceEraseNodeViewModel.CreateEraseNode,
            NameResourceKey: "Node_Device_Erase",
            DescriptionResourceKey: "Node_Desc_Device_Erase",
            RequiredStates: DeviceRequiredState.Edl | DeviceRequiredState.Fastboot),
        new("Device.Cmd", null, NodeCapability.RequiresDevice | NodeCapability.MutatesDevice,
            DeviceCmdNodeViewModel.CreateCmdNode,
            NameResourceKey: "Node_Device_Cmd",
            DescriptionResourceKey: "Node_Desc_Device_Cmd",
            RequiredStates: DeviceRequiredState.Adb | DeviceRequiredState.Fastboot | DeviceRequiredState.Hdc
                | DeviceRequiredState.Mtk),
        new("Device.Exec", null, NodeCapability.RequiresDevice | NodeCapability.MutatesDevice,
            DeviceExecNodeViewModel.CreateExecNode,
            NameResourceKey: "Node_Device_Exec",
            DescriptionResourceKey: "Node_Desc_Device_Exec",
            RequiredStates: DeviceRequiredState.Edl)
    ];

    /// <summary>
    /// Builds catalog descriptors for every spec without registering them.
    /// <para>为全部规格构建目录描述符但不注册。</para>
    /// </summary>
    /// <returns>The descriptors mirroring each spec key, factory, capabilities and confirmation flag.
    /// <para>与各规格的类型键、工厂、能力与确认标志一致的描述符。</para></returns>
    public static IReadOnlyList<NodeDescriptor> CreateDescriptors() =>
        [.. All.Select(static spec => spec.ToCatalogDescriptor())];
}