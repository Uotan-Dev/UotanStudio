using System.IO;
using System.IO.Compression;
using UotanStudio.Core;
using UotanStudio.Firmware.Application.Formats;
using UotanStudio.Services.Workspace.Documents;
using UotanStudio.Tests.TestInfrastructure;
using UotanStudio.UiAbstractions;
using UotanStudio.WindowsImage;
using Xunit;

namespace UotanStudio.Tests.Services;

public class DocumentOpenRoutingTests
{
    private const string PythonSource = "import string\nimport sys \n\nif __name__ == \"__main__\":\n    pass\n";

    [Fact]
    public void ResolveMode_PythonExtensionWithImportStatement_OpensAsText()
    {
        using var temp = new TempDirectory();
        var path = temp.Write("captital.py", PythonSource);
        var header = File.ReadAllBytes(path);

        var extensionOnly = DocumentFormatPolicy.ResolveMode(path);
        var withHeader = DocumentFormatPolicy.ResolveMode(path, header);

        Assert.Equal(EditorOpenMode.Text, extensionOnly);
        Assert.Equal(EditorOpenMode.Text, withHeader);
    }

    [Fact]
    public void ResolveMode_UnknownExtensionWithPythonTextMagic_OpensAsText()
    {
        using var temp = new TempDirectory();
        var path = temp.Write("captital.probe", PythonSource);
        var header = File.ReadAllBytes(path);

        var mode = DocumentFormatPolicy.ResolveMode(path, header);

        Assert.Equal(EditorOpenMode.Text, mode);
    }

    [Fact]
    public void ResolveMode_SonyFtfBundle_RoutesToFirmwareNotFileSystem()
    {
        using var temp = new TempDirectory();
        var path = CreateZipFirmware(temp, "bundle.ftf", "kernel.sin", "system.sin");
        var header = FormatDetector.ReadHeader(path, 65536);
        FirmwareFormatRegistry.RegisterAll();
        var detection = FormatDetector.DetectDetailed(path);

        var extensionOnly = DocumentFormatPolicy.ResolveMode(path);
        var withHeader = DocumentFormatPolicy.ResolveMode(path, header, detection);

        Assert.Equal("Sony FTF", detection!.Handler.FormatName);
        Assert.Equal(EditorOpenMode.Firmware, extensionOnly);
        Assert.Equal(EditorOpenMode.Firmware, withHeader);
    }

    [Fact]
    public void ResolveMode_PlainZipWithoutFirmwareExtension_StaysFileSystem()
    {
        using var temp = new TempDirectory();
        var path = CreateZipFirmware(temp, "bundle.zip", "readme.txt");
        var header = FormatDetector.ReadHeader(path, 65536);
        FirmwareFormatRegistry.RegisterAll();
        var detection = FormatDetector.DetectDetailed(path);

        var withHeader = DocumentFormatPolicy.ResolveMode(path, header, detection);

        Assert.Equal(EditorOpenMode.FileSystem, withHeader);
    }

    [Fact]
    public void ResolveMode_ApkExtension_StaysApplicationPackage()
    {
        using var temp = new TempDirectory();
        var path = CreateZipFirmware(temp, "package.apk", "classes.dex");
        var header = FormatDetector.ReadHeader(path, 65536);
        FirmwareFormatRegistry.RegisterAll();
        var detection = FormatDetector.DetectDetailed(path);

        var extensionOnly = DocumentFormatPolicy.ResolveMode(path);
        var withHeader = DocumentFormatPolicy.ResolveMode(path, header, detection);

        Assert.Equal(EditorOpenMode.APP, extensionOnly);
        Assert.Equal(EditorOpenMode.APP, withHeader);
    }

    [Fact]
    public void ResolveMode_QQRenamedApk_StaysApplicationPackage()
    {
        using var temp = new TempDirectory();
        var path = CreateZipFirmware(temp, "package.apk.1", "classes.dex");
        var header = FormatDetector.ReadHeader(path, 65536);
        FirmwareFormatRegistry.RegisterAll();
        var detection = FormatDetector.DetectDetailed(path);

        var extensionOnly = DocumentFormatPolicy.ResolveMode(path);
        var withHeader = DocumentFormatPolicy.ResolveMode(path, header, detection);

        Assert.True(DocumentFormatPolicy.IsApplicationPackage(path));
        Assert.False(DocumentFormatPolicy.IsApplicationPackage("package.1"));
        Assert.Equal(EditorOpenMode.APP, extensionOnly);
        Assert.Equal(EditorOpenMode.APP, withHeader);
    }

    [Theory]
    [InlineData("install.wim")]
    [InlineData("install.esd")]
    [InlineData("image.img")]
    public void ResolveMode_WindowsImageHeader_RoutesToFirmwareBeforeFileSystem(string fileName)
    {
        using var temp = new TempDirectory();
        var path = temp.WriteBytes(fileName, CreateWimHeader());
        var header = FormatDetector.ReadHeader(path, DocumentFormatPolicy.ContentProbeLength);
        FirmwareFormatRegistry.RegisterAll();
        var detection = FormatDetector.DetectDetailed(path);

        Assert.Equal(WindowsImageKind.Wim, WindowsImageProbe.Detect(header));
        Assert.Equal(EditorOpenMode.Firmware, DocumentFormatPolicy.ResolveMode(path, header, detection));
        if (DocumentFormatPolicy.IsWindowsImageExtension(Path.GetExtension(fileName)))
        {
            Assert.Equal(EditorOpenMode.Firmware, DocumentFormatPolicy.ResolveMode(path));
        }
    }

    [Fact]
    public void WindowsImageProbe_ShortWimHeader_DetectsWimWithoutFileAccess()
    {
        var header = CreateWimHeader();

        Assert.Equal(WindowsImageKind.Wim, WindowsImageProbe.Detect(header));
        Assert.Equal(WindowsImageKind.Unknown, WindowsImageProbe.Detect(header.AsSpan(0, 6)));
    }

    private static byte[] CreateWimHeader()
    {
        var header = new byte[512];
        "MSWIM\0\0"u8.CopyTo(header);
        return header;
    }

    private static string CreateZipFirmware(TempDirectory temp, string fileName, params string[] entryNames)
    {
        var path = System.IO.Path.Combine(temp.Path, fileName);
        using (var archive = ZipFile.Open(path, ZipArchiveMode.Create))
        {
            foreach (var entryName in entryNames)
            {
                using var stream = archive.CreateEntry(entryName).Open();
                stream.Write([0x03, 0x53, 0x49, 0x4E]);
            }
        }

        return path;
    }
}