using System.ComponentModel;
using Avalonia;
using Avalonia.Animation.Easings;
using Avalonia.Controls;
using Avalonia.Layout;
using Avalonia.Rendering.Composition;
using Avalonia.Threading;
using UotanStudio.ViewModels;
using Ursa.Controls;

namespace UotanStudio.Views;

/// <summary>Shows startup progress and transitions to the main window.
/// <para>显示启动进度，并在启动完成后切换到主窗口。</para></summary>
public partial class MainSplashWindow : SplashWindow
{
    internal Task? StartupTask { get; set; }

    internal Window? PreparedMainWindow { get; set; }

    private static readonly Size PrewarmViewport = new(1600, 900);

    /// <summary>
    /// Hosts a page invisibly inside the visible splash window and lets two layout turns realize its templates,
    /// styles and text layout before the main window is shown. Layout work runs through the normal dispatcher
    /// loop between those turns rather than inside a nested job pump.
    /// <para>把页面不可见地挂到可见启动窗，并通过两轮布局在主窗口显示前完成控件模板、样式与文本布局初始化；两轮之间的布局工作经正常调度器循环执行，不嵌套作业泵。</para>
    /// </summary>
    /// <param name="page">The page to pre-realize; it must not have a visual parent on entry.
    /// <para>要预热的页面；进入时不能已有视觉父级。</para></param>
    /// <param name="dataContext">Data context supplied to the invisible host so inherited bindings resolve as they
    /// do under the page's content page; the page's own local data-context bindings are left untouched.
    /// <para>提供给不可见宿主的数据上下文，使继承绑定与原内容页下的解析一致；页面自身的本地数据上下文绑定保持不变。</para></param>
    /// <returns>A task that completes once both layout turns and the detach finished.
    /// <para>两轮布局与卸载完成后完成的任务。</para></returns>
    internal async Task PrewarmPageAsync(Control page, object? dataContext)
    {
        var host = new ContentControl
        {
            Width = PrewarmViewport.Width,
            Height = PrewarmViewport.Height,
            HorizontalContentAlignment = HorizontalAlignment.Stretch,
            VerticalContentAlignment = VerticalAlignment.Stretch,
            IsHitTestVisible = false,
            Opacity = 0,
            DataContext = dataContext ?? page.DataContext ?? new object()
        };
        try
        {
            host.Content = page;
            PrewarmLayer.Children.Add(host);
            UpdateLayout();
            await Dispatcher.UIThread.InvokeAsync(static () => { }, DispatcherPriority.Background);
            UpdateLayout();
            await Dispatcher.UIThread.InvokeAsync(static () => { }, DispatcherPriority.Background);
            UpdateLayout();
        }
        finally
        {
            host.Content = null;
            PrewarmLayer.Children.Remove(host);
        }
    }

    /// <summary>
    /// Initializes the splash window.
    /// <para>初始化启动窗。</para>
    /// </summary>
    public MainSplashWindow()
    {
        InitializeComponent();
        DataContextChanged += OnDataContextChanged;
        ProgressFill.AttachedToVisualTree += OnFillAttached;
    }

    /// <summary>
    /// Waits for the completed progress state to reach the render thread before closing.
    /// <para>等待完成态进度到达渲染线程后再关闭。</para>
    /// </summary>
    internal async Task PresentCompletionAsync()
    {
        UpdateLayout();
        if (IsVisible && ElementComposition.GetElementVisual(this)?.Compositor is { } compositor)
        {
            var batch = compositor.RequestCompositionBatchCommitAsync();
            try
            {
                await batch.Rendered.WaitAsync(TimeSpan.FromSeconds(1));
            }
            catch (TimeoutException)
            {

            }
        }
    }

    private SplashViewModel? _viewModel;
    private bool _fillComposed;
    private bool _fillRevealed;
    private double _currentRatio;
    private double _pendingRatio;

    private void OnDataContextChanged(object? sender, EventArgs e)
    {
        if (_viewModel is not null)
        {
            _viewModel.PropertyChanged -= OnViewModelPropertyChanged;
        }

        _viewModel = DataContext as SplashViewModel;
        if (_viewModel is null)
        {
            return;
        }

        _currentRatio = _viewModel.TargetProgress;
        _viewModel.PropertyChanged += OnViewModelPropertyChanged;
        ApplyProgress(_currentRatio);
    }

    private void OnViewModelPropertyChanged(object? sender, PropertyChangedEventArgs e)
    {
        if (e.PropertyName == nameof(SplashViewModel.TargetProgress) && _viewModel is not null)
        {
            ApplyProgress(_viewModel.TargetProgress);
        }
    }

    private void OnFillAttached(object? sender, VisualTreeAttachmentEventArgs e)
    {
        _fillComposed = true;
        ApplyProgress(_pendingRatio);
    }

    /// <summary>
    /// Tweens the indicator fill toward <paramref name="ratio"/> with a compositor <c>Scale</c> animation, so phase
    /// steps glide instead of snapping. The animation runs on the compositor thread and therefore keeps advancing
    /// while the UI thread is busy decompressing resources or pre-building the main window.
    /// <para>用合成层 <c>Scale</c> 动画把填充平滑推向 <paramref name="ratio"/>，使阶段跳变表现为滑动而非突变。动画在合成线程
    /// 上运行，故 UI 线程解压资源或预构建主窗口时仍能持续推进。</para>
    /// </summary>
    /// <param name="ratio">Target fill ratio, clamped to <c>0..1</c>.<para>目标填充比例，被限制在 <c>0..1</c>。</para></param>
    /// <remarks>
    /// The end value is committed as the base so the fill settles there when the transient animation completes.
    /// <para>终值被提交为基准值，使瞬时动画结束后填充停在终值上。</para>
    /// </remarks>
    private void ApplyProgress(double ratio)
    {
        ratio = Math.Clamp(ratio, 0d, 1d);
        if (!_fillComposed)
        {
            _pendingRatio = ratio;
            return;
        }

        if (ElementComposition.GetElementVisual(ProgressFill) is not { } visual)
        {
            _pendingRatio = ratio;
            return;
        }

        if (!_fillRevealed)
        {
            ProgressFill.Opacity = 1d;
            _fillRevealed = true;
        }

        var from = (float)_currentRatio;
        var to = (float)ratio;
        _currentRatio = ratio;

        var animation = visual.Compositor.CreateVector3DKeyFrameAnimation();
        animation.Duration = TimeSpan.FromMilliseconds(450);
        animation.InsertKeyFrame(0f, new Vector3D(from, 1f, 1f));
        animation.InsertKeyFrame(1f, new Vector3D(to, 1f, 1f), new CubicEaseOut());
        visual.StartAnimation("Scale", animation);
        visual.Scale = new Vector3D(to, 1f, 1f);
    }

    /// <summary>
    /// Allows closing only after the startup sequence has completed.
    /// <para>等待启动序列完成后允许关闭。</para>
    /// </summary>
    protected override async Task<bool> CanClose()
    {
        if (StartupTask is not null)
        {
            await StartupTask.ConfigureAwait(true);
        }
        return true;
    }

    /// <summary>
    /// Creates and returns the main window (called by the splash theme SplashWindow on close);
    /// prefers the instance pre-built during the startup sequence to avoid transition jank.
    /// <para>创建并返回主窗口（由启动窗主题 SplashWindow 在关闭时调用）；优先返回启动序列中
    /// 预构建的实例，避免过渡到主窗体时卡顿。</para>
    /// </summary>
    protected override Task<Window?> CreateNextWindow()
        => Task.FromResult<Window?>(PreparedMainWindow ?? new MainWindow());
}