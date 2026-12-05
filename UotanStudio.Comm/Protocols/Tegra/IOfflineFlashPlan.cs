namespace UotanStudio.Comm.Protocols.Tegra;

/// <summary>
/// Internal marker for a Tegra offline package plan: it is built from host-side options and payload files and
/// consumed by a download orchestrator, and it is not a device session. The marker keeps the offline-orchestration
/// boundary explicit without changing any public API.
/// <para>Tegra 离线包计划的内部标记：由主机侧选项与负载文件构建、由下载编排消费，不是设备会话。该标记显式化
/// 离线编排边界，不改变任何公开 API。</para>
/// </summary>
internal interface IOfflineFlashPlan
{
    /// <summary>
    /// Marks the implementing type as an offline package plan. <para>标记实现类型为离线包计划。</para>
    /// </summary>
    void MarkOfflineFlashPlan();
}