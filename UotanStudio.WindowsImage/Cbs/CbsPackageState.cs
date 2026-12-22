using UotanStudio.Core.IO;

namespace UotanStudio.WindowsImage.Cbs;

/// <summary>Describes one package already installed in an offline image. <para>描述离线映像中已安装的一个包。</para></summary>
/// <param name="Name">The package identity name. <para>包标识名称。</para></param>
/// <param name="Version">The installed version, if known. <para>已安装版本；未知时为 <see langword="null"/>。</para></param>
/// <param name="Architecture">The installed architecture, if known. <para>已安装架构；未知时为 <see langword="null"/>。</para></param>
/// <param name="Language">The installed language, if known. <para>已安装语言；未知时为 <see langword="null"/>。</para></param>
public sealed record CbsInstalledPackage(string Name, string? Version, string? Architecture, string? Language);

/// <summary>
/// Compares CBS package identity fields without invoking CBS services.
/// <para>在不调用 CBS 服务的前提下比较 CBS 包标识字段。</para>
/// </summary>
/// <remarks>
/// Versions are normalized to four numeric components. An unknown version never satisfies an explicit requirement.
/// <para>版本被规范化为四个数字分段。未知版本永远不会满足显式版本要求。</para>
/// </remarks>
public static class CbsIdentityComparison
{
    /// <summary>Compares two versions lexicographically, returning <see langword="null"/> when either is unknown. <para>按分段比较两个版本；任一版本未知时返回 <see langword="null"/>。</para></summary>
    /// <param name="left">The installed version. <para>已安装版本。</para></param>
    /// <param name="right">The required version. <para>要求的版本。</para></param>
    /// <returns>A negative, zero or positive value, or <see langword="null"/>. <para>负数、零、正数，或 <see langword="null"/>。</para></returns>
    public static int? CompareVersion(string? left, string? right)
    {
        if (!TryParseVersion(left, out var leftParts) || !TryParseVersion(right, out var rightParts))
        {
            return null;
        }

        for (var i = 0; i < 4; i++)
        {
            if (leftParts[i] != rightParts[i])
            {
                return leftParts[i] < rightParts[i] ? -1 : 1;
            }
        }

        return 0;
    }

    /// <summary>Checks whether an installed architecture satisfies a requirement. <para>检查已安装架构是否满足要求。</para></summary>
    /// <param name="installed">The installed architecture. <para>已安装架构。</para></param>
    /// <param name="required">The required architecture. <para>要求的架构。</para></param>
    /// <returns><see langword="true"/> when compatible. <para>兼容时为 <see langword="true"/>。</para></returns>
    public static bool IsArchitectureCompatible(string? installed, string? required)
    {
        if (string.IsNullOrWhiteSpace(required) || IsNeutral(required) || string.IsNullOrWhiteSpace(installed) || IsNeutral(installed))
        {
            return true;
        }

        return string.Equals(installed, required, StringComparison.OrdinalIgnoreCase);
    }

    /// <summary>Checks whether an installed language satisfies a requirement. <para>检查已安装语言是否满足要求。</para></summary>
    /// <param name="installed">The installed language. <para>已安装语言。</para></param>
    /// <param name="required">The required language. <para>要求的语言。</para></param>
    /// <returns><see langword="true"/> when compatible. <para>兼容时为 <see langword="true"/>。</para></returns>
    public static bool IsLanguageCompatible(string? installed, string? required)
    {
        if (string.IsNullOrWhiteSpace(required) || IsNeutral(required) || string.IsNullOrWhiteSpace(installed) || IsNeutral(installed))
        {
            return true;
        }

        return string.Equals(installed, required, StringComparison.OrdinalIgnoreCase);
    }

    /// <summary>Checks whether an installed package satisfies one dependency. <para>检查已安装包是否满足一个依赖。</para></summary>
    /// <param name="installed">The installed package. <para>已安装包。</para></param>
    /// <param name="dependency">The dependency requirement. <para>依赖要求。</para></param>
    /// <returns><see langword="true"/> when the dependency is satisfied. <para>依赖已满足时为 <see langword="true"/>。</para></returns>
    /// <exception cref="ArgumentNullException">An argument is <see langword="null"/>. <para>参数为 <see langword="null"/>。</para></exception>
    public static bool InstalledSatisfies(CbsInstalledPackage installed, CbsPackageDependency dependency)
    {
        ArgumentNullException.ThrowIfNull(installed);
        ArgumentNullException.ThrowIfNull(dependency);
        if (!string.Equals(installed.Name, dependency.Name, StringComparison.OrdinalIgnoreCase))
        {
            return false;
        }

        if (!IsArchitectureCompatible(installed.Architecture, dependency.Architecture) ||
            !IsLanguageCompatible(installed.Language, dependency.Language))
        {
            return false;
        }

        if (string.IsNullOrWhiteSpace(dependency.Version))
        {
            return true;
        }

        return CompareVersion(installed.Version, dependency.Version) is >= 0;
    }

    private static bool IsNeutral(string value)
    {
        return string.Equals(value, "neutral", StringComparison.OrdinalIgnoreCase) ||
            string.Equals(value, "all", StringComparison.OrdinalIgnoreCase) ||
            value == "*";
    }

    private static bool TryParseVersion(string? text, out int[] parts)
    {
        parts = new int[4];
        if (string.IsNullOrWhiteSpace(text))
        {
            return false;
        }

        var segments = text.Split('.');
        if (segments.Length is < 1 or > 4)
        {
            return false;
        }

        for (var i = 0; i < segments.Length; i++)
        {
            if (!int.TryParse(segments[i], System.Globalization.NumberStyles.None, System.Globalization.CultureInfo.InvariantCulture, out var value) || value < 0)
            {
                return false;
            }

            parts[i] = value;
        }

        return true;
    }
}

/// <summary>Gives the reason a CBS manifest was accepted or skipped. <para>给出 CBS 清单被接受或跳过的原因。</para></summary>
public enum CbsApplicabilityReason
{
    /// <summary>The manifest can be installed. <para>清单可以安装。</para></summary>
    Applicable,
    /// <summary>The same identity and version are already installed. <para>相同标识与版本已安装。</para></summary>
    AlreadyInstalled,
    /// <summary>The installed version is newer than the manifest version. <para>已安装版本比清单版本更新。</para></summary>
    SupersededVersion,
    /// <summary>The manifest architecture does not match the target. <para>清单架构与目标不匹配。</para></summary>
    ArchitectureMismatch,
    /// <summary>The manifest language does not match the target. <para>清单语言与目标不匹配。</para></summary>
    LanguageMismatch,
    /// <summary>A required dependency is neither installed nor supplied. <para>所需依赖既未安装也未提供。</para></summary>
    DependencyMissing,
}

/// <summary>Describes whether one CBS manifest applies to an offline image. <para>描述一个 CBS 清单是否适用于离线映像。</para></summary>
public sealed record CbsApplicabilityResult
{
    /// <summary>Gets the manifest identity name. <para>获取清单标识名称。</para></summary>
    public required string PackageName { get; init; }
    /// <summary>Gets a value indicating whether the manifest should be installed. <para>获取该清单是否应被安装。</para></summary>
    public required bool Applicable { get; init; }
    /// <summary>Gets the reason for the decision. <para>获取判定原因。</para></summary>
    public required CbsApplicabilityReason Reason { get; init; }
    /// <summary>Gets an English diagnostic detail for the decision. <para>获取判定的英文诊断细节。</para></summary>
    public required string Detail { get; init; }
}

/// <summary>Describes one manifest selected by a CBS plan. <para>描述 CBS 计划选中的一个清单。</para></summary>
public sealed record CbsPlanStep
{
    /// <summary>Gets the selected manifest. <para>获取被选中的清单。</para></summary>
    public required CbsManifest Manifest { get; init; }
    /// <summary>Gets the applicability decision for the manifest. <para>获取该清单的适用性判定。</para></summary>
    public required CbsApplicabilityResult Applicability { get; init; }
}

/// <summary>
/// Compares manifest identities with installed package state without invoking CBS services.
/// <para>在不调用 CBS 服务的前提下比较清单标识与已安装包状态。</para>
/// </summary>
/// <remarks>
/// Catalogue and signature verification are deliberately absent; call <see cref="CbsSourceVerification.VerifyCatalog"/>
/// to get the explicit fail-loud boundary. This model only compares identity, version, architecture, language and
/// dependency availability.
/// <para>目录与签名校验被有意省略；调用 <see cref="CbsSourceVerification.VerifyCatalog"/> 可获得显式的 fail-loud 边界。
/// 本模型只比较标识、版本、架构、语言与依赖可用性。</para>
/// </remarks>
public static class CbsApplicability
{
    /// <summary>Evaluates one manifest against installed state, available packages and the target image. <para>根据已安装状态、可用包与目标映像评估一个清单。</para></summary>
    /// <param name="manifest">The manifest to evaluate. <para>待评估的清单。</para></param>
    /// <param name="installed">The installed packages keyed by identity name. <para>按标识名称索引的已安装包。</para></param>
    /// <param name="available">All manifests supplied for this operation. <para>本次操作提供的全部清单。</para></param>
    /// <param name="targetArchitecture">The optional target architecture. <para>可选的目标架构。</para></param>
    /// <param name="targetLanguage">The optional target language. <para>可选的目标语言。</para></param>
    /// <returns>The applicability decision. <para>适用性判定。</para></returns>
    /// <exception cref="ArgumentNullException">A required argument is <see langword="null"/>. <para>必需参数为 <see langword="null"/>。</para></exception>
    public static CbsApplicabilityResult Evaluate(
        CbsManifest manifest,
        IReadOnlyDictionary<string, CbsInstalledPackage> installed,
        IReadOnlyCollection<CbsManifest> available,
        string? targetArchitecture = null,
        string? targetLanguage = null)
    {
        ArgumentNullException.ThrowIfNull(manifest);
        ArgumentNullException.ThrowIfNull(installed);
        ArgumentNullException.ThrowIfNull(available);

        var existing = FindInstalled(installed, manifest.Name, manifest.Architecture, manifest.Language);
        if (existing is not null)
        {
            var comparison = CbsIdentityComparison.CompareVersion(existing.Version, manifest.Version);
            if (comparison is 0 || (comparison is null && string.Equals(existing.Version, manifest.Version, StringComparison.OrdinalIgnoreCase)))
            {
                return Decision(manifest.Name, false, CbsApplicabilityReason.AlreadyInstalled, "The same package identity and version are already installed.");
            }

            if (comparison is > 0)
            {
                return Decision(manifest.Name, false, CbsApplicabilityReason.SupersededVersion, "A newer package identity is already installed.");
            }
        }

        if (targetArchitecture is { Length: > 0 } architecture &&
            manifest.Architecture is { Length: > 0 } manifestArchitecture &&
            !string.Equals(architecture, manifestArchitecture, StringComparison.OrdinalIgnoreCase))
        {
            return Decision(manifest.Name, false, CbsApplicabilityReason.ArchitectureMismatch, "The manifest architecture does not match the target image.");
        }

        if (targetLanguage is { Length: > 0 } language &&
            manifest.Language is { Length: > 0 } manifestLanguage &&
            !IsLanguageNeutral(manifestLanguage) &&
            !string.Equals(language, manifestLanguage, StringComparison.OrdinalIgnoreCase))
        {
            return Decision(manifest.Name, false, CbsApplicabilityReason.LanguageMismatch, "The manifest language does not match the target image.");
        }

        var availableNames = new HashSet<string>(available.Select(item => item.Name), StringComparer.OrdinalIgnoreCase);
        foreach (var dependency in manifest.Dependencies)
        {
            var installedMatch = installed.Values.Any(item => CbsIdentityComparison.InstalledSatisfies(item, dependency));
            if (!installedMatch && !availableNames.Contains(dependency.Name))
            {
                return Decision(manifest.Name, false, CbsApplicabilityReason.DependencyMissing, "Required dependency " + dependency.Name + " is neither installed nor supplied.");
            }
        }

        return Decision(manifest.Name, true, CbsApplicabilityReason.Applicable, "The manifest is applicable to the target image.");
    }

    /// <summary>Builds an applicable, dependency-first plan by reusing <see cref="CbsComponentPlanner"/>. <para>复用 <see cref="CbsComponentPlanner"/> 构建适用且依赖优先的计划。</para></summary>
    /// <param name="manifests">The candidate manifests. <para>候选清单。</para></param>
    /// <param name="installed">The installed packages keyed by identity name. <para>按标识名称索引的已安装包。</para></param>
    /// <param name="targetArchitecture">The optional target architecture. <para>可选的目标架构。</para></param>
    /// <param name="targetLanguage">The optional target language. <para>可选的目标语言。</para></param>
    /// <returns>An applicable plan in dependency-first order. <para>按依赖优先顺序排列的适用计划。</para></returns>
    public static IReadOnlyList<CbsPlanStep> BuildPlan(
        IEnumerable<CbsManifest> manifests,
        IReadOnlyDictionary<string, CbsInstalledPackage> installed,
        string? targetArchitecture = null,
        string? targetLanguage = null)
    {
        ArgumentNullException.ThrowIfNull(manifests);
        ArgumentNullException.ThrowIfNull(installed);
        var active = manifests.ToArray();
        var decisions = new Dictionary<string, CbsApplicabilityResult>(StringComparer.OrdinalIgnoreCase);
        List<CbsManifest> applicable;
        while (true)
        {
            decisions.Clear();
            applicable = [];
            foreach (var manifest in active)
            {
                var decision = Evaluate(manifest, installed, active, targetArchitecture, targetLanguage);
                decisions[manifest.Name] = decision;
                if (decision.Applicable)
                {
                    applicable.Add(manifest);
                }
            }

            var viable = new HashSet<string>(applicable.Select(item => item.Name), StringComparer.OrdinalIgnoreCase);
            var changed = false;
            for (var i = applicable.Count - 1; i >= 0; i--)
            {
                var manifest = applicable[i];
                foreach (var dependency in manifest.Dependencies)
                {
                    var installedMatch = installed.Values.Any(item => CbsIdentityComparison.InstalledSatisfies(item, dependency));
                    var suppliedMatch = viable.Any(name => SuppliedSatisfies(active, name, dependency));
                    if (!installedMatch && !suppliedMatch)
                    {
                        decisions[manifest.Name] = Decision(
                            manifest.Name,
                            false,
                            CbsApplicabilityReason.DependencyMissing,
                            "Required dependency " + dependency.Name + " is not installed or is skipped in this plan.");
                        applicable.RemoveAt(i);
                        changed = true;
                        break;
                    }
                }
            }

            if (!changed)
            {
                break;
            }

            active = applicable.ToArray();
        }

        return CbsComponentPlanner.Order(applicable)
            .Select(manifest => new CbsPlanStep { Manifest = manifest, Applicability = decisions[manifest.Name] })
            .ToArray();
    }

    private static CbsApplicabilityResult Decision(string packageName, bool applicable, CbsApplicabilityReason reason, string detail) => new()
    {
        PackageName = packageName,
        Applicable = applicable,
        Reason = reason,
        Detail = detail,
    };

    private static CbsInstalledPackage? FindInstalled(
        IReadOnlyDictionary<string, CbsInstalledPackage> installed,
        string name,
        string? architecture,
        string? language)
    {
        if (installed.TryGetValue(name, out var exact) &&
            CbsIdentityComparison.IsArchitectureCompatible(exact.Architecture, architecture) &&
            CbsIdentityComparison.IsLanguageCompatible(exact.Language, language))
        {
            return exact;
        }

        foreach (var item in installed.Values)
        {
            if (string.Equals(item.Name, name, StringComparison.OrdinalIgnoreCase) &&
                CbsIdentityComparison.IsArchitectureCompatible(item.Architecture, architecture) &&
                CbsIdentityComparison.IsLanguageCompatible(item.Language, language))
            {
                return item;
            }
        }

        return null;
    }

    private static bool SuppliedSatisfies(IEnumerable<CbsManifest> active, string name, CbsPackageDependency dependency)
    {
        foreach (var manifest in active)
        {
            if (!string.Equals(manifest.Name, name, StringComparison.OrdinalIgnoreCase) ||
                !CbsIdentityComparison.IsArchitectureCompatible(manifest.Architecture, dependency.Architecture) ||
                !CbsIdentityComparison.IsLanguageCompatible(manifest.Language, dependency.Language))
            {
                continue;
            }

            if (string.IsNullOrWhiteSpace(dependency.Version) ||
                CbsIdentityComparison.CompareVersion(manifest.Version, dependency.Version) is >= 0)
            {
                return true;
            }
        }

        return false;
    }

    private static bool IsLanguageNeutral(string language)
    {
        return string.Equals(language, "neutral", StringComparison.OrdinalIgnoreCase) ||
            string.Equals(language, "all", StringComparison.OrdinalIgnoreCase) ||
            language == "*";
    }
}

/// <summary>
/// Loads and saves the installed-package state used by <see cref="CbsApplicability"/>.
/// <para>加载并保存 <see cref="CbsApplicability"/> 使用的已安装包状态。</para>
/// </summary>
public sealed class CbsPackageStateStore
{
    private const int Version = 1;
    private static readonly byte[] Magic = [0x43, 0x42, 0x53, 0x53];

    /// <summary>Loads installed packages, returning an empty map when the state file does not exist. <para>加载已安装包；状态文件不存在时返回空映射。</para></summary>
    /// <param name="path">The state file path. <para>状态文件路径。</para></param>
    /// <returns>Packages keyed by identity name. <para>按标识名称索引的包。</para></returns>
    /// <exception cref="ArgumentException">The path is empty. <para>路径为空。</para></exception>
    public static IReadOnlyDictionary<string, CbsInstalledPackage> Load(string path)
    {
        ArgumentException.ThrowIfNullOrWhiteSpace(path);
        var full = Path.GetFullPath(path);
        var result = new Dictionary<string, CbsInstalledPackage>(StringComparer.OrdinalIgnoreCase);
        if (!File.Exists(full))
        {
            return result;
        }

        using var stream = new FileStream(full, FileMode.Open, FileAccess.Read, FileShare.Read);
        if (!CbsBinaryIo.ReadExactly(stream, Magic.Length).SequenceEqual(Magic) || CbsBinaryIo.ReadInt32(stream) != Version)
        {
            throw new InvalidDataException("The CBS package state file has an unsupported format.");
        }

        var count = CbsBinaryIo.ReadInt32(stream);
        if (count is < 0 or > 100000)
        {
            throw new InvalidDataException("The CBS package state file has an invalid package count.");
        }

        for (var i = 0; i < count; i++)
        {
            var name = CbsBinaryIo.ReadString(stream) ?? throw new InvalidDataException("A CBS package state name is invalid.");
            var version = CbsBinaryIo.ReadString(stream);
            var architecture = CbsBinaryIo.ReadString(stream);
            var language = CbsBinaryIo.ReadString(stream);
            result[name] = new CbsInstalledPackage(name, version, architecture, language);
        }

        return result;
    }

    /// <summary>Saves installed packages with an atomic same-directory replacement. <para>以同目录原子替换方式保存已安装包状态。</para></summary>
    /// <param name="path">The state file path. <para>状态文件路径。</para></param>
    /// <param name="packages">The packages to save. <para>要保存的包。</para></param>
    /// <exception cref="ArgumentNullException">The packages are <see langword="null"/>. <para>包集合为 <see langword="null"/>。</para></exception>
    public static void Save(string path, IEnumerable<CbsInstalledPackage> packages)
    {
        ArgumentException.ThrowIfNullOrWhiteSpace(path);
        ArgumentNullException.ThrowIfNull(packages);
        var full = Path.GetFullPath(path);
        var directory = Path.GetDirectoryName(full)!;
        Directory.CreateDirectory(directory);
        var temporary = full + ".cbs-tmp-" + Guid.NewGuid().ToString("N");
        try
        {
            using (var stream = new FileStream(temporary, FileMode.CreateNew, FileAccess.Write, FileShare.None))
            {
                stream.Write(Magic);
                CbsBinaryIo.WriteInt32(stream, Version);
                var items = packages.ToArray();
                if (items.Length > 100000)
                {
                    throw new InvalidDataException("Too many CBS packages to save.");
                }

                CbsBinaryIo.WriteInt32(stream, items.Length);
                foreach (var item in items)
                {
                    CbsBinaryIo.WriteString(stream, item.Name);
                    CbsBinaryIo.WriteString(stream, item.Version);
                    CbsBinaryIo.WriteString(stream, item.Architecture);
                    CbsBinaryIo.WriteString(stream, item.Language);
                }

                stream.Flush(flushToDisk: true);
            }

            AtomicPublish.Publish(temporary, full);
        }
        finally
        {
            File.Delete(temporary);
        }
    }
}

/// <summary>
/// Reports the pure-managed verification boundary for CBS payloads.
/// <para>报告 CBS 负载的纯托管校验边界。</para>
/// </summary>
/// <remarks>
/// Bounded SignedData structure parsing and declared digest matching are available through <see cref="CbsCatalogParser"/>
/// and <see cref="CbsCatalogVerifier"/>. Authenticode trust and strong-name verification cannot be implemented without
/// native crypto or Windows trust APIs, so this type fails loudly instead of silently claiming verification.
/// <para><see cref="CbsCatalogParser"/> 与 <see cref="CbsCatalogVerifier"/> 提供有界 SignedData 结构解析与声明摘要匹配。
/// Authenticode 信任与强名称校验无法在不使用原生加密或 Windows 信任 API 的情况下完成，因此本类型显式失败，不静默声称已校验。</para>
/// </remarks>
public static class CbsSourceVerification
{
    /// <summary>Fails loudly because signature and trust verification is outside the managed boundary. <para>因为签名与信任校验超出纯托管边界而显式失败。</para></summary>
    /// <param name="catalogPath">The catalogue path, used only in the diagnostic. <para>目录路径，仅用于诊断。</para></param>
    /// <param name="payload">The payload stream, which is not read. <para>负载流，不会被读取。</para></param>
    /// <exception cref="NotSupportedException">Always thrown. <para>总是抛出。</para></exception>
    public static void VerifyCatalog(string catalogPath, Stream payload)
    {
        ArgumentException.ThrowIfNullOrWhiteSpace(catalogPath);
        ArgumentNullException.ThrowIfNull(payload);
        throw new NotSupportedException(
            "CBS catalogue signature verification is not supported by the pure managed implementation: " +
            catalogPath + ". Parse structure and declared digests with CbsCatalogParser and CbsCatalogVerifier; " +
            "Authenticode trust and strong-name validation require platform crypto or Windows trust APIs, which " +
            "this library must not call.");
    }

    /// <summary>Lists the CBS capabilities that are supported and explicitly unsupported. <para>列出受支持与明确不支持的 CBS 能力。</para></summary>
    /// <returns>English boundary descriptions. <para>英文边界描述。</para></returns>
    public static IReadOnlyList<string> DescribeBoundaries() =>
    [
        "Supported: bounded manifest parsing with DTD disabled, identity/version/language/architecture comparison, dependency-first planning with state filtering, installed-package state persistence.",
        "Supported: bounded .cat SignedData structure parsing, SHA-256 digest table/messageDigest matching and manifest correspondence checks.",
        "Supported: journaled file, registry value and service configuration edits with reverse-order rollback and recovery.",
        "Unsupported: Authenticode signature verification, strong-name verification, certificate trust chains, real Microsoft catalog digest table layouts beyond the bounded subset and full CBS registry database semantics.",
        "Unsupported: calls to CBS services, DISM, Windows APIs, P/Invoke and external tools.",
    ];
}