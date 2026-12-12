using Avalonia.Controls;

namespace UotanStudio.Services.Ui;

/// <summary>
/// Describes where a presented surface settles relative to the host that owns it.
/// <para>描述被呈现的表面相对其宿主落位的位置。</para>
/// </summary>
/// <remarks>
/// The value is consumed by in-process overlays only. A desktop overlay opens a native modal window and
/// leaves placement to that window's own startup location, so it treats every value the same way.
/// <para>该值只由进程内叠加层消费。桌面叠加层打开原生模态窗口并把落位交给窗口自身的启动位置，因此对每个值
/// 都按同一方式处理。</para>
/// </remarks>
public enum ModalOverlayAlignment
{
    /// <summary>
    /// Centered inside the host's content area, which is also how a desktop dialog is placed when it is
    /// parented to its owner.
    /// <para>在宿主的内容区域内居中；桌面对话框挂到所有者窗口时也按这种方式落位。</para>
    /// </summary>
    Centered,

    /// <summary>
    /// Anchored to the bottom edge of the host, used for sheets and transient pickers.
    /// <para>锚定在宿主的下边缘，用于底部面板与临时选择器。</para>
    /// </summary>
    Bottom,

    /// <summary>
    /// Placed next to the owner anchor point so the surface stays visually attached to the control that
    /// raised it.
    /// <para>放在所有者锚点附近，使表面与唤起它的控件保持视觉关联。</para>
    /// </summary>
    FollowOwner
}

/// <summary>
/// Describes how one surface is presented by an <see cref="IModalOverlay"/>.
/// <para>描述 <see cref="IModalOverlay"/> 如何呈现一个表面。</para>
/// </summary>
/// <remarks>
/// The scrim and alignment members describe an in-process overlay, which composes the surface inside the
/// host's own visual tree. A desktop overlay has no scrim and no free placement: it opens a native modal
/// window whose own properties (owner, startup location, sizing) decide the presentation, so those members
/// are advisory there. Every member is read once, when the surface is presented.
/// <para>遮罩与对齐成员描述的是进程内叠加层，它在宿主自身的可视树中合成表面。桌面叠加层没有遮罩也没有自由落位：
/// 它打开原生模态窗口，由窗口自身的属性（所有者、启动位置、尺寸）决定呈现方式，因此这些成员在桌面上只是提示。
/// 所有成员只在呈现表面的那一刻读取一次。</para>
/// </remarks>
public sealed record ModalOverlayOptions
{
    /// <summary>
    /// Gets the window the surface is parented to.
    /// <para>获取表面的所有者窗口。</para>
    /// </summary>
    /// <value>
    /// The owner window, or <see langword="null"/> when the host has none. A desktop overlay cannot show a
    /// modal surface without an owner and degrades instead of throwing; an in-process overlay ignores the
    /// value because it composes the surface inside the host's own visual tree.
    /// <para>所有者窗口；宿主没有时为 <see langword="null"/>。桌面叠加层没有所有者时无法显示模态表面，
    /// 会降级而不是抛出异常；进程内叠加层忽略该值，因为它在宿主自身的可视树内合成表面。</para>
    /// </value>
    public Window? Owner { get; init; }

    /// <summary>
    /// Gets the title used when the surface has no native window of its own.
    /// <para>获取表面没有自身原生窗口时使用的标题。</para>
    /// </summary>
    /// <value>
    /// The title text, or <see langword="null"/> when the caller presents a window that already carries one.
    /// <para>标题文本；调用方呈现的是已自带标题的窗口时为 <see langword="null"/>。</para>
    /// </value>
    public string? Title { get; init; }

    /// <summary>
    /// Gets a value indicating whether the surface is modal, that is whether the host behind it is blocked
    /// until the surface closes.
    /// <para>获取一个值，指示该表面是否为模态，即在表面关闭前其后方宿主被阻断。</para>
    /// </summary>
    /// <value>
    /// <see langword="true"/> for dialogs, cards and sheets; <see langword="false"/> for a non-modal child
    /// surface that has to stay usable next to the workspace. The default is <see langword="true"/>.
    /// <para>对话框、卡片与底部面板为 <see langword="true"/>；需要与工作区并存的非模态子表面为
    /// <see langword="false"/>。默认为 <see langword="true"/>。</para>
    /// </value>
    public bool Modal { get; init; } = true;

    /// <summary>
    /// Gets a value indicating whether an in-process overlay dims the host behind the surface.
    /// <para>获取一个值，指示进程内叠加层是否把表面后方的宿主变暗。</para>
    /// </summary>
    /// <value>
    /// <see langword="true"/> to raise a scrim; ignored by the desktop overlay. The default is
    /// <see langword="true"/>.
    /// <para>为 <see langword="true"/> 时升起遮罩；桌面叠加层忽略该值。默认为 <see langword="true"/>。</para>
    /// </value>
    public bool HasScrim { get; init; } = true;

    /// <summary>
    /// Gets the opacity of the scrim raised by an in-process overlay.
    /// <para>获取进程内叠加层所升遮罩的不透明度。</para>
    /// </summary>
    /// <value>
    /// The scrim opacity in the range 0 to 1; ignored by the desktop overlay. The default is 0.45.
    /// <para>遮罩不透明度，取值 0 到 1；桌面叠加层忽略该值。默认为 0.45。</para>
    /// </value>
    public double ScrimOpacity { get; init; } = 0.45;

    /// <summary>
    /// Gets a value indicating whether a tap on the scrim closes the surface.
    /// <para>获取一个值，指示点击遮罩是否关闭该表面。</para>
    /// </summary>
    /// <value>
    /// <see langword="true"/> to close on a scrim tap; ignored by the desktop overlay, which follows the
    /// window's own close affordances. The default is <see langword="false"/>.
    /// <para>为 <see langword="true"/> 时点击遮罩即关闭；桌面叠加层忽略该值，按窗口自身的关闭入口处理。
    /// 默认为 <see langword="false"/>。</para>
    /// </value>
    public bool DismissOnScrimTap { get; init; }

    /// <summary>
    /// Gets where an in-process overlay settles the surface.
    /// <para>获取进程内叠加层放置该表面的位置。</para>
    /// </summary>
    /// <value>
    /// One of the <see cref="ModalOverlayAlignment"/> values; ignored by the desktop overlay. The default is
    /// <see cref="ModalOverlayAlignment.Centered"/>.
    /// <para><see cref="ModalOverlayAlignment"/> 的某个值；桌面叠加层忽略该值。默认为
    /// <see cref="ModalOverlayAlignment.Centered"/>。</para>
    /// </value>
    public ModalOverlayAlignment Alignment { get; init; } = ModalOverlayAlignment.Centered;
}

/// <summary>
/// Presents a transactional surface and completes with the result it is closed with, without re-entering
/// the UI message loop from the caller's point of view.
/// <para>呈现事务型表面，并在其关闭时以关闭结果完成；从调用方视角看不会重入 UI 消息循环。</para>
/// </summary>
/// <remarks>
/// The overlay is the single entry point for surfaces that used to call <c>ShowDialog</c> directly. A
/// desktop implementation keeps opening native modal windows, so the observable desktop behaviour is
/// unchanged; a single-window host can compose the same surface inside its own visual tree instead. No
/// member throws because the host cannot present a surface: when no owner window exists on a desktop host,
/// or no composed layer exists on a single-view host, the returned task completes with
/// <see langword="default"/> for its result type. Every member is called on the UI thread only.
/// <para>叠加层是原先直接调用 <c>ShowDialog</c> 的表面的唯一入口。桌面实现仍打开原生模态窗口，因此桌面可观察
/// 行为不变；单窗口宿主则可以在自身可视树内合成同一个表面。任何成员都不会因为宿主无法呈现表面而抛出异常：
/// 当桌面宿主没有所有者窗口、或单视图宿主没有合成层时，返回的任务以其结果类型的 <see langword="default"/>
/// 完成。所有成员只在 UI 线程上调用。</para>
/// </remarks>
public interface IModalOverlay
{
    /// <summary>
    /// Gets a value indicating whether a modal surface is currently presented.
    /// <para>获取一个值，指示当前是否有模态表面正在呈现。</para>
    /// </summary>
    /// <value>
    /// <see langword="true"/> while at least one modal surface is open.
    /// <para>至少有一个模态表面处于打开状态时为 <see langword="true"/>。</para>
    /// </value>
    bool IsOpen { get; }

    /// <summary>
    /// Presents <paramref name="content"/> and returns a task that completes when the surface is closed.
    /// <para>呈现 <paramref name="content"/>，并返回在表面关闭时完成的任务。</para>
    /// </summary>
    /// <typeparam name="TResult">
    /// The result type the surface completes with.
    /// <para>表面完成时的结果类型。</para>
    /// </typeparam>
    /// <param name="content">
    /// The surface root: either a window the caller already configured, which the desktop overlay shows as
    /// is, or a control the overlay hosts in a surface of its own.
    /// <para>表面根：或为调用方已配置好的窗口（桌面叠加层原样显示），或为叠加层自行承载的控件。</para>
    /// </param>
    /// <param name="options">
    /// How the surface is presented; never <see langword="null"/>.
    /// <para>表面的呈现方式；不得为 <see langword="null"/>。</para>
    /// </param>
    /// <returns>
    /// A task completing with the result the surface was closed with, or <see langword="default"/> for
    /// <typeparamref name="TResult"/> when the host could not present it.
    /// <para>以表面关闭时的结果完成的任务；宿主无法呈现该表面时以 <typeparamref name="TResult"/> 的
    /// <see langword="default"/> 完成。</para>
    /// </returns>
    /// <exception cref="ArgumentNullException">
    /// Thrown when <paramref name="content"/> or <paramref name="options"/> is <see langword="null"/>.
    /// <para><paramref name="content"/> 或 <paramref name="options"/> 为 <see langword="null"/> 时抛出。</para>
    /// </exception>
    Task<TResult> ShowAsync<TResult>(Control content, ModalOverlayOptions options);

    /// <summary>
    /// Closes the most recently presented modal surface, delivering the given result to its awaiting caller.
    /// <para>关闭最近呈现的模态表面，并把给定结果交给正在等待的调用方。</para>
    /// </summary>
    /// <param name="result">
    /// The result the surface closes with, which must be assignable to the <c>TResult</c> the surface was
    /// shown with, or <see langword="null"/> to close it without a result.
    /// <para>表面关闭时的结果，必须可赋给呈现该表面时使用的 <c>TResult</c>；为 <see langword="null"/> 时
    /// 不带结果关闭。</para>
    /// </param>
    /// <remarks>
    /// Does nothing when no modal surface is presented or when the topmost one cannot be closed yet, so a
    /// caller may invoke it defensively from an async continuation.
    /// <para>没有模态表面正在呈现、或最上层表面当前不可关闭时不做任何事，因此调用方可以在异步续体中防御性地
    /// 调用它。</para>
    /// </remarks>
    void Close(object? result);
}