using System.Formats.Asn1;
using System.Security.Cryptography;
using System.Security.Cryptography.X509Certificates;
using UotanStudio.Hash.Digests;

namespace UotanStudio.Comm.Protocols.Adb;

internal static class AdbHostCertificate
{
    private const int LifetimeSeconds = 10 * 365 * 24 * 60 * 60;

    private const string IdentityName = "C=US, O=Android, CN=Adb";

    /// <summary>
    /// Creates the client certificate and private-key pair bound to <paramref name="rsa"/>.
    /// <para>创建与 <paramref name="rsa"/> 绑定的客户端证书与私钥对。</para>
    /// </summary>
    /// <param name="rsa">The host identity key, the same key that signs AUTH tokens.
    /// <para>主机身份密钥，即用于 AUTH 令牌签名的同一密钥。</para></param>
    /// <returns>A self-signed certificate carrying <paramref name="rsa"/> as its public key. The caller
    /// disposes it. <para>以 <paramref name="rsa"/> 作为公钥的自签证书；由调用方释放。</para></returns>
    /// <exception cref="ArgumentNullException"><paramref name="rsa"/> is <see langword="null"/>.
    /// <para><paramref name="rsa"/> 为 <see langword="null"/>。</para></exception>
    internal static X509Certificate2 Create(RSA rsa)
    {
        ArgumentNullException.ThrowIfNull(rsa);
        var request = new CertificateRequest(
            new X500DistinguishedName(IdentityName), rsa, HashAlgorithmName.SHA256, RSASignaturePadding.Pkcs1);
        request.CertificateExtensions.Add(new X509BasicConstraintsExtension(
            certificateAuthority: true, hasPathLengthConstraint: false, pathLengthConstraint: 0, critical: true));
        request.CertificateExtensions.Add(new X509KeyUsageExtension(
            X509KeyUsageFlags.DigitalSignature | X509KeyUsageFlags.KeyCertSign | X509KeyUsageFlags.CrlSign,
            critical: true));
        request.CertificateExtensions.Add(new X509SubjectKeyIdentifierExtension(
            ComputeSubjectKeyIdentifier(rsa), critical: false));

        var notBefore = DateTimeOffset.UtcNow;
        return request.CreateSelfSigned(notBefore, notBefore.AddSeconds(LifetimeSeconds));
    }

    /// <summary>
    /// Computes the RFC 5280 method-one key identifier: the SHA-1 hash over the contents of the
    /// <c>subjectPublicKey</c> BIT STRING, excluding its tag, length and unused-bit octet.
    /// <para>计算 RFC 5280 方法一的密钥标识符：对 <c>subjectPublicKey</c> BIT STRING 的内容做 SHA-1，
    /// 不含其标签、长度与未使用位字节。</para>
    /// </summary>
    /// <param name="rsa">The identity key. <para>身份密钥。</para></param>
    /// <returns>The 20-byte identifier. <para>20 字节标识符。</para></returns>
    private static byte[] ComputeSubjectKeyIdentifier(RSA rsa)
    {
        var reader = new AsnReader(rsa.ExportSubjectPublicKeyInfo(), AsnEncodingRules.DER);
        var subjectPublicKeyInfo = reader.ReadSequence();
        subjectPublicKeyInfo.ReadSequence();
        return Sha1.ComputeHash(subjectPublicKeyInfo.ReadBitString(out _));
    }
}