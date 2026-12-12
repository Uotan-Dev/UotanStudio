namespace UotanStudio.UiAbstractions;

/// <summary>
/// The overlay layer a <see cref="PresentKind"/> occupies in a single-window host.
/// <para><see cref="PresentKind"/> 在单窗口宿主中所占据的叠加层。</para>
/// </summary>
public enum PresentLayer
{
    /// <summary>
    /// The innermost layer for lightweight surfaces (sheets).
    /// <para>最内层，用于轻量表面（Sheet）。</para>
    /// </summary>
    Sheet = 1,

    /// <summary>
    /// The middle layer for cards and non-modal child surfaces.
    /// <para>中间层，用于卡片与非模态子表面。</para>
    /// </summary>
    Card = 2,

    /// <summary>
    /// The outermost layer for full-screen pages.
    /// <para>最外层，用于全屏页面。</para>
    /// </summary>
    Page = 3
}

/// <summary>
/// Interpretation helpers that give each <see cref="PresentKind"/> its stacking layer and its
/// background-blocking behaviour, so every host agrees on the same semantics.
/// <para>为每种 <see cref="PresentKind"/> 给出叠加层与背景阻断行为的解释辅助方法，
/// 使所有宿主对同一语义达成一致。</para>
/// </summary>
public static class PresentKindExtensions
{
    /// <summary>
    /// Gets the overlay layer this kind occupies in a single-window host.
    /// <para>获取该呈现类型在单窗口宿主中所占据的叠加层。</para>
    /// </summary>
    /// <param name="kind">The presentation kind to map. <para>要映射的呈现类型。</para></param>
    /// <returns>The layer the kind stacks in. <para>该类型所在的叠加层。</para></returns>
    public static PresentLayer ToLayer(this PresentKind kind) => kind switch
    {
        PresentKind.Sheet => PresentLayer.Sheet,
        PresentKind.ModalCard => PresentLayer.Card,
        PresentKind.ChildWindow => PresentLayer.Card,
        PresentKind.Tool => PresentLayer.Card,
        PresentKind.Page => PresentLayer.Page,
        _ => PresentLayer.Card
    };

    /// <summary>
    /// Reports whether a surface of this kind prevents the user from interacting with whatever lies
    /// underneath it.
    /// <para>报告该类型的表面是否阻止用户与下方内容交互。</para>
    /// </summary>
    /// <param name="kind">The presentation kind to inspect. <para>要检查的呈现类型。</para></param>
    /// <returns>
    /// <see langword="true"/> for sheets, modal cards and pages; <see langword="false"/> for tool
    /// surfaces and child windows, which leave the workspace interactive.
    /// <para>Sheet、模态卡片与页面返回 <see langword="true"/>；工具表面与子窗返回
    /// <see langword="false"/>，它们保持工作区可交互。</para>
    /// </returns>
    public static bool BlocksBackground(this PresentKind kind) => kind switch
    {
        PresentKind.Sheet => true,
        PresentKind.ModalCard => true,
        PresentKind.Page => true,
        PresentKind.ChildWindow => false,
        PresentKind.Tool => false,
        _ => false
    };

    /// <summary>
    /// Reports whether a surface of this kind covers the entire host client area rather than a
    /// bounded region.
    /// <para>报告该类型的表面是否覆盖宿主整个客户区，而不是有限区域。</para>
    /// </summary>
    /// <param name="kind">The presentation kind to inspect. <para>要检查的呈现类型。</para></param>
    /// <returns><see langword="true"/> only for <see cref="PresentKind.Page"/>.<para>仅 <see cref="PresentKind.Page"/> 返回 <see langword="true"/>。</para></returns>
    public static bool IsFullScreen(this PresentKind kind) => kind == PresentKind.Page;
}