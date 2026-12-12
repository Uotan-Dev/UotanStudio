using CommunityToolkit.Mvvm.ComponentModel;
using UotanStudio.Comm.Protocols.Ftdi;

namespace UotanStudio.ViewModels.Shell;

/// <summary>One user-selectable channel mode together with the text shown for it.
/// <para>一个用户可选的通道模式及其显示文本。</para></summary>
/// <param name="Mode">The mode value. <para>模式值。</para></param>
/// <param name="Label">The localized label. <para>本地化标签。</para></param>
public sealed record FtdiModeOption(FtdiChannelMode Mode, string Label);

/// <summary>One user-selectable channel driver together with the text shown for it.
/// <para>一个用户可选的通道驱动及其显示文本。</para></summary>
/// <param name="Driver">The driver value. <para>驱动值。</para></param>
/// <param name="Label">The localized label. <para>本地化标签。</para></param>
public sealed record FtdiDriverOption(FtdiChannelDriver Driver, string Label);

/// <summary>One user-selectable drive strength together with the text shown for it.
/// <para>一个用户可选的驱动强度及其显示文本。</para></summary>
/// <param name="Drive">The drive strength value. <para>驱动强度值。</para></param>
/// <param name="Label">The localized label. <para>本地化标签。</para></param>
public sealed record FtdiDriveOption(FtdiPinDrive Drive, string Label);

/// <summary>
/// The editor state of one channel row: the values shown, plus an event the panel subscribes to so an
/// edit re-encodes the area without the view having to know the encoding rules.
/// <para>一个通道行的编辑状态：显示的值，外加面板订阅的事件，使编辑能重新编码区域而无需视图了解编码规则。</para>
/// </summary>
public sealed partial class FtdiChannelEntry : ObservableObject
{
    /// <summary>Creates a channel row. <para>创建一个通道行。</para></summary>
    /// <param name="index">The zero-based channel index. <para>从零开始的通道索引。</para></param>
    /// <param name="title">The localized row title. <para>本地化行标题。</para></param>
    public FtdiChannelEntry(int index, string title)
    {
        Index = index;
        Title = title;
    }

    /// <summary>The zero-based channel index. <para>从零开始的通道索引。</para></summary>
    public int Index { get; }

    /// <summary>The localized row title. <para>本地化行标题。</para></summary>
    public string Title { get; }

    /// <summary>Whether the RS485 switch applies to this channel. <para>RS485 开关是否适用于该通道。</para></summary>
    public bool ShowsRs485 { get; init; }

    /// <summary>Raised whenever a value changes. <para>任一值变化时触发。</para></summary>
    public event EventHandler? Changed;

    /// <summary>The channel mode. <para>通道模式。</para></summary>
    [ObservableProperty] private FtdiChannelMode _mode;

    /// <summary>The channel driver. <para>通道驱动。</para></summary>
    [ObservableProperty] private FtdiChannelDriver _driver;

    /// <summary>Whether RS485 signalling is enabled. <para>是否启用 RS485 信令。</para></summary>
    [ObservableProperty] private bool _rs485Enabled;

    partial void OnModeChanged(FtdiChannelMode value) => Changed?.Invoke(this, EventArgs.Empty);

    partial void OnDriverChanged(FtdiChannelDriver value) => Changed?.Invoke(this, EventArgs.Empty);

    partial void OnRs485EnabledChanged(bool value) => Changed?.Invoke(this, EventArgs.Empty);
}

/// <summary>
/// The editor state of one IO pin group row. <para>一个 IO 引脚组行的编辑状态。</para>
/// </summary>
public sealed partial class FtdiPinGroupEntry : ObservableObject
{
    /// <summary>Creates a pin group row. <para>创建一个引脚组行。</para></summary>
    /// <param name="index">The zero-based group index. <para>从零开始的组索引。</para></param>
    /// <param name="title">The localized row title. <para>本地化行标题。</para></param>
    public FtdiPinGroupEntry(int index, string title)
    {
        Index = index;
        Title = title;
    }

    /// <summary>The zero-based group index. <para>从零开始的组索引。</para></summary>
    public int Index { get; }

    /// <summary>The localized row title. <para>本地化行标题。</para></summary>
    public string Title { get; }

    /// <summary>Raised whenever a value changes. <para>任一值变化时触发。</para></summary>
    public event EventHandler? Changed;

    /// <summary>The drive strength. <para>驱动强度。</para></summary>
    [ObservableProperty] private FtdiPinDrive _drive;

    /// <summary>Whether the Schmitt trigger input is enabled. <para>是否启用施密特触发输入。</para></summary>
    [ObservableProperty] private bool _schmittTrigger;

    /// <summary>Whether the slow slew rate is selected. <para>是否选用慢压摆率。</para></summary>
    [ObservableProperty] private bool _slowSlew;

    partial void OnDriveChanged(FtdiPinDrive value) => Changed?.Invoke(this, EventArgs.Empty);

    partial void OnSchmittTriggerChanged(bool value) => Changed?.Invoke(this, EventArgs.Empty);

    partial void OnSlowSlewChanged(bool value) => Changed?.Invoke(this, EventArgs.Empty);
}