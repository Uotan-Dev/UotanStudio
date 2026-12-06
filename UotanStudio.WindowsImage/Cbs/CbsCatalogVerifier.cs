using UotanStudio.Hash.Digests;

namespace UotanStudio.WindowsImage.Cbs;

/// <summary>Reports whether catalogue digest entries match a CBS manifest. <para>报告目录摘要条目是否与 CBS 清单匹配。</para></summary>
public sealed record CbsCatalogManifestReport
{
    /// <summary>Gets a value indicating whether every manifest file and catalogue entry matched. <para>获取每个清单文件与目录条目是否全部匹配。</para></summary>
    public required bool IsMatch { get; init; }
    /// <summary>Gets manifest files with no catalogue digest entry. <para>获取没有目录摘要条目的清单文件。</para></summary>
    public required IReadOnlyList<string> MissingCatalogEntries { get; init; }
    /// <summary>Gets catalogue entries not represented by the manifest. <para>获取清单未表示的目录条目。</para></summary>
    public required IReadOnlyList<string> UnmatchedCatalogEntries { get; init; }
}

/// <summary>Reports file digest comparison results for one CBS catalogue. <para>报告一个 CBS 目录的文件摘要比较结果。</para></summary>
public sealed record CbsCatalogFileReport
{
    /// <summary>Gets a value indicating whether every declared digest matched. <para>获取每个声明摘要是否全部匹配。</para></summary>
    public required bool IsMatch { get; init; }
    /// <summary>Gets the payload names whose computed digest did not match. <para>获取计算摘要不匹配的负载名称。</para></summary>
    public required IReadOnlyList<string> Mismatches { get; init; }
    /// <summary>Gets the declared payload names that were not found. <para>获取未找到的声明负载名称。</para></summary>
    public required IReadOnlyList<string> MissingFiles { get; init; }
}

/// <summary>
/// Verifies bounded catalogue structure, declared digests and manifest correspondence without validating signatures.
/// <para>校验有界目录结构、声明摘要与清单对应关系，但不验证签名。</para>
/// </summary>
/// <remarks>
/// A successful digest comparison proves only byte equality for the supported digest table subset. It never proves
/// signer identity, certificate trust or Authenticode validity; <see cref="VerifySignature"/> fails loudly for those.
/// <para>摘要比较成功只能证明受支持摘要表子集内的字节一致性，不能证明签名者身份、证书信任或 Authenticode 有效性；
/// <see cref="VerifySignature"/> 对这些能力显式失败。</para>
/// </remarks>
public static class CbsCatalogVerifier
{
    private const long MaximumPayloadBytes = 512L * 1024 * 1024;

    /// <summary>Checks the signed messageDigest against the encapsulated digest table. <para>检查已签名 messageDigest 是否与封装摘要表一致。</para></summary>
    /// <param name="catalog">The parsed catalogue. <para>已解析的目录。</para></param>
    /// <exception cref="ArgumentNullException">The catalogue is <see langword="null"/>. <para>目录为 <see langword="null"/>。</para></exception>
    /// <exception cref="InvalidDataException">The catalogue is incomplete or the digest was altered. <para>目录不完整或摘要被篡改。</para></exception>
    /// <exception cref="NotSupportedException">The catalogue uses an unsupported digest algorithm. <para>目录使用了不受支持的摘要算法。</para></exception>
    public static void ValidateCatalogIntegrity(CbsCatalog catalog)
    {
        ArgumentNullException.ThrowIfNull(catalog);
        if (catalog.EncapsulatedContent is null || catalog.MessageDigest is null)
        {
            throw new InvalidDataException("The CBS catalogue has no encapsulated digest table or signed messageDigest.");
        }

        if (!string.Equals(catalog.MessageDigestAlgorithmOid, CbsCatalogParser.Sha256Oid, StringComparison.Ordinal))
        {
            throw new NotSupportedException("Only SHA-256 catalogue message digests are supported in pure managed code.");
        }

        var actual = Sha256.ComputeHash(catalog.EncapsulatedContent);
        if (!actual.AsSpan().SequenceEqual(catalog.MessageDigest))
        {
            throw new InvalidDataException("The CBS catalogue digest table was altered after parsing.");
        }

        foreach (var entry in catalog.DigestEntries)
        {
            if (!string.Equals(entry.DigestAlgorithmOid, CbsCatalogParser.Sha256Oid, StringComparison.Ordinal) || entry.Digest.Length != Sha256.HashSizeInBytes)
            {
                throw new NotSupportedException("Only SHA-256 catalogue file digests are supported in pure managed code.");
            }
        }
    }

    /// <summary>Compares catalogue digest entry names with the files declared by one manifest. <para>比较目录摘要条目名称与一个清单声明的文件。</para></summary>
    /// <param name="catalog">The parsed catalogue. <para>已解析的目录。</para></param>
    /// <param name="manifest">The parsed manifest. <para>已解析的清单。</para></param>
    /// <returns>A report listing both directions of unmatched names. <para>列出双向未匹配名称的报告。</para></returns>
    /// <exception cref="ArgumentNullException">An argument is <see langword="null"/>. <para>参数为 <see langword="null"/>。</para></exception>
    public static CbsCatalogManifestReport VerifyManifest(CbsCatalog catalog, CbsManifest manifest)
    {
        ArgumentNullException.ThrowIfNull(catalog);
        ArgumentNullException.ThrowIfNull(manifest);
        ValidateCatalogIntegrity(catalog);

        var manifestNames = new HashSet<string>(StringComparer.Ordinal);
        var primaryNames = new List<string>();
        foreach (var file in manifest.Files)
        {
            var primary = NormalizeName(file.SourceName ?? file.Name);
            manifestNames.Add(primary);
            primaryNames.Add(primary);
            if (file.DestinationPath is { Length: > 0 } destination)
            {
                manifestNames.Add(NormalizeName(destination.TrimEnd('/', '\\') + "/" + file.Name));
            }
        }

        var catalogNames = new HashSet<string>(StringComparer.Ordinal);
        var missing = new List<string>();
        var unmatched = new List<string>();
        foreach (var entry in catalog.DigestEntries)
        {
            var name = NormalizeName(entry.Name);
            if (!catalogNames.Add(name))
            {
                unmatched.Add(entry.Name);
            }

            if (!manifestNames.Contains(name))
            {
                unmatched.Add(entry.Name);
            }
        }

        foreach (var name in primaryNames)
        {
            if (!catalogNames.Contains(name))
            {
                missing.Add(name);
            }
        }

        return new CbsCatalogManifestReport
        {
            IsMatch = missing.Count == 0 && unmatched.Count == 0,
            MissingCatalogEntries = missing,
            UnmatchedCatalogEntries = unmatched,
        };
    }

    /// <summary>Compares catalogue digests with in-memory payload bytes. <para>用内存负载字节比较目录摘要。</para></summary>
    /// <param name="catalog">The parsed catalogue. <para>已解析的目录。</para></param>
    /// <param name="fileDigests">Payload bytes keyed by file name. <para>按文件名索引的负载字节。</para></param>
    /// <returns>The digest comparison report. <para>摘要比较报告。</para></returns>
    /// <exception cref="ArgumentNullException">An argument is <see langword="null"/>. <para>参数为 <see langword="null"/>。</para></exception>
    public static CbsCatalogFileReport VerifyFiles(CbsCatalog catalog, IReadOnlyDictionary<string, byte[]> fileDigests)
    {
        ArgumentNullException.ThrowIfNull(catalog);
        ArgumentNullException.ThrowIfNull(fileDigests);
        ValidateCatalogIntegrity(catalog);

        var supplied = new Dictionary<string, byte[]>(StringComparer.Ordinal);
        foreach (var pair in fileDigests)
        {
            supplied[NormalizeName(pair.Key)] = pair.Value;
        }

        return Compare(catalog, name => supplied.TryGetValue(name, out var bytes) ? Sha256.ComputeHash(bytes) : null);
    }

    /// <summary>Compares catalogue digests with payload files under one bounded root. <para>用有界根目录下的负载文件比较目录摘要。</para></summary>
    /// <param name="catalog">The parsed catalogue. <para>已解析的目录。</para></param>
    /// <param name="payloadRoot">The root containing all declared payload files. <para>包含全部声明负载文件的根目录。</para></param>
    /// <param name="cancellationToken">A token that cancels file reads. <para>取消文件读取的令牌。</para></param>
    /// <returns>A task yielding the digest comparison report. <para>产出摘要比较报告的任务。</para></returns>
    /// <exception cref="ArgumentNullException">The catalogue is <see langword="null"/>. <para>目录为 <see langword="null"/>。</para></exception>
    /// <exception cref="ArgumentException">The payload root is empty. <para>负载根目录为空。</para></exception>
    /// <exception cref="InvalidDataException">A declared path escapes the payload root. <para>声明路径越出负载根目录。</para></exception>
    public static async Task<CbsCatalogFileReport> VerifyFilesAsync(CbsCatalog catalog, string payloadRoot, CancellationToken cancellationToken = default)
    {
        ArgumentNullException.ThrowIfNull(catalog);
        ArgumentException.ThrowIfNullOrWhiteSpace(payloadRoot);
        ValidateCatalogIntegrity(catalog);
        var root = Path.GetFullPath(payloadRoot);

        var mismatches = new List<string>();
        var missing = new List<string>();
        foreach (var entry in catalog.DigestEntries)
        {
            cancellationToken.ThrowIfCancellationRequested();
            var relative = NormalizeName(entry.Name).Replace('/', Path.DirectorySeparatorChar);
            var full = Path.GetFullPath(relative, root);
            ValidateInside(root, full);
            if (!File.Exists(full))
            {
                missing.Add(entry.Name);
                continue;
            }

            var info = new FileInfo(full);
            if (info.Length > MaximumPayloadBytes || info.Length == 0)
            {
                mismatches.Add(entry.Name);
                continue;
            }

            await using var stream = new FileStream(full, FileMode.Open, FileAccess.Read, FileShare.Read, 81920, FileOptions.Asynchronous | FileOptions.SequentialScan);
            var digest = await Sha256.ComputeHashAsync(stream, cancellationToken).ConfigureAwait(false);
            if (!digest.AsSpan().SequenceEqual(entry.Digest))
            {
                mismatches.Add(entry.Name);
            }
        }

        return new CbsCatalogFileReport
        {
            IsMatch = mismatches.Count == 0 && missing.Count == 0,
            Mismatches = mismatches,
            MissingFiles = missing,
        };
    }

    /// <summary>Fails loudly because signature and trust-chain validation is outside the managed boundary. <para>因为签名与信任链校验超出纯托管边界而显式失败。</para></summary>
    /// <param name="catalog">The parsed catalogue, used only in the diagnostic. <para>已解析目录，仅用于诊断。</para></param>
    /// <exception cref="ArgumentNullException">The catalogue is <see langword="null"/>. <para>目录为 <see langword="null"/>。</para></exception>
    /// <exception cref="NotSupportedException">Always thrown. <para>总是抛出。</para></exception>
    public static void VerifySignature(CbsCatalog catalog)
    {
        ArgumentNullException.ThrowIfNull(catalog);
        throw new NotSupportedException(
            "Authenticode and strong-name signature verification for CBS catalogues requires platform trust APIs " +
            "and is not available in the pure managed boundary. Signer count: " + catalog.SignerInfoCount.ToString() +
            "; certificate count: " + catalog.CertificateCount.ToString() + ".");
    }

    private static CbsCatalogFileReport Compare(CbsCatalog catalog, Func<string, byte[]?> digestFactory)
    {
        var mismatches = new List<string>();
        var missing = new List<string>();
        var seen = new HashSet<string>(StringComparer.Ordinal);
        foreach (var entry in catalog.DigestEntries)
        {
            var name = NormalizeName(entry.Name);
            if (!seen.Add(name))
            {
                mismatches.Add(entry.Name);
                continue;
            }

            var digest = digestFactory(name);
            if (digest is null)
            {
                missing.Add(entry.Name);
            }
            else if (!digest.AsSpan().SequenceEqual(entry.Digest))
            {
                mismatches.Add(entry.Name);
            }
        }

        return new CbsCatalogFileReport
        {
            IsMatch = mismatches.Count == 0 && missing.Count == 0,
            Mismatches = mismatches,
            MissingFiles = missing,
        };
    }

    private static string NormalizeName(string name)
    {
        ArgumentException.ThrowIfNullOrWhiteSpace(name);
        var value = name.Replace('\\', '/');
        while (value.StartsWith("./", StringComparison.Ordinal))
        {
            value = value[2..];
        }

        return value.TrimStart('/').ToLowerInvariant();
    }

    private static void ValidateInside(string root, string full)
    {
        var prefix = Path.TrimEndingDirectorySeparator(root) + Path.DirectorySeparatorChar;
        var comparison = OperatingSystem.IsWindows() ? StringComparison.OrdinalIgnoreCase : StringComparison.Ordinal;
        if (!full.StartsWith(prefix, comparison))
        {
            throw new InvalidDataException("A CBS catalogue payload path escapes its root.");
        }
    }
}