using System.IO.Compression;
using UotanStudio.Compress.Formats.Zip;
using UotanStudio.Core;
using UotanStudio.Core.IO;
using UotanStudio.Core.Streams;

namespace UotanStudio.Firmware.Formats.Apk;

/// <summary>
/// Resolves and extracts the installable APK set of an Android package without mixing mutually exclusive
/// bundletool variants such as <c>instant/</c>, <c>splits/</c> and <c>standalones/</c>. Split candidate sets are
/// validated and classified by <see cref="AndroidSplitSetResolver"/>, an AAB is converted through
/// <see cref="AabApkConverter"/>, and an optional device profile selects the best ABI, locale and density
/// configuration splits per module.
/// <para>解析并提取 Android 包的可安装 APK 集合，不混用 <c>instant/</c>、<c>splits/</c> 与 <c>standalones/</c>
/// 等互斥的 bundletool 变体。split 候选集由 <see cref="AndroidSplitSetResolver"/> 校验并分类，AAB 经
/// <see cref="AabApkConverter"/> 转换，可选设备画像按模块选择最佳 ABI、语言与密度配置 split。</para>
/// </summary>
public static class AndroidPackageInstaller
{
    /// <summary>
    /// Extracts the installable APK entries of a package using no device profile and no supplied signing material.
    /// <para>不按设备画像且不提供签名材料地提取包的可安装 APK 条目。</para>
    /// </summary>
    /// <param name="packagePath">Existing APK, AAB, XAPK or APKS file; the file is opened read-only.
    /// <para>已存在的 APK、AAB、XAPK 或 APKS 文件；文件仅以只读方式打开。</para></param>
    /// <param name="outputDirectory">Destination directory; created on demand for containers and AAB conversion.
    /// <para>目标目录；容器与 AAB 转换按需创建。</para></param>
    /// <param name="cancellationToken">Cancels archive scanning, selection, conversion and entry copying.
    /// <para>取消归档扫描、选择、转换与条目复制。</para></param>
    /// <returns>The extracted or converted APK full paths; see the overload taking a device profile for selection rules.
    /// <para>提取或转换得到的 APK 全路径；选择规则见接受设备画像的重载。</para></returns>
    /// <exception cref="ArgumentNullException"><paramref name="packagePath"/> or <paramref name="outputDirectory"/> is <see langword="null"/>.
    /// <para><paramref name="packagePath"/> 或 <paramref name="outputDirectory"/> 为 <see langword="null"/>。</para></exception>
    /// <exception cref="ArgumentException"><paramref name="packagePath"/> or <paramref name="outputDirectory"/> is blank.
    /// <para><paramref name="packagePath"/> 或 <paramref name="outputDirectory"/> 为空白。</para></exception>
    /// <exception cref="FileNotFoundException"><paramref name="packagePath"/> does not exist.
    /// <para><paramref name="packagePath"/> 不存在。</para></exception>
    /// <exception cref="InvalidDataException">The file is not a recognized Android package, an archive or entry bound is exceeded, a split set is inconsistent, an entry name escapes the output directory, or an entry length disagrees with its declared size.
    /// <para>文件不是可识别的 Android 包，超出归档或条目上限，split 集不一致，条目名逃出输出目录，或条目长度与声明不符。</para></exception>
    /// <exception cref="OperationCanceledException"><paramref name="cancellationToken"/> was signalled.
    /// <para><paramref name="cancellationToken"/> 已被触发。</para></exception>
    public static Task<IReadOnlyList<string>> ExtractInstallableApksAsync(string packagePath, string outputDirectory, CancellationToken cancellationToken = default)
        => ExtractInstallableApksAsync(packagePath, outputDirectory, deviceProfile: null, signingKeyMaterial: null, cancellationToken);

    /// <summary>
    /// Resolves the installable APK set of an APK, XAPK, APKS or AAB package, validating split manifests and optionally
    /// selecting the best split configuration per module for a device profile.
    /// <para>解析 APK、XAPK、APKS 或 AAB 包的可安装 APK 集合，校验 split 清单，并可按设备画像为每个模块选择最佳 split 配置。</para>
    /// </summary>
    /// <param name="packagePath">Existing APK, AAB, XAPK or APKS file; the file is opened read-only.
    /// <para>已存在的 APK、AAB、XAPK 或 APKS 文件；文件仅以只读方式打开。</para></param>
    /// <param name="outputDirectory">Destination directory for extracted or generated APKs; created on demand.
    /// <para>提取或生成 APK 的目标目录；按需创建。</para></param>
    /// <param name="deviceProfile">Optional device capabilities. For XAPK/APKS split sets every candidate manifest is validated and
    /// classified; a base split is required, package names and positive version codes must agree, and when this parameter is
    /// non-null each module keeps one best ABI, locale and density configuration split plus all base, feature master, unknown
    /// split and other configuration entries. When <see langword="null"/> every validated candidate is retained in its original
    /// order. A non-null profile also filters AAB ABI libraries and prunes AAB resources.
    /// <para>可选设备能力。对 XAPK/APKS split 集，每个候选清单都会被校验并分类；必须有 base split，非空包名与正 versionCode 必须一致；
    /// 非空时每个模块仅保留一个最佳 ABI、语言与密度配置 split，并保留全部 base、feature master、未知 split 与其它配置条目；
    /// 为 <see langword="null"/> 时按原顺序保留全部已校验候选。非空画像也会过滤 AAB 的 ABI 库并裁剪 AAB 资源。</para></param>
    /// <param name="signingKeyMaterial">Signing material used only when converting an AAB; when <see langword="null"/> the converter generates and
    /// removes a temporary RSA-2048 key. APK, XAPK and APKS inputs ignore this parameter and keep their existing signatures.
    /// <para>仅在转换 AAB 时使用的签名材料；为 <see langword="null"/> 时转换器生成并删除临时 RSA-2048 密钥。APK、XAPK 与 APKS 输入忽略该参数并保留原签名。</para></param>
    /// <param name="cancellationToken">Cancels archive scanning, manifest probing, conversion and entry copying.
    /// <para>取消归档扫描、清单探测、转换与条目复制。</para></param>
    /// <returns>
    /// The APK full paths: the input APK path for an APK; base split first and one signed split per module for an AAB; extracted split full paths
    /// in outer archive order (or manifest <c>split_apks</c> order for XAPK) for XAPK/APKS. XAPK selects root <c>manifest.json</c>
    /// <c>split_apks</c> entries when present, otherwise root-level <c>.apk</c> entries; APKS selects non-instant <c>splits/*.apk</c>, otherwise a root
    /// <c>universal.apk</c>, otherwise one <c>standalones/*.apk</c>, otherwise root-level <c>.apk</c> entries (SAI-exported layout);
    /// <c>instant/</c> entries are never mixed into an install set.
    /// <para>APK 全路径列表：APK 输入返回其原路径；AAB 为 base 在首、每模块一个已签名 split；XAPK/APKS 按外层归档顺序（XAPK 按清单 <c>split_apks</c> 顺序）
    /// 返回已提取 split 全路径。XAPK 优先选择根 <c>manifest.json</c> 的 <c>split_apks</c> 条目，否则根级 <c>.apk</c> 条目；APKS 选择非 instant 的
    /// <c>splits/*.apk</c>，否则根级 <c>universal.apk</c>，否则一个 <c>standalones/*.apk</c>，否则根级 <c>.apk</c> 条目（SAI 导出布局）；
    /// <c>instant/</c> 条目绝不混入安装集。</para>
    /// </returns>
    /// <exception cref="ArgumentNullException"><paramref name="packagePath"/> or <paramref name="outputDirectory"/> is <see langword="null"/>.
    /// <para><paramref name="packagePath"/> 或 <paramref name="outputDirectory"/> 为 <see langword="null"/>。</para></exception>
    /// <exception cref="ArgumentException"><paramref name="packagePath"/> or <paramref name="outputDirectory"/> is blank.
    /// <para><paramref name="packagePath"/> 或 <paramref name="outputDirectory"/> 为空白。</para></exception>
    /// <exception cref="FileNotFoundException"><paramref name="packagePath"/> does not exist.
    /// <para><paramref name="packagePath"/> 不存在。</para></exception>
    /// <exception cref="InvalidDataException">The file is not a recognized Android package, an archive or entry bound is exceeded, split manifests are missing or malformed, the base split is missing or duplicated, package or version codes disagree, an entry name escapes the output directory, or AAB conversion fails.
    /// <para>文件不是可识别的 Android 包，超出归档或条目上限，split 清单缺失或无效，base split 缺失或重复，包名或版本不一致，条目名逃出输出目录，或 AAB 转换失败。</para></exception>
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
        List<ZipArchiveEntry> selected;
        bool validateSplitSet;
        if (kind == AndroidPackageKind.Xapk)
        {
            selected = SelectXapkEntries(archive, cancellationToken);
            validateSplitSet = selected.Count > 0;
        }
        else
        {
            (selected, validateSplitSet) = SelectApksEntries(archive, deviceProfile, cancellationToken);
        }
        if (validateSplitSet && selected.Count > 0)
        {
            selected = ResolveSplitSet(selected, deviceProfile, cancellationToken);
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

    private static List<ZipArchiveEntry> ResolveSplitSet(IReadOnlyList<ZipArchiveEntry> selected, AndroidDeviceProfile? deviceProfile, CancellationToken cancellationToken)
    {
        var sources = new List<SplitCandidateSource>(selected.Count);
        foreach (var entry in selected)
        {
            cancellationToken.ThrowIfCancellationRequested();
            sources.Add(new SplitCandidateSource(entry.FullName, ReadInnerManifestBytes(entry, cancellationToken)));
        }
        var resolved = AndroidSplitSetResolver.Resolve(sources, deviceProfile, cancellationToken);
        var byName = new Dictionary<string, ZipArchiveEntry>(StringComparer.Ordinal);
        foreach (var entry in selected)
        {
            byName.TryAdd(entry.FullName, entry);
        }
        var ordered = new List<ZipArchiveEntry>(resolved.Count);
        foreach (var candidate in resolved)
        {
            if (byName.TryGetValue(candidate.EntryName, out var entry))
            {
                ordered.Add(entry);
            }
        }
        return ordered;
    }

    private static byte[]? ReadInnerManifestBytes(ZipArchiveEntry entry, CancellationToken cancellationToken)
    {
        var tempPath = TempFileHelper.CreateScratchPath("uotan-apk-split-manifest", ".apk");
        try
        {
            AndroidPackageEntries.ExtractToFile(entry, tempPath, cancellationToken);
            using var inner = ZipContainer.OpenRead(tempPath, AndroidPackageLimits.ReadOptions);
            ZipArchiveEntry? manifestEntry = null;
            foreach (var candidate in inner.Entries)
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
                return null;
            }
            return AndroidPackageEntries.ReadEntryBytes(manifestEntry, AndroidPackageLimits.MaximumAabManifestBytes, cancellationToken);
        }
        catch (OperationCanceledException)
        {
            throw;
        }
        catch (Exception ex) when (ex is InvalidDataException or IOException or UnauthorizedAccessException or ArgumentException or NotSupportedException or OverflowException)
        {
            throw new InvalidDataException($"APK '{entry.FullName}' manifest cannot be parsed: {ex.Message}", ex);
        }
        finally
        {
            TempFileHelper.SafeDelete(tempPath);
        }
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

    private static (List<ZipArchiveEntry> Entries, bool ValidateSplitSet) SelectApksEntries(ZipArchive archive, AndroidDeviceProfile? deviceProfile, CancellationToken cancellationToken)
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
            return (splits, true);
        }

        foreach (var entry in archive.Entries)
        {
            if (AndroidPackageEntries.IsApk(entry) && AndroidPackageEntries.IsRootLevel(entry.FullName)
                && entry.FullName.Equals("universal.apk", StringComparison.OrdinalIgnoreCase))
            {
                return ([entry], false);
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
        if (standalone.Count > 0)
        {
            return ([ChooseStandalone(standalone, deviceProfile)], false);
        }

        var rootApks = new List<ZipArchiveEntry>();
        foreach (var entry in archive.Entries)
        {
            if (AndroidPackageEntries.IsApk(entry) && AndroidPackageEntries.IsRootLevel(entry.FullName))
            {
                rootApks.Add(entry);
            }
        }
        return rootApks.Count > 0 ? (rootApks, true) : ([], false);
    }

    private static ZipArchiveEntry ChooseStandalone(IReadOnlyList<ZipArchiveEntry> standalone, AndroidDeviceProfile? deviceProfile)
    {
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
                            return entry;
                        }
                    }
                }
            }
            return standalone[0];
        }
        foreach (var entry in standalone)
        {
            if (NormalizeAbiForMatch(entry.FullName).Contains("arm64v8a", StringComparison.Ordinal))
            {
                return entry;
            }
        }
        foreach (var entry in standalone)
        {
            if (NormalizeAbiForMatch(entry.FullName).Contains("x8664", StringComparison.Ordinal))
            {
                return entry;
            }
        }
        return standalone[0];
    }

    private static string NormalizeAbiForMatch(string value)
        => value.Trim().Replace("-", string.Empty, StringComparison.Ordinal).Replace("_", string.Empty, StringComparison.Ordinal).ToLowerInvariant();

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