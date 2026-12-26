namespace UotanStudio.Comm.Protocols.Amlogic;

/// <summary>
/// The USB burning stage an Amlogic device currently exposes, as the <c>IDENTIFY_HOST</c> answer reports it.
/// <para>设备 <c>IDENTIFY_HOST</c> 应答所上报的 Amlogic USB 烧录阶段。</para>
/// </summary>
/// <remarks>
/// The stage decides which vendor requests are legal: the boot ROM answers only the raw memory and AMLC
/// requests, the SPL (<c>aml_tiny_usbtool</c>) answers raw memory reads and writes, large-memory writes, RUN and
/// textual commands but has no media channel and cannot run the AMLC handshake, and only a <c>v2_burning</c>
/// u-boot provides the media channel. AMLC is reserved for the boot ROM.
/// <para>阶段决定哪些厂商请求合法：boot ROM 只应答裸内存与 AMLC 请求；SPL（<c>aml_tiny_usbtool</c>）应答裸内存读写、
/// 大内存写、RUN 与文本命令，但没有媒体通道也不能执行 AMLC 握手；只有 <c>v2_burning</c> u-boot 提供媒体通道，AMLC 仅限 boot ROM。</para>
/// </remarks>
public enum AmlogicBootStage
{
    /// <summary>The device did not report a stage this client can act on. <para>设备未上报本客户端可处理的阶段。</para></summary>
    Unknown = 0,

    /// <summary>The on-chip boot ROM, identified as <c>0-7-0-16</c>. <para>片上 boot ROM，标识为 <c>0-7-0-16</c>。</para></summary>
    BootRom = 1,

    /// <summary>The eMMC SPL / BL2, identified as <c>2-4-0-0</c>. <para>eMMC SPL / BL2，标识为 <c>2-4-0-0</c>。</para></summary>
    Spl = 2,

    /// <summary>A full u-boot running <c>v2_burning</c>, which owns the media channel. <para>运行 <c>v2_burning</c> 的完整 u-boot，提供媒体通道。</para></summary>
    V2Burning = 3
}

/// <summary>
/// The USB identity shape an Amlogic burning endpoint enumerates as.
/// <para>Amlogic 烧录端点枚举时呈现的 USB 身份形态。</para>
/// </summary>
public enum AmlogicUsbMode
{
    /// <summary>The WorldCup gadget, product id <c>0xC003</c>. <para>WorldCup 设备，产品 ID <c>0xC003</c>。</para></summary>
    WorldCup = 0,

    /// <summary>The ADNL gadget, product id <c>0xC004</c>. <para>ADNL 设备，产品 ID <c>0xC004</c>。</para></summary>
    Adnl = 1
}

/// <summary>
/// How the device leaves the burning stage once the run completes.
/// <para>运行结束后设备离开烧录阶段的方式。</para>
/// </summary>
public enum AmlogicRebootMode
{
    /// <summary>Reboot into the installed system. <para>重启进入已安装系统。</para></summary>
    Reboot = 0,

    /// <summary>Power the device off. <para>关闭设备电源。</para></summary>
    PowerOff = 1
}

/// <summary>
/// How one image entry participates in a flash run.
/// <para>一个镜像条目在烧录运行中的参与方式。</para>
/// </summary>
public enum AmlogicFlashEntryKind
{
    /// <summary>
    /// A boot or memory-load entry (<c>USB</c> main type): the DDR, U-Boot or BL2/BL30/BL33 stage the device loads
    /// into RAM before the media channel exists.
    /// <para>引导或内存加载条目（<c>USB</c> 主类型）：设备在媒体通道存在之前载入 RAM 的 DDR、U-Boot 或 BL2/BL30/BL33 阶段。</para>
    /// </summary>
    Bootloader = 0,

    /// <summary>
    /// A storage partition entry (<c>PARTITION</c> main type) or a device-tree blob (<c>dtb</c> main type),
    /// written through the media channel.
    /// <para>存储分区条目（<c>PARTITION</c> 主类型）或设备树 blob（<c>dtb</c> 主类型），经媒体通道写入。</para>
    /// </summary>
    Storage = 1,

    /// <summary>
    /// A <c>VERIFY</c> record: a SHA-1 digest line that belongs to one storage partition and is never written
    /// as an option of its own.
    /// <para><c>VERIFY</c> 记录：属于某个存储分区的 SHA-1 摘要行，绝不作为独立的可写选项。</para>
    /// </summary>
    Verify = 2
}

/// <summary>
/// What one flash run is allowed to touch.
/// <para>一次烧录运行允许触及的范围。</para>
/// </summary>
public enum AmlogicFlashMode
{
    /// <summary>
    /// Write the selected storage partitions through the media channel, then verify them.
    /// <para>经媒体通道写入所选存储分区，随后校验。</para>
    /// </summary>
    Partition = 0,

    /// <summary>
    /// Load the image's boot entries into RAM and run them without writing storage.
    /// <para>把镜像的引导条目载入 RAM 并运行，不写存储。</para>
    /// </summary>
    BootImage = 1
}

/// <summary>
/// Vendor requests of the Amlogic WorldCup USB burning protocol.
/// <para>Amlogic WorldCup USB 烧录协议的厂商请求号。</para>
/// </summary>
/// <remarks>
/// The numbers are the <c>bRequest</c> bytes of vendor control transfers (<c>bmRequestType</c> <c>0x40</c> OUT or
/// <c>0xC0</c> IN).
/// <para>这些值是厂商控制传输的 <c>bRequest</c> 字节（<c>bmRequestType</c> 为 OUT 的 <c>0x40</c> 或 IN 的 <c>0xC0</c>）。</para>
/// </remarks>
internal enum AmlogicRequest : byte
{
    /// <summary>Writes up to 64 bytes at a raw address. <para>在裸地址写入最多 64 字节。</para></summary>
    WriteMem = 0x01,

    /// <summary>Reads up to 64 bytes at a raw address. <para>在裸地址读取最多 64 字节。</para></summary>
    ReadMem = 0x02,

    /// <summary>Writes address/value pairs into memory. <para>把地址/值对写入内存。</para></summary>
    FillMem = 0x03,

    /// <summary>Reads, masks and writes memory. <para>读取、掩码并写回内存。</para></summary>
    ModifyMem = 0x04,

    /// <summary>Jumps to an address. <para>跳转到某个地址。</para></summary>
    RunInAddr = 0x05,

    /// <summary>Writes an AUX register. <para>写入 AUX 寄存器。</para></summary>
    WriteAux = 0x06,

    /// <summary>Reads an AUX register. <para>读取 AUX 寄存器。</para></summary>
    ReadAux = 0x07,

    /// <summary>Streams a large block into memory after a 16-byte control header. <para>在 16 字节控制头之后把大块数据流入内存。</para></summary>
    WriteLargeMem = 0x11,

    /// <summary>Streams a large block out of memory after a 16-byte control header. <para>在 16 字节控制头之后把大块数据从内存流出。</para></summary>
    ReadLargeMem = 0x12,

    /// <summary>Returns the firmware version and stage tuple. <para>返回固件版本与阶段元组。</para></summary>
    IdentifyHost = 0x20,

    /// <summary>Sends a textual device command. <para>发送文本设备命令。</para></summary>
    TplCommand = 0x30,

    /// <summary>Returns the status of the last textual command. <para>返回上一条文本命令的状态。</para></summary>
    TplStatus = 0x31,

    /// <summary>Writes one media chunk on the v2 download channel. <para>在 v2 下载通道上写入一个媒体分块。</para></summary>
    Download = 0x32,

    /// <summary>Reads one media chunk on the v2 upload channel. <para>在 v2 上传通道上读取一个媒体分块。</para></summary>
    Upload = 0x33,

    /// <summary>Sends a textual command and returns the reply on the bulk IN endpoint. <para>发送文本命令并在批量 IN 端点取回应答。</para></summary>
    BulkCommand = 0x34,

    /// <summary>Unlocks a password-protected chip. <para>解锁受密码保护的芯片。</para></summary>
    Password = 0x35,

    /// <summary>Starts the AMLC boot-ROM handshake. <para>启动 AMLC boot ROM 握手。</para></summary>
    AmlcStart = 0x50,

    /// <summary>Carries one AMLC handshake command or chunk. <para>承载一条 AMLC 握手命令或分块。</para></summary>
    AmlcCommand = 0x60
}

/// <summary>
/// Wire and budget constants of the Amlogic WorldCup USB burning protocol.
/// <para>Amlogic WorldCup USB 烧录协议的线路与预算常量。</para>
/// </summary>
internal static class AmlogicConstants
{
    /// <summary>Amlogic's USB vendor id. <para>Amlogic 的 USB 厂商 ID。</para></summary>
    public const ushort VendorId = 0x1B8E;

    /// <summary>The WorldCup burning gadget product id. <para>WorldCup 烧录设备产品 ID。</para></summary>
    public const ushort WorldCupProductId = 0xC003;

    /// <summary>The ADNL burning gadget product id. <para>ADNL 烧录设备产品 ID。</para></summary>
    public const ushort AdnlProductId = 0xC004;

    /// <summary><c>bmRequestType</c> of an OUT vendor control transfer. <para>OUT 厂商控制传输的 <c>bmRequestType</c>。</para></summary>
    public const byte RequestOut = 0x40;

    /// <summary><c>bmRequestType</c> of an IN vendor control transfer. <para>IN 厂商控制传输的 <c>bmRequestType</c>。</para></summary>
    public const byte RequestIn = 0xC0;

    /// <summary>Largest payload one <c>WRITE_MEM</c> or <c>READ_MEM</c> transfer carries. <para>单次 <c>WRITE_MEM</c> 或 <c>READ_MEM</c> 传输承载的最大负载。</para></summary>
    public const int SmallMemoryTransfer = 64;

    /// <summary>Block size of one bulk chunk inside a <c>WR_LARGE_MEM</c> stream. <para><c>WR_LARGE_MEM</c> 流内单个批量分块的块大小。</para></summary>
    public const int LargeMemoryBlock = 0x1000;

    /// <summary>Largest piece one <c>WR_LARGE_MEM</c> control header covers; the checksum is per piece. <para>单个 <c>WR_LARGE_MEM</c> 控制头覆盖的最大片段；校验和按片段计算。</para></summary>
    public const int LargeMemoryPiece = 0x10000;

    /// <summary>Largest chunk one media channel transfer carries. <para>单次媒体通道传输承载的最大分块。</para></summary>
    public const int MediaChunk = 0x10000;

    /// <summary>Size of the textual command payload sent to the device. <para>发送给设备的文本命令负载大小。</para></summary>
    public const int CommandPayload = 64;

    /// <summary>Size of the command buffer whose tail carries the <c>wValue</c>/<c>wIndex</c> of a textual command. <para>命令缓冲区大小，其尾部携带文本命令的 <c>wValue</c>/<c>wIndex</c>。</para></summary>
    public const int CommandBuffer = 68;

    /// <summary>Size of the media channel control packet (<c>CmdData_WriteMedia</c>). <para>媒体通道控制包（<c>CmdData_WriteMedia</c>）大小。</para></summary>
    public const int MediaPacket = 32;

    /// <summary>Additive checksum algorithm selector of the media channel. <para>媒体通道的加性校验和算法选择值。</para></summary>
    public const ushort MediaChecksumAddSum = 0x00EF;

    /// <summary>Bulk IN acknowledgement length advertised in a media control packet. <para>媒体控制包中声明的批量 IN 应答复应长度。</para></summary>
    public const ushort MediaBulkAckLength = 0x0200;

    /// <summary>Sequence step of consecutive media chunks. <para>连续媒体分块的序号步长。</para></summary>
    public const uint MediaSequenceStep = 16;

    /// <summary>Length of an unpadded AMLC command header. <para>未填充的 AMLC 命令头长度。</para></summary>
    public const int AmlcHeaderBytes = 18;

    /// <summary>Size of a padded AMLC status word. <para>带填充的 AMLC 状态包长度。</para></summary>
    public const int AmlcPacket = 16;

    /// <summary>Size of the AMLC final packet that carries the <c>AMLS</c> trailer. <para>携带 <c>AMLS</c> 尾部的 AMLC 结束包大小。</para></summary>
    public const int AmlcFinalPacket = 0x0200;

    /// <summary>Largest device command reply read from the bulk IN endpoint. <para>从批量 IN 端点读取的最大设备命令应答。</para></summary>
    public const int CommandReplyBytes = 512;

    /// <summary>Timeout of a control transfer that carries a command. <para>承载命令的控制传输超时。</para></summary>
    public const int ControlTimeoutMs = 50_000;

    /// <summary>Timeout of the boot-ROM identify exchange, which the boot ROM only answers inside its arrival window. <para>boot ROM 身份交互的超时；boot ROM 只在其到达窗口内应答。</para></summary>
    public const int IdentifyTimeoutMs = 5_000;

    /// <summary>Timeout of one bulk streamed chunk. <para>单个批量流分块的超时。</para></summary>
    public const int BulkTimeoutMs = 30_000;

    /// <summary>Timeout of a media chunk whose flash write can outlast a plain transfer. <para>媒体分块超时；其闪存写入可能长于普通传输。</para></summary>
    public const int MediaTimeoutMs = 30_000;

    /// <summary>Timeout of the status read that follows a textual command. <para>文本命令之后状态读取的超时。</para></summary>
    public const int StatusTimeoutMs = 60_000;

    /// <summary>Attempts one media chunk makes before it is reported as failed. <para>媒体分块失败上报前进行的尝试次数。</para></summary>
    public const int MediaAttempts = 3;

    /// <summary>Times a <c>Continue:32</c> busy reply is tolerated before the chunk is reported as failed. <para>分块失败上报前容忍 <c>Continue:32</c> 忙应答的次数。</para></summary>
    public const int MediaBusyRetries = 1_440;

    /// <summary>Delay between two <c>Continue:32</c> polls. <para>两次 <c>Continue:32</c> 轮询之间的等待。</para></summary>
    public const int MediaBusyDelayMs = 500;

    /// <summary>Times a <c>Continue:34</c> busy reply is tolerated before a bulk command is reported as failed. <para>批量命令失败上报前容忍 <c>Continue:34</c> 忙应答的次数。</para></summary>
    public const int BulkBusyRetries = 2_400;

    /// <summary>Delay between two <c>Continue:34</c> polls. <para>两次 <c>Continue:34</c> 轮询之间的等待。</para></summary>
    public const int BulkBusyDelayMs = 500;

    /// <summary>Attempts the textual command status is polled before the run stops. <para>运行停止前轮询文本命令状态的次数。</para></summary>
    public const int StatusAttempts = 3;

    /// <summary>Delay between two status polls. <para>两次状态轮询之间的等待。</para></summary>
    public const int StatusRetryDelayMs = 1_000;

    /// <summary>Delay after <c>disk_initial</c>, which lets the storage controller re-initialise. <para><c>disk_initial</c> 之后的等待，用于让存储控制器重新初始化。</para></summary>
    public const int DiskInitialDelayMs = 2_000;

    /// <summary>Largest chip-id read this client requests at <c>0xC8013C24</c>. <para>本客户端在 <c>0xC8013C24</c> 发起读取的最大芯片 ID 长度。</para></summary>
    public const int ChipIdLength = 12;

    /// <summary>Address of the chip-id block, which the device answers through <c>READ_MEM</c>. <para>芯片 ID 块的地址；设备经 <c>READ_MEM</c> 应答。</para></summary>
    public const uint ChipIdAddress = 0xC8013C24;

    /// <summary>Flag ORed into the jump address so the PHY stays powered after the handoff. <para>跳转地址中按位或上的标志，使切换后 PHY 保持供电。</para></summary>
    public const uint KeepPowerOnFlag = 0x10;

    /// <summary>Stage tuple of the boot ROM as the identify answer reports it. <para>身份应答中 boot ROM 的阶段元组。</para></summary>
    public const int BootRomMajor = 0;

    /// <summary>Minor component of the boot-ROM stage tuple. <para>boot ROM 阶段元组的次版本分量。</para></summary>
    public const int BootRomMinor = 7;

    /// <summary>Stage-major component of the boot-ROM stage tuple. <para>boot ROM 阶段元组的阶段主分量。</para></summary>
    public const int BootRomStageMajor = 0;

    /// <summary>Stage-minor component of the boot-ROM stage tuple. <para>boot ROM 阶段元组的阶段次分量。</para></summary>
    public const int BootRomStageMinor = 16;

    /// <summary>SPL major component. <para>SPL 主版本分量。</para></summary>
    public const int SplMajor = 2;

    /// <summary>SPL minor component. <para>SPL 次版本分量。</para></summary>
    public const int SplMinor = 4;

    /// <summary>SPL stage-major component. <para>SPL 阶段主分量。</para></summary>
    public const int SplStageMajor = 0;

    /// <summary>SPL stage-minor component. <para>SPL 阶段次分量。</para></summary>
    public const int SplStageMinor = 0;

    /// <summary>Main type of the boot and memory-load entries. <para>引导与内存加载条目的主类型。</para></summary>
    public const string UsbMainType = "USB";

    /// <summary>Main type of the storage partition entries. <para>存储分区条目的主类型。</para></summary>
    public const string PartitionMainType = "PARTITION";

    /// <summary>Main type of a device-tree blob entry (<c>meson1.dtb</c>). <para>设备树 blob 条目（<c>meson1.dtb</c>）的主类型。</para></summary>
    public const string DtbMainType = "dtb";

    /// <summary>Main type of the verify records. <para>校验记录的主类型。</para></summary>
    public const string VerifyMainType = "VERIFY";

    /// <summary>Main type of a platform configuration entry. <para>平台配置条目的主类型。</para></summary>
    public const string ConfMainType = "conf";

    /// <summary>Sub type of the GXL platform configuration entry. <para>GXL 平台配置条目的子类型。</para></summary>
    public const string PlatformSubType = "platform";

    /// <summary>Media name a storage partition download addresses. <para>存储分区下载所寻址的介质名。</para></summary>
    public const string StoreMedia = "store";

    /// <summary>Media name a device-tree blob download addresses. <para>设备树 blob 下载所寻址的介质名。</para></summary>
    public const string MemoryMedia = "mem";

    /// <summary>Target name a device-tree blob download addresses. <para>设备树 blob 下载所寻址的目标名。</para></summary>
    public const string DtbTarget = "dtb";

    /// <summary>Payload format of a plain entry. <para>普通条目的负载格式。</para></summary>
    public const string NormalFormat = "normal";

    /// <summary>Payload format of an Android sparse entry. <para>Android 稀疏条目的负载格式。</para></summary>
    public const string SparseFormat = "sparse";

    /// <summary>Payload format of a UBIFS entry that the device command accepts. <para>设备命令接受的 UBIFS 条目负载格式。</para></summary>
    public const string UbifsFormat = "ubifs";

    /// <summary>Payload format of a UBI entry, which the device command accepts as a plain payload. <para>UBI 条目的负载格式；设备命令将其按普通负载接受。</para></summary>
    public const string UbiFormat = "normal";

    /// <summary>File-type word of a plain entry. <para>普通条目的文件类型字。</para></summary>
    public const uint NormalFileType = 0x00;

    /// <summary>File-type word of an Android sparse entry. <para>Android 稀疏条目的文件类型字。</para></summary>
    public const uint SparseFileType = 0xFE;

    /// <summary>File-type word of a UBI entry. <para>UBI 条目的文件类型字。</para></summary>
    public const uint UbiFileType = 0x1FE;

    /// <summary>File-type word of a UBIFS entry. <para>UBIFS 条目的文件类型字。</para></summary>
    public const uint UbifsFileType = 0x2FE;

    /// <summary>Content prefix of the DDR stage blob inside a boot FIP. <para>引导 FIP 中 DDR 阶段数据块的内容前缀。</para></summary>
    public static ReadOnlySpan<byte> DdrSignature => "@AML"u8;

    /// <summary>Content prefix of an AMLC U-Boot stage blob. <para>AMLC U-Boot 阶段数据块的内容前缀。</para></summary>
    public static ReadOnlySpan<byte> UBootSignature => "AMLC"u8;

    /// <summary>Offset of the DDR stage signature inside its blob. <para>DDR 阶段签名在其数据块内的偏移。</para></summary>
    public const int DdrSignatureOffset = 16;
}

/// <summary>
/// The stage tuple the identify exchange returned.
/// <para>身份交互返回的阶段元组。</para>
/// </summary>
/// <param name="Major">Major firmware version. <para>固件主版本。</para></param>
/// <param name="Minor">Minor firmware version. <para>固件次版本。</para></param>
/// <param name="StageMajor">Stage-major version. <para>阶段主版本。</para></param>
/// <param name="StageMinor">Stage-minor version. <para>阶段次版本。</para></param>
/// <param name="RequiresPassword">Whether byte 5 of the answer marks a password-protected chip. <para>应答第 5 字节是否标记受密码保护的芯片。</para></param>
internal sealed record AmlogicIdentify(int Major, int Minor, int StageMajor, int StageMinor, bool RequiresPassword)
{
    /// <summary>Gets the stage the tuple names. <para>获取该元组所指的阶段。</para></summary>
    /// <returns>The classified stage. <para>分类后的阶段。</para></returns>
    public AmlogicBootStage Stage => AmlogicStagePolicy.Classify(this);

    /// <summary>Gets the tuple formatted as <c>major-minor-stageMajor-stageMinor</c>. <para>获取格式化为 <c>major-minor-stageMajor-stageMinor</c> 的元组。</para></summary>
    /// <returns>The printable version text. <para>可打印的版本文本。</para></returns>
    public string VersionText => $"{Major}-{Minor}-{StageMajor}-{StageMinor}";
}

/// <summary>
/// Reports that an Amlogic exchange failed or that the device answered with an unexpected payload; the
/// session is faulted when this is raised.
/// <para>报告 Amlogic 交互失败或设备答复了非预期负载；抛出时会话已失效。</para>
/// </summary>
public sealed class AmlogicProtocolException : IOException
{
    /// <summary>Initializes the exception with its English diagnostic. <para>以英文诊断初始化异常。</para></summary>
    /// <param name="message">English diagnostic that stays in logs. <para>留在日志中的英文诊断。</para></param>
    public AmlogicProtocolException(string message)
        : base(message)
    {
    }
}

/// <summary>
/// Reports that the device changed stage mid-session and the caller must release and re-open the endpoint: the
/// SUP or AMLC handoff re-enumerates the USB device, so the handle that performed it is already gone.
/// <para>报告设备在会话中切换了阶段，调用方必须释放并重新打开端点：SPL 或 AMLC 切换会让 USB 设备重新枚举，执行切换的句柄已经失效。</para>
/// </summary>
public sealed class AmlogicStageTransitionException : IOException
{
    /// <summary>Initializes the exception with its diagnostic and the stage the handoff started from.
    /// <para>以诊断与切换起始阶段初始化异常。</para></summary>
    /// <param name="message">English diagnostic that stays in logs. <para>留在日志中的英文诊断。</para></param>
    /// <param name="stage">Stage the handoff ran from. <para>切换所从出的阶段。</para></param>
    public AmlogicStageTransitionException(string message, AmlogicBootStage stage)
        : base(message) => Stage = stage;

    /// <summary>Gets the stage the handoff ran from. <para>获取切换所从出的阶段。</para></summary>
    public AmlogicBootStage Stage { get; }
}

/// <summary>
/// Classifies identify tuples and decides which requests a stage may receive.
/// <para>分类身份元组并判定某个阶段可以接收哪些请求。</para>
/// </summary>
/// <remarks>
/// The matrix follows the vendor flow: the boot ROM answers the raw memory and AMLC requests, the SPL answers
/// raw memory reads and writes, large-memory writes, RUN and textual commands, while the media channel, password
/// request and AMLC handshake wedge it. A <c>v2_burning</c> u-boot no longer needs AMLC. A wrong request at the
/// SPL costs a physical power-cycle, so the check runs before the first byte of every request.
/// <para>该矩阵与厂商流程一致：boot ROM 应答裸内存与 AMLC 请求；SPL 应答裸内存读写、大内存写、RUN 与文本命令，而对媒体通道、
/// 密码请求与 AMLC 握手会卡死；<c>v2_burning</c> u-boot 不再需要 AMLC。在 SPL 上发错请求需要物理断电恢复，因此每次请求的首字节之前都会运行该检查。</para>
/// </remarks>
internal static class AmlogicStagePolicy
{
    /// <summary>Classifies one identify tuple into its stage. <para>把一个身份元组分类为阶段。</para></summary>
    /// <param name="identify">The identify tuple. <para>身份元组。</para></param>
    /// <returns>The stage the tuple publishes. <para>该元组公布的阶段。</para></returns>
    public static AmlogicBootStage Classify(AmlogicIdentify identify)
    {
        if (identify.Major == AmlogicConstants.BootRomMajor
            && identify.Minor == AmlogicConstants.BootRomMinor
            && identify.StageMajor == AmlogicConstants.BootRomStageMajor
            && identify.StageMinor == AmlogicConstants.BootRomStageMinor)
        {
            return AmlogicBootStage.BootRom;
        }

        if (identify.Major == AmlogicConstants.SplMajor
            && identify.Minor == AmlogicConstants.SplMinor
            && identify.StageMajor == AmlogicConstants.SplStageMajor
            && identify.StageMinor == AmlogicConstants.SplStageMinor)
        {
            return AmlogicBootStage.Spl;
        }

        return identify.Major >= 2 ? AmlogicBootStage.V2Burning : AmlogicBootStage.Unknown;
    }

    /// <summary>Reports whether a stage may receive one request. <para>报告某个阶段是否可以接收某个请求。</para></summary>
    /// <param name="stage">The identified stage. <para>已识别的阶段。</para></param>
    /// <param name="request">The request about to be sent. <para>即将发送的请求。</para></param>
    /// <returns><see langword="true"/> when the request is legal for that stage. <para>该请求对该阶段合法时为 <see langword="true"/>。</para></returns>
    public static bool Allows(AmlogicBootStage stage, AmlogicRequest request) => stage switch
    {
        AmlogicBootStage.BootRom => request is AmlogicRequest.IdentifyHost or AmlogicRequest.WriteMem
            or AmlogicRequest.ReadMem or AmlogicRequest.WriteLargeMem or AmlogicRequest.ReadLargeMem
            or AmlogicRequest.RunInAddr or AmlogicRequest.AmlcStart or AmlogicRequest.AmlcCommand,
        AmlogicBootStage.Spl => request is AmlogicRequest.IdentifyHost or AmlogicRequest.ReadMem
            or AmlogicRequest.WriteLargeMem or AmlogicRequest.RunInAddr or AmlogicRequest.TplCommand,
        AmlogicBootStage.V2Burning => request is not (AmlogicRequest.AmlcStart or AmlogicRequest.AmlcCommand),
        _ => request is AmlogicRequest.IdentifyHost
    };

    /// <summary>
    /// Requires that one request is legal for a stage, so an unsafe request never reaches the wire.
    /// <para>要求某个请求对某个阶段合法，使不安全的请求绝不会触线。</para>
    /// </summary>
    /// <param name="stage">The identified stage. <para>已识别的阶段。</para></param>
    /// <param name="request">The request about to be sent. <para>即将发送的请求。</para></param>
    /// <exception cref="AmlogicProtocolException">The request would wedge the stage. <para>该请求会卡死该阶段。</para></exception>
    public static void Require(AmlogicBootStage stage, AmlogicRequest request)
    {
        if (Allows(stage, request))
        {
            return;
        }

        throw new AmlogicProtocolException(
            $"Request 0x{(byte)request:X2} is not answered at stage {stage}; the device must not receive it because "
            + "an unsupported request wedges the gadget until it is power-cycled.");
    }
}

/// <summary>
/// Checksums the Amlogic burning protocol uses, kept apart because the two channels do not share one algorithm.
/// <para>Amlogic 烧录协议使用的校验和；两者分开放置，因为两条通道并不共用同一算法。</para>
/// </summary>
internal static class AmlogicChecksums
{
    /// <summary>
    /// Computes the 16-bit one's-complement sum of little-endian 16-bit words, with a trailing odd byte added as-is.
    /// This is the per-piece checksum of <c>WR_LARGE_MEM</c>.
    /// <para>计算小端 16 位字的 16 位一补数和，末尾奇数字节原样相加。这是 <c>WR_LARGE_MEM</c> 的按片段校验和。</para>
    /// </summary>
    /// <param name="data">Bytes of one piece. <para>一个片段的字节。</para></param>
    /// <returns>The checksum. <para>校验和。</para></returns>
    public static ushort PieceSum(ReadOnlySpan<byte> data)
    {
        uint sum = 0;
        var index = 0;
        for (; index + 1 < data.Length; index += 2)
        {
            sum += (uint)(data[index] | (data[index + 1] << 8));
        }

        if ((data.Length & 1) != 0)
        {
            sum += data[^1];
        }

        sum = (sum >> 16) + (sum & 0xFFFF);
        sum = (sum >> 16) + (sum & 0xFFFF);
        return (ushort)~sum;
    }

    /// <summary>
    /// Computes the 32-bit sum of little-endian 32-bit words that the media channel carries, adding a trailing one,
    /// two or three bytes as their little-endian value.
    /// <para>计算媒体通道承载的小端 32 位字的 32 位和，末尾一、二或三字节按其小端值相加。</para>
    /// </summary>
    /// <param name="data">Bytes of one media chunk. <para>一个媒体分块的字节。</para></param>
    /// <returns>The checksum. <para>校验和。</para></returns>
    public static uint MediaSum(ReadOnlySpan<byte> data)
    {
        uint sum = 0;
        var index = 0;
        for (; index + 3 < data.Length; index += 4)
        {
            sum += (uint)(data[index] | (data[index + 1] << 8) | (data[index + 2] << 16) | (data[index + 3] << 24));
        }

        switch (data.Length - index)
        {
            case 1:
                sum += data[index];
                break;
            case 2:
                sum += (uint)(data[index] | (data[index + 1] << 8));
                break;
            case 3:
                sum += (uint)(data[index] | (data[index + 1] << 8) | (data[index + 2] << 16));
                break;
        }

        return sum;
    }
}