using Avalonia;
using Avalonia.Collections;
using Avalonia.VisualTree;
using NodifyM.Avalonia.Controls;
using NodifyM.Avalonia.Events;
using UotanStudio.Workflow.Nodes;

namespace UotanStudio.Views.Nodes;

/// <summary>Styles the original Nodify curve without changing its anchors or hit testing.
/// <para>为原生 Nodify 曲线设置样式，不改变锚点或命中检测。</para>
/// </summary>
public sealed class NodeWireConnection : Connection
{
    /// <summary>Identifies the output port supplying the wire type.<para>标识决定连线类型的输出端口。</para></summary>
    public static readonly StyledProperty<NodeConnectorViewModel?> OutputPortProperty =
        AvaloniaProperty.Register<NodeWireConnection, NodeConnectorViewModel?>(nameof(OutputPort));

    /// <summary>Identifies the selection state.<para>标识选中状态。</para></summary>
    public static readonly StyledProperty<bool> IsWireSelectedProperty =
        AvaloniaProperty.Register<NodeWireConnection, bool>(nameof(IsWireSelected));

    /// <summary>Gets or sets the output port.<para>获取或设置输出端口。</para></summary>
    public NodeConnectorViewModel? OutputPort
    {
        get => GetValue(OutputPortProperty);
        set => SetValue(OutputPortProperty, value);
    }

    /// <summary>Gets or sets whether the wire is selected.<para>获取或设置连线是否选中。</para></summary>
    public bool IsWireSelected
    {
        get => GetValue(IsWireSelectedProperty);
        set => SetValue(IsWireSelectedProperty, value);
    }

    /// <inheritdoc />
    protected override Type StyleKeyOverride => typeof(Connection);

    /// <inheritdoc />
    protected override void OnPropertyChanged(AvaloniaPropertyChangedEventArgs change)
    {
        base.OnPropertyChanged(change);
        if (change.Property == OutputPortProperty || change.Property == IsWireSelectedProperty)
        {
            var style = NodeWireStyle.For(OutputPort, IsWireSelected);
            StrokeThickness = style.Thickness;
            if (change.Property == OutputPortProperty)
            {
                StrokeDashArray = style.Dashes;
                ArrowSize = style.ArrowSize;
                InvalidateGeometry();
            }
        }
    }
}

/// <summary>Applies wire styling to the cached Nodify preview, including drags from inputs.
/// <para>为缓存的 Nodify 预览应用连线样式，支持从输入端反向拖线。</para>
/// </summary>
public sealed class NodeWirePreview : PendingConnection
{
    /// <inheritdoc />
    protected override Type StyleKeyOverride => typeof(PendingConnection);

    /// <inheritdoc />
    protected override void OnPendingConnectionStarted(object? sender, PendingConnectionEventArgs e)
    {
        base.OnPendingConnectionStarted(sender, e);
        if (!IsVisible || Source is not NodeConnectorViewModel port)
        {
            return;
        }

        var style = NodeWireStyle.For(port);
        StrokeThickness = style.Thickness;
        StrokeDashArray = style.Dashes;
        Direction = style.Direction;

        if (this.FindDescendantOfType<Connection>() is { } curve)
        {
            curve.ArrowSize = style.ArrowSize;
            curve.ArrowEnds = style.ArrowEnds;
        }
    }
}

internal readonly record struct NodeWireStyle(double Thickness, Size ArrowSize, bool IsFlow, bool FromInput)
{
    internal AvaloniaList<double>? Dashes => IsFlow ? null : [4, 3];
    internal ConnectionDirection Direction => FromInput ? ConnectionDirection.Backward : ConnectionDirection.Forward;
    internal ArrowHeadEnds ArrowEnds => FromInput ? ArrowHeadEnds.Start : ArrowHeadEnds.End;

    internal static double ThicknessFor(bool flow, bool selected)
        => (flow ? 3.5 : 1.75) + (selected ? 1.25 : 0);

    internal static Size ArrowSizeFor(bool flow)
        => flow ? new Size(12, 10) : new Size(7, 6);

    internal static NodeWireStyle For(NodeConnectorViewModel? port, bool selected = false)
    {
        var flow = port?.PortType == NodePortType.Flow;
        return new NodeWireStyle(ThicknessFor(flow, selected), ArrowSizeFor(flow), flow, port?.IsInput == true);
    }
}