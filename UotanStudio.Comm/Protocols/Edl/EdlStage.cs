using UotanStudio.Comm.Protocols.Common.Evidence;

namespace UotanStudio.Comm.Protocols.Edl;

internal enum EdlStage
{
    /// <summary>Sahara HELLO negotiation and programmer transfer.<para>Sahara HELLO 协商与 programmer 传输。</para></summary>
    Sahara,

    /// <summary>Firehose configure, authentication and command exchanges.<para>Firehose 配置、认证与命令交换。</para></summary>
    Firehose,

    /// <summary>FlashBundle preflight and command emission.<para>FlashBundle 预检与命令生成。</para></summary>
    FlashBundle
}

internal static class EdlStageEvidence
{
    internal const string ProtocolId = "edl";

    /// <summary>Maps a stage to its stable evidence phase prefix.<para>把阶段映射到其稳定的证据阶段前缀。</para></summary>
    /// <param name="stage">The EDL stage.<para>EDL 阶段。</para></param>
    /// <returns>The lowercase phase prefix.<para>小写阶段前缀。</para></returns>
    internal static string PhasePrefix(EdlStage stage) => stage switch
    {
        EdlStage.Sahara => "sahara",
        EdlStage.Firehose => "firehose",
        EdlStage.FlashBundle => "flash-bundle",
        _ => "unknown"
    };

    /// <summary>
    /// Creates a bounded protocol evidence record tagged with the stage and step.
    /// <para>创建带阶段与步骤标记的有界协议证据记录。</para>
    /// </summary>
    /// <param name="stage">The EDL stage that produced the observation.<para>产生观测的 EDL 阶段。</para></param>
    /// <param name="step">The step within the stage.<para>阶段内的步骤。</para></param>
    /// <param name="outcome">The observed outcome.<para>观测结果。</para></param>
    /// <param name="detail">Optional unbounded detail text.<para>可选的不限长详情文本。</para></param>
    /// <param name="rawResponseHex">Optional unbounded raw response hex.<para>可选的不限长原始响应十六进制。</para></param>
    /// <returns>A bounded evidence record whose phase is <c>prefix:step</c>.
    /// <para>阶段名为 <c>prefix:step</c> 的有界证据记录。</para></returns>
    internal static ProtocolEvidence ForStage(EdlStage stage, string step, CommandOutcomeKind outcome,
        string? detail = null, string? rawResponseHex = null)
        => ProtocolEvidenceHelpers.CreateBounded(ProtocolId,
            $"{PhasePrefix(stage)}:{step}",
            outcome,
            detail,
            rawResponseHex);

    /// <summary>
    /// Creates an operation evidence record whose protocol evidence is tagged with the stage and step.
    /// <para>创建其协议证据带阶段与步骤标记的操作证据记录。</para>
    /// </summary>
    /// <param name="evidenceId">Stable operation evidence identifier.<para>稳定的操作证据标识。</para></param>
    /// <param name="device">Device endpoint identity.<para>设备端点身份。</para></param>
    /// <param name="stage">The EDL stage that produced the observation.<para>产生观测的 EDL 阶段。</para></param>
    /// <param name="step">The step within the stage.<para>阶段内的步骤。</para></param>
    /// <param name="outcome">The observed outcome.<para>观测结果。</para></param>
    /// <param name="sessionId">Optional session identifier.<para>可选会话标识。</para></param>
    /// <param name="commandSummary">Optional command text; redacted before storage.
    /// <para>可选命令文本；存储前会脱敏。</para></param>
    /// <param name="riskLevel">Operation risk level.<para>操作风险级别。</para></param>
    /// <returns>An operation evidence record carrying one stage-tagged protocol observation.
    /// <para>携带一条带阶段标记的协议观测的操作证据记录。</para></returns>
    internal static OperationEvidence ForOperation(string evidenceId, string device, EdlStage stage, string step,
        CommandOutcomeKind outcome, string? sessionId = null, string? commandSummary = null,
        DangerousOperationLevel riskLevel = DangerousOperationLevel.SafeRead)
        => new()
        {
            EvidenceId = evidenceId,
            Device = device,
            Protocol = ProtocolId,
            RiskLevel = riskLevel,
            SessionId = sessionId,
            CommandSummary = ProtocolEvidenceHelpers.RedactCommandSummary(commandSummary),
            ProtocolEvidence = [ForStage(stage, step, outcome)]
        };
}