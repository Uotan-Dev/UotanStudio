using System.Collections;
using Avalonia;
using Avalonia.Controls;
using Avalonia.Controls.Primitives;
using Avalonia.Media;
using Avalonia.VisualTree;
using NodifyM.Avalonia.Controls;

namespace UotanStudio.Views.Nodes;

/// <summary>Hosts the single connection layer inside the node editor template and keeps it supplied with connections and brush.
/// <para>在节点编辑器模板内托管单个连线层，并持续为其提供连线集合与画刷。</para>
/// </summary>
internal sealed class NodeCanvas : NodifyEditor
{
    public static readonly StyledProperty<IEnumerable?> ConnectionSourceProperty =
        AvaloniaProperty.Register<NodeCanvas, IEnumerable?>(nameof(ConnectionSource));

    public static readonly StyledProperty<IBrush?> ConnectionStrokeProperty =
        AvaloniaProperty.Register<NodeCanvas, IBrush?>(nameof(ConnectionStroke));

    public static readonly StyledProperty<IBrush?> AlignmentStrokeProperty =
        AvaloniaProperty.Register<NodeCanvas, IBrush?>(nameof(AlignmentStroke));

    private NodeConnectionLayer? _connectionLayer;
    private NodeAlignmentLayer? _alignmentLayer;

    /// <inheritdoc />
    protected override Type StyleKeyOverride => typeof(NodifyEditor);

    /// <summary>Gets or sets the connection collection rendered by the canvas. <para>获取或设置画布渲染的连线集合。</para></summary>
    public IEnumerable? ConnectionSource
    {
        get => GetValue(ConnectionSourceProperty);
        set => SetValue(ConnectionSourceProperty, value);
    }

    /// <summary>Gets or sets the wire brush. <para>获取或设置连线画刷。</para></summary>
    public IBrush? ConnectionStroke
    {
        get => GetValue(ConnectionStrokeProperty);
        set => SetValue(ConnectionStrokeProperty, value);
    }

    /// <summary>Gets or sets the alignment guide brush. <para>获取或设置对齐辅助线画刷。</para></summary>
    public IBrush? AlignmentStroke
    {
        get => GetValue(AlignmentStrokeProperty);
        set => SetValue(AlignmentStrokeProperty, value);
    }

    protected override void OnApplyTemplate(TemplateAppliedEventArgs e)
    {
        base.OnApplyTemplate(e);
        _connectionLayer ??= new NodeConnectionLayer
        {
            IsHitTestVisible = false,
            Focusable = false,
            ZIndex = -1,
        };
        _alignmentLayer ??= new NodeAlignmentLayer
        {
            IsHitTestVisible = false,
            Focusable = false,
            ZIndex = 2,
        };
        var root = FindRootCanvas();
        if (root is null)
        {
            return;
        }

        if (!ReferenceEquals(_connectionLayer.GetVisualParent(), root))
        {
            if (_connectionLayer.GetVisualParent() is Panel previous)
            {
                previous.Children.Remove(_connectionLayer);
            }

            root.Children.Insert(0, _connectionLayer);
        }

        if (!ReferenceEquals(_alignmentLayer.GetVisualParent(), root))
        {
            if (_alignmentLayer.GetVisualParent() is Panel previous)
            {
                previous.Children.Remove(_alignmentLayer);
            }

            root.Children.Add(_alignmentLayer);
        }

        _connectionLayer.Configure(this, ConnectionSource, ConnectionStroke);
        _alignmentLayer.Configure(this, AlignmentLine as CoalescedAlignmentLineList, AlignmentStroke);
    }

    protected override void OnPropertyChanged(AvaloniaPropertyChangedEventArgs change)
    {
        base.OnPropertyChanged(change);
        if (_connectionLayer is null || _alignmentLayer is null)
        {
            return;
        }

        if (change.Property == ConnectionSourceProperty)
        {
            _connectionLayer.SetConnections(ConnectionSource);
        }
        else if (change.Property == ConnectionStrokeProperty)
        {
            _connectionLayer.Stroke = ConnectionStroke;
        }
        else if (change.Property == AlignmentStrokeProperty)
        {
            _alignmentLayer.Stroke = AlignmentStroke;
        }
        else if (change.Property == AlignmentLineProperty)
        {
            _alignmentLayer.SetGuides(AlignmentLine as CoalescedAlignmentLineList);
        }
    }

    private Canvas? FindRootCanvas()
    {
        foreach (var child in this.GetVisualChildren())
        {
            if (child is Border { Child: Canvas canvas })
            {
                return canvas;
            }
        }

        foreach (var descendant in this.GetVisualDescendants())
        {
            if (descendant is Canvas canvas)
            {
                return canvas;
            }
        }

        return null;
    }
}