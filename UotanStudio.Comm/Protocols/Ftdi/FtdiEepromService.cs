using UotanStudio.Comm.Contracts;

namespace UotanStudio.Comm.Protocols.Ftdi;

/// <summary>
/// Reads and writes FTDI configuration areas through three access paths: the managed ftdibus I/O-control
/// protocol for chips still bound to the vendor VCP driver, the platform-native WinUSB channel for chips
/// this application took over, and an opt-in D2XX library path. The shared host instance never loads the
/// vendor library.
/// <para>经三条路径读写 FTDI 配置区：面向仍绑定厂商 VCP 驱动芯片的托管 ftdibus I/O 控制协议、面向本应用已接管
/// 芯片的平台原生 WinUSB 通道，以及显式启用的 D2XX 库路径。宿主共享实例从不装载厂商库。</para>
/// </summary>
public sealed class FtdiEepromService : IFtdiEepromService
{
    private static readonly Lazy<FtdiEepromService> _default = new(() => new FtdiEepromService());

    private readonly bool _useVendorIoctl;
    private readonly bool _useWinUsb;
    private readonly bool _useD2xx;

    /// <summary>
    /// Creates the host service: the managed vendor path and WinUSB on Windows, with the vendor library
    /// left unloaded.
    /// <para>创建宿主服务：Windows 上启用托管厂商路径与 WinUSB，且不装载厂商库。</para>
    /// </summary>
    public FtdiEepromService()
        : this(OperatingSystem.IsWindows(), OperatingSystem.IsWindows(), useD2xx: false)
    {
    }

    /// <summary>Creates a service that optionally includes the WinUSB path, so tests can exclude it.
    /// The managed vendor path remains enabled on Windows.
    /// <para>创建可选包含 WinUSB 路径的服务，供测试排除该路径；Windows 上托管厂商路径仍然启用。</para></summary>
    /// <param name="useWinUsb">Whether the WinUSB channel is available to this service.
    /// <para>本服务是否可使用 WinUSB 通道。</para></param>
    public FtdiEepromService(bool useWinUsb)
        : this(OperatingSystem.IsWindows(), useWinUsb, useD2xx: false)
    {
    }

    /// <summary>Creates a service with explicit access paths, used by tests to isolate one transport.
    /// <para>按显式访问路径创建服务，供测试隔离某一条传输。</para></summary>
    /// <param name="useVendorIoctl">Whether the managed vendor-driver path is enabled.
    /// <para>是否启用托管厂商驱动路径。</para></param>
    /// <param name="useWinUsb">Whether the WinUSB path is enabled. <para>是否启用 WinUSB 路径。</para></param>
    /// <param name="useD2xx">Whether the vendor library may be loaded on demand.
    /// <para>是否允许按需装载厂商库。</para></param>
    internal FtdiEepromService(bool useVendorIoctl, bool useWinUsb, bool useD2xx)
    {
        _useVendorIoctl = useVendorIoctl;
        _useWinUsb = useWinUsb;
        _useD2xx = useD2xx;
    }

    /// <summary>The shared instance used by the host. <para>宿主使用的共享实例。</para></summary>
    public static FtdiEepromService Default => _default.Value;

    /// <inheritdoc />
    public bool IsAvailable => _useVendorIoctl || _useWinUsb || (_useD2xx && FtdiD2xxApi.Instance is not null);

    /// <inheritdoc />
    /// <remarks>
    /// One physical bridge is reported once. The managed vendor path wins when several paths see the
    /// chip: it works while the chip is bound to FTDI's own driver and loads no vendor library, whereas
    /// a row that named WinUSB for such a chip would offer an access that path cannot perform.
    /// <para>同一颗物理桥接芯片只上报一次。多条路径都看到芯片时以托管厂商路径为准：它在芯片绑定 FTDI 自家驱动时
    /// 仍然可用且不装载厂商库；若该行指向 WinUSB，就等于承诺该路径做不到的访问。</para>
    /// </remarks>
    public IReadOnlyList<FtdiDeviceDescriptor> Enumerate()
    {
        List<FtdiDeviceDescriptor> devices = [];
        if (_useVendorIoctl)
        {
            devices.AddRange(EnumerateVendor());
        }

        var api = _useD2xx ? FtdiD2xxApi.Instance : null;
        if (api is not null)
        {
            foreach (var device in api.Enumerate())
            {
                if (device.Family is FtdiChipFamily.Unknown and not FtdiChipFamily.Ft260)
                {
                    continue;
                }

                devices.Add(new FtdiDeviceDescriptor
                {
                    Family = device.Family,
                    VendorId = device.VendorId,
                    ProductId = device.ProductId,
                    SerialNumber = device.SerialNumber,
                    Description = device.Description,
                    AccessPath = FtdiAccessPath.D2xx,
                    D2xxIndex = device.Index
                });
            }
        }

        if (!_useWinUsb)
        {
            return devices;
        }

        var reportedProductPairs = devices.Select(device => (device.VendorId, device.ProductId))
            .ToHashSet();
        foreach (var bridge in EnumerateWinUsb())
        {
            if (reportedProductPairs.Contains((bridge.VendorId, bridge.ProductId)))
            {
                continue;
            }

            devices.Add(bridge);
        }

        return devices;
    }

    /// <inheritdoc />
    public async Task<FtdiEepromImage> ReadAsync(FtdiDeviceDescriptor device,
        CancellationToken cancellationToken = default)
    {
        ArgumentNullException.ThrowIfNull(device);
        return await Task.Run(() =>
        {
            cancellationToken.ThrowIfCancellationRequested();
            using var transport = OpenWithFallback(device, out var reached);
            var info = FtdiChipInfo.For(transport.Family);
            var bytes = ReadAllBytes(transport, info, cancellationToken);
            return CreateImage(reached, info, bytes);
        }, cancellationToken).ConfigureAwait(false);
    }

    /// <inheritdoc />
    public async Task<FtdiEepromWriteResult> WriteAsync(FtdiDeviceDescriptor device,
        IReadOnlyList<byte> bytes, CancellationToken cancellationToken = default)
    {
        ArgumentNullException.ThrowIfNull(device);
        ArgumentNullException.ThrowIfNull(bytes);
        return await Task.Run(() =>
        {
            cancellationToken.ThrowIfCancellationRequested();
            using var transport = OpenWithFallback(device, out _);
            var info = FtdiChipInfo.For(transport.Family);
            var count = Math.Min(bytes.Count, FtdiConstants.MaxEepromBytes);
            transport.EraseAll();
            for (var word = 0; word < count / 2; word++)
            {
                cancellationToken.ThrowIfCancellationRequested();
                var value = (ushort)(bytes[word * 2] | (bytes[(word * 2) + 1] << 8));
                transport.WriteWord(word, value);
            }

            var readBack = ReadAllBytes(transport, info, cancellationToken);
            for (var index = 0; index < count; index++)
            {
                if (readBack[index] != bytes[index])
                {
                    return new FtdiEepromWriteResult
                    {
                        Verified = false,
                        ByteCount = count,
                        MismatchOffset = index,
                        MismatchActual = readBack[index],
                        MismatchExpected = bytes[index]
                    };
                }
            }

            return new FtdiEepromWriteResult { Verified = true, ByteCount = count };
        }, cancellationToken).ConfigureAwait(false);
    }

    /// <inheritdoc />
    public byte[] BuildImage(IReadOnlyList<byte> original, FtdiEepromConfiguration configuration,
        FtdiChipInfo info)
    {
        ArgumentNullException.ThrowIfNull(original);
        ArgumentNullException.ThrowIfNull(configuration);
        ArgumentNullException.ThrowIfNull(info);
        var encoded = FtdiEepromCodec.Encode([.. original], configuration, info);
        FtdiEepromCodec.ApplyChecksum(encoded);
        return encoded;
    }

    /// <inheritdoc />
    public async Task<FtdiEepromWriteResult> WriteUserAreaAsync(FtdiDeviceDescriptor device,
        IReadOnlyList<byte> image, IReadOnlyList<byte> userArea, CancellationToken cancellationToken = default)
    {
        ArgumentNullException.ThrowIfNull(device);
        ArgumentNullException.ThrowIfNull(image);
        ArgumentNullException.ThrowIfNull(userArea);
        var sealedImage = FtdiUserArea.BuildImage([.. image], [.. userArea], FtdiChipInfo.For(device.Family));
        return await WriteAsync(device, sealedImage, cancellationToken).ConfigureAwait(false);
    }

    /// <summary>
    /// Opens the chip through the path recorded on the descriptor and, when that path has gone stale,
    /// re-enumerates the other path and opens the same chip there. A descriptor can name WinUSB from an
    /// earlier scan while the chip is now bound to the vendor driver (or the reverse); retrying by stable
    /// identity keeps such a driver transition from failing the whole read or write.
    /// <para>先按描述记录的路径打开，路径失效时重新枚举另一条路径并打开同一颗芯片。描述可能来自早前扫描而仍指向
    /// WinUSB，但芯片此刻已绑定厂商驱动（反之亦然）；按稳定身份重试可避免这类驱动切换导致整次读写失败。</para>
    /// </summary>
    /// <param name="device">The descriptor to open. <para>要打开的描述。</para></param>
    /// <param name="reached">The descriptor whose path actually served the chip. <para>真正到达芯片的那条路径的描述。</para></param>
    /// <returns>The open transport. <para>已打开的传输。</para></returns>
    private IFtdiEepromTransport OpenWithFallback(FtdiDeviceDescriptor device,
        out FtdiDeviceDescriptor reached)
    {
        try
        {
            reached = device;
            return OpenTransport(device);
        }
        catch (FtdiException primary)
        {
            var alternative = FindOnOtherPath(device);
            if (alternative is null)
            {
                throw;
            }

            try
            {
                reached = alternative;
                return OpenTransport(alternative);
            }
            catch (FtdiException)
            {
                throw primary;
            }
        }
    }

    /// <summary>
    /// Looks for the same physical chip on the path other than the one the descriptor recorded, by
    /// matching the vendor/product pair and the serial the driver reported.
    /// <para>按厂商/产品组合与驱动上报的序列号，在描述所记路径之外的另一条路径上寻找同一颗物理芯片。</para>
    /// </summary>
    private FtdiDeviceDescriptor? FindOnOtherPath(FtdiDeviceDescriptor device)
        => Enumerate().FirstOrDefault(candidate =>
            candidate.AccessPath != device.AccessPath &&
            candidate.VendorId == device.VendorId &&
            candidate.ProductId == device.ProductId &&
            (string.Equals(candidate.SerialNumber, device.SerialNumber, StringComparison.OrdinalIgnoreCase) ||
             string.Equals(StripChannelSuffix(candidate.SerialNumber),
                 StripChannelSuffix(device.SerialNumber), StringComparison.OrdinalIgnoreCase)));

    private IFtdiEepromTransport OpenTransport(FtdiDeviceDescriptor device) => device.AccessPath switch
    {
        FtdiAccessPath.VendorIoctl => OpenVendor(device),
        FtdiAccessPath.D2xx => OpenD2xx(device),
        FtdiAccessPath.WinUsb => OpenWinUsb(device),
        _ => throw new FtdiException("Ftdi.Access.NoPath",
            $"No access path is available for {device.StableKey}.")
    };

    /// <summary>
    /// Opens a chip through the managed vendor protocol. All channels of one bridge share the PnP
    /// instance segment but one channel can be held by another process, so every endpoint of that
    /// instance is tried until one answers instead of trusting the channel recorded in the descriptor.
    /// <para>经托管厂商协议打开芯片。一颗桥接芯片的所有通道共享 PnP 实例段，但其中某个通道可能被其他进程占用，
    /// 因此会逐一尝试该实例的所有端点，而不盲信描述中记录的通道。</para></summary>
    /// <param name="device">The descriptor to open. <para>要打开的描述。</para></param>
    /// <returns>The open transport. <para>已打开的传输。</para></returns>
    private IFtdiEepromTransport OpenVendor(FtdiDeviceDescriptor device)
    {
        if (!_useVendorIoctl || !OperatingSystem.IsWindows())
        {
            throw new FtdiException("Ftdi.Vendor.Unavailable",
                "The managed vendor-driver path is not available on this host.");
        }

        var instance = device.DevicePath is { Length: > 0 } recorded
            ? FtdiVendorIoctl.ParseInstanceId(recorded)
            : null;
        var endpoints = FtdiVendorIoctl.Enumerate()
            .Where(endpoint => endpoint.VendorId == device.VendorId
                && endpoint.ProductId == device.ProductId
                && (instance is null || string.Equals(
                    FtdiVendorIoctl.ParseInstanceId(endpoint.Path), instance,
                    StringComparison.OrdinalIgnoreCase)))
            .OrderBy(endpoint => endpoint.ChannelIndex)
            .ToArray();
        if (endpoints.Length == 0 && device.DevicePath is { Length: > 0 } directPath)
        {
            var endpoint = FtdiVendorIoctl.TryResolveEndpoint(directPath);
            if (endpoint is not null)
            {
                endpoints = [endpoint];
            }
        }

        FtdiException? lastFailure = null;
        foreach (var endpoint in endpoints)
        {
            try
            {
                return new FtdiVendorTransport(endpoint, FtdiVendorIoctl.Open(endpoint));
            }
            catch (FtdiException failure)
            {
                lastFailure = failure;
            }
        }

        throw lastFailure ?? new FtdiException("Ftdi.Device.NotFound",
            $"The device {device.StableKey} is no longer reachable through the vendor driver.");
    }

    private static IFtdiEepromTransport OpenD2xx(FtdiDeviceDescriptor device)
    {
        var api = FtdiD2xxApi.Instance
            ?? throw new FtdiException("Ftdi.D2xx.Unavailable", "The vendor D2XX library is not installed.");
        var match = api.Enumerate().FirstOrDefault(candidate => candidate.Index == device.D2xxIndex
            && string.Equals(candidate.SerialNumber, device.SerialNumber, StringComparison.Ordinal));
        match ??= api.Enumerate().FirstOrDefault(candidate => string.Equals(candidate.SerialNumber,
            device.SerialNumber, StringComparison.Ordinal));
        if (match is null)
        {
            throw new FtdiException("Ftdi.Device.NotFound",
                $"The device {device.StableKey} is no longer attached.");
        }

        return new FtdiD2xxTransport(api, match);
    }

    private static IFtdiEepromTransport OpenWinUsb(FtdiDeviceDescriptor device)
    {
        if (device.DevicePath is not { Length: > 0 } path)
        {
            throw new FtdiException("Ftdi.WinUsb.Unavailable",
                $"No WinUSB path is recorded for {device.StableKey}.");
        }

        var session = CommKit.OpenDeviceSession(filter: new UsbDeviceFilter { DevicePathEquals = path })
            ?? throw new FtdiException("Ftdi.Device.NotFound",
                $"The device {device.StableKey} is no longer reachable over WinUSB; it may still be bound to the vendor driver.");
        return new FtdiWinUsbTransport(session, device.Family, device.SerialNumber, device.Description,
            ownsSession: true);
    }

    /// <summary>
    /// Lists one descriptor per physical bridge reachable through the managed vendor protocol. A
    /// multi-channel chip publishes one interface per channel, all sharing one configuration area; they
    /// are grouped by their PnP instance segment so the UI sees one chip, not one row per port. Opening
    /// each group is part of enumeration because a serial and a trustworthy family come from the driver
    /// identity block rather than from the USB product id.
    /// <para>列出可经托管厂商协议到达的物理桥接芯片，每颗一条描述。多通道芯片会为每个通道发布一个接口，但共享
    /// 同一配置区；按 PnP 实例段归组后界面看到一颗芯片而不是多个串口行。归组时会尝试打开端点，因为序列号与可信
    /// 的芯片系列来自驱动身份块，而不是 USB 产品 ID。</para>
    /// </summary>
    /// <returns>The reachable chips. <para>可到达的芯片。</para></returns>
    private static IReadOnlyList<FtdiDeviceDescriptor> EnumerateVendor()
    {
        if (!OperatingSystem.IsWindows())
        {
            return [];
        }

        List<FtdiDeviceDescriptor> devices = [];
        var groups = FtdiVendorIoctl.Enumerate()
            .GroupBy(endpoint => (endpoint.VendorId, endpoint.ProductId,
                FtdiVendorIoctl.ParseInstanceId(endpoint.Path) ?? endpoint.Path));
        foreach (var group in groups)
        {
            var endpoints = group.OrderBy(endpoint => endpoint.ChannelIndex).ToArray();
            var serial = string.Empty;
            var description = string.Empty;
            var family = endpoints[0].Family;
            var devicePath = endpoints[0].Path;
            foreach (var endpoint in endpoints)
            {
                try
                {
                    using var handle = FtdiVendorIoctl.Open(endpoint);
                    var resolved = FtdiChipInfo.FamilyFromIds(group.Key.VendorId, group.Key.ProductId,
                        handle.ReadWord(3));
                    serial = handle.Serial;
                    description = handle.Description;
                    devicePath = endpoint.Path;
                    family = resolved == FtdiChipFamily.Unknown ? endpoint.Family : resolved;
                    break;
                }
                catch (FtdiException)
                {
                    continue;
                }
            }

            if (serial.Length == 0 && description.Length == 0)
            {
                continue;
            }

            devices.Add(new FtdiDeviceDescriptor
            {
                Family = family,
                VendorId = group.Key.VendorId,
                ProductId = group.Key.ProductId,
                SerialNumber = serial,
                Description = description,
                AccessPath = FtdiAccessPath.VendorIoctl,
                DevicePath = devicePath
            });
        }

        return devices;
    }

    private static string StripChannelSuffix(string serial)
        => serial.Length > 1 && char.IsAsciiLetter(serial[^1]) ? serial[..^1] : serial;

    /// <summary>
    /// Lists the FTDI bridges this application can reach over WinUSB. The enumeration is deliberately
    /// strict: a chip still bound to the vendor driver is reported by the device layer with an empty
    /// device key, and offering a row for it would promise an access the WinUSB path cannot perform, so
    /// only devices the WinUSB stack actually claimed are listed.
    /// <para>列出本应用可经 WinUSB 到达的 FTDI 桥接芯片。枚举刻意从严：仍绑定厂商驱动的芯片由设备层以空设备键
    /// 上报，为它给出一个条目会承诺 WinUSB 路径做不到的访问，因此只列出 WinUSB 栈真正持有的设备。</para>
    /// </summary>
    /// <returns>The chips reachable over WinUSB. <para>可经 WinUSB 到达的芯片。</para></returns>
    private static IReadOnlyList<FtdiDeviceDescriptor> EnumerateWinUsb()
    {
        List<FtdiDeviceDescriptor> devices = [];
        foreach (var device in CommKit.EnumerateDevices(filter: new UsbDeviceFilter
        {
            VendorId = FtdiConstants.VendorId
        }))
        {
            if (!FtdiDeviceRecognizer.IsEepromBridge(device.VendorId, device.ProductId)
                || device.DevicePath.Length == 0
                || device.DeviceKey.Length == 0)
            {
                continue;
            }

            devices.Add(new FtdiDeviceDescriptor
            {
                Family = FtdiDeviceRecognizer.ResolveFamily(device.VendorId, device.ProductId),
                VendorId = device.VendorId,
                ProductId = device.ProductId,
                SerialNumber = device.SerialNumber ?? string.Empty,
                Description = device.DeviceKey,
                AccessPath = FtdiAccessPath.WinUsb,
                DeviceInstanceId = device.DeviceInstanceId,
                DevicePath = device.DevicePath
            });
        }

        return devices;
    }

    private static byte[] ReadAllBytes(IFtdiEepromTransport transport, FtdiChipInfo info,
        CancellationToken cancellationToken)
    {
        var size = DetermineAreaSize(transport, info);
        var bytes = new byte[size];
        for (var word = 0; word < size / 2; word++)
        {
            cancellationToken.ThrowIfCancellationRequested();
            var value = transport.ReadWord(word);
            bytes[word * 2] = (byte)value;
            bytes[(word * 2) + 1] = (byte)(value >> 8);
        }

        return bytes;
    }

    private static int DetermineAreaSize(IFtdiEepromTransport transport, FtdiChipInfo info)
    {
        if (info.ChipTypeByteOffset is not int offset)
        {
            return info.DefaultEepromBytes;
        }

        var chipCode = (byte)transport.ReadWord(offset / 2);
        return FtdiChipInfo.EepromBytesFromChipCode(chipCode) ?? info.DefaultEepromBytes;
    }

    private static FtdiEepromImage CreateImage(FtdiDeviceDescriptor device, FtdiChipInfo info, byte[] bytes)
        => new()
        {
            Device = device,
            ChipInfo = info,
            Bytes = bytes,
            Configuration = FtdiEepromCodec.Decode(bytes, info),
            ChecksumValid = FtdiEepromCodec.IsChecksumValid(bytes),
            ReadAt = DateTimeOffset.Now
        };
}