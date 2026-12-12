using Avalonia;
using Avalonia.Controls;
using Avalonia.Input;
using Avalonia.Layout;
using Avalonia.Media;
using UotanStudio.UiAbstractions;

namespace UotanStudio.Views.Shell;

/// <summary>
/// A non-fullscreen child surface hosted inside the shell's own visual tree, with a caption bar the user can
/// drag and a corner grip the user can resize.
/// <para>承载在 Shell 自身视觉树内的非全屏子表面，具备用户可拖拽的标题栏与可缩放的角落手柄。</para>
/// </summary>
/// <remarks>
/// The surface is a <see cref="Border"/> and never a <see cref="Window"/>: nothing here asks the platform for a
/// second top level, which is what keeps a single-window host (mobile) from failing on the second window. The
/// window it represents is positioned through <see cref="Canvas"/> attached properties, so the parent must be a
/// <see cref="Canvas"/>; a parent that is not a canvas leaves the drag inert instead of throwing.
/// <para>本表面是 <see cref="Border"/> 而非 <see cref="Window"/>：此处绝不向平台申请第二个顶层，这正是单窗口宿主
/// （移动端）不会因第二个窗口而失败的原因。它代表的窗口经 <see cref="Canvas"/> 附加属性定位，因此父级必须是
/// <see cref="Canvas"/>；父级不是画布时拖拽变为无效，而不是抛出异常。</para>
/// </remarks>
public sealed class MdiChildWindow : Border
{
    /// <summary>The width a newly presented child surface starts with.
    /// <para>新呈现的子表面起始宽度。</para></summary>
    public const double DefaultWidth = 560;

    /// <summary>The height a newly presented child surface starts with.
    /// <para>新呈现的子表面起始高度。</para></summary>
    public const double DefaultHeight = 400;

    /// <summary>The smallest width the user can resize the surface to.
    /// <para>用户可将表面缩放到的最小宽度。</para></summary>
    public const double MinimumWidth = 260;

    /// <summary>The smallest height the user can resize the surface to.
    /// <para>用户可将表面缩放到的最小高度。</para></summary>
    public const double MinimumHeight = 160;

    private const double ResizeGripSize = 14;

    private readonly IPresentable _presentable;
    private readonly TextBlock _caption;
    private readonly Border _captionBar;
    private readonly Border _resizeGrip;
    private readonly ContentControl _contentHost;

    private Point _pointerOrigin;
    private Point _windowOrigin;
    private Size _sizeOrigin;
    private bool _dragging;
    private bool _resizing;

    /// <summary>
    /// Initializes a child surface around <paramref name="presentable"/>.
    /// <para>围绕 <paramref name="presentable"/> 初始化子表面。</para>
    /// </summary>
    /// <param name="presentable">The surface to host. <para>要承载的表面。</para></param>
    /// <exception cref="ArgumentNullException">Thrown when <paramref name="presentable"/> is null.
    /// <para><paramref name="presentable"/> 为 null 时抛出。</para></exception>
    public MdiChildWindow(IPresentable presentable)
    {
        ArgumentNullException.ThrowIfNull(presentable);
        _presentable = presentable;

        Width = DefaultWidth;
        Height = DefaultHeight;
        MinWidth = MinimumWidth;
        MinHeight = MinimumHeight;
        ClipToBounds = true;
        CornerRadius = new CornerRadius(8);
        BorderThickness = new Thickness(1);
        BorderBrush = ThemeBrush("MdiChildBorderBrush", Color.FromArgb(0x40, 0x80, 0x80, 0x80));
        Background = ThemeBrush("MdiChildBackgroundBrush", Color.FromArgb(0xF2, 0x1E, 0x1E, 0x1E));

        _caption = new TextBlock
        {
            Text = presentable.Title,
            VerticalAlignment = VerticalAlignment.Center,
            Margin = new Thickness(10, 0, 8, 0),
            TextTrimming = TextTrimming.CharacterEllipsis,
        };

        var closeButton = new Button
        {
            Content = "✕",
            Width = 30,
            Height = 26,
            Padding = new Thickness(0),
            HorizontalContentAlignment = HorizontalAlignment.Center,
            VerticalContentAlignment = VerticalAlignment.Center,
            IsVisible = presentable.CanClose,
            Background = Brushes.Transparent,
            BorderThickness = new Thickness(0),
        };
        closeButton.Click += (_, _) => CloseRequested?.Invoke(this, EventArgs.Empty);

        var captionContent = new DockPanel { LastChildFill = true };
        DockPanel.SetDock(closeButton, Avalonia.Controls.Dock.Right);
        captionContent.Children.Add(closeButton);
        captionContent.Children.Add(_caption);

        _captionBar = new Border
        {
            Child = captionContent,
            Height = 32,
            Cursor = new Cursor(StandardCursorType.SizeAll),
            BorderThickness = new Thickness(0, 0, 0, 1),
            BorderBrush = ThemeBrush("MdiChildBorderBrush", Color.FromArgb(0x40, 0x80, 0x80, 0x80)),
        };
        _captionBar.PointerPressed += OnCaptionPressed;
        _captionBar.PointerMoved += OnCaptionMoved;
        _captionBar.PointerReleased += OnCaptionReleased;

        _contentHost = new ContentControl
        {
            Content = presentable.Content,
            HorizontalContentAlignment = HorizontalAlignment.Stretch,
            VerticalContentAlignment = VerticalAlignment.Stretch,
        };

        _resizeGrip = new Border
        {
            Width = ResizeGripSize,
            Height = ResizeGripSize,
            HorizontalAlignment = HorizontalAlignment.Right,
            VerticalAlignment = VerticalAlignment.Bottom,
            Background = Brushes.Transparent,
            Cursor = new Cursor(StandardCursorType.BottomRightCorner),
            IsHitTestVisible = true,
        };
        _resizeGrip.PointerPressed += OnGripPressed;
        _resizeGrip.PointerMoved += OnGripMoved;
        _resizeGrip.PointerReleased += OnGripReleased;

        var body = new Panel();
        body.Children.Add(_contentHost);
        body.Children.Add(_resizeGrip);

        var layout = new Grid
        {
            RowDefinitions = new RowDefinitions("Auto,*"),
        };
        layout.Children.Add(_captionBar);
        Grid.SetRow(_captionBar, 0);
        layout.Children.Add(body);
        Grid.SetRow(body, 1);

        Child = layout;
        BoxShadow = new BoxShadows(new BoxShadow
        {
            Blur = 24,
            OffsetX = 0,
            OffsetY = 8,
            Color = Color.FromArgb(0x66, 0, 0, 0),
        });
    }

    /// <summary>
    /// Raised when the user asks to close the surface through its caption bar.
    /// <para>用户经标题栏请求关闭该表面时触发。</para>
    /// </summary>
    public event EventHandler? CloseRequested;

    /// <summary>
    /// Gets the surface this window hosts.
    /// <para>获取本窗口承载的表面。</para>
    /// </summary>
    public IPresentable Presentable => _presentable;

    /// <summary>
    /// Gets or sets the caption bar text, so a host can retitle a live surface.
    /// <para>获取或设置标题栏文本，使宿主可以重命名活动的表面。</para>
    /// </summary>
    public string Caption
    {
        get => _caption.Text ?? string.Empty;
        set => _caption.Text = value;
    }

    /// <summary>
    /// Places the surface at <paramref name="x"/>,<paramref name="y"/> inside its canvas.
    /// <para>把表面放到其画布内的 <paramref name="x"/>、<paramref name="y"/> 处。</para>
    /// </summary>
    /// <param name="x">The horizontal offset in the canvas. <para>画布内的水平偏移。</para></param>
    /// <param name="y">The vertical offset in the canvas. <para>画布内的垂直偏移。</para></param>
    public void PlaceAt(double x, double y)
    {
        Canvas.SetLeft(this, x);
        Canvas.SetTop(this, y);
    }

    private void OnCaptionPressed(object? sender, PointerPressedEventArgs e)
    {
        if (!e.GetCurrentPoint(this).Properties.IsLeftButtonPressed || Parent is not Canvas)
        {
            return;
        }

        _dragging = true;
        _pointerOrigin = e.GetPosition(Parent as Visual);
        _windowOrigin = new Point(Canvas.GetLeft(this), Canvas.GetTop(this));
        e.Pointer.Capture(_captionBar);
        e.Handled = true;
    }

    private void OnCaptionMoved(object? sender, PointerEventArgs e)
    {
        if (!_dragging || Parent is not Canvas canvas)
        {
            return;
        }

        var current = e.GetPosition(canvas);
        var left = _windowOrigin.X + (current.X - _pointerOrigin.X);
        var top = _windowOrigin.Y + (current.Y - _pointerOrigin.Y);

        var maxLeft = Math.Max(0, canvas.Bounds.Width - MinWidth);
        var maxTop = Math.Max(0, canvas.Bounds.Height - MinHeight);
        Canvas.SetLeft(this, Math.Clamp(left, 0, maxLeft));
        Canvas.SetTop(this, Math.Clamp(top, 0, maxTop));
        e.Handled = true;
    }

    private void OnCaptionReleased(object? sender, PointerReleasedEventArgs e)
    {
        if (!_dragging)
        {
            return;
        }

        _dragging = false;
        e.Pointer.Capture(null);
        e.Handled = true;
    }

    private void OnGripPressed(object? sender, PointerPressedEventArgs e)
    {
        if (!e.GetCurrentPoint(this).Properties.IsLeftButtonPressed || Parent is not Canvas)
        {
            return;
        }

        _resizing = true;
        _pointerOrigin = e.GetPosition(Parent as Visual);
        _sizeOrigin = new Size(double.IsNaN(Width) ? Bounds.Width : Width, double.IsNaN(Height) ? Bounds.Height : Height);
        e.Pointer.Capture(_resizeGrip);
        e.Handled = true;
    }

    private void OnGripMoved(object? sender, PointerEventArgs e)
    {
        if (!_resizing || Parent is not Canvas canvas)
        {
            return;
        }

        var current = e.GetPosition(canvas);
        Width = Math.Max(MinimumWidth, _sizeOrigin.Width + (current.X - _pointerOrigin.X));
        Height = Math.Max(MinimumHeight, _sizeOrigin.Height + (current.Y - _pointerOrigin.Y));
        e.Handled = true;
    }

    private void OnGripReleased(object? sender, PointerReleasedEventArgs e)
    {
        if (!_resizing)
        {
            return;
        }

        _resizing = false;
        e.Pointer.Capture(null);
        e.Handled = true;
    }

    private static IBrush ThemeBrush(string key, Color fallback) =>
        Application.Current?.TryGetResource(key, null, out var found) == true && found is IBrush brush
            ? brush
            : new SolidColorBrush(fallback);
}