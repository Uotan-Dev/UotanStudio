using UotanStudio.Comm.Devices.Operations;
using UotanStudio.Comm.Protocols.Edl;
using UotanStudio.Comm.Protocols.Edl.Streaming;

namespace UotanStudio.Services.Flash;
/// <summary>
/// Runs named-partition EDL program, backup and partition-table reads against the Streaming DLOAD backend,
/// which a command-mode target reaches without a Firehose programmer.
/// <para>面向流式 DLOAD 后端的 EDL 分区编程、回读与分区表读取；命令模式目标在没有 Firehose programmer
/// 时走这一后端。</para>
/// </summary>
internal static class EdlStreamingFlashService
{
    /// <summary>
    /// The block ceiling for one streaming bad-block scan, bounding the controller round-trips a single scan
    /// may cause.
    /// <para>单次流式坏块扫描的块数上限，为一次扫描可能产生的控制器往返数设界。</para>
    /// </summary>
    private const int MaxBadBlockScanBlocks = 512;
    /// <summary>
    /// The accepted codewords-per-page ceiling, derived from <c>sectors_per_page = PAGESIZE / sectorsize</c>
    /// over the supported sector-size range.
    /// <para>可接受的每页码字数上限，由 <c>sectors_per_page = PAGESIZE / sectorsize</c> 在受支持的扇区尺寸
    /// 区间上导出。</para>
    /// </summary>
    private const uint MaxSectorsPerPage = (uint)(StreamingConstants.MaxReportedSectorBytes
        / StreamingConstants.MinReportedSectorBytes);
    /// <summary>
    /// The largest bad-marker byte position that fits, namely the 10-bit BAD_BLOCK_BYTE_NUM field of
    /// NAND_DEV0_CFG1.
    /// <para>坏块标记字节位置可写入的最大值，即 NAND_DEV0_CFG1 中 BAD_BLOCK_BYTE_NUM 的 10 位域宽。</para>
    /// </summary>
    private const uint MaxBadBlockByteNumber = 0x3FF;
    /// <summary>
    /// The window that must stay addressable from the controller base: NAND_FLASH_BUFFER sits at base +0x100
    /// and carries one <see cref="StreamingConstants.BadMarkBufferSize"/>-byte bad-mark buffer.
    /// <para>从控制器基地址起需要保持可寻址的窗口：NAND_FLASH_BUFFER 位于基地址 +0x100，其上一个坏标记
    /// 缓冲区宽 <see cref="StreamingConstants.BadMarkBufferSize"/> 字节。</para>
    /// </summary>
    private const int FlashBufferWindowBytes = 0x100 + StreamingConstants.BadMarkBufferSize;
    /// <summary>
    /// Programs an image file into the start address the streaming backend reports for the named partition,
    /// confirming the whole source length through the target.
    /// <para>把镜像按分区名编程到流式后端上报的起始地址；写满源文件长度后由目标侧确认收束。</para>
    /// </summary>
    /// <param name="streaming">The negotiated streaming protocol. <para>已协商的流式协议实例。</para></param>
    /// <param name="partition">The device partition entry to program. <para>要编程的设备分区条目。</para></param>
    /// <param name="imagePath">The image file to program. <para>要编程的镜像文件路径。</para></param>
    /// <param name="progress">Optional progress reporter. <para>可选的进度报告器。</para></param>
    /// <param name="ct">Cancellation token. <para>取消令牌。</para></param>
    /// <returns>The programming result. <para>编程结果。</para></returns>
    internal static async Task<FlashResult> FlashAsync(StreamingProtocol streaming,
        StreamingPartitionEntry partition, string imagePath, IProgress<FlashProgress>? progress, CancellationToken ct)
    {
        var outcome = await EdlStreamingOperations.FlashAsync(streaming, partition, imagePath,
            StreamingProgressBridge.ForFlash(progress), ct).ConfigureAwait(false);
        return new FlashResult { Success = outcome.Success, Summary = outcome.Summary };
    }
    /// <summary>
    /// Bridges the host's flash progress reporter onto the Comm streaming progress type on the reporting thread.
    /// <para>在触发上报的线程上把宿主的刷写进度报告器桥接到 Comm 的流式进度类型。</para>
    /// </summary>
    private static class StreamingProgressBridge
    {
        /// <summary>Wraps a host flash reporter, or returns <see langword="null"/> when none was supplied.
        /// <para>包装宿主刷写报告器；未提供时为 <see langword="null"/>。</para></summary>
        /// <param name="progress">The host reporter, possibly <see langword="null"/>.
        /// <para>宿主进度报告器，可以为 <see langword="null"/>。</para></param>
        /// <returns>The relay, or <see langword="null"/>. <para>中继；或为 <see langword="null"/>。</para></returns>
        internal static IProgress<EdlStreamingProgress>? ForFlash(IProgress<FlashProgress>? progress)
            => progress is { } sink
                ? new EdlStreamingProgressRelay(value =>
                    sink.Report(new FlashProgress(value.Partition, value.Percent, value.Status)))
                : null;
        /// <summary>Wraps a host backup reporter, or returns <see langword="null"/> when none was supplied.
        /// <para>包装宿主备份报告器；未提供时为 <see langword="null"/>。</para></summary>
        /// <param name="progress">The host reporter, possibly <see langword="null"/>.
        /// <para>宿主进度报告器，可以为 <see langword="null"/>。</para></param>
        /// <returns>The relay, or <see langword="null"/>. <para>中继；或为 <see langword="null"/>。</para></returns>
        internal static IProgress<EdlStreamingProgress>? ForBackup(IProgress<BackupProgress>? progress)
            => progress is { } sink
                ? new EdlStreamingProgressRelay(value =>
                    sink.Report(new BackupProgress(value.Partition, value.Percent, value.Status)))
                : null;
    }
    /// <summary>Forwards streaming progress entries to a callback on the reporting thread.
    /// <para>在触发上报的线程上把流式进度条目转发给回调。</para>
    /// </summary>
    private sealed class EdlStreamingProgressRelay(Action<EdlStreamingProgress> report) : IProgress<EdlStreamingProgress>
    {
        /// <inheritdoc/>
        public void Report(EdlStreamingProgress value) => report(value);
    }
    /// <summary>
    /// Reads the partition back in bounded chunks and publishes it atomically to the destination, replacing any
    /// existing content only once the staged length equals the requested length.
    /// <para>把分区按有界分块读回并原子发布到目标文件；暂存长度与请求长度一致时才替换既有内容。</para>
    /// </summary>
    /// <param name="streaming">The negotiated streaming protocol. <para>已协商的流式协议实例。</para></param>
    /// <param name="partition">The device partition entry to read back. <para>要回读的设备分区条目。</para></param>
    /// <param name="outPath">The destination file path. <para>目标文件路径。</para></param>
    /// <param name="progress">Optional progress reporter. <para>可选的进度报告器。</para></param>
    /// <param name="ct">Cancellation token. <para>取消令牌。</para></param>
    /// <returns>The backup result. <para>备份结果。</para></returns>
    internal static async Task<BackupResult> BackupAsync(StreamingProtocol streaming,
        StreamingPartitionEntry partition, string outPath, IProgress<BackupProgress>? progress, CancellationToken ct)
    {
        var outcome = await EdlStreamingOperations.BackupAsync(streaming, partition, outPath,
            StreamingProgressBridge.ForBackup(progress), ct).ConfigureAwait(false);
        return new BackupResult { Success = outcome.Success, Summary = outcome.Summary };
    }
    /// <summary>
    /// Reads the device's own streaming partition table and parses it into entries through the reference record
    /// format.
    /// <para>读取设备自身的流式分区表并按参考记录格式解析为条目列表。</para>
    /// </summary>
    /// <param name="streaming">The negotiated streaming protocol. <para>已协商的流式协议实例。</para></param>
    /// <param name="tableAddress">The DIAG address the table is read from. <para>读取分区表的 DIAG 地址。</para></param>
    /// <param name="ct">Cancellation token. <para>取消令牌。</para></param>
    /// <returns>The parsed partition entries. <para>解析出的分区条目列表。</para></returns>
    internal static async Task<IReadOnlyList<StreamingPartitionEntry>> ReadPartitionTableAsync(
        StreamingProtocol streaming, uint tableAddress, CancellationToken ct)
    {
        return await EdlStreamingOperations.ReadPartitionTableAsync(streaming, tableAddress, ct)
            .ConfigureAwait(false);
    }
    /// <summary>
    /// Picks the streaming partition entry whose name matches exactly, returning <see langword="null"/> when
    /// no entry matches.
    /// <para>按名字精确挑选流式分区条目，没有条目匹配时返回 <see langword="null"/>。</para>
    /// </summary>
    /// <param name="entries">The parsed partition entries. <para>已解析的分区条目。</para></param>
    /// <param name="partitionName">The name to match. <para>要匹配的分区名。</para></param>
    /// <returns>The matching entry, or <see langword="null"/>. <para>匹配的条目，或
    /// <see langword="null"/>。</para></returns>
    internal static StreamingPartitionEntry? ResolvePartition(IReadOnlyList<StreamingPartitionEntry> entries,
        string partitionName) => EdlStreamingOperations.ResolvePartition(entries, partitionName);
    /// <summary>
    /// Validates that the session really sits on the Streaming DLOAD backend and hands back its streaming
    /// protocol, refusing before any byte reaches the wire when it does not.
    /// <para>校验会话确实落在 Streaming DLOAD 后端上并交出它的流式协议实例；不在该后端时在任何字节上线之前
    /// 拒绝。</para>
    /// </summary>
    /// <param name="session">The initialized EDL session. <para>已初始化的 EDL 会话。</para></param>
    /// <returns>The session's streaming protocol instance. <para>会话的流式协议实例。</para></returns>
    /// <exception cref="InvalidOperationException">The session backend, protocol state or streaming instance
    /// is not the Streaming DLOAD combination. <para>会话后端、协议状态或流式实例并非 Streaming DLOAD
    /// 组合。</para></exception>
    internal static StreamingProtocol RequireStreamingSession(EdlSession session)
    {
        ArgumentNullException.ThrowIfNull(session);
        if (session.Backend != EdlDownloadBackend.StreamDload
            || session.ProtocolState != EdlProtocolState.Streaming
            || session.Streaming is not { } streaming)
        {
            throw new InvalidOperationException(
                $"The EDL session reports backend {session.Backend} in protocol state {session.ProtocolState}, " +
                $"which is not a Streaming DLOAD session, so no streaming command is sent. EDL 会话上报后端 " +
                $"{session.Backend}、协议状态 {session.ProtocolState}，并非 Streaming DLOAD 会话，因此不会" +
                "发送任何流式命令。");
        }

        return streaming;
    }
    /// <summary>
    /// Reads the bad-marker state of the first <paramref name="blockCount"/> erase blocks inside the device's
    /// own partition extent, issuing only the <c>check_block</c> page-read sequence.
    /// <para>读取设备自身分区范围内前 <paramref name="blockCount"/> 个擦除块的坏块标记状态，只发出
    /// <c>check_block</c> 的页读序列。</para>
    /// </summary>
    /// <param name="streaming">The negotiated streaming protocol. <para>已协商的流式协议实例。</para></param>
    /// <param name="partition">The device partition entry supplying the capacity window. <para>提供容量范围的
    /// 设备分区条目。</para></param>
    /// <param name="layout">The streaming NAND controller layout. <para>流式 NAND 控制器布局。</para></param>
    /// <param name="blockCount">The number of blocks to inspect. <para>要检查的块数。</para></param>
    /// <param name="ct">Cancellation token. <para>取消令牌。</para></param>
    /// <returns>The per-block verdicts plus a renderable summary. <para>逐块结论与可读摘要。</para></returns>
    /// <exception cref="InvalidOperationException">The session never completed the hello exchange, has no
    /// usable sector size, or its extent holds no erase block. <para>会话从未完成 hello、没有可用的扇区尺寸，
    /// 或其范围容不下一个擦除块。</para></exception>
    /// <exception cref="ArgumentOutOfRangeException">A layout field or the requested block count is out of
    /// range. <para>布局字段或请求的块数越界。</para></exception>
    internal static Task<EdlStreamingBadBlockMapResult> ReadBadBlockMapAsync(StreamingProtocol streaming, StreamingPartitionEntry partition, EdlStreamingNandLayout layout, int blockCount, CancellationToken ct) => EdlStreamingOperations.ReadBadBlockMapAsync(streaming, partition, layout, blockCount, ct);
    /// <summary>
    /// Writes a bad marker into a currently good block through the <c>mark_bad</c> sequence; this is
    /// irreversible, and an unconfirmed request is rejected by the Comm layer before the first byte.
    /// <para>经 <c>mark_bad</c> 序列给当前完好的块写入坏块标记；这是不可逆写入，未确认时由 Comm 层在首个
    /// 字节之前拒绝。</para>
    /// </summary>
    /// <param name="streaming">The negotiated streaming protocol. <para>已协商的流式协议实例。</para></param>
    /// <param name="partition">The device partition entry supplying the capacity
    /// window. <para>提供容量范围的设备分区条目。</para></param>
    /// <param name="layout">The streaming NAND controller layout. <para>流式 NAND 控制器布局。</para></param>
    /// <param name="block">The block to mark. <para>要标记的块号。</para></param>
    /// <param name="confirm">Set to <see langword="true"/> to confirm the marker
    /// write. <para>置为 <see langword="true"/> 以确认写入标记。</para></param>
    /// <param name="ct">Cancellation token. <para>取消令牌。</para></param>
    /// <returns>The mark outcome plus a renderable summary. <para>标记结果与可读摘要。</para></returns>
    /// <exception cref="ArgumentException"><paramref name="confirm"/> is
    /// <see langword="false"/>. <para>确认标志为 <see langword="false"/>。</para></exception>
    /// <exception cref="ArgumentOutOfRangeException">The block leaves the device-reported extent, or a layout
    /// field is out of range. <para>块号超出设备上报范围，或布局字段越界。</para></exception>
    /// <exception cref="InvalidOperationException">The session is not in streaming mode, lacks a usable
    /// geometry, or runs the peek-only stock Qualcomm loader. <para>会话不在流式模式、缺少可用几何信息，或运行
    /// 仅支持 peek 的原版 Qualcomm loader。</para></exception>
    internal static Task<EdlStreamingBadBlockWriteResult> MarkBlockBadAsync(StreamingProtocol streaming, StreamingPartitionEntry partition, EdlStreamingNandLayout layout, uint block, bool confirm, CancellationToken ct) => EdlStreamingOperations.MarkBlockBadAsync(streaming, partition, layout, block, confirm, ct);
    /// <summary>
    /// Erases the whole block to clear a bad marker; the erase destroys every page in the block, and an
    /// unconfirmed request is rejected by the Comm layer before the first byte.
    /// <para>擦除整块以解除坏块标记；擦除会毁掉该块内的全部页，未确认时由 Comm 层在首个字节之前拒绝。</para>
    /// </summary>
    /// <param name="streaming">The negotiated streaming protocol. <para>已协商的流式协议实例。</para></param>
    /// <param name="partition">The device partition entry supplying the capacity
    /// window. <para>提供容量范围的设备分区条目。</para></param>
    /// <param name="layout">The streaming NAND controller layout. <para>流式 NAND 控制器布局。</para></param>
    /// <param name="block">The block to erase. <para>要擦除的块号。</para></param>
    /// <param name="confirm">Set to <see langword="true"/> to confirm the
    /// erase. <para>置为 <see langword="true"/> 以确认擦除。</para></param>
    /// <param name="ct">Cancellation token. <para>取消令牌。</para></param>
    /// <returns>The un-mark outcome plus a renderable summary. <para>解除标记结果与可读摘要。</para></returns>
    /// <exception cref="ArgumentException"><paramref name="confirm"/> is
    /// <see langword="false"/>. <para>确认标志为 <see langword="false"/>。</para></exception>
    /// <exception cref="ArgumentOutOfRangeException">The block leaves the device-reported extent, or a layout
    /// field is out of range. <para>块号超出设备上报范围，或布局字段越界。</para></exception>
    /// <exception cref="InvalidOperationException">The session is not in streaming mode, lacks a usable
    /// geometry, or runs the peek-only stock Qualcomm loader. <para>会话不在流式模式、缺少可用几何信息，或运行
    /// 仅支持 peek 的原版 Qualcomm loader。</para></exception>
    internal static Task<EdlStreamingBadBlockWriteResult> UnmarkBlockBadAsync(StreamingProtocol streaming, StreamingPartitionEntry partition, EdlStreamingNandLayout layout, uint block, bool confirm, CancellationToken ct) => EdlStreamingOperations.UnmarkBlockBadAsync(streaming, partition, layout, block, confirm, ct);
    /// <summary>
    /// Reads only the three NAND_DEV0 configuration words and reports the decoded fields and candidate
    /// values; no register is written.
    /// <para>只读取三个 NAND_DEV0 配置字并报告解码字段与候选值；不写出任何寄存器。</para>
    /// </summary>
    /// <param name="streaming">The negotiated streaming protocol. <para>已协商的流式协议实例。</para></param>
    /// <param name="layout">The streaming NAND controller layout. <para>流式 NAND 控制器布局。</para></param>
    /// <param name="ct">Cancellation token. <para>取消令牌。</para></param>
    /// <returns>The register snapshot, decoded fields and candidate values. <para>寄存器快照、解码字段与候选
    /// 值。</para></returns>
    /// <exception cref="ArgumentOutOfRangeException">A layout field is out of range. <para>布局字段越界。</para>
    /// </exception>
    /// <exception cref="InvalidOperationException">The session is not in streaming mode or never reported a
    /// usable geometry. <para>会话不在流式模式或未上报可用几何信息。</para></exception>
    internal static Task<EdlStreamingNandRegisterResult> ReadNandRegisterReportAsync(StreamingProtocol streaming, EdlStreamingNandLayout layout, CancellationToken ct) => EdlStreamingOperations.ReadNandRegisterReportAsync(streaming, layout, ct);
    /// <summary>
    /// Runs one controller page-read sequence over a block and reports the bad-block and ECC verdicts; the
    /// command registers are pulsed, so confirmation is required, but nothing is programmed.
    /// <para>对一个块执行一次控制器页读并回报坏块与 ECC 结论；会脉冲命令寄存器，因此必须确认，但绝不编程
    /// 任何内容。</para>
    /// </summary>
    /// <param name="streaming">The negotiated streaming protocol. <para>已协商的流式协议实例。</para></param>
    /// <param name="partition">The device partition entry supplying the capacity
    /// window. <para>提供容量范围的设备分区条目。</para></param>
    /// <param name="layout">The streaming NAND controller layout. <para>流式 NAND 控制器布局。</para></param>
    /// <param name="block">The block to read. <para>要读取的块号。</para></param>
    /// <param name="confirm">Set to <see langword="true"/> to confirm the controller command
    /// sequence. <para>置为 <see langword="true"/> 以确认控制器命令序列。</para></param>
    /// <param name="ct">Cancellation token. <para>取消令牌。</para></param>
    /// <returns>The status words and decoded verdicts. <para>状态字与解码结论。</para></returns>
    /// <exception cref="ArgumentException"><paramref name="confirm"/> is
    /// <see langword="false"/>. <para>确认标志为 <see langword="false"/>。</para></exception>
    /// <exception cref="ArgumentOutOfRangeException">The block leaves the device-reported extent, or a layout
    /// field is out of range. <para>块号超出设备上报范围，或布局字段越界。</para></exception>
    /// <exception cref="InvalidOperationException">The session is not in streaming mode, lacks a usable
    /// geometry, or runs the peek-only stock Qualcomm loader. <para>会话不在流式模式、缺少可用几何信息，或运行
    /// 仅支持 peek 的原版 Qualcomm loader。</para></exception>
    internal static Task<EdlStreamingNandEccResult> EvaluateNandCodewordAsync(StreamingProtocol streaming, StreamingPartitionEntry partition, EdlStreamingNandLayout layout, uint block, bool confirm, CancellationToken ct) => EdlStreamingOperations.EvaluateNandCodewordAsync(streaming, partition, layout, block, confirm, ct);
    /// <summary>
    /// Negotiates trusted or untrusted secure mode with DIAG 0x17; it alters no storage, so only the
    /// completed hello exchange is required.
    /// <para>用 DIAG 0x17 协商受信或不受信安全模式；不改动任何存储，因此只要求会话已经完成 hello。</para>
    /// </summary>
    /// <param name="streaming">The negotiated streaming protocol. <para>已协商的流式协议实例。</para></param>
    /// <param name="trusted"><see langword="true"/> selects the trusted mode byte
    /// 0x01. <para>为 <see langword="true"/> 时选择受信模式字节 0x01。</para></param>
    /// <param name="ct">Cancellation token. <para>取消令牌。</para></param>
    /// <returns>Whether the target acknowledged the negotiation. <para>目标是否确认协商结果。</para></returns>
    /// <exception cref="InvalidOperationException">The session never completed the hello exchange, so it is
    /// not in streaming mode. <para>会话从未完成 hello，因此不在流式模式。</para></exception>
    internal static Task<EdlStreamingControlResult> EnterSecureModeAsync(StreamingProtocol streaming,
        bool trusted, CancellationToken ct) =>
        EdlStreamingOperations.EnterSecureModeAsync(streaming, trusted, ct);
    /// <summary>
    /// Runs the secure-mode negotiation plus the qclose exchange that puts the target into flash mode; an
    /// unconfirmed request is rejected by the Comm layer before the operation lease is taken.
    /// <para>执行安全模式协商加 qclose 收束，把目标切换到闪存模式；未确认时由 Comm 层在取得操作租约之前
    /// 拒绝。</para>
    /// </summary>
    /// <param name="streaming">The negotiated streaming protocol. <para>已协商的流式协议实例。</para></param>
    /// <param name="confirm">Set to <see langword="true"/> to confirm the flash-mode
    /// transition. <para>置为 <see langword="true"/> 以确认切换到闪存模式。</para></param>
    /// <param name="ct">Cancellation token. <para>取消令牌。</para></param>
    /// <returns>The transition result plus a renderable summary. <para>切换结果与可读摘要。</para></returns>
    /// <exception cref="ArgumentException"><paramref name="confirm"/> is
    /// <see langword="false"/>. <para>确认标志为 <see langword="false"/>。</para></exception>
    /// <exception cref="InvalidOperationException">The session never completed the hello exchange or never
    /// reported a usable geometry. <para>会话从未完成 hello，或未上报可用的几何信息。</para></exception>
    internal static Task<EdlStreamingControlResult> EnterFlashModeAsync(StreamingProtocol streaming,
        bool confirm, CancellationToken ct) => EdlStreamingOperations.EnterFlashModeAsync(streaming, confirm, ct);
    /// <summary>
    /// Sends the raw on-disk partition table with DIAG 0x19. The file must parse into at least one record, or
    /// the request is refused before any byte reaches the wire.
    /// <para>把磁盘上的原始分区表按 DIAG 0x19 发送。文件必须能解析出至少一条记录，否则在任何字节上线之前
    /// 拒绝。</para>
    /// </summary>
    /// <param name="streaming">The negotiated streaming protocol. <para>已协商的流式协议实例。</para></param>
    /// <param name="tablePath">The raw partition table file path. <para>原始分区表文件路径。</para></param>
    /// <param name="overrideExisting"><see langword="true"/> sends mode byte 0x01, letting the target override
    /// its existing table. <para>为 <see langword="true"/> 时发送模式字节 0x01，允许目标覆盖既有表。</para></param>
    /// <param name="confirm">Set to <see langword="true"/> to confirm this partition-table
    /// write. <para>置为 <see langword="true"/> 以确认这次分区表写入。</para></param>
    /// <param name="ct">Cancellation token. <para>取消令牌。</para></param>
    /// <returns>The target status byte plus a renderable summary. <para>目标状态字节与可读摘要。</para></returns>
    /// <exception cref="ArgumentException"><paramref name="confirm"/> is
    /// <see langword="false"/>. <para>确认标志为 <see langword="false"/>。</para></exception>
    /// <exception cref="FileNotFoundException">The table file does not exist. <para>表文件不存在。</para></exception>
    /// <exception cref="InvalidOperationException">The session is not in streaming mode, lacks a usable
    /// geometry, or the file is not a valid partition table. <para>会话不在流式模式、缺少可用几何信息，或文件
    /// 不是有效的分区表。</para></exception>
    internal static Task<EdlStreamingPartitionTableResult> SendPartitionTableAsync(StreamingProtocol streaming, string tablePath, bool overrideExisting, bool confirm, CancellationToken ct) => EdlStreamingOperations.SendPartitionTableAsync(streaming, tablePath, overrideExisting, confirm, ct);
    /// <summary>
    /// Sends the closing qclose and reports whether the target acknowledged it.
    /// <para>发送收尾的 qclose 并报告目标是否确认。</para>
    /// </summary>
    /// <param name="streaming">The negotiated streaming protocol. <para>已协商的流式协议实例。</para></param>
    /// <param name="ct">Cancellation token. <para>取消令牌。</para></param>
    /// <returns>Whether the target acknowledged the close plus renderable text.
    /// <para>目标是否确认收束，以及可显示文本。</para></returns>
    internal static Task<EdlStreamingControlResult> CloseStreamAsync(StreamingProtocol streaming,
        CancellationToken ct) => EdlStreamingOperations.CloseStreamAsync(streaming, ct);
    /// <summary>
    /// Reads and validates the raw partition table on disk, refusing on any mismatch of length, magic words or
    /// record count.
    /// <para>读取并校验磁盘上的原始分区表：长度、魔数与记录数任一项不符就拒绝。</para>
    /// </summary>
    /// <param name="tablePath">The raw partition table file path. <para>原始分区表文件路径。</para></param>
    /// <param name="ct">Cancellation token. <para>取消令牌。</para></param>
    /// <returns>The table bytes together with the parsed table. <para>表字节与已解析的表。</para></returns>
    private static async Task<(byte[] Table, StreamingPartitionTable Parsed)> ReadValidatedPartitionTableAsync(
        string tablePath, CancellationToken ct)
    {
        if (!File.Exists(tablePath))
        {
            throw new FileNotFoundException($"Partition table file not found: {tablePath}", tablePath);
        }

        var declaredLength = new FileInfo(tablePath).Length;
        if (declaredLength != StreamingConstants.PartitionTableBytes)
        {
            throw new InvalidOperationException(
                $"The streaming partition table must be exactly {StreamingConstants.PartitionTableBytes} bytes " +
                $"but '{tablePath}' is {declaredLength}; nothing was sent. 流式分区表必须正好 " +
                $"{StreamingConstants.PartitionTableBytes} 字节，而 '{tablePath}' 是 {declaredLength} 字节；" +
                "未发送任何内容。");
        }

        var table = await File.ReadAllBytesAsync(tablePath, ct).ConfigureAwait(false);
        if (table.Length != StreamingConstants.PartitionTableBytes)
        {
            throw new InvalidOperationException(
                $"'{tablePath}' changed while it was being read: {table.Length} bytes for a table that must be " +
                $"{StreamingConstants.PartitionTableBytes}; nothing was sent. '{tablePath}' 在读取过程中发生变化：" +
                $"读到 {table.Length} 字节，而该表必须为 {StreamingConstants.PartitionTableBytes} 字节；未发送" +
                "任何内容。");
        }

        var parsed = StreamingPartitionTable.Parse(table);
        var recognized = (parsed.Magic1 == StreamingPartitionTable.LegacyMagic1
                && parsed.Magic2 == StreamingPartitionTable.LegacyMagic2)
            || (parsed.Magic1 == StreamingPartitionTable.Partition9kMagic1
                && parsed.Magic2 == StreamingPartitionTable.Partition9kMagic2);
        if (!recognized || parsed.Entries.Count == 0)
        {
            throw new InvalidOperationException(
                $"'{tablePath}' is not a partition table the reference layouts recognize (magic " +
                    $"0x{parsed.Magic1:X8}/0x{parsed.Magic2:X8}, {parsed.Entries.Count} record(s)), so the " +
                    "irreversible table write was refused. 该文件的魔数 " +
                    $"0x{parsed.Magic1:X8}/0x{parsed.Magic2:X8} 与 {parsed.Entries.Count} 条记录不符合参考布局，" +
                    "因此已拒绝这一不可逆的分区表写入。");
        }

        return (table, parsed);
    }
    /// <summary>
    /// Requires the session to have completed the hello exchange, which is what puts it in streaming mode.
    /// <para>要求会话已经完成 hello 交换，也就是确实处在流式模式。</para>
    /// </summary>
    /// <param name="streaming">The negotiated streaming protocol. <para>已协商的流式协议实例。</para></param>
    /// <returns>The device information the streaming hello reported. <para>流式 hello 上报的设备信息。</para></returns>
    private static StreamingDeviceInfo RequireStreamingMode(StreamingProtocol streaming)
    {
        ArgumentNullException.ThrowIfNull(streaming);
        if (streaming.Device is not { } device)
        {
            throw new InvalidOperationException(
                "The target never answered the streaming hello, so the session is not in streaming mode and no " +
                "command is sent. 目标从未应答流式 hello，因此会话不处于流式模式，不会发送任何命令。");
        }

        return device;
    }
    /// <summary>
    /// Requires a single plausible reported sector size on top of the hello exchange, because every block
    /// address and length is scaled by it.
    /// <para>在完成 hello 之外还要求目标上报了唯一合理的扇区尺寸；每个块地址与长度都要按它缩放。</para>
    /// </summary>
    /// <param name="streaming">The negotiated streaming protocol. <para>已协商的流式协议实例。</para></param>
    /// <returns>The sector size the target reported. <para>目标上报的扇区尺寸。</para></returns>
    private static int RequireStreamedGeometry(StreamingProtocol streaming)
    {
        _ = RequireStreamingMode(streaming);
        return RequireReportedSectorBytes(streaming);
    }
    /// <summary>
    /// Refuses the request through the link mode the target itself reported, because the peek-only stock
    /// Qualcomm loader cannot run a NAND register sequence.
    /// <para>仅支持 peek 的原版 Qualcomm loader 无法执行 NAND 寄存器序列，因此按目标自己上报的链接模式
    /// 拒绝。</para>
    /// </summary>
    /// <param name="streaming">The negotiated streaming protocol. <para>已协商的流式协议实例。</para></param>
    private static void RequireWritableLoader(StreamingProtocol streaming)
    {
        if (streaming.NegotiatedLinkMode == StreamingMemoryLinkMode.Qualcomm)
        {
            throw new InvalidOperationException(
                "The streaming target reported the peek-only stock Qualcomm loader, so the NAND register and " +
                    "marker sequence was refused before any register write. 流式目标上报的是仅支持 peek 的原版 " +
                    "Qualcomm loader，因此在任何寄存器写入之前已拒绝这一 NAND 寄存器与标记序列。");
        }
    }

    private static StreamingBadBlockTable CreateTable(StreamingProtocol streaming, EdlStreamingNandLayout layout) =>
        new(streaming, layout.NandBase, layout.PagesPerBlock, layout.SectorsPerPage,
            layout.BadBlockByteNum, layout.BadBlockInSpareArea, StreamingBadBlockPolicy.Mark);
    /// <summary>
    /// Validates the controller layout against the field widths and keeps the NAND flash-buffer window inside
    /// the 32-bit DIAG address space.
    /// <para>按位域宽度校验控制器布局，并把 NAND 闪存缓冲区窗口限制在 32 位 DIAG 地址空间内。</para>
    /// </summary>
    /// <param name="layout">The streaming NAND controller layout. <para>流式 NAND 控制器布局。</para></param>
    private static void ValidateNandLayout(EdlStreamingNandLayout layout)
    {
        ArgumentNullException.ThrowIfNull(layout);
        if (layout.PagesPerBlock is 0 or > StreamingConstants.MaxReportedPagesPerBlock)
        {
            throw new ArgumentOutOfRangeException(nameof(layout),
                $"The streaming NAND layout declares {layout.PagesPerBlock} pages per block, outside " +
                    $"1..{StreamingConstants.MaxReportedPagesPerBlock}. 流式 NAND 布局声明每块 " +
                    $"{layout.PagesPerBlock} 页，超出 1..{StreamingConstants.MaxReportedPagesPerBlock}。");
        }

        if (layout.SectorsPerPage is 0 or > MaxSectorsPerPage)
        {
            throw new ArgumentOutOfRangeException(nameof(layout),
                $"The streaming NAND layout declares {layout.SectorsPerPage} codewords per page, outside " +
                    $"1..{MaxSectorsPerPage}. 流式 NAND 布局声明每页 {layout.SectorsPerPage} 个码字，超出 " +
                    $"1..{MaxSectorsPerPage}。");
        }

        if (layout.BadBlockByteNum > MaxBadBlockByteNumber)
        {
            throw new ArgumentOutOfRangeException(nameof(layout),
                $"The bad-marker byte position {layout.BadBlockByteNum} does not fit the 10-bit CFG1 field. " +
                $"坏块标记字节位置 {layout.BadBlockByteNum} 放不进 CFG1 的 10 位域。");
        }

        if (layout.BadBlockInSpareArea > 1)
        {
            throw new ArgumentOutOfRangeException(nameof(layout),
                $"The bad-marker in-spare-area flag must be 0 or 1, not {layout.BadBlockInSpareArea}. " +
                $"坏块标记位于 spare 区的标志必须是 0 或 1，而不是 {layout.BadBlockInSpareArea}。");
        }

        if (checked((long)layout.NandBase + FlashBufferWindowBytes) > uint.MaxValue)
        {
            throw new ArgumentOutOfRangeException(nameof(layout),
                $"The NAND flash buffer at 0x{layout.NandBase:X8} plus {FlashBufferWindowBytes} bytes leaves the " +
                    $"32-bit DIAG address space. 0x{layout.NandBase:X8} 处的 NAND 闪存缓冲区加上 " +
                    $"{FlashBufferWindowBytes} 字节已超出 32 位 DIAG 地址空间。");
        }
    }
    /// <summary>
    /// Derives the addressable erase-block count from the target-reported partition length and the layout,
    /// refusing when the length cannot hold one whole block.
    /// <para>按目标上报的分区长度与布局算出可寻址的擦除块数；长度容不下一个整块时直接拒绝。</para>
    /// </summary>
    /// <param name="partition">The device partition entry supplying the extent. <para>提供范围的设备分区
    /// 条目。</para></param>
    /// <param name="layout">The streaming NAND controller layout. <para>流式 NAND 控制器布局。</para></param>
    /// <param name="sectorBytes">The sector size the target reported. <para>目标上报的扇区尺寸。</para></param>
    /// <returns>The number of addressable erase blocks. <para>可寻址的擦除块数。</para></returns>
    private static uint RequireAddressableBlocks(StreamingPartitionEntry partition, EdlStreamingNandLayout layout,
        int sectorBytes)
    {
        ArgumentNullException.ThrowIfNull(partition);
        ArgumentNullException.ThrowIfNull(layout);
        var extentBytes = checked((long)partition.Sectors * sectorBytes);
        var blockBytes = checked((long)layout.PagesPerBlock * layout.SectorsPerPage * sectorBytes);
        if (extentBytes < blockBytes)
        {
            throw new InvalidOperationException(
                $"The device-reported {extentBytes}-byte extent of partition '{partition.Name}' does not hold a " +
                    $"single {blockBytes}-byte erase block, so no block can be addressed in it. 设备上报的分区 " +
                    $"'{partition.Name}' 只有 {extentBytes} 字节，容不下一个 {blockBytes} 字节的擦除块，因此" +
                    "无法在其中寻址任何块。");
        }

        var blocks = extentBytes / blockBytes;
        return blocks > uint.MaxValue ? uint.MaxValue : (uint)blocks;
    }
    /// <summary>
    /// Range-checks the block against both the reported block count and the uint32 ceiling of the linear page
    /// address, with checked arithmetic for both.
    /// <para>把块号对照上报块数与线性页地址的 uint32 上限双重校验；两项都用 checked 运算。</para>
    /// </summary>
    /// <param name="block">The block to address. <para>要寻址的块号。</para></param>
    /// <param name="addressableBlocks">The addressable erase-block count. <para>可寻址的擦除块数。</para></param>
    /// <param name="partition">The device partition entry supplying the extent. <para>提供范围的设备分区
    /// 条目。</para></param>
    /// <param name="layout">The streaming NAND controller layout. <para>流式 NAND 控制器布局。</para></param>
    private static void RequireBlockInRange(uint block, uint addressableBlocks, StreamingPartitionEntry partition,
        EdlStreamingNandLayout layout)
    {
        if (block >= addressableBlocks)
        {
            throw new ArgumentOutOfRangeException(nameof(block),
                $"Block {block} leaves the {addressableBlocks} erase block(s) the device-reported extent of " +
                    $"partition '{partition.Name}' holds. 块 {block} 超出设备上报的分区 '{partition.Name}' 所" +
                    $"容纳的 {addressableBlocks} 个擦除块。");
        }

        if (checked((ulong)block * layout.PagesPerBlock) > uint.MaxValue)
        {
            throw new ArgumentOutOfRangeException(nameof(block),
                $"The linear page address for block {block} with {layout.PagesPerBlock} pages per block leaves " +
                    $"the 32-bit controller address space. 块 {block} 在每块 {layout.PagesPerBlock} 页下的线性" +
                    "页地址已超出 32 位控制器地址空间。");
        }
    }
    /// <summary>
    /// Reads back the sector size the target itself reported, refusing the read when no usable geometry
    /// exists instead of falling back to a guessed 4096.
    /// <para>取回目标自己上报的扇区尺寸；没有可用几何信息时拒绝读取，绝不退回猜测的 4096。</para>
    /// </summary>
    /// <param name="streaming">The negotiated streaming protocol. <para>已协商的流式协议实例。</para></param>
    /// <returns>The sector size the target reported. <para>目标上报的扇区尺寸。</para></returns>
    private static int RequireReportedSectorBytes(StreamingProtocol streaming)
    {
        if (streaming.Device is null || !streaming.Device.TryGetReportedSectorBytes(out var sectorBytes))
        {
            throw new InvalidOperationException(
                "The streaming target has not reported a single plausible sector size, so the partition " +
                "length cannot be scaled; no fallback size is assumed. 流式目标尚未上报唯一合理的扇区尺寸，" +
                "因此无法缩放分区长度；不会退回到任何猜测尺寸。");
        }

        return sectorBytes;
    }
    /// <summary>
    /// Builds the throttled sink the streaming program loop reports into. The 1024-byte wire chunk keeps its own
    /// identity; only the emission of the streamed-byte status is bounded to one per window, and the caller
    /// flushes the newest total once the loop returns, throws or is cancelled.
    /// <para>构造流式编程循环要写入的受限节流接收器。1024 字节的线块保持自身身份，只是已流写字节状态的发布
    /// 被限制为每个窗口一次；循环返回、抛出或被取消后由调用方刷新最新的总量。</para>
    /// </summary>
    /// <param name="progress">The sink receiving the flashing progress, or <see langword="null"/>.
    /// <para>接收刷写进度的接收方，或为 <see langword="null"/>。</para></param>
    /// <param name="partitionName">The partition name attached to every emitted status.
    /// <para>附加到每条发出状态上的分区名。</para></param>
    /// <returns>The throttle to flush when the write ends, or <see langword="null"/> when there is no sink.
    /// <para>写入结束时用于刷新的节流器；没有接收方时为 <see langword="null"/>。</para></returns>
    private static ThrottledFlashByteProgress? CreateChunkThrottle(IProgress<FlashProgress>? progress,
        string partitionName)
    {
        if (progress is null)
        {
            return null;
        }

        return new ThrottledFlashByteProgress(captured =>
            progress.Report(new FlashProgress(partitionName, 50,
                $"Streamed {captured} bytes... 已流式写出 {captured} 字节...")));
    }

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
}