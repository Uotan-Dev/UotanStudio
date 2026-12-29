using UotanStudio.Comm.Protocols.Mtk.Security;

namespace UotanStudio.Comm.Protocols.Mtk;

/// <summary>
/// Identifies a recognised protocol failure so callers can branch on the cause without reading message text.
/// <para>标识已识别的协议失败种类，使调用方无需读取消息文本即可按原因分支。</para>
/// </summary>
public enum MtkProtocolFailureKind
{
    /// <summary>The failure has no more specific classification.
    /// <para>失败没有更具体的分类。</para></summary>
    Unspecified,

    /// <summary>The boot handshake did not synchronize after every bounded attempt.
    /// <para>boot 握手在有界次数的尝试后仍未同步。</para></summary>
    BootHandshakeNotSynchronized
}

/// <summary>Reports an MTK protocol failure without hiding the target's original status code.
/// <para>上报 MTK 协议失败，同时不掩盖目标的原始状态码。</para></summary>
/// <remarks>
/// Hosts catch this type to distinguish a target rejection from a transport failure: the message carries
/// the documented status name when one exists, and <see cref="Status"/> keeps the raw value so callers can
/// log or display exactly what the device returned.
/// <para>宿主可捕获该类型以区分"目标拒绝"与"传输失败"：存在已记载名称时消息会带上该名称，
/// <see cref="Status"/> 保留原始值，供调用方原样记录或展示设备返回值。</para>
/// </remarks>
/// <param name="message">A description of the failed exchange. <para>失败交换的描述。</para></param>
/// <param name="status">The optional target status, in host byte order. <para>可选的目标状态，主机字节序。</para></param>
/// <param name="inner">The exception that caused this failure, when a lower layer already reported one.
/// <para>导致本次失败的底层异常；底层已上报异常时填写。</para></param>
/// <param name="failureKind">The recognised failure classification; <see cref="MtkProtocolFailureKind.Unspecified"/> when none applies.
/// <para>已识别的失败分类；不适用时为 <see cref="MtkProtocolFailureKind.Unspecified"/>。</para></param>
public sealed class MtkProtocolException(string message, uint? status = null, Exception? inner = null,
    MtkProtocolFailureKind failureKind = MtkProtocolFailureKind.Unspecified)
    : IOException(message, inner)
{
    /// <summary>Gets the original target status, when the failure was a target rejection.
    /// <para>获取原始目标状态码；失败来自目标拒绝时有值。</para></summary>
    /// <value>The raw status in host byte order, or <see langword="null"/> when no status was reported.
    /// <para>主机字节序的原始状态码；未上报状态时为 <see langword="null"/>。</para></value>
    public uint? Status { get; } = status;

    /// <summary>Gets the catalogued name for <see cref="Status"/>, or null when the value is not catalogued.
    /// <para>获取 <see cref="Status"/> 的已编目名称；取值未被编目时为 null。</para></summary>
    /// <value>A localization-neutral name such as <c>SECCFG invalid</c>, or <see langword="null"/>.
    /// <para>与本地化无关的名称（如 <c>SECCFG invalid</c>），或 <see langword="null"/>。</para></value>
    public string? StatusDescription => Status is { } value ? MtkSecStatusCode.TryDescribe(value) : null;

    /// <summary>Gets the recognised failure classification, or <see cref="MtkProtocolFailureKind.Unspecified"/> when none applies.
    /// <para>获取已识别的失败分类；不适用时为 <see cref="MtkProtocolFailureKind.Unspecified"/>。</para></summary>
    /// <value>The stable classification that callers may branch on. <para>调用方可据以分支的稳定分类。</para></value>
    public MtkProtocolFailureKind FailureKind { get; } = failureKind;

    /// <summary>
    /// Builds a rejection message that names the status when the catalog has an entry for it.
    /// <para>在目录中存在对应条目时为拒绝消息附上状态名称。</para>
    /// </summary>
    /// <param name="operation">The neutral operation name. <para>与本地化无关的操作名。</para></param>
    /// <param name="status">The raw target status. <para>目标原始状态码。</para></param>
    /// <returns>A message ending with the raw status and, when known, its name.
    /// <para>以原始状态码结尾、并在已知时附上名称的消息。</para></returns>
    public static string DescribeRejection(string operation, uint status) =>
        $"The target rejected {operation} (status {MtkSecStatusCode.Describe(status)}).";
}