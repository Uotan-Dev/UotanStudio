using System.Collections.Concurrent;
using UotanStudio.Comm.Contracts;
using UotanStudio.Comm.Knowledge.Ports;
using UotanStudio.Comm.Routing;
using UotanStudio.Comm.Transports.Usb.Abstractions;



namespace UotanStudio.Comm.Devices.Discovery;

/// <summary>
/// Projects exact CommKit USB keys without merging backends or serials; while the fixed route mode
/// suppresses a protocol's direct USB access (server-only always, or a listening server in the other
/// modes), that protocol's direct-USB endpoints are suppressed entirely.
/// <para>按精确 CommKit USB 键投影端点，不合并后端或序列号；当固定路由模式抑制某协议的直连 USB 访问时
/// （仅 server 模式始终抑制，其他模式在 server 监听时抑制），该协议的 direct-usb 端点被完全抑制。</para>
/// </summary>
public sealed class UsbDiscoverySource : IDeviceDiscoverySource
{
    private const int MaxSerialProbeFailuresPerIdentity = 3;

    private const int MaxTrackedSerialIdentities = 128;

    private readonly ICommKit _kit;
    private readonly UsbApiKind _backend;
    private readonly Func<string, bool>? _serverProbeOverride;
    private readonly ConcurrentDictionary<string, string> _serialByPhysicalIdentity = new(StringComparer.Ordinal);
    private readonly ConcurrentDictionary<string, int> _serialProbeFailuresByPhysicalIdentity = new(StringComparer.Ordinal);

    internal UsbDiscoverySource(ICommKit kit, UsbApiKind backend, Func<string, bool>? serverProbeOverride = null)
    {
        _kit = kit;
        _backend = backend;
        _serverProbeOverride = serverProbeOverride;
    }

    /// <summary>
    /// Canonical <c>Source</c> value stamped on every direct-USB endpoint.
    /// <para>盖在每个 direct-usb 端点上的规范 <c>Source</c> 值。</para>
    /// </summary>
    public const string SourceName = "usb";

    /// <summary>The source label <c>usb</c>. <para>源标签 <c>usb</c>。</para></summary>
    /// <value>The stable name of this discovery source. <para>该发现源的稳定名称。</para></value>
    public string Name => SourceName;

    /// <summary>Enumerates backend USB devices and projects each into a <c>direct-usb</c> endpoint stamped with the current route epoch; endpoints of a protocol the fixed route mode suppresses are dropped, and a Lumia old Combi (MI_02) endpoint is dropped when the same physical device also enumerates its NewCombi (MI_03) endpoint.
    /// <para>枚举后端的 USB 设备并把每个设备投影为盖上当前路由 epoch 的 <c>direct-usb</c> 端点；固定路由模式所抑制协议的端点会被丢弃，同一物理设备同时枚举到 NewCombi（MI_03）端点时，其旧 Combi（MI_02）端点也会被丢弃。</para></summary>
    /// <param name="cancellationToken">Cancels USB enumeration; it is re-checked once enumeration completes.
    /// <para>取消 USB 枚举；枚举完成后会再次检查取消。</para></param>
    /// <returns>The surviving direct-USB endpoints in enumeration order.
    /// <para>按枚举顺序保留下来的 direct-usb 端点。</para></returns>
    /// <exception cref="InvalidDataException">A device was enumerated without an exact device key or device path.
    /// <para>某设备枚举结果缺少精确的设备键或设备路径。</para></exception>
    public async Task<IReadOnlyList<DeviceEndpoint>> DiscoverAsync(CancellationToken cancellationToken)
    {
        using var probeScope = DebugBridgeRoute.BeginProbeScope();
        var adbSuppressed = ProbeQuietly(() => _serverProbeOverride?.Invoke("adb") ?? DebugBridgeRoute.SuppressDirectUsb("adb"));
        var hdcSuppressed = ProbeQuietly(() => _serverProbeOverride?.Invoke("hdc") ?? DebugBridgeRoute.SuppressDirectUsb("hdc"));
        var routeEpoch = DebugBridgeRoute.Current.Epoch;

        var devices = await _kit.EnumerateUsbDevicesAsync(_backend, cancellationToken: cancellationToken)
            .ConfigureAwait(false);
        cancellationToken.ThrowIfCancellationRequested();
        foreach (var device in devices)
        {
            if (string.IsNullOrWhiteSpace(device.DeviceKey) || string.IsNullOrWhiteSpace(device.DevicePath))
            {
                throw new InvalidDataException("USB endpoint has no exact device key or path.");
            }
        }

        var probedSerials = await ProbeMissingFastbootSerialsAsync(devices, cancellationToken).ConfigureAwait(false);
        var projected = new List<DeviceEndpoint>(devices.Count);
        foreach (var device in devices)
        {
            var probedSerial = probedSerials.GetValueOrDefault(device.DevicePath);
            var primary = Project(device, probedSerial, routeEpoch);
            if (!IsSuppressed(primary.Protocol, adbSuppressed, hdcSuppressed))
            {
                projected.Add(primary);
            }

            if (ProjectHisiUpdate(device, probedSerial, routeEpoch, primary.Protocol) is { } update &&
                !IsSuppressed(update.Protocol, adbSuppressed, hdcSuppressed))
            {
                projected.Add(update);
            }
        }

        return SuppressShadowedOldCombi(projected);
    }

    /// <summary>
    /// Projects one device into its <c>direct-usb</c> endpoint; the probed serial slot is pre-filled
    /// by the concurrent probe pass so projection never claims an interface.
    /// <para>把单个设备投影为 <c>direct-usb</c> 端点；探测序列号槽位由并发探测阶段预先填充，
    /// 因此投影本身不认领接口。</para>
    /// </summary>
    /// <param name="device">
    /// The enumerated USB device to project. <para>待投影的已枚举 USB 设备。</para>
    /// </param>
    /// <param name="probedSerial">
    /// The serial from the probe pass, or <see langword="null"/> to keep the descriptor serial.
    /// <para>来自探测阶段的序列号；为 <see langword="null"/> 时沿用描述符序列号。</para>
    /// </param>
    /// <param name="routeEpoch">
    /// The route snapshot epoch stamped onto the endpoint so an open can detect a later route change.
    /// <para>盖在端点上的路由快照 epoch，使打开操作能发现之后的路由变化。</para>
    /// </param>
    /// <returns>The <c>direct-usb</c> endpoint for this device. <para>该设备的 <c>direct-usb</c> 端点。</para></returns>
    private DeviceEndpoint Project(UsbDeviceInfo device, string? probedSerial, long routeEpoch)
    {
        var serial = device.SerialNumber;
        var protocol = UsbProtocolClassifier.Classify(device);
        if (probedSerial is not null)
        {
            serial = probedSerial;
        }

        return new DeviceEndpoint
        {
            Source = Name,
            Transport = device.SourceApiKind.ToString(),
            Address = device.DeviceKey,
            DisplayName = serial,
            Serial = serial,
            Route = "direct-usb",
            Protocol = protocol,
            RouteEpoch = routeEpoch,
            UsbInfo = device,
            Usb = new(device.SourceApiKind, device.DevicePath, device.VendorId, device.ProductId,
                device.InterfaceClass, device.InterfaceSubClass, device.InterfaceProtocol)
        };
    }

    private static DeviceEndpoint? ProjectHisiUpdate(UsbDeviceInfo device, string? probedSerial, long routeEpoch,
        string? primaryProtocol)
    {
        if (device.VendorId != BootPortTable.HuaweiVendorId ||
            string.Equals(primaryProtocol, ProtocolId.HisiUpdate.Value, StringComparison.Ordinal) ||
            (!HasHisiUpdateInterface(device.Interfaces) && !HasHisiUpdateInterface(device.EnumeratedInterfaces)))
        {
            return null;
        }

        var clone = new UsbDeviceInfo
        {
            ApiName = device.ApiName,
            SourceApiKind = device.SourceApiKind,
            SourceDeviceType = device.SourceDeviceType,
            DevicePath = device.DevicePath,
            SerialNumber = device.SerialNumber,
            ContainerId = device.ContainerId,
            PhysicalPortPath = device.PhysicalPortPath,
            DeviceInstanceId = device.DeviceInstanceId,
            VendorId = device.VendorId,
            ProductId = device.ProductId,
            BcdUsb = device.BcdUsb,
            InterfaceClass = 0xff,
            InterfaceSubClass = 0x13,
            InterfaceProtocol = 0x23,
            InterfaceMetadataObserved = true,
            Speed = device.Speed,
            Interfaces = device.Interfaces,
            EnumeratedInterfaces = device.EnumeratedInterfaces
        };
        clone.DeviceKey = UsbDeviceIdentity.BuildKey(clone);
        var serial = probedSerial ?? device.SerialNumber;
        return new DeviceEndpoint
        {
            Source = SourceName,
            Transport = clone.SourceApiKind.ToString(),
            Address = clone.DeviceKey,
            DisplayName = serial,
            Serial = serial,
            Route = "direct-usb",
            Protocol = ProtocolId.HisiUpdate.Value,
            RouteEpoch = routeEpoch,
            UsbInfo = clone,
            Usb = new(clone.SourceApiKind, clone.DevicePath, clone.VendorId, clone.ProductId, 0xff, 0x13, 0x23)
        };
    }

    private static bool HasHisiUpdateInterface(IReadOnlyList<UsbInterfaceInfo> interfaces)
    {
        foreach (var iface in interfaces)
        {
            if (string.Equals(UsbProtocolClassifier.ClassifyInterface(iface.Class, iface.SubClass, iface.Protocol),
                    ProtocolId.HisiUpdate.Value, StringComparison.Ordinal))
            {
                return true;
            }
        }

        return false;
    }

    /// <summary>
    /// Probes serial-less fastboot devices concurrently, one task per distinct physical path, so a
    /// device is never claimed twice within one round.
    /// <para>对缺少序列号的 fastboot 设备并发探测，每个不同物理路径一个任务，同一设备在一轮内
    /// 不会被重复认领。</para>
    /// </summary>
    /// <param name="devices">
    /// The enumerated devices to filter for serial-less fastboot candidates.
    /// <para>待筛选出缺少序列号的 fastboot 候选设备的已枚举设备集合。</para>
    /// </param>
    /// <param name="cancellationToken">
    /// Cancels the per-path probe tasks. <para>取消各物理路径的探测任务。</para>
    /// </param>
    /// <returns>A map from device path to probed serial, with a <see langword="null"/> entry when
    /// that probe failed.
    /// <para>设备路径到探测序列号的映射；对应探测失败时该项为 <see langword="null"/>。</para></returns>
    private async Task<Dictionary<string, string?>> ProbeMissingFastbootSerialsAsync(
        IReadOnlyList<UsbDeviceInfo> devices, CancellationToken cancellationToken)
    {
        var targets = devices
            .Where(device => UsbProtocolClassifier.Classify(device) == "fastboot" &&
                (string.IsNullOrWhiteSpace(device.SerialNumber) || device.SerialNumber == "UNKNOWN"))
            .GroupBy(device => device.DevicePath, StringComparer.Ordinal)
            .Select(group => group.First())
            .ToArray();
        if (targets.Length == 0)
        {
            return [];
        }

        var serials = new string?[targets.Length];
        await Task.WhenAll(targets.Select((device, index) => Task.Run(() =>
        {
            serials[index] = ProbeFastbootSerial(device);
        }, cancellationToken))).ConfigureAwait(false);

        var probed = new Dictionary<string, string?>(targets.Length, StringComparer.Ordinal);
        for (var i = 0; i < targets.Length; i++)
        {
            probed[targets[i].DevicePath] = serials[i];
        }

        return probed;
    }

    private static bool IsSuppressed(string? protocol, bool adbSuppressed, bool hdcSuppressed) => protocol switch
    {
        "adb" => adbSuppressed,
        "hdc" => hdcSuppressed,
        _ => false
    };

    /// <summary>
    /// Drops each old Combi (MI_02) endpoint whose physical device also enumerates a NewCombi (MI_03) endpoint. A
    /// phone exposing only the old Combi endpoint keeps it as the <c>windowsphone</c> fallback; entities are grouped
    /// by the container id first, then by vendor/product plus serial, then by the instance-id parent prefix, never by
    /// enumeration order.
    /// <para>丢弃同一物理设备同时枚举到 NewCombi（MI_03）端点时的旧 Combi（MI_02）端点。只暴露旧 Combi 端点的手机保留它作为
    /// <c>windowsphone</c> 回退；物理分组先按容器 ID、再按厂商/产品加序列号、最后按实例 ID 父前缀，绝不使用枚举顺序。</para>
    /// </summary>
    /// <param name="endpoints">The projected direct-USB endpoints. <para>已投影的直连 USB 端点。</para></param>
    /// <returns>The endpoints without shadowed old Combi entries. <para>去掉被遮蔽旧 Combi 条目后的端点。</para></returns>
    private static IReadOnlyList<DeviceEndpoint> SuppressShadowedOldCombi(IReadOnlyList<DeviceEndpoint> endpoints)
    {
        var newCombiGroups = new HashSet<string>(StringComparer.Ordinal);
        foreach (var endpoint in endpoints)
        {
            if (endpoint.UsbInfo is { } info && UsbProtocolClassifier.IsNewCombiNode(info)
                && PhysicalGroupKey(info) is { } group)
            {
                newCombiGroups.Add(group);
            }
        }

        if (newCombiGroups.Count == 0)
        {
            return endpoints;
        }

        return [.. endpoints.Where(endpoint =>
            endpoint.UsbInfo is not { } info
            || !UsbProtocolClassifier.IsOldCombiNode(info)
            || UsbProtocolClassifier.IsNewCombiNode(info)
            || PhysicalGroupKey(info) is not { } group
            || !newCombiGroups.Contains(group))];
    }

    private static string? PhysicalGroupKey(UsbDeviceInfo device)
    {
        if (device.ContainerId is { } container && container != Guid.Empty)
        {
            return $"container:{container:N}";
        }

        if (UsbPhysicalIdentity.FromSerial(device.VendorId, device.ProductId, device.SerialNumber) is { } serialKey)
        {
            return serialKey;
        }

        var instancePrefix = InstanceParentPrefix(device.DeviceInstanceId) ?? InstanceParentPrefix(device.DevicePath);
        return instancePrefix is null ? null : $"parent:{instancePrefix}";
    }

    private static string? InstanceParentPrefix(string? path)
    {
        if (string.IsNullOrWhiteSpace(path))
        {
            return null;
        }

        var normalized = path;
        if (normalized.StartsWith(@"\\?\", StringComparison.Ordinal))
        {
            normalized = normalized[4..];
        }

        var interfaceGuid = normalized.IndexOf("#{", StringComparison.Ordinal);
        if (interfaceGuid >= 0)
        {
            normalized = normalized[..interfaceGuid];
        }

        normalized = normalized.Replace('#', '\\');
        var instanceSeparator = normalized.LastIndexOf('\\');
        if (instanceSeparator <= 0 || instanceSeparator == normalized.Length - 1)
        {
            return null;
        }

        var hardware = normalized[..instanceSeparator];
        var instance = normalized[(instanceSeparator + 1)..];
        var interfaceMarker = hardware.LastIndexOf("&MI_", StringComparison.OrdinalIgnoreCase);
        if (interfaceMarker >= 0)
        {
            hardware = hardware[..interfaceMarker];
        }

        var childMarker = instance.LastIndexOf('&');
        if (childMarker > 0)
        {
            instance = instance[..childMarker];
        }

        return hardware + "\\" + instance;
    }

    /// <summary>
    /// Memoizes the fastboot <c>getvar serialno</c> probe by physical identity, caching only
    /// successful reads and stopping claims after a bounded number of failures.
    /// <para>按物理身份记忆化 fastboot <c>getvar serialno</c> 探测：只缓存成功读取的值，
    /// 失败次数到达上限后停止认领。</para>
    /// </summary>
    /// <param name="device">
    /// The fastboot-mode device missing a descriptor serial. <para>描述符缺少序列号的 fastboot 模式设备。</para>
    /// </param>
    /// <returns>The cached or probed serial, or <see langword="null"/> when the probe failed or
    /// its failure quota is exhausted.
    /// <para>缓存或新探测的序列号；探测失败或失败配额用尽时返回 <see langword="null"/>。</para></returns>
    private string? ProbeFastbootSerial(UsbDeviceInfo device)
    {
        var identityKey = PhysicalDeviceIdentity.From(device)?.Key ?? device.DeviceKey;
        if (_serialByPhysicalIdentity.TryGetValue(identityKey, out var cached))
        {
            return cached;
        }

        if (_serialProbeFailuresByPhysicalIdentity.TryGetValue(identityKey, out var failures) &&
            failures >= MaxSerialProbeFailuresPerIdentity)
        {
            return null;
        }

        var serial = FastbootSerialReader.Read(_kit, device);
        if (serial is { } resolved)
        {
            if (_serialByPhysicalIdentity.Count < MaxTrackedSerialIdentities)
            {
                _serialByPhysicalIdentity[identityKey] = resolved;
            }

            _serialProbeFailuresByPhysicalIdentity.TryRemove(identityKey, out _);
            return resolved;
        }

        if (_serialProbeFailuresByPhysicalIdentity.Count < MaxTrackedSerialIdentities)
        {
            _serialProbeFailuresByPhysicalIdentity.AddOrUpdate(
                identityKey,
                static _ => 1,
                static (_, count) => count >= MaxSerialProbeFailuresPerIdentity ? count : count + 1);
        }

        return null;
    }

    private static bool ProbeQuietly(Func<bool> probe)
    {
        try
        {
            return probe();
        }
        catch (Exception ex) when (ex is not OperationCanceledException)
        {
            return false;
        }
    }
}