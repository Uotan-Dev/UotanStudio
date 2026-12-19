using System.Globalization;
using System.Text;
using UotanStudio.Core;
using UotanStudio.Firmware.Application.Formats;
using UotanStudio.Firmware.Formats.Aab;
using UotanStudio.Firmware.Formats.Apk;
using UotanStudio.Firmware.Formats.Apk.Signing;
using Xunit;

namespace UotanStudio.Tests.Firmware;

[Collection("Workspace state")]
public class AabFormatTests : IDisposable
{
    private const string AndroidNamespace = "http://schemas.android.com/apk/res/android";
    private readonly string _root;

    public AabFormatTests()
    {
        _root = Path.Combine(Path.GetTempPath(), "uotan-aab-tests-" + Guid.NewGuid().ToString("N"));
        Directory.CreateDirectory(_root);
        FirmwareFormatRegistry.RegisterAll();
    }

    public void Dispose()
    {
        try { Directory.Delete(_root, recursive: true); } catch { }
    }

    [Fact]
    public void DetectKind_AabArchives_ReturnsExpectedKind()
    {
        var aab = Path.Combine(_root, "bundle.aab");
        AndroidPackageTestFixtures.CreateZipFile(aab,
            ("BundleConfig.pb", [1, 2, 3]),
            ("base/manifest/AndroidManifest.xml", BuildManifest()),
            ("base/dex/classes.dex", "dex"u8.ToArray()));
        var renamed = Path.Combine(_root, "bundle.zip");
        File.Copy(aab, renamed);
        var withoutConfig = Path.Combine(_root, "no-config.aab");
        AndroidPackageTestFixtures.CreateZipFile(withoutConfig, ("base/manifest/AndroidManifest.xml", BuildManifest()));
        var withoutManifest = Path.Combine(_root, "no-manifest.aab");
        AndroidPackageTestFixtures.CreateZipFile(withoutManifest, ("BundleConfig.pb", [1, 2, 3]), ("base/dex/classes.dex", [1]));
        var nestedConfig = Path.Combine(_root, "nested-config.aab");
        AndroidPackageTestFixtures.CreateZipFile(nestedConfig,
            ("module/BundleConfig.pb", [1, 2, 3]),
            ("base/manifest/AndroidManifest.xml", BuildManifest()));
        var plainZip = Path.Combine(_root, "plain.zip");
        AndroidPackageTestFixtures.CreateZipFile(plainZip, ("readme.txt", "plain"u8.ToArray()));
        var text = Path.Combine(_root, "text.aab");
        File.WriteAllText(text, "not a zip");
        var corrupt = Path.Combine(_root, "corrupt.aab");
        File.WriteAllBytes(corrupt, [0x50, 0x4B, 0x03, 0x04, 0x00, 0x01]);

        Assert.Equal(AndroidPackageKind.Aab, AndroidPackageParser.DetectKind(aab));
        Assert.Equal(AndroidPackageKind.Aab, AndroidPackageParser.DetectKind(renamed));
        Assert.Equal(AndroidPackageKind.None, AndroidPackageParser.DetectKind(withoutConfig));
        Assert.Equal(AndroidPackageKind.None, AndroidPackageParser.DetectKind(withoutManifest));
        Assert.Equal(AndroidPackageKind.None, AndroidPackageParser.DetectKind(nestedConfig));
        Assert.Equal(AndroidPackageKind.None, AndroidPackageParser.DetectKind(plainZip));
        Assert.Equal(AndroidPackageKind.None, AndroidPackageParser.DetectKind(text));
        Assert.Equal(AndroidPackageKind.None, AndroidPackageParser.DetectKind(corrupt));
        Assert.Equal(AndroidPackageKind.None, AndroidPackageParser.DetectKind(Path.Combine(_root, "missing.aab")));
    }

    [Fact]
    public void Analyze_AabProtoManifestAndResources_ExtractsMetadataLabelIconAbisAndPermissions()
    {
        var path = WriteStandardAab("analyze.aab", "Sample Bundle");

        var info = AndroidPackageParser.Analyze(path, null, TestContext.Current.CancellationToken);

        Assert.Equal("Android App Bundle (AAB)", info.FormatName);
        Assert.Equal(path, info.FilePath);
        Assert.Equal(new FileInfo(path).Length, info.FileSize);
        Assert.Equal(10, info.EntryCount);
        Assert.Equal("com.example.bundle", info.PackageName);
        Assert.Equal("Sample Bundle", info.ApplicationName);
        Assert.Equal("1.0.0", info.VersionName);
        Assert.Equal(42, info.VersionCode);
        Assert.Equal(30, info.MinSdkVersion);
        Assert.Equal(33, info.TargetSdkVersion);
        Assert.Equal(33, info.CompileSdkVersion);
        Assert.Equal(["arm64-v8a", "x86_64"], info.Abis);
        Assert.Equal(["android.permission.CAMERA", "android.permission.INTERNET", "android.permission.VIBRATE"], info.Permissions);
        Assert.Empty(info.SplitApkPaths);
        Assert.Equal(string.Empty, info.SplitName);
        Assert.Empty(info.SigningSchemes);
        Assert.Null(info.HardeningProvider);
        Assert.Equal("base/res/mipmap-mdpi-v4/ic_launcher.png", info.IconPath);
        Assert.Equal([2, 2, 2, 2], info.IconBytes);
        Assert.Contains("Android App Bundle (AAB)", info.Describe());
        Assert.DoesNotContain("splits", info.Describe(), StringComparison.Ordinal);

        var unpackInfo = AndroidPackageParser.AnalyzeForUnpack(path, TestContext.Current.CancellationToken);

        Assert.Equal("Android App Bundle (AAB)", unpackInfo.FormatName);
        Assert.Equal("com.example.bundle", unpackInfo.PackageName);
        Assert.Equal("Sample Bundle", unpackInfo.ApplicationName);
        Assert.Equal("base/res/mipmap-mdpi-v4/ic_launcher.png", unpackInfo.IconPath);
        Assert.Equal([2, 2, 2, 2], unpackInfo.IconBytes);
        Assert.Equal(["arm64-v8a", "x86_64"], unpackInfo.Abis);
    }

    [Fact]
    public void Analyze_AabWithCorruptResources_FallsBackToLiteralLabelAndScannedIcon()
    {
        var path = Path.Combine(_root, "fallback.aab");
        AndroidPackageTestFixtures.CreateZipFile(path,
            ("BundleConfig.pb", [1, 2, 3]),
            ("base/manifest/AndroidManifest.xml", BuildManifest(label: "Literal Label", icon: "@mipmap/ic_launcher")),
            ("base/resources.pb", [0xFF, 0xFF, 0xFF, 0xFF]),
            ("base/res/mipmap-hdpi-v4/ic_launcher.png", [9]),
            ("base/res/mipmap-mdpi-v4/ic_launcher.png", [8, 8]),
            ("base/res/mipmap-anydpi-v26/ic_launcher.xml", "<adaptive-icon/>"u8.ToArray()));

        var info = AndroidPackageParser.Analyze(path, null, TestContext.Current.CancellationToken);

        Assert.Equal("Literal Label", info.ApplicationName);
        Assert.Equal("base/res/mipmap-mdpi-v4/ic_launcher.png", info.IconPath);
        Assert.Equal([8, 8], info.IconBytes);
        Assert.Empty(info.SigningSchemes);
    }

    [Fact]
    public void Analyze_AabWithUnresolvedLabelReference_FallsBackToPackageName()
    {
        var path = Path.Combine(_root, "unresolved.aab");
        AndroidPackageTestFixtures.CreateZipFile(path,
            ("BundleConfig.pb", [1, 2, 3]),
            ("base/manifest/AndroidManifest.xml", BuildManifest(packageName: "com.example.unresolved", label: "@string/missing", icon: null)));

        var info = AndroidPackageParser.Analyze(path, null, TestContext.Current.CancellationToken);

        Assert.Equal("com.example.unresolved", info.ApplicationName);
        Assert.Null(info.IconPath);
        Assert.Null(info.IconBytes);
    }

    [Fact]
    public void Analyze_AabWithV1SignatureEntries_DetectsV1OnlyAndHardening()
    {
        var path = Path.Combine(_root, "signed-detect.aab");
        AndroidPackageTestFixtures.CreateZipFile(path,
            ("BundleConfig.pb", [1, 2, 3]),
            ("META-INF/MANIFEST.MF", "Manifest-Version: 1.0"u8.ToArray()),
            ("META-INF/KEY0.SF", "Signature-Version: 1.0"u8.ToArray()),
            ("META-INF/KEY0.RSA", [1, 2, 3]),
            ("base/manifest/AndroidManifest.xml", BuildManifest()),
            ("base/lib/arm64-v8a/libjiagu.so", [4, 5, 6]));

        var info = AndroidPackageParser.Analyze(path, null, TestContext.Current.CancellationToken);

        Assert.Equal(["v1"], info.SigningSchemes);
        Assert.Equal("360 Jiagu", info.HardeningProvider);
        Assert.Equal(["arm64-v8a"], info.Abis);
    }

    [Fact]
    public async Task AabFormatHandler_FormatIdentityAndDetection_MatchesAabContent()
    {
        var handler = new AabFormatHandler();
        var aab = WriteStandardAab("identity.aab");
        var apk = Path.Combine(_root, "plain.apk");
        File.WriteAllBytes(apk, AndroidPackageTestFixtures.CreateApkBytes(packageName: "com.example.apk"));
        var xapk = Path.Combine(_root, "plain.xapk");
        AndroidPackageTestFixtures.CreateZipFile(xapk,
            ("manifest.json", """{"package_name":"com.example.xapk"}"""u8.ToArray()),
            ("base.apk", AndroidPackageTestFixtures.CreateApkBytes(packageName: "com.example.xapk")));
        var apks = Path.Combine(_root, "plain.apks");
        AndroidPackageTestFixtures.CreateZipFile(apks,
            ("toc.pb", [1, 2, 3]),
            ("splits/base-master.apk", AndroidPackageTestFixtures.CreateApkBytes(packageName: "com.example.apks")));
        var zip = Path.Combine(_root, "plain.zip");
        AndroidPackageTestFixtures.CreateZipFile(zip, ("readme.txt", "plain"u8.ToArray()));

        Assert.Equal("Android App Bundle (AAB)", handler.FormatName);
        Assert.Equal(["aab"], handler.FileExtensions);
        Assert.True(handler.CanHandle(aab));
        Assert.False(handler.CanHandle(apk));
        Assert.False(handler.CanHandle(xapk));
        Assert.False(handler.CanHandle(apks));
        Assert.False(handler.CanHandle(zip));
        Assert.False(handler.CanHandle(Path.Combine(_root, "missing.aab")));
        Assert.Equal("Android App Bundle (AAB)", FormatDetector.Detect(aab)?.FormatName);

        var metadata = await handler.ReadMetadataAsync(aab, TestContext.Current.CancellationToken);

        Assert.True(metadata.Success, metadata.Summary);
        Assert.Contains("Android App Bundle (AAB)", metadata.Summary);
        Assert.Contains("package: com.example.bundle", metadata.Summary);
    }

    [Fact]
    public async Task Unpack_ExtractsAllEntriesAndWritesMetadataText()
    {
        var cancellationToken = TestContext.Current.CancellationToken;
        var aab = WriteStandardAab("unpack.aab");
        var entries = AndroidPackageTestFixtures.ReadEntries(aab);
        var output = Path.Combine(_root, "unpack-out");

        var result = await new AabFormatHandler().UnpackAsync(aab, output, cancellationToken: cancellationToken);

        Assert.True(result.Success, result.Summary);
        foreach (var (name, content) in entries)
        {
            Assert.Equal(content, await File.ReadAllBytesAsync(Path.Combine(output, name.Replace('/', Path.DirectorySeparatorChar)), cancellationToken));
        }
        var metadataPath = Path.Combine(output, "aab-metadata.txt");
        Assert.True(File.Exists(metadataPath));
        var text = await File.ReadAllTextAsync(metadataPath, cancellationToken);
        Assert.Contains("Android App Bundle (AAB)", text);
        Assert.Contains("Package: com.example.bundle", text);
        Assert.Contains("Version: 1.0.0 (42)", text);
        Assert.Contains("Min SDK: 30", text);
        Assert.Contains("Target SDK: 33", text);
        Assert.Contains("ABIs:", text);
        Assert.Contains("arm64-v8a, x86_64", text);
        Assert.Contains("Label: Sample Bundle", text);
        Assert.Contains("Icon: base/res/mipmap-mdpi-v4/ic_launcher.png", text);
        Assert.Contains("android.permission.CAMERA", text);
        Assert.Contains("android.permission.VIBRATE", text);
        Assert.True(File.Exists(Path.Combine(output, "metadata.json")));
    }

    [Fact]
    public async Task Unpack_ZipSlipEntry_RejectedWithoutWritingOutsideOutput()
    {
        var cancellationToken = TestContext.Current.CancellationToken;
        var aab = Path.Combine(_root, "zip-slip.aab");
        AndroidPackageTestFixtures.CreateZipFile(aab,
            ("BundleConfig.pb", [1, 2, 3]),
            ("base/manifest/AndroidManifest.xml", BuildManifest()),
            ("../escape.txt", [1, 2, 3]));

        var result = await new AabFormatHandler().UnpackAsync(aab, Path.Combine(_root, "zip-slip-out"), cancellationToken: cancellationToken);

        Assert.False(result.Success);
        Assert.StartsWith("AAB unpack failed:", result.Summary);
        Assert.False(File.Exists(Path.Combine(_root, "escape.txt")));
    }

    [Fact]
    public async Task Unpack_OutputBudgetExceeded_Fails()
    {
        var cancellationToken = TestContext.Current.CancellationToken;
        var aab = Path.Combine(_root, "budget.aab");
        AndroidPackageTestFixtures.CreateZipFile(aab,
            ("BundleConfig.pb", [1, 2, 3]),
            ("base/manifest/AndroidManifest.xml", BuildManifest()),
            ("base/dex/classes.dex", Encoding.UTF8.GetBytes(new string('x', 4096))));

        var result = await new AabFormatHandler().UnpackAsync(aab, Path.Combine(_root, "budget-out"), new UnpackOptions { MaximumOutputBytes = 1024 }, cancellationToken);

        Assert.False(result.Success);
        Assert.StartsWith("AAB unpack failed:", result.Summary);
        Assert.Contains("budget", result.Summary);
    }

    [Fact]
    public async Task Unpack_CancelledToken_ThrowsOperationCanceledException()
    {
        var aab = WriteStandardAab("cancel.aab");
        using var source = new CancellationTokenSource();
        source.Cancel();

        await Assert.ThrowsAnyAsync<OperationCanceledException>(() => new AabFormatHandler().UnpackAsync(aab, Path.Combine(_root, "cancel-out"), cancellationToken: source.Token));
    }

    [Fact]
    public async Task Pack_UnpackedDirectory_RoundTripsAllEntriesAndMetadata()
    {
        var cancellationToken = TestContext.Current.CancellationToken;
        var handler = new AabFormatHandler();
        var aab = WriteStandardAab("roundtrip.aab");
        var original = AndroidPackageTestFixtures.ReadEntries(aab);
        var unpacked = Path.Combine(_root, "roundtrip-unpack");
        var unpack = await handler.UnpackAsync(aab, unpacked, cancellationToken: cancellationToken);
        Assert.True(unpack.Success, unpack.Summary);
        var repacked = Path.Combine(_root, "roundtrip-repacked.aab");

        var pack = await handler.PackAsync(unpacked, repacked, cancellationToken);

        Assert.True(pack.Success, pack.Summary);
        var repackedEntries = AndroidPackageTestFixtures.ReadEntries(repacked);
        Assert.Equal(original.Keys.OrderBy(name => name, StringComparer.Ordinal), repackedEntries.Keys.OrderBy(name => name, StringComparer.Ordinal));
        foreach (var (name, content) in original)
        {
            Assert.Equal(content, repackedEntries[name]);
        }
        var info = AndroidPackageParser.Analyze(repacked, null, TestContext.Current.CancellationToken);
        Assert.Equal("Android App Bundle (AAB)", info.FormatName);
        Assert.Equal("com.example.bundle", info.PackageName);
        Assert.Equal("Sample Bundle", info.ApplicationName);
        Assert.Equal("1.0.0", info.VersionName);
        Assert.Equal(42, info.VersionCode);
        Assert.Equal(30, info.MinSdkVersion);
        Assert.Equal(33, info.TargetSdkVersion);
        Assert.Equal(["arm64-v8a", "x86_64"], info.Abis);
        Assert.Equal(["android.permission.CAMERA", "android.permission.INTERNET", "android.permission.VIBRATE"], info.Permissions);
        Assert.Equal("base/res/mipmap-mdpi-v4/ic_launcher.png", info.IconPath);

        var copy = Path.Combine(_root, "roundtrip-copy.aab");
        var copyResult = await handler.PackAsync(aab, copy, cancellationToken);
        Assert.True(copyResult.Success, copyResult.Summary);
        Assert.Equal(await File.ReadAllBytesAsync(aab, cancellationToken), await File.ReadAllBytesAsync(copy, cancellationToken));
    }

    [Fact]
    public async Task Pack_DirectoryMissingRequiredEntries_Fails()
    {
        var cancellationToken = TestContext.Current.CancellationToken;
        var handler = new AabFormatHandler();
        var withoutConfig = Path.Combine(_root, "pack-no-config");
        Directory.CreateDirectory(Path.Combine(withoutConfig, "base", "manifest"));
        File.WriteAllBytes(Path.Combine(withoutConfig, "base", "manifest", "AndroidManifest.xml"), BuildManifest());
        var firstOutput = Path.Combine(_root, "no-config.aab");

        var first = await handler.PackAsync(withoutConfig, firstOutput, cancellationToken);

        Assert.False(first.Success);
        Assert.StartsWith("AAB pack failed:", first.Summary);
        Assert.False(File.Exists(firstOutput));

        var withoutManifest = Path.Combine(_root, "pack-no-manifest");
        Directory.CreateDirectory(withoutManifest);
        File.WriteAllBytes(Path.Combine(withoutManifest, "BundleConfig.pb"), [1, 2, 3]);
        var secondOutput = Path.Combine(_root, "no-manifest.aab");

        var second = await handler.PackAsync(withoutManifest, secondOutput, cancellationToken);

        Assert.False(second.Success);
        Assert.StartsWith("AAB pack failed:", second.Summary);
        Assert.False(File.Exists(secondOutput));
    }

    [Fact]
    public async Task SignAndVerify_Aab_V1OnlySignatureWithoutApkSigningBlock()
    {
        var cancellationToken = TestContext.Current.CancellationToken;
        using var material = AndroidPackageTestFixtures.LoadKeyMaterial(_root);
        var aab = WriteStandardAab("sign.aab");
        var originalBytes = await File.ReadAllBytesAsync(aab, cancellationToken);
        var original = AndroidPackageTestFixtures.ReadEntries(aab);
        var unsigned = ApkSignatureVerifier.VerifyPackage(aab, cancellationToken);
        Assert.Equal(ApkSchemeStatus.NotPresent, unsigned.V1);
        Assert.Equal(ApkSchemeStatus.NotPresent, unsigned.V2);
        Assert.Equal(ApkSchemeStatus.NotPresent, unsigned.V3);
        Assert.Empty(unsigned.Problems);
        var signed = Path.Combine(_root, "signed.aab");

        AndroidPackageSigner.Sign(aab, signed, material, null, cancellationToken);

        var verification = ApkSignatureVerifier.VerifyPackage(signed, cancellationToken);
        Assert.Equal(ApkSchemeStatus.Valid, verification.V1);
        Assert.Equal(ApkSchemeStatus.NotPresent, verification.V2);
        Assert.Equal(ApkSchemeStatus.NotPresent, verification.V3);
        Assert.Empty(verification.Problems);
        Assert.NotEmpty(verification.SignerSubjects);
        var signedBytes = await File.ReadAllBytesAsync(signed, cancellationToken);
        Assert.False(signedBytes.AsSpan().IndexOf("APK Sig Block 42"u8) >= 0);
        var signedEntries = AndroidPackageTestFixtures.ReadEntries(signed);
        Assert.Contains("META-INF/MANIFEST.MF", signedEntries.Keys);
        Assert.Contains(signedEntries.Keys, name => name.EndsWith(".SF", StringComparison.OrdinalIgnoreCase));
        Assert.Contains(signedEntries.Keys, name => name.EndsWith(".RSA", StringComparison.OrdinalIgnoreCase));
        foreach (var (name, content) in original)
        {
            Assert.True(signedEntries.TryGetValue(name, out var signedContent), name);
            Assert.Equal(content, signedContent);
        }
        Assert.Equal(originalBytes, await File.ReadAllBytesAsync(aab, cancellationToken));

        var forced = Path.Combine(_root, "signed-forced.aab");
        AndroidPackageSigner.Sign(aab, forced, material, new ApkSigningOptions { EnableV1 = true, EnableV2 = true, EnableV3 = true }, cancellationToken);
        var forcedVerification = ApkSignatureVerifier.VerifyPackage(forced, cancellationToken);
        Assert.Equal(ApkSchemeStatus.Valid, forcedVerification.V1);
        Assert.Equal(ApkSchemeStatus.NotPresent, forcedVerification.V2);
        Assert.Equal(ApkSchemeStatus.NotPresent, forcedVerification.V3);
        Assert.Empty(forcedVerification.Problems);
        Assert.False((await File.ReadAllBytesAsync(forced, cancellationToken)).AsSpan().IndexOf("APK Sig Block 42"u8) >= 0);

        var blocked = Path.Combine(_root, "blocked.aab");
        Assert.Throws<ArgumentException>(() => AndroidPackageSigner.Sign(aab, blocked, material, new ApkSigningOptions { EnableV1 = false }, cancellationToken));
        Assert.False(File.Exists(blocked));
    }

    [Fact]
    public async Task ExtractInstallableApks_Aab_ConvertsToSignedSplitApks()
    {
        var cancellationToken = TestContext.Current.CancellationToken;
        var aab = WriteStandardAab("install.aab");
        var output = Path.Combine(_root, "install-out");

        var result = await AndroidPackageInstaller.ExtractInstallableApksAsync(aab, output, cancellationToken);

        Assert.Equal(2, result.Count);
        Assert.Equal("com.example.bundle-base.apk", Path.GetFileName(result[0]));
        Assert.Equal("com.example.bundle-runtime.apk", Path.GetFileName(result[1]));
        Assert.Equal(Path.GetFullPath(output), Path.GetDirectoryName(result[0]));
        Assert.Equal(Path.GetFullPath(output), Path.GetDirectoryName(result[1]));
        var baseVerification = ApkSignatureVerifier.VerifyPackage(result[0], cancellationToken);
        Assert.Equal(ApkSchemeStatus.Valid, baseVerification.V1);
        Assert.Equal(ApkSchemeStatus.Valid, baseVerification.V2);
        Assert.Equal(ApkSchemeStatus.Valid, baseVerification.V3);
        Assert.Empty(baseVerification.Problems);
        var runtimeVerification = ApkSignatureVerifier.VerifyPackage(result[1], cancellationToken);
        Assert.Equal(ApkSchemeStatus.Valid, runtimeVerification.V1);
        Assert.Equal(ApkSchemeStatus.Valid, runtimeVerification.V2);
        Assert.Equal(ApkSchemeStatus.Valid, runtimeVerification.V3);
        Assert.Empty(runtimeVerification.Problems);
        Assert.Equal(baseVerification.SignerSubjects, runtimeVerification.SignerSubjects);
        var baseInfo = ApkParser.Analyze(result[0]);
        Assert.Equal("com.example.bundle", baseInfo.PackageName);
        Assert.Equal("1.0.0", baseInfo.VersionName);
        Assert.Equal(42, baseInfo.VersionCode);
        Assert.Equal(30, baseInfo.MinSdkVersion);
        Assert.Equal(33, baseInfo.TargetSdkVersion);
        Assert.Equal(["arm64-v8a"], baseInfo.Abis);
        var runtimeInfo = ApkParser.Analyze(result[1]);
        Assert.Equal("com.example.bundle", runtimeInfo.PackageName);
        Assert.Equal("runtime", runtimeInfo.SplitName);
        Assert.Equal(["arm64-v8a", "x86_64"], runtimeInfo.Abis);
    }

    private string WriteStandardAab(string fileName, string label = "Sample Bundle")
    {
        var path = Path.Combine(_root, fileName);
        AndroidPackageTestFixtures.CreateZipFile(path,
            ("BundleConfig.pb", [1, 2, 3]),
            ("base/manifest/AndroidManifest.xml", BuildManifest(
                packageName: "com.example.bundle", versionName: "1.0.0", versionCode: 42, compileSdk: 33, minSdk: 30, targetSdk: 33,
                permissions: ["android.permission.INTERNET", "android.permission.CAMERA"], label: "@string/app_name", icon: "@mipmap/ic_launcher")),
            ("runtime/manifest/AndroidManifest.xml", BuildManifest(
                packageName: "com.example.bundle", versionName: "1.0.0", versionCode: 42, compileSdk: 33, minSdk: 30, targetSdk: 33,
                permissions: ["android.permission.CAMERA", "android.permission.VIBRATE"], splitName: "runtime", includeApplication: false)),
            ("base/resources.pb", BuildResources(label)),
            ("base/dex/classes.dex", "uotan-aab-dex"u8.ToArray()),
            ("base/lib/arm64-v8a/libfixture.so", "uotan-aab-native-arm64"u8.ToArray()),
            ("runtime/lib/arm64-v8a/libfixture.so", "uotan-aab-native-runtime"u8.ToArray()),
            ("runtime/lib/x86_64/libfixture.so", "uotan-aab-native-x86"u8.ToArray()),
            ("base/res/mipmap-hdpi-v4/ic_launcher.png", [9]),
            ("base/res/mipmap-mdpi-v4/ic_launcher.png", [2, 2, 2, 2]));
        return path;
    }

    private static byte[] BuildResources(string label)
        => ResourceTable(Package(0x7f, "com.example.bundle",
            Type(3, "string", Entry(0, "app_name", ConfigValue([], StringValue(label)))),
            Type(4, "mipmap", Entry(1, "ic_launcher",
                ConfigValue(DensityConfiguration(240), FileValue("res/mipmap-hdpi-v4/ic_launcher.png")),
                ConfigValue(DensityConfiguration(160), FileValue("res/mipmap-mdpi-v4/ic_launcher.png"))))));

    private static byte[] BuildManifest(
        string packageName = "com.example.bundle",
        string? versionName = "1.0.0",
        long versionCode = 42,
        long compileSdk = 33,
        long minSdk = 30,
        long? targetSdk = 33,
        IReadOnlyList<string>? permissions = null,
        string? label = "@string/app_name",
        string? icon = "@mipmap/ic_launcher",
        string? splitName = null,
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

    private static byte[] FileValue(string path)
        => FieldBytes(4, FieldBytes(5, Concat(FieldString(1, path), FieldVarint(2, 1))));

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