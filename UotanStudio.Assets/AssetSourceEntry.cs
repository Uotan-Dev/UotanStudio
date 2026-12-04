namespace UotanStudio.Assets;

/// <summary>
/// One file of a remote catalog: the identity fields of <see cref="AssetEntry"/> plus the frame location and the digest
/// of the compressed frame.
/// <para>远程目录中的一个文件：<see cref="AssetEntry"/> 的身份字段，另加压缩帧位置与压缩帧摘要。</para>
/// </summary>
public sealed class AssetSourceEntry
{
    internal AssetSourceEntry(string bundle, string path, string framePath, AssetEncoding encoding, string origin,
        long uncompressedLength, string sha256, string frameSha256)
    {
        Bundle = bundle;
        Path = path;
        FramePath = framePath;
        Encoding = encoding;
        Origin = origin;
        UncompressedLength = uncompressedLength;
        Sha256 = sha256;
        FrameSha256 = frameSha256;
    }

    /// <summary>Key of the bundle that owns this entry, for example <c>drivers/rockusb</c>.
    /// <para>拥有该条目的资源包键，例如 <c>drivers/rockusb</c>。</para>
    /// </summary>
    public string Bundle { get; }

    /// <summary>File name inside the bundle directory; it never contains a separator.
    /// <para>资源包目录内的文件名；不含任何分隔符。</para>
    /// </summary>
    public string Path { get; }

    /// <summary>Repository-relative path of the compressed frame, always below <c>frames/</c>.
    /// <para>压缩帧在仓库内的相对路径，始终位于 <c>frames/</c> 之下。</para>
    /// </summary>
    public string FramePath { get; }

    /// <summary>Encoding of the frame; the only accepted value today is <see cref="AssetEncoding.Zstd"/>.
    /// <para>帧的编码；当前唯一接受的值是 <see cref="AssetEncoding.Zstd"/>。</para>
    /// </summary>
    public AssetEncoding Encoding { get; }

    /// <summary>Informational origin label recorded by the publisher, for example <c>source</c> or <c>generated</c>;
    /// empty when the catalog omits it. <para>发布方记录的来源标签，例如 <c>source</c> 或 <c>generated</c>；
    /// 目录省略时为空串。</para>
    /// </summary>
    public string Origin { get; }

    /// <summary>Decoded length in bytes; the frame must decode to exactly this length.
    /// <para>解码后的字节长度；帧必须恰好解出该长度。</para>
    /// </summary>
    public long UncompressedLength { get; }

    /// <summary>Lowercase hexadecimal SHA-256 of the decoded bytes.
    /// <para>解码字节的小写十六进制 SHA-256。</para>
    /// </summary>
    public string Sha256 { get; }

    /// <summary>Lowercase hexadecimal SHA-256 of the compressed frame.
    /// <para>压缩帧的小写十六进制 SHA-256。</para>
    /// </summary>
    public string FrameSha256 { get; }
}