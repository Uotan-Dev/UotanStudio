namespace UotanStudio.Firmware.HarmonyMeta.Hap;

/// <summary>
/// Signature material produced by a remote signer: the raw signature value and the PEM/DER certificate chain
/// (leaf first) returned by the signing service.
/// <para>远端签名器产出的签名材料：原始签名值与服务返回的证书链（叶子在前，PEM 或 DER）。</para></summary>
/// <param name="Signature">Raw signature bytes. <para>原始签名字节。</para></param>
/// <param name="CertificateChain">Certificate chain bytes, leaf first. <para>证书链字节，叶子在前。</para></param>
public sealed record HapRemoteSignatureMaterial(byte[] Signature, byte[] CertificateChain);