using UotanStudio.Comm.Contracts;

namespace UotanStudio.Comm.Devices.BringUp;

/// <summary>
/// Resolves the bring-up policy that owns a protocol token, so callers ask a protocol what it can do instead of
/// consulting a hard-coded vendor table.
/// <para>按协议标记解析所属的拉起策略，使调用方向协议询问它能做什么，而不是查阅写死的厂商表。</para>
/// </summary>
public interface IDeviceBringUpPolicyRegistry
{
    /// <summary>Every registered policy. <para>全部已注册的策略。</para></summary>
    /// <value>The registered policies in registration order; never <see langword="null"/>.
    /// <para>按注册顺序排列的策略；从不为 <see langword="null"/>。</para></value>
    IReadOnlyList<IDeviceBringUpPolicy> All { get; }

    /// <summary>Finds the policy that owns one token. <para>查找某个标记所属的策略。</para></summary>
    /// <param name="protocolToken">Protocol token to match, compared case-insensitively; may be
    /// <see langword="null"/> when discovery classified nothing.
    /// <para>要匹配的协议标记，按大小写不敏感比较；发现源未做出分类时可以为 <see langword="null"/>。</para></param>
    /// <returns>The matching policy, or <see langword="null"/> when no protocol claims the token.
    /// <para>匹配的策略；没有任何协议声明该标记时为 <see langword="null"/>。</para></returns>
    IDeviceBringUpPolicy? Find(string? protocolToken);

    /// <summary>
    /// Finds the policy that owns one validated protocol identity.
    /// <para>查找某个已验证协议身份所属的策略。</para>
    /// </summary>
    /// <param name="protocol">The validated identity to match. <para>要匹配的已验证协议身份。</para></param>
    /// <returns>The matching policy, or <see langword="null"/> when no policy claims the identity.
    /// <para>匹配的策略；没有任何协议声明该身份时为 <see langword="null"/>。</para></returns>
    /// <remarks>
    /// The default projection goes through <see cref="Find(string?)"/> so the string and identity queries share one
    /// lookup; a <see langword="null"/> identity is deliberately unclassified and fails closed.
    /// <para>默认投影经 <see cref="Find(string?)"/> 完成，使字符串查询与身份查询共用一次查找；
    /// <see langword="null"/> 身份表示未分类，因此 fail-closed。</para>
    /// </remarks>
    IDeviceBringUpPolicy? Find(ProtocolId? protocol) => protocol is { } id ? Find(id.Value) : null;

    /// <summary>
    /// Reports whether the protocol owning a token accepts a serial transport shape.
    /// <para>报告某个标记所属的协议是否接受串口传输形态。</para>
    /// </summary>
    /// <param name="protocolToken">Protocol token to match, compared case-insensitively.
    /// <para>要匹配的协议标记，按大小写不敏感比较。</para></param>
    /// <returns><see langword="true"/> only when a registered policy for that token accepts a serial transport;
    /// an unknown or unclassified token answers <see langword="false"/>.
    /// <para>仅当该标记有已注册策略且接受串口传输时为 <see langword="true"/>；未知或未分类的标记返回
    /// <see langword="false"/>。</para></returns>
    bool SupportsSerialTransport(string? protocolToken);

    /// <summary>
    /// Reports whether the protocol owning a validated identity accepts a serial transport shape.
    /// <para>报告某个已验证身份所属的协议是否接受串口传输形态。</para>
    /// </summary>
    /// <param name="protocol">The validated identity to match. <para>要匹配的已验证协议身份。</para></param>
    /// <returns><see langword="true"/> only when a registered policy for that identity accepts a serial transport.
    /// <para>仅当该身份有已注册策略且接受串口传输时为 <see langword="true"/>。</para></returns>
    bool SupportsSerialTransport(ProtocolId? protocol) => Find(protocol) is { SupportsSerialTransport: true };
}