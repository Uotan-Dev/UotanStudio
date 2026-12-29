namespace UotanStudio.Comm.Protocols.Dfu;

/// <summary>
/// Wire constants shared by the USB DFU 1.0/1.1 and DfuSe protocol layers.
/// <para>USB DFU 1.0/1.1 与 DfuSe 协议层共用的线路常量。</para>
/// </summary>
public static class DfuConstants
{
    /// <summary>Class-interface OUT request type (<c>bmRequestType</c> = 0x21).
    /// <para>类接口 OUT 请求类型（<c>bmRequestType</c> = 0x21）。</para></summary>
    public const byte RequestTypeOut = 0x21;

    /// <summary>Class-interface IN request type (<c>bmRequestType</c> = 0xA1).
    /// <para>类接口 IN 请求类型（<c>bmRequestType</c> = 0xA1）。</para></summary>
    public const byte RequestTypeIn = 0xA1;

    /// <summary>Standard device-to-host request type used to read the functional descriptor (<c>bmRequestType</c> = 0x81).
    /// <para>用于读取功能描述符的标准设备到主机请求类型（<c>bmRequestType</c> = 0x81）。</para></summary>
    public const byte StandardDeviceInRequestType = 0x81;

    /// <summary>Standard <c>GET_DESCRIPTOR</c> request code.
    /// <para>标准 <c>GET_DESCRIPTOR</c> 请求码。</para></summary>
    public const byte StandardGetDescriptorRequest = 0x06;

    /// <summary>DFU functional descriptor type (<c>bDescriptorType</c> = 0x21).
    /// <para>DFU 功能描述符类型（<c>bDescriptorType</c> = 0x21）。</para></summary>
    public const byte FunctionalDescriptorType = 0x21;

    /// <summary>Minimum DFU functional descriptor length (DFU 1.0 layout).
    /// <para>DFU 功能描述符的最小长度（DFU 1.0 布局）。</para></summary>
    public const int FunctionalDescriptorMinimumLength = 7;

    /// <summary>DFU functional descriptor length carrying <c>bcdDFUVersion</c> (DFU 1.1 layout).
    /// <para>携带 <c>bcdDFUVersion</c> 的 DFU 功能描述符长度（DFU 1.1 布局）。</para></summary>
    public const int FunctionalDescriptorVersionLength = 9;

    /// <summary>DFU 1.0 version code.
    /// <para>DFU 1.0 版本码。</para></summary>
    public const ushort Dfu10Version = 0x0100;

    /// <summary>DFU 1.1 version code.
    /// <para>DFU 1.1 版本码。</para></summary>
    public const ushort Dfu11Version = 0x0110;

    /// <summary>DfuSe 1.1a version code (<c>bcdDFUVersion</c>).
    /// <para>DfuSe 1.1a 版本码（<c>bcdDFUVersion</c>）。</para></summary>
    public const ushort DfuSeVersion = 0x011A;

    /// <summary>Default block size when no functional descriptor or explicit option supplies one.
    /// <para>没有功能描述符或显式选项提供分块大小时使用的默认块大小。</para></summary>
    public const int DefaultTransferSize = 4096;

    /// <summary>Largest transfer size a single control transfer can carry (<c>wLength</c> is 16-bit).
    /// <para>单次控制传输可携带的最大传输大小（<c>wLength</c> 为 16 位）。</para></summary>
    public const int MaximumTransferSize = 0xFFFF;

    /// <summary>Default timeout for one DFU control request in milliseconds.
    /// <para>单次 DFU 控制请求的默认超时（毫秒）。</para></summary>
    public const int DefaultRequestTimeoutMilliseconds = 5000;

    /// <summary>Default upper bound on status polls for one wait operation.
    /// <para>单次等待操作的状态轮询默认上限。</para></summary>
    public const int DefaultMaximumPollAttempts = 100;

    /// <summary>Default cap on a single <c>bwPollTimeout</c> delay in milliseconds.
    /// <para>单次 <c>bwPollTimeout</c> 延迟的默认上限（毫秒）。</para></summary>
    public const int DefaultMaximumPollTimeoutMilliseconds = 10000;

    /// <summary>Default pause between manifestation status polls when the device reports no poll timeout.
    /// <para>设备未报告轮询超时时，manifestation 状态轮询之间的默认暂停（毫秒）。</para></summary>
    public const int DefaultManifestRetryDelayMilliseconds = 100;

    /// <summary>Default upper bound on bytes one upload call may buffer.
    /// <para>单次上传调用可缓冲字节数的默认上限。</para></summary>
    public const int DefaultMaximumTransferLength = 64 * 1024 * 1024;

    /// <summary><c>DFU_GETSTATUS</c> reply length in bytes.
    /// <para><c>DFU_GETSTATUS</c> 应答长度（字节）。</para></summary>
    public const int GetStatusLength = 6;

    /// <summary>DFU file suffix length in bytes.
    /// <para>DFU 文件后缀长度（字节）。</para></summary>
    public const int DfuSuffixLength = 16;

    /// <summary>Length of the trailing CRC field inside the DFU suffix.
    /// <para>DFU 后缀中末尾 CRC 字段的长度。</para></summary>
    public const int DfuSuffixCrcLength = 4;

    /// <summary>Offset of the <c>ucDfuSignature</c> ("UFD") inside the DFU suffix.
    /// <para>DFU 后缀中 <c>ucDfuSignature</c>（"UFD"）的偏移。</para></summary>
    public const int DfuSuffixSignatureOffset = 8;

    /// <summary>Offset of <c>bLength</c> inside the DFU suffix.
    /// <para>DFU 后缀中 <c>bLength</c> 的偏移。</para></summary>
    public const int DfuSuffixLengthOffset = 11;

    /// <summary>Length of the TI LMDFU prefix in bytes.
    /// <para>TI LMDFU 前缀长度（字节）。</para></summary>
    public const int LmdfuPrefixLength = 8;

    /// <summary>Length of the NXP LPC unencrypted DFU prefix in bytes.
    /// <para>NXP LPC 未加密 DFU 前缀长度（字节）。</para></summary>
    public const int LpcDfuPrefixLength = 16;

    /// <summary>DfuSe special command opcode for <c>SET_ADDRESS</c> (address pointer).
    /// <para>DfuSe <c>SET_ADDRESS</c>（地址指针）特殊命令操作码。</para></summary>
    public const byte DfuSeSetAddress = 0x21;

    /// <summary>DfuSe special command opcode for <c>ERASE_PAGE</c> and <c>MASS_ERASE</c>.
    /// <para>DfuSe <c>ERASE_PAGE</c> 与 <c>MASS_ERASE</c> 特殊命令操作码。</para></summary>
    public const byte DfuSeErase = 0x41;

    /// <summary>DfuSe <c>READ_UNPROTECT</c> command byte.
    /// <para>DfuSe <c>READ_UNPROTECT</c> 命令字节。</para></summary>
    public const byte DfuSeReadUnprotect = 0x92;

    /// <summary>DfuSe data block number used for the first data <c>DFU_DNLOAD</c> after <c>SET_ADDRESS</c>.
    /// <para><c>SET_ADDRESS</c> 之后第一个数据 <c>DFU_DNLOAD</c> 使用的 DfuSe 块号。</para></summary>
    public const ushort DfuSeDataTransaction = 2;

    /// <summary>Length of a five-byte DfuSe address frame (opcode plus little-endian address).
    /// <para>五字节 DfuSe 地址帧长度（操作码加小端地址）。</para></summary>
    public const int DfuSeAddressFrameLength = 5;
}