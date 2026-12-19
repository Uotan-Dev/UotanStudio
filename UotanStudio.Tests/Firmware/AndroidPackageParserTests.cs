using System.IO.Compression;
using System.Security.Cryptography;
using System.Security.Cryptography.Pkcs;
using System.Security.Cryptography.X509Certificates;
using System.Text;
using UotanStudio.Firmware.Formats.Apk;
using UotanStudio.Firmware.Formats.Apk.Signing;
using UotanStudio.Firmware.Formats.AXml;
using UotanStudio.Hash.Digests;
using Xunit;

namespace UotanStudio.Tests.Firmware;

[Collection("Workspace state")]
public class AndroidPackageParserTests : IDisposable
{
    private readonly string _root;

    public AndroidPackageParserTests()
    {
        _root = Path.Combine(Path.GetTempPath(), "uotan-apk-parser-tests-" + Guid.NewGuid().ToString("N"));
        Directory.CreateDirectory(_root);
    }

    public void Dispose()
    {
        try { Directory.Delete(_root, recursive: true); } catch { }
    }

    [Fact]
    public void DetectKind_RealStructureArchives_ReturnsExpectedKind()
    {
        var apk = Path.Combine(_root, "plain.apk");
        File.WriteAllBytes(apk, AndroidPackageTestFixtures.CreateApkBytes(packageName: "com.example.apk", versionName: "1.0", versionCode: 1, minSdk: 24, targetSdk: 34));
        var resourcesOnly = Path.Combine(_root, "resources.apk");
        AndroidPackageTestFixtures.CreateZipFile(resourcesOnly, ("resources.arsc", [1, 2, 3]));
        var xapkManifest = Path.Combine(_root, "manifest.xapk");
        AndroidPackageTestFixtures.CreateZipFile(xapkManifest,
            ("manifest.json", "{}"u8.ToArray()),
            ("base.apk", AndroidPackageTestFixtures.CreateApkBytes()));
        var xapkInfo = Path.Combine(_root, "info.xapk");
        AndroidPackageTestFixtures.CreateZipFile(xapkInfo,
            ("info.json", "{}"u8.ToArray()),
            ("nested/base.apk", AndroidPackageTestFixtures.CreateApkBytes()));
        var apks = Path.Combine(_root, "bundle.apks");
        AndroidPackageTestFixtures.CreateZipFile(apks,
            ("toc.pb", [1, 2, 3]),
            ("splits/base-master.apk", AndroidPackageTestFixtures.CreateApkBytes()));
        var precedence = Path.Combine(_root, "precedence.apks");
        AndroidPackageTestFixtures.CreateZipFile(precedence,
            ("toc.pb", [1]),
            ("manifest.json", "{}"u8.ToArray()),
            ("base.apk", AndroidPackageTestFixtures.CreateApkBytes()));
        var zip = Path.Combine(_root, "plain.zip");
        AndroidPackageTestFixtures.CreateZipFile(zip, ("readme.txt", "not android"u8.ToArray()));
        var nestedManifest = Path.Combine(_root, "nested-manifest.zip");
        AndroidPackageTestFixtures.CreateZipFile(nestedManifest,
            ("sub/manifest.json", "{}"u8.ToArray()),
            ("base.apk", AndroidPackageTestFixtures.CreateApkBytes()));
        var text = Path.Combine(_root, "text.bin");
        File.WriteAllText(text, "not a zip");
        var corrupt = Path.Combine(_root, "corrupt.xapk");
        File.WriteAllBytes(corrupt, [0x50, 0x4B, 0x03, 0x04, 0x00, 0x01]);
        var xapkWithoutApk = Path.Combine(_root, "empty.xapk");
        AndroidPackageTestFixtures.CreateZipFile(xapkWithoutApk, ("manifest.json", "{}"u8.ToArray()), ("icon.png", [1]));

        Assert.Equal(AndroidPackageKind.Apk, AndroidPackageParser.DetectKind(apk));
        Assert.Equal(AndroidPackageKind.Apk, AndroidPackageParser.DetectKind(resourcesOnly));
        Assert.Equal(AndroidPackageKind.Xapk, AndroidPackageParser.DetectKind(xapkManifest));
        Assert.Equal(AndroidPackageKind.Xapk, AndroidPackageParser.DetectKind(xapkInfo));
        Assert.Equal(AndroidPackageKind.Apks, AndroidPackageParser.DetectKind(apks));
        Assert.Equal(AndroidPackageKind.Apks, AndroidPackageParser.DetectKind(precedence));
        Assert.Equal(AndroidPackageKind.None, AndroidPackageParser.DetectKind(zip));
        Assert.Equal(AndroidPackageKind.None, AndroidPackageParser.DetectKind(nestedManifest));
        Assert.Equal(AndroidPackageKind.None, AndroidPackageParser.DetectKind(xapkWithoutApk));
        Assert.Equal(AndroidPackageKind.None, AndroidPackageParser.DetectKind(text));
        Assert.Equal(AndroidPackageKind.None, AndroidPackageParser.DetectKind(corrupt));
        Assert.Equal(AndroidPackageKind.None, AndroidPackageParser.DetectKind(Path.Combine(_root, "missing.xapk")));
    }

    [Fact]
    public void Analyze_XapkWithManifestJson_AggregatesBaseSplitsPermissionsAndIcon()
    {
        var baseApk = AndroidPackageTestFixtures.CreateApkBytes(
            packageName: "com.example.container", versionName: "2.3.4", versionCode: 23, minSdk: 24, targetSdk: 34,
            permissions: ["android.permission.INTERNET"], abi: "x86");
        var configApk = AndroidPackageTestFixtures.CreateApkBytes(
            packageName: "com.example.container", versionName: "2.3.4", versionCode: 23, minSdk: 24, targetSdk: 34,
            splitName: "config.arm64_v8a", abi: "arm64-v8a", permissions: ["android.permission.CAMERA"]);
        var json = """{"xapk_version":2,"package_name":"com.example.container","name":"Container Fixture","version_code":"23","version_name":"2.3.4","min_sdk_version":"24","target_sdk_version":"34","permissions":["android.permission.CAMERA"],"split_apks":[{"file":"app-main.apk","id":"base"},{"file":"config.arm64_v8a.apk","id":"config.arm64_v8a"}],"icon":"icons/app.png"}""";
        var icon = new byte[] { 0x89, 0x50, 0x4E, 0x47, 1, 2, 3 };
        var path = Path.Combine(_root, "analyze.xapk");
        AndroidPackageTestFixtures.CreateZipFile(path,
            ("manifest.json", Encoding.UTF8.GetBytes(json)),
            ("config.arm64_v8a.apk", configApk),
            ("app-main.apk", baseApk),
            ("icon.png", [0xAA, 0xBB]),
            ("icons/app.png", icon));

        var info = AndroidPackageParser.Analyze(path, "en-US", TestContext.Current.CancellationToken);

        Assert.Equal("Android Package Set (XAPK)", info.FormatName);
        Assert.Equal(path, info.FilePath);
        Assert.Equal(new FileInfo(path).Length, info.FileSize);
        Assert.Equal(5, info.EntryCount);
        Assert.Equal("com.example.container", info.PackageName);
        Assert.Equal("Container Fixture", info.ApplicationName);
        Assert.Equal("2.3.4", info.VersionName);
        Assert.Equal(23, info.VersionCode);
        Assert.Equal(24, info.MinSdkVersion);
        Assert.Equal(34, info.TargetSdkVersion);
        Assert.Equal(["arm64-v8a", "x86"], info.Abis);
        Assert.Equal(["android.permission.CAMERA", "android.permission.INTERNET"], info.Permissions);
        Assert.Equal(["app-main.apk", "config.arm64_v8a.apk"], info.SplitApkPaths);
        Assert.Equal(string.Empty, info.SplitName);
        Assert.Equal(icon, info.IconBytes);
        Assert.Equal("icons/app.png", info.IconPath);
        Assert.Contains("Android Package Set (XAPK)", info.Describe());
        Assert.Contains("splits: 2", info.Describe());
    }

    [Fact]
    public void Analyze_XapkWithInfoJson_FallsBackForPackageLabelVersionAndArches()
    {
        var path = Path.Combine(_root, "info.xapk");
        AndroidPackageTestFixtures.CreateZipFile(path,
            ("info.json", """{"label":"Info Fixture","pname":"com.example.info","versioncode":9,"versionname":"9.0","arches":["x86_64"]}"""u8.ToArray()),
            ("base.apk", AndroidPackageTestFixtures.CreateApkBytes()),
            ("config.arm64_v8a.apk", AndroidPackageTestFixtures.CreateApkBytes(splitName: "config.arm64_v8a", abi: "arm64-v8a")));

        var info = AndroidPackageParser.Analyze(path, null, TestContext.Current.CancellationToken);

        Assert.Equal("Android Package Set (XAPK)", info.FormatName);
        Assert.Equal("com.example.info", info.PackageName);
        Assert.Equal("Info Fixture", info.ApplicationName);
        Assert.Equal("9.0", info.VersionName);
        Assert.Equal(9, info.VersionCode);
        Assert.Equal(["arm64-v8a", "x86_64"], info.Abis);
        Assert.Equal(["base.apk", "config.arm64_v8a.apk"], info.SplitApkPaths);
    }

    [Fact]
    public void Analyze_XapkWithMalformedJson_FallsBackToBaseManifestFields()
    {
        var baseApk = AndroidPackageTestFixtures.CreateApkBytes(
            packageName: "com.example.base", versionName: "1.1", versionCode: 11, minSdk: 26, targetSdk: 35,
            permissions: ["android.permission.CAMERA"], label: "@string/app_name");
        var splitApk = AndroidPackageTestFixtures.CreateApkBytes(packageName: "com.example.base", splitName: "config.arm64_v8a", abi: "arm64-v8a");
        var path = Path.Combine(_root, "malformed.xapk");
        AndroidPackageTestFixtures.CreateZipFile(path,
            ("manifest.json", "{not valid json"u8.ToArray()),
            ("config.arm64_v8a.apk", splitApk),
            ("base.apk", baseApk));

        Assert.Equal(AndroidPackageKind.Xapk, AndroidPackageParser.DetectKind(path));
        var info = AndroidPackageParser.Analyze(path, null, TestContext.Current.CancellationToken);

        Assert.Equal("com.example.base", info.PackageName);
        Assert.Equal("1.1", info.VersionName);
        Assert.Equal(11, info.VersionCode);
        Assert.Equal(26, info.MinSdkVersion);
        Assert.Equal(35, info.TargetSdkVersion);
        Assert.Equal(["android.permission.CAMERA"], info.Permissions);
        Assert.Equal(["arm64-v8a"], info.Abis);
        Assert.Equal("@string/app_name", info.ApplicationName);
        Assert.Equal(string.Empty, info.SplitName);
    }

    [Fact]
    public void Analyze_Apks_SelectsBaseMasterAndMergesSplitMetadata()
    {
        var path = Path.Combine(_root, "bundle.apks");
        AndroidPackageTestFixtures.CreateZipFile(path,
            ("toc.pb", [1, 2, 3, 4]),
            ("instant/instant-base.apk", AndroidPackageTestFixtures.CreateApkBytes(
                packageName: "com.example.instant", versionName: "9.9", versionCode: 99, minSdk: 21, targetSdk: 21,
                splitName: "instant-base", abi: "arm64-v8a")),
            ("splits/base-master.apk", AndroidPackageTestFixtures.CreateApkBytes(
                packageName: "com.example.bundle", versionName: "1.2.3", versionCode: 12, minSdk: 24, targetSdk: 34,
                permissions: ["android.permission.CAMERA"], abi: "arm64-v8a", label: "Bundle App")),
            ("splits/config.arm64_v8a.apk", AndroidPackageTestFixtures.CreateApkBytes(
                packageName: "com.example.bundle", splitName: "config.arm64_v8a", abi: "arm64-v8a",
                permissions: ["android.permission.CAMERA"])),
            ("splits/config.x86_64.apk", AndroidPackageTestFixtures.CreateApkBytes(
                packageName: "com.example.bundle", splitName: "config.x86_64", abi: "x86_64",
                permissions: ["android.permission.INTERNET"])));

        var info = AndroidPackageParser.Analyze(path, null, TestContext.Current.CancellationToken);

        Assert.Equal("Android App Bundle Set (APKS)", info.FormatName);
        Assert.Equal("com.example.bundle", info.PackageName);
        Assert.Equal("Bundle App", info.ApplicationName);
        Assert.Equal("1.2.3", info.VersionName);
        Assert.Equal(12, info.VersionCode);
        Assert.Equal(24, info.MinSdkVersion);
        Assert.Equal(34, info.TargetSdkVersion);
        Assert.Equal(["android.permission.CAMERA", "android.permission.INTERNET"], info.Permissions);
        Assert.Equal(["arm64-v8a", "x86_64"], info.Abis);
        Assert.Equal(["instant/instant-base.apk", "splits/base-master.apk", "splits/config.arm64_v8a.apk", "splits/config.x86_64.apk"], info.SplitApkPaths);
        Assert.Equal(string.Empty, info.SplitName);
        Assert.Equal(5, info.EntryCount);
        Assert.Contains("splits: 4", info.Describe());
    }

    [Fact]
    public void AnalyzeForUnpack_Xapk_ReturnsManifestMetadataWithoutResourceLookup()
    {
        var path = Path.Combine(_root, "unpack-info.xapk");
        AndroidPackageTestFixtures.CreateZipFile(path,
            ("manifest.json", """{"package_name":"com.example.unpack","version_code":"7","version_name":"0.7","min_sdk_version":"25","target_sdk_version":"34","permissions":["android.permission.INTERNET"]}"""u8.ToArray()),
            ("base.apk", AndroidPackageTestFixtures.CreateApkBytes(splitName: null)),
            ("config.arm64_v8a.apk", AndroidPackageTestFixtures.CreateApkBytes(splitName: "config.arm64_v8a", abi: "arm64-v8a")));

        var info = AndroidPackageParser.AnalyzeForUnpack(path, TestContext.Current.CancellationToken);

        Assert.Equal("Android Package Set (XAPK)", info.FormatName);
        Assert.Equal("com.example.unpack", info.PackageName);
        Assert.Equal("0.7", info.VersionName);
        Assert.Equal(7, info.VersionCode);
        Assert.Equal(25, info.MinSdkVersion);
        Assert.Equal(34, info.TargetSdkVersion);
        Assert.Equal(["android.permission.INTERNET"], info.Permissions);
        Assert.Equal(["arm64-v8a"], info.Abis);
        Assert.Null(info.IconBytes);
    }

    [Fact]
    public void Analyze_NonPackageAndMissingFiles_ThrowDocumentedExceptions()
    {
        var text = Path.Combine(_root, "not-a-package.bin");
        File.WriteAllText(text, "not a zip");

        Assert.Throws<InvalidDataException>(() => AndroidPackageParser.Analyze(text, null, TestContext.Current.CancellationToken));
        Assert.Throws<InvalidDataException>(() => AndroidPackageParser.AnalyzeForUnpack(text, TestContext.Current.CancellationToken));
        Assert.Throws<FileNotFoundException>(() => AndroidPackageParser.Analyze(Path.Combine(_root, "missing.apk"), null, TestContext.Current.CancellationToken));
        Assert.Throws<ArgumentNullException>(() => AndroidPackageParser.Analyze(null!, null, TestContext.Current.CancellationToken));
    }

    [Theory]
    [InlineData("SHA1")]
    [InlineData("SHA-256")]
    [InlineData("SHA-512")]
    public void VerifyPackage_V1ManifestDigestAlgorithms_ReportsValid(string digestPrefix)
    {
        using var rsa = RSA.Create(2048);
        var request = new CertificateRequest("CN=Uotan v1 digest test", rsa, HashAlgorithmName.SHA256, RSASignaturePadding.Pkcs1);
        using var certificate = request.CreateSelfSigned(DateTimeOffset.UtcNow.AddDays(-1), DateTimeOffset.UtcNow.AddYears(1));
        var apk = Path.Combine(_root, "v1-" + digestPrefix + ".apk");
        AndroidPackageTestFixtures.CreateV1SignedApk(apk, certificate, digestPrefix, corruptSectionDigest: false);

        var verification = ApkSignatureVerifier.Verify(apk, TestContext.Current.CancellationToken);

        Assert.Equal(ApkSchemeStatus.Valid, verification.V1);
        Assert.Equal(ApkSchemeStatus.NotPresent, verification.V2);
        Assert.Equal(ApkSchemeStatus.NotPresent, verification.V3);
        Assert.Empty(verification.Problems);
        Assert.Single(verification.SignerSubjects);
    }

    [Fact]
    public void VerifyPackage_V1SectionDigestMismatch_ReportsInvalid()
    {
        using var rsa = RSA.Create(2048);
        var request = new CertificateRequest("CN=Uotan v1 section test", rsa, HashAlgorithmName.SHA256, RSASignaturePadding.Pkcs1);
        using var certificate = request.CreateSelfSigned(DateTimeOffset.UtcNow.AddDays(-1), DateTimeOffset.UtcNow.AddYears(1));
        var apk = Path.Combine(_root, "v1-section-inside.apk");
        AndroidPackageTestFixtures.CreateV1SignedApk(apk, certificate, "SHA-256", corruptSectionDigest: true);

        var verification = ApkSignatureVerifier.Verify(apk, TestContext.Current.CancellationToken);

        Assert.Equal(ApkSchemeStatus.Invalid, verification.V1);
        Assert.Contains(verification.Problems, problem => problem.StartsWith("v1: manifest section digest mismatch", StringComparison.Ordinal));
    }
}

internal static class AndroidPackageTestFixtures
{
    private const string AndroidNamespace = "http://schemas.android.com/apk/res/android";

    internal static byte[] CreateApkBytes(
        string? packageName = null,
        string? versionName = null,
        long versionCode = 0,
        long? minSdk = null,
        long? targetSdk = null,
        IReadOnlyList<string>? permissions = null,
        string? splitName = null,
        string? abi = null,
        string? label = null,
        string? payload = null)
    {
        using var memory = new MemoryStream();
        using (var archive = new ZipArchive(memory, ZipArchiveMode.Create, leaveOpen: true))
        {
            WriteStoredEntry(archive, "AndroidManifest.xml", BuildManifest(packageName, versionName, versionCode, minSdk, targetSdk, permissions, splitName, label));
            WriteStoredEntry(archive, "classes.dex", Encoding.UTF8.GetBytes(payload ?? "uotan-fixture-payload"));
            if (abi is not null)
            {
                WriteStoredEntry(archive, $"lib/{abi}/libfixture.so", "uotan-fixture-native"u8.ToArray());
            }
        }
        return memory.ToArray();
    }

    internal static void CreateZipFile(string path, params (string Name, byte[] Content)[] entries)
    {
        using var archive = ZipFile.Open(path, ZipArchiveMode.Create);
        foreach (var (name, content) in entries)
        {
            var entry = archive.CreateEntry(name, CompressionLevel.Optimal);
            using var output = entry.Open();
            output.Write(content);
        }
    }

    internal static Dictionary<string, byte[]> ReadEntries(string path)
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

    internal static ApkSignerKeyMaterial LoadKeyMaterial(string directory)
    {
        var files = ApkSigningKeyGenerator.Generate(
            new ApkSigningKeyOptions { CommonName = "Uotan Package Format Test", KeyType = ApkSigningKeyType.Rsa2048 },
            directory, "format-key");
        return ApkSignerKeyMaterial.Load(files.PrivateKeyPath, null, files.CertificatePath, null);
    }

    internal static void CreateV1SignedApk(string path, X509Certificate2 certificate, string digestPrefix, bool corruptSectionDigest)
    {
        var payload = "uotan-fixture-v1-payload"u8.ToArray();
        var digestHeader = digestPrefix + "-Digest";
        var manifestMain = "Manifest-Version: 1.0\r\nCreated-By: UotanStudio Tests\r\n\r\n";
        var manifestSection = $"Name: classes.dex\r\n{digestHeader}: {Convert.ToBase64String(ComputeDigest(digestPrefix, payload))}\r\n\r\n";
        var manifestBytes = Encoding.UTF8.GetBytes(manifestMain + manifestSection);
        var sectionDigest = corruptSectionDigest
            ? Convert.ToBase64String(ComputeDigest(digestPrefix, "corrupt-section"u8))
            : Convert.ToBase64String(ComputeDigest(digestPrefix, Encoding.UTF8.GetBytes(manifestSection)));
        var sfMain = $"Signature-Version: 1.0\r\nCreated-By: UotanStudio Tests\r\n{digestHeader}-Manifest: {Convert.ToBase64String(ComputeDigest(digestPrefix, manifestBytes))}\r\n{digestHeader}-Manifest-Main-Attributes: {Convert.ToBase64String(ComputeDigest(digestPrefix, Encoding.UTF8.GetBytes(manifestMain)))}\r\n\r\n";
        var sfSection = $"Name: classes.dex\r\n{digestHeader}: {sectionDigest}\r\n\r\n";
        var sfBytes = Encoding.UTF8.GetBytes(sfMain + sfSection);

        var cms = new SignedCms(new ContentInfo(sfBytes), detached: true);
        var cmsSigner = new CmsSigner(certificate)
        {
            IncludeOption = X509IncludeOption.EndCertOnly,
            DigestAlgorithm = new Oid("2.16.840.1.101.3.4.2.1")
        };
        cms.ComputeSignature(cmsSigner);
        var cmsBytes = cms.Encode();

        CreateZipFile(path,
            ("classes.dex", payload),
            ("META-INF/MANIFEST.MF", manifestBytes),
            ("META-INF/CERT.SF", sfBytes),
            ("META-INF/CERT.RSA", cmsBytes));
    }

    private static byte[] ComputeDigest(string digestPrefix, ReadOnlySpan<byte> data) => digestPrefix switch
    {
        "SHA1" => Sha1.ComputeHash(data),
        "SHA-256" => Sha256.ComputeHash(data),
        "SHA-512" => Sha512.ComputeHash(data),
        _ => throw new ArgumentOutOfRangeException(nameof(digestPrefix), digestPrefix, null)
    };

    private static void WriteStoredEntry(ZipArchive archive, string name, byte[] content)
    {
        var entry = archive.CreateEntry(name, CompressionLevel.NoCompression);
        using var output = entry.Open();
        output.Write(content);
    }

    private static byte[] BuildManifest(
        string? packageName,
        string? versionName,
        long versionCode,
        long? minSdk,
        long? targetSdk,
        IReadOnlyList<string>? permissions,
        string? splitName,
        string? label)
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
        if (label is not null)
        {
            root.Attributes.Add(new AXmlAttribute { Name = "label", RawValue = label, ValueType = AXmlValueType.String });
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