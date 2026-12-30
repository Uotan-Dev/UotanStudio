using UotanStudio.Comm.Contracts;
using UotanStudio.Comm.Devices.BringUp;
using UotanStudio.Comm.Devices.Discovery;
using UotanStudio.Comm.Devices.Services;
using UotanStudio.Comm.Knowledge.Ports;
using UotanStudio.Comm.Protocols.Hisi;
using UotanStudio.Comm.Protocols.HisiUpdate;
using UotanStudio.Comm.Transports.Usb.Backend.Windows;

namespace UotanStudio.Services.Devices;

public sealed partial class DeviceMonitorService
{
    private readonly Func<IReadOnlyList<FastBootPort>> _enumerateBootPorts;

    private const string HisiProtocolToken = "hisi";

    private const string HisiUpdateProtocolToken = "hisi-update";

    private static bool IsComPortName(string portName)
        => portName.StartsWith("COM", StringComparison.OrdinalIgnoreCase) && portName.Length > 3 &&
            !portName.AsSpan(3).ContainsAnyExceptInRange('0', '9');

    private static DeviceProtocolKind? KirinPortKind(FastBootPort port)
    {
        if (!IsComPortName(port.PortName))
        {
            return null;
        }

        if (port.Protocol == HisiProtocolToken &&
            UsbProtocolClassifier.ClassifyBootromId(port.VendorId, port.ProductId) == ProtocolId.Hisi)
        {
            return DeviceProtocolKind.Hisi;
        }

        return port.Protocol == HisiUpdateProtocolToken ? DeviceProtocolKind.HisiUpdate : null;
    }

    private void AddHisiSerialPorts(List<DetectedDevice> devices)
    {
        foreach (var port in _enumerateBootPorts())
        {
            if (KirinPortKind(port) is not { } protocol ||
                devices.Any(device => device.Protocol == protocol &&
                    string.Equals(device.BoundSerialPort, port.PortName, StringComparison.OrdinalIgnoreCase)))
            {
                continue;
            }

            devices.Add(new DetectedDevice
            {
                Key = port.PortName,
                Serial = port.PortName,
                PhysicalId = port.DeviceInstanceId,
                Protocol = protocol,
                Transport = DeviceTransportKind.Serial,
                State = "connected",
                VendorId = port.VendorId,
                ProductId = port.ProductId,
            });
        }
    }

    private void RequireCurrentHisiPort(DetectedDevice device)
    {
        var matches = _enumerateBootPorts().Where(port =>
            string.Equals(port.PortName, device.Key, StringComparison.OrdinalIgnoreCase)).Take(2).ToArray();
        if (matches.Length != 1 || KirinPortKind(matches[0]) != device.Protocol || string.IsNullOrWhiteSpace(device.PhysicalId) ||
            !string.Equals(device.PhysicalId, matches[0].DeviceInstanceId, StringComparison.OrdinalIgnoreCase))
        {
            throw new IOException(device.Protocol == DeviceProtocolKind.HisiUpdate
                ? "The selected Kirin USB Update port is missing, ambiguous or reassigned."
                : "The selected Kirin VCOM port is missing, ambiguous or reassigned.");
        }
    }

    private void OnComPortRemoved(string port)
    {
        ForgetMtkProbes(pair => string.Equals(pair.Value.Port, port, StringComparison.OrdinalIgnoreCase));
        _mtkConnections.RemovePort(port);
        _ = HandleHisiPortRemovalAsync(port);
    }

    internal async Task HandleHisiPortRemovalAsync(string port)
    {
        var device = _lastScan?.FirstOrDefault(candidate =>
            candidate.Protocol is DeviceProtocolKind.Hisi or DeviceProtocolKind.HisiUpdate &&
            string.Equals(candidate.BoundSerialPort ?? candidate.Key, port, StringComparison.OrdinalIgnoreCase));
        if (device is null)
        {
            return;
        }

        ScheduleChange();
        var id = device.Endpoint?.Id ?? new DeviceEndpointId(UsbDiscoverySource.SourceName, "Serial", device.Key);
        var sessionKind = device.Protocol == DeviceProtocolKind.HisiUpdate
            ? DeviceSessionKind.HisiUpdate
            : DeviceSessionKind.Hisi;
        var previous = _controller.SettledDevices.SingleOrDefault(candidate => candidate.Id == id &&
            candidate.Kind == sessionKind);
        if (previous is null)
        {
            return;
        }

        try
        {
            await Task.Run(async () =>
            {
                if (_controller.SettledDevices.Contains(previous))
                {
                    await _controller.ReleaseSettledDeviceAsync(previous).ConfigureAwait(false);
                }
            }).ConfigureAwait(false);
        }
        catch (Exception ex) when (ex is not OutOfMemoryException)
        {
            var mode = device.Protocol == DeviceProtocolKind.HisiUpdate ? "USB Update" : "VCOM";
            LogService.Instance.Write(LogLevel.Warn, "DeviceMonitor",
                $"Releasing removed Kirin {mode} port {port} failed: {ex.Message}");
        }
    }

    /// <summary>Run only on the selected Kirin VCOM endpoint, never on another matching board.
    /// <para>仅在所选麒麟 VCOM 端点执行操作，不回退到其他同型设备。</para></summary>
    internal async Task<TResult> RunHisiAsync<TResult>(DetectedDevice device,
        Func<HisiSession, CancellationToken, Task<TResult>> operation, CancellationToken cancellationToken = default)
    {
        ArgumentNullException.ThrowIfNull(device);
        ArgumentNullException.ThrowIfNull(operation);
        if (device.Protocol != DeviceProtocolKind.Hisi)
        {
            throw new ArgumentException("A Kirin VCOM target is required.", nameof(device));
        }

        cancellationToken.ThrowIfCancellationRequested();
        var snapshot = _controller.Snapshot;
        DeviceEndpointId id;
        if (device.Transport == DeviceTransportKind.Serial)
        {
            RequireCurrentHisiPort(device);
            id = new DeviceEndpointId(UsbDiscoverySource.SourceName, "Serial", device.Key);
        }
        else if (device.Transport == DeviceTransportKind.Usb && device.Endpoint is { } endpoint &&
            endpoint.Source == UsbDiscoverySource.SourceName && endpoint.Address == device.Key &&
            endpoint.ProtocolIdentity == ProtocolId.Hisi && snapshot.Endpoints.Contains(endpoint))
        {
            id = endpoint.Id;
        }
        else
        {
            throw new IOException("The selected Kirin VCOM endpoint is no longer present.");
        }

        var settled = _controller.SettledDevices.SingleOrDefault(candidate => candidate.Id == id);
        if (settled is not null)
        {
            if (settled.Kind != DeviceSessionKind.Hisi || settled.Endpoint.ProtocolIdentity != ProtocolId.Hisi ||
                (device.Endpoint is not null && settled.Endpoint != device.Endpoint))
            {
                throw new IOException("The settled endpoint no longer matches the selected Kirin VCOM device.");
            }

            using var borrow = settled.Borrow(SettledBorrowWait, cancellationToken);
            return await RunAsync(borrow.Lease).ConfigureAwait(false);
        }

        await using var lease = device.Transport == DeviceTransportKind.Serial
            ? await _controller.BringUpAsync(new DeviceBringUpSignal
            {
                ProtocolToken = "hisi",
                Kind = DeviceArrivalKind.SerialPort,
                Address = device.Key,
            }, cancellationToken).ConfigureAwait(false) ?? throw new IOException("Cannot open the selected Kirin VCOM port.")
            : await _controller.OpenAsync(snapshot, id, DeviceSessionKind.Hisi, cancellationToken).ConfigureAwait(false);
        return await RunAsync(lease).ConfigureAwait(false);

        Task<TResult> RunAsync(DeviceLease active)
        {
            cancellationToken.ThrowIfCancellationRequested();
            if (device.Transport == DeviceTransportKind.Serial)
            {
                RequireCurrentHisiPort(device);
            }

            if (active.Generation is { } generation && active.Endpoint.UsbInfo is { } info &&
                PhysicalDeviceIdentity.From(info) is { } identity &&
                (!_controller.TryPeekTransportGeneration(identity, out var current) || current != generation))
            {
                throw new IOException("The Kirin VCOM transport has been replaced.");
            }

            if (active.Endpoint.Id != id || !active.TryGetSession<HisiSession>(out var session))
            {
                throw new IOException("The selected endpoint does not expose a Kirin VCOM session.");
            }

            return operation(session, cancellationToken);
        }
    }

    /// <summary>Run only on the selected Kirin USB Update endpoint, never on another matching board.
    /// <para>仅在所选麒麟 USB Update 端点执行操作，不回退到其他同型设备。</para></summary>
    internal async Task<TResult> RunHisiUpdateAsync<TResult>(DetectedDevice device,
        Func<HisiUpdateSession, CancellationToken, Task<TResult>> operation, CancellationToken cancellationToken = default)
    {
        ArgumentNullException.ThrowIfNull(device);
        ArgumentNullException.ThrowIfNull(operation);
        if (device.Protocol != DeviceProtocolKind.HisiUpdate)
        {
            throw new ArgumentException("A Kirin USB Update target is required.", nameof(device));
        }

        cancellationToken.ThrowIfCancellationRequested();
        var snapshot = _controller.Snapshot;
        DeviceEndpointId id;
        if (device.Transport == DeviceTransportKind.Serial)
        {
            RequireCurrentHisiPort(device);
            id = new DeviceEndpointId(UsbDiscoverySource.SourceName, "Serial", device.Key);
        }
        else if (device.Transport == DeviceTransportKind.Usb && device.Endpoint is { } endpoint &&
            endpoint.Source == UsbDiscoverySource.SourceName && endpoint.Address == device.Key &&
            endpoint.ProtocolIdentity == ProtocolId.HisiUpdate && snapshot.Endpoints.Contains(endpoint))
        {
            id = endpoint.Id;
        }
        else
        {
            throw new IOException("The selected Kirin USB Update endpoint is no longer present.");
        }

        var settled = _controller.SettledDevices.SingleOrDefault(candidate => candidate.Id == id);
        if (settled is not null)
        {
            if (settled.Kind != DeviceSessionKind.HisiUpdate || settled.Endpoint.ProtocolIdentity != ProtocolId.HisiUpdate ||
                (device.Endpoint is not null && settled.Endpoint != device.Endpoint))
            {
                throw new IOException("The settled endpoint no longer matches the selected Kirin USB Update device.");
            }

            using var borrow = settled.Borrow(SettledBorrowWait, cancellationToken);
            return await RunAsync(borrow.Lease).ConfigureAwait(false);
        }

        await using var lease = device.Transport == DeviceTransportKind.Serial
            ? await _controller.BringUpAsync(new DeviceBringUpSignal
            {
                ProtocolToken = "hisi-update",
                Kind = DeviceArrivalKind.SerialPort,
                Address = device.Key,
            }, cancellationToken).ConfigureAwait(false) ?? throw new IOException("Cannot open the selected Kirin USB Update port.")
            : await _controller.OpenAsync(snapshot, id, DeviceSessionKind.HisiUpdate, cancellationToken).ConfigureAwait(false);
        return await RunAsync(lease).ConfigureAwait(false);

        Task<TResult> RunAsync(DeviceLease active)
        {
            cancellationToken.ThrowIfCancellationRequested();
            if (device.Transport == DeviceTransportKind.Serial)
            {
                RequireCurrentHisiPort(device);
            }

            if (active.Generation is { } generation && active.Endpoint.UsbInfo is { } info &&
                PhysicalDeviceIdentity.From(info) is { } identity &&
                (!_controller.TryPeekTransportGeneration(identity, out var current) || current != generation))
            {
                throw new IOException("The Kirin USB Update transport has been replaced.");
            }

            if (active.Endpoint.Id != id || !active.TryGetSession<HisiUpdateSession>(out var session))
            {
                throw new IOException("The selected endpoint does not expose a Kirin USB Update session.");
            }

            return operation(session, cancellationToken);
        }
    }
}