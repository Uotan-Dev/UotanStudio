using Avalonia.Controls;
using Avalonia.Interactivity;
using UotanStudio.Services.Ui;

namespace UotanStudio.Views.Shell;

internal sealed partial class DangerousConfirmDialog : Window
{
    private string _confirmWord = string.Empty;

    /// <summary>Loads the dialog XAML content. <para>加载对话框的 XAML 内容。</para></summary>
    internal DangerousConfirmDialog()
    {
        InitializeComponent();
    }

    /// <summary>Whether the user clicked the "Proceed" button (Enter via IsDefault also counts).
    /// <para>用户是否点击了「继续」按钮（Enter 键走 IsDefault 路径，同样计入）。</para></summary>
    public bool Confirmed { get; private set; }

    /// <summary>The expected token used to strictly validate the typed text. <para>请求继续的口令；用于严格校验输入文本。</para></summary>
    public string ConfirmWord => _confirmWord;

    /// <summary>Populates and shows the dialog content. <para>设置对话框内容并显示。</para></summary>
    /// <param name="request">The dangerous operation request. <para>危险操作请求。</para></param>
    internal void Configure(DangerousConfirmRequest request)
    {
        if (string.IsNullOrWhiteSpace(request.TabTitle))
        {
            TabTitleText.IsVisible = false;
        }
        else
        {
            TabTitleText.IsVisible = true;
            TabTitleText.Text = request.TabTitle;
        }

        TitleText.Text = request.Title;
        DetailText.Text = request.Detail;

        if (string.IsNullOrWhiteSpace(request.DeviceIdentifier))
        {
            DevicePanel.IsVisible = false;
        }
        else
        {
            DevicePanel.IsVisible = true;
            DeviceIdentifierText.Text = request.DeviceIdentifier;
        }

        _confirmWord = request.ConfirmWord;
        EnterHintText.Text = DialogService.FormatConfirmHint(_confirmWord);
        UpdateConfirmEnabled();
    }

    /// <summary>Updates the "Proceed" button state from the acknowledgement and token text. <para>根据当前勾选与输入状态更新「继续」按钮的可用性。</para></summary>
    private void OnGateChanged(object? sender, RoutedEventArgs e) => UpdateConfirmEnabled();

    private void UpdateConfirmEnabled()
    {
        ConfirmWordBox.IsEnabled = AckCheckBox.IsChecked == true;
        var typed = ConfirmWordBox.Text ?? string.Empty;
        ConfirmButton.IsEnabled = DialogService.ShouldEnableConfirm(AckCheckBox.IsChecked == true, typed, _confirmWord);
    }

    /// <summary>Handles the "Proceed" click: only confirms when the gate allows it. <para>用户点击「继续」：仅在闸门校验通过时确认。</para></summary>
    private void OnConfirmClick(object? sender, RoutedEventArgs e)
    {
        if (!ConfirmButton.IsEnabled) return;
        Confirmed = true;
        Close();
    }

    /// <summary>Handles the "Cancel" click (also triggered by Esc): explicit cancellation. <para>用户点击「取消」：显式取消，Esc 键亦走此路径。</para></summary>
    private void OnCancelClick(object? sender, RoutedEventArgs e)
    {
        Confirmed = false;
        Close();
    }
}