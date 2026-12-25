using System.Buffers.Binary;
using UotanStudio.Firmware.Formats.PartitionTable;

namespace UotanStudio.Comm.Protocols.Mtk;

public sealed partial class MtkSession
{
    private const int LegacyDaPmtTimeoutMs = 30000;
    private const int LegacyDiskPmtV1TailOffset = 0x100000;
    private const int LegacyDiskPmtV3TailOffset = 0x20000;

    /// <summary>
    /// Reads and validates a MediaTek on-disk PMT (<c>PTv1</c>/<c>MPT1</c> or <c>PTv3</c>/<c>MPT3</c>) from the
    /// tail of one Legacy region, without writing anything.
    /// <para>读取并校验一个 Legacy 区域尾部的联发科磁盘 PMT（<c>PTv1</c>/<c>MPT1</c> 或 <c>PTv3</c>/<c>MPT3</c>），
    /// 不写入任何内容。</para>
    /// </summary>
    /// <remarks>
    /// Several vendor layouts place the PMT at different offsets near the end of the user area, so a small set of
    /// bounded candidate offsets is probed in order. A candidate is accepted only after full structural validation:
    /// signatures, version, trailer magic for v1, printable names, positive non-overlapping ranges and region
    /// capacity. The DA's read packet length may be smaller than one PMT block, so the owned probe reader handles
    /// chunking through the normal storage transfer path.
    /// <para>不同厂商布局把 PMT 放在用户区末尾的不同偏移处，因此按序探测一小组有界的候选偏移。候选只有通过完整结构校验
    /// 才会被接受：签名、版本、v1 尾部魔数、可打印名称、正数不重叠区间及区域容量。DA 的读包长可能小于一个 PMT 块，
    /// 因此探测读取器通过常规存储传输路径处理分块。</para>
    /// </remarks>
    /// <param name="partitionId">Explicit discovered Legacy physical region, normally <see cref="MtkLegacyEmmcRegion.User"/>.
    /// <para>显式指定的已发现 Legacy 物理区域，通常为 <see cref="MtkLegacyEmmcRegion.User"/>。</para></param>
    /// <param name="cancellationToken">Cancellation propagated to every storage exchange.
    /// <para>取消信号会传播到每一次存储交换。</para></param>
    /// <returns>The validated disk PMT snapshot. <para>通过校验的磁盘 PMT 快照。</para></returns>
    /// <exception cref="InvalidOperationException">Storage is not ready or has not been discovered.
    /// <para>存储未就绪或尚未发现。</para></exception>
    /// <exception cref="InvalidDataException">No valid disk PMT was found in the candidate tail windows.
    /// <para>候选尾部窗口内未找到有效磁盘 PMT。</para></exception>
    /// <exception cref="NotSupportedException">NOR/NAND page geometry does not define a block-device layout.
    /// <para>NOR/NAND 页几何信息未定义块设备布局。</para></exception>
    public async Task<MtkPmtTable> ReadLegacyDiskPmtAsync(byte partitionId,
        CancellationToken cancellationToken = default)
    {
        await _operation.WaitAsync(cancellationToken).ConfigureAwait(false);
        try
        {
            return (await ReadLegacyDiskPmtOwnedAsync(partitionId, cancellationToken).ConfigureAwait(false)).Pmt;
        }
        finally
        {
            _operation.Release();
        }
    }

    private async Task<(MtkPmtTable Pmt, long TableOffset)> ReadLegacyDiskPmtOwnedAsync(byte partitionId,
        CancellationToken cancellationToken)
    {
        RequireState(MtkSessionState.LegacyStorageReady);
        cancellationToken.ThrowIfCancellationRequested();
        var storage = LegacyStorage ?? throw new InvalidOperationException("Legacy storage has not been discovered.");
        if (storage.Kind is MtkXFlashStorageKind.Nor or MtkXFlashStorageKind.Nand)
        {
            throw new NotSupportedException("Raw flash page geometry does not define a PMT block-device layout.");
        }

        var region = storage.Regions.Single(candidate => candidate.PartitionId == partitionId);
        var offsets = BuildDiskPmtCandidates(region.CapacityBytes);
        var block = new byte[MtkDiskPmtReader.BlockBytes];
        foreach (var offset in offsets)
        {
            cancellationToken.ThrowIfCancellationRequested();
            await ReadLegacyProbeOwnedAsync(partitionId, offset, block, cancellationToken).ConfigureAwait(false);
            if (MtkDiskPmtReader.TryParse(block, region.CapacityBytes, out var pmt) && pmt is not null)
            {
                ThrowIfDisposed();
                return (pmt, offset);
            }
        }

        throw new InvalidDataException(
            "Region " + MtkLegacyEmmcRegion.Describe(partitionId) +
            " carries no valid PTv1/MPT1 or PTv3/MPT3 disk PMT in the " + offsets.Count +
            " bounded tail windows examined.");
    }

    private static List<long> BuildDiskPmtCandidates(long capacityBytes)
    {
        var offsets = new List<long>();
        void Add(long offset)
        {
            if (offset >= 0 && offset + MtkDiskPmtReader.BlockBytes <= capacityBytes && !offsets.Contains(offset))
            {
                offsets.Add(offset);
            }
        }

        Add(capacityBytes - LegacyDiskPmtV1TailOffset);
        Add(capacityBytes - LegacyDiskPmtV1TailOffset + MtkDiskPmtReader.BlockBytes);
        Add(capacityBytes - LegacyDiskPmtV3TailOffset);
        Add(capacityBytes - LegacyDiskPmtV3TailOffset + MtkDiskPmtReader.BlockBytes);
        Add(capacityBytes - 0x1000);
        Add(capacityBytes - 0x2000);
        return offsets;
    }

    /// <summary>
    /// Requests the partition table from a Legacy download agent with the <c>0xA5</c> command and validates its
    /// response, without writing storage.
    /// <para>通过 <c>0xA5</c> 命令向 Legacy 下载代理请求分区表并校验应答，不写入存储。</para>
    /// </summary>
    /// <remarks>
    /// The wire handshake is <c>0xA5</c> → <c>0x5A</c> + four-byte big-endian length → <c>0x5A</c> → payload →
    /// <c>0x5A</c>. A DA that does not implement the command echoes <c>0xA5</c> instead of <c>0x5A</c>; that is
    /// reported as an <see cref="InvalidDataException"/> without faulting the session, because no storage state
    /// was changed. Transport failures do fault the session so the caller reconnects before further commands.
    /// <para>线协议握手为 <c>0xA5</c> → <c>0x5A</c> + 四字节大端长度 → <c>0x5A</c> → 负载 → <c>0x5A</c>。
    /// 未实现该命令的 DA 会回显 <c>0xA5</c> 而不是 <c>0x5A</c>；此时以 <see cref="InvalidDataException"/> 如实
    /// 上报且不使会话故障，因为存储状态未被改变。传输失败会使会话故障，要求调用方重连后再继续。</para>
    /// </remarks>
    /// <param name="cancellationToken">Cancellation propagated to every exchange.
    /// <para>取消信号会传播到每一次交换。</para></param>
    /// <returns>The validated Legacy DA PMT. <para>通过校验的 Legacy DA PMT。</para></returns>
    /// <exception cref="InvalidOperationException">Storage is not ready or has not been discovered.
    /// <para>存储未就绪或尚未发现。</para></exception>
    /// <exception cref="InvalidDataException">The DA does not support the request or returned an invalid table.
    /// <para>DA 不支持该请求，或返回了无效分区表。</para></exception>
    public async Task<MtkPmtTable> ReadLegacyDaPmtAsync(CancellationToken cancellationToken = default)
    {
        await _operation.WaitAsync(cancellationToken).ConfigureAwait(false);
        try
        {
            return await ReadLegacyDaPmtOwnedAsync(cancellationToken).ConfigureAwait(false);
        }
        finally
        {
            _operation.Release();
        }
    }

    private async Task<MtkPmtTable> ReadLegacyDaPmtOwnedAsync(CancellationToken cancellationToken)
    {
        RequireState(MtkSessionState.LegacyStorageReady);
        cancellationToken.ThrowIfCancellationRequested();
        var storage = LegacyStorage ?? throw new InvalidOperationException("Legacy storage has not been discovered.");
        var user = storage.Regions.FirstOrDefault(candidate => candidate.PartitionId == MtkLegacyEmmcRegion.User)
            ?? storage.Regions.OrderByDescending(candidate => candidate.CapacityBytes).First();
        try
        {
            await WriteAsync([0xA5], LegacyDaPmtTimeoutMs, cancellationToken).ConfigureAwait(false);
            var marker = (await ReadAsync(1, LegacyDaPmtTimeoutMs, cancellationToken).ConfigureAwait(false))[0];
            if (marker != 0x5A)
            {
                throw new InvalidDataException(
                    $"The Legacy DA does not support the 0xA5 PMT request (reply marker 0x{marker:X2}; expected 0x5A).");
            }

            var lengthBytes = await ReadAsync(4, LegacyDaPmtTimeoutMs, cancellationToken).ConfigureAwait(false);
            var length = (int)BinaryPrimitives.ReadUInt32BigEndian(lengthBytes);
            if (length <= 0 || length > MtkDiskPmtReader.MaximumDaResponseBytes)
            {
                throw new InvalidDataException($"The Legacy DA PMT declares an invalid length of {length} bytes.");
            }

            await WriteAsync([0x5A], LegacyDaPmtTimeoutMs, cancellationToken).ConfigureAwait(false);
            var data = await ReadAsync(length, LegacyTableProbeTimeoutMs, cancellationToken).ConfigureAwait(false);
            await WriteAsync([0x5A], LegacyDaPmtTimeoutMs, cancellationToken).ConfigureAwait(false);
            cancellationToken.ThrowIfCancellationRequested();
            ThrowIfDisposed();
            if (!MtkDiskPmtReader.TryParseDaResponse(data, user.CapacityBytes, out var pmt) || pmt is null)
            {
                throw new InvalidDataException("The Legacy DA PMT response failed structural validation.");
            }

            return pmt;
        }
        catch (Exception exception) when (exception is not InvalidDataException)
        {
            FaultLegacy();
            throw;
        }
    }
}