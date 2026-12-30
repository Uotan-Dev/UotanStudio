using System.Buffers.Binary;

namespace UotanStudio.Comm.Protocols.HisiUpdate;

/// <summary>
/// Builds the complete wire frames for the HiSilicon USB Update commands, with the handshake's trailing-delimiter-only
/// form preserved exactly.
/// <para>构建麒麟 USB Update 命令的完整线路帧，并原样保留握手命令独有的仅尾部定界符形态。</para>
/// </summary>
/// <remarks>
/// Every command except the handshake is wrapped by a leading and trailing <c>0x7E</c>. The handshake frame appends
/// the trailing <c>0x7E</c> without a leading delimiter, matching the reference device protocol; do not normalize it
/// into an ordinary frame.
/// <para>除握手外，每条命令都以首尾 <c>0x7E</c> 包裹。握手帧只追加尾部 <c>0x7E</c> 而没有前导定界符，
/// 与参考设备协议一致；不要把它统一成普通帧。</para>
/// </remarks>
public static class HisiUpdateCommands
{
    /// <summary>Gets the exact 19-byte handshake payload before its checksum. <para>获取校验和之前的 19 字节握手载荷。</para></summary>
    /// <value>An ephemeral span over the fixed handshake payload bytes. <para>固定握手载荷字节的临时区间。</para></value>
    public static ReadOnlySpan<byte> HandshakePayload =>
    [
        0x26, 0x00, 0x00, 0x25, 0xA7, 0x00, 0x06, 0x00, 0x00, 0x00,
        0x00, 0x00, 0x00, 0x00, 0x00, 0x00, 0x00, 0x01, 0x00,
    ];

    /// <summary>Gets the 6-byte prefix the device must return for a handshake to be accepted. <para>获取设备必须返回的 6 字节握手接受前缀。</para></summary>
    /// <value>An ephemeral span over the fixed reply prefix bytes. <para>固定应答前缀字节的临时区间。</para></value>
    public static ReadOnlySpan<byte> HandshakeReplyPrefix => [0x7E, 0x26, 0x00, 0x00, 0x25, 0xA7];

    /// <summary>
    /// Creates the handshake command frame: the handshake payload and little-endian checksum are escaped and only
    /// a trailing <c>0x7E</c> is appended.
    /// <para>创建握手命令帧：握手载荷与小端校验和经转义后只追加尾部 <c>0x7E</c>。</para>
    /// </summary>
    /// <returns>The 22-byte handshake frame. <para>22 字节的握手帧。</para></returns>
    public static byte[] CreateHandshakeCommand() => HisiUpdateFrameCodec.EncodeFrameWithoutLeadingDelimiter(HandshakePayload);

    /// <summary>
    /// Creates a package unlock command carrying the 8-byte unlock code.
    /// <para>创建携带 8 字节解锁码的安装包解锁命令。</para>
    /// </summary>
    /// <param name="unlockCode">Exactly <see cref="HisiUpdateConstants.UnlockCodeLength"/> bytes of unlock code.
    /// <para>恰好 <see cref="HisiUpdateConstants.UnlockCodeLength"/> 字节的解锁码。</para></param>
    /// <returns>The complete standard frame. <para>完整的标准帧。</para></returns>
    /// <exception cref="ArgumentException"><paramref name="unlockCode"/> is not exactly 8 bytes. <para><paramref name="unlockCode"/> 不是恰好 8 字节。</para></exception>
    public static byte[] CreateUnlockCommand(ReadOnlySpan<byte> unlockCode)
    {
        if (unlockCode.Length != HisiUpdateConstants.UnlockCodeLength)
        {
            throw new ArgumentException($"The unlock code must be exactly {HisiUpdateConstants.UnlockCodeLength} bytes.", nameof(unlockCode));
        }

        var payload = new byte[1 + HisiUpdateConstants.UnlockCodeLength];
        payload[0] = HisiUpdateConstants.UnlockOpcode;
        unlockCode.CopyTo(payload.AsSpan(1));
        return HisiUpdateFrameCodec.EncodeFrame(payload);
    }

    /// <summary>
    /// Creates a partition header command carrying the normalized header.
    /// <para>创建携带规范化头部的分区头命令。</para>
    /// </summary>
    /// <param name="rawHeader">Raw partition header bytes; normalized by <see cref="HisiUpdatePartitionHeader.Normalize"/>.
    /// <para>原始分区头字节；由 <see cref="HisiUpdatePartitionHeader.Normalize"/> 规范化。</para></param>
    /// <returns>The complete standard frame. <para>完整的标准帧。</para></returns>
    /// <exception cref="ArgumentException"><paramref name="rawHeader"/> is empty. <para><paramref name="rawHeader"/> 为空。</para></exception>
    /// <exception cref="ArgumentOutOfRangeException"><paramref name="rawHeader"/> exceeds the maximum header length. <para><paramref name="rawHeader"/> 超过最大头部长度。</para></exception>
    public static byte[] CreatePartitionHeaderCommand(ReadOnlySpan<byte> rawHeader) =>
        CreatePartitionControlCommand(HisiUpdateConstants.PartitionHeaderOpcode, rawHeader);

    /// <summary>
    /// Creates a partition tail command carrying the same normalized header as the header command.
    /// <para>创建携带与分区头命令相同规范化头部的分区尾命令。</para>
    /// </summary>
    /// <param name="rawHeader">Raw partition header bytes; normalized by <see cref="HisiUpdatePartitionHeader.Normalize"/>.
    /// <para>原始分区头字节；由 <see cref="HisiUpdatePartitionHeader.Normalize"/> 规范化。</para></param>
    /// <returns>The complete standard frame. <para>完整的标准帧。</para></returns>
    /// <exception cref="ArgumentException"><paramref name="rawHeader"/> is empty. <para><paramref name="rawHeader"/> 为空。</para></exception>
    /// <exception cref="ArgumentOutOfRangeException"><paramref name="rawHeader"/> exceeds the maximum header length. <para><paramref name="rawHeader"/> 超过最大头部长度。</para></exception>
    public static byte[] CreatePartitionTailCommand(ReadOnlySpan<byte> rawHeader) =>
        CreatePartitionControlCommand(HisiUpdateConstants.PartitionTrailerOpcode, rawHeader);

    /// <summary>
    /// Creates a partition data command for one compressed block. The first four payload bytes after the opcode carry
    /// the file sequence plus the block address as a big-endian 32-bit sum; the next four bytes carry the raw block
    /// length big-endian, followed by the compressed block.
    /// <para>创建单个压缩块的分区数据命令。操作码后的前四个载荷字节为大端的文件序号加块地址的 32 位和；
    /// 随后四个字节为大端的原始块长度，其后为压缩块。</para>
    /// </summary>
    /// <param name="rawHeader">Raw partition header supplying the file sequence at offset <c>20</c>.
    /// <para>提供偏移 <c>20</c> 处文件序号的原始分区头。</para></param>
    /// <param name="address">Zero-based byte address of this block within the partition. <para>本块在分区内的零基字节地址。</para></param>
    /// <param name="rawLength">Uncompressed block length, 1 through <see cref="HisiUpdateConstants.PartitionBlockSize"/> bytes.
    /// <para>未压缩块长度，1 字节至 <see cref="HisiUpdateConstants.PartitionBlockSize"/> 字节。</para></param>
    /// <param name="compressedData">Non-empty zlib-compressed block bytes. <para>非空的 zlib 压缩块字节。</para></param>
    /// <returns>The complete standard frame. <para>完整的标准帧。</para></returns>
    /// <exception cref="ArgumentException"><paramref name="compressedData"/> is empty. <para><paramref name="compressedData"/> 为空。</para></exception>
    /// <exception cref="ArgumentOutOfRangeException"><paramref name="rawHeader"/> exceeds the maximum header length, <paramref name="rawLength"/> is outside its range, or the compressed payload is too large.
    /// <para><paramref name="rawHeader"/> 超过最大头部长度、<paramref name="rawLength"/> 超出范围，或压缩载荷过大。</para></exception>
    public static byte[] CreatePartitionDataCommand(ReadOnlySpan<byte> rawHeader, uint address, int rawLength, ReadOnlySpan<byte> compressedData) =>
        CreatePartitionDataCommand(HisiUpdatePartitionHeader.ReadFileSequence(rawHeader), address, rawLength, compressedData);

    /// <summary>
    /// Creates the reboot command (<c>0x0A</c>).
    /// <para>创建重启命令（<c>0x0A</c>）。</para>
    /// </summary>
    /// <returns>The complete standard frame. <para>完整的标准帧。</para></returns>
    public static byte[] CreateRebootCommand() => HisiUpdateFrameCodec.EncodeFrame([HisiUpdateConstants.RebootOpcode]);

    /// <summary>
    /// Creates the force-reboot command (<c>0x32</c>).
    /// <para>创建强制重启命令（<c>0x32</c>）。</para>
    /// </summary>
    /// <returns>The complete standard frame. <para>完整的标准帧。</para></returns>
    public static byte[] CreateForceRebootCommand() => HisiUpdateFrameCodec.EncodeFrame([HisiUpdateConstants.ForceRebootOpcode]);

    internal static byte[] CreatePartitionDataCommand(uint fileSequence, uint address, int rawLength, ReadOnlySpan<byte> compressedData)
    {
        if (rawLength is <= 0 or > HisiUpdateConstants.PartitionBlockSize)
        {
            throw new ArgumentOutOfRangeException(nameof(rawLength),
                $"The uncompressed block length must be between 1 and {HisiUpdateConstants.PartitionBlockSize} bytes.");
        }

        if (compressedData.IsEmpty)
        {
            throw new ArgumentException("The compressed block must not be empty.", nameof(compressedData));
        }

        if (compressedData.Length > int.MaxValue - 9)
        {
            throw new ArgumentOutOfRangeException(nameof(compressedData), "The compressed block is too large.");
        }

        var payload = new byte[9 + compressedData.Length];
        payload[0] = HisiUpdateConstants.PartitionDataOpcode;
        BinaryPrimitives.WriteUInt32BigEndian(payload.AsSpan(1), unchecked(fileSequence + address));
        BinaryPrimitives.WriteUInt32BigEndian(payload.AsSpan(5), (uint)rawLength);
        compressedData.CopyTo(payload.AsSpan(9));
        return HisiUpdateFrameCodec.EncodeFrame(payload);
    }

    private static byte[] CreatePartitionControlCommand(byte opcode, ReadOnlySpan<byte> rawHeader)
    {
        var normalized = HisiUpdatePartitionHeader.Normalize(rawHeader);
        var payload = new byte[1 + normalized.Length];
        payload[0] = opcode;
        normalized.CopyTo(payload.AsSpan(1));
        return HisiUpdateFrameCodec.EncodeFrame(payload);
    }
}