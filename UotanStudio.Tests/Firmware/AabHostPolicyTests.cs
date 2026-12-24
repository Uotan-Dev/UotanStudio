using System.IO.Compression;
using System.Text;
using UotanStudio.Archive;
using UotanStudio.Core;
using UotanStudio.Firmware.Application.Formats;
using UotanStudio.Firmware.Formats.Apk;
using UotanStudio.Firmware.Formats.Apk.Signing;
using UotanStudio.Firmware.Formats.Cpio;
using UotanStudio.Services;
using UotanStudio.Services.Devices;
using UotanStudio.Services.Firmware;
using UotanStudio.Services.Flash;
using UotanStudio.Services.Workspace.Documents;
using UotanStudio.Tests.TestInfrastructure;
using UotanStudio.UiAbstractions;
using UotanStudio.ViewModels.Editors;
using UotanStudio.ViewModels.Shell.Devices;
using Xunit;

namespace UotanStudio.Tests.Firmware;

public class AabHostPolicyTests
{
    [Theory]
    [InlineData(".aab", true)]
    [InlineData(".AAB", true)]
    [InlineData(".apk", false)]
    [InlineData(".apks", false)]
    public void IsAabExtension_MatchesAabOnly(string extension, bool expected)
    {
        Assert.Equal(expected, DocumentFormatPolicy.IsAabExtension(extension));
    }

    [Theory]
    [InlineData(".aab", false)]
    [InlineData(".apk", true)]
    [InlineData(".apk.1", false)]
    public void IsApkExtension_DoesNotIncludeAab(string extension, bool expected)
    {
        Assert.Equal(expected, DocumentFormatPolicy.IsApkExtension(extension));
    }

    [Theory]
    [InlineData(".aab", true)]
    [InlineData(".apk", true)]
    [InlineData(".xapk", true)]
    [InlineData(".apks", true)]
    [InlineData(".zip", false)]
    public void IsAndroidPackageExtension_IncludesAab(string extension, bool expected)
    {
        Assert.Equal(expected, DocumentFormatPolicy.IsAndroidPackageExtension(extension));
    }

    [Theory]
    [InlineData("bundle.aab", true)]
    [InlineData("bundle.AAB", true)]
    [InlineData("bundle.apk", true)]
    [InlineData("bundle.zip", false)]
    public void IsApplicationPackage_AabExtension_IsApplicationPackage(string path, bool expected)
    {
        Assert.Equal(expected, DocumentFormatPolicy.IsApplicationPackage(path));
    }

    [Fact]
    public void ResolveMode_AabExtension_RoutesToApplicationEditor()
    {
        Assert.Equal(EditorOpenMode.APP, DocumentFormatPolicy.ResolveMode("bundle.aab"));
    }

    [Fact]
    public void ResolveMode_RenamedAabContent_RoutesToApplicationEditor()
    {
        using var temp = new TempDirectory();
        var path = Path.Combine(temp.Path, "renamed.bin");
        AabTestFixtures.CreateAabFile(path);
        var header = FormatDetector.ReadHeader(path, DocumentFormatPolicy.ContentProbeLength);
        FirmwareFormatRegistry.RegisterAll();
        var detection = FormatDetector.DetectDetailed(path);

        Assert.True(DocumentFormatPolicy.IsApplicationPackage(path));
        Assert.Equal(EditorOpenMode.APP, DocumentFormatPolicy.ResolveMode(path));
        Assert.NotNull(detection);
        Assert.Equal("Android App Bundle (AAB)", detection.Handler.FormatName);
        Assert.Equal(EditorOpenMode.APP, DocumentFormatPolicy.ResolveMode(path, header, detection));
    }

    [Fact]
    public void FileAssociation_Aab_UsesApkIconAndRecognitionWithoutDefaultSelection()
    {
        Assert.Equal("apk.ico", FileAssociationService.IconFileFor(".aab"));
        Assert.Contains(".aab", FileAssociationService.RecognizedExtensions);
        Assert.DoesNotContain(".aab", FileAssociationService.DefaultAssociatedExtensions);
        var specs = FileAssociationService.BuildSpecs([".aab"]);
        Assert.Contains(specs, spec => spec.Extension == ".aab" && spec.IconFile == "apk.ico");
    }

    [Theory]
    [InlineData("demo.aab", "demo-signed.aab")]
    [InlineData("demo.xapk", "demo-signed.xapk")]
    [InlineData("demo.apks", "demo-signed.apks")]
    [InlineData("demo.apkm", "demo-signed.apkm")]
    [InlineData("demo.apk", "demo-signed.apk")]
    public void BuildSignedOutputFileName_AabPreservesExtension(string sourcePath, string expected)
    {
        Assert.Equal(expected, APPEditorViewModel.BuildSignedOutputFileName(sourcePath));
    }

    [Fact]
    public void ArchiveBrowser_SupportsAabPath()
    {
        Assert.True(ArchiveBrowser.SupportsPath("bundle.aab"));
    }

    [Fact]
    public void IsSideloadTarget_Aab_IsNotSideloadTarget()
    {
        Assert.False(FlashService.IsSideloadTarget("apk", "bundle.aab"));
        Assert.False(FlashService.IsSideloadTarget("bundle.aab", "bundle.aab"));
    }

    [Fact]
    public void CanInstall_AabWithOnlineAdbDevice_IsTrue()
    {
        using var temp = new TempDirectory();
        var path = Path.Combine(temp.Path, "bundle.aab");
        AabTestFixtures.CreateAabFile(path);
        using var deviceViewModel = new DeviceViewModel(monitorDevices: false);
        SetDeviceViewModelInstance(deviceViewModel);
        var device = new DeviceInfo(new DetectedDevice
        {
            Key = "usb:adb-aab-host",
            Serial = "AABHOST1",
            Protocol = DeviceProtocolKind.Adb,
            Transport = DeviceTransportKind.Usb,
            State = "device"
        });
        deviceViewModel.Devices.Add(device);
        deviceViewModel.SelectedDevice = device;
        var viewModel = new APPEditorViewModel { FilePath = path };

        Assert.True(viewModel.IsAndroidBundle);
        Assert.True(viewModel.CanInstall);
    }

    [Fact]
    public async Task InstallToSelectedDeviceAsync_AabWithoutDevice_RequestsAdbDeviceInsteadOfRejectingBundle()
    {
        using var temp = new TempDirectory();
        var path = Path.Combine(temp.Path, "bundle.aab");
        AabTestFixtures.CreateAabFile(path);
        using var deviceViewModel = new DeviceViewModel(monitorDevices: false);
        SetDeviceViewModelInstance(deviceViewModel);
        var viewModel = new APPEditorViewModel { FilePath = path };

        Assert.True(viewModel.IsAndroidBundle);
        var result = await viewModel.InstallToSelectedDeviceAsync(TestContext.Current.CancellationToken);

        Assert.False(result.Success);
        Assert.Contains("Select an online ADB device", result.Summary);
        Assert.DoesNotContain("cannot be installed directly", result.Summary, StringComparison.OrdinalIgnoreCase);
    }

    private static void SetDeviceViewModelInstance(DeviceViewModel viewModel)
        => typeof(DeviceViewModel).GetProperty(nameof(DeviceViewModel.Instance))!
            .GetSetMethod(nonPublic: true)!.Invoke(null, [viewModel]);

    [Fact]
    public void IsAndroidBundle_NonAabPackage_IsFalse()
    {
        using var temp = new TempDirectory();
        var path = Path.Combine(temp.Path, "bundle.xapk");
        File.WriteAllBytes(path, []);

        var viewModel = new APPEditorViewModel { FilePath = path };

        Assert.False(viewModel.IsAndroidBundle);
    }

    [Fact]
    public async Task SignApkAsync_Aab_ReportsV1OnlySummaryAndVerifies()
    {
        using var temp = new TempDirectory();
        var cancellationToken = TestContext.Current.CancellationToken;
        var input = Path.Combine(temp.Path, "bundle.aab");
        AabTestFixtures.CreateAabFile(input);
        var output = Path.Combine(temp.Path, "bundle-signed.aab");
        var keysDirectory = Path.Combine(temp.Path, "keys");
        Directory.CreateDirectory(keysDirectory);
        var keyFiles = ApkSigningKeyGenerator.Generate(
            new ApkSigningKeyOptions { CommonName = "Uotan AAB Host Test", KeyType = ApkSigningKeyType.Rsa2048 },
            keysDirectory, "aab-host");

        var result = await FirmwareService.Instance.SignApkAsync(
            input, output, keyFiles.PrivateKeyPath, keyFiles.CertificatePath, cancellationToken: cancellationToken);

        Assert.True(result.Success, result.Summary);
        Assert.Contains("AAB signed (v1)", result.Summary);
        Assert.DoesNotContain("v2", result.Summary);
        Assert.DoesNotContain("v3", result.Summary);
        Assert.True(File.Exists(output));
        var verification = ApkSignatureVerifier.VerifyPackage(output, cancellationToken);
        Assert.Equal(ApkSchemeStatus.Valid, verification.V1);
        Assert.Equal(ApkSchemeStatus.NotPresent, verification.V2);
        Assert.Equal(ApkSchemeStatus.NotPresent, verification.V3);
    }
}

internal static class AabTestFixtures
{
    private const string AndroidNamespace = "http://schemas.android.com/apk/res/android";

    internal const string StandardProbeOutput =
        "arm64-v8a,armeabi-v7a\narm64-v8a\n420\n34\nzh-CN\nzh-CN\n";

    internal static void CreateAabFile(string path, string packageName = "com.example.bundle")
    {
        var directory = Path.GetDirectoryName(path);
        if (!string.IsNullOrEmpty(directory))
        {
            Directory.CreateDirectory(directory);
        }

        File.WriteAllBytes(path, CreateAabBytes(packageName));
    }

    internal static byte[] CreateAabBytes(string packageName = "com.example.bundle")
    {
        using var memory = new MemoryStream();
        using (var archive = new ZipArchive(memory, ZipArchiveMode.Create, leaveOpen: true))
        {
            Write(archive, "BundleConfig.pb", [1, 2, 3]);
            Write(archive, "base/manifest/AndroidManifest.xml", BuildManifest(packageName, includeApplication: true));
            Write(archive, "base/dex/classes.dex", "dex\n035\0"u8.ToArray());
            Write(archive, "base/lib/arm64-v8a/libfixture.so", [1, 2, 3]);
            Write(archive, "base/lib/x86_64/libfixture.so", [4, 5, 6]);
            Write(archive, "runtime/manifest/AndroidManifest.xml", BuildManifest(packageName, includeApplication: false));
            Write(archive, "runtime/dex/classes.dex", "dex\n035\0"u8.ToArray());
        }

        return memory.ToArray();
    }

    internal static string CreateProfileXapk(string path)
    {
        var packageName = "com.example.xapk";
        var splits = new (string File, string? SplitName, string? Abi)[]
        {
            ("base.apk", null, null),
            ("config.arm64_v8a.apk", "config.arm64_v8a", "arm64-v8a"),
            ("config.armeabi_v7a.apk", "config.armeabi_v7a", "armeabi-v7a"),
            ("config.x86_64.apk", "config.x86_64", "x86_64"),
            ("config.xxhdpi.apk", "config.xxhdpi", null),
            ("config.hdpi.apk", "config.hdpi", null),
            ("config.zh.apk", "config.zh", null),
            ("config.en.apk", "config.en", null),
            ("config.v34.apk", "config.v34", null),
            ("config.v35.apk", "config.v35", null)
        };
        var manifestParts = new List<string>(splits.Length);
        var entries = new List<(string Name, byte[] Content)>(splits.Length + 1);
        foreach (var (file, splitName, abi) in splits)
        {
            var id = splitName ?? "base";
            manifestParts.Add($"{{\"file\":\"{file}\",\"id\":\"{id}\"}}");
            entries.Add((file, AndroidPackageTestFixtures.CreateApkBytes(
                packageName: packageName, splitName: splitName, abi: abi)));
        }

        entries.Insert(0, ("manifest.json", Encoding.UTF8.GetBytes(
            "{\"split_apks\":[" + string.Join(',', manifestParts) + "]}")));
        AndroidPackageTestFixtures.CreateZipFile(path, [.. entries]);
        return path;
    }

    internal static string CreateProfileApks(string path)
    {
        var packageName = "com.example.apks";
        AndroidPackageTestFixtures.CreateZipFile(path,
            ("toc.pb", [1, 2, 3]),
            ("splits/base-master.apk", AndroidPackageTestFixtures.CreateApkBytes(packageName: packageName)),
            ("splits/base-arm64_v8a.apk", AndroidPackageTestFixtures.CreateApkBytes(
                packageName: packageName, splitName: "config.arm64_v8a", abi: "arm64-v8a")),
            ("splits/base-x86_64.apk", AndroidPackageTestFixtures.CreateApkBytes(
                packageName: packageName, splitName: "config.x86_64", abi: "x86_64")),
            ("splits/base-xxhdpi.apk", AndroidPackageTestFixtures.CreateApkBytes(
                packageName: packageName, splitName: "config.xxhdpi")),
            ("splits/base-hdpi.apk", AndroidPackageTestFixtures.CreateApkBytes(
                packageName: packageName, splitName: "config.hdpi")),
            ("splits/base-zh.apk", AndroidPackageTestFixtures.CreateApkBytes(
                packageName: packageName, splitName: "config.zh")),
            ("splits/base-en.apk", AndroidPackageTestFixtures.CreateApkBytes(
                packageName: packageName, splitName: "config.en")),
            ("splits/feature-master.apk", AndroidPackageTestFixtures.CreateApkBytes(
                packageName: packageName, splitName: "feature")),
            ("instant/instant-master.apk", AndroidPackageTestFixtures.CreateApkBytes(
                packageName: packageName, splitName: "instant")));
        return path;
    }

    internal static string CreateStandaloneApks(string path)
    {
        var packageName = "com.example.standalone";
        AndroidPackageTestFixtures.CreateZipFile(path,
            ("toc.pb", [1, 2, 3]),
            ("standalones/standalone-x86_64.apk", AndroidPackageTestFixtures.CreateApkBytes(packageName: packageName)),
            ("standalones/standalone-armeabi_v7a.apk", AndroidPackageTestFixtures.CreateApkBytes(packageName: packageName)));
        return path;
    }

    private static byte[] BuildManifest(string packageName, bool includeApplication)
    {
        var rootAttributes = new List<(string Ns, string Name, string Value)>
        {
            ("", "package", packageName),
            (AndroidNamespace, "versionCode", "7"),
            (AndroidNamespace, "versionName", "1.0.0"),
            (AndroidNamespace, "compileSdkVersion", "34")
        };
        var children = new List<byte[]>
        {
            XmlElement("uses-sdk", [
                (AndroidNamespace, "minSdkVersion", "24"),
                (AndroidNamespace, "targetSdkVersion", "34")])
        };
        if (includeApplication)
        {
            children.Add(XmlElement("application", [(AndroidNamespace, "label", "Bundle Test")]));
        }

        return FieldBytes(1, XmlElement("manifest", rootAttributes, children.ToArray()));
    }

    private static byte[] XmlElement(string name, IEnumerable<(string Ns, string Name, string Value)> attributes, params byte[][] children)
    {
        var parts = new List<byte[]> { FieldString(3, name) };
        foreach (var (ns, attributeName, value) in attributes)
        {
            var attributeParts = new List<byte[]>();
            if (ns.Length > 0)
            {
                attributeParts.Add(FieldString(1, ns));
            }

            attributeParts.Add(FieldString(2, attributeName));
            attributeParts.Add(FieldString(3, value));
            parts.Add(FieldBytes(4, Concat([.. attributeParts])));
        }

        foreach (var child in children)
        {
            parts.Add(FieldBytes(5, FieldBytes(1, child)));
        }

        return Concat([.. parts]);
    }

    private static byte[] FieldString(int field, string value)
        => FieldBytes(field, Encoding.UTF8.GetBytes(value));

    private static byte[] FieldBytes(int field, byte[] payload)
        => Concat(Varint((ulong)((field << 3) | 2)), Varint((ulong)payload.Length), payload);

    private static byte[] Varint(ulong value)
    {
        var bytes = new List<byte>();
        while (value >= 0x80)
        {
            bytes.Add((byte)((value & 0x7f) | 0x80));
            value >>= 7;
        }

        bytes.Add((byte)value);
        return [.. bytes];
    }

    private static byte[] Concat(params byte[][] parts)
    {
        using var memory = new MemoryStream();
        foreach (var part in parts)
        {
            memory.Write(part);
        }

        return memory.ToArray();
    }

    private static void Write(ZipArchive archive, string name, byte[] content)
    {
        var entry = archive.CreateEntry(name, CompressionLevel.NoCompression);
        using var output = entry.Open();
        output.Write(content);
    }
}