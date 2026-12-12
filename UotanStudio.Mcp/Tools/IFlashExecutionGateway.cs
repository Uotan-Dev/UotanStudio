namespace UotanStudio.Mcp.Tools;

/// <summary>
/// The one destructive operation an MCP flash plan may execute on a device.
/// <para>MCP 刷写计划可在设备上执行的唯一破坏性操作。</para>
/// </summary>
/// <param name="Target">Device serial or identifier, as the caller supplied it. <para>调用方给出的设备序列号或标识。</para></param>
/// <param name="Operation">The verb: <c>flash</c>, <c>erase</c> or <c>reboot</c>. <para>动作：<c>flash</c>、<c>erase</c> 或 <c>reboot</c>。</para></param>
/// <param name="Partition">Target partition; ignored by <c>reboot</c>. <para>目标分区；<c>reboot</c> 忽略。</para></param>
/// <param name="ImagePath">Sandbox-resolved image path for <c>flash</c>. <para><c>flash</c> 使用的沙箱内镜像路径。</para></param>
/// <param name="RebootMode">Reboot destination for <c>reboot</c>. <para><c>reboot</c> 的重启目标。</para></param>
public sealed record FlashExecutionRequest(
    string? Target,
    string Operation,
    string? Partition,
    string? ImagePath,
    string? RebootMode);

/// <summary>
/// Outcome of one executed flash operation, carrying the host's own result text.
/// <para>一次已执行的刷写操作结果，携带宿主自身的结果文本。</para>
/// </summary>
/// <param name="Success">Whether the host reported success. <para>宿主是否报告成功。</para></param>
/// <param name="Message">The host's human-readable outcome. <para>宿主给出的可读结果。</para></param>
public sealed record FlashExecutionResult(bool Success, string Message);

/// <summary>
/// Executes a flash plan step through the host's real device writers instead of recording intent.
/// <para>经宿主真实的设备写入路径执行刷写计划步骤，而不是仅记录意图。</para>
/// The desktop host supplies an implementation over <c>FlashService</c> and the live device monitor;
/// a host without device writers supplies none, and execution then fails honestly.
/// <para>桌面宿主提供基于 <c>FlashService</c> 与活动设备监视器的实现；没有设备写入能力的宿主不提供，
/// 执行时如实失败。</para>
/// </summary>
public interface IFlashExecutionGateway
{
    /// <summary>Executes one flash plan step against the real device.
    /// <para>对真实设备执行一次刷写计划步骤。</para></summary>
    /// <param name="request">The step to run. <para>要执行的步骤。</para></param>
    /// <param name="progress">Optional progress sink; <see langword="null"/> discards it.
    /// <para>可选进度接收端；为 <see langword="null"/> 时丢弃。</para></param>
    /// <param name="cancellationToken">Cancels the device operation. <para>取消设备操作。</para></param>
    /// <returns>The host's outcome. <para>宿主的执行结果。</para></returns>
    Task<FlashExecutionResult> ExecuteAsync(FlashExecutionRequest request, IProgress<string>? progress,
        CancellationToken cancellationToken);
}