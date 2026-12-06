using UotanStudio.Tests.TestInfrastructure;
using UotanStudio.WindowsImage.Boot;
using Xunit;

namespace UotanStudio.Tests.WindowsImage;

public sealed class OfflineBootEditorTests
{
    [Fact]
    public void SetSafeMode_WritesSafeBootOptionToSystemHive()
    {
        using var temp = new TempDirectory();
        var path = Path.Combine(temp.Path, "SYSTEM.hive");
        using (OfflineRegistryHive.Open(path, writable: true)) { }
        new OfflineBootEditor(path).SetSafeMode(true, SafeModeKind.Network);

        using var hive = OfflineRegistryHive.Open(path);
        var optionPath = string.Join((char)92, "ControlSet001", "Control", "SafeBoot", "Option");
        using var option = hive.Root.OpenSubKey(optionPath);
        Assert.NotNull(option);
        Assert.Equal(2, option!.GetValue("OptionValue"));
    }

    [Fact]
    public void IsEfiSystemPartition_MatchesStandardGuidOnly()
    {
        Assert.True(OfflineBootEditor.IsEfiSystemPartition(new Guid("C12A7328-F81F-11D2-BA4B-00A0C93EC93B")));
        Assert.False(OfflineBootEditor.IsEfiSystemPartition(Guid.NewGuid()));
    }

}
