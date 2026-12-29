namespace UotanStudio.Comm.Transports.Usb.Core;

internal static class UsbArrivalBroadcast
{
    internal static event Action<string>? PathArrived;

    /// <summary>Publishes one arrival path to every subscriber, isolating subscriber failures.
    /// <para>把一条到达路径发布给所有订阅方，并隔离订阅方失败。</para></summary>
    /// <param name="path">The device-interface path from the broadcast.
    /// <para>广播携带的设备接口路径。</para></param>
    internal static void Publish(string path)
    {
        var handlers = PathArrived;
        if (handlers is null || string.IsNullOrWhiteSpace(path))
        {
            return;
        }

        foreach (Action<string> handler in handlers.GetInvocationList())
        {
            try
            {
                handler(path);
            }
            catch (Exception)
            {
            }
        }
    }
}