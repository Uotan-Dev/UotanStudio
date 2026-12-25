// Ported from ShadUI (https://github.com/Sylinko/shad-ui), commit 25e463bfe921ac9c41e2f99c60bd6d50e79ff267.
// Tooltip smoothness updates adapted from OpenDevTools.Avalonia (https://github.com/Sylinko/OpenDevTools.Avalonia),
// commit 093f2044d0295a7b4b17acff424343a7bb561d31.
// Copyright (c) 2025 Accountech Business Management Services; Copyright (c) 2026 Sylinko; MIT License.

using System.Diagnostics;
using Avalonia;
using Avalonia.Controls;
using Avalonia.Controls.Presenters;
using Avalonia.Controls.Primitives;
using Avalonia.Controls.Primitives.PopupPositioning;
using Avalonia.Controls.Templates;
using Avalonia.Input;
using Avalonia.Interactivity;
using Avalonia.Layout;
using Avalonia.Media;
using Avalonia.Threading;
using Avalonia.VisualTree;

namespace UotanStudio.Views.ToolTips;

internal enum MorphingToolTipState
{
    Closed,
    PendingOpen,
    Opening,
    Open,
    WarmGrace,
    Closing,
}

/// <summary>
/// Window-scoped independent-<see cref="Popup"/> read-only tooltip service.
/// Reuses standard <see cref="ToolTip"/> attached properties while rendering inside a single persistent,
/// click-through <see cref="Popup"/> whose envelope resizes only at start/end of morph transitions
/// (avoiding per-frame OS window resizes).
/// </summary>
internal sealed class MorphingToolTipService : IDisposable
{
    private const double DefaultMaxWidth = 320.0;
    private const double DefaultMaxCardHeight = 600.0;
    private const double MinCardWidth = 24.0;
    private const double MinCardHeight = 20.0;
    private const int DefaultShowDelayMs = 150;
    private const double DefaultWarmGraceMs = 220.0;
    private const double OpenAnimationDurationMs = 120.0;
    private const double CloseAnimationDurationMs = 95.0;
    private const double CrossFadeDurationMs = 95.0;
    private const double MicroSlideDistance = 4.0;
    private const double OpenScaleFrom = 0.95;
    private const double CloseScaleTo = 0.97;
    private const double SizeEpsilon = 0.1;
    private const double AnchorChangeEpsilon = 0.5;
    private const int OwnershipWalkLimit = 16;

    private static readonly AttachedProperty<MorphingToolTipService?> OwnerServiceProperty =
        AvaloniaProperty.RegisterAttached<Window, MorphingToolTipService?>("OwnerService", typeof(MorphingToolTipService));

    private static readonly Thickness ContentPadding = new(12, 8);

    static MorphingToolTipService()
    {
        InputElement.PointerMovedEvent.AddClassHandler<TopLevel>(OnTopLevelPointerMoved, RoutingStrategies.Tunnel, handledEventsToo: true);
        InputElement.PointerPressedEvent.AddClassHandler<TopLevel>(OnTopLevelPointerPressed, RoutingStrategies.Tunnel, handledEventsToo: true);
        InputElement.PointerWheelChangedEvent.AddClassHandler<TopLevel>(OnTopLevelPointerWheelChanged, RoutingStrategies.Tunnel, handledEventsToo: true);
        InputElement.PointerExitedEvent.AddClassHandler<TopLevel>(OnTopLevelPointerExited, RoutingStrategies.Direct, handledEventsToo: true);
    }

    internal Panel HostPanel => _popupHostPanel;

    internal MorphingToolTipState State => _state;

    internal Control? ActiveTarget => _activeTarget;

    internal object? CurrentContent => _currentContent;

    internal bool IsPopupOpen => _popup.IsOpen;

    internal Rect CurrentVisualBounds => new(_currentVisualTopLeft, _currentCardSize);

    internal Size EnvelopeSize => _envelopeSize;

    internal int PopupResizeCount { get; private set; }

    internal Popup Popup => _popup;

    internal Control OutgoingScope => _outgoingScope;

    internal Control CurrentScope => _currentScope;

    internal Size CurrentContentInnerSize => _currentContentInnerSize;

    internal double CurrentOpacity => _cardHost.Opacity;

    private readonly Window _ownerWindow;
    private readonly Panel _popupHostPanel;
    private readonly Stopwatch _stopwatch = Stopwatch.StartNew();
    private readonly DispatcherTimer _stateTimer;
    private readonly Func<TimeSpan> _monotonicClock;
    private readonly MorphingToolTipService? _previousOwnerService;
    private readonly bool _hadLocalServiceEnabled;
    private readonly bool _previousServiceEnabled;

    private readonly Popup _popup;
    private readonly Panel _envelopeRoot;
    private readonly Border _cardHost;
    private readonly MorphContentPanel _contentLayer;
    private readonly Decorator _outgoingScope;
    private readonly Decorator _currentScope;
    private readonly ContentPresenter _outgoingPresenter;
    private readonly ContentPresenter _currentPresenter;
    private readonly ScaleTransform _cardScale;
    private readonly TranslateTransform _cardMicroOffset;

    private MorphingToolTipState _state = MorphingToolTipState.Closed;
    private TopLevel? _currentAnchorRoot;
    private Control? _trackedTarget;
    private Control? _activeTarget;
    private Control? _pendingTarget;
    private TopLevel? _pendingRoot;
    private object? _pendingContent;
    private Point _pendingPointerPos;

    private object? _currentContent;
    private IDataTemplate? _currentContentTemplate;
    private object? _currentDataContext;
    private Thickness _currentPadding = ContentPadding;
    private double _currentMaxWidth = DefaultMaxWidth;
    private double _currentMaxHeight = DefaultMaxCardHeight;
    private Rect _activeAnchorRect;
    private Point _lastPointerPos;
    private MorphingToolTipEdge _currentEdge = MorphingToolTipEdge.Bottom;

    private Size _envelopeSize;
    private Point _currentVisualTopLeft;
    private Size _currentCardSize;
    private Size _currentContentInnerSize;

    private bool _hasActiveAnimation;
    private bool _isAnimatingGeometry;
    private bool _isAnimatingFade;
    private bool _isAnimatingCrossFade;
    private bool _isMeasuringCard;
    private bool _isDynamicResizePending;
    private bool _isTrackedTargetRefreshPending;
    private TimeSpan _geometryAnimStart;
    private double _geometryAnimDurationMs;
    private Point _fromVisualTopLeft;
    private Point _toVisualTopLeft;
    private Size _fromCardSize;
    private Size _toCardSize;

    private TimeSpan _fadeAnimStart;
    private double _fadeAnimDurationMs;
    private double _fromOpacity;
    private double _toOpacity;
    private double _fromScale;
    private double _toScale;
    private Point _fromMicroOffset;
    private Point _toMicroOffset;

    private TimeSpan _crossFadeStart;
    private bool _hasScheduledDeadline;
    private TimeSpan _scheduledDeadline;
    private bool _isRafPending;
    private bool _isDisposed;

    public MorphingToolTipService(Window ownerWindow, Panel popupHostPanel, Func<TimeSpan>? monotonicClock = null)
    {
        ArgumentNullException.ThrowIfNull(ownerWindow);
        ArgumentNullException.ThrowIfNull(popupHostPanel);

        _ownerWindow = ownerWindow;
        _popupHostPanel = popupHostPanel;
        _monotonicClock = monotonicClock ?? (() => _stopwatch.Elapsed);

        _previousOwnerService = _ownerWindow.GetValue(OwnerServiceProperty);
        _hadLocalServiceEnabled = _ownerWindow.IsSet(ToolTip.ServiceEnabledProperty);
        _previousServiceEnabled = ToolTip.GetServiceEnabled(_ownerWindow);
        ToolTip.SetServiceEnabled(_ownerWindow, false);

        _cardScale = new ScaleTransform(1.0, 1.0);
        _cardMicroOffset = new TranslateTransform(0.0, 0.0);

        _outgoingPresenter = new ContentPresenter
        {
            Padding = ContentPadding,
            IsHitTestVisible = false,
            Focusable = false,
            VerticalAlignment = VerticalAlignment.Stretch,
            HorizontalAlignment = HorizontalAlignment.Stretch,
        };
        TextBlock.SetTextWrapping(_outgoingPresenter, TextWrapping.Wrap);

        _currentPresenter = new ContentPresenter
        {
            Padding = ContentPadding,
            Focusable = false,
            VerticalAlignment = VerticalAlignment.Stretch,
            HorizontalAlignment = HorizontalAlignment.Stretch,
        };
        TextBlock.SetTextWrapping(_currentPresenter, TextWrapping.Wrap);

        // ContentPresenter clears its own local DataContext when presenting a Control, so wrapping each
        // presenter in a Decorator preserves the hovered target's DataContext via normal inheritance.
        _outgoingScope = new Decorator
        {
            IsHitTestVisible = false,
            IsVisible = false,
            Focusable = false,
            Child = _outgoingPresenter,
        };

        _currentScope = new Decorator
        {
            IsHitTestVisible = false,
            Focusable = false,
            Child = _currentPresenter,
        };

        _contentLayer = new MorphContentPanel
        {
            Focusable = false,
            LiveChild = _currentScope,
            ChildMeasured = OnContentChildMeasured,
            Children = { _outgoingScope, _currentScope },
        };

        var transformGroup = new TransformGroup();
        transformGroup.Children.Add(_cardScale);
        transformGroup.Children.Add(_cardMicroOffset);

        // The card is a plain Border so its theme colors come from the existing Semi ToolTip resources.
        _cardHost = new Border
        {
            ClipToBounds = true,
            HorizontalAlignment = HorizontalAlignment.Left,
            VerticalAlignment = VerticalAlignment.Top,
            RenderTransformOrigin = RelativePoint.Center,
            RenderTransform = transformGroup,
            Focusable = false,
            IsHitTestVisible = false,
            Child = _contentLayer,
        };
        _cardHost.Classes.Add("morphing-tooltip-card");

        _envelopeRoot = new Panel
        {
            Background = Brushes.Transparent,
            IsHitTestVisible = false,
            Focusable = false,
            HorizontalAlignment = HorizontalAlignment.Left,
            VerticalAlignment = VerticalAlignment.Top,
            Children = { _cardHost },
        };

        _popup = new Popup
        {
            Placement = PlacementMode.AnchorAndGravity,
            PlacementAnchor = PopupAnchor.TopLeft,
            PlacementGravity = PopupGravity.BottomRight,
            PlacementConstraintAdjustment = PopupPositionerConstraintAdjustment.None,
            PlacementRect = new Rect(0, 0, 1, 1),
            PlacementTarget = _ownerWindow,
            IsLightDismissEnabled = false,
            TakesFocusFromNativeControl = false,
            WindowManagerAddShadowHint = false,
            IsHitTestVisible = false,
            Focusable = false,
            Child = _envelopeRoot,
        };

        _currentAnchorRoot = _ownerWindow;
        _popupHostPanel.Children.Add(_popup);

        _stateTimer = new DispatcherTimer(DispatcherPriority.Input);
        _stateTimer.Tick += OnStateTimerTick;

        _ownerWindow.Deactivated += OnOwnerWindowDeactivated;
        _ownerWindow.PositionChanged += OnOwnerWindowPositionChanged;
        _ownerWindow.PropertyChanged += OnOwnerWindowPropertyChanged;
        _ownerWindow.SetValue(OwnerServiceProperty, this);
    }

    internal void ProcessPointerMove(TopLevel root, Point position, bool isMouseButtonPressed = false)
    {
        if (_isDisposed)
        {
            return;
        }

        if (isMouseButtonPressed)
        {
            DismissImmediately();
            return;
        }

        _lastPointerPos = position;

        var resolved = ResolveTargetAt(root, position);
        if (resolved is null)
        {
            HandleNoTarget();
            return;
        }

        var (target, content) = resolved.Value;
        HandleResolvedTarget(root, target, content, position);
    }

    internal void ProcessPointerLeave()
    {
        if (_isDisposed)
        {
            return;
        }

        HandleNoTarget();
    }

    internal void ProcessPointerPress()
    {
        if (_isDisposed)
        {
            return;
        }

        DismissImmediately();
    }

    internal void ProcessPointerWheel()
    {
        if (_isDisposed)
        {
            return;
        }

        DismissImmediately();
    }

    internal void AdvanceFrame()
    {
        if (_isDisposed)
        {
            return;
        }

        var now = _monotonicClock();
        EvaluateStateTimers(now);
        StepAnimation(now);
    }

    internal void DismissImmediately()
    {
        CancelDeadline();
        StopAllAnimations();
        DetachTrackedTarget();

        _isDynamicResizePending = false;
        _isTrackedTargetRefreshPending = false;
        _contentLayer.UnconstrainedMaxSize = null;
        _pendingTarget = null;
        _pendingRoot = null;
        _pendingContent = null;
        _activeTarget = null;
        _currentContent = null;
        _currentContentTemplate = null;
        _currentDataContext = null;
        _activeAnchorRect = default;
        _state = MorphingToolTipState.Closed;

        _outgoingScope.IsVisible = false;
        ClearPresenter(_outgoingPresenter, _outgoingScope);
        ClearPresenter(_currentPresenter, _currentScope);
        _currentContentInnerSize = default;

        if (_popup.IsOpen)
        {
            _popup.IsOpen = false;
        }

        _currentAnchorRoot = _isDisposed ? null : _ownerWindow;
        _popup.PlacementTarget = _isDisposed ? null : _ownerWindow;
        _envelopeSize = default;
    }

    public void Dispose()
    {
        if (_isDisposed)
        {
            return;
        }

        _isDisposed = true;
        _stateTimer.Tick -= OnStateTimerTick;
        _ownerWindow.Deactivated -= OnOwnerWindowDeactivated;
        _ownerWindow.PositionChanged -= OnOwnerWindowPositionChanged;
        _ownerWindow.PropertyChanged -= OnOwnerWindowPropertyChanged;
        if (ReferenceEquals(_ownerWindow.GetValue(OwnerServiceProperty), this))
        {
            if (_previousOwnerService is not null)
            {
                _ownerWindow.SetValue(OwnerServiceProperty, _previousOwnerService);
            }
            else
            {
                _ownerWindow.ClearValue(OwnerServiceProperty);
            }
        }

        DismissImmediately();
        _popupHostPanel.Children.Remove(_popup);

        if (_hadLocalServiceEnabled)
        {
            ToolTip.SetServiceEnabled(_ownerWindow, _previousServiceEnabled);
        }
        else
        {
            _ownerWindow.ClearValue(ToolTip.ServiceEnabledProperty);
        }
    }

    private static void OnTopLevelPointerMoved(TopLevel topLevel, PointerEventArgs e)
    {
        var service = ResolveOwnerService(topLevel);
        if (service is null || service._isDisposed || service.IsOwnPopupRoot(topLevel))
        {
            return;
        }

        var currentPoint = e.GetCurrentPoint(topLevel);
        var isMouseButtonPressed = currentPoint.Properties.IsLeftButtonPressed
            || currentPoint.Properties.IsRightButtonPressed
            || currentPoint.Properties.IsMiddleButtonPressed;
        service.ProcessPointerMove(topLevel, currentPoint.Position, isMouseButtonPressed);
    }

    private static void OnTopLevelPointerPressed(TopLevel topLevel, PointerPressedEventArgs e)
    {
        var service = ResolveOwnerService(topLevel);
        if (service is null || service._isDisposed)
        {
            return;
        }

        service.ProcessPointerPress();
    }

    private static void OnTopLevelPointerWheelChanged(TopLevel topLevel, PointerWheelEventArgs e)
    {
        var service = ResolveOwnerService(topLevel);
        if (service is null || service._isDisposed)
        {
            return;
        }

        service.ProcessPointerWheel();
    }

    private static void OnTopLevelPointerExited(TopLevel topLevel, PointerEventArgs e)
    {
        var service = ResolveOwnerService(topLevel);
        if (service is null || service._isDisposed || service.IsOwnPopupRoot(topLevel))
        {
            return;
        }

        service.ProcessPointerLeave();
    }

    private bool IsOwnPopupRoot(TopLevel topLevel)
    {
        return TopLevel.GetTopLevel(_envelopeRoot) is PopupRoot ownPopupRoot
            && ReferenceEquals(topLevel, ownPopupRoot);
    }

    private static MorphingToolTipService? ResolveOwnerService(TopLevel topLevel)
    {
        var current = topLevel;
        for (var i = 0; i < OwnershipWalkLimit; i++)
        {
            if (current is Window window)
            {
                return window.GetValue(OwnerServiceProperty);
            }

            if (current is not PopupRoot { ParentTopLevel: { } parentTopLevel })
            {
                return null;
            }

            current = parentTopLevel;
        }

        return null;
    }

    private void HandleNoTarget()
    {
        if (_state == MorphingToolTipState.PendingOpen)
        {
            CancelDeadline();
            DetachTrackedTarget();
            _pendingTarget = null;
            _pendingRoot = null;
            _pendingContent = null;
            _state = MorphingToolTipState.Closed;
            return;
        }

        if (_state is MorphingToolTipState.Opening or MorphingToolTipState.Open)
        {
            EnterWarmGrace(GetGraceDelayMs(_activeTarget));
        }
    }

    private void HandleResolvedTarget(TopLevel root, Control target, object content, Point pointerPos)
    {
        if (ReferenceEquals(target, _activeTarget)
            && Equals(content, _currentContent)
            && ReferenceEquals(ResolveContentTemplate(target), _currentContentTemplate))
        {
            CancelDeadline();
            if (_state is MorphingToolTipState.Opening or MorphingToolTipState.Open
                && HasAnchorRectChanged(GetAnchorRectInRoot(target, root)))
            {
                PerformWarmSwitch(root, target, content, pointerPos);
                return;
            }

            if (_state == MorphingToolTipState.WarmGrace)
            {
                _state = MorphingToolTipState.Open;
            }
            else if (_state == MorphingToolTipState.Closing)
            {
                StartFadeToOpen(isColdOpen: false);
                _state = MorphingToolTipState.Open;
                ScheduleAnimationFrame();
            }

            return;
        }

        if (_state is MorphingToolTipState.Closed or MorphingToolTipState.PendingOpen)
        {
            if (ReferenceEquals(target, _pendingTarget) && Equals(content, _pendingContent) && _state == MorphingToolTipState.PendingOpen)
            {
                _pendingPointerPos = pointerPos;
                return;
            }

            _pendingTarget = target;
            _pendingRoot = root;
            _pendingContent = content;
            _pendingPointerPos = pointerPos;
            _state = MorphingToolTipState.PendingOpen;
            AttachTrackedTarget(target);

            var showDelay = ResolveShowDelay(target);
            if (showDelay <= 0)
            {
                CancelDeadline();
                OpenCold(root, target, content, pointerPos);
            }
            else
            {
                ScheduleDeadline(_monotonicClock() + TimeSpan.FromMilliseconds(showDelay));
            }

            return;
        }

        // Opening, Open, WarmGrace, or Closing -> warm switch!
        CancelDeadline();

        if (!ReferenceEquals(root, _currentAnchorRoot))
        {
            DismissImmediately();
            OpenCold(root, target, content, pointerPos);
            return;
        }

        PerformWarmSwitch(root, target, content, pointerPos);
    }

    private void OpenCold(TopLevel root, Control target, object content, Point pointerPos)
    {
        _pendingTarget = null;
        _pendingRoot = null;
        _pendingContent = null;

        var contentTemplate = ResolveContentTemplate(target);
        AttachTrackedTarget(target);
        _activeTarget = target;
        _currentContent = content;
        _currentContentTemplate = contentTemplate;
        _currentDataContext = target.DataContext;
        _currentAnchorRoot = root;
        _lastPointerPos = pointerPos;

        _outgoingScope.IsVisible = false;
        ClearPresenter(_outgoingPresenter, _outgoingScope);
        _currentScope.Opacity = 1.0;
        _cardHost.Opacity = 0.0;

        _popup.PlacementTarget = root;
        if (!_popup.IsOpen)
        {
            _popup.IsOpen = true;
        }

        var maxWidth = ResolveMaxWidth(target);
        var maxHeight = ResolveMaxHeight(target);
        var padding = ResolvePadding(target);
        var (cardSize, innerSize) = MeasureCardSize(content, contentTemplate, _currentDataContext, maxWidth, maxHeight, padding);
        var anchorRect = GetAnchorRectInRoot(target, root);
        var placement = ComputePlacement(root, target, anchorRect, pointerPos, cardSize);

        _currentPadding = padding;
        _activeAnchorRect = anchorRect;
        _currentEdge = placement.Edge;
        _currentContentInnerSize = innerSize;

        SnapGeometry(placement.VisualTopLeft, cardSize);

        StartFadeToOpen(isColdOpen: true);
        _isAnimatingCrossFade = false;
        _state = MorphingToolTipState.Opening;
        _hasActiveAnimation = true;
        ScheduleAnimationFrame();
    }

    private void PerformWarmSwitch(TopLevel root, Control target, object content, Point pointerPos)
    {
        var oldContent = _currentContent;
        var oldContentTemplate = _currentContentTemplate;
        var oldDataContext = _currentDataContext;
        var oldPadding = _currentPadding;
        var oldVisualTopLeft = _currentVisualTopLeft;
        var oldCardSize = _currentCardSize;
        var oldContentInnerSize = _currentContentInnerSize;
        var contentTemplate = ResolveContentTemplate(target);
        var hasContentChanged = !Equals(oldContent, content) || !ReferenceEquals(oldContentTemplate, contentTemplate);

        AttachTrackedTarget(target);
        _activeTarget = target;
        _currentContent = content;
        _currentContentTemplate = contentTemplate;
        _currentDataContext = target.DataContext;
        _lastPointerPos = pointerPos;

        var maxWidth = ResolveMaxWidth(target);
        var maxHeight = ResolveMaxHeight(target);
        var targetPadding = ResolvePadding(target);
        var (targetCardSize, targetInnerSize) = MeasureCardSize(content, contentTemplate, _currentDataContext, maxWidth, maxHeight, targetPadding);
        _currentPadding = targetPadding;
        _currentContentInnerSize = targetInnerSize;

        var anchorRect = GetAnchorRectInRoot(target, root);
        _activeAnchorRect = anchorRect;
        var placement = ComputePlacement(root, target, anchorRect, pointerPos, targetCardSize);
        _currentEdge = placement.Edge;

        var now = _monotonicClock();
        var oldCenter = new Rect(oldVisualTopLeft, oldCardSize).Center;
        var targetCenter = new Rect(placement.VisualTopLeft, targetCardSize).Center;
        var shouldGlide = MorphingToolTipGeometry.ShouldGlide(oldCenter, targetCenter);
        if (shouldGlide)
        {
            // Cross-fade non-Visual outgoing content only; never re-parent an active Visual.
            if (hasContentChanged && oldContent is not null && oldContent is not Visual)
            {
                _outgoingScope.DataContext = oldDataContext;
                _outgoingPresenter.Padding = oldPadding;
                MorphContentPanel.SetLockedArrangeSize(_outgoingScope, oldContentInnerSize);
                _outgoingPresenter.ContentTemplate = oldContentTemplate;
                _outgoingPresenter.Content = oldContent;
                FlushStylingAndTemplates(_outgoingPresenter);
                _outgoingScope.Opacity = 1.0;
                _outgoingScope.IsVisible = true;
                _currentScope.Opacity = 0.0;
                _isAnimatingCrossFade = true;
                _crossFadeStart = now;
            }
            else if (hasContentChanged && oldContent is Visual)
            {
                // Still fade the incoming presenter so Visual-backed tooltips do not pop abruptly.
                _outgoingScope.IsVisible = false;
                ClearPresenter(_outgoingPresenter, _outgoingScope);
                _currentScope.Opacity = 0.0;
                _isAnimatingCrossFade = true;
                _crossFadeStart = now;
            }
            else
            {
                _outgoingScope.IsVisible = false;
                ClearPresenter(_outgoingPresenter, _outgoingScope);
                _currentScope.Opacity = 1.0;
                _isAnimatingCrossFade = false;
            }

            StartGeometryAnimation(
                placement.VisualTopLeft,
                targetCardSize,
                targetInnerSize,
                MorphingToolTipGeometry.ComputeGlideDurationMs(oldCenter, targetCenter));
            StartFadeToOpen(isColdOpen: false);
            _state = MorphingToolTipState.Open;
        }
        else
        {
            // Far jump: snap position & size cleanly and resize envelope once, playing a crisp pop-in.
            _outgoingScope.IsVisible = false;
            ClearPresenter(_outgoingPresenter, _outgoingScope);
            _currentScope.Opacity = 1.0;
            _isAnimatingCrossFade = false;

            SnapGeometry(placement.VisualTopLeft, targetCardSize);

            _cardHost.Opacity = 0.0;
            StartFadeToOpen(isColdOpen: true);
            _state = MorphingToolTipState.Opening;
        }

        _hasActiveAnimation = _isAnimatingGeometry || _isAnimatingFade || _isAnimatingCrossFade;
        ScheduleAnimationFrame();
    }

    private void EnterWarmGrace(double delayMs)
    {
        if (delayMs <= 0)
        {
            BeginClosing();
            return;
        }

        _state = MorphingToolTipState.WarmGrace;
        ScheduleDeadline(_monotonicClock() + TimeSpan.FromMilliseconds(delayMs));
    }

    private void BeginClosing()
    {
        CancelDeadline();
        _cardHost.RenderTransformOrigin = GetTransformOrigin(_currentEdge);
        var now = _monotonicClock();
        _fadeAnimStart = now;
        _fadeAnimDurationMs = CloseAnimationDurationMs;
        _fromOpacity = _cardHost.Opacity;
        _toOpacity = 0.0;
        _fromScale = _cardScale.ScaleX;
        _toScale = CloseScaleTo;
        _fromMicroOffset = new Point(_cardMicroOffset.X, _cardMicroOffset.Y);
        _toMicroOffset = default;
        _isAnimatingFade = true;
        _isAnimatingCrossFade = false;
        _outgoingScope.Opacity = 0.0;
        _outgoingScope.IsVisible = false;
        ClearPresenter(_outgoingPresenter, _outgoingScope);
        _currentScope.Opacity = 1.0;
        _state = MorphingToolTipState.Closing;
        _hasActiveAnimation = true;
        ScheduleAnimationFrame();
    }

    private void StartFadeToOpen(bool isColdOpen)
    {
        if (isColdOpen)
        {
            _cardHost.RenderTransformOrigin = GetTransformOrigin(_currentEdge);
        }

        var now = _monotonicClock();
        _fadeAnimStart = now;
        _fadeAnimDurationMs = OpenAnimationDurationMs;
        _fromOpacity = isColdOpen ? 0.0 : _cardHost.Opacity;
        _toOpacity = 1.0;
        _fromScale = isColdOpen ? OpenScaleFrom : _cardScale.ScaleX;
        _toScale = 1.0;
        _fromMicroOffset = isColdOpen ? GetMicroSlideOffset(_currentEdge) : new Point(_cardMicroOffset.X, _cardMicroOffset.Y);
        _toMicroOffset = default;
        _isAnimatingFade = true;
    }

    private void EvaluateStateTimers(TimeSpan now)
    {
        if (!_hasScheduledDeadline || now < _scheduledDeadline)
        {
            return;
        }

        CancelDeadline();

        if (_state == MorphingToolTipState.PendingOpen)
        {
            if (_pendingTarget is { } target
                && _pendingRoot is { } root
                && target.IsAttachedToVisualTree()
                && UnwrapTip(ToolTip.GetTip(target)) is { } liveTip)
            {
                OpenCold(root, target, liveTip, _pendingPointerPos);
            }
            else
            {
                DetachTrackedTarget();
                _pendingTarget = null;
                _pendingRoot = null;
                _pendingContent = null;
                _state = MorphingToolTipState.Closed;
            }
        }
        else if (_state == MorphingToolTipState.WarmGrace)
        {
            BeginClosing();
        }
    }

    private void OnStateTimerTick(object? sender, EventArgs e)
    {
        var now = _monotonicClock();
        if (_hasScheduledDeadline && now < _scheduledDeadline)
        {
            ScheduleDeadline(_scheduledDeadline);
            return;
        }

        EvaluateStateTimers(now);
    }

    private void OnAnimationFrame()
    {
        _isRafPending = false;
        if (_isDisposed)
        {
            return;
        }

        var now = _monotonicClock();
        EvaluateStateTimers(now);
        StepAnimation(now);

        if (_hasActiveAnimation)
        {
            ScheduleAnimationFrame();
        }
    }

    private void StepAnimation(TimeSpan now)
    {
        if (!_hasActiveAnimation)
        {
            return;
        }

        if (_isAnimatingGeometry)
        {
            var rawT = _geometryAnimDurationMs <= 0.0 ? 1.0 : (now - _geometryAnimStart).TotalMilliseconds / _geometryAnimDurationMs;
            var t = MorphingToolTipGeometry.EaseOutCubic(rawT);

            var x = _fromVisualTopLeft.X + (_toVisualTopLeft.X - _fromVisualTopLeft.X) * t;
            var y = _fromVisualTopLeft.Y + (_toVisualTopLeft.Y - _fromVisualTopLeft.Y) * t;
            var w = _fromCardSize.Width + (_toCardSize.Width - _fromCardSize.Width) * t;
            var h = _fromCardSize.Height + (_toCardSize.Height - _fromCardSize.Height) * t;

            _currentVisualTopLeft = new Point(x, y);
            _currentCardSize = new Size(w, h);
            _cardHost.Width = w;
            _cardHost.Height = h;
            ApplyPopupVisualTopLeft(_currentVisualTopLeft);

            if (rawT >= 1.0)
            {
                SnapGeometry(_toVisualTopLeft, _toCardSize);
            }
        }

        if (_isAnimatingFade)
        {
            var rawT = _fadeAnimDurationMs <= 0.0 ? 1.0 : (now - _fadeAnimStart).TotalMilliseconds / _fadeAnimDurationMs;
            var t = MorphingToolTipGeometry.EaseOutCubic(rawT);

            _cardHost.Opacity = _fromOpacity + (_toOpacity - _fromOpacity) * t;
            var scale = _fromScale + (_toScale - _fromScale) * t;
            _cardScale.ScaleX = scale;
            _cardScale.ScaleY = scale;
            _cardMicroOffset.X = _fromMicroOffset.X + (_toMicroOffset.X - _fromMicroOffset.X) * t;
            _cardMicroOffset.Y = _fromMicroOffset.Y + (_toMicroOffset.Y - _fromMicroOffset.Y) * t;

            if (rawT >= 1.0)
            {
                _isAnimatingFade = false;
                _cardHost.Opacity = _toOpacity;
                _cardScale.ScaleX = _toScale;
                _cardScale.ScaleY = _toScale;
                _cardMicroOffset.X = _toMicroOffset.X;
                _cardMicroOffset.Y = _toMicroOffset.Y;

                if (_state == MorphingToolTipState.Opening)
                {
                    _state = MorphingToolTipState.Open;
                }
                else if (_state == MorphingToolTipState.Closing)
                {
                    DismissImmediately();
                    return;
                }
            }
        }

        if (_isAnimatingCrossFade)
        {
            var rawT = (now - _crossFadeStart).TotalMilliseconds / CrossFadeDurationMs;
            var t = MorphingToolTipGeometry.EaseOutCubic(rawT);
            if (_outgoingScope.IsVisible)
            {
                _outgoingScope.Opacity = 1.0 - t;
            }

            _currentScope.Opacity = t;

            if (rawT >= 1.0)
            {
                _isAnimatingCrossFade = false;
                _outgoingScope.Opacity = 0.0;
                _outgoingScope.IsVisible = false;
                ClearPresenter(_outgoingPresenter, _outgoingScope);
                _currentScope.Opacity = 1.0;
            }
        }

        _hasActiveAnimation = _isAnimatingGeometry || _isAnimatingFade || _isAnimatingCrossFade;
    }

    private void ScheduleAnimationFrame()
    {
        if (_isRafPending || !_hasActiveAnimation || _isDisposed)
        {
            return;
        }

        _isRafPending = true;
        (_currentAnchorRoot ?? _ownerWindow).RequestAnimationFrame(_ => OnAnimationFrame());
    }

    private void ScheduleDeadline(TimeSpan deadline)
    {
        _hasScheduledDeadline = true;
        _scheduledDeadline = deadline;

        _stateTimer.Stop();
        var remaining = deadline - _monotonicClock();
        _stateTimer.Interval = remaining <= TimeSpan.Zero ? TimeSpan.FromMilliseconds(1) : remaining;
        _stateTimer.Start();
    }

    private void CancelDeadline()
    {
        _hasScheduledDeadline = false;
        _stateTimer.Stop();
    }

    private void StopAllAnimations()
    {
        _hasActiveAnimation = false;
        _isAnimatingGeometry = false;
        _isAnimatingFade = false;
        _isAnimatingCrossFade = false;
        _cardScale.ScaleX = 1.0;
        _cardScale.ScaleY = 1.0;
        _cardMicroOffset.X = 0.0;
        _cardMicroOffset.Y = 0.0;
        _currentScope.Opacity = 1.0;
        _outgoingScope.Opacity = 0.0;
    }

    private void StartGeometryAnimation(
        Point targetVisualTopLeft,
        Size targetCardSize,
        Size targetInnerSize,
        double durationMs)
    {
        // Grow envelope once up front if target expands in either axis so neither old nor new card clips.
        var targetEnvelope = ToEnvelopeSize(targetCardSize);
        var neededEnvelopeW = Math.Max(_envelopeSize.Width, targetEnvelope.Width);
        var neededEnvelopeH = Math.Max(_envelopeSize.Height, targetEnvelope.Height);
        if (neededEnvelopeW > _envelopeSize.Width + SizeEpsilon || neededEnvelopeH > _envelopeSize.Height + SizeEpsilon)
        {
            SetEnvelopeSize(new Size(neededEnvelopeW, neededEnvelopeH));
        }

        _fromVisualTopLeft = _currentVisualTopLeft;
        _toVisualTopLeft = targetVisualTopLeft;
        _fromCardSize = _currentCardSize;
        _toCardSize = targetCardSize;
        _geometryAnimStart = _monotonicClock();
        _geometryAnimDurationMs = durationMs;
        _isAnimatingGeometry = true;

        // Lock incoming scope arrange size so it never reflows per frame while morphing.
        MorphContentPanel.SetLockedArrangeSize(_currentScope, targetInnerSize);
        _hasActiveAnimation = true;
        ScheduleAnimationFrame();
    }

    private void SnapGeometry(Point targetVisualTopLeft, Size targetCardSize)
    {
        _isAnimatingGeometry = false;
        _currentVisualTopLeft = _toVisualTopLeft = targetVisualTopLeft;
        _currentCardSize = _toCardSize = targetCardSize;
        _cardHost.Width = targetCardSize.Width;
        _cardHost.Height = targetCardSize.Height;
        MorphContentPanel.SetLockedArrangeSize(_currentScope, null);
        ApplyPopupVisualTopLeft(targetVisualTopLeft);
        ResizeEnvelopeOnce(targetCardSize);
    }

    private static void ClearPresenter(ContentPresenter presenter, Decorator scope)
    {
        scope.DataContext = null;
        presenter.Content = null;
        presenter.ContentTemplate = null;
        // Hidden scopes are skipped by layout, so explicitly materialize removal to detach template views immediately.
        presenter.UpdateChild();
        MorphContentPanel.SetLockedArrangeSize(scope, null);
    }

    private void ApplyPopupVisualTopLeft(Point visualTopLeft)
    {
        _popup.HorizontalOffset = visualTopLeft.X;
        _popup.VerticalOffset = visualTopLeft.Y;
    }

    private void ResizeEnvelopeOnce(Size cardSize)
    {
        var targetEnvelope = ToEnvelopeSize(cardSize);
        if (Math.Abs(_envelopeSize.Width - targetEnvelope.Width) > SizeEpsilon
            || Math.Abs(_envelopeSize.Height - targetEnvelope.Height) > SizeEpsilon)
        {
            SetEnvelopeSize(targetEnvelope);
        }
    }

    private void SetEnvelopeSize(Size envelopeSize)
    {
        _envelopeSize = envelopeSize;
        _envelopeRoot.Width = envelopeSize.Width;
        _envelopeRoot.Height = envelopeSize.Height;
        PopupResizeCount++;
    }

    private static Size ToEnvelopeSize(Size cardSize)
    {
        return cardSize;
    }

    private (Size CardSize, Size InnerSize) MeasureCardSize(
        object content,
        IDataTemplate? contentTemplate,
        object? dataContext,
        double maxWidth,
        double maxHeight,
        Thickness padding)
    {
        var (scaling, borderH, borderV) = GetChromeLayoutMetrics();
        var clampedMaxWidth = Math.Max(MinCardWidth, maxWidth);
        var clampedMaxHeight = Math.Max(MinCardHeight, maxHeight);
        var maxInnerW = Math.Max(16.0, clampedMaxWidth - borderH);
        var maxInnerH = Math.Max(16.0, clampedMaxHeight - borderV);

        _currentMaxWidth = clampedMaxWidth;
        _currentMaxHeight = clampedMaxHeight;
        _contentLayer.UnconstrainedMaxSize = new Size(maxInnerW, maxInnerH);

        _isMeasuringCard = true;
        try
        {
            _currentScope.DataContext = dataContext;
            _currentPresenter.Padding = padding;
            MorphContentPanel.SetLockedArrangeSize(_currentScope, null);
            _currentPresenter.ContentTemplate = contentTemplate;
            _currentPresenter.Content = content;
            FlushStylingAndTemplates(_currentPresenter);
            _currentScope.InvalidateMeasure();
            _currentScope.Measure(new Size(maxInnerW, maxInnerH));
        }
        finally
        {
            _isMeasuringCard = false;
        }

        return ComputeCardSizes(_currentScope.DesiredSize, clampedMaxWidth, clampedMaxHeight, borderH, borderV, scaling);
    }

    private (double Scaling, double BorderH, double BorderV) GetChromeLayoutMetrics()
    {
        var scaling = (_currentAnchorRoot ?? _ownerWindow).RenderScaling;
        if (!double.IsFinite(scaling) || scaling <= 0.0)
        {
            scaling = 1.0;
        }

        _cardHost.ApplyStyling();
        var roundedBorder = LayoutHelper.RoundLayoutThickness(_cardHost.BorderThickness, scaling);
        return (scaling, roundedBorder.Left + roundedBorder.Right, roundedBorder.Top + roundedBorder.Bottom);
    }

    private static (Size CardSize, Size InnerSize) ComputeCardSizes(
        Size desiredSize,
        double clampedMaxWidth,
        double clampedMaxHeight,
        double borderH,
        double borderV,
        double scaling)
    {
        var maxInnerW = Math.Max(16.0, clampedMaxWidth - borderH);
        var maxInnerH = Math.Max(16.0, clampedMaxHeight - borderV);
        var roundedDesired = LayoutHelper.RoundLayoutSizeUp(desiredSize, scaling);
        // Add a 1 DIP horizontal cushion so sub-pixel TextLayout float drift cannot trigger a stray last-char wrap.
        var innerWidth = Math.Min(maxInnerW, roundedDesired.Width + 1.0);
        var innerHeight = Math.Min(maxInnerH, roundedDesired.Height);
        var cardWidth = Math.Clamp(LayoutHelper.RoundLayoutValueUp(innerWidth + borderH, scaling), MinCardWidth, clampedMaxWidth);
        var cardHeight = Math.Clamp(LayoutHelper.RoundLayoutValueUp(innerHeight + borderV, scaling), MinCardHeight, clampedMaxHeight);
        var finalInner = new Size(Math.Max(0.0, cardWidth - borderH), Math.Max(0.0, cardHeight - borderV));
        return (new Size(cardWidth, cardHeight), finalInner);
    }

    private void OnContentChildMeasured(Control child, Size desiredSize)
    {
        if (_isMeasuringCard
            || _isDisposed
            || !ReferenceEquals(child, _currentScope)
            || !_popup.IsOpen
            || _state is not (MorphingToolTipState.Opening or MorphingToolTipState.Open)
            || _activeTarget is null)
        {
            return;
        }

        var (scaling, borderH, borderV) = GetChromeLayoutMetrics();
        var (candidateSize, _) = ComputeCardSizes(desiredSize, _currentMaxWidth, _currentMaxHeight, borderH, borderV, scaling);
        var intendedSize = _isAnimatingGeometry ? _toCardSize : _currentCardSize;
        if (Math.Abs(candidateSize.Width - intendedSize.Width) > 1.0
            || Math.Abs(candidateSize.Height - intendedSize.Height) > 1.0)
        {
            ScheduleDynamicContentResize();
        }
    }

    private void ScheduleDynamicContentResize()
    {
        if (_isDynamicResizePending || _isDisposed)
        {
            return;
        }

        _isDynamicResizePending = true;
        Dispatcher.UIThread.Post(ApplyDynamicContentResize, DispatcherPriority.Normal);
    }

    private void ApplyDynamicContentResize()
    {
        _isDynamicResizePending = false;
        if (_isDisposed
            || !_popup.IsOpen
            || _state is not (MorphingToolTipState.Opening or MorphingToolTipState.Open)
            || _activeTarget is not { } target
            || _currentAnchorRoot is not { } root)
        {
            return;
        }

        var (scaling, borderH, borderV) = GetChromeLayoutMetrics();
        var maxInnerW = Math.Max(16.0, _currentMaxWidth - borderH);
        var maxInnerH = Math.Max(16.0, _currentMaxHeight - borderV);
        _contentLayer.UnconstrainedMaxSize = new Size(maxInnerW, maxInnerH);

        _isMeasuringCard = true;
        try
        {
            _currentScope.InvalidateMeasure();
            _currentScope.Measure(new Size(maxInnerW, maxInnerH));
        }
        finally
        {
            _isMeasuringCard = false;
        }

        var (cardSize, innerSize) = ComputeCardSizes(_currentScope.DesiredSize, _currentMaxWidth, _currentMaxHeight, borderH, borderV, scaling);
        var intendedSize = _isAnimatingGeometry ? _toCardSize : _currentCardSize;
        if (Math.Abs(cardSize.Width - intendedSize.Width) <= SizeEpsilon
            && Math.Abs(cardSize.Height - intendedSize.Height) <= SizeEpsilon)
        {
            return;
        }

        var anchorRect = GetAnchorRectInRoot(target, root);
        _activeAnchorRect = anchorRect;
        var placement = ComputePlacement(root, target, anchorRect, _lastPointerPos, cardSize);
        _currentEdge = placement.Edge;
        _currentContentInnerSize = innerSize;

        var currentCenter = new Rect(_currentVisualTopLeft, _currentCardSize).Center;
        var targetCenter = new Rect(placement.VisualTopLeft, cardSize).Center;
        if (MorphingToolTipGeometry.ShouldGlide(currentCenter, targetCenter))
        {
            StartGeometryAnimation(
                placement.VisualTopLeft,
                cardSize,
                innerSize,
                MorphingToolTipGeometry.ComputeGlideDurationMs(currentCenter, targetCenter));
        }
        else
        {
            SnapGeometry(placement.VisualTopLeft, cardSize);
        }
    }

    private static void FlushStylingAndTemplates(Visual root)
    {
        var visited = new HashSet<Visual>(ReferenceEqualityComparer.Instance);
        var queue = new Queue<Visual>();
        if (visited.Add(root))
        {
            queue.Enqueue(root);
        }

        while (queue.Count > 0)
        {
            var visual = queue.Dequeue();
            if (visual is StyledElement styled)
            {
                styled.ApplyStyling();
            }

            if (visual is TemplatedControl templated)
            {
                templated.ApplyTemplate();
            }

            if (visual is ContentPresenter presenter)
            {
                presenter.UpdateChild();
            }

            foreach (var child in visual.GetVisualChildren())
            {
                if (visited.Add(child))
                {
                    queue.Enqueue(child);
                }
            }
        }
    }

    private MorphingToolTipPlacementResult ComputePlacement(
        TopLevel root,
        Control target,
        Rect anchorRect,
        Point pointerPos,
        Size cardSize)
    {
        var workArea = GetWorkAreaInRoot(root, pointerPos);
        var explicitPlacement = target.IsSet(ToolTip.PlacementProperty)
            ? ToolTip.GetPlacement(target)
            : (PlacementMode?)null;
        var horizontalOffset = target.IsSet(ToolTip.HorizontalOffsetProperty)
            ? ToolTip.GetHorizontalOffset(target)
            : 0.0;
        var verticalOffset = target.IsSet(ToolTip.VerticalOffsetProperty) || explicitPlacement == PlacementMode.Pointer
            ? ToolTip.GetVerticalOffset(target)
            : 0.0;

        return MorphingToolTipGeometry.ComputeTargetPlacement(
            anchorRect,
            pointerPos,
            cardSize,
            explicitPlacement,
            horizontalOffset,
            verticalOffset,
            workArea);
    }

    private bool HasAnchorRectChanged(Rect currentRect)
    {
        return Math.Abs(currentRect.X - _activeAnchorRect.X) > AnchorChangeEpsilon
            || Math.Abs(currentRect.Y - _activeAnchorRect.Y) > AnchorChangeEpsilon
            || Math.Abs(currentRect.Width - _activeAnchorRect.Width) > AnchorChangeEpsilon
            || Math.Abs(currentRect.Height - _activeAnchorRect.Height) > AnchorChangeEpsilon;
    }

    private static Rect GetAnchorRectInRoot(Control target, TopLevel root)
    {
        var topLeft = target.TranslatePoint(default, root);
        if (topLeft is not { } origin)
        {
            return new Rect(default, target.Bounds.Size);
        }

        return new Rect(origin, target.Bounds.Size);
    }

    private Rect GetWorkAreaInRoot(TopLevel anchorRoot, Point samplePointInRoot)
    {
        if (TryPointToScreen(anchorRoot, samplePointInRoot, out var screenPoint)
            && _ownerWindow.Screens.ScreenFromPoint(screenPoint) is { WorkingArea: { Width: > 0, Height: > 0 } workingArea }
            && TryPointToClient(anchorRoot, workingArea.TopLeft, out var clientTopLeft)
            && TryPointToClient(anchorRoot, workingArea.BottomRight, out var clientBottomRight))
        {
            return new Rect(clientTopLeft, clientBottomRight);
        }

        return new Rect(
            0,
            0,
            Math.Max(1.0, anchorRoot.ClientSize.Width),
            Math.Max(1.0, anchorRoot.ClientSize.Height));
    }

    private (Control Target, object Content)? ResolveTargetAt(TopLevel root, Point position)
    {
        foreach (var visual in root.GetVisualsAt(position))
        {
            if (ReferenceEquals(visual, _envelopeRoot) || _envelopeRoot.IsVisualAncestorOf(visual))
            {
                continue;
            }

            foreach (var ancestor in visual.GetSelfAndVisualAncestors())
            {
                if (ancestor is not Control control)
                {
                    continue;
                }

                if (!control.IsEffectivelyEnabled && !ToolTip.GetShowOnDisabled(control))
                {
                    continue;
                }

                var unwrapped = UnwrapTip(ToolTip.GetTip(control));
                if (unwrapped is null)
                {
                    continue;
                }

                return (control, unwrapped);
            }
        }

        return null;
    }

    private static bool TryPointToScreen(Visual visual, Point clientPoint, out PixelPoint screenPoint)
    {
        if (!visual.IsAttachedToVisualTree())
        {
            screenPoint = default;
            return false;
        }

        screenPoint = visual.PointToScreen(clientPoint);
        return true;
    }

    private static bool TryPointToClient(Visual visual, PixelPoint screenPoint, out Point clientPoint)
    {
        if (!visual.IsAttachedToVisualTree())
        {
            clientPoint = default;
            return false;
        }

        clientPoint = visual.PointToClient(screenPoint);
        return true;
    }

    private static object? UnwrapTip(object? rawTip)
    {
        var value = rawTip is ToolTip toolTip ? toolTip.Content : rawTip;
        if (value is string { Length: 0 })
        {
            return null;
        }

        return value;
    }

    private double ResolveMaxWidth(Control target)
    {
        var maxWidth = ToolTipAssist.GetMaxWidth(target);
        if (double.IsFinite(maxWidth) && maxWidth > 0.0)
        {
            return Math.Max(MinCardWidth, maxWidth);
        }

        if (ToolTip.GetTip(target) is ToolTip wrapper
            && double.IsFinite(wrapper.MaxWidth)
            && wrapper.MaxWidth > 0.0)
        {
            return Math.Max(MinCardWidth, wrapper.MaxWidth);
        }

        if (_ownerWindow.TryFindResource("ToolTipMaxWidth", _ownerWindow.ActualThemeVariant, out var resource)
            && resource is double resourceMaxWidth
            && double.IsFinite(resourceMaxWidth)
            && resourceMaxWidth > 0.0)
        {
            return Math.Max(MinCardWidth, resourceMaxWidth);
        }

        return DefaultMaxWidth;
    }

    private static double ResolveMaxHeight(Control target)
    {
        var maxHeight = ToolTipAssist.GetMaxHeight(target);
        if (double.IsFinite(maxHeight) && maxHeight > 0.0)
        {
            return Math.Max(MinCardHeight, maxHeight);
        }

        if (ToolTip.GetTip(target) is ToolTip wrapper
            && double.IsFinite(wrapper.MaxHeight)
            && wrapper.MaxHeight > 0.0)
        {
            return Math.Max(MinCardHeight, wrapper.MaxHeight);
        }

        return DefaultMaxCardHeight;
    }

    private Thickness ResolvePadding(Control target)
    {
        if (ToolTipAssist.GetPadding(target) is { } padding)
        {
            return padding;
        }

        if (ToolTip.GetTip(target) is ToolTip wrapper
            && wrapper.IsSet(TemplatedControl.PaddingProperty))
        {
            return wrapper.Padding;
        }

        if (_ownerWindow.TryFindResource("ToolTipPadding", _ownerWindow.ActualThemeVariant, out var resource)
            && resource is Thickness resourcePadding)
        {
            return resourcePadding;
        }

        return ContentPadding;
    }

    private static IDataTemplate? ResolveContentTemplate(Control target)
    {
        return ToolTipAssist.GetContentTemplate(target)
            ?? (ToolTip.GetTip(target) is ToolTip toolTip ? toolTip.ContentTemplate : null);
    }

    private static int ResolveShowDelay(Control target)
    {
        return target.IsSet(ToolTip.ShowDelayProperty) ? ToolTip.GetShowDelay(target) : DefaultShowDelayMs;
    }

    private static double GetGraceDelayMs(Control? target)
    {
        if (target is null)
        {
            return DefaultWarmGraceMs;
        }

        return target.IsSet(ToolTip.BetweenShowDelayProperty)
            ? Math.Max(0, ToolTip.GetBetweenShowDelay(target))
            : DefaultWarmGraceMs;
    }

    private static RelativePoint GetTransformOrigin(MorphingToolTipEdge edge)
    {
        return edge switch
        {
            MorphingToolTipEdge.Top => new RelativePoint(0.5, 1.0, RelativeUnit.Relative),
            MorphingToolTipEdge.Bottom => new RelativePoint(0.5, 0.0, RelativeUnit.Relative),
            MorphingToolTipEdge.Left => new RelativePoint(1.0, 0.5, RelativeUnit.Relative),
            MorphingToolTipEdge.Right => new RelativePoint(0.0, 0.5, RelativeUnit.Relative),
            _ => RelativePoint.Center,
        };
    }

    private static Point GetMicroSlideOffset(MorphingToolTipEdge edge)
    {
        return edge switch
        {
            MorphingToolTipEdge.Bottom => new Point(0, -MicroSlideDistance),
            MorphingToolTipEdge.Top => new Point(0, MicroSlideDistance),
            MorphingToolTipEdge.Right => new Point(-MicroSlideDistance, 0),
            MorphingToolTipEdge.Left => new Point(MicroSlideDistance, 0),
            _ => default,
        };
    }

    private void AttachTrackedTarget(Control target)
    {
        if (ReferenceEquals(_trackedTarget, target))
        {
            return;
        }

        DetachTrackedTarget();
        _trackedTarget = target;
        target.PropertyChanged += OnTrackedTargetPropertyChanged;
        target.DetachedFromVisualTree += OnTrackedTargetDetached;
    }

    private void DetachTrackedTarget()
    {
        if (_trackedTarget is null)
        {
            return;
        }

        _trackedTarget.PropertyChanged -= OnTrackedTargetPropertyChanged;
        _trackedTarget.DetachedFromVisualTree -= OnTrackedTargetDetached;
        _trackedTarget = null;
    }

    private void OnTrackedTargetPropertyChanged(object? sender, AvaloniaPropertyChangedEventArgs e)
    {
        if (sender is not Control target || !ReferenceEquals(target, _trackedTarget))
        {
            return;
        }

        if (e.Property == ToolTip.IsOpenProperty && e.NewValue is false)
        {
            DismissImmediately();
            return;
        }

        if (e.Property == ToolTip.TipProperty
            || e.Property == ToolTipAssist.ContentTemplateProperty
            || e.Property == StyledElement.DataContextProperty
            || e.Property == ToolTipAssist.PaddingProperty
            || e.Property == ToolTipAssist.MaxWidthProperty
            || e.Property == ToolTipAssist.MaxHeightProperty)
        {
            ScheduleTrackedTargetRefresh();
        }
    }

    private void ScheduleTrackedTargetRefresh()
    {
        if (_isTrackedTargetRefreshPending || _isDisposed)
        {
            return;
        }

        _isTrackedTargetRefreshPending = true;
        // Coalesce non-atomic Tip/ContentTemplate/DataContext/sizing updates within one frame before rebuilding content.
        Dispatcher.UIThread.Post(ApplyTrackedTargetRefresh, DispatcherPriority.Normal);
    }

    private void ApplyTrackedTargetRefresh()
    {
        _isTrackedTargetRefreshPending = false;
        if (_isDisposed || _trackedTarget is not { } target || !target.IsAttachedToVisualTree())
        {
            return;
        }

        var updated = UnwrapTip(ToolTip.GetTip(target));
        if (updated is null)
        {
            if (_state == MorphingToolTipState.PendingOpen)
            {
                DismissImmediately();
            }
            else if (_state is MorphingToolTipState.Opening or MorphingToolTipState.Open)
            {
                EnterWarmGrace(GetGraceDelayMs(target));
            }

            return;
        }

        if (_state == MorphingToolTipState.PendingOpen)
        {
            _pendingContent = updated;
            return;
        }

        if (_state is not (MorphingToolTipState.Opening or MorphingToolTipState.Open)
            || !ReferenceEquals(target, _activeTarget)
            || _currentAnchorRoot is not { } root)
        {
            return;
        }

        var updatedTemplate = ResolveContentTemplate(target);
        if (!Equals(updated, _currentContent) || !ReferenceEquals(updatedTemplate, _currentContentTemplate))
        {
            PerformWarmSwitch(root, target, updated, _lastPointerPos);
            return;
        }

        _currentDataContext = target.DataContext;
        _currentScope.DataContext = target.DataContext;
        _currentMaxWidth = ResolveMaxWidth(target);
        _currentMaxHeight = ResolveMaxHeight(target);
        _currentPadding = ResolvePadding(target);
        _currentPresenter.Padding = _currentPadding;
        ApplyDynamicContentResize();
    }

    private void OnTrackedTargetDetached(object? sender, VisualTreeAttachmentEventArgs e)
    {
        DismissImmediately();
    }

    private void OnOwnerWindowDeactivated(object? sender, EventArgs e)
    {
        DismissImmediately();
    }

    private void OnOwnerWindowPositionChanged(object? sender, PixelPointEventArgs e)
    {
        DismissImmediately();
    }

    private void OnOwnerWindowPropertyChanged(object? sender, AvaloniaPropertyChangedEventArgs e)
    {
        if ((e.Property == Visual.IsVisibleProperty && e.NewValue is false)
            || (e.Property == Window.WindowStateProperty && e.NewValue is WindowState.Minimized))
        {
            DismissImmediately();
        }
    }

    private sealed class MorphContentPanel : Panel
    {
        public Size? UnconstrainedMaxSize { get; set; }

        public Control? LiveChild { get; set; }

        public Action<Control, Size>? ChildMeasured { get; set; }

        public static readonly AttachedProperty<Size?> LockedArrangeSizeProperty =
            AvaloniaProperty.RegisterAttached<Control, Size?>("LockedArrangeSize", typeof(MorphContentPanel));

        static MorphContentPanel()
        {
            LockedArrangeSizeProperty.Changed.AddClassHandler<Control>(OnLockedArrangeSizeChanged);
        }

        public static Size? GetLockedArrangeSize(Control control) => control.GetValue(LockedArrangeSizeProperty);

        public static void SetLockedArrangeSize(Control control, Size? value) => control.SetValue(LockedArrangeSizeProperty, value);

        protected override Size MeasureOverride(Size availableSize)
        {
            var maxWidth = 0.0;
            var maxHeight = 0.0;

            foreach (var child in Children)
            {
                if (!child.IsVisible)
                {
                    continue;
                }

                // Measure the live scope unconstrained so async content changes are detected even mid-morph.
                var measureSize = ReferenceEquals(child, LiveChild)
                    ? (UnconstrainedMaxSize ?? availableSize)
                    : (GetLockedArrangeSize(child) ?? UnconstrainedMaxSize ?? availableSize);
                child.Measure(measureSize);
                ChildMeasured?.Invoke(child, child.DesiredSize);
                maxWidth = Math.Max(maxWidth, child.DesiredSize.Width);
                maxHeight = Math.Max(maxHeight, child.DesiredSize.Height);
            }

            return new Size(maxWidth, maxHeight);
        }

        protected override Size ArrangeOverride(Size finalSize)
        {
            foreach (var child in Children)
            {
                if (!child.IsVisible)
                {
                    continue;
                }

                var targetSize = GetLockedArrangeSize(child)
                    ?? new Size(
                        Math.Max(finalSize.Width, child.DesiredSize.Width),
                        Math.Max(finalSize.Height, child.DesiredSize.Height));
                child.Arrange(new Rect(default, targetSize));
            }

            return finalSize;
        }

        private static void OnLockedArrangeSizeChanged(Control control, AvaloniaPropertyChangedEventArgs e)
        {
            if (control.GetVisualParent() is MorphContentPanel parent)
            {
                parent.InvalidateMeasure();
                parent.InvalidateArrange();
            }
        }
    }
}