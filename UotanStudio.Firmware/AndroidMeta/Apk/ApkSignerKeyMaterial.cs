using System.Security.Cryptography;
using System.Security.Cryptography.X509Certificates;
using UotanStudio.Diagnostics;
using UotanStudio.Firmware.Diagnostics;

namespace UotanStudio.Firmware.AndroidMeta.Apk;

/// <summary>
/// One signer's custom key material: a user-provided private key and X.509 certificate chain, with no bundled keys.
/// <para>单个签名者的自定义密钥材料：由用户提供的私钥与 X.509 证书链，不内置任何密钥。</para>
/// </summary>
public sealed class ApkSignerKeyMaterial : IDisposable
{
    /// <summary>Storage flags used when a user certificate has to be loaded on the running platform.<para>在运行平台上加载用户证书时使用的存储标志。</para></summary>
    /// <value>Ephemeral key set on Windows, otherwise the default key set. <para>Windows 上为临时密钥集，其余平台为默认密钥集。</para></value>
    internal static X509KeyStorageFlags PrivateKeyStorageFlags => OperatingSystem.IsWindows()
        ? X509KeyStorageFlags.EphemeralKeySet
        : X509KeyStorageFlags.DefaultKeySet;

    private readonly IDisposable? _disposableKey;

    private ApkSignerKeyMaterial(AsymmetricAlgorithm key, IDisposable? disposableKey, X509Certificate2 certificate, IReadOnlyList<X509Certificate2> chain)
    {
        Key = key;
        _disposableKey = disposableKey;
        Certificate = certificate;
        CertificateChain = chain;
    }

    /// <summary>The signing key (RSA or ECDSA).
    /// <para>签名密钥（RSA 或 ECDSA）。</para></summary>
    /// <value>The imported asymmetric key, an <see cref="RSA"/> or <see cref="ECDsa"/> instance
    /// created during loading; disposed by <see cref="Dispose"/>.
    /// <para>导入的非对称密钥，为加载期间创建的 <see cref="RSA"/> 或 <see cref="ECDsa"/> 实例；由
    /// <see cref="Dispose"/> 释放。</para></value>
    public AsymmetricAlgorithm Key { get; }

    /// <summary>The signer certificate (leaf).
    /// <para>签名者证书（叶子证书）。</para></summary>
    /// <value>The parsed leaf certificate, identical to the first entry of
    /// <see cref="CertificateChain"/>; disposed by <see cref="Dispose"/>.
    /// <para>解析出的叶子证书，与 <see cref="CertificateChain"/> 首项为同一实例；由
    /// <see cref="Dispose"/> 释放。</para></value>
    public X509Certificate2 Certificate { get; }

    /// <summary>The certificate chain to embed (leaf first).
    /// <para>要嵌入的证书链（叶子在前）。</para></summary>
    /// <value>A single-element list holding <see cref="Certificate"/>; intermediate certificates are
    /// not extracted from the input file.
    /// <para>仅含 <see cref="Certificate"/> 的单元素列表；不会从输入文件中提取中间证书。</para></value>
    public IReadOnlyList<X509Certificate2> CertificateChain { get; }

    /// <summary>
    /// Loads custom key material from user-supplied files: private key (PKCS#8 plain or encrypted,
    /// PKCS#1 or SEC1, PEM or DER) and certificate (PEM, DER or PFX).
    /// <para>从用户提供的文件加载自定义密钥材料：私钥（PKCS#8 明文或加密、PKCS#1 或 SEC1，PEM 或 DER）
    /// 与证书（PEM、DER 或 PFX）。</para>
    /// </summary>
    /// <param name="keyPath">Private key file, in PEM or DER form. <para>私钥文件，PEM 或 DER 形式。</para></param>
    /// <param name="keyPassword">Optional private key password for an encrypted PKCS#8 key. <para>加密 PKCS#8 私钥的可选密码。</para></param>
    /// <param name="certPath">Certificate file, in PEM, DER or PFX form. <para>证书文件，PEM、DER 或 PFX 形式。</para></param>
    /// <param name="certPassword">Optional certificate password for a PFX container. <para>PFX 容器的可选证书密码。</para></param>
    /// <returns>Loaded material whose public key was verified to match the certificate; the instance must be disposed.
    /// <para>已加载的密钥材料；其公钥已与证书核对一致；该实例需要释放。</para></returns>
    /// <exception cref="FileNotFoundException"><paramref name="keyPath"/> or <paramref name="certPath"/> is blank or does not exist. <para><paramref name="keyPath"/> 或 <paramref name="certPath"/> 为空或不存在。</para></exception>
    /// <exception cref="InvalidDataException">Either input file exceeds 4 MiB. <para>任一输入文件超过 4 MiB。</para></exception>
    /// <exception cref="CryptographicException">The key cannot be imported, the certificate block is malformed, or key and certificate do not match. <para>私钥无法导入、证书块格式错误，或私钥与证书不匹配。</para></exception>
    /// <exception cref="FormatException">A PEM key body is not valid Base64. <para>PEM 私钥正文不是有效的 Base64。</para></exception>
    public static ApkSignerKeyMaterial Load(string keyPath, string? keyPassword, string certPath, string? certPassword)
    {
        if (string.IsNullOrWhiteSpace(keyPath) || !File.Exists(keyPath))
        {
            throw new FileNotFoundException($"Private key file not found: {keyPath}.", keyPath);
        }

        if (string.IsNullOrWhiteSpace(certPath) || !File.Exists(certPath))
        {
            throw new FileNotFoundException($"Certificate file not found: {certPath}.", certPath);
        }

        AsymmetricAlgorithm key = LoadRsaOrEcKey(keyPath, keyPassword, out var keyDisposable);
        X509Certificate2? certificate = null;
        try
        {
            certificate = LoadCertificate(certPath, certPassword);
            if (!key.ExportSubjectPublicKeyInfo().AsSpan().SequenceEqual(certificate.PublicKey.ExportSubjectPublicKeyInfo()))
                throw new CryptographicException("Private key does not match certificate.");
            return new ApkSignerKeyMaterial(key, keyDisposable, certificate, [certificate]);
        }
        catch
        {
            keyDisposable?.Dispose();
            certificate?.Dispose();
            throw;
        }
    }

    private static AsymmetricAlgorithm LoadRsaOrEcKey(string path, string? password, out IDisposable? disposable)
    {
        var der = ReadKeyDerBytes(path);
        disposable = null;

        if (password is { Length: > 0 })
        {
            var rsaEnc = RSA.Create();
            if (TryImport(() => rsaEnc.ImportEncryptedPkcs8PrivateKey(password, der, out _)))
            {
                disposable = rsaEnc;
                return rsaEnc;
            }

            rsaEnc.Dispose();
            var ecEnc = ECDsa.Create();
            if (TryImport(() => ecEnc.ImportEncryptedPkcs8PrivateKey(password, der, out _)))
            {
                disposable = ecEnc;
                return ecEnc;
            }

            ecEnc.Dispose();
            throw new CryptographicException(
                $"Unable to import the encrypted private key '{path}' with the provided password. 无法使用给定密码导入加密私钥 '{path}'。");
        }

        var rsa = RSA.Create();
        if (TryImport(() => rsa.ImportPkcs8PrivateKey(der, out _))
            || TryImport(() => rsa.ImportRSAPrivateKey(der, out _)))
        {
            disposable = rsa;
            return rsa;
        }

        rsa.Dispose();
        var ec = ECDsa.Create();
        if (TryImport(() => ec.ImportPkcs8PrivateKey(der, out _))
            || TryImport(() => ec.ImportECPrivateKey(der, out _)))
        {
            disposable = ec;
            return ec;
        }

        ec.Dispose();
        throw new CryptographicException(
            $"Unsupported private key format in '{path}'; expected PKCS#8 or PKCS#1 (PEM or DER). '{path}' 中的私钥格式不受支持，期望 PKCS#8 或 PKCS#1（PEM 或 DER）。");
    }

    private static byte[] ReadKeyDerBytes(string path)
    {
        ValidateMaterialSize(path);
        var bytes = File.ReadAllBytes(path);
        if (bytes.Length > 0 && bytes[0] == 0x30)
        {
            return bytes;
        }

        var text = System.Text.Encoding.ASCII.GetString(bytes);
        const string begin = "-----BEGIN ";
        const string end = "-----END ";
        var start = text.IndexOf(begin, StringComparison.Ordinal);
        if (start < 0)
        {
            throw new CryptographicException($"No PEM block or DER key found in '{path}'. '{path}'");
        }

        var lineEnd = text.IndexOf('\n', start);
        var stop = text.IndexOf(end, start + 1, StringComparison.Ordinal);
        if (lineEnd < 0 || stop < 0)
        {
            throw new CryptographicException($"Malformed PEM block in '{path}'. '{path}'");
        }

        var base64 = string.Concat(text[(lineEnd + 1)..stop].Where(static c => !char.IsWhiteSpace(c)));
        return Convert.FromBase64String(base64);
    }

    private static bool TryImport(Action import)
    {
        try
        {
            import();
            return true;
        }
        catch (CryptographicException)
        {
            return false;
        }
    }

    private static X509Certificate2 LoadCertificate(string path, string? password)
    {
        ValidateMaterialSize(path);
        var extension = Path.GetExtension(path).ToLowerInvariant();
        if (extension is ".pfx" or ".p12")
        {
            using var pfx = X509CertificateLoader.LoadPkcs12FromFile(path, password, PrivateKeyStorageFlags);
            return X509CertificateLoader.LoadCertificate(pfx.RawData);
        }

        var bytes = File.ReadAllBytes(path);
        if (bytes.Length > 0 && bytes[0] == 0x30)
        {
            return X509CertificateLoader.LoadCertificate(bytes);
        }

        var pem = System.Text.Encoding.ASCII.GetString(bytes);
        const string begin = "-----BEGIN CERTIFICATE-----";
        const string end = "-----END CERTIFICATE-----";
        var start = pem.IndexOf(begin, StringComparison.Ordinal);
        if (start < 0)
        {
            throw new CryptographicException($"No certificate found in '{path}'. '{path}'");
        }

        var lineEnd = pem.IndexOf('\n', start);
        var stop = pem.IndexOf(end, start, StringComparison.Ordinal);
        if (lineEnd < 0 || stop < 0)
        {
            throw new CryptographicException($"Malformed certificate PEM in '{path}'. '{path}'");
        }

        var base64 = string.Concat(pem[(lineEnd + 1)..stop].Where(static c => !char.IsWhiteSpace(c)));
        return X509CertificateLoader.LoadCertificate(Convert.FromBase64String(base64));
    }

    /// <summary>
    /// Releases the created signing key instance and the leaf certificate; because the chain's only
    /// entry is the same certificate object, it is disposed exactly once.
    /// <para>释放加载期间创建的签名密钥实例与叶子证书；证书链中唯一条目即同一证书对象，因此只释放一次。</para>
    /// </summary>
    public void Dispose()
    {
        _disposableKey?.Dispose();
        Certificate.Dispose();
    }

    private static void ValidateMaterialSize(string path)
    {
        if (new FileInfo(path).Length > 4 * 1024 * 1024)
            throw ErrorCodeTag.Tag(new InvalidDataException("Signing material exceeds 4 MiB."), FirmwareErrorCodes.EntryInvalid);
    }
}