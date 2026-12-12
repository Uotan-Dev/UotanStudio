using UotanStudio.Comm.Contracts;
using UotanStudio.Comm.Devices.Hosting;
using UotanStudio.Comm.Protocols.Adb.Pairing;
using UotanStudio.Comm.Protocols.Edl;
using UotanStudio.Comm.Protocols.Fastboot;
using UotanStudio.Comm.Protocols.Mtk;
using UotanStudio.Services.Devices;

namespace UotanStudio.Services.Mcp;

/// <summary>Routes embedded MCP device tools through the desktop device manager.<para>把内嵌 MCP 设备工具路由到桌面设备管理器。</para></summary>
public sealed class DesktopDeviceManagerGateway : IDeviceManagerGateway, IBootProtocolGateway
{
    private readonly DeviceMonitorService _monitor = App.DeviceMonitor;

    public IReadOnlyList<UsbDeviceInfo> ListUsbDevices() => _monitor.ListRoutableUsbDevices();

    public IReadOnlyList<(string Serial, string State)> ListAdbTargets() => _monitor.ListAdbTargets();

    public TResult RunAdbService<TResult>(string serial, string service, Func<Stream, TResult> operation,
        CancellationToken cancellationToken = default)
    {
        ArgumentException.ThrowIfNullOrWhiteSpace(serial);
        ArgumentException.ThrowIfNullOrWhiteSpace(service);
        ArgumentNullException.ThrowIfNull(operation);
        return _monitor.RunAdb(RequireUniqueAdbTarget(serial), session =>
        {
            using var stream = session.OpenServiceStream(service);
            return operation(stream);
        }, cancellationToken);
    }

    public void PushAdbFile(string serial, string localPath, string remotePath,
        CancellationToken cancellationToken = default)
    {
        ArgumentException.ThrowIfNullOrWhiteSpace(serial);
        _monitor.PushAdbFileAsync(RequireUniqueAdbTarget(serial), localPath, remotePath, cancellationToken)
            .ConfigureAwait(false).GetAwaiter().GetResult();
    }

    public void PullAdbFile(string serial, string remotePath, string localPath,
        CancellationToken cancellationToken = default)
    {
        ArgumentException.ThrowIfNullOrWhiteSpace(serial);
        ArgumentException.ThrowIfNullOrWhiteSpace(remotePath);
        _monitor.PullAdbFileAsync(RequireUniqueAdbTarget(serial), remotePath, localPath, cancellationToken)
            .ConfigureAwait(false).GetAwaiter().GetResult();
    }

    public TResult RunFastboot<TResult>(string? target, Func<FastbootSession, TResult> operation,
        CancellationToken cancellationToken = default)
    {
        ArgumentNullException.ThrowIfNull(operation);
        var devices = _monitor.Scan().Where(device => device.Protocol == DeviceProtocolKind.Fastboot);
        if (string.IsNullOrWhiteSpace(target))
        {
            var candidates = devices.Take(2).ToArray();
            if (candidates.Length != 1)
            {
                throw new InvalidOperationException("Exactly one Fastboot device must be connected.");
            }

            return _monitor.RunFastboot(candidates[0], operation, cancellationToken);
        }

        var matches = devices
            .Where(device => string.Equals(device.Serial, target, StringComparison.Ordinal) ||
                string.Equals(device.Key, target, StringComparison.Ordinal))
            .Take(2)
            .ToArray();
        if (matches.Length == 0)
        {
            throw new IOException($"No Fastboot device matches target '{target}'.");
        }

        if (matches.Length > 1)
        {
            throw new IOException($"Fastboot target '{target}' is ambiguous.");
        }

        return _monitor.RunFastboot(matches[0], operation, cancellationToken);
    }

    public (string ServiceName, string Password, string Payload) CreateQrPairingSession()
    {
        var credentials = AdbQrPairing.GenerateCredentials();
        return (credentials.ServiceName, credentials.Password, AdbQrPairing.BuildPayload(credentials));
    }

    public async Task<(string Route, string Address)> PairQrWirelessAsync(string serviceName, string password,
        int timeoutSeconds = 180, CancellationToken cancellationToken = default)
    {
        if (timeoutSeconds is < 1 or > MaxPairingWaitSeconds)
        {
            throw new ArgumentOutOfRangeException(nameof(timeoutSeconds),
                $"The QR pairing wait must be between 1 and {MaxPairingWaitSeconds} seconds.");
        }

        var outcome = await _monitor.RunQrPairingAsync(
            new AdbQrPairingCredentials(serviceName, password), progress: null, cancellationToken,
            TimeSpan.FromSeconds(timeoutSeconds)).ConfigureAwait(false);
        return (outcome.Route.ToString(), outcome.Address);
    }

    /// <summary>
    /// Runs one EDL transaction against the live device monitor's own session, so the embedded server
    /// borrows the same endpoint the desktop already owns instead of opening a second implementation.
    /// <para>在活动设备监视器自身的会话上执行一次 EDL 事务，使内嵌服务器借用桌面已持有的同一端点，
    /// 而不是另开一套实现。</para>
    /// </summary>
    /// <param name="target">EDL serial or USB device key; when blank exactly one EDL endpoint must be present.
    /// <para>EDL 序列号或 USB 设备键；为空白时要求恰好存在一个 EDL 端点。</para></param>
    /// <param name="operation">Callback using the borrowed EDL session.
    /// <para>使用借出 EDL 会话的回调。</para></param>
    /// <param name="cancellationToken">Cancels discovery and the transaction.
    /// <para>取消发现与事务。</para></param>
    /// <returns>The value returned by <paramref name="operation"/>.
    /// <para><paramref name="operation"/> 返回的值。</para></returns>
    public Task<TResult> RunEdlAsync<TResult>(string? target,
        Func<EdlSession, CancellationToken, Task<TResult>> operation, CancellationToken cancellationToken)
    {
        ArgumentNullException.ThrowIfNull(operation);
        return _monitor.RunEdlAsync(RequireUniqueTarget(target, DeviceProtocolKind.Edl),
            session => operation(session, cancellationToken), cancellationToken);
    }

    /// <summary>
    /// Runs one MediaTek boot transaction against the live device monitor's own session.
    /// <para>在活动设备监视器自身的会话上执行一次联发科 boot 事务。</para>
    /// </summary>
    /// <param name="target">MTK serial or USB device key; when blank exactly one MTK endpoint must be present.
    /// <para>MTK 序列号或 USB 设备键；为空白时要求恰好存在一个 MTK 端点。</para></param>
    /// <param name="operation">Callback using the borrowed MTK session.
    /// <para>使用借出 MTK 会话的回调。</para></param>
    /// <param name="cancellationToken">Cancels discovery and the transaction.
    /// <para>取消发现与事务。</para></param>
    /// <returns>The value returned by <paramref name="operation"/>.
    /// <para><paramref name="operation"/> 返回的值。</para></returns>
    public Task<TResult> RunMtkAsync<TResult>(string? target,
        Func<MtkSession, CancellationToken, Task<TResult>> operation, CancellationToken cancellationToken)
    {
        ArgumentNullException.ThrowIfNull(operation);
        return _monitor.RunMtkAsync(RequireUniqueTarget(target, DeviceProtocolKind.Mtk),
            session => operation(session, cancellationToken), cancellationToken);
    }

    /// <summary>
    /// Selects the single scanned device of one protocol, as the desktop selects an ADB target.
    /// <para>按桌面选择 ADB 目标的同样方式，选出该协议唯一的已扫描设备。</para>
    /// </summary>
    /// <param name="target">Serial or device key, or blank to require exactly one candidate.
    /// <para>序列号或设备键；空白时要求候选恰好一个。</para></param>
    /// <param name="protocol">Protocol the endpoint must carry. <para>端点必须携带的协议。</para></param>
    /// <returns>The selected device. <para>选中的设备。</para></returns>
    /// <exception cref="InvalidOperationException">No target was given and the candidates are not exactly one.
    /// <para>未给出目标且候选数量不恰好为一。</para></exception>
    /// <exception cref="IOException">No candidate matches the target, or several do.
    /// <para>没有候选匹配该目标，或匹配者不止一个。</para></exception>
    private DetectedDevice RequireUniqueTarget(string? target, DeviceProtocolKind protocol)
    {
        var devices = _monitor.Scan().Where(device => device.Protocol == protocol).ToArray();
        if (string.IsNullOrWhiteSpace(target))
        {
            if (devices.Length != 1)
            {
                throw new InvalidOperationException(
                    $"Exactly one {protocol} device must be connected.");
            }

            return devices[0];
        }

        var matches = devices.Where(device =>
            string.Equals(device.Serial, target, StringComparison.Ordinal) ||
            string.Equals(device.Key, target, StringComparison.Ordinal)).Take(2).ToArray();
        return matches.Length switch
        {
            0 => throw new IOException($"No {protocol} device matches target '{target}'."),
            > 1 => throw new IOException($"{protocol} target '{target}' is ambiguous."),
            _ => matches[0]
        };
    }

    private const int MaxPairingWaitSeconds = 1800;

    /// <summary>
    /// Locates the single ADB device whose serial matches the given identity; matching
    /// is case-sensitive.
    /// <para>在已扫描目标中定位序列号与给定标识唯一匹配的 ADB 设备，匹配区分大小写。</para>
    /// </summary>
    /// <param name="serial">The exact target identity to match.
    /// <para>要匹配的确切目标标识。</para></param>
    /// <returns>The selected ADB device.<para>选中的 ADB 设备。</para></returns>
    /// <exception cref="IOException">No unique scanned target matches the identity.
    /// <para>没有唯一目标与该标识匹配。</para></exception>
    private DetectedDevice RequireUniqueAdbTarget(string serial)
    {
        var matches = _monitor.Scan().Where(device => device.Protocol == DeviceProtocolKind.Adb &&
            string.Equals(device.Serial, serial, StringComparison.Ordinal)).Take(2).ToArray();
        if (matches.Length != 1)
        {
            throw new IOException("The selected ADB target is missing or ambiguous.");
        }

        return matches[0];
    }
}