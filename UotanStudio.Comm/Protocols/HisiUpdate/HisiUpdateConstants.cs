namespace UotanStudio.Comm.Protocols.HisiUpdate;

/// <summary>
/// Wire constants and reference timing defaults for the HiSilicon USB Update (DLOAD/UAPP) protocol.
/// <para>麒麟 USB Update（DLOAD/UAPP）协议的线路常量与参考时序默认值。</para>
/// </summary>
public static class HisiUpdateConstants
{
    /// <summary>Frame delimiter byte (<c>0x7E</c>). <para>帧定界字节（<c>0x7E</c>）。</para></summary>
    public const byte FrameDelimiter = 0x7E;

    /// <summary>Escape prefix byte (<c>0x7D</c>). <para>转义前缀字节（<c>0x7D</c>）。</para></summary>
    public const byte EscapeByte = 0x7D;

    /// <summary>Second escape byte for a data <c>0x7E</c> (<c>0x5E</c>). <para>数据 <c>0x7E</c> 的第二个转义字节（<c>0x5E</c>）。</para></summary>
    public const byte EscapedFrameDelimiter = 0x5E;

    /// <summary>Second escape byte for a data <c>0x7D</c> (<c>0x5D</c>). <para>数据 <c>0x7D</c> 的第二个转义字节（<c>0x5D</c>）。</para></summary>
    public const byte EscapedEscapeByte = 0x5D;

    /// <summary>Handshake command opcode (<c>0x26</c>). <para>握手命令操作码（<c>0x26</c>）。</para></summary>
    public const byte HandshakeOpcode = 0x26;

    /// <summary>Package unlock command opcode (<c>0x0B</c>). <para>安装包解锁命令操作码（<c>0x0B</c>）。</para></summary>
    public const byte UnlockOpcode = 0x0B;

    /// <summary>Partition header command opcode (<c>0x41</c>). <para>分区头命令操作码（<c>0x41</c>）。</para></summary>
    public const byte PartitionHeaderOpcode = 0x41;

    /// <summary>Partition tail command opcode (<c>0x43</c>). <para>分区尾命令操作码（<c>0x43</c>）。</para></summary>
    public const byte PartitionTrailerOpcode = 0x43;

    /// <summary>Partition data command opcode (<c>0x0F</c>). <para>分区数据命令操作码（<c>0x0F</c>）。</para></summary>
    public const byte PartitionDataOpcode = 0x0F;

    /// <summary>Reboot command opcode (<c>0x0A</c>). <para>重启命令操作码（<c>0x0A</c>）。</para></summary>
    public const byte RebootOpcode = 0x0A;

    /// <summary>Force-reboot command opcode (<c>0x32</c>). <para>强制重启命令操作码（<c>0x32</c>）。</para></summary>
    public const byte ForceRebootOpcode = 0x32;

    /// <summary>Status byte of a successful device response (<c>0x02</c>). <para>设备成功响应的状态字节（<c>0x02</c>）。</para></summary>
    public const byte SuccessStatus = 0x02;

    /// <summary>Status byte of a device-reported error response (<c>0x03</c>). <para>设备报告错误的响应状态字节（<c>0x03</c>）。</para></summary>
    public const byte DeviceErrorStatus = 0x03;

    /// <summary>Checksum length in bytes appended to every payload. <para>每个载荷后附加的校验和字节数。</para></summary>
    public const int ChecksumLength = 2;

    /// <summary>Required length of a package unlock code in bytes. <para>安装包解锁码的必需字节数。</para></summary>
    public const int UnlockCodeLength = 8;

    /// <summary>Uncompressed partition data block size (<c>0x20000</c> bytes). <para>未压缩分区数据块大小（<c>0x20000</c> 字节）。</para></summary>
    public const int PartitionBlockSize = 0x20000;

    /// <summary>Offset of the file sequence field inside a raw partition header. <para>原始分区头中文件序号字段的偏移。</para></summary>
    public const int FileSequenceOffset = 20;

    /// <summary>Length of the file sequence field inside a raw partition header. <para>原始分区头中文件序号字段的长度。</para></summary>
    public const int FileSequenceLength = 4;

    /// <summary>First raw header byte cleared before the header and tail commands are sent (<c>92</c>). <para>发送分区头与分区尾命令前清零的第一个原始头部字节（<c>92</c>）。</para></summary>
    public const int ZeroedHeaderOffset = 92;

    /// <summary>Number of raw header bytes cleared before the header and tail commands are sent. <para>发送分区头与分区尾命令前清零的原始头部字节数。</para></summary>
    public const int ZeroedHeaderLength = 2;

    /// <summary>Largest raw partition header accepted by this protocol core (16 MiB). <para>本协议核心接受的最大原始分区头（16 MiB）。</para></summary>
    public const int MaximumHeaderBytes = 16 * 1024 * 1024;

    /// <summary>Largest single transport write request in bytes (<c>0x10000</c>). <para>单次传输写入请求的最大字节数（<c>0x10000</c>）。</para></summary>
    public const int MaximumWriteChunkBytes = 0x10000;

    /// <summary>Default number of handshake attempts before the session is invalidated. <para>会话失效前默认的握手尝试次数。</para></summary>
    public const int HandshakeAttempts = 3;

    /// <summary>Default delay after a handshake write before its response is read, in milliseconds. <para>握手写入后读取响应前的默认等待毫秒数。</para></summary>
    public const int HandshakeSettleDelayMilliseconds = 50;

    /// <summary>Default delay between handshake attempts, in milliseconds. <para>握手尝试之间的默认等待毫秒数。</para></summary>
    public const int HandshakeRetryDelayMilliseconds = 200;

    /// <summary>Default total read budget of one handshake attempt, in milliseconds. <para>单次握手尝试的默认总读取预算毫秒数。</para></summary>
    public const int HandshakeResponseTimeoutMilliseconds = 500;

    /// <summary>Default delay after a successful command response before the next command, in milliseconds. <para>命令成功响应后到下一条命令前的默认等待毫秒数。</para></summary>
    public const int CommandSettleDelayMilliseconds = 10;

    /// <summary>Default timeout of one transport write request, in milliseconds. <para>单次传输写入请求的默认超时毫秒数。</para></summary>
    public const int WriteTimeoutMilliseconds = 5000;

    /// <summary>Default response timeout of the unlock command, in milliseconds. <para>解锁命令的默认响应超时毫秒数。</para></summary>
    public const int UnlockTimeoutMilliseconds = 100;

    /// <summary>Default response timeout of the partition header command, in milliseconds. <para>分区头命令的默认响应超时毫秒数。</para></summary>
    public const int HeaderTimeoutMilliseconds = 2000;

    /// <summary>Default response timeout of a reboot command, in milliseconds. <para>重启命令的默认响应超时毫秒数。</para></summary>
    public const int RebootTimeoutMilliseconds = 300;

    /// <summary>Reference pause between the reboot and force-reboot commands, in milliseconds. <para>重启与强制重启命令之间的参考等待毫秒数。</para></summary>
    public const int RebootSequenceDelayMilliseconds = 50;

    /// <summary>Default lower bound of the per-block data response timeout, in milliseconds. <para>单块数据响应超时的默认下限毫秒数。</para></summary>
    public const int MinimumDataTimeoutMilliseconds = 1000;

    /// <summary>Default upper bound of the per-block data response timeout, in milliseconds. <para>单块数据响应超时的默认上限毫秒数。</para></summary>
    public const int MaximumDataTimeoutMilliseconds = 8000;

    /// <summary>Default lower bound of the partition tail response timeout, in milliseconds. <para>分区尾响应超时的默认下限毫秒数。</para></summary>
    public const int MinimumTailTimeoutMilliseconds = 35000;

    /// <summary>Default upper bound of the partition tail response timeout, in milliseconds. <para>分区尾响应超时的默认上限毫秒数。</para></summary>
    public const int MaximumTailTimeoutMilliseconds = 180000;

    /// <summary>Default base term of the partition tail response timeout, in milliseconds. <para>分区尾响应超时的默认基础项毫秒数。</para></summary>
    public const int TailBaseTimeoutMilliseconds = 15000;

    /// <summary>Default cap on one buffered device response, in bytes. <para>单个缓存设备响应的默认上限字节数。</para></summary>
    public const int DefaultMaximumResponseBytes = 256;

    /// <summary>Default zlib compression level passed to the shared compression service. <para>传给共享压缩服务的默认 zlib 压缩等级。</para></summary>
    public const int DefaultCompressionLevel = 1;
}