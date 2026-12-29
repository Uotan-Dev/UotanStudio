using System.Buffers.Binary;
using UotanStudio.Hash.Crc16Xmodem;

namespace UotanStudio.Comm.Protocols.HisiSeboot;

/// <summary>
/// Start marker that prefixes every SEBOOT channel frame.
/// <para>每个 SEBOOT 通道帧前缀的起始标记。</para>
/// </summary>
public enum HisiSebootStartFlag : uint
{
    /// <summary>Current marker <c>0xDEADBEEF</c>, encoded little-endian as EF BE AD DE.
    /// <para>当前标记 <c>0xDEADBEEF</c>，按小端编码为 EF BE AD DE。</para></summary>
    Current = 0xDEADBEEF,
    /// <summary>Legacy marker <c>0xF5E6D7C8</c>, encoded little-endian as C8 D7 E6 F5.
    /// <para>旧标记 <c>0xF5E6D7C8</c>，按小端编码为 C8 D7 E6 F5。</para></summary>
    Legacy = 0xF5E6D7C8,
}

/// <summary>
/// Command or response type carried in the byte after the frame length.
/// <para>位于帧长之后字节中的命令或响应类型。</para>
/// </summary>
public enum HisiSebootFrameType : byte
{
    /// <summary>Handshake sent while the target runs ROM boot. <para>目标运行 ROM 启动时发送的握手。</para></summary>
    HandshakeRom = 0xF0,
    /// <summary>Handshake sent while the target runs the loader. <para>目标运行加载器时发送的握手。</para></summary>
    HandshakeLoader = 0x0F,
    /// <summary>Device acknowledgement frame. <para>设备确认帧。</para></summary>
    Acknowledge = 0xE1,
    /// <summary>Flash image download command. <para>闪存镜像下载命令。</para></summary>
    FlashDownload = 0xD2,
    /// <summary>OTP/eFuse image download command. <para>OTP/eFuse 镜像下载命令。</para></summary>
    OtpDownload = 0xC3,
    /// <summary>eFuse read command. <para>eFuse 读取命令。</para></summary>
    ReadEfuse = 0xA5,
    /// <summary>Hash check command and its hash result response. <para>校验 hash 命令及其 hash 结果响应。</para></summary>
    CheckHash = 0xB5,
    /// <summary>Hash result response carrying the reversed type byte <c>0x4A</c> with inverse <c>0xB5</c>.
    /// <para>携带反向类型字节 <c>0x4A</c> 及其反码 <c>0xB5</c> 的 hash 结果响应。</para></summary>
    CheckHashReversed = 0x4A,
    /// <summary>Memory upload command. <para>内存回传命令。</para></summary>
    Upload = 0xB4,
    /// <summary>Flash lock command. <para>闪存锁定命令。</para></summary>
    Lock = 0x96,
    /// <summary>Device reset command. <para>设备复位命令。</para></summary>
    Reset = 0x87,
    /// <summary>Factory image download command. <para>出厂镜像下载命令。</para></summary>
    FactoryDownload = 0x78,
    /// <summary>Version image download command. <para>版本镜像下载命令。</para></summary>
    VersionDownload = 0x69,
    /// <summary>NV item download command. <para>NV 项下载命令。</para></summary>
    NvDownload = 0x4B,
    /// <summary>Switch to DFU mode command. <para>切换到 DFU 模式命令。</para></summary>
    SwitchDfu = 0x1E,
}

/// <summary>
/// Image layout selector written into the <c>formal</c> byte of a flash download command.
/// <para>写入闪存下载命令 <c>formal</c> 字节的镜像布局选择。</para>
/// </summary>
public enum HisiSebootFlashType : byte
{
    /// <summary>Ordinary flash image. <para>普通闪存镜像。</para></summary>
    Normal = 0,
    /// <summary>ROM image. <para>ROM 镜像。</para></summary>
    Rom = 2,
    /// <summary>eMMC image. <para>eMMC 镜像。</para></summary>
    Emmc = 3,
}

/// <summary>
/// Boot stage a handshake targets.
/// <para>握手所针对的启动阶段。</para>
/// </summary>
public enum HisiSebootBootStage
{
    /// <summary>Boot ROM stage using handshake type <c>0xF0</c>. <para>使用握手类型 <c>0xF0</c> 的 Boot ROM 阶段。</para></summary>
    Rom,
    /// <summary>Loader stage using handshake type <c>0x0F</c>. <para>使用握手类型 <c>0x0F</c> 的加载器阶段。</para></summary>
    Loader,
}

/// <summary>
/// A validated SEBOOT channel frame with a little-endian header and a CRC-16/XMODEM checksum.
/// <para>带有小端头部与 CRC-16/XMODEM 校验和的已校验 SEBOOT 通道帧。</para>
/// </summary>
public sealed class HisiSebootFrame
{
    internal HisiSebootFrame(HisiSebootStartFlag startFlag, HisiSebootFrameType type, byte[] payload, ushort checksum)
    {
        StartFlag = startFlag;
        Type = type;
        Payload = payload;
        Checksum = checksum;
    }

    /// <summary>Gets the frame start marker. <para>获取帧起始标记。</para></summary>
    public HisiSebootStartFlag StartFlag { get; }

    /// <summary>Gets the frame type byte. <para>获取帧类型字节。</para></summary>
    public HisiSebootFrameType Type { get; }

    /// <summary>Gets the payload copied out of the frame, excluding header and checksum.
    /// <para>获取从帧中复制的负载，不含头部与校验和。</para></summary>
    public ReadOnlyMemory<byte> Payload { get; }

    /// <summary>Gets the little-endian frame checksum. <para>获取小端帧校验和。</para></summary>
    public ushort Checksum { get; }

    /// <summary>Gets the total encoded frame length in bytes. <para>获取编码后的帧总字节长度。</para></summary>
    public int Length => Payload.Length + HisiSebootFrameCodec.HeaderLength + HisiSebootFrameCodec.ChecksumLength;
}

/// <summary>
/// Encodes and decodes SEBOOT channel frames.
/// <para>编解码 SEBOOT 通道帧。</para>
/// </summary>
public static class HisiSebootFrameCodec
{
    /// <summary>Size of the fixed frame header: start marker, length, type and inverse type.
    /// <para>固定帧头部大小：起始标记、长度、类型与反码类型。</para></summary>
    public const int HeaderLength = 8;

    /// <summary>Size of the trailing CRC-16 checksum. <para>尾部 CRC-16 校验和大小。</para></summary>
    public const int ChecksumLength = 2;

    /// <summary>Largest payload the channel accepts: <c>2048</c> bytes.
    /// <para>通道接受的最大负载为 <c>2048</c> 字节。</para></summary>
    public const int MaxPayloadLength = 2048;

    /// <summary>Largest complete frame accepted on the wire. <para>线路上接受的最大完整帧长度。</para></summary>
    public const int MaxFrameLength = HeaderLength + MaxPayloadLength + ChecksumLength;

    /// <summary>Smallest complete frame accepted on the wire, header plus checksum.
    /// <para>线路上接受的最小完整帧长度，即头部加校验和。</para></summary>
    public const int MinFrameLength = HeaderLength + ChecksumLength;

    internal enum ParseStatus
    {
        Incomplete,
        Invalid,
        Success,
    }

    /// <summary>
    /// Computes the CRC-16/XMODEM checksum used by every SEBOOT frame.
    /// <para>计算每个 SEBOOT 帧使用的 CRC-16/XMODEM 校验和。</para>
    /// </summary>
    /// <param name="data">The bytes covered by the checksum, that is the frame without its trailing checksum.
    /// <para>参与校验的字节，即去掉尾部校验和的帧。</para></param>
    /// <returns>The 16-bit checksum written little-endian at the end of the frame.
    /// <para>写入帧末尾的小端 16 位校验和。</para></returns>
    public static ushort ComputeChecksum(ReadOnlySpan<byte> data) => Crc16Xmodem.Compute(data);

    /// <summary>
    /// Encodes one frame with the little-endian start marker and length, inverted type byte and CRC checksum.
    /// <para>编码一个带小端起始标记与长度、类型反码字节及 CRC 校验和的帧。</para>
    /// </summary>
    /// <param name="startFlag">The start marker matching the target chip. <para>与目标芯片匹配的起始标记。</para></param>
    /// <param name="type">The frame type; its complement is written after it.
    /// <para>帧类型；其后写入其反码。</para></param>
    /// <param name="payload">Frame payload, at most <see cref="MaxPayloadLength"/> bytes.
    /// <para>帧负载，最多 <see cref="MaxPayloadLength"/> 字节。</para></param>
    /// <returns>The complete frame bytes. <para>完整的帧字节。</para></returns>
    /// <exception cref="ArgumentOutOfRangeException"><paramref name="payload"/> exceeds
    /// <see cref="MaxPayloadLength"/>. <para><paramref name="payload"/> 超过 <see cref="MaxPayloadLength"/>。</para></exception>
    public static byte[] Encode(HisiSebootStartFlag startFlag, HisiSebootFrameType type, ReadOnlySpan<byte> payload)
    {
        if (payload.Length > MaxPayloadLength)
        {
            throw new ArgumentOutOfRangeException(nameof(payload), payload.Length,
                "A SEBOOT frame payload cannot exceed 2048 bytes.");
        }

        var length = HeaderLength + payload.Length + ChecksumLength;
        var frame = new byte[length];
        BinaryPrimitives.WriteUInt32LittleEndian(frame, (uint)startFlag);
        BinaryPrimitives.WriteUInt16LittleEndian(frame.AsSpan(4), (ushort)length);
        frame[6] = (byte)type;
        frame[7] = unchecked((byte)~frame[6]);
        payload.CopyTo(frame.AsSpan(8));
        var checksum = ComputeChecksum(frame.AsSpan(0, length - ChecksumLength));
        BinaryPrimitives.WriteUInt16LittleEndian(frame.AsSpan(length - ChecksumLength), checksum);
        return frame;
    }

    /// <summary>
    /// Parses the first frame at the start of a buffer.
    /// <para>解析缓冲区开头的第一个帧。</para>
    /// </summary>
    /// <param name="data">Buffered bytes received from the transport. <para>从传输收到的缓冲字节。</para></param>
    /// <param name="frame">The decoded frame when the status is <see cref="ParseStatus.Success"/>.
    /// <para>状态为 <see cref="ParseStatus.Success"/> 时解码出的帧。</para></param>
    /// <param name="consumed">Bytes consumed when the status is <see cref="ParseStatus.Success"/>.
    /// <para>状态为 <see cref="ParseStatus.Success"/> 时消耗的字节数。</para></param>
    /// <returns>The parse status distinguishing incomplete data, invalid bytes and a complete frame.
    /// <para>区分数据不完整、无效字节与完整帧的解析状态。</para></returns>
    public static bool TryDecode(ReadOnlySpan<byte> data, out HisiSebootFrame? frame, out int consumed)
        => Parse(data, out frame, out consumed) == ParseStatus.Success;

    internal static ParseStatus Parse(ReadOnlySpan<byte> data, out HisiSebootFrame? frame, out int consumed)
    {
        frame = null;
        consumed = 0;
        if (data.Length < 4)
        {
            return IsStartFlagPrefix(data) ? ParseStatus.Incomplete : ParseStatus.Invalid;
        }

        var marker = BinaryPrimitives.ReadUInt32LittleEndian(data);
        var startFlag = marker switch
        {
            (uint)HisiSebootStartFlag.Current => HisiSebootStartFlag.Current,
            (uint)HisiSebootStartFlag.Legacy => HisiSebootStartFlag.Legacy,
            _ => (HisiSebootStartFlag?)null,
        };
        if (startFlag is null)
        {
            return ParseStatus.Invalid;
        }

        if (data.Length < 6)
        {
            return ParseStatus.Incomplete;
        }

        var packetSize = BinaryPrimitives.ReadUInt16LittleEndian(data[4..]);
        if (packetSize < MinFrameLength || packetSize > MaxFrameLength)
        {
            return ParseStatus.Invalid;
        }

        if (data.Length < packetSize)
        {
            return ParseStatus.Incomplete;
        }

        if ((byte)(data[6] ^ data[7]) != 0xFF)
        {
            return ParseStatus.Invalid;
        }

        var expected = BinaryPrimitives.ReadUInt16LittleEndian(data[(packetSize - ChecksumLength)..]);
        if (ComputeChecksum(data[..(packetSize - ChecksumLength)]) != expected)
        {
            return ParseStatus.Invalid;
        }

        var payloadLength = packetSize - HeaderLength - ChecksumLength;
        var payload = data.Slice(HeaderLength, payloadLength).ToArray();
        var type = (HisiSebootFrameType)data[6];
        frame = new HisiSebootFrame(startFlag.Value, type, payload, expected);
        consumed = packetSize;
        return ParseStatus.Success;
    }

    private static bool IsStartFlagPrefix(ReadOnlySpan<byte> data)
    {
        if (data.IsEmpty)
        {
            return true;
        }

        ReadOnlySpan<byte> current = [0xEF, 0xBE, 0xAD, 0xDE];
        ReadOnlySpan<byte> legacy = [0xC8, 0xD7, 0xE6, 0xF5];
        var length = Math.Min(data.Length, 4);
        return data[..length].SequenceEqual(current[..length]) || data[..length].SequenceEqual(legacy[..length]);
    }
}

/// <summary>
/// Typed frame builders using SEBOOT field layouts and little-endian encoding.
/// <para>使用 SEBOOT 字段布局及小端编码的类型化帧构建器。</para>
/// </summary>
public static class HisiSebootFrames
{
    /// <summary>
    /// Builds a handshake frame carrying the line configuration.
    /// <para>构建携带线路配置的握手帧。</para>
    /// </summary>
    /// <param name="stage">The boot stage being targeted. <para>目标启动阶段。</para></param>
    /// <param name="startFlag">The frame start marker. <para>帧起始标记。</para></param>
    /// <param name="baudRate">The serial baud rate. <para>串口波特率。</para></param>
    /// <param name="dataBits">The serial data bits. <para>串口数据位。</para></param>
    /// <param name="stopBits">The serial stop bits. <para>串口停止位。</para></param>
    /// <param name="parity">The serial parity code. <para>串口校验码。</para></param>
    /// <param name="flowControl">The serial flow control code. <para>串口流控码。</para></param>
    /// <returns>The 18-byte handshake frame. <para>18 字节握手帧。</para></returns>
    /// <exception cref="ArgumentOutOfRangeException"><paramref name="stage"/> is not defined.
    /// <para><paramref name="stage"/> 未定义。</para></exception>
    public static byte[] Handshake(HisiSebootBootStage stage, HisiSebootStartFlag startFlag = HisiSebootStartFlag.Current,
        uint baudRate = 115200, byte dataBits = 8, byte stopBits = 1, byte parity = 0, byte flowControl = 0)
    {
        var type = stage switch
        {
            HisiSebootBootStage.Rom => HisiSebootFrameType.HandshakeRom,
            HisiSebootBootStage.Loader => HisiSebootFrameType.HandshakeLoader,
            _ => throw new ArgumentOutOfRangeException(nameof(stage), stage, "Unknown HiSilicon SEBOOT boot stage."),
        };
        Span<byte> payload = stackalloc byte[8];
        BinaryPrimitives.WriteUInt32LittleEndian(payload, baudRate);
        payload[4] = dataBits;
        payload[5] = stopBits;
        payload[6] = parity;
        payload[7] = flowControl;
        return HisiSebootFrameCodec.Encode(startFlag, type, payload);
    }

    /// <summary>
    /// Builds a flash image download command.
    /// <para>构建闪存镜像下载命令。</para>
    /// </summary>
    /// <param name="startFlag">The frame start marker. <para>帧起始标记。</para></param>
    /// <param name="address">The flash address. <para>闪存地址。</para></param>
    /// <param name="length">The image length in bytes. <para>镜像字节长度。</para></param>
    /// <param name="eraseSize">The erase size in bytes. <para>擦除字节大小。</para></param>
    /// <param name="format">The image layout. <para>镜像布局。</para></param>
    /// <returns>The 24-byte command frame. <para>24 字节命令帧。</para></returns>
    public static byte[] FlashDownload(HisiSebootStartFlag startFlag, uint address, uint length, uint eraseSize,
        HisiSebootFlashType format = HisiSebootFlashType.Normal)
    {
        Span<byte> payload = stackalloc byte[14];
        BinaryPrimitives.WriteUInt32LittleEndian(payload, address);
        BinaryPrimitives.WriteUInt32LittleEndian(payload[4..], length);
        BinaryPrimitives.WriteUInt32LittleEndian(payload[8..], eraseSize);
        payload[12] = (byte)format;
        payload[13] = unchecked((byte)~payload[12]);
        return HisiSebootFrameCodec.Encode(startFlag, HisiSebootFrameType.FlashDownload, payload);
    }

    /// <summary>
    /// Builds a factory image download command.
    /// <para>构建出厂镜像下载命令。</para>
    /// </summary>
    /// <param name="startFlag">The frame start marker. <para>帧起始标记。</para></param>
    /// <param name="address">The flash address. <para>闪存地址。</para></param>
    /// <param name="length">The image length in bytes. <para>镜像字节长度。</para></param>
    /// <param name="eraseSize">The erase size in bytes. <para>擦除字节大小。</para></param>
    /// <param name="formal">The layout byte; its complement is written next to it.
    /// <para>布局字节；其旁写入其反码。</para></param>
    /// <returns>The 24-byte command frame. <para>24 字节命令帧。</para></returns>
    public static byte[] FactoryDownload(HisiSebootStartFlag startFlag, uint address, uint length, uint eraseSize,
        byte formal = 0)
    {
        Span<byte> payload = stackalloc byte[14];
        BinaryPrimitives.WriteUInt32LittleEndian(payload, address);
        BinaryPrimitives.WriteUInt32LittleEndian(payload[4..], length);
        BinaryPrimitives.WriteUInt32LittleEndian(payload[8..], eraseSize);
        payload[12] = formal;
        payload[13] = unchecked((byte)~payload[12]);
        return HisiSebootFrameCodec.Encode(startFlag, HisiSebootFrameType.FactoryDownload, payload);
    }

    /// <summary>
    /// Builds an OTP/eFuse image download command.
    /// <para>构建 OTP/eFuse 镜像下载命令。</para>
    /// </summary>
    /// <param name="startFlag">The frame start marker. <para>帧起始标记。</para></param>
    /// <param name="length">The image length in bytes. <para>镜像字节长度。</para></param>
    /// <returns>The 14-byte command frame. <para>14 字节命令帧。</para></returns>
    public static byte[] OtpDownload(HisiSebootStartFlag startFlag, uint length)
    {
        Span<byte> payload = stackalloc byte[4];
        BinaryPrimitives.WriteUInt32LittleEndian(payload, length);
        return HisiSebootFrameCodec.Encode(startFlag, HisiSebootFrameType.OtpDownload, payload);
    }

    /// <summary>
    /// Builds an eFuse read command.
    /// <para>构建 eFuse 读取命令。</para>
    /// </summary>
    /// <param name="startFlag">The frame start marker. <para>帧起始标记。</para></param>
    /// <param name="startBit">The first eFuse bit. <para>起始 eFuse 位。</para></param>
    /// <param name="bitWidth">The number of bits to read. <para>要读取的位数。</para></param>
    /// <returns>The 14-byte command frame. <para>14 字节命令帧。</para></returns>
    public static byte[] ReadEfuse(HisiSebootStartFlag startFlag, ushort startBit, ushort bitWidth)
    {
        Span<byte> payload = stackalloc byte[4];
        BinaryPrimitives.WriteUInt16LittleEndian(payload, startBit);
        BinaryPrimitives.WriteUInt16LittleEndian(payload[2..], bitWidth);
        return HisiSebootFrameCodec.Encode(startFlag, HisiSebootFrameType.ReadEfuse, payload);
    }

    /// <summary>
    /// Builds a hash check request command.
    /// <para>构建校验 hash 请求命令。</para>
    /// </summary>
    /// <param name="startFlag">The frame start marker. <para>帧起始标记。</para></param>
    /// <param name="address">The flash address. <para>闪存地址。</para></param>
    /// <param name="length">The region length in bytes. <para>区域字节长度。</para></param>
    /// <param name="option">The reserved option word. <para>保留选项字。</para></param>
    /// <returns>The 22-byte command frame. <para>22 字节命令帧。</para></returns>
    public static byte[] CheckHashRequest(HisiSebootStartFlag startFlag, uint address, uint length, uint option = 0)
    {
        Span<byte> payload = stackalloc byte[12];
        BinaryPrimitives.WriteUInt32LittleEndian(payload, option);
        BinaryPrimitives.WriteUInt32LittleEndian(payload[4..], length);
        BinaryPrimitives.WriteUInt32LittleEndian(payload[8..], address);
        return HisiSebootFrameCodec.Encode(startFlag, HisiSebootFrameType.CheckHash, payload);
    }

    /// <summary>
    /// Builds a hash check response carrying the 32-byte SHA-256 value.
    /// <para>构建携带 32 字节 SHA-256 值的校验 hash 响应。</para>
    /// </summary>
    /// <param name="startFlag">The frame start marker. <para>帧起始标记。</para></param>
    /// <param name="hash">The 32-byte hash. <para>32 字节 hash。</para></param>
    /// <param name="option">The reserved option word. <para>保留选项字。</para></param>
    /// <returns>The 46-byte response frame. <para>46 字节响应帧。</para></returns>
    /// <exception cref="ArgumentException"><paramref name="hash"/> is not exactly 32 bytes.
    /// <para><paramref name="hash"/> 不是恰好 32 字节。</para></exception>
    public static byte[] CheckHashResult(HisiSebootStartFlag startFlag, ReadOnlySpan<byte> hash, uint option = 0)
    {
        if (hash.Length != 32)
        {
            throw new ArgumentException("A HiSilicon SEBOOT hash result carries exactly 32 bytes.", nameof(hash));
        }

        Span<byte> payload = stackalloc byte[36];
        BinaryPrimitives.WriteUInt32LittleEndian(payload, option);
        hash.CopyTo(payload[4..]);
        return HisiSebootFrameCodec.Encode(startFlag, HisiSebootFrameType.CheckHash, payload);
    }

    /// <summary>
    /// Builds a memory upload command.
    /// <para>构建内存回传命令。</para>
    /// </summary>
    /// <param name="startFlag">The frame start marker. <para>帧起始标记。</para></param>
    /// <param name="address">The source address. <para>源地址。</para></param>
    /// <param name="length">The byte count. <para>字节数。</para></param>
    /// <returns>The 18-byte command frame. <para>18 字节命令帧。</para></returns>
    public static byte[] Upload(HisiSebootStartFlag startFlag, uint address, uint length)
    {
        Span<byte> payload = stackalloc byte[8];
        BinaryPrimitives.WriteUInt32LittleEndian(payload, length);
        BinaryPrimitives.WriteUInt32LittleEndian(payload[4..], address);
        return HisiSebootFrameCodec.Encode(startFlag, HisiSebootFrameType.Upload, payload);
    }

    /// <summary>
    /// Builds a flash lock command.
    /// <para>构建闪存锁定命令。</para>
    /// </summary>
    /// <param name="startFlag">The frame start marker. <para>帧起始标记。</para></param>
    /// <param name="parameter">The lock parameter. <para>锁定参数。</para></param>
    /// <returns>The 12-byte command frame. <para>12 字节命令帧。</para></returns>
    public static byte[] Lock(HisiSebootStartFlag startFlag, ushort parameter = 0)
    {
        Span<byte> payload = stackalloc byte[2];
        BinaryPrimitives.WriteUInt16LittleEndian(payload, parameter);
        return HisiSebootFrameCodec.Encode(startFlag, HisiSebootFrameType.Lock, payload);
    }

    /// <summary>
    /// Builds a device reset command.
    /// <para>构建设备复位命令。</para>
    /// </summary>
    /// <param name="startFlag">The frame start marker. <para>帧起始标记。</para></param>
    /// <param name="parameter">The reset parameter. <para>复位参数。</para></param>
    /// <returns>The 12-byte command frame. <para>12 字节命令帧。</para></returns>
    public static byte[] Reset(HisiSebootStartFlag startFlag, ushort parameter = 0)
    {
        Span<byte> payload = stackalloc byte[2];
        BinaryPrimitives.WriteUInt16LittleEndian(payload, parameter);
        return HisiSebootFrameCodec.Encode(startFlag, HisiSebootFrameType.Reset, payload);
    }

    /// <summary>
    /// Builds a version image download command.
    /// <para>构建版本镜像下载命令。</para>
    /// </summary>
    /// <param name="startFlag">The frame start marker. <para>帧起始标记。</para></param>
    /// <param name="length">The image length in bytes. <para>镜像字节长度。</para></param>
    /// <returns>The 14-byte command frame. <para>14 字节命令帧。</para></returns>
    public static byte[] VersionDownload(HisiSebootStartFlag startFlag, uint length)
    {
        Span<byte> payload = stackalloc byte[4];
        BinaryPrimitives.WriteUInt32LittleEndian(payload, length);
        return HisiSebootFrameCodec.Encode(startFlag, HisiSebootFrameType.VersionDownload, payload);
    }

    /// <summary>
    /// Builds an NV item download command.
    /// <para>构建 NV 项下载命令。</para>
    /// </summary>
    /// <param name="startFlag">The frame start marker. <para>帧起始标记。</para></param>
    /// <param name="address">The item address. <para>项地址。</para></param>
    /// <param name="length">The item length in bytes. <para>项字节长度。</para></param>
    /// <param name="eraseSize">The erase size in bytes. <para>擦除字节大小。</para></param>
    /// <param name="encItemCount">The encrypted item count. <para>加密项数量。</para></param>
    /// <param name="flag">The NV flag word. <para>NV 标志字。</para></param>
    /// <returns>The 26-byte command frame. <para>26 字节命令帧。</para></returns>
    public static byte[] NvDownload(HisiSebootStartFlag startFlag, uint address, uint length, uint eraseSize,
        ushort encItemCount = 0, ushort flag = 0)
    {
        Span<byte> payload = stackalloc byte[16];
        BinaryPrimitives.WriteUInt32LittleEndian(payload, address);
        BinaryPrimitives.WriteUInt32LittleEndian(payload[4..], length);
        BinaryPrimitives.WriteUInt32LittleEndian(payload[8..], eraseSize);
        BinaryPrimitives.WriteUInt16LittleEndian(payload[12..], encItemCount);
        BinaryPrimitives.WriteUInt16LittleEndian(payload[14..], flag);
        return HisiSebootFrameCodec.Encode(startFlag, HisiSebootFrameType.NvDownload, payload);
    }

    /// <summary>
    /// Builds a switch-to-DFU command.
    /// <para>构建切换到 DFU 的命令。</para>
    /// </summary>
    /// <param name="startFlag">The frame start marker. <para>帧起始标记。</para></param>
    /// <param name="flag">The mode flag: <c>0</c> enters DFU, <c>1</c> leaves DFU.
    /// <para>模式标志：<c>0</c> 进入 DFU，<c>1</c> 退出 DFU。</para></param>
    /// <returns>The 12-byte command frame. <para>12 字节命令帧。</para></returns>
    public static byte[] SwitchDfu(HisiSebootStartFlag startFlag, ushort flag = 0)
    {
        Span<byte> payload = stackalloc byte[2];
        BinaryPrimitives.WriteUInt16LittleEndian(payload, flag);
        return HisiSebootFrameCodec.Encode(startFlag, HisiSebootFrameType.SwitchDfu, payload);
    }

    /// <summary>
    /// Builds a device acknowledgement frame.
    /// <para>构建设备确认帧。</para>
    /// </summary>
    /// <param name="startFlag">The frame start marker. <para>帧起始标记。</para></param>
    /// <param name="result">The result byte; <c>0xA5</c> reports failure.
    /// <para>结果字节；<c>0xA5</c> 表示失败。</para></param>
    /// <param name="errorCode">The device error code. <para>设备错误码。</para></param>
    /// <returns>The 12-byte acknowledgement frame. <para>12 字节确认帧。</para></returns>
    public static byte[] Acknowledge(HisiSebootStartFlag startFlag, byte result = 0, byte errorCode = 0)
    {
        Span<byte> payload = stackalloc byte[2];
        payload[0] = result;
        payload[1] = errorCode;
        return HisiSebootFrameCodec.Encode(startFlag, HisiSebootFrameType.Acknowledge, payload);
    }

    /// <summary>
    /// Reads an acknowledgement frame into its result and error code.
    /// <para>从确认帧读取结果与错误码。</para>
    /// </summary>
    /// <param name="frame">A decoded frame. <para>已解码的帧。</para></param>
    /// <param name="result">The result byte. <para>结果字节。</para></param>
    /// <param name="errorCode">The device error code. <para>设备错误码。</para></param>
    /// <returns><see langword="true"/> when the frame is a well-formed acknowledgement.
    /// <para>帧是格式正确的确认帧时为 <see langword="true"/>。</para></returns>
    public static bool TryReadAcknowledge(HisiSebootFrame frame, out byte result, out byte errorCode)
    {
        result = 0;
        errorCode = 0;
        if (frame.Type != HisiSebootFrameType.Acknowledge || frame.Payload.Length != 2)
        {
            return false;
        }

        var payload = frame.Payload.Span;
        result = payload[0];
        errorCode = payload[1];
        return true;
    }

    /// <summary>
    /// Reads a hash result response into its 32-byte digest, accepting both type byte <c>0xB5</c> with inverse
    /// <c>0x4A</c> and the reversed type byte <c>0x4A</c> with inverse <c>0xB5</c>.
    /// <para>从 hash 结果响应读取 32 字节摘要，同时接受类型字节 <c>0xB5</c>（反码 <c>0x4A</c>）与反向类型字节
    /// <c>0x4A</c>（反码 <c>0xB5</c>）。</para>
    /// </summary>
    /// <param name="frame">A decoded frame. <para>已解码的帧。</para></param>
    /// <param name="hash">The 32-byte hash when the frame is a hash result.
    /// <para>帧是 hash 结果时的 32 字节 hash。</para></param>
    /// <returns><see langword="true"/> when the frame carries a hash result.
    /// <para>帧携带 hash 结果时为 <see langword="true"/>。</para></returns>
    public static bool TryReadHashResult(HisiSebootFrame frame, out byte[] hash)
    {
        hash = [];
        if (frame.Type is not (HisiSebootFrameType.CheckHash or HisiSebootFrameType.CheckHashReversed) ||
            frame.Payload.Length != 36)
        {
            return false;
        }

        hash = frame.Payload.Span[4..].ToArray();
        return true;
    }
}