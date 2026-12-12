using Avalonia.Controls;
using Avalonia.Markup.Xaml.MarkupExtensions;
using Dock.Avalonia.Controls;
using Dock.Model.Controls;
using Dock.Model.Core;
using Dock.Model.Mvvm;
using Dock.Model.Mvvm.Controls;
using UotanStudio.Services;
using UotanStudio.Services.Ui.Workspace;
using UotanStudio.Services.Ui.Workspace.Documents;
using UotanStudio.Services.Workspace;
using UotanStudio.UiAbstractions;
using UotanStudio.ViewModels;
using UotanStudio.ViewModels.Settings;
using UotanStudio.ViewModels.Workspace;
using UotanStudio.Views.Controls;
using UotanStudio.Views.Shell;

namespace UotanStudio.Views.Workspace;

public class WorkspaceDockFactory : Factory, IWorkspaceDockFactory, IDockSplitPolicy
{
    private readonly AiSettingsViewModel _aiSettings;
    private ProjectExplorerViewModel? _projectExplorer;
    internal ProjectExplorerViewModel? ProjectExplorer => _projectExplorer;
    private WindowsImageTreeViewModel? _imageTree;

    object? IWorkspaceDockFactory.ProjectExplorer => _projectExplorer;
    private PluginToolViewModel? _pluginTool;
    private AiAssistantViewModel? _aiAssistant;
    private PropertiesViewModel? _properties;
    private WorkspaceLogViewModel? _output;
    private AdbLogViewModel? _adbLog;
    private TerminalDockService? _terminals;
    private IRootDock? _mainRoot;
    private readonly HashSet<IDockable> _closingDocuments = [];
    private bool _syncingDocumentDocks;
    private bool _syncDocumentDocksPending;
    private bool _floatingFromToolDock;

    public WorkspaceDockFactory() : this(new AiSettingsViewModel()) { }

    public WorkspaceDockFactory(AiSettingsViewModel aiSettings) => _aiSettings = aiSettings;

    /// <summary>
    /// Decides whether splitting a dockable into <paramref name="target"/> should create a
    /// <see cref="DocumentDock"/> rather than a <see cref="ToolDock"/>.
    /// <para>判定将停靠项分栏到 <paramref name="target"/> 时是否创建 <see cref="DocumentDock"/> 而非 <see cref="ToolDock"/>。</para>
    /// </summary>
    /// <param name="source">The dockable being split. <para>正在分栏的源停靠项。</para></param>
    /// <param name="target">The target dock receiving the split. <para>接收分栏的目标停靠区。</para></param>
    /// <param name="operation">The requested split direction. <para>请求的分栏方向。</para></param>
    /// <returns>
    /// <c>true</c> when the source is a document; <c>false</c> for a tool, so re-docking a tool pane keeps
    /// it a tool pane.
    /// <para>源项为文档时返回 <c>true</c>；源项为工具时返回 <c>false</c>，使工具面板重新停靠后仍是工具面板。</para>
    /// </returns>
    /// <remarks>
    /// <see cref="Tool"/> implements <see cref="IDocument"/>, so the tool cases must be tested first: a
    /// <c>source is IDocument</c> probe is true for every tool and silently turns a re-docked tool pane
    /// into a document pane.
    /// <para><see cref="Tool"/> 同时实现 <see cref="IDocument"/>，因此必须先判定工具：
    /// <c>source is IDocument</c> 对任何工具都为真，会把重新停靠的工具面板变成文档面板。</para>
    /// </remarks>
    public bool UseDocumentDock(IDockable source, IDock target, DockOperation operation)
        => source switch
        {
            ITool or IToolDock => false,
            IDocument or IDocumentDock => true,
            _ => target is IDocumentDock
        };

    /// <inheritdoc/>
    public override IDocumentDock CreateDocumentDock()
    {
        var documentDock = new DocumentDock
        {
            Id = "DocumentsPane",
            IsCollapsable = false,
            EnableGlobalDocking = false,
            Proportion = double.NaN,
            ActiveDockable = null,
            VisibleDockables = CreateList<IDockable>(),
            EmptyContent = CreateEmptyDocumentContent()
        };
        WorkspacePanelService.Instance.RegisterLocalizedTitle(documentDock, "Dock_Documents");
        return documentDock;
    }

    public override IRootDock CreateLayout()
        => BuildDefaultLayout(reuseExistingPanels: false, openDocuments: null, activeDocument: null);

    /// <inheritdoc/>
    public IRootDock ResetToDefaultLayout(IRootDock? currentLayout)
    {
        List<IDockable> openDocuments = [];
        IDockable? activeDocument = null;

        if (currentLayout is not null)
        {
            openDocuments = WorkspaceSessionCapture.Enumerate(currentLayout)
                .Where(IsPreservedDocument)
                .Distinct()
                .ToList();

            if (currentLayout.FocusedDockable is { } focused && IsPreservedDocument(focused))
            {
                activeDocument = focused;
            }
            else if (FindInDockTree<IDocumentDock>(currentLayout)?.ActiveDockable is { } active
                && IsPreservedDocument(active))
            {
                activeDocument = active;
            }
            else
            {
                activeDocument = openDocuments.FirstOrDefault();
            }

            ReleaseDockablePresentations(currentLayout);
            HidePreviewingDockables(currentLayout);

            if (currentLayout.Windows is { Count: > 0 } windows)
            {
                foreach (var window in windows.ToList())
                {
                    if (window.Layout is { } floatingLayout)
                    {
                        ReleaseDockablePresentations(floatingLayout);
                    }

                    CloseWindow(window);
                    if (currentLayout.Windows.Contains(window))
                    {
                        RemoveWindow(window);
                    }
                }
            }
        }

        var resetRoot = BuildDefaultLayout(reuseExistingPanels: true, openDocuments, activeDocument);
        InitLayout(resetRoot);
        WorkspacePanelService.Instance.OnDockContentsChanged();
        return resetRoot;
    }

    private static bool IsPreservedDocument(IDockable item)
        => item is IDocument
            && item is not TerminalViewModel
            && WorkspacePanelService.Instance.FindRegisteredToolHost(item) is null;

    private IRootDock BuildDefaultLayout(
        bool reuseExistingPanels,
        IReadOnlyList<IDockable>? openDocuments,
        IDockable? activeDocument)
    {
        var projectSetting = ProjectSettingViewModel.EnsureInstance();
        projectSetting.Id = "ProjectSetting";
        projectSetting.CanClose = true;
        projectSetting.OriginalOwner = null;

        var pluginTool = reuseExistingPanels && _pluginTool is not null
            ? _pluginTool
            : _pluginTool = new PluginToolViewModel
            {
                Id = WorkspacePanelService.PluginTool,
                CanClose = true
            };
        pluginTool.OriginalOwner = null;

        ProjectExplorerViewModel projectExplorer;
        if (reuseExistingPanels && _projectExplorer is not null)
        {
            projectExplorer = _projectExplorer;
        }
        else
        {
            _projectExplorer?.Dispose();
            projectExplorer = _projectExplorer = new ProjectExplorerViewModel
            {
                Id = "ProjectExplorer",
                CanClose = true
            };
        }

        projectExplorer.OriginalOwner = null;

        var imagesView = ImageViewModel.EnsureInstance();
        imagesView.Id = "ImagesView";
        imagesView.CanClose = true;
        imagesView.OriginalOwner = null;

        WindowsImageTreeViewModel imageTree;
        if (reuseExistingPanels && _imageTree is not null)
        {
            imageTree = _imageTree;
        }
        else
        {
            _imageTree?.Dispose();
            imageTree = _imageTree = new WindowsImageTreeViewModel(observeImageSelection: true)
            {
                Id = WindowsImageTreeViewModel.PanelKey,
                CanClose = true
            };
        }

        imageTree.OriginalOwner = null;

        var aiAssistant = AppFeatures.AiAssistantEnabled
            ? (reuseExistingPanels && _aiAssistant is not null
                ? _aiAssistant
                : _aiAssistant = new AiAssistantViewModel(_aiSettings))
            : null;
        if (aiAssistant is not null)
        {
            aiAssistant.OriginalOwner = null;
        }

        var properties = reuseExistingPanels && _properties is not null
            ? _properties
            : _properties = new PropertiesViewModel
            {
                Id = "Properties",
                CanClose = true
            };
        properties.OriginalOwner = null;

        var output = reuseExistingPanels && _output is not null
            ? _output
            : _output = new WorkspaceLogViewModel
            {
                Id = "Output",
                CanClose = true
            };
        output.OriginalOwner = null;

        AdbLogViewModel adbLog;
        var initializeAdbLog = false;
        if (reuseExistingPanels && _adbLog is not null)
        {
            adbLog = _adbLog;
        }
        else
        {
            adbLog = _adbLog = new AdbLogViewModel
            {
                Id = "AdbLog",
                CanClose = true
            };
            initializeAdbLog = true;
        }

        adbLog.OriginalOwner = null;

        var documentItems = CreateList<IDockable>();
        if (openDocuments is not null)
        {
            foreach (var doc in openDocuments)
            {
                doc.OriginalOwner = null;
                documentItems.Add(doc);
            }
        }

        var documentDock = new DocumentDock
        {
            Id = "DocumentsPane",
            IsCollapsable = false,
            EnableGlobalDocking = false,
            Proportion = double.NaN,
            ActiveDockable = activeDocument is not null && documentItems.Contains(activeDocument)
                ? activeDocument
                : documentItems.FirstOrDefault(),
            VisibleDockables = documentItems,
            EmptyContent = CreateEmptyDocumentContent()
        };

        var rightToolsTop = new ToolDock
        {
            Id = "RightPaneTop",
            Title = "RightPaneTop",
            Alignment = Alignment.Right,
            Proportion = double.NaN,
            ActiveDockable = imagesView,
            VisibleDockables = CreateList<IDockable>(imagesView)
        };
        if (aiAssistant is not null)
        {
            rightToolsTop.VisibleDockables.Add(aiAssistant);
        }

        var rightTools = new ToolDock
        {
            Id = "RightPane",
            Title = "RightPane",
            Alignment = Alignment.Right,
            Proportion = 0.35,
            ActiveDockable = properties,
            VisibleDockables = CreateList<IDockable>(properties)
        };

        var leftTools = new ToolDock
        {
            Id = "LeftPane",
            Title = "LeftPane",
            Alignment = Alignment.Left,
            Proportion = 0.15,
            ActiveDockable = projectExplorer,

            VisibleDockables = CreateList<IDockable>(projectExplorer, pluginTool)
        };

        var bottomTools = new ToolDock
        {
            Id = "BottomPane",
            Title = "BottomPane",
            Alignment = Alignment.Bottom,
            Proportion = 0.25,
            ActiveDockable = output,
            VisibleDockables = CreateList<IDockable>(output, adbLog)
        };

        var centerColumn = new ProportionalDock
        {
            Id = "WorkspaceCenterColumn",
            Orientation = Orientation.Vertical,
            Proportion = 0.7,
            VisibleDockables = CreateList<IDockable>(
                documentDock,
                new ProportionalDockSplitter(),
                bottomTools
            )
        };

        var rightColumn = new ProportionalDock
        {
            Id = "WorkspaceRightColumn",
            Orientation = Orientation.Vertical,
            Proportion = 0.15,
            VisibleDockables = CreateList<IDockable>(
                rightToolsTop,
                new ProportionalDockSplitter(),
                rightTools
            )
        };

        var mainLayout = new ProportionalDock
        {
            Id = "WorkspaceMainLayout",
            Orientation = Orientation.Horizontal,
            Proportion = double.NaN,
            VisibleDockables = CreateList<IDockable>(
                leftTools,
                new ProportionalDockSplitter(),
                centerColumn,
                new ProportionalDockSplitter(),
                rightColumn
            )
        };

        var rootDock = CreateRootDock();
        _mainRoot = rootDock;
        rootDock.IsCollapsable = false;
        rootDock.ActiveDockable = mainLayout;
        rootDock.DefaultDockable = mainLayout;
        rootDock.VisibleDockables = CreateList<IDockable>(mainLayout);

        var panels = WorkspacePanelService.Instance;
        panels.RegisterMainRoot(rootDock);
        panels.Register(WorkspacePanelService.ProjectExplorer, projectExplorer, leftTools, visible: true);
        panels.Register(WorkspacePanelService.ProjectSetting, projectSetting, leftTools, visible: false);
        panels.Register(WorkspacePanelService.PluginTool, pluginTool, leftTools, visible: true);
        panels.Register(WorkspacePanelService.ImagesView, imagesView, rightToolsTop, visible: true);
        panels.Register(WorkspacePanelService.WindowsImageTree, imageTree, rightToolsTop, visible: false);
        if (aiAssistant is not null)
        {
            panels.Register(WorkspacePanelService.AiAssistant, aiAssistant, rightToolsTop, visible: true);
        }

        panels.Register(WorkspacePanelService.Properties, properties, rightTools, visible: true);
        panels.Register(WorkspacePanelService.WorkspaceLog, output, bottomTools, visible: true);
        panels.Register(WorkspacePanelService.AdbLog, adbLog, bottomTools, visible: true);
        panels.RegisterLocalizedTitle(documentDock, "Dock_Documents");
        if (reuseExistingPanels && _terminals is not null)
        {
            _terminals.ReattachToDefaultHost(bottomTools);
            panels.RegisterTerminals(_terminals);
        }
        else
        {
            panels.RegisterTerminals(_terminals = new TerminalDockService(this, bottomTools));
            _terminals.CreateTerminal(activate: false);
        }

        if (initializeAdbLog)
        {
            adbLog.Initialize();
        }

        return rootDock;
    }

    /// <summary>
    /// Builds the document pane placeholder shown while no document is open; the text lines bind
    /// their captions through <c>DynamicResource</c> so an application language switch refreshes
    /// them in place instead of keeping the text captured when the layout was created.
    /// <para>构建未打开文档时显示的文档区占位内容；文本行通过 <c>DynamicResource</c> 绑定标题，
    /// 使应用语言切换时就地刷新，而不是保留布局创建时捕获的文本。</para>
    /// </summary>
    private static Control CreateEmptyDocumentContent()
    {
        var content = new StackPanel
        {
            Orientation = Avalonia.Layout.Orientation.Vertical,
            HorizontalAlignment = Avalonia.Layout.HorizontalAlignment.Center,
            VerticalAlignment = Avalonia.Layout.VerticalAlignment.Center,
            Spacing = 8
        };
        content.Children.Add(new AppIcon { Kind = AppIconKind.File, Width = 48, Height = 48, Opacity = 0.4 });
        content.Children.Add(CreateLocalizedText("Dock_NoDocumentOpen", 16, 0.6));
        content.Children.Add(CreateLocalizedText("Dock_NoDocumentOpenHint", 12, 0.4));
        return content;
    }

    private static TextBlock CreateLocalizedText(string localeKey, double fontSize, double opacity)
    {
        var text = new TextBlock
        {
            FontSize = fontSize,
            Opacity = opacity,
            HorizontalAlignment = Avalonia.Layout.HorizontalAlignment.Center
        };
        text.Bind(TextBlock.TextProperty, new DynamicResourceExtension(localeKey));
        return text;
    }

    /// <summary>
    /// Stops all terminal processes owned by this workspace.
    /// <para>停止工作区拥有的全部终端进程。</para>
    /// </summary>
    public void DisposeTerminal() => _terminals?.Dispose();

    /// <summary>
    /// Closes every document dockable in the workspace, clearing documents before a project switch.
    /// <para>关闭工作区全部文档型面板，用于工程切换前清理文档。</para>
    /// </summary>
    /// <param name="layout">The layout root (workspace <c>Layout</c>). <para>布局根（工作区 <c>Layout</c>）。</para></param>
    public void CloseAllDocuments(IDockable? layout)
    {
        var documents = WorkspaceSessionCapture.Enumerate(layout)
            .Where(WorkspaceSessionCapture.IsDocument)
            .Distinct()
            .ToList();
        foreach (var document in documents)
        {
            _closingDocuments.Remove(document);
            SafeRemoveDockable(document);
        }
    }

    public override void InitLayout(IDockable layout)
    {
        ContextLocator = new Dictionary<string, Func<object?>>
        {
            ["ProjectExplorer"] = () => _projectExplorer ??= new ProjectExplorerViewModel { Id = "ProjectExplorer" },
            ["Properties"] = () => _properties ??= new PropertiesViewModel { Id = "Properties" },
            [WindowsImageTreeViewModel.PanelKey] = () => _imageTree ??= new WindowsImageTreeViewModel(observeImageSelection: true)
            {
                Id = WindowsImageTreeViewModel.PanelKey
            }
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
        var hwnd = new DockHostWindow(options);

        hwnd.ShowInTaskbar = true;
        hwnd.CanResize = true;
        return hwnd;
    }

    private static ManagedHostWindow CreateManagedHostWindow()
    {
        var options = new DockManagerOptions { IsDockingEnabled = true };
        return new ManagedHostWindow(options);
    }

    public override async void CloseDockable(IDockable? dockable)
    {
        await CloseDockableAsync(dockable);
    }

    public override void CloseAllDockables(IDockable dockable)
    {
        if (dockable.Owner is not IDock dock || dock.VisibleDockables is not { } children)
        {
            return;
        }

        _ = CloseDockablesAsync([.. children], excluded: null);
    }

    public override void CloseOtherDockables(IDockable dockable)
    {
        if (dockable.Owner is not IDock dock || dock.VisibleDockables is not { } children)
        {
            return;
        }

        _ = CloseDockablesAsync([.. children], dockable);
    }

    private async Task CloseDockableAsync(IDockable? dockable)
    {
        if (dockable == null)
        {
            return;
        }

        if (!dockable.CanClose)
        {
            return;
        }

        if (!_closingDocuments.Add(dockable))
        {
            return;
        }

        try
        {
            if (await DocumentSaveService.ConfirmCloseAsync(dockable) != CloseConfirmOutcome.Confirmed)
            {
                return;
            }

            SafeRemoveDockable(dockable);
        }
        catch (Exception ex)
        {
            LogService.Instance.Write(LogLevel.Error, "Editor", $"Close failed: {ex}");
        }
        finally
        {
            _closingDocuments.Remove(dockable);
        }
    }

    private async Task CloseDockablesAsync(IEnumerable<IDockable> dockables, IDockable? excluded)
    {
        foreach (var dockable in dockables.Reverse())
        {
            if (!ReferenceEquals(dockable, excluded))
            {
                await CloseDockableAsync(dockable);
            }
        }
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

        if (sourceDock is not IDocumentDock)
        {
            dockable.OriginalOwner = sourceDock;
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

        WorkspacePanelService.Instance.OnDockContentsChanged(sourceDock);
        WorkspacePanelService.Instance.OnDockContentsChanged(targetDocumentDock);
        SyncDocumentDocks(targetRoot);
        if (sourceRoot is not null && !ReferenceEquals(sourceRoot, targetRoot))
        {
            SyncDocumentDocks(sourceRoot);
        }

        CloseFloatingWindowIfEmpty(sourceRoot);
    }

    /// <inheritdoc/>
    protected override void PinDockableCore(IDockable dockable, IRootDock rootDock, IToolDock? unpinDock)
    {
        var isPinned = IsDockablePinned(dockable, rootDock);
        if (!isPinned && IsFloatingRoot(rootDock))
        {
            return;
        }

        ReleaseDockablePresentations(dockable);

        if (isPinned)
        {
            var targetHost = unpinDock ?? ResolveTargetToolDockForUnpin(dockable, rootDock);
            base.PinDockableCore(dockable, rootDock, targetHost);

            if (dockable.Owner is IToolDock restoredDock)
            {
                if (!IsFloatingRoot(rootDock))
                {
                    WorkspacePanelService.Instance.EnsureHostMounted(this, rootDock, restoredDock);
                    restoredDock.Alignment = ResolvePinAlignment(restoredDock, rootDock);
                }

                restoredDock.IsEmpty = false;
                SetActiveDockable(dockable);
                SetFocusedDockable(rootDock, dockable);
            }

            WorkspacePanelService.Instance.OnDockContentsChanged();
            return;
        }

        if (dockable.Owner is IToolDock sourceToolDock)
        {
            sourceToolDock.Alignment = ResolvePinAlignment(sourceToolDock, rootDock);
            if (dockable.OriginalOwner is not IToolDock originalTool || originalTool.Alignment != sourceToolDock.Alignment)
            {
                dockable.OriginalOwner = null;
            }
        }

        base.PinDockableCore(dockable, rootDock, unpinDock);
        WorkspacePanelService.Instance.OnDockContentsChanged();
    }

    private static IToolDock? ResolveTargetToolDockForUnpin(IDockable dockable, IRootDock rootDock)
    {
        if (dockable.Owner is IToolDock currentDock
            && !ReferenceEquals(currentDock, rootDock.PinnedDock)
            && ContainsInDockTree(rootDock, currentDock))
        {
            return currentDock;
        }

        if (dockable.OriginalOwner is IToolDock originalDock
            && !ReferenceEquals(originalDock, rootDock.PinnedDock)
            && ContainsInDockTree(rootDock, originalDock))
        {
            return originalDock;
        }

        if (WorkspacePanelService.Instance.FindRegisteredToolHost(dockable) is IToolDock registeredHost)
        {
            return registeredHost;
        }

        if (dockable is TerminalViewModel
            && WorkspacePanelService.Instance.FindBottomToolHost() is IToolDock bottomHost)
        {
            return bottomHost;
        }

        if (dockable.OriginalOwner is IToolDock fallbackOriginal)
        {
            return fallbackOriginal;
        }

        return null;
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
            "RightPaneTop" or "RightPane" => Alignment.Right,
            "BottomPane" => Alignment.Bottom,
            _ => Alignment.Left
        };
    }

    private static int FindDocumentBranchIndex(IList<IDockable> children)
    {
        for (var i = 0; i < children.Count; i++)
        {
            if (IsDocumentHost(children[i]))
            {
                return i;
            }
        }

        return -1;
    }

    /// <summary>
    /// Docks the specified dockable into a tool dock in the active layout, restoring its previous
    /// tool dock when available or placing it into a workspace tool pane.
    /// <para>将指定停靠项停靠到当前布局的工具停靠区；若存在先前的工具停靠区则优先恢复，否则停靠到工作区工具面板区。</para>
    /// </summary>
    /// <param name="dockable">The dockable to dock as a tool window. <para>要停靠为工具窗口的停靠项。</para></param>
    public void DockAsTool(IDockable? dockable)
    {
        if (dockable?.Owner is not IDock sourceDock || sourceDock is IToolDock)
        {
            return;
        }

        var sourceRoot = FindRoot(dockable, _ => true);
        if (sourceRoot is null)
        {
            return;
        }

        var targetRoot = sourceRoot;
        var targetDock = ResolveTargetToolDock(dockable, sourceRoot);
        if (targetDock is null && sourceRoot.Window is { } floatingWindow)
        {
            var mainRoot = ResolveMainRoot(floatingWindow);
            if (mainRoot is not null)
            {
                targetRoot = mainRoot;
                targetDock = ResolveTargetToolDock(dockable, mainRoot)
                    ?? WorkspacePanelService.Instance.FindBottomToolHost() as IToolDock;
            }
        }

        if (targetDock is null || ReferenceEquals(sourceDock, targetDock))
        {
            return;
        }

        dockable.OriginalOwner = sourceDock;
        MoveDockable(sourceDock, targetDock, dockable, targetDock.ActiveDockable);
        WorkspacePanelService.Instance.EnsureHostMounted(this, targetRoot, targetDock);
        SetActiveDockable(dockable);
        SetFocusedDockable(targetRoot, dockable);
        WorkspacePanelService.Instance.OnDockContentsChanged(sourceDock);
        WorkspacePanelService.Instance.OnDockContentsChanged(targetDock);
        SyncDocumentDocks(targetRoot);
        if (!ReferenceEquals(sourceRoot, targetRoot))
        {
            SyncDocumentDocks(sourceRoot);
        }

        CloseFloatingWindowIfEmpty(sourceRoot);
    }

    /// <summary>
    /// Docks the dockable supplied as a command parameter into a tool dock in the active layout.
    /// <para>将作为命令参数传入的停靠项停靠到当前布局的工具停靠区。</para>
    /// </summary>
    /// <param name="parameter">The command parameter carrying the dockable. <para>携带停靠项的命令参数。</para></param>
    public void DockAsTool(object? parameter)
    {
        if (parameter is IDockable dockable)
        {
            DockAsTool(dockable);
        }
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

        var registeredToolHost = WorkspacePanelService.Instance.FindRegisteredToolHost(dockable)
            ?? (dockable is TerminalViewModel ? WorkspacePanelService.Instance.FindBottomToolHost() : null);

        if (registeredToolHost is not null)
        {
            if (ReferenceEquals(sourceDock, registeredToolHost))
            {
                ReleaseDockablePresentations(sourceDock);
                base.RemoveDockable(sourceDock, collapse: true);
                sourceDock.Owner = null;
                sourceDock.IsEmpty = sourceDock.VisibleDockables is null or { Count: 0 };
                WorkspacePanelService.Instance.EnsureHostMounted(this, mainRoot, registeredToolHost);
            }
            else
            {
                MoveDockable(sourceDock, registeredToolHost, dockable, registeredToolHost.ActiveDockable);
                WorkspacePanelService.Instance.EnsureHostMounted(this, mainRoot, registeredToolHost);
            }
        }
        else
        {
            var keepAsTool = dockable is ITool && (dockable is not IDocument || sourceDock is IToolDock);
            IDock? targetDock = keepAsTool
                ? ResolveTargetToolDock(dockable, mainRoot) ?? FindOwnedBottomToolHost()
                : FindInDockTree<IDocumentDock>(mainRoot);

            if (targetDock is null && keepAsTool)
            {
                var fallbackToolDock = CreateToolDock();
                fallbackToolDock.Alignment = Alignment.Left;
                fallbackToolDock.Proportion = 0.2;
                fallbackToolDock.VisibleDockables = CreateList<IDockable>();

                var mainContent = mainRoot.ActiveDockable ?? mainRoot.VisibleDockables?.FirstOrDefault();
                if (mainContent is IProportionalDock rootProportional)
                {
                    AddDockable(rootProportional, new ProportionalDockSplitter());
                    AddDockable(rootProportional, fallbackToolDock);
                    targetDock = fallbackToolDock;
                }
                else if (mainContent is not null)
                {
                    var wrapper = CreateProportionalDock();
                    wrapper.Orientation = Orientation.Horizontal;
                    wrapper.VisibleDockables = CreateList<IDockable>(
                        fallbackToolDock,
                        new ProportionalDockSplitter(),
                        mainContent);
                    wrapper.ActiveDockable = mainContent;
                    InitDockable(wrapper, mainRoot);
                    mainRoot.VisibleDockables = CreateList<IDockable>(wrapper);
                    mainRoot.ActiveDockable = wrapper;
                    mainRoot.DefaultDockable = wrapper;
                    targetDock = fallbackToolDock;
                }
            }

            if (targetDock is null || ReferenceEquals(sourceDock, targetDock))
            {
                return;
            }

            MoveDockable(sourceDock, targetDock, dockable, targetDock.ActiveDockable);
            if (targetDock is IToolDock)
            {
                WorkspacePanelService.Instance.EnsureHostMounted(this, mainRoot, targetDock);
            }
        }

        SetActiveDockable(dockable);
        SetFocusedDockable(mainRoot, dockable);

        CloseFloatingWindowIfEmpty(sourceRoot);

        SyncDocumentDocks(mainRoot);
        WorkspacePanelService.Instance.OnDockContentsChanged();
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
    /// no usable target exists and the caller must leave the item where it is.
    /// <para>停靠项已移入主容器目标时返回 <see langword="true"/>；没有可用目标、调用方必须保持原状时返回
    /// <see langword="false"/>。</para>
    /// </returns>
    /// <remarks>
    /// The target mirrors <see cref="DockToMainWindow"/>: a registered panel host wins, then a tool pane keeps a tool
    /// dock and a document keeps the document dock. The moved item becomes active and focused so the single window
    /// visibly shows the pane the user asked to float.
    /// <para>目标与 <see cref="DockToMainWindow"/> 一致：优先已注册的面板宿主，其次工具面板进入工具停靠区、文档进入
    /// 文档停靠区。移动后的项被激活并聚焦，使唯一窗口直接显示用户请求浮动的面板。</para>
    /// </remarks>
    private bool DockIntoMainWindow(IDock sourceDock, IDockable dockable)
    {
        var sourceRoot = FindRoot(sourceDock, static _ => true);
        var mainRoot = sourceRoot?.Window is { } floatingWindow ? ResolveMainRoot(floatingWindow) : sourceRoot;
        if (mainRoot is null)
        {
            return false;
        }

        var keepAsTool = dockable is ITool && (dockable is not IDocument || sourceDock is IToolDock);
        IDock? targetDock = WorkspacePanelService.Instance.FindRegisteredToolHost(dockable);
        if (targetDock is not null && !ContainsInDockTree(mainRoot, targetDock))
        {
            targetDock = null;
        }

        if (targetDock is not null && ReferenceEquals(sourceDock, targetDock))
        {
            return true;
        }

        targetDock ??= keepAsTool
            ? ResolveTargetToolDock(dockable, mainRoot) ?? FindOwnedBottomToolHost()
            : FindInDockTree<IDocumentDock>(mainRoot);

        if (targetDock is null || ReferenceEquals(sourceDock, targetDock))
        {
            return false;
        }

        MoveDockable(sourceDock, targetDock, dockable, targetDock.ActiveDockable);
        if (targetDock is IToolDock)
        {
            WorkspacePanelService.Instance.EnsureHostMounted(this, mainRoot, targetDock);
        }

        SetActiveDockable(dockable);
        SetFocusedDockable(mainRoot, dockable);
        SyncDocumentDocks(mainRoot);
        return true;
    }

    private IDock? FindOwnedBottomToolHost()
        => WorkspacePanelService.Instance.FindBottomToolHost() is { } host
            && ReferenceEquals(host.Factory, this)
            ? host
            : null;

    private IRootDock? ResolveMainRoot(IDockWindow floatingWindow)
    {
        var candidate = floatingWindow.Owner as IRootDock ?? _mainRoot;
        while (candidate?.Window?.Owner is IRootDock parentRoot && !ReferenceEquals(parentRoot, candidate))
        {
            candidate = parentRoot;
        }

        return candidate;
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

    /// <inheritdoc/>
    public override void MoveDockable(IDock sourceDock, IDock targetDock, IDockable sourceDockable, IDockable? targetDockable)
    {
        var sourceRoot = FindRoot(sourceDock, _ => true);
        var targetRoot = FindRoot(targetDock, _ => true);
        if (sourceDock is IDocumentDock && !ReferenceEquals(sourceDock, targetDock))
        {
            UpdateDocumentDockCollapsibility(sourceRoot);
        }

        if (!ReferenceEquals(sourceDock, targetDock))
        {
            ReleaseDockablePresentations(sourceDockable);
        }

        base.MoveDockable(sourceDock, targetDock, sourceDockable, targetDockable);
        SyncDocumentDocks(targetRoot);
        if (sourceRoot is not null && !ReferenceEquals(sourceRoot, targetRoot))
        {
            SyncDocumentDocks(sourceRoot);
        }

        CloseFloatingWindowIfEmpty(sourceRoot);
        WorkspacePanelService.Instance.OnDockContentsChanged();
    }

    /// <inheritdoc/>
    public override void SplitToDock(IDock dock, IDockable dockable, DockOperation operation)
    {
        var sourceRoot = dockable.Owner is IDock sourceDock ? FindRoot(sourceDock, _ => true) : null;
        var targetRoot = FindRoot(dock, _ => true);
        if (dockable.Owner is IDocumentDock)
        {
            UpdateDocumentDockCollapsibility(sourceRoot);
        }

        ReleaseDockablePresentations(dockable);
        base.SplitToDock(dock, dockable, operation);
        SyncDocumentDocks(targetRoot);
        if (sourceRoot is not null && !ReferenceEquals(sourceRoot, targetRoot))
        {
            SyncDocumentDocks(sourceRoot);
        }

        CloseFloatingWindowIfEmpty(sourceRoot);
        WorkspacePanelService.Instance.OnDockContentsChanged();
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
    /// single-root mode, so no floating window model can be built from a pane that must stay in the single window.
    /// <para>参见 <see cref="FloatAllDockables(IDockable)"/>：接收选项的重载在单根模式下同样是空操作，
    /// 因此不会从必须留在唯一窗口内的面板构建浮动窗口模型。</para>
    /// </remarks>
    public override void FloatAllDockables(IDockable dockable, DockWindowOptions? options)
    {
        if (DockSingleRootStrategy.IsSingleRootRequired())
        {
            return;
        }

        base.FloatAllDockables(dockable, options);
    }

    /// <inheritdoc/>
    public override IDockWindow? CreateWindowFrom(IDockable dockable)
    {
        if (dockable is IDocument && !_floatingFromToolDock && dockable.Owner is not IToolDock)
        {
            var documentDock = CreateDocumentDock();
            documentDock.IsCollapsable = true;
            documentDock.DockGroup = dockable.DockGroup;
            if (dockable.Owner is IDocumentDock sourceDocumentDock)
            {
                documentDock.Id = sourceDocumentDock.Id;
                documentDock.CanCreateDocument = sourceDocumentDock.CanCreateDocument;
                documentDock.EnableWindowDrag = sourceDocumentDock.EnableWindowDrag;
            }

            documentDock.VisibleDockables = CreateList<IDockable>(dockable);
            documentDock.ActiveDockable = dockable;
            var documentWindow = base.CreateWindowFrom(documentDock);
            if (documentWindow is not null)
            {
                documentWindow.OwnerMode = DockWindowOwnerMode.None;
            }

            return documentWindow;
        }

        var window = base.CreateWindowFrom(dockable);
        if (dockable is IDocumentDock floatedDocumentDock)
        {
            floatedDocumentDock.IsCollapsable = true;
            if (window is not null)
            {
                window.OwnerMode = DockWindowOwnerMode.None;
            }
        }

        return window;
    }

    /// <inheritdoc/>
    /// <remarks>
    /// In the single-root mode the floating request is downgraded to a dock-into-main-container move: teardown of a
    /// floating window and re-docking happen through the model, so no native window is ever shown. The desktop mode
    /// keeps the original <c>base.SplitToWindow</c> path unchanged.
    /// <para>单根模式下，浮动请求降级为停靠回主容器的移动：浮动窗口的拆解与重新停靠完全经模型完成，绝不显示原生窗口。
    /// 桌面模式保持原有 <c>base.SplitToWindow</c> 路径不变。</para>
    /// </remarks>
    public override void SplitToWindow(IDock dock, IDockable dockable, double x, double y, double width, double height, DockWindowOptions? options)
    {
        var root = FindRoot(dock, _ => true);
        if (dock is IDocumentDock)
        {
            UpdateDocumentDockCollapsibility(root);
        }

        if (DockSingleRootStrategy.IsSingleRootRequired())
        {
            ReleaseDockablePresentations(dockable);
            if (dockable.Owner is IDock sourceDock)
            {
                DockIntoMainWindow(sourceDock, dockable);
            }

            SyncDocumentDocks(root);
            CloseFloatingWindowIfEmpty(root);
            WorkspacePanelService.Instance.OnDockContentsChanged();
            return;
        }

        ReleaseDockablePresentations(dockable);
        var previousFloatingFromToolDock = _floatingFromToolDock;
        _floatingFromToolDock = dock is IToolDock;
        try
        {
            base.SplitToWindow(dock, dockable, x, y, width, height, options);
        }
        finally
        {
            _floatingFromToolDock = previousFloatingFromToolDock;
        }

        SyncDocumentDocks(root);
        CloseFloatingWindowIfEmpty(root);
        WorkspacePanelService.Instance.OnDockContentsChanged();
    }

    /// <inheritdoc/>
    public override void RemoveDockable(IDockable dockable, bool collapse)
    {
        var root = dockable.Owner is IDock ownerDock ? FindRoot(ownerDock, _ => true) : FindRoot(dockable, _ => true);
        ReleaseDockablePresentations(dockable);
        if (collapse)
        {
            UpdateDocumentDockCollapsibility(root);
            if ((dockable as IDocumentDock ?? dockable.Owner as IDocumentDock) is { } collapsingDocumentDock)
            {
                PreserveDocumentSplitSpace(collapsingDocumentDock);
            }
        }

        base.RemoveDockable(dockable, collapse);
        if (collapse)
        {
            SyncDocumentDocks(root);
            CloseFloatingWindowIfEmpty(root);
        }

        WorkspacePanelService.Instance.OnDockContentsChanged();
    }


    private IToolDock? ResolveTargetToolDock(IDockable dockable, IRootDock root)
    {
        if (dockable.OriginalOwner is IToolDock originalToolDock
            && ContainsInDockTree(root, originalToolDock))
        {
            return originalToolDock;
        }

        if (WorkspacePanelService.Instance.FindRegisteredToolHost(dockable) is { } registeredToolDock
            && ContainsInDockTree(root, registeredToolDock))
        {
            return registeredToolDock;
        }

        string[] preferredPaneIds = ["BottomPane", "RightPane", "RightPaneTop", "LeftPane"];
        foreach (var id in preferredPaneIds)
        {
            if (FindInDockTree<IToolDock>(root, d => d.Id == id) is { } pane)
            {
                return pane;
            }
        }

        return FindInDockTree<IToolDock>(root);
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

    private void SafeRemoveDockable(IDockable dockable)
    {
        try
        {
            if (dockable == null)
            {
                return;
            }

            var ownerDock = dockable.Owner as IDock;
            var root = ownerDock is not null ? FindRoot(ownerDock, _ => true) : FindRoot(dockable, _ => true);
            if (ownerDock is not null && ownerDock.VisibleDockables is not null)
            {
                UpdateDocumentDockCollapsibility(root);
                RemoveDockable(dockable, collapse: true);
            }
            else if (ownerDock?.VisibleDockables != null)
            {
                var list = ownerDock.VisibleDockables.ToList();
                if (list.Contains(dockable))
                {
                    list.Remove(dockable);
                    ownerDock.VisibleDockables = CreateList(list.ToArray());

                    if (ownerDock.ActiveDockable == dockable)
                    {
                        ownerDock.ActiveDockable = list.FirstOrDefault();
                    }
                }
            }

            dockable.Owner = null;

            if (ownerDock is not null)
            {
                WorkspacePanelService.Instance.OnDockContentsChanged(ownerDock);
            }

            SyncDocumentDocks(root);
        }
        catch
        {

        }

        if (dockable is TerminalViewModel terminal)
        {
            _terminals?.Remove(terminal);
        }

        DocumentOpenRegistry
            .ByInstance(dockable)?.Cleanup?.Invoke(dockable);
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

    private void CloseFloatingWindowIfEmpty(IRootDock? root)
    {
        if (!IsFloatingRoot(root)
            || root?.Window is not { } floatingWindow
            || HasVisibleLeafDockables(floatingWindow.Layout))
        {
            return;
        }

        var mainRoot = ResolveMainRoot(floatingWindow);
        if (mainRoot is not null && mainRoot.Windows?.Contains(floatingWindow) != true)
        {
            return;
        }

        CloseWindow(floatingWindow);
        if (mainRoot?.Windows?.Contains(floatingWindow) == true)
        {
            RemoveWindow(floatingWindow);
        }
    }

    private void UpdateDocumentDockCollapsibility(IRootDock? root)
    {
        if (root is null)
        {
            return;
        }

        var documentDocks = CollectDocumentDocks(root);
        var collapsable = IsFloatingRoot(root) || documentDocks.Count > 1;
        foreach (var dock in documentDocks)
        {
            dock.IsCollapsable = collapsable;
            if (dock is DocumentDock concreteDock)
            {
                concreteDock.EnableGlobalDocking = false;
                concreteDock.EmptyContent ??= CreateEmptyDocumentContent();
            }
        }
    }

    private void SyncDocumentDocks(IRootDock? root)
    {
        if (root is null)
        {
            return;
        }

        if (_syncingDocumentDocks)
        {
            _syncDocumentDocksPending = true;
            return;
        }

        _syncingDocumentDocks = true;
        try
        {
            do
            {
                _syncDocumentDocksPending = false;
                var documentDocks = CollectDocumentDocks(root);
                while (documentDocks.Count > 1)
                {
                    foreach (var dock in documentDocks)
                    {
                        dock.IsCollapsable = true;
                    }

                    var emptyDock = documentDocks.FirstOrDefault(static d => d.VisibleDockables is null or { Count: 0 });
                    if (emptyDock is null)
                    {
                        break;
                    }

                    PreserveDocumentSplitSpace(emptyDock);
                    CollapseDock(emptyDock);
                    var updatedDocks = CollectDocumentDocks(root);
                    if (updatedDocks.Count >= documentDocks.Count)
                    {
                        break;
                    }

                    documentDocks = updatedDocks;
                }

                var collapsable = IsFloatingRoot(root) || documentDocks.Count > 1;
                foreach (var dock in documentDocks)
                {
                    dock.Id = "DocumentsPane";
                    dock.IsCollapsable = collapsable;
                    if (dock is DocumentDock concreteDock)
                    {
                        concreteDock.EnableGlobalDocking = false;
                        concreteDock.EmptyContent ??= CreateEmptyDocumentContent();
                    }
                }
            } while (_syncDocumentDocksPending);
        }
        finally
        {
            _syncingDocumentDocks = false;
        }
    }

    private static void ReleaseDockablePresentations(IDockable dockable)
    {
        foreach (var item in WorkspaceSessionCapture.Enumerate(dockable))
        {
            ViewLocator.ReleaseDeferredPresentation(item);
        }
    }

    private static void PreserveDocumentSplitSpace(IDockable collapsingDockable)
    {
        if (collapsingDockable is not IDocumentDock documentDock
            || documentDock.VisibleDockables is not { Count: 1 }
            || documentDock.Owner is not IProportionalDock owner
            || owner.VisibleDockables is not { } siblings)
        {
            return;
        }

        var recipient = FindSpaceRecipient(siblings, documentDock);
        var released = ResolveProportion(owner, documentDock);
        var current = recipient is null ? double.NaN : ResolveProportion(owner, recipient);
        if (recipient is null || !double.IsFinite(released) || !double.IsFinite(current))
        {
            return;
        }

        recipient.Proportion = released + current;
        recipient.CollapsedProportion = recipient.Proportion;

        if (owner.Owner is IProportionalDock parent && !double.IsFinite(owner.Proportion))
        {
            var ownerProportion = ResolveProportion(parent, owner);
            if (double.IsFinite(ownerProportion))
            {
                owner.Proportion = ownerProportion;
                owner.CollapsedProportion = ownerProportion;
            }
        }
    }

    private static IDockable? FindSpaceRecipient(IList<IDockable> siblings, IDocumentDock collapsingDock)
    {
        var index = siblings.IndexOf(collapsingDock);
        for (var distance = 1; index >= 0 && distance < siblings.Count; distance++)
        {
            if (index - distance >= 0 && IsDocumentHost(siblings[index - distance]))
            {
                return siblings[index - distance];
            }

            if (index + distance < siblings.Count && IsDocumentHost(siblings[index + distance]))
            {
                return siblings[index + distance];
            }
        }

        return null;
    }

    private static bool IsDocumentHost(IDockable dockable)
        => dockable is IDocumentDock
            || dockable is IDock { VisibleDockables: { } children } && children.Any(IsDocumentHost);

    private static double ResolveProportion(IProportionalDock owner, IDockable target)
    {
        if (double.IsFinite(target.Proportion))
        {
            return target.Proportion;
        }

        if (owner.VisibleDockables is not { } children)
        {
            return double.NaN;
        }

        var finite = 0.0;
        var unresolved = 0;
        foreach (var child in children)
        {
            if (child is IProportionalDockSplitter)
            {
                continue;
            }

            if (double.IsFinite(child.Proportion))
            {
                finite += child.Proportion;
            }
            else
            {
                unresolved++;
            }
        }

        return unresolved == 0 ? double.NaN : Math.Max(0, 1 - finite) / unresolved;
    }

    private static List<IDocumentDock> CollectDocumentDocks(IRootDock root)
    {
        var result = new List<IDocumentDock>();
        CollectDocumentDocksRecursive(root, result);
        return result;
    }

    private static void CollectDocumentDocksRecursive(IDockable? current, List<IDocumentDock> result)
    {
        if (current is null)
        {
            return;
        }

        if (current is IDocumentDock documentDock)
        {
            result.Add(documentDock);
        }

        if (current is IDock { VisibleDockables: { } children })
        {
            for (var i = 0; i < children.Count; i++)
            {
                CollectDocumentDocksRecursive(children[i], result);
            }
        }
    }
}