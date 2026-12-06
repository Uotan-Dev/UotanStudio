using DiscUtils.Registry;
using UotanStudio.Tests.TestInfrastructure;
using UotanStudio.WindowsImage.Boot;
using Xunit;

namespace UotanStudio.Tests.WindowsImage;

public sealed class BcdEditorAdvancedTests
{
    [Fact]
    public void BootManagerElements_TypedRoundTrip()
    {
        using var temp = new TempDirectory();
        var bcd = Path.Combine(temp.Path, "BCD");
        using (OfflineRegistryHive.Open(bcd, writable: true))
        {
        }

        var editor = new OfflineBcdEditor(bcd);
        var first = Guid.NewGuid();
        var second = Guid.NewGuid();
        editor.SetBootManagerTimeout(7);
        editor.SetDisplayOrder([first, second]);
        editor.SetBootSequence([second]);
        editor.SetDefaultObject(first);
        editor.SetToolsDisplayOrder([first]);

        Assert.Equal(7, editor.GetBootManagerTimeout());
        Assert.Equal([first, second], editor.GetDisplayOrder().ToArray());
        Assert.Equal([second], editor.GetBootSequence().ToArray());
        Assert.Equal(first, editor.GetDefaultObject());
        Assert.Equal([first], editor.GetToolsDisplayOrder().ToArray());
    }

    [Fact]
    public void CreateApplicationObject_TypedElementsRoundTrip()
    {
        using var temp = new TempDirectory();
        var bcd = Path.Combine(temp.Path, "BCD");
        using (OfflineRegistryHive.Open(bcd, writable: true))
        {
        }

        var objectId = Guid.NewGuid();
        var editor = new OfflineBcdEditor(bcd);
        editor.CreateApplicationObject(objectId, "Windows Test", @"\Windows\system32\winload.efi", "en-US", @"C:\Windows");

        var result = editor.GetApplicationObject(objectId);

        Assert.NotNull(result);
        Assert.Equal(objectId, result!.ObjectId);
        Assert.Equal("Windows Test", result.Description);
        Assert.Equal(@"\Windows\system32\winload.efi", result.ApplicationPath);
        Assert.Equal("en-US", result.PreferredLocale);
        Assert.Equal(@"C:\Windows", result.SystemRoot);
        Assert.Contains(objectId, editor.ListObjects());
    }

    [Fact]
    public void Session_FailedEdit_RestoresHiveFromBackup()
    {
        using var temp = new TempDirectory();
        var bcd = Path.Combine(temp.Path, "BCD");
        using (OfflineRegistryHive.Open(bcd, writable: true))
        {
        }

        new OfflineBcdEditor(bcd).SetBootManagerTimeout(10);

        using (var session = BcdEditSession.Begin(bcd))
        {
            session.CreateEditor().SetBootManagerTimeout(99);
            Assert.Throws<InvalidOperationException>(() => session.Apply(_ => throw new InvalidOperationException("simulated failure")));
        }

        Assert.Equal(10, new OfflineBcdEditor(bcd).GetBootManagerTimeout());
        Assert.False(File.Exists(bcd + ".cbs-bak"));
    }

    [Fact]
    public void Recover_LeftoverBackup_RestoresPreviousHive()
    {
        using var temp = new TempDirectory();
        var bcd = Path.Combine(temp.Path, "BCD");
        using (OfflineRegistryHive.Open(bcd, writable: true))
        {
        }

        new OfflineBcdEditor(bcd).SetBootManagerTimeout(12);
        var backup = bcd + ".cbs-bak";
        File.Copy(bcd, backup, overwrite: true);
        using (var hive = OfflineRegistryHive.Open(bcd, writable: true))
        {
            using var key = hive.Root.CreateSubKey(string.Join('\\', "Objects", BcdElements.BootManagerObject, "Elements", BcdElements.Timeout));
            key.SetValue("Element", 77, RegistryValueType.Dword);
        }

        Assert.True(BcdEditSession.Recover(bcd));

        Assert.Equal(12, new OfflineBcdEditor(bcd).GetBootManagerTimeout());
        Assert.False(File.Exists(backup));
    }

    [Fact]
    public void SetDefaultObject_Null_ClearsElement()
    {
        using var temp = new TempDirectory();
        var bcd = Path.Combine(temp.Path, "BCD");
        using (OfflineRegistryHive.Open(bcd, writable: true))
        {
        }

        var editor = new OfflineBcdEditor(bcd);
        editor.SetDefaultObject(Guid.NewGuid());
        Assert.NotNull(editor.GetDefaultObject());

        editor.SetDefaultObject(null);

        Assert.Null(editor.GetDefaultObject());
    }
}