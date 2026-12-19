using System.Globalization;
using System.IO.Compression;
using UotanStudio.Compress.Formats.Zip;
using UotanStudio.Core;
using UotanStudio.Core.IO;
using UotanStudio.Core.Streams;
using UotanStudio.Firmware.Formats.AXml;

namespace UotanStudio.Firmware.Formats.Apk;

/// <summary>
/// Resolves and extracts the installable APK set of an Android package without mixing mutually exclusive
/// bundletool variants such as <c>instant/</c>, <c>splits/</c> and <c>standalones/</c>. An AAB is converted
/// to per-module signed splits through <see cref="AabApkConverter"/>, and an optional device profile prunes
/// split configurations of XAPK/APKS containers.
/// <para>解析并提取 Android 包的可安装 APK 集合，不混用 <c>instant/</c>、<c>splits/</c> 与 <c>standalones/</c>
/// 等互斥的 bundletool 变体。AAB 经 <see cref="AabApkConverter"/> 转换为按模块划分的已签名 split，可选设备画像会裁剪
/// XAPK/APKS 容器的 split 配置。</para>
/// </summary>
public static class AndroidPackageInstaller
{
    /// <summary>
    /// Extracts the installable APK entries of a package using no device pruning and no supplied signing material.
    /// <para>不按设备裁剪且不提供签名材料地提取包的可安装 APK 条目。</para>
    /// </summary>
    /// <param name="packagePath">Existing APK, AAB, XAPK or APKS file; the file is opened read-only.
    /// <para>已存在的 APK、AAB、XAPK 或 APKS 文件；文件仅以只读方式打开。</para></param>
    /// <param name="outputDirectory">Destination directory; created on demand for containers and AAB conversion.
    /// <para>目标目录；容器与 AAB 转换按需创建。</para></param>
    /// <param name="cancellationToken">Cancels archive scanning, selection, conversion and entry copying.
    /// <para>取消归档扫描、选择、转换与条目复制。</para></param>
    /// <returns>The extracted or converted APK full paths; see the overload taking a device profile for the selection rules.
    /// <para>提取或转换得到的 APK 全路径；选择规则见接受设备画像的重载。</para></returns>
    /// <exception cref="ArgumentNullException"><paramref name="packagePath"/> or <paramref name="outputDirectory"/> is <see langword="null"/>.
    /// <para><paramref name="packagePath"/> 或 <paramref name="outputDirectory"/> 为 <see langword="null"/>。</para></exception>
    /// <exception cref="ArgumentException"><paramref name="packagePath"/> or <paramref name="outputDirectory"/> is blank.
    /// <para><paramref name="packagePath"/> 或 <paramref name="outputDirectory"/> 为空白。</para></exception>
    /// <exception cref="FileNotFoundException"><paramref name="packagePath"/> does not exist.
    /// <para><paramref name="packagePath"/> 不存在。</para></exception>
    /// <exception cref="InvalidDataException">The file is not a recognized Android package, an archive or entry bound is exceeded, an entry name escapes the output directory, or an entry length disagrees with its declared size.
    /// <para>文件不是可识别的 Android 包，超出归档或条目上限，条目名逃出输出目录，或条目长度与声明不符。</para></exception>
    /// <exception cref="OperationCanceledException"><paramref name="cancellationToken"/> was signalled.
    /// <para><paramref name="cancellationToken"/> 已被触发。</para></exception>
    public static Task<IReadOnlyList<string>> ExtractInstallableApksAsync(string packagePath, string outputDirectory, CancellationToken cancellationToken = default)
        => ExtractInstallableApksAsync(packagePath, outputDirectory, deviceProfile: null, signingKeyMaterial: null, cancellationToken);

    /// <summary>
    /// Resolves the installable APK set of an APK, XAPK, APKS or AAB package, optionally pruning split configurations for
    /// a device profile and signing converted AAB splits with the supplied key material.
    /// <para>解析 APK、XAPK、APKS 或 AAB 包的可安装 APK 集合，可按设备画像裁剪 split 配置，并用给定密钥材料签署转换得到的 AAB split。</para>
    /// </summary>
    /// <param name="packagePath">Existing APK, AAB, XAPK or APKS file; the file is opened read-only.
    /// <para>已存在的 APK、AAB、XAPK 或 APKS 文件；文件仅以只读方式打开。</para></param>
    /// <param name="outputDirectory">Destination directory for extracted or generated APKs; created on demand.
    /// <para>提取或生成 APK 的目标目录；按需创建。</para></param>
    /// <param name="deviceProfile">Optional device capabilities. When <see langword="null"/>, XAPK/APKS selection and order stay exactly as before.
    /// When non-null, config splits are kept only when their ABI, density, language and SDK tokens match the profile; base and feature
    /// master splits are always kept, unknown tokens and unreadable manifests are kept conservatively, and APKS <c>standalones</c> prefer
    /// the device ABI order. For an AAB it filters ABI libraries and prunes the resource table and referenced files.
    /// <para>可选设备能力。为 <see langword="null"/> 时 XAPK/APKS 的选择与顺序保持原样。非空时仅保留 ABI、密度、语言与 SDK token 匹配画像的
    /// config split；base 与 feature master 始终保留，未知 token 与无法解析的清单保守保留，APKS 的 <c>standalones</c> 优先按设备 ABI 顺序选择。
    /// 对 AAB 则过滤 ABI 库并裁剪资源表与引用文件。</para></param>
    /// <param name="signingKeyMaterial">Signing material used only when converting an AAB; when <see langword="null"/> the converter generates and
    /// removes a temporary RSA-2048 key. APK, XAPK and APKS inputs ignore this parameter and keep their existing signatures.
    /// <para>仅在转换 AAB 时使用的签名材料；为 <see langword="null"/> 时转换器生成并删除临时 RSA-2048 密钥。APK、XAPK 与 APKS 输入忽略该参数并保留原签名。</para></param>
    /// <param name="cancellationToken">Cancels archive scanning, manifest probing, conversion and entry copying.
    /// <para>取消归档扫描、清单探测、转换与条目复制。</para></param>
    /// <returns>
    /// The APK full paths: the input APK path for an APK; base split first and one signed split per module for an AAB; extracted split full paths
    /// in outer archive order (or manifest <c>split_apks</c> order for XAPK) for XAPK/APKS. XAPK selects root <c>manifest.json</c>
    /// <c>split_apks</c> entries when present, otherwise root-level <c>.apk</c> entries; APKS selects non-instant <c>splits/*.apk</c>, otherwise a root
    /// <c>universal.apk</c>, otherwise one <c>standalones/*.apk</c>; <c>instant/</c> entries are never mixed into an install set.
    /// <para>APK 全路径列表：APK 输入返回其原路径；AAB 为 base 在首、每模块一个已签名 split；XAPK/APKS 按外层归档顺序（XAPK 按清单 <c>split_apks</c> 顺序）
    /// 返回已提取 split 全路径。XAPK 优先选择根 <c>manifest.json</c> 的 <c>split_apks</c> 条目，否则根级 <c>.apk</c> 条目；APKS 选择非 instant 的
    /// <c>splits/*.apk</c>，否则根级 <c>universal.apk</c>，否则一个 <c>standalones/*.apk</c>；<c>instant/</c> 条目绝不混入安装集。</para>
    /// </returns>
    /// <exception cref="ArgumentNullException"><paramref name="packagePath"/> or <paramref name="outputDirectory"/> is <see langword="null"/>.
    /// <para><paramref name="packagePath"/> 或 <paramref name="outputDirectory"/> 为 <see langword="null"/>。</para></exception>
    /// <exception cref="ArgumentException"><paramref name="packagePath"/> or <paramref name="outputDirectory"/> is blank.
    /// <para><paramref name="packagePath"/> 或 <paramref name="outputDirectory"/> 为空白。</para></exception>
    /// <exception cref="FileNotFoundException"><paramref name="packagePath"/> does not exist.
    /// <para><paramref name="packagePath"/> 不存在。</para></exception>
    /// <exception cref="InvalidDataException">The file is not a recognized Android package, an archive or entry bound is exceeded, an entry name escapes the output directory, or AAB conversion fails.
    /// <para>文件不是可识别的 Android 包，超出归档或条目上限，条目名逃出输出目录，或 AAB 转换失败。</para></exception>
    /// <exception cref="OperationCanceledException"><paramref name="cancellationToken"/> was signalled.
    /// <para><paramref name="cancellationToken"/> 已被触发。</para></exception>
    public static async Task<IReadOnlyList<string>> ExtractInstallableApksAsync(string packagePath, string outputDirectory, AndroidDeviceProfile? deviceProfile, ApkSignerKeyMaterial? signingKeyMaterial, CancellationToken cancellationToken = default)
    {
        ArgumentNullException.ThrowIfNull(packagePath);
        ArgumentNullException.ThrowIfNull(outputDirectory);
        if (string.IsNullOrWhiteSpace(packagePath))
        {
            throw new ArgumentException("Package path must not be blank.", nameof(packagePath));
        }
        if (string.IsNullOrWhiteSpace(outputDirectory))
        {
            throw new ArgumentException("Output directory must not be blank.", nameof(outputDirectory));
        }
        cancellationToken.ThrowIfCancellationRequested();
        if (!File.Exists(packagePath))
        {
            throw new FileNotFoundException($"Android package not found: {packagePath}.", packagePath);
        }

        var kind = AndroidPackageParser.DetectKind(packagePath);
        if (kind == AndroidPackageKind.Aab)
        {
            return await AabApkConverter.ConvertAsync(packagePath, outputDirectory, deviceProfile, signingKeyMaterial, cancellationToken).ConfigureAwait(false);
        }
        if (kind == AndroidPackageKind.Apk)
        {
            return [Path.GetFullPath(packagePath)];
        }
        if (kind is not (AndroidPackageKind.Xapk or AndroidPackageKind.Apks))
        {
            throw new InvalidDataException($"Unsupported Android package format: {packagePath}.");
        }

        using var archive = ZipContainer.OpenRead(packagePath, AndroidPackageLimits.ReadOptions);
        var selected = kind == AndroidPackageKind.Xapk
            ? SelectXapkEntries(archive, cancellationToken)
            : SelectApksEntries(archive, deviceProfile, cancellationToken);
        if (kind == AndroidPackageKind.Xapk && deviceProfile is not null)
        {
            selected = FilterByDeviceProfile(selected, deviceProfile, cancellationToken);
        }
        Directory.CreateDirectory(outputDirectory);
        var maximumOutputBytes = new UnpackOptions().MaximumOutputBytes;
        long totalBytes = 0;
        var extracted = new List<string>(selected.Count);
        foreach (var entry in selected)
        {
            cancellationToken.ThrowIfCancellationRequested();
            var target = FileExtraction.ResolvePath(outputDirectory, entry.FullName);
            var length = entry.Length;
            if (length < 0 || length > maximumOutputBytes - totalBytes)
            {
                throw new InvalidDataException(
                    $"APK entry '{entry.FullName}' exceeds the remaining output budget ({maximumOutputBytes - totalBytes} bytes left, declared {length}).");
            }

            await FileExtraction.WriteAtomicAsync(target, async output =>
            {
                await using var counting = new CountingWriteStream(output, length, leaveOpen: true, cancellationToken);
                await using var entryStream = entry.Open();
                await entryStream.CopyToAsync(counting, cancellationToken).ConfigureAwait(false);
                if (counting.BytesWritten != length)
                {
                    throw new InvalidDataException(
                        $"APK entry '{entry.FullName}' produced {counting.BytesWritten} bytes; expected {length}.");
                }
            }, overwrite: true, cancellationToken).ConfigureAwait(false);
            totalBytes += length;
            extracted.Add(target);
        }
        return extracted;
    }

    private static List<ZipArchiveEntry> SelectXapkEntries(ZipArchive archive, CancellationToken cancellationToken)
    {
        var selected = new List<ZipArchiveEntry>();
        var seen = new HashSet<string>(StringComparer.Ordinal);
        var manifest = XapkJsonReader.ReadManifest(archive, cancellationToken);
        if (manifest is not null)
        {
            foreach (var split in manifest.SplitApks)
            {
                var entry = FindApkEntry(archive, split.File);
                if (entry is not null && seen.Add(entry.FullName))
                {
                    selected.Add(entry);
                }
            }
        }
        if (selected.Count > 0)
        {
            return selected;
        }

        foreach (var entry in archive.Entries)
        {
            if (AndroidPackageEntries.IsApk(entry) && AndroidPackageEntries.IsRootLevel(entry.FullName) && seen.Add(entry.FullName))
            {
                selected.Add(entry);
            }
        }
        return selected;
    }

    private static List<ZipArchiveEntry> SelectApksEntries(ZipArchive archive, AndroidDeviceProfile? deviceProfile, CancellationToken cancellationToken)
    {
        var splits = new List<ZipArchiveEntry>();
        foreach (var entry in archive.Entries)
        {
            if (AndroidPackageEntries.IsApk(entry) && IsDirectChild(entry.FullName, "splits/"))
            {
                splits.Add(entry);
            }
        }
        if (splits.Count > 0)
        {
            return deviceProfile is null ? splits : FilterByDeviceProfile(splits, deviceProfile, cancellationToken);
        }

        foreach (var entry in archive.Entries)
        {
            if (AndroidPackageEntries.IsApk(entry) && AndroidPackageEntries.IsRootLevel(entry.FullName)
                && entry.FullName.Equals("universal.apk", StringComparison.OrdinalIgnoreCase))
            {
                return [entry];
            }
        }

        var standalone = new List<ZipArchiveEntry>();
        foreach (var entry in archive.Entries)
        {
            if (AndroidPackageEntries.IsApk(entry) && IsDirectChild(entry.FullName, "standalones/"))
            {
                standalone.Add(entry);
            }
        }
        if (standalone.Count == 0)
        {
            return [];
        }
        if (deviceProfile is not null)
        {
            if (deviceProfile.SupportedAbis.Count > 0)
            {
                foreach (var supported in deviceProfile.SupportedAbis)
                {
                    var normalizedSupported = NormalizeAbiForMatch(supported);
                    if (normalizedSupported.Length == 0)
                    {
                        continue;
                    }
                    foreach (var entry in standalone)
                    {
                        if (NormalizeAbiForMatch(entry.FullName).Contains(normalizedSupported, StringComparison.Ordinal))
                        {
                            return [entry];
                        }
                    }
                }
            }
            return [standalone[0]];
        }
        foreach (var entry in standalone)
        {
            var normalized = NormalizeArchName(entry.FullName);
            if (normalized.Contains("arm64-v8a", StringComparison.Ordinal))
            {
                return [entry];
            }
        }
        foreach (var entry in standalone)
        {
            var normalized = NormalizeArchName(entry.FullName);
            if (normalized.Contains("x86-64", StringComparison.Ordinal))
            {
                return [entry];
            }
        }
        return [standalone[0]];
    }

    private static List<ZipArchiveEntry> FilterByDeviceProfile(IReadOnlyList<ZipArchiveEntry> entries, AndroidDeviceProfile deviceProfile, CancellationToken cancellationToken)
    {
        var kept = new List<ZipArchiveEntry>(entries.Count);
        foreach (var entry in entries)
        {
            cancellationToken.ThrowIfCancellationRequested();
            if (ShouldKeepSplitForDevice(entry, deviceProfile, cancellationToken))
            {
                kept.Add(entry);
            }
        }
        return kept;
    }

    private static bool ShouldKeepSplitForDevice(ZipArchiveEntry entry, AndroidDeviceProfile deviceProfile, CancellationToken cancellationToken)
    {
        var tempPath = TempFileHelper.CreateScratchPath("uotan-apk-split-profile", ".apk");
        try
        {
            AndroidPackageEntries.ExtractToFile(entry, tempPath, cancellationToken);
            using var archive = ZipContainer.OpenRead(tempPath);
            ZipArchiveEntry? manifestEntry = null;
            foreach (var candidate in archive.Entries)
            {
                if (!AndroidPackageEntries.IsDirectory(candidate)
                    && candidate.FullName.Equals("AndroidManifest.xml", StringComparison.OrdinalIgnoreCase))
                {
                    manifestEntry = candidate;
                    break;
                }
            }
            if (manifestEntry is null)
            {
                return true;
            }
            var bytes = AndroidPackageEntries.ReadEntryBytes(manifestEntry, AndroidPackageLimits.MaximumAabManifestBytes, cancellationToken);
            var document = AXmlParser.Parse(bytes);
            string? split = null;
            string? configForSplit = null;
            foreach (var attribute in document.Root.Attributes)
            {
                if (!string.IsNullOrEmpty(attribute.Namespace))
                {
                    continue;
                }
                if (attribute.Name.Equals("split", StringComparison.Ordinal))
                {
                    split = attribute.FormatValue(document.StringPool, document.ResourceMap);
                }
                else if (attribute.Name.Equals("configForSplit", StringComparison.Ordinal))
                {
                    configForSplit = attribute.FormatValue(document.StringPool, document.ResourceMap);
                }
            }
            split = split?.Trim();
            string tokenPart;
            if (string.IsNullOrEmpty(split))
            {
                if (!TryGetFilenameConfigTokens(entry.FullName, out tokenPart))
                {
                    return true;
                }
                return ConfigTokensMatchDevice(tokenPart, deviceProfile);
            }
            var isConfigSplit = split.StartsWith("config.", StringComparison.OrdinalIgnoreCase) || !string.IsNullOrWhiteSpace(configForSplit);
            if (!isConfigSplit)
            {
                return true;
            }
            tokenPart = split.StartsWith("config.", StringComparison.OrdinalIgnoreCase) ? split[7..] : split;
            return ConfigTokensMatchDevice(tokenPart, deviceProfile);
        }
        catch (OperationCanceledException)
        {
            throw;
        }
        catch (Exception ex) when (ex is InvalidDataException or IOException or UnauthorizedAccessException or ArgumentException or NotSupportedException or OverflowException or AXmlException)
        {
            return true;
        }
        finally
        {
            TempFileHelper.SafeDelete(tempPath);
        }
    }

    private static readonly string[] DensityTokens = ["ldpi", "mdpi", "tvdpi", "hdpi", "xhdpi", "xxhdpi", "xxxhdpi"];

    private static readonly (string Token, int Dpi)[] DensityBuckets =
    [
        ("ldpi", 120), ("mdpi", 160), ("tvdpi", 213), ("hdpi", 240), ("xhdpi", 320), ("xxhdpi", 480), ("xxxhdpi", 640)
    ];

    private static readonly HashSet<string> KnownAbiTokens = new(StringComparer.Ordinal)
    {
        "arm64v8a", "armeabiv7a", "armeabi", "x86", "x8664", "mips", "mips64", "riscv64"
    };

    private static bool ConfigTokensMatchDevice(string tokenPart, AndroidDeviceProfile deviceProfile)
    {
        var tokens = tokenPart.Split('.', StringSplitOptions.RemoveEmptyEntries | StringSplitOptions.TrimEntries);
        if (tokens.Length == 0)
        {
            return true;
        }
        HashSet<string>? deviceAbis = null;
        if (deviceProfile.SupportedAbis.Count > 0)
        {
            deviceAbis = new HashSet<string>(StringComparer.Ordinal);
            foreach (var abi in deviceProfile.SupportedAbis)
            {
                deviceAbis.Add(NormalizeAbiForMatch(abi));
            }
        }
        var densityBucketDpi = deviceProfile.DensityDpi > 0 ? SelectDensityBucketDpi(deviceProfile.DensityDpi) : 0;
        HashSet<string>? deviceLanguages = null;
        if (deviceProfile.Languages.Count > 0)
        {
            deviceLanguages = new HashSet<string>(StringComparer.Ordinal);
            foreach (var language in deviceProfile.Languages)
            {
                var normalized = language.Trim().Replace('_', '-').ToLowerInvariant();
                if (normalized.Length == 0)
                {
                    continue;
                }
                deviceLanguages.Add(normalized);
                var separator = normalized.IndexOf('-');
                if (separator > 0)
                {
                    deviceLanguages.Add(normalized[..separator]);
                }
            }
        }
        foreach (var token in tokens)
        {
            var lower = token.ToLowerInvariant();
            var normalizedAbi = NormalizeAbiForMatch(token);
            if (KnownAbiTokens.Contains(normalizedAbi))
            {
                if (deviceAbis is not null && !deviceAbis.Contains(normalizedAbi))
                {
                    return false;
                }
                continue;
            }
            if (lower is "anydpi" or "nodpi")
            {
                continue;
            }
            if (DensityTokens.Contains(lower, StringComparer.Ordinal))
            {
                if (densityBucketDpi > 0 && DensityDpiForToken(lower) != densityBucketDpi)
                {
                    return false;
                }
                continue;
            }
            if (TryParseSdkToken(lower, out var sdkVersion))
            {
                if (deviceProfile.SdkVersion > 0 && sdkVersion > deviceProfile.SdkVersion)
                {
                    return false;
                }
                continue;
            }
            if (IsLanguageToken(lower))
            {
                if (deviceLanguages is not null && !deviceLanguages.Contains(lower))
                {
                    return false;
                }
                continue;
            }
        }
        return true;
    }

    private static int SelectDensityBucketDpi(int densityDpi)
    {
        var bestDpi = 160;
        var bestDifference = int.MaxValue;
        foreach (var (_, dpi) in DensityBuckets)
        {
            var difference = Math.Abs(densityDpi - dpi);
            if (difference < bestDifference || (difference == bestDifference && dpi > bestDpi))
            {
                bestDifference = difference;
                bestDpi = dpi;
            }
        }
        return bestDpi;
    }

    private static int DensityDpiForToken(string token)
    {
        foreach (var (name, dpi) in DensityBuckets)
        {
            if (name.Equals(token, StringComparison.Ordinal))
            {
                return dpi;
            }
        }
        return 0;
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
        return int.TryParse(token.AsSpan(1), NumberStyles.None, CultureInfo.InvariantCulture, out sdkVersion);
    }

    private static bool IsLanguageToken(string token)
    {
        if (token.Length is < 2 or > 3)
        {
            return false;
        }
        foreach (var character in token)
        {
            if (!char.IsAsciiLetter(character))
            {
                return false;
            }
        }
        return true;
    }

    private static readonly (string Marker, bool RequireBoundary)[] ConfigFilenameMarkers =
    [
        ("split_config.", false), ("split_config_", false), ("_config.", false), ("_config_", false),
        ("config.", true), ("config_", true)
    ];

    private static bool TryGetFilenameConfigTokens(string entryName, out string tokenPart)
    {
        tokenPart = string.Empty;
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
                        tokenPart = candidate.ToLowerInvariant().Replace('-', '_');
                        return true;
                    }
                }
                searchIndex = index;
            }
        }
        return false;
    }

    private static string NormalizeAbiForMatch(string value)
        => value.Trim().Replace("-", string.Empty, StringComparison.Ordinal).Replace("_", string.Empty, StringComparison.Ordinal).ToLowerInvariant();

    private static string NormalizeArchName(string path) => path.Replace('_', '-').ToLowerInvariant();

    private static bool IsDirectChild(string name, string directoryPrefix)
        => name.StartsWith(directoryPrefix, StringComparison.OrdinalIgnoreCase)
            && name.IndexOf('/', directoryPrefix.Length) < 0;

    private static ZipArchiveEntry? FindApkEntry(ZipArchive archive, string path)
    {
        var normalized = path.Replace('\\', '/');
        while (normalized.StartsWith("./", StringComparison.Ordinal))
        {
            normalized = normalized[2..];
        }
        if (normalized.StartsWith('/'))
        {
            normalized = normalized[1..];
        }
        foreach (var entry in archive.Entries)
        {
            if (AndroidPackageEntries.IsApk(entry) && string.Equals(entry.FullName, normalized, StringComparison.OrdinalIgnoreCase))
            {
                return entry;
            }
        }
        return null;
    }
}