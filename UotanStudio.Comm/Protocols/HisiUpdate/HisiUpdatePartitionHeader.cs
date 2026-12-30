using System.Buffers.Binary;

namespace UotanStudio.Comm.Protocols.HisiUpdate;

/// <summary>
/// Normalizes a raw UPDATE.APP partition header and reads the file sequence field used by data commands.
/// <para>规范化原始 UPDATE.APP 分区头，并读取数据命令使用的文件序号字段。</para>
/// </summary>
public static class HisiUpdatePartitionHeader
{
    /// <summary>
    /// Produces the header carried by the partition header and tail commands: the raw bytes with offsets
    /// <c>92</c> and <c>93</c> cleared when the raw header is longer than 93 bytes, followed by one zero byte.
    /// <para>生成分区头与分区尾命令携带的头部数据：原始字节在长度大于 93 字节时把偏移 <c>92</c> 与 <c>93</c> 清零，
    /// 并在末尾追加一个零字节。</para>
    /// </summary>
    /// <param name="rawHeader">Raw header bytes; must contain between 1 byte and <see cref="HisiUpdateConstants.MaximumHeaderBytes"/> bytes.
    /// <para>原始头部字节；必须包含 1 字节至 <see cref="HisiUpdateConstants.MaximumHeaderBytes"/> 字节。</para></param>
    /// <returns>A new normalized header array one byte longer than the input. <para>比输入多一个字节的新规范化头部数组。</para></returns>
    /// <exception cref="ArgumentException"><paramref name="rawHeader"/> is empty. <para><paramref name="rawHeader"/> 为空。</para></exception>
    /// <exception cref="ArgumentOutOfRangeException"><paramref name="rawHeader"/> exceeds the maximum header length. <para><paramref name="rawHeader"/> 超过最大头部长度。</para></exception>
    public static byte[] Normalize(ReadOnlySpan<byte> rawHeader)
    {
        if (rawHeader.IsEmpty)
        {
            throw new ArgumentException("The partition header must not be empty.", nameof(rawHeader));
        }

        if (rawHeader.Length > HisiUpdateConstants.MaximumHeaderBytes)
        {
            throw new ArgumentOutOfRangeException(nameof(rawHeader),
                $"The partition header must not exceed {HisiUpdateConstants.MaximumHeaderBytes} bytes.");
        }

        var normalized = new byte[rawHeader.Length + 1];
        rawHeader.CopyTo(normalized);
        if (rawHeader.Length > HisiUpdateConstants.ZeroedHeaderOffset + HisiUpdateConstants.ZeroedHeaderLength - 1)
        {
            normalized[HisiUpdateConstants.ZeroedHeaderOffset] = 0;
            normalized[HisiUpdateConstants.ZeroedHeaderOffset + 1] = 0;
        }

        normalized[^1] = 0;
        return normalized;
    }

    /// <summary>
    /// Reads the 4-byte file sequence at offset <c>20</c> of <paramref name="rawHeader"/> as a little-endian
    /// unsigned integer; returns zero when the raw header is shorter than 24 bytes.
    /// <para>把 <paramref name="rawHeader"/> 偏移 <c>20</c> 处的 4 字节文件序号按小端无符号整数读取；
    /// 原始头部短于 24 字节时返回零。</para>
    /// </summary>
    /// <param name="rawHeader">Raw header bytes, at most <see cref="HisiUpdateConstants.MaximumHeaderBytes"/> bytes.
    /// <para>原始头部字节，最多 <see cref="HisiUpdateConstants.MaximumHeaderBytes"/> 字节。</para></param>
    /// <returns>The file sequence value, or zero when the field is absent. <para>文件序号值；字段不存在时为零。</para></returns>
    /// <exception cref="ArgumentOutOfRangeException"><paramref name="rawHeader"/> exceeds the maximum header length. <para><paramref name="rawHeader"/> 超过最大头部长度。</para></exception>
    public static uint ReadFileSequence(ReadOnlySpan<byte> rawHeader)
    {
        if (rawHeader.Length > HisiUpdateConstants.MaximumHeaderBytes)
        {
            throw new ArgumentOutOfRangeException(nameof(rawHeader),
                $"The partition header must not exceed {HisiUpdateConstants.MaximumHeaderBytes} bytes.");
        }

        return rawHeader.Length < HisiUpdateConstants.FileSequenceOffset + HisiUpdateConstants.FileSequenceLength
            ? 0
            : BinaryPrimitives.ReadUInt32LittleEndian(rawHeader.Slice(HisiUpdateConstants.FileSequenceOffset, HisiUpdateConstants.FileSequenceLength));
    }
}