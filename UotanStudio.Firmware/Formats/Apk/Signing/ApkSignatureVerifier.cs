using System.Buffers;
using System.IO.Compression;
using System.Security.Cryptography;
using System.Security.Cryptography.Pkcs;
using System.Security.Cryptography.X509Certificates;

using UotanStudio.Compress.Formats.Zip;
using UotanStudio.Core.IO;
using UotanStudio.Hash.Digests;

namespace UotanStudio.Firmware.Formats.Apk.Signing;

/// <summary>
/// Status of one APK signature scheme after verification.
/// <para>验签后单个 APK 签名方案的状态。</para></summary>
public enum ApkSchemeStatus
{
    /// <summary>No artifacts of the scheme exist in the file. <para>文件中不存在该方案的工件。</para></summary>
    NotPresent,

    /// <summary>The scheme verified successfully. <para>该方案验签通过。</para></summary>
    Valid,

    /// <summary>The scheme exists but failed verification; the reason is in the problem list.
    /// <para>方案存在但验签失败；原因见问题列表。</para></summary>
    Invalid,

    /// <summary>The scheme exists but this implementation cannot verify it (for example DSA keys).
    /// <para>方案存在但本实现无法验签（例如 DSA 密钥）。</para></summary>
    Unsupported
}

/// <summary>
/// The per-scheme verification result for one APK file.
/// <para>单个 APK 文件的逐方案验签结果。</para></summary>
public sealed class ApkSignatureVerification
{
    /// <summary>v1 (JAR) scheme status. <para>v1（JAR）方案状态。</para></summary>
    public ApkSchemeStatus V1 { get; init; }

    /// <summary>v2 scheme status. <para>v2 方案状态。</para></summary>
    public ApkSchemeStatus V2 { get; init; }

    /// <summary>v3 scheme status. <para>v3 方案状态。</para></summary>
    public ApkSchemeStatus V3 { get; init; }

    /// <summary>Signature certificate subjects (leaf, RFC 2253 format) of the schemes that verified.
    /// <para>验签通过方案的签名证书主题（叶子，RFC 2253 格式）。</para></summary>
    public IReadOnlyList<string> SignerSubjects { get; init; } = [];

    /// <summary>Human-readable problems per failed scheme; empty when everything verified.
    /// <para>失败方案的可读问题；全部通过时为空。</para></summary>
    public IReadOnlyList<string> Problems { get; init; } = [];

    /// <summary>The v3 signer's declared minimum SDK, when present. <para>v3 签名者声明的最低 SDK（存在时）。</para></summary>
    public int? V3MinSdk { get; init; }

    /// <summary>The v3 signer's declared maximum SDK, when present. <para>v3 签名者声明的最高 SDK（存在时）。</para></summary>
    public int? V3MaxSdk { get; init; }

    /// <summary>Whether the v3 block carries the anti-stripping protection attribute.
    /// <para>v3 分块是否携带防剥离保护属性。</para></summary>
    public bool V3HasProtectionAttribute { get; init; }
}

/// <summary>
/// Verifies the v1 (JAR), v2 and v3 APK signature schemes of a file: recomputes digests, validates
/// the recorded signatures against the signer certificates and reports one status per scheme.
/// <para>校验文件的 v1（JAR）、v2 与 v3 APK 签名方案：重算摘要、对照签名者证书验证已记录的签名，
/// 并按方案报告状态。</para></summary>
/// <remarks>
/// v1 verification recomputes the SHA-256 digest of every entry listed in <c>META-INF/MANIFEST.MF</c>
/// and checks the detached CMS over the <c>.SF</c> file. v2/v3 verification recomputes the chunked
/// content digest with the same pipeline the signer uses and validates the recorded signature with
/// the embedded certificate. DSA-based signatures and ZIP64 containers are reported as
/// <see cref="ApkSchemeStatus.Unsupported"/> rather than failing.
/// <para>v1 验签重算 <c>META-INF/MANIFEST.MF</c> 所列每个条目的 SHA-256 摘要并校验对 <c>.SF</c> 的分离式 CMS。
/// v2/v3 验签用与签名器相同的分块摘要管线重算内容摘要，并用内嵌证书验证已记录签名。DSA 签名与 ZIP64
/// 容器按 <see cref="ApkSchemeStatus.Unsupported"/> 报告而不视为失败。</para>
/// </remarks>
public static class ApkSignatureVerifier
{
    /// <summary>Verifies the signature schemes of an APK file.
    /// <para>校验 APK 文件的签名方案。</para></summary>
    /// <param name="path">Existing APK path; the file is only read. <para>已存在的 APK 路径；文件只读。</para></param>
    /// <param name="cancellationToken">Cancels between entry hashing passes.
    /// <para>在逐条目哈希之间取消。</para></param>
    /// <returns>The per-scheme result. <para>逐方案结果。</para></returns>
    /// <exception cref="ArgumentNullException"><paramref name="path"/> is null or white space.
    /// <para><paramref name="path"/> 为 null 或空白。</para></exception>
    /// <exception cref="FileNotFoundException">The file does not exist. <para>文件不存在。</para></exception>
    /// <exception cref="InvalidDataException">The file is not a readable ZIP container or is ZIP64.
    /// <para>文件不是可读的 ZIP 容器，或为 ZIP64。</para></exception>
    /// <exception cref="OperationCanceledException"><paramref name="cancellationToken"/> was cancelled.
    /// <para><paramref name="cancellationToken"/> 被取消。</para></exception>
    public static ApkSignatureVerification Verify(string path, CancellationToken cancellationToken = default)
    {
        ArgumentException.ThrowIfNullOrWhiteSpace(path);
        if (!File.Exists(path)) throw new FileNotFoundException($"APK file not found: {path}", path);
        using var stream = new FileStream(path, FileMode.Open, FileAccess.Read, FileShare.Read, 64 * 1024, FileOptions.SequentialScan);
        return Verify(stream, cancellationToken);
    }

    /// <summary>Verifies the signature schemes of an APK stream.
    /// <para>校验 APK 流的签名方案。</para></summary>
    /// <param name="stream">Readable, seekable APK stream; it is repositioned but not closed.
    /// <para>可读、可定位的 APK 流；只重定位、不关闭。</para></param>
    /// <param name="cancellationToken">Cancels between entry hashing passes.
    /// <para>在逐条目哈希之间取消。</para></param>
    /// <returns>The per-scheme result. <para>逐方案结果。</para></returns>
    public static ApkSignatureVerification Verify(Stream stream, CancellationToken cancellationToken = default)
    {
        ArgumentNullException.ThrowIfNull(stream);
        cancellationToken.ThrowIfCancellationRequested();
        var problems = new List<string>();
        var subjects = new List<string>();

        var (v2, v3, v3MinSdk, v3MaxSdk, v3Protected) = VerifyBlockSchemes(stream, problems, subjects, cancellationToken);
        var v1 = VerifyV1Scheme(stream, problems, subjects, cancellationToken);
        return new ApkSignatureVerification
        {
            V1 = v1,
            V2 = v2,
            V3 = v3,
            V3MinSdk = v3MinSdk,
            V3MaxSdk = v3MaxSdk,
            V3HasProtectionAttribute = v3Protected,
            SignerSubjects = subjects,
            Problems = problems
        };
    }

    /// <summary>Verifies an APK directly, or verifies every inner APK of an XAPK/APKS container and aggregates the per-scheme results.
    /// <para>直接校验 APK，或校验 XAPK/APKS 容器的每个内层 APK 并聚合逐方案结果。</para></summary>
    /// <param name="path">Existing APK, XAPK or APKS path; the file is only read.
    /// <para>已存在的 APK、XAPK 或 APKS 路径；文件只读。</para></param>
    /// <param name="cancellationToken">Cancels archive scanning, inner extraction and entry hashing.
    /// <para>取消归档扫描、内层提取与条目哈希。</para></param>
    /// <returns>The per-scheme result. For containers, each scheme is Invalid when any inner APK is Invalid, otherwise Unsupported when any is Unsupported, otherwise Valid when any is Valid, otherwise NotPresent; inner problems are prefixed with the inner entry name.
    /// <para>逐方案结果。容器中任一内层 APK 为 Invalid 时该方案为 Invalid，否则任一为 Unsupported 时为 Unsupported，否则任一为 Valid 时为 Valid，否则为 NotPresent；内层问题带内层条目前缀。</para></returns>
    /// <exception cref="ArgumentNullException"><paramref name="path"/> is null or white space.
    /// <para><paramref name="path"/> 为 null 或空白。</para></exception>
    /// <exception cref="FileNotFoundException">The file does not exist. <para>文件不存在。</para></exception>
    /// <exception cref="InvalidDataException">The file is not a readable ZIP container or exceeds an archive or entry bound.
    /// <para>文件不是可读的 ZIP 容器，或超出归档或条目上限。</para></exception>
    /// <exception cref="OperationCanceledException"><paramref name="cancellationToken"/> was cancelled.
    /// <para><paramref name="cancellationToken"/> 被取消。</para></exception>
    public static ApkSignatureVerification VerifyPackage(string path, CancellationToken cancellationToken = default)
    {
        ArgumentException.ThrowIfNullOrWhiteSpace(path);
        if (!File.Exists(path))
        {
            throw new FileNotFoundException($"Android package not found: {path}", path);
        }
        cancellationToken.ThrowIfCancellationRequested();
        var kind = AndroidPackageParser.DetectKind(path);
        if (kind is not (AndroidPackageKind.Xapk or AndroidPackageKind.Apks))
        {
            return Verify(path, cancellationToken);
        }
        if (new FileInfo(path).Length > AndroidPackageLimits.MaximumArchiveBytes)
        {
            throw new InvalidDataException($"Android package exceeds the {AndroidPackageLimits.MaximumArchiveBytes}-byte archive limit: {path}.");
        }

        var results = new List<(string EntryName, ApkSignatureVerification Result)>();
        using (var archive = ZipContainer.OpenRead(path, AndroidPackageLimits.ReadOptions))
        {
            foreach (var entry in archive.Entries)
            {
                if (!AndroidPackageEntries.IsApk(entry))
                {
                    continue;
                }
                cancellationToken.ThrowIfCancellationRequested();
                var tempPath = TempFileHelper.CreateScratchPath("uotan-apk-verify", ".apk");
                try
                {
                    AndroidPackageEntries.ExtractToFile(entry, tempPath, cancellationToken);
                    ApkSignatureVerification verification;
                    try
                    {
                        verification = Verify(tempPath, cancellationToken);
                    }
                    catch (Exception ex) when (ex is InvalidDataException or IOException or UnauthorizedAccessException or ArgumentException or NotSupportedException or OverflowException)
                    {
                        verification = new ApkSignatureVerification
                        {
                            V1 = ApkSchemeStatus.Invalid,
                            V2 = ApkSchemeStatus.Invalid,
                            V3 = ApkSchemeStatus.Invalid,
                            Problems = [$"signature verification failed: {ex.Message}"]
                        };
                    }
                    results.Add((entry.FullName, verification));
                }
                finally
                {
                    TempFileHelper.SafeDelete(tempPath);
                }
            }
        }
        return AggregateContainerVerification(results);
    }

    private static ApkSignatureVerification AggregateContainerVerification(IReadOnlyList<(string EntryName, ApkSignatureVerification Result)> results)
    {
        var problems = new List<string>();
        var subjects = new List<string>();
        var seenSubjects = new HashSet<string>(StringComparer.Ordinal);
        int? v3MinSdk = null;
        int? v3MaxSdk = null;
        var anyV3 = false;
        var allV3Protected = true;
        var v1Statuses = new List<ApkSchemeStatus>(results.Count);
        var v2Statuses = new List<ApkSchemeStatus>(results.Count);
        var v3Statuses = new List<ApkSchemeStatus>(results.Count);
        foreach (var (entryName, result) in results)
        {
            v1Statuses.Add(result.V1);
            v2Statuses.Add(result.V2);
            v3Statuses.Add(result.V3);
            foreach (var problem in result.Problems)
            {
                problems.Add($"{entryName}: {problem}");
            }
            foreach (var subject in result.SignerSubjects)
            {
                if (seenSubjects.Add(subject))
                {
                    subjects.Add(subject);
                }
            }
            if (result.V3 != ApkSchemeStatus.NotPresent)
            {
                anyV3 = true;
                allV3Protected &= result.V3HasProtectionAttribute;
                if (result.V3MinSdk is { } min)
                {
                    v3MinSdk = v3MinSdk is { } currentMin ? Math.Min(currentMin, min) : min;
                }
                if (result.V3MaxSdk is { } max)
                {
                    v3MaxSdk = v3MaxSdk is { } currentMax ? Math.Max(currentMax, max) : max;
                }
            }
        }
        return new ApkSignatureVerification
        {
            V1 = AggregateScheme(v1Statuses),
            V2 = AggregateScheme(v2Statuses),
            V3 = AggregateScheme(v3Statuses),
            SignerSubjects = subjects,
            Problems = problems,
            V3MinSdk = v3MinSdk,
            V3MaxSdk = v3MaxSdk,
            V3HasProtectionAttribute = anyV3 && allV3Protected
        };
    }

    private static ApkSchemeStatus AggregateScheme(IReadOnlyList<ApkSchemeStatus> statuses)
    {
        var anyValid = false;
        var anyUnsupported = false;
        var anyInvalid = false;
        foreach (var status in statuses)
        {
            if (status == ApkSchemeStatus.Invalid)
            {
                anyInvalid = true;
            }
            else if (status == ApkSchemeStatus.Unsupported)
            {
                anyUnsupported = true;
            }
            else if (status == ApkSchemeStatus.Valid)
            {
                anyValid = true;
            }
        }
        if (anyInvalid)
        {
            return ApkSchemeStatus.Invalid;
        }
        if (anyUnsupported)
        {
            return ApkSchemeStatus.Unsupported;
        }
        return anyValid ? ApkSchemeStatus.Valid : ApkSchemeStatus.NotPresent;
    }

    /// <summary>Verifies the v2 and v3 signing-block schemes and appends per-scheme problems.
    /// <para>校验 v2/v3 签名块方案并按方案追加问题。</para></summary>
    private static (ApkSchemeStatus V2, ApkSchemeStatus V3, int? V3MinSdk, int? V3MaxSdk, bool V3Protected) VerifyBlockSchemes(
        Stream stream, List<string> problems, List<string> subjects, CancellationToken cancellationToken)
    {
        ApkZipSections sections;
        try
        {
            sections = ApkZipSections.Locate(stream);
        }
        catch (InvalidDataException ex)
        {
            problems.Add($"zip layout: {ex.Message}");
            return (ApkSchemeStatus.NotPresent, ApkSchemeStatus.NotPresent, null, null, false);
        }

        (long Offset, byte[] Contents)? block;
        try
        {
            block = ApkSigningBlock.Find(stream, sections);
        }
        catch (InvalidDataException ex)
        {
            problems.Add($"signing block: {ex.Message}");
            return (ApkSchemeStatus.NotPresent, ApkSchemeStatus.NotPresent, null, null, false);
        }
        if (block is null)
        {
            return (ApkSchemeStatus.NotPresent, ApkSchemeStatus.NotPresent, null, null, false);
        }

        var pairs = ApkSigningBlock.ParsePairs(block.Value.Contents);
        var v2Value = pairs.FirstOrDefault(p => p.Id == ApkSignatureConstants.V2BlockId).Value;
        var v3Value = pairs.FirstOrDefault(p => p.Id == ApkSignatureConstants.V3BlockId).Value;
        var eocd = new byte[sections.EocdSize];
        stream.Seek(sections.EocdOffset, SeekOrigin.Begin);
        stream.ReadExactly(eocd);

        List<ApkV2V3SignatureReader.BlockSigner> v3Signers = [];
        if (v3Value is not null)
        {
            try
            {
                v3Signers = ApkV2V3SignatureReader.ParseSigners(v3Value, v3: true);
            }
            catch (InvalidDataException)
            {
                v3Signers = [];
            }
        }
        var firstV3 = v3Signers.FirstOrDefault();

        var v2 = v2Value is not null
            ? VerifyBlockSigners(stream, v2Value, v3: false, sections, block.Value.Offset, eocd, problems, subjects, "v2")
            : ApkSchemeStatus.NotPresent;
        var v3 = v3Value is not null
            ? VerifyBlockSigners(stream, v3Value, v3: true, sections, block.Value.Offset, eocd, problems, subjects, "v3")
            : ApkSchemeStatus.NotPresent;
        cancellationToken.ThrowIfCancellationRequested();
        return (v2, v3, firstV3?.MinSdk, firstV3?.MaxSdk, firstV3?.HasProtectionAttribute ?? false);
    }

    /// <summary>Verifies every signer recorded in one v2/v3 block value.
    /// <para>校验一个 v2/v3 分块值里记录的每个签名者。</para></summary>
    private static ApkSchemeStatus VerifyBlockSigners(
        Stream stream, byte[] blockValue, bool v3, in ApkZipSections sections, long blockOffset, byte[] eocd,
        List<string> problems, List<string> subjects, string scheme)
    {
        List<ApkV2V3SignatureReader.BlockSigner> signers;
        try
        {
            signers = ApkV2V3SignatureReader.ParseSigners(blockValue, v3);
        }
        catch (InvalidDataException ex)
        {
            problems.Add($"{scheme}: malformed signer structure ({ex.Message})");
            return ApkSchemeStatus.Invalid;
        }
        if (signers.Count == 0)
        {
            problems.Add($"{scheme}: no signer entries");
            return ApkSchemeStatus.Invalid;
        }

        var anyValid = false;
        var anyUnsupported = false;
        foreach (var signer in signers)
        {
            var status = VerifyBlockSigner(stream, signer, v3, sections, blockOffset, eocd, problems, subjects, scheme);
            if (status == ApkSchemeStatus.Valid) anyValid = true;
            if (status == ApkSchemeStatus.Unsupported) anyUnsupported = true;
        }
        if (anyValid) return ApkSchemeStatus.Valid;
        return anyUnsupported ? ApkSchemeStatus.Unsupported : ApkSchemeStatus.Invalid;
    }

    /// <summary>Verifies one v2/v3 signer: signature over signed-data, recorded digest against the recomputed content digest and the public-key match.
    /// <para>校验单个 v2/v3 签名者：对签名数据的签名、记录摘要与重算内容摘要的一致性以及公钥匹配。</para></summary>
    private static ApkSchemeStatus VerifyBlockSigner(
        Stream stream, ApkV2V3SignatureReader.BlockSigner signer, bool v3,
        in ApkZipSections sections, long blockOffset, byte[] eocd, List<string> problems, List<string> subjects, string scheme)
    {
        if (signer.Signatures.Count == 0)
        {
            problems.Add($"{scheme}: signer without signatures");
            return ApkSchemeStatus.Invalid;
        }
        X509Certificate2? leaf = null;
        if (signer.Certificates.Count > 0)
        {
            try
            {
                leaf = X509CertificateLoader.LoadCertificate(signer.Certificates[0]);
            }
            catch (CryptographicException)
            {
                problems.Add($"{scheme}: signer certificate cannot be parsed");
                return ApkSchemeStatus.Invalid;
            }
        }
        var verifiedAny = false;
        var unsupported = false;
        foreach (var (algorithmId, signature) in signer.Signatures)
        {
            if (!Enum.IsDefined(typeof(ApkSignatureConstants.SignatureAlgorithm), algorithmId))
            {
                unsupported = true;
                continue;
            }
            var algorithm = (ApkSignatureConstants.SignatureAlgorithm)algorithmId;
            if (algorithm == ApkSignatureConstants.SignatureAlgorithm.DsaSha256 || leaf is null)
            {
                unsupported = true;
                continue;
            }
            if (!VerifyBlockSignature(leaf, algorithm, signer.SignedData, signature))
            {
                problems.Add($"{scheme}: signature does not verify against the signer certificate (algorithm 0x{algorithmId:x4})");
                continue;
            }
            (uint AlgorithmId, byte[] Digest)? expected = null;
            foreach (var digest in signer.Digests)
            {
                if (digest.AlgorithmId == algorithmId)
                {
                    expected = digest;
                    break;
                }
            }
            if (expected is null)
            {
                problems.Add($"{scheme}: no recorded digest for algorithm 0x{algorithmId:x4}");
                continue;
            }
            var computed = ApkContentDigest.ComputeApkDigest(
                stream,
                blockOffset,
                sections.CentralDirectoryOffset,
                blockOffset,
                sections.CentralDirectorySize,
                eocd,
                ApkSignatureConstants.HashNameFor(algorithm));
            if (!computed.AsSpan().SequenceEqual(expected.Value.Digest))
            {
                problems.Add($"{scheme}: recomputed content digest does not match the recorded digest (algorithm 0x{algorithmId:x4})");
                continue;
            }
            if (signer.PublicKey.Length > 0
                && !leaf.PublicKey.ExportSubjectPublicKeyInfo().AsSpan().SequenceEqual(signer.PublicKey))
            {
                problems.Add($"{scheme}: signer certificate public key does not match the recorded public key");
                continue;
            }
            verifiedAny = true;
            subjects.Add(leaf.Subject);
        }
        return verifiedAny ? ApkSchemeStatus.Valid : unsupported ? ApkSchemeStatus.Unsupported : ApkSchemeStatus.Invalid;
    }

    /// <summary>Validates one v2/v3 signature over the signed-data using the certificate's public key.
    /// <para>用证书公钥验证一条对签名数据的 v2/v3 签名。</para></summary>
    private static bool VerifyBlockSignature(X509Certificate2 certificate, ApkSignatureConstants.SignatureAlgorithm algorithm, byte[] signedData, byte[] signature)
    {
        var hashName = new HashAlgorithmName(ApkSignatureConstants.HashNameFor(algorithm));
        try
        {
            return algorithm switch
            {
                ApkSignatureConstants.SignatureAlgorithm.RsaPssSha256
                    or ApkSignatureConstants.SignatureAlgorithm.RsaPssSha512
                    => certificate.GetRSAPublicKey()?.VerifyData(signedData, signature, hashName, RSASignaturePadding.Pss) == true,
                ApkSignatureConstants.SignatureAlgorithm.RsaPkcs1Sha256
                    or ApkSignatureConstants.SignatureAlgorithm.RsaPkcs1Sha512
                    => certificate.GetRSAPublicKey()?.VerifyData(signedData, signature, hashName, RSASignaturePadding.Pkcs1) == true,
                ApkSignatureConstants.SignatureAlgorithm.EcdsaSha256
                    or ApkSignatureConstants.SignatureAlgorithm.EcdsaSha512
                    => certificate.GetECDsaPublicKey()?.VerifyData(signedData, signature, hashName, DSASignatureFormat.Rfc3279DerSequence) == true,
                _ => false
            };
        }
        catch (CryptographicException)
        {
            return false;
        }
    }

    /// <summary>Verifies the v1 (JAR) scheme: entry digests against MANIFEST.MF, section digests against the .SF file and the detached CMS signature.
    /// <para>校验 v1（JAR）方案：逐条目摘要对照 MANIFEST.MF、段摘要对照 .SF，以及分离式 CMS 签名。</para></summary>
    private static ApkSchemeStatus VerifyV1Scheme(Stream stream, List<string> problems, List<string> subjects, CancellationToken cancellationToken)
    {
        byte[]? manifestBytes;
        string? signatureFileEntry;
        string? cmsEntry;
        using (var archive = ZipContainer.OpenRead(stream, leaveOpen: true))
        {
            var manifestEntry = archive.Entries.FirstOrDefault(e => string.Equals(e.FullName, "META-INF/MANIFEST.MF", StringComparison.OrdinalIgnoreCase));
            if (manifestEntry is null)
            {
                return ApkSchemeStatus.NotPresent;
            }
            manifestBytes = ReadV1Entry(manifestEntry, problems);
            if (manifestBytes is null)
            {
                return ApkSchemeStatus.Invalid;
            }
            var signatureFile = archive.Entries.FirstOrDefault(e => ApkEntryStripper.IsV1SignatureEntry(e.FullName)
                && e.FullName.EndsWith(".SF", StringComparison.OrdinalIgnoreCase));
            if (signatureFile is null)
            {
                problems.Add("v1: MANIFEST.MF present without a .SF signature file");
                return ApkSchemeStatus.Invalid;
            }
            signatureFileEntry = signatureFile.FullName;
            var certificateBlock = archive.Entries.FirstOrDefault(e => ApkEntryStripper.IsV1SignatureEntry(e.FullName)
                && Path.GetExtension(e.FullName) is ".RSA" or ".EC" or ".DSA");
            cmsEntry = certificateBlock?.FullName;
        }

        byte[]? sfBytes = null;
        using (var archive = ZipContainer.OpenRead(stream, leaveOpen: true))
        {
            var entry = archive.Entries.First(e => string.Equals(e.FullName, signatureFileEntry, StringComparison.OrdinalIgnoreCase));
            sfBytes = ReadV1Entry(entry, problems);
        }
        if (sfBytes is null)
        {
            return ApkSchemeStatus.Invalid;
        }

        var manifest = ApkV1ManifestFile.Parse(manifestBytes);
        var signatureFileSections = ApkV1ManifestFile.Parse(sfBytes);
        var mainSection = signatureFileSections.FirstOrDefault(s => s.Name is null);
        IReadOnlyDictionary<string, string> mainAttributes = mainSection?.Attributes
            ?? new Dictionary<string, string>(StringComparer.OrdinalIgnoreCase);
        var invalid = false;
        var unsupported = false;

        foreach (var pair in mainAttributes)
        {
            if (!TryGetDigestAlgorithm(pair.Key, "-Digest-Manifest", out var algorithm))
            {
                continue;
            }
            if (!IsSupportedDigest(algorithm))
            {
                unsupported = true;
                problems.Add($"v1: unsupported digest algorithm {algorithm}");
                continue;
            }
            if (!TryDecodeBase64(pair.Value, out var expected))
            {
                invalid = true;
                problems.Add($"v1: invalid base64 in {pair.Key}");
                continue;
            }
            var computed = ComputeDigest(algorithm, manifestBytes);
            if (computed is null || !computed.AsSpan().SequenceEqual(expected))
            {
                invalid = true;
                problems.Add("v1: MANIFEST.MF does not match the .SF whole-file digest");
            }
        }

        var manifestMain = manifest.FirstOrDefault(s => s.Name is null);
        if (manifestMain is not null)
        {
            foreach (var pair in mainAttributes)
            {
                if (!TryGetDigestAlgorithm(pair.Key, "-Digest-Manifest-Main-Attributes", out var algorithm))
                {
                    continue;
                }
                if (!IsSupportedDigest(algorithm))
                {
                    unsupported = true;
                    problems.Add($"v1: unsupported digest algorithm {algorithm}");
                    continue;
                }
                if (!TryDecodeBase64(pair.Value, out var expected))
                {
                    invalid = true;
                    problems.Add($"v1: invalid base64 in {pair.Key}");
                    continue;
                }
                var computed = ComputeDigest(algorithm, manifestMain.RawBytes);
                if (computed is null || !computed.AsSpan().SequenceEqual(expected))
                {
                    invalid = true;
                    problems.Add("v1: MANIFEST.MF main attributes do not match the .SF digest");
                }
            }
        }

        var manifestSections = new Dictionary<string, ApkV1ManifestSection>(StringComparer.Ordinal);
        foreach (var section in manifest)
        {
            if (section.Name is not null && !manifestSections.ContainsKey(section.Name))
            {
                manifestSections.Add(section.Name, section);
            }
        }

        foreach (var section in signatureFileSections)
        {
            if (section.Name is null)
            {
                continue;
            }
            cancellationToken.ThrowIfCancellationRequested();
            if (!manifestSections.TryGetValue(section.Name, out var manifestSection))
            {
                invalid = true;
                problems.Add($"v1: .SF references missing manifest section {section.Name}");
                continue;
            }
            var sawDigest = false;
            foreach (var pair in section.Attributes)
            {
                if (!TryGetDigestAlgorithm(pair.Key, "-Digest", out var algorithm))
                {
                    continue;
                }
                sawDigest = true;
                if (!IsSupportedDigest(algorithm))
                {
                    unsupported = true;
                    problems.Add($"v1: unsupported digest algorithm {algorithm} for section {section.Name}");
                    continue;
                }
                if (!TryDecodeBase64(pair.Value, out var expected))
                {
                    invalid = true;
                    problems.Add($"v1: invalid base64 in {pair.Key} for section {section.Name}");
                    continue;
                }
                var computed = ComputeDigest(algorithm, manifestSection.RawBytes);
                if (computed is null || !computed.AsSpan().SequenceEqual(expected))
                {
                    invalid = true;
                    problems.Add($"v1: manifest section digest mismatch for {section.Name}");
                }
            }
            if (!sawDigest)
            {
                invalid = true;
                problems.Add($"v1: .SF section has no digest for {section.Name}");
            }
        }

        var failedEntries = 0;
        using (var archive = ZipContainer.OpenRead(stream, leaveOpen: true))
        {
            foreach (var zipEntry in archive.Entries)
            {
                cancellationToken.ThrowIfCancellationRequested();
                if (ApkEntryStripper.IsV1SignatureEntry(zipEntry.FullName))
                {
                    continue;
                }
                if (!manifestSections.TryGetValue(zipEntry.FullName, out var section))
                {
                    continue;
                }
                var algorithms = new List<(string Algorithm, byte[] Expected)>();
                var missingDigest = true;
                foreach (var pair in section.Attributes)
                {
                    if (!TryGetDigestAlgorithm(pair.Key, "-Digest", out var algorithm))
                    {
                        continue;
                    }
                    missingDigest = false;
                    if (!IsSupportedDigest(algorithm))
                    {
                        unsupported = true;
                        problems.Add($"v1: unsupported digest algorithm {algorithm} for entry {zipEntry.FullName}");
                        continue;
                    }
                    if (!TryDecodeBase64(pair.Value, out var expected))
                    {
                        failedEntries++;
                        problems.Add($"v1: invalid base64 digest for entry {zipEntry.FullName}");
                        continue;
                    }
                    algorithms.Add((algorithm, expected));
                }
                if (missingDigest)
                {
                    failedEntries++;
                    problems.Add($"v1: entry digest mismatch for {zipEntry.FullName}");
                    continue;
                }
                if (algorithms.Count == 0)
                {
                    continue;
                }
                var entryFailed = false;
                try
                {
                    using var input = zipEntry.Open();
                    var buffer = ArrayPool<byte>.Shared.Rent(81920);
                    var accumulators = new List<(DigestAccumulator Accumulator, byte[] Expected)>(algorithms.Count);
                    try
                    {
                        foreach (var (algorithm, expected) in algorithms)
                        {
                            var accumulator = CreateAccumulator(algorithm);
                            if (accumulator is not null)
                            {
                                accumulators.Add((accumulator, expected));
                            }
                        }
                        int read;
                        while ((read = input.Read(buffer, 0, buffer.Length)) > 0)
                        {
                            cancellationToken.ThrowIfCancellationRequested();
                            var span = buffer.AsSpan(0, read);
                            foreach (var (accumulator, _) in accumulators)
                            {
                                accumulator.Append(span);
                            }
                        }
                        foreach (var (accumulator, expected) in accumulators)
                        {
                            var computed = accumulator.GetHashAndReset();
                            if (!computed.AsSpan().SequenceEqual(expected))
                            {
                                entryFailed = true;
                                problems.Add($"v1: entry digest mismatch for {zipEntry.FullName}");
                            }
                        }
                    }
                    finally
                    {
                        foreach (var (accumulator, _) in accumulators)
                        {
                            accumulator.Dispose();
                        }
                        ArrayPool<byte>.Shared.Return(buffer);
                    }
                }
                catch (InvalidDataException ex)
                {
                    failedEntries++;
                    problems.Add($"v1: entry data cannot be read for {zipEntry.FullName} ({ex.Message})");
                    continue;
                }
                if (entryFailed)
                {
                    failedEntries++;
                }
            }
        }

        if (cmsEntry is null)
        {
            problems.Add("v1: no CMS signature block (.RSA/.EC/.DSA) found for the .SF file");
            return ApkSchemeStatus.Invalid;
        }
        if (!VerifyV1Cms(stream, cmsEntry, sfBytes, subjects, problems))
        {
            return ApkSchemeStatus.Invalid;
        }
        if (invalid || failedEntries > 0)
        {
            return ApkSchemeStatus.Invalid;
        }
        return unsupported ? ApkSchemeStatus.Unsupported : ApkSchemeStatus.Valid;
    }

    /// <summary>Checks the detached CMS signature over the .SF bytes and collects the signer subject.
    /// <para>校验对 .SF 字节的分离式 CMS 签名并收集签名者主题。</para></summary>
    private static bool VerifyV1Cms(Stream stream, string cmsEntryName, byte[] sfBytes, List<string> subjects, List<string> problems)
    {
        byte[]? cmsBytes;
        using (var archive = ZipContainer.OpenRead(stream, leaveOpen: true))
        {
            var entry = archive.Entries.First(e => string.Equals(e.FullName, cmsEntryName, StringComparison.OrdinalIgnoreCase));
            cmsBytes = ReadV1Entry(entry, problems);
        }
        if (cmsBytes is null)
        {
            return false;
        }
        try
        {
            var signedCms = new SignedCms(new ContentInfo(sfBytes), detached: true);
            signedCms.Decode(cmsBytes);
            signedCms.CheckSignature(verifySignatureOnly: true);
            var certificate = signedCms.SignerInfos.Count > 0
                ? signedCms.SignerInfos[0].Certificate ?? signedCms.Certificates[0]
                : signedCms.Certificates[0];
            subjects.Add(certificate.Subject);
            return true;
        }
        catch (Exception ex) when (ex is CryptographicException or InvalidOperationException or IndexOutOfRangeException)
        {
            problems.Add($"v1: CMS signature check failed ({ex.Message})");
            return false;
        }
    }

    private static byte[]? ReadV1Entry(ZipArchiveEntry entry, List<string> problems)
    {
        if (entry.Length < 0 || entry.Length > MaximumV1MetadataBytes)
        {
            problems.Add($"v1: entry {entry.FullName} exceeds the {MaximumV1MetadataBytes}-byte limit");
            return null;
        }
        try
        {
            using var input = entry.Open();
            using var buffer = new MemoryStream((int)Math.Min(entry.Length, int.MaxValue));
            var chunk = new byte[81920];
            long total = 0;
            int read;
            while ((read = input.Read(chunk, 0, chunk.Length)) > 0)
            {
                total += read;
                if (total > MaximumV1MetadataBytes)
                {
                    problems.Add($"v1: entry {entry.FullName} exceeds the {MaximumV1MetadataBytes}-byte limit");
                    return null;
                }
                buffer.Write(chunk, 0, read);
            }
            return buffer.ToArray();
        }
        catch (InvalidDataException ex)
        {
            problems.Add($"v1: entry {entry.FullName} cannot be read ({ex.Message})");
            return null;
        }
    }

    private static bool TryGetDigestAlgorithm(string attributeName, string suffix, out string algorithm)
    {
        if (!attributeName.EndsWith(suffix, StringComparison.OrdinalIgnoreCase) || attributeName.Length <= suffix.Length)
        {
            algorithm = string.Empty;
            return false;
        }
        algorithm = attributeName[..^suffix.Length];
        return true;
    }

    private static string NormalizeDigestName(string algorithm)
        => algorithm.Replace("-", string.Empty, StringComparison.Ordinal).ToUpperInvariant();

    private static bool IsSupportedDigest(string algorithm)
        => NormalizeDigestName(algorithm) is "SHA1" or "SHA256" or "SHA384" or "SHA512";

    private static DigestAccumulator? CreateAccumulator(string algorithm)
        => NormalizeDigestName(algorithm) switch
        {
            "SHA1" => Sha1.CreateAccumulator(),
            "SHA256" => Sha256.CreateAccumulator(),
            "SHA384" => Sha384.CreateAccumulator(),
            "SHA512" => Sha512.CreateAccumulator(),
            _ => null
        };

    private static byte[]? ComputeDigest(string algorithm, ReadOnlySpan<byte> data)
        => NormalizeDigestName(algorithm) switch
        {
            "SHA1" => Sha1.ComputeHash(data),
            "SHA256" => Sha256.ComputeHash(data),
            "SHA384" => Sha384.ComputeHash(data),
            "SHA512" => Sha512.ComputeHash(data),
            _ => null
        };

    private static bool TryDecodeBase64(string? text, out byte[] bytes)
    {
        bytes = [];
        if (string.IsNullOrWhiteSpace(text))
        {
            return false;
        }
        try
        {
            bytes = Convert.FromBase64String(text.Trim());
            return true;
        }
        catch (FormatException)
        {
            return false;
        }
    }

    private const int MaximumV1MetadataBytes = 64 * 1024 * 1024;
}