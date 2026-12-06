using UotanStudio.Tests.TestInfrastructure;
using UotanStudio.WindowsImage.Boot;
using Xunit;

namespace UotanStudio.Tests.WindowsImage;

public sealed class OfflineRegistryHiveTests
{
    [Fact]
    public void OpenWritable_SetValue_ReopensWithValue()
    {
        using var temp = new TempDirectory();
        var path = Path.Combine(temp.Path, "SYSTEM.hive");
        using (var hive = OfflineRegistryHive.Open(path, writable: true))
        {
            using var key = hive.Root.CreateSubKey(@"ControlSet001\Services\UotanTest");
            key.SetValue("Start", 3, DiscUtils.Registry.RegistryValueType.Dword);
            key.SetValue("ImagePath", @"System32\drivers\uotan-test.sys", DiscUtils.Registry.RegistryValueType.String);
        }

        using var reopened = OfflineRegistryHive.Open(path);
        using var service = reopened.Root.OpenSubKey(@"ControlSet001\Services\UotanTest");
        Assert.NotNull(service);
        Assert.Equal(3, service!.GetValue("Start"));
        Assert.Equal(@"System32\drivers\uotan-test.sys", service.GetValue("ImagePath"));
    }
}
