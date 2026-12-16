using UotanStudio.Workflow.Registry;

namespace UotanStudio.Workflow.Nodes;

/// <summary>
/// Aggregate specs for the EDL, RKDL, ADB, wait and Fastboot protocol nodes in this folder. The built-in catalog
/// registers them through <see cref="CreateDescriptors"/>.
/// <para>本目录的 EDL、RKDL、ADB、等待与 Fastboot 协议节点汇总规格。内置目录经 <see cref="CreateDescriptors"/> 注册它们。</para>
/// </summary>
public static class DeviceProtocolNodeSpecs
{
    /// <summary>
    /// Every EDL, RKDL, ADB, wait and Fastboot protocol node spec, in stable type-key order.
    /// <para>全部 EDL、RKDL、ADB、等待与 Fastboot 协议节点规格，按稳定类型键顺序排列。</para>
    /// </summary>
    public static IReadOnlyList<DeviceProtocolNodeSpec> All { get; } =
    [
        .. DeviceEdlNodeViewModel.Specs,
        .. DeviceRkdlNodeViewModel.Specs,
        .. DeviceFileTransferNodeViewModel.Specs,
        .. DeviceShellNodeViewModel.Specs,
        .. DeviceWaitNodeViewModel.Specs,
        .. DeviceConsolidatedNodeSpecs.All
    ];

    /// <summary>
    /// Type keys absorbed by the consolidated device nodes. Their specs stay available to callers that still reason
    /// about the individual operations, but the catalog registers only the consolidated nodes, so the toolbox shows one
    /// node per decision instead of one node per protocol.
    /// <para>已被收敛设备节点吸收的类型键。其规格仍可供仍按单个操作推理的调用方使用，但目录只注册收敛后的节点，
    /// 因此工具箱按每个决策提供一个节点，而不是按每个协议各提供一个。</para>
    /// </summary>
    internal static readonly HashSet<string> ConsolidatedTypeKeys =
    [
        "Device.Property.Read",
        "Device.Table.Read",
        "Device.Partition.Read",
        "Device.File.Pull",
        "Device.Hdc.Property",
        "Device.Edl.ReadPartition",
        "Device.Rkdl.ReadPartition",
        "Device.Partition.Flash",
        "Device.File.Push",
        "Device.Edl.Flash",
        "Device.Rkdl.Flash",
        "Device.Power.Reboot",
        "Device.Slot.Query",
        "Device.Slot.Switch",
        "Device.Wait.ForDevice",
        "Device.Hdc.Disconnect",
        "Device.Hdc.Remount",
        "Device.Hdc.Forward",
        "Device.Mtk.Wait",
        "Device.Rkdl.Wait",
        "Device.Target.Select",
        "Device.Match.Select",
        "Device.Partition.Erase",
        "Device.Edl.Erase",
        "Device.Shell",
        "Device.Command",
        "Device.Mtk.Operation",
        "Device.Edl.Backup",
        "Device.Edl.RepairGpt",
        "Device.Edl.UfsProvision",
        "Device.Edl.UfsReset"
    ];

    /// <summary>
    /// Builds catalog descriptors for every spec without registering them.
    /// <para>为全部规格构建目录描述符但不注册。</para>
    /// </summary>
    /// <returns>The descriptors mirroring each spec's key, factory, capabilities and confirmation flag.
    /// <para>与各规格的类型键、工厂、能力与确认标志一致的描述符。</para></returns>
    public static IReadOnlyList<NodeDescriptor> CreateDescriptors() =>
        [.. All.Where(spec => !ConsolidatedTypeKeys.Contains(spec.TypeKey))
            .Select(static spec => spec.ToCatalogDescriptor())];
}