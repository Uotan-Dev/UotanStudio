using System.Buffers.Binary;
using System.Diagnostics.CodeAnalysis;

namespace UotanStudio.Comm.Protocols.Dfu;

/// <summary>
/// Parsed DFU functional descriptor (type 0x21): attributes, detach timeout, transfer size and DFU version.
/// <para>已解析的 DFU 功能描述符（类型 0x21）：属性、分离超时、传输大小与 DFU 版本。</para>
/// </summary>
public sealed record DfuFunctionalDescriptor
{
    /// <summary>Gets the <c>bLength</c> of the descriptor, 7 for DFU 1.0 and 9 for DFU 1.1.
    /// <para>获取描述符的 <c>bLength</c>，DFU 1.0 为 7，DFU 1.1 为 9。</para></summary>
    public byte Length { get; init; }

    /// <summary>Gets the <c>bmAttributes</c> byte: bit 0 download, bit 1 upload, bit 2 manifestation tolerant, bit 3 will detach.
    /// <para>获取 <c>bmAttributes</c> 字节：bit 0 下载、bit 1 上传、bit 2 容忍生效过程、bit 3 将分离。</para></summary>
    public byte Attributes { get; init; }

    /// <summary>Gets <c>wDetachTimeOut</c> in milliseconds.
    /// <para>获取 <c>wDetachTimeOut</c>（毫秒）。</para></summary>
    public ushort DetachTimeoutMilliseconds { get; init; }

    /// <summary>Gets <c>wTransferSize</c>, the largest payload one control transfer accepts; zero when the device did not declare one.
    /// <para>获取 <c>wTransferSize</c>，即单次控制传输接受的最大负载；设备未声明时为零。</para></summary>
    public ushort TransferSize { get; init; }

    /// <summary>Gets <c>bcdDFUVersion</c>, or <see langword="null"/> for a seven-byte DFU 1.0 descriptor.
    /// <para>获取 <c>bcdDFUVersion</c>；七字节 DFU 1.0 描述符为 <see langword="null"/>。</para></summary>
    public ushort? BcdDfuVersion { get; init; }

    /// <summary>Gets whether the device accepts <c>DFU_DNLOAD</c> (bit 0).
    /// <para>获取设备是否接受 <c>DFU_DNLOAD</c>（bit 0）。</para></summary>
    public bool CanDownload => (Attributes & 0x01) != 0;

    /// <summary>Gets whether the device accepts <c>DFU_UPLOAD</c> (bit 1).
    /// <para>获取设备是否接受 <c>DFU_UPLOAD</c>（bit 1）。</para></summary>
    public bool CanUpload => (Attributes & 0x02) != 0;

    /// <summary>Gets whether the device tolerates manifestation before the USB reset (bit 2).
    /// <para>获取设备是否容忍在 USB 复位前完成生效过程（bit 2）。</para></summary>
    public bool ManifestationTolerant => (Attributes & 0x04) != 0;

    /// <summary>Gets whether the device detaches from the bus after manifestation (bit 3).
    /// <para>获取设备在生效过程后是否从总线分离（bit 3）。</para></summary>
    public bool WillDetach => (Attributes & 0x08) != 0;

    /// <summary>Gets whether <c>bcdDFUVersion</c> is the DfuSe 1.1a version code <see cref="DfuConstants.DfuSeVersion"/>.
    /// <para>获取 <c>bcdDFUVersion</c> 是否为 DfuSe 1.1a 版本码 <see cref="DfuConstants.DfuSeVersion"/>。</para></summary>
    public bool IsDfuSe => BcdDfuVersion == DfuConstants.DfuSeVersion;

    /// <summary>Parses a DFU functional descriptor from a byte buffer starting with its <c>bLength</c> and <c>bDescriptorType</c>.
    /// <para>从以其 <c>bLength</c> 与 <c>bDescriptorType</c> 开头的字节缓冲区解析 DFU 功能描述符。</para>
    /// </summary>
    /// <param name="data">Descriptor bytes, at least seven for DFU 1.0 or nine for DFU 1.1.
    /// <para>描述符字节，DFU 1.0 至少七个，DFU 1.1 至少九个。</para></param>
    /// <returns>The parsed descriptor. <para>解析出的描述符。</para></returns>
    /// <exception cref="DfuProtocolException">The buffer is too short, the type is not 0x21, or the length field is invalid.
    /// <para>缓冲区过短、类型不是 0x21 或长度字段无效。</para></exception>
    public static DfuFunctionalDescriptor Parse(ReadOnlySpan<byte> data)
        => TryParse(data, out var descriptor)
            ? descriptor
            : throw new DfuProtocolException("The DFU functional descriptor is truncated or malformed.");

    /// <summary>Attempts to parse a DFU functional descriptor; a seven-byte descriptor omits the version field.
    /// <para>尝试解析 DFU 功能描述符；七字节描述符不含版本字段。</para>
    /// </summary>
    /// <param name="data">Descriptor bytes. <para>描述符字节。</para></param>
    /// <param name="descriptor">Receives the parsed descriptor; <see langword="null"/> on failure.
    /// <para>接收解析出的描述符；失败时为 <see langword="null"/>。</para></param>
    /// <returns><see langword="true"/> when a well-formed descriptor was parsed. <para>成功解析出合法描述符时为 <see langword="true"/>。</para></returns>
    public static bool TryParse(ReadOnlySpan<byte> data, [NotNullWhen(true)] out DfuFunctionalDescriptor? descriptor)
    {
        descriptor = null;
        if (data.Length < 2 || data[1] != DfuConstants.FunctionalDescriptorType)
        {
            return false;
        }

        var length = data[0];
        if (length < DfuConstants.FunctionalDescriptorMinimumLength || length > data.Length)
        {
            return false;
        }

        if (length is not 7 && length < DfuConstants.FunctionalDescriptorVersionLength)
        {
            return false;
        }

        var attributes = data[2];
        var detachTimeout = BinaryPrimitives.ReadUInt16LittleEndian(data[3..]);
        var transferSize = BinaryPrimitives.ReadUInt16LittleEndian(data[5..]);
        ushort? version = length >= DfuConstants.FunctionalDescriptorVersionLength
            ? BinaryPrimitives.ReadUInt16LittleEndian(data[7..])
            : null;
        descriptor = new DfuFunctionalDescriptor
        {
            Length = length,
            Attributes = attributes,
            DetachTimeoutMilliseconds = detachTimeout,
            TransferSize = transferSize,
            BcdDfuVersion = version
        };
        return true;
    }
}