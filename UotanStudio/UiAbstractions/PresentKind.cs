namespace UotanStudio.UiAbstractions;

/// <summary>
/// Describes how a presentable surface is offered to the user, independent of whether the host
/// can open real windows.
/// <para>描述一个可呈现表面以何种方式提供给用户，与宿主能否打开真实窗口无关。</para>
/// </summary>
/// <remarks>
/// The kind is a <em>presentation intent</em>, not a layout instruction: a desktop host maps every
/// kind onto its native windows, while a single-window host (mobile) maps each kind onto a layer of
/// the in-process overlay stack. Consumers therefore choose a kind once and never branch on platform.
/// <para>该类型表达的是一种<em>呈现意图</em>，而不是布局指令：桌面宿主把每种类型映射到原生窗口，
/// 单窗口宿主（移动端）则把每种类型映射到进程内叠加栈的某一层。因此调用方只需选择一次呈现类型，
/// 无需针对平台分支。</para>
/// </remarks>
public enum PresentKind
{
    /// <summary>
    /// A reusable floating tool surface (log window, key manager, ...). Hangs above the workspace,
    /// keeps the background visible and interactive, and is never full screen.
    /// <para>可复用的浮动工具表面（日志窗口、密钥库等）。悬浮在工作区之上，背景保持可见且可交互，
    /// 从不占满全屏。</para>
    /// </summary>
    Tool,

    /// <summary>
    /// A full-screen navigable surface that replaces the workspace and can be returned from.
    /// Covers the whole window, blocks the background, and is the outermost layer so it can be closed
    /// with the platform back gesture.
    /// <para>占据整屏、可返回的可导航表面，会替换工作区内容。铺满整个窗口、阻断背景输入，并且位于最外层，
    /// 因此可以用平台返回手势关闭。</para>
    /// </summary>
    Page,

    /// <summary>
    /// A transactional card that completes a task and yields a result (confirmations, forms).
    /// Centered, blocks the background, and dismisses through its own result callback rather than by
    /// navigating back.
    /// <para>完成一项任务并返回结果的事务型卡片（确认框、表单）。居中显示、阻断背景输入，并通过自身的
    /// 结果回调关闭，而不是靠返回导航。</para>
    /// </summary>
    ModalCard,

    /// <summary>
    /// A lightweight edge-anchored surface raised from the bottom for short-lived prompts, pickers and
    /// transient notices. Blocks the background but keeps it visible, and is the innermost layer.
    /// <para>从底部升起的轻量边缘表面，用于短暂提示、选择器与临时通知。阻断背景输入但保持背景可见，
    /// 位于最内层。</para>
    /// </summary>
    Sheet,

    /// <summary>
    /// A non-modal child surface docked inside the workspace (a floating document window).
    /// Does not block the background: the workspace stays interactive while the child is open.
    /// <para>停靠在工作区内的非模态子表面（浮动文档窗口）。不阻断背景：子窗打开期间工作区仍可交互。</para>
    /// </summary>
    ChildWindow
}