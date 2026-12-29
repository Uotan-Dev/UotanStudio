using System.ComponentModel;
using System.Diagnostics;
using Avalonia;
using Avalonia.Controls;
using Avalonia.Controls.Primitives;
using Avalonia.Input;
using Avalonia.Interactivity;
using Avalonia.Media;
using Avalonia.Threading;
using Avalonia.VisualTree;
using AvaloniaEdit.Document;
using AvaloniaEdit.Rendering;
using UotanStudio.ViewModels.Flash;
using UotanStudio.Views.Behaviors;
using UotanStudio.Views.Controls;

namespace UotanStudio.Views.Flash;

/// <summary>
/// Flash page: package selection, partition list, action panel and log output.
/// <para>烧录页面：刷机包选择、分区列表、操作面板与日志输出。</para>
/// </summary>
/// <remarks>
/// The page owns the controls and forwards every action to <see cref="FlashViewModel"/>, which holds the
/// flash orchestration, its state and the application services.
/// <para>本页持有控件并把每个动作转发给 <see cref="FlashViewModel"/>；刷写编排、状态与应用服务由视图模型持有。</para>
/// </remarks>
public partial class FlashView : UserControl
{
    private const double PageMargin = 12;
    private const double PaneGap = 12;
    private const double ActionPaneWidth = 320;
    private const double MinimumLogWidth = 340;
    private const double MinimumListWidth = 360;
    private const double WideLogShare = 1;
    private const double WideListShare = 2.5;

    private const double WideMinimumWidth =
        ((MinimumLogWidth * (WideLogShare + WideListShare)) / WideLogShare) +
        (PaneGap * 2) + ActionPaneWidth + (PageMargin * 2);
    private const double StackedListHeight = 700;
    private const double StackedLogMinimumHeight = 400;
    private const double MinimumPackageRowWidth = 630;

    private readonly FlashViewModel _model = new();
    private bool? _wide;
    private bool? _packageButtonsStacked;

    /// <summary>Creates the page and applies the layout for the current width. <para>构造页面并应用当前宽度的布局。</para></summary>
    public FlashView()
    {
        InitializeComponent();
        LogBox.Options.EnableHyperlinks = false;
        LogBox.Options.EnableEmailHyperlinks = false;
        LogBox.Options.AllowScrollBelowDocument = false;
        LogBox.Document.UndoStack.SizeLimit = 0;
        LogBox.Loaded += OnLogBoxLoaded;
        LogBox.ActualThemeVariantChanged += (_, _) => LogBox.TextArea.TextView.Redraw();
        LogBox.TextArea.TextView.LineTransformers.Add(new LogLineColorizer(this));
        LogBox.TextArea.SelectionChanged += OnLogBoxSelectionChanged;
        LogBox.Document.Text = _model.LogText;
        _model.PropertyChanged += OnModelPropertyChanged;
        DataContext = _model;
        _model.Attach(this);
        AttachedToVisualTree += (_, _) => _model.OnAttached();
        DetachedFromVisualTree += (_, _) => _model.OnDetached();
        SizeChanged += (_, _) => UpdateResponsiveLayout();
        UpdateResponsiveLayout();

        PartitionGrid.TemplateApplied += (_, e) =>
        {
            StopPartitionScroll();
            _partitionRows = e.NameScope.Find<DataGridRowsPresenter>("PART_RowsPresenter");
            _partitionScrollBar = e.NameScope.Find<ScrollBar>("PART_VerticalScrollbar");
        };
        PartitionGrid.AddHandler(PointerWheelChangedEvent, OnPartitionWheel, RoutingStrategies.Tunnel);
        PartitionGrid.AddHandler(PointerPressedEvent, (_, _) => StopPartitionScroll(), RoutingStrategies.Tunnel);
        PartitionGrid.AddHandler(KeyDownEvent, (_, _) => StopPartitionScroll(), RoutingStrategies.Tunnel);
        PartitionGrid.DetachedFromVisualTree += (_, _) => StopPartitionScroll();

        PartitionGrid.AddHandler(RequestBringIntoViewEvent, static (_, e) => e.Handled = true);
        PartitionPane.AddHandler(RequestBringIntoViewEvent, static (_, e) => e.Handled = true);
        PageScroll.AddHandler(RequestBringIntoViewEvent, static (_, e) => e.Handled = true, RoutingStrategies.Tunnel);
    }

    private readonly EditorSmoothScrollBehavior.SmoothScrollState _partitionScroll = new();
    private DataGridRowsPresenter? _partitionRows;
    private ScrollBar? _partitionScrollBar;
    private long _partitionScrollTick;
    private int _partitionGestureId;
    private bool _partitionFramePending;

    private void StopPartitionScroll() => _partitionScrollTick = 0;

    private void OnPartitionWheel(object? sender, PointerWheelEventArgs e)
    {
        var delta = e.Delta;
        if (e.KeyModifiers != KeyModifiers.None || delta.X != 0 || delta.Y == 0 ||
            Math.Abs(delta.Y - Math.Truncate(delta.Y)) > 0.000001 || _partitionRows is null ||
            _partitionScrollBar is not { IsVisible: true, Maximum: > 0 } bar ||
            (delta.Y > 0 ? bar.Value <= 0 : bar.Value >= bar.Maximum) ||
            TopLevel.GetTopLevel(PartitionGrid) is not { } topLevel)
        {
            StopPartitionScroll();
            return;
        }

        if (_partitionScrollTick == 0)
        {
            _partitionScroll.Reset(new Vector(0, bar.Value));
            _partitionGestureId = ScrollGestureEventArgs.GetNextFreeId();
            _partitionScrollTick = Stopwatch.GetTimestamp();
            if (!_partitionFramePending)
            {
                _partitionFramePending = true;
                topLevel.RequestAnimationFrame(AdvancePartitionScroll);
            }
        }

        _partitionScroll.AddWheelDelta(delta, new Vector(0, bar.Maximum));
        e.Handled = true;
    }

    private void AdvancePartitionScroll(TimeSpan _)
    {
        _partitionFramePending = false;
        if (_partitionScrollTick == 0 || _partitionRows is null ||
            _partitionScrollBar is not { IsVisible: true, Maximum: > 0 } bar ||
            TopLevel.GetTopLevel(PartitionGrid) is not { } topLevel)
        {
            StopPartitionScroll();
            return;
        }

        var now = Stopwatch.GetTimestamp();
        var elapsed = Stopwatch.GetElapsedTime(_partitionScrollTick, now).TotalSeconds;
        _partitionScrollTick = now;
        _partitionScroll.ClampTarget(new Vector(0, bar.Maximum));
        var current = new Vector(0, bar.Value);
        _partitionScroll.Offset = current;
        var next = _partitionScroll.Advance(elapsed, out var active);

        var gesture = new ScrollGestureEventArgs(_partitionGestureId, next - current);
        _partitionRows.RaiseEvent(gesture);
        if (active && gesture.Handled && _partitionScrollTick != 0)
        {
            _partitionFramePending = true;
            topLevel.RequestAnimationFrame(AdvancePartitionScroll);
        }
        else
        {
            StopPartitionScroll();
        }
    }

    private void UpdateResponsiveLayout()
    {
        if (Bounds.Width <= 0)
        {
            return;
        }

        var wide = Bounds.Width >= WideMinimumWidth;
        if (_wide == wide)
        {
            return;
        }

        _wide = wide;
        if (wide)
        {
            PartitionPane.ClearValue(HeightProperty);
            PartitionPane.ClearValue(MaxHeightProperty);
            ActionPane.ClearValue(HeightProperty);
            ActionPane.ClearValue(MaxHeightProperty);

            PageScroll.VerticalScrollBarVisibility = ScrollBarVisibility.Disabled;
            FlashLayout.ColumnDefinitions =
            [
                new ColumnDefinition(new GridLength(WideLogShare, GridUnitType.Star)) { MinWidth = MinimumLogWidth },
                new ColumnDefinition(new GridLength(PaneGap)),
                new ColumnDefinition(new GridLength(WideListShare, GridUnitType.Star)) { MinWidth = MinimumListWidth },
                new ColumnDefinition(new GridLength(PaneGap)),
                new ColumnDefinition(new GridLength(ActionPaneWidth))
            ];
            FlashLayout.RowDefinitions =
            [
                new RowDefinition(GridLength.Auto),
                GapRow(),
                new RowDefinition(GridLength.Star),
                new RowDefinition(new GridLength(0)),
                new RowDefinition(new GridLength(0))
            ];
            Place(PackageBar, row: 0, column: 2);
            Place(LogPane, row: 0, column: 0, rowSpan: 3);
            Place(PartitionPane, row: 2, column: 2);
            Place(ActionPane, row: 0, column: 4, rowSpan: 3);
            LogOverallProgress.IsVisible = true;
            PartitionOverallProgress.IsVisible = false;
            LogBoxContainer.Margin = new Thickness(12, 0, 12, 8);
        }
        else
        {
            var barHeight = _packageButtonsStacked == true ? 94d : 54d;
            var actionHeight = barHeight + PaneGap + StackedListHeight;

            PageScroll.VerticalScrollBarVisibility = ScrollBarVisibility.Auto;
            FlashLayout.ColumnDefinitions =
            [
                new ColumnDefinition(GridLength.Star),
                new ColumnDefinition(new GridLength(PaneGap)),
                new ColumnDefinition(new GridLength(ActionPaneWidth)),
                new ColumnDefinition(new GridLength(0)),
                new ColumnDefinition(new GridLength(0))
            ];
            FlashLayout.RowDefinitions =
            [
                new RowDefinition(GridLength.Auto) { MaxHeight = barHeight + 2 },
                GapRow(),
                new RowDefinition(new GridLength(StackedListHeight, GridUnitType.Pixel))
                {
                    MinHeight = StackedListHeight,
                    MaxHeight = StackedListHeight
                },
                GapRow(),
                new RowDefinition(new GridLength(StackedLogMinimumHeight, GridUnitType.Pixel))
                {
                    MinHeight = StackedLogMinimumHeight
                }
            ];
            Place(PackageBar, row: 0, column: 0);
            Place(PartitionPane, row: 2, column: 0);
            Place(ActionPane, row: 0, column: 2, rowSpan: 3);
            Place(LogPane, row: 4, column: 0, columnSpan: 3);
            LogOverallProgress.IsVisible = false;
            PartitionOverallProgress.IsVisible = true;
            LogBoxContainer.Margin = new Thickness(12, 0, 12, 12);

            PartitionPane.Height = StackedListHeight;
            PartitionPane.MaxHeight = StackedListHeight;
            ActionPane.Height = actionHeight;
            ActionPane.MaxHeight = actionHeight;
        }
    }

    /// <summary>
    /// Creates a fixed-height gap row; the maximum height stops a row-spanned pane from inflating it.
    /// <para>创建固定厚度的间隔行；限制最大高度，避免跨行面板把间隔行撑高。</para>
    /// </summary>
    /// <returns>The gap row definition. <para>间隔行定义。</para></returns>
    private static RowDefinition GapRow() => new(new GridLength(PaneGap)) { MaxHeight = PaneGap };

    /// <summary>
    /// Places a pane at the given grid position; spans are always rewritten so the previous layout's merges never stick.
    /// <para>把栏位放到网格的指定行列；每次显式重设跨度，避免上一种布局的合并单元格残留。</para>
    /// </summary>
    /// <param name="control">The control to place. <para>要摆放的控件。</para></param>
    /// <param name="row">The target row. <para>目标行。</para></param>
    /// <param name="column">The target column. <para>目标列。</para></param>
    /// <param name="rowSpan">The row span. <para>行跨度。</para></param>
    /// <param name="columnSpan">The column span. <para>列跨度。</para></param>
    private static void Place(Control control, int row, int column, int rowSpan = 1, int columnSpan = 1)
    {
        Grid.SetRow(control, row);
        Grid.SetColumn(control, column);
        Grid.SetRowSpan(control, rowSpan);
        Grid.SetColumnSpan(control, columnSpan);
    }

    /// <summary>
    /// Package-bar adaptation: when the row is too narrow the two buttons wrap under the path box.
    /// <para>刷机包一行的自适应：宽度不足时把两个按钮换到路径框下方。</para>
    /// </summary>
    /// <param name="sender">The event source. <para>事件源。</para></param>
    /// <param name="e">The size-change arguments. <para>尺寸变更参数。</para></param>
    private void OnPackageBarSizeChanged(object? sender, SizeChangedEventArgs e)
    {
        if (PackageBarGrid.Bounds.Width <= 0)
        {
            return;
        }

        var stacked = PackageBarGrid.Bounds.Width < MinimumPackageRowWidth;
        if (_packageButtonsStacked == stacked)
        {
            return;
        }

        _packageButtonsStacked = stacked;

        Dispatcher.UIThread.Post(() => ApplyPackageBarLayout(stacked), DispatcherPriority.Loaded);
    }

    /// <summary>
    /// Rebuilds the package row for the requested arrangement; rows, columns and spans are always rewritten.
    /// <para>按需要的排布重建刷机包一行；每次显式重设行列与跨度，避免残留上一次的合并单元格。</para>
    /// </summary>
    /// <param name="stacked">Whether the buttons wrap onto a second row. <para>是否使用按钮换行的两行排布。</para></param>
    private void ApplyPackageBarLayout(bool stacked)
    {
        if (stacked)
        {
            PackageBarGrid.RowDefinitions =
            [
                new RowDefinition(GridLength.Auto),
                new RowDefinition(new GridLength(8)),
                new RowDefinition(GridLength.Auto)
            ];
            PackageBarGrid.ColumnDefinitions =
            [
                new ColumnDefinition(GridLength.Auto),
                new ColumnDefinition(GridLength.Star)
            ];
            Place(PackageButtonRow, row: 2, column: 0, columnSpan: 2);
            PackageButtonRow.HorizontalAlignment = Avalonia.Layout.HorizontalAlignment.Right;
        }
        else
        {
            PackageBarGrid.RowDefinitions = [new RowDefinition(GridLength.Auto)];
            PackageBarGrid.ColumnDefinitions =
            [
                new ColumnDefinition(GridLength.Auto),
                new ColumnDefinition(GridLength.Star),
                new ColumnDefinition(GridLength.Auto)
            ];
            Place(PackageButtonRow, row: 0, column: 2);
            PackageButtonRow.HorizontalAlignment = Avalonia.Layout.HorizontalAlignment.Stretch;
        }

        if (_wide == false)
        {
            var barHeight = stacked ? 94d : 54d;
            if (FlashLayout.RowDefinitions.Count > 0)
            {
                FlashLayout.RowDefinitions[0].MaxHeight = barHeight + 2;
            }

            var actionHeight = barHeight + PaneGap + StackedListHeight;
            ActionPane.Height = actionHeight;
            ActionPane.MaxHeight = actionHeight;
        }
    }

    private void OnPackagePathLostFocus(object? sender, RoutedEventArgs e) => _model.OnPackagePathLostFocus(sender, e);
    private void OnChooseFileClick(object? sender, RoutedEventArgs e) => _model.OnChooseFileClick(sender, e);
    private void OnChooseFolderClick(object? sender, RoutedEventArgs e) => _model.OnChooseFolderClick(sender, e);
    private void OnGetPackageClick(object? sender, RoutedEventArgs e) => _model.OnGetPackageClick(sender, e);
    private void OnClearLogClick(object? sender, RoutedEventArgs e)
    {
        _model.OnClearLogClick(sender, e);
        LogBox.Document.Text = _model.LogText;
    }

    private void OnLogBoxLoaded(object? sender, RoutedEventArgs e)
    {
        LogEditorMetrics.ApplyLineHeight(LogBox);
        var scroller = LogBox.GetVisualDescendants().OfType<ScrollViewer>().FirstOrDefault();
        scroller?.SetCurrentValue(ScrollViewer.AllowAutoHideProperty, true);
    }

    private void OnLogBoxSelectionChanged(object? sender, EventArgs e)
        => CopySelectionMenuItem.IsEnabled = LogBox.SelectionLength > 0;

    private void OnModelPropertyChanged(object? sender, PropertyChangedEventArgs e)
    {
        if (e.PropertyName == nameof(FlashViewModel.LogText))
        {
            LogBox.Document.Text = _model.LogText;
        }
    }

    private void OnCopySelectionClick(object? sender, RoutedEventArgs e) => LogBox.Copy();
    private void OnSelectAllClick(object? sender, RoutedEventArgs e) => LogBox.SelectAll();

    private sealed class LogLineColorizer(Control host) : DocumentColorizingTransformer
    {
        protected override void ColorizeLine(DocumentLine line)
        {
            if (line.Length == 0)
            {
                return;
            }

            var text = CurrentContext.Document.GetText(line);
            var key = ResolveBrushKey(text);
            if (key is null)
            {
                ChangeLinePart(line.Offset, line.EndOffset, static element =>
                    element.TextRunProperties.SetBaselineAlignment(BaselineAlignment.Center));
                return;
            }

            if (host.TryFindResource(key, host.ActualThemeVariant, out var resource) && resource is IBrush brush)
            {
                ChangeLinePart(line.Offset, line.EndOffset, element =>
                {
                    element.TextRunProperties.SetForegroundBrush(brush);
                    element.TextRunProperties.SetBaselineAlignment(BaselineAlignment.Center);
                });
            }
        }

        private static string? ResolveBrushKey(string text)
        {
            if (text.Contains("[Fatal]", StringComparison.OrdinalIgnoreCase)) return "LogFatalBrush";
            if (text.Contains("[Error]", StringComparison.OrdinalIgnoreCase)) return "LogErrorBrush";
            if (text.Contains("[Warn]", StringComparison.OrdinalIgnoreCase)) return "LogWarnBrush";
            if (text.Contains("[Info]", StringComparison.OrdinalIgnoreCase)) return "LogInfoBrush";
            if (text.Contains("[Debug]", StringComparison.OrdinalIgnoreCase)) return "LogDebugBrush";
            if (text.Contains("[Trace]", StringComparison.OrdinalIgnoreCase)) return "LogTraceBrush";
            return null;
        }
    }
    private void OnChoosePartitionImageClick(object? sender, RoutedEventArgs e) => _model.OnChoosePartitionImageClick(sender, e);
    private void OnAddPartitionClick(object? sender, RoutedEventArgs e) => _model.OnAddPartitionClick(sender, e);
    private void OnDeletePartitionsClick(object? sender, RoutedEventArgs e) => _model.OnDeletePartitionsClick(sender, e);
    private void OnLoadBootClick(object? sender, RoutedEventArgs e) => _model.OnLoadBootClick(sender, e);
    private void OnReadInfoClick(object? sender, RoutedEventArgs e) => _model.OnReadInfoClick(sender, e);
    private void OnReadPartitionTableClick(object? sender, RoutedEventArgs e) =>
        _model.OnReadPartitionTableClick(sender, e);
    private void OnFlashSelectedClick(object? sender, RoutedEventArgs e) => _model.OnFlashSelectedClick(sender, e);
    private void OnFlashEdlBundleClick(object? sender, RoutedEventArgs e) => _model.OnFlashEdlBundleClick(sender, e);
    private void OnEraseSelectedClick(object? sender, RoutedEventArgs e) => _model.OnEraseSelectedClick(sender, e);

    private void OnSlotSetBClick(object? sender, RoutedEventArgs e) => _model.OnSlotSetBClick(sender, e);
    private void OnCancelFlashClick(object? sender, RoutedEventArgs e) => _model.OnCancelFlashClick(sender, e);
    private void OnRootFileSourceChanged(object? sender, SelectionChangedEventArgs e) => _model.OnRootFileSourceChanged(sender, e);
    private void OnReadbackSelectedClick(object? sender, RoutedEventArgs e) => _model.OnReadbackSelectedClick(sender, e);
    private void OnChooseRootPackageClick(object? sender, RoutedEventArgs e) => _model.OnChooseRootPackageClick(sender, e);
    private void OnMtkFlashClick(object? sender, RoutedEventArgs e) => _model.OnMtkFlashClick(sender, e);
    private void OnMtkReadbackClick(object? sender, RoutedEventArgs e) => _model.OnMtkReadbackClick(sender, e);
    private void OnMtkEraseClick(object? sender, RoutedEventArgs e) => _model.OnMtkEraseClick(sender, e);
    private void OnMtkSetSpeedClick(object? sender, RoutedEventArgs e) => _model.OnMtkSetSpeedClick(sender, e);
    private void OnMtkRebootClick(object? sender, RoutedEventArgs e) => _model.OnMtkRebootClick(sender, e);
    private void OnMtkXmlPropertyQueryClick(object? sender, RoutedEventArgs e) => _model.OnMtkXmlPropertyQueryClick(sender, e);
    private void OnEdlChooseSignatureClick(object? sender, RoutedEventArgs e) => _model.OnEdlChooseSignatureClick(sender, e);
    private void OnEdlProgrammerPickChanged(object? sender, SelectionChangedEventArgs e) => _model.OnEdlProgrammerPickChanged(sender, e);
    private void OnEdlReadLunClick(object? sender, RoutedEventArgs e) => _model.OnEdlReadLunClick(sender, e);
    private void OnEdlSetBootableClick(object? sender, RoutedEventArgs e) => _model.OnEdlSetBootableClick(sender, e);
    private void OnEdlPartitionDigestClick(object? sender, RoutedEventArgs e) => _model.OnEdlPartitionDigestClick(sender, e);
    private void OnExtractSelectedClick(object? sender, RoutedEventArgs e) => _model.OnExtractSelectedClick(sender, e);
    private void OnBuildWiredPackageClick(object? sender, RoutedEventArgs e) => _model.OnBuildWiredPackageClick(sender, e);
    private void OnSlotResetCurrentClick(object? sender, RoutedEventArgs e) => _model.OnSlotResetCurrentClick(sender, e);
    private void OnSlotSetAClick(object? sender, RoutedEventArgs e) => _model.OnSlotSetAClick(sender, e);
    private void OnRkEnterMaskromClick(object? sender, RoutedEventArgs e) => _model.OnRkEnterMaskromClick(sender, e);
    private void OnRkExportConfigClick(object? sender, RoutedEventArgs e) => _model.OnRkExportConfigClick(sender, e);
    private void OnRkTestDeviceClick(object? sender, RoutedEventArgs e) => _model.OnRkTestDeviceClick(sender, e);
    private void OnRkGetStorageClick(object? sender, RoutedEventArgs e) => _model.OnRkGetStorageClick(sender, e);
    private void OnRkSwitchStorageClick(object? sender, RoutedEventArgs e) => _model.OnRkSwitchStorageClick(sender, e);
    private void OnRkEraseFlashClick(object? sender, RoutedEventArgs e) => _model.OnRkEraseFlashClick(sender, e);
    private void OnRkEraseSystemClick(object? sender, RoutedEventArgs e) => _model.OnRkEraseSystemClick(sender, e);
    private void OnRkLowerFormatClick(object? sender, RoutedEventArgs e) => _model.OnRkLowerFormatClick(sender, e);
    private void OnRkEraseUserDataClick(object? sender, RoutedEventArgs e) => _model.OnRkEraseUserDataClick(sender, e);
    private void OnRkUserSectorMapClick(object? sender, RoutedEventArgs e) => _model.OnRkUserSectorMapClick(sender, e);
    private void OnRkLbaReadClick(object? sender, RoutedEventArgs e) => _model.OnRkLbaReadClick(sender, e);
    private void OnRkLbaWriteClick(object? sender, RoutedEventArgs e) => _model.OnRkLbaWriteClick(sender, e);
    private void OnRkEraseSectorsClick(object? sender, RoutedEventArgs e) => _model.OnRkEraseSectorsClick(sender, e);
    private void OnNvidiaRebootBootloaderClick(object? sender, RoutedEventArgs e) => _model.OnNvidiaRebootBootloaderClick(sender, e);
    private void OnNvidiaRebootRecoveryClick(object? sender, RoutedEventArgs e) => _model.OnNvidiaRebootRecoveryClick(sender, e);
    private void OnNvidiaRebootForcedRecoveryClick(object? sender, RoutedEventArgs e) => _model.OnNvidiaRebootForcedRecoveryClick(sender, e);
    private void OnNvidiaEnterRcmClick(object? sender, RoutedEventArgs e) => _model.OnNvidiaEnterRcmClick(sender, e);
}