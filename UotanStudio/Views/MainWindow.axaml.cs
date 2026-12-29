using System.Collections.ObjectModel;
using System.Collections.Specialized;
using System.ComponentModel;
using Avalonia;
using Avalonia.Controls;
using Avalonia.Interactivity;
using Avalonia.Media;
using Avalonia.Styling;
using UotanStudio.Services.Ui;
using UotanStudio.ViewModels;
using UotanStudio.ViewModels.Shell.Devices;

namespace UotanStudio.Views;

public partial class MainWindow : Window
{
    private static readonly TimeSpan CloseSaveTimeout = TimeSpan.FromSeconds(15);

    private readonly MainViewModel _ownedViewModel;
    private bool _closeAfterSave;
    private bool _closing;
    private Task _sessionInitialization = Task.CompletedTask;
    private ObservableCollection<DeviceInfo>? _selectorDevices;
    private readonly List<MenuItem> _selectorDeviceItems = [];
    private readonly MainWindowNativeMenu? _nativeMenu;

    public MainWindow() : this(new MainViewModel()) { }

    /// <summary>
    /// Creates a window that owns the explicitly supplied shell for its lifetime.
    /// <para>创建在其生命周期内持有显式提供的外壳的窗口。</para>
    /// </summary>
    /// <param name="viewModel">
    /// The shell model instance this window owns for its lifetime.
    /// <para>该窗口在其生命周期内持有的外壳模型实例。</para>
    /// </param>
    internal MainWindow(MainViewModel viewModel)
    {

        _ownedViewModel = viewModel;
        DataContext = viewModel;
        InitializeComponent();
        viewModel.AttachMainWindow(this);
        if (OperatingSystem.IsMacOS())
        {
            _nativeMenu = new MainWindowNativeMenu(this, TopMenu);
            TitleBar.SizeChanged += OnTitleBarSizeChanged;
            DeviceSelectorMenu.SizeChanged += OnTitleBarSizeChanged;
            TopMenu.SizeChanged += OnTitleBarSizeChanged;
        }
        DeviceSelector.DataContextChanged += (_, _) => BindDeviceSelector();
        BindDeviceSelector();

        if (OperatingSystem.IsLinux())
        {
            TitleBar.Background = Brushes.Transparent;
            Views.Behaviors.WindowTitleBarBehavior.Attach(this, TitleBar);
        }
        Closed += (_, _) =>
        {
            CloseChildWindows();
            _nativeMenu?.Dispose();
            TitleBar.SizeChanged -= OnTitleBarSizeChanged;
            DeviceSelectorMenu.SizeChanged -= OnTitleBarSizeChanged;
            TopMenu.SizeChanged -= OnTitleBarSizeChanged;
            if (_selectorDevices is not null)
                _selectorDevices.CollectionChanged -= OnSelectorDevicesChanged;
            foreach (var item in _selectorDeviceItems)
            {
                ((DeviceInfo)item.DataContext!).PropertyChanged -= OnSelectorDevicePropertyChanged;
            }
            _selectorDeviceItems.Clear();
            try { _ownedViewModel.Dispose(); }
            catch (Exception ex) { Services.LogService.Instance.Write(Services.LogLevel.Error, "Lifecycle", ex.Message); }
        };
        Closing += MainWindow_Closing;
        Opened += (_, _) =>
        {
            if (DataContext is MainViewModel viewModel) _sessionInitialization = viewModel.InitializeAutoSaveAsync();
        };
    }

    /// <summary>
    /// Pre-builds all bottom tab pages on the current (UI) thread and installs them before the window is shown, so
    /// the first switch to flash, delivery, node editor or settings does not pay XAML parsing and construction cost.
    /// <para>在当前（UI）线程预构建全部底栏页签并在窗口显示前装入，使首次切换到烧录、交付、节点编辑或设置时
    /// 不承担 XAML 解析与构造开销。</para>
    /// </summary>
    internal void InstallPrebuiltTopLevelPages()
        => MainContentView.InstallPrebuiltPages(ViewModelViewRegistry.CreateAllTopLevelPages());

    /// <summary>
    /// Runs the top-level page prewarm callback while the splash window is visible, restoring every page as its
    /// tab content afterwards. Failures are logged by the caller.
    /// <para>在启动窗可见期间执行顶层页面预热回调，结束后恢复各页面为页签内容；失败由调用方记录日志。</para>
    /// </summary>
    /// <param name="prewarm">Receives each detached page and its host data context for off-screen realization.
    /// <para>接收每个取下的页面及宿主数据上下文以做离屏预热。</para></param>
    /// <returns>A task that completes once every page is restored as tab content.
    /// <para>所有页面还原为页签内容后完成的任务。</para></returns>
    internal Task PrewarmTopLevelPagesAsync(Func<Control, object?, Task> prewarm)
        => MainContentView.PrewarmTopLevelPagesAsync(prewarm);

    private void CloseChildWindows()
    {
        if (HostLifetimeProvider.Current is not { } host)
            return;
        foreach (var window in host.Windows.ToArray())
        {
            if (ReferenceEquals(window, this) || !window.IsVisible) continue;
            try
            {
                window.Close();

                if (window.IsVisible) window.Hide();
            }
            catch (Exception ex) { Services.LogService.Instance.Write(Services.LogLevel.Warn, "Lifecycle", ex.Message); }
        }
    }

    private void OnTitleBarSizeChanged(object? sender, SizeChangedEventArgs e)
    {

        var leftInset = TitleBarControls.Margin.Left + (TopMenu.IsVisible ? TopMenu.Bounds.Width : 0) + 12;
        var rightInset = DeviceSelectorMenu.Bounds.Width + DeviceSelectorMenu.Margin.Right + 12;
        MacWindowTitle.Margin = new Thickness(Math.Max(leftInset, rightInset), 0);
    }

    private void BindDeviceSelector()
    {
        if (_selectorDevices is not null)
            _selectorDevices.CollectionChanged -= OnSelectorDevicesChanged;
        _selectorDevices = (DeviceSelector.DataContext as MainViewModel)?.DeviceVM.Devices;
        if (_selectorDevices is not null)
            _selectorDevices.CollectionChanged += OnSelectorDevicesChanged;
        RefreshDeviceSelectorItems();
    }

    private void OnWindowEntryClick(object? sender, RoutedEventArgs e)
    {
        if (sender is not MenuItem { Tag: string key } item || item.IsEffectivelyEnabled)
        {
            return;
        }

        item.IsChecked = DataContext is MainViewModel shell && shell.MenuVM.WorkspacePanels.IsPanelVisible(key);
    }

    private void OnSelectorDevicesChanged(object? sender, NotifyCollectionChangedEventArgs e) => RefreshDeviceSelectorItems();

    private void RefreshDeviceSelectorItems()
    {

        for (var i = _selectorDeviceItems.Count - 1; i >= 0; i--)
        {
            var item = _selectorDeviceItems[i];
            var device = (DeviceInfo)item.DataContext!;
            if (_selectorDevices?.Contains(device) == true) continue;
            device.PropertyChanged -= OnSelectorDevicePropertyChanged;
            DeviceSelector.Items.Remove(item);
            _selectorDeviceItems.RemoveAt(i);
        }

        if (_selectorDevices is null) return;
        var theme = (ControlTheme)Resources["DeviceSelectorItemTheme"]!;
        for (var i = 0; i < _selectorDevices.Count; i++)
        {
            var device = _selectorDevices[i];
            var item = _selectorDeviceItems.FirstOrDefault(row => ReferenceEquals(row.DataContext, device));
            if (item is null)
            {
                item = new MenuItem { DataContext = device, Theme = theme };
                device.PropertyChanged += OnSelectorDevicePropertyChanged;
                _selectorDeviceItems.Add(item);
            }

            item.Header = device.ListTitle;
            if (DeviceSelector.Items.IndexOf(item) == i + 1) continue;
            DeviceSelector.Items.Remove(item);
            DeviceSelector.Items.Insert(i + 1, item);
        }
    }

    /// <summary>
    /// Keeps one selector entry's header in step with the device entry's list title, including model
    /// enrichment that arrives after the item was created.
    /// <para>让某个选择器条目的标题跟随设备条目的列表标题变化，包括条目创建之后才到达的型号补充信息。</para>
    /// </summary>
    private void OnSelectorDevicePropertyChanged(object? sender, PropertyChangedEventArgs e)
    {
        if (e.PropertyName is not (null or nameof(DeviceInfo.ListTitle)) || sender is not DeviceInfo device)
        {
            return;
        }

        foreach (var item in _selectorDeviceItems)
        {
            if (!ReferenceEquals(item.DataContext, device))
            {
                continue;
            }

            item.Header = device.ListTitle;
            return;
        }
    }


    private async void MainWindow_Closing(object? sender, System.ComponentModel.CancelEventArgs e)
    {
        if (_closeAfterSave || DataContext is not MainViewModel viewModel) return;

        e.Cancel = true;
        if (ViewModels.Workspace.ImageViewModel.Instance.IsOperating)
        {
            Services.LogService.Instance.Write(Services.LogLevel.Warn, "Images", "Wait for the image operation before closing. 请等待镜像操作完成后关闭。");
            return;
        }
        if (_closing) return;
        _closing = true;
        try
        {
            try
            {
                await _sessionInitialization;
            }
            catch (Exception ex)
            {
                Services.LogService.Instance.Write(Services.LogLevel.Error, "AutoSave", $"Close session initialization failed: {ex}");
                Services.LogService.Instance.FlushFileLog();
            }

            while (true)
            {
                var result = await FlushAutoSaveWithTimeoutAsync(viewModel);
                if (result.Status == Services.Ui.Workspace.CloseSaveStatus.Saved)
                {
                    RequestClose();
                    return;
                }
                if (result.Status == Services.Ui.Workspace.CloseSaveStatus.Cancelled)
                {
                    viewModel.ResumeAutoSave();
                    return;
                }

                var detail = DescribeCloseSaveFailure(result);
                Services.LogService.Instance.Write(Services.LogLevel.Error, "AutoSave", $"Close save {result.Status}: {detail}");
                Services.LogService.Instance.FlushFileLog();
                var choice = await Services.Ui.DialogService.AskCloseFailureAsync(this, detail);
                if (choice == Services.Ui.CloseFailureChoice.Retry) continue;
                if (choice == Services.Ui.CloseFailureChoice.CloseWithoutSaving)
                {
                    Services.LogService.Instance.Write(Services.LogLevel.Warn, "AutoSave", "Closing without a completed save at the user's request.");
                    Services.LogService.Instance.FlushFileLog();
                    RequestClose();
                    return;
                }

                viewModel.ResumeAutoSave();
                return;
            }
        }
        catch (Exception ex)
        {
            Services.LogService.Instance.Write(Services.LogLevel.Error, "AutoSave", $"Close aborted: {ex}");
            Services.LogService.Instance.FlushFileLog();
            viewModel.ResumeAutoSave();
        }
        finally
        {
            _closing = false;
        }
    }

    /// <summary>
    /// Runs the close-time flush but gives up waiting after <see cref="CloseSaveTimeout"/>, so a stuck save cannot
    /// mean the window never closes.
    /// <para>执行关闭前的保存，但超过 <see cref="CloseSaveTimeout"/> 后不再等待，避免卡住的保存使窗口永远关不掉。</para>
    /// </summary>
    /// <param name="viewModel">The shell whose autosave is flushed. <para>需要刷写自动保存的外壳视图模型。</para></param>
    /// <returns>The flush result, with a timeout or a thrown exception converted into a reportable failure.
    /// <para>刷写结果；超时或抛出的异常会转换为可报告的失败。</para></returns>
    private static async Task<Services.Ui.Workspace.CloseSaveResult> FlushAutoSaveWithTimeoutAsync(MainViewModel viewModel)
    {
        var flush = viewModel.FlushAutoSaveAsync();
        if (await Task.WhenAny(flush, Task.Delay(CloseSaveTimeout)) != flush)
        {
            Services.LogService.Instance.Write(Services.LogLevel.Error, "AutoSave",
                $"Close save did not finish within {CloseSaveTimeout.TotalSeconds:0} seconds and is still running.");
            Services.LogService.Instance.FlushFileLog();
            return Services.Ui.Workspace.CloseSaveResult.TimedOut;
        }

        try
        {
            return await flush;
        }
        catch (Exception ex)
        {
            Services.LogService.Instance.Write(Services.LogLevel.Error, "AutoSave", $"Close save threw: {ex}");
            Services.LogService.Instance.FlushFileLog();
            return Services.Ui.Workspace.CloseSaveResult.Failed(ex.Message);
        }
    }

    /// <summary>
    /// Builds the localized body of the close-failure prompt.
    /// <para>构建关闭失败提示的本地化正文。</para>
    /// </summary>
    /// <param name="result">The failed flush result. <para>失败的刷写结果。</para></param>
    /// <returns>The prompt body. <para>提示正文。</para></returns>
    private static string DescribeCloseSaveFailure(Services.Ui.Workspace.CloseSaveResult result)
    {
        var language = Services.LanguageService.Instance;
        if (result.Status == Services.Ui.Workspace.CloseSaveStatus.TimedOut)
            return language.GetString("Dialog_CloseSaveTimeoutMessage", (int)CloseSaveTimeout.TotalSeconds);

        var reason = string.IsNullOrWhiteSpace(result.Detail)
            ? language.GetString("Dialog_CloseSaveUnknown")
            : result.Detail;
        return language.GetString("Dialog_CloseSaveFailedMessage", reason);
    }

    /// <summary>
    /// Lets the pending close pass through the <c>Closing</c> handler on the next dispatcher turn.
    /// <para>让挂起的关闭在下一次调度器回合通过 <c>Closing</c> 处理器。</para>
    /// </summary>
    private void RequestClose()
    {
        _closeAfterSave = true;
        Avalonia.Threading.Dispatcher.UIThread.Post(Close);
    }
}