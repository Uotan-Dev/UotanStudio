using Dock.Avalonia.Controls;
using Dock.Model.Controls;
using Dock.Model.Core;
using Dock.Model.Mvvm;
using Dock.Model.Mvvm.Controls;
using UotanStudio.Services;
using UotanStudio.UiAbstractions;
using UotanStudio.Views.Controls;
using UotanStudio.Views.Shell;

namespace UotanStudio.Views.Nodes;

/// <summary>
/// Dock layout factory for the node editor, creating a layout with toolbox, canvas, properties panel, and execution log.
/// <para>节点编辑器的 Dock 布局工厂，创建包含工具箱、画布、属性面板和执行日志的布局。</para>
/// </summary>
public class NodeDockFactory : Factory, IDockReturnFactory
{
    private IRootDock? _mainRoot;
    /// <summary>
    /// Creates the dock layout for the node editor.
    /// <para>创建节点编辑器的 Dock 布局。</para>
    /// </summary>
    /// <returns>根 Dock 布局。</returns>
    public override IRootDock CreateLayout()
    {
        var nodeToolbox = new Tool
        {
            Id = "NodeToolbox",
            Title = LanguageService.Instance.GetString("Node_Toolbox"),
            CanClose = false
        };

        var nodeProperties = new Tool
        {
            Id = "NodeProperties",
            Title = LanguageService.Instance.GetString("Node_Properties"),
            CanClose = false
        };

        var executionLog = new Tool
        {
            Id = "ExecutionLog",
            Title = LanguageService.Instance.GetString("Node_ExecLog"),
            CanClose = false
        };

        var nodeCanvas = new Document
        {
            Id = "NodeCanvas",
            Title = LanguageService.Instance.GetString("Node_Canvas"),
            CanClose = false
        };

        var documentDock = new DocumentDock
        {
            Id = "NodeCanvasPane",
            Title = LanguageService.Instance.GetString("Node_Canvas"),
            Proportion = double.NaN,
            ActiveDockable = nodeCanvas,
            VisibleDockables = CreateList<IDockable>(nodeCanvas)
        };

        var leftTools = new ToolDock
        {
            Id = "NodeLeftPane",
            Title = LanguageService.Instance.GetString("Dock_NodeLeftPane"),
            Alignment = Alignment.Left,
            Proportion = 0.2,
            ActiveDockable = nodeToolbox,
            VisibleDockables = CreateList<IDockable>(nodeToolbox)
        };

        var rightTools = new ToolDock
        {
            Id = "NodeRightPane",
            Title = LanguageService.Instance.GetString("Dock_NodeRightPane"),
            Alignment = Alignment.Right,
            Proportion = 0.2,
            ActiveDockable = nodeProperties,
            VisibleDockables = CreateList<IDockable>(nodeProperties)
        };

        var bottomTools = new ToolDock
        {
            Id = "NodeBottomPane",
            Title = LanguageService.Instance.GetString("Dock_NodeBottomPane"),
            Alignment = Alignment.Bottom,
            Proportion = 0.25,
            ActiveDockable = executionLog,
            VisibleDockables = CreateList<IDockable>(executionLog)
        };

        var mainLayout = new ProportionalDock
        {
            Orientation = Orientation.Horizontal,
            Proportion = double.NaN,
            VisibleDockables = CreateList<IDockable>(
                leftTools,
                new ProportionalDockSplitter(),
                new ProportionalDock
                {
                    Orientation = Orientation.Vertical,
                    Proportion = 0.6,
                    VisibleDockables = CreateList<IDockable>(
                        documentDock,
                        new ProportionalDockSplitter(),
                        bottomTools
                    )
                },
                new ProportionalDockSplitter(),
                rightTools
            )
        };

        var rootDock = CreateRootDock();
        _mainRoot = rootDock;
        rootDock.IsCollapsable = false;
        rootDock.ActiveDockable = mainLayout;
        rootDock.DefaultDockable = mainLayout;
        rootDock.VisibleDockables = CreateList<IDockable>(mainLayout);

        return rootDock;
    }

    /// <summary>
    /// Initializes the dock layout, registering context locators and host window locators.
    /// <para>初始化 Dock 布局，注册上下文定位器和宿主窗口定位器。</para>
    /// </summary>
    /// <param name="layout">
    /// The layout to initialize.
    /// <para>要初始化的布局。</para>
    /// </param>
    public override void InitLayout(IDockable layout)
    {
        ContextLocator = new Dictionary<string, Func<object?>>
        {
            ["NodeToolbox"] = () => LanguageService.Instance.GetString("Node_Toolbox"),
            ["NodeProperties"] = () => LanguageService.Instance.GetString("Node_Properties"),
            ["ExecutionLog"] = () => LanguageService.Instance.GetString("Node_ExecLog"),
            ["NodeCanvas"] = () => LanguageService.Instance.GetString("Node_Canvas")
        };

        var hostWindow = DockSingleRootStrategy.SelectHostWindowCreator(DockSingleRootStrategy.ResolveMode(), CreateHostWindow);

        HostWindowLocator = new Dictionary<string, Func<IHostWindow?>>
        {
            [nameof(IDockWindow)] = hostWindow,
            ["ManagedHostWindow"] = CreateManagedHostWindow
        };

        DefaultHostWindowLocator = hostWindow;

        base.InitLayout(layout);
    }

    /// <summary>
    /// Creates the native window that hosts a floating dock window.
    /// <para>创建承载浮动停靠窗口的原生窗口。</para>
    /// </summary>
    /// <returns>The host window for a floating layout. <para>浮动布局的宿主窗口。</para></returns>
    /// <remarks>
    /// Always a native window: the single-root mode replaces this creator through
    /// <see cref="DockSingleRootStrategy.SelectHostWindowCreator"/> rather than changing what this method returns, so
    /// desktop behaviour and every <c>override</c> of this method stay exactly as they were.
    /// <para>始终返回原生窗口：单根模式经 <see cref="DockSingleRootStrategy.SelectHostWindowCreator"/> 替换创建器，
    /// 而不是改变本方法的返回值，因此桌面行为与本方法的每个 <c>override</c> 都保持原样。</para>
    /// </remarks>
    protected virtual IHostWindow CreateHostWindow()
    {
        var options = new DockManagerOptions { IsDockingEnabled = true };
        return new DockHostWindow(options);
    }

    /// <inheritdoc/>
    public override void DockAsDocument(IDockable dockable)
    {
        if (dockable is null)
        {
            return;
        }

        if (IsDockablePinned(dockable))
        {
            UnpinDockable(dockable);
        }

        if (dockable.Owner is not IDock sourceDock)
        {
            return;
        }

        var sourceRoot = FindRoot(sourceDock, _ => true);
        var targetRoot = sourceRoot;
        var targetDocumentDock = sourceRoot is not null ? FindInDockTree<IDocumentDock>(sourceRoot) : null;
        if (targetDocumentDock is null && sourceRoot?.Window is { } floatingWindow)
        {
            var mainRoot = ResolveMainRoot(floatingWindow);
            if (mainRoot is not null)
            {
                targetRoot = mainRoot;
                targetDocumentDock = FindInDockTree<IDocumentDock>(mainRoot);
            }
        }

        if (targetDocumentDock is null || ReferenceEquals(sourceDock, targetDocumentDock))
        {
            return;
        }

        MoveDockable(sourceDock, targetDocumentDock, dockable, targetDocumentDock.VisibleDockables?.LastOrDefault());
        SetActiveDockable(dockable);
        if (targetRoot is not null)
        {
            SetFocusedDockable(targetRoot, dockable);
        }

        if (IsFloatingRoot(sourceRoot)
            && sourceRoot?.Window is { } emptiedWindow
            && !HasVisibleLeafDockables(emptiedWindow.Layout))
        {
            var mainRoot = ResolveMainRoot(emptiedWindow);
            CloseWindow(emptiedWindow);
            if (mainRoot?.Windows?.Contains(emptiedWindow) == true)
            {
                RemoveWindow(emptiedWindow);
            }
        }
    }

    /// <inheritdoc/>
    /// <remarks>
    /// In the single-root mode the floating request is downgraded to a dock-into-main-container move, so no native
    /// window is created; the pane returns to the node layout and becomes the active one. The desktop mode keeps the
    /// original <c>base.SplitToWindow</c> path unchanged.
    /// <para>单根模式下，浮动请求降级为停靠回主容器的移动，因此不创建原生窗口；面板回到节点布局并成为活动项。
    /// 桌面模式保持原有 <c>base.SplitToWindow</c> 路径不变。</para>
    /// </remarks>
    public override void SplitToWindow(IDock dock, IDockable dockable, double x, double y, double width, double height, DockWindowOptions? options)
    {
        if (!DockSingleRootStrategy.IsSingleRootRequired())
        {
            base.SplitToWindow(dock, dockable, x, y, width, height, options);
            return;
        }

        if (dockable.Owner is IDock sourceDock)
        {
            DockIntoMainWindow(sourceDock, dockable);
        }
    }

    /// <inheritdoc/>
    /// <remarks>
    /// Floating every dockable of a pane is already a no-op in the single-root mode: the pane is part of the single
    /// window, so there is nothing to tear off. The desktop mode keeps the base implementation unchanged.
    /// <para>在单根模式下，「浮动整块面板的全部停靠项」已是空操作：面板本就属于唯一窗口，没有可撕下的内容。
    /// 桌面模式保持基类实现不变。</para>
    /// </remarks>
    public override void FloatAllDockables(IDockable dockable)
    {
        if (DockSingleRootStrategy.IsSingleRootRequired())
        {
            return;
        }

        base.FloatAllDockables(dockable);
    }

    /// <inheritdoc/>
    /// <remarks>
    /// See <see cref="FloatAllDockables(IDockable)"/>: the overload taking options is equally a no-op in the
    /// single-root mode.
    /// <para>参见 <see cref="FloatAllDockables(IDockable)"/>：接收选项的重载在单根模式下同样是空操作。</para>
    /// </remarks>
    public override void FloatAllDockables(IDockable dockable, DockWindowOptions? options)
    {
        if (DockSingleRootStrategy.IsSingleRootRequired())
        {
            return;
        }

        base.FloatAllDockables(dockable, options);
    }

    /// <summary>
    /// Moves a dockable back into the main container instead of floating it, which is how the single-root mode
    /// absorbs requests that would otherwise open a native window.
    /// <para>把停靠项移回主容器而不是浮动；单根模式以此吸收那些本会打开原生窗口的请求。</para>
    /// </summary>
    /// <param name="sourceDock">The dock that currently owns <paramref name="dockable"/>.
    /// <para>当前拥有 <paramref name="dockable"/> 的停靠区。</para></param>
    /// <param name="dockable">The dockable being re-docked. <para>要重新停靠的停靠项。</para></param>
    /// <returns>
    /// <see langword="true"/> when the dockable was moved into a main-container target; <see langword="false"/> when
    /// no usable target exists and the item stays where it is.
    /// <para>停靠项已移入主容器目标时返回 <see langword="true"/>；没有可用目标、条目保持原状时返回
    /// <see langword="false"/>。</para>
    /// </returns>
    /// <remarks>
    /// The target follows <see cref="DockToMainWindow"/>: an original tool pane is preferred, then any tool dock, and
    /// a document falls back to the document dock. A floating pane is collapsed after the move so the emptied window
    /// disappears from the model.
    /// <para>目标沿用 <see cref="DockToMainWindow"/>：优先原有工具面板，其次任意工具停靠区，文档回退到文档停靠区。
    /// 移动后收起被清空的浮动面板，使空窗口从模型中消失。</para>
    /// </remarks>
    private bool DockIntoMainWindow(IDock sourceDock, IDockable dockable)
    {
        var sourceRoot = FindRoot(sourceDock, static _ => true);
        var mainRoot = sourceRoot?.Window is { } floatingWindow ? ResolveMainRoot(floatingWindow) : sourceRoot ?? _mainRoot;
        if (mainRoot is null)
        {
            return false;
        }

        var keepAsTool = dockable is ITool && (dockable is not IDocument || sourceDock is IToolDock);
        IDock? targetDock = keepAsTool
            ? (dockable.OriginalOwner is IToolDock original && ContainsInDockTree(mainRoot, original)
                ? original
                : FindInDockTree<IToolDock>(mainRoot))
            : FindInDockTree<IDocumentDock>(mainRoot);

        if (targetDock is null || ReferenceEquals(sourceDock, targetDock))
        {
            return false;
        }

        MoveDockable(sourceDock, targetDock, dockable, targetDock.ActiveDockable);
        SetActiveDockable(dockable);
        SetFocusedDockable(mainRoot, dockable);

        if (sourceRoot?.Window is { } emptiedWindow && !HasVisibleLeafDockables(emptiedWindow.Layout))
        {
            CloseWindow(emptiedWindow);
            if (mainRoot.Windows?.Contains(emptiedWindow) == true)
            {
                RemoveWindow(emptiedWindow);
            }
        }

        return true;
    }

    /// <inheritdoc/>
    protected override void PinDockableCore(IDockable dockable, IRootDock rootDock, IToolDock? unpinDock)
    {
        var isPinned = IsDockablePinned(dockable, rootDock);
        if (!isPinned && IsFloatingRoot(rootDock))
        {
            return;
        }

        if (!isPinned && dockable.Owner is IToolDock sourceToolDock)
        {
            sourceToolDock.Alignment = ResolvePinAlignment(sourceToolDock, rootDock);
            if (dockable.OriginalOwner is not IToolDock originalTool || originalTool.Alignment != sourceToolDock.Alignment)
            {
                dockable.OriginalOwner = null;
            }
        }

        base.PinDockableCore(dockable, rootDock, unpinDock);
    }

    private static Alignment ResolvePinAlignment(IToolDock toolDock, IRootDock rootDock)
    {
        var current = (IDockable)toolDock;
        Alignment? verticalFallback = null;

        while (current.Owner is IDock parent)
        {
            if (parent is IProportionalDock { VisibleDockables: { Count: > 1 } children } proportional)
            {
                var currentIndex = children.IndexOf(current);
                var documentIndex = FindDocumentBranchIndex(children);
                if (currentIndex >= 0 && documentIndex >= 0 && currentIndex != documentIndex)
                {
                    if (proportional.Orientation == Orientation.Horizontal)
                    {
                        return currentIndex < documentIndex ? Alignment.Left : Alignment.Right;
                    }

                    verticalFallback ??= currentIndex > documentIndex ? Alignment.Bottom : Alignment.Left;
                }
            }

            if (ReferenceEquals(parent, rootDock))
            {
                break;
            }

            current = parent;
        }

        if (verticalFallback is { } vertical)
        {
            return vertical;
        }

        if (toolDock.Alignment is Alignment.Right or Alignment.Bottom)
        {
            return toolDock.Alignment;
        }

        return toolDock.Id switch
        {
            "NodeRightPane" => Alignment.Right,
            "NodeBottomPane" => Alignment.Bottom,
            _ => Alignment.Left
        };
    }

    private static int FindDocumentBranchIndex(IList<IDockable> children)
    {
        for (var i = 0; i < children.Count; i++)
        {
            if (FindInDockTree<IDocumentDock>(children[i]) is not null)
            {
                return i;
            }
        }

        return -1;
    }

    private bool IsFloatingRoot(IRootDock? root)
    {
        if (root?.Window is not { } window || ReferenceEquals(root, _mainRoot))
        {
            return false;
        }

        var mainRoot = ResolveMainRoot(window);
        return mainRoot is not null && !ReferenceEquals(mainRoot, root);
    }

    /// <inheritdoc/>
    public bool CanDockToMainWindow(IDockable? dockable)
    {
        if (dockable is null)
        {
            return false;
        }

        var sourceRoot = FindRoot(dockable, static _ => true);
        if (sourceRoot?.Window is not { } floatingWindow)
        {
            return false;
        }

        var mainRoot = ResolveMainRoot(floatingWindow);
        return mainRoot is not null && !ReferenceEquals(mainRoot, sourceRoot);
    }

    /// <inheritdoc/>
    public void DockToMainWindow(IDockable? dockable)
    {
        if (dockable?.Owner is not IDock sourceDock)
        {
            return;
        }

        var sourceRoot = FindRoot(dockable, static _ => true);
        if (sourceRoot?.Window is not { } floatingWindow)
        {
            return;
        }

        var mainRoot = ResolveMainRoot(floatingWindow);
        if (mainRoot is null || ReferenceEquals(mainRoot, sourceRoot))
        {
            return;
        }

        var keepAsTool = dockable is ITool && (dockable is not IDocument || sourceDock is IToolDock);
        IDock? targetDock = keepAsTool
            ? (dockable.OriginalOwner is IToolDock original && ContainsInDockTree(mainRoot, original)
                ? original
                : FindInDockTree<IToolDock>(mainRoot))
            : FindInDockTree<IDocumentDock>(mainRoot);

        if (targetDock is null || ReferenceEquals(sourceDock, targetDock))
        {
            return;
        }

        MoveDockable(sourceDock, targetDock, dockable, targetDock.ActiveDockable);
        SetActiveDockable(dockable);
        SetFocusedDockable(mainRoot, dockable);

        if (!HasVisibleLeafDockables(floatingWindow.Layout))
        {
            CloseWindow(floatingWindow);
            if (mainRoot.Windows?.Contains(floatingWindow) == true)
            {
                RemoveWindow(floatingWindow);
            }
        }
    }

    private IRootDock? ResolveMainRoot(IDockWindow floatingWindow)
    {
        var candidate = floatingWindow.Owner as IRootDock ?? _mainRoot;
        while (candidate?.Window?.Owner is IRootDock parentRoot && !ReferenceEquals(parentRoot, candidate))
        {
            candidate = parentRoot;
        }

        return candidate;
    }

    private static bool ContainsInDockTree(IDock root, IDockable target)
        => FindInDockTree<IDockable>(root, d => ReferenceEquals(d, target)) is not null;

    private static T? FindInDockTree<T>(IDockable? current, Func<T, bool>? predicate = null)
        where T : class, IDockable
    {
        if (current is null)
        {
            return null;
        }

        if (current is T matched && (predicate is null || predicate(matched)))
        {
            return matched;
        }

        if (current is IDock { VisibleDockables: { } children })
        {
            foreach (var child in children)
            {
                if (FindInDockTree(child, predicate) is { } found)
                {
                    return found;
                }
            }
        }

        return null;
    }

    private static bool HasVisibleLeafDockables(IDockable? root)
    {
        if (root is null)
        {
            return false;
        }

        if (root is ITool or IDocument)
        {
            return true;
        }

        if (root is IDock { VisibleDockables: { } children })
        {
            foreach (var child in children)
            {
                if (HasVisibleLeafDockables(child))
                {
                    return true;
                }
            }
        }

        return false;
    }

    private static ManagedHostWindow CreateManagedHostWindow()
    {
        var options = new DockManagerOptions { IsDockingEnabled = true };
        return new ManagedHostWindow(options);
    }

}