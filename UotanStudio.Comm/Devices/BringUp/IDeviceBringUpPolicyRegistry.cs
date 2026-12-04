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
}