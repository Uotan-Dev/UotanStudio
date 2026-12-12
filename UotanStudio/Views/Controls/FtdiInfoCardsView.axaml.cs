using Avalonia;
using Avalonia.Controls;
using Avalonia.Interactivity;
using Avalonia.Platform.Storage;
using UotanStudio.Comm.Protocols.Ftdi;
using UotanStudio.Services;
using UotanStudio.Services.Ui;
using UotanStudio.ViewModels.Shell;

namespace UotanStudio.Views.Controls;

/// <summary>
/// Shared wrapped-card view of one FTDI chip's configuration area. The cards edit the bound
/// <see cref="UsbTreeEepromViewModel"/> in place; write-back asks for the dangerous-operation
/// confirmation through the hosting window so the same control serves the device manager and the USB tree.
/// <para>单颗 FTDI 芯片配置区的共享换行卡片视图。卡片就地编辑绑定的 <see cref="UsbTreeEepromViewModel"/>；
/// 写回时通过宿主窗口弹出危险操作确认，使同一控件可服务设备管理器与 USB 树。</para>
/// </summary>
public partial class FtdiInfoCardsView : UserControl
{
    /// <summary>
    /// Gets or sets a value indicating whether cards use the width-aware grid: two per row, growing to four
    /// once the host is wide, with the channel group, pin group and raw bytes each taking a full row.
    /// <para>获取或设置卡片是否使用宽度感知网格：默认每行两张，宿主足够宽时增至四张，通道组、引脚组与原始字节各占整行。</para>
    /// </summary>
    [GeneratedStyledProperty(DefaultValue = false)]
    public partial bool UseResponsiveGrid { get; set; }

    /// <summary>
    /// Initializes the card view. <para>初始化卡片视图。</para>
    /// </summary>
    public FtdiInfoCardsView()
    {
        InitializeComponent();
    }

    private UsbTreeEepromViewModel? Model => DataContext as UsbTreeEepromViewModel;

    private IStorageProvider? Storage => TopLevel.GetTopLevel(this)?.StorageProvider;

    private void OnEepromReadClick(object? sender, RoutedEventArgs e) => _ = ReloadAsync();

    private async void OnEepromWriteClick(object? sender, RoutedEventArgs e)
    {
        if (Model is not { } model || model.Device is not { } device ||
            TopLevel.GetTopLevel(this) is not Window owner)
        {
            return;
        }

        var language = LanguageService.Instance;
        var confirmed = await DialogService.ConfirmDangerousAsync(owner, new DangerousConfirmRequest
        {
            TabTitle = language.GetString("Menu_UsbTreeWindow"),
            Title = language.GetString("UsbTree_EepromWriteConfirmTitle"),
            Detail = language.GetString("UsbTree_EepromWriteConfirmDetail", model.ChipName),
            DeviceIdentifier = device.StableKey
        });
        if (confirmed)
        {
            _ = await model.WriteAsync();
        }
    }

    private async void OnUserAreaWriteClick(object? sender, RoutedEventArgs e)
    {
        if (Model is not { } model || model.Device is not { } device ||
            TopLevel.GetTopLevel(this) is not Window owner)
        {
            return;
        }

        var language = LanguageService.Instance;
        var confirmed = await DialogService.ConfirmDangerousAsync(owner, new DangerousConfirmRequest
        {
            TabTitle = language.GetString("Menu_UsbTreeWindow"),
            Title = language.GetString("UsbTree_EepromUserAreaWriteConfirmTitle"),
            Detail = language.GetString("UsbTree_EepromUserAreaWriteConfirmDetail", model.ChipName),
            DeviceIdentifier = device.StableKey
        });
        if (confirmed)
        {
            _ = await model.WriteUserAreaAsync();
        }
    }

    private void OnEepromRevertClick(object? sender, RoutedEventArgs e) => Model?.Revert();

    private async void OnEepromImportClick(object? sender, RoutedEventArgs e)
    {
        if (Model is not { } model || model.ChipInfo is not { } info || Storage is not { } storage)
        {
            return;
        }

        var files = await storage.OpenFilePickerAsync(new FilePickerOpenOptions
        {
            Title = LanguageService.Instance.GetString("UsbTree_EepromImportTemplate"),
            AllowMultiple = false,
            FileTypeFilter = [new FilePickerFileType("FT_EEPROM XML") { Patterns = ["*.xml"] }]
        });
        if (files.Count == 0)
        {
            return;
        }

        try
        {
            await using var stream = await files[0].OpenReadAsync();
            using var reader = new StreamReader(stream);
            var xml = await reader.ReadToEndAsync();
            model.ApplyTemplate(FtdiTemplateDocument.FromXml(xml, info));
            model.StatusText = LanguageService.Instance.GetString("UsbTree_EepromImportSucceeded");
        }
        catch (Exception ex)
        {
            model.StatusText = LanguageService.Instance.GetString("UsbTree_EepromImportFailed", ex.Message);
            LogService.Instance.Write(LogLevel.Error, "FtdiInfoCards", $"FTDI template import failed: {ex.Message}");
        }
    }

    private async void OnEepromExportClick(object? sender, RoutedEventArgs e)
    {
        if (Model is not { } model || Storage is not { } storage)
        {
            return;
        }

        var xml = model.BuildTemplateXml();
        if (xml.Length == 0)
        {
            return;
        }

        var file = await storage.SaveFilePickerAsync(new FilePickerSaveOptions
        {
            Title = LanguageService.Instance.GetString("UsbTree_EepromExportTemplate"),
            SuggestedFileName = $"{model.ChipName}.xml",
            DefaultExtension = "xml",
            FileTypeChoices = [new FilePickerFileType("FT_EEPROM XML") { Patterns = ["*.xml"] }]
        });
        if (file is null)
        {
            return;
        }

        try
        {
            await using var stream = await file.OpenWriteAsync();
            await using var writer = new StreamWriter(stream, System.Text.Encoding.Unicode);
            await writer.WriteAsync(xml);
            model.StatusText = LanguageService.Instance.GetString("UsbTree_EepromExportSucceeded", file.Path.LocalPath);
        }
        catch (Exception ex)
        {
            model.StatusText = LanguageService.Instance.GetString("UsbTree_EepromExportFailed", ex.Message);
            LogService.Instance.Write(LogLevel.Error, "FtdiInfoCards", $"FTDI template export failed: {ex.Message}");
        }
    }

    private async Task ReloadAsync()
    {
        if (Model is not { } model || model.Device is not { } device)
        {
            return;
        }

        await model.LoadAsync(device);
    }
}