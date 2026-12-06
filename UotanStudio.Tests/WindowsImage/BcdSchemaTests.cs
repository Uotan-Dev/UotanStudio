using DiscUtils.Registry;
using UotanStudio.Tests.TestInfrastructure;
using UotanStudio.WindowsImage.Boot;
using Xunit;

namespace UotanStudio.Tests.WindowsImage;

public sealed class BcdSchemaTests
{
    [Fact]
    public void TypedElements_RoundTripThroughHive()
    {
        using var temp = new TempDirectory();
        var bcd = CreateHive(temp);
        var objectId = Guid.NewGuid();
        var inherited = Guid.NewGuid();
        var resume = Guid.NewGuid();
        var applicationDevice = new byte[] { 1, 2, 3 };
        var osDevice = new byte[] { 4, 5, 6 };
        var editor = new OfflineBcdEditor(bcd);

        editor.CreateApplicationObject(objectId, "Windows Test", @"\Windows\system32\winload.efi", "en-US", @"C:\Windows", applicationDevice, osDevice);
        editor.SetLoadOptions(objectId, "ignorebootfailure");
        editor.SetKernelPath(objectId, @"\Windows\system32\ntoskrnl.exe");
        editor.SetHalPath(objectId, @"\Windows\system32\hal.dll");
        editor.SetBootDebug(objectId, true);
        editor.SetEmsEnabled(objectId, false);
        editor.SetDebuggerType(objectId, 2);
        editor.SetInheritedObjects(objectId, [inherited]);
        editor.SetRecoverySequence(objectId, [resume, inherited]);
        editor.SetAssociatedResumeObject(objectId, resume);

        var result = editor.GetApplicationObject(objectId);

        Assert.NotNull(result);
        Assert.Equal("Windows Test", result!.Description);
        Assert.Equal("en-US", result.PreferredLocale);
        Assert.Equal(@"C:\Windows", result.SystemRoot);
        Assert.Equal(applicationDevice, result.ApplicationDevice);
        Assert.Equal(osDevice, result.OsDevice);
        Assert.Equal("ignorebootfailure", result.LoadOptions);
        Assert.Equal(@"\Windows\system32\ntoskrnl.exe", result.KernelPath);
        Assert.Equal(@"\Windows\system32\hal.dll", result.HalPath);
        Assert.Equal(resume, result.AssociatedResumeObject);
        Assert.True(editor.GetBootDebug(objectId));
        Assert.False(editor.GetEmsEnabled(objectId));
        Assert.Equal(2, editor.GetDebuggerType(objectId));
        Assert.Equal([inherited], editor.GetInheritedObjects(objectId).ToArray());
        Assert.Equal([resume, inherited], editor.GetRecoverySequence(objectId).ToArray());
    }

    [Fact]
    public void TypedElements_NullValues_ClearElements()
    {
        using var temp = new TempDirectory();
        var bcd = CreateHive(temp);
        var objectId = Guid.NewGuid();
        var editor = new OfflineBcdEditor(bcd);
        editor.CreateApplicationObject(objectId, "Before", @"\Windows\system32\winload.efi", "en-US", @"C:\Windows");
        editor.SetBootDebug(objectId, true);

        editor.SetDescription(objectId, null);
        editor.SetPreferredLocale(objectId, null);
        editor.SetApplicationDevice(objectId, null);
        editor.SetBootDebug(objectId, null);

        Assert.Null(editor.GetDescription(objectId));
        Assert.Null(editor.GetPreferredLocale(objectId));
        Assert.Null(editor.GetApplicationDevice(objectId));
        Assert.Null(editor.GetBootDebug(objectId));
    }

    [Fact]
    public void Session_FailedNewSchemaEdit_RestoresPreviousValues()
    {
        using var temp = new TempDirectory();
        var bcd = CreateHive(temp);
        var objectId = Guid.NewGuid();
        var editor = new OfflineBcdEditor(bcd);
        editor.CreateApplicationObject(objectId, "Before", @"\Windows\system32\winload.efi");
        editor.SetEmsEnabled(objectId, false);

        using (var session = BcdEditSession.Begin(bcd))
        {
            var sessionEditor = session.CreateEditor();
            Assert.Throws<InvalidOperationException>(() => session.Apply(_ =>
            {
                sessionEditor.SetDescription(objectId, "After");
                sessionEditor.SetEmsEnabled(objectId, true);
                throw new InvalidOperationException("simulated failure");
            }));
        }

        Assert.Equal("Before", editor.GetDescription(objectId));
        Assert.False(editor.GetEmsEnabled(objectId));
        Assert.False(File.Exists(bcd + ".cbs-bak"));
    }

    [Fact]
    public void ListObjectInfo_ClassifiesBootManagerObject()
    {
        using var temp = new TempDirectory();
        var bcd = CreateHive(temp);
        var editor = new OfflineBcdEditor(bcd);
        editor.SetBootManagerTimeout(5);
        var bootManagerId = new Guid(BcdElements.BootManagerObject);

        var objects = editor.ListObjectInfo();

        Assert.Contains(new BcdObjectInfo(bootManagerId, BcdObjectKind.BootManager), objects);
    }

    [Fact]
    public void DescribeBoundaries_ReportsUnsupportedSchemaAreas()
    {
        var boundaries = BcdElements.DescribeBoundaries();

        Assert.Contains(boundaries, item => item.Contains("custom action", StringComparison.OrdinalIgnoreCase));
        Assert.Contains(boundaries, item => item.Contains("device descriptors", StringComparison.OrdinalIgnoreCase));
        Assert.Contains(boundaries, item => item.Contains("native bcdedit", StringComparison.OrdinalIgnoreCase));
    }

    private static string CreateHive(TempDirectory temp)
    {
        var bcd = Path.Combine(temp.Path, "BCD");
        using (OfflineRegistryHive.Open(bcd, writable: true))
        {
        }

        using var hive = OfflineRegistryHive.Open(bcd, writable: true);
        using var key = hive.Root.CreateSubKey(string.Join('\\', "Objects", BcdElements.BootManagerObject, "Elements", BcdElements.Timeout));
        key.SetValue("Element", 0, RegistryValueType.Dword);
        return bcd;
    }
}