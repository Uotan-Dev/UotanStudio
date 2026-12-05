namespace UotanStudio.Comm.Protocols.Tegra;

/// <summary>
/// Internal marker for the two wire sessions a Tegra download crosses: the boot-ROM RCM session and the
/// post-miniloader nv3p session are distinct endpoints and must never be mistaken for one session.
/// <para>Tegra 下载跨越的两条线上会话的内部标记：boot ROM 的 RCM 会话与 miniloader 之后的 nv3p 会话是不同的端点，
/// 绝不能被当作同一个会话。</para>
/// </summary>
internal interface ITegraDistinctSession
{
    /// <summary>
    /// Gets the identity of this wire session; the RCM and nv3p sessions return different values.
    /// <para>获取本线上会话的身份；RCM 与 nv3p 会话返回不同值。</para>
    /// </summary>
    string SessionIdentity { get; }
}