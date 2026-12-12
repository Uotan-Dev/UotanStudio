using CommunityToolkit.Mvvm.ComponentModel;
using UotanStudio.Comm.Protocols.Ftdi;
using UotanStudio.Services;
using UotanStudio.Services.Devices;

namespace UotanStudio.ViewModels.Shell;

/// <summary>
/// Drives the EEPROM panel that lives in the USB tree's side panel: it reads one chip's configuration
/// area, edits it field by field against a raw byte buffer, and writes it back with a verified read-back.
/// Every field edit re-encodes the whole area, so the raw bytes are always the one truth and the fields
/// are only a view of them.
/// <para>驱动 USB 树侧边栏中 EEPROM 面板：读取一颗芯片的配置区，以原始字节为底逐字段编辑，并在读回校验后
/// 写回。每次字段编辑都重新编码整个区域，因此原始字节始终是唯一事实，字段只是它的视图。</para>
/// </summary>
public sealed partial class UsbTreeEepromViewModel : ObservableObject
{
    private readonly IFtdiEepromHostService _service;

    private FtdiEepromImage? _image;
    private byte[] _original = [];
    private FtdiEepromConfiguration _configuration = new();
    private bool _suppressResync;

    /// <summary>Creates the editor over the host facade. <para>在宿主门面之上创建编辑器。</para></summary>
    /// <param name="service">The configuration-area facade. <para>配置区门面。</para></param>
    public UsbTreeEepromViewModel(IFtdiEepromHostService service)
    {
        ArgumentNullException.ThrowIfNull(service);
        _service = service;
    }

    /// <summary>The chip the panel currently edits. <para>面板当前编辑的芯片。</para></summary>
    [ObservableProperty] private FtdiDeviceDescriptor? _device;

    /// <summary>The chip layout of the loaded area. <para>已载入区域的芯片布局。</para></summary>
    [ObservableProperty] private FtdiChipInfo? _chipInfo;

    /// <summary>Whether an area is loaded and the editor may be used. <para>是否已载入区域并可使用编辑器。</para></summary>
    [ObservableProperty] private bool _hasImage;

    /// <summary>Whether a read or write is running. <para>是否正在读取或写入。</para></summary>
    [ObservableProperty] private bool _isBusy;

    /// <summary>The panel status line. <para>面板状态行。</para></summary>
    [ObservableProperty] private string _statusText = string.Empty;

    /// <summary>The chip model name shown in the panel header. <para>面板标题显示的芯片型号名。</para></summary>
    [ObservableProperty] private string _chipName = string.Empty;

    /// <summary>The access path text. <para>访问路径文本。</para></summary>
    [ObservableProperty] private string _accessPathText = string.Empty;

    /// <summary>The area size text. <para>区域大小文本。</para></summary>
    [ObservableProperty] private string _areaSizeText = string.Empty;

    /// <summary>The checksum state text. <para>校验和状态文本。</para></summary>
    [ObservableProperty] private string _checksumText = string.Empty;

    /// <summary>The raw area as an editable hexadecimal dump. <para>以可编辑十六进制转储表示的原始区域。</para></summary>
    [ObservableProperty] private string _rawHex = string.Empty;

    /// <summary>The user area as an editable hexadecimal dump. <para>以可编辑十六进制转储表示的用户区。</para></summary>
    [ObservableProperty] private string _userAreaHex = string.Empty;

    /// <summary>The user area size and range text shown above its editor. <para>用户区编辑器上方显示的大小与范围文本。</para></summary>
    [ObservableProperty] private string _userAreaSizeText = string.Empty;

    /// <summary>Whether the loaded chip exposes a user area. <para>已载入芯片是否提供用户区。</para></summary>
    [ObservableProperty] private bool _hasUserArea;

    /// <summary>Whether the user area draft differs from what was read. <para>用户区草稿是否与读到的内容不同。</para></summary>
    [ObservableProperty] private bool _isUserAreaDirty;

    /// <summary>Whether the loaded chip exposes the channel section. <para>已载入芯片是否提供通道段。</para></summary>
    [ObservableProperty] private bool _hasChannels;

    /// <summary>Whether the loaded chip exposes the IO pin section. <para>已载入芯片是否提供 IO 引脚段。</para></summary>
    [ObservableProperty] private bool _hasPinGroups;

    /// <summary>Whether the explicit USB version option applies to this chip. <para>显式 USB 版本选项是否适用于该芯片。</para></summary>
    [ObservableProperty] private bool _hasExplicitUsbVersion;

    /// <summary>Whether the DBUS7 suspend option applies to this chip. <para>DBUS7 挂起选项是否适用于该芯片。</para></summary>
    [ObservableProperty] private bool _hasSuspendOnDbus7;

    /// <summary>The per-channel editors, in channel order. <para>按通道顺序排列的逐通道编辑器。</para></summary>
    public System.Collections.ObjectModel.ObservableCollection<FtdiChannelEntry> Channels { get; } = [];

    /// <summary>The per-group IO pin editors, in group order. <para>按组顺序排列的逐组 IO 引脚编辑器。</para></summary>
    public System.Collections.ObjectModel.ObservableCollection<FtdiPinGroupEntry> PinGroups { get; } = [];

    /// <summary>The channel mode choices offered by the loaded chip. <para>已载入芯片提供的通道模式选项。</para></summary>
    public IReadOnlyList<FtdiModeOption> ModeOptions { get; private set; } = [];

    /// <summary>The driver choices. <para>驱动选项。</para></summary>
    public IReadOnlyList<FtdiDriverOption> DriverOptions { get; private set; } = [];

    /// <summary>The drive strength choices. <para>驱动强度选项。</para></summary>
    public IReadOnlyList<FtdiDriveOption> DriveOptions { get; private set; } = [];
    /// <summary>Whether a draft differs from what the chip currently holds. <para>草稿是否与芯片当前内容不同。</para></summary>
    public bool IsDirty { get; private set; }

    /// <summary>Loads a chip: reads its area and builds the editor state. <para>载入一颗芯片：读取其区域并建立编辑器状态。</para></summary>
    /// <param name="device">The chip to load. <para>要载入的芯片。</para></param>
    /// <param name="cancellationToken">A cancellation token. <para>取消令牌。</para></param>
    /// <returns>The task completing the load. <para>完成载入的任务。</para></returns>
    public async Task LoadAsync(FtdiDeviceDescriptor device, CancellationToken cancellationToken = default)
    {
        ArgumentNullException.ThrowIfNull(device);
        Device = device;
        IsBusy = true;
        StatusText = Localized("UsbTree_EepromReading");
        try
        {
            var image = await _service.ReadAsync(device, cancellationToken).ConfigureAwait(true);
            Apply(image);
            StatusText = Localized("UsbTree_EepromReadSucceeded", image.Bytes.Count.ToString(),
                image.ChipInfo.Name);
        }
        catch (Exception ex)
        {
            Clear();
            StatusText = Localized("UsbTree_EepromReadFailed", ex.Message);
            LogService.Instance.Write(LogLevel.Error, "UsbTree", $"FTDI configuration read failed: {ex.Message}");
        }
        finally
        {
            IsBusy = false;
        }
    }

    /// <summary>Clears the editor so the panel shows its empty state. <para>清空编辑器，使面板显示空状态。</para></summary>
    public void Clear()
    {
        _image = null;
        _original = [];
        _configuration = new FtdiEepromConfiguration();
        Device = null;
        ChipInfo = null;
        HasImage = false;
        IsDirty = false;
        RawHex = string.Empty;
        UserAreaHex = string.Empty;
        UserAreaSizeText = string.Empty;
        HasUserArea = false;
        IsUserAreaDirty = false;
        Channels.Clear();
        PinGroups.Clear();
        ModeOptions = [];
        DriverOptions = [];
        DriveOptions = [];
        HasChannels = false;
        HasPinGroups = false;
        HasExplicitUsbVersion = false;
        HasSuspendOnDbus7 = false;
        ChipName = string.Empty;
        AccessPathText = string.Empty;
        AreaSizeText = string.Empty;
        ChecksumText = string.Empty;
        OnPropertyChanged(nameof(CanWrite));
        OnPropertyChanged(nameof(CanRevert));
    }

    /// <summary>Whether the write action may run: an area is loaded, nothing is busy and a draft exists.
    /// <para>写入操作是否可执行：已载入区域、无进行中操作且存在草稿。</para></summary>
    public bool CanWrite => HasImage && !IsBusy && IsDirty;

    /// <summary>Whether the revert action may run. <para>还原操作是否可执行。</para></summary>
    public bool CanRevert => HasImage && !IsBusy && IsDirty;

    /// <summary>Whether the user-area write action may run: a user area is loaded, nothing is busy and its
    /// draft differs from what was read. <para>用户区写入操作是否可执行：已载入用户区、无进行中操作且草稿与读到的不同。</para></summary>
    public bool CanWriteUserArea => HasUserArea && !IsBusy && IsUserAreaDirty;

    private void Apply(FtdiEepromImage image)
    {
        _image = image;
        _original = [.. image.Bytes];
        _configuration = image.Configuration;
        Device = image.Device;
        ChipInfo = image.ChipInfo;
        HasImage = true;
        IsDirty = false;
        ChipName = image.ChipInfo.Name;
        AccessPathText = image.Device.AccessPath.ToString();
        AreaSizeText = image.Bytes.Count.ToString();
        ChecksumText = image.ChecksumValid
            ? Localized("UsbTree_EepromChecksumValid")
            : Localized("UsbTree_EepromChecksumInvalid");
        HasChannels = image.ChipInfo.ChannelCount > 0;
        HasPinGroups = image.ChipInfo.IoPinGroupCount > 0;
        HasExplicitUsbVersion = image.ChipInfo.SupportsFieldEditing;
        HasSuspendOnDbus7 = image.ChipInfo.Family is FtdiChipFamily.Ft2232H;
        ModeOptions = BuildModeOptions(image.ChipInfo);
        DriverOptions = BuildDriverOptions();
        DriveOptions = BuildDriveOptions();
        BuildChannelEntries(image);
        BuildPinGroupEntries(image);
        RefreshRawHex();
        RefreshUserArea();
        SyncFieldProperties();
        OnPropertyChanged(nameof(CanWrite));
        OnPropertyChanged(nameof(CanRevert));
    }
    /// <summary>The vendor id as hexadecimal text. <para>十六进制文本形式的厂商 ID。</para></summary>
    [ObservableProperty] private string _vendorIdText = string.Empty;

    /// <summary>The product id as hexadecimal text. <para>十六进制文本形式的产品 ID。</para></summary>
    [ObservableProperty] private string _productIdText = string.Empty;

    /// <summary>The device release as hexadecimal text. <para>十六进制文本形式的设备版本。</para></summary>
    [ObservableProperty] private string _bcdDeviceText = string.Empty;

    /// <summary>The USB version as hexadecimal text. <para>十六进制文本形式的 USB 版本。</para></summary>
    [ObservableProperty] private string _bcdUsbText = string.Empty;

    /// <summary>The manufacturer string descriptor. <para>厂商字符串描述符。</para></summary>
    [ObservableProperty] private string _manufacturer = string.Empty;

    /// <summary>The product string descriptor. <para>产品字符串描述符。</para></summary>
    [ObservableProperty] private string _product = string.Empty;

    /// <summary>The serial number string descriptor. <para>序列号字符串描述符。</para></summary>
    [ObservableProperty] private string _serialNumber = string.Empty;

    /// <summary>Whether the serial number is presented to the host. <para>是否向主机提供序列号。</para></summary>
    [ObservableProperty] private bool _useSerialNumber = true;

    /// <summary>Whether the device reports itself as self powered. <para>设备是否声明为自供电。</para></summary>
    [ObservableProperty] private bool _selfPowered;

    /// <summary>Whether remote wakeup is enabled. <para>是否启用远程唤醒。</para></summary>
    [ObservableProperty] private bool _remoteWakeup;

    /// <summary>The maximum bus current in milliamperes. <para>最大总线电流（毫安）。</para></summary>
    [ObservableProperty] private int _maxPowerMilliamps = 100;

    /// <summary>Whether the IO pins are pulled low during suspend. <para>挂起期间是否拉低 IO 引脚。</para></summary>
    [ObservableProperty] private bool _suspendPullDowns;

    /// <summary>Whether the chip suspends on DBUS7 low. <para>芯片是否在 DBUS7 低电平时挂起。</para></summary>
    [ObservableProperty] private bool _suspendOnDbus7;

    /// <summary>Whether the USB version is programmed explicitly. <para>是否显式写入 USB 版本。</para></summary>
    [ObservableProperty] private bool _useExplicitUsbVersion;

    private static IReadOnlyList<FtdiModeOption> BuildModeOptions(FtdiChipInfo info)
    {
        List<FtdiModeOption> options =
        [
            new(FtdiChannelMode.Uart, Localized("UsbTree_EepromMode_Uart"))
        ];
        if (info.Family is FtdiChipFamily.Ft2232C or FtdiChipFamily.Ft2232H)
        {
            options.Add(new(FtdiChannelMode.Fifo, Localized("UsbTree_EepromMode_Fifo")));
            options.Add(new(FtdiChannelMode.CpuFifo, Localized("UsbTree_EepromMode_CpuFifo")));
            options.Add(new(FtdiChannelMode.Opto, Localized("UsbTree_EepromMode_Opto")));
        }

        if (info.Family is FtdiChipFamily.Ft232H)
        {
            options.Add(new(FtdiChannelMode.Ft1284, Localized("UsbTree_EepromMode_Ft1284")));
        }

        return options;
    }

    private static IReadOnlyList<FtdiDriverOption> BuildDriverOptions() =>
    [
        new(FtdiChannelDriver.VirtualComPort, Localized("UsbTree_EepromDriver_Vcp")),
        new(FtdiChannelDriver.D2xx, Localized("UsbTree_EepromDriver_D2xx"))
    ];

    private static IReadOnlyList<FtdiDriveOption> BuildDriveOptions() =>
    [
        new(FtdiPinDrive.Ma4, Localized("UsbTree_EepromDrive_4mA")),
        new(FtdiPinDrive.Ma8, Localized("UsbTree_EepromDrive_8mA")),
        new(FtdiPinDrive.Ma12, Localized("UsbTree_EepromDrive_12mA")),
        new(FtdiPinDrive.Ma16, Localized("UsbTree_EepromDrive_16mA"))
    ];

    private void BuildChannelEntries(FtdiEepromImage image)
    {
        Channels.Clear();
        for (var index = 0; index < image.Configuration.Channels.Count; index++)
        {
            var channel = image.Configuration.Channels[index];
            var entry = new FtdiChannelEntry(index, Localized("UsbTree_EepromChannel", index))
            {
                Mode = channel.Mode,
                Driver = channel.Driver,
                Rs485Enabled = channel.Rs485Enabled,
                ShowsRs485 = image.ChipInfo.Family is FtdiChipFamily.Ft4232H
            };
            entry.Changed += OnChannelChanged;
            Channels.Add(entry);
        }
    }

    private void BuildPinGroupEntries(FtdiEepromImage image)
    {
        PinGroups.Clear();
        for (var index = 0; index < image.Configuration.PinGroups.Count; index++)
        {
            var group = image.Configuration.PinGroups[index];
            var entry = new FtdiPinGroupEntry(index, Localized("UsbTree_EepromPinGroup", index))
            {
                Drive = group.Drive,
                SchmittTrigger = group.SchmittTrigger,
                SlowSlew = group.SlowSlew
            };
            entry.Changed += OnPinGroupChanged;
            PinGroups.Add(entry);
        }
    }

    private void OnChannelChanged(object? sender, EventArgs e)
    {
        if (_suppressResync || _image is null)
        {
            return;
        }

        List<FtdiChannelConfig> channels = [];
        foreach (var entry in Channels)
        {
            channels.Add(new FtdiChannelConfig
            {
                Mode = entry.Mode,
                Driver = entry.Driver,
                Rs485Enabled = entry.Rs485Enabled
            });
        }

        UpdateConfiguration(_configuration with { Channels = channels });
    }

    private void OnPinGroupChanged(object? sender, EventArgs e)
    {
        if (_suppressResync || _image is null)
        {
            return;
        }

        List<FtdiPinGroupConfig> groups = [];
        foreach (var entry in PinGroups)
        {
            groups.Add(new FtdiPinGroupConfig
            {
                Drive = entry.Drive,
                SchmittTrigger = entry.SchmittTrigger,
                SlowSlew = entry.SlowSlew
            });
        }

        UpdateConfiguration(_configuration with { PinGroups = groups });
    }
    private void UpdateConfiguration(FtdiEepromConfiguration configuration)
    {
        _configuration = configuration;
        MarkDirty();
        RefreshRawHex();
    }

    private void MarkDirty()
    {
        IsDirty = true;
        OnPropertyChanged(nameof(IsDirty));
        OnPropertyChanged(nameof(CanWrite));
        OnPropertyChanged(nameof(CanRevert));
    }

    private void RefreshRawHex()
    {
        if (_image is null || _configuration is null || ChipInfo is null)
        {
            RawHex = string.Empty;
            return;
        }

        var bytes = _service.BuildImage(_original, _configuration, ChipInfo);
        var builder = new System.Text.StringBuilder(bytes.Length * 3);
        for (var offset = 0; offset < bytes.Length; offset += 16)
        {
            builder.Append(offset.ToString("X4")).Append("  ");
            for (var column = 0; column < 16 && offset + column < bytes.Length; column++)
            {
                builder.Append(bytes[offset + column].ToString("X2")).Append(' ');
            }

            builder.AppendLine();
        }

        RawHex = builder.ToString();
    }

    private void RefreshUserArea()
    {
        if (_image is null || ChipInfo is null)
        {
            HasUserArea = false;
            UserAreaHex = string.Empty;
            UserAreaSizeText = string.Empty;
            IsUserAreaDirty = false;
            return;
        }

        byte[] imageBytes = [.. _image.Bytes];
        var (offset, length) = FtdiUserArea.GetRange(imageBytes, ChipInfo);
        HasUserArea = length > 0;
        if (!HasUserArea)
        {
            UserAreaHex = string.Empty;
            UserAreaSizeText = string.Empty;
            IsUserAreaDirty = false;
            return;
        }

        _userAreaOriginal = FtdiUserArea.Read(imageBytes, ChipInfo);
        UserAreaHex = FtdiUserArea.FormatHex(_userAreaOriginal);
        UserAreaSizeText = Localized("UsbTree_EepromUserAreaSize", $"0x{offset:X2}", length.ToString());
        IsUserAreaDirty = false;
        OnPropertyChanged(nameof(CanWriteUserArea));
    }

    private byte[] _userAreaOriginal = [];

    partial void OnUserAreaHexChanged(string value)
    {
        if (_suppressResync || !HasUserArea)
        {
            return;
        }

        IsUserAreaDirty = !string.Equals(value, FtdiUserArea.FormatHex(_userAreaOriginal),
            StringComparison.Ordinal);
        OnPropertyChanged(nameof(CanWriteUserArea));
    }

    partial void OnIsBusyChanged(bool value)
    {
        OnPropertyChanged(nameof(CanWrite));
        OnPropertyChanged(nameof(CanRevert));
        OnPropertyChanged(nameof(CanWriteUserArea));
    }

    /// <summary>
    /// Writes the edited user area to the chip and verifies it by read-back, without touching the
    /// configuration fields. The whole chip is reloaded afterwards so the displayed raw bytes and user
    /// area reflect what actually landed.
    /// <para>把编辑后的用户区写入芯片并经读回校验，不触碰配置字段。随后重新载入整颗芯片，使显示的原始字节与
    /// 用户区反映实际落地的内容。</para></summary>
    /// <param name="cancellationToken">A cancellation token. <para>取消令牌。</para></param>
    /// <returns>The verification result, or <see langword="null"/> when nothing could be written.
    /// <para>校验结果；无法写入时为 <see langword="null"/>。</para></returns>
    public async Task<FtdiEepromWriteResult?> WriteUserAreaAsync(CancellationToken cancellationToken = default)
    {
        if (!HasUserArea || Device is null || _image is null)
        {
            return null;
        }

        byte[] userArea;
        try
        {
            userArea = FtdiUserArea.ParseHex(UserAreaHex);
        }
        catch (FtdiException ex)
        {
            StatusText = Localized("UsbTree_EepromUserAreaInvalidHex", ex.Message);
            return null;
        }

        var expected = FtdiUserArea.GetRange([.. _image.Bytes], ChipInfo!).Length;
        if (userArea.Length != expected)
        {
            StatusText = Localized("UsbTree_EepromUserAreaInvalidSize", expected.ToString(),
                userArea.Length.ToString());
            return null;
        }

        IsBusy = true;
        StatusText = Localized("UsbTree_EepromUserAreaWriting");
        try
        {
            var result = await _service.WriteUserAreaAsync(Device, [.. _image.Bytes], userArea, cancellationToken)
                .ConfigureAwait(true);
            if (result.Verified)
            {
                StatusText = Localized("UsbTree_EepromUserAreaWriteSucceeded", result.ByteCount.ToString());
                await LoadAsync(Device, cancellationToken).ConfigureAwait(true);
                StatusText = Localized("UsbTree_EepromUserAreaWriteSucceeded", result.ByteCount.ToString());
            }
            else
            {
                StatusText = Localized("UsbTree_EepromWriteMismatch",
                    result.MismatchOffset?.ToString("X4") ?? "????",
                    result.MismatchExpected?.ToString("X2") ?? "??",
                    result.MismatchActual?.ToString("X2") ?? "??");
            }

            return result;
        }
        catch (Exception ex)
        {
            StatusText = Localized("UsbTree_EepromUserAreaWriteFailed", ex.Message);
            LogService.Instance.Write(LogLevel.Error, "UsbTree", $"FTDI user-area write failed: {ex.Message}");
            return null;
        }
        finally
        {
            IsBusy = false;
            OnPropertyChanged(nameof(CanWriteUserArea));
        }
    }

    private void SyncFieldProperties()
    {
        _suppressResync = true;
        try
        {
            VendorIdText = $"{_configuration.VendorId:X4}";
            ProductIdText = $"{_configuration.ProductId:X4}";
            BcdDeviceText = $"{_configuration.BcdDevice:X4}";
            BcdUsbText = $"{_configuration.BcdUsb:X4}";
            Manufacturer = _configuration.Manufacturer;
            Product = _configuration.Product;
            SerialNumber = _configuration.SerialNumber;
            UseSerialNumber = _configuration.UseSerialNumber;
            SelfPowered = _configuration.SelfPowered;
            RemoteWakeup = _configuration.RemoteWakeup;
            MaxPowerMilliamps = _configuration.MaxPowerMilliamps;
            SuspendPullDowns = _configuration.SuspendPullDowns;
            SuspendOnDbus7 = _configuration.SuspendOnDbus7;
            UseExplicitUsbVersion = _configuration.UseExplicitUsbVersion;
        }
        finally
        {
            _suppressResync = false;
        }
    }

    private void OnFieldChanged(string propertyName)
    {
        if (_suppressResync || _image is null)
        {
            return;
        }

        UpdateConfiguration(_configuration with
        {
            Manufacturer = Manufacturer,
            Product = Product,
            SerialNumber = SerialNumber,
            UseSerialNumber = UseSerialNumber,
            SelfPowered = SelfPowered,
            RemoteWakeup = RemoteWakeup,
            MaxPowerMilliamps = MaxPowerMilliamps,
            SuspendPullDowns = SuspendPullDowns,
            SuspendOnDbus7 = SuspendOnDbus7,
            UseExplicitUsbVersion = UseExplicitUsbVersion,
            VendorId = ParseHex(VendorIdText, _configuration.VendorId),
            ProductId = ParseHex(ProductIdText, _configuration.ProductId),
            BcdDevice = ParseHex(BcdDeviceText, _configuration.BcdDevice),
            BcdUsb = ParseHex(BcdUsbText, _configuration.BcdUsb),
            Channels = _configuration.Channels,
            PinGroups = _configuration.PinGroups
        });
    }

    private static ushort ParseHex(string? text, ushort fallback)
    {
        if (string.IsNullOrWhiteSpace(text))
        {
            return fallback;
        }

        var normalized = text.Trim();
        if (normalized.StartsWith("0x", StringComparison.OrdinalIgnoreCase))
        {
            normalized = normalized[2..];
        }

        return ushort.TryParse(normalized, System.Globalization.NumberStyles.HexNumber,
            System.Globalization.CultureInfo.InvariantCulture, out var value) ? value : fallback;
    }

    partial void OnManufacturerChanged(string value) => OnFieldChanged(nameof(Manufacturer));

    partial void OnProductChanged(string value) => OnFieldChanged(nameof(Product));

    partial void OnSerialNumberChanged(string value) => OnFieldChanged(nameof(SerialNumber));

    partial void OnUseSerialNumberChanged(bool value) => OnFieldChanged(nameof(UseSerialNumber));

    partial void OnSelfPoweredChanged(bool value) => OnFieldChanged(nameof(SelfPowered));

    partial void OnRemoteWakeupChanged(bool value) => OnFieldChanged(nameof(RemoteWakeup));

    partial void OnMaxPowerMilliampsChanged(int value) => OnFieldChanged(nameof(MaxPowerMilliamps));

    partial void OnSuspendPullDownsChanged(bool value) => OnFieldChanged(nameof(SuspendPullDowns));

    partial void OnSuspendOnDbus7Changed(bool value) => OnFieldChanged(nameof(SuspendOnDbus7));

    partial void OnUseExplicitUsbVersionChanged(bool value) => OnFieldChanged(nameof(UseExplicitUsbVersion));

    partial void OnVendorIdTextChanged(string value) => OnFieldChanged(nameof(VendorIdText));

    partial void OnProductIdTextChanged(string value) => OnFieldChanged(nameof(ProductIdText));

    partial void OnBcdDeviceTextChanged(string value) => OnFieldChanged(nameof(BcdDeviceText));

    partial void OnBcdUsbTextChanged(string value) => OnFieldChanged(nameof(BcdUsbText));

    private static string Localized(string key) => LanguageService.Instance.GetString(key);

    private static string Localized(string key, params object[] args)
        => LanguageService.Instance.GetString(key, args);

    /// <summary>
    /// Replaces the configuration with an imported template, keeping the loaded chip's sizes: a template
    /// that names a different chip family cannot change what the layout lets this one store.
    /// <para>用导入的模板替换配置，并保留已载入芯片的容量：指向另一芯片系列的模板无法改变该布局允许本芯片存储的内容。</para>
    /// </summary>
    /// <param name="configuration">The imported values. <para>导入的值。</para></param>
    public void ApplyTemplate(FtdiEepromConfiguration configuration)
    {
        ArgumentNullException.ThrowIfNull(configuration);
        if (!HasImage || ChipInfo is null)
        {
            return;
        }

        _configuration = configuration with
        {
            BcdDevice = _configuration.BcdDevice,
            Channels = NormalizeChannels(configuration.Channels),
            PinGroups = NormalizePinGroups(configuration.PinGroups)
        };
        RebuildEntries();
        SyncFieldProperties();
        MarkDirty();
        RefreshRawHex();
    }

    /// <summary>Encodes the current draft as an <c>FT_EEPROM</c> template document. <para>把当前草稿编码为 <c>FT_EEPROM</c> 模板文档。</para></summary>
    /// <returns>The document text, or an empty string when nothing is loaded. <para>文档文本；未载入时为字符串。</para></returns>
    public string BuildTemplateXml()
        => HasImage && ChipInfo is not null
            ? FtdiTemplateDocument.ToXml(_configuration, ChipInfo)
            : string.Empty;

    /// <summary>Encodes the current draft into the bytes a write would store. <para>把当前草稿编码为写入会存储的字节。</para></summary>
    /// <returns>The sealed area bytes, or an empty array when nothing is loaded. <para>已封存的区域字节；未载入时为空数组。</para></returns>
    public byte[] BuildDraftImage()
        => HasImage && ChipInfo is not null
            ? _service.BuildImage(_original, _configuration, ChipInfo)
            : [];

    /// <summary>Writes the draft to the chip and verifies it by read-back. <para>把草稿写入芯片并经读回校验。</para></summary>
    /// <param name="cancellationToken">A cancellation token. <para>取消令牌。</para></param>
    /// <returns>The verification result, or <see langword="null"/> when nothing could be written.
    /// <para>校验结果；无法写入时为 <see langword="null"/>。</para></returns>
    public async Task<FtdiEepromWriteResult?> WriteAsync(CancellationToken cancellationToken = default)
    {
        if (!HasImage || Device is null || ChipInfo is null)
        {
            return null;
        }

        var bytes = BuildDraftImage();
        IsBusy = true;
        StatusText = Localized("UsbTree_EepromWriting");
        try
        {
            var result = await _service.WriteAsync(Device, bytes, cancellationToken).ConfigureAwait(true);
            if (result.Verified)
            {
                StatusText = Localized("UsbTree_EepromWriteSucceeded", result.ByteCount.ToString());
                _original = bytes;
                IsDirty = false;
                OnPropertyChanged(nameof(IsDirty));
                OnPropertyChanged(nameof(CanWrite));
                OnPropertyChanged(nameof(CanRevert));
                await LoadAsync(Device, cancellationToken).ConfigureAwait(true);
                StatusText = Localized("UsbTree_EepromWriteSucceeded", result.ByteCount.ToString());
            }
            else
            {
                StatusText = Localized("UsbTree_EepromWriteMismatch",
                    result.MismatchOffset?.ToString("X4") ?? "????",
                    result.MismatchExpected?.ToString("X2") ?? "??",
                    result.MismatchActual?.ToString("X2") ?? "??");
            }

            return result;
        }
        catch (Exception ex)
        {
            StatusText = Localized("UsbTree_EepromWriteFailed", ex.Message);
            LogService.Instance.Write(LogLevel.Error, "UsbTree", $"FTDI configuration write failed: {ex.Message}");
            return null;
        }
        finally
        {
            IsBusy = false;
        }
    }

    /// <summary>Discards the draft and restores the values read from the chip. <para>丢弃草稿并恢复从芯片读到的值。</para></summary>
    public void Revert()
    {
        if (_image is not null)
        {
            Apply(_image);
        }
    }

    private IReadOnlyList<FtdiChannelConfig> NormalizeChannels(IReadOnlyList<FtdiChannelConfig> channels)
    {
        var count = ChipInfo?.ChannelCount ?? 0;
        List<FtdiChannelConfig> normalized = [];
        for (var index = 0; index < count; index++)
        {
            normalized.Add(index < channels.Count ? channels[index] : new FtdiChannelConfig());
        }

        return normalized;
    }

    private IReadOnlyList<FtdiPinGroupConfig> NormalizePinGroups(IReadOnlyList<FtdiPinGroupConfig> groups)
    {
        var count = ChipInfo?.IoPinGroupCount ?? 0;
        List<FtdiPinGroupConfig> normalized = [];
        for (var index = 0; index < count; index++)
        {
            normalized.Add(index < groups.Count ? groups[index] : new FtdiPinGroupConfig());
        }

        return normalized;
    }

    private void RebuildEntries()
    {
        if (_image is null)
        {
            return;
        }

        _suppressResync = true;
        try
        {
            BuildChannelEntries(new FtdiEepromImage
            {
                Device = _image.Device,
                ChipInfo = _image.ChipInfo,
                Bytes = _original,
                Configuration = _configuration,
                ChecksumValid = _image.ChecksumValid,
                ReadAt = _image.ReadAt
            });
            BuildPinGroupEntries(new FtdiEepromImage
            {
                Device = _image.Device,
                ChipInfo = _image.ChipInfo,
                Bytes = _original,
                Configuration = _configuration,
                ChecksumValid = _image.ChecksumValid,
                ReadAt = _image.ReadAt
            });
        }
        finally
        {
            _suppressResync = false;
        }
    }
}