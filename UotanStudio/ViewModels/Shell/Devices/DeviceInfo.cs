using CommunityToolkit.Mvvm.Input;
using UotanStudio.Comm.Protocols.Adb;
using UotanStudio.Comm.Protocols.Amlogic;
using UotanStudio.Comm.Protocols.Edl;
using UotanStudio.Comm.Protocols.Ftdi;
using UotanStudio.Comm.Protocols.Mtk;
using UotanStudio.Comm.Protocols.Mtk.Profile;
using UotanStudio.Comm.Protocols.SpacemiT;
using UotanStudio.Comm.Protocols.WindowsPhone;
using UotanStudio.Models;
using UotanStudio.Services.Devices;

namespace UotanStudio.ViewModels.Shell.Devices;

/// <summary>
/// Device info model (wrapping a DetectedDevice enumerated by DeviceMonitorService).
/// <para>设备信息模型（包装 DeviceMonitorService 枚举出的 DetectedDevice）。</para>
/// </summary>
/// <remarks>
/// Initializes the device info.
/// <para>初始化设备信息。</para>
/// </remarks>
public partial class DeviceInfo(IReadOnlyList<DetectedDevice> endpoints, DeviceViewModel? owner = null) : ViewModelBase
{
    /// <summary>Creates a single-endpoint device entry.
    /// <para>创建单端点设备条目。</para>
    /// </summary>
    public DeviceInfo(DetectedDevice device, DeviceViewModel? owner = null) : this([device], owner) { }

    /// <summary>Verified protocol endpoints for this physical device, with the default leader first.
    /// <para>本物理设备已验证的协议端点，默认主导端点排在最前。</para>
    /// </summary>
    public IReadOnlyList<DetectedDevice> Connections { get; } = NormalizeConnections(endpoints);

    /// <summary>The selected endpoint used for device operations.
    /// <para>用于设备操作的已选端点。</para>
    /// </summary>
    public DetectedDevice Device { get; private set; } = NormalizeConnections(endpoints)[0];

    /// <summary>Use the same leader as discovery. <para>与发现层使用相同的主导端点。</para></summary>
    /// <param name="endpoints">The endpoints of one physical device. <para>同一物理设备的端点。</para></param>
    /// <returns>The ordered endpoints. <para>排序后的端点。</para></returns>
    private static DetectedDevice[] NormalizeConnections(IReadOnlyList<DetectedDevice> endpoints)
    {
        if (endpoints.Count == 0)
        {
            throw new ArgumentException("A device requires an endpoint.", nameof(endpoints));
        }

        return [.. DeviceMonitorService.OrderGroupLeader(endpoints)];
    }

    /// <summary>
    /// The device target passed to device-facing services; it follows the currently selected endpoint.
    /// <para>传给面向设备服务的设备目标，随当前选中的端点变化。</para>
    /// </summary>
    public DeviceTarget Target => new(Connections, Device);

    /// <summary>
    /// Passes a device entry where a <see cref="DeviceTarget"/> is expected, keeping callers that still hold a
    /// <see cref="DeviceInfo"/> source-compatible.
    /// <para>在需要 <see cref="DeviceTarget"/> 的位置传入设备条目，使仍持有 <see cref="DeviceInfo"/> 的调用方保持兼容。</para>
    /// </summary>
    /// <param name="device">The device entry to convert. <para>要转换的设备条目。</para></param>
    public static implicit operator DeviceTarget(DeviceInfo device)
    {
        ArgumentNullException.ThrowIfNull(device);
        return device.Target;
    }

    /// <summary>Whether the device has more than one communication endpoint.
    /// <para>设备是否拥有多于一个通信端点。</para>
    /// </summary>
    public bool HasMultipleConnections => Connections.Count > 1;

    /// <summary>Chooses the protocol endpoint without changing the selected physical device.
    /// <para>选择协议端点，不改变已选物理设备。</para>
    /// </summary>
    public DetectedDevice SelectedConnection
    {
        get => Device;
        set
        {
            var connection = Connections.FirstOrDefault(endpoint => ReferenceEquals(endpoint, value));
            if (connection is null && value is not null)
            {
                connection = Connections.FirstOrDefault(endpoint => endpoint.Key == value.Key);
            }
            if (connection is null || ReferenceEquals(Device, connection)) return;
            RememberSystemDetails(Device);
            RememberEndpointBadges(Device);
            Device = connection;
            ResetSystemDetails();
            WpModel = string.Empty;
            WpProductCode = string.Empty;
            WpOperator = string.Empty;
            WpSoftwareVersion = string.Empty;
            WpHardwareVersion = string.Empty;
            WpSerialNumber = string.Empty;
            WpSecurityMode = string.Empty;
            WpSimLock = string.Empty;
            WpProductionDone = string.Empty;
            WpWlanMac = string.Empty;
            WpBluetoothMac = string.Empty;
            WpPublicId = string.Empty;
            IpPartnerGuid = string.Empty;
            IpBufferSize = string.Empty;
            IpSirepStatus = string.Empty;
            IpCoreConStatus = string.Empty;
            IpOsVersion = string.Empty;
            MtkSnapshot = null;
            MtkHardware = string.Empty;
            MtkFirmware = string.Empty;
            MtkSecurityBits = string.Empty;
            MtkSbc = string.Empty;
            MtkSla = string.Empty;
            MtkDaa = string.Empty;
            MtkCert = string.Empty;
            MtkBootLoaderVersion = string.Empty;
            MtkBootRomVersion = string.Empty;
            MtkMeidHex = string.Empty;
            MtkSocidHex = string.Empty;
            SunxiMode = string.Empty;
            UnisocStage = string.Empty;
            AmlogicStage = string.Empty;
            AmlogicVersion = string.Empty;
            AmlogicChipId = string.Empty;
            AmlogicUsbMode = string.Empty;
            AmlogicRequiresPassword = false;
            IsUnisocSecureBoot = false;
            RkdlChipName = string.Empty;
            EdlProtocol = default;
            EdlSerialPort = string.Empty;
            EdlSaharaVersion = string.Empty;
            EdlMaxCommandLength = string.Empty;
            EdlFirehoseVersion = string.Empty;
            EdlProgrammer = string.Empty;
            EdlStorageType = string.Empty;
            EdlStorageSerial = string.Empty;
            EdlStorageFirmware = string.Empty;
            EdlStorageManufacturer = string.Empty;
            EdlPageSize = string.Empty;
            EdlSectorSize = string.Empty;
            EdlCapacity = string.Empty;
            EdlMaxPayload = string.Empty;
            if (_systemDetailsByEndpoint.TryGetValue(connection.Key, out var remembered))
            {
                RestoreSystemDetails(remembered);
            }
            foreach (var property in new[]
            {
                nameof(Device), nameof(SelectedConnection), nameof(Serial), nameof(SerialDisplay), nameof(State), nameof(StateLabel),
                nameof(Mode), nameof(Protocol), nameof(Transport), nameof(DisplayName),
                nameof(ListTitle), nameof(ListSubtitle), nameof(ListMode), nameof(ListTransport),
                nameof(ListShowsModeBadge), nameof(ShowsModeBadge),
                nameof(ListHasSystemInfo), nameof(ListIsWindowsPhone), nameof(ListIsFastboot), nameof(ListFastbootBadge),
                nameof(ListIsEdl), nameof(ListEdlBadge), nameof(ListIsRkdl), nameof(ListRkdlBadge),
                nameof(ListHasDiagnosticConnection), nameof(ListDiagnosticBadge),
                nameof(ListIsSunxi), nameof(ListSunxiBadge), nameof(ListIsAmlogic), nameof(ListAmlogicBadge),
                nameof(ListIsMtk), nameof(ListMtkBadge), nameof(LinkPort), nameof(UsbIds),
                nameof(IsHisi), nameof(IsHisiUpdate), nameof(IsKirin), nameof(KirinMode),
                nameof(KirinUsbIds), nameof(KirinInterface), nameof(KirinTransport),
                nameof(VendorName), nameof(HasDistinctVendorName), nameof(IsAdb), nameof(IsHdc), nameof(HasSystemInfo),
                nameof(IsFastboot), nameof(SupportsFastbootd), nameof(FastbootStage), nameof(FastbootBadge),
                nameof(IsEdl), nameof(IsEdlFirehose), nameof(SupportsRecovery), nameof(SupportsEdlReboot), nameof(IsRkdl), nameof(RkdlBadge),
                nameof(IsDiagnostic), nameof(HasDiagnosticConnection), nameof(DiagnosticBadge), nameof(DiagPortPath),
                nameof(DiagTransport), nameof(DiagState), nameof(DiagSerial), nameof(DiagUsbIds), nameof(DiagEndpointKey),
                nameof(DiagBasebandSummary), nameof(DiagNvSummary), nameof(DiagEfsSummary), nameof(DiagLogSummary),
                nameof(DiagChipPlatform), nameof(DiagModemVersion), nameof(DiagBuildId),
                nameof(DiagImei), nameof(DiagMeid), nameof(DiagDeviceSerial), nameof(DiagNvStatus),
                nameof(DiagEfs2Status), nameof(DiagLogStatus),
                nameof(IsSunxi), nameof(SunxiMode), nameof(SunxiBadge),
                nameof(IsUnisoc), nameof(UnisocStage), nameof(UnisocBadge), nameof(IsUnisocSecureBoot),
                nameof(IsAmlogic), nameof(AmlogicStage), nameof(HasAmlogicStage), nameof(AmlogicBadge),
                nameof(AmlogicVersion), nameof(AmlogicChipId), nameof(HasAmlogicChipId), nameof(AmlogicUsbMode),
                nameof(AmlogicRequiresPassword), nameof(HasAmlogicStatus),
                nameof(IsWindowsPhone), nameof(HasWindowsPhoneInfo), nameof(WpModel), nameof(WpProductCode),
                nameof(WpOperator), nameof(WpSoftwareVersion), nameof(WpHardwareVersion), nameof(WpSerialNumber),
                nameof(WpSecurityMode), nameof(WpSimLock), nameof(WpProductionDone), nameof(WpWlanMac),
                nameof(WpBluetoothMac), nameof(WpPublicId),
                nameof(IsIpOverUsb), nameof(HasIpOverUsbInfo), nameof(IpPartnerGuid), nameof(IpBufferSize),
                nameof(IpSirepStatus), nameof(IpCoreConStatus), nameof(IpOsVersion),
                nameof(IsUsb), nameof(IsNetwork), nameof(IsSerial), nameof(CanManageConnection),
                nameof(EdlProtocol), nameof(HasEdlProtocol), nameof(EdlBadge),
                nameof(EdlSaharaVersion), nameof(EdlMaxCommandLength), nameof(EdlFirehoseVersion),
                nameof(EdlProgrammer), nameof(EdlStorageType), nameof(EdlStorageSerial),
                nameof(EdlStorageFirmware), nameof(EdlStorageManufacturer), nameof(EdlPageSize),
                nameof(EdlSectorSize), nameof(EdlCapacity), nameof(EdlMaxPayload),
                nameof(MtkCurrentMode),
                nameof(IsMtk), nameof(MtkBadge), nameof(HasMtkInfo), nameof(MtkHardware), nameof(MtkFirmware),
                nameof(MtkSecurityBits), nameof(MtkSbc), nameof(MtkSla), nameof(MtkDaa), nameof(MtkCert),
                nameof(MtkBootLoaderVersion), nameof(MtkBootRomVersion),
                nameof(MtkMeidHex), nameof(MtkSocidHex), nameof(RkdlChipName), nameof(HasRkdlInfo)
            })
                OnPropertyChanged(property);
            owner?.NotifyConnectionChanged(this);
        }
    }

    private readonly Dictionary<string, SystemDetails> _systemDetailsByEndpoint = new(StringComparer.Ordinal);

    private readonly Dictionary<string, BadgeDetails> _badgeDetailsByEndpoint = new(StringComparer.Ordinal);

    private sealed record BadgeDetails(string SunxiMode, string UnisocStage, string AmlogicStage, string AmlogicUsbMode)
    {
        /// <summary>An endpoint with no stage readings yet.
        /// <para>尚无阶段读数的端点。</para></summary>
        public static BadgeDetails Empty { get; } = new(string.Empty, string.Empty, string.Empty, string.Empty);
    }

    /// <summary>
    /// Captures the protocol-stage readings of the endpoint the selection is leaving, so the device row can keep
    /// showing them after another endpoint is chosen.
    /// <para>捕获所选端点离开前的协议阶段读数，使设备行在其后选择另一端点时仍能显示这些值。</para>
    /// </summary>
    /// <param name="endpoint">The endpoint being left. <para>正在离开的端点。</para></param>
    private void RememberEndpointBadges(DetectedDevice endpoint)
        => _badgeDetailsByEndpoint[endpoint.Key] = new BadgeDetails(SunxiMode, UnisocStage, AmlogicStage, AmlogicUsbMode);

    private sealed record SystemDetails(
        string Model,
        string Brand,
        string SystemVersion,
        string SdkVersion,
        string CodeName,
        string CpuAbi,
        string CpuCode,
        string Kernel,
        string Resolution,
        string Density,
        string BoardId,
        string BlStatus,
        string Slot,
        string CompileVersion,
        string VndkVersion,
        string PowerOnTime,
        int BatteryLevel,
        string BatteryText,
        int MemLevel,
        string MemText,
        int DiskLevel,
        string DiskText,
        bool HasSu,
        string DiskType,
        string IsUserspace)
    {
        internal WindowsPhoneDeviceInfo? Phone { get; init; }
        internal IpOverUsbDeviceInfo? Tunnel { get; init; }
        internal DiagInfoSnapshot? Diag { get; init; }
        internal string SunxiMode { get; init; } = string.Empty;
        internal string UnisocStage { get; init; } = string.Empty;
        internal bool IsUnisocSecureBoot { get; init; }
        internal string AmlogicStage { get; init; } = string.Empty;
        internal string AmlogicVersion { get; init; } = string.Empty;
        internal string AmlogicChipId { get; init; } = string.Empty;
        internal string AmlogicUsbMode { get; init; } = string.Empty;
        internal bool AmlogicRequiresPassword { get; init; }
        internal MtkDeviceInfo? MtkSnapshot { get; init; }
        internal string MtkHardware { get; init; } = string.Empty;
        internal string MtkFirmware { get; init; } = string.Empty;
        internal string MtkSecurityBits { get; init; } = string.Empty;
        internal string MtkSbc { get; init; } = string.Empty;
        internal string MtkSla { get; init; } = string.Empty;
        internal string MtkDaa { get; init; } = string.Empty;
        internal string MtkCert { get; init; } = string.Empty;
        internal string MtkBootLoaderVersion { get; init; } = string.Empty;
        internal string MtkBootRomVersion { get; init; } = string.Empty;
        internal string MtkMeidHex { get; init; } = string.Empty;
        internal string MtkSocidHex { get; init; } = string.Empty;
        internal string RkdlChipName { get; init; } = string.Empty;
        internal EdlProtocolState EdlProtocol { get; init; }
        internal string EdlSerialPort { get; init; } = string.Empty;
        internal string EdlSaharaVersion { get; init; } = string.Empty;
        internal string EdlMaxCommandLength { get; init; } = string.Empty;
        internal string EdlFirehoseVersion { get; init; } = string.Empty;
        internal string EdlProgrammer { get; init; } = string.Empty;
        internal string EdlStorageType { get; init; } = string.Empty;
        internal string EdlStorageSerial { get; init; } = string.Empty;
        internal string EdlStorageFirmware { get; init; } = string.Empty;
        internal string EdlStorageManufacturer { get; init; } = string.Empty;
        internal string EdlPageSize { get; init; } = string.Empty;
        internal string EdlSectorSize { get; init; } = string.Empty;
        internal string EdlCapacity { get; init; } = string.Empty;
        internal string EdlMaxPayload { get; init; } = string.Empty;
        internal bool Collected { get; init; }
    }

    private WindowsPhoneDeviceInfo? _phone;
    private IpOverUsbDeviceInfo? _tunnel;
    private DiagInfoSnapshot? _diag;
    internal bool HasCollectedDetails { get; private set; }

    /// <summary>
    /// Stores the given endpoint's current readings, keeping a snapshot already captured for it when the panel
    /// currently holds nothing to remember — an empty panel must never overwrite readings a real pass produced.
    /// <para>保存给定端点当前的读数；当前面板没有任何可记住的内容时保留该端点已有的快照——空面板绝不能覆盖
    /// 一次真实补全得到的读数。</para>
    /// </summary>
    /// <param name="endpoint">The endpoint whose readings are captured. <para>要捕获读数的端点。</para></param>
    private void RememberSystemDetails(DetectedDevice endpoint)
    {
        var captured = CaptureSystemDetails();
        if (!IsBlankSystemDetails(captured) || !_systemDetailsByEndpoint.ContainsKey(endpoint.Key))
        {
            _systemDetailsByEndpoint[endpoint.Key] = captured;
        }
    }

    /// <summary>
    /// Reports whether a snapshot carries no reading at all, which is what an endpoint that was never queried shows.
    /// <para>判断快照是否完全没有读数，这正是从未查询过的端点所显示的内容。</para>
    /// </summary>
    /// <param name="details">The snapshot to inspect. <para>要检查的快照。</para></param>
    /// <returns><see langword="true"/> when every field still holds its reset value.
    /// <para>全部字段仍为复位值时为 true。</para></returns>
    private static bool IsBlankSystemDetails(SystemDetails details)
        => !details.Collected && details.Phone is null && details.Tunnel is null
            && details.Model.Length == 0
            && details.Brand.Length == 0
            && details.SystemVersion.Length == 0
            && details.SdkVersion.Length == 0
            && details.CodeName.Length == 0
            && details.CpuAbi.Length == 0
            && details.CpuCode.Length == 0
            && details.Kernel.Length == 0
            && details.Resolution.Length == 0
            && details.Density.Length == 0
            && details.BoardId.Length == 0
            && details.BlStatus.Length == 0
            && details.Slot.Length == 0
            && details.CompileVersion.Length == 0
            && details.VndkVersion.Length == 0
            && details.PowerOnTime.Length == 0
            && details.BatteryLevel == 0
            && details.MemLevel == 0
            && details.DiskLevel == 0
            && !details.HasSu
            && details.DiskType.Length == 0
            && details.IsUserspace.Length == 0;

    /// <summary>
    /// Captures the current endpoint's system-information readings before the selection moves away from it.
    /// <para>在所选端点离开之前捕获它当前系统信息读数。</para>
    /// </summary>
    /// <returns>The captured readings. <para>捕获到的读数。</para></returns>
    private SystemDetails CaptureSystemDetails() => new(
        Model, Brand, SystemVersion, SdkVersion, CodeName, CpuAbi, CpuCode, Kernel, Resolution, Density,
        BoardId, BlStatus, Slot, CompileVersion, VndkVersion, PowerOnTime, BatteryLevel, BatteryText,
        MemLevel, MemText, DiskLevel, DiskText, HasSu, DiskType, IsUserspace)
    {
        Phone = _phone,
        Tunnel = _tunnel,
        Diag = _diag,
        SunxiMode = SunxiMode,
        UnisocStage = UnisocStage,
        IsUnisocSecureBoot = IsUnisocSecureBoot,
        AmlogicStage = AmlogicStage,
        AmlogicVersion = AmlogicVersion,
        AmlogicChipId = AmlogicChipId,
        AmlogicUsbMode = AmlogicUsbMode,
        AmlogicRequiresPassword = AmlogicRequiresPassword,
        MtkSnapshot = MtkSnapshot,
        MtkHardware = MtkHardware,
        MtkFirmware = MtkFirmware,
        MtkSecurityBits = MtkSecurityBits,
        MtkSbc = MtkSbc,
        MtkSla = MtkSla,
        MtkDaa = MtkDaa,
        MtkCert = MtkCert,
        MtkBootLoaderVersion = MtkBootLoaderVersion,
        MtkBootRomVersion = MtkBootRomVersion,
        MtkMeidHex = MtkMeidHex,
        MtkSocidHex = MtkSocidHex,
        RkdlChipName = RkdlChipName,
        EdlProtocol = EdlProtocol,
        EdlSerialPort = EdlSerialPort,
        EdlSaharaVersion = EdlSaharaVersion,
        EdlMaxCommandLength = EdlMaxCommandLength,
        EdlFirehoseVersion = EdlFirehoseVersion,
        EdlProgrammer = EdlProgrammer,
        EdlStorageType = EdlStorageType,
        EdlStorageSerial = EdlStorageSerial,
        EdlStorageFirmware = EdlStorageFirmware,
        EdlStorageManufacturer = EdlStorageManufacturer,
        EdlPageSize = EdlPageSize,
        EdlSectorSize = EdlSectorSize,
        EdlCapacity = EdlCapacity,
        EdlMaxPayload = EdlMaxPayload,
        Collected = HasCollectedDetails
    };

    /// <summary>
    /// Restores an endpoint's previously captured readings after the selection moved to it.
    /// <para>在所选端点切换到它之后恢复先前捕获的读数。</para>
    /// </summary>
    /// <param name="details">The readings captured for this endpoint. <para>为该端点捕获的读数。</para></param>
    private void RestoreSystemDetails(SystemDetails details)
    {
        Model = details.Model;
        Brand = details.Brand;
        SystemVersion = details.SystemVersion;
        SdkVersion = details.SdkVersion;
        CodeName = details.CodeName;
        CpuAbi = details.CpuAbi;
        CpuCode = details.CpuCode;
        Kernel = details.Kernel;
        Resolution = details.Resolution;
        Density = details.Density;
        BoardId = details.BoardId;
        BlStatus = details.BlStatus;
        Slot = details.Slot;
        CompileVersion = details.CompileVersion;
        VndkVersion = details.VndkVersion;
        PowerOnTime = details.PowerOnTime;
        BatteryLevel = details.BatteryLevel;
        BatteryText = details.BatteryText;
        MemLevel = details.MemLevel;
        MemText = details.MemText;
        DiskLevel = details.DiskLevel;
        DiskText = details.DiskText;
        HasSu = details.HasSu;
        DiskType = details.DiskType;
        IsUserspace = details.IsUserspace;
        HasCollectedDetails = details.Collected;
        _diag = details.Diag;
        SunxiMode = details.SunxiMode;
        UnisocStage = details.UnisocStage;
        IsUnisocSecureBoot = details.IsUnisocSecureBoot;
        AmlogicStage = details.AmlogicStage;
        AmlogicVersion = details.AmlogicVersion;
        AmlogicChipId = details.AmlogicChipId;
        AmlogicUsbMode = details.AmlogicUsbMode;
        AmlogicRequiresPassword = details.AmlogicRequiresPassword;
        MtkSnapshot = details.MtkSnapshot;
        MtkHardware = details.MtkHardware;
        MtkFirmware = details.MtkFirmware;
        MtkSecurityBits = details.MtkSecurityBits;
        MtkSbc = details.MtkSbc;
        MtkSla = details.MtkSla;
        MtkDaa = details.MtkDaa;
        MtkCert = details.MtkCert;
        MtkBootLoaderVersion = details.MtkBootLoaderVersion;
        MtkBootRomVersion = details.MtkBootRomVersion;
        MtkMeidHex = details.MtkMeidHex;
        MtkSocidHex = details.MtkSocidHex;
        RkdlChipName = details.RkdlChipName;
        EdlProtocol = details.EdlProtocol;
        EdlSerialPort = details.EdlSerialPort;
        EdlSaharaVersion = details.EdlSaharaVersion;
        EdlMaxCommandLength = details.EdlMaxCommandLength;
        EdlFirehoseVersion = details.EdlFirehoseVersion;
        EdlProgrammer = details.EdlProgrammer;
        EdlStorageType = details.EdlStorageType;
        EdlStorageSerial = details.EdlStorageSerial;
        EdlStorageFirmware = details.EdlStorageFirmware;
        EdlStorageManufacturer = details.EdlStorageManufacturer;
        EdlPageSize = details.EdlPageSize;
        EdlSectorSize = details.EdlSectorSize;
        EdlCapacity = details.EdlCapacity;
        EdlMaxPayload = details.EdlMaxPayload;
        if (details.Phone is { } phone)
        {
            ApplyWindowsPhoneInfo(phone);
        }
        if (details.Tunnel is { } tunnel)
        {
            ApplyIpOverUsbInfo(tunnel);
        }
    }

    /// <summary>
    /// Adopts the per-endpoint readings a scan-replaced row had already collected, so rebuilding a row for a new
    /// endpoint signature does not throw away readings no new pass will produce.
    /// <para>接收被扫描替换的行已经收集到的按端点读数，使为新端点签名重建的行不会丢掉后续补全不会再次产生的读数。</para>
    /// </summary>
    /// <param name="previous">The row this one replaces. <para>被本行替换掉的行。</para></param>
    internal void AdoptCollectedDetails(DeviceInfo previous)
    {
        previous.RememberSystemDetails(previous.Device);
        foreach (var endpoint in Connections)
        {
            if (previous._systemDetailsByEndpoint.TryGetValue(endpoint.Key, out var details))
            {
                _systemDetailsByEndpoint.TryAdd(endpoint.Key, details);
            }
        }

        foreach (var (key, badges) in previous._badgeDetailsByEndpoint)
        {
            _badgeDetailsByEndpoint.TryAdd(key, badges);
        }

        if (_systemDetailsByEndpoint.TryGetValue(Device.Key, out var current))
        {
            RestoreSystemDetails(current);
        }
        if (UsbDeviceName.Length == 0)
        {
            UsbDeviceName = previous.UsbDeviceName;
        }
    }

    /// <summary>
    /// Records that a detail pass just wrote readings for the selected endpoint, so the panel keeps showing them
    /// after a later switch away and back.
    /// <para>记录详情补全刚刚为所选端点写入了读数，使之后切走再切回时面板仍能显示它们。</para>
    /// </summary>
    internal void RememberSelectedEndpointDetails()
    {
        HasCollectedDetails = true;
        RememberSystemDetails(Device);
    }

    /// <summary>
    /// Clears the system-information fields shared by ADB and HDC when the selected endpoint changes. Without
    /// this reset, a device that moves from a debug bridge to a download mode keeps the previous protocol's model,
    /// version and resource readings even though the detail panel no longer applies to that endpoint.
    /// <para>切换所选端点时清空 ADB 与 HDC 共用的系统信息字段。缺少此重置时，设备从调试桥切换到下载模式后
    /// 仍会显示上一协议读到的型号、版本与资源数据，而详情面板此时已不适用于该端点。</para></summary>
    internal void ResetSystemDetails()
    {
        HasCollectedDetails = false;
        _phone = null;
        _tunnel = null;
        _diag = null;
        Model = IsFtdiBridge ? FtdiFallbackModel(Device.VendorId, Device.ProductId) : string.Empty;
        Brand = FallbackVendorBrand(Device);
        SystemVersion = string.Empty;
        SdkVersion = string.Empty;
        CodeName = string.Empty;
        CpuAbi = string.Empty;
        CpuCode = string.Empty;
        Kernel = string.Empty;
        Resolution = string.Empty;
        Density = string.Empty;
        BoardId = string.Empty;
        BlStatus = string.Empty;
        Slot = string.Empty;
        CompileVersion = string.Empty;
        VndkVersion = string.Empty;
        PowerOnTime = string.Empty;
        BatteryLevel = 0;
        BatteryText = "--";
        MemLevel = 0;
        MemText = "--";
        DiskLevel = 0;
        DiskText = "--";
        HasSu = false;
        DiskType = string.Empty;
        IsUserspace = string.Empty;
    }

    internal bool MatchesConnections(IReadOnlyList<DetectedDevice> endpoints)
    {
        if (Connections.Count != endpoints.Count) return false;
        for (var index = 0; index < endpoints.Count; index++)
        {
            var current = Connections[index];
            var next = endpoints[index];
            if (current.Key != next.Key || current.Serial != next.Serial ||
                current.State != next.State || current.Protocol != next.Protocol ||
                current.Transport != next.Transport || current.EdlProtocol != next.EdlProtocol ||
                current.FastbootStage != next.FastbootStage || current.BoundSerialPort != next.BoundSerialPort ||
                !ReferenceEquals(current.MtkIdentity, next.MtkIdentity) ||
                current.ServerUsb?.DevicePath != next.ServerUsb?.DevicePath)
                return false;
        }
        return true;
    }

    /// <summary>
    /// Gets or sets whether this entry is the globally selected device (top-bar selector
    /// check mark; selection changes are notified by <see cref="DeviceViewModel"/>).
    /// <para>获取或设置当前条目是否为全局选中设备（顶栏选择器打勾标记；
    /// 选中状态变化由 <see cref="DeviceViewModel"/> 统一通知）。</para>
    /// </summary>
    public bool IsSelected
    {
        get;
        private set => SetProperty(ref field, value);
    }

    /// <summary>
    /// Called by <see cref="DeviceViewModel"/> when the selected device changes, refreshing
    /// the check-mark binding.
    /// <para>由 <see cref="DeviceViewModel"/> 在选中设备变化时调用，刷新打勾绑定。</para>
    /// </summary>
    internal void NotifySelectionChanged() => IsSelected = owner is not null && ReferenceEquals(owner.SelectedDevice, this);

    /// <summary>
    /// Selects this device (top-bar selector entry point; not executable for temporary
    /// instances without an owning <see cref="DeviceViewModel"/>).
    /// <para>选中本设备（顶栏选择器点选入口；无宿主 <see cref="DeviceViewModel"/> 的临时实例不可执行）。</para>
    /// </summary>
    [RelayCommand]
    private void Select()
    {
        if (owner is not null)
        {
            owner.SelectDevice(this);
        }
    }

    /// <summary>
    /// Stable key.
    /// <para>稳定键。</para>
    /// </summary>
    public string Key => Connections[0].GroupId;

    /// <summary>
    /// Device serial.
    /// <para>设备序列号。</para>
    /// </summary>
    public string Serial => Device.Serial;

    /// <summary>
    /// Serial formatted for display; hardware serials are upper-cased while an mDNS instance name keeps its
    /// original case because the instance is a resolvable identifier, not a hardware serial.
    /// <para>用于显示的序列号；硬件序列号转为大写，mDNS 实例名保持原大小写，因为它是可解析标识而非硬件序列号。</para>
    /// </summary>
    public string SerialDisplay => AdbTargetInfo.IsMdnsInstanceName(Serial) ? Serial : Serial.ToUpperInvariant();

    /// <summary>
    /// Device state.
    /// <para>设备状态（device/offline/fastboot/edl/maskrom/loader 等）。</para>
    /// </summary>
    public string State
    {
        get => Device.State;
        set
        {
            if (Device.State != value)
            {
                Device.State = value;
                OnPropertyChanged();
                OnPropertyChanged(nameof(ListSubtitle));
                OnPropertyChanged(nameof(ListRkdlBadge));
                OnPropertyChanged(nameof(MtkCurrentMode));
                OnPropertyChanged(nameof(MtkBadge));
                OnPropertyChanged(nameof(ListMtkBadge));
                OnPropertyChanged(nameof(ListAmlogicBadge));
                OnPropertyChanged(nameof(IsFastbootd));
                OnPropertyChanged(nameof(StateLabel));
                OnPropertyChanged(nameof(DisplayName));
                OnPropertyChanged(nameof(RkdlBadge));
            }
        }
    }

    /// <summary>
    /// Badge text shown for the endpoint: direct ADB and HDC endpoints name their platform (Android, HarmonyOS),
    /// server-managed routes keep the <c>ADB server</c> and <c>HDC server</c> labels, and every other protocol uses
    /// its protocol label.
    /// <para>端点显示的徽章文本：直连 ADB 与 HDC 端点显示平台名（Android、HarmonyOS），server 管理的路由保留
    /// <c>ADB server</c> 与 <c>HDC server</c> 标签，其它协议使用协议标签。</para>
    /// </summary>
    public string Mode => Device.Protocol switch
    {
        DeviceProtocolKind.Adb when !Device.UsesServer => "Android",
        DeviceProtocolKind.Hdc when !Device.UsesServer => "HarmonyOS",
        _ => Device.ProtocolLabel
    };

    /// <summary>
    /// The COM port number when the EDL endpoint uses the QDLoader serial-driver fallback;
    /// empty over a native USB transport.
    /// <para>EDL 端点走 QDLoader 串口驱动回退时的 COM 端口号；原生 USB 传输时为空。</para>
    /// </summary>
    public string EdlSerialPort { get; private set => SetProperty(ref field, value); } = string.Empty;

    /// <summary>
    /// Protocol kind value.
    /// <para>协议类型枚举值。</para>
    /// </summary>
    public DeviceProtocolKind Protocol => Device.Protocol;

    /// <summary>
    /// Transport kind (USB/Network/Serial); a selected endpoint without a link class falls back to a
    /// sibling endpoint of the same physical device instead of reading as unknown.
    /// <para>传输类型（USB/Network/Serial）；所选端点没有链路类别时回退到同一物理设备的其他端点，而不是显示为未知。</para>
    /// </summary>
    public string Transport => LinkSource.Transport switch
    {
        DeviceTransportKind.Tcp or DeviceTransportKind.Udp => "Network",
        DeviceTransportKind.Serial => "Serial",
        DeviceTransportKind.Usb when LinkSource.BoundSerialPort is { Length: > 0 } port =>
            $"{Services.LanguageService.Instance.GetString("Device_TransportSerial")} ({port})",
        DeviceTransportKind.Usb when ReferenceEquals(LinkSource, Device) && EdlSerialPort.Length > 0 =>
            $"{Services.LanguageService.Instance.GetString("Device_TransportSerial")} ({EdlSerialPort})",
        DeviceTransportKind.Usb => "USB",
        _ => "Unknown",
    };

    /// <summary>
    /// Device model (ro.product.model or fastboot product); shown as the device entry title and top
    /// selector label while known. An FTDI bridge shows its chip family until the configuration area
    /// supplies the exact name.
    /// <para>设备型号（ro.product.model 或 fastboot product）；已知时作为设备条目标题与顶栏选择器标签显示。
    /// FTDI 桥接芯片先显示芯片系列，配置区读取到后换成准确型号。</para>
    /// </summary>
    public string Model
    {
        get;
        set
        {
            if (SetProperty(ref field, value))
            {
                OnPropertyChanged(nameof(ListTitle));
                OnPropertyChanged(nameof(ListSubtitle));
                OnPropertyChanged(nameof(DisplayName));
            }
        }
    } = FtdiFallbackModel(endpoints);

    /// <summary>Observed functions of this composite device. <para>此复合设备实际枚举出的接口。</para></summary>
    public string CompositeInterfaces
    {
        get;
        internal set => SetProperty(ref field, value);
    } = string.Empty;

    /// <summary>
    /// Human-readable USB device name from the system USB topology (for example <c>GX-CHIP</c>), shown in
    /// <see cref="DisplayName"/> only when no protocol model is known and used as the device list title for an
    /// Amlogic endpoint so it reads the gadget name instead of its <c>VID:PID</c> fallback serial. Empty when no
    /// topology node matches.
    /// <para>来自系统 USB 拓扑的可读设备名称（例如 <c>GX-CHIP</c>），仅在未知协议型号时用于
    /// <see cref="DisplayName"/>，并作为 Amlogic 端点的设备列表标题，使其显示 gadget 名称而不是回退的
    /// <c>VID:PID</c> 序列号；没有匹配的拓扑节点时为空。</para>
    /// </summary>
    public string UsbDeviceName
    {
        get;
        set
        {
            if (!SetProperty(ref field, value))
            {
                return;
            }
            OnPropertyChanged(nameof(DisplayName));
            if (PrimaryIsAmlogic)
            {
                OnPropertyChanged(nameof(ListTitle));
                OnPropertyChanged(nameof(ListSubtitle));
            }
        }
    } = string.Empty;

    /// <summary>
    /// System version (Android release or HarmonyOS full name).
    /// <para>系统版本（Android 为 ro.build.version.release，HarmonyOS 为 const.ohos.fullname）。</para>
    /// </summary>
    public string SystemVersion
    {
        get;
        set => SetProperty(ref field, value);
    } = string.Empty;

    /// <summary>
    /// Display name: the identity followed by the state in the parentheses, and a ready ADB or HDC target
    /// reads its platform plus the detected slot there.
    /// <para>显示名称：标识后跟括号内的状态，就绪的 ADB 或 HDC 目标在括号内显示平台与检测到的槽位。</para>
    /// </summary>
    public string DisplayName => $"{DisplayIdentity} ({StateLabel})";

    private string DisplayIdentity
    {
        get
        {
            if (HasModelName)
            {
                return Model;
            }

            if (IsFtdiBridge)
            {
                return SerialDisplay;
            }

            if (!string.IsNullOrEmpty(UsbDeviceName))
            {
                return UsbDeviceName;
            }

            if (!AdbTargetInfo.IsMdnsInstanceName(Serial))
            {
                return SerialDisplay;
            }

            return Device.NetworkAlias is { Length: > 0 } alias ? alias : ShortenedInstanceName(Serial);
        }
    }

    private static string ShortenedInstanceName(string serial)
    {
        var separator = serial.IndexOf("._adb", StringComparison.OrdinalIgnoreCase);
        return separator > 0 ? serial[..separator] : serial;
    }

    /// <summary>
    /// State text shown to the user: a ready ADB target reads as Android and a ready HDC target as
    /// HarmonyOS, a Rockchip target reads its stage as MaskROM/USBPlug/BootROM, a detected A/B slot is
    /// appended, and every other state stays exactly as enumerated.
    /// <para>面向用户的状态文本：就绪的 ADB 目标显示为 Android，就绪的 HDC 目标显示为 HarmonyOS，
    /// 瑞芯微目标显示 MaskROM/USBPlug/BootROM 阶段，检测到 A/B 槽位时追加槽位；其他状态保持枚举得到的原文。</para>
    /// </summary>
    public string StateLabel
    {
        get
        {
            var label = IsAdb && IsReadyState(State) ? "Android"
                : IsHdc && IsReadyState(State) ? "HarmonyOS"
                : IsRkdl ? RkdlStageLabel(State)
                : IsUnisoc ? UnisocStateLabel(State)
                : IsAmlogic ? AmlogicStateLabel(State)
                : IsWindowsPhone || IsIpOverUsb ? WindowsPhoneStateLabel(State)
                : State;
            return HasDetectedSlot && IsReadyState(State) ? $"{label} {Slot}" : label;
        }
    }

    /// <summary>
    /// Maps a discovered Rockchip state to its display stage: the discovered <c>maskrom</c>,
    /// <c>usbplug</c> and <c>bootrom</c> values read as MaskROM, USBPlug and BootROM, and any other
    /// value keeps the enumerated text.
    /// <para>把发现的瑞芯微状态映射为显示阶段：枚举出的 <c>maskrom</c>、<c>usbplug</c> 与 <c>bootrom</c>
    /// 显示为 MaskROM、USBPlug 与 BootROM；其他值保持枚举原文。</para>
    /// </summary>
    /// <param name="state">The discovered Rockchip state. <para>发现层给出的瑞芯微状态。</para></param>
    /// <returns>The display stage text. <para>用于显示的阶段文本。</para></returns>

    /// <summary>
    /// State text for a UNISOC endpoint: the download-mode connection plus the loader stage the handshake reported,
    /// so the row never reads the protocol name back as if it were a device state.
    /// <para>紫光展锐端点的状态文本：下载模式连接，加上握手上报的加载阶段，使该行绝不把协议名当作设备状态回显。</para>
    /// </summary>
    /// <param name="state">The enumerated link state. <para>枚举得到的链路状态。</para></param>
    /// <returns>The state text with the reported loader stage appended.
    /// <para>追加了已上报加载阶段的状态文本。</para></returns>
    private string UnisocStateLabel(string state)
    {
        var link = string.IsNullOrEmpty(state) ? "Connected" : state;
        return UnisocStage.Length > 0 ? $"{link} · {UnisocStage}" : link;
    }

    private static string RkdlStageLabel(string state) => state switch
    {
        "maskrom" => "MaskROM",
        "usbplug" => "USBPlug",
        "bootrom" => "BootROM",
        _ => state,
    };

    private bool HasDetectedSlot => Slot.Length > 0 && !string.Equals(Slot, "--", StringComparison.Ordinal);

    private static bool IsReadyState(string state)
        => string.Equals(state, "device", StringComparison.OrdinalIgnoreCase) ||
           string.Equals(state, "devices", StringComparison.OrdinalIgnoreCase) ||
           string.Equals(state, "fastboot", StringComparison.OrdinalIgnoreCase);

    private bool HasModelName => !string.IsNullOrWhiteSpace(Model) && !string.Equals(Model, "--", StringComparison.Ordinal);

    /// <summary>
    /// Device list entry title: the primary endpoint's model when known, otherwise the USB topology device name
    /// for an Amlogic endpoint (for example <c>GX-CHIP</c>), otherwise its display serial. It stays fixed to the
    /// physical device while the detail pane switches between its connections.
    /// <para>设备列表条目标题：主导端点已知型号时显示型号，Amlogic 端点其次显示 USB 拓扑设备名（例如
    /// <c>GX-CHIP</c>），否则显示序列号；详情面板切换连接时保持物理设备身份不变。</para>
    /// </summary>
    public string ListTitle => HasPrimaryModelName ? PrimaryModel
        : ListUsesUsbDeviceName ? UsbDeviceName
        : PrimarySerialDisplay;

    private bool ListUsesUsbDeviceName => PrimaryIsAmlogic && UsbDeviceName.Length > 0;

    private bool PrimaryIsAmlogic => PrimaryDevice.Protocol == DeviceProtocolKind.Amlogic;

    /// <summary>
    /// Device list entry subtitle: the primary endpoint serial plus state while the model is the title,
    /// otherwise only the state so the serial is not repeated.
    /// <para>设备列表条目副标题：标题为主导端点型号时显示其序列号与状态，否则只显示状态以避免重复序列号。</para>
    /// </summary>
    public string ListSubtitle => !HasPrimaryModelName ? PrimaryDevice.State
        : string.IsNullOrEmpty(PrimaryDevice.State) ? PrimarySerialDisplay : $"{PrimarySerialDisplay} · {PrimaryDevice.State}";

    private DetectedDevice PrimaryDevice => Connections[0];

    private bool IsPrimarySelected => ReferenceEquals(Device, PrimaryDevice);

    private string PrimarySerialDisplay => AdbTargetInfo.IsMdnsInstanceName(PrimaryDevice.Serial)
        ? PrimaryDevice.Serial
        : PrimaryDevice.Serial.ToUpperInvariant();

    private string PrimaryModel => IsPrimarySelected
        ? Model
        : _systemDetailsByEndpoint.TryGetValue(PrimaryDevice.Key, out var details)
            ? details.Model
            : FtdiFallbackModel(PrimaryDevice);

    private bool HasPrimaryModelName => !string.IsNullOrWhiteSpace(PrimaryModel) &&
        !string.Equals(PrimaryModel, "--", StringComparison.Ordinal);

    private BadgeDetails PrimaryBadgeDetails => IsPrimarySelected
        ? new BadgeDetails(SunxiMode, UnisocStage, AmlogicStage, AmlogicUsbMode)
        : _badgeDetailsByEndpoint.TryGetValue(PrimaryDevice.Key, out var badges)
            ? badges
            : BadgeDetails.Empty;

    /// <summary>Protocol badge text of the left device row, fixed to the primary endpoint.
    /// <para>左侧设备行显示的协议徽章文本，固定取自主导端点。</para>
    /// </summary>
    public string ListMode => PrimaryDevice.Protocol switch
    {
        DeviceProtocolKind.Adb when !PrimaryDevice.UsesServer => "Android",
        DeviceProtocolKind.Hdc when !PrimaryDevice.UsesServer => "HarmonyOS",
        _ => PrimaryDevice.ProtocolLabel
    };

    /// <summary>Whether the primary endpoint exposes system information (ADB or HDC).
    /// <para>主导端点是否提供系统信息（ADB 或 HDC）。</para>
    /// </summary>
    public bool ListHasSystemInfo => PrimaryDevice.Protocol is DeviceProtocolKind.Adb or DeviceProtocolKind.Hdc;

    /// <summary>Show the standard protocol badge in the list.<para>在列表显示通用协议徽章。</para></summary>
    public bool ListShowsModeBadge => ListHasSystemInfo || ListIsWindowsPhone ||
        PrimaryDevice.Protocol is DeviceProtocolKind.Hisi or DeviceProtocolKind.HisiUpdate;

    /// <summary>Show the selected connection’s protocol badge.<para>显示所选连接的通用协议徽章。</para></summary>
    public bool ShowsModeBadge => HasSystemInfo || IsWindowsPhone ||
        Device.Protocol is DeviceProtocolKind.Hisi or DeviceProtocolKind.HisiUpdate;

    /// <summary>Whether the primary endpoint is a Windows Phone (Nokia Lumia) phone in normal mode.
    /// <para>主导端点是否为正常模式下的 Windows Phone（诺基亚 Lumia）手机。</para>
    /// </summary>
    public bool ListIsWindowsPhone => PrimaryDevice.Protocol == DeviceProtocolKind.WindowsPhone;

    /// <summary>Whether the primary endpoint is a Fastboot device.
    /// <para>主导端点是否为 Fastboot 设备。</para>
    /// </summary>
    public bool ListIsFastboot => PrimaryDevice.Protocol == DeviceProtocolKind.Fastboot;

    /// <summary>Fastboot badge text of the left device row.
    /// <para>左侧设备行显示的 Fastboot 徽章文本。</para>
    /// </summary>
    public string ListFastbootBadge => FastbootBadgeFor(PrimaryDevice);

    /// <summary>Whether the primary endpoint is an EDL device.
    /// <para>主导端点是否为 EDL 设备。</para>
    /// </summary>
    public bool ListIsEdl => PrimaryDevice.Protocol == DeviceProtocolKind.Edl;

    /// <summary>EDL badge text of the left device row.
    /// <para>左侧设备行显示的 EDL 徽章文本。</para>
    /// </summary>
    public string ListEdlBadge => HasEdlProtocolFor(PrimaryDevice)
        ? $"Qualcomm · {DescribeEdlProtocol(PrimaryDevice.EdlProtocol)}"
        : "Qualcomm";

    /// <summary>Whether the primary endpoint is an RKDL device.
    /// <para>主导端点是否为瑞芯微 RKDL 设备。</para>
    /// </summary>
    public bool ListIsRkdl => PrimaryDevice.Protocol == DeviceProtocolKind.Rkdl;

    /// <summary>Rockchip badge text of the left device row.
    /// <para>左侧设备行显示的瑞芯微徽章文本。</para>
    /// </summary>
    public string ListRkdlBadge => RkdlBadgeFor(PrimaryDevice);

    /// <summary>Whether any connection of this physical device is a DIAG diagnostic port.
    /// <para>本物理设备的任一端点是否为 DIAG 诊断端口。</para>
    /// </summary>
    public bool ListHasDiagnosticConnection => PrimaryDevice.Protocol == DeviceProtocolKind.Diagnostic ||
        Connections.Any(static connection => connection.Protocol == DeviceProtocolKind.Diagnostic);

    /// <summary>Diagnostic badge text of the left device row.
    /// <para>左侧设备行显示的诊断徽章文本。</para>
    /// </summary>
    public string ListDiagnosticBadge => "Qualcomm · Diag";

    /// <summary>Whether the primary endpoint is an Allwinner FEL or FES target.
    /// <para>主导端点是否为全志 FEL 或 FES 设备。</para>
    /// </summary>
    public bool ListIsSunxi => PrimaryDevice.Protocol == DeviceProtocolKind.Sunxi;

    /// <summary>Allwinner badge text of the left device row.
    /// <para>左侧设备行显示的全志徽章文本。</para>
    /// </summary>
    public string ListSunxiBadge => ListIsSunxi && PrimaryBadgeDetails.SunxiMode.Length > 0
        ? $"Sunxi · {PrimaryBadgeDetails.SunxiMode}"
        : "Sunxi";

    /// <summary>Whether the primary endpoint is an Amlogic USB Burning Tool target.
    /// <para>主导端点是否为晶晨 Amlogic USB 烧录工具目标。</para>
    /// </summary>
    public bool ListIsAmlogic => PrimaryDevice.Protocol == DeviceProtocolKind.Amlogic;

    /// <summary>Amlogic badge text of the left device row.
    /// <para>左侧设备行显示的晶晨徽章文本。</para>
    /// </summary>
    public string ListAmlogicBadge
    {
        get
        {
            if (!ListIsAmlogic)
            {
                return "Amlogic";
            }

            List<string> parts = ["Amlogic"];
            var badges = PrimaryBadgeDetails;
            if (badges.AmlogicUsbMode.Length > 0)
            {
                parts.Add(badges.AmlogicUsbMode);
            }

            var stage = badges.AmlogicStage.Length > 0
                ? badges.AmlogicStage
                : DescribeAmlogicState(PrimaryDevice.State);
            if (stage.Length > 0)
            {
                parts.Add(stage);
            }

            return string.Join(" · ", parts);
        }
    }

    /// <summary>Whether the primary endpoint is a MediaTek target.
    /// <para>主导端点是否为联发科 MTK 目标。</para>
    /// </summary>
    public bool ListIsMtk => PrimaryDevice.Protocol == DeviceProtocolKind.Mtk;

    /// <summary>MediaTek badge text of the left device row.
    /// <para>左侧设备行显示的 MediaTek 徽章文本。</para>
    /// </summary>
    public string ListMtkBadge => MtkStageBadge(PrimaryDevice.State);

    /// <summary>Transport label of the left device row, fixed to the primary endpoint.
    /// <para>左侧设备行显示的传输标签，固定取自主导端点。</para>
    /// </summary>
    public string ListTransport => PrimaryDevice.Transport switch
    {
        DeviceTransportKind.Tcp or DeviceTransportKind.Udp => "Network",
        DeviceTransportKind.Serial => "Serial",
        DeviceTransportKind.Usb when PrimaryDevice.Protocol is DeviceProtocolKind.Hisi or DeviceProtocolKind.HisiUpdate or DeviceProtocolKind.Mtk &&
            PrimaryDevice.BoundSerialPort is { Length: > 0 } port =>
            $"{Services.LanguageService.Instance.GetString("Device_TransportSerial")} ({port})",
        DeviceTransportKind.Usb when IsPrimarySelected && EdlSerialPort.Length > 0 =>
            $"{Services.LanguageService.Instance.GetString("Device_TransportSerial")} ({EdlSerialPort})",
        DeviceTransportKind.Usb => "USB",
        _ => "Unknown",
    };

    /// <summary>
    /// Identity shown when a destructive action must name its exact target: the display name plus the
    /// hardware serial, because the concise display name alone cannot tell two identical models apart.
    /// <para>危险操作确认时必须点名的精确目标标识：显示名称加硬件序列号，因为精简后的显示名称无法区分
    /// 两台同型号设备。</para>
    /// </summary>
    public string ConfirmationIdentity => $"{DisplayName} · {SerialDisplay}";

    /// <summary>
    /// Link/port info; a TCP or UDP endpoint reports the dialable network alias when the server resolved
    /// one, a USB endpoint reports the device path its backend recorded at discovery, and a selected
    /// endpoint without a link class falls back to a sibling endpoint of the same physical device.
    /// <para>链接端口/地址信息；TCP 或 UDP 端点优先显示 server 解析出的可拨号网络别名，
    /// USB 端点显示发现时后端记录的设备路径，所选端点没有链路类别时回退到同一物理设备的其他端点。</para>
    /// </summary>
    public string LinkPort => LinkSource.Transport switch
    {
        DeviceTransportKind.Tcp or DeviceTransportKind.Udp => LinkSource.NetworkAlias ?? LinkSource.Serial,
        DeviceTransportKind.Serial => LinkSource.Key,
        DeviceTransportKind.Usb when LinkSource.Protocol is DeviceProtocolKind.Hisi or DeviceProtocolKind.HisiUpdate or DeviceProtocolKind.Mtk &&
            LinkSource.BoundSerialPort is { Length: > 0 } port => port,
        DeviceTransportKind.Usb when ReferenceEquals(LinkSource, Device) && EdlSerialPort.Length > 0 => EdlSerialPort,
        DeviceTransportKind.Usb when LinkSource.IsQualcommComposite => LinkSource.BoundSerialPort ?? UsbDevicePath(),
        DeviceTransportKind.Usb => AppendDiagPath(UsbDevicePath()),
        _ => "Unknown",
    };

    /// <summary>
    /// Appends the diagnostic port path to a USB device path so the physical link line reports both
    /// interfaces one physical device exposes; an absent diagnostic port leaves the path untouched.
    /// <para>在 USB 设备路径后追加诊断端口路径，使物理链路一行同时报告同一物理设备暴露的两个接口；
    /// 没有诊断端口时路径保持不变。</para>
    /// </summary>
    /// <param name="usbPath">The device path already resolved for the selected link.
    /// <para>已为所选链路解析出的设备路径。</para></param>
    /// <returns>The combined path, or <paramref name="usbPath"/> when no diagnostic port exists.
    /// <para>合并后的路径；没有诊断端口时为 <paramref name="usbPath"/>。</para></returns>
    private string AppendDiagPath(string usbPath)
    {
        var diag = DiagPortPath;
        if (diag.Length == 0 || string.Equals(diag, usbPath, StringComparison.OrdinalIgnoreCase))
        {
            return usbPath;
        }

        return $"{usbPath} · Diag: {diag}";
    }

    /// <summary>
    /// Device path the backend recorded for this physical device: the selected endpoint's own path first,
    /// then any sibling USB endpoint of the same device, and the transport label when no endpoint
    /// published one.
    /// <para>后端为该物理设备记录的设备路径：优先所选端点自身的路径，其次同一设备的其他 USB 端点；
    /// 没有任何端点发布路径时回退到传输标签。</para>
    /// </summary>
    /// <returns>The recorded device path, or <c>USB</c> when discovery published none.
    /// <para>已记录的设备路径；发现阶段未发布路径时为 <c>USB</c>。</para></returns>
    private string UsbDevicePath()
    {
        var path = LinkSource.UsbInfo?.DevicePath ?? LinkSource.Endpoint?.Usb?.Path;
        if (!string.IsNullOrWhiteSpace(path))
        {
            return path;
        }

        if (LinkSource.IsQualcommComposite)
        {
            return "USB";
        }

        foreach (var connection in Connections)
        {
            path = connection.Endpoint?.Usb?.Path;
            if (!string.IsNullOrWhiteSpace(path))
            {
                return path;
            }
        }

        return "USB";
    }

    private DetectedDevice LinkSource => Device.Transport != DeviceTransportKind.Unknown
        ? Device
        : Connections.FirstOrDefault(connection => connection.Transport != DeviceTransportKind.Unknown) ?? Device;

    /// <summary>
    /// Vendor/product USB ID.
    /// <para>厂商/产品 USB ID（十六进制 VID:PID）。</para>
    /// </summary>
    public string UsbIds => Device.VendorId == 0
        ? string.Empty
        : $"{Device.VendorId:X04}:{Device.ProductId:X04}";

    private const string UnavailableValue = "—";

    private const byte KirinInterfaceClass = 0xff;

    private const byte KirinInterfaceSubClass = 0x13;

    private const byte KirinUpdateInterfaceProtocol = 0x23;

    /// <summary>Whether the selected endpoint is the Kirin VCOM download endpoint.
    /// <para>所选端点是否为麒麟 VCOM 下载端点。</para></summary>
    public bool IsHisi => Device.Protocol == DeviceProtocolKind.Hisi;

    /// <summary>Whether the selected endpoint is the Kirin USB Update download endpoint.
    /// <para>所选端点是否为麒麟 USB Update 下载端点。</para></summary>
    public bool IsHisiUpdate => Device.Protocol == DeviceProtocolKind.HisiUpdate;

    /// <summary>Whether the selected endpoint is one of the two Kirin download modes.
    /// <para>所选端点是否为麒麟下载模式（VCOM 或 USB Update）。</para></summary>
    public bool IsKirin => IsHisi || IsHisiUpdate;

    /// <summary>Kirin download mode label, reusing the endpoint protocol label.
    /// <para>麒麟下载模式标签，复用端点协议标签。</para></summary>
    public string KirinMode => Device.ProtocolLabel;

    /// <summary>USB vendor/product id of the selected Kirin endpoint, or the unavailable marker.
    /// <para>所选麒麟端点的 USB 厂商/产品 ID；不可用时显示不可用标记。</para></summary>
    public string KirinUsbIds
    {
        get
        {
            var info = Device.UsbInfo;
            var vendor = Device.VendorId != 0 ? Device.VendorId : info?.VendorId ?? 0;
            var product = Device.ProductId != 0 ? Device.ProductId : info?.ProductId ?? 0;
            return vendor == 0 ? UnavailableValue : $"{vendor:X04}:{product:X04}";
        }
    }

    /// <summary>USB interface triple of a Kirin USB Update endpoint, read from the discovered descriptors without
    /// opening the device; the unavailable marker for VCOM or when unobserved.
    /// <para>麒麟 USB Update 端点的 USB 接口三元组，取自发现阶段的描述符而不打开设备；VCOM 或未观测到时显示不可用标记。</para></summary>
    public string KirinInterface
    {
        get
        {
            if (!IsHisiUpdate)
            {
                return UnavailableValue;
            }

            if (Device.UsbInfo is { } info)
            {
                foreach (var iface in info.Interfaces.Concat(info.EnumeratedInterfaces))
                {
                    if (iface.Class == KirinInterfaceClass && iface.SubClass == KirinInterfaceSubClass &&
                        iface.Protocol == KirinUpdateInterfaceProtocol)
                    {
                        return FormatInterfaceTriple(iface.Class, iface.SubClass, iface.Protocol);
                    }
                }
            }

            var usb = Device.Endpoint?.Usb;
            if (usb is { InterfaceClass: { } interfaceClass, InterfaceSubClass: { } interfaceSubClass, InterfaceProtocol: { } interfaceProtocol })
            {
                return FormatInterfaceTriple(interfaceClass, interfaceSubClass, interfaceProtocol);
            }

            return UnavailableValue;
        }
    }

    /// <summary>Observed transport of a Kirin endpoint (native USB, the serial fallback with its port, or the plain
    /// transport name); it reports only discovered fields and never implies an open path that has not happened.
    /// <para>麒麟端点的已观测传输（USB 原生、带端口的串口回退，或传输原名）；只报告发现得到的字段，不推断尚未发生的打开路径。</para></summary>
    public string KirinTransport
    {
        get
        {
            if (Device.Transport == DeviceTransportKind.Serial)
            {
                var serial = Services.LanguageService.Instance.GetString("Device_KirinTransportSerial");
                return Device.Key.Length > 0 ? $"{serial} ({Device.Key})" : serial;
            }

            if (Device.Transport == DeviceTransportKind.Usb)
            {
                var usb = Services.LanguageService.Instance.GetString("Device_KirinTransportUsb");
                return Device.BoundSerialPort is { Length: > 0 } port ? $"{usb} · {port}" : usb;
            }

            return Device.Transport.ToString();
        }
    }

    private static string FormatInterfaceTriple(byte interfaceClass, byte subClass, byte protocol)
        => $"{interfaceClass:x2}/{subClass:x2}/{protocol:x2}";

    /// <summary>
    /// USB vendor name from the built-in VID table.
    /// <para>USB 厂商名（按 VendorId 查内置表，未知返回空）。</para>
    /// </summary>
    public string VendorName => UsbVendorTable.TryGetVendor(Device.VendorId);

    /// <summary>
    /// Whether the separate vendor row adds information beyond the brand row. When the brand was seeded
    /// from the USB id, both would otherwise show the same name.
    /// <para>单独的厂商行是否比品牌行提供更多说明。品牌取自 USB ID 时两行会重复，此时隐藏厂商行。</para>
    /// </summary>
    public bool HasDistinctVendorName
        => VendorName.Length > 0 && !string.Equals(VendorName, Brand, StringComparison.OrdinalIgnoreCase);

    /// <summary>
    /// Whether the device is in ADB mode.
    /// <para>是否为 ADB 设备。</para>
    /// </summary>
    public bool IsAdb => Device.Protocol == DeviceProtocolKind.Adb;

    /// <summary>Whether a noninteractive root shell was confirmed during the latest ADB scan.
    /// <para>最近一次 ADB 扫描是否已确认非交互 root shell。</para>
    /// </summary>
    public bool HasSu
    {
        get;
        set => SetProperty(ref field, value);
    }

    /// <summary>Whether this is an HDC device.
    /// <para>本设备是否为 HDC 设备。</para>
    /// </summary>
    public bool IsHdc => Device.Protocol == DeviceProtocolKind.Hdc;

    /// <summary>Whether system details are available.
    /// <para>系统详情是否可用。</para>
    /// </summary>
    public bool HasSystemInfo => IsAdb || IsHdc;

    /// <summary>
    /// Whether the device is in Fastboot mode.
    /// <para>是否为 Fastboot 设备。</para>
    /// </summary>
    public bool IsFastboot => Device.Protocol == DeviceProtocolKind.Fastboot;

    /// <summary>
    /// Whether this fastboot device is the SpacemiT K1/K3 gadget (VID 0x361C, PID 0x1001).
    /// <para>该 fastboot 设备是否为 SpacemiT K1/K3 gadget（VID 0x361C、PID 0x1001）。</para>
    /// </summary>
    public bool IsSpacemiTFastboot =>
        IsFastboot && Device.VendorId == SpacemiTConstants.UsbVendorId && Device.ProductId == SpacemiTConstants.UsbProductId;

    private const string RockchipLoaderSerialMarker = "ROCKCHIP";

    /// <summary>
    /// Boot stage reported for a SpacemiT fastboot gadget, <see cref="SpacemiTBootStage.Unknown"/> for every other
    /// endpoint or when only the descriptors were readable.
    /// <para>进迭时空 fastboot gadget 上报的启动阶段；其它端点或只读到描述符时为
    /// <see cref="SpacemiTBootStage.Unknown"/>。</para>
    /// </summary>
    public SpacemiTBootStage FastbootStage => Device.FastbootStage;

    /// <summary>
    /// Fastboot badge text: shows the SoC vendor "SpacemiT" for the K1/K3 gadget instead of the generic mode, and
    /// appends the boot stage once the serial identifies it, so a board sitting in the BootROM download mode reads
    /// as "SpacemiT · FDL" and one already handed over to U-Boot as "SpacemiT · U-Boot". The two stages flash
    /// differently — FDL still needs FSBL and U-Boot staged into RAM — so the badge must not hide them behind one
    /// label.
    /// <para>Fastboot 徽章文本：K1/K3 gadget 显示 SoC 厂商 "SpacemiT" 而不是通用模式名，并在序列号能确定阶段时
    /// 追加启动阶段，因此处于 BootROM 下载模式的板卡显示 "SpacemiT · FDL"，已移交给 U-Boot 的显示
    /// "SpacemiT · U-Boot"。两个阶段的烧录方式不同——FDL 仍需把 FSBL 与 U-Boot 暂存进内存——所以徽章不能用一个
    /// 标签把两者混为一谈。</para>
    /// </summary>
    public string FastbootBadge => FastbootBadgeFor(Device);

    private static string FastbootBadgeFor(DetectedDevice device) => device.Protocol != DeviceProtocolKind.Fastboot ? "Fastboot"
        : !IsSpacemiTFastbootDevice(device) ? "Fastboot"
        : device.FastbootStage switch
        {
            SpacemiTBootStage.BromFdl => "SpacemiT · FDL",
            SpacemiTBootStage.Uboot => "SpacemiT · U-Boot",
            _ => "SpacemiT"
        };

    private static bool IsSpacemiTFastbootDevice(DetectedDevice device) =>
        device.Protocol == DeviceProtocolKind.Fastboot &&
        device.VendorId == SpacemiTConstants.UsbVendorId &&
        device.ProductId == SpacemiTConstants.UsbProductId;

    /// <summary>
    /// Rockchip badge text: appends the USB stage from the device state, so a freshly scanned boot ROM reads as
    /// "RKDL · MaskROM" and the boot-download replacement as "RKDL · USBPlug"; an unreadable stage keeps "RKDL".
    /// The vendor rewrites the reported serial to <c>ROCKCHIP</c> on the stage switch, so that marker also proves
    /// the USBPlug stage when the descriptor evidence is missing.
    /// <para>瑞芯微徽章文本：在 RKDL 后追加设备状态给出的 USB 阶段，新扫描的 Boot ROM 显示
    /// "RKDL · MaskROM"，引导下载后的设备显示 "RKDL · USBPlug"；阶段不可读时保持 "RKDL"。阶段切换会把
    /// 上报序列号改写为 <c>ROCKCHIP</c>，因此描述符证据缺失时该标记同样证明 USBPlug 阶段。</para>
    /// </summary>
    public string RkdlBadge
    {
        get
        {
            if (!IsRkdl)
            {
                return "RKDL";
            }

            if (string.Equals(State, "maskrom", StringComparison.OrdinalIgnoreCase))
            {
                return "RKDL · MaskROM";
            }

            if (string.Equals(State, "usbplug", StringComparison.OrdinalIgnoreCase) ||
                string.Equals(Device.Serial?.Trim(), RockchipLoaderSerialMarker, StringComparison.OrdinalIgnoreCase))
            {
                return "RKDL · USBPlug";
            }

            return string.Equals(State, "bootrom", StringComparison.OrdinalIgnoreCase) ? "RKDL · BootROM" : "RKDL";
        }
    }

    private static string RkdlBadgeFor(DetectedDevice device)
    {
        if (device.Protocol != DeviceProtocolKind.Rkdl)
        {
            return "RKDL";
        }

        if (string.Equals(device.State, "maskrom", StringComparison.OrdinalIgnoreCase))
        {
            return "RKDL · MaskROM";
        }

        if (string.Equals(device.State, "usbplug", StringComparison.OrdinalIgnoreCase) ||
            string.Equals(device.Serial?.Trim(), RockchipLoaderSerialMarker, StringComparison.OrdinalIgnoreCase))
        {
            return "RKDL · USBPlug";
        }

        return string.Equals(device.State, "bootrom", StringComparison.OrdinalIgnoreCase) ? "RKDL · BootROM" : "RKDL";
    }

    /// <summary>
    /// Whether the Rockchip stage label and the badge can change after enrichment, so the device entry
    /// republishes them when the stage text is refreshed.
    /// <para>瑞芯微阶段标签与徽章是否会在信息丰富后变化；阶段文本刷新时设备条目据此重新发布它们。</para>
    /// </summary>
    private void NotifyRkdlStageChanged()
    {
        OnPropertyChanged(nameof(StateLabel));
        OnPropertyChanged(nameof(RkdlBadge));
    }

    /// <summary>
    /// Whether the fastboot device is currently running in user-space fastboot (fastbootd).
    /// <para>该 Fastboot 设备当前是否处于用户空间 fastboot（fastbootd）。</para>
    /// </summary>
    public bool IsFastbootd =>
        IsFastboot &&
        (string.Equals(IsUserspace, "fastbootd", StringComparison.OrdinalIgnoreCase) ||
         string.Equals(IsUserspace, "yes", StringComparison.OrdinalIgnoreCase) ||
         string.Equals(State, "fastbootd", StringComparison.OrdinalIgnoreCase));

    /// <summary>Whether ADB, Fastboot or a verified EDL Firehose session can enter fastbootd.
    /// <para>当前 ADB、Fastboot 或已确认的 EDL Firehose 会话是否可进入 fastbootd。</para></summary>
    public bool SupportsFastbootd => IsAdb || IsFastboot || IsEdlFirehose;

    /// <summary>Whether this endpoint has entered Firehose. <para>此端点是否已进入 Firehose。</para></summary>
    public bool IsEdlFirehose => IsEdl && EdlProtocol == EdlProtocolState.Firehose;

    /// <summary>Whether the endpoint supports the Recovery reboot target.
    /// <para>当前端点是否支持重启到 Recovery。</para></summary>
    public bool SupportsRecovery => IsAdb || IsFastboot || IsHdc || IsEdlFirehose;

    /// <summary>Whether the endpoint supports the EDL reboot target; HDC is excluded because its reboot command has no EDL mode.
    /// <para>当前端点是否支持重启到 EDL；HDC 的重启命令没有 EDL 模式，因此不计入。</para></summary>
    public bool SupportsEdlReboot => IsAdb || IsFastboot || IsEdlFirehose;

    internal bool SupportsReboot(string? mode) => mode switch
    {
        "system" => true,
        "bootloader" => IsAdb || IsFastboot || IsHdc,
        "fastbootd" => SupportsFastbootd,
        "recovery" => SupportsRecovery,
        "edl" => SupportsEdlReboot,
        "poweroff" => IsEdlFirehose,
        _ => false
    };

    /// <summary>
    /// Whether the device is in EDL mode.
    /// <para>是否为 EDL 设备。</para>
    /// </summary>
    public bool IsEdl => Device.Protocol == DeviceProtocolKind.Edl;

    /// <summary>The latest verified EDL wire protocol.
    /// <para>最近一次验证通过的 EDL 线协议。</para>
    /// </summary>
    public EdlProtocolState EdlProtocol
    {
        get => Device.EdlProtocol;
        set
        {
            if (Device.EdlProtocol != value)
            {
                Device.EdlProtocol = value;
                OnPropertyChanged();
                OnPropertyChanged(nameof(HasEdlProtocol));
                OnPropertyChanged(nameof(IsEdlFirehose));
                OnPropertyChanged(nameof(SupportsRecovery));
                OnPropertyChanged(nameof(SupportsEdlReboot));
                OnPropertyChanged(nameof(SupportsFastbootd));
                OnPropertyChanged(nameof(EdlBadge));
                OnPropertyChanged(nameof(ListEdlBadge));
            }
        }
    }

    /// <summary>Whether Sahara or Firehose has been verified for this endpoint.
    /// <para>该端点是否已验证 Sahara 或 Firehose。</para>
    /// </summary>
    public bool HasEdlProtocol => HasEdlProtocolFor(Device);

    private static bool HasEdlProtocolFor(DetectedDevice device) =>
        device.Protocol == DeviceProtocolKind.Edl && device.EdlProtocol != EdlProtocolState.Unknown;

    /// <summary>
    /// EDL badge text: appends the Sahara/Firehose mode after Qualcomm once verified, using the readable
    /// protocol name rather than the enum member name.
    /// <para>EDL 徽章文本：已校验协议时在 Qualcomm 后追加 Sahara/Firehose 模式，使用可读的协议名而非枚举成员名称。</para>
    /// </summary>
    public string EdlBadge => HasEdlProtocol ? $"Qualcomm · {DescribeEdlProtocol(EdlProtocol)}" : "Qualcomm";

    /// <summary>
    /// Maps a verified EDL wire protocol to the readable name shown in the badge.
    /// <para>把已验证的 EDL 线协议映射为徽章中显示的可读名称。</para>
    /// </summary>
    /// <param name="state">Verified wire protocol state.<para>已验证的线协议状态。</para></param>
    /// <returns>Readable protocol name; <c>Unknown</c> maps to plain <c>Qualcomm</c>.<para>可读协议名；<c>Unknown</c> 映射为纯 <c>Qualcomm</c>。</para></returns>
    private static string DescribeEdlProtocol(EdlProtocolState state) => state switch
    {
        EdlProtocolState.Sahara => "Sahara",
        EdlProtocolState.SaharaMemoryDebug => "Sahara · memory debug",
        EdlProtocolState.Firehose => "Firehose",
        EdlProtocolState.Streaming => "Streaming DLOAD",
        _ => "EDL"
    };

    /// <summary>
    /// The Sahara HELLO-reported protocol version; empty until collected.
    /// <para>Sahara HELLO 上报的协议版本，未采集时为空。</para>
    /// </summary>
    public string EdlSaharaVersion { get; private set => SetProperty(ref field, value); } = string.Empty;

    /// <summary>
    /// The Sahara HELLO-reported maximum command length (max_cmd_len); empty until collected.
    /// <para>Sahara HELLO 上报的最大命令长度（max_cmd_len），未采集时为空。</para>
    /// </summary>
    public string EdlMaxCommandLength { get; private set => SetProperty(ref field, value); } = string.Empty;

    /// <summary>
    /// The programmer version reported by Firehose configure; empty until collected.
    /// <para>Firehose configure 上报的编程器版本，未采集时为空。</para>
    /// </summary>
    public string EdlFirehoseVersion { get; private set => SetProperty(ref field, value); } = string.Empty;

    /// <summary>
    /// The Firehose programmer file name; empty until collected.
    /// <para>Firehose 编程器文件名，未采集时为空。</para>
    /// </summary>
    public string EdlProgrammer { get; private set => SetProperty(ref field, value); } = string.Empty;

    /// <summary>
    /// The storage type (getstorageinfo first, then configure); empty until collected.
    /// <para>存储类型（优先 getstorageinfo，其次 configure），未采集时为空。</para>
    /// </summary>
    public string EdlStorageType { get; private set => SetProperty(ref field, value); } = string.Empty;

    /// <summary>
    /// The storage serial number; empty until collected.
    /// <para>存储序列号，未采集时为空。</para>
    /// </summary>
    public string EdlStorageSerial { get; private set => SetProperty(ref field, value); } = string.Empty;

    /// <summary>
    /// The storage firmware version; empty until collected.
    /// <para>存储固件版本，未采集时为空。</para>
    /// </summary>
    public string EdlStorageFirmware { get; private set => SetProperty(ref field, value); } = string.Empty;

    /// <summary>
    /// The storage manufacturer identifier; empty until collected.
    /// <para>存储厂商标识，未采集时为空。</para>
    /// </summary>
    public string EdlStorageManufacturer { get; private set => SetProperty(ref field, value); } = string.Empty;

    /// <summary>
    /// The storage page size in bytes; empty until collected.
    /// <para>存储页大小（字节），未采集时为空。</para>
    /// </summary>
    public string EdlPageSize { get; private set => SetProperty(ref field, value); } = string.Empty;

    /// <summary>
    /// The storage block size in bytes; empty until collected.
    /// <para>存储块大小（字节），未采集时为空。</para>
    /// </summary>
    public string EdlSectorSize { get; private set => SetProperty(ref field, value); } = string.Empty;

    /// <summary>
    /// The total storage capacity (binary GiB plus raw bytes); empty until collected.
    /// <para>存储总容量（二进制 GiB 及原始字节数），未采集时为空。</para>
    /// </summary>
    public string EdlCapacity { get; private set => SetProperty(ref field, value); } = string.Empty;

    /// <summary>
    /// The Firehose-negotiated maximum payload in bytes; empty until collected.
    /// <para>Firehose 协商的最大载荷（字节），未采集时为空。</para>
    /// </summary>
    public string EdlMaxPayload { get; private set => SetProperty(ref field, value); } = string.Empty;

    /// <summary>
    /// Records the read-only EDL details collected alongside the probe; null means nothing was
    /// collected this time and existing values are kept.
    /// <para>将探测附加采集到的只读 EDL 详情写入模型；null 表示本次未采集到，保留原值。</para>
    /// </summary>
    /// <param name="details">The collected snapshot, or null. <para>采集到的快照，或 null。</para></param>
    internal void SetEdlDetails(EdlDetailsSnapshot? details)
    {
        if (details is null)
        {
            return;
        }
        var culture = System.Globalization.CultureInfo.InvariantCulture;
        var serialPort = details.SerialPortName ?? string.Empty;
        if (EdlSerialPort != serialPort)
        {
            EdlSerialPort = serialPort;
            OnPropertyChanged(nameof(Transport));
            OnPropertyChanged(nameof(LinkPort));
        }
        if (details.Sahara is { } sahara)
        {
            EdlSaharaVersion = sahara.ProtocolVersion.ToString(culture);
            EdlMaxCommandLength = sahara.MaxCommandLength.ToString(culture);
        }
        if (details.Capabilities is { } capabilities)
        {
            EdlFirehoseVersion = capabilities.FirehoseVersion ?? string.Empty;
            EdlProgrammer = capabilities.ProgrammerFileName ?? string.Empty;
            if (capabilities.MaxPayloadSizeToTargetInBytes is { } payload)
            {
                EdlMaxPayload = payload.ToString("N0", culture);
            }
        }
        if (details.Storage is { } storage)
        {
            EdlStorageType = storage.StorageType ?? storage.MemType ?? string.Empty;
            EdlStorageSerial = storage.SerialNumber ?? string.Empty;
            EdlStorageFirmware = storage.FirmwareVersion ?? string.Empty;
            EdlStorageManufacturer = storage.ManufacturerId ?? string.Empty;
            if (storage.PageSize is { } pageSize)
            {
                EdlPageSize = pageSize.ToString("N0", culture);
            }
        }
        if (details.Geometry is { } geometry)
        {
            EdlSectorSize = geometry.SectorSize.ToString("N0", culture);
            var capacity = geometry.CapacityBytes;
            EdlCapacity = string.Create(culture, $"{capacity / (1024.0 * 1024 * 1024):0.#} GiB ({capacity:N0} bytes)");
        }
        if (EdlStorageType.Length == 0 && details.Capabilities is not null)
        {
            EdlStorageType = details.Capabilities.StorageType.ToString();
        }
    }

    /// <summary>
    /// Whether the device is in RKDL mode.
    /// <para>是否为 RKDL 设备。</para>
    /// </summary>
    public bool IsRkdl => Device.Protocol == DeviceProtocolKind.Rkdl;

    /// <summary>
    /// Whether the device is a Qualcomm (or modem-vendor) DIAG baseband diagnostic port.
    /// <para>是否为高通（或基带厂商）DIAG 基带诊断端口。</para>
    /// </summary>
    public bool IsDiagnostic => Device.Protocol == DeviceProtocolKind.Diagnostic;

    /// <summary>
    /// Diagnostic badge text. A single physical device can expose a DIAG interface beside its ADB interface,
    /// so this badge is driven by the presence of a <see cref="DeviceProtocolKind.Diagnostic"/> connection
    /// anywhere in <see cref="Connections"/>, not by the selected endpoint alone.
    /// <para>诊断徽章文本。同一物理设备可能在其 ADB 接口之外另外暴露 DIAG 接口，因此该徽章由
    /// <see cref="Connections"/> 中是否存在 <see cref="DeviceProtocolKind.Diagnostic"/> 连接决定，而不只看所选端点。</para>
    /// </summary>
    public string DiagnosticBadge => "Qualcomm · Diag";

    /// <summary>
    /// Whether any connection of this physical device is a DIAG diagnostic port.
    /// <para>本物理设备的任一端点是否为 DIAG 诊断端口。</para>
    /// </summary>
    public bool HasDiagnosticConnection =>
        Device.Protocol == DeviceProtocolKind.Diagnostic ||
        Connections.Any(static connection => connection.Protocol == DeviceProtocolKind.Diagnostic);

    /// <summary>
    /// Diagnostic port path of this physical device: the selected endpoint's own path when it is the DIAG
    /// port, otherwise the path of the DIAG connection found among the device's other endpoints. Empty when
    /// the device exposes no diagnostic port.
    /// <para>本物理设备的诊断端口路径：所选端点本身是 DIAG 端口时用其自身路径，否则用该设备其它端点中的
    /// DIAG 连接路径。设备没有诊断端口时为空。</para>
    /// </summary>
    public string DiagPortPath
    {
        get
        {
            var diag = IsDiagnostic ? Device : Connections.FirstOrDefault(static endpoint =>
                endpoint.Protocol == DeviceProtocolKind.Diagnostic);
            return diag?.BoundSerialPort ?? diag?.Endpoint?.Usb?.Path ?? diag?.UsbInfo?.DevicePath ?? string.Empty;
        }
    }

    /// <summary>
    /// Transport reported by the discovered DIAG endpoint, independent of the selected endpoint.
    /// <para>发现到的 DIAG 端点报告的传输方式，与当前选中的端点无关。</para>
    /// </summary>
    public string DiagTransport => DiagnosticEndpoint?.Transport switch
    {
        DeviceTransportKind.Usb => "USB",
        DeviceTransportKind.Serial => "Serial",
        DeviceTransportKind.Tcp or DeviceTransportKind.Udp => "Network",
        _ => "Unknown"
    };

    /// <summary>State reported by the discovered DIAG endpoint.<para>发现到的 DIAG 端点报告的状态。</para></summary>
    public string DiagState => DiagnosticEndpoint?.State ?? string.Empty;

    /// <summary>Serial or display identity reported by the DIAG endpoint.<para>DIAG 端点报告的序列号或显示标识。</para></summary>
    public string DiagSerial => DiagnosticEndpoint?.Serial ?? string.Empty;

    /// <summary>VID:PID of the DIAG endpoint when it is a USB endpoint.<para>DIAG USB 端点的 VID:PID。</para></summary>
    public string DiagUsbIds => DiagnosticEndpoint is { VendorId: not 0 } endpoint
        ? $"{endpoint.VendorId:X04}:{endpoint.ProductId:X04}"
        : string.Empty;

    /// <summary>Stable key of the DIAG endpoint.<para>DIAG 端点的稳定键。</para></summary>
    public string DiagEndpointKey => DiagnosticEndpoint?.Key ?? string.Empty;

    /// <summary>
    /// Describes the availability of generic baseband identity data without claiming a vendor-specific query was run.
    /// <para>描述通用基带身份数据的可用性，不虚构已执行厂商专用查询。</para>
    /// </summary>
    public string DiagBasebandSummary => Services.LanguageService.Instance.GetString("Device_DiagBasebandUnavailable");

    /// <summary>
    /// Describes the supported numbered-NV capability; no NV item is read automatically.
    /// <para>描述已支持的编号 NV 能力；不会自动读取任何 NV 条目。</para>
    /// </summary>
    public string DiagNvSummary => Services.LanguageService.Instance.GetString("Device_DiagNvSummary");

    /// <summary>
    /// Describes the supported read-only EFS2 capability; no file is read automatically.
    /// <para>描述已支持的只读 EFS2 能力；不会自动读取任何文件。</para>
    /// </summary>
    public string DiagEfsSummary => Services.LanguageService.Instance.GetString("Device_DiagEfsSummary");

    /// <summary>
    /// Describes the log-frame collection state of the device manager.
    /// <para>描述设备管理器的日志帧采集状态。</para>
    /// </summary>
    public string DiagLogSummary => Services.LanguageService.Instance.GetString("Device_DiagLogSummary");

    /// <summary>Chip platform named by the baseband version directory; the unavailable marker until the DIAG pass
    /// read it.
    /// <para>基带版本目录所命名的芯片平台；DIAG 读取到之前显示暂不可用标记。</para></summary>
    public string DiagChipPlatform => DiagValue(_diag?.ChipPlatform);

    /// <summary>Baseband build string the device reports over DIAG; the unavailable marker until the DIAG pass
    /// read it.
    /// <para>设备经 DIAG 上报的基带构建字符串；DIAG 读取到之前显示暂不可用标记。</para></summary>
    public string DiagModemVersion => DiagValue(_diag?.ModemVersion);

    /// <summary>Baseband build stamp the version response carries; the unavailable marker until the DIAG pass
    /// read it.
    /// <para>版本应答携带的基带构建时间戳；DIAG 读取到之前显示暂不可用标记。</para></summary>
    public string DiagBuildId => DiagValue(_diag?.BuildId);

    /// <summary>IMEI read from the numbered NV item; the unavailable marker when the item is inactive on the
    /// target or the DIAG pass has not read it yet.
    /// <para>从编号 NV 条目读出的 IMEI；条目在目标上未激活或 DIAG 尚未读到时显示暂不可用标记。</para></summary>
    public string DiagImei => DiagValue(_diag?.Imei);

    /// <summary>MEID read from the numbered NV item; the unavailable marker when the item is inactive on the
    /// target or the DIAG pass has not read it yet.
    /// <para>从编号 NV 条目读出的 MEID；条目在目标上未激活或 DIAG 尚未读到时显示暂不可用标记。</para></summary>
    public string DiagMeid => DiagValue(_diag?.Meid);

    /// <summary>Serial identity of the selected DIAG endpoint.
    /// <para>当前选中 DIAG 端点的设备序列号。</para></summary>
    public string DiagDeviceSerial => IsDiagnostic ? DiagValue(DiagSerial) : UnavailableDiagValue;

    /// <summary>NV read capability observed by the DIAG probe; the unavailable marker when the probe reached no
    /// conclusion. <para>DIAG 探测观察到的 NV 读取能力；探测没有得出结论时显示暂不可用标记。</para></summary>
    public string DiagNvStatus => FormatDiagStatus(_diag?.NvReadable, "Device_DiagNvReadable", "Device_DiagNvNotReadable");

    /// <summary>EFS2 accessibility observed by the DIAG probe; the unavailable marker when the probe reached no
    /// conclusion. <para>DIAG 探测观察到的 EFS2 访问能力；探测没有得出结论时显示暂不可用标记。</para></summary>
    public string DiagEfs2Status => FormatDiagStatus(_diag?.Efs2Accessible, "Device_DiagEfsAccessible", "Device_DiagEfsNotAccessible");

    /// <summary>Log stream state owned by the device manager.
    /// <para>设备管理器持有的日志流状态。</para></summary>
    public string DiagLogStatus => Services.LanguageService.Instance.GetString("Device_DiagLogInactive");

    private string UnavailableDiagValue => Services.LanguageService.Instance.GetString("Device_DiagUnavailable");

    private string DiagValue(string? value) => string.IsNullOrEmpty(value) ? UnavailableDiagValue : value;

    private string FormatDiagStatus(bool? status, string trueKey, string falseKey)
        => Services.LanguageService.Instance.GetString(status switch
        {
            true => trueKey,
            false => falseKey,
            _ => "Device_DiagUnavailable",
        });

    /// <summary>Applies the read-only DIAG device information of the selected endpoint.
    /// <para>应用当前选中端点的只读 DIAG 设备信息。</para></summary>
    /// <param name="snapshot">The information read from the endpoint. <para>从端点读到的信息。</para></param>
    internal void ApplyDiagInfo(DiagInfoSnapshot snapshot)
    {
        ArgumentNullException.ThrowIfNull(snapshot);
        _diag = snapshot;
        HasCollectedDetails = true;
        foreach (var property in new[]
        {
            nameof(DiagNvStatus), nameof(DiagEfs2Status), nameof(DiagDeviceSerial), nameof(DiagChipPlatform),
            nameof(DiagModemVersion), nameof(DiagBuildId), nameof(DiagImei), nameof(DiagMeid),
            nameof(DiagLogStatus)
        })
        {
            OnPropertyChanged(property);
        }
    }

    private DetectedDevice? DiagnosticEndpoint => IsDiagnostic
        ? Device
        : Connections.FirstOrDefault(static endpoint => endpoint.Protocol == DeviceProtocolKind.Diagnostic);

    /// <summary>
    /// Whether the device is a MediaTek target.
    /// <para>是否为 MTK 设备。</para>
    /// </summary>
    public bool IsMtk => Device.Protocol == DeviceProtocolKind.Mtk;

    /// <summary>
    /// MediaTek badge text shown for an MTK endpoint.
    /// <para>MTK 端点显示的 MediaTek 徽章文本。</para>
    /// </summary>
    public string MtkBadge => MtkStageBadge(State);

    private static string MtkStageBadge(string state) => MtkStageName(state) is { } name ? $"MediaTek · {name}" : "MediaTek";

    private static string? MtkStageName(string state) => state switch
    {
        "brom" => "BootROM",
        "preloader" => "Preloader",
        "da" => "DA",
        _ => null,
    };

    /// <summary>
    /// Whether this entry belongs to an FTDI bridge whose per-channel behaviour is configurable. Such a
    /// bridge exposes no download protocol, so its card carries the channel configuration instead of a
    /// protocol page.
    /// <para>本条目是否为各通道行为可配置的 FTDI 桥接芯片。这类芯片不提供下载协议，因此其卡片以通道配置取代
    /// 协议页。</para>
    /// </summary>
    public bool IsFtdiBridge
    {
        get
        {
            var usb = Device.Endpoint?.Usb;
            return usb is not null &&
                UotanStudio.Comm.Protocols.Ftdi.FtdiDeviceRecognizer.IsEepromBridge(usb.VendorId, usb.ProductId);
        }
    }

    /// <summary>
    /// The USB identity this card matches an FTDI descriptor against: the first usable serial reported by any
    /// endpoint of this bridge, skipping empty, <c>UNKNOWN</c>, <c>0000</c> and vendor/product fallback text, so a
    /// card never claims another chip's configuration.
    /// <para>本卡片据以匹配 FTDI 描述的 USB 身份：取该桥接设备任一端点上报的首个可用序列号，跳过空值、<c>UNKNOWN</c>、
    /// <c>0000</c> 与厂商/产品回退文本，使卡片绝不认领另一颗芯片的配置。</para>
    /// </summary>
    public string FtdiSerial
    {
        get
        {
            foreach (var connection in Connections)
            {
                if (IsUsableFtdiSerial(connection.Serial))
                {
                    return connection.Serial;
                }
            }

            return string.Empty;
        }
    }

    private static bool IsUsableFtdiSerial(string? serial)
    {
        if (string.IsNullOrWhiteSpace(serial))
        {
            return false;
        }

        if (string.Equals(serial, "UNKNOWN", StringComparison.OrdinalIgnoreCase) ||
            string.Equals(serial, "0000", StringComparison.Ordinal))
        {
            return false;
        }

        return !(serial.Length == 9 && serial[4] == ':' &&
            ushort.TryParse(serial.AsSpan(0, 4), System.Globalization.NumberStyles.HexNumber,
                System.Globalization.CultureInfo.InvariantCulture, out _) &&
            ushort.TryParse(serial.AsSpan(5, 4), System.Globalization.NumberStyles.HexNumber,
                System.Globalization.CultureInfo.InvariantCulture, out _));
    }

    /// <summary>The channel and pin configuration shown on this entry's card, loaded on demand.
    /// <para>本条目卡片上显示的通道与引脚配置，按需载入。</para></summary>
    public UsbTreeEepromViewModel? Eeprom { get; private set; }

    /// <summary>Whether this card already carries a loaded FTDI configuration.
    /// <para>本卡片是否已带有载入的 FTDI 配置。</para></summary>
    public bool HasFtdiConfiguration => Eeprom is not null;

    /// <summary>Whether the EEPROM configuration is currently being read for this card.
    /// <para>本卡片当前是否正在读取 EEPROM 配置。</para></summary>
    public bool IsLoadingFtdiConfiguration
    {
        get;
        private set => SetProperty(ref field, value);
    }

    /// <summary>Whether the last attempt to read this card's EEPROM configuration failed, so the card no
    /// longer stays in the loading state.
    /// <para>本卡片最近一次读取 EEPROM 配置是否失败，使卡片不再停留在载入状态。</para></summary>
    public bool HasFtdiConfigurationFailed
    {
        get;
        private set => SetProperty(ref field, value);
    }

    /// <summary>
    /// Raised when a selected entry first needs its FTDI configuration, so the area is read once rather
    /// than on every selection change.
    /// <para>被选中的条目首次需要其 FTDI 配置时触发，使配置区只读一次，而不是每次选中变化都读取。</para>
    /// </summary>
    public event EventHandler<DeviceInfo>? FtdiConfigurationRequested;

    /// <summary>Attaches the loaded FTDI configuration to this card.
    /// <para>把已载入的 FTDI 配置挂到本卡片。</para></summary>
    /// <param name="eeprom">The loaded editor state. <para>已载入的编辑状态。</para></param>
    public void AttachFtdiConfiguration(UsbTreeEepromViewModel eeprom)
    {
        Eeprom = eeprom;
        IsLoadingFtdiConfiguration = false;
        HasFtdiConfigurationFailed = false;
        OnPropertyChanged(nameof(Eeprom));
        OnPropertyChanged(nameof(HasFtdiConfiguration));

        if (!IsFtdiBridge || !eeprom.HasImage)
        {
            return;
        }

        Brand = FtdiBrandName;
        if (eeprom.ChipName.Length > 0)
        {
            Model = eeprom.ChipName;
        }
    }

    /// <summary>
    /// Asks for the configuration to be loaded when this entry is selected. It is idempotent: an entry
    /// that already has one keeps it, a load already in flight is not started twice, and a card with no
    /// loader immediately records the failure instead of staying in the loading state.
    /// <para>本条目被选中时请求载入配置。该请求是幂等的：已有配置的条目保持原样，进行中的载入不会重复启动，
    /// 没有加载器的卡片会立即记录失败而不是停留在载入状态。</para>
    /// </summary>
    public void EnsureFtdiConfiguration()
    {
        if (!IsFtdiBridge || Eeprom is not null || IsLoadingFtdiConfiguration)
        {
            return;
        }

        if (FtdiConfigurationRequested is not { } handler)
        {
            MarkFtdiConfigurationFailed();
            return;
        }

        HasFtdiConfigurationFailed = false;
        IsLoadingFtdiConfiguration = true;
        handler(this, this);
    }

    /// <summary>Clears the loading state and reports that this card's configuration could not be read.
    /// <para>清除载入状态，并报告本卡片的配置无法读取。</para>
    /// </summary>
    internal void MarkFtdiConfigurationFailed()
    {
        IsLoadingFtdiConfiguration = false;
        HasFtdiConfigurationFailed = Eeprom is null;
    }

    /// <summary>
    /// Whether the device is an Allwinner FEL or FES target.
    /// <para>是否为全志 FEL 或 FES 设备。</para>
    /// </summary>
    public bool IsSunxi => Device.Protocol == DeviceProtocolKind.Sunxi;

    /// <summary>
    /// The mode reported by the identity handshake (<c>FEL</c> or <c>FES</c>); empty until a session connected,
    /// because discovery cannot tell the two modes apart.
    /// <para>身份握手上报的模式（<c>FEL</c> 或 <c>FES</c>）；会话连接之前为空，因为发现阶段无法区分两种模式。</para>
    /// </summary>
    public string SunxiMode
    {
        get;
        set
        {
            if (SetProperty(ref field, value))
            {
                OnPropertyChanged(nameof(SunxiBadge));
                OnPropertyChanged(nameof(ListSunxiBadge));
            }
        }
    } = string.Empty;

    /// <summary>
    /// Allwinner badge text: appends the handshake-reported mode once a session connected.
    /// <para>全志徽章文本：会话连接后追加握手上报的模式。</para>
    /// </summary>
    public string SunxiBadge => IsSunxi && SunxiMode.Length > 0 ? $"Sunxi · {SunxiMode}" : "Sunxi";

    /// <summary>
    /// Whether the identity handshake has already reported the Allwinner mode; a <see langword="false"/>
    /// value keeps the identity query retrying on the next scan.
    /// <para>身份握手是否已上报全志模式；为 <see langword="false"/> 时下次扫描会重试身份查询。</para>
    /// </summary>
    public bool HasSunxiMode => SunxiMode.Length > 0;

    /// <summary>
    /// Records the Allwinner SoC name obtained with the same identity handshake that reports the mode, so
    /// the generic information card can show a model for download-mode endpoints.
    /// <para>记录与模式同一次身份握手读到的全志 SoC 名，使下载模式端点也能在通用信息卡片里显示型号。</para>
    /// </summary>
    internal void SetSunxiIdentity(string chipName)
    {
        if (string.IsNullOrWhiteSpace(chipName))
        {
            return;
        }

        Brand = "全志/Allwinner";
        Model = chipName.Trim();
    }

    /// <summary>
    /// Whether the device is a UNISOC (Spreadtrum) download target.
    /// <para>是否为紫光展锐（Spreadtrum）下载设备。</para>
    /// </summary>
    public bool IsUnisoc => Device.Protocol == DeviceProtocolKind.Unisoc;

    /// <summary>
    /// The loader stage reported by the handshake (<c>BootRom</c>, <c>Fdl1</c> or <c>Fdl2</c>); empty until a
    /// session connected.
    /// <para>握手上报的加载阶段（<c>BootRom</c>、<c>Fdl1</c> 或 <c>Fdl2</c>）；会话连接之前为空。</para>
    /// </summary>
    public string UnisocStage
    {
        get;
        set
        {
            if (SetProperty(ref field, value))
            {
                OnPropertyChanged(nameof(UnisocBadge));
            }
        }
    } = string.Empty;

    /// <summary>
    /// UNISOC badge text: appends the handshake-reported loader stage once a session connected.
    /// <para>紫光展锐徽章文本：会话连接后追加握手上报的加载阶段。</para>
    /// </summary>
    public string UnisocBadge
    {
        get
        {
            if (!IsUnisoc)
            {
                return "Unisoc";
            }

            var parts = new List<string> { "Unisoc" };
            if (UnisocStage.Length > 0)
            {
                parts.Add(UnisocStage);
            }

            if (HasUnisocStage)
            {
                parts.Add(IsUnisocSecureBoot ? "Secure" : "Unsecure");
            }

            return string.Join(" · ", parts);
        }
    }

    /// <summary>
    /// Whether the handshake has already reported the UNISOC loader stage; a <see langword="false"/> value keeps
    /// the identity query retrying on the next scan.
    /// <para>握手是否已上报紫光展锐加载阶段；为 <see langword="false"/> 时下次扫描会重试身份查询。</para>
    /// </summary>
    public bool HasUnisocStage => UnisocStage.Length > 0;

    /// <summary>
    /// Whether the handshake found a protected Boot ROM. A locked Boot ROM answers anything other than the open
    /// <c>SPRD3</c> version string, so this is the secure-boot verdict the device reported.
    /// <para>握手是否发现受保护的 Boot ROM。锁定的 Boot ROM 只回应非开放 <c>SPRD3</c> 版本串，因此这就是设备上报的
    /// 安全启动结论。</para>
    /// </summary>
    public bool IsUnisocSecureBoot
    {
        get;
        private set
        {
            if (SetProperty(ref field, value))
            {
                OnPropertyChanged(nameof(UnisocBadge));
            }
        }
    }

    /// <summary>
    /// Publishes the secure-boot verdict the handshake reported for this endpoint.
    /// <para>发布握手为该端点上报的安全启动结论。</para>
    /// </summary>
    /// <param name="secure">Whether the Boot ROM is protected. <para>Boot ROM 是否受保护。</para></param>
    internal void SetUnisocSecureBoot(bool secure) => IsUnisocSecureBoot = secure;

    /// <summary>
    /// Whether the device is an Amlogic USB Burning Tool endpoint (worldcup burning service or the chip boot ROM).
    /// <para>是否为晶晨 Amlogic USB 烧录工具端点（worldcup 烧录服务或芯片 boot ROM 阶段）。</para>
    /// </summary>
    public bool IsAmlogic => Device.Protocol == DeviceProtocolKind.Amlogic;

    /// <summary>
    /// Boot stage an Amlogic session reported (<c>BootROM</c>, <c>SPL</c> or <c>V2 Burning</c>); empty until a
    /// session connected, because discovery cannot tell the stages apart — they share the vendor id and differ only
    /// in the identity the device answers with.
    /// <para>Amlogic 会话上报的启动阶段（<c>BootROM</c>、<c>SPL</c> 或 <c>V2 Burning</c>）；会话连接之前为空，因为
    /// 发现阶段无法区分这些阶段——它们共用同一厂商 ID，只靠设备应答的身份区分。</para>
    /// </summary>
    public string AmlogicStage
    {
        get;
        set
        {
            if (SetProperty(ref field, value))
            {
                OnPropertyChanged(nameof(HasAmlogicStage));
                OnPropertyChanged(nameof(AmlogicBadge));
                OnPropertyChanged(nameof(ListAmlogicBadge));
                OnPropertyChanged(nameof(StateLabel));
            }
        }
    } = string.Empty;

    /// <summary>
    /// Whether the Amlogic boot stage is known, either from the session handshake or from a discovered state that
    /// names it.
    /// <para>Amlogic 启动阶段是否已知：来自会话握手，或来自明确写出阶段名的发现状态。</para>
    /// </summary>
    public bool HasAmlogicStage => AmlogicStageText.Length > 0;

    /// <summary>
    /// Amlogic badge text: appends the boot stage once known, so a device running the worldcup burning service
    /// reads as <c>Amlogic · WorldCup</c> and one still in the chip boot ROM as <c>Amlogic · BootROM</c>; the two
    /// stages take different entry steps, so the badge must not hide them behind one label.
    /// <para>Amlogic 徽章文本：阶段已知后追加启动阶段，因此运行 worldcup 烧录服务的设备显示
    /// <c>Amlogic · WorldCup</c>，仍在芯片 boot ROM 的显示 <c>Amlogic · BootROM</c>；两个阶段的进入步骤不同，
    /// 徽章不能用一个标签把两者混为一谈。</para>
    /// </summary>
    public string AmlogicBadge
    {
        get
        {
            if (!IsAmlogic)
            {
                return "Amlogic";
            }

            List<string> parts = ["Amlogic"];
            if (AmlogicUsbMode.Length > 0)
            {
                parts.Add(AmlogicUsbMode);
            }

            if (AmlogicStageText is { Length: > 0 } stage)
            {
                parts.Add(stage);
            }

            return string.Join(" · ", parts);
        }
    }

    private string AmlogicStageText => AmlogicStage.Length > 0 ? AmlogicStage : DescribeAmlogicState(State);

    /// <summary>
    /// Maps a discovered Amlogic state token to its display stage. The vendor enumerates two USB identities —
    /// <c>worldcup</c> (product id <c>0xC003</c>) and <c>adnl</c> (<c>0xC004</c>) — and the identity handshake
    /// reports the running stage as <c>bootrom</c>, <c>spl</c> or <c>v2burning</c>; any other token names no stage.
    /// <para>把发现的 Amlogic 状态标记映射为显示阶段。厂商枚举两种 USB 身份——<c>worldcup</c>（产品 ID <c>0xC003</c>）与
    /// <c>adnl</c>（<c>0xC004</c>）——身份握手则上报运行阶段 <c>bootrom</c>、<c>spl</c> 或 <c>v2burning</c>；
    /// 其它标记不命名任何阶段。</para>
    /// </summary>
    /// <param name="state">The discovered link state. <para>发现得到的链路状态。</para></param>
    /// <returns>The display stage, or an empty string when the token names none.
    /// <para>显示阶段；标记未命名任何阶段时为空字符串。</para></returns>
    private static string DescribeAmlogicState(string state) => state.ToLowerInvariant() switch
    {
        "worldcup" => "WorldCup",
        "adnl" => "ADNL",
        "bootrom" or "brom" => "BootROM",
        "spl" => "SPL",
        "v2burning" or "v2_burning" => "V2 Burning",
        _ => string.Empty,
    };

    /// <summary>
    /// Version tuple the identify exchange reported (<c>major-minor-stageMajor-stageMinor</c>); empty until read.
    /// <para>身份交互上报的版本元组（<c>major-minor-stageMajor-stageMinor</c>）；读取之前为空。</para>
    /// </summary>
    public string AmlogicVersion { get; set => SetProperty(ref field, value); } = string.Empty;

    /// <summary>
    /// Chip id the boot-ROM stage reported, or empty when the stage does not expose one; read before the media
    /// channel exists, so it is the only hardware identity a boot-ROM endpoint can offer.
    /// <para>boot ROM 阶段上报的芯片 ID；阶段不提供该信息时为空。它在媒体通道存在之前读取，因此是 boot ROM 端点
    /// 唯一能给出的硬件身份。</para>
    /// </summary>
    public string AmlogicChipId
    {
        get;
        set
        {
            if (SetProperty(ref field, value))
            {
                OnPropertyChanged(nameof(HasAmlogicChipId));
            }
        }
    } = string.Empty;

    /// <summary>Whether the endpoint reported a chip id. <para>端点是否上报了芯片 ID。</para></summary>
    public bool HasAmlogicChipId => AmlogicChipId.Length > 0;

    /// <summary>
    /// USB identity shape the endpoint enumerated as (<c>WorldCup</c> or <c>ADNL</c>); empty until read. The two
    /// shapes answer different vendor protocols, so the row must not merge them into one label.
    /// <para>端点枚举时的 USB 身份形态（<c>WorldCup</c> 或 <c>ADNL</c>）；读取之前为空。两种形态应答不同的厂商协议，
    /// 因此该行不能把它们合并成一个标签。</para>
    /// </summary>
    public string AmlogicUsbMode
    {
        get;
        set
        {
            if (SetProperty(ref field, value))
            {
                OnPropertyChanged(nameof(AmlogicBadge));
                OnPropertyChanged(nameof(ListAmlogicBadge));
            }
        }
    } = string.Empty;

    /// <summary>
    /// Whether the identify answer marked a password-protected chip, which requires
    /// the chip password before writing. <para>身份应答是否标记了受密码保护的芯片——写入时需要芯片密码。</para>
    /// </summary>
    public bool AmlogicRequiresPassword
    {
        get;
        private set => SetProperty(ref field, value);
    }

    /// <summary>
    /// Whether any Amlogic status was read for this endpoint, so the panel can tell "not read yet" from "read and
    /// empty". <para>该端点是否已读取过 Amlogic 状态，使面板能区分「尚未读取」与「读取后为空」。</para>
    /// </summary>
    public bool HasAmlogicStatus => AmlogicVersion.Length > 0 || AmlogicStage.Length > 0;

    /// <summary>
    /// Publishes the status one Amlogic identify exchange reported: the burning stage, the version tuple, the USB
    /// identity shape, the chip id the boot-ROM stage exposes and the password flag, and fixes the brand to
    /// 晶晨/Amlogic so the generic information card names the vendor instead of the USB id table.
    /// <para>发布一次 Amlogic 身份交互上报的状态：烧录阶段、版本元组、USB 身份形态、boot ROM 阶段暴露的芯片 ID 与
    /// 密码标记，并把品牌固定为晶晨/Amlogic，使通用信息卡片直接给出厂商名而不是依赖 USB ID 表。</para>
    /// </summary>
    /// <param name="status">The status the session reported. <para>会话上报的状态。</para></param>
    internal void SetAmlogicStatus(AmlogicDeviceStatus status)
    {
        ArgumentNullException.ThrowIfNull(status);
        AmlogicStage = status.Stage switch
        {
            AmlogicBootStage.BootRom => "BootROM",
            AmlogicBootStage.Spl => "SPL",
            AmlogicBootStage.V2Burning => "V2 Burning",
            _ => string.Empty,
        };
        AmlogicVersion = status.VersionText;
        AmlogicChipId = status.ChipId ?? string.Empty;
        AmlogicUsbMode = status.IsWorldCup ? "WorldCup" : "ADNL";
        AmlogicRequiresPassword = status.RequiresPassword;
        Brand = "晶晨/Amlogic";
        OnPropertyChanged(nameof(HasAmlogicStatus));
    }

    /// <summary>
    /// State text for an Amlogic endpoint: the link state, then the boot stage once it is known, so the state column
    /// never reads the protocol name back as if it were a device state.
    /// <para>Amlogic 端点的状态文本：链路状态，阶段已知时再追加启动阶段，使状态列绝不把协议名当作设备状态回显。</para>
    /// </summary>
    /// <param name="state">The enumerated link state. <para>枚举得到的链路状态。</para></param>
    /// <returns>The state text with the boot stage appended. <para>追加了启动阶段的状态文本。</para></returns>
    private string AmlogicStateLabel(string state)
    {
        var link = string.IsNullOrEmpty(state) || string.Equals(state, "connected", StringComparison.OrdinalIgnoreCase)
            ? "Connected"
            : state;
        return AmlogicStageText is { Length: > 0 } stage ? $"{link} · {stage}" : link;
    }


    /// <summary>
    /// Whether this endpoint is a Windows Phone (Nokia Lumia) phone in normal mode.
    /// <para>该端点是否为正常模式下的 Windows Phone（诺基亚 Lumia）手机。</para>
    /// </summary>
    public bool IsWindowsPhone => Device.Protocol == DeviceProtocolKind.WindowsPhone;

    /// <summary>
    /// Whether the Windows Phone information section belongs to this card. The section is present for every Windows
    /// Phone endpoint because the Nokia Care Suite information interface is served in normal mode.
    /// <para>本卡片的 Windows Phone 信息区是否属于该端点。每个 Windows Phone 端点都显示该区，因为 Nokia Care Suite
    /// 信息接口在正常模式下提供。</para>
    /// </summary>
    public bool HasWindowsPhoneInfo => IsWindowsPhone;

    /// <summary>
    /// Model name the phone reported through the Nokia Care Suite information interface; empty until read.
    /// <para>手机经 Nokia Care Suite 信息接口上报的型号名；读取前为空。</para>
    /// </summary>
    public string WpModel { get; set => SetProperty(ref field, value); } = string.Empty;

    /// <summary>Product code the phone reported; empty until read.
    /// <para>手机上报的产品代码；读取前为空。</para></summary>
    public string WpProductCode { get; set => SetProperty(ref field, value); } = string.Empty;

    /// <summary>Operator name the phone reported; empty until read.
    /// <para>手机上报的运营商名称；读取前为空。</para></summary>
    public string WpOperator { get; set => SetProperty(ref field, value); } = string.Empty;

    /// <summary>Software/firmware version the phone reported; empty until read.
    /// <para>手机上报的软件/固件版本；读取前为空。</para></summary>
    public string WpSoftwareVersion { get; set => SetProperty(ref field, value); } = string.Empty;

    /// <summary>Hardware version the phone reported; empty until read.
    /// <para>手机上报的硬件版本；读取前为空。</para></summary>
    public string WpHardwareVersion { get; set => SetProperty(ref field, value); } = string.Empty;

    /// <summary>Serial number (IMEI) the phone reported; empty until read.
    /// <para>手机上报的序列号（IMEI）；读取前为空。</para></summary>
    public string WpSerialNumber { get; set => SetProperty(ref field, value); } = string.Empty;

    /// <summary>Bootloader security mode the phone reported; empty until read.
    /// <para>手机上报的引导安全模式；读取前为空。</para></summary>
    public string WpSecurityMode { get; set => SetProperty(ref field, value); } = string.Empty;

    /// <summary>
    /// SIM lock state rendered as the localized locked/unlocked text; empty when the phone did not report it.
    /// <para>SIM 锁状态，显示为本地化的已锁定/已解锁文本；手机未上报时为空。</para>
    /// </summary>
    public string WpSimLock { get; set => SetProperty(ref field, value); } = string.Empty;

    /// <summary>
    /// Whether the production mode finished, rendered as the localized yes/no text; empty when the phone did not
    /// report it.
    /// <para>生产模式是否已完成，显示为本地化的是/否文本；手机未上报时为空。</para>
    /// </summary>
    public string WpProductionDone { get; set => SetProperty(ref field, value); } = string.Empty;

    /// <summary>
    /// WLAN MAC addresses the phone reported, upper-case hex separated by colons with multiple addresses joined by
    /// commas; empty until read.
    /// <para>手机上报的 WLAN MAC 地址，大写十六进制并以冒号分隔，多个地址以逗号连接；读取前为空。</para>
    /// </summary>
    public string WpWlanMac { get; set => SetProperty(ref field, value); } = string.Empty;

    /// <summary>Bluetooth MAC address the phone reported, upper-case hex separated by colons; empty until read.
    /// <para>手机上报的蓝牙 MAC 地址，大写十六进制并以冒号分隔；读取前为空。</para></summary>
    public string WpBluetoothMac { get; set => SetProperty(ref field, value); } = string.Empty;

    /// <summary>Public device id the phone reported, upper-case hex separated by colons; empty until read.
    /// <para>手机上报的公共设备 ID，大写十六进制并以冒号分隔；读取前为空。</para></summary>
    public string WpPublicId { get; set => SetProperty(ref field, value); } = string.Empty;

    /// <summary>
    /// Publishes the information one Windows Phone read returned: identity, operator, firmware versions, bootloader
    /// security, SIM lock, production state and network addresses. Absent strings display empty and absent nullable
    /// flags stay empty; WLAN addresses join with commas and every address renders as upper-case hex separated by
    /// colons. The reported model name also fills the generic model field. Called on the UI thread after the
    /// background read completed.
    /// <para>发布一次 Windows Phone 读取返回的信息：身份、运营商、固件版本、引导安全、SIM 锁、生产状态与网络地址。
    /// 缺失的字符串显示为空，缺失的可空标记保持为空；WLAN 地址以逗号连接，所有地址渲染为大写十六进制并以冒号分隔。
    /// 上报的型号名同时填入通用型号字段。后台读取完成后在 UI 线程调用。</para>
    /// </summary>
    /// <param name="info">The information the phone reported. <para>手机上报的信息。</para></param>
    internal void ApplyWindowsPhoneInfo(WindowsPhoneDeviceInfo info)
    {
        ArgumentNullException.ThrowIfNull(info);
        _phone = info;
        WpModel = info.ManufacturerModelName ?? string.Empty;
        WpProductCode = info.ProductCode ?? string.Empty;
        WpOperator = info.OperatorName ?? string.Empty;
        WpSoftwareVersion = info.SoftwareVersion ?? string.Empty;
        WpHardwareVersion = info.HardwareVersion ?? string.Empty;
        WpSerialNumber = info.SerialNumber ?? string.Empty;
        WpSecurityMode = info.SecurityMode ?? string.Empty;
        WpSimLock = FormatWindowsPhoneFlag(info.SimLockActive, "Device_Locked", "Device_Unlocked");
        WpProductionDone = FormatWindowsPhoneFlag(info.ProductionDone, "Explorer_Yes", "Explorer_No");
        WpWlanMac = string.Join(", ", info.WlanMacAddresses
            .Where(static address => address is { Length: > 0 })
            .Select(static address => FormatWindowsPhoneAddress(address)));
        WpBluetoothMac = FormatWindowsPhoneAddress(info.BluetoothAddress);
        WpPublicId = FormatWindowsPhoneAddress(info.PublicId);
        if (!string.IsNullOrWhiteSpace(info.ManufacturerModelName))
        {
            Model = info.ManufacturerModelName;
        }

        OnPropertyChanged(nameof(HasWindowsPhoneInfo));
    }

    /// <summary>
    /// Whether this endpoint is the MI_01 IpOverUsb interface of a Windows Phone (Nokia Lumia) phone in normal mode.
    /// <para>该端点是否为正常模式下 Windows Phone（诺基亚 Lumia）手机的 MI_01 IpOverUsb 接口。</para>
    /// </summary>
    public bool IsIpOverUsb => Device.Protocol == DeviceProtocolKind.IpOverUsb;

    /// <summary>
    /// Whether the IpOverUsb information section belongs to this card. The section is present for every IpOverUsb
    /// endpoint because the protocol is served in normal mode alongside the Windows Phone information interface.
    /// <para>本卡片的 IpOverUsb 信息区是否属于该端点。每个 IpOverUsb 端点都显示该区，因为该协议与 Windows Phone
    /// 信息接口一样在正常模式下提供。</para>
    /// </summary>
    public bool HasIpOverUsbInfo => IsIpOverUsb;

    /// <summary>
    /// USB partner GUID the interface reported, formatted as a hyphenated GUID; empty when unreported or all zero.
    /// <para>接口上报的 USB 伙伴 GUID，按带连字符的 GUID 格式显示；未上报或全零时为空。</para>
    /// </summary>
    public string IpPartnerGuid { get; set => SetProperty(ref field, value); } = string.Empty;

    /// <summary>Connection buffer size in bytes; empty when the interface reported zero.
    /// <para>连接缓冲区字节数；接口上报为零时为空。</para></summary>
    public string IpBufferSize { get; set => SetProperty(ref field, value); } = string.Empty;

    /// <summary>Localized Sirep connection status; empty until read.
    /// <para>本地化的 Sirep 连接状态；读取前为空。</para></summary>
    public string IpSirepStatus { get; set => SetProperty(ref field, value); } = string.Empty;

    /// <summary>Localized CoreCon availability status; empty until read.
    /// <para>本地化的 CoreCon 可用状态；读取前为空。</para></summary>
    public string IpCoreConStatus { get; set => SetProperty(ref field, value); } = string.Empty;

    /// <summary>OS version as <c>major.minor.build</c>; empty when all components are zero or until read.
    /// <para>以 <c>主版本.次版本.内部版本</c> 显示的系统版本；各分量全为零或读取前为空。</para></summary>
    public string IpOsVersion { get; set => SetProperty(ref field, value); } = string.Empty;

    /// <summary>
    /// Publishes the information one IpOverUsb MI_01 read returned: partner GUID, connection buffer, Sirep and
    /// CoreCon status and OS version. Unreported values display empty, the connection buffer hides zero, and the
    /// status fields render only the localized connected/unavailable text rather than raw diagnostics. Called on
    /// the UI thread after the background read completed.
    /// <para>发布一次 IpOverUsb MI_01 读取返回的信息：伙伴 GUID、连接缓冲区、Sirep 与 CoreCon 状态及系统版本。
    /// 未上报的值显示为空，连接缓冲区为零时隐藏，状态字段只渲染本地化的已连接/不可用文本而不展示原始诊断。
    /// 后台读取完成后在 UI 线程调用。</para>
    /// </summary>
    /// <param name="info">The interface information the endpoint reported. <para>端点上报的接口信息。</para></param>
    internal void ApplyIpOverUsbInfo(IpOverUsbDeviceInfo info)
    {
        ArgumentNullException.ThrowIfNull(info);
        _tunnel = info;
        IpPartnerGuid = info.PartnerGuid == Guid.Empty
            ? string.Empty
            : info.PartnerGuid.ToString("D");
        IpBufferSize = info.ConnectionBufferSize > 0
            ? info.ConnectionBufferSize.ToString(System.Globalization.CultureInfo.InvariantCulture)
            : string.Empty;
        IpSirepStatus = FormatIpConnectionStatus(info.SirepConnected);
        IpCoreConStatus = FormatIpConnectionStatus(info.CoreConAvailable);
        IpOsVersion = info.OsMajor != 0 || info.OsMinor != 0 || info.OsBuild != 0
            ? string.Create(System.Globalization.CultureInfo.InvariantCulture,
                $"{info.OsMajor}.{info.OsMinor}.{info.OsBuild}")
            : string.Empty;
        OnPropertyChanged(nameof(HasIpOverUsbInfo));
    }

    /// <summary>Renders a reported IpOverUsb connection flag as the localized connected/unavailable text.
    /// <para>把上报的 IpOverUsb 连接标记渲染为本地化的已连接/不可用文本。</para></summary>
    /// <param name="connected">The observed connection flag. <para>观察到的连接标记。</para></param>
    /// <returns>The localized status text. <para>本地化状态文本。</para></returns>
    private static string FormatIpConnectionStatus(bool connected)
        => Services.LanguageService.Instance.GetString(connected ? "Device_WpConnected" : "Device_WpUnavailable");

    /// <summary>Renders an optional reported flag as the localized true/false text; null stays empty.
    /// <para>把可选上报标记渲染为本地化的真/假文本；null 保持为空。</para></summary>
    /// <param name="value">The reported flag. <para>上报的标记。</para></param>
    /// <param name="trueKey">Locale key shown for true. <para>为真时显示的本地化键。</para></param>
    /// <param name="falseKey">Locale key shown for false. <para>为假时显示的本地化键。</para></param>
    /// <returns>The localized value, or an empty string when no flag was reported. <para>本地化取值；未上报标记时为空字符串。</para></returns>
    private static string FormatWindowsPhoneFlag(bool? value, string trueKey, string falseKey)
        => value is { } flag ? Services.LanguageService.Instance.GetString(flag ? trueKey : falseKey) : string.Empty;

    /// <summary>Renders a reported hardware address as upper-case hex bytes separated by colons; an empty address stays empty.
    /// <para>把上报的硬件地址渲染为大写十六进制字节并以冒号分隔；空地址保持为空。</para></summary>
    /// <param name="address">The reported address bytes. <para>上报的地址字节。</para></param>
    /// <returns>The colon-separated upper-case address, or an empty string. <para>冒号分隔的大写地址；无地址时为空字符串。</para></returns>
    private static string FormatWindowsPhoneAddress(byte[]? address)
        => address is not { Length: > 0 }
            ? string.Empty
            : string.Join(':', address.Select(static value =>
                value.ToString("X2", System.Globalization.CultureInfo.InvariantCulture)));

    /// <summary>
    /// State text for a Windows Phone endpoint: the shared <c>connected</c> link token reads as a status instead of a
    /// protocol name, and every other value stays as enumerated.
    /// <para>Windows Phone 端点的状态文本：共享的 <c>connected</c> 链路标记显示为状态而不是协议名，其它取值保持枚举原文。</para>
    /// </summary>
    /// <param name="state">The enumerated link state. <para>枚举得到的链路状态。</para></param>
    /// <returns>The display state text. <para>用于显示的状态文本。</para></returns>
    private static string WindowsPhoneStateLabel(string state)
        => string.Equals(state, "connected", StringComparison.OrdinalIgnoreCase) ? "Connected" : state;

    private static string MtkUnknown => Services.LanguageService.Instance.GetString("Device_ProtocolUnknown");

    /// <summary>Gets the current boot stage, distinct from the expected DA family.
    /// <para>获取当前启动阶段，与预计 DA 协议族分开显示。</para></summary>
    public string MtkCurrentMode => MtkStageName(State) ?? MtkUnknown;

    private MtkDeviceInfo? MtkSnapshot
    {
        get;
        set
        {
            if (!SetProperty(ref field, value))
            {
                return;
            }
            OnPropertyChanged(nameof(MtkChipModels));
            OnPropertyChanged(nameof(MtkExpectedDa));
            OnPropertyChanged(nameof(MtkDaCode));
            OnPropertyChanged(nameof(MtkTargetConfig));
            OnPropertyChanged(nameof(MtkEpp));
            OnPropertyChanged(nameof(MtkReadAuth));
            OnPropertyChanged(nameof(MtkWriteAuth));
            OnPropertyChanged(nameof(MtkC8Blocked));
        }
    }

    /// <summary>Chip model(s) for the selected endpoint. <para>当前端点的芯片型号（候选）。</para></summary>
    public string MtkChipModels => MtkSnapshot is { } identity
        ? MtkChipCatalog.Lookup(identity.HardwareCode).Models ?? MtkUnknown
        : string.Empty;

    /// <summary>Expected DA protocol for the selected endpoint. <para>当前端点的预计 DA 协议。</para></summary>
    public string MtkExpectedDa => MtkSnapshot is { } identity
        ? MtkChipCatalog.Lookup(identity.HardwareCode).ExpectedProtocol switch
        {
            MtkDaProtocolHint.Legacy => "Legacy",
            MtkDaProtocolHint.LegacyIoT => "Legacy (IoT)",
            MtkDaProtocolHint.XFlash => "XFlash",
            MtkDaProtocolHint.Xml => "XML",
            _ => MtkUnknown,
        }
        : string.Empty;

    /// <summary>Mapped DA code for the selected endpoint. <para>当前端点的映射 DA 硬件码。</para></summary>
    public string MtkDaCode
    {
        get
        {
            if (MtkSnapshot is not { } identity)
            {
                return string.Empty;
            }
            var code = MtkBromDaHardwareMap.ResolveDaHardwareCode(identity.HardwareCode);
            return code != identity.HardwareCode ? $"0x{code:X4}" : string.Empty;
        }
    }

    /// <summary>Target configuration for the selected endpoint. <para>当前端点的目标配置字。</para></summary>
    public string MtkTargetConfig => MtkSnapshot is { } identity
        ? $"0x{identity.TargetConfiguration:X8}"
        : string.Empty;

    /// <summary>EPP parameter flag for the selected endpoint. <para>当前端点的EPP 参数标记。</para></summary>
    public string MtkEpp => MtkSnapshot is { } identity
        ? FormatMtkSecurityFlag(identity.EppParameterPresent)
        : string.Empty;

    /// <summary>Memory read auth for the selected endpoint. <para>当前端点的内存读取认证。</para></summary>
    public string MtkReadAuth => MtkSnapshot is { } identity
        ? FormatMtkSecurityFlag(identity.MemoryReadAuthenticationRequired)
        : string.Empty;

    /// <summary>Memory write auth for the selected endpoint. <para>当前端点的内存写入认证。</para></summary>
    public string MtkWriteAuth => MtkSnapshot is { } identity
        ? FormatMtkSecurityFlag(identity.MemoryWriteAuthenticationRequired)
        : string.Empty;

    /// <summary>Block command C8 for the selected endpoint. <para>当前端点的禁用命令 0xC8。</para></summary>
    public string MtkC8Blocked => MtkSnapshot is { } identity
        ? FormatMtkSecurityFlag(identity.CommandC8Blocked)
        : string.Empty;

    /// <summary>
    /// The MediaTek hardware code and subcode (<c>0x8A00 / 0x0001</c>); empty until queried.
    /// <para>MTK 硬件代码与子代码（<c>0x8A00 / 0x0001</c>），未查询时为空。</para>
    /// </summary>
    public string MtkHardware { get; set => SetProperty(ref field, value); } = string.Empty;

    /// <summary>
    /// The MediaTek hardware and software revisions; empty until queried.
    /// <para>MTK 硬件与软件版本，未查询时为空。</para>
    /// </summary>
    public string MtkFirmware { get; set => SetProperty(ref field, value); } = string.Empty;

    /// <summary>
    /// The MediaTek target security bits (<c>SBC/SLA/DAA/CERT</c>); empty until queried.
    /// <para>MTK 目标安全位（<c>SBC/SLA/DAA/CERT</c> 置位情况），未查询时为空。</para>
    /// </summary>
    public string MtkSecurityBits { get; set => SetProperty(ref field, value); } = string.Empty;

    /// <summary>The MediaTek secure boot bit; empty until queried.<para>MTK 安全启动位，未查询时为空。</para></summary>
    public string MtkSbc { get; set => SetProperty(ref field, value); } = string.Empty;

    /// <summary>The MediaTek serial link authentication bit; empty until queried.<para>MTK 串行链路认证位，未查询时为空。</para></summary>
    public string MtkSla { get; set => SetProperty(ref field, value); } = string.Empty;

    /// <summary>The MediaTek download-agent authentication bit; empty until queried.<para>MTK 下载代理认证位，未查询时为空。</para></summary>
    public string MtkDaa { get; set => SetProperty(ref field, value); } = string.Empty;

    /// <summary>The MediaTek root certificate requirement bit; empty until queried.<para>MTK 根证书要求位，未查询时为空。</para></summary>
    public string MtkCert { get; set => SetProperty(ref field, value); } = string.Empty;

    /// <summary>
    /// The MediaTek bootloader version byte (<c>0x1D</c>); empty when the handshake reported none.
    /// <para>MTK bootloader 版本字节（<c>0x1D</c>），握手未上报时为空。</para>
    /// </summary>
    public string MtkBootLoaderVersion { get; set => SetProperty(ref field, value); } = string.Empty;

    /// <summary>
    /// The MediaTek Boot ROM version byte (<c>0xFF</c>); empty when the handshake reported none.
    /// <para>MTK Boot ROM 版本字节（<c>0xFF</c>），握手未上报时为空。</para>
    /// </summary>
    public string MtkBootRomVersion { get; set => SetProperty(ref field, value); } = string.Empty;

    /// <summary>
    /// The MediaTek media device identifier (MEID, command <c>E1</c>) in lowercase hexadecimal; empty when
    /// the handshake reported none.
    /// <para>MTK 媒体设备标识（MEID，命令 <c>E1</c>）的小写十六进制，握手未上报时为空。</para>
    /// </summary>
    public string MtkMeidHex { get; set => SetProperty(ref field, value); } = string.Empty;

    /// <summary>
    /// The MediaTek secure on-chip identifier (SOCID, command <c>E7</c>) in lowercase hexadecimal; empty when
    /// the handshake reported none.
    /// <para>MTK 安全片上标识（SOCID，命令 <c>E7</c>）的小写十六进制，握手未上报时为空。</para>
    /// </summary>
    public string MtkSocidHex { get; set => SetProperty(ref field, value); } = string.Empty;

    /// <summary>
    /// Whether MediaTek identity info has been queried.
    /// <para>是否已查询到 MTK 身份信息。</para>
    /// </summary>
    public bool HasMtkInfo => MtkHardware.Length > 0;

    /// <summary>
    /// The Rockchip SoC name read via READ_CHIP_INFO (for example <c>RK3566</c>); empty until queried.
    /// <para>经 READ_CHIP_INFO 读到的瑞芯微 SoC 名称（如 <c>RK3566</c>），未查询时为空。</para>
    /// </summary>
    public string RkdlChipName
    {
        get;
        set
        {
            if (SetProperty(ref field, value))
            {
                Model = value;
                OnPropertyChanged(nameof(HasRkdlInfo));
                NotifyRkdlStageChanged();
            }
        }
    } = string.Empty;

    /// <summary>
    /// Whether Rockchip identity info has been queried.
    /// <para>是否已查询到瑞芯微身份信息。</para>
    /// </summary>
    public bool HasRkdlInfo => RkdlChipName.Length > 0;

    /// <summary>
    /// <para>记录一次只读 READ_CHIP_INFO 查询得到的瑞芯微 SoC 名称，并把品牌固定为瑞芯微/RockChip。</para>
    /// Records the Rockchip SoC name obtained from one read-only READ_CHIP_INFO query and fixes the
    /// brand to 瑞芯微/RockChip.
    /// </summary>
    /// <param name="chipName">The SoC name reported by the target. <para>目标上报的 SoC 名称。</para></param>
    internal void SetRkdlInfo(string chipName)
    {
        ArgumentException.ThrowIfNullOrEmpty(chipName);
        RkdlChipName = chipName;
        Brand = "瑞芯微/RockChip";
    }

    /// <summary>Records the MediaTek identity and security bits obtained from one read-only Boot ROM handshake; the values themselves are technical strings and the labels come from the view.
    /// <para>写入一次只读 Boot ROM 握手得到的 MTK 身份与安全位；值本身是技术串，标签由视图本地化。</para></summary>
    /// <param name="info">The identity reported by the target. <para>目标上报的身份。</para></param>
    internal void SetMtkInfo(MtkDeviceInfo info)
    {
        ArgumentNullException.ThrowIfNull(info);
        Device.MtkIdentity = info;
        MtkSnapshot = info;
        MtkHardware = string.Create(System.Globalization.CultureInfo.InvariantCulture,
            $"0x{info.HardwareCode:X4} / 0x{info.HardwareSubCode:X4}");
        MtkFirmware = string.Create(System.Globalization.CultureInfo.InvariantCulture,
            $"{info.HardwareVersion} / {info.SoftwareVersion}");
        MtkSecurityBits = string.Create(System.Globalization.CultureInfo.InvariantCulture,
            $"SBC={(info.SecureBootEnabled ? 1 : 0)} SLA={(info.SerialLinkAuthenticationRequired ? 1 : 0)} " +
            $"DAA={(info.DownloadAgentAuthenticationRequired ? 1 : 0)} CERT={(info.RootCertificateRequired ? 1 : 0)}");
        MtkSbc = FormatMtkSecurityFlag(info.SecureBootEnabled);
        MtkSla = FormatMtkSecurityFlag(info.SerialLinkAuthenticationRequired);
        MtkDaa = FormatMtkSecurityFlag(info.DownloadAgentAuthenticationRequired);
        MtkCert = FormatMtkSecurityFlag(info.RootCertificateRequired);
        MtkBootLoaderVersion = info.BlVersion is { } blVersion
            ? string.Create(System.Globalization.CultureInfo.InvariantCulture, $"0x{blVersion:X2}")
            : string.Empty;
        MtkBootRomVersion = info.BromVersion is { } bromVersion
            ? string.Create(System.Globalization.CultureInfo.InvariantCulture, $"0x{bromVersion:X2}")
            : string.Empty;
        MtkMeidHex = info.Meid is { } meid ? Convert.ToHexStringLower(meid) : string.Empty;
        MtkSocidHex = info.Socid is { } socid ? Convert.ToHexStringLower(socid) : string.Empty;
        OnPropertyChanged(nameof(HasMtkInfo));
    }

    /// <summary>Formats an MTK security flag using the current UI language.<para>使用当前界面语言格式化 MTK 安全位。</para></summary>
    private static string FormatMtkSecurityFlag(bool enabled)
        => Services.LanguageService.Instance.GetString(enabled ? "Device_Enabled" : "Device_Disabled");

    /// <summary>
    /// Whether the device is connected over USB.
    /// <para>是否为 USB 直连设备。</para>
    /// </summary>
    public bool IsUsb => Device.Transport == DeviceTransportKind.Usb;

    /// <summary>
    /// Whether the device is connected over network.
    /// <para>是否为网络（TCP/UDP/adb server）设备。</para>
    /// </summary>
    public bool IsNetwork => Device.Transport is DeviceTransportKind.Tcp or DeviceTransportKind.Udp;

    /// <summary>Whether this endpoint supports explicit network connection management.
    /// <para>该端点是否支持显式网络连接管理。</para>
    /// </summary>
    public bool CanManageConnection => IsNetwork &&
        Protocol is DeviceProtocolKind.Adb or DeviceProtocolKind.Hdc or DeviceProtocolKind.Fastboot &&
        owner?.IsConnectionBusy != true;

    internal void NotifyConnectionAvailabilityChanged() => OnPropertyChanged(nameof(CanManageConnection));

    /// <summary>
    /// Whether the device is connected over a serial port.
    /// <para>是否为串口设备。</para>
    /// </summary>
    public bool IsSerial => Device.Transport == DeviceTransportKind.Serial;

    private const string FtdiBrandName = "FTDI";

    /// <summary>
    /// Reports whether the discovered endpoint is an FTDI bridge, using the endpoint directly so the
    /// property initializers below do not depend on declaration order.
    /// <para>直接从发现端点判断是否为 FTDI 桥接芯片，使下面的属性初始化器不依赖声明顺序。</para>
    /// </summary>
    private static bool IsFtdiEndpoint(IReadOnlyList<DetectedDevice> endpoints)
    {
        var usb = endpoints.Count > 0 ? endpoints[0].Endpoint?.Usb : null;
        return usb is not null && FtdiDeviceRecognizer.IsEepromBridge(usb.VendorId, usb.ProductId);
    }

    /// <summary>
    /// The vendor name from the USB id, used as the brand until a protocol reports a more specific one.
    /// Download-mode endpoints never answer a "brand" query, so showing nothing would leave every such card
    /// with an empty row even though the USB identity is already known.
    /// <para>按 USB ID 查到的厂商名，在协议给出更具体品牌之前作为品牌显示。下载模式端点从不回答品牌查询，
    /// 若直接留空，即使 USB 身份已知，每张卡片也会出现空行。</para>
    /// </summary>
    private static string FallbackVendorBrand(IReadOnlyList<DetectedDevice> endpoints)
        => endpoints.Count > 0 ? UsbVendorTable.TryGetVendor(endpoints[0].VendorId) : string.Empty;

    private static string FallbackVendorBrand(DetectedDevice device)
        => UsbVendorTable.TryGetVendor(device.VendorId);

    /// <summary>
    /// A conservative model name shown before the configuration area has been read. Product ids shared
    /// by several generations (for example 0x6010 covers FT2232C and FT2232H) get the generation-free
    /// family name; the exact name read from the EEPROM replaces it once the area is loaded.
    /// <para>配置区尚未读取时显示的保守型号名。跨代共用的产品 ID（例如 0x6010 同时对应 FT2232C 与 FT2232H）
    /// 使用不带代次的系列名；区域读取完成后由 EEPROM 中的准确型号替换。</para>
    /// </summary>
    private static string FtdiFallbackModel(IReadOnlyList<DetectedDevice> endpoints)
    {
        var usb = endpoints.Count > 0 ? endpoints[0].Endpoint?.Usb : null;
        return usb is null ? string.Empty : FtdiFallbackModel(usb.VendorId, usb.ProductId);
    }

    private static string FtdiFallbackModel(DetectedDevice device)
    {
        var usb = device.Endpoint?.Usb;
        return usb is null ? string.Empty : FtdiFallbackModel(usb.VendorId, usb.ProductId);
    }

    private static string FtdiFallbackModel(ushort vendorId, ushort productId)
    {
        if (vendorId != FtdiConstants.VendorId)
        {
            return string.Empty;
        }

        return productId switch
        {
            0x6001 or 0x6002 or 0x6003 => "FT232",
            0x6010 => "FT2232",
            0x6011 => "FT4232H",
            0x6014 or 0x6044 or 0x6045 => "FT232H",
            0x6030 or 0x6040 => "FT2232H",
            0x6041 or 0x6050 => "FT4232H",
            _ => string.Empty
        };
    }

    /// <summary>
    /// Device brand (ro.product.brand), seeded from the USB vendor id and replaced by a protocol-reported
    /// value when one becomes available.
    /// <para>设备品牌（ro.product.brand），先按 USB 厂商 ID 给出，协议上报更具体的值后再替换。</para>
    /// </summary>
    public string Brand
    {
        get;
        set
        {
            if (SetProperty(ref field, value))
            {
                OnPropertyChanged(nameof(HasDistinctVendorName));
            }
        }
    } = FallbackVendorBrand(endpoints);

    /// <summary>
    /// System SDK version (ro.build.version.sdk).
    /// <para>系统 SDK 版本（ro.build.version.sdk）。</para>
    /// </summary>
    public string SdkVersion { get; set => SetProperty(ref field, value); } = string.Empty;

    /// <summary>
    /// Device codename (ro.product.device / fastboot product).
    /// <para>设备代号（ro.product.device / fastboot product）。</para>
    /// </summary>
    public string CodeName { get; set => SetProperty(ref field, value); } = string.Empty;

    /// <summary>
    /// CPU ABI (ro.product.cpu.abi).
    /// <para>CPU ABI 标识（ro.product.cpu.abi）。</para>
    /// </summary>
    public string CpuAbi { get; set => SetProperty(ref field, value); } = string.Empty;

    /// <summary>
    /// SoC/board platform code (ro.board.platform).
    /// <para>SoC/主板平台代号（ro.board.platform）。</para>
    /// </summary>
    public string CpuCode { get; set => SetProperty(ref field, value); } = string.Empty;

    /// <summary>
    /// Kernel version (uname -r).
    /// <para>内核版本（uname -r）。</para>
    /// </summary>
    public string Kernel { get; set => SetProperty(ref field, value); } = string.Empty;

    /// <summary>
    /// Screen resolution (wm size).
    /// <para>屏幕分辨率（wm size）。</para>
    /// </summary>
    public string Resolution { get; set => SetProperty(ref field, value); } = string.Empty;

    /// <summary>
    /// Screen pixel density (wm density).
    /// <para>屏幕像素密度（wm density）。</para>
    /// </summary>
    public string Density { get; set => SetProperty(ref field, value); } = string.Empty;

    /// <summary>
    /// Board/SoC serial number.
    /// <para>主板/SoC 序列号。</para>
    /// </summary>
    public string BoardId { get; set => SetProperty(ref field, value); } = string.Empty;

    /// <summary>
    /// Bootloader lock state.
    /// <para>Bootloader 锁定状态。</para>
    /// </summary>
    public string BlStatus { get; set => SetProperty(ref field, value); } = string.Empty;

    /// <summary>
    /// Current A/B slot label (for example <c>Slot A</c>), or <c>--</c> when the device reports no slot.
    /// <para>当前 A/B 槽位标签（例如 <c>Slot A</c>）；设备未上报槽位时为 <c>--</c>。</para>
    /// </summary>
    public string Slot
    {
        get;
        set
        {
            if (SetProperty(ref field, value))
            {
                OnPropertyChanged(nameof(StateLabel));
                OnPropertyChanged(nameof(DisplayName));
            }
        }
    } = string.Empty;

    /// <summary>
    /// Power-on time (uptime).
    /// <para>开机时长（uptime）。</para>
    /// </summary>
    public string PowerOnTime { get; set => SetProperty(ref field, value); } = string.Empty;

    /// <summary>
    /// Compile/build incremental version.
    /// <para>编译/构建增量版本号。</para>
    /// </summary>
    public string CompileVersion { get; set => SetProperty(ref field, value); } = string.Empty;

    /// <summary>
    /// VNDK version.
    /// <para>VNDK 版本。</para>
    /// </summary>
    public string VndkVersion { get; set => SetProperty(ref field, value); } = string.Empty;

    /// <summary>
    /// Storage type (UFS/EMMC, from fastboot variant).
    /// <para>存储类型（UFS/EMMC，来自 fastboot variant）。</para>
    /// </summary>
    public string DiskType { get; set => SetProperty(ref field, value); } = string.Empty;

    /// <summary>
    /// Whether fastboot is user-space (fastbootd).
    /// <para>fastboot 是否为 user-space（fastbootd）。</para>
    /// </summary>
    public string IsUserspace
    {
        get => field;
        set
        {
            if (SetProperty(ref field, value))
            {
                OnPropertyChanged(nameof(IsFastbootd));
            }
        }
    } = string.Empty;

    /// <summary>
    /// Battery level percent, clamped to 0–100; unavailable values display as zero.
    /// <para>电池电量百分比，限制在 0–100；不可用时显示为零。</para>
    /// </summary>
    public int BatteryLevel
    {
        get;
        set
        {
            if (SetProperty(ref field, Math.Clamp(value, 0, 100)))
            {
                OnPropertyChanged(nameof(BatteryPercentText));
            }
        }
    }

    /// <summary>
    /// Battery status text (voltage/temperature), or <c>--</c> when unavailable.
    /// <para>电池状态文本（电压/温度），不可用时为 <c>--</c>。</para>
    /// </summary>
    public string BatteryText
    {
        get;
        set
        {
            if (SetProperty(ref field, string.IsNullOrWhiteSpace(value) ? "--" : value))
            {
                OnPropertyChanged(nameof(BatteryPercentText));
            }
        }
    } = "--";

    /// <summary>
    /// Battery level rendered as a percentage, or <c>--</c> when the voltage/temperature report is absent.
    /// <para>以百分比显示的电量；缺少电压/温度报告时显示 <c>--</c>。</para>
    /// </summary>
    public string BatteryPercentText
        => BatteryText == "--" ? "--" : $"{BatteryLevel}%";

    /// <summary>
    /// Memory usage percent, clamped to 0–100; unavailable values display as zero.
    /// <para>内存占用百分比，限制在 0–100；不可用时显示为零。</para>
    /// </summary>
    public int MemLevel
    {
        get;
        set => SetProperty(ref field, Math.Clamp(value, 0, 100));
    }

    /// <summary>
    /// Memory usage text (used/total), or <c>--</c> when unavailable.
    /// <para>内存使用文本（已用/总量），不可用时为 <c>--</c>。</para>
    /// </summary>
    public string MemText
    {
        get;
        set => SetProperty(ref field, string.IsNullOrWhiteSpace(value) ? "--" : value);
    } = "--";

    /// <summary>
    /// Disk usage percent, clamped to 0–100; unavailable values display as zero.
    /// <para>磁盘占用百分比，限制在 0–100；不可用时显示为零。</para>
    /// </summary>
    public int DiskLevel
    {
        get;
        set => SetProperty(ref field, Math.Clamp(value, 0, 100));
    }

    /// <summary>
    /// Disk usage text (used/total), or <c>--</c> when unavailable.
    /// <para>磁盘占用文本（已用/总量），不可用时为 <c>--</c>。</para>
    /// </summary>
    public string DiskText
    {
        get;
        set => SetProperty(ref field, string.IsNullOrWhiteSpace(value) ? "--" : value);
    } = "--";
}