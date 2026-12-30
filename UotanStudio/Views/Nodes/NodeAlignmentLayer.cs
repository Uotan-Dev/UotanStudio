using Avalonia;
using Avalonia.Controls;
using Avalonia.Media;
using Avalonia.Media.Immutable;
using Avalonia.VisualTree;
using NodifyM.Avalonia.Controls;
using NodifyM.Avalonia.ViewModelBase;

namespace UotanStudio.Views.Nodes;

/// <summary>Draws alignment guides staged by the editor without building per-line visual items.
/// <para>无需构建逐条辅助线视觉项，直接绘制编辑器暂存的对齐辅助线。</para>
/// </summary>
internal sealed class NodeAlignmentLayer : Control
{
    private NodifyEditor? _editor;
    private CoalescedAlignmentLineList? _guides;
    private IBrush? _stroke;
    private IPen? _pen;
    private bool _penDirty = true;
    private bool _attached;

    public IBrush? Stroke
    {
        get => _stroke;
        set
        {
            if (ReferenceEquals(_stroke, value))
            {
                return;
            }

            _stroke = value;
            _penDirty = true;
            InvalidateVisual();
        }
    }

    public void Configure(NodifyEditor editor, CoalescedAlignmentLineList? guides, IBrush? stroke)
    {
        if (!ReferenceEquals(_editor, editor))
        {
            if (_attached && _editor is not null)
            {
                _editor.PropertyChanged -= OnEditorPropertyChanged;
            }

            _editor = editor;
            if (_attached)
            {
                _editor.PropertyChanged += OnEditorPropertyChanged;
            }
        }

        SetGuides(guides);
        Stroke = stroke;
    }

    public void SetGuides(CoalescedAlignmentLineList? guides)
    {
        if (ReferenceEquals(_guides, guides))
        {
            return;
        }

        if (_attached && _guides is not null)
        {
            _guides.Changed -= OnGuidesChanged;
        }

        _guides = guides;
        if (_attached && _guides is not null)
        {
            _guides.Changed += OnGuidesChanged;
        }

        InvalidateVisual();
    }

    protected override void OnAttachedToVisualTree(VisualTreeAttachmentEventArgs e)
    {
        base.OnAttachedToVisualTree(e);
        _attached = true;
        if (this.GetVisualParent() is Control parent)
        {
            parent.SizeChanged += OnParentSizeChanged;
            UpdateLayerSize();
        }

        if (_editor is not null)
        {
            _editor.PropertyChanged += OnEditorPropertyChanged;
        }

        if (_guides is not null)
        {
            _guides.Changed += OnGuidesChanged;
        }
    }

    protected override void OnDetachedFromVisualTree(VisualTreeAttachmentEventArgs e)
    {
        if (this.GetVisualParent() is Control parent)
        {
            parent.SizeChanged -= OnParentSizeChanged;
        }

        _attached = false;
        if (_editor is not null)
        {
            _editor.PropertyChanged -= OnEditorPropertyChanged;
        }

        if (_guides is not null)
        {
            _guides.Changed -= OnGuidesChanged;
        }

        base.OnDetachedFromVisualTree(e);
    }

    public override void Render(DrawingContext context)
    {
        base.Render(context);
        if (_editor is null || _guides is null || _stroke is null || _guides.Guides.Count == 0)
        {
            return;
        }

        if (_penDirty)
        {
            _penDirty = false;
            _pen = _stroke is null
                ? null
                : new ImmutablePen(_stroke.ToImmutable(), 1.0, null, (PenLineCap)0, (PenLineJoin)1, 10.0);
        }

        if (_pen is null)
        {
            return;
        }

        var offset = new Vector(_editor.OffsetX, _editor.OffsetY);
        var guides = _guides.Guides;
        for (var index = 0; index < guides.Count; index++)
        {
            if (guides[index] is AlignmentLineViewModel { IsVisible: true } line)
            {
                context.DrawLine(_pen, line.Start + offset, line.End + offset);
            }
        }
    }

    private void OnGuidesChanged(object? sender, EventArgs e) => InvalidateVisual();

    private void OnEditorPropertyChanged(object? sender, AvaloniaPropertyChangedEventArgs e)
    {
        if (e.Property == NodifyEditor.OffsetXProperty
            || e.Property == NodifyEditor.OffsetYProperty
            || e.Property == NodifyEditor.ZoomProperty
            || e.Property == BoundsProperty)
        {
            InvalidateVisual();
        }
    }

    private void OnParentSizeChanged(object? sender, SizeChangedEventArgs e) => UpdateLayerSize();

    private void UpdateLayerSize()
    {
        if (this.GetVisualParent() is not Control parent)
        {
            return;
        }

        var width = parent.Bounds.Width;
        var height = parent.Bounds.Height;
        if (Math.Abs(Width - width) > 0.5 || Math.Abs(Height - height) > 0.5)
        {
            Width = width;
            Height = height;
            InvalidateVisual();
        }
    }
}