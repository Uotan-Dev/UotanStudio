using System.Buffers.Binary;
using UotanStudio.Comm.Protocols.Edl;
using UotanStudio.Comm.Protocols.Edl.Programmer;
using UotanStudio.Core.IO;
using UotanStudio.Firmware.Formats.Gpt;
using UotanStudio.Firmware.Formats.Sparse;
using UotanStudio.Firmware.Formats.Sparse.IO;
using UotanStudio.Firmware.Formats.Sparse.Models;

namespace UotanStudio.Comm.Devices.Operations;

/// <summary>
/// One progress entry an EDL maintenance operation reports: the partition it belongs to, the completion percent and
/// the status text. <para>EDL 维护操作上报的一条进度：所属分区、完成百分比与状态文本。</para>
/// </summary>
/// <param name="Partition">Partition the entry describes, or <see langword="null"/> for a phase-level entry.
/// <para>该条进度描述的分区；阶段级条目为 <see langword="null"/>。</para></param>
/// <param name="Percent">Completion percent from 0 through 100. <para>0 到 100 的完成百分比。</para></param>
/// <param name="Status">Status text of the phase that just started or finished.
/// <para>刚开始或刚结束的阶段的状态文本。</para></param>
public sealed record EdlMaintenanceProgress(string? Partition, int Percent, string Status);

/// <summary>
/// The outcome of one EDL maintenance operation: whether it succeeded and the summary the caller shows.
/// <para>一次 EDL 维护操作的结果：是否成功以及调用方展示的摘要。</para>
/// </summary>
/// <param name="Success">Whether the operation completed as requested.
/// <para>操作是否按请求完成。</para></param>
/// <param name="Summary">Result summary describing what actually happened.
/// <para>描述实际结果的摘要。</para></param>
public sealed record EdlMaintenanceOutcome(bool Success, string Summary);

/// <summary>
/// The on-target SHA-256 answer for one partition: its name, range, owning LUN and the digest the target reported.
/// <para>目标侧对某个分区的 SHA-256 应答：名称、范围、所属 LUN 与目标上报的摘要。</para>
/// </summary>
/// <param name="Partition">The partition that was hashed. <para>被摘要的分区名。</para></param>
/// <param name="StartSector">The partition start sector. <para>分区起始扇区。</para></param>
/// <param name="SectorCount">The sector count covered by the digest. <para>参与摘要的扇区数。</para></param>
/// <param name="Lun">The owning physical partition number. <para>所在物理分区号。</para></param>
/// <param name="Sha256Hex">The hex digest reported by the target; <see langword="null"/> when the target reported
/// none. <para>目标上报的十六进制摘要；目标未上报时为 <see langword="null"/>。</para></param>
public sealed record EdlPartitionDigestResult(string Partition, long StartSector, long SectorCount, int Lun,
    string? Sha256Hex);

/// <summary>
/// Forwards maintenance progress to a callback on the reporting thread, so a caller can bridge the entries into its
/// own progress type without the asynchronous dispatch <see cref="Progress{T}"/> performs.
/// <para>在触发上报的线程上把维护进度转发给回调，使调用方可以把条目桥接到自己的进度类型，而不经过
/// <see cref="Progress{T}"/> 的异步派发。</para>
/// </summary>
public sealed class EdlMaintenanceProgressRelay : IProgress<EdlMaintenanceProgress>
{
    private readonly Action<EdlMaintenanceProgress> _report;

    /// <summary>Initializes the relay over the callback that receives every entry.
    /// <para>用接收每条进度的回调初始化中继。</para>
    /// </summary>
    /// <param name="report">Callback invoked synchronously for every reported entry.
    /// <para>每条进度都会同步调用的回调。</para></param>
    /// <exception cref="ArgumentNullException"><paramref name="report"/> is <see langword="null"/>.
    /// <para><paramref name="report"/> 为 <see langword="null"/>。</para></exception>
    public EdlMaintenanceProgressRelay(Action<EdlMaintenanceProgress> report)
    {
        ArgumentNullException.ThrowIfNull(report);
        _report = report;
    }

    /// <summary>Forwards one entry to the callback on the calling thread. <para>在调用线程上把一条进度转发给回调。</para></summary>
    /// <param name="value">The entry to forward. <para>要转发的条目。</para></param>
    /// <exception cref="ArgumentNullException"><paramref name="value"/> is <see langword="null"/>.
    /// <para><paramref name="value"/> 为 <see langword="null"/>。</para></exception>
    public void Report(EdlMaintenanceProgress value)
    {
        ArgumentNullException.ThrowIfNull(value);
        _report(value);
    }
}

/// <summary>
/// The GPT partition-entry array dimensions one LUN's table is read with, for a target whose primary header reports a
/// damaged entry-array location, entry count or entry size.
/// <para>读取某个 LUN 分区表时采用的分区条目数组维度，用于主头部上报了损坏条目数组位置、条目数量或条目大小的目标。</para>
/// </summary>
/// <param name="EntryArrayLba">The primary partition-entry array LBA to read instead of the location the header reports,
/// or <see langword="null"/> to use the header's own value.
/// <para>用于替代头部自报位置的主分区条目数组 LBA；为 <see langword="null"/> 时采用头部自身的值。</para></param>
/// <param name="EntryCount">The partition-entry count to read, or <see langword="null"/> to use the header's value.
/// <para>要读取的分区条目数量；为 <see langword="null"/> 时采用头部自身的值。</para></param>
/// <param name="EntrySize">The partition-entry size in bytes, or <see langword="null"/> to use the header's value.
/// <para>分区条目大小（字节）；为 <see langword="null"/> 时采用头部自身的值。</para></param>
public sealed record EdlPartitionEntryOverrides(ulong? EntryArrayLba, uint? EntryCount, uint? EntrySize);

/// <summary>
/// One LUN an enumeration could not read, together with the reason it was skipped.
/// <para>枚举读不出的一个 LUN，以及跳过它的原因。</para>
/// </summary>
/// <param name="Lun">The skipped physical partition number. <para>被跳过的物理分区号。</para></param>
/// <param name="Kind">The classified failure the single LUN read raised.
/// <para>该 LUN 读取抛出并经分类的失败种类。</para></param>
/// <param name="Reason">The stable English reason text the read produced.
/// <para>该次读取产出的稳定英文原因文本。</para></param>
public sealed record EdlScanSkippedLun(int Lun, EdlFailureKind Kind, string Reason);

/// <summary>
/// The outcome of one LUN enumeration: the tables that were read, the LUNs that were skipped and whether the scan
/// stopped before the last LUN number because the link was lost.
/// <para>一次 LUN 枚举的结果：读出的表、被跳过的 LUN，以及扫描是否因链路丢失而在最后一个编号之前停止。</para>
/// </summary>
/// <param name="Snapshots">One validated table per readable LUN, in ascending LUN order.
/// <para>每个可读 LUN 一份已校验表，按 LUN 升序排列。</para></param>
/// <param name="Skipped">The LUNs that could not be read, in scan order.
/// <para>读取失败的 LUN，按扫描顺序排列。</para></param>
/// <param name="Stopped">Whether the scan ended early, so the result describes only the LUNs already read.
/// <para>扫描是否提前结束，因此本结果只描述已读出的 LUN。</para></param>
public sealed record EdlLunScanResult(IReadOnlyList<FirehoseGptSnapshot> Snapshots,
    IReadOnlyList<EdlScanSkippedLun> Skipped, bool Stopped)
{
    /// <summary>Gets whether no LUN reported a readable table. <para>获取是否没有任何 LUN 上报可读的表。</para></summary>
    /// <value><see langword="true"/> when <see cref="Snapshots"/> is empty.
    /// <para><see cref="Snapshots"/> 为空时为 <see langword="true"/>。</para></value>
    public bool IsEmpty => Snapshots.Count == 0;
}

/// <summary>
/// The outcome of one partition program: the addressed range, the transfer path and the acknowledged and verified
/// byte counts. <para>一次分区写入的结果：被寻址的范围、传输路径，以及已确认与已校验的字节数。</para>
/// </summary>
/// <param name="Partition">The programmed partition name. <para>被写入的分区名。</para></param>
/// <param name="Lun">The physical partition number (LUN) that received the write.
/// <para>接收本次写入的物理分区号（LUN）。</para></param>
/// <param name="StartSector">The first sector of the GPT range the write was validated against.
/// <para>本次写入所校验 GPT 范围的首个扇区。</para></param>
/// <param name="SectorCount">The sector count of that GPT range; the source must fit inside it.
/// <para>该 GPT 范围的扇区数；源镜像必须落在其中。</para></param>
/// <param name="Sparse">Whether the source was written through the Android sparse path.
/// <para>源镜像是否经 Android sparse 路径写入。</para></param>
/// <param name="AcknowledgedBytes">The bytes the target acknowledged: the source length for a raw write, or the
/// expanded sparse payload bytes accepted across the data ranges for a sparse write.
/// <para>目标确认的字节数：原始写入为源长度，sparse 写入为各数据范围上被接受的展开后 sparse 载荷字节数。</para></param>
/// <param name="VerifiedBytes">The bytes read back and matched; zero when verification was not requested or was not
/// possible. <para>回读并比对一致的字节数；未请求校验或无法校验时为零。</para></param>
/// <param name="VerificationSkippedReason">The stable English reason verification could not run, or
/// <see langword="null"/> when it ran or was not requested.
/// <para>无法执行校验的稳定英文原因；已执行校验或未请求校验时为 <see langword="null"/>。</para></param>
public sealed record EdlPartitionProgramResult(string Partition, int Lun, long StartSector, long SectorCount,
    bool Sparse, long AcknowledgedBytes, long VerifiedBytes, string? VerificationSkippedReason);

/// <summary>
/// One manifest-declared erase range: a start-sector expression, a sector count and the LUN it addresses.
/// <para>一个清单声明的擦除范围：起始扇区表达式、扇区数与所寻址的 LUN。</para>
/// </summary>
/// <param name="Label">The partition label the range belongs to, or empty when the manifest declares none.
/// <para>该范围所属的分区标签；清单未声明时为空白。</para></param>
/// <param name="StartSector">The start sector: a decimal or <c>0x</c> literal, or a <c>NUM_DISK_SECTORS-</c> relative
/// expression the target evaluates. <para>起始扇区：十进制或 <c>0x</c> 字面量，或由目标求值的
/// <c>NUM_DISK_SECTORS-</c> 相对表达式。</para></param>
/// <param name="SectorCount">The sector count to erase; must be positive.
/// <para>要擦除的扇区数；必须为正。</para></param>
/// <param name="PhysicalPartitionNumber">The physical partition number (LUN) the range lives on.
/// <para>该范围所在的物理分区号（LUN）。</para></param>
public sealed record EdlEraseRange(string Label, string StartSector, long SectorCount, int PhysicalPartitionNumber);

/// <summary>
/// The outcome of one whole-LUN read-back: the published path, the transferred byte count and the byte-exact SHA-256
/// of the region. <para>一次整区回读的结果：落盘路径、读取字节数与区域的逐字节 SHA-256。</para>
/// </summary>
/// <param name="Lun">The physical partition number (LUN) that was read.
/// <para>被读取的物理分区号（LUN）。</para></param>
/// <param name="SectorCount">The sector count read, equal to the geometry-reported capacity.
/// <para>读取的扇区数，等于几何信息上报的容量。</para></param>
/// <param name="BytesTransferred">The exact bytes published to disk. <para>落盘的精确字节数。</para></param>
/// <param name="Sha256Hex">The lowercase hexadecimal SHA-256 of the region bytes.
/// <para>区域字节的十六进制小写 SHA-256。</para></param>
/// <param name="DestinationPath">The final published destination path. <para>最终落盘路径。</para></param>
public sealed record EdlLunReadResult(int Lun, long SectorCount, long BytesTransferred, string Sha256Hex,
    string DestinationPath);

/// <summary>
/// A read-only EDL information snapshot that merges what Sahara reported during bring-up with what the configured
/// Firehose instance reported afterwards.
/// <para>一份只读 EDL 信息快照，把 Sahara 在启动期上报的内容与已配置 Firehose 实例随后上报的内容合并在一起。</para>
/// </summary>
/// <param name="ProtocolState">The verified wire protocol of the session.
/// <para>会话已经校验过的通信协议。</para></param>
/// <param name="Backend">The download backend the session exposes. <para>会话暴露的下载后端。</para></param>
/// <param name="LinkStage">The Sahara-to-Firehose stage the session is believed to occupy.
/// <para>会话被认定所处的 Sahara 到 Firehose 阶段。</para></param>
/// <param name="MaxPacketLength">The Sahara-negotiated maximum packet length in bytes.
/// <para>Sahara 协商得到的最大包长度（字节）。</para></param>
/// <param name="SaharaHandshake">The passively captured Sahara HELLO facts, or <see langword="null"/> when no HELLO was
/// observed. <para>被动捕获的 Sahara HELLO 信息；未观测到 HELLO 时为 <see langword="null"/>。</para></param>
/// <param name="SaharaIdentity">The Sahara command-mode identity, or <see langword="null"/> when the session never
/// queried it. <para>Sahara 命令模式身份；会话从未查询时为 <see langword="null"/>。</para></param>
/// <param name="Capabilities">The capability snapshot negotiated by the Firehose configure, or <see langword="null"/>
/// before a successful configure.
/// <para>Firehose configure 协商得到的能力快照；成功 configure 之前为 <see langword="null"/>。</para></param>
/// <param name="Geometry">The validated geometry reported for the queried LUN.
/// <para>被查询 LUN 上报并经校验的几何信息。</para></param>
/// <param name="StorageDetails">The descriptive storage facts the target reported, or <see langword="null"/> when it
/// reported none. <para>目标上报的描述性存储信息；目标未上报时为 <see langword="null"/>。</para></param>
/// <param name="Slot">The A/B slot the Firehose configuration addressed; zero means the commands carry no slot
/// attribute. <para>Firehose 配置所寻址的 A/B 槽位；零表示命令不携带槽位属性。</para></param>
public sealed record EdlMaintenanceInfo(EdlProtocolState ProtocolState, EdlDownloadBackend Backend,
    EdlLinkStage LinkStage, uint MaxPacketLength, SaharaHandshakeInfo? SaharaHandshake,
    SaharaDeviceIdentity? SaharaIdentity, FirehoseCapabilitySnapshot? Capabilities,
    FirehoseStorageGeometry Geometry, FirehoseStorageDetails? StorageDetails, int Slot);

/// <summary>
/// The outcome of one bootloader-control write followed by a reset.
/// <para>一次引导控制块写入并随之复位的结果。</para>
/// </summary>
/// <param name="Lun">The physical partition number (LUN) that carries <c>misc</c>.
/// <para>承载 <c>misc</c> 的物理分区号（LUN）。</para></param>
/// <param name="StartSector">The first sector of the written control block.
/// <para>已写入控制块的首个扇区。</para></param>
/// <param name="SectorCount">The sector count the control block covered.
/// <para>该控制块覆盖的扇区数。</para></param>
/// <param name="ResetAcknowledged">Whether the target acknowledged the following reset; the boot that follows is never
/// claimed. <para>目标是否确认了随后的复位；绝不声称随后的启动已完成。</para></param>
/// <param name="PowerStatus">The power evidence the protocol observed for the reset.
/// <para>协议为本次复位观测到的电源证据。</para></param>
public sealed record EdlBootloaderControlResult(int Lun, long StartSector, long SectorCount, bool ResetAcknowledged,
    FirehosePowerStatus PowerStatus);

/// <summary>
/// One read-back request: either a partition resolved by name against the device's own GPT, or a manifest-declared
/// sector range on one LUN.
/// <para>一条回读请求：要么按名称在设备自身 GPT 上解析，要么读取某个 LUN 上清单声明的扇区范围。</para>
/// </summary>
/// <param name="Partition">The exact, case-sensitive GPT partition name.
/// <para>精确、区分大小写的 GPT 分区名。</para></param>
/// <param name="FileName">The output file name inside the destination directory, or <see langword="null"/> to derive one
/// from <paramref name="Partition"/>. Only a plain file name is accepted.
/// <para>目标目录内的输出文件名；为 <see langword="null"/> 时按 <paramref name="Partition"/> 推导。只接受纯文件名。</para></param>
/// <param name="StartSector">The manifest start-sector expression, or <see langword="null"/> to use the partition's own
/// GPT range. <para>清单声明的起始扇区表达式；为 <see langword="null"/> 时使用分区自身的 GPT 范围。</para></param>
/// <param name="SectorCount">The manifest sector count; ignored unless <paramref name="StartSector"/> is given.
/// <para>清单声明的扇区数；仅在给出 <paramref name="StartSector"/> 时生效。</para></param>
/// <param name="PhysicalPartitionNumber">The LUN the manifest range addresses; ignored unless
/// <paramref name="StartSector"/> is given.
/// <para>清单范围所寻址的 LUN；仅在给出 <paramref name="StartSector"/> 时生效。</para></param>
/// <param name="SectorSizeInBytes">The manifest sector size, or zero to accept the device-reported size.
/// <para>清单声明的扇区大小；为零时接受设备上报的大小。</para></param>
public sealed record EdlReadbackRequest(string Partition, string? FileName, string? StartSector, long SectorCount,
    int PhysicalPartitionNumber, long SectorSizeInBytes);

/// <summary>
/// The destination and resolution policy one read-back run applies to every request.
/// <para>一次回读对每条请求采用的落盘目录与解析策略。</para>
/// </summary>
/// <param name="DestinationDirectory">The existing directory that receives one image per request.
/// <para>接收每条请求对应镜像的已存在目录。</para></param>
/// <param name="Lun">The LUN searched first when a request names a partition instead of an address, or
/// <see langword="null"/> to search every readable LUN in scan order.
/// <para>请求只给分区名、未给地址时优先搜索的 LUN；为 <see langword="null"/> 时按扫描顺序搜索每个可读 LUN。</para></param>
/// <param name="EntryOverrides">Optional entry-array dimensions applied to <see cref="Lun"/>, or to every LUN when
/// <see cref="Lun"/> is <see langword="null"/>; <see langword="null"/> reads every table with the dimensions its own
/// header declares.
/// <para>可选的条目数组维度，作用于 <see cref="Lun"/>；<see cref="Lun"/> 为 <see langword="null"/> 时作用于每个 LUN。
/// 为 <see langword="null"/> 时每张表都按其自身头部声明的维度读取。</para></param>
public sealed record EdlReadbackOptions(string DestinationDirectory, int? Lun,
    EdlPartitionEntryOverrides? EntryOverrides);

/// <summary>
/// One published read-back image together with the geometry a rawprogram manifest needs.
/// <para>一份已落盘的回读镜像，以及 rawprogram 清单所需的几何信息。</para>
/// </summary>
/// <param name="Partition">The exact GPT partition name the image was read from.
/// <para>该镜像读取自的精确 GPT 分区名。</para></param>
/// <param name="FileName">The published file name without a path. <para>已落盘的文件名（不含路径）。</para></param>
/// <param name="StartSector">The absolute first sector that was read.
/// <para>被读取的绝对首个扇区。</para></param>
/// <param name="SectorCount">The sector count that was read. <para>被读取的扇区数。</para></param>
/// <param name="Lun">The physical partition number (LUN) the range lives on.
/// <para>该范围所在的物理分区号（LUN）。</para></param>
/// <param name="NumDiskSectors">The total sector count of that LUN, used to express disk-relative addresses.
/// <para>该 LUN 的总扇区数，用于表达磁盘相对地址。</para></param>
/// <param name="BytesTransferred">The exact bytes published for this entry.
/// <para>本条条目落盘的精确字节数。</para></param>
/// <param name="Sha256Hex">The lowercase hexadecimal SHA-256 of the published bytes.
/// <para>已落盘字节的十六进制小写 SHA-256。</para></param>
public sealed record EdlReadbackEntry(string Partition, string FileName, long StartSector, long SectorCount, int Lun,
    long NumDiskSectors, long BytesTransferred, string Sha256Hex);

/// <summary>
/// EDL maintenance work orchestrated inside Comm: the host names the partition, profile or storage verb it wants and
/// Comm owns the programmer upload, the device-GPT resolution, the Firehose verbs and the progress it reports, so no
/// session or lease decision crosses the boundary.
/// <para>在 Comm 内部编排的 EDL 维护工作：宿主只点名要处理的分区、配置文件或存储动词，programmer 上传、设备 GPT
/// 解析、Firehose 动词与进度上报都由 Comm 持有，因此没有会话或租约决策跨过边界。</para>
/// </summary>
public static class EdlMaintenanceOperations
{
    /// <summary>The highest LUN number a name resolution probes; LUNs above it are never addressed.
    /// <para>按名解析探测的最高 LUN 编号；高于它的 LUN 绝不会被寻址。</para></summary>
    private const int MaxScannedLun = 7;

    /// <summary>The partition that carries the bootloader control block.
    /// <para>承载引导控制块的分区。</para></summary>
    private const string BootloaderControlPartition = "misc";

    /// <summary>The chunk count a sparse metadata walk accepts; it matches the ceiling the program path applies.
    /// <para>sparse 元数据遍历接受的块数量上限；与写入路径采用的上限一致。</para></summary>
    private const int MaximumSparseChunks = 65536;

    /// <summary>
    /// Erases the named partition using the range the device's own GPT reports, scanning LUNs zero through seven when
    /// no LUN is given. <para>按设备自身 GPT 上报的范围擦除具名分区；未指定 LUN 时扫描 0 至 7 号 LUN。</para>
    /// </summary>
    /// <param name="session">The session the caller's lease opened. <para>调用方租约打开的会话。</para></param>
    /// <param name="partition">The partition name to erase. <para>要擦除的分区名。</para></param>
    /// <param name="programmerPath">Optional programmer image or manifest; a missing path starts without an upload.
    /// <para>可选的 programmer 镜像或清单；路径不存在时不带上传启动。</para></param>
    /// <param name="initialization">Optional session startup requirements. <para>可选的会话启动要求。</para></param>
    /// <param name="lun">The explicit LUN; <see langword="null"/> scans by name.
    /// <para>显式 LUN；为 <see langword="null"/> 时按名扫描。</para></param>
    /// <param name="progress">Optional progress sink. <para>可选的进度接收器。</para></param>
    /// <param name="cancellationToken">Cancels the initialization, the resolution and the erase.
    /// <para>取消初始化、解析与擦除。</para></param>
    /// <returns>The erase outcome; a rejected erase reports failure instead of throwing.
    /// <para>擦除结果；被拒绝的擦除以失败上报而不抛出。</para></returns>
    /// <exception cref="ArgumentNullException"><paramref name="session"/> is <see langword="null"/>.
    /// <para><paramref name="session"/> 为 <see langword="null"/>。</para></exception>
    /// <exception cref="InvalidOperationException">The session exposes no Firehose protocol, or no readable GPT carries
    /// the partition name. <para>会话未提供 Firehose 协议，或没有可读 GPT 上报该分区名。</para></exception>
    /// <exception cref="KeyNotFoundException">The partition is absent from every readable GPT.
    /// <para>所有可读 GPT 中都没有该分区。</para></exception>
    public static async Task<EdlMaintenanceOutcome> ErasePartitionAsync(EdlSession session, string partition,
        string? programmerPath, EdlInitializationOptions? initialization, int? lun,
        IProgress<EdlMaintenanceProgress>? progress, CancellationToken cancellationToken)
    {
        ArgumentNullException.ThrowIfNull(session);
        await EnsureInitializedAsync(session, programmerPath, initialization, cancellationToken).ConfigureAwait(false);
        var firehose = RequireFirehose(session);
        var (snapshot, entry) = await ResolvePartitionSnapshotAsync(firehose, partition, lun, cancellationToken)
            .ConfigureAwait(false);
        var start = checked((long)entry.FirstLba);
        var sectors = checked((long)(entry.LastLba - entry.FirstLba + 1UL));
        progress?.Report(new EdlMaintenanceProgress(partition, 30,
            $"Erasing {sectors} sectors of {partition}... 正在擦除 {partition} 的 {sectors} 个扇区..."));
        var response = await session.ErasePartitionAsync(start, sectors,
            snapshot.Geometry.PhysicalPartitionNumber, cancellationToken).ConfigureAwait(false);
        if (!response.IsAck)
        {
            return new EdlMaintenanceOutcome(false,
                $"EDL erase of '{partition}' was rejected: {DescribeFailure(response)} 擦除被设备拒绝。");
        }

        progress?.Report(new EdlMaintenanceProgress(partition, 100, "Erase complete. 分区擦除完成。"));
        return new EdlMaintenanceOutcome(true,
            $"Erased partition '{partition}' ({sectors} sectors from LBA {start}) via Firehose erase. " +
            "已通过 Firehose 擦除该分区。");
    }

    /// <summary>
    /// Resolves the partitions named exactly <c>userdata</c> and <c>metadata</c> against the device's own GPT and
    /// erases each one whole; absent partitions are skipped and listed in the summary.
    /// <para>按设备自身 GPT 精确解析名为 <c>userdata</c> 与 <c>metadata</c> 的分区并整区擦除；缺失的分区被跳过并在
    /// 摘要中列出。</para>
    /// </summary>
    /// <param name="session">The session the caller's lease opened. <para>调用方租约打开的会话。</para></param>
    /// <param name="programmerPath">Optional programmer image or manifest; a missing path starts without an upload.
    /// <para>可选的 programmer 镜像或清单；路径不存在时不带上传启动。</para></param>
    /// <param name="initialization">Optional session startup requirements. <para>可选的会话启动要求。</para></param>
    /// <param name="progress">Optional progress sink. <para>可选的进度接收器。</para></param>
    /// <param name="cancellationToken">Cancels the initialization, the resolution and every erase.
    /// <para>取消初始化、解析与每次擦除。</para></param>
    /// <returns>The erase outcome whose summary lists the erased and the skipped partitions.
    /// <para>擦除结果，摘要列出已擦除与被跳过的分区。</para></returns>
    /// <exception cref="ArgumentNullException"><paramref name="session"/> is <see langword="null"/>.
    /// <para><paramref name="session"/> 为 <see langword="null"/>。</para></exception>
    /// <exception cref="InvalidOperationException">The session exposes no Firehose protocol.
    /// <para>会话未提供 Firehose 协议。</para></exception>
    public static async Task<EdlMaintenanceOutcome> FactoryResetAsync(EdlSession session, string? programmerPath,
        EdlInitializationOptions? initialization, IProgress<EdlMaintenanceProgress>? progress,
        CancellationToken cancellationToken)
    {
        ArgumentNullException.ThrowIfNull(session);
        await EnsureInitializedAsync(session, programmerPath, initialization, cancellationToken).ConfigureAwait(false);
        var firehose = RequireFirehose(session);
        var erased = new List<string>();
        var skipped = new List<string>();
        foreach (var partition in new[] { "userdata", "metadata" })
        {
            cancellationToken.ThrowIfCancellationRequested();
            FirehoseGptSnapshot snapshot;
            GptPartition entry;
            try
            {
                (snapshot, entry) = await ResolvePartitionSnapshotAsync(firehose, partition, null, cancellationToken)
                    .ConfigureAwait(false);
            }
            catch (KeyNotFoundException)
            {
                skipped.Add(partition);
                continue;
            }

            var start = checked((long)entry.FirstLba);
            var sectors = checked((long)(entry.LastLba - entry.FirstLba + 1UL));
            progress?.Report(new EdlMaintenanceProgress(partition, 30,
                $"Erasing {sectors} sectors of {partition}... 正在擦除 {partition} 的 {sectors} 个扇区..."));
            var response = await session.ErasePartitionAsync(start, sectors,
                snapshot.Geometry.PhysicalPartitionNumber, cancellationToken).ConfigureAwait(false);
            if (!response.IsAck)
            {
                return new EdlMaintenanceOutcome(false,
                    (erased.Count > 0
                        ? $"EDL factory reset erased '{string.Join("', '", erased)}' and then failed on "
                        : "EDL factory reset failed on ") +
                    $"'{partition}': {DescribeFailure(response)}. " +
                    "擦除该分区时被设备拒绝，工厂重置未完成。");
            }

            erased.Add(partition);
            progress?.Report(new EdlMaintenanceProgress(partition, 100, "Erase complete. 分区擦除完成。"));
        }

        if (erased.Count == 0)
        {
            return new EdlMaintenanceOutcome(false,
                "No partition named 'userdata' or 'metadata' exists in any readable GPT, so the " +
                "factory reset erased nothing. 可读 GPT 中不存在名为 'userdata' 或 'metadata' 的分区，未擦除任何内容。");
        }

        progress?.Report(new EdlMaintenanceProgress("factory-reset", 100, "Factory reset complete. 工厂重置完成。"));
        return new EdlMaintenanceOutcome(true,
            $"Erased '{string.Join("', '", erased)}' via Firehose erase" +
            (skipped.Count > 0
                ? $"; skipped absent '{string.Join("', '", skipped)}'. 已擦除所选分区；缺失的分区被跳过。"
                : ". 已完成工厂重置擦除。"));
    }

    /// <summary>
    /// Re-programs the primary and backup metadata extents of the device's own current GPT to repair a damaged backup
    /// table without touching partition payloads or accepting an external table.
    /// <para>把设备自身当前 GPT 的主、备元数据范围重新写回，用于修复被破坏的备份表；不触碰分区数据，也不接受外部
    /// 提供的表。</para>
    /// </summary>
    /// <param name="session">The session the caller's lease opened. <para>调用方租约打开的会话。</para></param>
    /// <param name="confirmed">Whether the partition-table rewrite was explicitly confirmed.
    /// <para>重写分区表已获显式确认时为 <see langword="true"/>。</para></param>
    /// <param name="programmerPath">Optional programmer image or manifest; a missing path starts without an upload.
    /// <para>可选的 programmer 镜像或清单；路径不存在时不带上传启动。</para></param>
    /// <param name="initialization">Optional session startup requirements. <para>可选的会话启动要求。</para></param>
    /// <param name="physicalPartition">The physical partition (LUN) whose table is repaired; zero when none is
    /// selected. <para>要修复的物理分区号（LUN）；未选择时按 0。</para></param>
    /// <param name="progress">Optional progress sink. <para>可选的进度接收器。</para></param>
    /// <param name="cancellationToken">Cancels the initialization, the read and the programming.
    /// <para>取消初始化、读取与写入。</para></param>
    /// <returns>The program outcome. <para>写入结果。</para></returns>
    /// <exception cref="ArgumentNullException"><paramref name="session"/> is <see langword="null"/>.
    /// <para><paramref name="session"/> 为 <see langword="null"/>。</para></exception>
    /// <exception cref="ArgumentOutOfRangeException">The selected LUN is negative.
    /// <para>所选 LUN 为负数。</para></exception>
    /// <exception cref="InvalidOperationException">The write was not confirmed, the session exposes no Firehose
    /// protocol, or the target rejected an extent. <para>未确认写入、会话未提供 Firehose 协议，或目标拒绝了某个范围。</para></exception>
    /// <exception cref="InvalidDataException">The table read back after programming differs from the written one.
    /// <para>写入后读回的分区表与被写入的表不一致。</para></exception>
    public static async Task<EdlMaintenanceOutcome> RepairGptAsync(EdlSession session, bool confirmed,
        string? programmerPath, EdlInitializationOptions? initialization, int physicalPartition,
        IProgress<EdlMaintenanceProgress>? progress, CancellationToken cancellationToken)
    {
        ArgumentNullException.ThrowIfNull(session);
        if (!confirmed)
        {
            throw new InvalidOperationException(
                "Rewriting the GPT requires explicit confirmation.");
        }

        await EnsureInitializedAsync(session, programmerPath, initialization, cancellationToken).ConfigureAwait(false);
        var firehose = RequireFirehose(session);
        return await RepairGptCoreAsync(firehose, progress, physicalPartition, cancellationToken)
            .ConfigureAwait(false);
    }

    /// <summary>
    /// Reports the UFS configuration that would be sent without touching the device: it reads the storage geometry
    /// once and never frames a <c>&lt;ufs&gt;</c> command.
    /// <para>报告将要发送的 UFS 配置而不接触设备：只读取一次存储几何，绝不成帧任何 <c>&lt;ufs&gt;</c> 命令。</para>
    /// </summary>
    /// <param name="session">The session the caller's lease opened. <para>调用方租约打开的会话。</para></param>
    /// <param name="profile">The validated descriptor set to preview. <para>要预览的已校验描述符集合。</para></param>
    /// <param name="programmerPath">Optional programmer image or manifest; a missing path starts without an upload.
    /// <para>可选的 programmer 镜像或清单；路径不存在时不带上传启动。</para></param>
    /// <param name="initialization">Optional session startup requirements. <para>可选的会话启动要求。</para></param>
    /// <param name="progress">Optional progress sink. <para>可选的进度接收器。</para></param>
    /// <param name="cancellationToken">Cancels the initialization and the geometry read.
    /// <para>取消初始化与几何读取。</para></param>
    /// <returns>A result describing what would be sent. <para>描述将要发送内容的结果。</para></returns>
    /// <exception cref="ArgumentNullException"><paramref name="session"/> is <see langword="null"/>.
    /// <para><paramref name="session"/> 为 <see langword="null"/>。</para></exception>
    /// <exception cref="InvalidOperationException">The session exposes no Firehose protocol, or the device did not
    /// report UFS storage. <para>会话未提供 Firehose 协议，或设备未上报 UFS 存储。</para></exception>
    /// <exception cref="InvalidDataException">A declared capacity disagrees with the reported block width.
    /// <para>声明容量与设备上报的块宽度不符。</para></exception>
    public static async Task<EdlMaintenanceOutcome> PreviewUfsProvisioningAsync(EdlSession session,
        UfsProvisionProfile profile, string? programmerPath, EdlInitializationOptions? initialization,
        IProgress<EdlMaintenanceProgress>? progress, CancellationToken cancellationToken)
    {
        ArgumentNullException.ThrowIfNull(session);
        await EnsureInitializedAsync(session, programmerPath, initialization, cancellationToken).ConfigureAwait(false);
        return await PreviewUfsCoreAsync(RequireUfsFirehose(session), profile, progress, cancellationToken)
            .ConfigureAwait(false);
    }

    /// <summary>
    /// Writes the descriptor slots; an unconfirmed call is refused before any byte is issued.
    /// <para>写入描述符槽位；未确认时在发出任何字节之前拒绝。</para>
    /// </summary>
    /// <param name="session">The session the caller's lease opened. <para>调用方租约打开的会话。</para></param>
    /// <param name="profile">The validated descriptor set to send. <para>要发送的已校验描述符集合。</para></param>
    /// <param name="confirmed">Whether the write was explicitly confirmed.
    /// <para>写入是否已显式确认。</para></param>
    /// <param name="programmerPath">Optional programmer image or manifest; a missing path starts without an upload.
    /// <para>可选的 programmer 镜像或清单；路径不存在时不带上传启动。</para></param>
    /// <param name="initialization">Optional session startup requirements. <para>可选的会话启动要求。</para></param>
    /// <param name="progress">Optional progress sink. <para>可选的进度接收器。</para></param>
    /// <param name="cancellationToken">Cancels the initialization, the validation and the write.
    /// <para>取消初始化、校验与写入。</para></param>
    /// <returns>The provisioning outcome. <para>写入结果。</para></returns>
    /// <exception cref="ArgumentNullException"><paramref name="session"/> is <see langword="null"/>.
    /// <para><paramref name="session"/> 为 <see langword="null"/>。</para></exception>
    /// <exception cref="InvalidOperationException">The write was not confirmed, the session exposes no Firehose
    /// protocol, or the device did not report UFS storage.
    /// <para>未确认写入、会话未提供 Firehose 协议，或设备未上报 UFS 存储。</para></exception>
    /// <exception cref="InvalidDataException">A declared capacity disagrees with the reported block width.
    /// <para>声明容量与设备上报的块宽度不符。</para></exception>
    public static async Task<EdlMaintenanceOutcome> ProvisionUfsAsync(EdlSession session, UfsProvisionProfile profile,
        bool confirmed, string? programmerPath, EdlInitializationOptions? initialization,
        IProgress<EdlMaintenanceProgress>? progress, CancellationToken cancellationToken)
    {
        ArgumentNullException.ThrowIfNull(session);
        await EnsureInitializedAsync(session, programmerPath, initialization, cancellationToken).ConfigureAwait(false);
        return await ProvisionUfsCoreAsync(RequireUfsFirehose(session), profile, confirmed, progress,
            cancellationToken).ConfigureAwait(false);
    }

    /// <summary>
    /// Discards the pending UFS configuration on the target; an unconfirmed call is refused before any byte is issued.
    /// <para>丢弃目标上待生效的 UFS 配置；未确认时在发出任何字节之前拒绝。</para>
    /// </summary>
    /// <param name="session">The session the caller's lease opened. <para>调用方租约打开的会话。</para></param>
    /// <param name="confirmed">Whether the reset was explicitly confirmed.
    /// <para>复位是否已显式确认。</para></param>
    /// <param name="programmerPath">Optional programmer image or manifest; a missing path starts without an upload.
    /// <para>可选的 programmer 镜像或清单；路径不存在时不带上传启动。</para></param>
    /// <param name="initialization">Optional session startup requirements. <para>可选的会话启动要求。</para></param>
    /// <param name="progress">Optional progress sink. <para>可选的进度接收器。</para></param>
    /// <param name="cancellationToken">Cancels the initialization and the reset.
    /// <para>取消初始化与复位。</para></param>
    /// <returns>The reset outcome. <para>复位结果。</para></returns>
    /// <exception cref="ArgumentNullException"><paramref name="session"/> is <see langword="null"/>.
    /// <para><paramref name="session"/> 为 <see langword="null"/>。</para></exception>
    /// <exception cref="InvalidOperationException">The call was not confirmed, the session exposes no Firehose protocol,
    /// or the device did not report UFS storage.
    /// <para>未确认、会话未提供 Firehose 协议，或设备未上报 UFS 存储。</para></exception>
    public static async Task<EdlMaintenanceOutcome> ResetUfsProvisioningAsync(EdlSession session, bool confirmed,
        string? programmerPath, EdlInitializationOptions? initialization,
        IProgress<EdlMaintenanceProgress>? progress, CancellationToken cancellationToken)
    {
        ArgumentNullException.ThrowIfNull(session);
        await EnsureInitializedAsync(session, programmerPath, initialization, cancellationToken).ConfigureAwait(false);
        return await ResetUfsCoreAsync(RequireUfsFirehose(session), confirmed, progress, cancellationToken)
            .ConfigureAwait(false);
    }

    /// <summary>
    /// Sets the target bootable storage drive to the given number, accepting values from 0 through 255. A target NAK
    /// becomes a failure outcome instead of an exception.
    /// <para>把目标的可引导存储驱动器设为指定编号，接受 0 到 255。目标返回 NAK 时转为失败结果而不是异常。</para>
    /// </summary>
    /// <param name="session">The session the caller's lease opened. <para>调用方租约打开的会话。</para></param>
    /// <param name="value">The bootable storage drive number, UFS→1 and eMMC→0.
    /// <para>可引导存储驱动器编号，UFS→1、eMMC→0。</para></param>
    /// <param name="programmerPath">Optional programmer image or manifest; ignored when
    /// <paramref name="programmerImages"/> is supplied.
    /// <para>可选的 programmer 镜像或清单；提供了 <paramref name="programmerImages"/> 时忽略。</para></param>
    /// <param name="initialization">Optional session startup requirements. <para>可选的会话启动要求。</para></param>
    /// <param name="programmerImages">Optional pre-built programmer image set; it takes precedence over
    /// <paramref name="programmerPath"/>.
    /// <para>可选的预构建 programmer 镜像集合；优先于 <paramref name="programmerPath"/>。</para></param>
    /// <param name="cancellationToken">Cancels the initialization and the command.
    /// <para>取消初始化与命令。</para></param>
    /// <returns>The set outcome. <para>设置结果。</para></returns>
    /// <exception cref="ArgumentNullException"><paramref name="session"/> is <see langword="null"/>.
    /// <para><paramref name="session"/> 为 <see langword="null"/>。</para></exception>
    /// <exception cref="InvalidOperationException">The session exposes no Firehose protocol.
    /// <para>会话未提供 Firehose 协议。</para></exception>
    public static async Task<EdlMaintenanceOutcome> SetBootableStorageDriveAsync(EdlSession session, int value,
        string? programmerPath, EdlInitializationOptions? initialization, EdlProgrammerImageSet? programmerImages,
        CancellationToken cancellationToken)
    {
        ArgumentNullException.ThrowIfNull(session);
        if (programmerImages is not null)
        {
            await EnsureInitializedFromImagesAsync(session, programmerImages, initialization, cancellationToken)
                .ConfigureAwait(false);
        }
        else
        {
            await EnsureInitializedAsync(session, programmerPath, initialization, cancellationToken).ConfigureAwait(false);
        }

        return await SetBootableStorageDriveCoreAsync(RequireFirehose(session), value, cancellationToken)
            .ConfigureAwait(false);
    }

    /// <summary>
    /// Asks the target to compute a SHA-256 over the full range of the named partition in its own GPT without reading
    /// the partition data back. The name is matched exactly, and an omitted LUN scans across LUNs.
    /// <para>请求目标对自身 GPT 中具名分区的完整范围计算 SHA-256，无需把分区数据读回。分区名精确匹配，未给 LUN 时
    /// 跨 LUN 扫描定位。</para>
    /// </summary>
    /// <param name="session">The session the caller's lease opened. <para>调用方租约打开的会话。</para></param>
    /// <param name="partition">The partition name to digest. <para>要摘要的分区名。</para></param>
    /// <param name="lun">The explicit LUN; <see langword="null"/> scans by name.
    /// <para>显式 LUN；为 <see langword="null"/> 时按名扫描。</para></param>
    /// <param name="programmerPath">Optional programmer image or manifest; ignored when
    /// <paramref name="programmerImages"/> is supplied.
    /// <para>可选的 programmer 镜像或清单；提供了 <paramref name="programmerImages"/> 时忽略。</para></param>
    /// <param name="initialization">Optional session startup requirements. <para>可选的会话启动要求。</para></param>
    /// <param name="programmerImages">Optional pre-built programmer image set; it takes precedence over
    /// <paramref name="programmerPath"/>.
    /// <para>可选的预构建 programmer 镜像集合；优先于 <paramref name="programmerPath"/>。</para></param>
    /// <param name="cancellationToken">Cancels the initialization, the resolution and the digest query.
    /// <para>取消初始化、解析与摘要查询。</para></param>
    /// <returns>The digest answer. <para>摘要应答。</para></returns>
    /// <exception cref="ArgumentNullException"><paramref name="session"/> is <see langword="null"/>.
    /// <para><paramref name="session"/> 为 <see langword="null"/>。</para></exception>
    /// <exception cref="InvalidOperationException">The session exposes no Firehose protocol, or no readable GPT carries
    /// the partition name. <para>会话未提供 Firehose 协议，或没有可读 GPT 上报该分区名。</para></exception>
    /// <exception cref="KeyNotFoundException">The partition is absent from every readable GPT.
    /// <para>所有可读 GPT 中都没有该分区。</para></exception>
    public static async Task<EdlPartitionDigestResult> GetPartitionSha256Async(EdlSession session, string partition,
        int? lun, string? programmerPath, EdlInitializationOptions? initialization,
        EdlProgrammerImageSet? programmerImages, CancellationToken cancellationToken)
    {
        ArgumentNullException.ThrowIfNull(session);
        if (programmerImages is not null)
        {
            await EnsureInitializedFromImagesAsync(session, programmerImages, initialization, cancellationToken)
                .ConfigureAwait(false);
        }
        else
        {
            await EnsureInitializedAsync(session, programmerPath, initialization, cancellationToken).ConfigureAwait(false);
        }

        return await GetPartitionSha256CoreAsync(RequireFirehose(session), partition, lun, cancellationToken)
            .ConfigureAwait(false);
    }

    /// <summary>
    /// Ensures the session is configured with the programmer at the supplied path, or without an upload when the path
    /// is absent. <para>用所给路径上的 programmer 确保会话已配置；路径不存在时不带上传启动。</para>
    /// </summary>
    /// <param name="session">The session to start. <para>要启动的会话。</para></param>
    /// <param name="programmerPath">Path of one programmer image or a multi-image manifest, or
    /// <see langword="null"/> to start without an upload.
    /// <para>单个 programmer 镜像或多镜像清单的路径；为 <see langword="null"/> 时不带上传启动。</para></param>
    /// <param name="initialization">Optional session startup requirements. <para>可选的会话启动要求。</para></param>
    /// <param name="cancellationToken">Cancels the open, the parse and the handshake.
    /// <para>取消打开、解析与握手。</para></param>
    /// <returns>A task completing when the session is configured or was already configured.
    /// <para>会话已配置或本就已配置时完成的任务。</para></returns>
    private static Task EnsureInitializedAsync(EdlSession session, string? programmerPath,
        EdlInitializationOptions? initialization, CancellationToken cancellationToken)
        => string.IsNullOrWhiteSpace(programmerPath) || !File.Exists(programmerPath)
            ? session.EnsureInitializedAsync(null, initialization, cancellationToken)
            : SaharaProgrammerManifest.IsManifestPath(programmerPath)
                ? EnsureInitializedFromImagesAsync(session, EdlProgrammerImageSet.Open(programmerPath),
                    initialization, cancellationToken)
                : EnsureInitializedFromFileAsync(session, programmerPath, initialization, cancellationToken);

    /// <summary>
    /// Ensures the session is configured from one programmer image file, closing the file once the handshake
    /// completed. <para>用单个 programmer 镜像文件确保会话已配置，握手完成后关闭文件。</para>
    /// </summary>
    /// <param name="session">The session to start. <para>要启动的会话。</para></param>
    /// <param name="programmerPath">Path of the programmer image to upload.
    /// <para>要上传的 programmer 镜像路径。</para></param>
    /// <param name="initialization">Optional session startup requirements. <para>可选的会话启动要求。</para></param>
    /// <param name="cancellationToken">Cancels the open and the handshake. <para>取消打开与握手。</para></param>
    /// <returns>A task completing when the session is configured or was already configured.
    /// <para>会话已配置或本就已配置时完成的任务。</para></returns>
    private static async Task EnsureInitializedFromFileAsync(EdlSession session, string programmerPath,
        EdlInitializationOptions? initialization, CancellationToken cancellationToken)
    {
        using var programmer = File.OpenRead(programmerPath);
        await session.EnsureInitializedAsync(programmer, initialization, cancellationToken).ConfigureAwait(false);
    }

    /// <summary>
    /// Ensures the session is configured from the supplied pre-built programmer image set, or without an upload when
    /// the set is absent. <para>用所给预构建的 programmer 镜像集合确保会话已配置；集合为空时不带上传启动。</para>
    /// </summary>
    /// <param name="session">The session to start. <para>要启动的会话。</para></param>
    /// <param name="programmerImages">The validated image set to upload, or <see langword="null"/> to start without an
    /// upload. <para>要上传的已校验镜像集合；为 <see langword="null"/> 时不带上传启动。</para></param>
    /// <param name="initialization">Optional session startup requirements. <para>可选的会话启动要求。</para></param>
    /// <param name="cancellationToken">Cancels the handshake. <para>取消握手。</para></param>
    /// <returns>A task completing when the session is configured or was already configured.
    /// <para>会话已配置或本就已配置时完成的任务。</para></returns>
    private static Task EnsureInitializedFromImagesAsync(EdlSession session,
        EdlProgrammerImageSet? programmerImages, EdlInitializationOptions? initialization,
        CancellationToken cancellationToken)
        => programmerImages is null
            ? session.EnsureInitializedAsync(null, initialization, cancellationToken)
            : session.EnsureInitializedFromImageSetAsync(programmerImages, initialization, cancellationToken);

    /// <summary>Requires the Firehose protocol instance the session must already expose.
    /// <para>要求会话必须已提供的 Firehose 协议实例。</para></summary>
    /// <param name="session">The configured session. <para>已配置的会话。</para></param>
    /// <returns>The protocol instance. <para>协议实例。</para></returns>
    /// <exception cref="InvalidOperationException">The session exposes no Firehose protocol.
    /// <para>会话未提供 Firehose 协议。</para></exception>
    private static FirehoseProtocol RequireFirehose(EdlSession session) => session.Firehose
        ?? throw new InvalidOperationException("EDL session has no Firehose protocol instance.");

    /// <summary>Requires the Firehose protocol instance for the UFS verbs, which report the missing instance in both
    /// languages. <para>要求 UFS 动词所需的 Firehose 协议实例；缺失时按中英双语上报。</para></summary>
    /// <param name="session">The configured session. <para>已配置的会话。</para></param>
    /// <returns>The protocol instance. <para>协议实例。</para></returns>
    /// <exception cref="InvalidOperationException">The session exposes no Firehose protocol.
    /// <para>会话未提供 Firehose 协议。</para></exception>
    private static FirehoseProtocol RequireUfsFirehose(EdlSession session) => session.Firehose
        ?? throw new InvalidOperationException(
            "EDL session has no Firehose protocol instance. EDL");

    /// <summary>
    /// Resolves the GPT snapshot holding the named partition: an explicit LUN reads only that LUN, while an omitted LUN
    /// scans LUNs zero through seven and returns the first table containing the name.
    /// <para>解析具名分区所在的 GPT 快照：显式给出 LUN 时只读该 LUN；为空时扫描 0 至 7 号 LUN 并返回首个包含该名称
    /// 的表。</para>
    /// </summary>
    /// <param name="firehose">The configured Firehose protocol. <para>已配置的 Firehose 协议实例。</para></param>
    /// <param name="partition">The partition name to locate (exact match).
    /// <para>要定位的分区名（精确匹配）。</para></param>
    /// <param name="lun">The explicit LUN; <see langword="null"/> scans by name.
    /// <para>显式 LUN；为 <see langword="null"/> 时按名扫描。</para></param>
    /// <param name="cancellationToken">Cancels the per-LUN reads. <para>取消逐 LUN 读取。</para></param>
    /// <returns>The owning snapshot and its partition entry. <para>所在快照与对应分区项。</para></returns>
    /// <exception cref="InvalidOperationException">No LUN produced a readable GPT. <para>没有任何 LUN 能读出 GPT。</para></exception>
    /// <exception cref="KeyNotFoundException">No readable GPT carries the partition name.
    /// <para>所有可读 GPT 中都没有该分区名。</para></exception>
    public static async Task<(FirehoseGptSnapshot Snapshot, GptPartition Entry)> ResolvePartitionSnapshotAsync(
        FirehoseProtocol firehose, string partition, int? lun, CancellationToken cancellationToken)
    {
        ArgumentNullException.ThrowIfNull(firehose);
        if (lun is { } explicitLun)
        {
            var snapshot = await firehose.ReadGptAsync(explicitLun, cancellationToken).ConfigureAwait(false);
            return (snapshot, snapshot.Table.FindPartition(partition));
        }

        Exception? firstFailure = null;
        var readableLunSeen = false;
        for (var candidate = 0; candidate <= MaxScannedLun; candidate++)
        {
            cancellationToken.ThrowIfCancellationRequested();
            FirehoseGptSnapshot scanned;
            try
            {
                scanned = await firehose.ReadGptAsync(candidate, cancellationToken).ConfigureAwait(false);
            }
            catch (Exception failure) when (failure is not OperationCanceledException
                and not ObjectDisposedException)
            {
                firstFailure ??= failure;
                continue;
            }

            readableLunSeen = true;
            if (scanned.Table.Partitions.Any(entry => string.Equals(entry.Name, partition, StringComparison.Ordinal)))
            {
                return (scanned, scanned.Table.FindPartition(partition));
            }
        }

        if (!readableLunSeen)
        {
            throw new InvalidOperationException(
                $"No LUN 0..{MaxScannedLun} reported a readable GPT. LUN 0..{MaxScannedLun}",
                firstFailure);
        }

        throw new KeyNotFoundException(
            $"No readable GPT on LUN 0..{MaxScannedLun} carries a partition named '{partition}'. " +
            $"LUN 0..{MaxScannedLun}");
    }

    /// <summary>
    /// Re-programs the GPT extents of one physical partition and verifies the read-back fingerprint.
    /// <para>重新写回某个物理分区的 GPT 范围并校验回读指纹。</para>
    /// </summary>
    /// <param name="firehose">The configured Firehose protocol. <para>已配置的 Firehose 协议实例。</para></param>
    /// <param name="progress">Optional progress sink. <para>可选的进度接收器。</para></param>
    /// <param name="physicalPartition">The physical partition (LUN) whose table is repaired.
    /// <para>要修复的物理分区号（LUN）。</para></param>
    /// <param name="cancellationToken">Cancels the reads and the programming.
    /// <para>取消读取与写入。</para></param>
    /// <returns>The program outcome. <para>写入结果。</para></returns>
    /// <exception cref="ArgumentNullException"><paramref name="firehose"/> is <see langword="null"/>.
    /// <para><paramref name="firehose"/> 为 <see langword="null"/>。</para></exception>
    /// <exception cref="ArgumentOutOfRangeException">The physical partition number is negative.
    /// <para>物理分区号为负。</para></exception>
    /// <exception cref="InvalidOperationException">The target rejected an extent.
    /// <para>目标拒绝了某个范围。</para></exception>
    /// <exception cref="InvalidDataException">The table read back after programming differs from the written one.
    /// <para>写入后读回的分区表与被写入的表不一致。</para></exception>
    private static async Task<EdlMaintenanceOutcome> RepairGptCoreAsync(FirehoseProtocol firehose,
        IProgress<EdlMaintenanceProgress>? progress, int physicalPartition, CancellationToken cancellationToken)
    {
        ArgumentNullException.ThrowIfNull(firehose);
        ArgumentOutOfRangeException.ThrowIfNegative(physicalPartition);
        var snapshot = await firehose.ReadGptAsync(physicalPartition, cancellationToken: cancellationToken)
            .ConfigureAwait(false);
        var requests = PlanGptWrite(snapshot.Table, snapshot.Geometry.SectorSize,
            snapshot.Geometry.SectorCount, snapshot.Geometry.PhysicalPartitionNumber);
        var programmed = 0L;
        foreach (var request in requests)
        {
            cancellationToken.ThrowIfCancellationRequested();
            using var data = new MemoryStream(request.Bytes, writable: false);
            var response = await firehose.ProgramAsync(data, request.StartSector, request.SectorCount,
                request.FileName, request.Lun, cancellationToken).ConfigureAwait(false);
            if (response.IsNak)
            {
                throw new InvalidOperationException(
                    $"Firehose rejected the GPT extent starting at LBA {request.StartSector}: " +
                    $"{DescribeFailure(response)}. Firehose");
            }

            programmed = checked(programmed + request.Bytes.Length);
            progress?.Report(new EdlMaintenanceProgress("gpt", 50,
                $"Programmed {request.Bytes.Length} bytes at LBA {request.StartSector}. 已在 LBA {request.StartSector} 写入 {request.Bytes.Length} 字节。"));
        }

        var reread = await firehose.ReadGptAsync(physicalPartition, cancellationToken: cancellationToken)
            .ConfigureAwait(false);
        if (!string.Equals(reread.Table.MetadataSha256, snapshot.Table.MetadataSha256, StringComparison.Ordinal))
        {
            throw new InvalidDataException(
                "The partition table read back after programming does not match the table that was written.");
        }

        progress?.Report(new EdlMaintenanceProgress("gpt", 100, "Partition table repaired. 分区表已修复。"));
        return new EdlMaintenanceOutcome(true,
            $"{requests.Count} GPT extents programmed on LUN {snapshot.Geometry.PhysicalPartitionNumber} " +
            $"({programmed} bytes, readback fingerprint matched). 已按设备自身分区表写回 {requests.Count} 个 GPT 范围并回读校验一致。");
    }

    /// <summary>
    /// Turns one GPT table into LUN-exact program requests, rejecting a table that disagrees with the device-reported
    /// geometry before any command is issued.
    /// <para>把一张 GPT 表转成按 LUN 精确落位的写请求，并在发出任何命令前拒绝与设备上报几何不符的表。</para>
    /// </summary>
    /// <param name="table">The partition table to write. <para>要写出的分区表。</para></param>
    /// <param name="sectorSize">The device-reported sector size. <para>设备上报的扇区大小。</para></param>
    /// <param name="sectorCount">The device-reported sector count. <para>设备上报的扇区数。</para></param>
    /// <param name="lun">The target physical partition number. <para>目标物理分区号。</para></param>
    /// <returns>The program requests, in order. <para>按序执行的写请求。</para></returns>
    /// <exception cref="ArgumentNullException"><paramref name="table"/> is <see langword="null"/>.
    /// <para><paramref name="table"/> 为 <see langword="null"/>。</para></exception>
    /// <exception cref="ArgumentOutOfRangeException">The sector size or sector count is not positive.
    /// <para>扇区大小或扇区数非正。</para></exception>
    /// <exception cref="InvalidDataException">The table claims more sectors than this LUN holds, or its block size
    /// differs from the reported sector size.
    /// <para>表声称的容量超出该 LUN，或块大小与上报扇区大小不一致。</para></exception>
    private static IReadOnlyList<EdlGptProgramRequest> PlanGptWrite(GptTable table, long sectorSize,
        long sectorCount, int lun)
    {
        ArgumentNullException.ThrowIfNull(table);
        ArgumentOutOfRangeException.ThrowIfNegativeOrZero(sectorSize);
        ArgumentOutOfRangeException.ThrowIfNegativeOrZero(sectorCount);
        if (table.BlockSize != sectorSize)
        {
            throw new InvalidDataException(
                $"The table was read with {table.BlockSize}-byte blocks while the device reports {sectorSize}-byte sectors.");
        }

        if ((long)table.BlockCount > sectorCount)
        {
            throw new InvalidDataException(
                $"The table claims {table.BlockCount} blocks but this LUN only holds {sectorCount} sectors.");
        }

        return
        [
            .. GptDeviceImage.BuildExtents(table).Select(extent => new EdlGptProgramRequest(
                checked((long)extent.StartLba),
                checked((long)extent.SectorCount),
                lun,
                $"gpt-{extent.StartLba}.img",
                extent.Bytes))
        ];
    }

    /// <summary>Renders a rejected Firehose response as diagnostic text, preferring the classified description.
    /// <para>把被拒绝的 Firehose 响应渲染成诊断文本，优先使用分类描述。</para></summary>
    /// <param name="response">The parsed response. <para>已解析的响应。</para></param>
    /// <returns>The classified description with its kind and evidence, the raw value, or a placeholder.
    /// <para>分类描述连同其类别与观测取值；未分类时为原始值，无文本时为占位文本。</para></returns>
    private static string DescribeFailure(FirehoseResponse response) =>
        response.Error is { } error
            ? $"{error.Description} ({error})"
            : response.RawValue ?? "no response value reported";

    /// <summary>
    /// Preview core: reads the device geometry, validates the capacities and reports the LUN table that would be sent,
    /// framing no <c>&lt;ufs&gt;</c> command at all.
    /// <para>预览核心：读取设备几何、校验容量并报告将要发送的 LUN 表，全程不成帧任何 <c>&lt;ufs&gt;</c> 命令。</para>
    /// </summary>
    /// <param name="firehose">The configured Firehose protocol. <para>已配置的 Firehose 协议实例。</para></param>
    /// <param name="profile">The validated descriptor set. <para>已经校验过的描述符集合。</para></param>
    /// <param name="progress">Optional progress sink. <para>可选的进度接收器。</para></param>
    /// <param name="cancellationToken">Cancels the geometry read. <para>取消几何读取。</para></param>
    /// <returns>A result describing what would be sent. <para>描述将要发送内容的结果。</para></returns>
    /// <exception cref="ArgumentNullException"><paramref name="firehose"/> or <paramref name="profile"/> is
    /// <see langword="null"/>. <para><paramref name="firehose"/> 或 <paramref name="profile"/> 为
    /// <see langword="null"/>。</para></exception>
    /// <exception cref="InvalidOperationException">The device did not report UFS storage.
    /// <para>设备未上报 UFS 存储。</para></exception>
    /// <exception cref="InvalidDataException">A declared capacity disagrees with the reported block width.
    /// <para>声明容量与设备上报的块宽度不符。</para></exception>
    private static async Task<EdlMaintenanceOutcome> PreviewUfsCoreAsync(FirehoseProtocol firehose,
        UfsProvisionProfile profile, IProgress<EdlMaintenanceProgress>? progress, CancellationToken cancellationToken)
    {
        ArgumentNullException.ThrowIfNull(firehose);
        ArgumentNullException.ThrowIfNull(profile);
        cancellationToken.ThrowIfCancellationRequested();
        RequireUfsStorage(firehose);
        var geometry = await firehose.GetStorageGeometryAsync(0, cancellationToken).ConfigureAwait(false);
        profile.ValidateAgainstGeometry(geometry);
        var plan = DescribePlan(profile, geometry, firehose.Configuration.Slot);
        progress?.Report(new EdlMaintenanceProgress(null, 100,
            $"UFS provisioning preview: {plan} 以上为将要发送的配置，本次预览未向设备发送任何 provisioning 命令。"));
        return new EdlMaintenanceOutcome(true,
            $"Previewed {profile.Bodies.Count} UFS LUN descriptor(s) ({profile.TotalSizeInKb} KB total) " +
            $"without sending a provisioning command. " +
            $"已预览 {profile.Bodies.Count} 个 UFS LUN 描述符（合计 {profile.TotalSizeInKb} KB），未发送任何配置命令。 {plan}");
    }

    /// <summary>
    /// Write core: frames and sends the descriptors only after confirmation, the device-reported storage technology
    /// and the capacity alignment have all passed.
    /// <para>写入核心：确认、设备存储类型、容量对齐三者都通过后，才把描述符交给协议成帧并发送。</para>
    /// </summary>
    /// <param name="firehose">The configured Firehose protocol. <para>已配置的 Firehose 协议实例。</para></param>
    /// <param name="profile">The validated descriptor set. <para>已经校验过的描述符集合。</para></param>
    /// <param name="confirmed">Whether writing the descriptor slots was explicitly confirmed.
    /// <para>写入描述符槽位是否已显式确认。</para></param>
    /// <param name="progress">Optional progress sink. <para>可选的进度接收器。</para></param>
    /// <param name="cancellationToken">Cancels the validation and the write.
    /// <para>取消校验与写入。</para></param>
    /// <returns>The provisioning outcome. <para>写入结果。</para></returns>
    /// <exception cref="ArgumentNullException"><paramref name="firehose"/> or <paramref name="profile"/> is
    /// <see langword="null"/>. <para><paramref name="firehose"/> 或 <paramref name="profile"/> 为
    /// <see langword="null"/>。</para></exception>
    /// <exception cref="InvalidOperationException">The write was not confirmed, or the device did not report UFS
    /// storage. <para>未确认写入，或设备未上报 UFS 存储。</para></exception>
    /// <exception cref="InvalidDataException">A declared capacity disagrees with the reported block width.
    /// <para>声明容量与设备上报的块宽度不符。</para></exception>
    private static async Task<EdlMaintenanceOutcome> ProvisionUfsCoreAsync(FirehoseProtocol firehose,
        UfsProvisionProfile profile, bool confirmed, IProgress<EdlMaintenanceProgress>? progress,
        CancellationToken cancellationToken)
    {
        ArgumentNullException.ThrowIfNull(firehose);
        ArgumentNullException.ThrowIfNull(profile);
        if (!confirmed)
        {
            throw new InvalidOperationException(
                "UFS provisioning rewrites device descriptor slots and requires explicit confirmation. " +
                "");
        }

        cancellationToken.ThrowIfCancellationRequested();
        RequireUfsStorage(firehose);
        var geometry = await firehose.GetStorageGeometryAsync(0, cancellationToken).ConfigureAwait(false);
        profile.ValidateAgainstGeometry(geometry);
        var slot = firehose.Configuration.Slot;
        var commands = profile.FrameCommands(slot).Count;
        progress?.Report(new EdlMaintenanceProgress(null, 10,
            $"Sending {commands} UFS provisioning command(s). 正在发送 {commands} 条 UFS 配置命令。"));
        await firehose.ProvisionUfsAsync(profile.Common, profile.Bodies, profile.Epilogue, profile.Commit,
            cancellationToken).ConfigureAwait(false);
        var plan = DescribePlan(profile, geometry, slot);
        progress?.Report(new EdlMaintenanceProgress(null, 100,
            $"UFS provisioning finished: {plan} UFS 配置命令已发送完成。"));
        return new EdlMaintenanceOutcome(true,
            $"{commands} UFS provisioning command(s) sent on slot {slot} " +
            $"({profile.Bodies.Count} LUN descriptor(s), {profile.TotalSizeInKb} KB total, " +
            $"commit={(profile.Commit ? "persisted" : "pending")}). " +
            $"已在槽位 {slot} 发送 {commands} 条 UFS 配置命令（{profile.Bodies.Count} 个 LUN 描述符，" +
            $"合计 {profile.TotalSizeInKb} KB，{(profile.Commit ? "已提交持久化" : "待后续提交")}）。 {plan}");
    }

    /// <summary>
    /// Reset core: sends one epilogue with a zero commit value to discard a pending configuration; an unconfirmed call
    /// issues no bytes. <para>复位核心：发送一条 commit 为 0 的结语，丢弃待生效配置；未确认时不发出任何字节。</para>
    /// </summary>
    /// <param name="firehose">The configured Firehose protocol. <para>已配置的 Firehose 协议实例。</para></param>
    /// <param name="confirmed">Whether the reset was explicitly confirmed.
    /// <para>复位是否已显式确认。</para></param>
    /// <param name="progress">Optional progress sink. <para>可选的进度接收器。</para></param>
    /// <param name="cancellationToken">Cancels the reset. <para>取消复位。</para></param>
    /// <returns>The reset outcome. <para>复位结果。</para></returns>
    /// <exception cref="ArgumentNullException"><paramref name="firehose"/> is <see langword="null"/>.
    /// <para><paramref name="firehose"/> 为 <see langword="null"/>。</para></exception>
    /// <exception cref="InvalidOperationException">The call was not confirmed, or the device did not report UFS
    /// storage. <para>未确认，或设备未上报 UFS 存储。</para></exception>
    private static async Task<EdlMaintenanceOutcome> ResetUfsCoreAsync(FirehoseProtocol firehose, bool confirmed,
        IProgress<EdlMaintenanceProgress>? progress, CancellationToken cancellationToken)
    {
        ArgumentNullException.ThrowIfNull(firehose);
        if (!confirmed)
        {
            throw new InvalidOperationException(
                "Discarding a pending UFS configuration requires explicit confirmation. " +
                "");
        }

        cancellationToken.ThrowIfCancellationRequested();
        RequireUfsStorage(firehose);
        progress?.Report(new EdlMaintenanceProgress(null, 50,
            "Discarding the pending UFS configuration. 正在丢弃待生效的 UFS 配置。"));
        await firehose.UfsResetAsync(cancellationToken).ConfigureAwait(false);
        progress?.Report(new EdlMaintenanceProgress(null, 100,
            "Pending UFS configuration discarded. 已丢弃待生效的 UFS 配置。"));
        return new EdlMaintenanceOutcome(true,
            "Pending UFS provisioning configuration discarded with a commit=0 epilogue; nothing was " +
            "persisted. 已通过 commit=0 的结语丢弃待生效的 UFS provisioning 配置，未持久化任何内容。");
    }

    /// <summary>
    /// Renders the descriptor set together with the device-reported block width as one readable LUN table, shared by
    /// the preview and write summaries.
    /// <para>把描述符集合与设备上报的块宽度排成一行可读的 LUN 表，供预览与写入摘要共用。</para>
    /// </summary>
    /// <param name="profile">The descriptor set. <para>描述符集合。</para></param>
    /// <param name="geometry">The device-reported LUN 0 geometry. <para>设备上报的 LUN 0 几何。</para></param>
    /// <param name="slot">The Firehose slot. <para>Firehose 槽位。</para></param>
    /// <returns>A single-line summary. <para>单行摘要文本。</para></returns>
    /// <exception cref="ArgumentNullException"><paramref name="profile"/> or <paramref name="geometry"/> is
    /// <see langword="null"/>. <para><paramref name="profile"/> 或 <paramref name="geometry"/> 为
    /// <see langword="null"/>。</para></exception>
    private static string DescribePlan(UfsProvisionProfile profile, FirehoseStorageGeometry geometry, int slot)
    {
        ArgumentNullException.ThrowIfNull(profile);
        ArgumentNullException.ThrowIfNull(geometry);
        var table = string.Join("; ", profile.Bodies.Select(static body =>
            $"LUN {body.LUNum} = {body.SizeInKb} KB (enable {body.BLUEnable}, boot {body.BBootLUNID}, " +
            $"provisioning {body.BProvisioningType}, block size index {body.BLogicalBlockSize})"));
        return $"slot {slot}, device block width {geometry.SectorSize} bytes over {geometry.SectorCount} blocks, " +
            $"bNumberLU {profile.Common.BNumberLU}, LUNtoGrow {profile.Epilogue.LUNumToGrow}, " +
            $"commit={(profile.Commit ? "true" : "false")}, commands {profile.Bodies.Count + 2}: {table}";
    }

    /// <summary>
    /// Accepts only storage the device itself reported as UFS: the MemoryName returned in the configure acknowledgement
    /// is the evidence, not an assumed storage type.
    /// <para>只接受设备自己上报为 UFS 的存储：configure 应答里回报的 MemoryName 才是判据，猜测的存储类型不作数。</para>
    /// </summary>
    /// <param name="firehose">The configured Firehose protocol. <para>已配置的 Firehose 协议实例。</para></param>
    /// <exception cref="InvalidOperationException">The device reported a storage type that is not UFS.
    /// <para>设备上报的存储类型不是 UFS。</para></exception>
    private static void RequireUfsStorage(FirehoseProtocol firehose)
    {
        if (firehose.Configuration.StorageType != FirehoseStorageType.Ufs)
        {
            throw new InvalidOperationException(
                $"The target reported {firehose.Configuration.StorageType} storage, so UFS provisioning was " +
                "refused before any command was framed. " +
                $"");
        }
    }

    /// <summary>Sets the bootable storage drive and reports a target rejection as a failure outcome.
    /// <para>设置可引导存储驱动器，并把目标拒绝转为失败结果。</para></summary>
    /// <param name="firehose">The configured Firehose protocol. <para>已配置的 Firehose 协议实例。</para></param>
    /// <param name="value">The bootable storage drive number. <para>可引导存储驱动器编号。</para></param>
    /// <param name="cancellationToken">Cancels the command. <para>取消命令。</para></param>
    /// <returns>The set outcome. <para>设置结果。</para></returns>
    /// <exception cref="ArgumentNullException"><paramref name="firehose"/> is <see langword="null"/>.
    /// <para><paramref name="firehose"/> 为 <see langword="null"/>。</para></exception>
    private static async Task<EdlMaintenanceOutcome> SetBootableStorageDriveCoreAsync(FirehoseProtocol firehose,
        int value, CancellationToken cancellationToken)
    {
        ArgumentNullException.ThrowIfNull(firehose);
        var response = await firehose.SetBootableStorageDriveAsync(value, cancellationToken).ConfigureAwait(false);
        return new EdlMaintenanceOutcome(response.IsAck,
            $"Set bootable storage drive to {value}. 已将可引导存储驱动器设为 {value}。");
    }

    /// <summary>
    /// Resolves the named partition and asks the target for its SHA-256 digest over the full partition range.
    /// <para>解析具名分区并请求目标对该分区完整范围计算 SHA-256 摘要。</para>
    /// </summary>
    /// <param name="firehose">The configured Firehose protocol. <para>已配置的 Firehose 协议实例。</para></param>
    /// <param name="partition">The partition name to digest. <para>要摘要的分区名。</para></param>
    /// <param name="lun">The explicit LUN; <see langword="null"/> scans by name.
    /// <para>显式 LUN；为 <see langword="null"/> 时按名扫描。</para></param>
    /// <param name="cancellationToken">Cancels the resolution and the digest query.
    /// <para>取消解析与摘要查询。</para></param>
    /// <returns>The digest answer. <para>摘要应答。</para></returns>
    /// <exception cref="ArgumentNullException"><paramref name="firehose"/> is <see langword="null"/>.
    /// <para><paramref name="firehose"/> 为 <see langword="null"/>。</para></exception>
    /// <exception cref="InvalidOperationException">No LUN produced a readable GPT.
    /// <para>没有任何 LUN 能读出 GPT。</para></exception>
    /// <exception cref="KeyNotFoundException">No readable GPT carries the partition name.
    /// <para>所有可读 GPT 中都没有该分区名。</para></exception>
    private static async Task<EdlPartitionDigestResult> GetPartitionSha256CoreAsync(FirehoseProtocol firehose,
        string partition, int? lun, CancellationToken cancellationToken)
    {
        ArgumentNullException.ThrowIfNull(firehose);
        var (snapshot, entry) = await ResolvePartitionSnapshotAsync(firehose, partition, lun, cancellationToken)
            .ConfigureAwait(false);
        var start = checked((long)entry.FirstLba);
        var sectors = checked((long)(entry.LastLba - entry.FirstLba + 1UL));
        var digest = await firehose.GetSha256DigestAsync(start, sectors,
            snapshot.Geometry.PhysicalPartitionNumber, cancellationToken).ConfigureAwait(false);
        return new EdlPartitionDigestResult(partition, start, sectors,
            snapshot.Geometry.PhysicalPartitionNumber, digest is { } bytes ? Convert.ToHexStringLower(bytes) : null);
    }

    /// <summary>
    /// Reads the partition table through an explicitly supplied entry-array location, which is how a caller that
    /// knows the vendor's real array geometry resolves partitions a target's own header would misreport.
    /// <para>经显式给出的条目数组位置读取分区表：知道厂商真实数组几何的调用方借此解析目标自身头部会误报的分区。</para>
    /// </summary>
    /// <param name="session">The EDL session; it must already expose Firehose.
    /// <para>EDL 会话；必须已经暴露 Firehose。</para></param>
    /// <param name="physicalPartition">Physical partition (LUN on UFS) holding the table.
    /// <para>承载该表的物理分区（UFS 上即 LUN）。</para></param>
    /// <param name="entryLba">Entry-array location, or <see langword="null"/> to trust the header.
    /// <para>条目数组位置；为 <see langword="null"/> 时信任头部。</para></param>
    /// <param name="entryCount">Entry count at that location, or <see langword="null"/> to trust the header.
    /// <para>该位置的条目数；为 <see langword="null"/> 时信任头部。</para></param>
    /// <param name="entrySize">Entry size at that location, or <see langword="null"/> to trust the header.
    /// <para>该位置的条目大小；为 <see langword="null"/> 时信任头部。</para></param>
    /// <param name="cancellationToken">Cancels the reads. <para>取消读取。</para></param>
    /// <returns>The parsed snapshot, including its entries. <para>解析出的快照，含其条目。</para></returns>
    /// <exception cref="InvalidOperationException">The session has no Firehose protocol yet.
    /// <para>会话尚无 Firehose 协议。</para></exception>
    public static async Task<FirehoseGptSnapshot> ReadGptWithEntryOverridesAsync(EdlSession session,
        int physicalPartition, ulong? entryLba, uint? entryCount, uint? entrySize,
        CancellationToken cancellationToken = default)
    {
        ArgumentNullException.ThrowIfNull(session);
        cancellationToken.ThrowIfCancellationRequested();
        if (session.Firehose is not { } firehose)
        {
            throw new InvalidOperationException("The EDL session has no Firehose protocol to read the GPT through.");
        }

        return await firehose.ReadGptWithPartitionEntryOverridesAsync(physicalPartition, entryLba, entryCount,
            entrySize, cancellationToken).ConfigureAwait(false);
    }

    /// <summary>
    /// Reboots the endpoint to the requested target: a configured Firehose session sends one power request, a Sahara
    /// target that asks for a plain reset is reset through the boot ROM, and every other combination reports that the
    /// request is not available instead of guessing. <para>把端点重启到请求的目标：已配置的 Firehose 会话发出一条 power
    /// 请求，要求普通复位的 Sahara 目标经引导 ROM 复位，其他组合一律报告请求不可用而不是猜测。</para>
    /// </summary>
    /// <param name="session">The EDL session the caller's lease opened. <para>调用方租约打开的 EDL 会话。</para></param>
    /// <param name="option">The reboot target to reach. <para>要抵达的重启目标。</para></param>
    /// <param name="cancellationToken">Cancels the probe, the configure and the request.
    /// <para>取消探测、配置与请求。</para></param>
    /// <returns><see langword="true"/> when the device accepted the request.
    /// <para>设备接受该请求时为 <see langword="true"/>。</para></returns>
    /// <exception cref="ArgumentNullException"><paramref name="session"/> is <see langword="null"/>.
    /// <para><paramref name="session"/> 为 <see langword="null"/>。</para></exception>
    public static async Task<bool> RebootTargetAsync(EdlSession session, RebootOption option,
        CancellationToken cancellationToken = default)
    {
        ArgumentNullException.ThrowIfNull(session);
        var state = await session.ProbeProtocolAsync(cancellationToken).ConfigureAwait(false);
        if (state == EdlProtocolState.Firehose && session.Firehose is { } firehose)
        {
            if (!session.IsConfigured)
            {
                try
                {
                    await session.InitializeAsync(null, cancellationToken).ConfigureAwait(false);
                }
                catch (Exception) when (session.VendorAuthenticationRequired)
                {
                    return false;
                }
            }

            var response = await firehose.PowerAsync(option, cancellationToken).ConfigureAwait(false);
            return response.IsAck;
        }

        if (state == EdlProtocolState.Streaming || option != RebootOption.Reset)
        {
            return false;
        }

        await session.ResetSaharaTargetAsync(cancellationToken).ConfigureAwait(false);
        return true;
    }

    /// <summary>
    /// Initializes the session up to Firehose and returns without issuing any other device command, so a caller can
    /// prepare the link once and then hand single maintenance commands to Comm.
    /// <para>把会话初始化到 Firehose 后立即返回，不发出其他设备命令，使调用方可以一次性准备链路，随后把单条维护命令
    /// 交给 Comm。</para>
    /// </summary>
    /// <remarks>
    /// An already configured session is left untouched, and a supplied image set takes precedence over
    /// <paramref name="programmerPath"/> so an in-memory mapping is uploaded instead of a file.
    /// <para>已配置的会话保持不动；提供镜像集合时优先于 <paramref name="programmerPath"/>，即上传内存映射而不是文件。</para>
    /// </remarks>
    /// <param name="session">The session the caller's lease opened. <para>调用方租约打开的会话。</para></param>
    /// <param name="programmerPath">Optional programmer image or manifest; a missing path starts without an upload.
    /// <para>可选的 programmer 镜像或清单；路径不存在时不带上传启动。</para></param>
    /// <param name="initialization">Optional session startup requirements. <para>可选的会话启动要求。</para></param>
    /// <param name="programmerImages">Optional pre-built programmer image set; it takes precedence over
    /// <paramref name="programmerPath"/>.
    /// <para>可选的预构建 programmer 镜像集合；优先于 <paramref name="programmerPath"/>。</para></param>
    /// <param name="cancellationToken">Cancels the file open, the handshake and the configure.
    /// <para>取消文件打开、握手与配置。</para></param>
    /// <returns>A task completing once the session reached Firehose or was already configured.
    /// <para>会话抵达 Firehose 或本就已配置时完成的任务。</para></returns>
    /// <exception cref="ArgumentNullException"><paramref name="session"/> is <see langword="null"/>.
    /// <para><paramref name="session"/> 为 <see langword="null"/>。</para></exception>
    public static Task InitializeSessionAsync(EdlSession session, string? programmerPath,
        EdlInitializationOptions? initialization, EdlProgrammerImageSet? programmerImages,
        CancellationToken cancellationToken)
    {
        ArgumentNullException.ThrowIfNull(session);
        return programmerImages is not null
            ? EnsureInitializedFromImagesAsync(session, programmerImages, initialization, cancellationToken)
            : EnsureInitializedAsync(session, programmerPath, initialization, cancellationToken);
    }

    /// <summary>
    /// Enumerates the GPT of every LUN number zero through seven, recording each LUN it could not read together with
    /// the reason it was skipped, and reports whether the link was lost so the scan ended early.
    /// <para>枚举 0 至 7 号每个 LUN 的 GPT，把读不出的 LUN 连同跳过原因记录下来，并报告链路是否丢失而使扫描提前
    /// 结束。</para>
    /// </summary>
    /// <remarks>
    /// The overrides describe exactly one LUN, so a damaged entry array on that region does not change how the other
    /// regions are read; an omitted LUN applies them to every region instead. A target that keeps answering is always
    /// scanned to the last LUN number, because its tables may live on more than one region.
    /// <para>覆盖值只描述一个 LUN，因此该区域上损坏的条目数组不会改变其他区域的读取方式；未给 LUN 时则作用于每个区域。
    /// 仍在应答的目标总会被扫描到最后一个 LUN 编号，因为它的表可能分布在多个区域上。</para>
    /// </remarks>
    /// <param name="session">The session the caller's lease opened. <para>调用方租约打开的会话。</para></param>
    /// <param name="entryOverrides">Optional entry-array dimensions applied to <paramref name="lun"/>, or
    /// <see langword="null"/> to read every table with the dimensions its own header declares.
    /// <para>可选的条目数组维度，作用于 <paramref name="lun"/>；为 <see langword="null"/> 时每张表都按其自身头部声明的
    /// 维度读取。</para></param>
    /// <param name="lun">The LUN the overrides describe, or <see langword="null"/> to apply them to every LUN.
    /// <para>覆盖值所描述的 LUN；为 <see langword="null"/> 时作用于每个 LUN。</para></param>
    /// <param name="cancellationToken">Cancels the per-LUN reads. <para>取消逐 LUN 读取。</para></param>
    /// <returns>One validated table per readable LUN plus the skipped LUNs.
    /// <para>每个可读 LUN 一份已校验表，以及被跳过的 LUN。</para></returns>
    /// <exception cref="ArgumentNullException"><paramref name="session"/> is <see langword="null"/>.
    /// <para><paramref name="session"/> 为 <see langword="null"/>。</para></exception>
    /// <exception cref="ArgumentOutOfRangeException"><paramref name="lun"/> is negative, or the supplied entry-array
    /// dimensions are outside the range the GPT reader accepts, which is never reported as a skipped LUN.
    /// <para><paramref name="lun"/> 为负数，或提供的条目数组维度超出 GPT 读取器接受的范围；后者绝不会被上报为被跳过的
    /// LUN。</para></exception>
    /// <exception cref="InvalidOperationException">The session exposes no configured Firehose protocol.
    /// <para>会话未提供已配置的 Firehose 协议。</para></exception>
    public static async Task<EdlLunScanResult> ScanLunsAsync(EdlSession session,
        EdlPartitionEntryOverrides? entryOverrides, int? lun, CancellationToken cancellationToken)
    {
        ArgumentNullException.ThrowIfNull(session);
        var firehose = RequireInitializedFirehose(session);
        return await ScanLunsCoreAsync(firehose, entryOverrides, lun, cancellationToken).ConfigureAwait(false);
    }

    /// <summary>
    /// Writes one image into a partition named by the device's own GPT, choosing the Android sparse transfer path for
    /// a sparse source and the raw file path for everything else, and reporting per-block progress while it runs.
    /// <para>把一份镜像写入由设备自身 GPT 具名的分区：sparse 源走 Android sparse 传输路径，其余走原始文件路径，并在
    /// 执行期间按块上报进度。</para>
    /// </summary>
    /// <remarks>
    /// A raw source must be a positive multiple of the sector size that fits the partition without padding, and it is
    /// verified through the target digest or a read-back when <paramref name="verify"/> is set. A sparse source can only
    /// be written through the sparse path, so verification is skipped there and reported as such. This is a destructive
    /// command: the caller must obtain explicit user confirmation before calling it.
    /// <para>原始源必须是扇区大小的正倍数且无需填充即可放入分区；设置 <paramref name="verify"/> 时通过目标摘要或回读
    /// 校验。sparse 源只能经 sparse 路径写入，因此该路径跳过校验并在结果中说明。这是破坏性命令：调用方必须在调用前
    /// 取得显式用户确认。</para>
    /// </remarks>
    /// <param name="session">The session the caller's lease opened. <para>调用方租约打开的会话。</para></param>
    /// <param name="partition">The exact GPT partition name to program.
    /// <para>要写入的精确 GPT 分区名。</para></param>
    /// <param name="sourcePath">Full path of the source image. <para>源镜像的完整路径。</para></param>
    /// <param name="verify">Whether to require a read-back verification after a raw write.
    /// <para>原始写入后是否要求回读校验。</para></param>
    /// <param name="lun">The explicit LUN; <see langword="null"/> scans by name.
    /// <para>显式 LUN；为 <see langword="null"/> 时按名扫描。</para></param>
    /// <param name="progress">Optional progress sink. <para>可选的进度接收器。</para></param>
    /// <param name="cancellationToken">Cancels the resolution, the write and the verification.
    /// <para>取消解析、写入与校验。</para></param>
    /// <returns>The program result with the transfer path and the acknowledged byte counts.
    /// <para>写入结果，含传输路径与已确认字节数。</para></returns>
    /// <exception cref="ArgumentNullException"><paramref name="session"/> is <see langword="null"/>.
    /// <para><paramref name="session"/> 为 <see langword="null"/>。</para></exception>
    /// <exception cref="ArgumentException"><paramref name="partition"/> or <paramref name="sourcePath"/> is empty or
    /// whitespace. <para><paramref name="partition"/> 或 <paramref name="sourcePath"/> 为空或仅空白。</para></exception>
    /// <exception cref="FileNotFoundException">The source image does not exist.
    /// <para>源镜像不存在。</para></exception>
    /// <exception cref="InvalidOperationException">The session exposes no configured Firehose protocol, or the target
    /// rejected the sparse write. <para>会话未提供已配置的 Firehose 协议，或目标拒绝了 sparse 写入。</para></exception>
    /// <exception cref="KeyNotFoundException">No readable GPT carries the partition name.
    /// <para>所有可读 GPT 中都没有该分区名。</para></exception>
    /// <exception cref="InvalidDataException">The raw source is not sector aligned, does not fit the partition, or the
    /// GPT observation changed mid-write.
    /// <para>原始源未按扇区对齐、放不进该分区，或写入期间 GPT 观测发生变化。</para></exception>
    public static async Task<EdlPartitionProgramResult> ProgramPartitionAsync(EdlSession session, string partition,
        string sourcePath, bool verify, int? lun, IProgress<EdlMaintenanceProgress>? progress,
        CancellationToken cancellationToken)
    {
        ArgumentNullException.ThrowIfNull(session);
        ArgumentException.ThrowIfNullOrWhiteSpace(partition);
        ArgumentException.ThrowIfNullOrWhiteSpace(sourcePath);
        if (!File.Exists(sourcePath))
        {
            throw new FileNotFoundException($"The source image '{sourcePath}' does not exist.", sourcePath);
        }

        cancellationToken.ThrowIfCancellationRequested();
        var firehose = RequireInitializedFirehose(session);
        var (snapshot, entry) = await ResolvePartitionSnapshotAsync(firehose, partition, lun, cancellationToken)
            .ConfigureAwait(false);
        var startSector = checked((long)entry.FirstLba);
        var sectorCount = checked((long)(entry.LastLba - entry.FirstLba + 1UL));
        progress?.Report(new EdlMaintenanceProgress(partition, 0,
            $"Programming '{partition}' from '{Path.GetFileName(sourcePath)}'..."));
        if (IsAndroidSparseImage(sourcePath))
        {
            return await ProgramSparsePartitionAsync(firehose, snapshot, partition, sourcePath, progress,
                cancellationToken).ConfigureAwait(false);
        }

        var lastPercent = -1;
        var written = await firehose.ProgramRawPartitionFromFileAsync(snapshot, partition, sourcePath,
            verify: verify, cancellationToken: cancellationToken, chunkProgress: chunk =>
            {
                var percent = Percent(chunk.BytesWritten, chunk.TotalBytes);
                if (percent == lastPercent)
                {
                    return;
                }

                lastPercent = percent;
                progress?.Report(new EdlMaintenanceProgress(partition, percent,
                    $"Programmed {chunk.BytesWritten} of {chunk.TotalBytes} bytes..."));
            }).ConfigureAwait(false);
        progress?.Report(new EdlMaintenanceProgress(partition, 100,
            $"Published {written.AcknowledgedBytes} bytes of '{partition}' on LUN " +
            $"{snapshot.Geometry.PhysicalPartitionNumber}."));
        return new EdlPartitionProgramResult(partition, snapshot.Geometry.PhysicalPartitionNumber, startSector,
            sectorCount, false, written.AcknowledgedBytes, written.VerifiedBytes, null);
    }

    /// <summary>
    /// Erases the sector ranges a manifest declares, forwarding <c>NUM_DISK_SECTORS-</c> relative addresses to the
    /// target instead of resolving them against a partition name, and validating every range before the first command.
    /// <para>按清单声明的扇区范围擦除，把 <c>NUM_DISK_SECTORS-</c> 相对地址原样下发给目标而不是按分区名解析，并在发出
    /// 第一条命令之前校验全部范围。</para>
    /// </summary>
    /// <remarks>
    /// Unlike <see cref="ErasePartitionAsync"/> this never consults the device GPT: the ranges are exactly what the
    /// manifest declares. Erasure is irreversible, so the caller must obtain explicit user confirmation first, and
    /// every NAK is reported as a failure outcome. The whole range list is parsed and checked for grammar and overflow
    /// before any erase, so a malformed later entry cannot leave the device half wiped; whether a constant address fits
    /// the storage capacity is the target's own decision, because this verb never reads the GPT.
    /// <para>与 <see cref="ErasePartitionAsync"/> 不同，本方法绝不查询设备 GPT：范围就是清单声明的范围。擦除不可恢复，
    /// 调用方必须先取得显式用户确认，且每条 NAK 都按失败结果上报。整个范围列表在任何擦除之前完成文法与溢出校验，
    /// 因此后面某条格式错误不会让设备只被擦掉一半；常量地址是否落在存储容量内由目标自行判定，因为本动词从不读取
    /// GPT。</para>
    /// </remarks>
    /// <param name="session">The session the caller's lease opened. <para>调用方租约打开的会话。</para></param>
    /// <param name="ranges">The manifest-declared ranges to erase, in order.
    /// <para>要按序擦除的清单声明范围。</para></param>
    /// <param name="progress">Optional progress sink. <para>可选的进度接收器。</para></param>
    /// <param name="cancellationToken">Cancels the erase before and between ranges.
    /// <para>在擦除之前以及范围之间取消。</para></param>
    /// <returns>The erase outcome; a rejected erase reports failure instead of throwing.
    /// <para>擦除结果；被拒绝的擦除以失败上报而不抛出。</para></returns>
    /// <exception cref="ArgumentNullException"><paramref name="session"/>, <paramref name="ranges"/> or one of its
    /// entries is <see langword="null"/>.
    /// <para><paramref name="session"/>、<paramref name="ranges"/> 或其某一项为 <see langword="null"/>。</para></exception>
    /// <exception cref="ArgumentException"><paramref name="ranges"/> is empty, a range carries no start sector, or a
    /// start sector falls outside the supported decimal, hexadecimal or <c>NUM_DISK_SECTORS-</c> grammar.
    /// <para><paramref name="ranges"/> 为空、某个范围没有起始扇区，或某个起始扇区不在支持的十进制、十六进制或
    /// <c>NUM_DISK_SECTORS-</c> 文法之内。</para></exception>
    /// <exception cref="ArgumentOutOfRangeException">A range has a non-positive sector count or a negative LUN.
    /// <para>某个范围的扇区数非正或 LUN 为负。</para></exception>
    /// <exception cref="InvalidOperationException">The session exposes no configured Firehose protocol.
    /// <para>会话未提供已配置的 Firehose 协议。</para></exception>
    public static async Task<EdlMaintenanceOutcome> EraseRangesAsync(EdlSession session,
        IReadOnlyList<EdlEraseRange> ranges, IProgress<EdlMaintenanceProgress>? progress,
        CancellationToken cancellationToken)
    {
        ArgumentNullException.ThrowIfNull(session);
        ArgumentNullException.ThrowIfNull(ranges);
        if (ranges.Count == 0)
        {
            throw new ArgumentException("At least one erase range is required.", nameof(ranges));
        }

        var firehose = RequireInitializedFirehose(session);
        var plan = new List<(EdlEraseRange Range, FirehoseSectorAddress Address)>(ranges.Count);
        foreach (var range in ranges)
        {
            ArgumentNullException.ThrowIfNull(range);
            ArgumentException.ThrowIfNullOrWhiteSpace(range.StartSector);
            ArgumentOutOfRangeException.ThrowIfNegativeOrZero(range.SectorCount);
            ArgumentOutOfRangeException.ThrowIfNegative(range.PhysicalPartitionNumber);
            var address = FirehoseSectorAddress.Parse(range.StartSector);
            address.ValidateRange(range.SectorCount);
            plan.Add((range, address));
        }

        var erased = new List<string>(plan.Count);
        for (var index = 0; index < plan.Count; index++)
        {
            cancellationToken.ThrowIfCancellationRequested();
            var (range, address) = plan[index];
            var display = RangeDisplayName(range);
            progress?.Report(new EdlMaintenanceProgress(display, Percent(index, plan.Count),
                $"Erasing {range.SectorCount} sectors at {address} on LUN {range.PhysicalPartitionNumber}..."));
            var response = await firehose.EraseAsync(address.ToString(), range.SectorCount,
                range.PhysicalPartitionNumber, cancellationToken).ConfigureAwait(false);
            if (!response.IsAck)
            {
                return new EdlMaintenanceOutcome(false,
                    $"Erase of '{display}' was rejected" +
                    (erased.Count > 0 ? $" after '{string.Join("', '", erased)}'" : string.Empty) +
                    $": {DescribeFailure(response)}.");
            }

            erased.Add(display);
        }

        progress?.Report(new EdlMaintenanceProgress(null, 100,
            $"Erased {erased.Count} manifest range(s): '{string.Join("', '", erased)}'."));
        return new EdlMaintenanceOutcome(true,
            $"Erased {erased.Count} manifest range(s): '{string.Join("', '", erased)}'.");
    }

    /// <summary>
    /// Reads one whole LUN, from sector zero to the geometry-reported total, into a staging file that replaces the
    /// destination only after the device acknowledged the complete transfer, and reports the region's SHA-256.
    /// <para>把某个 LUN 从扇区 0 到几何上报的总量整区读入暂存文件，只在设备确认完整传输之后才替换目标，并报告该区域的
    /// SHA-256。</para>
    /// </summary>
    /// <remarks>
    /// The hash is measured over exactly the bytes written to the staging file. A cancelled or failed read deletes the
    /// staging file and leaves an existing destination untouched.
    /// <para>哈希针对写入暂存文件的精确字节计量。被取消或失败的读取会删除暂存文件，并保留既有目标不动。</para>
    /// </remarks>
    /// <param name="session">The session the caller's lease opened. <para>调用方租约打开的会话。</para></param>
    /// <param name="lun">The LUN to read whole. <para>要整区读取的 LUN。</para></param>
    /// <param name="destinationPath">The output file inside an existing directory.
    /// <para>位于已存在目录中的输出文件。</para></param>
    /// <param name="progress">Optional progress sink. <para>可选的进度接收器。</para></param>
    /// <param name="cancellationToken">Cancels the geometry query and every read.
    /// <para>取消几何查询与每次读取。</para></param>
    /// <returns>The published path, byte count and digest. <para>落盘路径、字节数与摘要。</para></returns>
    /// <exception cref="ArgumentNullException"><paramref name="session"/> is <see langword="null"/>.
    /// <para><paramref name="session"/> 为 <see langword="null"/>。</para></exception>
    /// <exception cref="ArgumentOutOfRangeException"><paramref name="lun"/> is negative.
    /// <para><paramref name="lun"/> 为负数。</para></exception>
    /// <exception cref="ArgumentException"><paramref name="destinationPath"/> is empty or whitespace.
    /// <para><paramref name="destinationPath"/> 为空或仅空白。</para></exception>
    /// <exception cref="DirectoryNotFoundException">The destination directory does not exist.
    /// <para>目标目录不存在。</para></exception>
    /// <exception cref="InvalidOperationException">The session exposes no configured Firehose protocol.
    /// <para>会话未提供已配置的 Firehose 协议。</para></exception>
    /// <exception cref="IOException">The transfer was not acknowledged in full, so the destination was left untouched.
    /// <para>传输未被完整确认，因此目标保持未替换。</para></exception>
    public static async Task<EdlLunReadResult> ReadLunRegionToFileAsync(EdlSession session, int lun,
        string destinationPath, IProgress<EdlMaintenanceProgress>? progress, CancellationToken cancellationToken)
    {
        ArgumentNullException.ThrowIfNull(session);
        ArgumentOutOfRangeException.ThrowIfNegative(lun);
        ArgumentException.ThrowIfNullOrWhiteSpace(destinationPath);
        var firehose = RequireInitializedFirehose(session);
        var destination = Path.GetFullPath(destinationPath);
        var directory = Path.GetDirectoryName(destination)
            ?? throw new DirectoryNotFoundException($"The destination '{destination}' has no parent directory.");
        if (!Directory.Exists(directory))
        {
            throw new DirectoryNotFoundException($"The destination directory '{directory}' does not exist.");
        }

        var geometry = await firehose.GetStorageGeometryAsync(lun, cancellationToken).ConfigureAwait(false);
        var label = $"lun{lun}";
        var totalBytes = geometry.CapacityBytes;
        progress?.Report(new EdlMaintenanceProgress(label, 0,
            $"Reading {totalBytes} bytes of LUN {lun}..."));
        var read = await ReadRangeToFileAsync(firehose, label, destination, lun, 0, geometry.SectorCount, totalBytes,
            progress, cancellationToken).ConfigureAwait(false);
        progress?.Report(new EdlMaintenanceProgress(label, 100,
            $"Published {read.BytesWritten} bytes of LUN {lun} with SHA-256 {read.Sha256Hex}."));
        return new EdlLunReadResult(lun, geometry.SectorCount, read.BytesWritten, read.Sha256Hex, destination);
    }

    /// <summary>
    /// Collects a read-only information snapshot for one LUN, merging the Sahara facts the session captured during
    /// bring-up with the Firehose capabilities, slot and storage details the configured programmer reported.
    /// <para>为某个 LUN 采集只读信息快照，把会话在启动期捕获的 Sahara 事实与已配置 programmer 上报的 Firehose 能力、
    /// 槽位与存储信息合并在一起。</para>
    /// </summary>
    /// <remarks>
    /// Only the storage geometry query reaches the device; no write verb is framed. Values the session never observed
    /// stay <see langword="null"/> instead of being probed again, because a probe writes to the target.
    /// <para>只有存储几何查询会访问设备，不会成帧任何写命令。会话从未观测到的取值为 <see langword="null"/>，而不是再次
    /// 探测，因为探测会向目标写入。</para>
    /// </remarks>
    /// <param name="session">The session the caller's lease opened. <para>调用方租约打开的会话。</para></param>
    /// <param name="lun">The LUN whose geometry is reported. <para>要上报几何信息的 LUN。</para></param>
    /// <param name="cancellationToken">Cancels the geometry query. <para>取消几何查询。</para></param>
    /// <returns>The merged read-only snapshot. <para>合并后的只读快照。</para></returns>
    /// <exception cref="ArgumentNullException"><paramref name="session"/> is <see langword="null"/>.
    /// <para><paramref name="session"/> 为 <see langword="null"/>。</para></exception>
    /// <exception cref="ArgumentOutOfRangeException"><paramref name="lun"/> is negative.
    /// <para><paramref name="lun"/> 为负数。</para></exception>
    /// <exception cref="InvalidOperationException">The session exposes no configured Firehose protocol.
    /// <para>会话未提供已配置的 Firehose 协议。</para></exception>
    public static async Task<EdlMaintenanceInfo> CollectInfoAsync(EdlSession session, int lun,
        CancellationToken cancellationToken)
    {
        ArgumentNullException.ThrowIfNull(session);
        ArgumentOutOfRangeException.ThrowIfNegative(lun);
        var firehose = RequireInitializedFirehose(session);
        var geometry = await firehose.GetStorageGeometryAsync(lun, cancellationToken).ConfigureAwait(false);
        return new EdlMaintenanceInfo(session.ProtocolState, session.Backend, session.LinkStage, session.MaxPacketLength,
            session.SaharaHandshake, session.Sahara?.DeviceIdentity, session.Capabilities, geometry,
            firehose.LastStorageDetails, firehose.Configuration.Slot);
    }

    /// <summary>
    /// Writes a bootloader control block into the <c>misc</c> partition and then resets, which is the only way a
    /// Qualcomm download-mode target can be steered into recovery or the userspace fastboot daemon.
    /// <para>把引导控制块写入 <c>misc</c> 分区随后复位，这是让高通下载模式目标进入 recovery 或用户态 fastboot 守护
    /// 进程的唯一途径。</para>
    /// </summary>
    /// <remarks>
    /// The partition is addressed by name, so a multi-region UFS device resolves the right LUN instead of assuming zero.
    /// A power ACK is reported as observed evidence and never as a successful boot. This writes to the device: the caller
    /// must obtain explicit user confirmation before calling it.
    /// <para>该分区按名称寻址，因此多区域 UFS 设备会解析到正确的 LUN 而不是假定 0 号。power 的 ACK 只作为观测到的证据
    /// 上报，绝不表示已成功启动。本方法会写入设备：调用方必须在调用前取得显式用户确认。</para>
    /// </remarks>
    /// <param name="session">The session the caller's lease opened. <para>调用方租约打开的会话。</para></param>
    /// <param name="imageBytes">The control image; its length must not exceed the <c>misc</c> partition.
    /// <para>控制镜像；其长度不得超过 <c>misc</c> 分区容量。</para></param>
    /// <param name="lun">The explicit LUN; <see langword="null"/> scans by name.
    /// <para>显式 LUN；为 <see langword="null"/> 时按名扫描。</para></param>
    /// <param name="cancellationToken">Cancels the resolution, the write and the reset.
    /// <para>取消解析、写入与复位。</para></param>
    /// <param name="confirmedSnapshot">If supplied, require the same session, LUN geometry, slot and GPT as at confirmation.
    /// <para>提供确认快照时，要求同一会话、LUN 几何、槽位及 GPT。</para></param>
    /// <returns>The written range and the reset evidence. <para>已写入范围与复位证据。</para></returns>
    /// <exception cref="ArgumentNullException"><paramref name="session"/> is <see langword="null"/>.
    /// <para><paramref name="session"/> 为 <see langword="null"/>。</para></exception>
    /// <exception cref="ArgumentException"><paramref name="imageBytes"/> is empty.
    /// <para><paramref name="imageBytes"/> 为空。</para></exception>
    /// <exception cref="InvalidOperationException">The session exposes no configured Firehose protocol, no LUN reported
    /// a readable GPT, the image does not fit, or the target rejected the write.
    /// <para>会话未提供已配置的 Firehose 协议、没有任何 LUN 上报可读的 GPT、镜像放不下，或目标拒绝了写入。</para></exception>
    /// <exception cref="KeyNotFoundException">No readable GPT carries the <c>misc</c> partition.
    /// <para>所有可读 GPT 中都没有 <c>misc</c> 分区。</para></exception>
    public static async Task<EdlBootloaderControlResult> WriteBootloaderControlAndResetAsync(EdlSession session,
        ReadOnlyMemory<byte> imageBytes, int? lun, CancellationToken cancellationToken,
        FirehoseGptSnapshot? confirmedSnapshot = null)
    {
        ArgumentNullException.ThrowIfNull(session);
        if (imageBytes.IsEmpty)
        {
            throw new ArgumentException("The bootloader control image is empty.", nameof(imageBytes));
        }

        var firehose = RequireInitializedFirehose(session);
        var (snapshot, entry) = await ResolvePartitionSnapshotAsync(firehose, BootloaderControlPartition, lun,
            cancellationToken).ConfigureAwait(false);
        if (confirmedSnapshot is not null && (!ReferenceEquals(confirmedSnapshot.Owner, firehose)
            || confirmedSnapshot.Geometry != snapshot.Geometry || confirmedSnapshot.Slot != snapshot.Slot
            || confirmedSnapshot.Table.MetadataSha256 != snapshot.Table.MetadataSha256))
        {
            throw new InvalidDataException("The confirmed misc GPT or storage binding changed; nothing was written.");
        }

        var sectorSize = snapshot.Geometry.SectorSize;
        var capacityBytes = entry.ByteLength;
        if (imageBytes.Length > capacityBytes)
        {
            throw new InvalidOperationException(
                $"The bootloader control image is {imageBytes.Length} bytes, which exceeds the {capacityBytes}-byte " +
                $"{BootloaderControlPartition} partition on LUN {snapshot.Geometry.PhysicalPartitionNumber}.");
        }

        var startSector = checked((long)entry.FirstLba);
        var sectorCount = checked((imageBytes.Length + sectorSize - 1) / sectorSize);
        using var data = new MemoryStream(imageBytes.ToArray(), writable: false);
        var response = await firehose.ProgramAsync(data, startSector, sectorCount, BootloaderControlPartition,
            snapshot.Geometry.PhysicalPartitionNumber, cancellationToken).ConfigureAwait(false);
        if (!response.IsAck)
        {
            throw new InvalidOperationException(
                $"The target did not acknowledge the {BootloaderControlPartition} write: {DescribeFailure(response)}.");
        }

        var power = await firehose.PowerAsync(RebootOption.Reset, cancellationToken).ConfigureAwait(false);
        return new EdlBootloaderControlResult(snapshot.Geometry.PhysicalPartitionNumber, startSector, sectorCount,
            power.IsAck, firehose.LastPowerStatus);
    }

    /// <summary>
    /// Sends exactly one <c>&lt;power&gt;</c> request, validates its ACK and reports the power evidence the protocol
    /// observed, without ever claiming the target booted.
    /// <para>只发送一条 <c>&lt;power&gt;</c> 请求，校验其 ACK 并上报协议观测到的电源证据，绝不声称目标已完成启动。</para>
    /// </summary>
    /// <param name="session">The session the caller's lease opened. <para>调用方租约打开的会话。</para></param>
    /// <param name="target">The reboot target to request. <para>要请求的重启目标。</para></param>
    /// <param name="cancellationToken">Cancels the request and its bounded disconnect observation.
    /// <para>取消请求及其有界的断开观察。</para></param>
    /// <returns>The acknowledged or rejected outcome. <para>已确认或被拒绝的结果。</para></returns>
    /// <exception cref="ArgumentNullException"><paramref name="session"/> is <see langword="null"/>.
    /// <para><paramref name="session"/> 为 <see langword="null"/>。</para></exception>
    /// <exception cref="ArgumentOutOfRangeException"><paramref name="target"/> is not a defined reboot option.
    /// <para><paramref name="target"/> 不是已定义的复位选项。</para></exception>
    /// <exception cref="InvalidOperationException">The session exposes no configured Firehose protocol.
    /// <para>会话未提供已配置的 Firehose 协议。</para></exception>
    public static async Task<EdlMaintenanceOutcome> PowerAsync(EdlSession session, RebootOption target,
        CancellationToken cancellationToken)
    {
        ArgumentNullException.ThrowIfNull(session);
        if (!Enum.IsDefined(target))
        {
            throw new ArgumentOutOfRangeException(nameof(target));
        }

        var firehose = RequireInitializedFirehose(session);
        var response = await firehose.PowerAsync(target, cancellationToken).ConfigureAwait(false);
        var value = PowerValue(target);
        return response.IsAck
            ? new EdlMaintenanceOutcome(true,
                $"The target acknowledged <power value=\"{value}\"/>; the resulting boot is unverified " +
                $"(power status {firehose.LastPowerStatus}).")
            : new EdlMaintenanceOutcome(false,
                $"<power value=\"{value}\"/> was rejected: {DescribeFailure(response)} " +
                $"(power status {firehose.LastPowerStatus}).");
    }

    /// <summary>
    /// Sends exactly one <c>&lt;setactivepartition&gt;</c> request for the given slot label and validates its ACK.
    /// <para>为给定槽位标签只发送一条 <c>&lt;setactivepartition&gt;</c> 请求并校验其 ACK。</para>
    /// </summary>
    /// <param name="session">The session the caller's lease opened. <para>调用方租约打开的会话。</para></param>
    /// <param name="slot">The slot suffix <c>a</c> or <c>b</c> (case-insensitive), or a decimal slot number.
    /// <para>槽位后缀 <c>a</c> 或 <c>b</c>（不区分大小写），或十进制槽位编号。</para></param>
    /// <param name="cancellationToken">Cancels the request. <para>取消该请求。</para></param>
    /// <returns>The acknowledged or rejected outcome. <para>已确认或被拒绝的结果。</para></returns>
    /// <exception cref="ArgumentNullException"><paramref name="session"/> is <see langword="null"/>.
    /// <para><paramref name="session"/> 为 <see langword="null"/>。</para></exception>
    /// <exception cref="ArgumentException"><paramref name="slot"/> is empty, whitespace or no known slot.
    /// <para><paramref name="slot"/> 为空、仅空白或不是已知槽位。</para></exception>
    /// <exception cref="InvalidOperationException">The session exposes no configured Firehose protocol.
    /// <para>会话未提供已配置的 Firehose 协议。</para></exception>
    public static async Task<EdlMaintenanceOutcome> SetActiveSlotAsync(EdlSession session, string slot,
        CancellationToken cancellationToken)
    {
        ArgumentNullException.ThrowIfNull(session);
        ArgumentException.ThrowIfNullOrWhiteSpace(slot);
        var firehose = RequireInitializedFirehose(session);
        var response = await firehose.SetActivePartitionAsync(slot, cancellationToken).ConfigureAwait(false);
        return new EdlMaintenanceOutcome(response.IsAck,
            response.IsAck
                ? $"The target acknowledged the active slot change to '{slot.Trim()}'."
                : $"The target rejected the active slot change to '{slot.Trim()}': {DescribeFailure(response)}.");
    }

    /// <summary>
    /// Reads every requested partition into the destination directory, resolving a name against the device's own GPT
    /// when the request carries no address, and returns the manifest data of each published image.
    /// <para>把每条请求的分区读入目标目录；请求未给地址时按设备自身 GPT 解析名称，并返回每份已落盘镜像的清单数据。</para>
    /// </summary>
    /// <remarks>
    /// Every image is staged next to its destination and published atomically, so a cancelled or failed row leaves no
    /// partial file. One table per readable LUN is read once per run and reused by the following rows; a row that names
    /// a partition is looked up on <see cref="EdlReadbackOptions.Lun"/> first and then on every readable LUN. A row that
    /// carries a manifest address keeps that address and is never remapped by name.
    /// <para>每份镜像在目标同目录暂存并原子发布，因此被取消或失败的行不会留下不完整文件。每个可读 LUN 的表在一次运行中
    /// 只读一次并供后续行复用；按名给出的行先在 <see cref="EdlReadbackOptions.Lun"/> 上查找，再到每个可读 LUN 查找。
    /// 携带清单地址的行沿用该地址，绝不按名称重映射。</para>
    /// </remarks>
    /// <param name="session">The session the caller's lease opened. <para>调用方租约打开的会话。</para></param>
    /// <param name="requests">The rows to read back, in order. <para>要按序回读的行。</para></param>
    /// <param name="options">The destination directory and resolution policy.
    /// <para>落盘目录与解析策略。</para></param>
    /// <param name="progress">Optional per-row progress sink. <para>可选的逐行进度接收器。</para></param>
    /// <param name="cancellationToken">Cancels the enumeration and every row.
    /// <para>取消枚举与每一行。</para></param>
    /// <returns>One entry per published image, in request order.
    /// <para>每个已落盘镜像一条条目，按请求顺序排列。</para></returns>
    /// <exception cref="ArgumentNullException"><paramref name="session"/>, <paramref name="requests"/>,
    /// <paramref name="options"/> or one of its requests is <see langword="null"/>.
    /// <para><paramref name="session"/>、<paramref name="requests"/>、<paramref name="options"/> 或其中某条请求为
    /// <see langword="null"/>。</para></exception>
    /// <exception cref="ArgumentException"><paramref name="requests"/> is empty, a request names no partition, a
    /// request carries a file name that is not a plain file name, or two requests publish to the same file name
    /// (compared case-insensitively). <para><paramref name="requests"/> 为空、某条请求没有分区名、某条请求携带的不是
    /// 纯文件名，或两条请求发布到同一文件名（按不区分大小写比较）。</para></exception>
    /// <exception cref="DirectoryNotFoundException">The destination directory does not exist.
    /// <para>目标目录不存在。</para></exception>
    /// <exception cref="ArgumentOutOfRangeException">A request or option leaves a supported range, or the supplied
    /// entry-array dimensions are outside the range the GPT reader accepts.
    /// <para>某条请求或选项超出支持范围，或提供的条目数组维度超出 GPT 读取器接受的范围。</para></exception>
    /// <exception cref="InvalidOperationException">The session exposes no configured Firehose protocol, the
    /// enumeration stopped early, or no LUN reported a readable table.
    /// <para>会话未提供已配置的 Firehose 协议、枚举提前停止，或没有任何 LUN 上报可读的表。</para></exception>
    /// <exception cref="KeyNotFoundException">No readable GPT carries a requested partition name.
    /// <para>所有可读 GPT 中都没有某条请求的分区名。</para></exception>
    /// <exception cref="InvalidDataException">A manifest sector size disagrees with the device-reported size.
    /// <para>清单声明的扇区大小与设备上报的大小不一致。</para></exception>
    /// <exception cref="IOException">A row was not acknowledged in full, so its destination was left untouched.
    /// <para>某一行未被完整确认，因此其目标保持未替换。</para></exception>
    public static async Task<IReadOnlyList<EdlReadbackEntry>> ReadPartitionsToDirectoryAsync(EdlSession session,
        IReadOnlyList<EdlReadbackRequest> requests, EdlReadbackOptions options,
        IProgress<EdlMaintenanceProgress>? progress, CancellationToken cancellationToken)
    {
        ArgumentNullException.ThrowIfNull(session);
        ArgumentNullException.ThrowIfNull(requests);
        ArgumentNullException.ThrowIfNull(options);
        if (requests.Count == 0)
        {
            throw new ArgumentException("At least one read-back request is required.", nameof(requests));
        }

        var firehose = RequireInitializedFirehose(session);
        var destination = Path.GetFullPath(options.DestinationDirectory);
        if (!Directory.Exists(destination))
        {
            throw new DirectoryNotFoundException($"The destination directory '{destination}' does not exist.");
        }

        var fileNames = new string[requests.Count];
        var publishedNames = new HashSet<string>(StringComparer.OrdinalIgnoreCase);
        for (var index = 0; index < requests.Count; index++)
        {
            var request = requests[index];
            ArgumentNullException.ThrowIfNull(request);
            ArgumentException.ThrowIfNullOrWhiteSpace(request.Partition);
            var fileName = ReadbackFileName(request);
            if (!publishedNames.Add(fileName))
            {
                throw new ArgumentException(
                    $"Two read-back rows publish to the same file name '{fileName}'.", nameof(requests));
            }

            fileNames[index] = fileName;
        }

        var entries = new List<EdlReadbackEntry>(requests.Count);
        var publishedBytes = 0L;
        Dictionary<int, FirehoseStorageGeometry> geometries = [];
        EdlLunScanResult? scan = null;
        if (requests.Any(NeedsDeviceTable))
        {
            progress?.Report(new EdlMaintenanceProgress(null, 0, "Reading the device partition tables..."));
            scan = await ScanLunsCoreAsync(firehose, options.EntryOverrides, options.Lun, cancellationToken)
                .ConfigureAwait(false);
            if (scan.Stopped)
            {
                throw new InvalidOperationException(
                    "The LUN enumeration stopped before it finished, so the read-back was not started.");
            }

            if (scan.IsEmpty)
            {
                throw new InvalidOperationException(
                    $"No LUN 0..{MaxScannedLun} reported a readable GPT, so the read-back was not started.");
            }
        }

        var unreadable = new HashSet<int>();
        if (scan is not null)
        {
            foreach (var skippedLun in scan.Skipped)
            {
                unreadable.Add(skippedLun.Lun);
            }
        }

        for (var index = 0; index < requests.Count; index++)
        {
            cancellationToken.ThrowIfCancellationRequested();
            var request = requests[index];
            var fileName = fileNames[index];
            var (lun, startSector, sectorCount, sectorSize, numDiskSectors) =
                await ResolveReadbackRangeAsync(firehose, request, options, scan, unreadable, geometries,
                    cancellationToken).ConfigureAwait(false);
            var totalBytes = checked(sectorCount * sectorSize);
            var path = Path.Combine(destination, fileName);
            progress?.Report(new EdlMaintenanceProgress(request.Partition, 0,
                $"Reading {totalBytes} bytes of '{request.Partition}' into '{fileName}'..."));
            var read = await ReadRangeToFileAsync(firehose, request.Partition, path, lun, startSector, sectorCount,
                totalBytes, progress, cancellationToken).ConfigureAwait(false);
            entries.Add(new EdlReadbackEntry(request.Partition, fileName, startSector, sectorCount, lun,
                numDiskSectors, read.BytesWritten, read.Sha256Hex));
            publishedBytes = checked(publishedBytes + read.BytesWritten);
            progress?.Report(new EdlMaintenanceProgress(request.Partition, 100,
                $"Published '{fileName}' with SHA-256 {read.Sha256Hex} (row {index + 1} of {requests.Count})."));
        }

        progress?.Report(new EdlMaintenanceProgress(null, 100,
            $"Published {entries.Count} partition image(s) totalling {publishedBytes} bytes into '{destination}'."));
        return entries;
    }

    /// <summary>
    /// Enumerates LUNs zero through seven, applying the overrides to the single LUN they describe.
    /// <para>枚举 0 至 7 号 LUN，并把覆盖值作用于它所描述的那一个 LUN。</para>
    /// </summary>
    /// <param name="firehose">The configured Firehose protocol. <para>已配置的 Firehose 协议实例。</para></param>
    /// <param name="entryOverrides">Optional entry-array dimensions, or <see langword="null"/>.
    /// <para>可选的条目数组维度，或 <see langword="null"/>。</para></param>
    /// <param name="lun">The LUN the overrides describe, or <see langword="null"/> for every LUN.
    /// <para>覆盖值所描述的 LUN；为 <see langword="null"/> 时作用于每个 LUN。</para></param>
    /// <param name="cancellationToken">Cancels the per-LUN reads. <para>取消逐 LUN 读取。</para></param>
    /// <returns>The scan result. <para>扫描结果。</para></returns>
    /// <exception cref="ArgumentNullException"><paramref name="firehose"/> is <see langword="null"/>.
    /// <para><paramref name="firehose"/> 为 <see langword="null"/>。</para></exception>
    /// <exception cref="ArgumentOutOfRangeException"><paramref name="lun"/> is negative.
    /// <para><paramref name="lun"/> 为负数。</para></exception>
    private static async Task<EdlLunScanResult> ScanLunsCoreAsync(FirehoseProtocol firehose,
        EdlPartitionEntryOverrides? entryOverrides, int? lun, CancellationToken cancellationToken)
    {
        ArgumentNullException.ThrowIfNull(firehose);
        if (lun is { } scoped)
        {
            ArgumentOutOfRangeException.ThrowIfNegative(scoped);
        }

        var snapshots = new List<FirehoseGptSnapshot>(MaxScannedLun + 1);
        var skipped = new List<EdlScanSkippedLun>();
        for (var candidate = 0; candidate <= MaxScannedLun; candidate++)
        {
            cancellationToken.ThrowIfCancellationRequested();
            var overridden = lun is null || lun == candidate;
            try
            {
                snapshots.Add(await firehose.ReadGptWithPartitionEntryOverridesAsync(candidate,
                    overridden ? entryOverrides?.EntryArrayLba : null,
                    overridden ? entryOverrides?.EntryCount : null,
                    overridden ? entryOverrides?.EntrySize : null,
                    cancellationToken).ConfigureAwait(false));
            }
            catch (Exception failure) when (failure is not OperationCanceledException
                and not ObjectDisposedException and not ArgumentOutOfRangeException)
            {
                var kind = EdlFailureClassification.Classify(failure);
                skipped.Add(new EdlScanSkippedLun(candidate, kind, failure.Message));
                if (kind is EdlFailureKind.ConnectionLost)
                {
                    return new EdlLunScanResult(snapshots, skipped, true);
                }
            }
        }

        return new EdlLunScanResult(snapshots, skipped, false);
    }

    /// <summary>
    /// Writes an Android sparse image into one partition through the dense sparse transfer path, summing the bytes the
    /// target accepted across the data ranges so the result reports them.
    /// <para>经密集 sparse 传输路径把 Android sparse 镜像写入某个分区，累加目标在各数据范围上接受的字节数，使结果得以
    /// 报告这些字节。</para>
    /// </summary>
    /// <param name="firehose">The configured Firehose protocol. <para>已配置的 Firehose 协议实例。</para></param>
    /// <param name="snapshot">The GPT observation owning the partition.
    /// <para>持有该分区的 GPT 观测。</para></param>
    /// <param name="partition">The exact GPT partition name. <para>精确的 GPT 分区名。</para></param>
    /// <param name="sourcePath">Full path of the sparse image. <para>sparse 镜像的完整路径。</para></param>
    /// <param name="progress">Optional progress sink. <para>可选的进度接收器。</para></param>
    /// <param name="cancellationToken">Cancels the transfer. <para>取消本次传输。</para></param>
    /// <returns>The program result. <para>写入结果。</para></returns>
    /// <exception cref="InvalidOperationException">The target rejected the sparse write.
    /// <para>目标拒绝了 sparse 写入。</para></exception>
    private static async Task<EdlPartitionProgramResult> ProgramSparsePartitionAsync(FirehoseProtocol firehose,
        FirehoseGptSnapshot snapshot, string partition, string sourcePath,
        IProgress<EdlMaintenanceProgress>? progress, CancellationToken cancellationToken)
    {
        var entry = snapshot.Table.FindPartition(partition);
        var startSector = checked((long)entry.FirstLba);
        var sectorCount = checked((long)(entry.LastLba - entry.FirstLba + 1UL));
        using var source = new FileStream(sourcePath, FileMode.Open, FileAccess.Read, FileShare.Read, 65536,
            FileOptions.Asynchronous | FileOptions.SequentialScan);
        var payloadBytes = SparsePayloadBytes(source, cancellationToken);
        source.Position = 0;
        var accepted = 0L;
        var lastPercent = -1;
        using var operation = await firehose.EnterOperationAsync(cancellationToken).ConfigureAwait(false);
        var response = await firehose.ProgramSparseOwnedAsync(source,
            new FirehoseSectorAddress(startSector, false), partition, snapshot.Geometry.PhysicalPartitionNumber,
            sectorCount, cancellationToken, bytes =>
            {
                accepted = checked(accepted + bytes);
                var percent = Percent(accepted, payloadBytes);
                if (percent == lastPercent)
                {
                    return;
                }

                lastPercent = percent;
                progress?.Report(new EdlMaintenanceProgress(partition, percent,
                    $"Programmed {accepted} of {payloadBytes} sparse payload bytes..."));
            }).ConfigureAwait(false);
        if (!response.IsAck)
        {
            throw new InvalidOperationException(
                $"The target rejected the sparse program of '{partition}': {DescribeFailure(response)}.");
        }

        progress?.Report(new EdlMaintenanceProgress(partition, 100,
            $"Published {accepted} sparse payload bytes of '{partition}' on LUN " +
            $"{snapshot.Geometry.PhysicalPartitionNumber}."));
        return new EdlPartitionProgramResult(partition, snapshot.Geometry.PhysicalPartitionNumber, startSector,
            sectorCount, true, accepted, 0,
            "The source is an Android sparse image, so no byte-for-byte read-back followed the write.");
    }

    /// <summary>
    /// Sums the payload an Android sparse image declares, walking only its header and chunk table so a multi-gigabyte
    /// image costs one metadata pass instead of a read of its data.
    /// <para>累加 Android sparse 镜像声明的载荷长度，只遍历头部与块表，使数 GB 的镜像只需一次元数据遍历而不读取其数据。</para>
    /// </summary>
    /// <param name="source">The seekable sparse image stream, positioned at its header; the walk leaves it at the end of
    /// the image, so the caller must reposition it before programming.
    /// <para>定位在头部的可寻址 sparse 镜像流；遍历后停在镜像末尾，因此调用方在写入前必须重新定位。</para></param>
    /// <param name="cancellationToken">Cancels the header walk. <para>取消头部遍历。</para></param>
    /// <returns>The declared payload byte count, which is zero for an image made only of don't-care ranges.
    /// <para>声明的载荷字节数；只由 don't-care 范围组成的镜像为零。</para></returns>
    /// <exception cref="InvalidDataException">The header or one chunk is invalid, or the chunk count exceeds
    /// <see cref="MaximumSparseChunks"/>. <para>头部或某个块无效，或块数量超过 <see cref="MaximumSparseChunks"/>。</para></exception>
    /// <exception cref="OperationCanceledException">The token is cancelled during the walk.
    /// <para>遍历期间令牌被取消。</para></exception>
    private static long SparsePayloadBytes(Stream source, CancellationToken cancellationToken)
    {
        using var image = SparseReader.FromStream(source, validateCrc: false, verbose: false,
            maximumChunks: MaximumSparseChunks, cancellationToken: cancellationToken);
        var payload = 0L;
        foreach (var chunk in image.Chunks)
        {
            if (chunk.Header.ChunkType == (ushort)ChunkType.DontCare)
            {
                continue;
            }

            payload = checked(payload + (long)chunk.Header.ChunkSize * image.Header.BlockSize);
        }

        return payload;
    }

    /// <summary>
    /// Resolves the LUN, start sector and sector count one read-back row addresses.
    /// <para>解析一条回读行所寻址的 LUN、起始扇区与扇区数。</para>
    /// </summary>
    /// <param name="firehose">The configured Firehose protocol. <para>已配置的 Firehose 协议实例。</para></param>
    /// <param name="request">The row being resolved. <para>正在解析的行。</para></param>
    /// <param name="options">The destination and resolution policy. <para>落盘目录与解析策略。</para></param>
    /// <param name="scan">The enumeration result, or <see langword="null"/> when no row names a partition.
    /// <para>枚举结果；没有任何行按名解析时为 <see langword="null"/>。</para></param>
    /// <param name="unreadable">The LUNs the enumeration already proved unreadable.
    /// <para>枚举已证明读不出的 LUN。</para></param>
    /// <param name="geometries">The geometry cache filled by this run. <para>本次运行填充的几何缓存。</para></param>
    /// <param name="cancellationToken">Cancels the geometry query. <para>取消几何查询。</para></param>
    /// <returns>The resolved range and the LUN's total sector count.
    /// <para>已解析范围与该 LUN 的总扇区数。</para></returns>
    /// <exception cref="InvalidDataException">The manifest sector size disagrees with the device-reported size.
    /// <para>清单声明的扇区大小与设备上报的大小不一致。</para></exception>
    /// <exception cref="KeyNotFoundException">No readable GPT carries the requested partition name.
    /// <para>所有可读 GPT 中都没有请求的分区名。</para></exception>
    private static async Task<(int Lun, long StartSector, long SectorCount, long SectorSize, long NumDiskSectors)>
        ResolveReadbackRangeAsync(FirehoseProtocol firehose, EdlReadbackRequest request,
            EdlReadbackOptions options, EdlLunScanResult? scan, IReadOnlySet<int> unreadable,
            Dictionary<int, FirehoseStorageGeometry> geometries, CancellationToken cancellationToken)
    {
        if (!NeedsDeviceTable(request))
        {
            ArgumentOutOfRangeException.ThrowIfNegative(request.PhysicalPartitionNumber);
            ArgumentOutOfRangeException.ThrowIfNegativeOrZero(request.SectorCount);
            var manifestLun = request.PhysicalPartitionNumber;
            var geometry = await ReadGeometryAsync(firehose, manifestLun, geometries, cancellationToken)
                .ConfigureAwait(false);
            var startSector = geometry.ResolveRange(request.StartSector!, request.SectorCount);
            var sectorSize = request.SectorSizeInBytes > 0 ? request.SectorSizeInBytes : geometry.SectorSize;
            if (sectorSize != geometry.SectorSize)
            {
                throw new InvalidDataException(
                    $"The manifest declares {sectorSize}-byte sectors for '{request.Partition}' while the device " +
                    $"reports {geometry.SectorSize}-byte sectors on LUN {manifestLun}.");
            }

            return (manifestLun, startSector, request.SectorCount, sectorSize, geometry.SectorCount);
        }

        var snapshot = FindSnapshot(scan!, request.Partition, options.Lun, unreadable);
        var entry = snapshot.Table.FindPartition(request.Partition);
        return (snapshot.Geometry.PhysicalPartitionNumber, checked((long)entry.FirstLba),
            checked((long)(entry.LastLba - entry.FirstLba + 1UL)), snapshot.Geometry.SectorSize,
            snapshot.Geometry.SectorCount);
    }

    /// <summary>
    /// Finds the readable table that carries the partition name, preferring the configured LUN and then scan order.
    /// <para>查找携带该分区名的可读表，优先使用配置的 LUN，随后按扫描顺序。</para>
    /// </summary>
    /// <param name="scan">The enumeration result. <para>枚举结果。</para></param>
    /// <param name="partition">The exact partition name. <para>精确的分区名。</para></param>
    /// <param name="preferredLun">The LUN to search first, or <see langword="null"/>.
    /// <para>优先搜索的 LUN，或 <see langword="null"/>。</para></param>
    /// <param name="unreadable">The LUNs the enumeration already proved unreadable.
    /// <para>枚举已证明读不出的 LUN。</para></param>
    /// <returns>The owning snapshot. <para>持有该分区的观测。</para></returns>
    /// <exception cref="KeyNotFoundException">No readable GPT carries the partition name.
    /// <para>所有可读 GPT 中都没有该分区名。</para></exception>
    private static FirehoseGptSnapshot FindSnapshot(EdlLunScanResult scan, string partition, int? preferredLun,
        IReadOnlySet<int> unreadable)
    {
        if (preferredLun is { } preferred && !unreadable.Contains(preferred))
        {
            foreach (var candidate in scan.Snapshots)
            {
                if (candidate.Geometry.PhysicalPartitionNumber == preferred
                    && CarriesPartition(candidate, partition))
                {
                    return candidate;
                }
            }
        }

        foreach (var candidate in scan.Snapshots)
        {
            if (CarriesPartition(candidate, partition))
            {
                return candidate;
            }
        }

        throw new KeyNotFoundException(
            $"No readable GPT carries a partition named '{partition}', so that read-back row was not started.");
    }

    /// <summary>Reports whether one table carries the exact partition name.
    /// <para>判断某张表是否携带该精确分区名。</para>
    /// </summary>
    /// <param name="snapshot">The table to test. <para>要判断的表。</para></param>
    /// <param name="partition">The exact partition name. <para>精确的分区名。</para></param>
    /// <returns><see langword="true"/> when the name is present. <para>该名称存在时为 <see langword="true"/>。</para></returns>
    private static bool CarriesPartition(FirehoseGptSnapshot snapshot, string partition) =>
        snapshot.Table.Partitions.Any(entry => string.Equals(entry.Name, partition, StringComparison.Ordinal));

    /// <summary>Reads one LUN's geometry once per run and caches it for the following rows.
    /// <para>每个 LUN 的几何在每次运行中只读取一次，并缓存供后续行复用。</para>
    /// </summary>
    /// <param name="firehose">The configured Firehose protocol. <para>已配置的 Firehose 协议实例。</para></param>
    /// <param name="lun">The LUN to query. <para>要查询的 LUN。</para></param>
    /// <param name="geometries">The geometry cache. <para>几何缓存。</para></param>
    /// <param name="cancellationToken">Cancels the query. <para>取消该查询。</para></param>
    /// <returns>The validated geometry. <para>已校验的几何信息。</para></returns>
    private static async Task<FirehoseStorageGeometry> ReadGeometryAsync(FirehoseProtocol firehose, int lun,
        Dictionary<int, FirehoseStorageGeometry> geometries, CancellationToken cancellationToken)
    {
        if (geometries.TryGetValue(lun, out var cached))
        {
            return cached;
        }

        var geometry = await firehose.GetStorageGeometryAsync(lun, cancellationToken).ConfigureAwait(false);
        geometries[lun] = geometry;
        return geometry;
    }

    /// <summary>
    /// Streams one sector range into a staging file next to the destination and atomically publishes it once the target
    /// acknowledged the complete declared length.
    /// <para>把一段扇区范围流式写入目标同目录的暂存文件，并在目标确认完整声明长度之后原子发布。</para>
    /// </summary>
    /// <param name="firehose">The configured Firehose protocol. <para>已配置的 Firehose 协议实例。</para></param>
    /// <param name="label">The label progress and the read command carry.
    /// <para>进度与读取命令携带的标签。</para></param>
    /// <param name="destinationPath">The final published path. <para>最终落盘路径。</para></param>
    /// <param name="lun">The LUN to read from. <para>读取来源 LUN。</para></param>
    /// <param name="startSector">The first sector to read. <para>要读取的首个扇区。</para></param>
    /// <param name="sectorCount">The sector count to read. <para>要读取的扇区数。</para></param>
    /// <param name="totalBytes">The declared byte length of the range.
    /// <para>该范围声明的字节长度。</para></param>
    /// <param name="progress">Optional progress sink. <para>可选的进度接收器。</para></param>
    /// <param name="cancellationToken">Cancels the transfer and the publication.
    /// <para>取消传输与发布。</para></param>
    /// <returns>The measured read result. <para>计量后的读取结果。</para></returns>
    /// <exception cref="IOException">The transfer was not acknowledged in full, so the destination was left untouched.
    /// <para>传输未被完整确认，因此目标保持未替换。</para></exception>
    private static async Task<EdlStreamReadResult> ReadRangeToFileAsync(FirehoseProtocol firehose, string label,
        string destinationPath, int lun, long startSector, long sectorCount, long totalBytes,
        IProgress<EdlMaintenanceProgress>? progress, CancellationToken cancellationToken)
    {
        var staging = destinationPath + ".uotan-" + Guid.NewGuid().ToString("N");
        try
        {
            EdlStreamReadResult read;
            await using (var output = new FileStream(staging, FileMode.CreateNew, FileAccess.Write, FileShare.None,
                65536, FileOptions.Asynchronous | FileOptions.SequentialScan))
            {
                read = await firehose.ReadPartitionToStreamAsync(output, startSector, sectorCount, label, lun,
                    new EdlByteProgress(progress, label, totalBytes), cancellationToken: cancellationToken)
                    .ConfigureAwait(false);
                await output.FlushAsync(cancellationToken).ConfigureAwait(false);
                if (!read.DeviceAcknowledged || output.Length != totalBytes)
                {
                    throw new IOException(
                        $"'{label}' delivered {output.Length} of {totalBytes} bytes, so '{destinationPath}' was left " +
                        "untouched.");
                }
            }

            AtomicPublish.Publish(staging, destinationPath);
            return read;
        }
        finally
        {
            DiscardStaging(staging);
        }
    }

    /// <summary>
    /// Requires a Firehose instance the session already configured, so a maintenance command never starts an
    /// initialization of its own. <para>要求会话已配置好的 Firehose 实例，使维护命令绝不自行开始初始化。</para>
    /// </summary>
    /// <param name="session">The session the caller's lease opened. <para>调用方租约打开的会话。</para></param>
    /// <returns>The configured protocol instance. <para>已配置的协议实例。</para></returns>
    /// <exception cref="InvalidOperationException">The session exposes no Firehose protocol, or its backend is not a
    /// configured Firehose. <para>会话未提供 Firehose 协议，或其后端不是已配置的 Firehose。</para></exception>
    private static FirehoseProtocol RequireInitializedFirehose(EdlSession session)
    {
        var firehose = session.Firehose
            ?? throw new InvalidOperationException("EDL session has no Firehose protocol instance.");
        if (!session.IsConfigured || session.Backend != EdlDownloadBackend.Firehose)
        {
            throw new InvalidOperationException(
                "The EDL session has no configured Firehose backend; initialize it with a programmer before a " +
                "maintenance command.");
        }

        return firehose;
    }

    /// <summary>
    /// Reports whether a read-back row must be resolved against the device's own GPT.
    /// <para>判断某条回读行是否必须按设备自身 GPT 解析。</para>
    /// </summary>
    /// <param name="request">The row to classify. <para>要分类的行。</para></param>
    /// <returns><see langword="true"/> when the row carries no start sector.
    /// <para>该行未携带起始扇区时为 <see langword="true"/>。</para></returns>
    private static bool NeedsDeviceTable(EdlReadbackRequest request) =>
        string.IsNullOrWhiteSpace(request.StartSector);

    /// <summary>
    /// Resolves the plain output file name of one read-back row, rejecting anything that is not a plain file name.
    /// <para>解析一条回读行的纯输出文件名，并拒绝任何不是纯文件名的取值。</para>
    /// </summary>
    /// <param name="request">The row to name. <para>要命名的行。</para></param>
    /// <returns>The plain file name. <para>纯文件名。</para></returns>
    /// <exception cref="ArgumentException">The declared name is a path, a relative marker such as <c>.</c> or <c>..</c>,
    /// or carries a character the host file system rejects.
    /// <para>声明的名称是路径、形如 <c>.</c> 或 <c>..</c> 的相对标记，或携带宿主文件系统拒绝的字符。</para></exception>
    private static string ReadbackFileName(EdlReadbackRequest request)
    {
        var declared = string.IsNullOrWhiteSpace(request.FileName)
            ? request.Partition + ".img"
            : request.FileName;
        var name = Path.GetFileName(declared);
        if (name.Length == 0 || name is "." or ".." || name.IndexOfAny(Path.GetInvalidFileNameChars()) >= 0
            || !string.Equals(name, declared, StringComparison.Ordinal))
        {
            throw new ArgumentException(
                $"The read-back file name '{declared}' must be a plain, valid file name without a directory.",
                nameof(request));
        }

        return name;
    }

    /// <summary>Renders the label one erase range is reported under.
    /// <para>渲染某个擦除范围的上报标签。</para>
    /// </summary>
    /// <param name="range">The range to name. <para>要命名的范围。</para></param>
    /// <returns>The label, or a LUN-and-sector description when the label is blank.
    /// <para>标签；标签为空白时为 LUN 与扇区的描述。</para></returns>
    private static string RangeDisplayName(EdlEraseRange range) => string.IsNullOrWhiteSpace(range.Label)
        ? $"LUN {range.PhysicalPartitionNumber} @ {range.StartSector}"
        : range.Label;

    /// <summary>Renders the <c>value</c> attribute one <see cref="RebootOption"/> sends.
    /// <para>渲染某个 <see cref="RebootOption"/> 发送的 <c>value</c> 属性。</para>
    /// </summary>
    /// <param name="target">The reboot target. <para>重启目标。</para></param>
    /// <returns>The wire value. <para>线上取值。</para></returns>
    /// <exception cref="ArgumentOutOfRangeException"><paramref name="target"/> is not a defined reboot option.
    /// <para><paramref name="target"/> 不是已定义的复位选项。</para></exception>
    private static string PowerValue(RebootOption target) => target switch
    {
        RebootOption.Reset => "reset",
        RebootOption.PowerOff => "off",
        RebootOption.ResetToEdl => "reset_to_edl",
        _ => throw new ArgumentOutOfRangeException(nameof(target), target, "Unexpected EDL power target.")
    };

    /// <summary>Detects the Android sparse image magic at the start of one file.
    /// <para>检测某个文件开头的 Android sparse 镜像魔数。</para>
    /// </summary>
    /// <param name="path">The image to probe. <para>要探测的镜像。</para></param>
    /// <returns><see langword="true"/> when the file carries the sparse header magic.
    /// <para>文件带 sparse 头魔数时为 <see langword="true"/>。</para></returns>
    private static bool IsAndroidSparseImage(string path)
    {
        using var stream = new FileStream(path, FileMode.Open, FileAccess.Read, FileShare.Read);
        Span<byte> header = stackalloc byte[4];
        return stream.Read(header) == 4
            && BinaryPrimitives.ReadUInt32LittleEndian(header) == SparseFormat.SparseHeaderMagic;
    }

    /// <summary>Computes a whole percentage, refusing to divide by an unknown total.
    /// <para>计算整百分比，在总量未知时拒绝做除法。</para>
    /// </summary>
    /// <param name="completed">The completed amount. <para>已完成量。</para></param>
    /// <param name="total">The declared total. <para>声明总量。</para></param>
    /// <returns>The percentage from 0 through 100, or zero when the total is not positive.
    /// <para>0 到 100 的百分比；总量非正时为零。</para></returns>
    private static int Percent(long completed, long total) => total <= 0
        ? 0
        : (int)Math.Clamp(Math.Round(completed / (double)total * 100, MidpointRounding.AwayFromZero), 0, 100);

    /// <summary>Deletes one staging file, ignoring a failure to do so.
    /// <para>删除一个暂存文件，忽略删除失败。</para>
    /// </summary>
    /// <param name="stagingPath">The staging path to remove. <para>要移除的暂存路径。</para></param>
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

    /// <summary>
    /// Forwards a byte-counted read as whole percentages on the reporting thread, so a transfer that reports every
    /// block produces at most one record per completed percent.
    /// <para>在触发上报的线程上把按字节计数的读取按整百分比转发，使逐块上报的传输最多只产生每个完成百分比一条记录。</para>
    /// </summary>
    /// <param name="sink">The caller's sink, or <see langword="null"/> to report nothing.
    /// <para>调用方的接收器；为 <see langword="null"/> 时不上报任何内容。</para></param>
    /// <param name="label">The label every record carries. <para>每条记录携带的标签。</para></param>
    /// <param name="totalBytes">The declared byte length of the read. <para>读取声明的字节长度。</para></param>
    private sealed class EdlByteProgress(IProgress<EdlMaintenanceProgress>? sink, string label, long totalBytes)
        : IProgress<long>
    {
        private int _lastPercent = -1;

        /// <summary>Forwards one cumulative byte count, dropping an unchanged percentage.
        /// <para>转发一次累计字节数，丢弃未变化的百分比。</para>
        /// </summary>
        /// <param name="value">The cumulative bytes transferred so far.
        /// <para>迄今已传输的累计字节数。</para></param>
        public void Report(long value)
        {
            if (sink is null)
            {
                return;
            }

            var percent = Percent(value, totalBytes);
            if (percent == _lastPercent)
            {
                return;
            }

            _lastPercent = percent;
            sink.Report(new EdlMaintenanceProgress(label, percent, $"Read {value} of {totalBytes} bytes..."));
        }
    }

    /// <summary>
    /// One GPT extent to program: its start sector, sector count, owning LUN, manifest filename and exact bytes.
    /// <para>要写出的一个 GPT 范围：起始扇区、扇区数、所属 LUN、清单名与精确字节。</para>
    /// </summary>
    /// <param name="StartSector">First sector of the extent. <para>范围起始扇区。</para></param>
    /// <param name="SectorCount">Sector count of the extent. <para>范围扇区数。</para></param>
    /// <param name="Lun">Target physical partition number. <para>目标物理分区号。</para></param>
    /// <param name="FileName">Filename token carried by the program command. <para>写入命令携带的文件名标记。</para></param>
    /// <param name="Bytes">The exact bytes to program. <para>要写出的精确字节。</para></param>
    private sealed record EdlGptProgramRequest(long StartSector, long SectorCount, int Lun, string FileName,
        byte[] Bytes);
}