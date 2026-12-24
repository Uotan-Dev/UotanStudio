using System.IO.Compression;
using System.Text;
using UotanStudio.Archive;
using UotanStudio.Core;
using UotanStudio.Firmware.Application.Formats;
using UotanStudio.Firmware.Formats.Cpio;
using UotanStudio.Services;
using UotanStudio.Services.Flash;
using UotanStudio.Services.Workspace.Documents;
using UotanStudio.Tests.TestInfrastructure;
using UotanStudio.UiAbstractions;
using UotanStudio.ViewModels.Editors;
using Xunit;

namespace UotanStudio.Tests.Firmware;

public class AndroidPackageHostPolicyTests
{
    [Theory]
    [InlineData(".apk", true)]
    [InlineData(".APK", true)]
    [InlineData(".xapk", false)]
    [InlineData(".apks", false)]
    [InlineData(".apkm", false)]
    public void IsApkExtension_DistinguishesPlainApk(string extension, bool expected)
    {
        Assert.Equal(expected, DocumentFormatPolicy.IsApkExtension(extension));
    }

    [Theory]
    [InlineData(".xapk", true)]
    [InlineData(".XAPK", true)]
    [InlineData(".apkm", true)]
    [InlineData(".apks", false)]
    [InlineData(".apk", false)]
    public void IsXapkExtension_MatchesXapkAndApkmOnly(string extension, bool expected)
    {
        Assert.Equal(expected, DocumentFormatPolicy.IsXapkExtension(extension));
    }

    [Theory]
    [InlineData(".apks", true)]
    [InlineData(".APKS", true)]
    [InlineData(".xapk", false)]
    [InlineData(".apkm", false)]
    [InlineData(".apk", false)]
    public void IsApksExtension_MatchesApksOnly(string extension, bool expected)
    {
        Assert.Equal(expected, DocumentFormatPolicy.IsApksExtension(extension));
    }

    [Theory]
    [InlineData(".apk", true)]
    [InlineData(".xapk", true)]
    [InlineData(".apks", true)]
    [InlineData(".apkm", true)]
    [InlineData(".zip", false)]
    public void IsAndroidPackageExtension_CoversApkAndPackageSets(string extension, bool expected)
    {
        Assert.Equal(expected, DocumentFormatPolicy.IsAndroidPackageExtension(extension));
    }

    [Theory]
    [InlineData("package.apk", true)]
    [InlineData("package.APK", true)]
    [InlineData("package.apk.1", true)]
    [InlineData("package.xapk", true)]
    [InlineData("package.apks", true)]
    [InlineData("package.apkm", true)]
    [InlineData("package.XAPK", true)]
    [InlineData("package.zip", false)]
    [InlineData("package.1", false)]
    public void IsApplicationPackage_PackageSetExtensions_AreApplicationPackages(string path, bool expected)
    {
        Assert.Equal(expected, DocumentFormatPolicy.IsApplicationPackage(path));
    }

    [Theory]
    [InlineData("sample.xapk")]
    [InlineData("sample.apks")]
    [InlineData("sample.apkm")]
    public void ResolveMode_PackageSetExtension_RoutesToApplicationEditor(string fileName)
    {
        var mode = DocumentFormatPolicy.ResolveMode(fileName);

        Assert.Equal(EditorOpenMode.APP, mode);
    }

    [Fact]
    public void ResolveMode_PlainZip_StaysOutOfApplicationEditor()
    {
        var mode = DocumentFormatPolicy.ResolveMode("bundle.zip");

        Assert.NotEqual(EditorOpenMode.APP, mode);
    }

    [Fact]
    public void ResolveMode_RenamedXapkContent_RoutesToApplicationEditor()
    {
        using var temp = new TempDirectory();
        var path = CreateXapk(temp, "renamed.bin");
        var header = FormatDetector.ReadHeader(path, DocumentFormatPolicy.ContentProbeLength);
        FirmwareFormatRegistry.RegisterAll();
        var detection = FormatDetector.DetectDetailed(path);

        Assert.True(DocumentFormatPolicy.IsApplicationPackage(path));
        Assert.Equal(EditorOpenMode.APP, DocumentFormatPolicy.ResolveMode(path));
        Assert.NotNull(detection);
        Assert.Equal("Android Package Set (XAPK)", detection.Handler.FormatName);
        Assert.Equal(EditorOpenMode.APP, DocumentFormatPolicy.ResolveMode(path, header, detection));
    }

    [Fact]
    public void IsApplicationPackage_PlainZipContent_IsNotAnApplicationPackage()
    {
        using var temp = new TempDirectory();
        var path = Path.Combine(temp.Path, "archive.zip");
        using (var archive = ZipFile.Open(path, ZipArchiveMode.Create))
        {
            using var entry = archive.CreateEntry("readme.txt").Open();
            entry.Write("hello"u8);
        }

        Assert.False(DocumentFormatPolicy.IsApplicationPackage(path));
    }

    [Theory]
    [InlineData(".xapk", "apk.ico")]
    [InlineData(".apks", "apk.ico")]
    [InlineData(".apkm", "apk.ico")]
    public void IconFileFor_PackageSetExtension_UsesApkIcon(string extension, string expected)
    {
        Assert.Equal(expected, FileAssociationService.IconFileFor(extension));
    }

    [Fact]
    public void RecognizedExtensions_IncludePackageSetExtensions()
    {
        Assert.Contains(".xapk", FileAssociationService.RecognizedExtensions);
        Assert.Contains(".apks", FileAssociationService.RecognizedExtensions);
        Assert.Contains(".apkm", FileAssociationService.RecognizedExtensions);
        var specs = FileAssociationService.BuildSpecs([".xapk", ".apks", ".apkm"]);
        Assert.All(new[] { ".xapk", ".apks", ".apkm" }, extension =>
            Assert.Contains(specs, spec => spec.Extension == extension && spec.IconFile == "apk.ico"));
    }

    [Theory]
    [InlineData("demo.xapk", "demo-signed.xapk")]
    [InlineData("demo.apks", "demo-signed.apks")]
    [InlineData("demo.apkm", "demo-signed.apkm")]
    [InlineData("demo.apk", "demo-signed.apk")]
    [InlineData("demo.zip", "demo-signed.apk")]
    [InlineData("", "signed.apk")]
    public void BuildSignedOutputFileName_PreservesPackageSetExtension(string sourcePath, string expected)
    {
        Assert.Equal(expected, APPEditorViewModel.BuildSignedOutputFileName(sourcePath));
    }

    [Theory]
    [InlineData("sample.xapk")]
    [InlineData("sample.apks")]
    [InlineData("sample.apkm")]
    public void ArchiveBrowser_SupportsPackageSetPaths(string path)
    {
        Assert.True(ArchiveBrowser.SupportsPath(path));
    }

    [Fact]
    public void IsSideloadTarget_PackageSetPaths_AreNotSideloadTargets()
    {
        Assert.False(FlashService.IsSideloadTarget("apk", "sample.xapk"));
        Assert.False(FlashService.IsSideloadTarget("apk", "sample.apks"));
        Assert.False(FlashService.IsSideloadTarget("apk", "sample.apkm"));
        Assert.False(FlashService.IsSideloadTarget("apk", "sample.apk"));
        Assert.True(FlashService.IsSideloadTarget("apk", "update.zip"));
        Assert.True(FlashService.IsSideloadTarget("sideload", "sample.apk"));
    }

    private static string CreateXapk(TempDirectory temp, string fileName)
    {
        var innerPath = Path.Combine(temp.Path, "inner.apk");
        using (var inner = ZipFile.Open(innerPath, ZipArchiveMode.Create))
        {
            using var manifest = inner.CreateEntry("AndroidManifest.xml").Open();
            manifest.Write([0x03, 0x00, 0x08, 0x00]);
        }

        var path = Path.Combine(temp.Path, fileName);
        using var outer = ZipFile.Open(path, ZipArchiveMode.Create);
        using (var writer = new StreamWriter(outer.CreateEntry("manifest.json").Open(), new UTF8Encoding(false)))
        {
            writer.Write("""
            {
              "xapk_version": 2,
              "package_name": "com.example.demo",
              "name": "Demo",
              "version_code": "1",
              "version_name": "1.0",
              "split_apks": [
                {"file": "base.apk", "id": "base"}
              ]
            }
            """);
        }

        outer.CreateEntryFromFile(innerPath, "base.apk");
        return path;
    }
}