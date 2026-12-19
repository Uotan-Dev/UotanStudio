using System.Text;
using UotanStudio.Core;
using UotanStudio.Firmware.Application.Formats;
using UotanStudio.Firmware.Formats.Apk;
using UotanStudio.Firmware.Formats.Apk.Signing;
using UotanStudio.Firmware.Formats.Xapk;
using Xunit;

namespace UotanStudio.Tests.Firmware;

[Collection("Workspace state")]
public class XapkFormatTests : IDisposable
{
    private readonly string _root;

    public XapkFormatTests()
    {
        _root = Path.Combine(Path.GetTempPath(), "uotan-xapk-tests-" + Guid.NewGuid().ToString("N"));
        Directory.CreateDirectory(_root);
        FirmwareFormatRegistry.RegisterAll();
    }

    public void Dispose()
    {
        try { Directory.Delete(_root, recursive: true); } catch { }
    }

    [Fact]
    public async Task XapkFormatHandler_FormatIdentityAndDetection_MatchesXapkContent()
    {
        var handler = new XapkFormatHandler();
        var xapk = WriteStandardXapk("identity.xapk");
        var apkm = Path.Combine(_root, "identity.apkm");
        File.Copy(xapk, apkm);
        var apk = Path.Combine(_root, "plain.apk");
        File.WriteAllBytes(apk, AndroidPackageTestFixtures.CreateApkBytes(packageName: "com.example.apk"));
        var apks = Path.Combine(_root, "plain.apks");
        AndroidPackageTestFixtures.CreateZipFile(apks, ("toc.pb", [1, 2, 3]), ("splits/base-master.apk", AndroidPackageTestFixtures.CreateApkBytes(packageName: "com.example.apks")));
        var zip = Path.Combine(_root, "plain.zip");
        AndroidPackageTestFixtures.CreateZipFile(zip, ("readme.txt", "plain"u8.ToArray()));

        Assert.Equal("Android Package Set (XAPK)", handler.FormatName);
        Assert.Equal(["xapk", "apkm"], handler.FileExtensions);
        Assert.True(handler.CanHandle(xapk));
        Assert.True(handler.CanHandle(apkm));
        Assert.False(handler.CanHandle(apk));
        Assert.False(handler.CanHandle(apks));
        Assert.False(handler.CanHandle(zip));
        Assert.False(handler.CanHandle(Path.Combine(_root, "missing.xapk")));
        Assert.Equal("Android Package Set (XAPK)", FormatDetector.Detect(xapk)?.FormatName);
        Assert.Equal("Android Package Set (XAPK)", FormatDetector.Detect(apkm)?.FormatName);

        var metadata = await handler.ReadMetadataAsync(xapk, TestContext.Current.CancellationToken);

        Assert.True(metadata.Success, metadata.Summary);
        Assert.Contains("Android Package Set (XAPK)", metadata.Summary);
        Assert.Contains("package: com.example.container", metadata.Summary);
        Assert.Contains("splits: 2", metadata.Summary);
    }

    [Fact]
    public async Task Unpack_ExtractsAllEntriesAndWritesMetadataText()
    {
        var cancellationToken = TestContext.Current.CancellationToken;
        var xapk = WriteStandardXapk("unpack.xapk");
        var entries = AndroidPackageTestFixtures.ReadEntries(xapk);
        var output = Path.Combine(_root, "unpack-out");

        var result = await new XapkFormatHandler().UnpackAsync(xapk, output, cancellationToken: cancellationToken);

        Assert.True(result.Success, result.Summary);
        foreach (var (name, content) in entries)
        {
            Assert.Equal(content, await File.ReadAllBytesAsync(Path.Combine(output, name), cancellationToken));
        }
        var metadataPath = Path.Combine(output, "xapk-metadata.txt");
        Assert.True(File.Exists(metadataPath));
        var text = await File.ReadAllTextAsync(metadataPath, cancellationToken);
        Assert.Contains("Package: com.example.container", text);
        Assert.Contains("Version: 2.3.4 (23)", text);
        Assert.Contains("Min SDK: 24", text);
        Assert.Contains("Target SDK: 34", text);
        Assert.Contains("ABIs:", text);
        Assert.Contains("arm64-v8a", text);
        Assert.Contains("Permissions:", text);
        Assert.Contains("android.permission.INTERNET", text);
        Assert.Contains("Split APKs:", text);
        Assert.Contains("base.apk", text);
        Assert.Contains("config.arm64_v8a.apk", text);
        Assert.Contains("splits: 2", text);
        Assert.True(File.Exists(Path.Combine(output, "metadata.json")));
    }

    [Fact]
    public async Task Unpack_ZipSlipEntry_RejectedWithoutWritingOutsideOutput()
    {
        var cancellationToken = TestContext.Current.CancellationToken;
        var xapk = Path.Combine(_root, "zip-slip.xapk");
        AndroidPackageTestFixtures.CreateZipFile(xapk,
            ("manifest.json", """{"package_name":"com.example.slip"}"""u8.ToArray()),
            ("base.apk", AndroidPackageTestFixtures.CreateApkBytes(packageName: "com.example.slip")),
            ("../escape.txt", [1, 2, 3]));
        var output = Path.Combine(_root, "zip-slip-out");

        var result = await new XapkFormatHandler().UnpackAsync(xapk, output, cancellationToken: cancellationToken);

        Assert.False(result.Success);
        Assert.StartsWith("XAPK unpack failed:", result.Summary);
        Assert.False(File.Exists(Path.Combine(_root, "escape.txt")));
    }

    [Fact]
    public async Task Unpack_OutputBudgetExceeded_Fails()
    {
        var cancellationToken = TestContext.Current.CancellationToken;
        var xapk = Path.Combine(_root, "budget.xapk");
        AndroidPackageTestFixtures.CreateZipFile(xapk,
            ("manifest.json", """{"package_name":"com.example.budget"}"""u8.ToArray()),
            ("base.apk", AndroidPackageTestFixtures.CreateApkBytes(packageName: "com.example.budget", payload: new string('x', 4096))));
        var output = Path.Combine(_root, "budget-out");

        var result = await new XapkFormatHandler().UnpackAsync(xapk, output, new UnpackOptions { MaximumOutputBytes = 1024 }, cancellationToken);

        Assert.False(result.Success);
        Assert.StartsWith("XAPK unpack failed:", result.Summary);
        Assert.Contains("budget", result.Summary);
    }

    [Fact]
    public async Task Unpack_CancelledToken_ThrowsOperationCanceledException()
    {
        var xapk = WriteStandardXapk("cancel.xapk");
        using var source = new CancellationTokenSource();
        source.Cancel();

        await Assert.ThrowsAnyAsync<OperationCanceledException>(() => new XapkFormatHandler().UnpackAsync(xapk, Path.Combine(_root, "cancel-out"), cancellationToken: source.Token));
    }

    [Fact]
    public async Task Pack_UnpackedDirectory_RoundTripsAllEntriesAndMetadata()
    {
        var cancellationToken = TestContext.Current.CancellationToken;
        var handler = new XapkFormatHandler();
        var xapk = WriteStandardXapk("roundtrip.xapk");
        var original = AndroidPackageTestFixtures.ReadEntries(xapk);
        var unpacked = Path.Combine(_root, "roundtrip-unpack");
        var unpack = await handler.UnpackAsync(xapk, unpacked, cancellationToken: cancellationToken);
        Assert.True(unpack.Success, unpack.Summary);
        var repacked = Path.Combine(_root, "roundtrip-repacked.xapk");

        var pack = await handler.PackAsync(unpacked, repacked, cancellationToken);

        Assert.True(pack.Success, pack.Summary);
        var repackedEntries = AndroidPackageTestFixtures.ReadEntries(repacked);
        Assert.Equal(original.Keys.OrderBy(name => name, StringComparer.Ordinal), repackedEntries.Keys.OrderBy(name => name, StringComparer.Ordinal));
        foreach (var (name, content) in original)
        {
            Assert.Equal(content, repackedEntries[name]);
        }
        var info = AndroidPackageParser.Analyze(repacked, null, TestContext.Current.CancellationToken);
        Assert.Equal("Android Package Set (XAPK)", info.FormatName);
        Assert.Equal("com.example.container", info.PackageName);
        Assert.Equal("2.3.4", info.VersionName);
        Assert.Equal(23, info.VersionCode);
        Assert.Equal(24, info.MinSdkVersion);
        Assert.Equal(34, info.TargetSdkVersion);
        Assert.Equal(["android.permission.INTERNET"], info.Permissions);
        Assert.Equal(["arm64-v8a"], info.Abis);
        Assert.Equal(["base.apk", "config.arm64_v8a.apk"], info.SplitApkPaths);

        var copy = Path.Combine(_root, "roundtrip-copy.xapk");
        var copyResult = await handler.PackAsync(xapk, copy, cancellationToken);
        Assert.True(copyResult.Success, copyResult.Summary);
        Assert.Equal(await File.ReadAllBytesAsync(xapk, cancellationToken), await File.ReadAllBytesAsync(copy, cancellationToken));
    }

    [Fact]
    public async Task Pack_DirectoryMissingRequiredEntries_Fails()
    {
        var cancellationToken = TestContext.Current.CancellationToken;
        var handler = new XapkFormatHandler();
        var withoutManifest = Path.Combine(_root, "pack-no-manifest");
        Directory.CreateDirectory(withoutManifest);
        File.WriteAllBytes(Path.Combine(withoutManifest, "base.apk"), AndroidPackageTestFixtures.CreateApkBytes(packageName: "com.example.nomanifest"));
        var firstOutput = Path.Combine(_root, "no-manifest.xapk");

        var first = await handler.PackAsync(withoutManifest, firstOutput, cancellationToken);

        Assert.False(first.Success);
        Assert.StartsWith("XAPK pack failed:", first.Summary);
        Assert.False(File.Exists(firstOutput));

        var withoutApk = Path.Combine(_root, "pack-no-apk");
        Directory.CreateDirectory(withoutApk);
        File.WriteAllText(Path.Combine(withoutApk, "manifest.json"), """{"package_name":"com.example.noapk"}""");
        var secondOutput = Path.Combine(_root, "no-apk.xapk");

        var second = await handler.PackAsync(withoutApk, secondOutput, cancellationToken);

        Assert.False(second.Success);
        Assert.StartsWith("XAPK pack failed:", second.Summary);
        Assert.False(File.Exists(secondOutput));

        var infoOnly = Path.Combine(_root, "pack-info");
        Directory.CreateDirectory(infoOnly);
        File.WriteAllText(Path.Combine(infoOnly, "info.json"), """{"pname":"com.example.info","arches":["arm64-v8a"]}""");
        File.WriteAllBytes(Path.Combine(infoOnly, "base.apk"), AndroidPackageTestFixtures.CreateApkBytes(packageName: "com.example.info"));
        var infoOutput = Path.Combine(_root, "info-only.xapk");

        var third = await handler.PackAsync(infoOnly, infoOutput, cancellationToken);

        Assert.True(third.Success, third.Summary);
        Assert.Equal(AndroidPackageKind.Xapk, AndroidPackageParser.DetectKind(infoOutput));
    }

    [Fact]
    public async Task SignAndVerify_XapkContainer_ReSignsInnerApksAndPreservesOtherEntries()
    {
        var cancellationToken = TestContext.Current.CancellationToken;
        using var material = AndroidPackageTestFixtures.LoadKeyMaterial(_root);
        var xapk = WriteStandardXapk("sign.xapk");
        var original = AndroidPackageTestFixtures.ReadEntries(xapk);
        var unsigned = ApkSignatureVerifier.VerifyPackage(xapk, cancellationToken);
        Assert.Equal(ApkSchemeStatus.NotPresent, unsigned.V1);
        Assert.Equal(ApkSchemeStatus.NotPresent, unsigned.V2);
        Assert.Equal(ApkSchemeStatus.NotPresent, unsigned.V3);
        Assert.Empty(unsigned.Problems);
        var signed = Path.Combine(_root, "signed.xapk");

        AndroidPackageSigner.Sign(xapk, signed, material, null, cancellationToken);

        var verification = ApkSignatureVerifier.VerifyPackage(signed, cancellationToken);
        Assert.Equal(ApkSchemeStatus.Valid, verification.V1);
        Assert.Equal(ApkSchemeStatus.Valid, verification.V2);
        Assert.Equal(ApkSchemeStatus.Valid, verification.V3);
        Assert.Empty(verification.Problems);
        Assert.NotEmpty(verification.SignerSubjects);
        var signedEntries = AndroidPackageTestFixtures.ReadEntries(signed);
        Assert.Equal(original.Keys.OrderBy(name => name, StringComparer.Ordinal), signedEntries.Keys.OrderBy(name => name, StringComparer.Ordinal));
        foreach (var (name, content) in original)
        {
            if (!name.EndsWith(".apk", StringComparison.OrdinalIgnoreCase))
            {
                Assert.Equal(content, signedEntries[name]);
            }
        }
        foreach (var innerName in original.Keys.Where(name => name.EndsWith(".apk", StringComparison.OrdinalIgnoreCase)))
        {
            var innerPath = Path.Combine(_root, "inner-" + Path.GetFileName(innerName));
            await File.WriteAllBytesAsync(innerPath, signedEntries[innerName], cancellationToken);
            var inner = ApkSignatureVerifier.Verify(innerPath, cancellationToken);
            Assert.Equal(ApkSchemeStatus.Valid, inner.V1);
            Assert.Equal(ApkSchemeStatus.Valid, inner.V2);
            Assert.Equal(ApkSchemeStatus.Valid, inner.V3);
            Assert.Empty(inner.Problems);
        }
    }

    [Fact]
    public async Task VerifyPackage_MixedSchemePresence_AggregatesPerLeadRule()
    {
        var cancellationToken = TestContext.Current.CancellationToken;
        using var material = AndroidPackageTestFixtures.LoadKeyMaterial(_root);
        var v1v2 = SignInnerApk("v1v2.apk", material, new ApkSigningOptions { EnableV1 = true, EnableV2 = true, EnableV3 = false });
        var v2Only = SignInnerApk("v2only.apk", material, new ApkSigningOptions { EnableV1 = false, EnableV2 = true, EnableV3 = false });
        var v1v2Bytes = await File.ReadAllBytesAsync(v1v2, cancellationToken);
        var v2OnlyBytes = await File.ReadAllBytesAsync(v2Only, cancellationToken);

        var mixed = Path.Combine(_root, "mixed.xapk");
        AndroidPackageTestFixtures.CreateZipFile(mixed,
            ("manifest.json", """{"package_name":"com.example.mixed"}"""u8.ToArray()),
            ("v1v2.apk", v1v2Bytes),
            ("v2only.apk", v2OnlyBytes));
        var mixedVerification = ApkSignatureVerifier.VerifyPackage(mixed, cancellationToken);
        Assert.Equal(ApkSchemeStatus.Valid, mixedVerification.V1);
        Assert.Equal(ApkSchemeStatus.Valid, mixedVerification.V2);
        Assert.Equal(ApkSchemeStatus.NotPresent, mixedVerification.V3);
        Assert.Empty(mixedVerification.Problems);

        var noV1 = Path.Combine(_root, "no-v1.xapk");
        AndroidPackageTestFixtures.CreateZipFile(noV1,
            ("manifest.json", """{"package_name":"com.example.mixed"}"""u8.ToArray()),
            ("first.apk", v2OnlyBytes),
            ("second.apk", v2OnlyBytes));
        var noV1Verification = ApkSignatureVerifier.VerifyPackage(noV1, cancellationToken);
        Assert.Equal(ApkSchemeStatus.NotPresent, noV1Verification.V1);
        Assert.Equal(ApkSchemeStatus.Valid, noV1Verification.V2);
        Assert.Equal(ApkSchemeStatus.NotPresent, noV1Verification.V3);
        Assert.Empty(noV1Verification.Problems);

        var tamperedBytes = (byte[])v2OnlyBytes.Clone();
        var payloadIndex = tamperedBytes.AsSpan().IndexOf("uotan-fixture-payload"u8);
        Assert.True(payloadIndex >= 0);
        tamperedBytes[payloadIndex] ^= 0x01;
        var tampered = Path.Combine(_root, "tampered.xapk");
        AndroidPackageTestFixtures.CreateZipFile(tampered,
            ("manifest.json", """{"package_name":"com.example.mixed"}"""u8.ToArray()),
            ("v1v2.apk", v1v2Bytes),
            ("tampered.apk", tamperedBytes));
        var tamperedVerification = ApkSignatureVerifier.VerifyPackage(tampered, cancellationToken);
        Assert.Equal(ApkSchemeStatus.Valid, tamperedVerification.V1);
        Assert.Equal(ApkSchemeStatus.Invalid, tamperedVerification.V2);
        Assert.Equal(ApkSchemeStatus.NotPresent, tamperedVerification.V3);
        Assert.Contains(tamperedVerification.Problems, problem => problem.StartsWith("tampered.apk: ", StringComparison.Ordinal));
    }

    [Fact]
    public async Task ExtractInstallableApks_Xapk_ExtractsOnlyManifestApks()
    {
        var cancellationToken = TestContext.Current.CancellationToken;
        var xapk = WriteStandardXapk("extract.xapk", includeExtraApk: true);
        var entries = AndroidPackageTestFixtures.ReadEntries(xapk);
        var output = Path.Combine(_root, "extract-out");

        var result = await AndroidPackageInstaller.ExtractInstallableApksAsync(xapk, output, cancellationToken);

        Assert.Equal(["base.apk", "config.arm64_v8a.apk"], result.Select(Path.GetFileName));
        foreach (var path in result)
        {
            Assert.Equal(Path.GetFullPath(path), path);
            Assert.True(File.Exists(path));
            Assert.Equal(entries[Path.GetFileName(path)], await File.ReadAllBytesAsync(path, cancellationToken));
        }
        Assert.False(File.Exists(Path.Combine(output, "icon.png")));
        Assert.False(File.Exists(Path.Combine(output, "extra.apk")));

        var info = Path.Combine(_root, "extract-info.xapk");
        var baseBytes = AndroidPackageTestFixtures.CreateApkBytes(packageName: "com.example.info");
        var splitBytes = AndroidPackageTestFixtures.CreateApkBytes(packageName: "com.example.info", splitName: "config.arm64_v8a", abi: "arm64-v8a");
        AndroidPackageTestFixtures.CreateZipFile(info,
            ("info.json", """{"pname":"com.example.info"}"""u8.ToArray()),
            ("nested/hidden.apk", splitBytes),
            ("config.arm64_v8a.apk", splitBytes),
            ("base.apk", baseBytes));
        var infoOutput = Path.Combine(_root, "extract-info-out");

        var infoResult = await AndroidPackageInstaller.ExtractInstallableApksAsync(info, infoOutput, cancellationToken);

        Assert.Equal(["config.arm64_v8a.apk", "base.apk"], infoResult.Select(Path.GetFileName));
        Assert.False(File.Exists(Path.Combine(infoOutput, "nested", "hidden.apk")));
        Assert.Equal(baseBytes, await File.ReadAllBytesAsync(Path.Combine(infoOutput, "base.apk"), cancellationToken));

        var direct = Path.Combine(_root, "direct.apk");
        File.WriteAllBytes(direct, AndroidPackageTestFixtures.CreateApkBytes(packageName: "com.example.direct"));
        var directResult = await AndroidPackageInstaller.ExtractInstallableApksAsync(direct, Path.Combine(_root, "direct-out"), cancellationToken);
        Assert.Single(directResult);
        Assert.Equal(Path.GetFullPath(direct), directResult[0]);

        var escaping = Path.Combine(_root, "escaping.xapk");
        AndroidPackageTestFixtures.CreateZipFile(escaping,
            ("manifest.json", """{"split_apks":[{"file":"../escape.apk","id":"base"}]}"""u8.ToArray()),
            ("../escape.apk", baseBytes));
        await Assert.ThrowsAsync<InvalidDataException>(() => AndroidPackageInstaller.ExtractInstallableApksAsync(escaping, Path.Combine(_root, "escaping-out"), cancellationToken));
        Assert.False(File.Exists(Path.Combine(_root, "escape.apk")));

        using var source = new CancellationTokenSource();
        source.Cancel();
        await Assert.ThrowsAnyAsync<OperationCanceledException>(() => AndroidPackageInstaller.ExtractInstallableApksAsync(xapk, Path.Combine(_root, "cancel-extract"), source.Token));
    }

    private string SignInnerApk(string fileName, ApkSignerKeyMaterial material, ApkSigningOptions options)
    {
        var input = Path.Combine(_root, "inner-input-" + fileName);
        File.WriteAllBytes(input, AndroidPackageTestFixtures.CreateApkBytes(packageName: "com.example.mixed", versionName: "1.0", versionCode: 1, minSdk: 24, targetSdk: 34));
        var output = Path.Combine(_root, "inner-signed-" + fileName);
        ApkSigner.Sign(input, output, material, options, TestContext.Current.CancellationToken);
        return output;
    }

    private string WriteStandardXapk(string fileName, bool includeExtraApk = false)
    {
        const string json = """{"xapk_version":2,"package_name":"com.example.container","name":"Container Fixture","version_code":"23","version_name":"2.3.4","min_sdk_version":"24","target_sdk_version":"34","permissions":["android.permission.INTERNET"],"split_apks":[{"file":"base.apk","id":"base"},{"file":"config.arm64_v8a.apk","id":"config.arm64_v8a"}],"icon":"icon.png"}""";
        var entries = new List<(string Name, byte[] Content)>
        {
            ("manifest.json", Encoding.UTF8.GetBytes(json)),
            ("base.apk", AndroidPackageTestFixtures.CreateApkBytes(packageName: "com.example.container", versionName: "2.3.4", versionCode: 23, minSdk: 24, targetSdk: 34, permissions: ["android.permission.INTERNET"])),
            ("config.arm64_v8a.apk", AndroidPackageTestFixtures.CreateApkBytes(packageName: "com.example.container", versionName: "2.3.4", versionCode: 23, minSdk: 24, targetSdk: 34, splitName: "config.arm64_v8a", abi: "arm64-v8a")),
            ("icon.png", [0x89, 0x50, 0x4E, 0x47, 0x0D, 0x0A, 0x1A, 0x0A])
        };
        if (includeExtraApk)
        {
            entries.Add(("extra.apk", AndroidPackageTestFixtures.CreateApkBytes(packageName: "com.example.container", versionName: "2.3.4", versionCode: 23, minSdk: 24, targetSdk: 34)));
        }
        var path = Path.Combine(_root, fileName);
        AndroidPackageTestFixtures.CreateZipFile(path, entries.ToArray());
        return path;
    }
}