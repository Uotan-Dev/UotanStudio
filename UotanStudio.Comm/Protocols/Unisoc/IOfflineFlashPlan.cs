namespace UotanStudio.Comm.Protocols.Unisoc;

/// <summary>
/// Internal marker for a UNISOC offline package plan: it is built from a host-side PAC package and consumed by a
/// flash orchestrator, and it is not a device session. The marker keeps the offline-orchestration boundary explicit
/// without changing any public API.
/// <para>展锐离线包计划的内部标记：由主机侧 PAC 包构建、由烧录编排消费，不是设备会话。该标记显式化离线编排边界，
/// 不改变任何公开 API。</para>
/// </summary>
internal interface IOfflineFlashPlan
{
    /// <summary>
    /// Marks the implementing type as an offline package plan. <para>标记实现类型为离线包计划。</para>
    /// </summary>
    void MarkOfflineFlashPlan();
}