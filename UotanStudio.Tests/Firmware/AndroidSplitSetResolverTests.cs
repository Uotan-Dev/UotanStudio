using UotanStudio.Firmware.Formats.Apk;
using UotanStudio.Firmware.Formats.AXml;
using Xunit;

namespace UotanStudio.Tests.Firmware;

public sealed class AndroidSplitSetResolverTests
{
    private const string AndroidNamespace = "http://schemas.android.com/apk/res/android";

    [Fact]
    public void ParseCandidate_ClassifiesBaseFeatureConfigAndUnknownSplits()
    {
        var baseCandidate = AndroidSplitSetResolver.ParseCandidate("base.apk", BuildManifest("com.example.app", 5), TestContext.Current.CancellationToken);
        Assert.Equal(SplitKind.Base, baseCandidate.Kind);
        Assert.Equal("com.example.app", baseCandidate.PackageName);
        Assert.Equal(5, baseCandidate.VersionCode);

        var feature = AndroidSplitSetResolver.ParseCandidate("feature.apk", BuildManifest("com.example.app", 5, split: "feature", isFeatureSplit: true), TestContext.Current.CancellationToken);
        Assert.Equal(SplitKind.FeatureMaster, feature.Kind);

        var abi = AndroidSplitSetResolver.ParseCandidate("config.arm64_v8a.apk", BuildManifest("com.example.app", 5, split: "config.arm64_v8a"), TestContext.Current.CancellationToken);
        Assert.Equal(SplitKind.Config, abi.Kind);
        Assert.Equal(ConfigTokenKind.Abi, abi.TokenKind);
        Assert.Equal("arm64_v8a", abi.NormalizedAbi);

        var featureAbi = AndroidSplitSetResolver.ParseCandidate("custom.apk", BuildManifest("com.example.app", 5, split: "arm64_v8a", configForSplit: "feature"), TestContext.Current.CancellationToken);
        Assert.Equal(SplitKind.Config, featureAbi.Kind);
        Assert.Equal("feature", featureAbi.ConfigForSplit);
        Assert.Equal(ConfigTokenKind.Abi, featureAbi.TokenKind);

        var locale = AndroidSplitSetResolver.ParseCandidate("config.zh-rCN.apk", BuildManifest("com.example.app", 5, split: "config.zh-rCN"), TestContext.Current.CancellationToken);
        Assert.Equal(ConfigTokenKind.Locale, locale.TokenKind);
        Assert.Equal("zh", locale.PrimaryLanguage);

        var bcp47 = AndroidSplitSetResolver.ParseCandidate("config.locale.apk", BuildManifest("com.example.app", 5, split: "config.b+zh+Hans+CN"), TestContext.Current.CancellationToken);
        Assert.Equal(ConfigTokenKind.Locale, bcp47.TokenKind);
        Assert.Equal("zh", bcp47.PrimaryLanguage);

        var density = AndroidSplitSetResolver.ParseCandidate("config.xxhdpi.apk", BuildManifest("com.example.app", 5, split: "config.xxhdpi"), TestContext.Current.CancellationToken);
        Assert.Equal(ConfigTokenKind.Density, density.TokenKind);
        Assert.Equal(480, density.DensityDpi);

        var sdk = AndroidSplitSetResolver.ParseCandidate("config.v33.apk", BuildManifest("com.example.app", 5, split: "config.v33"), TestContext.Current.CancellationToken);
        Assert.Equal(ConfigTokenKind.Sdk, sdk.TokenKind);
        Assert.Equal(33, sdk.SdkVersion);

        var unknownConfig = AndroidSplitSetResolver.ParseCandidate("config.anydpi.apk", BuildManifest("com.example.app", 5, split: "config.anydpi"), TestContext.Current.CancellationToken);
        Assert.Equal(SplitKind.Config, unknownConfig.Kind);
        Assert.Equal(ConfigTokenKind.Unknown, unknownConfig.TokenKind);

        var unknownSplit = AndroidSplitSetResolver.ParseCandidate("weird.apk", BuildManifest("com.example.app", 5, split: "weird"), TestContext.Current.CancellationToken);
        Assert.Equal(SplitKind.UnknownSplit, unknownSplit.Kind);

        var filenameFallback = AndroidSplitSetResolver.ParseCandidate("tier1_split_config.arm64-v8a.apk", BuildManifest("com.example.app", 5), TestContext.Current.CancellationToken);
        Assert.Equal(SplitKind.Config, filenameFallback.Kind);
        Assert.Equal(ConfigTokenKind.Abi, filenameFallback.TokenKind);
        Assert.Equal("arm64_v8a", filenameFallback.NormalizedAbi);

        var filenameBase = AndroidSplitSetResolver.ParseCandidate("base.apk", BuildManifest("com.example.app", 5), TestContext.Current.CancellationToken);
        Assert.Equal(SplitKind.Base, filenameBase.Kind);
    }

    [Fact]
    public void Resolve_ProfileNull_RetainsAllValidatedCandidatesInOriginalOrder()
    {
        var sources = new[]
        {
            Source("config.zh.apk", "config.zh"),
            Source("base.apk", null),
            Source("config.arm64_v8a.apk", "config.arm64_v8a"),
            Source("config.x86_64.apk", "config.x86_64"),
            Source("feature.apk", "feature", isFeatureSplit: true)
        };

        var resolved = AndroidSplitSetResolver.Resolve(sources, null, TestContext.Current.CancellationToken);

        Assert.Equal(["config.zh.apk", "base.apk", "config.arm64_v8a.apk", "config.x86_64.apk", "feature.apk"], resolved.Select(candidate => candidate.EntryName));
    }

    [Fact]
    public void ParseCandidate_FeatureModuleSplitWithEmbeddedConfigPrefix_ExtractsTrailingToken()
    {
        var density = AndroidSplitSetResolver.ParseCandidate(
            "assets-xxhdpi.apk",
            BuildManifest("com.example.app", 5, split: "assets.config.xxhdpi", configForSplit: "assets"),
            TestContext.Current.CancellationToken);
        Assert.Equal(SplitKind.Config, density.Kind);
        Assert.Equal(ConfigTokenKind.Density, density.TokenKind);
        Assert.Equal(480, density.DensityDpi);
        Assert.Equal("assets", density.ConfigForSplit);

        var abi = AndroidSplitSetResolver.ParseCandidate(
            "runtime-arm64.apk",
            BuildManifest("com.example.app", 5, split: "runtime.config.arm64_v8a", configForSplit: "runtime"),
            TestContext.Current.CancellationToken);
        Assert.Equal(ConfigTokenKind.Abi, abi.TokenKind);
        Assert.Equal("arm64_v8a", abi.NormalizedAbi);

        var locale = AndroidSplitSetResolver.ParseCandidate(
            "java-pl.apk",
            BuildManifest("com.example.app", 5, split: "java.config.pl", configForSplit: "java"),
            TestContext.Current.CancellationToken);
        Assert.Equal(ConfigTokenKind.Locale, locale.TokenKind);
        Assert.Equal("pl", locale.PrimaryLanguage);

        var plain = AndroidSplitSetResolver.ParseCandidate(
            "custom.apk",
            BuildManifest("com.example.app", 5, split: "arm64_v8a", configForSplit: "feature"),
            TestContext.Current.CancellationToken);
        Assert.Equal(ConfigTokenKind.Abi, plain.TokenKind);
    }

    [Fact]
    public void Select_MultipleAbisAndLocales_PicksBestPerModuleInDeviceOrder()
    {
        var sources = new[]
        {
            Source("base.apk", null),
            Source("config.arm64_v8a.apk", "config.arm64_v8a"),
            Source("config.armeabi_v7a.apk", "config.armeabi_v7a"),
            Source("config.x86_64.apk", "config.x86_64"),
            Source("feature.apk", "feature", isFeatureSplit: true),
            Source("feature-config.arm64_v8a.apk", "arm64_v8a", configForSplit: "feature"),
            Source("feature-config.armeabi_v7a.apk", "armeabi_v7a", configForSplit: "feature"),
            Source("config.en.apk", "config.en"),
            Source("config.zh.apk", "config.zh"),
            Source("config.fr.apk", "config.fr"),
            Source("feature-config.en.apk", "en", configForSplit: "feature")
        };
        var profile = new AndroidDeviceProfile
        {
            SupportedAbis = ["x86_64", "arm64-v8a", "armeabi-v7a"],
            DensityDpi = 0,
            Languages = ["fr-FR", "fr", "en-US", "en"],
            SdkVersion = 34
        };

        var resolved = AndroidSplitSetResolver.Resolve(sources, profile, TestContext.Current.CancellationToken);

        Assert.Equal(
            ["base.apk", "config.x86_64.apk", "feature.apk", "feature-config.arm64_v8a.apk", "config.fr.apk", "feature-config.en.apk"],
            resolved.Select(candidate => candidate.EntryName));
    }

    [Fact]
    public void Select_Density_PicksClosestAbsoluteDifferenceAndTieKeepsFirst()
    {
        var sources = new[]
        {
            Source("base.apk", null),
            Source("config.mdpi.apk", "config.mdpi"),
            Source("config.xxhdpi.apk", "config.xxhdpi"),
            Source("config.xxxhdpi.apk", "config.xxxhdpi")
        };
        var profile = new AndroidDeviceProfile { SupportedAbis = [], DensityDpi = 500, Languages = [], SdkVersion = 0 };

        var resolved = AndroidSplitSetResolver.Resolve(sources, profile, TestContext.Current.CancellationToken);

        Assert.Equal(["base.apk", "config.xxhdpi.apk"], resolved.Select(candidate => candidate.EntryName));

        var tieSources = new[]
        {
            Source("base.apk", null),
            Source("config.xxhdpi.apk", "config.xxhdpi"),
            Source("config.xhdpi.apk", "config.xhdpi")
        };
        var tieProfile = new AndroidDeviceProfile { SupportedAbis = [], DensityDpi = 400, Languages = [], SdkVersion = 0 };

        var tieResolved = AndroidSplitSetResolver.Resolve(tieSources, tieProfile, TestContext.Current.CancellationToken);

        Assert.Equal(["base.apk", "config.xxhdpi.apk"], tieResolved.Select(candidate => candidate.EntryName));
    }

    [Fact]
    public void Select_NoMatchingAbiOrLocale_KeepsBaseFeatureAndUnknownConfiguration()
    {
        var sources = new[]
        {
            Source("base.apk", null),
            Source("feature.apk", "feature", isFeatureSplit: true),
            Source("config.arm64_v8a.apk", "config.arm64_v8a"),
            Source("config.en.apk", "config.en"),
            Source("config.anydpi.apk", "config.anydpi"),
            Source("config.ldrtl.apk", "config.ldrtl"),
            Source("config.v34.apk", "config.v34"),
            Source("config.v33.apk", "config.v33")
        };
        var profile = new AndroidDeviceProfile { SupportedAbis = ["mips"], DensityDpi = 0, Languages = ["fr"], SdkVersion = 33 };

        var resolved = AndroidSplitSetResolver.Resolve(sources, profile, TestContext.Current.CancellationToken);

        Assert.Equal(
            ["base.apk", "feature.apk", "config.anydpi.apk", "config.ldrtl.apk", "config.v33.apk"],
            resolved.Select(candidate => candidate.EntryName));
    }

    [Fact]
    public void Select_UnknownProfileDimensions_KeepsAllAbiLocaleAndDensityConfigs()
    {
        var sources = new[]
        {
            Source("base.apk", null),
            Source("config.arm64_v8a.apk", "config.arm64_v8a"),
            Source("config.x86_64.apk", "config.x86_64"),
            Source("config.en.apk", "config.en"),
            Source("config.zh.apk", "config.zh"),
            Source("config.mdpi.apk", "config.mdpi"),
            Source("config.xxhdpi.apk", "config.xxhdpi")
        };

        var resolved = AndroidSplitSetResolver.Resolve(sources, new AndroidDeviceProfile(), TestContext.Current.CancellationToken);

        Assert.Equal(sources.Select(source => source.EntryName), resolved.Select(candidate => candidate.EntryName));
    }

    [Fact]
    public void Resolve_DuplicateBase_PrefersTrueBaseOverFilenameConfigFallback()
    {
        var sources = new[]
        {
            Source("base.apk", null),
            Source("tier1_split_config.arm64-v8a.apk", null),
            Source("second-base.apk", null)
        };

        var exception = Assert.Throws<InvalidDataException>(() => AndroidSplitSetResolver.Resolve(sources, null, TestContext.Current.CancellationToken));

        Assert.Contains("multiple base APKs", exception.Message, StringComparison.Ordinal);
        Assert.Contains("base.apk", exception.Message, StringComparison.Ordinal);
        Assert.Contains("second-base.apk", exception.Message, StringComparison.Ordinal);
        Assert.DoesNotContain("tier1_split_config", exception.Message, StringComparison.Ordinal);
    }

    [Fact]
    public void Resolve_MissingBase_ThrowsInvalidDataException()
    {
        var sources = new[]
        {
            Source("config.arm64_v8a.apk", "config.arm64_v8a"),
            Source("feature.apk", "feature", isFeatureSplit: true)
        };

        var exception = Assert.Throws<InvalidDataException>(() => AndroidSplitSetResolver.Resolve(sources, null, TestContext.Current.CancellationToken));

        Assert.Contains("does not contain a base APK", exception.Message, StringComparison.Ordinal);
    }

    [Fact]
    public void Resolve_PackageAndVersionMismatch_ThrowsInvalidDataExceptionWithEntryName()
    {
        var packageSources = new[]
        {
            new SplitCandidateSource("base.apk", BuildManifest("com.example.first", 1)),
            new SplitCandidateSource("config.arm64_v8a.apk", BuildManifest("com.example.second", 1, split: "config.arm64_v8a"))
        };

        var packageException = Assert.Throws<InvalidDataException>(() => AndroidSplitSetResolver.Resolve(packageSources, null, TestContext.Current.CancellationToken));

        Assert.Contains("package mismatch", packageException.Message, StringComparison.Ordinal);
        Assert.Contains("config.arm64_v8a.apk", packageException.Message, StringComparison.Ordinal);

        var versionSources = new[]
        {
            new SplitCandidateSource("base.apk", BuildManifest("com.example.app", 1)),
            new SplitCandidateSource("config.arm64_v8a.apk", BuildManifest("com.example.app", 2, split: "config.arm64_v8a"))
        };

        var versionException = Assert.Throws<InvalidDataException>(() => AndroidSplitSetResolver.Resolve(versionSources, null, TestContext.Current.CancellationToken));

        Assert.Contains("versionCode mismatch", versionException.Message, StringComparison.Ordinal);
        Assert.Contains("config.arm64_v8a.apk", versionException.Message, StringComparison.Ordinal);

        var zeroVersionSources = new[]
        {
            new SplitCandidateSource("base.apk", BuildManifest("com.example.app", 0)),
            new SplitCandidateSource("config.arm64_v8a.apk", BuildManifest("com.example.app", 2, split: "config.arm64_v8a"))
        };

        Assert.Equal(2, AndroidSplitSetResolver.Resolve(zeroVersionSources, null, TestContext.Current.CancellationToken).Count);
    }

    [Fact]
    public void Resolve_MissingOrUnparseableManifest_ThrowsInvalidDataExceptionWithEntryName()
    {
        var missingSources = new[]
        {
            new SplitCandidateSource("base.apk", BuildManifest("com.example.app", 1)),
            new SplitCandidateSource("missing-manifest.apk", null)
        };

        var missingException = Assert.Throws<InvalidDataException>(() => AndroidSplitSetResolver.Resolve(missingSources, null, TestContext.Current.CancellationToken));

        Assert.Contains("missing-manifest.apk", missingException.Message, StringComparison.Ordinal);
        Assert.Contains("does not contain AndroidManifest.xml", missingException.Message, StringComparison.Ordinal);

        var corruptSources = new[]
        {
            new SplitCandidateSource("base.apk", BuildManifest("com.example.app", 1)),
            new SplitCandidateSource("corrupt-manifest.apk", [1, 2, 3, 4])
        };

        var corruptException = Assert.Throws<InvalidDataException>(() => AndroidSplitSetResolver.Resolve(corruptSources, null, TestContext.Current.CancellationToken));

        Assert.Contains("corrupt-manifest.apk", corruptException.Message, StringComparison.Ordinal);
        Assert.Contains("manifest cannot be parsed", corruptException.Message, StringComparison.Ordinal);
    }

    [Fact]
    public void Resolve_EmptyCandidateSet_ReturnsEmptyWithoutThrowing()
    {
        Assert.Empty(AndroidSplitSetResolver.Resolve([], null, TestContext.Current.CancellationToken));
    }

    private static SplitCandidateSource Source(
        string entryName,
        string? split,
        string? configForSplit = null,
        bool isFeatureSplit = false,
        string packageName = "com.example.app",
        long versionCode = 1)
        => new(entryName, BuildManifest(packageName, versionCode, split, configForSplit, isFeatureSplit));

    private static byte[] BuildManifest(string packageName, long versionCode, string? split = null, string? configForSplit = null, bool isFeatureSplit = false)
    {
        var document = new AXmlDocument();
        document.Namespaces.Add(new AXmlNamespace { Prefix = "android", Uri = AndroidNamespace });
        var root = new AXmlElement { Name = "manifest" };
        root.Attributes.Add(new AXmlAttribute { Name = "package", RawValue = packageName, ValueType = AXmlValueType.String });
        root.Attributes.Add(new AXmlAttribute { Namespace = AndroidNamespace, Name = "versionCode", ValueType = AXmlValueType.IntDec, ValueData = unchecked((uint)versionCode) });
        if (split is not null)
        {
            root.Attributes.Add(new AXmlAttribute { Name = "split", RawValue = split, ValueType = AXmlValueType.String });
        }
        if (configForSplit is not null)
        {
            root.Attributes.Add(new AXmlAttribute { Name = "configForSplit", RawValue = configForSplit, ValueType = AXmlValueType.String });
        }
        if (isFeatureSplit)
        {
            root.Attributes.Add(new AXmlAttribute { Namespace = AndroidNamespace, Name = "isFeatureSplit", ValueType = AXmlValueType.IntBoolean, ValueData = 1 });
        }
        document.Root = root;
        return AXmlWriter.Write(document);
    }
}