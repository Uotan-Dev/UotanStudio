using System.IO.Compression;
using System.Text;
using UotanStudio.Compress.Formats.Zip;
using UotanStudio.Core.IO;
using UotanStudio.Firmware.Formats.Arsc;
using UotanStudio.Firmware.Formats.AXml;

namespace UotanStudio.Firmware.Formats.Apk;

/// <summary>
/// Kind of Android package recognized from archive contents.
/// <para>根据归档内容识别出的 Android 包类型。</para>
/// </summary>
public enum AndroidPackageKind
{
    /// <summary>Not a recognized Android package or not a readable ZIP archive.
    /// <para>不是可识别的 Android 包，或不是可读的 ZIP 归档。</para></summary>
    None = 0,

    /// <summary>A single APK archive with a root manifest or resource table.
    /// <para>根级含清单或资源表的单个 APK 归档。</para></summary>
    Apk,

    /// <summary>A ZIP container with a root manifest.json or info.json and at least one inner APK.
    /// <para>根级含 manifest.json 或 info.json 且至少包含一个内层 APK 的 ZIP 容器。</para></summary>
    Xapk,

    /// <summary>A ZIP container with a root toc.pb or SAI meta file (meta.sai_v1.json/meta.sai_v2.json) and at least one inner APK.
    /// <para>根级含 toc.pb 或 SAI 元数据文件（meta.sai_v1.json/meta.sai_v2.json）且至少包含一个内层 APK 的 ZIP 容器。</para></summary>
    Apks,

    /// <summary>An Android App Bundle with a root BundleConfig.pb and base/manifest/AndroidManifest.xml.
    /// <para>根级含 BundleConfig.pb 且存在 base/manifest/AndroidManifest.xml 的 Android App Bundle。</para></summary>
    Aab
}

/// <summary>
/// Detects and analyzes Android packages: single APKs plus XAPK/APKS containers whose metadata is
/// aggregated from the base APK, inner split APKs and the container JSON manifest.
/// <para>检测并分析 Android 包：单个 APK，以及从 base APK、内层 split APK 与容器 JSON 元数据聚合的 XAPK/APKS 容器。</para>
/// </summary>
public static class AndroidPackageParser
{
    private static readonly string[] ApksBaseCandidates = ["splits/base-master.apk", "base-master.apk", "base.apk"];

    /// <summary>
    /// Determines the package kind by inspecting archive contents, not the file extension.
    /// <para>通过归档内容而非文件扩展名判断包类型。</para>
    /// </summary>
    /// <param name="path">Candidate package path; missing, unreadable, oversized, malformed or non-ZIP files are rejected without throwing.
    /// <para>候选包路径；缺失、不可读、超大、损坏或非 ZIP 文件会被拒绝且不抛异常。</para></param>
    /// <returns>
    /// <see cref="AndroidPackageKind.Apks"/> when a root <c>toc.pb</c>, <c>meta.sai_v1.json</c> or <c>meta.sai_v2.json</c> and at least one <c>.apk</c> entry exist;
    /// otherwise <see cref="AndroidPackageKind.Xapk"/> when a root <c>manifest.json</c> or <c>info.json</c> and at least one <c>.apk</c> entry exist;
    /// otherwise <see cref="AndroidPackageKind.Aab"/> when a root <c>BundleConfig.pb</c> and <c>base/manifest/AndroidManifest.xml</c> exist;
    /// otherwise <see cref="AndroidPackageKind.Apk"/> when a root <c>AndroidManifest.xml</c> or <c>resources.arsc</c> exists;
    /// otherwise <see cref="AndroidPackageKind.None"/>.
    /// <para>根级存在 <c>toc.pb</c>、<c>meta.sai_v1.json</c> 或 <c>meta.sai_v2.json</c> 且至少一个 <c>.apk</c> 条目时为 <see cref="AndroidPackageKind.Apks"/>；
    /// 否则根级存在 <c>manifest.json</c> 或 <c>info.json</c> 且至少一个 <c>.apk</c> 条目时为 <see cref="AndroidPackageKind.Xapk"/>；
    /// 否则根级存在 <c>BundleConfig.pb</c> 且存在 <c>base/manifest/AndroidManifest.xml</c> 时为 <see cref="AndroidPackageKind.Aab"/>；
    /// 否则根级存在 <c>AndroidManifest.xml</c> 或 <c>resources.arsc</c> 时为 <see cref="AndroidPackageKind.Apk"/>；
    /// 其余为 <see cref="AndroidPackageKind.None"/>。</para>
    /// </returns>
    public static AndroidPackageKind DetectKind(string path)
    {
        if (string.IsNullOrWhiteSpace(path))
        {
            return AndroidPackageKind.None;
        }

        try
        {
            var file = new FileInfo(path);
            if (!file.Exists || file.Length > AndroidPackageLimits.MaximumArchiveBytes)
            {
                return AndroidPackageKind.None;
            }

            using var archive = ZipContainer.OpenRead(path, AndroidPackageLimits.ReadOptions);
            var hasToc = false;
            var hasSaiMeta = false;
            var hasManifestJson = false;
            var hasInfoJson = false;
            var hasAndroidManifest = false;
            var hasResources = false;
            var hasApk = false;
            var hasRootBundleConfig = false;
            var hasBaseProtoManifest = false;
            foreach (var entry in archive.Entries)
            {
                if (AndroidPackageEntries.IsDirectory(entry))
                {
                    continue;
                }

                var name = entry.FullName;
                if (AndroidPackageEntries.IsRootLevel(name))
                {
                    if (name.Equals("toc.pb", StringComparison.OrdinalIgnoreCase))
                    {
                        hasToc = true;
                    }
                    else if (name.Equals("meta.sai_v1.json", StringComparison.OrdinalIgnoreCase)
                        || name.Equals("meta.sai_v2.json", StringComparison.OrdinalIgnoreCase))
                    {
                        hasSaiMeta = true;
                    }
                    else if (name.Equals("manifest.json", StringComparison.OrdinalIgnoreCase))
                    {
                        hasManifestJson = true;
                    }
                    else if (name.Equals("info.json", StringComparison.OrdinalIgnoreCase))
                    {
                        hasInfoJson = true;
                    }
                    else if (name.Equals("AndroidManifest.xml", StringComparison.OrdinalIgnoreCase))
                    {
                        hasAndroidManifest = true;
                    }
                    else if (name.Equals("resources.arsc", StringComparison.OrdinalIgnoreCase))
                    {
                        hasResources = true;
                    }
                    else if (name.Equals("BundleConfig.pb", StringComparison.OrdinalIgnoreCase))
                    {
                        hasRootBundleConfig = true;
                    }
                }

                if (name.Equals("base/manifest/AndroidManifest.xml", StringComparison.OrdinalIgnoreCase))
                {
                    hasBaseProtoManifest = true;
                }

                if (name.EndsWith(".apk", StringComparison.OrdinalIgnoreCase))
                {
                    hasApk = true;
                }
            }

            if ((hasToc || hasSaiMeta) && hasApk)
            {
                return AndroidPackageKind.Apks;
            }
            if ((hasManifestJson || hasInfoJson) && hasApk)
            {
                return AndroidPackageKind.Xapk;
            }
            if (hasRootBundleConfig && hasBaseProtoManifest)
            {
                return AndroidPackageKind.Aab;
            }
            if (hasAndroidManifest || hasResources)
            {
                return AndroidPackageKind.Apk;
            }
            return AndroidPackageKind.None;
        }
        catch (Exception ex) when (ex is IOException or InvalidDataException or UnauthorizedAccessException or ArgumentException or NotSupportedException or OverflowException)
        {
            return AndroidPackageKind.None;
        }
    }

    /// <summary>
    /// Analyzes an APK, XAPK or APKS package and aggregates its metadata.
    /// <para>分析 APK、XAPK 或 APKS 包并聚合其元数据。</para>
    /// </summary>
    /// <param name="path">Existing package path; the file is opened read-only.
    /// <para>已存在的包路径；文件仅以只读方式打开。</para></param>
    /// <param name="preferredLanguage">Locale for the localized label of the base APK, for example <c>en-US</c>; <see langword="null"/> keeps the default configuration.
    /// <para>base APK 本地化应用名称所用的语言，例如 <c>en-US</c>；为 <see langword="null"/> 时取默认配置。</para></param>
    /// <returns>The analyzed metadata; container fields fall back to the container JSON when the base APK lacks them, and unreadable inner APKs keep their paths without failing the whole analysis.
    /// <para>分析得到的元数据；base APK 缺失的容器字段回退到容器 JSON，无法读取的内层 APK 保留路径而不会使整个分析失败。</para></returns>
    /// <exception cref="ArgumentNullException"><paramref name="path"/> is <see langword="null"/>.
    /// <para><paramref name="path"/> 为 <see langword="null"/>。</para></exception>
    /// <exception cref="FileNotFoundException">No file exists at <paramref name="path"/>.
    /// <para><paramref name="path"/> 处没有文件。</para></exception>
    /// <exception cref="InvalidDataException">The package is not a recognized Android package, exceeds an archive or entry bound, or its container JSON and base APK cannot be read.
    /// <para>包不是可识别的 Android 包，超出归档或条目上限，或其容器 JSON 与 base APK 均无法读取。</para></exception>
    public static ApkInfo Analyze(string path, string? preferredLanguage = null)
        => AnalyzeCore(path, preferredLanguage, includeResourceMetadata: true, CancellationToken.None);

    /// <summary>
    /// Analyzes an APK, XAPK or APKS package for unpacking, skipping resource-table and icon reads that unpack does not consume.
    /// <para>为解包分析 APK、XAPK 或 APKS 包，跳过解包不消费的资源表与图标读取。</para>
    /// </summary>
    /// <param name="path">Existing package path; the file is opened read-only.
    /// <para>已存在的包路径；文件仅以只读方式打开。</para></param>
    /// <returns>The analyzed metadata with label and icon resource lookups skipped; container fields still aggregate inner APK manifests and JSON fallbacks.
    /// <para>跳过标签与图标资源查找的分析元数据；容器字段仍聚合内层 APK 清单与 JSON 回退。</para></returns>
    /// <exception cref="ArgumentNullException"><paramref name="path"/> is <see langword="null"/>.
    /// <para><paramref name="path"/> 为 <see langword="null"/>。</para></exception>
    /// <exception cref="FileNotFoundException">No file exists at <paramref name="path"/>.
    /// <para><paramref name="path"/> 处没有文件。</para></exception>
    /// <exception cref="InvalidDataException">The package is not a recognized Android package or exceeds an archive or entry bound.
    /// <para>包不是可识别的 Android 包，或超出归档或条目上限。</para></exception>
    public static ApkInfo AnalyzeForUnpack(string path)
        => AnalyzeCore(path, preferredLanguage: null, includeResourceMetadata: false, CancellationToken.None);

    internal static ApkInfo Analyze(string path, string? preferredLanguage, CancellationToken cancellationToken)
        => AnalyzeCore(path, preferredLanguage, includeResourceMetadata: true, cancellationToken);

    internal static ApkInfo AnalyzeForUnpack(string path, CancellationToken cancellationToken)
        => AnalyzeCore(path, preferredLanguage: null, includeResourceMetadata: false, cancellationToken);

    private static ApkInfo AnalyzeCore(string path, string? preferredLanguage, bool includeResourceMetadata, CancellationToken cancellationToken)
    {
        ArgumentNullException.ThrowIfNull(path);
        cancellationToken.ThrowIfCancellationRequested();
        var kind = DetectKind(path);
        if (kind == AndroidPackageKind.Apk)
        {
            return includeResourceMetadata
                ? ApkParser.Analyze(path, preferredLanguage)
                : ApkParser.AnalyzeForUnpack(path);
        }

        if (!File.Exists(path))
        {
            throw new FileNotFoundException($"Android package not found: {path}.", path);
        }
        if (kind == AndroidPackageKind.Aab)
        {
            return AnalyzeAab(path, cancellationToken);
        }
        if (kind is not (AndroidPackageKind.Xapk or AndroidPackageKind.Apks))
        {
            throw new InvalidDataException($"Unsupported Android package format: {path}.");
        }
        return AnalyzeContainer(path, kind, preferredLanguage, includeResourceMetadata, cancellationToken);
    }

    private static readonly (string Marker, string Provider)[] AabHardeningMarkers =
    [
        ("libjiagu", "360 Jiagu"), ("libsecexe", "SecNeo"), ("libshell", "Bangcle"),
        ("libdexprotector", "DexProtector"), ("libDexHelper", "Tencent Legu"),
        ("com.secneo.apkwrapper", "SecNeo"), ("com.tencent.StubShell", "Tencent Legu"),
        ("com.baidu.protect", "Baidu Jiagu"), ("libstub", "Stub shell")
    ];

    private static ApkInfo AnalyzeAab(string path, CancellationToken cancellationToken)
    {
        cancellationToken.ThrowIfCancellationRequested();
        var file = new FileInfo(path);
        if (file.Length > AndroidPackageLimits.MaximumArchiveBytes)
        {
            throw new InvalidDataException($"Android package exceeds the {AndroidPackageLimits.MaximumArchiveBytes}-byte archive limit: {path}.");
        }

        var info = new ApkInfo
        {
            FilePath = path,
            FileSize = file.Length,
            FormatName = AndroidPackageLimits.AabFormatName
        };
        using var archive = ZipContainer.OpenRead(path, AndroidPackageLimits.ReadOptions);
        info.EntryCount = archive.Entries.Count;
        ZipArchiveEntry? baseManifestEntry = null;
        var manifestEntries = new List<ZipArchiveEntry>();
        var abis = new HashSet<string>(StringComparer.Ordinal);
        var permissions = new HashSet<string>(StringComparer.Ordinal);
        var schemes = new HashSet<string>(StringComparer.Ordinal);
        var hasV1Manifest = false;
        var hasV1Signature = false;
        string? hardening = null;
        foreach (var entry in archive.Entries)
        {
            cancellationToken.ThrowIfCancellationRequested();
            if (AndroidPackageEntries.IsDirectory(entry))
            {
                continue;
            }

            var name = entry.FullName;
            var parts = name.Split('/');
            if (parts.Length >= 4 && parts[1].Equals("lib", StringComparison.OrdinalIgnoreCase) && parts[2].Length > 0)
            {
                abis.Add(parts[2]);
            }
            if (!hasV1Manifest && name.Equals("META-INF/MANIFEST.MF", StringComparison.OrdinalIgnoreCase))
            {
                hasV1Manifest = true;
            }
            if (!hasV1Signature && name.StartsWith("META-INF/", StringComparison.OrdinalIgnoreCase)
                && (name.EndsWith(".SF", StringComparison.OrdinalIgnoreCase)
                    || name.EndsWith(".RSA", StringComparison.OrdinalIgnoreCase)
                    || name.EndsWith(".DSA", StringComparison.OrdinalIgnoreCase)
                    || name.EndsWith(".EC", StringComparison.OrdinalIgnoreCase)))
            {
                hasV1Signature = true;
            }
            if (hardening is null)
            {
                foreach (var (marker, provider) in AabHardeningMarkers)
                {
                    if (name.Contains(marker, StringComparison.OrdinalIgnoreCase))
                    {
                        hardening = provider;
                        break;
                    }
                }
            }
            if (parts.Length == 3
                && parts[1].Equals("manifest", StringComparison.OrdinalIgnoreCase)
                && parts[2].Equals("AndroidManifest.xml", StringComparison.OrdinalIgnoreCase))
            {
                manifestEntries.Add(entry);
                if (parts[0].Equals("base", StringComparison.OrdinalIgnoreCase))
                {
                    baseManifestEntry = entry;
                }
            }
        }

        var abiList = new List<string>(abis);
        abiList.Sort(StringComparer.Ordinal);
        info.Abis.AddRange(abiList);
        if (hasV1Manifest && hasV1Signature)
        {
            schemes.Add("v1");
        }
        info.SigningSchemes.AddRange(schemes);
        info.HardeningProvider = hardening;
        if (baseManifestEntry is null)
        {
            throw new InvalidDataException("Android App Bundle is missing base/manifest/AndroidManifest.xml.");
        }

        var baseManifest = AabManifestProto.Parse(
            AndroidPackageEntries.ReadEntryBytes(baseManifestEntry, AndroidPackageLimits.MaximumAabManifestBytes, cancellationToken),
            cancellationToken);
        foreach (var manifestEntry in manifestEntries)
        {
            cancellationToken.ThrowIfCancellationRequested();
            AabManifestInfo manifest;
            if (ReferenceEquals(manifestEntry, baseManifestEntry))
            {
                manifest = baseManifest;
            }
            else
            {
                try
                {
                    manifest = AabManifestProto.Parse(
                        AndroidPackageEntries.ReadEntryBytes(manifestEntry, AndroidPackageLimits.MaximumAabManifestBytes, cancellationToken),
                        cancellationToken);
                }
                catch (Exception ex) when (ex is InvalidDataException or IOException or NotSupportedException or ArgumentException or OverflowException)
                {
                    continue;
                }
            }
            foreach (var permission in manifest.Permissions)
            {
                if (!string.IsNullOrWhiteSpace(permission))
                {
                    permissions.Add(permission);
                }
            }
        }
        var permissionList = new List<string>(permissions);
        permissionList.Sort(StringComparer.Ordinal);
        info.Permissions.AddRange(permissionList);

        info.PackageName = baseManifest.PackageName ?? string.Empty;
        info.VersionName = baseManifest.VersionName ?? string.Empty;
        info.VersionCode = baseManifest.VersionCode;
        info.MinSdkVersion = baseManifest.MinSdkVersion;
        info.TargetSdkVersion = baseManifest.TargetSdkVersion;
        info.CompileSdkVersion = baseManifest.CompileSdkVersion;

        AabResourceTable? resources = null;
        var resourceEntry = AndroidPackageEntries.FindEntry(archive, "base/resources.pb");
        if (resourceEntry is not null
            && resourceEntry.Length >= 0
            && resourceEntry.Length <= AndroidPackageLimits.MaximumAabResourceTableBytes)
        {
            try
            {
                resources = AabResourceTable.Parse(
                    AndroidPackageEntries.ReadEntryBytes(resourceEntry, AndroidPackageLimits.MaximumAabResourceTableBytes, cancellationToken),
                    cancellationToken);
            }
            catch (Exception ex) when (ex is InvalidDataException or IOException or NotSupportedException or ArgumentException or OverflowException)
            {
                resources = null;
            }
        }

        var label = resources?.ResolveLabel(baseManifest.Label);
        if (string.IsNullOrWhiteSpace(label))
        {
            label = !string.IsNullOrWhiteSpace(baseManifest.Label) && !baseManifest.Label.StartsWith('@')
                ? baseManifest.Label
                : null;
        }
        info.ApplicationName = !string.IsNullOrWhiteSpace(label) ? label : info.PackageName;
        ReadAabIcon(info, archive, resources, baseManifest.Icon, cancellationToken);
        info.IconReference = 0;
        return info;
    }

    private static void ReadAabIcon(ApkInfo info, ZipArchive archive, AabResourceTable? resources, string? rawIcon, CancellationToken cancellationToken)
    {
        var resourcePath = resources?.ResolveIconPath(rawIcon);
        if (!string.IsNullOrWhiteSpace(resourcePath))
        {
            var normalized = resourcePath.Replace('\\', '/').TrimStart('/');
            if (!normalized.StartsWith("base/", StringComparison.OrdinalIgnoreCase))
            {
                normalized = "base/" + normalized;
            }
            var entry = AndroidPackageEntries.FindEntry(archive, normalized);
            if (entry is not null && entry.Length >= 0 && entry.Length <= AndroidPackageLimits.MaximumIconBytes)
            {
                try
                {
                    info.IconBytes = AndroidPackageEntries.ReadEntryBytes(entry, AndroidPackageLimits.MaximumIconBytes, cancellationToken);
                    info.IconPath = entry.FullName;
                    return;
                }
                catch (Exception ex) when (ex is InvalidDataException or IOException or NotSupportedException)
                {
                }
            }
        }

        ZipArchiveEntry? fallback = null;
        foreach (var entry in archive.Entries)
        {
            cancellationToken.ThrowIfCancellationRequested();
            if (AndroidPackageEntries.IsDirectory(entry))
            {
                continue;
            }
            var name = entry.FullName;
            if (!name.StartsWith("base/res/mipmap", StringComparison.OrdinalIgnoreCase))
            {
                continue;
            }
            if (!name.EndsWith(".png", StringComparison.OrdinalIgnoreCase) && !name.EndsWith(".webp", StringComparison.OrdinalIgnoreCase))
            {
                continue;
            }
            var slash = name.LastIndexOf('/');
            var fileName = slash >= 0 ? name[(slash + 1)..] : name;
            if (!fileName.Contains("ic_launcher", StringComparison.OrdinalIgnoreCase))
            {
                continue;
            }
            if (name.Contains("mdpi", StringComparison.OrdinalIgnoreCase))
            {
                fallback = entry;
                break;
            }
            fallback ??= entry;
        }
        if (fallback is not null && fallback.Length >= 0 && fallback.Length <= AndroidPackageLimits.MaximumIconBytes)
        {
            try
            {
                info.IconBytes = AndroidPackageEntries.ReadEntryBytes(fallback, AndroidPackageLimits.MaximumIconBytes, cancellationToken);
                info.IconPath = fallback.FullName;
            }
            catch (Exception ex) when (ex is InvalidDataException or IOException or NotSupportedException)
            {
            }
        }
    }

    private static ApkInfo AnalyzeContainer(string path, AndroidPackageKind kind, string? preferredLanguage, bool includeResourceMetadata, CancellationToken cancellationToken)
    {
        cancellationToken.ThrowIfCancellationRequested();
        var file = new FileInfo(path);
        if (file.Length > AndroidPackageLimits.MaximumArchiveBytes)
        {
            throw new InvalidDataException($"Android package exceeds the {AndroidPackageLimits.MaximumArchiveBytes}-byte archive limit: {path}.");
        }

        var info = new ApkInfo
        {
            FilePath = path,
            FileSize = file.Length,
            FormatName = kind == AndroidPackageKind.Xapk ? AndroidPackageLimits.XapkFormatName : AndroidPackageLimits.ApksFormatName
        };
        using var archive = ZipContainer.OpenRead(path, AndroidPackageLimits.ReadOptions);
        info.EntryCount = archive.Entries.Count;
        var apkEntries = new List<ZipArchiveEntry>();
        foreach (var entry in archive.Entries)
        {
            if (AndroidPackageEntries.IsApk(entry))
            {
                apkEntries.Add(entry);
            }
        }

        var apkPaths = new List<string>(apkEntries.Count);
        foreach (var entry in apkEntries)
        {
            apkPaths.Add(entry.FullName);
        }
        apkPaths.Sort(StringComparer.Ordinal);
        info.SplitApkPaths.AddRange(apkPaths);

        var manifestJson = XapkJsonReader.ReadManifest(archive, cancellationToken);
        var infoJson = XapkJsonReader.ReadInfo(archive, cancellationToken);
        var saiMeta = kind == AndroidPackageKind.Apks
            ? XapkJsonReader.ReadSai(archive, cancellationToken)
            : null;
        var analyzed = new List<InnerApk>(apkEntries.Count);
        foreach (var entry in apkEntries)
        {
            cancellationToken.ThrowIfCancellationRequested();
            ApkInfo? inner = null;
            var tempPath = TempFileHelper.CreateScratchPath("uotan-apk-inner", ".apk");
            try
            {
                AndroidPackageEntries.ExtractToFile(entry, tempPath, cancellationToken);
                try
                {
                    inner = ApkParser.AnalyzeForUnpack(tempPath);
                }
                catch (Exception ex) when (IsInnerAnalysisFailure(ex))
                {
                    inner = null;
                }
            }
            finally
            {
                TempFileHelper.SafeDelete(tempPath);
            }
            analyzed.Add(new InnerApk(entry, inner));
        }

        var baseIndex = SelectBaseIndex(kind, analyzed, manifestJson);
        var baseInfo = baseIndex >= 0 ? analyzed[baseIndex].Info : null;
        if (includeResourceMetadata && baseIndex >= 0)
        {
            var tempPath = TempFileHelper.CreateScratchPath("uotan-apk-base", ".apk");
            try
            {
                AndroidPackageEntries.ExtractToFile(analyzed[baseIndex].Entry, tempPath, cancellationToken);
                try
                {
                    baseInfo = ApkParser.Analyze(tempPath, preferredLanguage);
                }
                catch (Exception ex) when (IsInnerAnalysisFailure(ex))
                {
                    baseInfo ??= analyzed[baseIndex].Info;
                }
            }
            finally
            {
                TempFileHelper.SafeDelete(tempPath);
            }
        }

        Aggregate(info, archive, analyzed, baseInfo, manifestJson, infoJson, saiMeta, cancellationToken);
        return info;
    }

    private static int SelectBaseIndex(AndroidPackageKind kind, IReadOnlyList<InnerApk> analyzed, XapkJsonMetadata? manifest)
    {
        if (analyzed.Count == 0)
        {
            return -1;
        }
        if (kind == AndroidPackageKind.Xapk && manifest is not null)
        {
            foreach (var split in manifest.SplitApks)
            {
                if (split.Id.Equals("base", StringComparison.OrdinalIgnoreCase))
                {
                    var index = FindByPath(analyzed, split.File);
                    if (index >= 0)
                    {
                        return index;
                    }
                }
            }
        }
        if (kind == AndroidPackageKind.Apks)
        {
            foreach (var candidate in ApksBaseCandidates)
            {
                var index = FindByPath(analyzed, candidate);
                if (index >= 0)
                {
                    return index;
                }
            }
        }
        if (kind == AndroidPackageKind.Xapk)
        {
            for (var i = 0; i < analyzed.Count; i++)
            {
                if (AndroidPackageEntries.IsInInstantOrStandalone(analyzed[i].Entry.FullName))
                {
                    continue;
                }
                var fileName = Path.GetFileName(analyzed[i].Entry.FullName);
                if (fileName.Contains("base", StringComparison.OrdinalIgnoreCase)
                    && !fileName.Contains("split", StringComparison.OrdinalIgnoreCase)
                    && !fileName.Contains("config", StringComparison.OrdinalIgnoreCase))
                {
                    return i;
                }
            }
        }
        for (var i = 0; i < analyzed.Count; i++)
        {
            if (!AndroidPackageEntries.IsInInstantOrStandalone(analyzed[i].Entry.FullName)
                && analyzed[i].Info is { } inner
                && inner.SplitName.Length == 0)
            {
                return i;
            }
        }
        for (var i = 0; i < analyzed.Count; i++)
        {
            if (!AndroidPackageEntries.IsInInstantOrStandalone(analyzed[i].Entry.FullName))
            {
                return i;
            }
        }
        return 0;
    }

    private static int FindByPath(IReadOnlyList<InnerApk> analyzed, string path)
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
        for (var i = 0; i < analyzed.Count; i++)
        {
            if (string.Equals(analyzed[i].Entry.FullName, normalized, StringComparison.OrdinalIgnoreCase))
            {
                return i;
            }
        }
        return -1;
    }

    private static void Aggregate(ApkInfo info, ZipArchive archive, IReadOnlyList<InnerApk> analyzed, ApkInfo? baseInfo,
        XapkJsonMetadata? manifest, XapkJsonMetadata? infoJson, XapkJsonMetadata? saiMeta, CancellationToken cancellationToken)
    {
        if (baseInfo is not null)
        {
            info.PackageName = baseInfo.PackageName;
            info.ApplicationName = baseInfo.ApplicationName;
            info.VersionName = baseInfo.VersionName;
            info.VersionCode = baseInfo.VersionCode;
            info.MinSdkVersion = baseInfo.MinSdkVersion;
            info.TargetSdkVersion = baseInfo.TargetSdkVersion;
            info.CompileSdkVersion = baseInfo.CompileSdkVersion;
            info.IconPath = baseInfo.IconPath;
            info.IconBytes = baseInfo.IconBytes;
        }

        if (info.PackageName.Length == 0)
        {
            info.PackageName = FirstNonEmpty(manifest?.PackageName, infoJson?.PackageName)
                ?? saiMeta?.PackageName
                ?? string.Empty;
        }
        if (info.VersionName.Length == 0)
        {
            info.VersionName = FirstNonEmpty(manifest?.VersionName, infoJson?.VersionName)
                ?? saiMeta?.VersionName
                ?? string.Empty;
        }
        if (info.VersionCode == 0)
        {
            info.VersionCode = manifest is { VersionCode: > 0 } ? manifest.VersionCode
                : infoJson is { VersionCode: > 0 } ? infoJson.VersionCode
                : saiMeta?.VersionCode ?? 0;
        }
        if (info.MinSdkVersion == 0)
        {
            info.MinSdkVersion = manifest is { MinSdkVersion: > 0 } ? manifest.MinSdkVersion : saiMeta?.MinSdkVersion ?? 0;
        }
        if (info.TargetSdkVersion == 0)
        {
            info.TargetSdkVersion = manifest is { TargetSdkVersion: > 0 } ? manifest.TargetSdkVersion : saiMeta?.TargetSdkVersion ?? 0;
        }
        if (info.ApplicationName.Length == 0 || info.ApplicationName.StartsWith('@'))
        {
            var label = FirstNonEmpty(manifest?.ApplicationName, infoJson?.ApplicationName)
                ?? saiMeta?.ApplicationName;
            if (!string.IsNullOrEmpty(label))
            {
                info.ApplicationName = label;
            }
        }

        var abis = new HashSet<string>(StringComparer.Ordinal);
        foreach (var apk in analyzed)
        {
            if (apk.Info is not { } inner)
            {
                continue;
            }
            foreach (var abi in inner.Abis)
            {
                if (!string.IsNullOrWhiteSpace(abi))
                {
                    abis.Add(abi);
                }
            }
        }
        if (infoJson is not null)
        {
            foreach (var arch in infoJson.Arches)
            {
                if (!string.IsNullOrWhiteSpace(arch))
                {
                    abis.Add(arch);
                }
            }
        }
        var abiList = new List<string>(abis);
        abiList.Sort(StringComparer.Ordinal);
        info.Abis.Clear();
        info.Abis.AddRange(abiList);

        var permissions = new HashSet<string>(StringComparer.Ordinal);
        foreach (var apk in analyzed)
        {
            if (apk.Info is not { } inner)
            {
                continue;
            }
            foreach (var permission in inner.Permissions)
            {
                if (!string.IsNullOrWhiteSpace(permission))
                {
                    permissions.Add(permission);
                }
            }
        }
        if (manifest is not null)
        {
            foreach (var permission in manifest.Permissions)
            {
                if (!string.IsNullOrWhiteSpace(permission))
                {
                    permissions.Add(permission);
                }
            }
        }
        var permissionList = new List<string>(permissions);
        permissionList.Sort(StringComparer.Ordinal);
        info.Permissions.Clear();
        info.Permissions.AddRange(permissionList);

        var schemes = new HashSet<string>(StringComparer.Ordinal);
        foreach (var apk in analyzed)
        {
            if (apk.Info is not { } inner)
            {
                continue;
            }
            foreach (var scheme in inner.SigningSchemes)
            {
                schemes.Add(scheme);
            }
        }
        var schemeList = new List<string>(schemes);
        schemeList.Sort(StringComparer.Ordinal);
        info.SigningSchemes.Clear();
        info.SigningSchemes.AddRange(schemeList);

        string? hardening = null;
        if (!string.IsNullOrWhiteSpace(baseInfo?.HardeningProvider))
        {
            hardening = baseInfo!.HardeningProvider;
        }
        if (hardening is null)
        {
            foreach (var apk in analyzed)
            {
                if (!string.IsNullOrWhiteSpace(apk.Info?.HardeningProvider))
                {
                    hardening = apk.Info!.HardeningProvider;
                    break;
                }
            }
        }
        info.HardeningProvider = hardening;

        ReadOuterIcon(info, archive, manifest, cancellationToken);
        info.IconReference = 0;
    }

    private static void ReadOuterIcon(ApkInfo info, ZipArchive archive, XapkJsonMetadata? manifest, CancellationToken cancellationToken)
    {
        var candidates = new List<string>();
        if (!string.IsNullOrWhiteSpace(manifest?.IconPath))
        {
            candidates.Add(manifest.IconPath!);
        }
        candidates.Add("icon.png");
        foreach (var candidate in candidates)
        {
            cancellationToken.ThrowIfCancellationRequested();
            var entry = AndroidPackageEntries.FindEntry(archive, candidate);
            if (entry is null || entry.Length < 0 || entry.Length > AndroidPackageLimits.MaximumIconBytes)
            {
                continue;
            }
            try
            {
                info.IconBytes = AndroidPackageEntries.ReadEntryBytes(entry, AndroidPackageLimits.MaximumIconBytes, cancellationToken);
                info.IconPath = entry.FullName;
                return;
            }
            catch (Exception ex) when (ex is InvalidDataException or IOException or NotSupportedException)
            {
            }
        }
    }

    private static string? FirstNonEmpty(string? first, string? second)
        => !string.IsNullOrEmpty(first) ? first : !string.IsNullOrEmpty(second) ? second : null;

    private static bool IsInnerAnalysisFailure(Exception exception)
        => exception is InvalidDataException or IOException or UnauthorizedAccessException or ArgumentException
            or NotSupportedException or OverflowException or AXmlException or ArscException;

    private readonly record struct InnerApk(ZipArchiveEntry Entry, ApkInfo? Info);
}

internal ref struct AabProtoReader
{
    private readonly ReadOnlySpan<byte> _data;
    private int _position;

    internal AabProtoReader(ReadOnlySpan<byte> data)
    {
        _data = data;
        _position = 0;
    }

    private int Remaining => _data.Length - _position;

    internal bool TryReadTag(out int fieldNumber, out int wireType)
    {
        fieldNumber = 0;
        wireType = 0;
        if (_position >= _data.Length)
        {
            return false;
        }

        var tag = ReadVarint();
        wireType = (int)(tag & 7);
        var number = tag >> 3;
        if (number == 0 || number > int.MaxValue)
        {
            throw new InvalidDataException("Protobuf field number is invalid.");
        }

        fieldNumber = (int)number;
        return true;
    }

    internal ulong ReadVarint()
    {
        ulong result = 0;
        var shift = 0;
        while (shift < 64)
        {
            if (_position >= _data.Length)
            {
                throw new InvalidDataException("Protobuf varint is truncated.");
            }

            var current = _data[_position++];
            result |= (ulong)(current & 0x7f) << shift;
            if ((current & 0x80) == 0)
            {
                return result;
            }
            shift += 7;
        }
        throw new InvalidDataException("Protobuf varint is too long.");
    }

    internal int ReadLength()
    {
        var length = ReadVarint();
        if (length > int.MaxValue)
        {
            throw new InvalidDataException("Protobuf length exceeds the supported range.");
        }
        var value = (int)length;
        if (value > Remaining)
        {
            throw new InvalidDataException("Protobuf field exceeds its message bounds.");
        }
        return value;
    }

    internal ReadOnlySpan<byte> ReadBytes()
    {
        var length = ReadLength();
        var span = _data.Slice(_position, length);
        _position += length;
        return span;
    }

    internal string ReadString(int maximumBytes = 4 * 1024 * 1024)
    {
        var bytes = ReadBytes();
        if (bytes.Length > maximumBytes)
        {
            throw new InvalidDataException("Protobuf string exceeds the configured bound.");
        }
        return Encoding.UTF8.GetString(bytes);
    }

    internal void SkipField(int wireType)
    {
        switch (wireType)
        {
            case 0:
                _ = ReadVarint();
                break;
            case 1:
                Advance(8);
                break;
            case 2:
                Advance(ReadLength());
                break;
            case 5:
                Advance(4);
                break;
            default:
                throw new InvalidDataException($"Unsupported protobuf wire type {wireType}.");
        }
    }

    private void Advance(int count)
    {
        if (count < 0 || count > Remaining)
        {
            throw new InvalidDataException("Protobuf field exceeds its message bounds.");
        }
        _position += count;
    }
}

internal sealed class AabXmlAttribute
{
    internal string NamespaceUri { get; init; } = string.Empty;
    internal string Name { get; init; } = string.Empty;
    internal string Value { get; init; } = string.Empty;
}

internal sealed class AabXmlElement
{
    internal string Name { get; set; } = string.Empty;
    internal List<AabXmlAttribute> Attributes { get; } = [];
    internal List<AabXmlElement> Children { get; } = [];
}

internal sealed class AabManifestInfo
{
    internal string? PackageName { get; set; }
    internal string? VersionName { get; set; }
    internal long VersionCode { get; set; }
    internal long MinSdkVersion { get; set; }
    internal long TargetSdkVersion { get; set; }
    internal long CompileSdkVersion { get; set; }
    internal string? Label { get; set; }
    internal string? Icon { get; set; }
    internal List<string> Permissions { get; } = [];
}

internal static class AabManifestProto
{
    private const int MaximumDepth = 96;
    private const int MaximumElements = 200_000;
    private const int MaximumAttributesPerElement = 4096;
    private const string AndroidNamespace = "http://schemas.android.com/apk/res/android";

    internal static AabManifestInfo Parse(ReadOnlySpan<byte> data, CancellationToken cancellationToken)
    {
        var reader = new AabProtoReader(data);
        var budget = new AabElementBudget();
        AabXmlElement? root = null;
        while (reader.TryReadTag(out var field, out var wire))
        {
            cancellationToken.ThrowIfCancellationRequested();
            if (field == 1 && wire == 2)
            {
                var elementReader = new AabProtoReader(reader.ReadBytes());
                root ??= ReadElement(ref elementReader, 0, budget, cancellationToken);
            }
            else
            {
                reader.SkipField(wire);
            }
        }
        if (root is null)
        {
            throw new InvalidDataException("The AAB manifest has no XML element.");
        }

        var info = new AabManifestInfo();
        info.PackageName = FindAttribute(root, "package", emptyNamespaceOnly: true)?.Value
            ?? FindAttribute(root, "package")?.Value;
        info.VersionName = FindAttribute(root, "versionName")?.Value;
        info.VersionCode = ParseLong(FindAttribute(root, "versionCode")?.Value);
        info.CompileSdkVersion = ParseLong(FindAttribute(root, "compileSdkVersion")?.Value);
        AabXmlElement? usesSdk = null;
        AabXmlElement? application = null;
        var stack = new Stack<AabXmlElement>();
        stack.Push(root);
        while (stack.Count > 0)
        {
            cancellationToken.ThrowIfCancellationRequested();
            var element = stack.Pop();
            if (usesSdk is null && element.Name.Equals("uses-sdk", StringComparison.Ordinal))
            {
                usesSdk = element;
            }
            if (application is null && element.Name.Equals("application", StringComparison.Ordinal))
            {
                application = element;
            }
            if (element.Name.Equals("uses-permission", StringComparison.Ordinal))
            {
                var permission = FindAttribute(element, "name")?.Value;
                if (!string.IsNullOrWhiteSpace(permission) && permission.Length <= 4096 && info.Permissions.Count < 100_000)
                {
                    info.Permissions.Add(permission);
                }
            }
            foreach (var child in element.Children)
            {
                stack.Push(child);
            }
        }
        info.MinSdkVersion = ParseLong(FindAttribute(usesSdk, "minSdkVersion")?.Value ?? FindAttribute(root, "minSdkVersion")?.Value);
        info.TargetSdkVersion = ParseLong(FindAttribute(usesSdk, "targetSdkVersion")?.Value ?? FindAttribute(root, "targetSdkVersion")?.Value);
        info.Label = FindAttribute(application, "label")?.Value ?? FindAttribute(root, "label")?.Value;
        var icon = FindAttribute(application, "icon")?.Value;
        if (string.IsNullOrWhiteSpace(icon))
        {
            icon = FindAttribute(application, "roundIcon")?.Value;
        }
        info.Icon = icon;
        return info;
    }

    private static AabXmlElement ReadElement(ref AabProtoReader reader, int depth, AabElementBudget budget, CancellationToken cancellationToken)
    {
        if (depth > MaximumDepth)
        {
            throw new InvalidDataException("The AAB manifest XML exceeds the maximum nesting depth.");
        }
        if (++budget.Elements > MaximumElements)
        {
            throw new InvalidDataException("The AAB manifest XML exceeds the maximum element count.");
        }
        cancellationToken.ThrowIfCancellationRequested();
        var element = new AabXmlElement();
        while (reader.TryReadTag(out var field, out var wire))
        {
            cancellationToken.ThrowIfCancellationRequested();
            switch (field)
            {
                case 3 when wire == 2:
                    element.Name = reader.ReadString(4096);
                    break;
                case 4 when wire == 2:
                    if (element.Attributes.Count >= MaximumAttributesPerElement)
                    {
                        throw new InvalidDataException("The AAB manifest XML exceeds the maximum attribute count.");
                    }
                    var attributeReader = new AabProtoReader(reader.ReadBytes());
                    element.Attributes.Add(ReadAttribute(ref attributeReader));
                    break;
                case 5 when wire == 2:
                    var nodeReader = new AabProtoReader(reader.ReadBytes());
                    var child = ReadNode(ref nodeReader, depth + 1, budget, cancellationToken);
                    if (child is not null)
                    {
                        element.Children.Add(child);
                    }
                    break;
                default:
                    reader.SkipField(wire);
                    break;
            }
        }
        return element;
    }

    private static AabXmlElement? ReadNode(ref AabProtoReader reader, int depth, AabElementBudget budget, CancellationToken cancellationToken)
    {
        AabXmlElement? element = null;
        while (reader.TryReadTag(out var field, out var wire))
        {
            if (field == 1 && wire == 2)
            {
                var elementReader = new AabProtoReader(reader.ReadBytes());
                element ??= ReadElement(ref elementReader, depth, budget, cancellationToken);
            }
            else
            {
                reader.SkipField(wire);
            }
        }
        return element;
    }

    private static AabXmlAttribute ReadAttribute(ref AabProtoReader reader)
    {
        var namespaceUri = string.Empty;
        var name = string.Empty;
        var value = string.Empty;
        while (reader.TryReadTag(out var field, out var wire))
        {
            switch (field)
            {
                case 1 when wire == 2:
                    namespaceUri = reader.ReadString();
                    break;
                case 2 when wire == 2:
                    name = reader.ReadString(4096);
                    break;
                case 3 when wire == 2:
                    value = reader.ReadString();
                    break;
                default:
                    reader.SkipField(wire);
                    break;
            }
        }
        return new AabXmlAttribute { NamespaceUri = namespaceUri, Name = name, Value = value };
    }

    private static AabXmlAttribute? FindAttribute(AabXmlElement? element, string name, bool emptyNamespaceOnly = false)
    {
        if (element is null)
        {
            return null;
        }
        foreach (var attribute in element.Attributes)
        {
            if (!string.Equals(attribute.Name, name, StringComparison.Ordinal))
            {
                continue;
            }
            if (emptyNamespaceOnly)
            {
                if (attribute.NamespaceUri.Length == 0)
                {
                    return attribute;
                }
                continue;
            }
            if (attribute.NamespaceUri.Length == 0
                || attribute.NamespaceUri.Equals(AndroidNamespace, StringComparison.Ordinal)
                || attribute.NamespaceUri.EndsWith("/apk/res/android", StringComparison.Ordinal))
            {
                return attribute;
            }
        }
        return null;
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

    private sealed class AabElementBudget
    {
        internal int Elements;
    }
}

internal enum AabResourceValueKind
{
    None,
    String,
    File,
    Reference,
    Other
}

internal readonly record struct AabResourceValue(AabResourceValueKind Kind, string? Text, uint ReferenceId);

internal sealed class AabResourceConfig
{
    internal bool IsDefault { get; init; }
    internal int? Density { get; init; }
    internal AabResourceValue Value { get; init; }
}

internal sealed class AabResourceEntry
{
    internal string TypeName { get; init; } = string.Empty;
    internal string Name { get; init; } = string.Empty;
    internal List<AabResourceConfig> Configs { get; } = [];
}

internal sealed class AabResourceTable
{
    private const int MaximumParsedEntries = 500_000;
    private const int MaximumStoredEntries = 200_000;
    private const int MaximumConfigsPerEntry = 1024;
    private readonly Dictionary<(string Type, string Name), AabResourceEntry> _byName = [];
    private readonly Dictionary<uint, AabResourceEntry> _byId = [];
    private string? _packageName;

    internal static AabResourceTable Parse(ReadOnlySpan<byte> data, CancellationToken cancellationToken)
    {
        var table = new AabResourceTable();
        var reader = new AabProtoReader(data);
        var budget = new AabResourceBudget();
        while (reader.TryReadTag(out var field, out var wire))
        {
            cancellationToken.ThrowIfCancellationRequested();
            if (field == 2 && wire == 2)
            {
                ParsePackage(reader.ReadBytes(), table, budget, cancellationToken);
            }
            else
            {
                reader.SkipField(wire);
            }
        }
        return table;
    }

    internal string? ResolveLabel(string? raw)
    {
        if (string.IsNullOrWhiteSpace(raw))
        {
            return null;
        }
        if (!raw.StartsWith('@'))
        {
            return raw;
        }
        if (!TryParseReference(raw, out var type, out var name, out var external) || external)
        {
            return null;
        }
        return _byName.TryGetValue((type, name), out var entry) ? ResolveString(entry, 0) : null;
    }

    internal string? ResolveIconPath(string? raw)
    {
        if (string.IsNullOrWhiteSpace(raw))
        {
            return null;
        }
        if (!raw.StartsWith('@'))
        {
            return raw;
        }
        if (!TryParseReference(raw, out var type, out var name, out var external) || external)
        {
            return null;
        }
        return _byName.TryGetValue((type, name), out var entry) ? ResolveIconEntry(entry, 0) : null;
    }

    private string? ResolveString(AabResourceEntry entry, int depth)
    {
        if (depth > 8)
        {
            return null;
        }
        AabResourceConfig? defaultString = null;
        AabResourceConfig? firstString = null;
        AabResourceConfig? defaultReference = null;
        foreach (var config in entry.Configs)
        {
            if (config.Value.Kind == AabResourceValueKind.String && !string.IsNullOrEmpty(config.Value.Text))
            {
                if (config.IsDefault)
                {
                    defaultString ??= config;
                }
                else
                {
                    firstString ??= config;
                }
            }
            else if (config.Value.Kind == AabResourceValueKind.Reference && config.IsDefault)
            {
                defaultReference ??= config;
            }
        }
        if (defaultString is not null)
        {
            return defaultString.Value.Text;
        }
        if (defaultReference is not null && _byId.TryGetValue(defaultReference.Value.ReferenceId, out var target))
        {
            var resolved = ResolveString(target, depth + 1);
            if (!string.IsNullOrEmpty(resolved))
            {
                return resolved;
            }
        }
        if (firstString is not null)
        {
            return firstString.Value.Text;
        }
        foreach (var config in entry.Configs)
        {
            if (config.Value.Kind == AabResourceValueKind.Reference
                && _byId.TryGetValue(config.Value.ReferenceId, out var referenceTarget))
            {
                var resolved = ResolveString(referenceTarget, depth + 1);
                if (!string.IsNullOrEmpty(resolved))
                {
                    return resolved;
                }
            }
        }
        return null;
    }

    private string? ResolveIconEntry(AabResourceEntry entry, int depth)
    {
        if (depth > 8)
        {
            return null;
        }
        AabResourceConfig? defaultRaster = null;
        AabResourceConfig? mdpiRaster = null;
        AabResourceConfig? firstRaster = null;
        AabResourceConfig? reference = null;
        foreach (var config in entry.Configs)
        {
            if (config.Value.Kind == AabResourceValueKind.File && IsRasterPath(config.Value.Text))
            {
                if (config.IsDefault)
                {
                    defaultRaster ??= config;
                }
                if (config.Density == 160)
                {
                    mdpiRaster ??= config;
                }
                firstRaster ??= config;
            }
            else if (config.Value.Kind == AabResourceValueKind.Reference && reference is null)
            {
                reference = config;
            }
        }
        var chosen = defaultRaster ?? mdpiRaster ?? firstRaster;
        if (chosen is not null)
        {
            return chosen.Value.Text;
        }
        if (reference is not null && _byId.TryGetValue(reference.Value.ReferenceId, out var target))
        {
            return ResolveIconEntry(target, depth + 1);
        }
        return null;
    }

    private bool TryParseReference(string raw, out string type, out string name, out bool external)
    {
        type = string.Empty;
        name = string.Empty;
        external = false;
        if (raw.Length < 3 || raw[0] != '@')
        {
            return false;
        }
        var body = raw[1..];
        if (body.StartsWith('+'))
        {
            body = body[1..];
        }
        var slash = body.IndexOf('/');
        if (slash <= 0 || slash >= body.Length - 1)
        {
            return false;
        }
        var typePart = body[..slash];
        name = body[(slash + 1)..];
        var colon = typePart.IndexOf(':');
        if (colon >= 0)
        {
            var packageName = typePart[..colon];
            type = typePart[(colon + 1)..];
            external = packageName.Equals("android", StringComparison.OrdinalIgnoreCase)
                || (_packageName is { Length: > 0 } && !packageName.Equals(_packageName, StringComparison.OrdinalIgnoreCase));
        }
        else
        {
            type = typePart;
        }
        return type.Length > 0 && name.Length > 0;
    }

    private static bool IsRasterPath(string? path)
        => !string.IsNullOrWhiteSpace(path)
            && (path.EndsWith(".png", StringComparison.OrdinalIgnoreCase)
                || path.EndsWith(".webp", StringComparison.OrdinalIgnoreCase));

    private static void ParsePackage(ReadOnlySpan<byte> data, AabResourceTable table, AabResourceBudget budget, CancellationToken cancellationToken)
    {
        var reader = new AabProtoReader(data);
        uint packageId = 0;
        string? packageName = null;
        while (reader.TryReadTag(out var field, out var wire))
        {
            cancellationToken.ThrowIfCancellationRequested();
            if (field == 1 && (wire == 0 || wire == 2))
            {
                packageId = ReadId(ref reader, wire);
            }
            else if (field == 2 && wire == 2)
            {
                packageName = reader.ReadString(4096);
            }
            else
            {
                reader.SkipField(wire);
            }
        }
        if (packageName is { Length: > 0 } && table._packageName is null)
        {
            table._packageName = packageName;
        }
        var types = new AabProtoReader(data);
        while (types.TryReadTag(out var field, out var wire))
        {
            cancellationToken.ThrowIfCancellationRequested();
            if (field == 3 && wire == 2)
            {
                ParseType(types.ReadBytes(), packageId, table, budget, cancellationToken);
            }
            else
            {
                types.SkipField(wire);
            }
        }
    }

    private static void ParseType(ReadOnlySpan<byte> data, uint packageId, AabResourceTable table, AabResourceBudget budget, CancellationToken cancellationToken)
    {
        var reader = new AabProtoReader(data);
        uint typeId = 0;
        string? typeName = null;
        while (reader.TryReadTag(out var field, out var wire))
        {
            cancellationToken.ThrowIfCancellationRequested();
            if (field == 1 && (wire == 0 || wire == 2))
            {
                typeId = ReadId(ref reader, wire);
            }
            else if (field == 2 && wire == 2)
            {
                typeName = reader.ReadString(4096);
            }
            else
            {
                reader.SkipField(wire);
            }
        }
        if (typeName is null || !(typeName.Equals("string", StringComparison.Ordinal)
            || typeName.Equals("mipmap", StringComparison.Ordinal)
            || typeName.Equals("drawable", StringComparison.Ordinal)))
        {
            return;
        }
        var entries = new AabProtoReader(data);
        while (entries.TryReadTag(out var field, out var wire))
        {
            cancellationToken.ThrowIfCancellationRequested();
            if (field == 3 && wire == 2)
            {
                if (++budget.ParsedEntries > MaximumParsedEntries)
                {
                    throw new InvalidDataException("The AAB resource table exceeds the supported entry count.");
                }
                ParseEntry(entries.ReadBytes(), packageId, typeId, typeName, table, budget, cancellationToken);
            }
            else
            {
                entries.SkipField(wire);
            }
        }
    }

    private static void ParseEntry(ReadOnlySpan<byte> data, uint packageId, uint typeId, string typeName, AabResourceTable table, AabResourceBudget budget, CancellationToken cancellationToken)
    {
        var reader = new AabProtoReader(data);
        uint entryId = 0;
        string? entryName = null;
        while (reader.TryReadTag(out var field, out var wire))
        {
            cancellationToken.ThrowIfCancellationRequested();
            if (field == 1 && (wire == 0 || wire == 2))
            {
                entryId = ReadId(ref reader, wire);
            }
            else if (field == 2 && wire == 2)
            {
                entryName = reader.ReadString(4096);
            }
            else
            {
                reader.SkipField(wire);
            }
        }
        if (string.IsNullOrEmpty(entryName))
        {
            return;
        }
        if (++budget.StoredEntries > MaximumStoredEntries)
        {
            throw new InvalidDataException("The AAB resource table exceeds the supported entry count.");
        }
        var entry = new AabResourceEntry { TypeName = typeName, Name = entryName };
        var configs = new AabProtoReader(data);
        while (configs.TryReadTag(out var field, out var wire))
        {
            cancellationToken.ThrowIfCancellationRequested();
            if (field == 6 && wire == 2)
            {
                if (entry.Configs.Count >= MaximumConfigsPerEntry)
                {
                    throw new InvalidDataException("The AAB resource entry exceeds the supported configuration count.");
                }
                entry.Configs.Add(ParseConfigValue(configs.ReadBytes()));
            }
            else
            {
                configs.SkipField(wire);
            }
        }
        table._byName.TryAdd((typeName, entryName), entry);
        if (packageId != 0 && typeId != 0 && entryId != 0)
        {
            var referenceId = ((packageId & 0xff) << 24) | ((typeId & 0xff) << 16) | (entryId & 0xffff);
            table._byId.TryAdd(referenceId, entry);
        }
    }

    private static AabResourceConfig ParseConfigValue(ReadOnlySpan<byte> data)
    {
        var isDefault = false;
        int? density = null;
        var value = new AabResourceValue(AabResourceValueKind.None, null, 0);
        var reader = new AabProtoReader(data);
        while (reader.TryReadTag(out var field, out var wire))
        {
            if (field == 1 && wire == 2)
            {
                var configuration = reader.ReadBytes();
                isDefault = configuration.Length == 0;
                density = ParseDensity(configuration);
            }
            else if (field == 2 && wire == 2)
            {
                value = ParseValue(reader.ReadBytes());
            }
            else
            {
                reader.SkipField(wire);
            }
        }
        return new AabResourceConfig { IsDefault = isDefault, Density = density, Value = value };
    }

    private static int? ParseDensity(ReadOnlySpan<byte> data)
    {
        int? density = null;
        var reader = new AabProtoReader(data);
        while (reader.TryReadTag(out var field, out var wire))
        {
            if (field == 18 && wire == 0)
            {
                density = checked((int)reader.ReadVarint());
            }
            else
            {
                reader.SkipField(wire);
            }
        }
        return density;
    }

    private static AabResourceValue ParseValue(ReadOnlySpan<byte> data)
    {
        var value = new AabResourceValue(AabResourceValueKind.None, null, 0);
        var reader = new AabProtoReader(data);
        while (reader.TryReadTag(out var field, out var wire))
        {
            if (field == 4 && wire == 2)
            {
                value = ParseItem(reader.ReadBytes());
            }
            else
            {
                reader.SkipField(wire);
            }
        }
        return value;
    }

    private static AabResourceValue ParseItem(ReadOnlySpan<byte> data)
    {
        var reader = new AabProtoReader(data);
        while (reader.TryReadTag(out var field, out var wire))
        {
            if (field == 1 && wire == 2)
            {
                return new AabResourceValue(AabResourceValueKind.Reference, null, ParseReferenceId(reader.ReadBytes()));
            }
            if (field == 2 && wire == 2)
            {
                return new AabResourceValue(AabResourceValueKind.String, ReadStringField(reader.ReadBytes(), 1), 0);
            }
            if (field == 3 && wire == 2)
            {
                return new AabResourceValue(AabResourceValueKind.String, ReadStringField(reader.ReadBytes(), 1), 0);
            }
            if (field == 4 && wire == 2)
            {
                return new AabResourceValue(AabResourceValueKind.String, ReadStyledString(reader.ReadBytes()), 0);
            }
            if (field == 5 && wire == 2)
            {
                return new AabResourceValue(AabResourceValueKind.File, ReadStringField(reader.ReadBytes(), 1), 0);
            }
            if ((field == 6 || field == 7) && wire == 2)
            {
                return new AabResourceValue(AabResourceValueKind.Other, null, 0);
            }
            reader.SkipField(wire);
        }
        return new AabResourceValue(AabResourceValueKind.None, null, 0);
    }

    private static string? ReadStringField(ReadOnlySpan<byte> data, int fieldNumber)
    {
        var reader = new AabProtoReader(data);
        while (reader.TryReadTag(out var field, out var wire))
        {
            if (field == fieldNumber && wire == 2)
            {
                return reader.ReadString();
            }
            reader.SkipField(wire);
        }
        return null;
    }

    private static string? ReadStyledString(ReadOnlySpan<byte> data)
    {
        var reader = new AabProtoReader(data);
        while (reader.TryReadTag(out var field, out var wire))
        {
            if (field == 1 && wire == 2)
            {
                return ReadStringField(reader.ReadBytes(), 1);
            }
            reader.SkipField(wire);
        }
        return null;
    }

    private static uint ParseReferenceId(ReadOnlySpan<byte> data)
    {
        uint id = 0;
        var reader = new AabProtoReader(data);
        while (reader.TryReadTag(out var field, out var wire))
        {
            if (field == 2 && wire == 0)
            {
                id = checked((uint)reader.ReadVarint());
            }
            else
            {
                reader.SkipField(wire);
            }
        }
        return id;
    }

    private static uint ReadId(ref AabProtoReader reader, int wireType)
    {
        if (wireType == 0)
        {
            return checked((uint)reader.ReadVarint());
        }
        if (wireType == 2)
        {
            var nested = new AabProtoReader(reader.ReadBytes());
            uint id = 0;
            while (nested.TryReadTag(out var field, out var wire))
            {
                if (field == 1 && wire == 0)
                {
                    id = checked((uint)nested.ReadVarint());
                }
                else
                {
                    nested.SkipField(wire);
                }
            }
            return id;
        }
        reader.SkipField(wireType);
        return 0;
    }

    private sealed class AabResourceBudget
    {
        internal int ParsedEntries;
        internal int StoredEntries;
    }
}