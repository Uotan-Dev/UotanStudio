namespace UotanStudio.WindowsImage.Cbs;

/// <summary>Describes one file digest declared by a bounded CBS catalogue digest table. <para>描述有界 CBS 目录摘要表中声明的一个文件摘要。</para></summary>
/// <param name="Name">The normalized payload name. <para>规范化后的负载名称。</para></param>
/// <param name="DigestAlgorithmOid">The digest algorithm object identifier. <para>摘要算法对象标识符。</para></param>
/// <param name="Digest">The digest bytes. <para>摘要字节。</para></param>
public sealed record CbsCatalogDigestEntry(string Name, string DigestAlgorithmOid, byte[] Digest);

/// <summary>Holds the bounded structural view of a PKCS#7 SignedData CBS catalogue. <para>保存 PKCS#7 SignedData CBS 目录的有界结构视图。</para></summary>
/// <remarks>
/// This record exposes only structure and declared digests. It does not represent a verified digital signature.
/// <para>此记录只暴露结构与声明摘要，不代表数字签名已经验证通过。</para>
/// </remarks>
public sealed record CbsCatalog
{
    /// <summary>Gets the ContentInfo content type object identifier. <para>获取 ContentInfo 内容类型对象标识符。</para></summary>
    public required string ContentTypeOid { get; init; }
    /// <summary>Gets the encapsulated content type object identifier. <para>获取封装内容类型对象标识符。</para></summary>
    public required string EncapsulatedContentTypeOid { get; init; }
    /// <summary>Gets the digest algorithm object identifiers declared by SignedData. <para>获取 SignedData 声明的摘要算法对象标识符。</para></summary>
    public required IReadOnlyList<string> DigestAlgorithmOids { get; init; }
    /// <summary>Gets the number of SignerInfo structures. <para>获取 SignerInfo 结构数量。</para></summary>
    public required int SignerInfoCount { get; init; }
    /// <summary>Gets the number of top-level certificate structures. <para>获取顶层证书结构数量。</para></summary>
    public required int CertificateCount { get; init; }
    /// <summary>Gets the digest table entries found in the encapsulated content. <para>获取封装内容中发现的摘要表条目。</para></summary>
    public required IReadOnlyList<CbsCatalogDigestEntry> DigestEntries { get; init; }
    /// <summary>Gets the encapsulated content octets, or <see langword="null"/> when detached. <para>获取封装内容字节；分离式目录为 <see langword="null"/>。</para></summary>
    public byte[]? EncapsulatedContent { get; init; }
    /// <summary>Gets the digest algorithm object identifier used by the first SignerInfo. <para>获取第一个 SignerInfo 使用的摘要算法对象标识符。</para></summary>
    public string? MessageDigestAlgorithmOid { get; init; }
    /// <summary>Gets the signed messageDigest attribute of the first SignerInfo, if present. <para>获取第一个 SignerInfo 的已签名 messageDigest 属性；不存在时为 <see langword="null"/>。</para></summary>
    public byte[]? MessageDigest { get; init; }
}

/// <summary>
/// Parses a bounded DER subset of PKCS#7 SignedData catalogues without calling platform crypto APIs.
/// <para>在不调用平台加密 API 的前提下解析 PKCS#7 SignedData 目录的有界 DER 子集。</para>
/// </summary>
/// <remarks>
/// The digest table subset is one SEQUENCE of entries, each containing a UTF8String name, an OCTET STRING digest and
/// an optional digest algorithm OID that defaults to SHA-256. Other catalogue layouts fail loudly instead of being
/// treated as verified.
/// <para>摘要表子集是一个条目 SEQUENCE，每个条目包含 UTF8String 名称、OCTET STRING 摘要，以及可省略且默认为 SHA-256 的摘要算法 OID。
/// 其它目录布局会显式失败，不会被当作已验证。</para>
/// </remarks>
public static class CbsCatalogParser
{
    /// <summary>The PKCS#7 signedData content type object identifier. <para>PKCS#7 signedData 内容类型对象标识符。</para></summary>
    public const string SignedDataOid = "1.2.840.113549.1.7.2";
    /// <summary>The supported catalogue digest table content type object identifier. <para>受支持的目录摘要表内容类型对象标识符。</para></summary>
    public const string CatalogDigestTableOid = "1.3.6.1.4.1.311.10.1";
    /// <summary>The SHA-256 object identifier used by the supported digest table subset. <para>受支持摘要表子集使用的 SHA-256 对象标识符。</para></summary>
    public const string Sha256Oid = "2.16.840.1.101.3.4.2.1";
    /// <summary>The PKCS#9 messageDigest attribute object identifier. <para>PKCS#9 messageDigest 属性对象标识符。</para></summary>
    public const string MessageDigestOid = "1.2.840.113549.1.9.4";

    private const int DefaultMaximumBytes = 16 * 1024 * 1024;
    private const int MaximumNameBytes = 4096;
    private const int MaximumEntries = 4096;
    private const int MaximumAlgorithms = 64;
    private const int MaximumDigestBytes = 128;
    private const int Sha256DigestBytes = 32;

    /// <summary>Parses one bounded catalogue stream into its structural view. <para>把一个有界目录流解析为结构视图。</para></summary>
    /// <param name="stream">The catalogue stream; it is read to the end and left open. <para>目录流；会被读取到末尾并保持打开。</para></param>
    /// <param name="maximumBytes">The maximum number of bytes accepted. <para>接受的最大字节数。</para></param>
    /// <returns>The parsed catalogue structure. <para>解析后的目录结构。</para></returns>
    /// <exception cref="ArgumentNullException">The stream is <see langword="null"/>. <para>流为 <see langword="null"/>。</para></exception>
    /// <exception cref="ArgumentOutOfRangeException">The byte limit is not positive. <para>字节上限不是正数。</para></exception>
    /// <exception cref="InvalidDataException">The stream is not valid DER SignedData. <para>流不是有效的 DER SignedData。</para></exception>
    /// <exception cref="NotSupportedException">A structurally valid but unsupported catalogue layout was found. <para>发现了结构有效但不受支持的目录布局。</para></exception>
    public static CbsCatalog Parse(Stream stream, long maximumBytes = DefaultMaximumBytes)
    {
        ArgumentNullException.ThrowIfNull(stream);
        ArgumentOutOfRangeException.ThrowIfNegativeOrZero(maximumBytes);
        if (!stream.CanRead)
        {
            throw new ArgumentException("The CBS catalogue stream must be readable.", nameof(stream));
        }

        using var collected = new MemoryStream();
        var buffer = new byte[81920];
        while (true)
        {
            var read = stream.Read(buffer, 0, buffer.Length);
            if (read == 0)
            {
                break;
            }

            if (collected.Length + read > maximumBytes)
            {
                throw new InvalidDataException("The CBS catalogue exceeds its byte limit.");
            }

            collected.Write(buffer, 0, read);
        }

        if (collected.Length == 0)
        {
            throw new InvalidDataException("The CBS catalogue is empty.");
        }

        return ParseCore(collected.ToArray());
    }

    private static CbsCatalog ParseCore(byte[] data)
    {
        var root = new CbsDerReader(data);
        var contentInfo = root.Read(0x30, "ContentInfo");
        if (root.HasData)
        {
            throw new InvalidDataException("The CBS catalogue contains trailing bytes after ContentInfo.");
        }

        var contentInfoReader = root.Open(contentInfo);
        var contentTypeOid = contentInfoReader.ReadObjectIdentifier("ContentInfo.contentType");
        if (!string.Equals(contentTypeOid, SignedDataOid, StringComparison.Ordinal))
        {
            throw new InvalidDataException("The CBS catalogue content type is not signedData.");
        }

        var explicitContent = contentInfoReader.Read(0xA0, "ContentInfo.content");
        if (contentInfoReader.HasData)
        {
            throw new InvalidDataException("The CBS catalogue ContentInfo contains unexpected fields.");
        }

        var signedData = new CbsDerReader(explicitContent.Content).Read(0x30, "SignedData");
        var signedDataReader = new CbsDerReader(signedData.Content);
        _ = signedDataReader.ReadInteger("SignedData.version");
        var digestAlgorithms = signedDataReader.Read(0x31, "SignedData.digestAlgorithms");
        var digestAlgorithmOids = ReadAlgorithmIdentifiers(digestAlgorithms);
        var encapsulated = signedDataReader.Read(0x30, "SignedData.encapContentInfo");

        var certificateCount = 0;
        if (signedDataReader.TryRead(0xA0, out var certificates))
        {
            certificateCount = new CbsDerReader(certificates.Content).ReadAll("SignedData.certificates").Count;
        }

        if (signedDataReader.TryRead(0xA1, out _))
        {
        }

        var signerInfos = signedDataReader.Read(0x31, "SignedData.signerInfos");
        if (signedDataReader.HasData)
        {
            throw new InvalidDataException("The CBS catalogue SignedData contains unexpected fields.");
        }

        var encapsulatedReader = new CbsDerReader(encapsulated.Content);
        var encapsulatedContentTypeOid = encapsulatedReader.ReadObjectIdentifier("encapContentInfo.eContentType");
        if (!string.Equals(encapsulatedContentTypeOid, CatalogDigestTableOid, StringComparison.Ordinal))
        {
            throw new NotSupportedException(
                "The CBS catalogue encapsulated content type " + encapsulatedContentTypeOid +
                " is not the supported digest table subset.");
        }

        if (!encapsulatedReader.TryRead(0xA0, out var explicitEContent))
        {
            throw new InvalidDataException("The CBS catalogue has no encapsulated digest table.");
        }

        if (encapsulatedReader.HasData)
        {
            throw new InvalidDataException("The CBS catalogue encapContentInfo contains unexpected fields.");
        }

        var eContentOctet = new CbsDerReader(explicitEContent.Content).Read(0x04, "encapContentInfo.eContent");
        var eContent = eContentOctet.Content.ToArray();
        var entries = ParseDigestTable(eContent);
        var signerInfoCount = new CbsDerReader(signerInfos.Content).ReadAll("SignedData.signerInfos").Count;
        var (messageDigestAlgorithmOid, messageDigest) = ReadMessageDigest(signerInfos, signerInfoCount);

        return new CbsCatalog
        {
            ContentTypeOid = contentTypeOid,
            EncapsulatedContentTypeOid = encapsulatedContentTypeOid,
            DigestAlgorithmOids = digestAlgorithmOids,
            SignerInfoCount = signerInfoCount,
            CertificateCount = certificateCount,
            DigestEntries = entries,
            EncapsulatedContent = eContent,
            MessageDigestAlgorithmOid = messageDigestAlgorithmOid,
            MessageDigest = messageDigest,
        };
    }

    private static IReadOnlyList<string> ReadAlgorithmIdentifiers(CbsDerValue set)
    {
        var reader = new CbsDerReader(set.Content);
        var result = new List<string>();
        while (reader.HasData)
        {
            if (result.Count >= MaximumAlgorithms)
            {
                throw new InvalidDataException("A CBS catalogue declares too many digest algorithms.");
            }

            result.Add(ReadAlgorithmIdentifierOid(reader, "SignedData.digestAlgorithm"));
        }

        return result;
    }

    private static string ReadAlgorithmIdentifierOid(CbsDerReader reader, string description)
    {
        var sequence = reader.Read(0x30, description);
        var sequenceReader = reader.Open(sequence);
        return sequenceReader.ReadObjectIdentifier(description);
    }

    private static IReadOnlyList<CbsCatalogDigestEntry> ParseDigestTable(byte[] content)
    {
        var root = new CbsDerReader(content);
        var table = root.Read(0x30, "catalogue digest table");
        if (root.HasData)
        {
            throw new InvalidDataException("The CBS catalogue digest table contains trailing bytes.");
        }

        var reader = root.Open(table);
        var result = new List<CbsCatalogDigestEntry>();
        while (reader.HasData)
        {
            if (result.Count >= MaximumEntries)
            {
                throw new InvalidDataException("A CBS catalogue digest table contains too many entries.");
            }

            var entry = reader.Read(0x30, "catalogue digest entry");
            var entryReader = reader.Open(entry);
            var name = entryReader.Read(0x0C, "catalogue digest entry name");
            if (name.Content.Length is < 1 or > MaximumNameBytes)
            {
                throw new InvalidDataException("A CBS catalogue digest entry name has an invalid length.");
            }

            var digest = entryReader.Read(0x04, "catalogue digest entry value");
            if (digest.Content.Length is < 1 or > MaximumDigestBytes)
            {
                throw new InvalidDataException("A CBS catalogue digest entry has an invalid digest length.");
            }

            var algorithmOid = Sha256Oid;
            if (entryReader.HasData)
            {
                algorithmOid = entryReader.ReadObjectIdentifier("catalogue digest entry algorithm");
            }

            if (entryReader.HasData)
            {
                throw new InvalidDataException("A CBS catalogue digest entry contains unexpected fields.");
            }

            if (!string.Equals(algorithmOid, Sha256Oid, StringComparison.Ordinal) || digest.Content.Length != Sha256DigestBytes)
            {
                throw new NotSupportedException("Only SHA-256 digest entries are supported by the CBS catalogue subset.");
            }

            result.Add(new CbsCatalogDigestEntry(
                System.Text.Encoding.UTF8.GetString(name.Content.Span),
                algorithmOid,
                digest.Content.ToArray()));
        }

        return result;
    }

    private static (string? AlgorithmOid, byte[]? Digest) ReadMessageDigest(CbsDerValue signerInfos, int signerInfoCount)
    {
        if (signerInfoCount == 0)
        {
            return (null, null);
        }

        var signerRoot = new CbsDerReader(signerInfos.Content);
        var signer = signerRoot.Read(0x30, "SignerInfo");
        var signerReader = signerRoot.Open(signer);
        _ = signerReader.ReadInteger("SignerInfo.version");
        _ = signerReader.ReadAny("SignerInfo.sid");
        var algorithmOid = ReadAlgorithmIdentifierOid(signerReader, "SignerInfo.digestAlgorithm");
        if (!signerReader.TryRead(0xA0, out var signedAttributes))
        {
            return (algorithmOid, null);
        }

        var attributesReader = signerReader.Open(signedAttributes);
        while (attributesReader.HasData)
        {
            var attribute = attributesReader.Read(0x30, "SignerInfo.signedAttr");
            var attributeReader = attributesReader.Open(attribute);
            var attributeOid = attributeReader.ReadObjectIdentifier("signedAttr.attrType");
            var values = attributeReader.Read(0x31, "signedAttr.attrValues");
            if (attributeReader.HasData)
            {
                throw new InvalidDataException("A CBS catalogue signed attribute contains unexpected fields.");
            }

            if (!string.Equals(attributeOid, MessageDigestOid, StringComparison.Ordinal))
            {
                continue;
            }

            var valuesReader = attributeReader.Open(values);
            var value = valuesReader.Read(0x04, "signedAttr.messageDigest");
            if (valuesReader.HasData)
            {
                throw new InvalidDataException("A CBS catalogue messageDigest attribute has multiple values.");
            }

            return (algorithmOid, value.Content.ToArray());
        }

        return (algorithmOid, null);
    }
}