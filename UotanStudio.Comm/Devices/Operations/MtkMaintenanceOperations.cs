using System.Buffers;
using UotanStudio.Comm.Protocols.Common;
using UotanStudio.Comm.Protocols.Mtk;
using UotanStudio.Firmware.Core.Streams;
using UotanStudio.Firmware.VendorFirmware.MediaTek;
using UotanStudio.Hash.Digests;

namespace UotanStudio.Comm.Devices.Operations;

/// <summary>
/// The addressing shape of an RPMB capture: whole frames, a byte range, or the entire area the device reported.
/// <para>RPMB 捕获的寻址方式：按帧、按字节范围，或转储设备上报的整块区域。</para>
/// </summary>
public enum MtkRpmbCaptureMode
{
    /// <summary>Read a run of frames by index. <para>按序号读取一段连续帧。</para></summary>
    Frames,

    /// <summary>Read a byte range of the RPMB partition. <para>读取 RPMB 分区的字节范围。</para></summary>
    ByteRange,

    /// <summary>Read the whole RPMB area the device reported. <para>读取设备上报的整块 RPMB 区域。</para></summary>
    FullArea,
}

/// <summary>
/// One read-only RPMB capture: the target download-agent family, the addressing shape, the range, the bounds and
/// the destination file.
/// <para>一次只读 RPMB 捕获的要求：目标协议族、寻址形态、范围、边界与落盘路径。</para>
/// </summary>
public sealed record MtkRpmbCaptureRequest
{
    /// <summary>Gets the download-agent family the session is running.
    /// <para>获取会话正在运行的下载代理家族。</para></summary>
    /// <value>There is no default; the family must be named explicitly and is never detected from the device.
    /// <para>没有默认值；必须显式指名家族，且此处绝不按设备探测。</para></value>
    public required MtkDaProtocol Family { get; init; }

    /// <summary>Gets the destination file for the captured bytes.
    /// <para>获取捕获字节的落盘文件。</para></summary>
    /// <value>An absolute or relative path; the parent directory must already exist.
    /// <para>绝对或相对路径；父目录必须已存在。</para></value>
    public required string DestinationPath { get; init; }

    /// <summary>Gets the addressing shape of the capture. <para>获取捕获的寻址形态。</para></summary>
    /// <value><see cref="MtkRpmbCaptureMode.Frames"/> by default. <para>默认
    /// <see cref="MtkRpmbCaptureMode.Frames"/>。</para></value>
    public MtkRpmbCaptureMode Mode { get; init; } = MtkRpmbCaptureMode.Frames;

    /// <summary>Gets the frame range for the frame and full-area shapes.
    /// <para>获取帧与整块区域形态使用的帧范围。</para></summary>
    /// <value>One frame at index zero by default; the session validates it against the reported capacity.
    /// <para>默认读取零号的一帧；会话会依据上报容量校验。</para></value>
    public MtkRpmbFrameRange FrameRange { get; init; } = new(0, 1);

    /// <summary>Gets the byte offset for the byte-range shape. <para>获取字节范围形态使用的字节偏移。</para></summary>
    /// <value>Zero by default; must be aligned to the family's block width.
    /// <para>默认为零；必须按该家族的块宽度对齐。</para></value>
    public long ByteOffset { get; init; }

    /// <summary>Gets the byte count for the byte-range shape. <para>获取字节范围形态使用的字节数。</para></summary>
    /// <value>Zero by default, which the capture refuses before touching the endpoint.
    /// <para>默认为零，捕获会在接触端点前拒绝。</para></value>
    public long ByteLength { get; init; }

    /// <summary>Gets the read ceilings and deadline for this capture, if any.
    /// <para>获取本次捕获的读取上限与截止时间，可为 <see langword="null"/>。</para></summary>
    /// <value>Null uses the read-only defaults; a record enabling authenticated writes is refused.
    /// <para>为 null 时使用只读默认值；开启认证写入的记录会被拒绝。</para></value>
    public MtkRpmbOptions? Options { get; init; }
}

/// <summary>
/// A finished read-only RPMB capture: the published byte count, its digest, the frame statistics and the reported
/// capacity.
/// <para>一次已完成的只读 RPMB 捕获报告：落盘字节数、摘要、帧统计与上报容量。</para>
/// </summary>
/// <param name="Family">The download-agent family that was used. <para>实际使用的下载代理家族。</para></param>
/// <param name="Mode">The addressing shape that was used. <para>实际使用的寻址形态。</para></param>
/// <param name="DestinationPath">The full path of the atomically published file.
/// <para>已原子替换的落盘文件完整路径。</para></param>
/// <param name="ByteLength">The number of bytes published. <para>落盘字节数。</para></param>
/// <param name="Sha256">The hexadecimal SHA-256 of the published bytes.
/// <para>落盘字节的 SHA-256 十六进制文本。</para></param>
/// <param name="DeliveredFrames">The frames the device accepted and delivered; zero for a byte-range read.
/// <para>设备接受并交付的帧数量；按字节读取时为零。</para></param>
/// <param name="RequestedFrames">The requested frame count; zero for a byte-range read.
/// <para>请求的帧数量；按字节读取时为零。</para></param>
/// <param name="Target">The device interface carrying RPMB, or <see langword="null"/> when the Legacy byte read
/// reports no interface. <para>设备侧承载 RPMB 的接口；Legacy 家族的字节读取不上报该值时为
/// <see langword="null"/>。</para></param>
/// <param name="ReportedCapacityBytes">The RPMB capacity the device reported. <para>设备上报的 RPMB 容量。</para></param>
/// <param name="IsComplete">Whether the requested range was fully delivered. <para>请求范围是否被完整交付。</para></param>
public sealed record MtkRpmbCaptureResult(MtkDaProtocol Family, MtkRpmbCaptureMode Mode, string DestinationPath,
    long ByteLength, string Sha256, int DeliveredFrames, int RequestedFrames, MtkRpmbTarget? Target,
    long? ReportedCapacityBytes, bool IsComplete)
{
    /// <summary>Gets a single-language summary of the capture. <para>获取本次捕获的单语言摘要。</para></summary>
    /// <value>The family, shape, byte count, digest and completeness.
    /// <para>家族、形态、字节数、摘要与完整性。</para></value>
    public string Summary => $"{Family} RPMB capture in {Mode} shape published {ByteLength} byte(s) to " +
        $"{DestinationPath} (SHA-256 {Sha256}, {DeliveredFrames}/{RequestedFrames} frame(s), interface " +
        $"{Target?.ToString() ?? "not reported"}, reported capacity {ReportedCapacityBytes?.ToString() ?? "unknown"}, " +
        $"{(IsComplete ? "complete" : "stopped at the first refused frame")}).";
}

/// <summary>
/// One synchronous progress update: the partition or phase label, the completed percentage and the stable English
/// status text. The record is reported in order on the calling thread, so consumers do not need a synchronization
/// context. <para>一次同步进度更新：分区或阶段标签、已完成百分比与稳定的英文状态文本。该记录在调用线程上按序上报，
/// 因此消费方不需要同步上下文。</para>
/// </summary>
/// <param name="Partition">The partition or phase label, or <see langword="null"/> for a device-wide step.
/// <para>分区或阶段标签；设备级步骤为 <see langword="null"/>。</para></param>
/// <param name="Percent">The completed percentage from 0 through 100.
/// <para>已完成百分比，范围 0 到 100。</para></param>
/// <param name="Message">The stable English status text. <para>稳定的英文状态文本。</para></param>
public readonly record struct MtkMaintenanceProgress(string? Partition, int Percent, string Message);

/// <summary>Describes one published bulk-read image: the verb that asked for it, the region it came from,
/// its destination, byte count, SHA-256 and the chunk bound the agent was asked for.
/// <para>描述一份已发布的批量读取镜像：请求它的动词、来源区域、目标路径、字节数、SHA-256 以及向代理请求的分块上限。</para></summary>
/// <param name="Family">The agent family that served the read. <para>提供本次读取的代理家族。</para></param>
/// <param name="Verb">The requesting verb, whole-flash or raw-sector. <para>发起请求的整片或扇区读取动词。</para></param>
/// <param name="RegionName">The canonical region token that was read. <para>被读取的规范区域标记。</para></param>
/// <param name="DestinationPath">The published file path. <para>已发布文件的路径。</para></param>
/// <param name="ByteLength">The published byte count. <para>已发布的字节数。</para></param>
/// <param name="Sha256Hex">The upper-case SHA-256 of the published bytes. <para>已发布字节的大写 SHA-256。</para></param>
/// <param name="ChunkBytes">The chunk bound asked of the agent. <para>向代理请求的分块上限。</para></param>
public sealed record MtkBulkReadRecord(MtkDaProtocol Family, string Verb, string RegionName,
    string DestinationPath, long ByteLength, string Sha256Hex, int ChunkBytes);

/// <summary>Aggregates one whole-flash dump, which publishes one image per reported region.
/// <para>汇总一次整片闪存读取；每个上报区域发布一份镜像。</para></summary>
/// <param name="Family">The agent family that served the read. <para>提供本次读取的代理家族。</para></param>
/// <param name="Verb">The whole-flash verb that produced the dump. <para>产生本次转储的整片读取动词。</para></param>
/// <param name="Regions">One record per published region. <para>每个已发布区域一条记录。</para></param>
/// <param name="TotalBytes">The checked total of published bytes. <para>经溢出检查的已发布总字节数。</para></param>
public sealed record MtkBulkReadResult(MtkDaProtocol Family, string Verb,
    IReadOnlyList<MtkBulkReadRecord> Regions, long TotalBytes);

/// <summary>Describes one published user-area image.
/// <para>描述一份已发布的用户区镜像。</para></summary>
/// <param name="Family">The download agent family that served the read.
/// <para>提供本次读取的下载代理家族。</para></param>
/// <param name="RegionName">The canonical user-region or whole-device token that was read.
/// <para>被读取的规范用户区或整片设备标记。</para></param>
/// <param name="ByteLength">The published byte count. <para>已发布的字节数。</para></param>
/// <param name="Sha256Hex">The upper-case SHA-256 of the published bytes.
/// <para>已发布字节的大写 SHA-256。</para></param>
/// <param name="ChunkBytes">The chunk bound the agent was asked for per transfer.
/// <para>每次传输向代理请求的分块上限。</para></param>
/// <param name="CapacityUsedAsReported">Whether the reported capacity was read in full, or clamped down to
/// the family's transfer alignment. <para>上报容量是整体读取，还是被下调到该家族的对齐界限。</para></param>
public sealed record MtkFullDumpRecord(MtkDaProtocol Family, string RegionName, long ByteLength,
    string Sha256Hex, int ChunkBytes, bool CapacityUsedAsReported);

/// <summary>
/// A closed GPT observation handed to the write-back: exactly one of the XFlash, Legacy eMMC or XML
/// region snapshots the session produced.
/// <para>交给写回的封闭分区表观测：会话产出的 XFlash、Legacy eMMC 或 XML 区域快照之一。</para>
/// </summary>
/// <remarks>
/// The cases are positional: the first is the XFlash snapshot, the second the Legacy snapshot and the
/// third the XML snapshot. The caller always knows the family it read, so every consumer switches over
/// the held case directly.
/// <para>分支按位置排列：第一个是 XFlash 快照，第二个是 Legacy 快照，第三个是 XML 快照。
/// 调用方总是知道自己读取的家族，因此消费方直接对所持分支做模式匹配。</para>
/// </remarks>
internal union MtkGptWriteSnapshot(MtkGptSnapshot, MtkLegacyGptSnapshot, MtkXmlGptSnapshot);

/// <summary>
/// A prepared partition-table write-back: the extents it can preview, a one-shot lifecycle, and
/// execution once the preview is confirmed.
/// <para>一次分区表写回的准备结果：可预览范围、一次性生命周期，以及确认后的执行。</para>
/// </summary>
public sealed class MtkGptWritePreparation : IDisposable
{
    private readonly MtkSession _session;
    private readonly MtkDaProtocol _family;
    private readonly MtkGptWriteSnapshot _snapshot;
    private readonly Lock _gate = new();
    private MtkFlashPlanState _state = MtkFlashPlanState.Prepared;
    private bool _disposed;

    internal MtkGptWritePreparation(MtkSession session, MtkDaProtocol family, MtkGptWriteSnapshot snapshot,
        IReadOnlyList<MtkGptWriteExtent> extents, string tableMetadataSha256)
    {
        _session = session;
        _family = family;
        _snapshot = snapshot;
        Extents = extents;
        TotalBytes = extents.Aggregate(0L, (total, extent) => checked(total + extent.Length));
        TableMetadataSha256 = tableMetadataSha256;
    }

    /// <summary>Gets the extents the write-back would program, primary first.
    /// <para>获取写回将要编程的范围，主范围在前。</para></summary>
    /// <value>The planned extents in programming order. <para>按编程顺序排列的计划范围。</para></value>
    public IReadOnlyList<MtkGptWriteExtent> Extents { get; }

    /// <summary>Gets the number of extents the write-back programs.
    /// <para>获取写回所编程的范围数量。</para></summary>
    /// <value>The count of planned operations. <para>计划操作的数量。</para></value>
    public int OperationCount => Extents.Count;

    /// <summary>Gets the total byte count across the planned extents.
    /// <para>获取计划范围跨越的字节总数。</para></summary>
    /// <value>The sum of the planned extent lengths. <para>各计划范围长度之和。</para></value>
    public long TotalBytes { get; }

    /// <summary>Gets the lifecycle state of this one-shot preview.
    /// <para>获取本次一次性预览的生命周期状态。</para></summary>
    /// <value>The current state of the preview lifecycle. <para>预览生命周期当前状态。</para></value>
    public MtkFlashPlanState State
    {
        get { lock (_gate) { return _state; } }
    }

    /// <summary>Gets the fingerprint of the table that would be re-programmed.
    /// <para>获取将被重新编程的分区表摘要。</para></summary>
    /// <value>The metadata digest of the observed table. <para>所观测分区表的元数据摘要。</para></value>
    public string TableMetadataSha256 { get; }

    /// <summary>Gets the equivalence evidence recorded by the last successful execution.
    /// <para>获取最近一次成功执行记录的等价性证据。</para></summary>
    /// <value>The evidence of the last run, or null before one succeeds. <para>最近一次执行的证据，成功之前为 null。</para></value>
    public MtkGptWriteResult? Evidence { get; private set; }

    /// <summary>
    /// Executes the write-back once the preview is confirmed, performing no erase, no retry and no
    /// rollback.
    /// <para>预览确认后执行写回，不进行擦除、不重试也不回滚。</para>
    /// </summary>
    /// <param name="progress">Optional phase-local progress. <para>可选的阶段内进度。</para></param>
    /// <param name="eraseTimeoutMs">Retained for parity with the session plan executions; this write-back erases nothing.
    /// <para>为与会话计划执行保持一致而保留；本写回不进行擦除。</para></param>
    /// <param name="cancellationToken">Execution cancellation token. <para>执行取消令牌。</para></param>
    /// <returns>Completion totals and the verified readback bytes. <para>完成总量与回读校验字节数。</para></returns>
    public async Task<MtkFlashPlanResult> ExecuteAsync(IProgress<MtkFlashPlanProgress>? progress = null,
        int eraseTimeoutMs = 120000, CancellationToken cancellationToken = default)
    {
        lock (_gate)
        {
            ObjectDisposedException.ThrowIf(_disposed, this);
            if (_state != MtkFlashPlanState.Prepared)
            {
                throw new InvalidOperationException(
                    "A partition-table write-back can be executed only once.");
            }

            _state = MtkFlashPlanState.Running;
        }

        var succeeded = false;
        try
        {
            var result = (_family, _snapshot.Value) switch
            {
                (MtkDaProtocol.XFlash, MtkGptSnapshot xflash) => await _session
                    .WriteXFlashGptAsync(xflash, progress, cancellationToken)
                    .ConfigureAwait(false),
                (MtkDaProtocol.Legacy, MtkLegacyGptSnapshot legacy) => await _session
                    .WriteLegacyGptAsync(legacy, progress, cancellationToken)
                    .ConfigureAwait(false),
                (MtkDaProtocol.Xml, MtkXmlGptSnapshot xml) => await _session
                    .WriteXmlGptAsync(xml, progress, cancellationToken)
                    .ConfigureAwait(false),
                _ => throw new ArgumentOutOfRangeException(nameof(_family),
                    "The partition-table write-back supports the XFlash, XML and Legacy download agent families.")
            };

            Evidence = result;
            succeeded = true;
            return new MtkFlashPlanResult(result.ExtentsProgrammed, result.BytesProgrammed, 0,
                result.BytesCompared);
        }
        finally
        {
            lock (_gate)
            {
                _state = succeeded ? MtkFlashPlanState.Completed : MtkFlashPlanState.Failed;
            }
        }
    }

    /// <summary>
    /// Ends the preview's one-shot lifecycle; never disposes the borrowed session.
    /// <para>结束该预览的一次性生命周期；不会释放借用来的会话。</para>
    /// </summary>
    public void Dispose()
    {
        lock (_gate)
        {
            if (_disposed)
            {
                return;
            }

            if (_state == MtkFlashPlanState.Running)
            {
                throw new InvalidOperationException("An executing write-back cannot be disposed.");
            }

            _disposed = true;
            _state = MtkFlashPlanState.Disposed;
        }
    }
}

/// <summary>
/// One readback row: the exact partition name in the family's table and the file that must receive its bytes.
/// <para>一条回读行：该家族分区表中精确的分区名，以及必须接收其字节的文件。</para>
/// </summary>
/// <param name="PartitionName">The exact, case-sensitive partition name the table must contain.
/// <para>分区表必须包含的精确、区分大小写的分区名。</para></param>
/// <param name="DestinationPath">The file the partition is published as; its parent directory must already exist
/// and the file is replaced only after a complete transfer.
/// <para>分区发布到的文件；父目录必须已存在，且仅在传输完整结束后替换该文件。</para></param>
public sealed record MtkPartitionReadRow(string PartitionName, string DestinationPath);

/// <summary>
/// One published partition image: the row it came from, the file that holds it, its byte count and its digest.
/// <para>一份已发布的分区镜像：来源行、承载它的文件、字节数与摘要。</para>
/// </summary>
/// <param name="Family">The download-agent family that served the read.
/// <para>提供本次读取的下载代理家族。</para></param>
/// <param name="PartitionName">The exact partition name that was read.
/// <para>被读取的精确分区名。</para></param>
/// <param name="DestinationPath">The full path of the atomically published file.
/// <para>已原子发布的文件完整路径。</para></param>
/// <param name="ByteLength">The number of bytes published. <para>已发布的字节数。</para></param>
/// <param name="Sha256Hex">The upper-case SHA-256 of the published bytes.
/// <para>已发布字节的大写 SHA-256。</para></param>
public sealed record MtkPartitionReadRecord(MtkDaProtocol Family, string PartitionName, string DestinationPath,
    long ByteLength, string Sha256Hex);

/// <summary>
/// Every image one multi-row readback published, plus the single table observation used to resolve the names.
/// <para>一次多行回读发布的所有镜像，以及用于解析分区名的唯一分区表观测。</para>
/// </summary>
/// <param name="Family">The download-agent family that served the read.
/// <para>提供本次读取的下载代理家族。</para></param>
/// <param name="TableMetadataSha256">The metadata digest of the table read once for the whole batch.
/// <para>整批仅读取一次的分区表元数据摘要。</para></param>
/// <param name="Partitions">One record per published row, in request order.
/// <para>每个已发布行一条记录，按请求顺序排列。</para></param>
/// <param name="TotalBytes">The checked total of published bytes.
/// <para>经溢出检查的已发布总字节数。</para></param>
public sealed record MtkPartitionReadResult(MtkDaProtocol Family, string TableMetadataSha256,
    IReadOnlyList<MtkPartitionReadRecord> Partitions, long TotalBytes);

/// <summary>
/// The effective link speed after one negotiation, reported exactly as the agent applied it.
/// <para>一次速率协商后实际生效的链路速率，按代理实际应用的结果上报。</para>
/// </summary>
/// <param name="Family">The download-agent family that negotiated the speed.
/// <para>协商该速率的下载代理家族。</para></param>
/// <param name="RequestedSpeed">The numeric speed the caller asked for; only the Legacy UART applies it.
/// <para>调用方请求的数值速率；只有 Legacy 串口会应用它。</para></param>
/// <param name="AppliedSpeed">The stable token the agent reported, such as <c>921600 baud</c> or
/// <c>high-speed</c>. <para>代理上报的稳定标记，例如 <c>921600 baud</c> 或 <c>high-speed</c>。</para></param>
/// <param name="UsbSpeedCode">The Legacy USB speed code the agent reported afterwards (0 full, 1 high, 2 super),
/// or <see langword="null"/> for the XFlash family.
/// <para>随后代理上报的 Legacy USB 速度码（0 全速、1 高速、2 超高速）；XFlash 家族为
/// <see langword="null"/>。</para></param>
/// <param name="XFlashSpeed">The decoded XFlash speed, or <see langword="null"/> for the Legacy family.
/// <para>解码后的 XFlash 速度；Legacy 家族为 <see langword="null"/>。</para></param>
public sealed record MtkTransferSpeedResult(MtkDaProtocol Family, int RequestedSpeed, string AppliedSpeed,
    byte? UsbSpeedCode, MtkXFlashUsbSpeedKind? XFlashSpeed);

/// <summary>
/// The read-only identity a MediaTek boot handshake reported, together with the session stage and the storage
/// family discovered so far.
/// <para>联发科启动握手上报的只读身份，以及会话阶段与目前发现的存储家族。</para>
/// </summary>
/// <param name="Info">The hardware identity and security flags.
/// <para>硬件身份与安全标志。</para></param>
/// <param name="State">The session stage the identity was observed at.
/// <para>观测到该身份时的会话阶段。</para></param>
/// <param name="StorageFamily">The discovered storage family token, or <see langword="null"/> before any storage
/// discovery. <para>已发现的存储家族标记；尚未发现存储时为 <see langword="null"/>。</para></param>
/// <param name="StorageGeneration">The monotonic storage observation generation of the session.
/// <para>会话单调递增的存储观测代际。</para></param>
public sealed record MtkDeviceIdentity(MtkDeviceInfo Info, MtkSessionState State, string? StorageFamily,
    ulong StorageGeneration)
{
    /// <summary>Gets a single-language summary of the handshake.
    /// <para>获取本次握手的单语言摘要。</para></summary>
    /// <value>The hardware codes, the two version bytes, the secure-boot state, the storage family and the stage.
    /// <para>硬件码、两个版本字节、安全启动状态、存储家族与阶段。</para></value>
    public string Summary => $"MTK hardware 0x{Info.HardwareCode:X4} subcode 0x{Info.HardwareSubCode:X4}, " +
        $"hardware version 0x{Info.HardwareVersion:X4}, software version 0x{Info.SoftwareVersion:X4}, " +
        $"secure boot {(Info.SecureBootEnabled ? "enabled" : "disabled")}, bootloader {VersionText(Info.BlVersion)}, " +
        $"Boot ROM {VersionText(Info.BromVersion)}, storage {StorageFamily ?? "not discovered"}, stage {State}.";

    private static string VersionText(byte? value) => value is { } raw ? $"0x{raw:X2}" : "not reported";
}

/// <summary>
/// A prepared, Comm-held one-shot flash plan awaiting explicit confirmation. It exposes the operation count and the
/// total bytes the confirmation dialog must show, and it performs device writes only inside
/// <see cref="ExecuteAsync"/>.
/// <para>Comm 持有、已准备且等待显式确认的一次性刷写计划。它暴露确认框必须显示的操作数与总字节数，
/// 并且只在 <see cref="ExecuteAsync"/> 内执行设备写入。</para>
/// </summary>
/// <param name="family">The download-agent family the plan was prepared for.
/// <para>该计划所针对的下载代理家族。</para></param>
/// <param name="target">The physical partition or region the plan addresses, as a stable English label.
/// <para>计划所指向的物理分区或区域，使用稳定的英文标签。</para></param>
/// <param name="operationCount">The number of executable extents after preparation.
/// <para>准备完成后的可执行范围数量。</para></param>
/// <param name="totalBytes">The checked total of write and erase bytes, excluding readback.
/// <para>经溢出检查的写入与擦除字节总数，不含回读。</para></param>
/// <param name="execute">The bound execution that hands the retained plan to the session.
/// <para>把已持有的计划交给会话执行的绑定委托。</para></param>
/// <param name="state">Samples the retained plan's one-shot lifecycle state.
/// <para>采样已持有计划的单次生命周期状态。</para></param>
/// <param name="release">Releases the plan's retained source handles; the borrowed session stays open.
/// <para>释放计划持有的源句柄；借用来的会话保持打开。</para></param>
public sealed class MtkFlashPlanPreview(MtkDaProtocol family, string target, int operationCount, long totalBytes,
    Func<IProgress<MtkFlashPlanProgress>?, CancellationToken, Task<MtkFlashPlanResult>> execute,
    Func<MtkFlashPlanState> state, Action release) : IDisposable
{
    /// <summary>Gets the download-agent family the plan was prepared for.
    /// <para>获取该计划所针对的下载代理家族。</para></summary>
    /// <value>The explicitly selected family; no fallback occurs.
    /// <para>显式选定的家族；不发生回退。</para></value>
    public MtkDaProtocol Family { get; } = family;

    /// <summary>Gets the physical partition or region the plan addresses.
    /// <para>获取计划所指向的物理分区或区域。</para></summary>
    /// <value>A stable English label suited to a confirmation dialog.
    /// <para>适合确认框显示的稳定英文标签。</para></value>
    public string Target { get; } = target;

    /// <summary>Gets the number of executable extents, which is the operation count the dialog shows.
    /// <para>获取可执行范围数量，即确认框显示的操作数。</para></summary>
    /// <value>The extent count after preparation. <para>准备完成后的范围数量。</para></value>
    public int OperationCount { get; } = operationCount;

    /// <summary>Gets the planned write and erase bytes, excluding readback.
    /// <para>获取计划的写入与擦除字节数，不含回读。</para></summary>
    /// <value>The checked total. <para>防溢出累加的总量。</para></value>
    public long TotalBytes { get; } = totalBytes;

    /// <summary>Gets the retained plan's one-shot lifecycle state.
    /// <para>获取已持有计划的单次生命周期状态。</para></summary>
    /// <value>The current state; a running plan rejects disposal.
    /// <para>当前状态；正在运行的计划会拒绝释放。</para></value>
    public MtkFlashPlanState State => state();

    /// <summary>Gets the completion totals of the last successful execution, or <see langword="null"/> before one.
    /// <para>获取最近一次成功执行的完成总量；尚未成功执行时为 <see langword="null"/>。</para></summary>
    /// <value>The totals the execution returned. <para>执行返回的完成总量。</para></value>
    public MtkFlashPlanResult? Result { get; private set; }

    /// <summary>
    /// Executes the retained plan exactly once, after the caller confirmed the operation count and the total bytes;
    /// no retry, rollback or second confirmation is performed here.
    /// <para>在调用方确认操作数与总字节数之后恰好执行一次已持有的计划；此处不重试、不回滚，也不再二次确认。</para>
    /// </summary>
    /// <param name="progress">Optional phase-local progress, whose source step index maps it back to a row.
    /// <para>可选的阶段内进度，其来源步骤索引可映射回对应行。</para></param>
    /// <param name="cancellationToken">Execution cancellation token. <para>执行取消令牌。</para></param>
    /// <returns>The completion totals, excluding sparse holes and readback.
    /// <para>完成总量，不含稀疏空洞与回读。</para></returns>
    public async Task<MtkFlashPlanResult> ExecuteAsync(IProgress<MtkFlashPlanProgress>? progress,
        CancellationToken cancellationToken)
    {
        var result = await execute(progress, cancellationToken).ConfigureAwait(false);
        Result = result;
        return result;
    }

    /// <summary>Releases the plan's retained sources; the borrowed session and the device lease stay untouched.
    /// <para>释放计划持有的源；借用来的会话与设备租约保持不变。</para></summary>
    public void Dispose() => release();
}

/// <summary>
/// MediaTek multi-step maintenance work that runs on a session the device monitor already leased. The host keeps
/// the lease so the preloader handshake window is not paid twice; every device exchange, plan execution and
/// published byte stays here.
/// <para>在设备监视器已租用的会话上执行的联发科多步维护工作。租约由宿主保留，以免第二次等待 preloader 握手窗口；
/// 所有设备交换、计划执行与落盘字节都在此完成。</para>
/// </summary>
public static class MtkMaintenanceOperations
{
    /// <summary>
    /// Captures RPMB bytes through the matching download-agent family and publishes them with an atomic replace.
    /// <para>通过匹配的下载代理家族捕获 RPMB 字节，并以原子替换方式落盘。</para>
    /// </summary>
    /// <param name="session">A leased MTK session whose active family matches <see cref="MtkRpmbCaptureRequest.Family"/>.
    /// <para>已租用的联发科会话，其活动家族需与 <see cref="MtkRpmbCaptureRequest.Family"/> 一致。</para></param>
    /// <param name="request">The family, shape, range, bounds and destination.
    /// <para>家族、形态、范围、边界与目标文件。</para></param>
    /// <param name="progress">Optional phase progress labelled <c>rpmb</c>. <para>可选的、标签为 <c>rpmb</c> 的阶段进度。</para></param>
    /// <param name="cancellationToken">Cancellation for the exchange and the publish.
    /// <para>交换与落盘的取消令牌。</para></param>
    /// <returns>The published byte count, digest and device-reported numbers.
    /// <para>落盘字节数、摘要以及设备上报的数值。</para></returns>
    /// <exception cref="ArgumentNullException"><paramref name="session"/> or <paramref name="request"/> is null.
    /// <para><paramref name="session"/> 或 <paramref name="request"/> 为 null。</para></exception>
    /// <exception cref="ArgumentException">The destination path is blank. <para>目标路径为空白。</para></exception>
    /// <exception cref="InvalidOperationException">The request carries the authenticated-write opt-in; no byte is
    /// read and no file is created. <para>请求携带认证写入开关；不读取任何字节，也不创建文件。</para></exception>
    /// <exception cref="NotSupportedException">The family cannot speak the requested shape.
    /// <para>该家族无法表达所请求的形态。</para></exception>
    /// <exception cref="OperationCanceledException">The token was already cancelled; the endpoint is untouched.
    /// <para>令牌已被取消；端点未被接触。</para></exception>
    /// <exception cref="ArgumentOutOfRangeException">The byte range is empty or negative, or the DA-side bounds
    /// reject the range. <para>字节范围为空或为负，或代理侧边界拒绝该范围。</para></exception>
    public static async Task<MtkRpmbCaptureResult> CaptureRpmbAsync(MtkSession session, MtkRpmbCaptureRequest request,
        IProgress<MtkMaintenanceProgress>? progress, CancellationToken cancellationToken = default)
    {
        ArgumentNullException.ThrowIfNull(session);
        ArgumentNullException.ThrowIfNull(request);
        ArgumentException.ThrowIfNullOrWhiteSpace(request.DestinationPath);
        ValidateRpmbCaptureRequest(request);
        cancellationToken.ThrowIfCancellationRequested();
        var options = ReadOnlyOptions(request.Options);
        if (request.Mode == MtkRpmbCaptureMode.ByteRange)
        {
            ArgumentOutOfRangeException.ThrowIfNegative(request.ByteOffset);
            ArgumentOutOfRangeException.ThrowIfNegativeOrZero(request.ByteLength);
        }

        progress?.Report(new MtkMaintenanceProgress("rpmb", 5,
            $"Reading the RPMB area through the {request.Family} download agent."));
        var capture = await ReadCaptureAsync(session, request, options, cancellationToken).ConfigureAwait(false);
        progress?.Report(new MtkMaintenanceProgress("rpmb", 60,
            $"Publishing {capture.Bytes.LongLength} captured byte(s) atomically."));
        var result = await PublishAsync(request.DestinationPath, capture, request.Family, request.Mode,
            cancellationToken).ConfigureAwait(false);
        progress?.Report(new MtkMaintenanceProgress("rpmb", 100, "RPMB capture published."));
        return result;
    }

    /// <summary>
    /// Refuses a capture request before any device byte is sent when it asks for RPMB mutation or an unsupported
    /// family and shape pair. <para>当请求要求修改 RPMB，或家族与形态组合不受支持时，在发送任何设备字节之前拒绝该捕获请求。</para>
    /// </summary>
    /// <param name="request">The request to validate. <para>待校验的请求。</para></param>
    /// <exception cref="ArgumentNullException"><paramref name="request"/> is null.
    /// <para><paramref name="request"/> 为 null。</para></exception>
    /// <exception cref="InvalidOperationException">The authenticated-write opt-in is set.
    /// <para>认证写入开关已被设置。</para></exception>
    /// <exception cref="NotSupportedException">The family cannot speak the requested shape.
    /// <para>该家族无法表达所请求的形态。</para></exception>
    public static void ValidateRpmbCaptureRequest(MtkRpmbCaptureRequest request)
    {
        ArgumentNullException.ThrowIfNull(request);
        RequireReadOnlyRequest(request);
        RequireSupportedShape(request.Family, request.Mode);
    }

    /// <summary>Explains which captures a family cannot perform, without contacting the device.
    /// <para>说明某家族无法执行哪类捕获，且不会联系设备。</para></summary>
    /// <param name="family">The download-agent family under evaluation.
    /// <para>待判定的下载代理家族。</para></param>
    /// <param name="mode">The addressing shape under evaluation.
    /// <para>待判定的寻址形态。</para></param>
    /// <returns>The refusal reason, or <see langword="null"/> when the family supports the shape.
    /// <para>拒绝原因；该家族支持此形态时为 <see langword="null"/>。</para></returns>
    public static string? DescribeRpmbShapeRefusal(MtkDaProtocol family, MtkRpmbCaptureMode mode) => (family, mode) switch
    {
        (MtkDaProtocol.XFlash, MtkRpmbCaptureMode.ByteRange) =>
            "The XFlash download agent addresses RPMB by frame index only, so a byte range cannot be read on this family.",
        (MtkDaProtocol.Xml, MtkRpmbCaptureMode.ByteRange) =>
            "The XML download agent addresses RPMB by frame index only, so a byte range cannot be read on this family.",
        (MtkDaProtocol.Legacy, MtkRpmbCaptureMode.Frames) =>
            "The Legacy download agent reads RPMB as raw partition bytes and exposes no frame indexing or per-frame authentication status.",
        (MtkDaProtocol.Legacy, MtkRpmbCaptureMode.FullArea) =>
            "The Legacy download agent reports no RPMB area size before a read, so a whole-area dump cannot be bounded on this family.",
        (MtkDaProtocol.XFlash, MtkRpmbCaptureMode.Frames) or (MtkDaProtocol.XFlash, MtkRpmbCaptureMode.FullArea)
            or (MtkDaProtocol.Xml, MtkRpmbCaptureMode.Frames) or (MtkDaProtocol.Xml, MtkRpmbCaptureMode.FullArea)
            or (MtkDaProtocol.Legacy, MtkRpmbCaptureMode.ByteRange) => null,
        _ => $"The download-agent family {family} or the capture shape {mode} is not a supported combination."
    };

    /// <summary>Reads the XFlash GPT and runs explicit raw partition steps against it.
    /// <para>读取 XFlash GPT，并针对它执行显式的原始分区步骤。</para></summary>
    /// <param name="session">A leased XFlash session. <para>已租用的 XFlash 会话。</para></param>
    /// <param name="physicalPartition">Physical user region that holds the table.
    /// <para>持有分区表的物理用户区域。</para></param>
    /// <param name="steps">Explicit named operations; no hidden erase or padding is added.
    /// <para>显式命名的操作；不添加隐藏的擦除或填充。</para></param>
    /// <param name="progress">Optional plan progress. <para>可选的计划进度。</para></param>
    /// <param name="eraseTimeoutMs">The deadline for each erase range.
    /// <para>每个擦除范围的截止时间。</para></param>
    /// <param name="cancellationToken">Cancels the observation, the preparation and the run.
    /// <para>取消观测、准备与运行。</para></param>
    /// <returns>The completion totals. <para>完成总量。</para></returns>
    /// <exception cref="ArgumentNullException"><paramref name="session"/> or <paramref name="steps"/> is null.
    /// <para><paramref name="session"/> 或 <paramref name="steps"/> 为 null。</para></exception>
    public static async Task<MtkFlashPlanResult> FlashXFlashPartitionAsync(MtkSession session,
        uint physicalPartition, IReadOnlyList<MtkPartitionFlashStep> steps,
        IProgress<MtkFlashPlanProgress>? progress, int eraseTimeoutMs, CancellationToken cancellationToken = default)
    {
        ArgumentNullException.ThrowIfNull(session);
        ArgumentNullException.ThrowIfNull(steps);
        var snapshot = await session.ReadXFlashGptAsync(physicalPartition, cancellationToken).ConfigureAwait(false);
        using var plan = MtkFlashPlan.Prepare(snapshot, steps, cancellationToken);
        return await session.ExecuteXFlashPlanAsync(plan, progress, eraseTimeoutMs, cancellationToken)
            .ConfigureAwait(false);
    }

    /// <summary>Reads the XFlash GPT and runs explicit Scatter steps against the selected layout.
    /// <para>读取 XFlash GPT，并针对所选布局执行显式的 Scatter 步骤。</para></summary>
    /// <param name="session">A leased XFlash session. <para>已租用的 XFlash 会话。</para></param>
    /// <param name="physicalPartition">Physical user region that holds the table.
    /// <para>持有分区表的物理用户区域。</para></param>
    /// <param name="layout">Explicitly selected Scatter storage layout; no automatic fallback occurs.
    /// <para>显式选定的 Scatter 存储布局；不发生自动回退。</para></param>
    /// <param name="steps">Explicit named Scatter operations; no hidden erase or padding is added.
    /// <para>显式命名的 Scatter 操作；不添加隐藏的擦除或填充。</para></param>
    /// <param name="progress">Optional plan progress. <para>可选的计划进度。</para></param>
    /// <param name="eraseTimeoutMs">The deadline for each erase range.
    /// <para>每个擦除范围的截止时间。</para></param>
    /// <param name="cancellationToken">Cancels the observation, the reconciliation and the run.
    /// <para>取消观测、核对与运行。</para></param>
    /// <returns>The completion totals. <para>完成总量。</para></returns>
    /// <exception cref="ArgumentNullException"><paramref name="session"/>, <paramref name="layout"/> or
    /// <paramref name="steps"/> is null. <para><paramref name="session"/>、<paramref name="layout"/> 或
    /// <paramref name="steps"/> 为 null。</para></exception>
    public static async Task<MtkFlashPlanResult> FlashXFlashScatterAsync(MtkSession session,
        uint physicalPartition, MtkScatterStorage layout, IReadOnlyList<MtkScatterFlashStep> steps,
        IProgress<MtkFlashPlanProgress>? progress, int eraseTimeoutMs, CancellationToken cancellationToken = default)
    {
        ArgumentNullException.ThrowIfNull(session);
        ArgumentNullException.ThrowIfNull(layout);
        ArgumentNullException.ThrowIfNull(steps);
        var snapshot = await session.ReadXFlashGptAsync(physicalPartition, cancellationToken).ConfigureAwait(false);
        using var plan = MtkFlashPlan.Prepare(snapshot, layout, steps, cancellationToken);
        return await session.ExecuteXFlashPlanAsync(plan, progress, eraseTimeoutMs, cancellationToken)
            .ConfigureAwait(false);
    }

    /// <summary>Reads the Legacy GPT and runs explicit partition steps against it.
    /// <para>读取 Legacy GPT，并针对它执行显式的分区步骤。</para></summary>
    /// <param name="session">A leased Legacy session. <para>已租用的 Legacy 会话。</para></param>
    /// <param name="physicalPartition">Physical user region that holds the table.
    /// <para>持有分区表的物理用户区域。</para></param>
    /// <param name="steps">Explicit named operations; no hidden erase or padding is added.
    /// <para>显式命名的操作；不添加隐藏的擦除或填充。</para></param>
    /// <param name="progress">Optional plan progress. <para>可选的计划进度。</para></param>
    /// <param name="eraseTimeoutMs">The deadline for each erase range.
    /// <para>每个擦除范围的截止时间。</para></param>
    /// <param name="cancellationToken">Cancels the observation, the preparation and the run.
    /// <para>取消观测、准备与运行。</para></param>
    /// <returns>The completion totals. <para>完成总量。</para></returns>
    /// <exception cref="ArgumentNullException"><paramref name="session"/> or <paramref name="steps"/> is null.
    /// <para><paramref name="session"/> 或 <paramref name="steps"/> 为 null。</para></exception>
    public static async Task<MtkFlashPlanResult> FlashLegacyPartitionAsync(MtkSession session,
        byte physicalPartition, IReadOnlyList<MtkLegacyPartitionFlashStep> steps,
        IProgress<MtkFlashPlanProgress>? progress, int eraseTimeoutMs, CancellationToken cancellationToken = default)
    {
        ArgumentNullException.ThrowIfNull(session);
        ArgumentNullException.ThrowIfNull(steps);
        var snapshot = await session.ReadLegacyGptAsync(physicalPartition, cancellationToken).ConfigureAwait(false);
        using var plan = MtkLegacyFlashPlan.Prepare(snapshot, steps, cancellationToken);
        return await session.ExecuteLegacyPlanAsync(plan, progress, eraseTimeoutMs, cancellationToken)
            .ConfigureAwait(false);
    }

    /// <summary>Reads the XML GPT and runs explicit partition steps against it.
    /// <para>读取 XML GPT，并针对它执行显式的分区步骤。</para></summary>
    /// <param name="session">A leased XML session. <para>已租用的 XML 会话。</para></param>
    /// <param name="region">Region token that holds the table. <para>持有分区表的区域标记。</para></param>
    /// <param name="steps">Explicit named operations; no hidden erase or padding is added.
    /// <para>显式命名的操作；不添加隐藏的擦除或填充。</para></param>
    /// <param name="progress">Optional plan progress. <para>可选的计划进度。</para></param>
    /// <param name="eraseTimeoutMs">The deadline for each erase range.
    /// <para>每个擦除范围的截止时间。</para></param>
    /// <param name="cancellationToken">Cancels the observation, the preparation and the run.
    /// <para>取消观测、准备与运行。</para></param>
    /// <returns>The completion totals. <para>完成总量。</para></returns>
    /// <exception cref="ArgumentNullException"><paramref name="session"/> or <paramref name="steps"/> is null.
    /// <para><paramref name="session"/> 或 <paramref name="steps"/> 为 null。</para></exception>
    public static async Task<MtkFlashPlanResult> FlashXmlPartitionAsync(MtkSession session, string region,
        IReadOnlyList<MtkXmlPartitionFlashStep> steps, IProgress<MtkFlashPlanProgress>? progress, int eraseTimeoutMs,
        CancellationToken cancellationToken = default)
    {
        ArgumentNullException.ThrowIfNull(session);
        ArgumentNullException.ThrowIfNull(steps);
        var snapshot = await session.ReadXmlGptAsync(region, cancellationToken: cancellationToken)
            .ConfigureAwait(false);
        using var plan = MtkXmlFlashPlan.Prepare(snapshot, steps, cancellationToken);
        return await session.ExecuteXmlPlanAsync(plan, progress, eraseTimeoutMs, cancellationToken)
            .ConfigureAwait(false);
    }

    /// <summary>Reads the XFlash GPT and erases the named partition's reported extent without writing an image.
    /// <para>读取 XFlash GPT，并擦除指定分区上报的完整范围，不写入任何镜像。</para></summary>
    /// <param name="session">A leased XFlash session. <para>已租用的 XFlash 会话。</para></param>
    /// <param name="physicalPartition">Physical user region that holds the table.
    /// <para>持有分区表的物理用户区域。</para></param>
    /// <param name="partition">Partition name to erase. <para>要擦除的分区名。</para></param>
    /// <param name="progress">Optional plan progress. <para>可选的计划进度。</para></param>
    /// <param name="eraseTimeoutMs">The deadline for each erase range.
    /// <para>每个擦除范围的截止时间。</para></param>
    /// <param name="cancellationToken">Cancels the observation, the preparation and the run.
    /// <para>取消观测、准备与运行。</para></param>
    /// <returns>The completion totals, whose written bytes are zero.
    /// <para>完成总量，其中写入字节数为零。</para></returns>
    /// <exception cref="ArgumentNullException"><paramref name="session"/> is null.
    /// <para><paramref name="session"/> 为 null。</para></exception>
    /// <exception cref="KeyNotFoundException">The partition name is absent from the GPT table.
    /// <para>GPT 表中不存在该分区名。</para></exception>
    public static async Task<MtkFlashPlanResult> EraseXFlashPartitionAsync(MtkSession session,
        uint physicalPartition, string partition, IProgress<MtkFlashPlanProgress>? progress, int eraseTimeoutMs,
        CancellationToken cancellationToken = default)
    {
        ArgumentNullException.ThrowIfNull(session);
        var snapshot = await session.ReadXFlashGptAsync(physicalPartition, cancellationToken).ConfigureAwait(false);
        var length = snapshot.Table.FindPartition(partition).ByteLength;
        using var plan = MtkFlashPlan.Prepare(snapshot,
            [new MtkPartitionFlashStep(MtkFlashStepKind.Erase, partition, 0, length)], cancellationToken);
        return await session.ExecuteXFlashPlanAsync(plan, progress, eraseTimeoutMs, cancellationToken)
            .ConfigureAwait(false);
    }

    /// <summary>Reads the Legacy GPT and erases the named partition's reported extent without writing an image.
    /// <para>读取 Legacy GPT，并擦除指定分区上报的完整范围，不写入任何镜像。</para></summary>
    /// <param name="session">A leased Legacy session. <para>已租用的 Legacy 会话。</para></param>
    /// <param name="physicalPartition">Physical user region that holds the table.
    /// <para>持有分区表的物理用户区域。</para></param>
    /// <param name="partition">Partition name to erase. <para>要擦除的分区名。</para></param>
    /// <param name="progress">Optional plan progress. <para>可选的计划进度。</para></param>
    /// <param name="eraseTimeoutMs">The deadline for each erase range.
    /// <para>每个擦除范围的截止时间。</para></param>
    /// <param name="cancellationToken">Cancels the observation, the preparation and the run.
    /// <para>取消观测、准备与运行。</para></param>
    /// <returns>The completion totals, whose written bytes are zero.
    /// <para>完成总量，其中写入字节数为零。</para></returns>
    /// <exception cref="ArgumentNullException"><paramref name="session"/> is null.
    /// <para><paramref name="session"/> 为 null。</para></exception>
    /// <exception cref="KeyNotFoundException">The partition name is absent from the GPT table.
    /// <para>GPT 表中不存在该分区名。</para></exception>
    public static async Task<MtkFlashPlanResult> EraseLegacyPartitionAsync(MtkSession session,
        byte physicalPartition, string partition, IProgress<MtkFlashPlanProgress>? progress, int eraseTimeoutMs,
        CancellationToken cancellationToken = default)
    {
        ArgumentNullException.ThrowIfNull(session);
        var snapshot = await session.ReadLegacyGptAsync(physicalPartition, cancellationToken).ConfigureAwait(false);
        var length = snapshot.Table.FindPartition(partition).ByteLength;
        using var plan = MtkLegacyFlashPlan.Prepare(snapshot,
            [new MtkLegacyPartitionFlashStep(partition, MtkFlashStepKind.Erase, 0, length)], cancellationToken);
        return await session.ExecuteLegacyPlanAsync(plan, progress, eraseTimeoutMs, cancellationToken)
            .ConfigureAwait(false);
    }

    /// <summary>Reads the XML GPT and erases the named partition's reported extent without writing an image.
    /// <para>读取 XML GPT，并擦除指定分区上报的完整范围，不写入任何镜像。</para></summary>
    /// <param name="session">A leased XML session. <para>已租用的 XML 会话。</para></param>
    /// <param name="region">Region token that holds the table. <para>持有分区表的区域标记。</para></param>
    /// <param name="partition">Partition name to erase. <para>要擦除的分区名。</para></param>
    /// <param name="progress">Optional plan progress. <para>可选的计划进度。</para></param>
    /// <param name="eraseTimeoutMs">The deadline for each erase range.
    /// <para>每个擦除范围的截止时间。</para></param>
    /// <param name="cancellationToken">Cancels the observation, the preparation and the run.
    /// <para>取消观测、准备与运行。</para></param>
    /// <returns>The completion totals, whose written bytes are zero.
    /// <para>完成总量，其中写入字节数为零。</para></returns>
    /// <exception cref="ArgumentNullException"><paramref name="session"/> is null.
    /// <para><paramref name="session"/> 为 null。</para></exception>
    /// <exception cref="KeyNotFoundException">The partition name is absent from the GPT table.
    /// <para>GPT 表中不存在该分区名。</para></exception>
    public static async Task<MtkFlashPlanResult> EraseXmlPartitionAsync(MtkSession session, string region,
        string partition, IProgress<MtkFlashPlanProgress>? progress, int eraseTimeoutMs,
        CancellationToken cancellationToken = default)
    {
        ArgumentNullException.ThrowIfNull(session);
        var snapshot = await session.ReadXmlGptAsync(region, cancellationToken: cancellationToken)
            .ConfigureAwait(false);
        var length = snapshot.Table.FindPartition(partition).ByteLength;
        using var plan = MtkXmlFlashPlan.Prepare(snapshot,
            [new MtkXmlPartitionFlashStep(partition, MtkFlashStepKind.Erase, 0, length)], cancellationToken);
        return await session.ExecuteXmlPlanAsync(plan, progress, eraseTimeoutMs, cancellationToken)
            .ConfigureAwait(false);
    }

    /// <summary>Reads the XFlash GPT and pulls the named partition into a destination file.
    /// <para>读取 XFlash GPT，并把指定分区拉取到目标文件。</para></summary>
    /// <param name="session">A leased XFlash session. <para>已租用的 XFlash 会话。</para></param>
    /// <param name="physicalPartition">Physical user region that holds the table.
    /// <para>持有分区表的物理用户区域。</para></param>
    /// <param name="partitionName">Partition name to read. <para>要读取的分区名。</para></param>
    /// <param name="destinationPath">Destination file inside an existing directory.
    /// <para>位于已存在目录中的目标文件。</para></param>
    /// <param name="cancellationToken">Cancels the observation, the read and the publish.
    /// <para>取消观测、读取与落盘。</para></param>
    /// <returns>A task completing after the destination was atomically published.
    /// <para>目标文件原子发布后完成的任务。</para></returns>
    /// <exception cref="ArgumentNullException"><paramref name="session"/> is null.
    /// <para><paramref name="session"/> 为 null。</para></exception>
    public static async Task ReadXFlashPartitionToFileAsync(MtkSession session, uint physicalPartition,
        string partitionName, string destinationPath, CancellationToken cancellationToken = default)
    {
        ArgumentNullException.ThrowIfNull(session);
        var snapshot = await session.ReadXFlashGptAsync(physicalPartition, cancellationToken).ConfigureAwait(false);
        await session.ReadXFlashPartitionToFileAsync(snapshot, partitionName, destinationPath,
            cancellationToken: cancellationToken).ConfigureAwait(false);
    }

    /// <summary>Reads the Legacy GPT and pulls the named partition into a destination file.
    /// <para>读取 Legacy GPT，并把指定分区拉取到目标文件。</para></summary>
    /// <param name="session">A leased Legacy session. <para>已租用的 Legacy 会话。</para></param>
    /// <param name="physicalPartition">Physical user region that holds the table.
    /// <para>持有分区表的物理用户区域。</para></param>
    /// <param name="partitionName">Partition name to read. <para>要读取的分区名。</para></param>
    /// <param name="destinationPath">Destination file inside an existing directory.
    /// <para>位于已存在目录中的目标文件。</para></param>
    /// <param name="cancellationToken">Cancels the observation, the read and the publish.
    /// <para>取消观测、读取与落盘。</para></param>
    /// <returns>A task completing after the destination was atomically published.
    /// <para>目标文件原子发布后完成的任务。</para></returns>
    /// <exception cref="ArgumentNullException"><paramref name="session"/> is null.
    /// <para><paramref name="session"/> 为 null。</para></exception>
    public static async Task ReadLegacyPartitionToFileAsync(MtkSession session, byte physicalPartition,
        string partitionName, string destinationPath, CancellationToken cancellationToken = default)
    {
        ArgumentNullException.ThrowIfNull(session);
        var snapshot = await session.ReadLegacyGptAsync(physicalPartition, cancellationToken).ConfigureAwait(false);
        await session.ReadLegacyPartitionToFileAsync(snapshot, partitionName, destinationPath,
            cancellationToken: cancellationToken).ConfigureAwait(false);
    }

    /// <summary>Reads the XML GPT and pulls the named partition into a destination file.
    /// <para>读取 XML GPT，并把指定分区拉取到目标文件。</para></summary>
    /// <param name="session">A leased XML session. <para>已租用的 XML 会话。</para></param>
    /// <param name="region">Region token that holds the table. <para>持有分区表的区域标记。</para></param>
    /// <param name="partitionName">Partition name to read. <para>要读取的分区名。</para></param>
    /// <param name="destinationPath">Destination file inside an existing directory.
    /// <para>位于已存在目录中的目标文件。</para></param>
    /// <param name="cancellationToken">Cancels the observation, the read and the publish.
    /// <para>取消观测、读取与落盘。</para></param>
    /// <returns>A task completing after the destination was atomically published.
    /// <para>目标文件原子发布后完成的任务。</para></returns>
    /// <exception cref="ArgumentNullException"><paramref name="session"/> is null.
    /// <para><paramref name="session"/> 为 null。</para></exception>
    public static async Task ReadXmlPartitionToFileAsync(MtkSession session, string region, string partitionName,
        string destinationPath, CancellationToken cancellationToken = default)
    {
        ArgumentNullException.ThrowIfNull(session);
        var snapshot = await session.ReadXmlGptAsync(region, cancellationToken: cancellationToken)
            .ConfigureAwait(false);
        await session.ReadXmlPartitionToFileAsync(snapshot, partitionName, destinationPath,
            cancellationToken: cancellationToken).ConfigureAwait(false);
    }

    private const int MaximumChunkBytes = 1024 * 1024;
    private const int MaximumWholeFlashRegions = 64;
    private const int LegacySectorBytes = 512;

    /// <summary>Hard cap on one raw-sector extent, applied before any buffer is allocated.
    /// <para>单段原始扇区范围的硬性上限，在任何缓冲区分配之前生效。</para></summary>
    /// <value>One TiB, above every region a phone download agent reports.
    /// <para>1 TiB，高于手机下载代理上报的任何区域。</para></value>
    public const long MaximumExtentBytes = 1L << 40;

    private const string WholeFlashVerb = "rf";
    private const string RawSectorVerb = "rs";
    private const string NorRegionName = "NOR-DEVICE";

    /// <summary>Characters rejected in a file name, including the directory separators.
    /// <para>文件名中拒绝的字符，含目录分隔符。</para></summary>
    private static readonly SearchValues<char> InvalidFileNameChars = SearchValues.Create(Path.GetInvalidFileNameChars());

    /// <summary>Reads every ordinary region the running agent reported, from address zero to its reported
    /// capacity, publishing one image per region into an existing directory.
    /// <para>读取运行中代理上报的每个普通区域，从零地址到其上报容量，每个区域向已存在目录发布一份镜像。</para></summary>
    /// <param name="session">A session whose storage geometry the named family already discovered.
    /// <para>已由该命名家族发现存储几何信息的会话。</para></param>
    /// <param name="family">The download agent family that serves every region; no fallback occurs.
    /// <para>为每个区域提供服务的下载代理家族；不发生回退。</para></param>
    /// <param name="directoryPath">Existing directory that receives one binary image file per region.
    /// <para>接收每个区域一份二进制镜像文件的已存在目录。</para></param>
    /// <param name="progress">Optional per-chunk progress; one hundred percent is not publication success.
    /// <para>可选的分块进度；跑满 100% 不等于发布成功。</para></param>
    /// <param name="ct">Cancellation honoured before the first device byte and between every chunk.
    /// <para>在首个设备字节之前以及每块之间都会响应的取消令牌。</para></param>
    /// <returns>One record per published region plus the checked total published byte count.
    /// <para>每个已发布区域一条记录，并附经溢出检查的发布总字节数。</para></returns>
    /// <exception cref="ArgumentNullException"><paramref name="session"/> is null.
    /// <para><paramref name="session"/> 为 null。</para></exception>
    /// <exception cref="ArgumentException"><paramref name="directoryPath"/> is empty or whitespace.
    /// <para><paramref name="directoryPath"/> 为空或仅空白。</para></exception>
    /// <exception cref="ArgumentOutOfRangeException"><paramref name="family"/> is not a defined agent family.
    /// <para><paramref name="family"/> 不是已定义的代理家族。</para></exception>
    /// <exception cref="InvalidOperationException">The family has not reported geometry, or reports no ordinary
    /// region with a positive capacity. <para>该家族未上报几何信息，或没有容量为正的普通区域。</para></exception>
    /// <exception cref="NotSupportedException">The family's read path cannot address storage in bytes, or too
    /// many regions are reported. <para>该家族读取路径无法按字节寻址存储，或上报的区域过多。</para></exception>
    /// <exception cref="DirectoryNotFoundException">The output directory does not exist.
    /// <para>输出目录不存在。</para></exception>
    /// <exception cref="OperationCanceledException">Cancellation was requested at any cooperative point.
    /// <para>在任一协作点请求了取消。</para></exception>
    /// <exception cref="IOException">A staged image did not match its requested length or digest, or
    /// publication failed. <para>暂存镜像与请求长度或摘要不符，或发布失败。</para></exception>
    public static async Task<MtkBulkReadResult> ReadWholeFlashAsync(MtkSession session, MtkDaProtocol family,
        string directoryPath, IProgress<MtkMaintenanceProgress>? progress, CancellationToken ct)
    {
        ArgumentNullException.ThrowIfNull(session);
        ArgumentException.ThrowIfNullOrWhiteSpace(directoryPath);
        ct.ThrowIfCancellationRequested();
        var directory = Path.GetFullPath(directoryPath);
        if (!Directory.Exists(directory))
        {
            throw new DirectoryNotFoundException(
                $"The whole-flash output directory '{directory}' does not exist.");
        }

        var regions = ResolveRegions(session, family);
        var records = new List<MtkBulkReadRecord>(regions.Count);
        foreach (var region in regions)
        {
            ct.ThrowIfCancellationRequested();
            var destination = Path.Combine(directory, SafeRegionFileName(region.Name));
            records.Add(await CaptureAsync(session, family, WholeFlashVerb, region, destination, 0,
                region.CapacityBytes, expectedSha256Hex: null, progress, ct).ConfigureAwait(false));
        }

        var total = 0L;
        foreach (var record in records)
        {
            total = checked(total + record.ByteLength);
        }

        progress?.Report(new MtkMaintenanceProgress(WholeFlashVerb, 100,
            $"Published {records.Count} {family} whole-flash region images totalling {total} bytes into '{directory}'."));
        return new MtkBulkReadResult(family, WholeFlashVerb, records, total);
    }

    /// <summary>Reads a raw sector window out of one selected physical region and publishes exactly one file.
    /// <para>从某个选定物理区域读取一段原始扇区窗口，并恰好发布一份文件。</para></summary>
    /// <param name="session">A session whose storage geometry the named family already discovered.
    /// <para>已由该命名家族发现存储几何信息的会话。</para></param>
    /// <param name="family">The download agent family that serves the read; no fallback occurs.
    /// <para>提供本次读取的下载代理家族；不发生回退。</para></param>
    /// <param name="region">The physical region: a decimal XFlash or Legacy partition identifier, or an exact
    /// XML region token. <para>物理区域：十进制 XFlash/Legacy 分区标识符，或精确的 XML 区域标记。</para></param>
    /// <param name="startSector">The zero-based region-relative sector index.
    /// <para>从零开始的区域相对扇区序号。</para></param>
    /// <param name="sectorCount">The positive number of sectors to read. <para>要读取的正数扇区数量。</para></param>
    /// <param name="destinationPath">Destination file inside an existing directory; replaced only on success.
    /// <para>位于已存在目录中的目标文件；仅在成功时被替换。</para></param>
    /// <param name="expectedSha256Hex">Optional digest the published bytes must match; compared before
    /// publication. <para>可选的必须匹配摘要；在发布之前比对。</para></param>
    /// <param name="progress">Optional per-chunk progress; one hundred percent is not publication success.
    /// <para>可选的分块进度；跑满 100% 不等于发布成功。</para></param>
    /// <param name="ct">Cancellation honoured before the first device byte and between every chunk.
    /// <para>在首个设备字节之前以及每块之间都会响应的取消令牌。</para></param>
    /// <returns>The published image's family, region, byte range, SHA-256 and chunk bound.
    /// <para>已发布镜像的家族、区域、字节范围、SHA-256 与分块上限。</para></returns>
    /// <exception cref="ArgumentNullException"><paramref name="session"/> or <paramref name="region"/> is null.
    /// <para><paramref name="session"/> 或 <paramref name="region"/> 为 null。</para></exception>
    /// <exception cref="ArgumentException">The region or destination path is blank or misnamed for a
    /// block-addressed family. <para>区域或目标路径为空白，或对按块寻址家族命名无效。</para></exception>
    /// <exception cref="ArgumentOutOfRangeException"><paramref name="startSector"/> is negative,
    /// <paramref name="sectorCount"/> is not positive, or the window leaves the reported region.
    /// <para><paramref name="startSector"/> 为负、<paramref name="sectorCount"/> 非正，或窗口超出上报区域。</para></exception>
    /// <exception cref="InvalidOperationException">The family has not reported geometry.
    /// <para>该家族未上报几何信息。</para></exception>
    /// <exception cref="NotSupportedException">The family cannot address that region in bytes, or the region
    /// was not reported. <para>该家族无法按字节寻址该区域，或该区域未被上报。</para></exception>
    /// <exception cref="DirectoryNotFoundException">The destination directory does not exist.
    /// <para>目标目录不存在。</para></exception>
    /// <exception cref="OperationCanceledException">Cancellation was requested at any cooperative point.
    /// <para>在任一协作点请求了取消。</para></exception>
    /// <exception cref="IOException">The staged image mismatched its requested length or digest, or
    /// publication failed. <para>暂存镜像与请求长度或摘要不符，或发布失败。</para></exception>
    public static async Task<MtkBulkReadRecord> ReadSectorsAsync(MtkSession session, MtkDaProtocol family,
        string region, long startSector, long sectorCount, string destinationPath, string? expectedSha256Hex = null,
        IProgress<MtkMaintenanceProgress>? progress = null, CancellationToken ct = default)
    {
        ArgumentNullException.ThrowIfNull(session);
        ArgumentException.ThrowIfNullOrWhiteSpace(region);
        ArgumentException.ThrowIfNullOrWhiteSpace(destinationPath);
        ArgumentOutOfRangeException.ThrowIfNegative(startSector);
        ArgumentOutOfRangeException.ThrowIfNegativeOrZero(sectorCount);
        ct.ThrowIfCancellationRequested();
        var resolved = ResolveSectorRegion(session, family, region);
        var sectorBytes = resolved.SectorBytes;
        if (startSector > long.MaxValue / sectorBytes || sectorCount > long.MaxValue / sectorBytes)
        {
            throw new ArgumentOutOfRangeException(nameof(sectorCount),
                $"The requested {sectorBytes}-byte sector window overflows the addressable byte range.");
        }

        var offset = startSector * sectorBytes;
        var length = sectorCount * sectorBytes;
        if (length > MaximumExtentBytes || offset > resolved.CapacityBytes || length > resolved.CapacityBytes - offset)
        {
            throw new ArgumentOutOfRangeException(nameof(sectorCount),
                $"The {family} region '{resolved.Name}' reports {resolved.CapacityBytes} bytes, so sectors " +
                $"{startSector}..{checked(startSector + sectorCount - 1)} are outside it.");
        }

        return await CaptureAsync(session, family, RawSectorVerb, resolved, Path.GetFullPath(destinationPath),
            offset, length, expectedSha256Hex, progress, ct).ConfigureAwait(false);
    }

    /// <summary>Reads one sized range into a staging file, hashes it while writing, verifies the staged bytes
    /// and only then replaces the destination.
    /// <para>读取一段定长范围到暂存文件，写入时哈希，校验暂存字节后才替换目标文件。</para></summary>
    /// <param name="session">The live session serving the range read. <para>提供本次范围读取的活动会话。</para></param>
    /// <param name="family">The agent family recorded on the result. <para>记录到结果中的代理家族。</para></param>
    /// <param name="verb">The verb label recorded on the result. <para>记录到结果中的动词标签。</para></param>
    /// <param name="region">The resolved region to read. <para>要读取的已解析区域。</para></param>
    /// <param name="destinationPath">Final destination file inside an existing directory.
    /// <para>位于已存在目录中的最终目标文件。</para></param>
    /// <param name="offset">The region-relative start byte. <para>区域相对的起始字节。</para></param>
    /// <param name="length">The byte count to capture. <para>要采集的字节数。</para></param>
    /// <param name="expectedSha256Hex">Optional digest the captured bytes must match.
    /// <para>可选的、捕获字节必须匹配的摘要。</para></param>
    /// <param name="progress">Optional per-chunk progress reporter. <para>可选的分块进度报告器。</para></param>
    /// <param name="ct">Cancellation honoured between chunks. <para>在块之间响应的取消令牌。</para></param>
    /// <returns>The published record with length, digest and chunk bound.
    /// <para>含长度、摘要与分块上限的已发布记录。</para></returns>
    private static async Task<MtkBulkReadRecord> CaptureAsync(MtkSession session, MtkDaProtocol family, string verb,
        MtkBulkReadRegion region, string destinationPath, long offset, long length, string? expectedSha256Hex,
        IProgress<MtkMaintenanceProgress>? progress, CancellationToken ct)
    {
        var destination = Path.GetFullPath(destinationPath);
        var directory = Path.GetDirectoryName(destination)
            ?? throw new DirectoryNotFoundException($"The dump destination '{destination}' has no parent directory.");
        if (!Directory.Exists(directory))
        {
            throw new DirectoryNotFoundException($"The dump destination directory '{directory}' does not exist.");
        }

        var stagingPath = destination + ".uotan-" + Guid.NewGuid().ToString("N");
        string sha256Hex;
        try
        {
            progress?.Report(new MtkMaintenanceProgress(region.Name, 0,
                $"Reading {length} bytes of the {family} region '{region.Name}' from byte {offset} in " +
                $"{region.ChunkBytes}-byte chunks..."));
            await using (var staging = new FileStream(stagingPath, FileMode.CreateNew, FileAccess.Write,
                FileShare.None, 65536, FileOptions.Asynchronous | FileOptions.SequentialScan))
            {
                using var hashing = new HashingWriteStream(staging, leaveOpen: true);
                for (var completed = 0L; completed < length;)
                {
                    ct.ThrowIfCancellationRequested();
                    var chunk = (int)Math.Min(region.ChunkBytes, length - completed);
                    await region.Read(session, offset + completed, chunk, hashing, ct).ConfigureAwait(false);
                    completed += chunk;
                    progress?.Report(new MtkMaintenanceProgress(region.Name, Percent(completed, length),
                        $"Read {completed} of {length} bytes of the {family} region '{region.Name}'..."));
                }

                if (staging.Length != length)
                {
                    throw new IOException(
                        $"The staged {family} region '{region.Name}' holds {staging.Length} bytes but {length} " +
                        "were requested, so the destination was left untouched.");
                }

                sha256Hex = Convert.ToHexString(hashing.GetHashAndReset());
            }

            var readbackHex = await HashFileAsync(stagingPath, ct).ConfigureAwait(false);
            if (!string.Equals(readbackHex, sha256Hex, StringComparison.Ordinal))
            {
                throw new IOException(
                    $"The staged {family} region '{region.Name}' reads back as SHA-256 {readbackHex} instead of " +
                    $"the streamed {sha256Hex}, so the destination was left untouched.");
            }

            if (expectedSha256Hex is not null
                && !string.Equals(NormalizeExpectedDigest(expectedSha256Hex, nameof(expectedSha256Hex)), sha256Hex,
                    StringComparison.Ordinal))
            {
                throw new IOException(
                    $"The {family} region '{region.Name}' read back as SHA-256 {sha256Hex} but the caller " +
                    $"required {NormalizeExpectedDigest(expectedSha256Hex, nameof(expectedSha256Hex))}, so the " +
                    "destination was left untouched.");
            }

            ct.ThrowIfCancellationRequested();
            File.Move(stagingPath, destination, overwrite: true);
            progress?.Report(new MtkMaintenanceProgress(region.Name, 100,
                $"Published {length} bytes of the {family} region '{region.Name}' with SHA-256 {sha256Hex}."));
            return new MtkBulkReadRecord(family, verb, region.Name, destination, length, sha256Hex,
                region.ChunkBytes);
        }
        finally
        {
            DiscardStaging(stagingPath);
        }
    }

    /// <summary>Resolves every ordinary, positively sized region one family reported for the whole-flash walk.
    /// <para>解析某家族为整片读取上报的每个普通且容量为正的区域。</para></summary>
    /// <param name="session">A session whose storage geometry the named family already discovered.
    /// <para>已由该命名家族发现存储几何信息的会话。</para></param>
    /// <param name="family">The download agent family whose regions are resolved.
    /// <para>要解析其区域的下载代理家族。</para></param>
    /// <returns>The resolved regions for the walk. <para>整片遍历所解析出的区域列表。</para></returns>
    private static IReadOnlyList<MtkBulkReadRegion> ResolveRegions(MtkSession session, MtkDaProtocol family)
    {
        var regions = family switch
        {
            MtkDaProtocol.XFlash => ResolveXFlashRegions(session),
            MtkDaProtocol.Xml => ResolveXmlRegions(session),
            MtkDaProtocol.Legacy => ResolveLegacyRegions(session),
            _ => throw new ArgumentOutOfRangeException(nameof(family),
                "The bulk read supports the XFlash, XML and Legacy download agent families.")
        };
        if (regions.Count == 0)
        {
            throw new InvalidOperationException(
                $"The {family} download agent reports no ordinary region with a positive capacity, so there is " +
                "no whole-flash area to read.");
        }

        if (regions.Count > MaximumWholeFlashRegions)
        {
            throw new NotSupportedException(
                $"The {family} download agent reports {regions.Count} regions; the host reads at most " +
                $"{MaximumWholeFlashRegions} per whole-flash dump.");
        }

        return regions;
    }

    private static List<MtkBulkReadRegion> ResolveXFlashRegions(MtkSession session)
    {
        var storage = session.XFlashStorage ?? throw new InvalidOperationException(
            "The XFlash download agent has not reported storage geometry, so its flash area cannot be sized.");
        RequireByteAddressable(storage.Kind, "XFlash");
        var regions = new List<MtkBulkReadRegion>();
        foreach (var region in storage.Regions)
        {
            if (region.RequiresAuthenticatedAccess || region.CapacityBytes <= 0)
            {
                continue;
            }

            var partitionId = region.PartitionId;
            regions.Add(new MtkBulkReadRegion(XFlashRegionName(storage.Kind, partitionId), region.CapacityBytes,
                storage.BlockSize, BoundChunk(storage.ReadPacketLength, storage.BlockSize),
                (value, offset, length, destination, token) => value.ReadXFlashStorageAsync(partitionId, offset,
                    length, destination, progress: null, cancellationToken: token)));
        }

        return regions;
    }

    private static List<MtkBulkReadRegion> ResolveXmlRegions(MtkSession session)
    {
        var storage = session.XmlStorage ?? throw new InvalidOperationException(
            "The XML download agent has not reported storage geometry, so its flash area cannot be sized.");
        var regions = new List<MtkBulkReadRegion>();
        foreach (var region in storage.Regions)
        {
            if (region.RequiresAuthenticatedAccess || region.CapacityBytes <= 0)
            {
                continue;
            }

            var regionName = region.Name;
            regions.Add(new MtkBulkReadRegion(regionName, region.CapacityBytes, storage.BlockSize,
                BoundChunk(MaximumChunkBytes, storage.BlockSize),
                (value, offset, length, destination, token) => value.ReadXmlStorageAsync(regionName, offset, length,
                    destination, progress: null, cancellationToken: token)));
        }

        return regions;
    }

    private static List<MtkBulkReadRegion> ResolveLegacyRegions(MtkSession session)
    {
        var storage = session.LegacyStorage ?? throw new InvalidOperationException(
            "The Legacy download agent has not reported storage geometry, so its flash area cannot be sized.");
        RequireByteAddressable(storage.Kind, "Legacy");
        if (storage.Kind == MtkXFlashStorageKind.Nor)
        {
            var nor = storage.Nor ?? throw new InvalidOperationException(
                "The Legacy download agent reports NOR storage without a NOR inventory.");
            return
            [
                new MtkBulkReadRegion(NorRegionName, nor.CapacityBytes, 1, BoundChunk(MaximumChunkBytes, 1),
                    (value, offset, length, destination, token) => value.ReadLegacyNorStorageAsync(offset, length,
                        destination, progress: null, cancellationToken: token))
            ];
        }

        var regions = new List<MtkBulkReadRegion>();
        foreach (var region in storage.Regions)
        {
            if (region.RequiresAuthenticatedAccess || region.CapacityBytes <= 0)
            {
                continue;
            }

            var partitionId = region.PartitionId;
            regions.Add(new MtkBulkReadRegion(LegacyRegionName(storage.Kind, partitionId), region.CapacityBytes,
                LegacySectorBytes, BoundChunk(MaximumChunkBytes, LegacySectorBytes),
                (value, offset, length, destination, token) => value.ReadLegacyStorageAsync(partitionId, offset,
                    length, destination, progress: null, cancellationToken: token)));
        }

        return regions;
    }

    /// <summary>Resolves one region for a raw-sector window, naming the family that cannot express the read.
    /// <para>为原始扇区窗口解析单个区域，并点名无法表达该读取的家族。</para></summary>
    /// <param name="session">A session whose storage geometry the named family already discovered.
    /// <para>已由该命名家族发现存储几何信息的会话。</para></param>
    /// <param name="family">The download agent family that serves the read; no fallback occurs.
    /// <para>提供本次读取的下载代理家族；不发生回退。</para></param>
    /// <param name="region">A decimal partition identifier or an exact XML region token.
    /// <para>十进制分区标识符或精确的 XML 区域标记。</para></param>
    /// <returns>The resolved region for the window. <para>为该窗口解析出的区域。</para></returns>
    private static MtkBulkReadRegion ResolveSectorRegion(MtkSession session, MtkDaProtocol family, string region)
    {
        switch (family)
        {
            case MtkDaProtocol.XFlash:
                {
                    var storage = session.XFlashStorage ?? throw new InvalidOperationException(
                        "The XFlash download agent has not reported storage geometry.");
                    RequireByteAddressable(storage.Kind, "XFlash");
                    var partitionId = ParsePartitionId(region, family);
                    var match = storage.Regions.FirstOrDefault(candidate => candidate.PartitionId == partitionId)
                        ?? throw new NotSupportedException(
                            $"The XFlash download agent does not report physical partition {partitionId}.");
                    if (match.RequiresAuthenticatedAccess)
                    {
                        throw new NotSupportedException(
                            $"The XFlash download agent reserves physical partition {partitionId} for a separate authenticated protocol.");
                    }

                    return new MtkBulkReadRegion(XFlashRegionName(storage.Kind, partitionId), match.CapacityBytes,
                        storage.BlockSize, BoundChunk(storage.ReadPacketLength, storage.BlockSize),
                        (value, offset, length, destination, token) => value.ReadXFlashStorageAsync(partitionId, offset,
                            length, destination, progress: null, cancellationToken: token));
                }
            case MtkDaProtocol.Legacy:
                {
                    var storage = session.LegacyStorage ?? throw new InvalidOperationException(
                        "The Legacy download agent has not reported storage geometry.");
                    RequireByteAddressable(storage.Kind, "Legacy");
                    if (storage.Kind == MtkXFlashStorageKind.Nor)
                    {
                        if (!string.Equals(region, NorRegionName, StringComparison.Ordinal))
                        {
                            throw new NotSupportedException(
                                $"The Legacy download agent exposes NOR flash as the single '{NorRegionName}' region, not '{region}'.");
                        }

                        var nor = storage.Nor ?? throw new InvalidOperationException(
                            "The Legacy download agent reports NOR storage without a NOR inventory.");
                        return new MtkBulkReadRegion(NorRegionName, nor.CapacityBytes, 1, BoundChunk(MaximumChunkBytes, 1),
                            (value, offset, length, destination, token) => value.ReadLegacyNorStorageAsync(offset, length,
                                destination, progress: null, cancellationToken: token));
                    }

                    var partitionId = (byte)ParsePartitionId(region, family);
                    var match = storage.Regions.FirstOrDefault(candidate => candidate.PartitionId == partitionId)
                        ?? throw new NotSupportedException(
                            $"The Legacy download agent does not report physical partition {partitionId}.");
                    if (match.RequiresAuthenticatedAccess)
                    {
                        throw new NotSupportedException(
                            $"The Legacy download agent reserves physical partition {partitionId} for a separate authenticated protocol.");
                    }

                    return new MtkBulkReadRegion(LegacyRegionName(storage.Kind, partitionId), match.CapacityBytes,
                        LegacySectorBytes, BoundChunk(MaximumChunkBytes, LegacySectorBytes),
                        (value, offset, length, destination, token) => value.ReadLegacyStorageAsync(partitionId, offset,
                            length, destination, progress: null, cancellationToken: token));
                }
            case MtkDaProtocol.Xml:
                {
                    var storage = session.XmlStorage ?? throw new InvalidOperationException(
                        "The XML download agent has not reported storage geometry.");
                    var match = storage.Regions.FirstOrDefault(candidate => candidate.Name == region)
                        ?? throw new NotSupportedException(
                            $"The XML download agent does not report the region '{region}'.");
                    if (match.RequiresAuthenticatedAccess)
                    {
                        throw new NotSupportedException(
                            $"The XML download agent reserves {region} for a separate authenticated protocol.");
                    }

                    return new MtkBulkReadRegion(region, match.CapacityBytes, storage.BlockSize,
                        BoundChunk(MaximumChunkBytes, storage.BlockSize),
                        (value, offset, length, destination, token) => value.ReadXmlStorageAsync(region, offset, length,
                            destination, progress: null, cancellationToken: token));
                }
            default:
                throw new ArgumentOutOfRangeException(nameof(family),
                    "The bulk read supports the XFlash, XML and Legacy download agent families.");
        }
    }

    /// <summary>Refuses a storage family whose read path has no contiguous byte addressing.
    /// <para>拒绝读取路径不具备连续字节寻址能力的存储家族。</para></summary>
    /// <param name="kind">The reported storage family kind. <para>上报的存储家族类型。</para></param>
    /// <param name="family">The family name used in the refusal. <para>拒绝时使用的家族名称。</para></param>
    private static void RequireByteAddressable(MtkXFlashStorageKind kind, string family)
    {
        if (kind == MtkXFlashStorageKind.Nand)
        {
            throw new NotSupportedException(
                $"The {family} download agent addresses NAND through dedicated page-stream methods, so it cannot " +
                "express a byte-range whole-flash or raw-sector read; no other family is substituted.");
        }
    }

    private static uint ParsePartitionId(string region, MtkDaProtocol family) => uint.TryParse(region,
        System.Globalization.NumberStyles.None, System.Globalization.CultureInfo.InvariantCulture, out var value)
        ? value
        : throw new ArgumentException(
            $"The {family} raw-sector read addresses a physical region by its decimal partition identifier, not '{region}'.",
            nameof(region));

    /// <summary>Names one XFlash physical region with the canonical user-area token where the family has one.
    /// <para>为 XFlash 物理区域命名；在家族存在用户区时使用规范用户区标记。</para></summary>
    /// <param name="kind">The reported storage family kind. <para>上报的存储家族类型。</para></param>
    /// <param name="partitionId">The physical partition identifier. <para>物理分区标识符。</para></param>
    /// <returns>The canonical region token. <para>规范区域标记。</para></returns>
    private static string XFlashRegionName(MtkXFlashStorageKind kind, uint partitionId) => kind switch
    {
        MtkXFlashStorageKind.Emmc or MtkXFlashStorageKind.Ufs when
            partitionId == XFlashUserPartition(kind)
            => UserDataRegionName(kind),
        _ => $"{kind}-PARTITION-{partitionId}"
    };

    private static string LegacyRegionName(MtkXFlashStorageKind kind, byte partitionId) =>
        kind == MtkXFlashStorageKind.Emmc && partitionId == 8
            ? UserDataRegionName(kind)
            : $"{kind}-PARTITION-{partitionId}";

    /// <summary>Turns a device-reported region token into a file name, refusing anything that could escape the
    /// output directory. <para>将设备上报的区域标记转为文件名，并拒绝任何可能逃出输出目录的标记。</para></summary>
    /// <param name="regionName">The device-reported region token. <para>设备上报的区域标记。</para></param>
    /// <returns>The region token with a bin extension appended. <para>附加 bin 扩展名后的区域标记。</para></returns>
    private static string SafeRegionFileName(string regionName)
    {
        if (regionName.Length is 0 or > 126 || regionName is "." or ".."
            || regionName.AsSpan().ContainsAny(InvalidFileNameChars))
        {
            throw new NotSupportedException(
                $"The download agent reported the region name '{regionName}', which is not a usable file name.");
        }

        return regionName + ".bin";
    }

    private static int BoundChunk(int reportedPacketBytes, int alignmentBytes)
    {
        ArgumentOutOfRangeException.ThrowIfNegativeOrZero(reportedPacketBytes);
        ArgumentOutOfRangeException.ThrowIfNegativeOrZero(alignmentBytes);
        var candidate = Math.Min(reportedPacketBytes, MaximumChunkBytes);
        var aligned = candidate - candidate % alignmentBytes;
        return aligned > 0 ? aligned : alignmentBytes;
    }

    private static async Task<string> HashFileAsync(string path, CancellationToken ct)
    {
        using var input = new FileStream(path, FileMode.Open, FileAccess.Read, FileShare.Read, 65536,
            FileOptions.Asynchronous | FileOptions.SequentialScan);
        using var sink = new HashingWriteStream(Stream.Null);
        await input.CopyToAsync(sink, 65536, ct).ConfigureAwait(false);
        return Convert.ToHexString(sink.GetHashAndReset());
    }

    private static string NormalizeExpectedDigest(string value, string parameterName)
    {
        var text = value.Trim();
        if (text.Length != 64 || !text.All(Uri.IsHexDigit))
        {
            throw new ArgumentException("An expected SHA-256 must be exactly 64 hexadecimal characters.",
                parameterName);
        }

        return text.ToUpperInvariant();
    }

    private static int Percent(long completed, long total) =>
        (int)Math.Clamp(Math.Round(completed / (double)total * 100, MidpointRounding.AwayFromZero), 0, 100);

    private static void DiscardStaging(string stagingPath)
    {
        try
        {
            if (File.Exists(stagingPath))
            {
                File.Delete(stagingPath);
            }
        }
        catch (IOException)
        {
        }
        catch (UnauthorizedAccessException)
        {
        }
    }

    /// <summary>One sized, chunked and byte-addressed region read scoped to a single agent family.
    /// <para>已定容量、已分块且可按字节寻址的单一代理家族区域读取。</para></summary>
    /// <param name="Name">The canonical region token used for naming and progress.
    /// <para>用于命名与进度显示的规范区域标记。</para></param>
    /// <param name="CapacityBytes">The capacity the agent reported for that region.
    /// <para>代理为该区域上报的容量。</para></param>
    /// <param name="SectorBytes">The family's own sector or page size behind the raw-sector conversion.
    /// <para>原始扇区换算所依据的家族扇区或页大小。</para></param>
    /// <param name="ChunkBytes">The chunk bound used for every chunk except a shorter tail.
    /// <para>除较短尾块外每块使用的上限。</para></param>
    /// <param name="Read">The family's range read into the supplied destination stream.
    /// <para>该家族写入传入目标流的范围读取。</para></param>
    private sealed record MtkBulkReadRegion(string Name, long CapacityBytes, int SectorBytes, int ChunkBytes,
        Func<MtkSession, long, int, Stream, CancellationToken, Task> Read);

    /// <summary>Captures the whole reported user area of one download agent family to a file.
    /// <para>将某个下载代理家族上报的整个用户区采集到文件。</para></summary>
    /// <param name="session">A session whose storage geometry the named family already discovered.
    /// <para>已由该命名家族发现存储几何信息的会话。</para></param>
    /// <param name="family">The download agent family whose user area is read; no fallback occurs.
    /// <para>要读取用户区的下载代理家族；不发生回退。</para></param>
    /// <param name="destinationPath">Destination file inside an existing directory; replaced only on success.
    /// <para>位于已存在目录中的目标文件；仅在成功时被替换。</para></param>
    /// <param name="progress">Optional per-chunk progress; reaching one hundred percent is not publication.
    /// <para>可选的分块进度；达到 100% 并不等于发布成功。</para></param>
    /// <param name="ct">Cancellation honoured before any device byte and between every chunk.
    /// <para>在请求任何设备字节之前以及每块之间都会响应的取消令牌。</para></param>
    /// <returns>The published image's family, region, byte count, SHA-256, chunk bound and capacity fidelity.
    /// <para>已发布镜像的家族、区域、字节数、SHA-256、分块上限与容量是否按原值使用。</para></returns>
    /// <exception cref="ArgumentNullException"><paramref name="session"/> is null.
    /// <para><paramref name="session"/> 为 null。</para></exception>
    /// <exception cref="ArgumentException"><paramref name="destinationPath"/> is empty or whitespace.
    /// <para><paramref name="destinationPath"/> 为空或仅空白。</para></exception>
    /// <exception cref="ArgumentOutOfRangeException"><paramref name="family"/> is not a defined agent family.
    /// <para><paramref name="family"/> 不是已定义的代理家族。</para></exception>
    /// <exception cref="OperationCanceledException">Cancellation was requested before the first device byte or
    /// at any cooperative point inside a chunk. <para>在首个设备字节之前或块内任一协作点请求了取消。</para></exception>
    /// <exception cref="InvalidOperationException">The family has not reported geometry, or its user region
    /// reports no capacity or a non-positive one. <para>该家族未上报几何信息，或其用户区域未上报容量或容量非正。</para></exception>
    /// <exception cref="NotSupportedException">The family's read path cannot address its user region.
    /// <para>该家族的读取路径无法寻址其用户区域。</para></exception>
    /// <exception cref="DirectoryNotFoundException">The destination directory does not exist.
    /// <para>目标目录不存在。</para></exception>
    /// <exception cref="IOException">The staged image length did not match the requested length, or publication
    /// failed. <para>暂存镜像长度与请求长度不符，或发布失败。</para></exception>
    public static async Task<MtkFullDumpRecord> CaptureFullDumpAsync(MtkSession session, MtkDaProtocol family,
        string destinationPath, IProgress<MtkMaintenanceProgress>? progress, CancellationToken ct)
    {
        ArgumentNullException.ThrowIfNull(session);
        ArgumentException.ThrowIfNullOrWhiteSpace(destinationPath);
        ct.ThrowIfCancellationRequested();
        var target = Resolve(session, family);
        var destination = Path.GetFullPath(destinationPath);
        var directory = Path.GetDirectoryName(destination)
            ?? throw new DirectoryNotFoundException($"The dump destination '{destination}' has no parent directory.");
        if (!Directory.Exists(directory))
        {
            throw new DirectoryNotFoundException(
                $"The dump destination directory '{directory}' does not exist.");
        }

        ct.ThrowIfCancellationRequested();
        var stagingPath = destination + ".uotan-" + Guid.NewGuid().ToString("N");
        long captured;
        string sha256Hex;
        try
        {
            progress?.Report(new MtkMaintenanceProgress(target.RegionName, 0,
                $"Reading {target.RequestedBytes} bytes of the {family} user area '{target.RegionName}' " +
                $"in {target.ChunkBytes}-byte chunks..."));
            await using (var staging = new FileStream(stagingPath, FileMode.CreateNew, FileAccess.Write,
                FileShare.None, 65536, FileOptions.Asynchronous | FileOptions.SequentialScan))
            {
                using var hashingDestination = new HashingWriteStream(staging, leaveOpen: true);
                for (var offset = 0L; offset < target.RequestedBytes;)
                {
                    ct.ThrowIfCancellationRequested();
                    var length = (int)Math.Min(target.ChunkBytes, target.RequestedBytes - offset);
                    await target.Read(session, offset, length, hashingDestination, ct).ConfigureAwait(false);
                    offset += length;
                    progress?.Report(new MtkMaintenanceProgress(target.RegionName, Percent(offset, target.RequestedBytes),
                        $"Read {offset} of {target.RequestedBytes} bytes of the {family} user area..."));
                }

                captured = staging.Length;
                if (captured != target.RequestedBytes)
                {
                    throw new IOException(
                        $"The staged {family} user-area image holds {captured} bytes but {target.RequestedBytes} " +
                        "were reported, so the destination was left untouched.");
                }

                sha256Hex = Convert.ToHexString(hashingDestination.GetHashAndReset());
            }

            ct.ThrowIfCancellationRequested();
            File.Move(stagingPath, destination, overwrite: true);
        }
        finally
        {
            DiscardStaging(stagingPath);
        }

        progress?.Report(new MtkMaintenanceProgress(target.RegionName, 100,
            $"Published {captured} bytes of the {family} user area with SHA-256 {sha256Hex}."));
        return new MtkFullDumpRecord(family, target.RegionName, captured, sha256Hex, target.ChunkBytes,
            target.RequestedBytes == target.ReportedCapacityBytes);
    }

    /// <summary>Resolves one family's user region from geometry the session already holds, without device I/O.
    /// <para>从会话已持有的几何信息解析该家族的用户区域，不进行设备 I/O。</para></summary>
    /// <param name="session">The session whose discovered geometry is inspected.
    /// <para>被检查已发现几何信息的会话。</para></param>
    /// <param name="family">The explicitly selected agent family. <para>显式选定的代理家族。</para></param>
    /// <returns>The sized, chunked and addressed read target. <para>已定容量、已分块且已寻址的读取目标。</para></returns>
    private static MtkDumpTarget Resolve(MtkSession session, MtkDaProtocol family) => family switch
    {
        MtkDaProtocol.Xml => ResolveXml(session),
        MtkDaProtocol.XFlash => ResolveXFlash(session),
        MtkDaProtocol.Legacy => ResolveLegacy(session),
        _ => throw new ArgumentOutOfRangeException(nameof(family),
            "The full dump supports the XFlash, XML and Legacy download agent families.")
    };

    private static MtkDumpTarget ResolveXml(MtkSession session)
    {
        var storage = session.XmlStorage ?? throw new InvalidOperationException(
            "The XML download agent has not reported storage geometry, so its user area cannot be sized.");
        var regionName = storage.UserDataRegionName;
        var region = storage.Regions.FirstOrDefault(candidate => candidate.Name == regionName)
            ?? throw new NotSupportedException(
                $"The XML download agent does not report the {regionName} user-data region.");
        if (region.RequiresAuthenticatedAccess)
        {
            throw new NotSupportedException(
                $"The XML download agent reserves {regionName} for a separate authenticated protocol.");
        }

        return MtkDumpTarget.Create(regionName, region.CapacityBytes, storage.BlockSize,
            BoundChunk(MaximumChunkBytes, storage.BlockSize),
            (value, offset, length, destination, token) => value.ReadXmlStorageAsync(regionName, offset, length,
                destination, progress: null, cancellationToken: token));
    }

    private static MtkDumpTarget ResolveXFlash(MtkSession session)
    {
        var storage = session.XFlashStorage ?? throw new InvalidOperationException(
            "The XFlash download agent has not reported storage geometry, so its user area cannot be sized.");
        if (storage.Kind == MtkXFlashStorageKind.Nand)
        {
            throw new NotSupportedException(
                "The XFlash download agent addresses NAND through dedicated page-stream methods, so it cannot " +
                "read a contiguous user-area image.");
        }

        var partitionId = storage.Kind switch
        {
            MtkXFlashStorageKind.Ufs => 3u,
            _ => 8u
        };
        var region = storage.Regions.FirstOrDefault(candidate => candidate.PartitionId == partitionId)
            ?? throw new NotSupportedException(
                $"The XFlash download agent does not report physical partition {partitionId}.");
        if (region.RequiresAuthenticatedAccess)
        {
            throw new NotSupportedException(
                $"The XFlash download agent reserves physical partition {partitionId} for authenticated access.");
        }

        var regionName = UserAreaName(storage.Kind);
        var chunk = BoundChunk(storage.ReadPacketLength, storage.BlockSize);
        return MtkDumpTarget.Create(regionName, region.CapacityBytes, storage.BlockSize, chunk,
            (value, offset, length, destination, token) => value.ReadXFlashStorageAsync(partitionId, offset, length,
                destination, progress: null, cancellationToken: token));
    }

    private static MtkDumpTarget ResolveLegacy(MtkSession session)
    {
        var storage = session.LegacyStorage ?? throw new InvalidOperationException(
            "The Legacy download agent has not reported storage geometry, so its user area cannot be sized.");
        if (storage.Kind == MtkXFlashStorageKind.Nand)
        {
            throw new NotSupportedException(
                "The Legacy download agent exposes NAND through dedicated page methods, so it cannot read a " +
                "contiguous user-area image.");
        }

        if (storage.Kind == MtkXFlashStorageKind.Nor)
        {
            var nor = storage.Nor ?? throw new InvalidOperationException(
                "The Legacy download agent reports NOR storage without a NOR inventory.");
            return MtkDumpTarget.Create(NorRegionName, nor.CapacityBytes, 1,
                BoundChunk(MaximumChunkBytes, 1),
                (value, offset, length, destination, token) => value.ReadLegacyNorStorageAsync(offset, length,
                    destination, progress: null, cancellationToken: token));
        }

        const byte partitionId = 8;
        var region = storage.Regions.FirstOrDefault(candidate => candidate.PartitionId == partitionId)
            ?? throw new NotSupportedException(
                $"The Legacy download agent does not report physical partition {partitionId}.");
        if (region.RequiresAuthenticatedAccess)
        {
            throw new NotSupportedException(
                $"The Legacy download agent reserves physical partition {partitionId} for authenticated access.");
        }

        const int alignment = 512;
        return MtkDumpTarget.Create(UserAreaName(storage.Kind), region.CapacityBytes, alignment,
            BoundChunk(MaximumChunkBytes, alignment),
            (value, offset, length, destination, token) => value.ReadLegacyStorageAsync(partitionId, offset, length,
                destination, progress: null, cancellationToken: token));
    }

    /// <summary>Names the user-area region for one observed block-storage family.
    /// <para>为某个已观测块存储家族命名用户区区域。</para></summary>
    /// <param name="kind">The storage family reported by the agent. <para>代理所上报的存储家族。</para></param>
    /// <returns>The canonical region token. <para>规范区域标记。</para></returns>
    private static string UserAreaName(MtkXFlashStorageKind kind) => kind == MtkXFlashStorageKind.Nor
        ? NorRegionName
        : UserDataRegionName(kind);

    /// <summary>One sized and addressed user-area read target.
    /// <para>一个已定容量且已寻址的用户区读取目标。</para></summary>
    /// <param name="RegionName">The canonical user-region or whole-device token.
    /// <para>规范的用户区或整片设备标记。</para></param>
    /// <param name="ReportedCapacityBytes">The capacity the agent reported for that region.
    /// <para>代理为该区域上报的容量。</para></param>
    /// <param name="RequestedBytes">The addressable byte count actually read.
    /// <para>实际读取的可寻址字节数。</para></param>
    /// <param name="ChunkBytes">The chunk bound used for every chunk except a shorter tail.
    /// <para>除较短尾块外每块使用的上限。</para></param>
    /// <param name="Read">The family's own range read into the supplied stream.
    /// <para>该家族自身写入传入流的范围读取。</para></param>
    private sealed record MtkDumpTarget(string RegionName, long ReportedCapacityBytes, long RequestedBytes,
        int ChunkBytes, Func<MtkSession, long, int, Stream, CancellationToken, Task> Read)
    {
        /// <summary>Sizes a target from a reported capacity, refusing absent and non-positive capacities.
        /// <para>按上报容量确定目标大小，并拒绝缺失或非正的容量。</para></summary>
        /// <param name="regionName">The canonical user-region token. <para>规范用户区标记。</para></param>
        /// <param name="reportedCapacityBytes">The capacity the agent reported. <para>代理上报的容量。</para></param>
        /// <param name="alignmentBytes">The alignment the family enforces. <para>该家族强制的对齐。</para></param>
        /// <param name="chunkBytes">The planned chunk bound. <para>计划的分块上限。</para></param>
        /// <param name="read">The family's range read. <para>该家族的范围读取。</para></param>
        /// <returns>The sized target. <para>已定大小的目标。</para></returns>
        internal static MtkDumpTarget Create(string regionName, long reportedCapacityBytes, int alignmentBytes,
            int chunkBytes, Func<MtkSession, long, int, Stream, CancellationToken, Task> read)
        {
            var requested = reportedCapacityBytes - reportedCapacityBytes % alignmentBytes;
            if (requested <= 0)
            {
                throw new InvalidOperationException(
                    $"The download agent reports {reportedCapacityBytes} bytes for the {regionName} user area; " +
                    "a full dump needs a positive reported capacity aligned to the family transfer size.");
            }

            return new MtkDumpTarget(regionName, reportedCapacityBytes, requested, chunkBytes, read);
        }
    }

    /// <summary>
    /// Reads the family's partition table on an already ready session and previews the primary and backup extents
    /// that a write-back would program, without writing any byte.
    /// <para>在已就绪的会话上读取该家族的分区表，并预览将要写回的主、备范围；不写入任何字节。</para>
    /// </summary>
    /// <param name="session">A ready session whose geometry the named family already discovered. <para>已由该家族发现几何信息的就绪会话。</para></param>
    /// <param name="family">The explicitly selected agent family. <para>显式选定的代理家族，不回退到其他家族。</para></param>
    /// <param name="kind">The storage family the session reported, used to resolve the region holding the table. <para>该会话上报的存储家族，用于解析持有分区表的区域。</para></param>
    /// <param name="ct">Cancellation token. <para>取消令牌。</para></param>
    /// <returns>A write-back preview ready to confirm and execute. <para>可确认并执行的写回预览。</para></returns>
    public static async Task<MtkGptWritePreparation> PrepareGptRepairAsync(MtkSession session, MtkDaProtocol family,
        MtkXFlashStorageKind kind, CancellationToken ct)
    {
        ArgumentNullException.ThrowIfNull(session);
        ct.ThrowIfCancellationRequested();
        if (family == MtkDaProtocol.XFlash)
        {
            var snapshot = await session.ReadXFlashGptAsync(XFlashUserPartition(kind), ct)
                .ConfigureAwait(false);
            return new MtkGptWritePreparation(session, family, snapshot,
                MtkGptWritePlanner.Plan(snapshot), snapshot.Table.MetadataSha256);
        }

        if (family == MtkDaProtocol.Legacy)
        {
            var snapshot = await session.ReadLegacyGptAsync(LegacyUserPartition(kind), ct)
                .ConfigureAwait(false);
            return new MtkGptWritePreparation(session, family, snapshot,
                MtkGptWritePlanner.Plan(snapshot), snapshot.Table.MetadataSha256);
        }

        if (family == MtkDaProtocol.Xml)
        {
            var snapshot = await session.ReadXmlGptAsync(UserDataRegionName(kind),
                cancellationToken: ct).ConfigureAwait(false);
            return new MtkGptWritePreparation(session, family, snapshot,
                MtkGptWritePlanner.Plan(snapshot), snapshot.Table.MetadataSha256);
        }

        throw new ArgumentOutOfRangeException(nameof(family),
            "The partition-table write-back supports the XFlash, XML and Legacy download agent families.");
    }

    /// <summary>Reads a bounded preloader memory window and returns it exactly as the reference peek
    /// re-emits it. <para>读取有界的 preloader 内存窗口，并按参考 peek 的输出方式原样返回。</para></summary>
    /// <param name="session">A session sitting in the preloader command stage.
    /// <para>处于 preloader 命令阶段的会话。</para></param>
    /// <param name="address">The start address of the window.<para>窗口起始地址。</para></param>
    /// <param name="length">The positive byte count for a single word-loop read.
    /// <para>单次按字循环读取的正数字节数。</para></param>
    /// <param name="ct">Cancellation honoured at every cooperative point.
    /// <para>在每处协作点都会响应的取消令牌。</para></param>
    /// <returns>The window bytes as the reference peek emits them.<para>参考 peek 输出的窗口字节。</para></returns>
    /// <exception cref="ArgumentNullException"><paramref name="session"/> is null.
    /// <para><paramref name="session"/> 为 null。</para></exception>
    /// <exception cref="ArgumentOutOfRangeException">The length is out of bounds or the window leaves the
    /// 32-bit address space. <para>长度越界，或窗口越出 32 位地址空间。</para></exception>
    /// <exception cref="InvalidOperationException">The session is not in the preloader command stage.
    /// <para>会话不处于 preloader 命令阶段。</para></exception>
    /// <exception cref="MtkProtocolException">A chunk was refused, malformed, or short; the session faults.
    /// <para>某分块被拒绝、格式错误或过短；会话进入 fault 状态。</para></exception>
    /// <exception cref="OperationCanceledException">Cancellation was requested at any cooperative point.
    /// <para>在任一协作点请求了取消。</para></exception>
    public static Task<byte[]> PeekPreloaderWindowAsync(MtkSession session, uint address, int length, CancellationToken ct)
    {
        ArgumentNullException.ThrowIfNull(session);
        return session.PeekPreloaderMemoryAsync(address, length, ct);
    }

    /// <summary>Arms the preloader watchdog reset so the next timeout reboots the device straight into the
    /// boot ROM. <para>武装 preloader 看门狗复位，使下一次超时直接把设备重启进 boot ROM。</para></summary>
    /// <param name="session">A session sitting in the preloader command stage with a queried identity.
    /// <para>处于 preloader 命令阶段且已查询身份的会话。</para></param>
    /// <param name="timeoutSeconds">The watchdog budget in seconds before the reset reboot; <c>0</c> selects
    /// the reference no-timeout maximum. <para>武装复启前的看门狗秒数预算；<c>0</c> 选择参考的无超时最大值。</para></param>
    /// <param name="confirmed">The explicit opt-in that authorizes the reset arming.
    /// <para>授权武装复位的显式确认。</para></param>
    /// <param name="ct">Cancellation honoured before the first device byte.
    /// <para>在首个设备字节之前会响应的取消令牌。</para></param>
    /// <exception cref="ArgumentNullException"><paramref name="session"/> is null.
    /// <para><paramref name="session"/> 为 null。</para></exception>
    /// <exception cref="UnauthorizedAccessException"><paramref name="confirmed"/> is false; no byte was sent.
    /// <para><paramref name="confirmed"/> 为 false；未发送任何字节。</para></exception>
    /// <exception cref="ArgumentOutOfRangeException"><paramref name="timeoutSeconds"/> is negative or its
    /// millisecond conversion overflows. <para><paramref name="timeoutSeconds"/> 为负，或其毫秒换算溢出。</para></exception>
    /// <exception cref="NotSupportedException">The reference chip table records no reset register for the
    /// queried hardware code. <para>参考芯片表没有为查询到的硬件码记录复位寄存器。</para></exception>
    /// <exception cref="InvalidOperationException">The session is not in the preloader command stage or its
    /// identity was never queried. <para>会话不处于 preloader 命令阶段，或从未查询身份。</para></exception>
    /// <exception cref="MtkProtocolException">A step was refused; the session faults.
    /// <para>某一步被拒绝；会话进入 fault 状态。</para></exception>
    /// <exception cref="OperationCanceledException">Cancellation was requested at any cooperative point.
    /// <para>在任一协作点请求了取消。</para></exception>
    public static Task ReturnPreloaderToBootRomAsync(MtkSession session, int timeoutSeconds, bool confirmed,
        CancellationToken ct)
    {
        ArgumentNullException.ThrowIfNull(session);
        RequireConfirmation(confirmed, "preloader return-to-boot-ROM");
        ArgumentOutOfRangeException.ThrowIfNegative(timeoutSeconds);
        return session.ReturnPreloaderToBootRomAsync(enable: true, checked(timeoutSeconds * 1000),
            confirm: true, ct);
    }

    /// <summary>Disables the target watchdog with the chip-specific write sequence the session defines.
    /// <para>使用会话定义的、按芯片区分的写序列禁用目标看门狗。</para></summary>
    /// <param name="session">A session sitting in the preloader command stage with a queried identity.
    /// <para>处于 preloader 命令阶段且已查询身份的会话。</para></param>
    /// <param name="confirmed">The explicit opt-in that authorizes the watchdog writes.
    /// <para>授权看门狗写入的显式确认。</para></param>
    /// <param name="ct">Cancellation honoured before the first device byte.
    /// <para>在首个设备字节之前会响应的取消令牌。</para></param>
    /// <exception cref="ArgumentNullException"><paramref name="session"/> is null.
    /// <para><paramref name="session"/> 为 null。</para></exception>
    /// <exception cref="UnauthorizedAccessException"><paramref name="confirmed"/> is false; no byte was sent.
    /// <para><paramref name="confirmed"/> 为 false；未发送任何字节。</para></exception>
    /// <exception cref="NotSupportedException">The reference table records no disable sequence for the
    /// queried hardware code. <para>参考表没有为查询到的硬件码记录禁用序列。</para></exception>
    /// <exception cref="InvalidOperationException">The session is not in the preloader command stage or its
    /// identity was never queried. <para>会话不处于 preloader 命令阶段，或从未查询身份。</para></exception>
    /// <exception cref="MtkProtocolException">A step was refused; the session faults.
    /// <para>某一步被拒绝；会话进入 fault 状态。</para></exception>
    /// <exception cref="OperationCanceledException">Cancellation was requested at any cooperative point.
    /// <para>在任一协作点请求了取消。</para></exception>
    public static Task DisablePreloaderWatchdogAsync(MtkSession session, bool confirmed, CancellationToken ct)
    {
        ArgumentNullException.ThrowIfNull(session);
        RequireConfirmation(confirmed, "preloader watchdog disable");
        return session.DisablePreloaderWatchdogAsync(confirmWrite: true, ct);
    }

    /// <summary>Asks a preloader running as download agent to boot the named partition.
    /// <para>请求作为下载代理运行的 preloader 引导指定分区。</para></summary>
    /// <param name="session">A session sitting in the preloader command stage.
    /// <para>处于 preloader 命令阶段的会话。</para></param>
    /// <param name="partitionName">The partition to boot; non-empty, encoded by the session.
    /// <para>要引导的分区；非空，由会话编码。</para></param>
    /// <param name="confirmed">The explicit opt-in that authorizes the jump.
    /// <para>授权本次跳转的显式确认。</para></param>
    /// <param name="ct">Cancellation honoured before the first device byte.
    /// <para>在首个设备字节之前会响应的取消令牌。</para></param>
    /// <exception cref="ArgumentNullException"><paramref name="session"/> is null.
    /// <para><paramref name="session"/> 为 null。</para></exception>
    /// <exception cref="UnauthorizedAccessException"><paramref name="confirmed"/> is false; no byte was sent.
    /// <para><paramref name="confirmed"/> 为 false；未发送任何字节。</para></exception>
    /// <exception cref="ArgumentException"><paramref name="partitionName"/> is empty or whitespace.
    /// <para><paramref name="partitionName"/> 为空或仅空白。</para></exception>
    /// <exception cref="InvalidOperationException">The session is not in the preloader command stage.
    /// <para>会话不处于 preloader 命令阶段。</para></exception>
    /// <exception cref="MtkProtocolException">The echo or status was refused; the session faults.
    /// <para>回显或状态被拒绝；会话进入 fault 状态。</para></exception>
    /// <exception cref="OperationCanceledException">Cancellation was requested at any cooperative point.
    /// <para>在任一协作点请求了取消。</para></exception>
    public static Task JumpPreloaderToPartitionAsync(MtkSession session, string partitionName, bool confirmed,
        CancellationToken ct)
    {
        ArgumentNullException.ThrowIfNull(session);
        RequireConfirmation(confirmed, "preloader jump-to-partition");
        ArgumentException.ThrowIfNullOrWhiteSpace(partitionName);
        return session.JumpPreloaderToPartitionAsync(partitionName, confirm: true, ct);
    }

    /// <summary>Asks a preloader running as download agent to hand control over to its bootloader stage.
    /// <para>请求作为下载代理运行的 preloader 把控制权交给其 bootloader 阶段。</para></summary>
    /// <param name="session">A session sitting in the preloader command stage.
    /// <para>处于 preloader 命令阶段的会话。</para></param>
    /// <param name="confirmed">The explicit opt-in that authorizes the jump.
    /// <para>授权本次跳转的显式确认。</para></param>
    /// <param name="ct">Cancellation honoured before the first device byte.
    /// <para>在首个设备字节之前会响应的取消令牌。</para></param>
    /// <exception cref="ArgumentNullException"><paramref name="session"/> is null.
    /// <para><paramref name="session"/> 为 null。</para></exception>
    /// <exception cref="UnauthorizedAccessException"><paramref name="confirmed"/> is false; no byte was sent.
    /// <para><paramref name="confirmed"/> 为 false；未发送任何字节。</para></exception>
    /// <exception cref="InvalidOperationException">The session is not in the preloader command stage.
    /// <para>会话不处于 preloader 命令阶段。</para></exception>
    /// <exception cref="MtkProtocolException">The status handshake was refused; the session faults.
    /// <para>状态握手被拒绝；会话进入 fault 状态。</para></exception>
    /// <exception cref="OperationCanceledException">Cancellation was requested at any cooperative point.
    /// <para>在任一协作点请求了取消。</para></exception>
    public static Task JumpPreloaderToBootLoaderAsync(MtkSession session, bool confirmed, CancellationToken ct)
    {
        ArgumentNullException.ThrowIfNull(session);
        RequireConfirmation(confirmed, "preloader jump-to-boot-loader");
        return session.JumpPreloaderToBootLoaderAsync(confirm: true, ct);
    }

    /// <summary>Refuses a destructive preloader action before the session is touched when it is not
    /// confirmed. <para>在未获确认时，于触碰会话之前拒绝破坏性的 preloader 操作。</para></summary>
    /// <param name="confirmed">The explicit opt-in authorizing the action.<para>授权该操作的显式确认。</para></param>
    /// <param name="action">The action name used in the refusal message.<para>用于拒绝提示文案的操作名称。</para></param>
    private static void RequireConfirmation(bool confirmed, string action)
    {
        if (!confirmed)
        {
            throw new UnauthorizedAccessException(
                $"The {action} changes device state and requires an explicit confirmation.");
        }
    }

    /// <summary>
    /// Refuses any request that asks for RPMB mutation.
    /// <para>拒绝任何要求修改 RPMB 的请求。</para>
    /// </summary>
    /// <param name="request">The request to validate. <para>待校验的请求。</para></param>
    /// <exception cref="InvalidOperationException">The authenticated-write opt-in is set.
    /// <para>认证写入开关已被设置。</para></exception>
    private static void RequireReadOnlyRequest(MtkRpmbCaptureRequest request)
    {
        if (request.Options is { AllowAuthenticatedWrites: true })
        {
            throw new InvalidOperationException(
                "This host path publishes read-only RPMB captures; frame writes, counter resets and authentication-key provisioning are not reachable and are refused.");
        }
    }

    /// <summary>
    /// Refuses a family and shape pair the download agent cannot speak.
    /// <para>拒绝下载代理无法表达的家族与形态组合。</para>
    /// </summary>
    /// <param name="family">The selected family. <para>所选家族。</para></param>
    /// <param name="mode">The selected shape. <para>所选形态。</para></param>
    /// <exception cref="NotSupportedException">The pair is unsupported. <para>该组合不受支持。</para></exception>
    private static void RequireSupportedShape(MtkDaProtocol family, MtkRpmbCaptureMode mode)
    {
        if (DescribeRpmbShapeRefusal(family, mode) is { } refusal)
        {
            throw new NotSupportedException(refusal);
        }
    }

    /// <summary>
    /// Rebuilds the capture options so the write permission can never reach the communication layer.
    /// <para>重建捕获选项，使写入许可绝不可能抵达通信层。</para>
    /// </summary>
    /// <param name="options">The requested ceilings and deadline, or <see langword="null"/>.
    /// <para>待归一化的上限与截止时间，可为 <see langword="null"/>。</para></param>
    /// <returns>The read-only options actually used. <para>实际使用的只读选项。</para></returns>
    private static MtkRpmbOptions ReadOnlyOptions(MtkRpmbOptions? options) =>
        (options ?? new MtkRpmbOptions()) with { AllowAuthenticatedWrites = false };

    /// <summary>
    /// Runs the family-specific read.
    /// <para>运行按家族区分的读取。</para>
    /// </summary>
    /// <param name="session">The leased session. <para>已租用的会话。</para></param>
    /// <param name="request">The capture request. <para>捕获请求。</para></param>
    /// <param name="options">The read-only options in force. <para>生效的只读选项。</para></param>
    /// <param name="cancellationToken">Cancellation for the exchange. <para>交换的取消令牌。</para></param>
    /// <returns>The delivered bytes plus the device's own counters.
    /// <para>交付的字节以及设备自身的计数。</para></returns>
    private static async Task<RpmbCapture> ReadCaptureAsync(MtkSession session, MtkRpmbCaptureRequest request,
        MtkRpmbOptions options, CancellationToken cancellationToken) => (request.Family, request.Mode) switch
        {
            (MtkDaProtocol.XFlash, MtkRpmbCaptureMode.Frames) => FromRead(
                await session.ReadXFlashRpmbFramesAsync(request.FrameRange, options, cancellationToken)
                    .ConfigureAwait(false)),
            (MtkDaProtocol.XFlash, MtkRpmbCaptureMode.FullArea) => FromBlob(
                await session.ReadXFlashRpmbDeviceBlobAsync(options, cancellationToken).ConfigureAwait(false)),
            (MtkDaProtocol.Xml, MtkRpmbCaptureMode.Frames) => FromRead(
                await session.ReadXmlRpmbFramesAsync(request.FrameRange, options, cancellationToken)
                    .ConfigureAwait(false)),
            (MtkDaProtocol.Xml, MtkRpmbCaptureMode.FullArea) => FromBlob(
                await session.ReadXmlRpmbDeviceBlobAsync(options, cancellationToken).ConfigureAwait(false)),
            _ => await ReadLegacyCaptureAsync(session, request, options, cancellationToken).ConfigureAwait(false),
        };

    /// <summary>
    /// Reads the Legacy partition bytes into a bounded in-memory buffer.
    /// <para>把 Legacy 分区字节读取到有界的内存缓冲区。</para>
    /// </summary>
    /// <param name="session">The leased session. <para>已租用的会话。</para></param>
    /// <param name="request">The capture request. <para>捕获请求。</para></param>
    /// <param name="options">The read-only options in force, whose frame ceiling also bounds the byte count.
    /// <para>生效的只读选项，其帧上限同样约束字节数。</para></param>
    /// <param name="cancellationToken">Cancellation for the exchange. <para>交换的取消令牌。</para></param>
    /// <returns>The delivered bytes plus the reported capacity. <para>交付的字节以及上报的容量。</para></returns>
    private static async Task<RpmbCapture> ReadLegacyCaptureAsync(MtkSession session,
        MtkRpmbCaptureRequest request, MtkRpmbOptions options, CancellationToken cancellationToken)
    {
        using var buffer = new MemoryStream();
        var read = await session.ReadLegacyRpmbAsync(request.ByteOffset, request.ByteLength, buffer, options,
            null, cancellationToken).ConfigureAwait(false);
        return new RpmbCapture(buffer.ToArray(), 0, 0, null, read.ReportedRpmbCapacityBytes,
            read.ByteLength == request.ByteLength);
    }

    /// <summary>
    /// Shapes a frame read into the common capture record.
    /// <para>把帧读取整理为通用捕获记录。</para>
    /// </summary>
    /// <param name="read">The frame read the agent returned. <para>代理返回的帧读取结果。</para></param>
    /// <returns>The common capture record. <para>通用捕获记录。</para></returns>
    private static RpmbCapture FromRead(MtkRpmbReadResult read) => new(read.RawBytes, read.Frames.Count,
        read.Requested.FrameCount, read.Target, read.ReportedRpmbCapacityBytes, read.IsComplete);

    /// <summary>
    /// Shapes a whole-area dump into the common capture record.
    /// <para>把整块区域转储整理为通用捕获记录。</para>
    /// </summary>
    /// <param name="blob">The dump the agent returned. <para>代理返回的转储。</para></param>
    /// <returns>The common capture record. <para>通用捕获记录。</para></returns>
    private static RpmbCapture FromBlob(MtkRpmbDeviceBlob blob) => new(blob.RawBytes, blob.FrameCount,
        blob.FrameCount, blob.Target, blob.ReportedRpmbCapacityBytes, blob.IsComplete);

    /// <summary>
    /// Writes the captured bytes through a staging file and replaces the destination atomically.
    /// <para>把捕获字节写入暂存文件，并原子替换目标文件。</para>
    /// </summary>
    /// <param name="destinationPath">The destination file requested for the capture.
    /// <para>捕获请求的目标文件。</para></param>
    /// <param name="capture">The bytes and counters the read delivered.
    /// <para>读取交付的字节与计数。</para></param>
    /// <param name="family">The family that answered. <para>应答的家族。</para></param>
    /// <param name="mode">The shape that was read. <para>实际读取的形态。</para></param>
    /// <param name="cancellationToken">Cancellation around the staging write and the replace.
    /// <para>暂存写入与替换周围的取消令牌。</para></param>
    /// <returns>The capture report. <para>捕获报告。</para></returns>
    /// <exception cref="IOException">The staged file length disagrees with the captured byte count.
    /// <para>暂存文件长度与捕获字节数不一致。</para></exception>
    private static async Task<MtkRpmbCaptureResult> PublishAsync(string destinationPath, RpmbCapture capture,
        MtkDaProtocol family, MtkRpmbCaptureMode mode, CancellationToken cancellationToken)
    {
        var destination = Path.GetFullPath(destinationPath);
        var staging = destination + ".uotan-" + Guid.NewGuid().ToString("N");
        try
        {
            await using (var output = new FileStream(staging, FileMode.CreateNew, FileAccess.Write, FileShare.None,
                65536, FileOptions.Asynchronous | FileOptions.SequentialScan))
            {
                await output.WriteAsync(capture.Bytes, cancellationToken).ConfigureAwait(false);
                if (output.Length != capture.Bytes.LongLength)
                {
                    throw new IOException(
                        $"The staged RPMB dump holds {output.Length} byte(s) instead of the captured {capture.Bytes.LongLength}.");
                }

                await output.FlushAsync(cancellationToken).ConfigureAwait(false);
            }

            cancellationToken.ThrowIfCancellationRequested();
            File.Move(staging, destination, overwrite: true);
        }
        finally
        {
            try
            {
                File.Delete(staging);
            }
            catch (IOException)
            {
            }
            catch (UnauthorizedAccessException)
            {
            }
        }

        return new MtkRpmbCaptureResult(family, mode, destination, capture.Bytes.LongLength,
            Convert.ToHexString(Sha256.ComputeHash(capture.Bytes)), capture.DeliveredFrames,
            capture.RequestedFrames, capture.Target, capture.ReportedCapacityBytes, capture.IsComplete);
    }

    /// <summary>
    /// Maps an observed storage family to the XFlash physical user-region identifier.
    /// <para>把观察到的存储家族映射为 XFlash 物理用户区域标识符。</para>
    /// </summary>
    /// <param name="kind">The storage family reported by the device. <para>设备上报的存储家族。</para></param>
    /// <returns>The physical partition identifier. <para>物理分区标识符。</para></returns>
    /// <exception cref="ArgumentOutOfRangeException"><paramref name="kind"/> is not eMMC or UFS.
    /// <para><paramref name="kind"/> 不是 eMMC 或 UFS。</para></exception>
    private static uint XFlashUserPartition(MtkXFlashStorageKind kind) => kind switch
    {
        MtkXFlashStorageKind.Emmc => 8,
        MtkXFlashStorageKind.Ufs => 3,
        _ => throw new ArgumentOutOfRangeException(nameof(kind),
            "Only eMMC and UFS storage families have a physical user region.")
    };

    /// <summary>
    /// Maps an observed storage family to the Legacy agent's physical region identifier.
    /// <para>把观察到的存储家族映射为 Legacy 代理的物理区域标识符。</para>
    /// </summary>
    /// <param name="kind">The storage family reported by the device. <para>设备上报的存储家族。</para></param>
    /// <returns>The region identifier to pass to Legacy preparation.
    /// <para>传给 Legacy 准备阶段的区域标识符。</para></returns>
    /// <exception cref="ArgumentOutOfRangeException"><paramref name="kind"/> is not eMMC.
    /// <para><paramref name="kind"/> 不是 eMMC。</para></exception>
    private static byte LegacyUserPartition(MtkXFlashStorageKind kind) => kind switch
    {
        MtkXFlashStorageKind.Emmc => 8,
        _ => throw new ArgumentOutOfRangeException(nameof(kind),
            "Only eMMC has a Legacy agent user region; the Legacy flash path does not serve UFS.")
    };

    /// <summary>
    /// Gets the canonical user-data region token for a block-storage family.
    /// <para>获取块存储家族对应的规范用户数据区域标记。</para>
    /// </summary>
    /// <param name="kind">The storage family. <para>存储家族。</para></param>
    /// <returns>The canonical user-data region token. <para>规范的用户数据区域标记。</para></returns>
    /// <exception cref="ArgumentOutOfRangeException"><paramref name="kind"/> is not eMMC or UFS.
    /// <para><paramref name="kind"/> 不是 eMMC 或 UFS。</para></exception>
    private static string UserDataRegionName(MtkXFlashStorageKind kind) => kind switch
    {
        MtkXFlashStorageKind.Emmc => MtkXmlStorageInfo.GetUserDataRegionName(MtkXmlStorageKind.Emmc),
        MtkXFlashStorageKind.Ufs => MtkXmlStorageInfo.GetUserDataRegionName(MtkXmlStorageKind.Ufs),
        _ => throw new ArgumentOutOfRangeException(nameof(kind),
            "Only eMMC and UFS have an XML agent user-data region.")
    };

    /// <summary>
    /// The bytes one family delivered plus the device's own counters.
    /// <para>某家族交付的字节以及设备自身的计数。</para>
    /// </summary>
    /// <param name="Bytes">The delivered raw bytes. <para>交付的原始字节。</para></param>
    /// <param name="DeliveredFrames">The frames the device accepted; zero for a byte-range read.
    /// <para>设备接受的帧数；按字节读取时为零。</para></param>
    /// <param name="RequestedFrames">The requested frame count; zero for a byte-range read.
    /// <para>请求的帧数；按字节读取时为零。</para></param>
    /// <param name="Target">The interface carrying RPMB, when the family reports one.
    /// <para>承载 RPMB 的接口，可为 <see langword="null"/>。</para></param>
    /// <param name="ReportedCapacityBytes">The reported RPMB capacity. <para>设备上报的 RPMB 容量。</para></param>
    /// <param name="IsComplete">Whether the requested range was fully delivered. <para>请求范围是否完整交付。</para></param>
    private sealed record RpmbCapture(byte[] Bytes, int DeliveredFrames, int RequestedFrames,
        MtkRpmbTarget? Target, long? ReportedCapacityBytes, bool IsComplete);

    /// <summary>Erase deadline handed to every plan execution this file prepares, in milliseconds.
    /// <para>本文件准备的每次计划执行所用的擦除截止时间（毫秒）。</para></summary>
    private const int FlashEraseTimeoutMs = 120000;

    /// <summary>Upper bound on one multi-row readback, checked before any device byte.
    /// <para>一次多行回读的行数上限，在任何设备字节之前校验。</para></summary>
    private const int MaximumPartitionReadRows = 256;

    /// <summary>
    /// Reads the XFlash GPT and prepares a one-shot preview without writing or erasing a single byte.
    /// <para>读取 XFlash GPT 并准备一次性预览，不写入也不擦除任何字节。</para>
    /// </summary>
    /// <param name="session">A leased XFlash session whose storage geometry is ready.
    /// <para>已租用且存储几何信息就绪的 XFlash 会话。</para></param>
    /// <param name="physicalPartition">The physical user region that holds the table.
    /// <para>持有分区表的物理用户区域。</para></param>
    /// <param name="steps">Explicit named operations, copied into the plan; no hidden erase or padding is added.
    /// <para>显式命名的操作，会复制进计划；不添加隐藏的擦除或填充。</para></param>
    /// <param name="cancellationToken">Cancels the table read and the source preflight.
    /// <para>取消分区表读取与源预检。</para></param>
    /// <returns>A Comm-held preview exposing the operation count, the total bytes and the one-shot execution.
    /// <para>Comm 持有的预览，暴露操作数、总字节数与一次性执行。</para></returns>
    /// <exception cref="ArgumentNullException"><paramref name="session"/> or <paramref name="steps"/> is null.
    /// <para><paramref name="session"/> 或 <paramref name="steps"/> 为 null。</para></exception>
    /// <exception cref="ArgumentOutOfRangeException">The step count is outside one through 256, or a range leaves the
    /// reported geometry. <para>步骤数量不在 1 到 256 之间，或某个范围越出上报的几何信息。</para></exception>
    /// <exception cref="ArgumentException">A step is null. <para>某个步骤为 null。</para></exception>
    /// <exception cref="InvalidDataException">A source is shorter than its selected range, or a sparse image is
    /// malformed. <para>源短于所选范围，或稀疏镜像格式错误。</para></exception>
    /// <exception cref="InvalidOperationException">XFlash storage is not ready.
    /// <para>XFlash 存储未就绪。</para></exception>
    /// <exception cref="OperationCanceledException">Cancellation was requested at any cooperative point.
    /// <para>在任一协作点请求了取消。</para></exception>
    public static async Task<MtkFlashPlanPreview> PreparePlanAsync(MtkSession session, uint physicalPartition,
        IReadOnlyList<MtkPartitionFlashStep> steps, CancellationToken cancellationToken = default)
    {
        ArgumentNullException.ThrowIfNull(session);
        ArgumentNullException.ThrowIfNull(steps);
        cancellationToken.ThrowIfCancellationRequested();
        var snapshot = await session.ReadXFlashGptAsync(physicalPartition, cancellationToken).ConfigureAwait(false);
        var plan = MtkFlashPlan.Prepare(snapshot, steps, cancellationToken);
        try
        {
            return new MtkFlashPlanPreview(MtkDaProtocol.XFlash, $"physical partition {physicalPartition}",
                plan.Operations.Count, plan.TotalBytes,
                (progress, token) => session.ExecuteXFlashPlanAsync(plan, progress, FlashEraseTimeoutMs, token),
                () => plan.State, plan.Dispose);
        }
        catch
        {
            plan.Dispose();
            throw;
        }
    }

    /// <summary>
    /// Reads the Legacy GPT and prepares a one-shot preview without writing or erasing a single byte.
    /// <para>读取 Legacy GPT 并准备一次性预览，不写入也不擦除任何字节。</para>
    /// </summary>
    /// <param name="session">A leased Legacy session whose storage inventory is ready.
    /// <para>已租用且存储清单就绪的 Legacy 会话。</para></param>
    /// <param name="physicalPartition">The physical region that holds the table, 1 through 8.
    /// <para>持有分区表的物理区域，取值 1 至 8。</para></param>
    /// <param name="steps">Explicit named operations, copied into the plan; no hidden erase or padding is added.
    /// <para>显式命名的操作，会复制进计划；不添加隐藏的擦除或填充。</para></param>
    /// <param name="cancellationToken">Cancels the table read and the source preflight.
    /// <para>取消分区表读取与源预检。</para></param>
    /// <returns>A Comm-held preview exposing the operation count, the total bytes and the one-shot execution.
    /// <para>Comm 持有的预览，暴露操作数、总字节数与一次性执行。</para></returns>
    /// <exception cref="ArgumentNullException"><paramref name="session"/> or <paramref name="steps"/> is null.
    /// <para><paramref name="session"/> 或 <paramref name="steps"/> 为 null。</para></exception>
    /// <exception cref="ArgumentOutOfRangeException">The step count is outside one through 256, or a range leaves the
    /// reported inventory. <para>步骤数量不在 1 到 256 之间，或某个范围越出上报的存储清单。</para></exception>
    /// <exception cref="ArgumentException">A step is null or names no partition.
    /// <para>某个步骤为 null 或未指名分区。</para></exception>
    /// <exception cref="KeyNotFoundException">A selected partition name is absent from the GPT table.
    /// <para>GPT 表中不存在某个选定的分区名。</para></exception>
    /// <exception cref="InvalidDataException">A source is shorter than its selected range.
    /// <para>源短于所选范围。</para></exception>
    /// <exception cref="InvalidOperationException">Legacy storage is not ready.
    /// <para>Legacy 存储未就绪。</para></exception>
    /// <exception cref="OperationCanceledException">Cancellation was requested at any cooperative point.
    /// <para>在任一协作点请求了取消。</para></exception>
    public static async Task<MtkFlashPlanPreview> PreparePlanAsync(MtkSession session, byte physicalPartition,
        IReadOnlyList<MtkLegacyPartitionFlashStep> steps, CancellationToken cancellationToken = default)
    {
        ArgumentNullException.ThrowIfNull(session);
        ArgumentNullException.ThrowIfNull(steps);
        cancellationToken.ThrowIfCancellationRequested();
        var snapshot = await session.ReadLegacyGptAsync(physicalPartition, cancellationToken).ConfigureAwait(false);
        var plan = MtkLegacyFlashPlan.Prepare(snapshot, steps, cancellationToken);
        try
        {
            return new MtkFlashPlanPreview(MtkDaProtocol.Legacy, $"physical partition {physicalPartition}",
                plan.Operations.Count, plan.TotalBytes,
                (progress, token) => session.ExecuteLegacyPlanAsync(plan, progress, FlashEraseTimeoutMs, token),
                () => plan.State, plan.Dispose);
        }
        catch
        {
            plan.Dispose();
            throw;
        }
    }

    /// <summary>
    /// Reads the XML GPT and prepares a one-shot preview without writing or erasing a single byte.
    /// <para>读取 XML GPT 并准备一次性预览，不写入也不擦除任何字节。</para>
    /// </summary>
    /// <param name="session">A leased XML session whose storage geometry is known.
    /// <para>已租用且存储几何信息已知的 XML 会话。</para></param>
    /// <param name="region">Exact region token that holds the table, such as <c>EMMC-USER</c>.
    /// <para>持有分区表的精确区域标记，例如 <c>EMMC-USER</c>。</para></param>
    /// <param name="steps">Explicit named operations, copied into the plan; no hidden erase or padding is added.
    /// <para>显式命名的操作，会复制进计划；不添加隐藏的擦除或填充。</para></param>
    /// <param name="cancellationToken">Cancels the table read and the source preflight.
    /// <para>取消分区表读取与源预检。</para></param>
    /// <returns>A Comm-held preview exposing the operation count, the total bytes and the one-shot execution.
    /// <para>Comm 持有的预览，暴露操作数、总字节数与一次性执行。</para></returns>
    /// <exception cref="ArgumentNullException"><paramref name="session"/> or <paramref name="steps"/> is null.
    /// <para><paramref name="session"/> 或 <paramref name="steps"/> 为 null。</para></exception>
    /// <exception cref="ArgumentException"><paramref name="region"/> is blank, or a step is null or names no
    /// partition. <para><paramref name="region"/> 为空白，或某个步骤为 null 或未指名分区。</para></exception>
    /// <exception cref="ArgumentOutOfRangeException">The step count is outside one through 256, the region was not
    /// reported, or a range leaves the reported geometry.
    /// <para>步骤数量不在 1 到 256 之间、区域未被上报，或某个范围越出上报的几何信息。</para></exception>
    /// <exception cref="KeyNotFoundException">A selected partition name is absent from the GPT table.
    /// <para>GPT 表中不存在某个选定的分区名。</para></exception>
    /// <exception cref="InvalidDataException">A source is shorter than its selected range.
    /// <para>源短于所选范围。</para></exception>
    /// <exception cref="InvalidOperationException">XML storage geometry is unknown.
    /// <para>尚未发现 XML 存储几何信息。</para></exception>
    /// <exception cref="OperationCanceledException">Cancellation was requested at any cooperative point.
    /// <para>在任一协作点请求了取消。</para></exception>
    public static async Task<MtkFlashPlanPreview> PreparePlanAsync(MtkSession session, string region,
        IReadOnlyList<MtkXmlPartitionFlashStep> steps, CancellationToken cancellationToken = default)
    {
        ArgumentNullException.ThrowIfNull(session);
        ArgumentNullException.ThrowIfNull(steps);
        ArgumentException.ThrowIfNullOrWhiteSpace(region);
        cancellationToken.ThrowIfCancellationRequested();
        var snapshot = await session.ReadXmlGptAsync(region, cancellationToken: cancellationToken)
            .ConfigureAwait(false);
        var plan = MtkXmlFlashPlan.Prepare(snapshot, steps, cancellationToken);
        try
        {
            return new MtkFlashPlanPreview(MtkDaProtocol.Xml, $"region {region}", plan.Operations.Count,
                plan.TotalBytes,
                (progress, token) => session.ExecuteXmlPlanAsync(plan, progress, FlashEraseTimeoutMs, token),
                () => plan.State, plan.Dispose);
        }
        catch
        {
            plan.Dispose();
            throw;
        }
    }

    /// <summary>
    /// Reads the requested partitions from one partition-table observation and publishes each image into its own
    /// file; the table is read once for the whole batch, so no row re-reads the GPT. Each file is replaced only after
    /// its whole range arrived, and a failure stops the batch while leaving the images published before it in place.
    /// <para>基于一次分区表观测读取请求的分区，并把每份镜像发布到各自的文件；整批只读取一次分区表，因此没有任何一行
    /// 会重读 GPT。每个文件仅在其整段字节到达后才被替换；失败会中止整批，并保留此前已发布的镜像。</para>
    /// </summary>
    /// <param name="session">A leased session whose storage geometry the named family discovered.
    /// <para>已由该命名家族发现存储几何信息的已租用会话。</para></param>
    /// <param name="family">The download-agent family that serves the reads; no fallback occurs.
    /// <para>提供本次读取的下载代理家族；不发生回退。</para></param>
    /// <param name="rows">Rows naming the exact partition and the destination file of each image.
    /// <para>逐行指定精确分区名与各自镜像目标文件的行集合。</para></param>
    /// <param name="progress">Optional per-row byte progress labelled with the partition name.
    /// <para>可选的逐行字节进度，以分区名作为标签。</para></param>
    /// <param name="ct">Cancellation honoured before the table read, before each row and inside every transfer.
    /// <para>在分区表读取之前、每一行之前以及每次传输内部都会响应的取消令牌。</para></param>
    /// <returns>One record per published row, the single table digest and the checked total bytes.
    /// <para>每个已发布行一条记录，并附唯一分区表摘要与经溢出检查的总字节数。</para></returns>
    /// <exception cref="ArgumentNullException"><paramref name="session"/> or <paramref name="rows"/> is null.
    /// <para><paramref name="session"/> 或 <paramref name="rows"/> 为 null。</para></exception>
    /// <exception cref="ArgumentOutOfRangeException">The row count is zero or above 256, or
    /// <paramref name="family"/> is not a defined agent family.
    /// <para>行数为零或超过 256，或 <paramref name="family"/> 不是已定义的代理家族。</para></exception>
    /// <exception cref="ArgumentException">A row is null, names no partition, names no destination, or two rows
    /// publish to the same file. <para>某行为 null、未指定分区、未指定目标，或两行发布到同一文件。</para></exception>
    /// <exception cref="DirectoryNotFoundException">A destination directory does not exist.
    /// <para>某个目标目录不存在。</para></exception>
    /// <exception cref="InvalidOperationException">The family has not reported storage geometry, so its partition
    /// table cannot be located. <para>该家族未上报存储几何信息，因此无法定位其分区表。</para></exception>
    /// <exception cref="KeyNotFoundException">A requested partition name is absent from the table.
    /// <para>请求的分区名不在分区表中。</para></exception>
    /// <exception cref="NotSupportedException">The family has no byte-addressable partition table, or a requested
    /// partition reports no readable length.
    /// <para>该家族没有可按字节寻址的分区表，或请求的分区没有可读长度。</para></exception>
    /// <exception cref="IOException">A staged image did not match its requested length, or publication failed.
    /// <para>暂存镜像与请求长度不符，或发布失败。</para></exception>
    /// <exception cref="MtkProtocolException">A storage exchange faulted the session.
    /// <para>某次存储交换使会话进入 fault 状态。</para></exception>
    /// <exception cref="OperationCanceledException">Cancellation was requested at any cooperative point.
    /// <para>在任一协作点请求了取消。</para></exception>
    public static async Task<MtkPartitionReadResult> ReadPartitionsToDirectoryAsync(MtkSession session,
        MtkDaProtocol family, IReadOnlyList<MtkPartitionReadRow> rows, IProgress<MtkMaintenanceProgress>? progress,
        CancellationToken ct)
    {
        ArgumentNullException.ThrowIfNull(session);
        ArgumentNullException.ThrowIfNull(rows);
        ct.ThrowIfCancellationRequested();
        if (rows.Count is 0 or > MaximumPartitionReadRows)
        {
            throw new ArgumentOutOfRangeException(nameof(rows),
                $"A partition readback needs between one and {MaximumPartitionReadRows} rows.");
        }

        var table = await ResolvePartitionReadTargetsAsync(session, family, rows, ct).ConfigureAwait(false);
        var totalBytes = 0L;
        foreach (var target in table.Targets)
        {
            totalBytes = checked(totalBytes + target.Length);
        }

        var records = new List<MtkPartitionReadRecord>(table.Targets.Count);
        var completedBytes = 0L;
        foreach (var target in table.Targets)
        {
            ct.ThrowIfCancellationRequested();
            progress?.Report(new MtkMaintenanceProgress(target.PartitionName, Percent(completedBytes, totalBytes),
                $"Reading {target.Length} bytes of the {family} partition '{target.PartitionName}'..."));
            var sha256Hex = await PublishPartitionAsync(session, family, target, progress, completedBytes, totalBytes,
                ct).ConfigureAwait(false);
            completedBytes = checked(completedBytes + target.Length);
            records.Add(new MtkPartitionReadRecord(family, target.PartitionName, target.DestinationPath,
                target.Length, sha256Hex));
            progress?.Report(new MtkMaintenanceProgress(target.PartitionName, Percent(completedBytes, totalBytes),
                $"Published {target.Length} bytes of the {family} partition '{target.PartitionName}' with SHA-256 " +
                $"{sha256Hex}."));
        }

        progress?.Report(new MtkMaintenanceProgress(null, 100,
            $"Published {records.Count} {family} partition image(s) totalling {totalBytes} bytes."));
        return new MtkPartitionReadResult(family, table.MetadataSha256, records, totalBytes);
    }

    /// <summary>
    /// Negotiates the transfer speed the session's current family defines and reports what the agent applied. The
    /// Legacy family applies the numeric UART rate, while the XFlash family raises the USB link to the next speed the
    /// agent supports and reports that token instead.
    /// <para>协商会话当前家族定义的传输速率，并报告代理实际应用的结果。Legacy 家族应用数值串口速率；XFlash 家族改为把
    /// USB 链路提升到代理支持的下一档速度，并上报该标记。</para>
    /// </summary>
    /// <param name="session">A leased session whose stage can negotiate a speed.
    /// <para>处于可协商速率阶段的已租用会话。</para></param>
    /// <param name="speed">The positive numeric UART rate; it only reaches the Legacy family.
    /// <para>正数的数值串口速率；只有 Legacy 家族会应用它。</para></param>
    /// <param name="ct">Cancellation honoured before the first device byte.
    /// <para>在首个设备字节之前就会响应的取消令牌。</para></param>
    /// <returns>The family, the requested speed, the applied token and the family-specific speed code.
    /// <para>家族、请求速率、实际生效标记以及该家族专属的速度码。</para></returns>
    /// <exception cref="ArgumentNullException"><paramref name="session"/> is null.
    /// <para><paramref name="session"/> 为 null。</para></exception>
    /// <exception cref="ArgumentOutOfRangeException"><paramref name="speed"/> is not positive, so no byte was sent.
    /// <para><paramref name="speed"/> 不是正数，因此没有发送任何字节。</para></exception>
    /// <exception cref="InvalidOperationException">The current stage cannot negotiate a speed.
    /// <para>当前阶段不能协商速率。</para></exception>
    /// <exception cref="NotSupportedException">The XML family defines no speed negotiation, so the request is refused
    /// before any device byte. <para>XML 家族没有速率协商，因此在任何设备字节之前拒绝该请求。</para></exception>
    /// <exception cref="MtkProtocolException">The agent refused the negotiation; its family faults and the session
    /// cannot be replayed. <para>代理拒绝了协商；对应家族进入 fault 状态，会话无法重放。</para></exception>
    /// <exception cref="OperationCanceledException">Cancellation was requested at any cooperative point.
    /// <para>在任一协作点请求了取消。</para></exception>
    public static async Task<MtkTransferSpeedResult> SetTransferSpeedAsync(MtkSession session, int speed,
        CancellationToken ct)
    {
        ArgumentNullException.ThrowIfNull(session);
        ArgumentOutOfRangeException.ThrowIfNegativeOrZero(speed);
        ct.ThrowIfCancellationRequested();
        switch (session.State)
        {
            case MtkSessionState.LegacyStorageReady:
                {
                    var negotiated = await session.SetLegacyTransferSpeedAsync(speed, ct).ConfigureAwait(false);
                    return new MtkTransferSpeedResult(MtkDaProtocol.Legacy, speed, $"{negotiated.Baudrate} baud",
                        negotiated.UsbSpeed, null);
                }
            case MtkSessionState.XFlashStageTwoStarted or MtkSessionState.XFlashStorageReady:
                {
                    var applied = await session.SetXFlashUsbSpeedAsync(ct).ConfigureAwait(false);
                    return new MtkTransferSpeedResult(MtkDaProtocol.XFlash, speed, applied.Text, null, applied.Kind);
                }
            case MtkSessionState.XmlControlReady or MtkSessionState.XmlRuntimeConfigured
                or MtkSessionState.XmlHardwareInitialized or MtkSessionState.XmlStageTwoStarted
                or MtkSessionState.XmlStageTwoHardwareInitialized or MtkSessionState.XmlStorageGeometryKnown
                or MtkSessionState.XmlRebootAcknowledged:
                throw new NotSupportedException(
                    "The XML download agent defines no transfer-speed negotiation, so the request is refused before " +
                    "any device byte.");
            default:
                throw new InvalidOperationException(
                    $"The {session.State} stage cannot negotiate a transfer speed; a storage-ready Legacy agent or a " +
                    "started XFlash DA2 is required.");
        }
    }

    /// <summary>
    /// Reads one XML system property by its exact key through the XML download agent. The query is read-only and the
    /// returned envelope is reported as the agent sent it, never interpreted as authorization.
    /// <para>通过 XML 下载代理按精确键名读取一条系统属性。该查询是只读的，返回的信封按代理发送的原样上报，
    /// 绝不被解释为授权。</para>
    /// </summary>
    /// <param name="session">A leased XML session whose DA2 hardware is initialized.
    /// <para>已租用且 DA2 硬件已初始化的 XML 会话。</para></param>
    /// <param name="name">The exact, nonblank property key, at most 128 XML-compatible characters.
    /// <para>精确的非空白属性键，最长 128 个 XML 兼容字符。</para></param>
    /// <param name="ct">Cancellation honoured before the exchange and during the document transfer.
    /// <para>在交换之前以及文档传输期间都会响应的取消令牌。</para></param>
    /// <returns>The key-matched property with its envelope name, optional version and verbatim value.
    /// <para>按键匹配的属性，含信封名、可选版本与未经改写的值。</para></returns>
    /// <exception cref="ArgumentNullException"><paramref name="session"/> is null.
    /// <para><paramref name="session"/> 为 null。</para></exception>
    /// <exception cref="ArgumentException"><paramref name="name"/> is blank or contains characters invalid in XML.
    /// <para><paramref name="name"/> 为空白或包含 XML 非法字符。</para></exception>
    /// <exception cref="ArgumentOutOfRangeException"><paramref name="name"/> is longer than 128 characters.
    /// <para><paramref name="name"/> 超过 128 个字符。</para></exception>
    /// <exception cref="InvalidOperationException">DA2 hardware is not initialized, so the query is refused before
    /// any device byte. <para>DA2 硬件未初始化，因此在任何设备字节之前拒绝该查询。</para></exception>
    /// <exception cref="MtkProtocolException">The agent refused the query or the reply did not match the expected
    /// shape. <para>代理拒绝了查询，或回复不符合预期结构。</para></exception>
    /// <exception cref="TimeoutException">The query deadline expired; the session faults.
    /// <para>查询截止时间到期；会话进入 fault 状态。</para></exception>
    /// <exception cref="OperationCanceledException">Cancellation was requested at any cooperative point.
    /// <para>在任一协作点请求了取消。</para></exception>
    public static async Task<MtkXmlSystemProperty> QueryXmlPropertyAsync(MtkSession session, string name,
        CancellationToken ct)
    {
        ArgumentNullException.ThrowIfNull(session);
        ArgumentException.ThrowIfNullOrWhiteSpace(name);
        ct.ThrowIfCancellationRequested();
        if (session.State is not (MtkSessionState.XmlStageTwoHardwareInitialized
            or MtkSessionState.XmlStorageGeometryKnown))
        {
            throw new InvalidOperationException(
                $"The XML property query needs initialized DA2 hardware; the session is in state {session.State}.");
        }

        return await session.QueryXmlSystemPropertyAsync(name, cancellationToken: ct).ConfigureAwait(false);
    }

    /// <summary>
    /// Sends the explicitly authorized power or boot request through the matching download-agent family and leaves the
    /// session terminal afterwards. The actual power state and boot mode stay unverified; the caller must have
    /// obtained the user's explicit confirmation before calling, because the request is sent immediately.
    /// <para>通过匹配的下载代理家族发出显式授权的电源或启动请求，之后会话进入终态。实际电源状态与启动模式仍未经验证；
    /// 调用方必须在调用前取得用户显式确认，因为请求会立即发出。</para>
    /// </summary>
    /// <param name="session">A leased session whose family stage is ready for its terminal command.
    /// <para>家族阶段已可执行其终态命令的已租用会话。</para></param>
    /// <param name="family">The explicitly selected download-agent family; no fallback occurs.
    /// <para>显式选定的下载代理家族；不发生回退。</para></param>
    /// <param name="mode">The explicitly authorized power or boot request.
    /// <para>显式授权的电源或启动请求。</para></param>
    /// <param name="ct">Cancellation honoured before the first device byte and during the exchange.
    /// <para>在首个设备字节之前以及交换期间都会响应的取消令牌。</para></param>
    /// <returns>A task completing after the terminal command was acknowledged and the transport disconnected.
    /// <para>终态命令被确认且传输断开后完成的任务。</para></returns>
    /// <exception cref="ArgumentNullException"><paramref name="session"/> is null.
    /// <para><paramref name="session"/> 为 null。</para></exception>
    /// <exception cref="ArgumentOutOfRangeException"><paramref name="mode"/> is not a defined power request, or
    /// <paramref name="family"/> is not a defined agent family.
    /// <para><paramref name="mode"/> 不是已定义的电源请求，或 <paramref name="family"/> 不是已定义的代理家族。</para></exception>
    /// <exception cref="NotSupportedException">The XML family defines boot-mode reboot only, so a power-off request
    /// is refused before any device byte.
    /// <para>XML 家族只定义启动模式重启，因此在任何设备字节之前拒绝关机请求。</para></exception>
    /// <exception cref="InvalidOperationException">The family has not reached its terminal-command stage.
    /// <para>该家族尚未到达可执行终态命令的阶段。</para></exception>
    /// <exception cref="MtkProtocolException">The agent rejected a status; the family faults.
    /// <para>代理拒绝了某个状态；对应家族进入 fault 状态。</para></exception>
    /// <exception cref="OperationCanceledException">Cancellation was requested at any cooperative point.
    /// <para>在任一协作点请求了取消。</para></exception>
    public static async Task ShutdownAsync(MtkSession session, MtkDaProtocol family, MtkXFlashShutdownMode mode,
        CancellationToken ct)
    {
        ArgumentNullException.ThrowIfNull(session);
        if (!Enum.IsDefined(mode))
        {
            throw new ArgumentOutOfRangeException(nameof(mode));
        }

        ct.ThrowIfCancellationRequested();
        switch (family)
        {
            case MtkDaProtocol.XFlash:
                await session.ShutdownXFlashAsync(mode, ct).ConfigureAwait(false);
                return;
            case MtkDaProtocol.Legacy:
                await session.ShutdownLegacyAsync(mode switch
                {
                    MtkXFlashShutdownMode.PowerOff => MtkLegacyShutdownMode.PowerOff,
                    MtkXFlashShutdownMode.Fastboot => MtkLegacyShutdownMode.Fastboot,
                    _ => MtkLegacyShutdownMode.NormalBoot
                }, ct).ConfigureAwait(false);
                return;
            case MtkDaProtocol.Xml:
                if (mode == MtkXFlashShutdownMode.PowerOff)
                {
                    throw new NotSupportedException(
                        "The XML download agent defines boot-mode reboot only, so a power-off request is refused " +
                        "before any device byte.");
                }

                await session.RebootXmlAsync(new MtkXmlRebootOptions
                {
                    Mode = mode == MtkXFlashShutdownMode.Fastboot ? MtkXmlBootMode.Fastboot : MtkXmlBootMode.Normal
                }, cancellationToken: ct).ConfigureAwait(false);
                return;
            default:
                throw new ArgumentOutOfRangeException(nameof(family),
                    "The MTK power request supports the XFlash, XML and Legacy download agent families.");
        }
    }

    /// <summary>
    /// Reads the RPMB status the XFlash family answers, so a caller never has to hold the session to ask for it.
    /// <para>读取 XFlash 家族应答的 RPMB 状态，使调用方无需持有会话即可查询。</para>
    /// </summary>
    /// <param name="session">The MTK session to query. <para>要查询的 MTK 会话。</para></param>
    /// <param name="options">Optional read options, or <see langword="null"/> for the device defaults.
    /// <para>可选的读取选项；为 <see langword="null"/> 时使用设备默认值。</para></param>
    /// <param name="cancellationToken">Cancels the query. <para>取消本次查询。</para></param>
    /// <returns>The RPMB status the device reported. <para>设备上报的 RPMB 状态。</para></returns>
    public static Task<MtkRpmbStatusResult> QueryRpmbStatusAsync(MtkSession session, MtkRpmbOptions? options = null,
        CancellationToken cancellationToken = default)
    {
        ArgumentNullException.ThrowIfNull(session);
        cancellationToken.ThrowIfCancellationRequested();
        return session.QueryXFlashRpmbStatusAsync(options, cancellationToken);
    }

    /// <summary>
    /// Runs the read-only boot identity handshake once and returns the device information record. A session that
    /// already recorded its identity reports that record without a second handshake, and no device memory is written.
    /// <para>只读运行一次引导身份握手并返回设备信息记录。已记录身份的会话直接上报该记录而不再握手，
    /// 也不会写入任何设备内存。</para>
    /// </summary>
    /// <param name="session">A leased session in a stage that can answer the handshake.
    /// <para>处于可应答握手的阶段的已租用会话。</para></param>
    /// <param name="ct">Cancellation honoured before the handshake and between its exchanges.
    /// <para>在握手之前以及各次交换之间都会响应的取消令牌。</para></param>
    /// <returns>The identity, the session stage and the storage family discovered so far.
    /// <para>身份、会话阶段以及目前发现的存储家族。</para></returns>
    /// <exception cref="ArgumentNullException"><paramref name="session"/> is null.
    /// <para><paramref name="session"/> 为 null。</para></exception>
    /// <exception cref="InvalidOperationException">The session stage can no longer run the boot handshake.
    /// <para>会话阶段已无法再运行引导握手。</para></exception>
    /// <exception cref="ObjectDisposedException">The session was disposed, so no recorded identity is reported.
    /// <para>会话已被释放，因此不上报任何已记录的身份。</para></exception>
    /// <exception cref="MtkProtocolException">A handshake or identity exchange was refused; the session faults.
    /// <para>某个握手或身份交换被拒绝；会话进入 fault 状态。</para></exception>
    /// <exception cref="OperationCanceledException">Cancellation was requested at any cooperative point.
    /// <para>在任一协作点请求了取消。</para></exception>
    public static async Task<MtkDeviceIdentity> ReadIdentityAsync(MtkSession session, CancellationToken ct)
    {
        ArgumentNullException.ThrowIfNull(session);
        ct.ThrowIfCancellationRequested();
        if (session.State == MtkSessionState.Disposed)
        {
            throw new ObjectDisposedException(nameof(session));
        }

        var info = session.DeviceInfo ?? await session.InitializeAsync(ct).ConfigureAwait(false);
        return new MtkDeviceIdentity(info, session.State, DescribeStorageFamily(session),
            session.StorageGeneration);
    }

    /// <summary>Publishes one row through a staging file, hashing every byte as it is written.
    /// <para>通过暂存文件发布一行，并在写入时对每个字节做哈希。</para></summary>
    /// <param name="session">The live session serving the range read. <para>提供本次范围读取的活动会话。</para></param>
    /// <param name="family">The family recorded on the result. <para>记录到结果中的家族。</para></param>
    /// <param name="target">The resolved row to publish. <para>要发布的已解析行。</para></param>
    /// <param name="progress">Optional per-row byte progress. <para>可选的逐行字节进度。</para></param>
    /// <param name="completedBytes">Bytes published by the preceding rows. <para>前面各行已发布的字节数。</para></param>
    /// <param name="totalBytes">Bytes this batch will publish in total. <para>本批将要发布的总字节数。</para></param>
    /// <param name="ct">Cancellation for the transfer and the publish. <para>传输与发布的取消令牌。</para></param>
    /// <returns>The upper-case SHA-256 of the published bytes. <para>已发布字节的大写 SHA-256。</para></returns>
    private static async Task<string> PublishPartitionAsync(MtkSession session, MtkDaProtocol family,
        MtkPartitionReadTarget target, IProgress<MtkMaintenanceProgress>? progress, long completedBytes,
        long totalBytes, CancellationToken ct)
    {
        string? sha256Hex = null;
        await StorageFilePublisher.PublishAsync(target.DestinationPath, target.Length, async output =>
        {
            using var hashing = new HashingWriteStream(output, leaveOpen: true);
            await target.Read(session, hashing,
                new PartitionRowProgress(progress, family, target, completedBytes, totalBytes), ct)
                .ConfigureAwait(false);
            sha256Hex = Convert.ToHexString(hashing.GetHashAndReset());
        }, ct).ConfigureAwait(false);
        return sha256Hex ?? throw new InvalidOperationException(
            $"The {family} partition '{target.PartitionName}' was not hashed; the publisher did not read it.");
    }

    /// <summary>Resolves every row against one table observation, refusing unusable rows before any device byte.
    /// <para>基于一次分区表观测解析所有行，并在任何设备字节之前拒绝不可用的行。</para></summary>
    /// <param name="session">The live session whose geometry and table are used.
    /// <para>提供几何信息与分区表的活动会话。</para></param>
    /// <param name="family">The explicitly selected download-agent family.
    /// <para>显式选定的下载代理家族。</para></param>
    /// <param name="rows">The rows to resolve. <para>待解析的行。</para></param>
    /// <param name="ct">Cancellation for the table read. <para>分区表读取的取消令牌。</para></param>
    /// <returns>The table digest and the resolved rows. <para>分区表摘要与已解析的行。</para></returns>
    private static async Task<MtkPartitionReadTable> ResolvePartitionReadTargetsAsync(MtkSession session,
        MtkDaProtocol family, IReadOnlyList<MtkPartitionReadRow> rows, CancellationToken ct)
    {
        var destinations = new HashSet<string>(
            OperatingSystem.IsWindows() ? StringComparer.OrdinalIgnoreCase : StringComparer.Ordinal);
        var selected = new List<MtkPartitionReadRow>(rows.Count);
        foreach (var row in rows)
        {
            if (row is null)
            {
                throw new ArgumentException("A partition read row is null.", nameof(rows));
            }

            if (string.IsNullOrWhiteSpace(row.PartitionName))
            {
                throw new ArgumentException("A partition read row must name a partition.", nameof(rows));
            }

            if (string.IsNullOrWhiteSpace(row.DestinationPath))
            {
                throw new ArgumentException("A partition read row must name a destination file.", nameof(rows));
            }

            var destination = Path.GetFullPath(row.DestinationPath);
            var directory = Path.GetDirectoryName(destination);
            if (directory is null || !Directory.Exists(directory))
            {
                throw new DirectoryNotFoundException(
                    $"The partition readback directory '{directory ?? destination}' does not exist.");
            }

            if (!destinations.Add(destination))
            {
                throw new ArgumentException(
                    $"Two partition read rows publish to the same file '{destination}'.", nameof(rows));
            }

            selected.Add(new MtkPartitionReadRow(row.PartitionName, destination));
        }

        switch (family)
        {
            case MtkDaProtocol.XFlash:
                {
                    var storage = session.XFlashStorage ?? throw new InvalidOperationException(
                        "The XFlash download agent has not reported storage geometry, so its partition table " +
                        "cannot be located.");
                    RequireByteAddressable(storage.Kind, "XFlash");
                    if (storage.Kind is not (MtkXFlashStorageKind.Emmc or MtkXFlashStorageKind.Ufs))
                    {
                        throw new NotSupportedException(
                            "The XFlash download agent exposes a partition table only for eMMC and UFS storage.");
                    }

                    var snapshot = await session.ReadXFlashGptAsync(XFlashUserPartition(storage.Kind), ct)
                        .ConfigureAwait(false);
                    var partitionId = snapshot.PartitionId;
                    var targets = new List<MtkPartitionReadTarget>(selected.Count);
                    foreach (var row in selected)
                    {
                        ct.ThrowIfCancellationRequested();
                        var partition = snapshot.Table.FindPartition(row.PartitionName);
                        var offset = partition.ByteOffset;
                        var length = partition.ByteLength;
                        if (length <= 0)
                        {
                            throw new NotSupportedException(
                                $"The XFlash partition '{row.PartitionName}' reports {length} bytes, so there is " +
                                "nothing to read.");
                        }

                        targets.Add(new MtkPartitionReadTarget(row.PartitionName, row.DestinationPath, length,
                            (value, stream, rowProgress, token) => value.ReadXFlashStorageAsync(partitionId, offset,
                                length, stream, rowProgress, token)));
                    }

                    return new MtkPartitionReadTable(snapshot.Table.MetadataSha256, targets);
                }
            case MtkDaProtocol.Legacy:
                {
                    var storage = session.LegacyStorage ?? throw new InvalidOperationException(
                        "The Legacy download agent has not reported storage geometry, so its partition table " +
                        "cannot be located.");
                    RequireByteAddressable(storage.Kind, "Legacy");
                    if (storage.Kind != MtkXFlashStorageKind.Emmc)
                    {
                        throw new NotSupportedException(
                            "The Legacy download agent exposes a GPT only for eMMC storage.");
                    }

                    var snapshot = await session.ReadLegacyGptAsync(LegacyUserPartition(storage.Kind), ct)
                        .ConfigureAwait(false);
                    var partitionId = snapshot.PartitionId;
                    var targets = new List<MtkPartitionReadTarget>(selected.Count);
                    foreach (var row in selected)
                    {
                        ct.ThrowIfCancellationRequested();
                        var partition = snapshot.Table.FindPartition(row.PartitionName);
                        var offset = partition.ByteOffset;
                        var length = partition.ByteLength;
                        if (length <= 0)
                        {
                            throw new NotSupportedException(
                                $"The Legacy partition '{row.PartitionName}' reports {length} bytes, so there is " +
                                "nothing to read.");
                        }

                        targets.Add(new MtkPartitionReadTarget(row.PartitionName, row.DestinationPath, length,
                            (value, stream, rowProgress, token) => value.ReadLegacyStorageAsync(partitionId, offset,
                                length, stream, progress: rowProgress, cancellationToken: token)));
                    }

                    return new MtkPartitionReadTable(snapshot.Table.MetadataSha256, targets);
                }
            case MtkDaProtocol.Xml:
                {
                    var storage = session.XmlStorage ?? throw new InvalidOperationException(
                        "The XML download agent has not reported storage geometry, so its partition table " +
                        "cannot be located.");
                    var regionName = storage.UserDataRegionName;
                    var snapshot = await session.ReadXmlGptAsync(regionName, cancellationToken: ct)
                        .ConfigureAwait(false);
                    var targets = new List<MtkPartitionReadTarget>(selected.Count);
                    foreach (var row in selected)
                    {
                        ct.ThrowIfCancellationRequested();
                        var partition = snapshot.Table.FindPartition(row.PartitionName);
                        var offset = partition.ByteOffset;
                        var length = partition.ByteLength;
                        if (length <= 0)
                        {
                            throw new NotSupportedException(
                                $"The XML partition '{row.PartitionName}' reports {length} bytes, so there is " +
                                "nothing to read.");
                        }

                        targets.Add(new MtkPartitionReadTarget(row.PartitionName, row.DestinationPath, length,
                            (value, stream, rowProgress, token) => value.ReadXmlStorageAsync(regionName, offset, length,
                                stream, progress: rowProgress, cancellationToken: token)));
                    }

                    return new MtkPartitionReadTable(snapshot.Table.MetadataSha256, targets);
                }
            default:
                throw new ArgumentOutOfRangeException(nameof(family),
                    "The partition readback supports the XFlash, XML and Legacy download agent families.");
        }
    }

    /// <summary>Names the storage family the session discovered, or <see langword="null"/> before any discovery.
    /// <para>命名会话已发现的存储家族；尚未发现任何存储时为 <see langword="null"/>。</para></summary>
    /// <param name="session">The session to inspect. <para>待检查的会话。</para></param>
    /// <returns>The stable English family token. <para>稳定的英文家族标记。</para></returns>
    private static string? DescribeStorageFamily(MtkSession session)
    {
        if (session.XFlashStorage is { } xflash)
        {
            return StorageFamilyText(xflash.Kind);
        }

        if (session.LegacyStorage is { } legacy)
        {
            return StorageFamilyText(legacy.Kind);
        }

        return session.XmlStorage is { } xml
            ? xml.Kind == MtkXmlStorageKind.Emmc ? "eMMC" : "UFS"
            : null;
    }

    /// <summary>Maps one observed block-storage family to its stable English token.
    /// <para>把某个已观测的块存储家族映射为其稳定的英文标记。</para></summary>
    /// <param name="kind">The storage family reported by the agent. <para>代理上报的存储家族。</para></param>
    /// <returns>The token used in reports. <para>报告中使用的标记。</para></returns>
    private static string StorageFamilyText(MtkXFlashStorageKind kind) => kind switch
    {
        MtkXFlashStorageKind.Emmc => "eMMC",
        MtkXFlashStorageKind.Ufs => "UFS",
        MtkXFlashStorageKind.Nor => "NOR",
        MtkXFlashStorageKind.Nand => "NAND",
        _ => "unknown"
    };

    /// <summary>One resolved readback row: its name, destination, byte count and the family's range read.
    /// <para>一条已解析的回读行：名称、目标、字节数以及该家族的范围读取。</para></summary>
    /// <param name="PartitionName">The exact partition name used in progress and results.
    /// <para>进度与结果中使用的精确分区名。</para></param>
    /// <param name="DestinationPath">The full path the row is published as.
    /// <para>该行发布到的完整路径。</para></param>
    /// <param name="Length">The positive byte count read from the table.
    /// <para>从分区表读取到的正数字节数。</para></param>
    /// <param name="Read">The family's range read into the supplied stream.
    /// <para>该家族写入传入流的范围读取。</para></param>
    private sealed record MtkPartitionReadTarget(string PartitionName, string DestinationPath, long Length,
        Func<MtkSession, Stream, IProgress<long>, CancellationToken, Task> Read);

    /// <summary>One table observation plus the rows it resolved.
    /// <para>一次分区表观测及其解析出的行。</para></summary>
    /// <param name="MetadataSha256">The metadata digest of the observed table.
    /// <para>所观测分区表的元数据摘要。</para></param>
    /// <param name="Targets">The resolved rows in request order.
    /// <para>按请求顺序排列的已解析行。</para></param>
    private sealed record MtkPartitionReadTable(string MetadataSha256, IReadOnlyList<MtkPartitionReadTarget> Targets);

    /// <summary>Maps one row's cumulative bytes onto the batch-wide overall percentage.
    /// <para>把某一行的累计字节映射为整批的总体百分比。</para></summary>
    /// <param name="progress">The caller's progress sink, or <see langword="null"/>.
    /// <para>调用方的进度接收器，可为 <see langword="null"/>。</para></param>
    /// <param name="family">The family named in the message. <para>消息中使用的家族。</para></param>
    /// <param name="target">The row being read. <para>正在读取的行。</para></param>
    /// <param name="completedBytes">Bytes published by the preceding rows. <para>前面各行已发布的字节数。</para></param>
    /// <param name="totalBytes">Bytes this batch will publish in total. <para>本批将要发布的总字节数。</para></param>
    private sealed class PartitionRowProgress(IProgress<MtkMaintenanceProgress>? progress, MtkDaProtocol family,
        MtkPartitionReadTarget target, long completedBytes, long totalBytes) : IProgress<long>
    {
        /// <summary>Reports the row's cumulative bytes as one synchronous overall update.
        /// <para>把该行的累计字节作为一次同步的总体更新上报。</para></summary>
        /// <param name="value">The row's cumulative bytes. <para>该行的累计字节数。</para></param>
        public void Report(long value) => progress?.Report(new MtkMaintenanceProgress(target.PartitionName,
            Percent(completedBytes + value, totalBytes),
            $"Read {value} of {target.Length} bytes of the {family} partition '{target.PartitionName}'..."));
    }
}