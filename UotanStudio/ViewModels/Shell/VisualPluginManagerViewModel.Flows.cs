using CommunityToolkit.Mvvm.ComponentModel;
using CommunityToolkit.Mvvm.Input;
using UotanStudio.Services;
using UotanStudio.Workflow.Registry;

namespace UotanStudio.ViewModels.Shell;

public partial class VisualPluginManagerViewModel
{
    [ObservableProperty]
    private string _renameText = string.Empty;

    /// <summary>Whether the local rename can be applied.<para>是否可以应用本地重命名。</para></summary>
    /// <value>True when an entry is selected and the new name differs. <para>已选中条目且新名称与当前名称不同时为 true。</para></value>
    public bool CanRename => SelectedItem is not null
        && !string.Equals(RenameText.Trim(), SelectedItem.Name, StringComparison.Ordinal);

    public IRelayCommand RenameCommand { get; private set; } = null!;

    private void InitializeFlowManagerOptions() => RenameCommand = new RelayCommand(Rename, () => CanRename);

    partial void OnSelectedItemChanged(FlowManagerEntry? value)
    {
        RenameText = value?.Name ?? string.Empty;
        RenameCommand.NotifyCanExecuteChanged();
    }

    partial void OnRenameTextChanged(string value) => RenameCommand.NotifyCanExecuteChanged();

    private async void Rename()
    {
        if (SelectedItem is not { } item || !CanRename) return;
        try
        {
            await _manager.RenameAsync(item.Key, RenameText).ConfigureAwait(true);
        }
        catch (Exception ex) when (ex is IOException or UnauthorizedAccessException or InvalidDataException
                                       or InvalidOperationException or ArgumentException)
        {
            LogService.Instance.Write(LogLevel.Error, "VisualPlugins", ex.Message);
        }
    }
}

/// <summary>Read-only description of one built-in node in the flow manager catalog.<para>自动化流管理器目录中一个内置节点的只读说明。</para></summary>
/// <param name="TypeKey">Stable node type key. <para>稳定的节点类型键。</para></param>
/// <param name="Name">Localized node name. <para>本地化节点名称。</para></param>
/// <param name="Permissions">Permission and risk summary. <para>权限与风险摘要。</para></param>
/// <param name="Description">Localized node description. <para>本地化节点说明。</para></param>
/// <param name="Inputs">Expected input connector names. <para>预期的输入端口名称。</para></param>
/// <param name="Outputs">Expected output connector names. <para>预期的输出端口名称。</para></param>
public sealed record FlowNodeCatalogEntry(
    string TypeKey, string Name, string Permissions, string Description, string Inputs, string Outputs)
{
    /// <summary>Whether this entry matches a search keyword.<para>该条目是否匹配搜索关键字。</para></summary>
    public bool Matches(string keyword) => Name.Contains(keyword, StringComparison.CurrentCultureIgnoreCase)
        || TypeKey.Contains(keyword, StringComparison.OrdinalIgnoreCase)
        || Description.Contains(keyword, StringComparison.CurrentCultureIgnoreCase);

    internal static FlowNodeCatalogEntry Create(NodeDescriptor descriptor, LanguageService language)
    {
        string description = string.Empty;
        string inputs = string.Empty;
        string outputs = string.Empty;
        try
        {
            if (!string.IsNullOrWhiteSpace(descriptor.DescriptionResourceKey))
            {
                var value = language.GetString(descriptor.DescriptionResourceKey!);
                description = value == descriptor.DescriptionResourceKey ? string.Empty : value;
            }
            var node = descriptor.Factory();
            inputs = string.Join(", ", node.Input.Select(port => port.Title));
            outputs = string.Join(", ", node.Output.Select(port => port.Title));
        }
        catch (Exception ex) when (ex is InvalidOperationException or ArgumentException or IOException)
        {
            description = string.Empty;
        }

        var risk = language.GetString("Node_Risk_" + descriptor.RiskLevel);
        var capabilities = string.Join(", ", Enum.GetValues<NodeCapability>()
            .Where(flag => flag != NodeCapability.None && descriptor.Capabilities.HasFlag(flag))
            .Select(flag => flag.ToString()));
        var permissions = string.Join(" · ", new[] { risk, capabilities }
            .Where(part => !string.IsNullOrWhiteSpace(part)));
        return new FlowNodeCatalogEntry(descriptor.TypeKey,
            descriptor.DisplayName ?? language.GetString(descriptor.NameResourceKey),
            permissions, description, inputs, outputs);
    }
}