using UotanStudio.Comm.Devices.Operations;
using UotanStudio.Comm.Devices.Services;
using UotanStudio.Comm.Devices.Settling;
using UotanStudio.Comm.Protocols.Hdc;
using UotanStudio.Comm.Routing;

namespace UotanStudio.Services.Devices;

internal static class HdcDirectSessionPool
{
    private const int IdleRetentionMilliseconds = 60_000;

    private static readonly Lock Gate = new();
    private static readonly Dictionary<string, Entry> Sessions = new(StringComparer.Ordinal);
    private static readonly Dictionary<string, object> OpenGates = new(StringComparer.Ordinal);

    private sealed class Entry(string key, ISettledDevice settled, IDeviceLoan loan, HdcSession session,
        DeviceController controller)
    {
        public string Key { get; } = key;
        public ISettledDevice Settled { get; } = settled;
        public IDeviceLoan Loan { get; } = loan;
        public HdcSession Session { get; } = session;
        public DeviceController Controller { get; } = controller;
        public int References { get; set; } = 1;
        public int Disposed;
        public Timer? IdleTimer { get; set; }
        public bool Discarded { get; set; }
        public bool Alive => !Discarded && Session.IsConnected;
    }

    /// <summary>
    /// Leases the shared direct session for the device, opening it only when no live one exists. Server
    /// ownership is re-checked here so a server that appeared after discovery still wins and direct access
    /// stays fail-closed. The pooled session keeps one claim on its settled device and, after the last borrower
    /// returns, stays reusable for a short idle window before it is released.
    /// <para>租用该设备的共享直连会话，仅在不存在活动会话时才打开。这里会重新校验 server 归属，
    /// 使发现之后出现的 server 仍然优先，直连保持失败即关闭。池内会话对其已稳定设备保持一次认领；最后一个借用方
    /// 归还后，会话在短暂的空闲窗口内仍可复用，随后才释放。</para>
    /// </summary>
    /// <param name="monitor">The monitor owning the controller lease. <para>持有控制器租约的监视器。</para></param>
    /// <param name="device">The HDC target to open directly. <para>要直连打开的 HDC 目标。</para></param>
    /// <returns>The reference handle and the shared session. <para>引用句柄与共享会话。</para></returns>
    /// <exception cref="IOException">ServerOnly mode is fixed, a server now owns the target, or the settled
    /// device could not be borrowed. <para>固定为仅 server 模式、server 现在拥有该目标，或无法借用已稳定设备。</para></exception>
    internal static (HdcSessionHandle Handle, HdcSession Session) Acquire(DeviceMonitorService monitor, DetectedDevice device)
    {
        ArgumentNullException.ThrowIfNull(monitor);
        ArgumentNullException.ThrowIfNull(device);
        if (DebugBridgeRoute.Mode == DebugBridgeRouteMode.ServerOnly)
        {
            throw new IOException(
                "The ServerOnly route mode forbids direct HDC access; open the target through the HDC server.");
        }

        if (DeviceMonitorService.UseHdcServerFor(device))
        {
            throw new IOException("HDC server appeared; direct access is prohibited. Retry through the server.");
        }

        var key = PoolKey(device);
        lock (GateFor(key))
        {
            Entry? replaced = null;
            lock (Gate)
            {
                if (Sessions.TryGetValue(key, out var existing))
                {
                    if (existing.Alive)
                    {
                        existing.References++;
                        existing.IdleTimer?.Dispose();
                        existing.IdleTimer = null;
                        return (HdcSessionHandle.ForDirect(() => Release(existing)), existing.Session);
                    }

                    Sessions.Remove(key);
                    existing.Discarded = true;
                    existing.IdleTimer?.Dispose();
                    existing.IdleTimer = null;
                    replaced = existing;
                }
            }

            if (replaced is not null)
            {
                DisposeEntry(replaced);
            }

            var opened = HdcDirectConnection.OpenFresh(monitor, device);
            if (!monitor.Controller.TryBorrowSettled(opened.Settled.Id, TimeSpan.FromSeconds(30), out var loan) ||
                loan is null)
            {
                monitor.Controller.ReleaseSettledDeviceAsync(opened.Settled).AsTask().GetAwaiter().GetResult();
                throw new IOException(
                    $"The direct HDC session for {device.Serial} could not borrow its settled device.");
            }

            var entry = new Entry(key, opened.Settled, loan, opened.Session, monitor.Controller);
            lock (Gate)
            {
                Sessions[key] = entry;
            }

            return (HdcSessionHandle.ForDirect(() => Release(entry)), entry.Session);
        }
    }

    /// <summary>
    /// Releases every pooled direct HDC session, tearing down active and idle ones alike, so application
    /// shutdown and USB occupancy release hand the interfaces back instead of holding them until the idle window ends.
    /// <para>释放所有池内直连 HDC 会话，活动与空闲会话一并拆除，使应用退出与 USB 占用释放交还接口，
    /// 而不是占用到空闲窗口结束。</para>
    /// </summary>
    internal static void DisposePool()
    {
        string[] keys;
        lock (Gate)
        {
            keys = [.. Sessions.Keys];
        }

        foreach (var key in keys)
        {
            lock (GateFor(key))
            {
                Entry? entry;
                lock (Gate)
                {
                    if (!Sessions.Remove(key, out entry))
                    {
                        continue;
                    }

                    entry.Discarded = true;
                    entry.IdleTimer?.Dispose();
                    entry.IdleTimer = null;
                }

                DisposeEntry(entry);
            }
        }
    }

    private static void Release(Entry entry)
    {
        lock (GateFor(entry.Key))
        {
            var dispose = false;
            lock (Gate)
            {
                if (entry.References > 0)
                {
                    entry.References--;
                }

                if (entry.References == 0)
                {
                    if (entry.Discarded)
                    {
                        dispose = true;
                    }
                    else if (Sessions.TryGetValue(entry.Key, out var current) && ReferenceEquals(current, entry))
                    {
                        if (!entry.Session.IsConnected)
                        {
                            Sessions.Remove(entry.Key);
                            entry.Discarded = true;
                            dispose = true;
                        }
                        else
                        {
                            entry.IdleTimer ??= new Timer(static state => ExpireIdle((Entry)state!), entry,
                                IdleRetentionMilliseconds, Timeout.Infinite);
                        }
                    }
                }
            }

            if (dispose)
            {
                DisposeEntry(entry);
            }
        }
    }

    private static void ExpireIdle(Entry entry)
    {
        lock (GateFor(entry.Key))
        {
            var dispose = false;
            lock (Gate)
            {
                if (!entry.Discarded && entry.References == 0 &&
                    Sessions.TryGetValue(entry.Key, out var current) && ReferenceEquals(current, entry))
                {
                    Sessions.Remove(entry.Key);
                    entry.Discarded = true;
                    dispose = true;
                }
            }

            if (dispose)
            {
                DisposeEntry(entry);
            }
        }
    }

    private static void DisposeEntry(Entry entry)
    {
        if (Interlocked.Exchange(ref entry.Disposed, 1) != 0)
        {
            return;
        }

        entry.IdleTimer?.Dispose();
        entry.IdleTimer = null;
        try
        {
            entry.Controller.ReturnLoan(entry.Loan.Lease);
        }
        catch (Exception ex)
        {
            LogService.Instance.Write(LogLevel.Warn, "DeviceMonitor",
                $"Returning the shared direct HDC session borrow failed: {ex.GetType().Name}: {ex.Message}");
        }

        try
        {
            entry.Controller.ReleaseSettledDeviceAsync(entry.Settled).AsTask().GetAwaiter().GetResult();
        }
        catch (Exception ex)
        {
            LogService.Instance.Write(LogLevel.Warn, "DeviceMonitor",
                $"Releasing the shared direct HDC session failed: {ex.GetType().Name}: {ex.Message}");
        }
    }

    private static object GateFor(string key)
    {
        lock (Gate)
        {
            if (!OpenGates.TryGetValue(key, out var gate))
            {
                gate = new object();
                OpenGates[key] = gate;
            }

            return gate;
        }
    }

    private static string PoolKey(DetectedDevice device) =>
        device.Transport == DeviceTransportKind.Tcp ? "tcp|" + device.Serial : "usb|" + device.Key;
}