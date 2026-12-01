namespace UotanStudio.Comm.Transports.Usb.Core;

internal sealed class CompositeUsbDeviceMonitor(params IDisposable[] monitors) : IDisposable
{
    public void Dispose()
    {
        foreach (var monitor in monitors)
        {
            monitor.Dispose();
        }
    }
}