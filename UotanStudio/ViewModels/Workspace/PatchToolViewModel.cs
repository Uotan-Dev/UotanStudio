using System.Collections.ObjectModel;
using CommunityToolkit.Mvvm.ComponentModel;
using CommunityToolkit.Mvvm.Input;
using Dock.Model.Mvvm.Controls;
using UotanStudio.Pipeline.Projects;
using UotanStudio.Services;
using UotanStudio.Services.Interactions;
using UotanStudio.Services.Projects;
using UotanStudio.Services.Ui;
using UotanStudio.Services.Ui.Projects;
using UotanStudio.Services.Ui.Workspace;
using UotanStudio.Services.VisualPlugins;
using UotanStudio.Workflow.Execution;
using UotanStudio.Workflow.Registry;

namespace UotanStudio.ViewModels.Workspace;

/// <summary>Workspace catalog of installed workflow templates that starts a template flow directly.<para>可直接启动已安装工作流模板流程的工作区目录。</para></summary>
public sealed partial class PluginToolViewModel : Tool, IDisposable
{
    private const string LogSource = "AutomationFlows";
    private readonly VisualPluginManager _manager;
    private readonly Func<VisualPluginPackage, CancellationToken, Task<ExecutionResult>> _runFlow;
    private readonly Func<string, Task> _showError;
    private readonly IUnifiedLog _log;
    private readonly IWorkflowInteractionService? _interactions;
    private readonly Func<IWorkflowDocuments?>? _documents;
    private bool _suppressManagerChanged;
    private bool _disposed;

    [ObservableProperty]
    private VisualPluginRegistration? _selectedPlugin;

    [ObservableProperty]
    private string _status = string.Empty;

    [ObservableProperty]
    [NotifyCanExecuteChangedFor(nameof(StartPluginCommand))]
    private bool _isRunning;

    /// <summary>Installed, compatible workflow templates available for direct launch.<para>可直接启动的已安装且兼容的工作流模板。</para></summary>
    /// <value>The collection of launchable workflow templates.<para>可启动工作流模板的集合。</para></value>
    public ObservableCollection<VisualPluginRegistration> Plugins { get; } = [];

    public PluginToolViewModel() : this(VisualPluginManager.Instance)
    {
    }

    internal PluginToolViewModel(VisualPluginManager manager)
        : this(manager, null, null, null, null, null)
    {
    }

    internal PluginToolViewModel(VisualPluginManager manager,
        Func<VisualPluginPackage, CancellationToken, Task<ExecutionResult>>? runFlow,
        Func<string, Task>? showError,
        IUnifiedLog? log,
        IWorkflowInteractionService? interactions,
        Func<IWorkflowDocuments?>? documents)
    {
        _manager = manager;
        _log = log ?? LogService.Instance;
        _interactions = interactions;
        _documents = documents ?? ((Func<IWorkflowDocuments?>)(() => ProjectOperationsService.Instance.NodeEditorVM?.Documents));
        _runFlow = runFlow ?? ExecuteInstalledFlowAsync;
        _showError = showError ?? ShowErrorDialogAsync;
        _manager.Changed += OnManagerChanged;
        RebuildPlugins();
    }

    /// <summary>Re-scans the installed automation-flow packages and refreshes the panel entries.<para>重新扫描已安装的自动化流包并刷新面板条目。</para></summary>
    public void Refresh()
    {
        if (_disposed)
        {
            return;
        }

        try
        {
            _suppressManagerChanged = true;
            try
            {
                _manager.Refresh();
            }
            finally
            {
                _suppressManagerChanged = false;
            }
        }
        catch (Exception ex) when (ex is IOException or UnauthorizedAccessException or InvalidDataException)
        {
            _ = ReportFailureAsync(ex, "Plugin_FlowsRefreshFailed");
            return;
        }

        RebuildPlugins();
    }

    private bool CanStartPlugin(VisualPluginRegistration? registration) =>
        !IsRunning && registration is { IsTemplate: true, IsAvailable: true, Package: not null };

    [RelayCommand(CanExecute = nameof(CanStartPlugin))]
    private async Task StartPluginAsync(VisualPluginRegistration? registration)
    {
        if (registration is not { IsTemplate: true, IsAvailable: true, Package: { } package } || IsRunning)
        {
            return;
        }

        IsRunning = true;
        Status = LanguageService.Instance.GetString("Plugin_FlowStarting", registration.Name);
        try
        {
            var result = await _runFlow(package, CancellationToken.None).ConfigureAwait(true);
            if (result.Status == ExecutionStatus.Cancelled)
            {
                Status = LanguageService.Instance.GetString("Plugin_FlowCancelled", registration.Name);
                _log.Write(LogLevel.Warn, LogSource, $"Automation flow '{registration.Id}' was cancelled.");
                return;
            }
            if (result.Status != ExecutionStatus.Succeeded)
            {
                var detail = string.IsNullOrWhiteSpace(result.ErrorMessage)
                    ? string.Join(", ", result.FailedNodes)
                    : result.ErrorMessage;
                throw new InvalidOperationException(string.IsNullOrWhiteSpace(detail)
                    ? $"Automation flow '{registration.Id}' finished with status {result.Status}."
                    : $"Automation flow '{registration.Id}' finished with status {result.Status}: {detail}");
            }

            Status = LanguageService.Instance.GetString("Plugin_FlowCompleted", registration.Name);
            _log.Write(LogLevel.Info, LogSource, $"Automation flow '{registration.Id}' finished.");
        }
        catch (Exception ex)
        {
            Status = LanguageService.Instance.GetString("Plugin_FlowFailed", registration.Name);
            await ReportFailureAsync(ex, "Plugin_FlowFailed", registration.Name).ConfigureAwait(true);
        }
        finally
        {
            IsRunning = false;
        }
    }

    private async Task<ExecutionResult> ExecuteInstalledFlowAsync(VisualPluginPackage package, CancellationToken cancellationToken)
    {
        NodeFactoryRegistrar.RegisterAll();
        var runtime = WorkflowRuntimeBuilder.Build(package.Graph);
        if (runtime.Errors.Count > 0)
        {
            throw new InvalidDataException(string.Join(Environment.NewLine, runtime.Errors));
        }

        var engine = new NodeExecutionEngine(_log, package.Manifest.Id);
        ExecutionResult? result = null;
        await ProjectOperationsService.Instance.ExecuteFileOperationAsync(async () =>
        {
            result = await engine.ExecuteAsync(runtime.Nodes, runtime.Connections, cancellationToken,
                new NodeExecutionOptions
                {
                    Package = package,
                    ValidatePackage = () => _manager.ValidateRequirements(package),
                    Interactions = _interactions ?? WorkflowInteractionHost.Desktop,
                    Documents = _documents?.Invoke()
                }).ConfigureAwait(false);
        }, cancellationToken).ConfigureAwait(false);
        return result ?? throw new InvalidOperationException("The automation flow returned no execution result.");
    }

    private async Task ReportFailureAsync(Exception exception, string summaryKey, params object[] arguments)
    {
        var message = UserError.DescribeAndLog(exception, LogSource, summaryKey, arguments);
        try
        {
            await _showError(message).ConfigureAwait(true);
        }
        catch (Exception dialogError) when (dialogError is not OutOfMemoryException)
        {
            _log.Write(LogLevel.Error, LogSource, $"Failed to present the error dialog: {dialogError.Message}");
        }
    }

    private async Task ShowErrorDialogAsync(string message)
    {
        if (DialogService.GetOwnerWindow() is not { } owner)
        {
            return;
        }

        await DialogService.ShowAsync(owner, LanguageService.Instance.GetString("Plugin_FlowFailedTitle"), message,
            Ursa.Controls.MessageBoxIcon.Error).ConfigureAwait(true);
    }

    private void OnManagerChanged(object? sender, EventArgs e)
    {
        if (_disposed || _suppressManagerChanged)
        {
            return;
        }

        if (Avalonia.Threading.Dispatcher.UIThread.CheckAccess())
        {
            RebuildPlugins();
        }
        else
        {
            Avalonia.Threading.Dispatcher.UIThread.Post(RebuildPlugins);
        }
    }

    private void RebuildPlugins()
    {
        var selectedId = SelectedPlugin?.Id;
        Plugins.Clear();
        foreach (var registration in _manager.Registrations.Where(registration =>
                     registration.IsTemplate && registration.IsAvailable))
        {
            Plugins.Add(registration);
        }

        SelectedPlugin = Plugins.FirstOrDefault(plugin =>
            string.Equals(plugin.Id, selectedId, StringComparison.OrdinalIgnoreCase)) ?? Plugins.FirstOrDefault();
    }

    public void Dispose()
    {
        _disposed = true;
        _manager.Changed -= OnManagerChanged;
        GC.SuppressFinalize(this);
    }
}