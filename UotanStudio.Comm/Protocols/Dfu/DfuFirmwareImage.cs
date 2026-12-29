using System.Buffers.Binary;
using UotanStudio.Hash.Crc32Register;

namespace UotanStudio.Comm.Protocols.Dfu;

/// <summary>
/// Policy for the optional sixteen-byte DFU suffix at the end of a firmware file.
/// <para>固件文件末尾可选十六字节 DFU 后缀的处理策略。</para>
/// </summary>
public enum DfuSuffixPolicy
{
    /// <summary>Strip a valid suffix when present; accept files without one. <para>存在合法后缀时剥离；无后缀文件也接受。</para></summary>
    Optional,

    /// <summary>Require a valid suffix; a file without one is rejected. <para>必须存在合法后缀；无后缀文件被拒绝。</para></summary>
    Required,

    /// <summary>Reject a file that carries a suffix. <para>携带后缀的文件被拒绝。</para></summary>
    Forbidden
}

/// <summary>
/// Prefix formats recognized in front of a firmware payload.
/// <para>固件负载之前可识别的前缀格式。</para>
/// </summary>
public enum DfuPrefixKind
{
    /// <summary>No recognized prefix. <para>无已识别前缀。</para></summary>
    None,

    /// <summary>Eight-byte TI LMDFU prefix carrying a payload length and a 1 KiB-page address.
    /// <para>八字节 TI LMDFU 前缀，携带负载长度与以 1 KiB 为页的地址。</para></summary>
    Lmdfu,

    /// <summary>Sixteen-byte NXP LPC unencrypted DFU prefix. <para>十六字节 NXP LPC 未加密 DFU 前缀。</para></summary>
    LpcDfuUnencrypted
}

/// <summary>
/// The parsed DFU file suffix: device identity, DFU version, suffix length and the stored CRC.
/// <para>已解析的 DFU 文件后缀：设备身份、DFU 版本、后缀长度与存储的 CRC。</para>
/// </summary>
public sealed record DfuSuffix
{
    /// <summary>Gets <c>bcdDevice</c>. <para>获取 <c>bcdDevice</c>。</para></summary>
    public ushort DeviceVersion { get; init; }

    /// <summary>Gets <c>idProduct</c>. <para>获取 <c>idProduct</c>。</para></summary>
    public ushort ProductId { get; init; }

    /// <summary>Gets <c>idVendor</c>. <para>获取 <c>idVendor</c>。</para></summary>
    public ushort VendorId { get; init; }

    /// <summary>Gets <c>bcdDFU</c>: 0x0100 for DFU 1.0, 0x0110 for DFU 1.1 and 0x011A for DfuSe.
    /// <para>获取 <c>bcdDFU</c>：DFU 1.0 为 0x0100，DFU 1.1 为 0x0110，DfuSe 为 0x011A。</para></summary>
    public ushort DfuVersion { get; init; }

    /// <summary>Gets <c>bLength</c> from the suffix; valid suffixes declare at least 16.
    /// <para>获取后缀中的 <c>bLength</c>；合法后缀声明至少 16。</para></summary>
    public byte Length { get; init; }

    /// <summary>Gets the stored <c>dwCRC</c> that matched the computed CRC. <para>获取与计算值匹配的存储 <c>dwCRC</c>。</para></summary>
    public uint Crc { get; init; }

    /// <summary>Computes the DFU suffix CRC over everything except the trailing four CRC bytes: reflected CRC-32 with seed 0xFFFF_FFFF and no final XOR.
    /// <para>对除末尾四字节 CRC 外的全部字节计算 DFU 后缀 CRC：反射式 CRC-32，初值 0xFFFF_FFFF，无最终异或。</para>
    /// </summary>
    /// <param name="firmware">A buffer ending in the four-byte CRC field; at least four bytes. <para>以四字节 CRC 字段结尾的缓冲区；至少四字节。</para></param>
    /// <returns>The CRC register value over the preceding bytes. <para>对前置字节计算的 CRC 寄存器值。</para></returns>
    /// <exception cref="ArgumentException">The buffer is shorter than four bytes. <para>缓冲区短于四字节。</para></exception>
    public static uint ComputeCrc(ReadOnlySpan<byte> firmware)
    {
        if (firmware.Length < DfuConstants.DfuSuffixCrcLength)
        {
            throw new ArgumentException("The DFU suffix CRC covers at least four bytes.", nameof(firmware));
        }

        return Crc32Register.Compute(firmware[..^DfuConstants.DfuSuffixCrcLength], 0xFFFF_FFFF);
    }

    /// <summary>Reads a valid DFU suffix whose signature is "UFD", whose length is at least 16 and whose CRC matches.
    /// <para>读取签名 "UFD"、长度至少 16 且 CRC 匹配的合法 DFU 后缀。</para>
    /// </summary>
    /// <param name="firmware">The complete firmware file bytes. <para>完整固件文件字节。</para></param>
    /// <param name="suffix">Receives the parsed suffix, or <see langword="null"/> when absent or invalid.
    /// <para>接收解析出的后缀；缺失或无效时为 <see langword="null"/>。</para></param>
    /// <returns><see langword="true"/> only when signature, length and CRC are all valid. <para>仅当签名、长度与 CRC 全部合法时为 <see langword="true"/>。</para></returns>
    public static bool TryRead(ReadOnlySpan<byte> firmware, out DfuSuffix? suffix)
    {
        suffix = null;
        if (firmware.Length < DfuConstants.DfuSuffixLength)
        {
            return false;
        }

        var tail = firmware[^DfuConstants.DfuSuffixLength..];
        if (tail[DfuConstants.DfuSuffixSignatureOffset] != (byte)'U'
            || tail[DfuConstants.DfuSuffixSignatureOffset + 1] != (byte)'F'
            || tail[DfuConstants.DfuSuffixSignatureOffset + 2] != (byte)'D')
        {
            return false;
        }

        var length = tail[DfuConstants.DfuSuffixLengthOffset];
        if (length < DfuConstants.DfuSuffixLength)
        {
            return false;
        }

        var storedCrc = BinaryPrimitives.ReadUInt32LittleEndian(tail[12..]);
        if (storedCrc != ComputeCrc(firmware))
        {
            return false;
        }

        suffix = new DfuSuffix
        {
            DeviceVersion = BinaryPrimitives.ReadUInt16LittleEndian(tail),
            ProductId = BinaryPrimitives.ReadUInt16LittleEndian(tail[2..]),
            VendorId = BinaryPrimitives.ReadUInt16LittleEndian(tail[4..]),
            DfuVersion = BinaryPrimitives.ReadUInt16LittleEndian(tail[6..]),
            Length = length,
            Crc = storedCrc
        };
        return true;
    }
}

/// <summary>
/// A firmware byte buffer with its validated DFU suffix and optional prefix resolved into a payload window.
/// <para>已解析合法 DFU 后缀与可选前缀并得到负载窗口的固件字节缓冲区。</para>
/// </summary>
public sealed record DfuFirmwareImage
{
    /// <summary>Gets the payload bytes after the prefix and before the suffix; the same array backing the parsed file.
    /// <para>获取前缀之后、后缀之前的负载字节；与解析输入共享同一底层数组。</para></summary>
    public ReadOnlyMemory<byte> Payload { get; init; }

    /// <summary>Gets the parsed DFU suffix, or <see langword="null"/> when the file has none.
    /// <para>获取解析出的 DFU 后缀；文件无后缀时为 <see langword="null"/>。</para></summary>
    public DfuSuffix? Suffix { get; init; }

    /// <summary>Gets the recognized prefix kind. <para>获取已识别的前缀类型。</para></summary>
    public DfuPrefixKind PrefixKind { get; init; }

    /// <summary>Gets the prefix length in bytes, zero when none was recognized.
    /// <para>获取前缀字节长度；未识别时为 0。</para></summary>
    public int PrefixLength { get; init; }

    /// <summary>Gets the LMDFU load address when <see cref="PrefixKind"/> is <see cref="DfuPrefixKind.Lmdfu"/>, otherwise <see langword="null"/>.
    /// <para>当 <see cref="PrefixKind"/> 为 <see cref="DfuPrefixKind.Lmdfu"/> 时获取 LMDFU 加载地址，否则为 <see langword="null"/>。</para></summary>
    public uint? LmdfuAddress { get; init; }

    /// <summary>
    /// Parses a firmware file: validates the trailing DFU suffix according to <paramref name="suffixPolicy"/> and,
    /// when requested, recognizes a TI LMDFU or NXP LPC prefix.
    /// <para>解析固件文件：按 <paramref name="suffixPolicy"/> 校验末尾 DFU 后缀，并在请求时识别 TI LMDFU 或 NXP LPC 前缀。</para>
    /// </summary>
    /// <remarks>
    /// The signature is the three bytes "UFD" at suffix offset 8 and the CRC covers every byte before the trailing
    /// four. A suffix whose signature or length is present but whose CRC
    /// does not match is always rejected. Prefix recognition is opt-in because its heuristics can match arbitrary
    /// payload bytes.
    /// <para>签名是后缀偏移 8 处的三字节 "UFD"，CRC 覆盖末尾四字节之前的全部字节。
    /// 签名或长度存在但 CRC 不匹配的后缀始终被拒绝。前缀识别需显式开启，因为其启发式规则
    /// 可能匹配任意负载字节。</para>
    /// </remarks>
    /// <param name="firmware">Complete file bytes. <para>完整文件字节。</para></param>
    /// <param name="suffixPolicy">How to treat the DFU suffix. <para>如何处理 DFU 后缀。</para></param>
    /// <param name="detectPrefix">Whether to recognize a TI LMDFU or NXP LPC prefix. <para>是否识别 TI LMDFU 或 NXP LPC 前缀。</para></param>
    /// <returns>The payload window, suffix and prefix facts. <para>负载窗口、后缀与前缀信息。</para></returns>
    /// <exception cref="ArgumentNullException"><paramref name="firmware"/> is <see langword="null"/>.</exception>
    /// <exception cref="InvalidDataException">The suffix violates the policy, its CRC mismatches, or the payload is empty.</exception>
    public static DfuFirmwareImage Parse(byte[] firmware, DfuSuffixPolicy suffixPolicy = DfuSuffixPolicy.Optional, bool detectPrefix = false)
    {
        ArgumentNullException.ThrowIfNull(firmware);
        var suffixLength = 0;
        DfuSuffix? suffix = null;
        if (firmware.Length >= DfuConstants.DfuSuffixLength)
        {
            var tail = firmware.AsSpan(firmware.Length - DfuConstants.DfuSuffixLength);
            var hasSignature = tail[DfuConstants.DfuSuffixSignatureOffset] == (byte)'U'
                && tail[DfuConstants.DfuSuffixSignatureOffset + 1] == (byte)'F'
                && tail[DfuConstants.DfuSuffixSignatureOffset + 2] == (byte)'D';
            var declaredLength = tail[DfuConstants.DfuSuffixLengthOffset];
            if (hasSignature && declaredLength >= DfuConstants.DfuSuffixLength)
            {
                if (!DfuSuffix.TryRead(firmware, out suffix))
                {
                    throw new InvalidDataException("The DFU suffix CRC does not match the file contents.");
                }

                suffixLength = DfuConstants.DfuSuffixLength;
            }
        }

        if (suffixPolicy == DfuSuffixPolicy.Required && suffix is null)
        {
            throw new InvalidDataException("A valid DFU suffix is required but the file has none.");
        }

        if (suffixPolicy == DfuSuffixPolicy.Forbidden && suffix is not null)
        {
            throw new InvalidDataException("The file carries a DFU suffix but the policy forbids one.");
        }

        var prefixLength = 0;
        var prefixKind = DfuPrefixKind.None;
        uint? lmdfuAddress = null;
        if (detectPrefix)
        {
            var bodyLength = firmware.Length - suffixLength;
            if (bodyLength >= DfuConstants.LmdfuPrefixLength
                && firmware[0] == 0x01
                && firmware[1] == 0x00)
            {
                var declaredPayload = BinaryPrimitives.ReadUInt32LittleEndian(firmware.AsSpan(4));
                if (declaredPayload == (uint)(bodyLength - DfuConstants.LmdfuPrefixLength))
                {
                    prefixKind = DfuPrefixKind.Lmdfu;
                    prefixLength = DfuConstants.LmdfuPrefixLength;
                    lmdfuAddress = 1024u * BinaryPrimitives.ReadUInt16LittleEndian(firmware.AsSpan(2));
                }
            }
            else if (bodyLength >= DfuConstants.LpcDfuPrefixLength
                && (firmware[0] & 0x3F) == 0x1A
                && (firmware[1] & 0x3F) == 0x3F)
            {
                prefixKind = DfuPrefixKind.LpcDfuUnencrypted;
                prefixLength = DfuConstants.LpcDfuPrefixLength;
            }
        }

        var payloadLength = firmware.Length - prefixLength - suffixLength;
        if (payloadLength <= 0)
        {
            throw new InvalidDataException("The DFU firmware contains no payload bytes.");
        }

        return new DfuFirmwareImage
        {
            Payload = firmware.AsMemory(prefixLength, payloadLength),
            Suffix = suffix,
            PrefixKind = prefixKind,
            PrefixLength = prefixLength,
            LmdfuAddress = lmdfuAddress
        };
    }
}