using UotanStudio.Firmware.Application.Formats;
using UotanStudio.Services.Firmware;
using UotanStudio.Tests.TestInfrastructure;
using UotanStudio.ViewModels.Workspace;
using UotanStudio.WindowsImage;
using Xunit;

namespace UotanStudio.Tests.Firmware;

/// <summary>
/// Covers image probing and nested unpacked-image scanning around symbolic links, reparse points,
/// directories and missing paths: such entries must be skipped or reported as unknown without aborting
/// the scan, while regular files keep their existing detection results.
/// <para>覆盖镜像探测与嵌套解包目录扫描对符号链接、重解析点、目录与缺失路径的处理：这些条目必须被跳过或
/// 判为未知且不中断扫描，常规文件保持既有探测结果。</para>
/// </summary>
[Collection("Workspace state")]
public sealed class ImageProbeSymlinkTests : IDisposable
{
    private readonly TempDirectory _temp = new();

    public ImageProbeSymlinkTests() => FirmwareFormatRegistry.RegisterAll();

    public void Dispose() => _temp.Dispose();

    [Fact]
    public void CollectNestedImages_DanglingSymbolicLink_SkipsLinkAndKeepsRegularImages()
    {
        var scanRoot = Path.Combine(_temp.Path, "unpacked");
        var systemDirectory = Path.Combine(scanRoot, "system_a");
        Directory.CreateDirectory(systemDirectory);
        var bootImage = _temp.WriteBytes(Path.Combine("unpacked", "boot.img"), CreateWimHeader());
        var systemImage = _temp.WriteBytes(Path.Combine("unpacked", "system_a", "system.img"), CreateWimHeader());
        _ = _temp.WriteBytes(Path.Combine("unpacked", "system_a", "deep", "nested.img"), CreateWimHeader());
        var danglingLink = Path.Combine(systemDirectory, "adb_keys");
        var linkCreated = TryCreateDanglingSymbolicLink(danglingLink);
        var externalDirectory = Path.Combine(_temp.Path, "external");
        _ = _temp.WriteBytes(Path.Combine("external", "vendor.img"), CreateWimHeader());
        var directoryLink = Path.Combine(scanRoot, "vendor_a");
        var directoryLinkCreated = TryCreateDirectorySymbolicLink(directoryLink, externalDirectory);

        var entries = ImageViewModel.CollectNestedImages(scanRoot,
            path => Path.GetRelativePath(_temp.Path, path).Replace(Path.DirectorySeparatorChar, '/'));

        Assert.Equal(2, entries.Count);
        Assert.Contains(entries, entry => entry.RelativePath == "unpacked/boot.img" && entry.Format == "windows_wim");
        Assert.Contains(entries, entry => entry.RelativePath == "unpacked/system_a/system.img" && entry.Format == "windows_wim");
        Assert.DoesNotContain(entries, entry => entry.DisplayName == "adb_keys");
        Assert.DoesNotContain(entries, entry => entry.DisplayName == "vendor.img");
        Assert.True(File.Exists(bootImage));
        Assert.True(File.Exists(systemImage));
        if (linkCreated)
        {
            Assert.NotEqual(0, (int)(File.GetAttributes(danglingLink) & FileAttributes.ReparsePoint));
        }

        if (directoryLinkCreated)
        {
            Assert.NotEqual(0, (int)(File.GetAttributes(directoryLink) & FileAttributes.ReparsePoint));
        }
    }

    [Fact]
    public void ProbeFormat_AndWindowsImageProbe_DanglingSymbolicLink_ReturnUnknown()
    {
        var linkPath = Path.Combine(_temp.Path, "adb_keys");
        var linkCreated = TryCreateDanglingSymbolicLink(linkPath);

        Assert.Equal(ImageFormatKind.Unknown, ImageInputService.ProbeFormat(linkPath));
        Assert.Equal(ImageFormatKind.Unknown, ImageInputService.ParseFormatLabel(ImageInputService.DetectFormat(linkPath)));
        Assert.Equal(WindowsImageKind.Unknown, WindowsImageProbe.Detect(linkPath));
        if (linkCreated)
        {
            Assert.NotEqual(0, (int)(File.GetAttributes(linkPath) & FileAttributes.ReparsePoint));
        }
    }

    [Fact]
    public void ProbeFormat_AndWindowsImageProbe_MissingOrDirectoryPaths_ReturnUnknown()
    {
        var missingDat = Path.Combine(_temp.Path, "missing.dat");
        var missingWim = Path.Combine(_temp.Path, "install.wim");
        var directory = Path.Combine(_temp.Path, "folder.img");
        Directory.CreateDirectory(directory);

        Assert.Equal(ImageFormatKind.Unknown, ImageInputService.ProbeFormat(missingDat));
        Assert.Equal(ImageFormatKind.Unknown, ImageInputService.ProbeFormat(missingWim));
        Assert.Equal(ImageFormatKind.Unknown, ImageInputService.ProbeFormat(directory));
        Assert.Equal(ImageFormatKind.Unknown, ImageInputService.ParseFormatLabel(ImageInputService.DetectFormat(directory)));
        Assert.Equal(WindowsImageKind.Unknown, WindowsImageProbe.Detect(missingDat));
        Assert.Equal(WindowsImageKind.Unknown, WindowsImageProbe.Detect(missingWim));
        Assert.Equal(WindowsImageKind.Unknown, WindowsImageProbe.Detect(directory));
    }

    [Fact]
    public void ProbeFormat_AndWindowsImageProbe_RegularFiles_PreserveDetection()
    {
        var wim = _temp.WriteBytes("install.wim", CreateWimHeader());
        var esd = _temp.WriteBytes("install.esd", CreateWimHeader());
        var transferList = _temp.Write("system.transfer.list", "1\n0\n0\n");

        Assert.Equal(WindowsImageKind.Wim, WindowsImageProbe.Detect(wim));
        Assert.Equal(WindowsImageKind.Esd, WindowsImageProbe.Detect(esd));
        Assert.Equal(ImageFormatKind.WindowsWim, ImageInputService.ProbeFormat(wim));
        Assert.Equal(ImageFormatKind.WindowsEsd, ImageInputService.ProbeFormat(esd));
        Assert.Equal(ImageFormatKind.Dat, ImageInputService.ProbeFormat(transferList));
        Assert.Equal("dat", ImageInputService.DetectFormat(transferList));
        Assert.Equal(WindowsImageKind.Unknown, WindowsImageProbe.Detect(transferList));
    }

    private static byte[] CreateWimHeader()
    {
        var header = new byte[16];
        "MSWIM\0\0"u8.CopyTo(header);
        return header;
    }

    private static bool TryCreateDanglingSymbolicLink(string linkPath)
    {
        try
        {
            File.CreateSymbolicLink(linkPath, "/product/etc/security/adb_keys");
            return true;
        }
        catch (Exception ex) when (ex is IOException or UnauthorizedAccessException or PlatformNotSupportedException)
        {
            return false;
        }
    }

    private static bool TryCreateDirectorySymbolicLink(string linkPath, string targetPath)
    {
        try
        {
            Directory.CreateSymbolicLink(linkPath, targetPath);
            return true;
        }
        catch (Exception ex) when (ex is IOException or UnauthorizedAccessException or PlatformNotSupportedException)
        {
            return false;
        }
    }
}