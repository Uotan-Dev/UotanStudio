using UotanStudio.Comm.Devices.Operations;
using UotanStudio.Comm.Protocols.Edl;
using UotanStudio.Comm.Protocols.Edl.FlashBundle;
using UotanStudio.Services.Devices;

namespace UotanStudio.Services.Flash;

internal sealed record EdlSkippedLun(int Lun, Exception Failure);

internal sealed record EdlLunScan(IReadOnlyList<FirehoseGptSnapshot> Snapshots, IReadOnlyList<EdlSkippedLun> Skipped)
{
    internal bool IsEmpty => Snapshots.Count == 0;
}

internal static class EdlGptPartitionService
{
    private const uint StreamingPartitionTableAddress = 0u;

    internal const int ScannedLunCount = 8;

    internal const int MaxScannedLun = ScannedLunCount - 1;

    /// <summary>
    /// Enumerates every readable LUN of the target instead of assuming the main region: each LUN number in
    /// <see cref="ScannedLunCount"/> is queried on its own, a region that fails is recorded with the reason it failed and
    /// skipped, and the scan continues to the last number so a target whose only table sits on one LUN is still found.
    /// Cancellation and disposal stay fatal, while a failure that lost the link stops the scan because no later number
    /// can be read.
    /// <para>枚举目标的每个可读 LUN，而不是假定主区域：<see cref="ScannedLunCount"/> 内的每个编号都单独查询，读取失败的
    /// 区域连同失败原因记录下来并跳过，扫描继续到最后一个编号，因此分区表只落在某一个 LUN 上的目标仍能被找到。
    /// 取消与释放保持致命；丢失链路的失败会结束扫描，因为后续编号也无法读取。</para>
    /// </summary>
    /// <param name="firehose">The initialized Firehose protocol. <para>已初始化的 Firehose 协议实例。</para></param>
    /// <param name="partitionEntryLba">Optional override for the entry-array location. <para>可选的条目数组位置覆盖。</para></param>
    /// <param name="partitionEntryCount">Optional override for the entry-array capacity. <para>可选的条目容量覆盖。</para></param>
    /// <param name="partitionEntrySize">Optional override for the single-entry size. <para>可选的单条目大小覆盖。</para></param>
    /// <param name="cancellationToken">Cancels the per-LUN reads. <para>取消逐 LUN 读取。</para></param>
    /// <param name="partitionEntryOverridesLun">The one LUN the three overrides describe; every other LUN is read with
    /// the dimensions its own header declares. <see langword="null"/> applies the overrides to every LUN.
    /// <para>三个覆盖值所描述的那一个 LUN；其余 LUN 按其自身头部声明的维度读取。为 <see langword="null"/> 时覆盖作用于每个 LUN。</para></param>
    /// <returns>The readable LUNs ordered by number plus the LUNs that were skipped, or <see langword="null"/> when the
    /// scan stopped early and the caller has to discard the partial result.
    /// <para>按编号排序的可读 LUN 与跳过的 LUN；扫描提前结束时为 <see langword="null"/>，调用方必须丢弃部分结果。</para></returns>
    internal static async Task<EdlLunScan?> ScanLunSnapshotsAsync(FirehoseProtocol firehose,
        ulong? partitionEntryLba, uint? partitionEntryCount, uint? partitionEntrySize,
        CancellationToken cancellationToken, int? partitionEntryOverridesLun = null)
    {
        ArgumentNullException.ThrowIfNull(firehose);
        var snapshots = new List<FirehoseGptSnapshot>(ScannedLunCount);
        var skipped = new List<EdlSkippedLun>();
        for (var candidate = 0; candidate < ScannedLunCount; candidate++)
        {
            cancellationToken.ThrowIfCancellationRequested();
            var scoped = partitionEntryOverridesLun is null || partitionEntryOverridesLun == candidate;
            FirehoseGptSnapshot scanned;
            try
            {
                scanned = await firehose.ReadGptWithPartitionEntryOverridesAsync(candidate,
                    scoped ? partitionEntryLba : null, scoped ? partitionEntryCount : null,
                    scoped ? partitionEntrySize : null, cancellationToken).ConfigureAwait(false);
            }
            catch (Exception failure) when (failure is not OperationCanceledException
                and not ObjectDisposedException)
            {
                skipped.Add(new EdlSkippedLun(candidate, failure));
                if (!IsLunSkippable(failure))
                {
                    return null;
                }

                continue;
            }

            snapshots.Add(scanned);
        }

        return new EdlLunScan(snapshots, skipped);
    }

    /// <summary>
    /// Whether one LUN's failure leaves the rest of the enumeration readable: a target that rejects a region, reports no
    /// usable geometry for it or answers with a protocol error still holds its link, so the next LUN number is worth
    /// asking for. A lost link ends the scan because every later number would report the same failure.
    /// <para>某个 LUN 的失败是否仍允许继续枚举：目标拒绝该区域、未报出可用几何或给出协议错误时链路仍在，因此下一个
    /// LUN 编号仍值得查询。链路丢失会结束扫描，因为后续每个编号都只会报同一种失败。</para>
    /// </summary>
    /// <param name="failure">The observed failure. <para>观测到的失败。</para></param>
    /// <returns><see langword="true"/> when the scan continues. <para>继续扫描时为 <see langword="true"/>。</para></returns>
    private static bool IsLunSkippable(Exception failure) =>
        EdlFailureClassification.Classify(failure) != EdlFailureKind.ConnectionLost;


    /// <summary>
    /// Converts one device-GPT entry into a rawprogram-shaped entry so the existing entry-driven
    /// erase, readback and manifest flows can reuse it.
    /// <para>把设备 GPT 中的一项转成 rawprogram 形状的条目，供既有按条目流程（擦除、回读、清单生成）复用。</para>
    /// </summary>
    /// <param name="snapshot">The GPT snapshot owning the partition. <para>持有该分区的 GPT 快照。</para></param>
    /// <param name="partitionName">The partition name to convert. <para>要转换的分区名。</para></param>
    /// <returns>The rawprogram-shaped entry. <para>rawprogram 形状的条目。</para></returns>
    internal static RawProgramEntry ResolveEntry(FirehoseGptSnapshot snapshot, string partitionName)
    {
        var entry = snapshot.Table.FindPartition(partitionName);
        var sectors = checked((long)(entry.LastLba - entry.FirstLba + 1UL));
        return new RawProgramEntry
        {
            Label = partitionName,
            Filename = partitionName,
            StartSector = checked((long)entry.FirstLba).ToString(System.Globalization.CultureInfo.InvariantCulture),
            NumPartitionSectors = sectors,
            PhysicalPartitionNumber = snapshot.Geometry.PhysicalPartitionNumber,
            SectorSizeInBytes = snapshot.Geometry.SectorSize
        };
    }

    /// <summary>
    /// Writes a raw image into the named partition, located across LUNs when no LUN is given.
    /// <para>把镜像写入按名定位的分区；LUN 为空时按名跨 LUN 扫描定位。</para>
    /// </summary>
    /// <param name="device">The target EDL device. <para>目标 EDL 设备。</para></param>
    /// <param name="partition">The partition name to flash. <para>要刷写的分区名。</para></param>
    /// <param name="imagePath">Full path of the image file. <para>镜像文件完整路径。</para></param>
    /// <param name="verify">Whether to verify after programming. <para>编程后是否校验。</para></param>
    /// <param name="progress">Optional flash progress reporter. <para>可选的刷写进度报告器。</para></param>
    /// <param name="ct">Cancellation token. <para>取消令牌。</para></param>
    /// <param name="programmerPath">Optional programmer override path. <para>可选的编程器覆盖路径。</para></param>
    /// <param name="initialization">Optional session authentication options. <para>可选的会话认证选项。</para></param>
    /// <param name="lun">The explicit LUN; null scans by name. <para>显式 LUN；为空时按名扫描。</para></param>
    /// <returns>The flash result. <para>刷写结果。</para></returns>
    internal static async Task<FlashResult> FlashAsync(DeviceTarget device, string partition, string imagePath,
        bool verify, IProgress<FlashProgress>? progress, CancellationToken ct, string? programmerPath = null,
        EdlInitializationOptions? initialization = null, int? lun = null)
    {
        if (!File.Exists(imagePath))
        {
            throw new FileNotFoundException($"Image file not found: {imagePath}", imagePath);
        }

        progress?.Report(new FlashProgress(partition, 0, "Reading the device partition table... 正在读取设备分区表..."));
        return await App.DeviceMonitor.RunEdlAsync(device.Endpoint, async session =>
        {
            await EdlMaintenanceOperations.InitializeSessionAsync(session, programmerPath, initialization, null, ct).ConfigureAwait(false);
            if (session.Backend == EdlDownloadBackend.StreamDload && session.Streaming is { } streaming)
            {
                var entries = await EdlStreamingFlashService.ReadPartitionTableAsync(streaming,
                    StreamingPartitionTableAddress, ct).ConfigureAwait(false);
                var entry = EdlStreamingFlashService.ResolvePartition(entries, partition)
                    ?? throw new InvalidOperationException(
                        $"The Streaming DLOAD backend reported no partition named '{partition}'. 流式后端未上报名为 '{partition}' 的分区。");
                return await EdlStreamingFlashService.FlashAsync(streaming, entry, imagePath, progress, ct)
                    .ConfigureAwait(false);
            }

            var firehose = session.Firehose
                ?? throw new InvalidOperationException("EDL session has no Firehose protocol instance.");
            var (snapshot, partitionEntry) = await EdlMaintenanceOperations.ResolvePartitionSnapshotAsync(firehose, partition, lun, ct)
                .ConfigureAwait(false);
            progress?.Report(new FlashProgress(partition, 30,
                $"Flashing {partition} at LBA {partitionEntry.FirstLba}... 正在刷入 {partition}..."));
            var result = await firehose.ProgramRawPartitionFromFileAsync(snapshot, partition, imagePath,
                verify: verify, cancellationToken: ct).ConfigureAwait(false);
            progress?.Report(new FlashProgress(partition, 100, "Program complete. 编程完成。"));
            return new FlashResult
            {
                Success = true,
                Summary = $"EDL partition '{partition}' programmed from the device GPT " +
                    $"(LUN {snapshot.Geometry.PhysicalPartitionNumber}, LBA {partitionEntry.FirstLba}, " +
                    $"{result.AcknowledgedBytes} bytes, verified {result.VerifiedBytes}). " +
                    $"已按设备 GPT 写入分区 '{partition}'。"
            };
        }, ct).ConfigureAwait(false);
    }

    /// <summary>
    /// Erases the named partition using its reported range, located across LUNs when no LUN is given.
    /// <para>按分区上报的范围擦除该分区；LUN 为空时按名跨 LUN 扫描定位。</para>
    /// </summary>
    /// <param name="device">The target EDL device. <para>目标 EDL 设备。</para></param>
    /// <param name="partition">The partition name to erase. <para>要擦除的分区名。</para></param>
    /// <param name="progress">Optional flash progress reporter. <para>可选的刷写进度报告器。</para></param>
    /// <param name="ct">Cancellation token. <para>取消令牌。</para></param>
    /// <param name="programmerPath">Optional programmer override path. <para>可选的编程器覆盖路径。</para></param>
    /// <param name="initialization">Optional session authentication options. <para>可选的会话认证选项。</para></param>
    /// <param name="lun">The explicit LUN; null scans by name. <para>显式 LUN；为空时按名扫描。</para></param>
    /// <returns>The erase result. <para>擦除结果。</para></returns>
    internal static async Task<FlashResult> EraseAsync(DeviceTarget device, string partition,
        IProgress<FlashProgress>? progress, CancellationToken ct, string? programmerPath = null,
        EdlInitializationOptions? initialization = null, int? lun = null)
    {
        progress?.Report(new FlashProgress(partition, 0, "Reading the device partition table... 正在读取设备分区表..."));
        var outcome = await App.DeviceMonitor.RunEdlAsync(device.Endpoint, session =>
            EdlMaintenanceOperations.ErasePartitionAsync(session, partition, programmerPath, initialization, lun,
                EdlMaintenanceProgressBridge.Relay(progress), ct), ct).ConfigureAwait(false);
        return new FlashResult { Success = outcome.Success, Summary = outcome.Summary };
    }

    /// <summary>
    /// Resolves the partitions named exactly <c>userdata</c> and <c>metadata</c> against the device's
    /// own GPT and erases each one whole; absent partitions are skipped and listed in the summary.
    /// <para>按设备自身 GPT 精确解析名为 <c>userdata</c> 与 <c>metadata</c> 的分区并整区擦除；
    /// 缺失的分区被跳过并在摘要中列出。</para>
    /// </summary>
    /// <param name="device">The target EDL device. <para>目标 EDL 设备。</para></param>
    /// <param name="progress">Phase progress. <para>阶段进度。</para></param>
    /// <param name="ct">Cancellation token. <para>取消令牌。</para></param>
    /// <param name="programmerPath">Optional programmer override path. <para>可选的编程器覆盖路径。</para></param>
    /// <param name="initialization">Optional session authentication options. <para>可选的会话认证选项。</para></param>
    /// <returns>The erase result whose summary lists the erased and the skipped partitions.
    /// <para>擦除结果，摘要列出已擦除与被跳过的分区。</para></returns>
    internal static async Task<FlashResult> FactoryResetAsync(DeviceTarget device,
        IProgress<FlashProgress>? progress, CancellationToken ct, string? programmerPath = null,
        EdlInitializationOptions? initialization = null)
    {
        progress?.Report(new FlashProgress("factory-reset", 0,
            "Reading the device partition tables... 正在读取设备分区表..."));
        var outcome = await App.DeviceMonitor.RunEdlAsync(device.Endpoint, session =>
            EdlMaintenanceOperations.FactoryResetAsync(session, programmerPath, initialization,
                EdlMaintenanceProgressBridge.Relay(progress), ct), ct).ConfigureAwait(false);
        return new FlashResult { Success = outcome.Success, Summary = outcome.Summary };
    }

    /// <summary>
    /// Copies the named partition to a file, published atomically by the protocol; located across LUNs
    /// when no LUN is given.
    /// <para>把按名定位的分区复制到文件，由协议层原子发布；LUN 为空时按名跨 LUN 扫描定位。</para>
    /// </summary>
    /// <param name="device">The target EDL device. <para>目标 EDL 设备。</para></param>
    /// <param name="partition">The partition name to back up. <para>要备份的分区名。</para></param>
    /// <param name="outPath">Full path of the output file. <para>落盘文件完整路径。</para></param>
    /// <param name="progress">Optional backup progress reporter. <para>可选的备份进度报告器。</para></param>
    /// <param name="ct">Cancellation token. <para>取消令牌。</para></param>
    /// <param name="programmerPath">Optional programmer override path. <para>可选的编程器覆盖路径。</para></param>
    /// <param name="initialization">Optional session authentication options. <para>可选的会话认证选项。</para></param>
    /// <param name="lun">The explicit LUN; null scans by name. <para>显式 LUN；为空时按名扫描。</para></param>
    /// <returns>The backup result. <para>备份结果。</para></returns>
    internal static async Task<BackupResult> BackupAsync(DeviceTarget device, string partition, string outPath,
        IProgress<BackupProgress>? progress, CancellationToken ct, string? programmerPath = null,
        EdlInitializationOptions? initialization = null, int? lun = null)
    {
        progress?.Report(new BackupProgress(partition, 0, "Reading the device partition table... 正在读取设备分区表..."));
        await App.DeviceMonitor.RunEdlAsync(device.Endpoint, async session =>
        {
            await EdlMaintenanceOperations.InitializeSessionAsync(session, programmerPath, initialization, null, ct).ConfigureAwait(false);
            if (session.Backend == EdlDownloadBackend.StreamDload && session.Streaming is { } streaming)
            {
                var entries = await EdlStreamingFlashService.ReadPartitionTableAsync(streaming,
                    StreamingPartitionTableAddress, ct).ConfigureAwait(false);
                var streamEntry = EdlStreamingFlashService.ResolvePartition(entries, partition)
                    ?? throw new InvalidOperationException(
                        $"The Streaming DLOAD backend reported no partition named '{partition}'. 流式后端未上报名为 '{partition}' 的分区。");
                await EdlStreamingFlashService.BackupAsync(streaming, streamEntry, outPath, progress, ct)
                    .ConfigureAwait(false);
                return true;
            }

            var firehose = session.Firehose
                ?? throw new InvalidOperationException("EDL session has no Firehose protocol instance.");
            var (snapshot, entry) = await EdlMaintenanceOperations.ResolvePartitionSnapshotAsync(firehose, partition, lun, ct)
                .ConfigureAwait(false);
            progress?.Report(new BackupProgress(partition, 10,
                $"Reading {entry.ByteLength / snapshot.Geometry.SectorSize} sectors of {partition}... 正在读取 {partition}..."));
            await firehose.ReadPartitionToFileAsync(snapshot, partition, outPath, cancellationToken: ct)
                .ConfigureAwait(false);
            progress?.Report(new BackupProgress(partition, 100, "Backup complete. 备份完成。"));
            return true;
        }, ct).ConfigureAwait(false);
        return new BackupResult
        {
            Success = true,
            Summary = $"Backed up partition '{partition}' to '{outPath}' using the device GPT. 已按设备 GPT 备份该分区。"
        };
    }

    /// <summary>
    /// Re-programs the primary and backup metadata extents of the device's own current GPT to repair
    /// a damaged backup table without touching partition payloads or accepting an external table.
    /// <para>把设备自身当前 GPT 的主、备元数据范围重新写回，用于修复被破坏的备份表；
    /// 不触碰分区数据，也不接受外部提供的表。</para>
    /// </summary>
    /// <param name="device">The target EDL device. <para>目标 EDL 设备。</para></param>
    /// <param name="confirmed">True when the partition-table rewrite was explicitly confirmed. <para>重写分区表已获显式确认时为 true。</para></param>
    /// <param name="progress">Phase progress. <para>阶段进度。</para></param>
    /// <param name="ct">Cancellation token. <para>取消令牌。</para></param>
    /// <param name="programmerPath">Optional programmer override path. <para>可选的编程器覆盖路径。</para></param>
    /// <param name="initialization">Optional session authentication options. <para>可选的会话认证选项。</para></param>
    /// <param name="physicalPartition">The physical partition (LUN) whose table is repaired; zero when none is selected. <para>要修复的物理分区号（LUN）；未选择时按 0。</para></param>
    /// <returns>The program result. <para>写入结果。</para></returns>
    /// <exception cref="ArgumentOutOfRangeException">The selected LUN is negative. <para>所选 LUN 为负数。</para></exception>
    /// <exception cref="InvalidOperationException">The write was not confirmed, or the session has no Firehose protocol instance. <para>未确认写入，或会话缺少 Firehose 实例。</para></exception>
    internal static async Task<FlashResult> RepairGptAsync(DeviceTarget device, bool confirmed,
        IProgress<FlashProgress>? progress, CancellationToken ct, string? programmerPath = null,
        EdlInitializationOptions? initialization = null, int physicalPartition = 0)
    {
        var outcome = await App.DeviceMonitor.RunEdlAsync(device.Endpoint, session =>
            EdlMaintenanceOperations.RepairGptAsync(session, confirmed, programmerPath, initialization,
                physicalPartition, EdlMaintenanceProgressBridge.Relay(progress), ct), ct).ConfigureAwait(false);
        return new FlashResult { Success = outcome.Success, Summary = outcome.Summary };
    }
}

internal static class EdlMaintenanceProgressBridge
{
    /// <summary>
    /// Wraps the reporter, or returns <see langword="null"/> when none was supplied.
    /// <para>包装进度报告器；未提供时返回 <see langword="null"/>。</para>
    /// </summary>
    /// <param name="progress">The host reporter, possibly <see langword="null"/>.
    /// <para>宿主进度报告器，可以为 <see langword="null"/>。</para></param>
    /// <returns>The relay, or <see langword="null"/>. <para>中继；或为 <see langword="null"/>。</para></returns>
    internal static IProgress<EdlMaintenanceProgress>? Relay(IProgress<FlashProgress>? progress)
        => progress is { } sink
            ? new EdlMaintenanceProgressRelay(value =>
                sink.Report(new FlashProgress(value.Partition, value.Percent, value.Status,
                    value.BytesCompleted, value.TotalBytes)))
            : null;
}