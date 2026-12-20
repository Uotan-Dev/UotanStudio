using UotanStudio.Firmware.Formats.AXml;

namespace UotanStudio.Firmware.Formats.Apk;

internal enum SplitKind
{
    Base,
    FeatureMaster,
    Config,
    UnknownSplit
}

internal enum ConfigTokenKind
{
    Unknown,
    Abi,
    Locale,
    Density,
    Sdk
}

internal sealed class SplitCandidateSource
{
    internal SplitCandidateSource(string entryName, byte[]? manifestBytes)
    {
        EntryName = entryName;
        ManifestBytes = manifestBytes;
    }

    internal string EntryName { get; }
    internal byte[]? ManifestBytes { get; }
}

internal sealed class SplitCandidate
{
    internal string EntryName { get; init; } = string.Empty;
    internal SplitKind Kind { get; init; }
    internal string PackageName { get; init; } = string.Empty;
    internal long VersionCode { get; init; }
    internal string SplitName { get; init; } = string.Empty;
    internal string ConfigForSplit { get; init; } = string.Empty;
    internal string Token { get; init; } = string.Empty;
    internal ConfigTokenKind TokenKind { get; init; }
    internal string NormalizedAbi { get; init; } = string.Empty;
    internal string PrimaryLanguage { get; init; } = string.Empty;
    internal int DensityDpi { get; init; }
    internal int SdkVersion { get; init; }
}

internal static class AndroidSplitSetResolver
{
    private const string AndroidNamespace = "http://schemas.android.com/apk/res/android";
    private const string BaseModule = "base";

    private static readonly Dictionary<string, int> DensityTokens = new(StringComparer.Ordinal)
    {
        ["ldpi"] = 120,
        ["mdpi"] = 160,
        ["tvdpi"] = 213,
        ["hdpi"] = 240,
        ["xhdpi"] = 320,
        ["xxhdpi"] = 480,
        ["xxxhdpi"] = 640
    };

    private static readonly HashSet<string> KnownAbis = new(StringComparer.Ordinal)
    {
        "armeabi", "armeabi_v7a", "arm64_v8a", "x86", "x86_64", "mips", "mips64", "riscv64"
    };

    private static readonly (string Marker, bool RequireBoundary)[] ConfigFilenameMarkers =
    [
        ("split_config.", false), ("split_config_", false), ("_config.", false), ("_config_", false),
        ("config.", true), ("config_", true)
    ];

    internal static IReadOnlyList<SplitCandidate> Resolve(IReadOnlyList<SplitCandidateSource> sources, AndroidDeviceProfile? deviceProfile, CancellationToken cancellationToken = default)
    {
        if (sources.Count == 0)
        {
            return [];
        }
        cancellationToken.ThrowIfCancellationRequested();
        var candidates = new List<SplitCandidate>(sources.Count);
        string? packageName = null;
        long versionCode = 0;
        var hasVersionCode = false;
        SplitCandidate? firstBase = null;
        foreach (var source in sources)
        {
            cancellationToken.ThrowIfCancellationRequested();
            var candidate = ParseCandidate(source.EntryName, source.ManifestBytes, cancellationToken);
            if (packageName is null)
            {
                if (candidate.PackageName.Length > 0)
                {
                    packageName = candidate.PackageName;
                }
            }
            else if (candidate.PackageName.Length > 0 && !string.Equals(packageName, candidate.PackageName, StringComparison.Ordinal))
            {
                throw new InvalidDataException($"Split set package mismatch: '{packageName}' vs '{candidate.PackageName}' (entry '{candidate.EntryName}').");
            }
            if (candidate.VersionCode > 0)
            {
                if (!hasVersionCode)
                {
                    versionCode = candidate.VersionCode;
                    hasVersionCode = true;
                }
                else if (candidate.VersionCode != versionCode)
                {
                    throw new InvalidDataException($"Split set versionCode mismatch: '{versionCode}' vs '{candidate.VersionCode}' (entry '{candidate.EntryName}').");
                }
            }
            if (candidate.Kind == SplitKind.Base)
            {
                if (firstBase is not null)
                {
                    throw new InvalidDataException($"Split set contains multiple base APKs: '{firstBase.EntryName}', '{candidate.EntryName}'.");
                }
                firstBase = candidate;
            }
            candidates.Add(candidate);
        }
        if (firstBase is null)
        {
            throw new InvalidDataException("Split set does not contain a base APK.");
        }
        return deviceProfile is null ? candidates : Select(candidates, deviceProfile);
    }

    internal static SplitCandidate ParseCandidate(string entryName, byte[]? manifestBytes, CancellationToken cancellationToken = default)
    {
        cancellationToken.ThrowIfCancellationRequested();
        if (manifestBytes is null)
        {
            throw new InvalidDataException($"APK '{entryName}' does not contain AndroidManifest.xml.");
        }
        AXmlDocument document;
        try
        {
            document = AXmlParser.Parse(manifestBytes);
        }
        catch (Exception ex) when (ex is AXmlException or InvalidDataException or ArgumentException or OverflowException)
        {
            throw new InvalidDataException($"APK '{entryName}' manifest cannot be parsed: {ex.Message}", ex);
        }
        var root = document.Root;
        if (root is null || !root.Name.Equals("manifest", StringComparison.Ordinal) || !string.IsNullOrEmpty(root.Namespace))
        {
            throw new InvalidDataException($"APK '{entryName}' manifest cannot be parsed: root element is not manifest.");
        }
        var packageName = GetAttributeValue(document, root, "package", requireEmptyNamespace: true) ?? string.Empty;
        var versionCodeText = GetAttributeValue(document, root, "versionCode", requireEmptyNamespace: false);
        var versionCode = ParseLong(versionCodeText);
        var splitName = (GetAttributeValue(document, root, "split", requireEmptyNamespace: true) ?? string.Empty).Trim();
        var configForSplit = (GetAttributeValue(document, root, "configForSplit", requireEmptyNamespace: true) ?? string.Empty).Trim();
        var hasFeatureSplit = HasAttribute(document, root, "isFeatureSplit");
        var hasFilenameToken = TryGetFilenameConfigToken(entryName, out var filenameToken);
        var startsWithConfig = splitName.StartsWith("config.", StringComparison.OrdinalIgnoreCase);
        SplitKind kind;
        var token = string.Empty;
        if (splitName.Length == 0)
        {
            if (hasFilenameToken)
            {
                kind = SplitKind.Config;
                token = filenameToken;
            }
            else
            {
                kind = SplitKind.Base;
            }
        }
        else if (hasFeatureSplit)
        {
            kind = SplitKind.FeatureMaster;
        }
        else if (configForSplit.Length > 0 || startsWithConfig || hasFilenameToken)
        {
            kind = SplitKind.Config;
            token = ExtractConfigToken(splitName);
            if (token.Length == 0 && hasFilenameToken)
            {
                token = filenameToken;
            }
        }
        else
        {
            kind = SplitKind.UnknownSplit;
        }

        var tokenKind = ConfigTokenKind.Unknown;
        var normalizedAbi = string.Empty;
        var primaryLanguage = string.Empty;
        var densityDpi = 0;
        var sdkVersion = 0;
        if (kind == SplitKind.Config)
        {
            token = token.Trim();
            var normalized = token.ToLowerInvariant();
            var abiCandidate = normalized.Replace('-', '_');
            if (KnownAbis.Contains(abiCandidate))
            {
                tokenKind = ConfigTokenKind.Abi;
                normalizedAbi = abiCandidate;
            }
            else if (DensityTokens.TryGetValue(normalized, out densityDpi))
            {
                tokenKind = ConfigTokenKind.Density;
            }
            else if (TryParseSdkToken(normalized, out sdkVersion))
            {
                tokenKind = ConfigTokenKind.Sdk;
            }
            else if (TryParseLocalePrimary(normalized, out primaryLanguage))
            {
                tokenKind = ConfigTokenKind.Locale;
            }
        }
        return new SplitCandidate
        {
            EntryName = entryName,
            Kind = kind,
            PackageName = packageName,
            VersionCode = versionCode,
            SplitName = splitName,
            ConfigForSplit = configForSplit,
            Token = token,
            TokenKind = tokenKind,
            NormalizedAbi = normalizedAbi,
            PrimaryLanguage = primaryLanguage,
            DensityDpi = densityDpi,
            SdkVersion = sdkVersion
        };
    }

    internal static IReadOnlyList<SplitCandidate> Select(IReadOnlyList<SplitCandidate> candidates, AndroidDeviceProfile deviceProfile)
    {
        var keep = new bool[candidates.Count];
        var abiGroups = new Dictionary<string, List<int>>(StringComparer.Ordinal);
        var localeGroups = new Dictionary<string, List<int>>(StringComparer.Ordinal);
        var densityGroups = new Dictionary<string, List<int>>(StringComparer.Ordinal);
        for (var index = 0; index < candidates.Count; index++)
        {
            var candidate = candidates[index];
            if (candidate.Kind != SplitKind.Config)
            {
                keep[index] = true;
                continue;
            }
            switch (candidate.TokenKind)
            {
                case ConfigTokenKind.Abi:
                    if (deviceProfile.SupportedAbis.Count == 0)
                    {
                        keep[index] = true;
                    }
                    else
                    {
                        AddToGroup(abiGroups, ModuleKey(candidate), index);
                    }
                    break;
                case ConfigTokenKind.Locale:
                    if (deviceProfile.Languages.Count == 0)
                    {
                        keep[index] = true;
                    }
                    else
                    {
                        AddToGroup(localeGroups, ModuleKey(candidate), index);
                    }
                    break;
                case ConfigTokenKind.Density:
                    if (deviceProfile.DensityDpi <= 0)
                    {
                        keep[index] = true;
                    }
                    else
                    {
                        AddToGroup(densityGroups, ModuleKey(candidate), index);
                    }
                    break;
                case ConfigTokenKind.Sdk:
                    keep[index] = deviceProfile.SdkVersion <= 0 || candidate.SdkVersion <= deviceProfile.SdkVersion;
                    break;
                default:
                    keep[index] = true;
                    break;
            }
        }

        var abiRanks = BuildAbiRanks(deviceProfile.SupportedAbis);
        foreach (var group in abiGroups.Values)
        {
            var bestIndex = -1;
            var bestRank = int.MaxValue;
            foreach (var index in group)
            {
                if (!abiRanks.TryGetValue(candidates[index].NormalizedAbi, out var rank) || rank >= bestRank)
                {
                    continue;
                }
                bestRank = rank;
                bestIndex = index;
            }
            if (bestIndex >= 0)
            {
                keep[bestIndex] = true;
            }
        }

        var languageRanks = BuildLanguageRanks(deviceProfile.Languages);
        foreach (var group in localeGroups.Values)
        {
            var bestIndex = -1;
            var bestRank = int.MaxValue;
            foreach (var index in group)
            {
                if (!languageRanks.TryGetValue(candidates[index].PrimaryLanguage, out var rank) || rank >= bestRank)
                {
                    continue;
                }
                bestRank = rank;
                bestIndex = index;
            }
            if (bestIndex >= 0)
            {
                keep[bestIndex] = true;
            }
        }

        foreach (var group in densityGroups.Values)
        {
            var bestIndex = -1;
            var bestDelta = long.MaxValue;
            foreach (var index in group)
            {
                var delta = Math.Abs((long)candidates[index].DensityDpi - deviceProfile.DensityDpi);
                if (delta >= bestDelta)
                {
                    continue;
                }
                bestDelta = delta;
                bestIndex = index;
            }
            if (bestIndex >= 0)
            {
                keep[bestIndex] = true;
            }
        }

        var selected = new List<SplitCandidate>(candidates.Count);
        for (var index = 0; index < candidates.Count; index++)
        {
            if (keep[index])
            {
                selected.Add(candidates[index]);
            }
        }
        return selected;
    }

    private static string ModuleKey(SplitCandidate candidate)
        => candidate.ConfigForSplit.Length > 0 ? candidate.ConfigForSplit : BaseModule;

    private static void AddToGroup(Dictionary<string, List<int>> groups, string module, int index)
    {
        if (!groups.TryGetValue(module, out var list))
        {
            list = [];
            groups[module] = list;
        }
        list.Add(index);
    }

    private static Dictionary<string, int> BuildAbiRanks(IReadOnlyList<string> supportedAbis)
    {
        var ranks = new Dictionary<string, int>(StringComparer.Ordinal);
        for (var index = 0; index < supportedAbis.Count; index++)
        {
            var normalized = NormalizeAbi(supportedAbis[index]);
            if (normalized.Length > 0)
            {
                ranks.TryAdd(normalized, index);
            }
        }
        return ranks;
    }

    private static Dictionary<string, int> BuildLanguageRanks(IReadOnlyList<string> languages)
    {
        var ranks = new Dictionary<string, int>(StringComparer.Ordinal);
        for (var index = 0; index < languages.Count; index++)
        {
            var primary = GetLanguagePrimary(languages[index]);
            if (primary.Length > 0)
            {
                ranks.TryAdd(primary, index);
            }
        }
        return ranks;
    }

    private static string GetLanguagePrimary(string? language)
    {
        if (string.IsNullOrWhiteSpace(language))
        {
            return string.Empty;
        }
        var value = language.Trim();
        if (value.StartsWith("b+", StringComparison.OrdinalIgnoreCase))
        {
            value = value[2..];
        }
        var separator = value.IndexOfAny(['-', '_', '+']);
        if (separator >= 0)
        {
            value = value[..separator];
        }
        return value.ToLowerInvariant();
    }

    private static string NormalizeAbi(string? value)
        => string.IsNullOrWhiteSpace(value)
            ? string.Empty
            : value.Trim().ToLowerInvariant().Replace('-', '_');

    private static string ExtractConfigToken(string splitName)
    {
        var searchEnd = splitName.Length;
        while (searchEnd > 0)
        {
            var index = splitName.LastIndexOf("config.", searchEnd - 1, StringComparison.OrdinalIgnoreCase);
            if (index < 0)
            {
                break;
            }
            if (index == 0 || splitName[index - 1] == '.')
            {
                return splitName[(index + "config.".Length)..];
            }
            searchEnd = index;
        }
        return splitName;
    }

    private static string? GetAttributeValue(AXmlDocument document, AXmlElement element, string name, bool requireEmptyNamespace)
    {
        foreach (var attribute in element.Attributes)
        {
            if (!attribute.Name.Equals(name, StringComparison.Ordinal))
            {
                continue;
            }
            if (requireEmptyNamespace && !string.IsNullOrEmpty(attribute.Namespace))
            {
                continue;
            }
            if (!requireEmptyNamespace
                && !string.IsNullOrEmpty(attribute.Namespace)
                && !attribute.Namespace.Equals(AndroidNamespace, StringComparison.Ordinal))
            {
                continue;
            }
            return attribute.FormatValue(document.StringPool, document.ResourceMap);
        }
        return null;
    }

    private static bool HasAttribute(AXmlDocument document, AXmlElement element, string name)
    {
        foreach (var attribute in element.Attributes)
        {
            if (attribute.Name.Equals(name, StringComparison.Ordinal)
                && (string.IsNullOrEmpty(attribute.Namespace) || attribute.Namespace.Equals(AndroidNamespace, StringComparison.Ordinal)))
            {
                return true;
            }
        }
        return false;
    }

    private static long ParseLong(string? text)
    {
        if (string.IsNullOrWhiteSpace(text))
        {
            return 0;
        }
        text = text.Trim();
        if (text.StartsWith("0x", StringComparison.OrdinalIgnoreCase))
        {
            return long.TryParse(text.AsSpan(2), System.Globalization.NumberStyles.HexNumber, System.Globalization.CultureInfo.InvariantCulture, out var hex) ? hex : 0;
        }
        return long.TryParse(text, System.Globalization.NumberStyles.Integer, System.Globalization.CultureInfo.InvariantCulture, out var dec) ? dec : 0;
    }

    private static bool TryParseSdkToken(string token, out int sdkVersion)
    {
        sdkVersion = 0;
        if (token.Length < 2 || token[0] != 'v')
        {
            return false;
        }
        for (var index = 1; index < token.Length; index++)
        {
            if (!char.IsAsciiDigit(token[index]))
            {
                return false;
            }
        }
        return int.TryParse(token.AsSpan(1), System.Globalization.NumberStyles.None, System.Globalization.CultureInfo.InvariantCulture, out sdkVersion);
    }

    private static bool TryParseLocalePrimary(string token, out string primary)
    {
        primary = string.Empty;
        if (token.Length == 0)
        {
            return false;
        }
        if (token.StartsWith("b+", StringComparison.OrdinalIgnoreCase))
        {
            var parts = token[2..].Split('+', StringSplitOptions.RemoveEmptyEntries);
            if (parts.Length == 0 || !IsLanguageCode(parts[0]))
            {
                return false;
            }
            for (var index = 1; index < parts.Length; index++)
            {
                if (!IsValidSubtag(parts[index]))
                {
                    return false;
                }
            }
            primary = parts[0].ToLowerInvariant();
            return true;
        }
        var normalized = token.Replace('_', '-');
        var subtags = normalized.Split('-', StringSplitOptions.RemoveEmptyEntries);
        if (subtags.Length == 0 || !IsLanguageCode(subtags[0]))
        {
            return false;
        }
        for (var index = 1; index < subtags.Length; index++)
        {
            if (!IsValidSubtag(subtags[index]))
            {
                return false;
            }
        }
        primary = subtags[0].ToLowerInvariant();
        return true;
    }

    private static bool IsLanguageCode(string value)
    {
        if (value.Length is < 2 or > 3)
        {
            return false;
        }
        foreach (var character in value)
        {
            if (!char.IsAsciiLetter(character))
            {
                return false;
            }
        }
        return true;
    }

    private static bool IsValidSubtag(string value)
    {
        if (value.Length is < 1 or > 17)
        {
            return false;
        }
        foreach (var character in value)
        {
            if (!char.IsAsciiLetterOrDigit(character))
            {
                return false;
            }
        }
        return true;
    }

    private static bool TryGetFilenameConfigToken(string entryName, out string token)
    {
        token = string.Empty;
        var slash = entryName.LastIndexOf('/');
        var fileName = slash >= 0 ? entryName[(slash + 1)..] : entryName;
        if (fileName.EndsWith(".apk", StringComparison.OrdinalIgnoreCase))
        {
            fileName = fileName[..^4];
        }
        foreach (var (marker, requireBoundary) in ConfigFilenameMarkers)
        {
            var searchIndex = fileName.Length;
            while (searchIndex > 0)
            {
                var index = fileName.LastIndexOf(marker, searchIndex - 1, StringComparison.OrdinalIgnoreCase);
                if (index < 0)
                {
                    break;
                }
                if (!requireBoundary || index == 0 || fileName[index - 1] is '_' or '-' or '.')
                {
                    var candidate = fileName[(index + marker.Length)..];
                    if (candidate.Length > 0)
                    {
                        token = candidate.ToLowerInvariant().Replace('-', '_');
                        return true;
                    }
                }
                searchIndex = index;
            }
        }
        return false;
    }
}