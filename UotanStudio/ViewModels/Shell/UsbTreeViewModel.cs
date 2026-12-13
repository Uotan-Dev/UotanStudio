using System.Collections.ObjectModel;
using System.Globalization;
using System.Text;
using Avalonia.Threading;
using CommunityToolkit.Mvvm.ComponentModel;
using CommunityToolkit.Mvvm.Input;
using CommunityToolkit.Mvvm.Messaging;
using UotanStudio.Comm.Knowledge.Ports;
using UotanStudio.Comm.Transports.Usb.Abstractions;
using UotanStudio.Messages;
using UotanStudio.Services;
using UotanStudio.Services.Devices;

namespace UotanStudio.ViewModels.Shell;

/// <summary>
/// View model of the USB tree window: it reads the USB bus topology through the host device-monitor
/// service, renders node texts against the reporting backend's capabilities, and supports selection,
/// an Android-only filter, expand/collapse, text export and auto-refresh on device changes. The tree is
/// strictly informational; the top bar pre-installs driver access for short-lived download ports before
/// a device is attached. Reads always run on a background thread while UI state is updated on the UI
/// thread only.
/// <para>USB 树窗口视图模型：经宿主设备监视服务读取 USB 总线拓扑，按后端能力生成节点文本，支持选择、
/// 只看 Android 相关、展开/折叠、文本导出与设备变更自动刷新。树严格只作信息展示；顶栏在设备接入前为
/// 短暂出现的下载端口预装驱动访问。读取一律在后台线程执行，界面状态只在 UI 线程更新。</para>
/// </summary>
public sealed partial class UsbTreeViewModel : ViewModelBase, IDisposable
{
    private const int DebounceMilliseconds = 250;
    private const int ExpansionMemoryLimit = 4096;
    private const string TextSeparator = " · ";

    private readonly Func<UsbTopologyResult?> _readTopology;
    private readonly IUsbDriverConfigService _driverConfig;
    private readonly Dictionary<string, bool> _expandedById = new(StringComparer.Ordinal);
    private readonly bool _monitorsDevices;
    private readonly Lock _sync = new();
    private Timer? _debounce;
    private Task? _refreshTask;
    private UsbTopologyResult? _lastResult;
    private int _visibleCount;
    private bool _rerunRequested;
    private bool _initialized;
    private volatile bool _disposed;

    /// <summary>The device interfaces offered by the signature pre-install selector.
    /// <para>签名预装选择器提供的设备接口。</para></summary>
    public IReadOnlyList<UsbInterfaceProfile> InterfaceProfiles { get; } = UsbInterfaceCatalog.All;

    /// <summary>The device interface chosen for signature pre-installation.
    /// <para>签名预装选中的设备接口。</para></summary>
    [ObservableProperty] private UsbInterfaceProfile _selectedInterface = UsbInterfaceCatalog.All[0];

    /// <summary>
    /// Whether the pre-install entry is available. Windows stages a WinUSB signature and Linux installs
    /// its udev rule; macOS does not offer it.
    /// <para>预装入口是否可用。Windows 暂存 WinUSB 签名，Linux 安装 udev 规则；macOS 不提供。</para>
    /// </summary>
    public bool IsSignatureInstallSupported => OperatingSystem.IsWindows() || OperatingSystem.IsLinux();

    /// <summary>The roots of the currently visible tree. <para>当前可见树的根节点。</para></summary>
    public ObservableCollection<UsbTreeNodeViewModel> Roots { get; } = [];

    /// <summary>The "Android related only" switch. <para>「只看 Android 相关」开关。</para></summary>
    [ObservableProperty] private bool _onlyAndroid;

    /// <summary>The node shown in the detail panel. <para>详情面板当前节点。</para></summary>
    [ObservableProperty] private UsbTreeNodeViewModel? _selectedNode;

    /// <summary>The status-bar text. <para>状态栏文本。</para></summary>
    [ObservableProperty] private string _statusText = string.Empty;

    /// <summary>Whether a topology read is running. <para>是否正在读取拓扑。</para></summary>
    [ObservableProperty] private bool _isBusy;

    /// <summary>
    /// Whether a signature pre-install is in flight; the tree toolbar and the pre-install entry stay
    /// disabled meanwhile.
    /// <para>签名预装是否进行中；期间树工具栏与预装入口保持禁用。</para>
    /// </summary>
    [ObservableProperty] private bool _isDriverOperationRunning;

    /// <summary>
    /// Constructs the view model with the host device-monitor service as the topology source.
    /// <para>使用宿主设备监视服务作为拓扑来源构造视图模型。</para>
    /// </summary>
    /// <param name="topologySource">
    /// The injectable topology source; <see langword="null"/> reads the real system topology through
    /// <c>App.DeviceMonitor</c>.
    /// <para>可注入的拓扑来源；为 <see langword="null"/> 时经 <c>App.DeviceMonitor</c> 读取真实系统拓扑。</para>
    /// </param>
    /// <param name="driverConfig">The driver configuration service; <see langword="null"/> uses the default.
    /// <para>驱动配置服务；为 <see langword="null"/> 时使用默认实现。</para></param>
    public UsbTreeViewModel(
        Func<UsbTopologyResult?>? topologySource = null,
        IUsbDriverConfigService? driverConfig = null)
        : this(monitorDeviceChanges: true, topologySource, driverConfig)
    {
    }

    /// <summary>
    /// Constructs the view model with every source and subscription switch.
    /// <para>构造视图模型的所有来源与订阅开关。</para>
    /// </summary>
    /// <param name="monitorDeviceChanges">
    /// Whether to subscribe to the host device monitor and start hotplug monitoring. Headless tests pass
    /// <see langword="false"/> so they never touch real USB.
    /// <para>是否订阅宿主设备监视器的变更事件并启动热插拔监听。无头测试置为 <see langword="false"/>，
    /// 从而绝不接触真实 USB。</para>
    /// </param>
    /// <param name="topologySource">
    /// The topology source; <see langword="null"/> uses the host service.
    /// <para>拓扑来源；为 <see langword="null"/> 时使用宿主服务。</para>
    /// </param>
    /// <param name="driverConfig">The driver configuration service; <see langword="null"/> uses the default.
    /// <para>驱动配置服务；为 <see langword="null"/> 时使用默认实现。</para></param>
    internal UsbTreeViewModel(bool monitorDeviceChanges,
        Func<UsbTopologyResult?>? topologySource = null,
        IUsbDriverConfigService? driverConfig = null)
    {
        _monitorsDevices = monitorDeviceChanges;
        _readTopology = topologySource ?? (() => DeviceMonitorService.IsUsbTopologySupported
            ? App.DeviceMonitor.ReadUsbTopology()
            : null);
        _driverConfig = driverConfig ?? UsbDriverConfigService.Default;

        StatusText = Localized(IsTopologySupported ? "UsbTree_Ready" : "UsbTree_NoBackend");
        LanguageService.Instance.LanguageChanged += OnLanguageChanged;
        WeakReferenceMessenger.Default.Register<AmlogicStatusMessage>(this, OnAmlogicStatus);
        if (_monitorsDevices)
        {
            App.DeviceMonitor.DevicesChanged += OnDevicesChanged;
            App.DeviceMonitor.Start();
        }

        _initialized = true;
    }

    /// <summary><para>是否存在可用的 USB 拓扑后端；为 <see langword="false"/> 时界面必须显示不支持而非空树。</para>
    /// Whether any USB topology backend is available; when <see langword="false"/> the UI must state the
    /// platform is unsupported instead of showing an empty tree.</summary>
    public bool IsTopologySupported => DeviceMonitorService.IsUsbTopologySupported;

    /// <summary>The message shown when no backend is available. <para>不支持时的提示文本。</para></summary>
    public string UnsupportedMessage => Localized("UsbTree_NoBackend");

    /// <summary>Whether a node is selected. <para>是否已选中一个节点。</para></summary>
    public bool HasSelection => SelectedNode is not null;

    /// <summary>
    /// Reads the topology once. While a read is in flight the existing read is reused and a rerun request
    /// is recorded, so a plug storm cannot stack scans.
    /// <para>读取一次拓扑。已有读取在飞行中时复用该次读取并登记重跑请求，避免插拔风暴叠加扫描。</para>
    /// </summary>
    /// <returns>
    /// The task completing the read.
    /// <para>读取完成的任务。</para>
    /// </returns>
    public Task RefreshAsync()
    {
        if (_disposed)
        {
            return Task.CompletedTask;
        }

        if (_refreshTask is { IsCompleted: false })
        {
            _rerunRequested = true;
            return _refreshTask;
        }

        return _refreshTask = RefreshLoopAsync();
    }

    /// <summary>
    /// Exports the currently visible tree as text, including driver and interface diagnostics.
    /// <para>把当前可见树导出为文本，包含驱动与接口诊断信息。</para>
    /// </summary>
    /// <returns>
    /// The exported text, or an empty string when nothing has been read yet.
    /// <para>导出文本；尚未成功读取时为空字符串。</para>
    /// </returns>
    public string BuildTextExport()
    {
        if (_lastResult is not { } result)
        {
            return string.Empty;
        }

        var builder = new StringBuilder();
        builder.AppendLine(JoinNonEmpty(Localized("UsbTree_Backend"),
            result.Capabilities.Backend.ToString(), BuildSummary()));
        AppendExportNodes(builder, Roots, 0);
        return builder.ToString();
    }

    /// <summary>
    /// Pre-installs driver access for the selected device interface while no device needs to be attached,
    /// so a download port that only lives a few seconds can bind before it disappears. On Windows the
    /// signed WinUSB package is staged for every hardware id of the interface; on Linux the shipped udev
    /// rule is installed. The native work runs in the background and reports through the status bar.
    /// <para>在无需接入设备的前提下为选中的设备接口预装驱动访问，使只存在短短几秒的下载端口在被拔掉前完成绑定。
    /// Windows 上为该接口的每个硬件 ID 暂存签名 WinUSB 包；Linux 上安装随包 udev 规则。原生工作在后台执行，
    /// 结果经状态栏报告。</para>
    /// </summary>
    [RelayCommand]
    private async Task InstallSignatureAsync()
    {
        if (!IsSignatureInstallSupported || _disposed || IsDriverOperationRunning)
        {
            return;
        }

        var selected = SelectedInterface;
        if (selected is null)
        {
            return;
        }

        IsDriverOperationRunning = true;
        StatusText = Localized("UsbTree_SignatureInstalling", selected.DisplayName);
        try
        {
            var result = await Task.Run(() => _driverConfig.InstallInterfaceSignature(
                selected.DisplayName, selected.HardwareIds)).ConfigureAwait(true);
            if (result.Status == UsbSignatureInstallStatus.Succeeded)
            {
                StatusText = Localized("UsbTree_SignatureInstalled", selected.DisplayName);
                LogService.Instance.Write(LogLevel.Info, "UsbTree",
                    $"Pre-installed driver signature for {selected.Token}: {result.Message}");
            }
            else
            {
                var detail = result.Message is { Length: > 0 } text ? text : result.Status.ToString();
                StatusText = Localized("UsbTree_SignatureInstallFailed", detail);
                LogService.Instance.Write(LogLevel.Error, "UsbTree",
                    $"Driver signature pre-install failed for {selected.Token}: {detail}");
            }
        }
        catch (Exception ex)
        {
            StatusText = Localized("UsbTree_SignatureInstallFailed", ex.Message);
            LogService.Instance.Write(LogLevel.Error, "UsbTree",
                $"Driver signature pre-install failed for {selected.Token}: {ex.Message}");
        }
        finally
        {
            IsDriverOperationRunning = false;
        }
    }

    /// <summary>
    /// Device-change entry point: invoked by the <c>DeviceMonitorService.DevicesChanged</c> subscription,
    /// debounced and then marshalled back to the UI thread to start a read. Tests drive this same entry
    /// point to verify the subscription lifetime.
    /// <para>设备变更通知入口：由 <c>DeviceMonitorService.DevicesChanged</c> 订阅调用，先去抖再回到 UI 线程
    /// 发起读取。测试可直接驱动同一入口以验证订阅生命周期。</para>
    /// </summary>
    internal void NotifyDeviceChanged()
    {
        if (_disposed)
        {
            return;
        }

        lock (_sync)
        {
            if (_disposed)
            {
                return;
            }

            _debounce ??= new Timer(_ => Dispatcher.UIThread.Post(QueuedRefresh), null,
                Timeout.Infinite, Timeout.Infinite);
            _debounce.Change(DebounceMilliseconds, Timeout.Infinite);
        }
    }

    /// <summary>
    /// Releases resources: unsubscribes from device and language changes and stops the debounce timer, so
    /// later notifications never read the topology again.
    /// <para>释放资源：取消设备变更、语言变更订阅并停止去抖计时器，之后的任何通知都不再读取拓扑。</para>
    /// </summary>
    public void Dispose()
    {
        if (_disposed)
        {
            return;
        }

        _disposed = true;
        LanguageService.Instance.LanguageChanged -= OnLanguageChanged;
        WeakReferenceMessenger.Default.Unregister<AmlogicStatusMessage>(this);
        if (_monitorsDevices)
        {
            App.DeviceMonitor.DevicesChanged -= OnDevicesChanged;
        }

        lock (_sync)
        {
            _debounce?.Dispose();
            _debounce = null;
        }
    }

    /// <summary>The refresh command. <para>刷新按钮命令。</para></summary>
    [RelayCommand]
    private Task Refresh() => RefreshAsync();

    /// <summary>Expands every visible node. <para>展开全部节点。</para></summary>
    [RelayCommand]
    private void ExpandAll() => SetExpanded(Roots, true);

    /// <summary>Collapses every visible node. <para>折叠全部节点。</para></summary>
    [RelayCommand]
    private void CollapseAll() => SetExpanded(Roots, false);

    partial void OnOnlyAndroidChanged(bool value)
    {
        if (_initialized)
        {
            RebuildVisibleTree();
            StatusText = _lastResult is null
                ? Localized(IsTopologySupported ? "UsbTree_Ready" : "UsbTree_NoBackend")
                : BuildSummary();
        }
    }

    partial void OnSelectedNodeChanged(UsbTreeNodeViewModel? value)
        => OnPropertyChanged(nameof(HasSelection));

    private void QueuedRefresh()
    {

        if (!_disposed)
        {
            _ = RefreshAsync();
        }
    }

    private void OnDevicesChanged(object? sender, EventArgs e) => NotifyDeviceChanged();

    /// <summary>
    /// Decorates the Amlogic node a device surface just read with the reported stage, version tuple and chip id. The
    /// tree shows what was already read instead of opening the exclusive burning pipe itself, so a device that another
    /// window is working with is never disturbed from here.
    /// <para>用设备界面刚读取到的阶段、版本元组与芯片 ID 装饰对应的 Amlogic 节点。树显示已经读取过的事实，
    /// 而不是自己打开独占烧录管道，因此其它窗口正在使用的设备不会因此被打扰。</para>
    /// </summary>
    /// <param name="recipient">The view model receiving the message. <para>接收该消息的视图模型。</para></param>
    /// <param name="message">The status one endpoint answered. <para>某个端点应答的状态。</para></param>
    private void OnAmlogicStatus(object recipient, AmlogicStatusMessage message)
    {
        if (_disposed)
        {
            return;
        }

        Avalonia.Threading.Dispatcher.UIThread.Post(() =>
        {
            if (!_disposed)
            {
                ApplyAmlogicStatus(Roots, message);
            }
        });
    }

    private static void ApplyAmlogicStatus(IReadOnlyList<UsbTreeNodeViewModel> nodes, AmlogicStatusMessage message)
    {
        foreach (var node in nodes)
        {
            if (MatchesAmlogicEndpoint(node, message))
            {
                node.SetAmlogicStatus(message.Describe());
            }

            ApplyAmlogicStatus(node.Children, message);
        }
    }

    /// <summary>
    /// Matches an Amlogic status message by descriptor serial, falling back to the shared VID:PID identity.
    /// <para>按描述符序列号匹配 Amlogic 状态消息，缺失序列号时回落到双方共享的 VID:PID 身份。</para>
    /// </summary>
    private static bool MatchesAmlogicEndpoint(UsbTreeNodeViewModel node, AmlogicStatusMessage message)
    {
        if (!node.HasAmlogicProtocol)
        {
            return false;
        }

        if (message.Serial is { Length: > 0 } serial &&
            string.Equals(node.SerialText, serial, StringComparison.Ordinal))
        {
            return true;
        }

        return message.UsbIds is { Length: > 0 } ids &&
            string.Equals(node.IdentityText, ids, StringComparison.OrdinalIgnoreCase);
    }

    private void OnLanguageChanged(object? sender, EventArgs e)
    {
        OnPropertyChanged(nameof(UnsupportedMessage));
        foreach (var node in Roots)
        {
            node.RefreshTextsRecursively();
        }

        StatusText = _lastResult is not null
            ? BuildSummary()
            : Localized(IsTopologySupported ? "UsbTree_Ready" : "UsbTree_NoBackend");
    }

    private async Task RefreshLoopAsync()
    {
        do
        {
            _rerunRequested = false;
            await ReadAsync().ConfigureAwait(true);
        }
        while (_rerunRequested && !_disposed);
    }

    private async Task ReadAsync()
    {
        if (!IsTopologySupported)
        {
            _lastResult = null;
            RebuildVisibleTree();
            StatusText = Localized("UsbTree_NoBackend");
            return;
        }

        IsBusy = true;
        StatusText = Localized("UsbTree_Reading");
        try
        {
            var result = await Task.Run(() => _readTopology()).ConfigureAwait(true);
            if (_disposed)
            {
                return;
            }

            Apply(result);
        }
        catch (Exception ex)
        {
            _lastResult = null;
            RebuildVisibleTree();
            StatusText = Localized("UsbTree_ReadFailed");
            LogService.Instance.Write(LogLevel.Error, "UsbTree",
                $"USB topology read failed: {ex.Message}");
        }
        finally
        {
            IsBusy = false;
        }
    }

    private void Apply(UsbTopologyResult? result)
    {
        if (result is null)
        {
            _lastResult = null;
            RebuildVisibleTree();
            StatusText = Localized("UsbTree_BackendUnavailable");
            return;
        }

        _lastResult = result;
        RebuildVisibleTree();
        StatusText = BuildSummary();
    }

    private void RebuildVisibleTree()
    {
        RememberExpansion(Roots);
        var selectedId = SelectedNode?.Node.InstanceId;
        Roots.Clear();
        if (_expandedById.Count > ExpansionMemoryLimit)
        {
            _expandedById.Clear();
        }

        if (_lastResult is { } result)
        {
            var branches = OnlyAndroid
                ? UsbTopologyTree.Retain(result.Roots, IsFilteredIn)
                : result.Roots;
            foreach (var branch in branches)
            {
                Roots.Add(BuildNode(branch, result.Capabilities, 0));
            }

            _visibleCount = UsbTopologyTree.Flatten(branches).Count;
        }
        else
        {
            _visibleCount = 0;
        }

        SelectedNode = FindById(Roots, selectedId);
    }

    private UsbTreeNodeViewModel BuildNode(UsbTopologyBranch branch,
        UsbTopologyCapabilities capabilities, int depth)
    {
        var children = new UsbTreeNodeViewModel[branch.Children.Count];
        for (var index = 0; index < branch.Children.Count; index++)
        {
            children[index] = BuildNode(branch.Children[index], capabilities, depth + 1);
        }

        var node = new UsbTreeNodeViewModel(branch.Node, capabilities, children, depth);
        if (_expandedById.TryGetValue(branch.Node.InstanceId, out var expanded))
        {
            node.IsExpanded = expanded;
        }

        return node;
    }

    /// <summary>
    /// The criterion the "filter mode" switch applies: the backend recognized a protocol on the node. The test is
    /// token-agnostic, so every protocol the backend classifies is admitted — including the Amlogic worldcup or
    /// boot ROM endpoint — without a second host-side protocol list to keep in sync with the backend.
    /// <para>「过滤显示」开关所用的判定：后端在该节点上识别出了协议。该判定与具体协议无关，因此后端分类出的每种协议
    /// （含 Amlogic worldcup 或 boot ROM 端点）都会被纳入，宿主侧无需再维护第二份与后端同步的协议清单。</para>
    /// </summary>
    /// <param name="node">The topology node to test. <para>要判定的拓扑节点。</para></param>
    /// <returns><see langword="true"/> when the node carries a recognized protocol.
    /// <para>节点带有已识别协议时为 <see langword="true"/>。</para></returns>
    private static bool IsFilteredIn(UsbTopologyNode node) => node.Protocol is { Length: > 0 };

    private void RememberExpansion(IReadOnlyList<UsbTreeNodeViewModel> nodes)
    {
        foreach (var node in nodes)
        {
            _expandedById[node.Node.InstanceId] = node.IsExpanded;
            RememberExpansion(node.Children);
        }
    }

    private static UsbTreeNodeViewModel? FindById(IReadOnlyList<UsbTreeNodeViewModel> nodes, string? instanceId)
    {
        if (instanceId is null)
        {
            return null;
        }

        foreach (var node in nodes)
        {
            if (string.Equals(node.Node.InstanceId, instanceId, StringComparison.Ordinal))
            {
                return node;
            }

            if (FindById(node.Children, instanceId) is { } match)
            {
                return match;
            }
        }

        return null;
    }

    private static void SetExpanded(IReadOnlyList<UsbTreeNodeViewModel> nodes, bool expanded)
    {
        foreach (var node in nodes)
        {
            node.IsExpanded = expanded;
            SetExpanded(node.Children, expanded);
        }
    }

    private string BuildSummary()
    {
        var elapsed = (_lastResult?.Elapsed.TotalMilliseconds ?? 0)
            .ToString("F0", CultureInfo.CurrentCulture);
        return JoinNonEmpty(Localized("UsbTree_NodeCount", _visibleCount),
            Localized("UsbTree_Elapsed", elapsed));
    }

    private void AppendExportNodes(StringBuilder builder, IReadOnlyList<UsbTreeNodeViewModel> nodes, int depth)
    {
        var indent = new string(' ', depth * 4);
        foreach (var node in nodes)
        {
            builder.AppendLine(JoinNonEmpty(indent + node.DisplayText, node.MetaText, node.ProtocolText));
            builder.AppendLine(JoinNonEmpty(indent + "    " + node.DiagnosticsText, node.InstanceIdText));
            AppendExportNodes(builder, node.Children, depth + 1);
        }
    }

    private static string JoinNonEmpty(params string[] values)
        => string.Join(TextSeparator, values.Where(value => value.Length > 0));

    private static string Localized(string key) => LanguageService.Instance.GetString(key);

    private static string Localized(string key, params object[] args)
        => LanguageService.Instance.GetString(key, args);
}