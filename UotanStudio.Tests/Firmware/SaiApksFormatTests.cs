using System.Text;
using UotanStudio.Core;
using UotanStudio.Firmware.Application.Formats;
using UotanStudio.Firmware.Formats.Apk;
using UotanStudio.Firmware.Formats.Apks;
using Xunit;

namespace UotanStudio.Tests.Firmware;

[Collection("Workspace state")]
public class SaiApksFormatTests : IDisposable
{
    private readonly string _root;

    public SaiApksFormatTests()
    {
        _root = Path.Combine(Path.GetTempPath(), "uotan-sai-tests-" + Guid.NewGuid().ToString("N"));
        Directory.CreateDirectory(_root);
        FirmwareFormatRegistry.RegisterAll();
    }

    public void Dispose()
    {
        try { Directory.Delete(_root, recursive: true); } catch { }
    }

    [Fact]
    public void DetectKind_SaiApks_ReturnsApksAndDetectsFormat()
    {
        var v1 = Path.Combine(_root, "v1.apks");
        AndroidPackageTestFixtures.CreateZipFile(v1,
            ("meta.sai_v1.json", "{}"u8.ToArray()),
            ("base.apk", AndroidPackageTestFixtures.CreateApkBytes(packageName: "com.example.sai")));
        var v2 = Path.Combine(_root, "v2.apks");
        CreateSaiApks(v2);
        var withToc = Path.Combine(_root, "both.apks");
        AndroidPackageTestFixtures.CreateZipFile(withToc,
            ("toc.pb", [1, 2, 3]),
            ("meta.sai_v2.json", "{}"u8.ToArray()),
            ("base.apk", AndroidPackageTestFixtures.CreateApkBytes(packageName: "com.example.both")));
        var withoutApk = Path.Combine(_root, "no-apk.apks");
        AndroidPackageTestFixtures.CreateZipFile(withoutApk,
            ("meta.sai_v2.json", "{}"u8.ToArray()),
            ("icon.png", [1, 2, 3]));
        var withoutMarker = Path.Combine(_root, "no-marker.apks");
        AndroidPackageTestFixtures.CreateZipFile(withoutMarker,
            ("base.apk", AndroidPackageTestFixtures.CreateApkBytes(packageName: "com.example.nomarker")),
            ("icon.png", [1, 2, 3]));

        Assert.Equal(AndroidPackageKind.Apks, AndroidPackageParser.DetectKind(v1));
        Assert.Equal(AndroidPackageKind.Apks, AndroidPackageParser.DetectKind(v2));
        Assert.Equal(AndroidPackageKind.Apks, AndroidPackageParser.DetectKind(withToc));
        Assert.Equal(AndroidPackageKind.None, AndroidPackageParser.DetectKind(withoutApk));
        Assert.Equal(AndroidPackageKind.None, AndroidPackageParser.DetectKind(withoutMarker));
        Assert.Equal("Android App Bundle Set (APKS)", FormatDetector.Detect(v2)?.FormatName);
    }

    [Fact]
    public void Analyze_SaiV2Apks_FallsBackToSaiMetadataAndRootIcon()
    {
        var icon = new byte[] { 0x89, 0x50, 0x4E, 0x47, 1, 2, 3 };
        var path = Path.Combine(_root, "sai-v2.apks");
        var v2 = """
        {
          "package": "com.example.sai",
          "label": "SAI Label",
          "version_code": 4294967297,
          "version_name": "2.5.0",
          "min_sdk": 23,
          "target_sdk": 34
        }
        """;
        var v1 = """{"package":"com.example.v1","label":"V1 Label","version_code":1,"version_name":"1.0"}""";
        AndroidPackageTestFixtures.CreateZipFile(path,
            ("meta.sai_v2.json", Encoding.UTF8.GetBytes(v2)),
            ("meta.sai_v1.json", Encoding.UTF8.GetBytes(v1)),
            ("icon.png", icon),
            ("base.apk", AndroidPackageTestFixtures.CreateApkBytes()),
            ("split_config.arm64_v8a.apk", AndroidPackageTestFixtures.CreateApkBytes(
                splitName: "config.arm64_v8a", abi: "arm64-v8a")));

        var info = AndroidPackageParser.Analyze(path, null, TestContext.Current.CancellationToken);

        Assert.Equal("Android App Bundle Set (APKS)", info.FormatName);
        Assert.Equal("com.example.sai", info.PackageName);
        Assert.Equal("SAI Label", info.ApplicationName);
        Assert.Equal("2.5.0", info.VersionName);
        Assert.Equal(4294967297, info.VersionCode);
        Assert.Equal(23, info.MinSdkVersion);
        Assert.Equal(34, info.TargetSdkVersion);
        Assert.Equal("icon.png", info.IconPath);
        Assert.Equal(icon, info.IconBytes);
        Assert.Equal(["base.apk", "split_config.arm64_v8a.apk"], info.SplitApkPaths);
    }

    [Fact]
    public void Analyze_SaiV2MissingFields_FallsBackToSaiV1()
    {
        var path = Path.Combine(_root, "sai-v1-fallback.apks");
        var v2 = """{"label":"V2 Label","version_name":"2.0","min_sdk":"23","target_sdk":34}""";
        var v1 = """{"package":"com.example.v1","label":"V1 Label","version_code":"0x10","version_name":"1.0"}""";
        AndroidPackageTestFixtures.CreateZipFile(path,
            ("meta.sai_v2.json", Encoding.UTF8.GetBytes(v2)),
            ("meta.sai_v1.json", Encoding.UTF8.GetBytes(v1)),
            ("icon.png", [9, 8, 7]),
            ("base.apk", AndroidPackageTestFixtures.CreateApkBytes()));

        var info = AndroidPackageParser.Analyze(path, null, TestContext.Current.CancellationToken);

        Assert.Equal("com.example.v1", info.PackageName);
        Assert.Equal("V2 Label", info.ApplicationName);
        Assert.Equal("2.0", info.VersionName);
        Assert.Equal(16, info.VersionCode);
        Assert.Equal(23, info.MinSdkVersion);
        Assert.Equal(34, info.TargetSdkVersion);
        Assert.Equal("icon.png", info.IconPath);
        Assert.Equal(new byte[] { 9, 8, 7 }, info.IconBytes);
    }

    [Fact]
    public void Analyze_BaseApkMetadata_TakesPriorityOverSaiMetadata()
    {
        var path = Path.Combine(_root, "sai-base-priority.apks");
        var v2 = """
        {
          "package": "com.example.sai",
          "label": "SAI Label",
          "version_code": 99,
          "version_name": "9.9",
          "min_sdk": 21,
          "target_sdk": 35
        }
        """;
        AndroidPackageTestFixtures.CreateZipFile(path,
            ("meta.sai_v2.json", Encoding.UTF8.GetBytes(v2)),
            ("icon.png", [1, 2, 3]),
            ("base.apk", AndroidPackageTestFixtures.CreateApkBytes(
                packageName: "com.example.base", versionName: "1.0-base", versionCode: 7,
                minSdk: 24, targetSdk: 33, label: "Base Label")),
            ("split_config.arm64_v8a.apk", AndroidPackageTestFixtures.CreateApkBytes(
                packageName: "com.example.base", splitName: "config.arm64_v8a", abi: "arm64-v8a")));

        var info = AndroidPackageParser.Analyze(path, null, TestContext.Current.CancellationToken);

        Assert.Equal("com.example.base", info.PackageName);
        Assert.Equal("Base Label", info.ApplicationName);
        Assert.Equal("1.0-base", info.VersionName);
        Assert.Equal(7, info.VersionCode);
        Assert.Equal(24, info.MinSdkVersion);
        Assert.Equal(33, info.TargetSdkVersion);
        Assert.Equal("icon.png", info.IconPath);
        Assert.Equal(new byte[] { 1, 2, 3 }, info.IconBytes);
    }

    [Fact]
    public void Analyze_SaiCorruptMeta_FallsBackToBaseApkMetadata()
    {
        var path = Path.Combine(_root, "sai-corrupt.apks");
        AndroidPackageTestFixtures.CreateZipFile(path,
            ("meta.sai_v2.json", "{not-json"u8.ToArray()),
            ("base.apk", AndroidPackageTestFixtures.CreateApkBytes(
                packageName: "com.example.corrupt", versionName: "3.0", versionCode: 30, label: "Corrupt Meta")));

        var info = AndroidPackageParser.Analyze(path, null, TestContext.Current.CancellationToken);

        Assert.Equal("Android App Bundle Set (APKS)", info.FormatName);
        Assert.Equal("com.example.corrupt", info.PackageName);
        Assert.Equal("Corrupt Meta", info.ApplicationName);
        Assert.Equal("3.0", info.VersionName);
        Assert.Equal(30, info.VersionCode);
    }

    [Fact]
    public void Analyze_ApkmV5InfoJson_FallsBackToAppNameAndReleaseVersion()
    {
        var path = Path.Combine(_root, "apkm-v5.apkm");
        var infoJson = """{"pname":"com.example.v5","app_name":"APKM v5 App","release_version":"5.1.0","versioncode":51,"arches":["arm64-v8a"]}""";
        AndroidPackageTestFixtures.CreateZipFile(path,
            ("info.json", Encoding.UTF8.GetBytes(infoJson)),
            ("base.apk", AndroidPackageTestFixtures.CreateApkBytes()),
            ("split_config.arm64_v8a.apk", AndroidPackageTestFixtures.CreateApkBytes(
                splitName: "config.arm64_v8a", abi: "arm64-v8a")));

        var info = AndroidPackageParser.Analyze(path, null, TestContext.Current.CancellationToken);

        Assert.Equal(AndroidPackageKind.Xapk, AndroidPackageParser.DetectKind(path));
        Assert.Equal("Android Package Set (XAPK)", FormatDetector.Detect(path)?.FormatName);
        Assert.Equal("Android Package Set (XAPK)", info.FormatName);
        Assert.Equal("com.example.v5", info.PackageName);
        Assert.Equal("APKM v5 App", info.ApplicationName);
        Assert.Equal("5.1.0", info.VersionName);
        Assert.Equal(51, info.VersionCode);
        Assert.Contains("arm64-v8a", info.Abis);
    }

    [Fact]
    public void Analyze_ApkmInfoJson_PrefersLabelAndVersionNameOverV5Fallbacks()
    {
        var path = Path.Combine(_root, "apkm-legacy.apkm");
        var infoJson = """{"pname":"com.example.legacy","label":"Legacy Label","versionname":"1.2.3","app_name":"V5 Label","release_version":"5.0.0","versioncode":12,"arches":["x86_64"]}""";
        AndroidPackageTestFixtures.CreateZipFile(path,
            ("info.json", Encoding.UTF8.GetBytes(infoJson)),
            ("base.apk", AndroidPackageTestFixtures.CreateApkBytes()));

        var info = AndroidPackageParser.Analyze(path, null, TestContext.Current.CancellationToken);

        Assert.Equal("com.example.legacy", info.PackageName);
        Assert.Equal("Legacy Label", info.ApplicationName);
        Assert.Equal("1.2.3", info.VersionName);
        Assert.Equal(12, info.VersionCode);
        Assert.Contains("x86_64", info.Abis);
    }

    [Fact]
    public async Task UnpackAndPack_SaiApks_PreserveSaiMetaFiles()
    {
        var cancellationToken = TestContext.Current.CancellationToken;
        var handler = new ApksFormatHandler();
        var apks = CreateSaiApks(Path.Combine(_root, "roundtrip.apks"));
        var original = AndroidPackageTestFixtures.ReadEntries(apks);
        var unpacked = Path.Combine(_root, "sai-unpack");

        var unpack = await handler.UnpackAsync(apks, unpacked, cancellationToken: cancellationToken);

        Assert.True(unpack.Success, unpack.Summary);
        foreach (var (name, content) in original)
        {
            Assert.Equal(content, await File.ReadAllBytesAsync(
                Path.Combine(unpacked, name.Replace('/', Path.DirectorySeparatorChar)), cancellationToken));
        }
        var repacked = Path.Combine(_root, "sai-repacked.apks");

        var pack = await handler.PackAsync(unpacked, repacked, cancellationToken);

        Assert.True(pack.Success, pack.Summary);
        var repackedEntries = AndroidPackageTestFixtures.ReadEntries(repacked);
        Assert.Equal(original.Keys.OrderBy(name => name, StringComparer.Ordinal), repackedEntries.Keys.OrderBy(name => name, StringComparer.Ordinal));
        foreach (var (name, content) in original)
        {
            Assert.Equal(content, repackedEntries[name]);
        }
        Assert.Contains("meta.sai_v1.json", repackedEntries.Keys);
        Assert.Contains("meta.sai_v2.json", repackedEntries.Keys);
        Assert.Contains("icon.png", repackedEntries.Keys);
    }

    [Fact]
    public async Task Pack_SaiDirectoryWithoutToc_AcceptsSaiMetaAndRejectsMissingMarkers()
    {
        var cancellationToken = TestContext.Current.CancellationToken;
        var handler = new ApksFormatHandler();
        var v2Directory = Path.Combine(_root, "pack-sai-v2");
        Directory.CreateDirectory(v2Directory);
        File.WriteAllBytes(Path.Combine(v2Directory, "meta.sai_v2.json"), "{}"u8.ToArray());
        File.WriteAllBytes(Path.Combine(v2Directory, "base.apk"),
            AndroidPackageTestFixtures.CreateApkBytes(packageName: "com.example.sai"));
        var v2Output = Path.Combine(_root, "packed-sai-v2.apks");

        var v2Result = await handler.PackAsync(v2Directory, v2Output, cancellationToken);

        Assert.True(v2Result.Success, v2Result.Summary);
        var v2Entries = AndroidPackageTestFixtures.ReadEntries(v2Output);
        Assert.Contains("meta.sai_v2.json", v2Entries.Keys);
        Assert.Contains("base.apk", v2Entries.Keys);
        var v1Directory = Path.Combine(_root, "pack-sai-v1");
        Directory.CreateDirectory(v1Directory);
        File.WriteAllBytes(Path.Combine(v1Directory, "meta.sai_v1.json"), "{}"u8.ToArray());
        File.WriteAllBytes(Path.Combine(v1Directory, "base.apk"),
            AndroidPackageTestFixtures.CreateApkBytes(packageName: "com.example.sai"));
        var v1Output = Path.Combine(_root, "packed-sai-v1.apks");

        var v1Result = await handler.PackAsync(v1Directory, v1Output, cancellationToken);

        Assert.True(v1Result.Success, v1Result.Summary);
        var missingDirectory = Path.Combine(_root, "pack-missing-marker");
        Directory.CreateDirectory(missingDirectory);
        File.WriteAllBytes(Path.Combine(missingDirectory, "base.apk"),
            AndroidPackageTestFixtures.CreateApkBytes(packageName: "com.example.nomarker"));
        var missingOutput = Path.Combine(_root, "packed-missing.apks");

        var missingResult = await handler.PackAsync(missingDirectory, missingOutput, cancellationToken);

        Assert.False(missingResult.Success);
        Assert.StartsWith("APKS pack failed:", missingResult.Summary);
        Assert.Contains("meta.sai_v1.json", missingResult.Summary);
        Assert.False(File.Exists(missingOutput));
        var withoutApkDirectory = Path.Combine(_root, "pack-sai-no-apk");
        Directory.CreateDirectory(withoutApkDirectory);
        File.WriteAllBytes(Path.Combine(withoutApkDirectory, "meta.sai_v2.json"), "{}"u8.ToArray());
        var withoutApkOutput = Path.Combine(_root, "packed-no-apk.apks");

        var withoutApkResult = await handler.PackAsync(withoutApkDirectory, withoutApkOutput, cancellationToken);

        Assert.False(withoutApkResult.Success);
        Assert.StartsWith("APKS pack failed:", withoutApkResult.Summary);
        Assert.False(File.Exists(withoutApkOutput));
    }

    private static string CreateSaiApks(string path)
    {
        var v2 = """
        {
          "package": "com.example.sai",
          "label": "SAI Label",
          "version_code": 42,
          "version_name": "4.2.0",
          "min_sdk": 23,
          "target_sdk": 34
        }
        """;
        var v1 = """{"package":"com.example.sai","label":"SAI Label","version_code":41,"version_name":"4.1.0"}""";
        AndroidPackageTestFixtures.CreateZipFile(path,
            ("meta.sai_v2.json", Encoding.UTF8.GetBytes(v2)),
            ("meta.sai_v1.json", Encoding.UTF8.GetBytes(v1)),
            ("icon.png", [0x89, 0x50, 0x4E, 0x47, 4, 5, 6]),
            ("base.apk", AndroidPackageTestFixtures.CreateApkBytes()),
            ("split_config.arm64_v8a.apk", AndroidPackageTestFixtures.CreateApkBytes(
                splitName: "config.arm64_v8a", abi: "arm64-v8a")));
        return path;
    }
}