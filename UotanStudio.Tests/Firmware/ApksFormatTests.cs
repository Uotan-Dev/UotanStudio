using UotanStudio.Core;
using UotanStudio.Firmware.Application.Formats;
using UotanStudio.Firmware.Formats.Apk;
using UotanStudio.Firmware.Formats.Apk.Signing;
using UotanStudio.Firmware.Formats.Apks;
using Xunit;

namespace UotanStudio.Tests.Firmware;

[Collection("Workspace state")]
public class ApksFormatTests : IDisposable
{
    private readonly string _root;

    public ApksFormatTests()
    {
        _root = Path.Combine(Path.GetTempPath(), "uotan-apks-tests-" + Guid.NewGuid().ToString("N"));
        Directory.CreateDirectory(_root);
        FirmwareFormatRegistry.RegisterAll();
    }

    public void Dispose()
    {
        try { Directory.Delete(_root, recursive: true); } catch { }
    }

    [Fact]
    public async Task ApksFormatHandler_FormatIdentityAndDetection_MatchesApksContent()
    {
        var handler = new ApksFormatHandler();
        var apks = WriteStandardApks("identity.apks");
        var xapk = Path.Combine(_root, "xapk.xapk");
        AndroidPackageTestFixtures.CreateZipFile(xapk,
            ("manifest.json", """{"package_name":"com.example.xapk"}"""u8.ToArray()),
            ("base.apk", AndroidPackageTestFixtures.CreateApkBytes(packageName: "com.example.xapk")));
        var apk = Path.Combine(_root, "plain.apk");
        File.WriteAllBytes(apk, AndroidPackageTestFixtures.CreateApkBytes(packageName: "com.example.apk"));
        var zip = Path.Combine(_root, "plain.zip");
        AndroidPackageTestFixtures.CreateZipFile(zip, ("readme.txt", "plain"u8.ToArray()));

        Assert.Equal("Android App Bundle Set (APKS)", handler.FormatName);
        Assert.Equal(["apks"], handler.FileExtensions);
        Assert.True(handler.CanHandle(apks));
        Assert.False(handler.CanHandle(xapk));
        Assert.False(handler.CanHandle(apk));
        Assert.False(handler.CanHandle(zip));
        Assert.False(handler.CanHandle(Path.Combine(_root, "missing.apks")));
        Assert.Equal("Android App Bundle Set (APKS)", FormatDetector.Detect(apks)?.FormatName);

        var metadata = await handler.ReadMetadataAsync(apks, TestContext.Current.CancellationToken);

        Assert.True(metadata.Success, metadata.Summary);
        Assert.Contains("Android App Bundle Set (APKS)", metadata.Summary);
        Assert.Contains("package: com.example.bundle", metadata.Summary);
        Assert.Contains("splits: 3", metadata.Summary);
    }

    [Fact]
    public async Task Unpack_ExtractsNestedEntriesAndWritesMetadataText()
    {
        var cancellationToken = TestContext.Current.CancellationToken;
        var apks = WriteStandardApks("unpack.apks");
        var entries = AndroidPackageTestFixtures.ReadEntries(apks);
        var output = Path.Combine(_root, "unpack-out");

        var result = await new ApksFormatHandler().UnpackAsync(apks, output, cancellationToken: cancellationToken);

        Assert.True(result.Success, result.Summary);
        foreach (var (name, content) in entries)
        {
            Assert.Equal(content, await File.ReadAllBytesAsync(Path.Combine(output, name.Replace('/', Path.DirectorySeparatorChar)), cancellationToken));
        }
        var metadataPath = Path.Combine(output, "apks-metadata.txt");
        Assert.True(File.Exists(metadataPath));
        var text = await File.ReadAllTextAsync(metadataPath, cancellationToken);
        Assert.Contains("Package: com.example.bundle", text);
        Assert.Contains("Version: 1.2.3 (12)", text);
        Assert.Contains("Min SDK: 24", text);
        Assert.Contains("Target SDK: 34", text);
        Assert.Contains("arm64-v8a", text);
        Assert.Contains("android.permission.CAMERA", text);
        Assert.Contains("Split APKs:", text);
        Assert.Contains("splits/base-master.apk", text);
        Assert.Contains("instant/instant-base.apk", text);
        Assert.Contains("splits: 3", text);
        Assert.True(File.Exists(Path.Combine(output, "metadata.json")));
    }

    [Fact]
    public async Task Unpack_ZipSlipEntry_RejectedWithoutWritingOutsideOutput()
    {
        var cancellationToken = TestContext.Current.CancellationToken;
        var apks = Path.Combine(_root, "zip-slip.apks");
        AndroidPackageTestFixtures.CreateZipFile(apks,
            ("toc.pb", [1, 2, 3]),
            ("splits/base-master.apk", AndroidPackageTestFixtures.CreateApkBytes(packageName: "com.example.slip")),
            ("../escape.txt", [1, 2, 3]));

        var result = await new ApksFormatHandler().UnpackAsync(apks, Path.Combine(_root, "zip-slip-out"), cancellationToken: cancellationToken);

        Assert.False(result.Success);
        Assert.StartsWith("APKS unpack failed:", result.Summary);
        Assert.False(File.Exists(Path.Combine(_root, "escape.txt")));
    }

    [Fact]
    public async Task Unpack_OutputBudgetExceeded_Fails()
    {
        var cancellationToken = TestContext.Current.CancellationToken;
        var apks = Path.Combine(_root, "budget.apks");
        AndroidPackageTestFixtures.CreateZipFile(apks,
            ("toc.pb", [1, 2, 3]),
            ("splits/base-master.apk", AndroidPackageTestFixtures.CreateApkBytes(packageName: "com.example.budget", payload: new string('x', 4096))));

        var result = await new ApksFormatHandler().UnpackAsync(apks, Path.Combine(_root, "budget-out"), new UnpackOptions { MaximumOutputBytes = 1024 }, cancellationToken);

        Assert.False(result.Success);
        Assert.StartsWith("APKS unpack failed:", result.Summary);
        Assert.Contains("budget", result.Summary);
    }

    [Fact]
    public async Task Unpack_CancelledToken_ThrowsOperationCanceledException()
    {
        var apks = WriteStandardApks("cancel.apks");
        using var source = new CancellationTokenSource();
        source.Cancel();

        await Assert.ThrowsAnyAsync<OperationCanceledException>(() => new ApksFormatHandler().UnpackAsync(apks, Path.Combine(_root, "cancel-out"), cancellationToken: source.Token));
    }

    [Fact]
    public async Task Pack_UnpackedDirectory_RoundTripsAllEntriesAndMetadata()
    {
        var cancellationToken = TestContext.Current.CancellationToken;
        var handler = new ApksFormatHandler();
        var apks = WriteStandardApks("roundtrip.apks");
        var original = AndroidPackageTestFixtures.ReadEntries(apks);
        var unpacked = Path.Combine(_root, "roundtrip-unpack");
        var unpack = await handler.UnpackAsync(apks, unpacked, cancellationToken: cancellationToken);
        Assert.True(unpack.Success, unpack.Summary);
        var repacked = Path.Combine(_root, "roundtrip-repacked.apks");

        var pack = await handler.PackAsync(unpacked, repacked, cancellationToken);

        Assert.True(pack.Success, pack.Summary);
        var repackedEntries = AndroidPackageTestFixtures.ReadEntries(repacked);
        Assert.Equal(original.Keys.OrderBy(name => name, StringComparer.Ordinal), repackedEntries.Keys.OrderBy(name => name, StringComparer.Ordinal));
        foreach (var (name, content) in original)
        {
            Assert.Equal(content, repackedEntries[name]);
        }
        var info = AndroidPackageParser.Analyze(repacked, null, TestContext.Current.CancellationToken);
        Assert.Equal("Android App Bundle Set (APKS)", info.FormatName);
        Assert.Equal("com.example.bundle", info.PackageName);
        Assert.Equal("1.2.3", info.VersionName);
        Assert.Equal(12, info.VersionCode);
        Assert.Equal(24, info.MinSdkVersion);
        Assert.Equal(34, info.TargetSdkVersion);
        Assert.Equal(["android.permission.CAMERA"], info.Permissions);
        Assert.Equal(["arm64-v8a"], info.Abis);
        Assert.Equal(["instant/instant-base.apk", "splits/base-master.apk", "splits/config.arm64_v8a.apk"], info.SplitApkPaths);

        var copy = Path.Combine(_root, "roundtrip-copy.apks");
        var copyResult = await handler.PackAsync(apks, copy, cancellationToken);
        Assert.True(copyResult.Success, copyResult.Summary);
        Assert.Equal(await File.ReadAllBytesAsync(apks, cancellationToken), await File.ReadAllBytesAsync(copy, cancellationToken));
    }

    [Fact]
    public async Task Pack_DirectoryMissingRequiredEntries_Fails()
    {
        var cancellationToken = TestContext.Current.CancellationToken;
        var handler = new ApksFormatHandler();
        var withoutToc = Path.Combine(_root, "pack-no-toc");
        Directory.CreateDirectory(Path.Combine(withoutToc, "splits"));
        File.WriteAllBytes(Path.Combine(withoutToc, "splits", "base-master.apk"), AndroidPackageTestFixtures.CreateApkBytes(packageName: "com.example.notoc"));
        var firstOutput = Path.Combine(_root, "no-toc.apks");

        var first = await handler.PackAsync(withoutToc, firstOutput, cancellationToken);

        Assert.False(first.Success);
        Assert.StartsWith("APKS pack failed:", first.Summary);
        Assert.False(File.Exists(firstOutput));

        var withoutApk = Path.Combine(_root, "pack-no-apk");
        Directory.CreateDirectory(withoutApk);
        File.WriteAllBytes(Path.Combine(withoutApk, "toc.pb"), [1, 2, 3]);
        var secondOutput = Path.Combine(_root, "no-apk.apks");

        var second = await handler.PackAsync(withoutApk, secondOutput, cancellationToken);

        Assert.False(second.Success);
        Assert.StartsWith("APKS pack failed:", second.Summary);
        Assert.False(File.Exists(secondOutput));
    }

    [Fact]
    public async Task SignAndVerify_ApksContainer_SignsEveryInnerApkAndPreservesToc()
    {
        var cancellationToken = TestContext.Current.CancellationToken;
        using var material = AndroidPackageTestFixtures.LoadKeyMaterial(_root);
        var apks = WriteStandardApks("sign.apks");
        var original = AndroidPackageTestFixtures.ReadEntries(apks);
        var unsigned = ApkSignatureVerifier.VerifyPackage(apks, cancellationToken);
        Assert.Equal(ApkSchemeStatus.NotPresent, unsigned.V1);
        Assert.Equal(ApkSchemeStatus.NotPresent, unsigned.V2);
        Assert.Equal(ApkSchemeStatus.NotPresent, unsigned.V3);
        Assert.Empty(unsigned.Problems);
        var signed = Path.Combine(_root, "signed.apks");

        AndroidPackageSigner.Sign(apks, signed, material, null, cancellationToken);

        var verification = ApkSignatureVerifier.VerifyPackage(signed, cancellationToken);
        Assert.Equal(ApkSchemeStatus.Valid, verification.V1);
        Assert.Equal(ApkSchemeStatus.Valid, verification.V2);
        Assert.Equal(ApkSchemeStatus.Valid, verification.V3);
        Assert.Empty(verification.Problems);
        Assert.NotEmpty(verification.SignerSubjects);
        var signedEntries = AndroidPackageTestFixtures.ReadEntries(signed);
        Assert.Equal(original.Keys.OrderBy(name => name, StringComparer.Ordinal), signedEntries.Keys.OrderBy(name => name, StringComparer.Ordinal));
        Assert.Equal(original["toc.pb"], signedEntries["toc.pb"]);
        foreach (var innerName in original.Keys.Where(name => name.EndsWith(".apk", StringComparison.OrdinalIgnoreCase)))
        {
            var innerPath = Path.Combine(_root, "inner-" + innerName.Replace('/', '_'));
            await File.WriteAllBytesAsync(innerPath, signedEntries[innerName], cancellationToken);
            var inner = ApkSignatureVerifier.Verify(innerPath, cancellationToken);
            Assert.Equal(ApkSchemeStatus.Valid, inner.V1);
            Assert.Equal(ApkSchemeStatus.Valid, inner.V2);
            Assert.Equal(ApkSchemeStatus.Valid, inner.V3);
            Assert.Empty(inner.Problems);
        }
    }

    [Fact]
    public async Task VerifyPackage_TamperedSplitsApk_ReportsInvalidWithEntryPrefix()
    {
        var cancellationToken = TestContext.Current.CancellationToken;
        using var material = AndroidPackageTestFixtures.LoadKeyMaterial(_root);
        var apks = WriteStandardApks("tamper-source.apks");
        var signed = Path.Combine(_root, "tamper-signed.apks");
        AndroidPackageSigner.Sign(apks, signed, material, null, cancellationToken);
        var entries = AndroidPackageTestFixtures.ReadEntries(signed);
        var inner = entries["splits/base-master.apk"];
        var index = inner.AsSpan().IndexOf("uotan-fixture-payload"u8);
        Assert.True(index >= 0);
        inner[index] ^= 0x01;
        entries["splits/base-master.apk"] = inner;
        var tampered = Path.Combine(_root, "tampered.apks");
        AndroidPackageTestFixtures.CreateZipFile(tampered, entries.Select(pair => (pair.Key, pair.Value)).ToArray());

        var verification = ApkSignatureVerifier.VerifyPackage(tampered, cancellationToken);

        Assert.Equal(ApkSchemeStatus.Invalid, verification.V1);
        Assert.Equal(ApkSchemeStatus.Invalid, verification.V2);
        Assert.Equal(ApkSchemeStatus.Invalid, verification.V3);
        Assert.Contains(verification.Problems, problem => problem.StartsWith("splits/base-master.apk: ", StringComparison.Ordinal));
    }

    [Fact]
    public async Task ExtractInstallableApks_Apks_SelectsSingleInstallVariant()
    {
        var cancellationToken = TestContext.Current.CancellationToken;
        var apks = WriteStandardApks("extract.apks");
        var entries = AndroidPackageTestFixtures.ReadEntries(apks);
        var output = Path.Combine(_root, "extract-out");

        var splits = await AndroidPackageInstaller.ExtractInstallableApksAsync(apks, output, cancellationToken);

        Assert.Equal(["base-master.apk", "config.arm64_v8a.apk"], splits.Select(Path.GetFileName));
        foreach (var path in splits)
        {
            Assert.Equal(Path.GetFullPath(path), path);
            Assert.True(File.Exists(path));
            Assert.Equal(entries[Path.GetRelativePath(output, path).Replace('\\', '/')], await File.ReadAllBytesAsync(path, cancellationToken));
        }
        Assert.False(File.Exists(Path.Combine(output, "instant", "instant-base.apk")));

        var universalOnly = CreateApksWith("universal.apks", ("toc.pb", [1, 2, 3]), ("universal.apk", AndroidPackageTestFixtures.CreateApkBytes(packageName: "com.example.universal")));
        var universalResult = await AndroidPackageInstaller.ExtractInstallableApksAsync(universalOnly, Path.Combine(_root, "extract-universal"), cancellationToken);
        Assert.Equal(["universal.apk"], universalResult.Select(Path.GetFileName));

        var splitsAndUniversal = CreateApksWith("splits-universal.apks",
            ("toc.pb", [1, 2, 3]),
            ("universal.apk", AndroidPackageTestFixtures.CreateApkBytes(packageName: "com.example.universal")),
            ("splits/base-master.apk", AndroidPackageTestFixtures.CreateApkBytes(packageName: "com.example.universal")));
        var splitsAndUniversalResult = await AndroidPackageInstaller.ExtractInstallableApksAsync(splitsAndUniversal, Path.Combine(_root, "extract-splits-universal"), cancellationToken);
        Assert.Equal(["base-master.apk"], splitsAndUniversalResult.Select(Path.GetFileName));

        var standalone = CreateApksWith("standalone.apks",
            ("toc.pb", [1, 2, 3]),
            ("standalones/app-x86.apk", AndroidPackageTestFixtures.CreateApkBytes(packageName: "com.example.standalone", abi: "x86")),
            ("standalones/app-x86_64.apk", AndroidPackageTestFixtures.CreateApkBytes(packageName: "com.example.standalone", abi: "x86_64")),
            ("standalones/app-arm64-v8a.apk", AndroidPackageTestFixtures.CreateApkBytes(packageName: "com.example.standalone", abi: "arm64-v8a")));
        var standaloneResult = await AndroidPackageInstaller.ExtractInstallableApksAsync(standalone, Path.Combine(_root, "extract-standalone"), cancellationToken);
        Assert.Equal(["app-arm64-v8a.apk"], standaloneResult.Select(Path.GetFileName));

        var x64Standalone = CreateApksWith("standalone-x64.apks",
            ("toc.pb", [1, 2, 3]),
            ("standalones/app-x86.apk", AndroidPackageTestFixtures.CreateApkBytes(packageName: "com.example.standalone", abi: "x86")),
            ("standalones/app-x86_64.apk", AndroidPackageTestFixtures.CreateApkBytes(packageName: "com.example.standalone", abi: "x86_64")),
            ("standalones/app-generic.apk", AndroidPackageTestFixtures.CreateApkBytes(packageName: "com.example.standalone")));
        var x64Result = await AndroidPackageInstaller.ExtractInstallableApksAsync(x64Standalone, Path.Combine(_root, "extract-x64"), cancellationToken);
        Assert.Equal(["app-x86_64.apk"], x64Result.Select(Path.GetFileName));

        var instantOnly = CreateApksWith("instant-only.apks",
            ("toc.pb", [1, 2, 3]),
            ("instant/instant-base.apk", AndroidPackageTestFixtures.CreateApkBytes(packageName: "com.example.instant", splitName: "instant-base")));
        var instantResult = await AndroidPackageInstaller.ExtractInstallableApksAsync(instantOnly, Path.Combine(_root, "extract-instant"), cancellationToken);
        Assert.Empty(instantResult);
        Assert.False(File.Exists(Path.Combine(_root, "extract-instant", "instant", "instant-base.apk")));
    }

    private string CreateApksWith(string fileName, params (string Name, byte[] Content)[] entries)
    {
        var path = Path.Combine(_root, fileName);
        AndroidPackageTestFixtures.CreateZipFile(path, entries);
        return path;
    }

    private string WriteStandardApks(string fileName)
    {
        const string packageName = "com.example.bundle";
        var path = Path.Combine(_root, fileName);
        AndroidPackageTestFixtures.CreateZipFile(path,
            ("toc.pb", [1, 2, 3, 4]),
            ("splits/base-master.apk", AndroidPackageTestFixtures.CreateApkBytes(packageName: packageName, versionName: "1.2.3", versionCode: 12, minSdk: 24, targetSdk: 34, permissions: ["android.permission.CAMERA"], label: "Bundle App")),
            ("splits/config.arm64_v8a.apk", AndroidPackageTestFixtures.CreateApkBytes(packageName: packageName, versionName: "1.2.3", versionCode: 12, minSdk: 24, targetSdk: 34, splitName: "config.arm64_v8a", abi: "arm64-v8a")),
            ("instant/instant-base.apk", AndroidPackageTestFixtures.CreateApkBytes(packageName: packageName, versionName: "1.2.3", versionCode: 12, minSdk: 24, targetSdk: 34, splitName: "instant-base")));
        return path;
    }
}