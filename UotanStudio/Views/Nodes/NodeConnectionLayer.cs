using System.Collections;
using System.Collections.Specialized;
using System.ComponentModel;
using Avalonia;
using Avalonia.Controls;
using Avalonia.Media;
using Avalonia.Media.Immutable;
using Avalonia.VisualTree;
using NodifyM.Avalonia.Controls;
using UotanStudio.Workflow.Nodes;

namespace UotanStudio.Views.Nodes;

/// <summary>Draws every canvas connection in one cached layer so moving anchors never invalidates layout or rebuilds unchanged wires.
/// <para>在单个缓存层中绘制画布全部连线，使锚点移动不会触发布局失效，也不会重建未变化的连线。</para>
/// </summary>
internal sealed class NodeConnectionLayer : Control
{
    private static readonly ImmutableDashStyle DataDashStyle = new([4d, 3d], 0);

    private readonly List<NodeConnectionViewModel> _current = [];
    private readonly List<WireEntry> _entries = [];
    private readonly HashSet<NodeConnectorViewModel> _connectors = [];
    private NodifyEditor? _editor;
    private IEnumerable? _connectionSource;
    private INotifyCollectionChanged? _collection;
    private IBrush? _stroke;
    private ImmutableDashStyle? _dashStyle;
    private IPen? _flowPen;
    private IPen? _flowSelectedPen;
    private IPen? _dataPen;
    private IPen? _dataSelectedPen;
    private bool _pensDirty = true;
    private bool _subscribed;

    /// <summary>Gets or sets the wire brush. <para>获取或设置连线画刷。</para></summary>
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
            _pensDirty = true;
            InvalidateVisual();
        }
    }

    public void Configure(NodifyEditor editor, IEnumerable? connections, IBrush? stroke)
    {
        if (!ReferenceEquals(_editor, editor))
        {
            if (_subscribed && _editor is not null)
            {
                _editor.PropertyChanged -= OnEditorPropertyChanged;
            }

            _editor = editor;
            if (_subscribed)
            {
                _editor.PropertyChanged += OnEditorPropertyChanged;
            }
        }

        Stroke = stroke;
        SetConnections(connections);
    }

    public void SetConnections(IEnumerable? connections)
    {
        if (ReferenceEquals(_connectionSource, connections))
        {
            return;
        }

        if (_subscribed && _collection is not null)
        {
            _collection.CollectionChanged -= OnConnectionsCollectionChanged;
        }

        if (_subscribed)
        {
            UnsubscribeItems();
        }

        _connectionSource = connections;
        _collection = connections as INotifyCollectionChanged;
        if (_subscribed && _collection is not null)
        {
            _collection.CollectionChanged += OnConnectionsCollectionChanged;
        }

        RefreshEntries();
    }

    protected override void OnAttachedToVisualTree(VisualTreeAttachmentEventArgs e)
    {
        base.OnAttachedToVisualTree(e);
        if (this.GetVisualParent() is Control parent)
        {
            parent.SizeChanged += OnParentSizeChanged;
            UpdateLayerSize();
        }

        Subscribe();
    }

    protected override void OnDetachedFromVisualTree(VisualTreeAttachmentEventArgs e)
    {
        if (this.GetVisualParent() is Control parent)
        {
            parent.SizeChanged -= OnParentSizeChanged;
        }

        Unsubscribe();
        base.OnDetachedFromVisualTree(e);
    }

    public override void Render(DrawingContext context)
    {
        base.Render(context);
        if (_editor is null || _stroke is null || _entries.Count == 0)
        {
            return;
        }

        EnsurePens();
        using (context.PushTransform(Matrix.CreateTranslation(_editor.OffsetX, _editor.OffsetY)))
        {
            for (var index = 0; index < _entries.Count; index++)
            {
                var entry = _entries[index];
                var connection = entry.Connection;
                var source = connection.Source;
                var target = connection.Target;
                if (source is null || target is null)
                {
                    continue;
                }

                var isFlow = source.PortType == NodePortType.Flow;
                var arrowSize = NodeWireStyle.ArrowSizeFor(isFlow);
                var sourceAnchor = source.Anchor;
                var targetAnchor = target.Anchor;
                if (entry.Geometry is null
                    || entry.SourceAnchor != sourceAnchor
                    || entry.TargetAnchor != targetAnchor
                    || entry.ArrowSize != arrowSize)
                {
                    entry.SourceAnchor = sourceAnchor;
                    entry.TargetAnchor = targetAnchor;
                    entry.ArrowSize = arrowSize;
                    entry.Geometry = BuildGeometry(sourceAnchor, targetAnchor, arrowSize);
                }

                context.DrawGeometry(_stroke, GetPen(isFlow, connection.IsSelected), entry.Geometry);
            }
        }
    }

    private void Subscribe()
    {
        if (_subscribed)
        {
            return;
        }

        _subscribed = true;
        if (_editor is not null)
        {
            _editor.PropertyChanged += OnEditorPropertyChanged;
        }

        if (_collection is not null)
        {
            _collection.CollectionChanged += OnConnectionsCollectionChanged;
        }

        SubscribeItems();
        InvalidateVisual();
    }

    private void Unsubscribe()
    {
        if (!_subscribed)
        {
            return;
        }

        _subscribed = false;
        if (_editor is not null)
        {
            _editor.PropertyChanged -= OnEditorPropertyChanged;
        }

        if (_collection is not null)
        {
            _collection.CollectionChanged -= OnConnectionsCollectionChanged;
        }

        UnsubscribeItems();
    }

    private void SubscribeItems()
    {
        for (var index = 0; index < _current.Count; index++)
        {
            var connection = _current[index];
            connection.PropertyChanged += OnConnectionPropertyChanged;
            if (connection.Source is { } source && _connectors.Add(source))
            {
                source.PropertyChanged += OnConnectorPropertyChanged;
            }

            if (connection.Target is { } target && _connectors.Add(target))
            {
                target.PropertyChanged += OnConnectorPropertyChanged;
            }
        }
    }

    private void UnsubscribeItems()
    {
        for (var index = 0; index < _current.Count; index++)
        {
            _current[index].PropertyChanged -= OnConnectionPropertyChanged;
        }

        foreach (var connector in _connectors)
        {
            connector.PropertyChanged -= OnConnectorPropertyChanged;
        }

        _connectors.Clear();
    }

    private void RefreshEntries()
    {
        if (_subscribed)
        {
            UnsubscribeItems();
        }

        _current.Clear();
        if (_connectionSource is not null)
        {
            foreach (var item in _connectionSource)
            {
                if (item is NodeConnectionViewModel connection)
                {
                    _current.Add(connection);
                }
            }
        }

        _entries.Clear();
        for (var index = 0; index < _current.Count; index++)
        {
            _entries.Add(new WireEntry(_current[index]));
        }

        if (_subscribed)
        {
            SubscribeItems();
        }

        InvalidateVisual();
    }

    private void OnConnectionsCollectionChanged(object? sender, NotifyCollectionChangedEventArgs e) => RefreshEntries();

    private void OnConnectionPropertyChanged(object? sender, PropertyChangedEventArgs e)
    {
        if (e.PropertyName == nameof(NodeConnectionViewModel.IsSelected))
        {
            InvalidateVisual();
        }
        else if (e.PropertyName == nameof(NodeConnectionViewModel.Source)
                 || e.PropertyName == nameof(NodeConnectionViewModel.Target))
        {
            RefreshEntries();
        }
    }

    private void OnConnectorPropertyChanged(object? sender, PropertyChangedEventArgs e)
    {
        if (e.PropertyName == nameof(NodeConnectorViewModel.Anchor))
        {
            InvalidateVisual();
        }
    }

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

    private void EnsurePens()
    {
        if (!_pensDirty)
        {
            return;
        }

        _pensDirty = false;
        if (_stroke is null)
        {
            _flowPen = _flowSelectedPen = _dataPen = _dataSelectedPen = null;
            return;
        }

        var brush = _stroke.ToImmutable();
        _dashStyle ??= DataDashStyle;
        _flowPen = CreatePen(brush, NodeWireStyle.ThicknessFor(flow: true, selected: false), null);
        _flowSelectedPen = CreatePen(brush, NodeWireStyle.ThicknessFor(flow: true, selected: true), null);
        _dataPen = CreatePen(brush, NodeWireStyle.ThicknessFor(flow: false, selected: false), _dashStyle);
        _dataSelectedPen = CreatePen(brush, NodeWireStyle.ThicknessFor(flow: false, selected: true), _dashStyle);
    }

    private IPen GetPen(bool isFlow, bool selected)
    {
        return isFlow
            ? (selected ? _flowSelectedPen! : _flowPen!)
            : (selected ? _dataSelectedPen! : _dataPen!);
    }

    private static IPen CreatePen(IImmutableBrush brush, double thickness, ImmutableDashStyle? dashStyle)
        => new ImmutablePen(brush, thickness, dashStyle, (PenLineCap)0, (PenLineJoin)1, 10.0);

    private static Geometry BuildGeometry(Point sourceAnchor, Point targetAnchor, Size arrowSize)
    {
        const double direction = 1.0;
        const double spacing = 20.0;
        const double connectionOffset = 14.0;
        var source = new Point(sourceAnchor.X + connectionOffset, sourceAnchor.Y);
        var target = new Point(targetAnchor.X - connectionOffset, targetAnchor.Y);
        var curveSource = new Point(source.X + spacing, source.Y);
        var curveTarget = new Point(target.X - spacing, target.Y);
        var delta = target - source;
        var offset = Math.Max(Math.Min(100.0, Math.Abs(delta.Y)), Math.Abs(delta.X) / 2.0);
        offset = Math.Min(100.0 + Math.Sqrt(Math.Abs(delta.X) * 25.0), offset);
        var control = new Vector(offset * direction, 0);
        var geometry = new StreamGeometry();
        using (var context = geometry.Open())
        {
            context.BeginFigure(source, false);
            context.LineTo(curveSource, true);
            context.BeginFigure(curveSource, false);
            context.CubicBezierTo(curveSource + control, curveTarget - control, curveTarget, true);
            context.BeginFigure(curveTarget, false);
            context.LineTo(target, true);
            if (arrowSize.Width > 0 && arrowSize.Height > 0)
            {
                var half = arrowSize.Height / 2.0;
                var baseX = target.X - arrowSize.Width;
                context.BeginFigure(target, true);
                context.LineTo(new Point(baseX, target.Y + half), true);
                context.LineTo(new Point(baseX, target.Y - half), true);
            }

            context.EndFigure(true);
        }

        return geometry;
    }

    private sealed class WireEntry(NodeConnectionViewModel connection)
    {
        public NodeConnectionViewModel Connection { get; } = connection;
        public Point SourceAnchor;
        public Point TargetAnchor;
        public Size ArrowSize;
        public Geometry? Geometry;
    }
}