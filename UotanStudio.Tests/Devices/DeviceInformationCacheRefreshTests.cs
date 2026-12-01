using UotanStudio.Comm.Transports.Usb.Backend.Windows;
using UotanStudio.Services.Devices;
using Xunit;

namespace UotanStudio.Tests.Devices;

[Collection("USB serial cache")]
public sealed class DeviceInformationCacheRefreshTests
{
    [Fact]
    public void SelectStaticProperties_VolatileDetailsAreNeverCached()
    {
        var properties = new System.Collections.Generic.Dictionary<string, string>(StringComparer.Ordinal)
        {
            ["brand"] = "Example",
            ["model"] = "Example phone",
            ["codename"] = "example",
            ["kernel"] = "5.10.43",
            ["bl"] = "unlocked",
            ["uptime"] = "1d2h3m4s",
            ["batteryText"] = "3.9 V / 250",
            ["batteryLevel"] = "75",
            ["memText"] = "4 GB / 8 GB",
            ["diskText"] = "50%",
        };

        var statics = DevicePropertyReader.SelectStaticProperties(properties);

        Assert.NotNull(statics);
        Assert.DoesNotContain("uptime", statics.Keys);
        Assert.DoesNotContain("batteryText", statics.Keys);
        Assert.DoesNotContain("batteryLevel", statics.Keys);
        Assert.DoesNotContain("memText", statics.Keys);
        Assert.DoesNotContain("diskText", statics.Keys);
    }

    [Fact]
    public void ForceFullRefresh_ClearsDeviceInformationWithoutClearingWindowsIdentityCache()
    {
        const string path = @"\\?\usb#vid_18d1&pid_4ee7&mi_01#7&2c1f0b3a&0&0001#{guid}";
        UsbSerialCache.Clear();
        UsbSerialCache.Remember(path, "instance-1", "SERIAL0001", Environment.TickCount64);
        using var monitor = DeviceMonitorService.Create();

        _ = monitor.ForceFullRefreshAsync();

        Assert.True(UsbSerialCache.TryGet(path, "instance-1", Environment.TickCount64, out var serial));
        Assert.Equal("SERIAL0001", serial);
        UsbSerialCache.Clear();
    }
}