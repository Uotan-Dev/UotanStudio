namespace UotanStudio.Assets;

/// <summary>
/// Frame-level identity of one asset bundle: the bundle ships as exactly one zstd frame, and this record declares how
/// large that frame decodes to and what the frame file itself hashes to.
/// <para>一个资源包的帧级身份：资源包恰好以一个 zstd 帧随包，本记录声明该帧解出的长度与帧文件自身的摘要。</para>
/// </summary>
public sealed class AssetPackInfo
{
    internal AssetPackInfo(string bundle, long zipLength, string frameSha256)
    {
        Bundle = bundle;
        ZipLength = zipLength;
        FrameSha256 = frameSha256;
    }

    /// <summary>Key of the bundle this frame carries, for example <c>fonts/misans</c>.
    /// <para>该帧承载的资源包键，例如 <c>fonts/misans</c>。</para>
    /// </summary>
    public string Bundle { get; }

    /// <summary>Decoded length of the frame in bytes, which is the size of the stored ZIP archive inside it.
    /// <para>帧解码后的字节长度，即其内部存储式 ZIP 归档的大小。</para>
    /// </summary>
    public long ZipLength { get; }

    /// <summary>Lowercase hexadecimal SHA-256 of the frame file itself, before any decoding.
    /// <para>帧文件自身（解码之前）的小写十六进制 SHA-256。</para>
    /// </summary>
    public string FrameSha256 { get; }
}