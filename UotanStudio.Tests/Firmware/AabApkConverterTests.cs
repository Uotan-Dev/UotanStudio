using System.Globalization;
using System.IO.Compression;
using System.Text;
using UotanStudio.Core;
using UotanStudio.Firmware.Application.Formats;
using UotanStudio.Firmware.Formats.Apk;
using UotanStudio.Firmware.Formats.Apk.Signing;
using UotanStudio.Firmware.Formats.Arsc;
using UotanStudio.Firmware.Formats.AXml;
using Xunit;

namespace UotanStudio.Tests.Firmware;

[Collection("Workspace state")]
public class AabApkConverterTests : IDisposable
{
    private const string AndroidNamespace = "http://schemas.android.com/apk/res/android";
    private readonly string _root;

    public AabApkConverterTests()
    {
        _root = Path.Combine(Path.GetTempPath(), "uotan-aab-converter-tests-" + Guid.NewGuid().ToString("N"));
        Directory.CreateDirectory(_root);
        FirmwareFormatRegistry.RegisterAll();
    }

    public void Dispose()
    {
        try { Directory.Delete(_root, recursive: true); } catch { }
    }

    [Fact]
    public void ParseGetpropOutput_ValidProbeOutput_ParsesProfileInOrder()
    {
        var output = "arm64-v8a,armeabi-v7a,armeabi\r\narm64-v8a\r\n480\r\n34\r\nzh-CN\r\nen-US\r\n";

        var profile = AndroidDeviceProfile.ParseGetpropOutput(output);

        Assert.Equal(["arm64-v8a", "armeabi-v7a", "armeabi"], profile.SupportedAbis);
        Assert.Equal(480, profile.DensityDpi);
        Assert.Equal(34, profile.SdkVersion);
        Assert.Equal(["zh-cn", "zh", "en-us", "en"], profile.Languages);
        Assert.Equal("getprop ro.product.cpu.abilist; getprop ro.product.cpu.abi; getprop ro.sf.lcd_density; getprop ro.build.version.sdk; getprop persist.sys.locale; getprop ro.product.locale", AndroidDeviceProfile.GetpropProbeCommand);
    }

    [Fact]
    public void ParseGetpropOutput_EmptyAbiList_FallsBackToSingleAbiAndKeepsEmptyLocales()
    {
        var output = "\narmeabi-v7a\n320\n33\n\n\n";

        var profile = AndroidDeviceProfile.ParseGetpropOutput(output);

        Assert.Equal(["armeabi-v7a"], profile.SupportedAbis);
        Assert.Equal(320, profile.DensityDpi);
        Assert.Equal(33, profile.SdkVersion);
        Assert.Empty(profile.Languages);
    }

    [Fact]
    public void ParseGetpropOutput_InvalidOrEmptyOutput_ReturnsUnknown()
    {
        Assert.Same(AndroidDeviceProfile.Unknown, AndroidDeviceProfile.ParseGetpropOutput(null));
        Assert.Same(AndroidDeviceProfile.Unknown, AndroidDeviceProfile.ParseGetpropOutput(string.Empty));
        Assert.Same(AndroidDeviceProfile.Unknown, AndroidDeviceProfile.ParseGetpropOutput("arm64-v8a\n480\n34"));
        Assert.Same(AndroidDeviceProfile.Unknown, AndroidDeviceProfile.ParseGetpropOutput("arm64-v8a\n\nnot-a-number\n34\nen-US\nen-US"));
        Assert.Same(AndroidDeviceProfile.Unknown, AndroidDeviceProfile.ParseGetpropOutput("arm64-v8a\n\n480\nnot-a-number\nen-US\nen-US"));
        Assert.Same(AndroidDeviceProfile.Unknown, AndroidDeviceProfile.ParseGetpropOutput("\n\n\n\n\n"));
    }

    [Fact]
    public async Task ExtractInstallableApks_XapkWithDeviceProfile_FiltersConfigSplits()
    {
        var cancellationToken = TestContext.Current.CancellationToken;
        var splits = new (string File, string? SplitName, string? Abi)[]
        {
            ("base.apk", null, null),
            ("config.arm64_v8a.apk", "config.arm64_v8a", "arm64-v8a"),
            ("config.x86_64.apk", "config.x86_64", "x86_64"),
            ("config.zh.apk", "config.zh", null),
            ("config.en.apk", "config.en", null),
            ("config.hdpi.apk", "config.hdpi", null),
            ("config.xxhdpi.apk", "config.xxhdpi", null),
            ("config.v34.apk", "config.v34", null),
            ("config.v33.apk", "config.v33", null),
            ("config.anydpi.apk", "config.anydpi", null),
            ("config.ldrtl.apk", "config.ldrtl", null),
            ("legacy_split_config.x86_64.apk", null, "x86_64"),
            ("legacy_split_config.arm64-v8a.apk", null, "arm64-v8a")
        };
        var splitJson = string.Join(",", splits.Select(split => "{\"file\":\"" + split.File + "\",\"id\":\"" + split.SplitName + "\"}"));
        var xapk = Path.Combine(_root, "filter.xapk");
        var entries = new List<(string Name, byte[] Content)>
        {
            ("manifest.json", Encoding.UTF8.GetBytes("{\"package_name\":\"com.example.xapk\",\"split_apks\":[" + splitJson + "]}"))
        };
        foreach (var split in splits)
        {
            entries.Add((split.File, AndroidPackageTestFixtures.CreateApkBytes(packageName: "com.example.xapk", splitName: split.SplitName, abi: split.Abi)));
        }
        AndroidPackageTestFixtures.CreateZipFile(xapk, entries.ToArray());
        var profile = new AndroidDeviceProfile
        {
            SupportedAbis = ["arm64-v8a"],
            DensityDpi = 480,
            Languages = ["zh-cn", "zh"],
            SdkVersion = 33
        };

        var filtered = await AndroidPackageInstaller.ExtractInstallableApksAsync(xapk, Path.Combine(_root, "filtered"), profile, null, cancellationToken);
        var unfiltered = await AndroidPackageInstaller.ExtractInstallableApksAsync(xapk, Path.Combine(_root, "unfiltered"), cancellationToken);

        Assert.Equal(
            ["base.apk", "config.arm64_v8a.apk", "config.zh.apk", "config.xxhdpi.apk", "config.v33.apk", "config.anydpi.apk", "config.ldrtl.apk"],
            filtered.Select(Path.GetFileName));
        Assert.Equal(splits.Select(split => split.File), unfiltered.Select(Path.GetFileName));
        foreach (var path in filtered)
        {
            Assert.True(File.Exists(path), path);
        }
    }

    [Fact]
    public async Task ExtractInstallableApks_XapkEmptySplitFallsBackToFilenameConfigTokensAndPrefersManifestSplit()
    {
        var cancellationToken = TestContext.Current.CancellationToken;
        var legacy = Path.Combine(_root, "tier1-style.xapk");
        AndroidPackageTestFixtures.CreateZipFile(legacy,
            ("manifest.json", """{"package_name":"com.example.xapk","split_apks":[{"file":"base.apk","id":"base"},{"file":"tier1_split_config.arm64-v8a.apk","id":"config.arm64-v8a"},{"file":"tier1_split_config.x86.apk","id":"config.x86"}]}"""u8.ToArray()),
            ("base.apk", AndroidPackageTestFixtures.CreateApkBytes(packageName: "com.example.xapk")),
            ("tier1_split_config.arm64-v8a.apk", AndroidPackageTestFixtures.CreateApkBytes(packageName: "com.example.xapk", abi: "arm64-v8a")),
            ("tier1_split_config.x86.apk", AndroidPackageTestFixtures.CreateApkBytes(packageName: "com.example.xapk", abi: "x86")));
        var armProfile = new AndroidDeviceProfile { SupportedAbis = ["arm64-v8a"], DensityDpi = 0, Languages = [], SdkVersion = 0 };
        var x86Profile = new AndroidDeviceProfile { SupportedAbis = ["x86"], DensityDpi = 0, Languages = [], SdkVersion = 0 };

        var arm = await AndroidPackageInstaller.ExtractInstallableApksAsync(legacy, Path.Combine(_root, "tier1-arm"), armProfile, null, cancellationToken);
        var x86 = await AndroidPackageInstaller.ExtractInstallableApksAsync(legacy, Path.Combine(_root, "tier1-x86"), x86Profile, null, cancellationToken);
        var all = await AndroidPackageInstaller.ExtractInstallableApksAsync(legacy, Path.Combine(_root, "tier1-all"), cancellationToken);

        Assert.Equal(["base.apk", "tier1_split_config.arm64-v8a.apk"], arm.Select(Path.GetFileName));
        Assert.Equal(["base.apk", "tier1_split_config.x86.apk"], x86.Select(Path.GetFileName));
        Assert.Equal(["base.apk", "tier1_split_config.arm64-v8a.apk", "tier1_split_config.x86.apk"], all.Select(Path.GetFileName));

        var priority = Path.Combine(_root, "manifest-priority.xapk");
        AndroidPackageTestFixtures.CreateZipFile(priority,
            ("manifest.json", """{"package_name":"com.example.xapk","split_apks":[{"file":"base.apk","id":"base"},{"file":"tier1_split_config.x86.apk","id":"config.arm64_v8a"}]}"""u8.ToArray()),
            ("base.apk", AndroidPackageTestFixtures.CreateApkBytes(packageName: "com.example.xapk")),
            ("tier1_split_config.x86.apk", AndroidPackageTestFixtures.CreateApkBytes(packageName: "com.example.xapk", splitName: "config.arm64_v8a", abi: "arm64-v8a")));

        var priorityArm = await AndroidPackageInstaller.ExtractInstallableApksAsync(priority, Path.Combine(_root, "priority-arm"), armProfile, null, cancellationToken);
        var priorityX86 = await AndroidPackageInstaller.ExtractInstallableApksAsync(priority, Path.Combine(_root, "priority-x86"), x86Profile, null, cancellationToken);

        Assert.Equal(["base.apk", "tier1_split_config.x86.apk"], priorityArm.Select(Path.GetFileName));
        Assert.Equal(["base.apk"], priorityX86.Select(Path.GetFileName));
    }

    [Fact]
    public async Task ExtractInstallableApks_ApksWithDeviceProfile_KeepsMastersExcludesInstantAndFiltersConfigs()
    {
        var cancellationToken = TestContext.Current.CancellationToken;
        var apks = Path.Combine(_root, "filter.apks");
        AndroidPackageTestFixtures.CreateZipFile(apks,
            ("toc.pb", [1, 2, 3]),
            ("splits/base-master.apk", AndroidPackageTestFixtures.CreateApkBytes(packageName: "com.example.apks")),
            ("splits/feature.apk", AndroidPackageTestFixtures.CreateApkBytes(packageName: "com.example.apks", splitName: "feature")),
            ("splits/config.arm64_v8a.apk", AndroidPackageTestFixtures.CreateApkBytes(packageName: "com.example.apks", splitName: "config.arm64_v8a", abi: "arm64-v8a")),
            ("splits/config.x86_64.apk", AndroidPackageTestFixtures.CreateApkBytes(packageName: "com.example.apks", splitName: "config.x86_64", abi: "x86_64")),
            ("splits/config.zh.apk", AndroidPackageTestFixtures.CreateApkBytes(packageName: "com.example.apks", splitName: "config.zh")),
            ("splits/config.en.apk", AndroidPackageTestFixtures.CreateApkBytes(packageName: "com.example.apks", splitName: "config.en")),
            ("splits/config.mdpi.apk", AndroidPackageTestFixtures.CreateApkBytes(packageName: "com.example.apks", splitName: "config.mdpi")),
            ("splits/custom-arm64.apk", CreateCustomApkBytes(("", "package", "com.example.apks"), ("", "split", "arm64_v8a"), ("", "configForSplit", "feature"))),
            ("splits/custom-x86.apk", CreateCustomApkBytes(("", "package", "com.example.apks"), ("", "split", "x86_64"), ("", "configForSplit", "feature"))),
            ("instant/instant-base.apk", AndroidPackageTestFixtures.CreateApkBytes(packageName: "com.example.apks", splitName: "instant-base")));
        var profile = new AndroidDeviceProfile
        {
            SupportedAbis = ["arm64-v8a"],
            DensityDpi = 320,
            Languages = ["en-us", "en"],
            SdkVersion = 33
        };

        var result = await AndroidPackageInstaller.ExtractInstallableApksAsync(apks, Path.Combine(_root, "filtered-apks"), profile, null, cancellationToken);

        Assert.Equal(
            ["base-master.apk", "feature.apk", "config.arm64_v8a.apk", "config.en.apk", "config.mdpi.apk", "custom-arm64.apk"],
            result.Select(Path.GetFileName));
        Assert.False(File.Exists(Path.Combine(_root, "filtered-apks", "instant", "instant-base.apk")));
    }

    [Fact]
    public async Task ExtractInstallableApks_ApksStandaloneAndUniversal_UsesDeviceAbiOrderWithProfile()
    {
        var cancellationToken = TestContext.Current.CancellationToken;
        var standalone = Path.Combine(_root, "standalone.apks");
        AndroidPackageTestFixtures.CreateZipFile(standalone,
            ("toc.pb", [1, 2, 3]),
            ("standalones/app-x86.apk", AndroidPackageTestFixtures.CreateApkBytes(packageName: "com.example.standalone", abi: "x86")),
            ("standalones/app-arm64-v8a.apk", AndroidPackageTestFixtures.CreateApkBytes(packageName: "com.example.standalone", abi: "arm64-v8a")));
        var profile = new AndroidDeviceProfile { SupportedAbis = ["x86", "arm64-v8a"], DensityDpi = 0, Languages = [], SdkVersion = 0 };

        var withProfile = await AndroidPackageInstaller.ExtractInstallableApksAsync(standalone, Path.Combine(_root, "standalone-profile"), profile, null, cancellationToken);
        var withoutProfile = await AndroidPackageInstaller.ExtractInstallableApksAsync(standalone, Path.Combine(_root, "standalone-default"), cancellationToken);
        var universal = Path.Combine(_root, "universal.apks");
        AndroidPackageTestFixtures.CreateZipFile(universal,
            ("toc.pb", [1, 2, 3]),
            ("universal.apk", AndroidPackageTestFixtures.CreateApkBytes(packageName: "com.example.universal")),
            ("splits/base-master.apk", AndroidPackageTestFixtures.CreateApkBytes(packageName: "com.example.universal")));
        var universalResult = await AndroidPackageInstaller.ExtractInstallableApksAsync(universal, Path.Combine(_root, "universal-profile"), profile, null, cancellationToken);
        var universalOnly = Path.Combine(_root, "universal-only.apks");
        AndroidPackageTestFixtures.CreateZipFile(universalOnly,
            ("toc.pb", [1, 2, 3]),
            ("universal.apk", AndroidPackageTestFixtures.CreateApkBytes(packageName: "com.example.universal")));
        var universalOnlyResult = await AndroidPackageInstaller.ExtractInstallableApksAsync(universalOnly, Path.Combine(_root, "universal-only-profile"), profile, null, cancellationToken);

        Assert.Equal(["app-x86.apk"], withProfile.Select(Path.GetFileName));
        Assert.Equal(["app-arm64-v8a.apk"], withoutProfile.Select(Path.GetFileName));
        Assert.Equal(["base-master.apk"], universalResult.Select(Path.GetFileName));
        Assert.Equal(["universal.apk"], universalOnlyResult.Select(Path.GetFileName));
    }

    [Fact]
    public async Task ExtractInstallableApks_SaiRootLevelApks_SelectsBestConfigSplitsAndValidates()
    {
        var cancellationToken = TestContext.Current.CancellationToken;
        var apks = Path.Combine(_root, "sai-root.apks");
        AndroidPackageTestFixtures.CreateZipFile(apks,
            ("toc.pb", [1, 2, 3]),
            ("meta.sai_v2.json", "{}"u8.ToArray()),
            ("base.apk", AndroidPackageTestFixtures.CreateApkBytes(packageName: "com.example.sai", versionCode: 9)),
            ("split_config.arm64_v8a.apk", AndroidPackageTestFixtures.CreateApkBytes(packageName: "com.example.sai", versionCode: 9, splitName: "config.arm64_v8a", abi: "arm64-v8a")),
            ("split_config.x86_64.apk", AndroidPackageTestFixtures.CreateApkBytes(packageName: "com.example.sai", versionCode: 9, splitName: "config.x86_64", abi: "x86_64")),
            ("split_config.zh.apk", AndroidPackageTestFixtures.CreateApkBytes(packageName: "com.example.sai", versionCode: 9, splitName: "config.zh")),
            ("split_config.en.apk", AndroidPackageTestFixtures.CreateApkBytes(packageName: "com.example.sai", versionCode: 9, splitName: "config.en")),
            ("split_config.hdpi.apk", AndroidPackageTestFixtures.CreateApkBytes(packageName: "com.example.sai", versionCode: 9, splitName: "config.hdpi")),
            ("split_config.xxhdpi.apk", AndroidPackageTestFixtures.CreateApkBytes(packageName: "com.example.sai", versionCode: 9, splitName: "config.xxhdpi")));
        var profile = new AndroidDeviceProfile
        {
            SupportedAbis = ["arm64-v8a"],
            DensityDpi = 480,
            Languages = ["zh-cn", "zh"],
            SdkVersion = 33
        };

        var filtered = await AndroidPackageInstaller.ExtractInstallableApksAsync(apks, Path.Combine(_root, "sai-root-filtered"), profile, null, cancellationToken);
        var all = await AndroidPackageInstaller.ExtractInstallableApksAsync(apks, Path.Combine(_root, "sai-root-all"), cancellationToken);

        Assert.Equal(
            ["base.apk", "split_config.arm64_v8a.apk", "split_config.zh.apk", "split_config.xxhdpi.apk"],
            filtered.Select(Path.GetFileName));
        Assert.Equal(
            ["base.apk", "split_config.arm64_v8a.apk", "split_config.x86_64.apk", "split_config.zh.apk", "split_config.en.apk", "split_config.hdpi.apk", "split_config.xxhdpi.apk"],
            all.Select(Path.GetFileName));
        foreach (var path in filtered)
        {
            Assert.True(File.Exists(path), path);
        }
    }

    [Fact]
    public async Task ExtractInstallableApks_InvalidSplitSets_ThrowInvalidDataException()
    {
        var cancellationToken = TestContext.Current.CancellationToken;
        var duplicateBase = Path.Combine(_root, "duplicate-base.apks");
        AndroidPackageTestFixtures.CreateZipFile(duplicateBase,
            ("toc.pb", [1, 2, 3]),
            ("splits/base-master.apk", AndroidPackageTestFixtures.CreateApkBytes(packageName: "com.example.duplicate")),
            ("splits/extra-base.apk", AndroidPackageTestFixtures.CreateApkBytes(packageName: "com.example.duplicate")));
        var duplicateException = await Assert.ThrowsAsync<InvalidDataException>(() => AndroidPackageInstaller.ExtractInstallableApksAsync(duplicateBase, Path.Combine(_root, "duplicate-out"), null, null, cancellationToken));
        Assert.Contains("multiple base APKs", duplicateException.Message, StringComparison.Ordinal);
        Assert.Contains("splits/extra-base.apk", duplicateException.Message, StringComparison.Ordinal);

        var packageMismatch = Path.Combine(_root, "package-mismatch.apks");
        AndroidPackageTestFixtures.CreateZipFile(packageMismatch,
            ("toc.pb", [1, 2, 3]),
            ("splits/base-master.apk", AndroidPackageTestFixtures.CreateApkBytes(packageName: "com.example.first", versionCode: 1)),
            ("splits/config.arm64_v8a.apk", AndroidPackageTestFixtures.CreateApkBytes(packageName: "com.example.second", versionCode: 1, splitName: "config.arm64_v8a", abi: "arm64-v8a")));
        var packageException = await Assert.ThrowsAsync<InvalidDataException>(() => AndroidPackageInstaller.ExtractInstallableApksAsync(packageMismatch, Path.Combine(_root, "package-out"), null, null, cancellationToken));
        Assert.Contains("package mismatch", packageException.Message, StringComparison.Ordinal);
        Assert.Contains("splits/config.arm64_v8a.apk", packageException.Message, StringComparison.Ordinal);

        var missingManifest = Path.Combine(_root, "missing-manifest.apks");
        AndroidPackageTestFixtures.CreateZipFile(missingManifest,
            ("toc.pb", [1, 2, 3]),
            ("splits/base-master.apk", AndroidPackageTestFixtures.CreateApkBytes(packageName: "com.example.nomanifest")),
            ("splits/config.en.apk", CreateZipBytes(("classes.dex", [1, 2, 3]))));
        var missingException = await Assert.ThrowsAsync<InvalidDataException>(() => AndroidPackageInstaller.ExtractInstallableApksAsync(missingManifest, Path.Combine(_root, "missing-out"), null, null, cancellationToken));
        Assert.Contains("splits/config.en.apk", missingException.Message, StringComparison.Ordinal);
        Assert.Contains("does not contain AndroidManifest.xml", missingException.Message, StringComparison.Ordinal);
    }

    [Fact]
    public async Task ConvertAsync_MinimalAab_ProducesPerModuleSignedApksWithPrunedResourcesAndHasCode()
    {
        var cancellationToken = TestContext.Current.CancellationToken;
        var aab = WriteMinimalAab("minimal.aab");
        var output = Path.Combine(_root, "converted");
        var profile = new AndroidDeviceProfile
        {
            SupportedAbis = ["arm64-v8a"],
            DensityDpi = 160,
            Languages = ["en-us", "en"],
            SdkVersion = 33
        };

        var results = await AabApkConverter.ConvertAsync(aab, output, profile, null, cancellationToken);

        Assert.Equal(2, results.Count);
        Assert.Equal("com.example.converted-base.apk", Path.GetFileName(results[0]));
        Assert.Equal("com.example.converted-feature.apk", Path.GetFileName(results[1]));
        Assert.Equal(Path.GetFullPath(output), Path.GetDirectoryName(results[0]));
        Assert.Equal(Path.GetFullPath(output), Path.GetDirectoryName(results[1]));
        Assert.Equal(2, Directory.GetFiles(output).Length);
        var baseEntries = AndroidPackageTestFixtures.ReadEntries(results[0]);
        var featureEntries = AndroidPackageTestFixtures.ReadEntries(results[1]);
        Assert.Contains("AndroidManifest.xml", baseEntries.Keys);
        Assert.Contains("resources.arsc", baseEntries.Keys);
        Assert.Contains("classes.dex", baseEntries.Keys);
        Assert.Contains("lib/arm64-v8a/libbase.so", baseEntries.Keys);
        Assert.DoesNotContain("lib/x86/libbase.so", baseEntries.Keys);
        Assert.Contains("assets/data.txt", baseEntries.Keys);
        Assert.Contains("META-INF/version.txt", baseEntries.Keys);
        Assert.Contains("res/layout/main.xml", baseEntries.Keys);
        Assert.Contains("res/mipmap-mdpi-v4/ic_launcher.png", baseEntries.Keys);
        Assert.DoesNotContain("res/mipmap-hdpi-v4/ic_launcher.png", baseEntries.Keys);
        Assert.DoesNotContain("res/raw/extra.txt", baseEntries.Keys);
        var layoutDocument = AXmlParser.Parse(baseEntries["res/layout/main.xml"]);
        Assert.Equal("LinearLayout", layoutDocument.Root.Name);
        Assert.Equal("Converted App", ResolveString(ArscParser.Parse(baseEntries["resources.arsc"]), 0x7f020000));
        Assert.Contains("res/drawable/feature.png", featureEntries.Keys);
        Assert.Contains("assets/feature.txt", featureEntries.Keys);
        Assert.Contains("lib/arm64-v8a/libfeature.so", featureEntries.Keys);
        Assert.DoesNotContain("lib/x86/libfeature.so", featureEntries.Keys);
        Assert.DoesNotContain("classes.dex", featureEntries.Keys);
        var featureManifest = AXmlParser.Parse(featureEntries["AndroidManifest.xml"]);
        Assert.Equal("feature", FindAttribute(featureManifest, featureManifest.Root, "split", null)?.FormatValue(featureManifest.StringPool, featureManifest.ResourceMap));
        var featureApplication = featureManifest.Root.FindChild("application");
        Assert.NotNull(featureApplication);
        var hasCode = featureApplication!.Attributes.FirstOrDefault(attribute => attribute.Name == "hasCode");
        Assert.NotNull(hasCode);
        Assert.Equal(AndroidNamespace, hasCode!.Namespace);
        Assert.Equal(AXmlValueType.IntBoolean, hasCode.ValueType);
        Assert.Equal(0u, hasCode.ValueData);
        Assert.Equal("false", hasCode.RawValue);
        var baseManifest = AXmlParser.Parse(baseEntries["AndroidManifest.xml"]);
        var baseApplication = baseManifest.Root.FindChild("application");
        Assert.NotNull(baseApplication);
        Assert.DoesNotContain(baseApplication!.Attributes, attribute => attribute.Name == "hasCode");
        var baseInfo = ApkParser.Analyze(results[0]);
        Assert.Equal("com.example.converted", baseInfo.PackageName);
        Assert.Equal("1.0", baseInfo.VersionName);
        Assert.Equal(7, baseInfo.VersionCode);
        Assert.Equal(30, baseInfo.MinSdkVersion);
        Assert.Equal(33, baseInfo.TargetSdkVersion);
        Assert.Equal(["arm64-v8a"], baseInfo.Abis);
        var baseVerification = ApkSignatureVerifier.VerifyPackage(results[0], cancellationToken);
        Assert.Equal(ApkSchemeStatus.Valid, baseVerification.V1);
        Assert.Equal(ApkSchemeStatus.Valid, baseVerification.V2);
        Assert.Equal(ApkSchemeStatus.Valid, baseVerification.V3);
        Assert.Empty(baseVerification.Problems);
        var featureVerification = ApkSignatureVerifier.VerifyPackage(results[1], cancellationToken);
        Assert.Equal(ApkSchemeStatus.Valid, featureVerification.V1);
        Assert.Equal(ApkSchemeStatus.Valid, featureVerification.V2);
        Assert.Equal(ApkSchemeStatus.Valid, featureVerification.V3);
        Assert.Empty(featureVerification.Problems);
        Assert.Equal(baseVerification.SignerSubjects, featureVerification.SignerSubjects);
    }

    [Fact]
    public async Task ConvertAsync_WithSigningMaterialAndNoProfile_UsesCallerKeyAndKeepsAllAbis()
    {
        var cancellationToken = TestContext.Current.CancellationToken;
        using var material = AndroidPackageTestFixtures.LoadKeyMaterial(_root);
        var aab = WriteMinimalAab("converted-material.aab");
        var output = Path.Combine(_root, "converted-material");

        var results = await AabApkConverter.ConvertAsync(aab, output, null, material, cancellationToken);

        Assert.Equal(2, results.Count);
        var baseEntries = AndroidPackageTestFixtures.ReadEntries(results[0]);
        Assert.Contains("lib/arm64-v8a/libbase.so", baseEntries.Keys);
        Assert.Contains("lib/x86/libbase.so", baseEntries.Keys);
        Assert.Contains("res/mipmap-hdpi-v4/ic_launcher.png", baseEntries.Keys);
        Assert.Contains("res/mipmap-mdpi-v4/ic_launcher.png", baseEntries.Keys);
        Assert.DoesNotContain("res/raw/extra.txt", baseEntries.Keys);
        var baseInfo = ApkParser.Analyze(results[0]);
        Assert.Equal(["arm64-v8a", "x86"], baseInfo.Abis);
        var verification = ApkSignatureVerifier.VerifyPackage(results[0], cancellationToken);
        Assert.Equal(ApkSchemeStatus.Valid, verification.V1);
        Assert.Equal(ApkSchemeStatus.Valid, verification.V2);
        Assert.Equal(ApkSchemeStatus.Valid, verification.V3);
        Assert.Empty(verification.Problems);
        Assert.Contains(material.Certificate.Subject, verification.SignerSubjects);
        var featureVerification = ApkSignatureVerifier.VerifyPackage(results[1], cancellationToken);
        Assert.Equal(verification.SignerSubjects, featureVerification.SignerSubjects);
    }

    [Fact]
    public async Task ConvertAsync_NonAabInput_ThrowsInvalidDataExceptionWithoutOutput()
    {
        var cancellationToken = TestContext.Current.CancellationToken;
        var apk = Path.Combine(_root, "plain.apk");
        File.WriteAllBytes(apk, AndroidPackageTestFixtures.CreateApkBytes(packageName: "com.example.plain"));
        var output = Path.Combine(_root, "invalid-output");

        await Assert.ThrowsAsync<InvalidDataException>(() => AabApkConverter.ConvertAsync(apk, output, null, null, cancellationToken));

        Assert.False(Directory.Exists(output));
    }

    private string WriteMinimalAab(string fileName)
    {
        var path = Path.Combine(_root, fileName);
        var layoutProto = FieldBytes(1, XmlElement("LinearLayout", []));
        AndroidPackageTestFixtures.CreateZipFile(path,
            ("BundleConfig.pb", [1, 2, 3]),
            ("base/manifest/AndroidManifest.xml", BuildManifest(
                packageName: "com.example.converted", versionName: "1.0", versionCode: 7, compileSdk: 33, minSdk: 30, targetSdk: 33,
                permissions: ["android.permission.INTERNET"], label: "@string/app_name", icon: "@mipmap/ic_launcher")),
            ("base/resources.pb", BuildResources()),
            ("base/res/layout/main.xml", layoutProto),
            ("base/res/mipmap-hdpi-v4/ic_launcher.png", [9, 9]),
            ("base/res/mipmap-mdpi-v4/ic_launcher.png", [7, 7, 7]),
            ("base/res/raw/extra.txt", "extra"u8.ToArray()),
            ("base/dex/classes.dex", "uotan-aab-dex"u8.ToArray()),
            ("base/lib/arm64-v8a/libbase.so", "uotan-aab-arm64"u8.ToArray()),
            ("base/lib/x86/libbase.so", "uotan-aab-x86"u8.ToArray()),
            ("base/assets/data.txt", "asset"u8.ToArray()),
            ("base/root/META-INF/version.txt", "1.0"u8.ToArray()),
            ("feature/manifest/AndroidManifest.xml", BuildManifest(
                packageName: "com.example.converted", versionName: "1.0", versionCode: 7, compileSdk: 33, minSdk: 30, targetSdk: 33,
                splitName: "feature", isFeatureSplit: true, includeApplication: true, label: null, icon: null)),
            ("feature/res/drawable/feature.png", [5, 5, 5]),
            ("feature/assets/feature.txt", "feature-asset"u8.ToArray()),
            ("feature/lib/arm64-v8a/libfeature.so", "feature-arm64"u8.ToArray()),
            ("feature/lib/x86/libfeature.so", "feature-x86"u8.ToArray()));
        return path;
    }

    private static string? ResolveString(ResourceTable table, uint resourceId)
    {
        var packageId = (byte)(resourceId >> 24);
        var typeId = (byte)((resourceId >> 16) & 0xff);
        var entryIndex = (int)(resourceId & 0xffff);
        foreach (var package in table.Packages)
        {
            if (package.Id != packageId)
            {
                continue;
            }
            foreach (var type in package.Types)
            {
                if (type.Id + package.TypeIdOffset != typeId || entryIndex >= type.Entries.Count || type.Entries[entryIndex] is not { Value: { } value } || value.IsComplex)
                {
                    continue;
                }
                if (value.Type == ResValueType.String)
                {
                    return table.GlobalPool.GetString(checked((int)value.Data));
                }
            }
        }
        return null;
    }

    private static AXmlAttribute? FindAttribute(AXmlDocument document, AXmlElement element, string name, string? namespaceUri)
    {
        foreach (var attribute in element.Attributes)
        {
            if (attribute.Name == name && (namespaceUri is null || attribute.Namespace == namespaceUri))
            {
                return attribute;
            }
        }
        return null;
    }

    private static byte[] CreateCustomApkBytes(params (string Ns, string Name, string Value)[] rootAttributes)
    {
        var document = new AXmlDocument();
        document.Namespaces.Add(new AXmlNamespace { Prefix = "android", Uri = AndroidNamespace });
        var root = new AXmlElement { Name = "manifest" };
        foreach (var (namespaceUri, name, value) in rootAttributes)
        {
            root.Attributes.Add(new AXmlAttribute
            {
                Namespace = namespaceUri.Length > 0 ? namespaceUri : null,
                Name = name,
                RawValue = value,
                ValueType = AXmlValueType.String
            });
        }
        document.Root = root;
        var manifest = AXmlWriter.Write(document);
        using var memory = new MemoryStream();
        using (var archive = new ZipArchive(memory, ZipArchiveMode.Create, leaveOpen: true))
        {
            WriteStoredEntry(archive, "AndroidManifest.xml", manifest);
            WriteStoredEntry(archive, "classes.dex", "dex"u8.ToArray());
        }
        return memory.ToArray();
    }

    private static byte[] CreateZipBytes(params (string Name, byte[] Content)[] entries)
    {
        using var memory = new MemoryStream();
        using (var archive = new ZipArchive(memory, ZipArchiveMode.Create, leaveOpen: true))
        {
            foreach (var (name, content) in entries)
            {
                WriteStoredEntry(archive, name, content);
            }
        }
        return memory.ToArray();
    }

    private static void WriteStoredEntry(ZipArchive archive, string name, byte[] content)
    {
        var entry = archive.CreateEntry(name, CompressionLevel.NoCompression);
        using var output = entry.Open();
        output.Write(content);
    }

    private static byte[] BuildResources()
        => ResourceTable(Package(0x7f, "com.example.converted",
            Type(2, "string", Entry(0, "app_name", ConfigValue([], StringValue("Converted App")))),
            Type(3, "layout", Entry(0, "main", ConfigValue([], FileValue("res/layout/main.xml", 3)))),
            Type(4, "mipmap", Entry(1, "ic_launcher",
                ConfigValue(DensityConfiguration(240), FileValue("res/mipmap-hdpi-v4/ic_launcher.png", 1)),
                ConfigValue(DensityConfiguration(160), FileValue("res/mipmap-mdpi-v4/ic_launcher.png", 1))))));

    private static byte[] BuildManifest(
        string packageName,
        string? versionName,
        long versionCode,
        long compileSdk,
        long minSdk,
        long? targetSdk,
        IReadOnlyList<string>? permissions = null,
        string? label = null,
        string? icon = null,
        string? splitName = null,
        bool isFeatureSplit = false,
        bool includeApplication = true)
    {
        var rootAttributes = new List<(string Ns, string Name, string Value)>
        {
            ("", "package", packageName),
            (AndroidNamespace, "versionCode", versionCode.ToString(CultureInfo.InvariantCulture)),
            (AndroidNamespace, "compileSdkVersion", compileSdk.ToString(CultureInfo.InvariantCulture))
        };
        if (versionName is not null)
        {
            rootAttributes.Add((AndroidNamespace, "versionName", versionName));
        }
        if (splitName is not null)
        {
            rootAttributes.Add(("", "split", splitName));
        }
        if (isFeatureSplit)
        {
            rootAttributes.Add((AndroidNamespace, "isFeatureSplit", "true"));
        }
        var children = new List<byte[]>();
        var sdkAttributes = new List<(string Ns, string Name, string Value)>();
        if (minSdk > 0)
        {
            sdkAttributes.Add((AndroidNamespace, "minSdkVersion", minSdk.ToString(CultureInfo.InvariantCulture)));
        }
        if (targetSdk is not null)
        {
            sdkAttributes.Add((AndroidNamespace, "targetSdkVersion", targetSdk.Value.ToString(CultureInfo.InvariantCulture)));
        }
        children.Add(XmlElement("uses-sdk", sdkAttributes));
        foreach (var permission in permissions ?? [])
        {
            children.Add(XmlElement("uses-permission", [(AndroidNamespace, "name", permission)]));
        }
        if (includeApplication)
        {
            var applicationAttributes = new List<(string Ns, string Name, string Value)>();
            if (label is not null)
            {
                applicationAttributes.Add((AndroidNamespace, "label", label));
            }
            if (icon is not null)
            {
                applicationAttributes.Add((AndroidNamespace, "icon", icon));
            }
            children.Add(XmlElement("application", applicationAttributes));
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
            parts.Add(FieldBytes(4, Concat(attributeParts.ToArray())));
        }
        foreach (var child in children)
        {
            parts.Add(FieldBytes(5, FieldBytes(1, child)));
        }
        return Concat(parts.ToArray());
    }

    private static byte[] ResourceTable(params byte[][] packages)
    {
        var parts = new List<byte[]>();
        foreach (var package in packages)
        {
            parts.Add(FieldBytes(2, package));
        }
        return Concat(parts.ToArray());
    }

    private static byte[] Package(uint packageId, string name, params byte[][] types)
    {
        var parts = new List<byte[]> { FieldBytes(1, FieldVarint(1, packageId)), FieldString(2, name) };
        foreach (var type in types)
        {
            parts.Add(FieldBytes(3, type));
        }
        return Concat(parts.ToArray());
    }

    private static byte[] Type(uint typeId, string name, params byte[][] entries)
    {
        var parts = new List<byte[]> { FieldBytes(1, FieldVarint(1, typeId)), FieldString(2, name) };
        foreach (var entry in entries)
        {
            parts.Add(FieldBytes(3, entry));
        }
        return Concat(parts.ToArray());
    }

    private static byte[] Entry(uint entryId, string name, params byte[][] configValues)
    {
        var parts = new List<byte[]> { FieldBytes(1, FieldVarint(1, entryId)), FieldString(2, name) };
        foreach (var configValue in configValues)
        {
            parts.Add(FieldBytes(6, configValue));
        }
        return Concat(parts.ToArray());
    }

    private static byte[] ConfigValue(byte[] configuration, byte[] value)
        => Concat(FieldBytes(1, configuration), FieldBytes(2, value));

    private static byte[] DensityConfiguration(int density)
        => FieldVarint(18, (ulong)density);

    private static byte[] StringValue(string text)
        => FieldBytes(4, FieldBytes(2, FieldString(1, text)));

    private static byte[] FileValue(string path, uint fileType)
        => FieldBytes(4, FieldBytes(5, Concat(FieldString(1, path), FieldVarint(2, fileType))));

    private static byte[] FieldString(int field, string value)
        => FieldBytes(field, Encoding.UTF8.GetBytes(value));

    private static byte[] FieldBytes(int field, byte[] payload)
        => Concat(Varint((ulong)((field << 3) | 2)), Varint((ulong)payload.Length), payload);

    private static byte[] FieldVarint(int field, ulong value)
        => Concat(Varint((ulong)(field << 3)), Varint(value));

    private static byte[] Varint(ulong value)
    {
        var bytes = new List<byte>();
        while (value >= 0x80)
        {
            bytes.Add((byte)((value & 0x7f) | 0x80));
            value >>= 7;
        }
        bytes.Add((byte)value);
        return bytes.ToArray();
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
}