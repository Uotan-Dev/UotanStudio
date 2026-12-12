using UotanStudio.UiAbstractions;

namespace UotanStudio.Views.Shell;

/// <summary>
/// Presents every shell surface inside one layer host, so a single-window host never creates a second top level.
/// <para>把全部 Shell 表面呈现在同一个层宿主内，使单窗口宿主永不创建第二个顶层。</para>
/// </summary>
/// <remarks>
/// Tool and child surfaces become draggable cards on the child canvas while the working area behind them stays
/// visible and interactive. Cards and sheets raise the veil and settle their awaiting caller through a completion
/// source, so <see cref="PresentModalAsync{TResult}"/> never re-enters the UI message loop. A full page replaces
/// the working area without a veil, because it already covers everything it could block. Every member must run on
/// the UI thread; the presenter holds no synchronization of its own.
/// <para>工具与子窗表面成为子画布上的可拖拽卡片，其后方工作区保持可见且可交互。卡片与面板会升起遮罩，并通过完成源
/// 结算等待中的调用方，因此 <see cref="PresentModalAsync{TResult}"/> 绝不重入 UI 消息循环。整页表面替换工作区而不
/// 升起遮罩，因为它本就覆盖了它可能阻断的一切。所有成员必须在 UI 线程上运行；呈现器自身不持有同步。</para>
/// </remarks>
public sealed class MdiShellPresenter : IShellPresenter
{
    private const double CascadeStep = 28;
    private const double CascadeOrigin = 24;
    private const int CascadeWrap = 8;

    private readonly MdiLayerHost _host;
    private readonly ModalStack<IPresentable> _stack = new();
    private readonly Dictionary<IPresentable, Slot> _slots = new(ReferenceEqualityComparer.Instance);
    private int _cascade;

    /// <summary>
    /// Initializes the presenter over <paramref name="host"/>.
    /// <para>在 <paramref name="host"/> 之上初始化呈现器。</para>
    /// </summary>
    /// <param name="host">The layer host that renders the surfaces. <para>渲染各表面的层宿主。</para></param>
    /// <exception cref="ArgumentNullException">Thrown when <paramref name="host"/> is null.
    /// <para><paramref name="host"/> 为 null 时抛出。</para></exception>
    public MdiShellPresenter(MdiLayerHost host)
    {
        ArgumentNullException.ThrowIfNull(host);
        _host = host;
    }

    /// <inheritdoc />
    public bool IsSingleWindow => true;

    /// <summary>
    /// Gets the layer host the presenter drives.
    /// <para>获取呈现器驱动的层宿主。</para>
    /// </summary>
    public MdiLayerHost Host => _host;

    /// <summary>
    /// Gets whether a surface of this kind dims and blocks the content behind it.
    /// <para>获取该类表面是否使其后方内容变暗并被阻断。</para>
    /// </summary>
    /// <param name="kind">The kind to inspect. <para>要检查的类型。</para></param>
    /// <returns><see langword="true"/> for cards and sheets. <para>卡片与面板返回 <see langword="true"/>。</para></returns>
    public static bool RaisesVeil(PresentKind kind) => kind is PresentKind.ModalCard or PresentKind.Sheet;

    /// <inheritdoc />
    public void Present(IPresentable presentable, PresentKind kind)
    {
        ArgumentNullException.ThrowIfNull(presentable);
        if (_slots.TryGetValue(presentable, out var existing))
        {
            Activate(presentable);
            return;
        }

        Show(presentable, kind, new Slot(presentable, kind));
    }

    /// <inheritdoc />
    public Task<TResult> PresentModalAsync<TResult>(IPresentable presentable, PresentKind kind)
    {
        ArgumentNullException.ThrowIfNull(presentable);
        if (_slots.TryGetValue(presentable, out var existing))
        {
            Activate(presentable);
            return AwaitAsync<TResult>(existing);
        }

        var slot = new Slot(presentable, kind)
        {
            Completion = new TaskCompletionSource<object?>(TaskCreationOptions.RunContinuationsAsynchronously),
        };
        Show(presentable, kind, slot);
        return AwaitAsync<TResult>(slot);
    }

    /// <inheritdoc />
    public void Activate(IPresentable presentable)
    {
        ArgumentNullException.ThrowIfNull(presentable);
        if (!_slots.TryGetValue(presentable, out var slot))
        {
            return;
        }

        if (slot.Child is { } child && _host.ChildLayer.Children.Contains(child))
        {
            _host.ChildLayer.Children.Remove(child);
            _host.ChildLayer.Children.Add(child);
        }

        _stack.Activate(presentable);
        Refresh();
    }

    /// <inheritdoc />
    public bool Close(IPresentable presentable, object? result)
    {
        ArgumentNullException.ThrowIfNull(presentable);
        if (!_slots.Remove(presentable, out var slot))
        {
            return false;
        }

        if (slot.Child is { } child)
        {
            _host.ChildLayer.Children.Remove(child);
        }

        _stack.Remove(presentable, out _);
        presentable.OnClosed(result);
        slot.Completion?.TrySetResult(result);
        Refresh();
        return true;
    }

    /// <summary>
    /// Reports whether <paramref name="presentable"/> is currently presented.
    /// <para>报告 <paramref name="presentable"/> 当前是否已呈现。</para>
    /// </summary>
    /// <param name="presentable">The surface to test. <para>要测试的表面。</para></param>
    /// <returns><see langword="true"/> when it is presented. <para>已呈现时返回 <see langword="true"/>。</para></returns>
    public bool IsPresented(IPresentable presentable) => presentable is not null && _slots.ContainsKey(presentable);

    private void Show(IPresentable presentable, PresentKind kind, Slot slot)
    {
        _slots[presentable] = slot;
        _stack.Push(presentable, kind);

        if (kind is PresentKind.Tool or PresentKind.ChildWindow)
        {
            var child = new MdiChildWindow(presentable);
            child.CloseRequested += (_, _) => Close(presentable, null);
            slot.Child = child;
            _host.ChildLayer.Children.Add(child);
            PlaceCascaded(child);
        }

        Refresh();
    }

    private static async Task<TResult> AwaitAsync<TResult>(Slot slot)
    {
        var settled = slot.Completion is { } completion
            ? await completion.Task.ConfigureAwait(true)
            : null;
        return settled is TResult typed ? typed : default!;
    }

    private void PlaceCascaded(MdiChildWindow child)
    {
        var step = _cascade % CascadeWrap;
        _cascade++;
        child.PlaceAt(CascadeOrigin + (step * CascadeStep), CascadeOrigin + (step * CascadeStep));
    }

    private void Refresh()
    {
        if (_stack.CurrentTop is not { } top)
        {
            _host.SetVeil(false);
            _host.ClearOverlay();
            _host.ShowPage(null);
            return;
        }

        _host.SetVeil(RaisesVeil(top.Kind));

        switch (top.Kind)
        {
            case PresentKind.ModalCard:
                _host.ShowPage(null);
                _host.ShowCard(top.Item.Content);
                break;
            case PresentKind.Sheet:
                _host.ShowPage(null);
                _host.ShowSheet(top.Item.Content);
                break;
            case PresentKind.Page:
                _host.ClearOverlay();
                _host.ShowPage(top.Item.Content);
                break;
            default:
                _host.ClearOverlay();
                _host.ShowPage(null);
                break;
        }
    }

    private sealed class Slot(IPresentable presentable, PresentKind kind)
    {
        public IPresentable Presentable { get; } = presentable;

        public PresentKind Kind { get; } = kind;

        public MdiChildWindow? Child { get; set; }

        public TaskCompletionSource<object?>? Completion { get; set; }
    }
}