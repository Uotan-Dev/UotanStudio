using Avalonia;
using Avalonia.Controls;
using Avalonia.Layout;
using Avalonia.Media;
using UotanStudio.Pipeline.Projects;
using UotanStudio.Services;

namespace UotanStudio.Views.Nodes;

internal sealed class WorkflowTemplateExportWindow : Window
{
    private readonly TextBox _name;
    private readonly TextBox _description;
    private readonly TextBox _version;
    private readonly Button _confirm;
    private readonly TextBlock _error;

    public WorkflowTemplateExportWindow(string defaultName)
    {
        Title = Text("Node_ExportTemplate");
        Width = 480;
        SizeToContent = SizeToContent.Height;
        MinWidth = 420;
        WindowStartupLocation = WindowStartupLocation.CenterOwner;
        CanResize = false;
        ShowInTaskbar = false;
        _name = new TextBox { Text = defaultName, MaxLength = 128 };
        _description = new TextBox
        {
            AcceptsReturn = true,
            TextWrapping = TextWrapping.Wrap,
            MaxLength = 1024,
            MinHeight = 80,
            MaxHeight = 140
        };
        _version = new TextBox { Text = "1.0.0", MaxLength = 32 };
        _error = new TextBlock { TextWrapping = TextWrapping.Wrap, FontSize = 12 };
        _confirm = new Button { Content = Text("Dialog_OK"), HorizontalAlignment = HorizontalAlignment.Right };
        var cancel = new Button { Content = Text("Editor_Cancel"), HorizontalAlignment = HorizontalAlignment.Right };
        _name.TextChanged += (_, _) => UpdateValidation();
        _description.TextChanged += (_, _) => UpdateValidation();
        _version.TextChanged += (_, _) => UpdateValidation();
        _confirm.Click += (_, _) =>
        {
            if (IsValid)
            {
                Close(true);
            }
        };
        cancel.Click += (_, _) => Close(false);
        var buttons = new StackPanel
        {
            Orientation = Orientation.Horizontal,
            Spacing = 8,
            HorizontalAlignment = HorizontalAlignment.Right
        };
        buttons.Children.Add(cancel);
        buttons.Children.Add(_confirm);
        var content = new StackPanel { Spacing = 10, Margin = new Thickness(16) };
        content.Children.Add(CreateField("Node_Template_FieldName", _name));
        content.Children.Add(CreateField("Node_Template_FieldDescription", _description));
        content.Children.Add(CreateField("Node_Template_FieldVersion", _version));
        content.Children.Add(_error);
        content.Children.Add(buttons);
        Content = content;
        UpdateValidation();
    }

    public string TemplateName => _name.Text?.Trim() ?? string.Empty;

    public string TemplateDescription => _description.Text?.Trim() ?? string.Empty;

    public string TemplateVersion => _version.Text?.Trim() ?? string.Empty;

    private bool IsValid => TemplateName.Length is > 0 and <= 128
        && TemplateDescription.Length <= 1024
        && VisualPluginDependency.TryParseVersion(TemplateVersion, out _);

    private void UpdateValidation()
    {
        _confirm.IsEnabled = IsValid;
        _error.IsVisible = !IsValid;
        _error.Text = IsValid ? string.Empty : Text("Node_Template_ValidationError");
    }

    private static StackPanel CreateField(string labelKey, Control editor)
    {
        var panel = new StackPanel { Spacing = 4 };
        panel.Children.Add(new TextBlock { Text = Text(labelKey), FontSize = 12 });
        panel.Children.Add(editor);
        return panel;
    }

    private static string Text(string key) => LanguageService.Instance.GetString(key);
}