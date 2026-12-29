using System.Diagnostics;
using System.Runtime.CompilerServices;
using Avalonia;
using Avalonia.Controls;
using Avalonia.Controls.Primitives;
using Avalonia.Input;
using Avalonia.Interactivity;

namespace UotanStudio.Views.Behaviors;

/// <summary>
/// Adds wheel-driven smooth scrolling to a <see cref="ScrollViewer"/> whose content implements
/// <see cref="ILogicalScrollable"/> without replacing the UI framework's stock template or content presenter.
/// The presenter keeps synchronizing viewport, extent and offset with the logical content; only the
/// scroll-wheel offset updates are animated here. The animation advances once per rendered frame through
/// <see cref="TopLevel.RequestAnimationFrame"/>, so it stays aligned with the frame clock
/// instead of a fixed timer interval that drifts against the display refresh rate.
/// <para>为内容实现 <see cref="ILogicalScrollable"/> 的 <see cref="ScrollViewer"/> 增加滚轮驱动的平滑滚动，
/// 不替换 UI 框架原生模板或内容呈现器：呈现器继续与逻辑内容同步视口、范围与偏移，本行为只对滚轮产生的
/// 偏移更新做动画。动画经 <see cref="TopLevel.RequestAnimationFrame"/> 每个渲染帧推进一次，
/// 与帧时钟保持一致，而不是用固定定时器间隔对抗显示刷新率。</para>
/// </summary>
public static class EditorSmoothScrollBehavior
{
    private static readonly ConditionalWeakTable<ScrollViewer, SmoothScrollController> Controllers = new();

    /// <summary>
    /// Identifies the attached property that enables smooth wheel scrolling on a scroll viewer.
    /// <para>标识在滚动视图上启用平滑滚轮的附加属性。</para>
    /// </summary>
    public static readonly AttachedProperty<bool> IsSmoothScrollEnabledProperty =
        AvaloniaProperty.RegisterAttached<ScrollViewer, ScrollViewer, bool>("IsSmoothScrollEnabled");

    static EditorSmoothScrollBehavior() =>
        IsSmoothScrollEnabledProperty.Changed.AddClassHandler<ScrollViewer>(OnIsEnabledChanged);

    /// <summary>
    /// Gets whether smooth wheel scrolling is enabled on the specified scroll viewer.
    /// <para>获取指定滚动视图是否启用平滑滚轮。</para>
    /// </summary>
    /// <param name="scrollViewer">The scroll viewer to inspect.<para>要检查的滚动视图。</para></param>
    /// <returns><c>true</c> when enabled; otherwise <c>false</c>.<para>启用时为 <c>true</c>，否则为 <c>false</c>。</para></returns>
    public static bool GetIsSmoothScrollEnabled(ScrollViewer scrollViewer) =>
        scrollViewer.GetValue(IsSmoothScrollEnabledProperty);

    /// <summary>
    /// Enables or disables smooth wheel scrolling on the specified scroll viewer.
    /// <para>在指定滚动视图上启用或禁用平滑滚轮。</para>
    /// </summary>
    /// <param name="scrollViewer">The scroll viewer to configure.<para>要配置的滚动视图。</para></param>
    /// <param name="value"><c>true</c> to enable; otherwise <c>false</c>.<para>启用为 <c>true</c>，否则为 <c>false</c>。</para></param>
    public static void SetIsSmoothScrollEnabled(ScrollViewer scrollViewer, bool value) =>
        scrollViewer.SetValue(IsSmoothScrollEnabledProperty, value);

    private static void OnIsEnabledChanged(ScrollViewer scrollViewer, AvaloniaPropertyChangedEventArgs args)
    {
        if (args.GetNewValue<bool>())
        {
            if (Controllers.TryGetValue(scrollViewer, out var existing))
            {
                existing.Dispose();
                Controllers.Remove(scrollViewer);
            }

            Controllers.Add(scrollViewer, new SmoothScrollController(scrollViewer));
            return;
        }

        if (Controllers.TryGetValue(scrollViewer, out var controller))
        {
            controller.Dispose();
            Controllers.Remove(scrollViewer);
        }
    }

    internal sealed class SmoothScrollState
    {
        private const double HalfLifeSeconds = 0.08;
        private const double WheelVelocityScale = 128.0;
        private const double WheelVelocityDivisor = 0.25;
        private static readonly double TimeConstantSeconds = HalfLifeSeconds / Math.Log(2.0);
        private static readonly double WheelStep = WheelVelocityScale / WheelVelocityDivisor * TimeConstantSeconds;

        public Vector Offset { get; set; }

        public Vector Target { get; set; }

        public void Reset(Vector offset)
        {
            Offset = offset;
            Target = offset;
        }

        public void AddWheelDelta(Vector delta, Vector maximum)
        {
            Target = Clamp(new Vector(Target.X - delta.X * WheelStep, Target.Y - delta.Y * WheelStep), maximum);
        }

        public void ClampTarget(Vector maximum) => Target = Clamp(Target, maximum);

        public Vector Advance(double elapsedSeconds, out bool active)
        {
            if (elapsedSeconds <= 0)
            {
                active = IsActive();
                return Offset;
            }

            var step = Math.Min(elapsedSeconds, 0.1);
            var factor = 1.0 - Math.Exp(-step / TimeConstantSeconds);
            var next = new Vector(
                Offset.X + (Target.X - Offset.X) * factor,
                Offset.Y + (Target.Y - Offset.Y) * factor);
            if (NearlyEquals(next, Target, 0.05))
            {
                Offset = Target;
                active = false;
                return Offset;
            }

            Offset = next;
            active = true;
            return Offset;
        }

        public bool IsActive() => !NearlyEquals(Offset, Target, 0.01);

        public static bool NearlyEquals(Vector left, Vector right, double tolerance) =>
            Math.Abs(left.X - right.X) <= tolerance && Math.Abs(left.Y - right.Y) <= tolerance;

        public static Vector Clamp(Vector value, Vector maximum) =>
            new(Math.Clamp(value.X, 0.0, maximum.X), Math.Clamp(value.Y, 0.0, maximum.Y));
    }

    private sealed class SmoothScrollController : IDisposable
    {
        private readonly ScrollViewer _scrollViewer;
        private readonly SmoothScrollState _state = new();
        private long _lastTickTimestamp;
        private double _lastFrameSeconds;
        private bool _hasFrameTimestamp;
        private bool _isAnimating;
        private bool _isFrameScheduled;
        private bool _applyingOffset;
        private bool _disposed;

        public SmoothScrollController(ScrollViewer scrollViewer)
        {
            _scrollViewer = scrollViewer;
            _scrollViewer.AddHandler(InputElement.PointerWheelChangedEvent, OnPreviewPointerWheelChanged, RoutingStrategies.Tunnel);
            _scrollViewer.AddHandler(InputElement.PointerPressedEvent, OnPreviewPointerPressed, RoutingStrategies.Tunnel, handledEventsToo: true);
            _scrollViewer.PropertyChanged += OnScrollViewerPropertyChanged;
            _scrollViewer.DetachedFromVisualTree += OnDetachedFromVisualTree;
        }

        public void Dispose()
        {
            if (_disposed)
            {
                return;
            }

            _disposed = true;
            _isAnimating = false;
            _scrollViewer.RemoveHandler(InputElement.PointerWheelChangedEvent, OnPreviewPointerWheelChanged);
            _scrollViewer.RemoveHandler(InputElement.PointerPressedEvent, OnPreviewPointerPressed);
            _scrollViewer.PropertyChanged -= OnScrollViewerPropertyChanged;
            _scrollViewer.DetachedFromVisualTree -= OnDetachedFromVisualTree;
        }

        private bool IsApplicable() =>
            _scrollViewer.Content is ILogicalScrollable { IsLogicalScrollEnabled: true };

        private void OnPreviewPointerWheelChanged(object? sender, PointerWheelEventArgs e)
        {
            if (_disposed || !IsApplicable())
            {
                return;
            }

            var delta = e.Delta;
            if (delta.X == 0.0 && delta.Y == 0.0)
            {
                return;
            }

            if (IsFractional(delta.X) || IsFractional(delta.Y))
            {
                return;
            }

            var maximum = GetMaximumOffset();
            if (maximum.X <= 0.0 && maximum.Y <= 0.0)
            {
                return;
            }

            if (e.KeyModifiers.HasFlag(KeyModifiers.Shift) && delta.X == 0.0)
            {
                delta = new Vector(delta.Y, delta.X);
            }

            var offset = _scrollViewer.Offset;
            var canScrollX = maximum.X > 0.0 && CanMove(offset.X, maximum.X, -delta.X);
            var canScrollY = maximum.Y > 0.0 && CanMove(offset.Y, maximum.Y, -delta.Y);
            if (!canScrollX && !canScrollY)
            {
                return;
            }

            delta = new Vector(canScrollX ? delta.X : 0.0, canScrollY ? delta.Y : 0.0);
            if (!_isAnimating)
            {
                _isAnimating = true;
                _hasFrameTimestamp = false;
                _state.Reset(offset);
                _lastTickTimestamp = Stopwatch.GetTimestamp();
            }

            _state.ClampTarget(maximum);
            _state.AddWheelDelta(delta, maximum);
            ScheduleFrame();
            e.Handled = true;
        }

        private void OnPreviewPointerPressed(object? sender, PointerPressedEventArgs e) => StopAnimation();

        private void OnDetachedFromVisualTree(object? sender, VisualTreeAttachmentEventArgs e) => StopAnimation();

        private void OnScrollViewerPropertyChanged(object? sender, AvaloniaPropertyChangedEventArgs change)
        {
            if (change.Property != ScrollViewer.OffsetProperty || _applyingOffset || !_isAnimating)
            {
                return;
            }

            if (change.NewValue is Vector current && SmoothScrollState.NearlyEquals(current, _state.Offset, 0.5))
            {
                _state.Offset = current;
                return;
            }

            StopAnimation();
        }

        private void ScheduleFrame()
        {
            if (_isFrameScheduled || !_isAnimating || _disposed)
            {
                return;
            }

            if (TopLevel.GetTopLevel(_scrollViewer) is not { } topLevel)
            {
                StopAnimation();
                return;
            }

            _isFrameScheduled = true;
            topLevel.RequestAnimationFrame(OnAnimationFrame);
        }

        private void OnAnimationFrame(TimeSpan timestamp)
        {
            _isFrameScheduled = false;
            if (_disposed || !_isAnimating)
            {
                return;
            }

            var elapsed = _hasFrameTimestamp
                ? timestamp.TotalSeconds - _lastFrameSeconds
                : Stopwatch.GetElapsedTime(_lastTickTimestamp).TotalSeconds;
            _hasFrameTimestamp = true;
            _lastFrameSeconds = timestamp.TotalSeconds;
            if (elapsed < 0.0)
            {
                elapsed = 0.0;
            }

            if (!IsApplicable())
            {
                StopAnimation();
                return;
            }

            var maximum = GetMaximumOffset();
            _state.ClampTarget(maximum);
            _state.Offset = _scrollViewer.Offset;
            var next = _state.Advance(elapsed, out var active);
            _isAnimating = active;

            if (!SmoothScrollState.NearlyEquals(next, _scrollViewer.Offset, 0.001))
            {
                _applyingOffset = true;
                try
                {
                    _scrollViewer.SetCurrentValue(ScrollViewer.OffsetProperty, next);
                }
                finally
                {
                    _applyingOffset = false;
                }
            }

            if (_isAnimating)
            {
                ScheduleFrame();
            }
            else
            {
                _hasFrameTimestamp = false;
                _state.Reset(_scrollViewer.Offset);
            }
        }

        private void StopAnimation()
        {
            _isAnimating = false;
            _hasFrameTimestamp = false;
            _state.Reset(_scrollViewer.Offset);
        }

        private Vector GetMaximumOffset()
        {
            var extent = _scrollViewer.Extent;
            var viewport = _scrollViewer.Viewport;
            var width = double.IsFinite(extent.Width) && double.IsFinite(viewport.Width) ? Math.Max(0.0, extent.Width - viewport.Width) : 0.0;
            var height = double.IsFinite(extent.Height) && double.IsFinite(viewport.Height) ? Math.Max(0.0, extent.Height - viewport.Height) : 0.0;
            return new Vector(width, height);
        }

        private static bool CanMove(double current, double maximum, double direction) =>
            direction < 0.0 ? current > 0.01 : direction > 0.0 && current < maximum - 0.01;

        private static bool IsFractional(double value) =>
            Math.Abs(value - Math.Truncate(value)) > 0.000001;
    }
}