using System.IO.Compression;
using System.Security.Cryptography;
using System.Text;
using UotanStudio.Core;
using UotanStudio.Firmware.Application.Formats;
using UotanStudio.Firmware.Formats.Apk;
using UotanStudio.Firmware.Formats.Apk.Signing;
using UotanStudio.Firmware.Formats.AXml;
using Xunit;

namespace UotanStudio.Tests.Firmware;

/// <summary>
/// End-to-end tests for synthetic XAPK/APKS containers: detection, metadata aggregation and
/// fallback, unpack/pack round trips, container signing and verification, and installable APK extraction.
/// </summary>
[Collection("Workspace state")]
public class AndroidPackageContainerIntegrationTests : IDisposable
{
    private const string AndroidNamespace = "http://schemas.android.com/apk/res/android";
    private readonly string _root;
    private ApkSignerKeyMaterial? _keyMaterial;

    public AndroidPackageContainerIntegrationTests()
    {
        _root = Path.Combine(Path.GetTempPath(), "uotan-package-container-" + Guid.NewGuid().ToString("N"));
        Directory.CreateDirectory(_root);
        FirmwareFormatRegistry.RegisterAll();
    }

    public void Dispose()
    {
        _keyMaterial?.Dispose();
        try { Directory.Delete(_root, recursive: true); } catch { }
    }

    private ApkSignerKeyMaterial KeyMaterial => _keyMaterial ??= LoadKeyMaterial();

    private ApkSignerKeyMaterial LoadKeyMaterial()
    {
        var keyFiles = ApkSigningKeyGenerator.Generate(
            new ApkSigningKeyOptions { CommonName = "Uotan Package Container Test", KeyType = ApkSigningKeyType.Rsa2048 },
            _root, "container-key");
        return ApkSignerKeyMaterial.Load(keyFiles.PrivateKeyPath, null, keyFiles.CertificatePath, null);
    }

    [Fact]
    public void DetectKind_AndFormatDetection_IdentifyApkXapkApksAndApkm()
    {
        var apk = Path.Combine(_root, "plain.apk");
        CreateApkFile(apk, BuildManifest("com.example.single", "1.0", 1, 24, 34));
        var xapk = WriteStandardXapk("sample.xapk");
        var apkm = Path.Combine(_root, "sample.apkm");
        File.Copy(xapk, apkm);
        var apks = WriteStandardApks("sample.apks");
        var zip = Path.Combine(_root, "plain.zip");
        CreateZipFile(zip, ("readme.txt", "not an Android package"u8.ToArray()));
        var text = Path.Combine(_root, "plain.bin");
        File.WriteAllText(text, "not a container");

        Assert.Equal(AndroidPackageKind.Apk, AndroidPackageParser.DetectKind(apk));
        Assert.Equal(AndroidPackageKind.Xapk, AndroidPackageParser.DetectKind(xapk));
        Assert.Equal(AndroidPackageKind.Xapk, AndroidPackageParser.DetectKind(apkm));
        Assert.Equal(AndroidPackageKind.Apks, AndroidPackageParser.DetectKind(apks));
        Assert.Equal(AndroidPackageKind.None, AndroidPackageParser.DetectKind(zip));
        Assert.Equal(AndroidPackageKind.None, AndroidPackageParser.DetectKind(text));

        Assert.Equal("Android Package (APK)", FormatDetector.Detect(apk)?.FormatName);
        Assert.Equal("Android Package Set (XAPK)", FormatDetector.Detect(xapk)?.FormatName);
        Assert.Equal("Android Package Set (XAPK)", FormatDetector.Detect(apkm)?.FormatName);
        Assert.Equal("Android App Bundle Set (APKS)", FormatDetector.Detect(apks)?.FormatName);
        Assert.NotEqual("Android Package Set (XAPK)", FormatDetector.Detect(zip)?.FormatName);
        Assert.NotEqual("Android App Bundle Set (APKS)", FormatDetector.Detect(zip)?.FormatName);
    }

    [Fact]
    public void Analyze_StandardXapkAndApks_AggregatesInnerMetadata()
    {
        var xapk = WriteStandardXapk("analyze.xapk");
        var info = AndroidPackageParser.Analyze(xapk, "en-US", TestContext.Current.CancellationToken);
        Assert.Equal("Android Package Set (XAPK)", info.FormatName);
        Assert.Equal("com.example.container", info.PackageName);
        Assert.Equal("2.3.4", info.VersionName);
        Assert.Equal(23, info.VersionCode);
        Assert.Equal(24, info.MinSdkVersion);
        Assert.Equal(34, info.TargetSdkVersion);
        Assert.Equal(["arm64-v8a"], info.Abis);
        Assert.Equal(["android.permission.INTERNET"], info.Permissions);
        Assert.Equal(["base.apk", "config.arm64_v8a.apk"], info.SplitApkPaths);
        Assert.Equal(4, info.EntryCount);
        Assert.Empty(info.SigningSchemes);
        Assert.Contains("Android Package Set (XAPK)", info.Describe());

        var apks = WriteStandardApks("analyze.apks");
        var bundleInfo = AndroidPackageParser.Analyze(apks, null, TestContext.Current.CancellationToken);
        Assert.Equal("Android App Bundle Set (APKS)", bundleInfo.FormatName);
        Assert.Equal("com.example.bundle", bundleInfo.PackageName);
        Assert.Equal("1.2.3", bundleInfo.VersionName);
        Assert.Equal(12, bundleInfo.VersionCode);
        Assert.Equal(24, bundleInfo.MinSdkVersion);
        Assert.Equal(34, bundleInfo.TargetSdkVersion);
        Assert.Equal(["arm64-v8a"], bundleInfo.Abis);
        Assert.Equal(["android.permission.CAMERA"], bundleInfo.Permissions);
        Assert.Equal(["instant/instant-base.apk", "splits/base-master.apk", "splits/config.arm64_v8a.apk"], bundleInfo.SplitApkPaths);
        Assert.Equal(4, bundleInfo.EntryCount);
        Assert.Empty(bundleInfo.SigningSchemes);
    }

    [Fact]
    public void Analyze_XapkMetadataFallback_UsesOuterJsonForMissingManifestFields()
    {
        var baseApk = CreateApkBytes(BuildManifest(packageName: "com.example.fallback"));
        var splitApk = CreateApkBytes(BuildManifest(packageName: "com.example.fallback", splitName: "config.arm64_v8a"), "arm64-v8a");
        const string json = """{"xapk_version":2,"package_name":"com.example.fallback","name":"Fallback","version_code":"56","version_name":"5.6","min_sdk_version":"26","target_sdk_version":"34","permissions":["android.permission.CAMERA"],"split_apks":[{"file":"base.apk","id":"base"},{"file":"config.arm64_v8a.apk","id":"config.arm64_v8a"}]}""";
        var path = Path.Combine(_root, "fallback.xapk");
        CreateZipFile(path, ("manifest.json", Encoding.UTF8.GetBytes(json)), ("base.apk", baseApk), ("config.arm64_v8a.apk", splitApk));

        var info = AndroidPackageParser.Analyze(path, null, TestContext.Current.CancellationToken);

        Assert.Equal("Android Package Set (XAPK)", info.FormatName);
        Assert.Equal("com.example.fallback", info.PackageName);
        Assert.Equal("5.6", info.VersionName);
        Assert.Equal(56, info.VersionCode);
        Assert.Equal(26, info.MinSdkVersion);
        Assert.Equal(34, info.TargetSdkVersion);
        Assert.Equal(["android.permission.CAMERA"], info.Permissions);
        Assert.Equal(["arm64-v8a"], info.Abis);
        Assert.Equal(["base.apk", "config.arm64_v8a.apk"], info.SplitApkPaths);
    }

    [Fact]
    public void Analyze_InfoJsonMetadata_FallsBackForPackageAndArches()
    {
        var baseApk = CreateApkBytes(BuildManifest());
        var splitApk = CreateApkBytes(BuildManifest(splitName: "config.arm64_v8a"), "arm64-v8a");
        const string json = """{"label":"Info Fixture","pname":"com.example.info","versioncode":9,"arches":["x86_64"]}""";
        var path = Path.Combine(_root, "info.xapk");
        CreateZipFile(path, ("info.json", Encoding.UTF8.GetBytes(json)), ("base.apk", baseApk), ("config.arm64_v8a.apk", splitApk));

        var info = AndroidPackageParser.Analyze(path, null, TestContext.Current.CancellationToken);

        Assert.Equal("Android Package Set (XAPK)", info.FormatName);
        Assert.Equal("com.example.info", info.PackageName);
        Assert.Equal(9, info.VersionCode);
        Assert.Equal("Info Fixture", info.ApplicationName);
        Assert.Equal(["arm64-v8a", "x86_64"], info.Abis);
        Assert.Equal(["base.apk", "config.arm64_v8a.apk"], info.SplitApkPaths);
    }

    [Fact]
    public async Task UnpackAndPack_ContainerRoundTrip_PreservesEntriesAndMetadata()
    {
        var cancellationToken = TestContext.Current.CancellationToken;
        var xapk = WriteStandardXapk("roundtrip.xapk");
        await VerifyRoundTripAsync(xapk, "xapk-metadata.txt", "com.example.container", cancellationToken);
        var apks = WriteStandardApks("roundtrip.apks");
        await VerifyRoundTripAsync(apks, "apks-metadata.txt", "com.example.bundle", cancellationToken);
    }

    [Fact]
    public async Task SignPackage_Container_ReSignsInnerApksAndVerifies()
    {
        var cancellationToken = TestContext.Current.CancellationToken;
        var cases = new[]
        {
            (Input: WriteStandardXapk("sign.xapk"), BaseEntry: "base.apk"),
            (Input: WriteStandardApks("sign.apks"), BaseEntry: "splits/base-master.apk"),
        };

        foreach (var (input, baseEntry) in cases)
        {
            var unsignedVerification = ApkSignatureVerifier.VerifyPackage(input, cancellationToken);
            Assert.Equal(ApkSchemeStatus.NotPresent, unsignedVerification.V1);
            Assert.Equal(ApkSchemeStatus.NotPresent, unsignedVerification.V2);
            Assert.Equal(ApkSchemeStatus.NotPresent, unsignedVerification.V3);
            Assert.Empty(unsignedVerification.Problems);

            var signed = Path.Combine(_root, "signed-" + Path.GetFileName(input));
            AndroidPackageSigner.Sign(input, signed, KeyMaterial, null, cancellationToken);
            var verification = ApkSignatureVerifier.VerifyPackage(signed, cancellationToken);
            Assert.Equal(ApkSchemeStatus.Valid, verification.V1);
            Assert.Equal(ApkSchemeStatus.Valid, verification.V2);
            Assert.Equal(ApkSchemeStatus.Valid, verification.V3);
            Assert.Empty(verification.Problems);
            Assert.Contains(verification.SignerSubjects, subject => subject.Contains("Uotan Package Container Test", StringComparison.Ordinal));

            var originalEntries = ReadEntries(input);
            var signedEntries = ReadEntries(signed);
            Assert.Equal(originalEntries.Keys.OrderBy(key => key, StringComparer.Ordinal), signedEntries.Keys.OrderBy(key => key, StringComparer.Ordinal));
            foreach (var (name, content) in originalEntries.Where(pair => !pair.Key.EndsWith(".apk", StringComparison.OrdinalIgnoreCase)))
            {
                Assert.Equal(content, signedEntries[name]);
            }

            var extractDirectory = Path.Combine(_root, "signed-install-" + Path.GetFileName(input));
            var extracted = await AndroidPackageInstaller.ExtractInstallableApksAsync(signed, extractDirectory, cancellationToken);
            Assert.Equal(2, extracted.Count);
            foreach (var apk in extracted)
            {
                var innerVerification = ApkSignatureVerifier.Verify(apk, cancellationToken);
                Assert.Equal(ApkSchemeStatus.Valid, innerVerification.V1);
                Assert.Equal(ApkSchemeStatus.Valid, innerVerification.V2);
                Assert.Equal(ApkSchemeStatus.Valid, innerVerification.V3);
                Assert.Empty(innerVerification.Problems);
            }

            var tampered = Path.Combine(_root, "tampered-" + Path.GetFileName(input));
            WriteTamperedContainer(signed, tampered, baseEntry);
            var tamperedVerification = ApkSignatureVerifier.VerifyPackage(tampered, cancellationToken);
            Assert.Equal(ApkSchemeStatus.Invalid, tamperedVerification.V1);
            Assert.Equal(ApkSchemeStatus.Invalid, tamperedVerification.V2);
            Assert.Equal(ApkSchemeStatus.Invalid, tamperedVerification.V3);
            Assert.Contains(tamperedVerification.Problems, problem => problem.StartsWith(baseEntry + ": ", StringComparison.Ordinal));

            var resigned = Path.Combine(_root, "resigned-" + Path.GetFileName(input));
            AndroidPackageSigner.Sign(signed, resigned, KeyMaterial, null, cancellationToken);
            var resignedVerification = ApkSignatureVerifier.VerifyPackage(resigned, cancellationToken);
            Assert.Equal(ApkSchemeStatus.Valid, resignedVerification.V1);
            Assert.Equal(ApkSchemeStatus.Valid, resignedVerification.V2);
            Assert.Equal(ApkSchemeStatus.Valid, resignedVerification.V3);
            Assert.Empty(resignedVerification.Problems);
        }
    }

    [Fact]
    public void SignPackage_Apk_DelegatesToApkSigner()
    {
        var cancellationToken = TestContext.Current.CancellationToken;
        var apk = Path.Combine(_root, "direct.apk");
        CreateApkFile(apk, BuildManifest("com.example.direct", "1.0", 1, 24, 34));
        var signed = Path.Combine(_root, "direct-signed.apk");
        AndroidPackageSigner.Sign(apk, signed, KeyMaterial, null, cancellationToken);

        var verification = ApkSignatureVerifier.VerifyPackage(signed, cancellationToken);

        Assert.Equal(ApkSchemeStatus.Valid, verification.V1);
        Assert.Equal(ApkSchemeStatus.Valid, verification.V2);
        Assert.Equal(ApkSchemeStatus.Valid, verification.V3);
        Assert.Empty(verification.Problems);
    }

    [Fact]
    public async Task ExtractInstallableApks_SelectsPlatformInstallSet()
    {
        var cancellationToken = TestContext.Current.CancellationToken;
        var xapk = WriteStandardXapk("extract.xapk");
        var xapkEntries = ReadEntries(xapk);
        var xapkDirectory = Path.Combine(_root, "extract-xapk");
        var xapkResult = await AndroidPackageInstaller.ExtractInstallableApksAsync(xapk, xapkDirectory, cancellationToken);
        Assert.Equal(["base.apk", "config.arm64_v8a.apk"], xapkResult.Select(path => Path.GetFileName(path) ?? string.Empty));
        foreach (var apk in xapkResult)
        {
            Assert.True(Path.GetFullPath(apk).StartsWith(Path.GetFullPath(xapkDirectory), StringComparison.OrdinalIgnoreCase), apk);
            Assert.Equal(xapkEntries[Path.GetFileName(apk)], await File.ReadAllBytesAsync(apk, cancellationToken));
        }

        var infoBase = CreateApkBytes(BuildManifest(packageName: "com.example.info"));
        var infoSplit = CreateApkBytes(BuildManifest(packageName: "com.example.info", splitName: "config.arm64_v8a"), "arm64-v8a");
        var infoPath = Path.Combine(_root, "extract-info.xapk");
        CreateZipFile(infoPath,
            ("info.json", "{\"pname\":\"com.example.info\"}"u8.ToArray()),
            ("nested/hidden.apk", infoSplit),
            ("config.arm64_v8a.apk", infoSplit),
            ("base.apk", infoBase));
        var infoResult = await AndroidPackageInstaller.ExtractInstallableApksAsync(infoPath, Path.Combine(_root, "extract-info"), cancellationToken);
        Assert.Equal(["config.arm64_v8a.apk", "base.apk"], infoResult.Select(path => Path.GetFileName(path) ?? string.Empty));

        var apks = WriteStandardApks("extract.apks");
        var apksResult = await AndroidPackageInstaller.ExtractInstallableApksAsync(apks, Path.Combine(_root, "extract-apks"), cancellationToken);
        Assert.Equal(["base-master.apk", "config.arm64_v8a.apk"], apksResult.Select(path => Path.GetFileName(path) ?? string.Empty));

        var universalApk = CreateApkBytes(BuildManifest("com.example.universal", "1.0", 1, 24, 34));
        var universalPath = Path.Combine(_root, "universal.apks");
        CreateZipFile(universalPath, ("toc.pb", [1, 2, 3, 4]), ("universal.apk", universalApk));
        var universalResult = await AndroidPackageInstaller.ExtractInstallableApksAsync(universalPath, Path.Combine(_root, "extract-universal"), cancellationToken);
        Assert.Equal(["universal.apk"], universalResult.Select(path => Path.GetFileName(path) ?? string.Empty));

        var standalonePath = Path.Combine(_root, "standalone.apks");
        CreateZipFile(standalonePath,
            ("toc.pb", [1, 2, 3, 4]),
            ("standalones/app-x86.apk", CreateApkBytes(BuildManifest("com.example.standalone", "1.0", 1, 24, 34), "x86")),
            ("standalones/app-arm64-v8a.apk", CreateApkBytes(BuildManifest("com.example.standalone", "1.0", 1, 24, 34), "arm64-v8a")));
        var standaloneResult = await AndroidPackageInstaller.ExtractInstallableApksAsync(standalonePath, Path.Combine(_root, "extract-standalone"), cancellationToken);
        Assert.Equal(["app-arm64-v8a.apk"], standaloneResult.Select(path => Path.GetFileName(path) ?? string.Empty));

        var direct = Path.Combine(_root, "direct-input.apk");
        CreateApkFile(direct, BuildManifest("com.example.direct", "1.0", 1, 24, 34));
        var directResult = await AndroidPackageInstaller.ExtractInstallableApksAsync(direct, Path.Combine(_root, "extract-direct"), cancellationToken);
        Assert.Single(directResult);
        Assert.Equal(Path.GetFullPath(direct), Path.GetFullPath(directResult[0]));
    }

    private async Task VerifyRoundTripAsync(string input, string metadataFileName, string packageName, CancellationToken cancellationToken)
    {
        var originalEntries = ReadEntries(input);
        var handler = FormatDetector.Detect(input);
        Assert.NotNull(handler);
        var packable = Assert.IsAssignableFrom<IWritableFormatHandler>(handler);
        var unpackDirectory = Path.Combine(_root, "unpack-" + Path.GetFileName(input));
        var unpack = await handler.UnpackAsync(input, unpackDirectory, cancellationToken: cancellationToken);
        Assert.True(unpack.Success, unpack.Summary);
        foreach (var (name, content) in originalEntries)
        {
            var extracted = Path.Combine(unpackDirectory, name.Replace('/', Path.DirectorySeparatorChar));
            Assert.True(File.Exists(extracted), name);
            Assert.Equal(content, await File.ReadAllBytesAsync(extracted, cancellationToken));
        }

        var metadataPath = Path.Combine(unpackDirectory, metadataFileName);
        Assert.True(File.Exists(metadataPath), metadataPath);
        Assert.Contains("Package: " + packageName, await File.ReadAllTextAsync(metadataPath, cancellationToken));
        Assert.True(File.Exists(Path.Combine(unpackDirectory, "metadata.json")));

        var repacked = Path.Combine(_root, "repacked-" + Path.GetFileName(input));
        var pack = await packable.PackAsync(unpackDirectory, repacked, cancellationToken);
        Assert.True(pack.Success, pack.Summary);
        var repackedEntries = ReadEntries(repacked);
        Assert.Equal(originalEntries.Keys.OrderBy(name => name, StringComparer.Ordinal), repackedEntries.Keys.OrderBy(name => name, StringComparer.Ordinal));
        foreach (var (name, content) in originalEntries)
        {
            Assert.Equal(content, repackedEntries[name]);
        }

        var originalInfo = AndroidPackageParser.Analyze(input);
        var repackedInfo = AndroidPackageParser.Analyze(repacked);
        Assert.Equal(originalInfo.FormatName, repackedInfo.FormatName);
        Assert.Equal(originalInfo.PackageName, repackedInfo.PackageName);
        Assert.Equal(originalInfo.VersionName, repackedInfo.VersionName);
        Assert.Equal(originalInfo.VersionCode, repackedInfo.VersionCode);
        Assert.Equal(originalInfo.MinSdkVersion, repackedInfo.MinSdkVersion);
        Assert.Equal(originalInfo.TargetSdkVersion, repackedInfo.TargetSdkVersion);
        Assert.Equal(originalInfo.Permissions, repackedInfo.Permissions);
        Assert.Equal(originalInfo.Abis, repackedInfo.Abis);
        Assert.Equal(originalInfo.SplitApkPaths, repackedInfo.SplitApkPaths);
    }

    private static void WriteTamperedContainer(string signedPath, string tamperedPath, string innerEntryName)
    {
        var entries = ReadEntries(signedPath);
        var inner = entries[innerEntryName];
        var index = inner.AsSpan().IndexOf("uotan-fixture-payload"u8);
        Assert.True(index >= 0, innerEntryName);
        inner[index] ^= 0x01;
        entries[innerEntryName] = inner;
        CreateZipFile(tamperedPath, entries.Select(pair => (pair.Key, pair.Value)).ToArray());
    }

    private static Dictionary<string, byte[]> ReadEntries(string path)
    {
        var entries = new Dictionary<string, byte[]>(StringComparer.Ordinal);
        using var archive = ZipFile.OpenRead(path);
        foreach (var entry in archive.Entries)
        {
            if (entry.FullName.EndsWith('/', StringComparison.Ordinal))
            {
                continue;
            }

            using var input = entry.Open();
            using var memory = new MemoryStream();
            input.CopyTo(memory);
            entries[entry.FullName] = memory.ToArray();
        }

        return entries;
    }

    private static void CreateZipFile(string path, params (string Name, byte[] Content)[] entries)
    {
        using var archive = ZipFile.Open(path, ZipArchiveMode.Create);
        foreach (var (name, content) in entries)
        {
            var entry = archive.CreateEntry(name, CompressionLevel.Optimal);
            using var output = entry.Open();
            output.Write(content);
        }
    }

    private static byte[] CreateApkBytes(byte[] manifest, string? abi = null)
    {
        using var memory = new MemoryStream();
        using (var archive = new ZipArchive(memory, ZipArchiveMode.Create, leaveOpen: true))
        {
            WriteStoredEntry(archive, "AndroidManifest.xml", manifest);
            WriteStoredEntry(archive, "classes.dex", "uotan-fixture-payload"u8.ToArray());
            if (abi is not null)
            {
                WriteStoredEntry(archive, $"lib/{abi}/libfixture.so", "uotan-fixture-native"u8.ToArray());
            }
        }

        return memory.ToArray();
    }

    private static void CreateApkFile(string path, byte[] manifest, string? abi = null)
        => File.WriteAllBytes(path, CreateApkBytes(manifest, abi));

    private static void WriteStoredEntry(ZipArchive archive, string name, byte[] content)
    {
        var entry = archive.CreateEntry(name, CompressionLevel.NoCompression);
        using var output = entry.Open();
        output.Write(content);
    }

    private string WriteStandardXapk(string fileName)
    {
        const string packageName = "com.example.container";
        const string json = """{"xapk_version":2,"package_name":"com.example.container","name":"Container Fixture","version_code":"23","version_name":"2.3.4","min_sdk_version":"24","target_sdk_version":"34","permissions":["android.permission.INTERNET"],"split_apks":[{"file":"base.apk","id":"base"},{"file":"config.arm64_v8a.apk","id":"config.arm64_v8a"}],"icon":"icon.png"}""";
        var path = Path.Combine(_root, fileName);
        CreateZipFile(path,
            ("manifest.json", Encoding.UTF8.GetBytes(json)),
            ("base.apk", CreateApkBytes(BuildManifest(packageName, "2.3.4", 23, 24, 34, ["android.permission.INTERNET"]))),
            ("config.arm64_v8a.apk", CreateApkBytes(BuildManifest(packageName, "2.3.4", 23, 24, 34, splitName: "config.arm64_v8a"), "arm64-v8a")),
            ("icon.png", [0x89, 0x50, 0x4E, 0x47, 0x0D, 0x0A, 0x1A, 0x0A]));
        return path;
    }

    private string WriteStandardApks(string fileName)
    {
        const string packageName = "com.example.bundle";
        var path = Path.Combine(_root, fileName);
        CreateZipFile(path,
            ("toc.pb", [1, 2, 3, 4]),
            ("splits/base-master.apk", CreateApkBytes(BuildManifest(packageName, "1.2.3", 12, 24, 34, ["android.permission.CAMERA"]))),
            ("splits/config.arm64_v8a.apk", CreateApkBytes(BuildManifest(packageName, "1.2.3", 12, 24, 34, splitName: "config.arm64_v8a"), "arm64-v8a")),
            ("instant/instant-base.apk", CreateApkBytes(BuildManifest(packageName, "1.2.3", 12, 24, 34, splitName: "instant-base"))));
        return path;
    }

    private static byte[] BuildManifest(
        string? packageName = null,
        string? versionName = null,
        long versionCode = 0,
        long? minSdk = null,
        long? targetSdk = null,
        IReadOnlyList<string>? permissions = null,
        string? splitName = null)
    {
        var document = new AXmlDocument();
        document.Namespaces.Add(new AXmlNamespace { Prefix = "android", Uri = AndroidNamespace });
        var root = new AXmlElement { Name = "manifest" };
        if (packageName is not null)
        {
            root.Attributes.Add(new AXmlAttribute { Name = "package", RawValue = packageName, ValueType = AXmlValueType.String });
        }

        if (versionName is not null)
        {
            root.Attributes.Add(new AXmlAttribute { Name = "versionName", RawValue = versionName, ValueType = AXmlValueType.String });
        }

        if (versionCode > 0)
        {
            root.Attributes.Add(new AXmlAttribute { Name = "versionCode", ValueType = AXmlValueType.IntDec, ValueData = (uint)versionCode });
        }

        if (splitName is not null)
        {
            root.Attributes.Add(new AXmlAttribute { Name = "split", RawValue = splitName, ValueType = AXmlValueType.String });
        }

        if (minSdk is not null || targetSdk is not null)
        {
            var usesSdk = new AXmlElement { Name = "uses-sdk" };
            if (minSdk is not null)
            {
                usesSdk.Attributes.Add(new AXmlAttribute { Name = "minSdkVersion", Namespace = AndroidNamespace, ValueType = AXmlValueType.IntDec, ValueData = (uint)minSdk.Value });
            }

            if (targetSdk is not null)
            {
                usesSdk.Attributes.Add(new AXmlAttribute { Name = "targetSdkVersion", Namespace = AndroidNamespace, ValueType = AXmlValueType.IntDec, ValueData = (uint)targetSdk.Value });
            }

            root.Children.Add(usesSdk);
        }

        if (permissions is not null)
        {
            foreach (var permission in permissions)
            {
                var element = new AXmlElement { Name = "uses-permission" };
                element.Attributes.Add(new AXmlAttribute { Name = "name", Namespace = AndroidNamespace, RawValue = permission, ValueType = AXmlValueType.String });
                root.Children.Add(element);
            }
        }

        document.Root = root;
        return AXmlWriter.Write(document);
    }
}