using System.Buffers;
using UotanStudio.Comm.Transports.Abstractions;
using UotanStudio.Firmware.Formats.Sparse.IO;
using UotanStudio.Firmware.Formats.Sparse.Models;
using UotanStudio.Hash.Digests;

namespace UotanStudio.Comm.Protocols.Edl;

/// <summary>
/// Carries the per-chunk progress of one Firehose program transfer or verification read-back, reported after each
/// raw payload block has been accepted by the transport or read back.
/// <para>携带一次 Firehose 编程传输或校验回读的逐块进度；在传输层接受每块原始载荷或回读每块数据后上报。</para>
/// </summary>
/// <param name="EntryKey">The caller-defined entry key (for example the bundle label), or <see langword="null"/>
/// when the caller has none.
/// <para>调用方定义的条目键（例如刷写包标签）；调用方没有时为 <see langword="null"/>。</para></param>
/// <param name="Filename">The target filename metadata sent with the program command.
/// <para>随 program 命令发送的目标文件名元数据。</para></param>
/// <param name="PhysicalPartitionNumber">The physical storage region or LUN.
/// <para>物理存储区域或 LUN。</para></param>
/// <param name="BytesWritten">The cumulative bytes accepted so far, including zero padding.
/// <para>目前已累计接受的字节数，含补零。</para></param>
/// <param name="TotalBytes">The total bytes this transfer covers, including zero padding.
/// <para>本次传输覆盖的总字节数，含补零。</para></param>
public sealed record EdlProgramChunkProgress(
    string? EntryKey,
    string? Filename,
    int PhysicalPartitionNumber,
    long BytesWritten,
    long TotalBytes)
{
    /// <summary>
    /// Gets whether the progress describes a verification read-back rather than a program payload write.
    /// <para>指示该进度描述的是校验回读而不是编程负载写入。</para>
    /// </summary>
    public bool IsVerification { get; init; }
}

/// <summary>
/// Firehose protocol program, erase, patch and wipe operations.
/// <para>Firehose 协议的编程、擦除、补丁与擦写操作。</para>
/// </summary>
public sealed partial class FirehoseProtocol
{
    /// <summary>
    /// Programs (flashes) data to a partition.
    /// <para>将数据编程（刷写）到分区。</para>
    /// </summary>
    /// <param name="dataStream">The data stream to write. <para>要写入的数据流。</para></param>
    /// <param name="startSector">The starting sector. <para>起始扇区。</para></param>
    /// <param name="numSectors">The number of sectors. <para>扇区数量。</para></param>
    /// <param name="filename">The target filename. <para>目标文件名。</para></param>
    /// <param name="physicalPartition">The physical partition number. <para>物理分区编号。</para></param>
    /// <param name="cancellationToken">Cancellation token. <para>取消令牌。</para></param>
    /// <param name="chunkProgress">Optional per-chunk progress callback raised after each raw payload block
    /// is accepted; <see langword="null"/> keeps the previous silent behaviour.
    /// <para>可选的逐块进度回调；每块原始载荷被接受后触发，为 <see langword="null"/> 时保持原有的无回调行为。</para></param>
    /// <returns>The Firehose response. <para>Firehose 响应。</para></returns>
    /// <exception cref="EdlException">Thrown when the target NAKs the program. <para>目标对编程返回 NAK 时抛出。</para></exception>
    public Task<FirehoseResponse> ProgramAsync(Stream dataStream, long startSector, long numSectors, string filename = "partition.bin", int physicalPartition = 0, CancellationToken cancellationToken = default, Action<EdlProgramChunkProgress>? chunkProgress = null)
        => ProgramSerializedAsync(dataStream, new FirehoseSectorAddress(startSector, false), numSectors, filename, physicalPartition, cancellationToken, chunkProgress);

    /// <summary>Programs a constant or disk-relative sector range without buffering the complete image.
    /// <para>编程常量或磁盘相对地址的扇区范围，不缓冲完整镜像。</para></summary>
    /// <param name="dataStream">The stream containing the complete declared range.
    /// <para>包含完整声明范围的流。</para></param>
    /// <param name="startSector">A constant or NUM_DISK_SECTORS-minus-offset expression.
    /// <para>常量，或 NUM_DISK_SECTORS 减去偏移量的表达式。</para></param>
    /// <param name="numSectors">The number of sectors to write.<para>待写入的扇区数量。</para></param>
    /// <param name="filename">The target filename metadata.<para>随命令发送的目标文件名元数据。</para></param>
    /// <param name="physicalPartition">The physical storage region or LUN.
    /// <para>物理存储区域或 LUN。</para></param>
    /// <param name="cancellationToken">The operation cancellation token.<para>操作取消令牌。</para></param>
    /// <param name="chunkProgress">Optional per-chunk progress callback raised after each raw payload block
    /// is accepted; <see langword="null"/> keeps the previous silent behaviour.
    /// <para>可选的逐块进度回调；每块原始载荷被接受后触发，为 <see langword="null"/> 时保持原有的无回调行为。</para></param>
    /// <returns>The final target acknowledgement.<para>目标的最终确认响应。</para></returns>
    public Task<FirehoseResponse> ProgramAsync(Stream dataStream, string startSector, long numSectors,
        string filename = "partition.bin", int physicalPartition = 0, CancellationToken cancellationToken = default, Action<EdlProgramChunkProgress>? chunkProgress = null)
        => ProgramSerializedAsync(dataStream, FirehoseSectorAddress.Parse(startSector), numSectors, filename, physicalPartition, cancellationToken, chunkProgress);

    private async Task<FirehoseResponse> ProgramSerializedAsync(Stream dataStream, FirehoseSectorAddress startSector,
        long numSectors, string filename, int physicalPartition, CancellationToken cancellationToken,
        Action<EdlProgramChunkProgress>? chunkProgress = null)
    {
        using var operation = await EnterOperationAsync(cancellationToken).ConfigureAwait(false);
        return await ProgramCoreAsync(dataStream, startSector, numSectors, filename, physicalPartition, cancellationToken, chunkProgress)
            .ConfigureAwait(false);
    }

    /// <summary>Programs while the caller holds the operation lease.</summary>
    /// <param name="dataStream">The stream containing the complete declared range.
    /// <para>包含完整声明范围的流。</para></param>
    /// <param name="startSector">The parsed start address.<para>已解析的起始地址。</para></param>
    /// <param name="numSectors">The number of sectors to write.<para>待写入的扇区数量。</para></param>
    /// <param name="filename">The target filename metadata.<para>随命令发送的目标文件名元数据。</para></param>
    /// <param name="physicalPartition">The physical storage region or LUN.
    /// <para>物理存储区域或 LUN。</para></param>
    /// <param name="cancellationToken">The operation cancellation token.<para>操作取消令牌。</para></param>
    /// <param name="chunkProgress">Optional per-chunk progress callback raised after each raw payload block
    /// is accepted; <see langword="null"/> keeps the previous silent behaviour.
    /// <para>可选的逐块进度回调；每块原始载荷被接受后触发，为 <see langword="null"/> 时保持原有的无回调行为。</para></param>
    /// <param name="label">Optional NAND partition label carried by a <c>&lt;program&gt;</c> command; only emitted on NAND.
    /// <para>可选的 NAND 分区标签，随 <c>&lt;program&gt;</c> 命令下发；仅在 NAND 上输出。</para></param>
    /// <param name="pagesPerBlock">Optional NAND pages-per-block override from the manifest; zero falls back to the configured hint.
    /// <para>可选的清单 NAND 每块页数覆盖；为零时回退到配置的提示值。</para></param>
    /// <param name="lastSector">Optional NAND last sector from the manifest; positive values are emitted.
    /// <para>可选的清单 NAND 最后扇区；正数时输出。</para></param>
    internal async Task<FirehoseResponse> ProgramCoreAsync(Stream dataStream, FirehoseSectorAddress startSector,
        long numSectors, string filename, int physicalPartition, CancellationToken cancellationToken,
        Action<EdlProgramChunkProgress>? chunkProgress = null, string? label = null, long pagesPerBlock = 0,
        long lastSector = 0)
    {
        ThrowIfDisposed();
        _programPayloadDigest = null;
        RequireCapability(EdlFirehoseCommand.Program);
        if (dataStream == null)
        {
            throw new ArgumentNullException(nameof(dataStream));
        }

        startSector.ValidateRange(numSectors);
        var totalBytes = ValidateStorageRange(0, numSectors, physicalPartition);
        var payloadSize = GetProgramPayloadSize();
        if (!dataStream.CanRead)
        {
            throw new ArgumentException("The program source must be readable.", nameof(dataStream));
        }

        var tailPaddingBytes = 0L;
        if (dataStream.CanSeek)
        {
            var available = dataStream.Length - dataStream.Position;
            if (available < totalBytes)
            {
                try
                {
                    tailPaddingBytes = FlashProgramLength.ResolveTailPadding(available, numSectors, Configuration.SectorSize);
                }
                catch (ArgumentOutOfRangeException exception)
                {
                    throw new ArgumentException(
                        exception.Message, nameof(dataStream), exception);
                }
            }
        }

        cancellationToken.ThrowIfCancellationRequested();
        var payloadStartPosition = dataStream.CanSeek ? dataStream.Position : -1;
        using var payloadDigest = dataStream.CanSeek ? Sha256.CreateAccumulator() : null;
        var transferStarted = false;
        var payloadSent = false;
        var responseReceived = false;
        try
        {
            var nand = Configuration.StorageType == FirehoseStorageType.Nand;
            var pagesPerBlockHint = nand
                ? pagesPerBlock > 0 ? pagesPerBlock : NandPagesPerBlockHint
                : 0;
            var xml = FirehoseXmlBuilder.BuildProgram(Configuration.SectorSize, numSectors, filename, physicalPartition, startSector,
                label: nand ? label : null,
                slot: EffectiveSlot,
                pagesPerBlock: pagesPerBlockHint,
                lastSector: nand ? lastSector : 0);
            var ready = await SendCommandAndWaitResponseAsync(xml, cancellationToken,
                skipResponseAcknowledgement: Configuration.SkipResponseOnReadWrite ? SkipResponseAcknowledgement(true) : null);
            responseReceived = true;
            RequireRawMode(ready, EdlErrorCode.ProgramFailed);
            transferStarted = true;
            var outcome = await SendProgramPayloadAsync(dataStream, totalBytes, tailPaddingBytes, payloadSize, payloadDigest,
                bytesWritten => chunkProgress?.Invoke(
                    new EdlProgramChunkProgress(null, filename, physicalPartition, bytesWritten, totalBytes)),
                cancellationToken);
            if (outcome is not RawPayloadOutcome.Completed)
            {
                throw new OperationCanceledException(cancellationToken);
            }

            payloadSent = true;
            var completion = await ReceiveTransferCompletionAsync(EdlErrorCode.ProgramFailed, cancellationToken);
            if (payloadDigest is not null)
            {
                RecordProgramPayloadDigest(dataStream, startSector, numSectors, physicalPartition,
                    payloadStartPosition, payloadDigest.GetHashAndReset());
            }

            return completion;
        }
        catch (OperationCanceledException ex) when (cancellationToken.IsCancellationRequested)
        {
            if (_faulted || !transferStarted)
            {
                InvalidateTransfer("the program stopped before its raw payload reached the command boundary");
            }

            RecordFailure(ex, transferStarted, payloadSent);
            throw;
        }
        catch (Exception ex)
        {
            _faulted = payloadSent || transferStarted || !responseReceived;
            RecordFailure(ex, transferStarted, payloadSent);
            throw;
        }
    }

    /// <summary>
    /// Validates an Android sparse image before writing RAW/FILL ranges. DONT_CARE ranges
    /// advance the target address without overwriting the existing storage contents.
    /// <para>在写入 RAW/FILL 范围前先校验 Android sparse 镜像。DONT_CARE 范围仅推进目标地址，
    /// 不覆盖存储上的既有内容。</para>
    /// </summary>
    /// <param name="sparseStream">The sparse image stream (must be seekable). <para>稀疏镜像流（必须可寻址）。</para></param>
    /// <param name="startSector">The starting sector. <para>起始扇区。</para></param>
    /// <param name="filename">The target filename. <para>目标文件名。</para></param>
    /// <param name="physicalPartition">The physical partition number. <para>物理分区编号。</para></param>
    /// <param name="cancellationToken">Cancellation token. <para>取消令牌。</para></param>
    /// <param name="chunkProgress">Optional per-chunk progress callback raised after each raw payload block
    /// is accepted; <see langword="null"/> keeps the previous silent behaviour.
    /// <para>可选的逐块进度回调；每块原始载荷被接受后触发，为 <see langword="null"/> 时保持原有的无回调行为。</para></param>
    /// <returns>The Firehose response. <para>Firehose 响应。</para></returns>
    public Task<FirehoseResponse> ProgramSparseAsync(Stream sparseStream, long startSector, string filename = "sparse.img", int physicalPartition = 0, CancellationToken cancellationToken = default, Action<EdlProgramChunkProgress>? chunkProgress = null)
        => ProgramSparseCoreAsync(sparseStream, new FirehoseSectorAddress(startSector, false), filename, physicalPartition, null, cancellationToken, chunkProgress);

    /// <summary>Writes sparse data ranges to a constant or disk-relative address, preserving DONT_CARE contents.
    /// <para>将 sparse 数据范围写入常量或磁盘相对地址，保留 DONT_CARE 范围内的既有内容。</para></summary>
    /// <param name="sparseStream">The seekable, caller-owned image stream.
    /// <para>可寻址、由调用方持有的镜像流。</para></param>
    /// <param name="startSector">The target sector or NUM_DISK_SECTORS-minus-offset expression.
    /// <para>目标扇区常量，或 NUM_DISK_SECTORS 减去偏移量的表达式。</para></param>
    /// <param name="filename">The filename metadata sent with each data range.
    /// <para>随每个数据范围一同发送的文件名元数据。</para></param>
    /// <param name="physicalPartition">The physical storage region.<para>物理存储区域。</para></param>
    /// <param name="maximumSectors">Optional declared partition capacity, including skipped ranges.
    /// <para>可选的声明分区容量，包含被跳过的范围。</para></param>
    /// <param name="cancellationToken">The operation cancellation token.<para>操作取消令牌。</para></param>
    /// <param name="chunkProgress">Optional per-chunk progress callback raised after each raw payload block
    /// is accepted; <see langword="null"/> keeps the previous silent behaviour.
    /// <para>可选的逐块进度回调；每块原始载荷被接受后触发，为 <see langword="null"/> 时保持原有的无回调行为。</para></param>
    /// <returns>The last actual target acknowledgement, or a health-probe response for an all-skipped image.
    /// <para>最后一次真实的目标确认；若镜像全部被跳过，则返回健康探测响应。</para></returns>
    public Task<FirehoseResponse> ProgramSparseAsync(Stream sparseStream, string startSector, string filename = "sparse.img",
        int physicalPartition = 0, long? maximumSectors = null, CancellationToken cancellationToken = default,
        Action<EdlProgramChunkProgress>? chunkProgress = null)
        => ProgramSparseCoreAsync(sparseStream, FirehoseSectorAddress.Parse(startSector), filename, physicalPartition, maximumSectors, cancellationToken, chunkProgress);

    private async Task<FirehoseResponse> ProgramSparseCoreAsync(Stream sparseStream, FirehoseSectorAddress startSector,
        string filename, int physicalPartition, long? maximumSectors, CancellationToken cancellationToken,
        Action<EdlProgramChunkProgress>? chunkProgress = null)
    {
        using var operation = await EnterOperationAsync(cancellationToken).ConfigureAwait(false);
        return await ProgramSparseOwnedAsync(sparseStream, startSector, filename, physicalPartition,
            maximumSectors, cancellationToken, chunkProgress: chunkProgress).ConfigureAwait(false);
    }

    /// <summary>Programs sparse ranges under the caller's lease, reporting bytes only after each final ACK.</summary>
    /// <param name="sparseStream">The seekable, caller-owned image stream.
    /// <para>可寻址、由调用方持有的镜像流。</para></param>
    /// <param name="startSector">The parsed start address.<para>已解析的起始地址。</para></param>
    /// <param name="filename">The filename metadata sent with each data range.
    /// <para>随每个数据范围一同发送的文件名元数据。</para></param>
    /// <param name="physicalPartition">The physical storage region.<para>物理存储区域。</para></param>
    /// <param name="maximumSectors">Optional declared partition capacity, including skipped ranges.
    /// <para>可选的声明分区容量，包含被跳过的范围。</para></param>
    /// <param name="cancellationToken">The operation cancellation token.<para>操作取消令牌。</para></param>
    /// <param name="rangeCompleted">Optional callback invoked with the byte count of each completed range.
    /// <para>可选回调；每个范围完成时以其字节数触发。</para></param>
    /// <param name="chunkProgress">Optional per-chunk progress callback raised after each raw payload block
    /// is accepted; <see langword="null"/> keeps the previous silent behaviour.
    /// <para>可选的逐块进度回调；每块原始载荷被接受后触发，为 <see langword="null"/> 时保持原有的无回调行为。</para></param>
    internal async Task<FirehoseResponse> ProgramSparseOwnedAsync(Stream sparseStream, FirehoseSectorAddress startSector,
        string filename, int physicalPartition, long? maximumSectors, CancellationToken cancellationToken,
        Action<long>? rangeCompleted = null, Action<EdlProgramChunkProgress>? chunkProgress = null)
    {
        ThrowIfDisposed();
        RequireCapability(EdlFirehoseCommand.Sparse);
        ArgumentNullException.ThrowIfNull(sparseStream);
        if (!sparseStream.CanSeek || !sparseStream.CanRead)
        {
            throw new ArgumentException("Sparse image stream must be readable and seekable.", nameof(sparseStream));
        }

        ValidateStorageRange(0, 1, physicalPartition);
        var sectorSize = Configuration.SectorSize;
        using var image = FirehoseSparseLayout.Read(sparseStream, sectorSize, startSector, maximumSectors, cancellationToken);
        using var logical = new SparseReadStream(image, requireExactRawData: true);
        FirehoseResponse? response = null;
        foreach (var chunk in image.Chunks)
        {
            cancellationToken.ThrowIfCancellationRequested();
            if (chunk.Header.ChunkType == (ushort)ChunkType.DontCare)
            {
                continue;
            }

            var offset = (long)chunk.StartBlock * image.Header.BlockSize;
            var sectors = (long)chunk.Header.ChunkSize * image.Header.BlockSize / sectorSize;
            var address = new FirehoseSectorAddress(startSector.RelativeToEnd
                ? checked(startSector.Value - offset / sectorSize)
                : checked(startSector.Value + offset / sectorSize), startSector.RelativeToEnd);
            logical.Position = offset;
            response = await ProgramCoreAsync(logical, address, sectors, filename, physicalPartition, cancellationToken,
                chunkProgress).ConfigureAwait(false);
            rangeCompleted?.Invoke(checked(sectors * sectorSize));
        }

        return response ?? await SendCommandAndWaitResponseAsync(FirehoseXmlBuilder.BuildNop(), cancellationToken).ConfigureAwait(false);
    }

    /// <summary>
    /// Verifies a partition programmed earlier in the same session by reading the data back and comparing it
    /// byte by byte with the source stream.
    /// <para>通过回读数据并与源流逐字节比较，校验同一会话中较早编程的分区。</para>
    /// </summary>
    /// <param name="dataStream">The original data stream (must be seekable). <para>原始数据流（必须可寻址）。</para></param>
    /// <param name="startSector">The starting sector. <para>起始扇区。</para></param>
    /// <param name="numSectors">The number of sectors. <para>扇区数量。</para></param>
    /// <param name="filename">The target filename. <para>目标文件名。</para></param>
    /// <param name="physicalPartition">The physical partition number. <para>物理分区编号。</para></param>
    /// <param name="cancellationToken">Cancellation token. <para>取消令牌。</para></param>
    /// <param name="progress">Optional cumulative byte progress reported by the read-back comparison; the on-target
    /// digest path reports no byte progress.
    /// <para>可选的累计字节进度，由回读比对上报；目标摘要路径不上报字节进度。</para></param>
    /// <returns>A task representing the asynchronous operation. <para>表示异步操作的任务。</para></returns>
    public async Task VerifyProgramAsync(Stream dataStream, long startSector, long numSectors, string filename = "partition.bin", int physicalPartition = 0, CancellationToken cancellationToken = default, IProgress<long>? progress = null)
    {
        using var operation = await EnterOperationAsync(cancellationToken).ConfigureAwait(false);
        Action<long>? byteProgress = progress is null ? null : progress.Report;
        await VerifyProgramOwnedAsync(dataStream, startSector, numSectors, filename, physicalPartition, cancellationToken,
            byteProgress).ConfigureAwait(false);
    }

    /// <summary>
    /// Verifies a program entry on an already-owned operation lease; the caller must hold the lease.
    /// <para>在已持有的操作租约上校验 program 条目；调用方必须已持有该租约。</para>
    /// </summary>
    /// <param name="dataStream">The original data stream (must be seekable). <para>原始数据流（必须可寻址）。</para></param>
    /// <param name="startSector">The starting sector. <para>起始扇区。</para></param>
    /// <param name="numSectors">The number of sectors. <para>扇区数量。</para></param>
    /// <param name="filename">The target filename. <para>目标文件名。</para></param>
    /// <param name="physicalPartition">The physical partition number. <para>物理分区编号。</para></param>
    /// <param name="cancellationToken">Cancellation token. <para>取消令牌。</para></param>
    /// <param name="progress">Optional cumulative byte progress reported by the read-back comparison; the on-target
    /// digest path reports no byte progress.
    /// <para>可选的累计字节进度，由回读比对上报；目标摘要路径不上报字节进度。</para></param>
    /// <returns>A task representing the asynchronous operation. <para>表示异步操作的任务。</para></returns>
    internal async Task VerifyProgramOwnedAsync(Stream dataStream, long startSector, long numSectors, string filename, int physicalPartition, CancellationToken cancellationToken, Action<long>? progress = null)
    {
        if (dataStream == null)
        {
            throw new ArgumentNullException(nameof(dataStream));
        }

        if (!dataStream.CanSeek)
        {
            throw new ArgumentException("Data stream must be seekable for read-back verification.", nameof(dataStream));
        }

        if (await TryVerifyProgramWithTargetDigestOwnedAsync(dataStream, startSector, numSectors,
                physicalPartition, cancellationToken).ConfigureAwait(false))
        {
            Log($"On-target digest verification passed for {filename}, sectors={numSectors}");
            return;
        }

        Log($"Starting read-back verification for {filename}, sectors={numSectors}");

        using var comparison = new ReadBackComparisonStream(dataStream, filename);
        IProgress<long>? readProgress = progress is null ? null : new DelegateProgress<long>(progress);
        var response = await ReadToStreamCoreAsync(comparison, startSector, numSectors, filename, physicalPartition,
            cancellationToken, readProgress).ConfigureAwait(false);
        if (!response.IsAck)
        {
            throw new EdlException(EdlErrorCode.OnTargetVerificationFailed,
                $"Read-back verification read failed for {filename}. Response: {response.RawValue}");
        }

        await comparison.CompleteAsync(cancellationToken).ConfigureAwait(false);

        Log($"Read-back verification passed for {filename}");
    }

    /// <summary>
    /// Erases sectors from a partition using a per-storage erase timeout.
    /// <para>使用按存储类型的擦除超时擦除分区中的扇区。</para>
    /// </summary>
    /// <param name="startSector">The starting sector. <para>起始扇区。</para></param>
    /// <param name="numSectors">The number of sectors. <para>扇区数量。</para></param>
    /// <param name="physicalPartition">The physical partition number. <para>物理分区编号。</para></param>
    /// <param name="cancellationToken">Cancellation token. <para>取消令牌。</para></param>
    /// <returns>The Firehose response. <para>Firehose 响应。</para></returns>
    public Task<FirehoseResponse> EraseAsync(long startSector, long numSectors, int physicalPartition = 0, CancellationToken cancellationToken = default)
        => EraseCoreAsync(new FirehoseSectorAddress(startSector, false), numSectors, physicalPartition, cancellationToken);

    /// <summary>Erases a constant or disk-relative range after validating its expression and length.
    /// <para>在校验表达式与长度后，擦除常量或磁盘相对地址的范围。</para></summary>
    /// <param name="startSector">A constant or NUM_DISK_SECTORS-minus-offset expression.
    /// <para>常量，或 NUM_DISK_SECTORS 减去偏移量的表达式。</para></param>
    /// <param name="numSectors">The number of sectors to erase.<para>待擦除的扇区数量。</para></param>
    /// <param name="physicalPartition">The physical storage region or LUN.
    /// <para>物理存储区域或 LUN。</para></param>
    /// <param name="cancellationToken">The operation cancellation token.<para>操作取消令牌。</para></param>
    /// <returns>The target erase acknowledgement.<para>目标的擦除确认响应。</para></returns>
    public Task<FirehoseResponse> EraseAsync(string startSector, long numSectors, int physicalPartition = 0, CancellationToken cancellationToken = default)
        => EraseCoreAsync(FirehoseSectorAddress.Parse(startSector), numSectors, physicalPartition, cancellationToken);

    private async Task<FirehoseResponse> EraseCoreAsync(FirehoseSectorAddress startSector, long numSectors,
        int physicalPartition, CancellationToken cancellationToken)
    {
        using var operation = await EnterOperationAsync(cancellationToken).ConfigureAwait(false);
        return await EraseOwnedAsync(startSector, numSectors, physicalPartition, cancellationToken).ConfigureAwait(false);
    }

    /// <summary>Erases while the caller holds the operation lease. <para>在调用方持有操作租约时擦除。</para></summary>
    internal async Task<FirehoseResponse> EraseOwnedAsync(FirehoseSectorAddress startSector, long numSectors,
        int physicalPartition, CancellationToken cancellationToken, long pagesPerBlock = 0)
    {
        ThrowIfDisposed();
        await RequireDestructiveCapabilityAsync(EdlFirehoseCommand.Erase, cancellationToken).ConfigureAwait(false);
        startSector.ValidateRange(numSectors);
        ValidateStorageRange(0, numSectors, physicalPartition);
        var nand = Configuration.StorageType == FirehoseStorageType.Nand;
        var pagesPerBlockHint = nand
            ? pagesPerBlock > 0 ? pagesPerBlock : NandPagesPerBlockHint
            : 0;
        var xml = FirehoseXmlBuilder.BuildErase(Configuration.SectorSize, numSectors, physicalPartition, startSector,
            EffectiveSlot, pagesPerBlockHint);
        return await SendCommandAndWaitResponseAsync(xml, cancellationToken, GetEraseTimeoutMs(),
            skipResponseAcknowledgement: Configuration.SkipResponseOnErase ? SkipResponseAcknowledgement(false) : null);
    }

    /// <summary>Applies a physical storage patch via &lt;patch&gt;.
    /// <para>通过 &lt;patch&gt; 向物理存储应用补丁。</para></summary>
    /// <param name="filename">Must be <c>DISK</c>.<para>必须为 <c>DISK</c>。</para></param>
    /// <param name="physicalPartition">The physical partition number.<para>物理分区编号。</para></param>
    /// <param name="startSector">The starting sector.<para>起始扇区。</para></param>
    /// <param name="byteOffset">The byte offset within the sector.<para>扇区内字节偏移。</para></param>
    /// <param name="value">The value to patch (hex string).<para>待写入的值（十六进制字符串）。</para></param>
    /// <param name="sizeInBytes">The size in bytes.<para>大小（字节）。</para></param>
    /// <param name="cancellationToken">Cancellation token.<para>取消令牌。</para></param>
    /// <returns>The Firehose response.<para>Firehose 响应。</para></returns>
    public Task<FirehoseResponse> PatchAsync(string filename, int physicalPartition, long startSector, long byteOffset, string value, long sizeInBytes, CancellationToken cancellationToken = default)
        => PatchAsync(filename, physicalPartition, startSector.ToString(System.Globalization.CultureInfo.InvariantCulture),
            byteOffset, value, sizeInBytes, cancellationToken);

    /// <summary>Applies a patch using a constant sector or a bounded NUM_DISK_SECTORS-minus-offset expression.
    /// <para>使用常量扇区或有界的 NUM_DISK_SECTORS 减去偏移量表达式应用补丁。</para></summary>
    /// <param name="filename">Must be <c>DISK</c>.<para>必须为 <c>DISK</c>。</para></param>
    /// <param name="physicalPartition">The target storage region or LUN.
    /// <para>目标存储区域或 LUN。</para></param>
    /// <param name="startSector">The constant or disk-relative sector expression.
    /// <para>常量扇区，或磁盘相对扇区表达式。</para></param>
    /// <param name="byteOffset">The byte offset within the sector.<para>扇区内的字节偏移。</para></param>
    /// <param name="value">The value expression interpreted by the target programmer.
    /// <para>由目标 programmer 解释的值表达式。</para></param>
    /// <param name="sizeInBytes">The patch width, from one through eight bytes.
    /// <para>补丁宽度，取 1 到 8 字节。</para></param>
    /// <param name="cancellationToken">The operation cancellation token.<para>操作取消令牌。</para></param>
    /// <returns>The target's actual patch acknowledgement.<para>目标的实际补丁确认响应。</para></returns>
    public async Task<FirehoseResponse> PatchAsync(string filename, int physicalPartition, string startSector, long byteOffset,
        string value, long sizeInBytes, CancellationToken cancellationToken = default)
    {
        using var operation = await EnterOperationAsync(cancellationToken).ConfigureAwait(false);
        return await PatchOwnedAsync(filename, physicalPartition, startSector, byteOffset, value, sizeInBytes, cancellationToken).ConfigureAwait(false);
    }

    /// <summary>Patches while the caller holds the operation lease. <para>在调用方持有操作租约时应用补丁。</para></summary>
    internal async Task<FirehoseResponse> PatchOwnedAsync(string filename, int physicalPartition, string startSector,
        long byteOffset, string value, long sizeInBytes, CancellationToken cancellationToken)
    {
        ThrowIfDisposed();
        var address = ValidatePatch(Configuration.SectorSize, filename, physicalPartition, startSector, byteOffset, value, sizeInBytes);
        await RequireDestructiveCapabilityAsync(EdlFirehoseCommand.Patch, cancellationToken).ConfigureAwait(false);
        var xml = FirehoseXmlBuilder.BuildPatch(Configuration.SectorSize, filename, physicalPartition, address, byteOffset,
            value, sizeInBytes, EffectiveSlot);

        return await SendCommandAndWaitResponseAsync(xml, cancellationToken);
    }

    /// <summary>Validates patch parameters without accessing the transport. <para>校验补丁参数，不访问传输层。</para></summary>
    internal static FirehoseSectorAddress ValidatePatch(long sectorSize, string filename, int physicalPartition,
        string startSector, long byteOffset, string value, long sizeInBytes)
    {
        var address = FirehoseSectorAddress.Parse(startSector);
        address.ValidateRange(1);
        ArgumentOutOfRangeException.ThrowIfNegative(physicalPartition);
        ArgumentOutOfRangeException.ThrowIfNegativeOrZero(sectorSize);
        ArgumentOutOfRangeException.ThrowIfGreaterThan(sectorSize, 65536);
        ArgumentOutOfRangeException.ThrowIfNegative(byteOffset);
        ArgumentOutOfRangeException.ThrowIfNegativeOrZero(sizeInBytes);
        ArgumentOutOfRangeException.ThrowIfGreaterThan(sizeInBytes, 8);
        if (checked(byteOffset + sizeInBytes) > sectorSize)
        {
            throw new ArgumentOutOfRangeException(nameof(byteOffset), "A patch must fit within its target sector.");
        }

        if (filename != "DISK")
        {
            throw new ArgumentException("Only DISK patches may be sent to a device.", nameof(filename));
        }

        ArgumentException.ThrowIfNullOrWhiteSpace(value);
        if (value.Length > 256)
        {
            throw new ArgumentException("The patch value expression is too long.", nameof(value));
        }

        return address;
    }

    /// <summary>
    /// Wipes the first N sectors of a partition by programming zeros.
    /// <para>通过编程零字节擦写分区首部 N 个扇区。</para>
    /// </summary>
    /// <param name="startSector">The starting sector. <para>起始扇区。</para></param>
    /// <param name="numSectors">The number of sectors to wipe. <para>待擦写扇区数。</para></param>
    /// <param name="physicalPartition">The physical partition number. <para>物理分区编号。</para></param>
    /// <param name="zeroFilename">The filename label for the zeros payload. <para>零字节负载的文件名标签。</para></param>
    /// <param name="cancellationToken">Cancellation token. <para>取消令牌。</para></param>
    /// <returns>The Firehose response. <para>Firehose 响应。</para></returns>
    public async Task<FirehoseResponse> WipeAsync(long startSector, long numSectors, int physicalPartition = 0, string zeroFilename = "Zeros16KB.bin", CancellationToken cancellationToken = default)
    {
        using var operation = await EnterOperationAsync(cancellationToken).ConfigureAwait(false);
        return await WipeOwnedAsync(startSector, numSectors, physicalPartition, zeroFilename, cancellationToken).ConfigureAwait(false);
    }

    /// <summary>Programs zeros while the caller holds the operation lease. <para>在调用方持有操作租约时写零。</para></summary>
    internal async Task<FirehoseResponse> WipeOwnedAsync(long startSector, long numSectors, int physicalPartition,
        string zeroFilename, CancellationToken cancellationToken)
    {
        ThrowIfDisposed();
        await RequireDestructiveCapabilityAsync(EdlFirehoseCommand.Wipe, cancellationToken).ConfigureAwait(false);
        Log($"Sending <wipe> (program-with-zeros) pp={physicalPartition}, start={startSector}, sectors={numSectors}");
        using var zeros = new ZeroFilledStream();
        return await ProgramCoreAsync(zeros, new FirehoseSectorAddress(startSector, false), numSectors,
            zeroFilename, physicalPartition, cancellationToken).ConfigureAwait(false);
    }

    /// <summary>
    /// Streams the raw program payload from the data stream to the device, with a per-storage
    /// write timeout. A failed write is never replayed because its accepted length is unknown.
    /// The trailing <paramref name="tailPaddingBytes"/> are sent as zeros so a source whose last
    /// sector is only partially filled still covers the whole programmed range.
    /// <para>把原始 program 载荷从数据流发送到设备，并带每存储写入超时。写入失败绝不重放，因为其被接受的长度未知。
    /// 末尾的 <paramref name="tailPaddingBytes"/> 字节以零发送，使最后一个扇区仅部分填充的源文件也能覆盖完整编程范围。</para>
    /// </summary>
    /// <param name="dataStream">The data stream to write. <para>要写入的数据流。</para></param>
    /// <param name="totalBytes">The total number of bytes to send. <para>待发送的总字节数。</para></param>
    /// <param name="tailPaddingBytes">The trailing byte count supplied as zeros, always below one sector.
    /// <para>以零补齐的尾部字节数，恒小于一个扇区。</para></param>
    /// <param name="maxPayload">The validated, sector-aligned transfer size.<para>校验后按扇区对齐的传输大小。</para></param>
    /// <param name="digest">Optional accumulator receiving every byte accepted by the transport, including the
    /// trailing zero padding, so the target digest can be compared without reading the source again.
    /// <para>可选的累加器；接收传输层接受的每个字节（含尾部补零），使目标摘要无需再次读取源即可比对。</para></param>
    /// <param name="chunkWritten">Optional callback raised after each accepted block with the cumulative
    /// accepted byte count; <see langword="null"/> keeps the previous silent behaviour.
    /// <para>可选回调；每块被接受后以累计已接受字节数触发，为 <see langword="null"/> 时保持原有的无回调行为。</para></param>
    /// <param name="cancellationToken">Cancellation token. <para>取消令牌。</para></param>
    /// <returns>The outcome of the payload phase; a cancellation is quiesced before this returns.
    /// <para>负载阶段的结果；返回前已完成取消的收尾。</para></returns>
    private async Task<RawPayloadOutcome> SendProgramPayloadAsync(Stream dataStream, long totalBytes, long tailPaddingBytes,
        int maxPayload, DigestAccumulator? digest, Action<long>? chunkWritten, CancellationToken cancellationToken)
    {
        var zlpTimeout = GetZlpTimeoutMs();
        var buffer = ArrayPool<byte>.Shared.Rent(maxPayload);
        long bytesWritten = 0;
        try
        {
            var dataBytes = totalBytes - tailPaddingBytes;
            while (bytesWritten < totalBytes)
            {
                cancellationToken.ThrowIfCancellationRequested();

                var toRead = (int)Math.Min(maxPayload, totalBytes - bytesWritten);
                var readable = (int)Math.Min(toRead, dataBytes - bytesWritten);
                if (readable > 0)
                {
                    await dataStream.ReadExactlyAsync(buffer.AsMemory(0, readable), cancellationToken);
                }

                if (readable < toRead)
                {
                    buffer.AsSpan(readable, toRead - readable).Clear();
                }

                ThrowIfDisposed();
                cancellationToken.ThrowIfCancellationRequested();
                long written;
                try
                {
                    written = await _transport.WriteAsync(buffer, 0, toRead, zlpTimeout, cancellationToken).ConfigureAwait(false);
                }
                catch (TimeoutException ex)
                {
                    throw new EdlException(EdlErrorCode.WritePortTimeout, ex.Message, ex);
                }

                if (written != toRead)
                {
                    _faulted = true;
                    throw new EdlException(EdlErrorCode.WritePortTimeout,
                        $"The transport accepted {written} of {toRead} raw payload bytes; the block is not replayed because its accepted length is unknown.");
                }

                if (ShouldTerminateBlockWithZlp(Configuration.ZlpAwareHost, toRead, (int)Configuration.SectorSize)
                    && FindUsbDeviceTransport(_transport) is { } usbTransport)
                {
                    await usbTransport.Session.WriteZlpAsync(zlpTimeout, cancellationToken).ConfigureAwait(false);
                }

                digest?.Append(buffer.AsSpan(0, toRead));
                bytesWritten += toRead;
                chunkWritten?.Invoke(bytesWritten);
            }

            return RawPayloadOutcome.Completed;
        }
        catch (OperationCanceledException) when (cancellationToken.IsCancellationRequested)
        {
            return await QuiesceCancelledRawWriteAsync(totalBytes - bytesWritten, maxPayload, totalBytes, null)
                .ConfigureAwait(false);
        }
        catch (Exception ex)
        {
            InvalidateTransfer($"the program left its raw payload unfinished: {ex.Message}");
            throw;
        }
        finally
        {
            ArrayPool<byte>.Shared.Return(buffer);
        }
    }

    /// <summary>
    /// Resolves the USB transport behind a protocol-level wrapper, so the ZLP the host declared with
    /// <c>ZlpAwareHost=1</c> is actually emitted. A session always exchanges through its probe wrapper, so matching
    /// only the bare USB transport silently dropped every ZLP the configure request promised.
    /// <para>解析协议层包装之后的 USB 传输，使主机以 <c>ZlpAwareHost=1</c> 声明的 ZLP 真正发出。会话一律经探测包装
    /// 交换数据，只匹配裸 USB 传输会让 configure 请求承诺的每个 ZLP 都被静默丢弃。</para>
    /// </summary>
    /// <param name="transport">The transport the protocol exchanges on. <para>协议交换所用的传输。</para></param>
    /// <returns>The USB transport when one backs the exchange, otherwise <see langword="null"/>.
    /// <para>支撑本次交换的 USB 传输；没有时为 <see langword="null"/>。</para></returns>
    private static UsbDeviceTransport? FindUsbDeviceTransport(ICommTransport transport) => transport switch
    {
        UsbDeviceTransport direct => direct,
        EdlProbeTransport probe => FindUsbDeviceTransport(probe.Inner),
        _ => null
    };

    /// <summary>
    /// Determines whether a program payload block needs a trailing zero-length packet: a
    /// ZLP-aware host terminates every block whose byte count covers whole sectors, because the
    /// transfer then ends on a full USB packet with no short-packet boundary.
    /// <para>判断 program 载荷块是否需要跟随零长度包：ZLP 感知的主机必须为覆盖整数个扇区的块补 ZLP，
    /// 因为该传输会以满尺寸 USB 包结尾，没有短包边界。</para>
    /// </summary>
    /// <param name="zlpAwareHost">Whether the host declared <c>ZLPAwareHost=1</c> in the configure request.
    /// <para>主机是否已在 configure 请求中声明 <c>ZLPAwareHost=1</c>。</para></param>
    /// <param name="blockBytes">The block byte count accepted by the transport. <para>传输已接受的块字节数。</para></param>
    /// <param name="sectorSizeBytes">The storage sector size in bytes; non-positive values disable the ZLP.
    /// <para>存储扇区大小（字节）；非正值禁用 ZLP。</para></param>
    /// <returns><c>true</c> when the block must be terminated with a ZLP. <para>需要以 ZLP 终止该块时为 <c>true</c>。</para></returns>
    internal static bool ShouldTerminateBlockWithZlp(bool zlpAwareHost, int blockBytes, int sectorSizeBytes)
        => zlpAwareHost && blockBytes > 0 && sectorSizeBytes > 0 && blockBytes % sectorSizeBytes == 0;

    /// <summary>
    /// Receives and validates the final response after a raw transfer.
    /// </summary>
    /// <param name="cancellationToken">Cancellation token. <para>取消令牌。</para></param>
    /// <param name="errorCode">The operation-specific failure code.<para>操作特定的失败码。</para></param>
    /// <returns>The Firehose response. <para>Firehose 响应。</para></returns>
    private async Task<FirehoseResponse> ReceiveTransferCompletionAsync(EdlErrorCode errorCode, CancellationToken cancellationToken)
    {
        var response = await ReceiveResponseAsync(cancellationToken);
        if (!response.IsAck || response.IsRawMode)
        {
            throw new EdlException(errorCode, "The target did not acknowledge completion outside raw mode.");
        }
        return response;
    }

    private sealed class ZeroFilledStream : Stream
    {
        /// <summary>
        /// Gets whether the stream can be read.
        /// <para>流是否可读。</para>
        /// </summary>
        public override bool CanRead => true;
        /// <summary>
        /// Gets whether the stream can seek.
        /// <para>流是否可寻址。</para>
        /// </summary>
        public override bool CanSeek => false;
        /// <summary>
        /// Gets whether the stream can be written.
        /// <para>流是否可写。</para>
        /// </summary>
        public override bool CanWrite => false;
        /// <summary>
        /// Gets the stream length (not supported).
        /// <para>流长度（不支持）。</para>
        /// </summary>
        public override long Length => throw new NotSupportedException();
        /// <summary>
        /// Gets or sets the stream position (not supported).
        /// <para>流位置（不支持）。</para>
        /// </summary>
        public override long Position { get => throw new NotSupportedException(); set => throw new NotSupportedException(); }

        /// <summary>
        /// Reads zeros into the buffer.
        /// <para>将零读入缓冲。</para>
        /// </summary>
        public override int Read(byte[] buffer, int offset, int count)
        {
            Array.Clear(buffer, offset, count);
            return count;
        }

        /// <summary>
        /// Flush (no-op).
        /// <para>刷新（空操作）。</para>
        /// </summary>
        public override void Flush() { }

        /// <summary>
        /// Seek (not supported).
        /// <para>寻址（不支持）。</para>
        /// </summary>
        public override long Seek(long offset, SeekOrigin origin) => throw new NotSupportedException();

        /// <summary>
        /// SetLength (not supported).
        /// <para>设置长度（不支持）。</para>
        /// </summary>
        public override void SetLength(long value) => throw new NotSupportedException();

        /// <summary>
        /// Write (not supported).
        /// <para>写入（不支持）。</para>
        /// </summary>
        public override void Write(byte[] buffer, int offset, int count) => throw new NotSupportedException();
    }
}