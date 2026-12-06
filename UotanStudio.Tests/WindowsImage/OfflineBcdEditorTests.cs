using UotanStudio.Tests.TestInfrastructure;
using UotanStudio.WindowsImage.Boot;
using Xunit;

namespace UotanStudio.Tests.WindowsImage;

public sealed class OfflineBcdEditorTests
{
    [Fact]
    public void SetBootManagerTimeout_WritesBootManagerElement()
    {
        using var temp = new TempDirectory();
        var bcd = Path.Combine(temp.Path, "BCD");
        using (OfflineRegistryHive.Open(bcd, writable: true)) { }

        new OfflineBcdEditor(bcd).SetBootManagerTimeout(15);

        using var hive = OfflineRegistryHive.Open(bcd);
        var path = string.Join((char)92, "Objects", "{9DEA862C-5CDD-4E70-ACC1-F32B344D4795}", "Elements", "25000004");
        using var element = hive.Root.OpenSubKey(path);
        Assert.NotNull(element);
        Assert.Equal(15, element!.GetValue("Element"));
    }
}
