using Avalonia;
using UotanStudio.Services.Interactions;
using UotanStudio.ViewModels.Nodes;

namespace UotanStudio.Views.Nodes;

public partial class NodeEditorView
{
    private NodeEditorViewModel? _interactionEditor;
    private bool _interactionAttached;

    protected override void OnAttachedToVisualTree(VisualTreeAttachmentEventArgs e)
    {
        base.OnAttachedToVisualTree(e);
        _interactionAttached = true;
        BindInteractionHost();
        AttachExecutionLogPresentation();
        ScheduleCanvasViewportSync();
    }

    protected override void OnDetachedFromVisualTree(VisualTreeAttachmentEventArgs e)
    {
        _interactionAttached = false;
        BindInteractionHost();
        DetachExecutionLogPresentation();
        base.OnDetachedFromVisualTree(e);
    }

    protected override void OnDataContextChanged(EventArgs e)
    {
        base.OnDataContextChanged(e);
        BindInteractionHost();
        if (_interactionAttached)
        {
            BindExecutionLogModel();
        }
    }

    private void BindInteractionHost()
    {
        if (_interactionEditor is not null)
        {
            _interactionEditor.ViewportRequested -= OnViewportRequested;
            _interactionEditor.InsertionLocationProvider = null;
            if (_interactionEditor.ExportDraftAsync == ExportDraftAsync)
            {
                _interactionEditor.ExportDraftAsync = null;
            }
            if (_interactionEditor.ImportTemplateHandler == ImportTemplateAsync)
            {
                _interactionEditor.ImportTemplateHandler = null;
            }
            if (_interactionEditor.ExportCompositeHandler == ExportCompositeAsync)
            {
                _interactionEditor.ExportCompositeHandler = null;
            }
            if (_interactionEditor.EncapsulateHandler == EncapsulateAsync)
            {
                _interactionEditor.EncapsulateHandler = null;
            }
        }
        if (_interactionEditor is not null && ReferenceEquals(_interactionEditor.Interactions, WorkflowInteractionHost.Desktop))
        {
            _interactionEditor.Interactions = UnsupportedWorkflowInteractionService.Instance;
        }
        _interactionEditor = _interactionAttached ? DataContext as NodeEditorViewModel : null;
        if (_interactionEditor is not null)
        {
            _interactionEditor.ViewportRequested += OnViewportRequested;
            _interactionEditor.InsertionLocationProvider = GetInsertionLocation;
            _interactionEditor.ExportDraftAsync = ExportDraftAsync;
            _interactionEditor.ImportTemplateHandler = ImportTemplateAsync;
            _interactionEditor.ExportCompositeHandler = ExportCompositeAsync;
            _interactionEditor.EncapsulateHandler = EncapsulateAsync;
        }
        if (_interactionEditor is not null && ReferenceEquals(_interactionEditor.Interactions, UnsupportedWorkflowInteractionService.Instance))
        {
            _interactionEditor.Interactions = WorkflowInteractionHost.Desktop;
        }
    }
}