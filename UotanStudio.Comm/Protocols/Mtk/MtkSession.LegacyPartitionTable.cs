using UotanStudio.Firmware.Formats.Gpt;
using UotanStudio.Firmware.Formats.MtkBootRom;
using UotanStudio.Firmware.Formats.PartitionTable;

namespace UotanStudio.Comm.Protocols.Mtk;

public sealed partial class MtkSession
{
    private const int LegacyTableProbeBytes = 1024;
    private const int LegacyTableProbeTimeoutMs = 60000;
    private const int LegacyTableScanChunkBytes = 1024 * 1024;
    private const int LegacyTableScanLimitBytes = 32 * 1024 * 1024;
    private const long LegacyTableFixedOffset = 0x380000;

    /// <summary>
    /// Reads the partition table of one Legacy region, detecting whether the region prefixes its table with a
    /// MediaTek layout header and whether the table itself is a UEFI GPT or a classic MBR.
    /// <para>读取一个 Legacy 区域的分区表，并判别该区域是否在分区表之前放置联发科布局头，以及表本身是 UEFI GPT 还是
    /// 经典 MBR。</para>
    /// </summary>
    /// <remarks>
    /// The device exposes eight physical regions and only the user area normally carries a partition table; the two
    /// boot areas instead begin with a <c>BRLYT</c> layout header, so reading a table from one of them is reported as a
    /// detected header with an unrecognised table rather than as a parse failure. Detection reads two sectors from the
    /// region start, which is enough to see both the prefixed header and a GPT header at LBA 1; when the header
    /// declares a table further in, a second probe is taken at that offset instead of the whole prefix being buffered.
    /// A region without a layout header whose start carries no table is then searched forwards through a bounded head
    /// window, because some media leave erased space ahead of the table: the user area of such a device can begin with
    /// megabytes of zeroes before its MBR. Every candidate is validated by <see cref="PartitionTableScanner"/> rather
    /// than by a bare signature test, so stray <c>EFI PART</c> text inside payload data never becomes a table. The
    /// chosen reader then performs its own validated reads. Nothing is written, guessed or repaired.
    /// <para>设备暴露八个物理区域，通常只有用户区承载分区表；两块引导区则以 <c>BRLYT</c> 布局头开始，因此从其中读取
    /// 分区表会被如实报告为“已识别头部、表未识别”，而不是解析失败。检测从区域起始处读取两个扇区，足以同时看到前置头部与
    /// LBA 1 上的 GPT 头部；当头部声明的表位置更靠后时，在该偏移处重新探测，而不是缓冲整个前缀。对于没有布局头、起始处
    /// 也没有分区表的区域，随后会在这个区域的有界头部窗口内向前搜索，因为部分介质会在分区表之前留下擦除空间：这类设备的
    /// 用户区开头可能有数兆字节的全零，之后才是它的 MBR。每个候选都由 <see cref="PartitionTableScanner"/> 校验而不是仅凭
    /// 签名判断，因此负载数据中零散的 <c>EFI PART</c> 文本永远不会被当成分区表。随后由选定的读取器执行各自带校验的读取。
    /// 不写入、不猜测、不修复。</para>
    /// </remarks>
    /// <param name="partitionId">Explicit discovered Legacy physical region, not a GPT entry index.
    /// <para>显式指定的已发现 Legacy 物理区域，不是 GPT 条目索引。</para></param>
    /// <param name="cancellationToken">Cancellation propagated to every storage exchange.
    /// <para>取消信号会传播到每一次存储交换。</para></param>
    /// <returns>The observation, including the resolved table offset, the detected layout header, and either the GPT or the MBR payload.
    /// <para>该观测，含已解析的表偏移、检测到的布局头，以及 GPT 或 MBR 负载之一。</para></returns>
    /// <exception cref="InvalidOperationException">Storage is not ready, has not been discovered, or <paramref name="partitionId"/> is not a discovered region.
    /// <para>存储未就绪、尚未发现，或 <paramref name="partitionId"/> 不是已发现的区域。</para></exception>
    /// <exception cref="InvalidDataException">No recognised partition table was found in the region.
    /// <para>区域内未找到可识别的分区表。</para></exception>
    /// <exception cref="NotSupportedException">NOR/NAND page geometry does not define a block-device layout.
    /// <para>NOR/NAND 页几何信息未定义块设备布局。</para></exception>
    /// <exception cref="MtkProtocolException">A storage exchange faulted the session.
    /// <para>某次存储交换使会话进入 fault 状态。</para></exception>
    /// <exception cref="OperationCanceledException">The caller cancelled at any cooperative point.
    /// <para>调用方在任一协作点取消。</para></exception>
    /// <exception cref="ObjectDisposedException">The session is disposed.
    /// <para>会话已被释放。</para></exception>
    public async Task<MtkLegacyPartitionTableSnapshot> ReadLegacyPartitionTableAsync(byte partitionId,
        CancellationToken cancellationToken = default)
    {
        await _operation.WaitAsync(cancellationToken).ConfigureAwait(false);
        try
        {
            return await ReadLegacyPartitionTableOwnedAsync(partitionId, cancellationToken).ConfigureAwait(false);
        }
        finally
        {
            _operation.Release();
        }
    }

    /// <summary>
    /// Discovers one Legacy region's partition table through the complete read-only chain: GPT or MBR at the
    /// region head or a bounded forward window, then an on-disk PMT at the tail, then the Legacy DA 0xA5 PMT
    /// response for the user region.
    /// <para>通过完整的只读链路发现某个 Legacy 区域的分区表：区域头部或有界前向窗口中的 GPT/MBR，随后尾部磁盘 PMT，
    /// 最后用户区的 Legacy DA 0xA5 PMT 应答。</para>
    /// </summary>
    /// <remarks>
    /// Every source performs its own strict validation, so a signature match inside payload data never becomes a
    /// table. The DA 0xA5 request is only issued when the GPT/MBR and on-disk PMT probes both fail, and a DA that
    /// does not implement it is reported honestly rather than treated as an empty disk. Nothing is written or
    /// repaired.
    /// <para>每个来源都执行各自的严格校验，因此负载数据中偶然出现的签名不会成为分区表。仅当 GPT/MBR 与尾部磁盘 PMT
    /// 探测都失败时才发出 DA 0xA5 请求；不支持该命令的 DA 会被如实上报，而不是当成空盘。不写入、不修复。</para>
    /// </remarks>
    /// <param name="partitionId">Explicit discovered Legacy physical region, normally <see cref="MtkLegacyEmmcRegion.User"/>.
    /// <para>显式指定的已发现 Legacy 物理区域，通常为 <see cref="MtkLegacyEmmcRegion.User"/>。</para></param>
    /// <param name="cancellationToken">Cancellation propagated to every storage exchange.
    /// <para>取消信号会传播到每一次存储交换。</para></param>
    /// <returns>The first validated partition-table observation, naming the source that supplied it.
    /// <para>首个通过校验的分区表观测，并标明其来源。</para></returns>
    /// <exception cref="InvalidOperationException">Storage is not ready, has not been discovered, or <paramref name="partitionId"/> is not a discovered region.
    /// <para>存储未就绪、尚未发现，或 <paramref name="partitionId"/> 不是已发现的区域。</para></exception>
    /// <exception cref="InvalidDataException">No recognised partition table was found by any source.
    /// <para>所有来源均未找到可识别的分区表。</para></exception>
    /// <exception cref="NotSupportedException">NOR/NAND page geometry does not define a block-device layout.
    /// <para>NOR/NAND 页几何信息未定义块设备布局。</para></exception>
    /// <exception cref="MtkProtocolException">A storage exchange faulted the session.
    /// <para>某次存储交换使会话进入 fault 状态。</para></exception>
    public async Task<MtkLegacyPartitionDiscovery> DiscoverLegacyPartitionTableAsync(byte partitionId,
        CancellationToken cancellationToken = default)
    {
        await _operation.WaitAsync(cancellationToken).ConfigureAwait(false);
        try
        {
            var failures = new List<string>();
            try
            {
                var table = await ReadLegacyPartitionTableOwnedAsync(partitionId, cancellationToken)
                    .ConfigureAwait(false);
                var kind = table.Kind == PartitionTableKind.Gpt
                    ? MtkPartitionDiscoveryKind.Gpt
                    : MtkPartitionDiscoveryKind.Mbr;
                return new MtkLegacyPartitionDiscovery(kind, partitionId, table.TableOffset, table, null);
            }
            catch (InvalidDataException error)
            {
                failures.Add("GPT/MBR: " + error.Message);
            }

            try
            {
                var gpt = await ReadLegacyGptBackupAtOwnedAsync(partitionId, 0, cancellationToken)
                    .ConfigureAwait(false);
                var table = new MtkLegacyPartitionTableSnapshot(LegacyStorage!, partitionId, 0,
                    MtkBromLayoutHeader.None, PartitionTableKind.Gpt, gpt, null);
                return new MtkLegacyPartitionDiscovery(MtkPartitionDiscoveryKind.GptBackup, partitionId, 0,
                    table, null);
            }
            catch (Exception error) when (error is InvalidDataException or ArgumentOutOfRangeException)
            {
                failures.Add("GPT backup: " + error.Message);
            }

            try
            {
                var (pmt, offset) = await ReadLegacyDiskPmtOwnedAsync(partitionId, cancellationToken)
                    .ConfigureAwait(false);
                return new MtkLegacyPartitionDiscovery(MtkPartitionDiscoveryKind.DiskPmt, partitionId, offset,
                    null, pmt);
            }
            catch (InvalidDataException error)
            {
                failures.Add("disk PMT: " + error.Message);
            }

            if (partitionId == MtkLegacyEmmcRegion.User)
            {
                try
                {
                    var pmt = await ReadLegacyDaPmtOwnedAsync(cancellationToken).ConfigureAwait(false);
                    return new MtkLegacyPartitionDiscovery(MtkPartitionDiscoveryKind.DaPmt, partitionId, -1,
                        null, pmt);
                }
                catch (InvalidDataException error)
                {
                    failures.Add("DA PMT: " + error.Message);
                }
            }

            throw new InvalidDataException(
                "No recognised partition table was found in region " + MtkLegacyEmmcRegion.Describe(partitionId) +
                ": " + string.Join(" | ", failures));
        }
        finally
        {
            _operation.Release();
        }
    }

    private async Task<MtkLegacyPartitionTableSnapshot> ReadLegacyPartitionTableOwnedAsync(byte partitionId,
        CancellationToken cancellationToken)
    {
        RequireState(MtkSessionState.LegacyStorageReady);
        cancellationToken.ThrowIfCancellationRequested();
        var storage = LegacyStorage ?? throw new InvalidOperationException("Legacy storage has not been discovered.");
        if (storage.Kind is MtkXFlashStorageKind.Nor or MtkXFlashStorageKind.Nand)
        {
            throw new NotSupportedException("Raw flash page geometry does not define a GPT or MBR block-device layout.");
        }

        var region = storage.Regions.Single(candidate => candidate.PartitionId == partitionId);
        storage.ValidateRange(partitionId, 0, LegacyTableProbeBytes);
        var probe = new byte[LegacyTableProbeBytes];
        await ReadLegacyProbeOwnedAsync(partitionId, 0, probe, cancellationToken).ConfigureAwait(false);

        var layoutHeader = MtkBromLayoutHeader.TryParse(probe, out var header) ? header : MtkBromLayoutHeader.None;
        var tableOffset = layoutHeader.IsRecognized ? layoutHeader.HeaderSize : 0L;
        if (layoutHeader.IsRecognized)
        {
            if (tableOffset <= 0 || tableOffset + LegacyTableProbeBytes > region.CapacityBytes)
            {
                throw new InvalidDataException(
                    "The MediaTek layout header at region " + MtkLegacyEmmcRegion.Describe(partitionId) +
                    " declares a header size of " + layoutHeader.HeaderSize +
                    " bytes, which leaves no room for a partition table.");
            }

            if (tableOffset >= probe.Length)
            {
                probe = new byte[LegacyTableProbeBytes];
                await ReadLegacyProbeOwnedAsync(partitionId, tableOffset, probe, cancellationToken)
                    .ConfigureAwait(false);
            }
            else
            {
                probe = probe.AsSpan((int)tableOffset).ToArray();
            }
        }

        byte[]? tableWindow = null;
        long tableWindowOffset = 0;
        if (!PartitionTableProbe.TryDetect(probe, out var kind))
        {
            var scanned = await TryScanLegacyTableAsync(partitionId, region, storage, probe, tableOffset,
                cancellationToken).ConfigureAwait(false);
            if (!scanned.Found)
            {
                throw new InvalidDataException(
                    BuildUnrecognizedTableMessage(partitionId, layoutHeader, tableOffset, scanned.ScannedBytes));
            }

            tableOffset = scanned.TableOffset;
            kind = scanned.Kind;
            tableWindow = scanned.Window;
            tableWindowOffset = scanned.WindowOffset;
        }

        switch (kind)
        {
            case PartitionTableKind.Gpt:
                {
                    var gpt = await ReadLegacyGptAtOwnedAsync(partitionId, region, tableOffset, cancellationToken)
                        .ConfigureAwait(false);
                    ThrowIfDisposed();
                    return new MtkLegacyPartitionTableSnapshot(storage, partitionId, tableOffset, layoutHeader,
                        PartitionTableKind.Gpt, gpt, null);
                }

            case PartitionTableKind.Mbr:
                {
                    var mbr = await ReadLegacyMbrOwnedAsync(partitionId, tableOffset, tableWindow,
                        tableWindowOffset, cancellationToken).ConfigureAwait(false);
                    ThrowIfDisposed();
                    return new MtkLegacyPartitionTableSnapshot(storage, partitionId, tableOffset, layoutHeader,
                        PartitionTableKind.Mbr, null, mbr);
                }

            default:
                throw new InvalidDataException(
                    BuildUnrecognizedTableMessage(partitionId, layoutHeader, tableOffset, LegacyTableProbeBytes));
        }
    }

    private async Task<(bool Found, long TableOffset, PartitionTableKind Kind, long ScannedBytes,
        byte[]? Window, long WindowOffset)>
        TryScanLegacyTableAsync(byte partitionId, MtkLegacyStorageRegion region,
        MtkLegacyStorageInfo storage, byte[] head, long tableOffset, CancellationToken cancellationToken)
    {
        if (head.Length < PartitionTableScanner.SectorSize)
        {
            return (false, 0, PartitionTableKind.Unknown, 0, null, 0);
        }

        if (PartitionTableScanner.TryFind(head, tableOffset, region.CapacityBytes, out var found, out var kind))
        {
            return (true, found, kind, head.Length, head, tableOffset);
        }

        var limit = Math.Min(region.CapacityBytes, tableOffset + LegacyTableScanLimitBytes);
        if (LegacyTableFixedOffset >= tableOffset + head.Length
            && LegacyTableFixedOffset + LegacyTableProbeBytes <= limit
            && LegacyTableFixedOffset + LegacyTableProbeBytes <= region.CapacityBytes)
        {
            var fixedProbe = new byte[LegacyTableProbeBytes];
            await ReadLegacyProbeOwnedAsync(partitionId, LegacyTableFixedOffset, fixedProbe, cancellationToken)
                .ConfigureAwait(false);
            if (PartitionTableScanner.TryFind(fixedProbe, LegacyTableFixedOffset, region.CapacityBytes,
                    out found, out kind))
            {
                return (true, found, kind, LegacyTableFixedOffset + LegacyTableProbeBytes - tableOffset,
                    fixedProbe, LegacyTableFixedOffset);
            }
        }

        var chunk = new byte[LegacyTableScanChunkBytes];
        var cursor = tableOffset + head.Length;
        while (cursor + LegacyTableScanChunkBytes <= limit)
        {
            cancellationToken.ThrowIfCancellationRequested();
            storage.ValidateRange(partitionId, cursor, LegacyTableScanChunkBytes);
            await ReadLegacyProbeOwnedAsync(partitionId, cursor, chunk, cancellationToken).ConfigureAwait(false);
            if (PartitionTableScanner.TryFind(chunk, cursor, region.CapacityBytes, out found, out kind))
            {
                return (true, found, kind, cursor + LegacyTableScanChunkBytes - tableOffset,
                    (byte[])chunk.Clone(), cursor);
            }

            cursor += LegacyTableScanChunkBytes;
        }

        return (false, 0, PartitionTableKind.Unknown, cursor - tableOffset, null, 0);
    }

    private async Task<GptTable> ReadLegacyGptAtOwnedAsync(byte partitionId, MtkLegacyStorageRegion region,
        long tableOffset, CancellationToken cancellationToken)
    {
        return await GptReader.ReadAsync(ReadBlocksAsync, LegacyGptBlockSize,
            (ulong)((region.CapacityBytes - tableOffset) / LegacyGptBlockSize), cancellationToken)
            .ConfigureAwait(false);

        async ValueTask ReadBlocksAsync(long offset, Memory<byte> destination, CancellationToken token)
        {
            using var output = new UotanStudio.Comm.Protocols.Common.FixedBufferWriteStream(destination);
            await TransferLegacyStorageOwnedAsync(false, partitionId, checked(tableOffset + offset),
                destination.Length, output, LegacyGptReadTimeoutMs, null, token, nor: false).ConfigureAwait(false);
            if (output.Written != destination.Length)
            {
                throw new InvalidDataException("The Legacy GPT block read was incomplete.");
            }
        }
    }

    private async Task<GptTable> ReadLegacyGptBackupAtOwnedAsync(byte partitionId, long tableOffset,
        CancellationToken cancellationToken)
    {
        RequireState(MtkSessionState.LegacyStorageReady);
        cancellationToken.ThrowIfCancellationRequested();
        var storage = LegacyStorage ?? throw new InvalidOperationException("Legacy storage has not been discovered.");
        if (storage.Kind is MtkXFlashStorageKind.Nor or MtkXFlashStorageKind.Nand)
        {
            throw new NotSupportedException("Raw flash page geometry does not define a GPT block-device layout.");
        }

        var region = storage.Regions.Single(candidate => candidate.PartitionId == partitionId);
        var blockCount = (ulong)((region.CapacityBytes - tableOffset) / LegacyGptBlockSize);
        if (blockCount < 6)
        {
            throw new InvalidDataException("The Legacy region is too small to hold a GPT backup copy.");
        }

        return await GptReader.ReadBackupCopyAsync(ReadBlocksAsync, LegacyGptBlockSize, blockCount,
                cancellationToken).ConfigureAwait(false);

        async ValueTask ReadBlocksAsync(long offset, Memory<byte> destination, CancellationToken token)
        {
            using var output = new UotanStudio.Comm.Protocols.Common.FixedBufferWriteStream(destination);
            await TransferLegacyStorageOwnedAsync(false, partitionId, checked(tableOffset + offset),
                destination.Length, output, LegacyGptReadTimeoutMs, null, token, nor: false).ConfigureAwait(false);
            if (output.Written != destination.Length)
            {
                throw new InvalidDataException("The Legacy GPT backup block read was incomplete.");
            }
        }
    }

    private async Task ReadLegacyProbeOwnedAsync(byte partitionId, long offset, byte[] destination,
        CancellationToken cancellationToken)
    {
        using var output = new UotanStudio.Comm.Protocols.Common.FixedBufferWriteStream(destination);
        await TransferLegacyStorageOwnedAsync(false, partitionId, offset, destination.Length, output,
            LegacyTableProbeTimeoutMs, null, cancellationToken, nor: false).ConfigureAwait(false);
        if (output.Written != destination.Length)
        {
            throw new InvalidDataException(
                "The Legacy partition-table probe at offset " + offset + " returned " + output.Written + " of " +
                destination.Length + " bytes.");
        }
    }

    private static string BuildUnrecognizedTableMessage(byte partitionId, MtkBromLayoutHeader layoutHeader,
        long tableOffset, long scannedBytes)
    {
        var region = MtkLegacyEmmcRegion.Describe(partitionId);
        if (layoutHeader.IsRecognized)
        {
            return "Region " + region + " starts with a MediaTek BRLYT layout header describing " +
                layoutHeader.DescribeMediaType() + " media of " + layoutHeader.TotalSize + " bytes, but the " +
                tableOffset + "-byte prefix is not followed by a recognised GPT or MBR partition table within the " +
                scannedBytes + " bytes examined. Only the user area (" + MtkLegacyEmmcRegion.User +
                ") normally carries one; boot areas hold boot images.";
        }

        return "Region " + region + " carries neither a GPT nor an MBR partition table in the " + scannedBytes +
            " bytes examined from byte offset " + tableOffset + ".";
    }
}