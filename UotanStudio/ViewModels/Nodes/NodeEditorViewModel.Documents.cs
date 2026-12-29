using System.Collections.ObjectModel;
using CommunityToolkit.Mvvm.Input;
using UotanStudio.Pipeline.Projects;
using UotanStudio.Services;
using UotanStudio.Services.Projects;
using UotanStudio.Services.Ui;
using UotanStudio.Services.Ui.Projects;

namespace UotanStudio.ViewModels.Nodes;

/// <summary>
/// Node project document set: the editor holds several registered canvas documents at once, and switching a
/// document swaps the canvas collections and the undo/redo stacks.
/// <para>节点项目文档集合：编辑器同时持有多个已登记的画布文档，切换文档即替换画布集合与撤销/重做栈。</para>
/// </summary>
public partial class NodeEditorViewModel
{
    private NodeProjectDocument _activeDocument;
    private NodeProjectDocument _draftDocument;
    private NodeProjectSnapshot? _pendingDraft;
    private long _pendingRevision;

    public NodeProjectDocument DraftDocument => _draftDocument;
    internal Func<Task>? ExportDraftAsync { get; set; }

    private bool HasDraftDocument => ResourcePackage is null && (ActiveDocument == DraftDocument || DraftDocument.IsDirty);

    [RelayCommand(CanExecute = nameof(CanEditGraph))]
    private void ActivateDraft()
    {
        if (CanEditGraph && HasDraftDocument && ActiveDocument != DraftDocument)
        {
            Present(DraftDocument);
        }
    }

    /// <summary>
    /// The open node project documents in open order, bound by the canvas tab strip. The draft canvas is not
    /// included.
    /// <para>当前打开的节点项目文档，按打开顺序排列，供画布标签条绑定。草稿画布不在其中。</para>
    /// </summary>
    public ObservableCollection<NodeProjectDocument> OpenDocuments { get; } = [];

    /// <summary>
    /// The canvas document the editor currently presents; the draft canvas when no node project is open.
    /// <para>编辑器当前呈现的画布文档；未打开节点项目时为草稿画布。</para>
    /// </summary>
    public NodeProjectDocument ActiveDocument => _activeDocument;

    /// <summary>
    /// The active node project name; the draft canvas reports an empty name.
    /// <para>活动节点项目名称；草稿画布返回空名称。</para>
    /// </summary>
    public string ActiveDocumentName => _activeDocument.Name;

    /// <summary>
    /// The display title of the active canvas: the node project name, or the draft label when the name is blank.
    /// <para>活动画布的显示标题：节点项目名称；名称为空时使用草稿标签。</para>
    /// </summary>
    public string ActiveDocumentTitle => string.IsNullOrWhiteSpace(_activeDocument.Name)
        ? LanguageService.Instance.GetString("Node_Draft")
        : _activeDocument.Name;

    /// <summary>
    /// Whether the active document carries canvas edits that have not been persisted yet.
    /// <para>活动文档是否包含尚未持久化的画布编辑。</para>
    /// </summary>
    /// <value><see langword="true"/> while the active canvas differs from the last save.
    /// <para>活动画布与最近一次保存不一致时为 <see langword="true"/>。</para></value>
    public bool IsDirty => _activeDocument.IsDirty;

    /// <summary>
    /// Whether a document or the draft carries unsaved edits.
    /// <para>任一文档或草稿是否包含未保存编辑。</para>
    /// </summary>
    /// <value><see langword="true"/> when at least one document is dirty.
    /// <para>至少一个文档为脏时为 <see langword="true"/>。</para></value>
    public bool HasUnsavedChanges => DraftDocument.IsDirty || OpenDocuments.Any(document => document.IsDirty);

    /// <summary>
    /// Marks the active document dirty after a node, connection, parameter or history edit.
    /// <para>在节点、连接、参数或历史记录发生编辑后把活动文档标记为脏。</para>
    /// </summary>
    public void MarkDirty()
    {
        if (_suppressDirtyTracking)
        {
            return;
        }
        _activeDocument.Revision++;
        if (_activeDocument.IsDirty)
        {
            return;
        }
        _activeDocument.IsDirty = true;
        NotifyDirtyChanged();
    }

    /// <summary>
    /// Clears the dirty flag of the active document after its content was persisted.
    /// <para>活动文档内容持久化后清除其脏标记。</para>
    /// </summary>
    public void MarkSaved()
    {
        if (!_activeDocument.IsDirty)
        {
            return;
        }
        _activeDocument.IsDirty = false;
        NotifyDirtyChanged();
    }

    /// <summary>
    /// Clears the dirty flag of every open node project after the whole solution was persisted. The draft canvas is
    /// not a registered workflow and is never written by a solution save, so its flag stays set.
    /// <para>整个解决方案持久化后清除全部已打开节点项目的脏标记。草稿画布不是已登记的工作流，解决方案保存不会写入它，
    /// 因此其脏标记保持不变。</para>
    /// </summary>
    public void MarkAllSaved() => MarkSaved(CaptureRevisions());

    internal Dictionary<NodeProjectDocument, long> CaptureRevisions()
        => OpenDocuments.ToDictionary(document => document, document => document.Revision);

    internal void MarkSaved(Dictionary<NodeProjectDocument, long> revisions)
    {
        foreach (var document in OpenDocuments)
        {
            if (revisions.TryGetValue(document, out var revision) && document.Revision == revision)
            {
                document.IsDirty = false;
            }
        }
        NotifyDirtyChanged();
    }

    [RelayCommand(CanExecute = nameof(CanEditGraph))]
    private async Task SaveAsync()
    {
        if (!CanEditGraph || ResourcePackage is not null)
        {
            return;
        }
        if (ActiveDocument != DraftDocument)
        {
            await SaveForCloseAsync();
            return;
        }

        var language = LanguageService.Instance;
        var projects = ProjectOperationsService.Instance;
        var owner = DialogService.GetOwnerWindow();
        if (owner is null)
        {
            ExecutionStatus = language.GetString("Node_FilePickerUnavailable");
            return;
        }
        try
        {
            if (projects.CurrentProjectPath is not { Length: > 0 } path)
            {
                ExecutionStatus = language.GetString("Node_DraftNoSolution");
                if (ExportDraftAsync is { } export && await DialogService.ConfirmAsync(owner,
                    language.GetString("Node_Draft"), ExecutionStatus, language.GetString("Node_ExportTemplate"))
                    && ActiveDocument == DraftDocument)
                {
                    await export();
                }
                return;
            }

            var context = ProjectContextService.Instance;
            var name = (await DialogService.InputAsync(owner, language.GetString("Node_DraftName"),
                MenuViewModel.NextNodeProjectName(context)))?.Trim();
            if (string.IsNullOrEmpty(name) || projects.CurrentProjectPath != path || ActiveDocument != DraftDocument)
            {
                return;
            }
            if (name.IndexOfAny(Path.GetInvalidFileNameChars()) >= 0 || name is "." or ".." || name.Length > 255
                || context.NodeProjects.Any(project => string.Equals(project.Name, name, StringComparison.OrdinalIgnoreCase))
                || File.Exists(Path.Combine(context.NodeProjectsDirectory!, name + ".uotannode")))
            {
                ExecutionStatus = language.GetString("Node_DraftInvalidName");
                return;
            }
            var saved = await SaveDraftAsync(name, projects.CreateNodeProjectFromSnapshotAsync);
            ExecutionStatus = language.GetString(saved ? "Node_ProjectSaved" : "Node_SaveIncomplete");
        }
        catch (Exception ex)
        {
            ExecutionStatus = UserError.DescribeAndLog(ex, "NodeEditor", "Node_SaveIncomplete");
        }
    }

    internal async Task<bool> SaveForCloseAsync()
    {
        try
        {
            var saved = CanEditGraph && await ProjectOperationsService.Instance.SaveAsync(saveActiveDocument: false);
            ExecutionStatus = LanguageService.Instance.GetString(saved ? "Node_ProjectSaved" : "Node_SaveIncomplete");
            return saved;
        }
        catch (Exception ex)
        {
            ExecutionStatus = UserError.DescribeAndLog(ex, "NodeEditor", "Node_SaveIncomplete");
            return false;
        }
    }

    internal async Task<bool> SaveDraftAsync(string name, Func<NodeProjectSnapshot, Task<bool>> commit)
    {
        if (ActiveDocument != DraftDocument || _pendingDraft is not null || !CanEditGraph)
        {
            return false;
        }
        var draft = DraftDocument;
        _pendingRevision = draft.Revision;
        _pendingDraft = new NodeProjectSnapshot
        {
            ProjectName = name,
            Nodes = WorkflowPersistenceService.BuildNodeDtos(draft.Nodes),
            Connections = WorkflowPersistenceService.BuildConnectionDtos(draft.Nodes, draft.Connections)
        };
        try
        {
            NotifyDraftSaveChanged();
            return await commit(_pendingDraft) && draft != DraftDocument && !draft.IsDirty;
        }
        finally
        {
            _pendingDraft = null;
            NotifyDraftSaveChanged();
        }
    }

    private void NotifyDraftSaveChanged()
    {
        OnPropertyChanged(nameof(CanRun));
        RunCommand.NotifyCanExecuteChanged();
        PreviewCommand.NotifyCanExecuteChanged();
    }

    internal bool TryPromoteDraft(string name, NodeProjectSnapshot snapshot)
    {
        if (!ReferenceEquals(snapshot, _pendingDraft) || snapshot.ProjectName != name)
        {
            return false;
        }
        var document = DraftDocument;
        document.Name = name;
        document.IsDirty = document.Revision != _pendingRevision;
        _draftDocument = new NodeProjectDocument(string.Empty);
        OnPropertyChanged(nameof(DraftDocument));
        OpenDocument(document);
        return true;
    }

    private void NotifyDirtyChanged()
    {
        OnPropertyChanged(nameof(IsDirty));
        OnPropertyChanged(nameof(HasUnsavedChanges));
    }

    /// <summary>
    /// Opens a document, replacing a same-named one, and presents it as the active canvas.
    /// <para>打开或替换同名文档，并将其呈现为活动画布。</para>
    /// </summary>
    /// <param name="document">The document to open. <para>要打开的文档。</para></param>
    public void OpenDocument(NodeProjectDocument document)
    {
        ArgumentNullException.ThrowIfNull(document);
        EnsureEditable();
        if (FindDocument(document.Name) is { } existing) OpenDocuments.Remove(existing);
        OpenDocuments.Add(document);
        Present(document);
    }

    /// <summary>
    /// Presents an already-open same-named document as the active canvas.
    /// <para>把已打开的同名文档呈现为活动画布。</para>
    /// </summary>
    /// <param name="name">The node project name. <para>节点项目名称。</para></param>
    /// <returns><see langword="true"/> when found and switched. <para>找到并切换时返回 <see langword="true"/>。</para></returns>
    public bool ActivateDocument(string name)
    {
        if (FindDocument(name) is not { } document) return false;
        if (ActiveDocument != document)
        {
            Present(document);
        }
        return true;
    }

    /// <summary>
    /// Closes a node project document: the editor discards its canvas content while the solution keeps the
    /// registration and the file on disk.
    /// <para>关闭一个节点项目文档：编辑器丢弃其画布内容，解决方案仍保留登记与磁盘文件。</para>
    /// </summary>
    /// <param name="name">The node project name. <para>节点项目名称。</para></param>
    /// <returns><see langword="true"/> when a document was closed. <para>确实关闭了文档时返回 <see langword="true"/>。</para></returns>
    public bool CloseDocument(string name)
    {
        if (FindDocument(name) is not { } document) return false;
        EnsureEditable();
        OpenDocuments.Remove(document);
        if (ReferenceEquals(_activeDocument, document))
            Present(OpenDocuments.FirstOrDefault() ?? _draftDocument);
        else
            OnPropertyChanged(nameof(HasUnsavedChanges));
        return true;
    }

    /// <summary>
    /// Closes registered documents without discarding an independent draft.
    /// <para>关闭已登记文档，保留独立草稿。</para>
    /// </summary>
    public void CloseAllDocuments()
    {
        EnsureEditable();
        OpenDocuments.Clear();
        Present(DraftDocument);
    }

    /// <summary>
    /// Gets an open document by name.
    /// <para>按名称取得已打开的文档。</para>
    /// </summary>
    /// <param name="name">The node project name. <para>节点项目名称。</para></param>
    /// <returns>The document, or <see langword="null"/> when it is not open or the name is empty.
    /// <para>找到的文档；未打开或空名称时为 <see langword="null"/>。</para></returns>
    public NodeProjectDocument? FindDocument(string name)
        => name.Length == 0 ? null
            : OpenDocuments.FirstOrDefault(owned => string.Equals(owned.Name, name, StringComparison.OrdinalIgnoreCase));

    private void Present(NodeProjectDocument document)
    {
        EnsureEditable();
        if (ActiveDocument != document || document == DraftDocument)
        {
            ResetDocumentResults();
            _nextNodeLocation = DefaultNodeLocation;
        }
        _suppressDirtyTracking = true;
        try
        {
            _activeDocument.IsActive = false;
            _activeDocument = document;
            document.IsActive = true;
            Nodes = document.Nodes;
            Connections = document.Connections;
        }
        finally
        {
            _suppressDirtyTracking = false;
        }
        _undoStack = document.UndoStack;
        _redoStack = document.RedoStack;
        OnPropertyChanged(nameof(ActiveDocument));
        OnPropertyChanged(nameof(ActiveDocumentName));
        OnPropertyChanged(nameof(ActiveDocumentTitle));
        OnPropertyChanged(nameof(CanUndo));
        OnPropertyChanged(nameof(CanRedo));
        OnPropertyChanged(nameof(CanCollapseExpandedComposite));
        UndoEditCommand.NotifyCanExecuteChanged();
        RedoEditCommand.NotifyCanExecuteChanged();
        CollapseCompositeCommand.NotifyCanExecuteChanged();
        NotifyDirtyChanged();
    }
}