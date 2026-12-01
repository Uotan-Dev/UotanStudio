using UotanStudio.Comm.Devices.Services;
using Xunit;

namespace UotanStudio.Tests.Devices;

public sealed class DevicePropertyCacheTests
{
    [Fact]
    public void Clear_CachedProperties_RemovesEveryEntry()
    {
        var cache = new DevicePropertyCache();
        cache.Store("device-a", [new KeyValuePair<string, string>("model", "Model A")]);
        cache.Store("device-b", [new KeyValuePair<string, string>("model", "Model B")]);

        cache.Clear();

        Assert.Null(cache.Get("device-a"));
        Assert.Null(cache.Get("device-b"));
    }

    [Fact]
    public void Store_ExistingProperty_DoesNotOverwrite()
    {
        var cache = new DevicePropertyCache();
        cache.Store("device-a", [new KeyValuePair<string, string>("model", "Original")]);

        cache.Store("device-a", [new KeyValuePair<string, string>("model", "Replacement")]);

        Assert.Equal("Original", cache.Get("device-a")!["model"]);
    }
}