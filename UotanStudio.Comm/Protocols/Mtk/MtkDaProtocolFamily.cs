namespace UotanStudio.Comm.Protocols.Mtk;

internal enum MtkDaProtocolFamily
{
    /// <summary>A boot stage or terminal state not owned by a DA family.
    /// <para>不属于任何下载代理族的启动阶段或终止状态。</para></summary>
    Common,

    /// <summary>The Legacy DA family.
    /// <para>Legacy 下载代理族。</para></summary>
    Legacy,

    /// <summary>The XFlash DA family.
    /// <para>XFlash 下载代理族。</para></summary>
    XFlash,

    /// <summary>The XML DA family.
    /// <para>XML 下载代理族。</para></summary>
    Xml
}

internal static class MtkDaProtocolFamilyExtensions
{
    /// <summary>
    /// Returns the DA family that owns <paramref name="state"/>.
    /// <para>返回拥有 <paramref name="state"/> 的下载代理族。</para>
    /// </summary>
    /// <param name="state">The session state to classify.<para>待分类的会话状态。</para></param>
    /// <returns>The owning family, or <see cref="MtkDaProtocolFamily.Common"/> for a shared or terminal state.
    /// <para>所属的族；共享状态或终止状态返回 <see cref="MtkDaProtocolFamily.Common"/>。</para></returns>
    internal static MtkDaProtocolFamily FamilyOf(this MtkSessionState state) => state switch
    {
        MtkSessionState.LegacyStageOneReady or MtkSessionState.LegacyRuntimeReady
            or MtkSessionState.LegacyStorageReady or MtkSessionState.LegacyShutdownAcknowledged
            or MtkSessionState.LegacyIoTStorageReady
            => MtkDaProtocolFamily.Legacy,

        MtkSessionState.XFlashStageOneReady or MtkSessionState.XFlashStageTwoStarted
            or MtkSessionState.XFlashStorageReady or MtkSessionState.XFlashShutdownAcknowledged
            => MtkDaProtocolFamily.XFlash,

        MtkSessionState.XmlControlReady or MtkSessionState.XmlRuntimeConfigured
            or MtkSessionState.XmlHardwareInitialized or MtkSessionState.XmlStageTwoStarted
            or MtkSessionState.XmlStageTwoHardwareInitialized or MtkSessionState.XmlStorageGeometryKnown
            or MtkSessionState.XmlRebootAcknowledged
            => MtkDaProtocolFamily.Xml,

        _ => MtkDaProtocolFamily.Common
    };

    /// <summary>
    /// Reports whether <paramref name="state"/> belongs to the given family.
    /// <para>报告 <paramref name="state"/> 是否属于指定族。</para>
    /// </summary>
    /// <param name="state">The session state to classify.<para>待分类的会话状态。</para></param>
    /// <param name="family">The family to compare against.<para>要比较的族。</para></param>
    /// <returns><see langword="true"/> when the state belongs to <paramref name="family"/>.
    /// <para>状态属于 <paramref name="family"/> 时为 <see langword="true"/>。</para></returns>
    internal static bool IsFamily(this MtkSessionState state, MtkDaProtocolFamily family)
        => state.FamilyOf() == family;

    /// <summary>Reports whether <paramref name="state"/> is a Legacy DA state.
    /// <para>报告 <paramref name="state"/> 是否为 Legacy 下载代理状态。</para></summary>
    /// <param name="state">The session state to classify.<para>待分类的会话状态。</para></param>
    /// <returns><see langword="true"/> for a Legacy family state.
    /// <para>属于 Legacy 族时为 <see langword="true"/>。</para></returns>
    internal static bool IsLegacyState(this MtkSessionState state)
        => state.IsFamily(MtkDaProtocolFamily.Legacy);

    /// <summary>Reports whether <paramref name="state"/> is an XFlash DA state.
    /// <para>报告 <paramref name="state"/> 是否为 XFlash 下载代理状态。</para></summary>
    /// <param name="state">The session state to classify.<para>待分类的会话状态。</para></param>
    /// <returns><see langword="true"/> for an XFlash family state.
    /// <para>属于 XFlash 族时为 <see langword="true"/>。</para></returns>
    internal static bool IsXFlashState(this MtkSessionState state)
        => state.IsFamily(MtkDaProtocolFamily.XFlash);

    /// <summary>Reports whether <paramref name="state"/> is an XML DA state.
    /// <para>报告 <paramref name="state"/> 是否为 XML 下载代理状态。</para></summary>
    /// <param name="state">The session state to classify.<para>待分类的会话状态。</para></param>
    /// <returns><see langword="true"/> for an XML family state.
    /// <para>属于 XML 族时为 <see langword="true"/>。</para></returns>
    internal static bool IsXmlState(this MtkSessionState state)
        => state.IsFamily(MtkDaProtocolFamily.Xml);

    /// <summary>
    /// Builds a diagnostic message naming the expected and actual families for an invalid transition.
    /// <para>为非法迁移构建一条同时指出期望族与实际族的诊断消息。</para>
    /// </summary>
    /// <param name="expected">The state the operation required.<para>操作要求的状态。</para></param>
    /// <param name="actual">The state the session was in.<para>会话所处的实际状态。</para></param>
    /// <returns>A localization-neutral diagnostic string.
    /// <para>与本地化无关的诊断文本。</para></returns>
    internal static string DescribeTransitionMismatch(MtkSessionState expected, MtkSessionState actual)
        => $"MTK operation requires state {expected} ({expected.FamilyOf()} family); current state is {actual} ({actual.FamilyOf()} family).";
}