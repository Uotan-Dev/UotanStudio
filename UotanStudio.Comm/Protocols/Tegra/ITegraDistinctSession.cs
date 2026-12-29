namespace UotanStudio.Comm.Protocols.Tegra;

internal interface ITegraDistinctSession
{
    /// <summary>
    /// Gets the identity of this wire session; the RCM and nv3p sessions return different values.
    /// <para>获取本线上会话的身份；RCM 与 nv3p 会话返回不同值。</para>
    /// </summary>
    string SessionIdentity { get; }
}