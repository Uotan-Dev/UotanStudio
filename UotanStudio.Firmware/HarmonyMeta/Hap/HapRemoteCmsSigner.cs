using System.Security.Cryptography.X509Certificates;

namespace UotanStudio.Firmware.HarmonyMeta.Hap;

/// <summary>
/// Builds the attached CMS SignedData for a HAP signature block from an externally produced signature value,
/// as used by the cloud-managed remote-sign flow where the private key never leaves AGC.
/// <para>使用外部产生的签名值构造 HAP 签名块所需的 attached CMS SignedData，用于私钥不出 AGC 的云托管远端签名流程。</para>
/// </summary>
internal static class HapRemoteCmsSigner
{
    /// <summary>
    /// Builds the attached CMS and obtains the signature from a remote service over the DER-encoded signed
    /// attributes, matching DevEco's <c>ISigner.getSignature(signedAttr, ...)</c> contract.
    /// <para>构造 attached CMS，并通过 DER 编码的已签属性向远端服务取签名，与 DevEco 的
    /// <c>ISigner.getSignature(signedAttr, ...)</c> 契约一致。</para></summary>
    /// <param name="digestMessage">Encoded digest message to encapsulate. <para>需封装的摘要消息。</para></param>
    /// <param name="signer">Leaf certificate matching the remote key. <para>与远端密钥匹配的叶子证书。</para></param>
    /// <param name="chainCertificates">Additional chain certificates. <para>其余链上证书。</para></param>
    /// <param name="algorithm">Digest/signature algorithm. <para>摘要与签名算法。</para></param>
    /// <param name="signAttributes">Remote signer over DER signedAttributes. <para>对 DER 已签属性签名的远端回调。</para></param>
    /// <returns>The encoded CMS message. <para>编码后的 CMS 消息。</para></returns>
    public static byte[] BuildWithSigner(byte[] digestMessage, X509Certificate2 signer,
        IReadOnlyList<X509Certificate2> chainCertificates, HapDigestAlgorithm algorithm,
        Func<byte[], byte[]> signAttributes)
    {
        ArgumentNullException.ThrowIfNull(signAttributes);
        var (_, digestOid) = HapCodeSigner.DigestOf(algorithm);
        var contentDigest = HapCmsSigner.ComputeContentDigest(digestMessage, algorithm);
        var attributes = new List<byte[]>(3)
        {
            HapCodeSigner.Der.Sequence(
                HapCodeSigner.Der.Oid("1.2.840.113549.1.9.3"),
                HapCodeSigner.Der.SetOf([HapCodeSigner.Der.Oid("1.2.840.113549.1.7.1")])),
            HapCodeSigner.Der.Sequence(
                HapCodeSigner.Der.Oid("1.2.840.113549.1.9.5"),
                HapCodeSigner.Der.SetOf([HapCodeSigner.Der.UtcTime(DateTime.UtcNow)])),
            HapCodeSigner.Der.Sequence(
                HapCodeSigner.Der.Oid("1.2.840.113549.1.9.4"),
                HapCodeSigner.Der.SetOf([HapCodeSigner.Der.OctetString(contentDigest)])),
        };
        var signedAttributes = HapCodeSigner.Der.SetOf([.. attributes]);
        var signature = signAttributes(signedAttributes);
        if (signature.Length == 0)
        {
            throw new InvalidOperationException("The remote signer returned an empty signature. 远端签名器返回空签名。");
        }

        var signedAttributesImplicit = HapCodeSigner.Der.RetagSetToContextZero(signedAttributes);
        var certificates = HapCodeSigner.OrderCertificates(signer, chainCertificates);
        var certificateSet = HapCodeSigner.Der.ImplicitConstructedSet(
            [.. certificates.Select(static certificate => certificate.RawData)]);
        var signerInfo = HapCodeSigner.Der.Sequence(
            HapCodeSigner.Der.Integer(1),
            HapCodeSigner.Der.Sequence(
                signer.IssuerName.RawData,
                HapCodeSigner.Der.IntegerFromUnsignedBigEndian(signer.SerialNumberBytes.Span)),
            HapCodeSigner.Der.Sequence(HapCodeSigner.Der.Oid(digestOid)),
            signedAttributesImplicit,
            HapCodeSigner.BuildSignatureAlgorithmIdentifier(algorithm),
            HapCodeSigner.Der.OctetString(signature));
        var encapContentInfo = HapCodeSigner.Der.Sequence(
            HapCodeSigner.Der.Oid("1.2.840.113549.1.7.1"),
            HapCodeSigner.Der.ContextExplicit(0, HapCodeSigner.Der.OctetString(digestMessage)));
        var signedData = HapCodeSigner.Der.Sequence(
            HapCodeSigner.Der.Integer(1),
            HapCodeSigner.Der.SetOf([HapCodeSigner.Der.Sequence(HapCodeSigner.Der.Oid(digestOid))]),
            encapContentInfo,
            certificateSet,
            HapCodeSigner.Der.SetOf([signerInfo]));
        return HapCodeSigner.Der.Sequence(
            HapCodeSigner.Der.Oid("1.2.840.113549.1.7.2"),
            HapCodeSigner.Der.ContextExplicit(0, signedData));
    }

    /// <summary>
    /// Builds an attached CMS message whose SignerInfo carries <paramref name="signature"/> instead of signing locally.
    /// <para>构造 attached CMS 消息，其 SignerInfo 携带 <paramref name="signature"/> 而不在本地签名。</para>
    /// </summary>
    /// <param name="digestMessage">Encoded digest message to encapsulate. <para>需封装的摘要消息。</para></param>
    /// <param name="signature">Raw signature bytes in the algorithm's wire format. <para>算法线格式的原始签名字节。</para></param>
    /// <param name="signer">Leaf certificate matching the remote key. <para>与远端密钥匹配的叶子证书。</para></param>
    /// <param name="chainCertificates">Additional chain certificates. <para>其余链上证书。</para></param>
    /// <param name="algorithm">Digest/signature algorithm. <para>摘要与签名算法。</para></param>
    /// <returns>The encoded CMS message. <para>编码后的 CMS 消息。</para></returns>
    public static byte[] Build(byte[] digestMessage, byte[] signature, X509Certificate2 signer,
        IReadOnlyList<X509Certificate2> chainCertificates, HapDigestAlgorithm algorithm)
    {
        ArgumentNullException.ThrowIfNull(digestMessage);
        ArgumentNullException.ThrowIfNull(signature);
        ArgumentNullException.ThrowIfNull(signer);
        if (signature.Length == 0)
        {
            throw new ArgumentException("Signature is empty. 签名值为空。", nameof(signature));
        }

        var (_, digestOid) = HapCodeSigner.DigestOf(algorithm);
        var contentDigest = HapCmsSigner.ComputeContentDigest(digestMessage, algorithm);
        var attributes = new List<byte[]>(3)
        {
            HapCodeSigner.Der.Sequence(
                HapCodeSigner.Der.Oid("1.2.840.113549.1.9.3"),
                HapCodeSigner.Der.SetOf([HapCodeSigner.Der.Oid("1.2.840.113549.1.7.1")])),
            HapCodeSigner.Der.Sequence(
                HapCodeSigner.Der.Oid("1.2.840.113549.1.9.5"),
                HapCodeSigner.Der.SetOf([HapCodeSigner.Der.UtcTime(DateTime.UtcNow)])),
            HapCodeSigner.Der.Sequence(
                HapCodeSigner.Der.Oid("1.2.840.113549.1.9.4"),
                HapCodeSigner.Der.SetOf([HapCodeSigner.Der.OctetString(contentDigest)])),
        };
        var signedAttributes = HapCodeSigner.Der.SetOf([.. attributes]);
        var signedAttributesImplicit = HapCodeSigner.Der.RetagSetToContextZero(signedAttributes);

        var certificates = HapCodeSigner.OrderCertificates(signer, chainCertificates);
        var certificateSet = HapCodeSigner.Der.ImplicitConstructedSet(
            [.. certificates.Select(static certificate => certificate.RawData)]);

        var signerInfo = HapCodeSigner.Der.Sequence(
            HapCodeSigner.Der.Integer(1),
            HapCodeSigner.Der.Sequence(
                signer.IssuerName.RawData,
                HapCodeSigner.Der.IntegerFromUnsignedBigEndian(signer.SerialNumberBytes.Span)),
            HapCodeSigner.Der.Sequence(HapCodeSigner.Der.Oid(digestOid)),
            signedAttributesImplicit,
            HapCodeSigner.BuildSignatureAlgorithmIdentifier(algorithm),
            HapCodeSigner.Der.OctetString(signature));

        var encapContentInfo = HapCodeSigner.Der.Sequence(
            HapCodeSigner.Der.Oid("1.2.840.113549.1.7.1"),
            HapCodeSigner.Der.ContextExplicit(0, HapCodeSigner.Der.OctetString(digestMessage)));
        var signedData = HapCodeSigner.Der.Sequence(
            HapCodeSigner.Der.Integer(1),
            HapCodeSigner.Der.SetOf([HapCodeSigner.Der.Sequence(HapCodeSigner.Der.Oid(digestOid))]),
            encapContentInfo,
            certificateSet,
            HapCodeSigner.Der.SetOf([signerInfo]));
        return HapCodeSigner.Der.Sequence(
            HapCodeSigner.Der.Oid("1.2.840.113549.1.7.2"),
            HapCodeSigner.Der.ContextExplicit(0, signedData));
    }
}