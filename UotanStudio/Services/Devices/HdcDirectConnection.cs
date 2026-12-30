using UotanStudio.Comm.Contracts;
using UotanStudio.Comm.Devices.Settling;
using UotanStudio.Comm.Protocols.Hdc;
using UotanStudio.Comm.Routing;

namespace UotanStudio.Services.Devices;

internal static class HdcDirectConnection
{
    internal static (HdcSessionHandle Lease, HdcSession Session) Open(
        DeviceMonitorService monitor, DetectedDevice device)
        => HdcDirectSessionPool.Acquire(monitor, device);

    /// <summary>Opens one new authenticated direct HDC session with its own controller lease, without sharing.
    /// <para>打开一条由独立控制器租约持有、不参与共享的全新已认证 HDC 直连会话。</para></summary>
    /// <param name="monitor">The monitor owning the controller lease.<para>持有控制器租约的监视器。</para></param>
    /// <param name="device">The target to open.<para>要打开的目标。</para></param>
    /// <returns>The owned lease and its connected session.<para>所持有的租约与其已连接会话。</para></returns>
    internal static (ISettledDevice Settled, HdcSession Session) OpenFresh(
        DeviceMonitorService monitor, DetectedDevice device)
    {
        if (DebugBridgeRoute.Mode == DebugBridgeRouteMode.ServerOnly)
        {
            throw new IOException(
                "The ServerOnly route mode forbids direct HDC access; open the target through the HDC server.");
        }

        if (DeviceMonitorService.UseHdcServerFor(device))
            throw new IOException("HDC server appeared; direct access is prohibited. Retry through the server.");

        if (device.Transport == DeviceTransportKind.Tcp)
        {
            if (!DebugBridgeNetworkAddress.TrySplitEndpoint(device.Serial, out var host, out var port))
                throw new IOException("A direct HDC network target needs a host:port address.");
            var networkSession = monitor.OpenNetworkHdcSession(host, port);
            try
            {
                networkSession.Connect();
            }
            catch
            {
                networkSession.Dispose();
                throw;
            }

            var endpoint = new DeviceEndpoint
            {
                Source = "hdc-tcp",
                Transport = "hdc-tcp",
                Address = device.Serial,
                DisplayName = device.Serial,
                Serial = device.Serial,
                Protocol = "hdc",
                Route = "direct",
                RouteEpoch = DebugBridgeRoute.Current.Epoch
            };
            var networkLease = monitor.AdoptHdcSession(endpoint, networkSession);
            try
            {
                return (monitor.Controller.SettleLease(networkLease, DeviceSessionKind.Hdc), networkSession);
            }
            catch
            {
                networkLease.DisposeAsync().AsTask().GetAwaiter().GetResult();
                throw;
            }
        }

        var direct = ResolveUsbWithFreshCache(monitor, device);
        if (direct.Transport != DeviceTransportKind.Usb)
            throw new IOException(
                $"HDC USB interface for {device.Serial} is not directly routable; another host may own it.");
        var lease = monitor.Controller.OpenLeaseByKeyAsync(direct.Key, DeviceSessionKind.Hdc)
            .GetAwaiter().GetResult();
        if (lease is null)
        {
            monitor.InvalidateUsbInventoryCache();
            direct = monitor.ResolveDirectUsbDevice(device);
            lease = monitor.Controller.OpenLeaseByKeyAsync(direct.Key, DeviceSessionKind.Hdc)
                .GetAwaiter().GetResult();
        }

        if (lease is null)
            throw new IOException(
                $"HDC USB interface for {device.Serial} ({direct.Key}) could not be opened. "
                + "Stop any other adb/hdc/device toolchain process that may hold the interface, confirm the device is bound "
                + "to WinUSB. "
                + $"无法打开 HDC USB 接口；请停止占用该接口的其它 adb/hdc/设备工具链进程，确认设备绑定 WinUSB。");
        if (!lease.TryGetSession<HdcSession>(out var session))
        {
            lease.DisposeAsync().AsTask().GetAwaiter().GetResult();
            throw new IOException("The device does not expose an HDC interface.");
        }
        try
        {
            session.Connect();
            return (monitor.Controller.SettleLease(lease, DeviceSessionKind.Hdc), session);
        }
        catch
        {
            lease.DisposeAsync().AsTask().GetAwaiter().GetResult();
            throw;
        }
    }

    private static DetectedDevice ResolveUsbWithFreshCache(DeviceMonitorService monitor, DetectedDevice device)
    {
        try
        {
            var direct = monitor.ResolveDirectUsbDevice(device);
            if (direct.Transport == DeviceTransportKind.Usb)
                return direct;
        }
        catch (IOException)
        {
        }

        monitor.InvalidateUsbInventoryCache();
        return monitor.ResolveDirectUsbDevice(device);
    }
}