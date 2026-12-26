using System.Buffers.Binary;

namespace UotanStudio.Comm.Protocols.Diag;

/// <summary>
/// Diagnostic (DIAG) wire constants for the classic DIAG over serial/USB path: the NV read/write
/// commands, the subsystem-dispatch envelope and the EFS2 subsystem opcodes used for EFS file
/// operations.
/// <para>经典 DIAG（串口/USB 诊断口）协议的线上常量：NV 读写命令号、子系统分发包络与用于
/// EFS 文件操作的 EFS2 子系统操作码。</para>
/// </summary>
public static class DiagConstants
{
    /// <summary>
    /// DIAG NV read request command. <para>DIAG NV 读取请求命令号。</para>
    /// </summary>
    public const byte NvReadRequest = 0x26;

    /// <summary>
    /// DIAG NV read response command. <para>DIAG NV 读取响应命令号。</para>
    /// </summary>
    public const byte NvReadResponse = 0x27;

    /// <summary>
    /// DIAG NV write request command. <para>DIAG NV 写入请求命令号。</para>
    /// </summary>
    public const byte NvWriteRequest = 0x20;

    /// <summary>
    /// DIAG NV write response command. <para>DIAG NV 写入响应命令号。</para>
    /// </summary>
    public const byte NvWriteResponse = 0x21;

    /// <summary>
    /// DIAG subsystem dispatch request command. <para>DIAG 子系统分发请求命令号。</para>
    /// </summary>
    public const byte SubsysDispatchRequest = 0x4B;

    /// <summary>
    /// DIAG subsystem dispatch response command. <para>DIAG 子系统分发响应命令号。</para>
    /// </summary>
    public const byte SubsysDispatchResponse = SubsysDispatchRequest;

    /// <summary>EFS2: Standard subsystem. <para>EFS2：标准子系统。</para></summary>
    public const ushort Efs2SubsystemId = 0x13;

    /// <summary>EFS2: Alternate subsystem. <para>EFS2：备用子系统。</para></summary>
    public const ushort Efs2AlternateSubsystemId = 0x3E;

    /// <summary>EFS2: Negotiate parameters. <para>EFS2：协商参数。</para></summary>
    public const ushort Efs2Hello = 0;

    /// <summary>EFS2: Open a file. <para>EFS2：打开文件。</para></summary>
    public const ushort Efs2Open = 2;

    /// <summary>EFS2: Close a file. <para>EFS2：关闭文件。</para></summary>
    public const ushort Efs2Close = 3;

    /// <summary>EFS2: Read a file chunk. <para>EFS2：读取文件块。</para></summary>
    public const ushort Efs2Read = 4;

    /// <summary>EFS2: Write a file chunk. <para>EFS2：写入文件块。</para></summary>
    public const ushort Efs2Write = 5;

    /// <summary>EFS2: Unlink a file. <para>EFS2：删除文件。</para></summary>
    public const ushort Efs2DeleteFile = 8;

    /// <summary>EFS2: Make a directory. <para>EFS2：创建目录。</para></summary>
    public const ushort Efs2MakeDirectory = 9;

    /// <summary>EFS2: Remove a directory. <para>EFS2：删除目录。</para></summary>
    public const ushort Efs2RemoveDirectory = 10;

    /// <summary>EFS2: Open a directory. <para>EFS2：打开目录。</para></summary>
    public const ushort Efs2OpenDirectory = 11;

    /// <summary>EFS2: Read a directory entry. <para>EFS2：读取目录项。</para></summary>
    public const ushort Efs2ReadDirectory = 12;

    /// <summary>EFS2: Close a directory. <para>EFS2：关闭目录。</para></summary>
    public const ushort Efs2CloseDirectory = 13;

    /// <summary>EFS2: Stat a path. <para>EFS2：查询路径状态。</para></summary>
    public const ushort Efs2StatFile = 15;

    /// <summary>EFS2: Stat a directory path. <para>EFS2：查询目录状态。</para></summary>
    public const ushort Efs2StatDirectory = Efs2StatFile;

    /// <summary>EFS2: Store an item file. <para>EFS2：写入条目文件。</para></summary>
    public const ushort Efs2PutFile = 38;

    /// <summary>EFS2: Retrieve an item file. <para>EFS2：读取条目文件。</para></summary>
    public const ushort Efs2GetFile = 39;

    /// <summary>EFS2: Query a pending synchronization. <para>EFS2：查询在途同步状态。</para></summary>
    public const ushort Efs2SyncStatus = 49;

    /// <summary>
    /// DIAG version number request; the response repeats the same command byte (DIAG_VERNO_F).
    /// <para>DIAG 版本号请求；应答重复同一命令字节（DIAG_VERNO_F）。</para>
    /// </summary>
    public const byte VersionRequest = 0x00;

    /// <summary>
    /// DIAG extended build id request; the response repeats the same command byte (DIAG_EXT_BUILD_ID_F).
    /// <para>DIAG 扩展 Build ID 请求；应答重复同一命令字节（DIAG_EXT_BUILD_ID_F）。</para>
    /// </summary>
    public const byte ExtBuildIdRequest = 0x7C;

    /// <summary>
    /// Reports whether a response command byte is one of the DIAG error responses a device answers instead of
    /// the requested reply: bad command, bad parameter, bad length, bad mode, locked SPC mode or missing
    /// security privileges.
    /// <para>判断应答命令字节是否为设备代替所请求应答而返回的 DIAG 错误响应：命令错误、参数错误、长度错误、
    /// 模式错误、SPC 锁定或缺少安全权限。</para>
    /// </summary>
    /// <param name="command">The response command byte. <para>应答命令字节。</para></param>
    /// <returns><see langword="true"/> for the six defined error responses.
    /// <para>六种已定义的错误响应返回 <see langword="true"/>。</para></returns>
    public static bool IsErrorResponse(byte command) => command is 0x13 or 0x14 or 0x15 or 0x18 or 0x42 or 0x47;

    /// <summary>
    /// NV item id of the six-digit Service Programming Code (SPC).
    /// <para>六位服务编程码（SPC）的 NV 条目号。</para>
    /// </summary>
    public const ushort NvSpcItemId = 0x1177;

    /// <summary>NV item id of the Station Class Mark (NV_SCM_I).
    /// <para>站点类别标记的 NV 条目号（NV_SCM_I）。</para></summary>
    public const ushort NvStationClassMarkItemId = 4;

    /// <summary>NV item id of the mobile CAI revision (NV_MOB_CAI_REV_I).
    /// <para>移动台 CAI 版本的 NV 条目号（NV_MOB_CAI_REV_I）。</para></summary>
    public const ushort NvMobileCaiRevisionItemId = 6;

    /// <summary>NV item id of the mobile firmware revision (NV_MOB_FIRM_REV_I).
    /// <para>移动台固件版本的 NV 条目号（NV_MOB_FIRM_REV_I）。</para></summary>
    public const ushort NvMobileFirmwareRevisionItemId = 7;

    /// <summary>NV item id of the mobile model (NV_MOB_MODEL_I).
    /// <para>移动台型号的 NV 条目号（NV_MOB_MODEL_I）。</para></summary>
    public const ushort NvMobileModelItemId = 8;

    /// <summary>NV item id of the user equipment IMEI (NV_UE_IMEI_I).
    /// <para>用户设备 IMEI 的 NV 条目号（NV_UE_IMEI_I）。</para></summary>
    public const ushort NvUeImeiItemId = 550;

    /// <summary>NV item id of the IMEI carried by targets that expose the identifier under its own item.
    /// <para>把该标识放在独立条目下的目标所用的 IMEI 条目号。</para></summary>
    public const ushort NvImeiItemId = 457;

    /// <summary>NV item id of the MEID (NV_MEID_I).
    /// <para>MEID 的 NV 条目号（NV_MEID_I）。</para></summary>
    public const ushort NvMeidItemId = 1943;

    /// <summary>NV item id of the modem-side MEID.
    /// <para>调制解调器侧 MEID 的 NV 条目号。</para></summary>
    public const ushort NvMeidModemItemId = 5598;

    /// <summary>
    /// NV items probed in order to decide whether numbered NV items can be read; these four identity items are
    /// provisioned on every target and their values repeat the fields of the version response.
    /// <para>依次探测以判定编号 NV 条目是否可读的条目；这四个身份条目在每个目标上都已预置，其值与版本应答的
    /// 同名字段一致。</para>
    /// </summary>
    public static IReadOnlyList<ushort> NvReadProbeItemIds { get; } =
        [NvMobileFirmwareRevisionItemId, NvMobileModelItemId, NvMobileCaiRevisionItemId, NvStationClassMarkItemId];

    /// <summary>
    /// Fixed length of the version response payload: command byte followed by the packed version structure.
    /// <para>版本应答负载的定长：命令字节之后紧跟打包的版本结构。</para>
    /// </summary>
    public const int VersionResponseBytes = 55;

    /// <summary>
    /// Length of the extended build id response prefix: the command byte followed by the two identity words.
    /// <para>扩展 Build ID 应答前缀的长度：命令字节后接两个身份字。</para>
    /// </summary>
    public const int BuildIdPrefixBytes = 9;

    /// <summary>
    /// Maximum NV data payload DIAG carries for one item (classic NV items are 128 bytes).
    /// <para>DIAG 单条 NV 条目承载的数据上限（经典 NV 条目为 128 字节）。</para>
    /// </summary>
    public const int MaxNvDataBytes = 128;

    /// <summary>
    /// Maximum EFS path length accepted on the wire, including the terminating NUL.
    /// <para>线上接受的 EFS 路径长度上限，含结尾 NUL。</para>
    /// </summary>
    public const int MaxEfsPathBytes = 256;

    /// <summary>
    /// Maximum EFS file chunk the classic protocol transfers in one request.
    /// <para>经典协议单次请求传输的 EFS 文件块上限。</para>
    /// </summary>
    public const int MaxEfsChunkBytes = 1024;

    /// <summary>
    /// Default response timeout in milliseconds.
    /// <para>默认响应超时（毫秒）。</para>
    /// </summary>
    public const int DefaultTimeoutMs = 5000;

    /// <summary>
    /// Writes the 16-bit little-endian NV error code the NV responses carry; success is zero.
    /// <para>NV 响应携带的 16 位小端错误码；0 表示成功。</para>
    /// </summary>
    public static ushort ReadNvError(ReadOnlySpan<byte> payload) => payload.Length >= 1
        ? BinaryPrimitives.ReadUInt16LittleEndian(payload)
        : throw new ArgumentException("The NV response payload is too short.", nameof(payload));
}