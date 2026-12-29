using UotanStudio.Comm.Protocols.Dfu;
using UotanStudio.Comm.Protocols.HisiSeboot;
using UotanStudio.Diagnostics;

namespace UotanStudio.Comm.Protocols.HisiComDfu;

/// <summary>Carries SEBOOT command frames and image payloads over <c>DFU_DNLOAD</c>.
/// <para>通过 <c>DFU_DNLOAD</c> 传输 SEBOOT 命令帧和镜像负载。</para></summary>
/// <remarks>
/// A command frame is zero-padded to the negotiated transfer size and sent as block zero; every block is followed by a
/// status wait that must settle in <c>dfuDNLOAD-IDLE</c>. An image write then sends the payload in transfer-size blocks
/// with ascending transaction numbers and ends with one zero-length packet followed by the manifestation wait. Every
/// command and image write requires explicit confirmation; an unconfirmed call performs no device I/O. HID DFU is not
/// supported by this layer. A failed or cancelled transfer can leave the device in an unspecified DFU state, so callers
/// must dispose the DFU session and re-enumerate before retrying.
/// <para>命令帧补零到协商的传输大小并作为块零发送；每个块之后等待状态稳定于 <c>dfuDNLOAD-IDLE</c>。镜像写入随后以递增
/// 事务号按传输大小分块发送负载，并以一个零长包结束，再接生效等待。所有命令与镜像写入都需要明确确认；未确认调用不产生
/// 任何设备 I/O。本层不支持 HID DFU。失败或取消的传输可能使设备停留在未指定的 DFU 状态，调用方必须释放 DFU 会话并
/// 重新枚举后再重试。</para>
/// </remarks>
public sealed class HisiDfuTransfer
{
    private readonly DfuDeviceSession _session;

    /// <summary>
    /// Creates a transfer engine over an opened DFU session.
    /// <para>在已打开的 DFU 会话上创建传输引擎。</para>
    /// </summary>
    /// <param name="session">The opened DFU session; it is borrowed and never disposed by this engine.
    /// <para>已打开的 DFU 会话；本引擎借用它且绝不释放。</para></param>
    /// <exception cref="ArgumentNullException"><paramref name="session"/> is <see langword="null"/>.
    /// <para><paramref name="session"/> 为空。</para></exception>
    public HisiDfuTransfer(DfuDeviceSession session)
    {
        ArgumentNullException.ThrowIfNull(session);
        _session = session;
    }

    /// <summary>
    /// Gets the negotiated transfer size in bytes used for every block sent by this engine.
    /// <para>获取本引擎发送每个块时使用的协商传输大小（字节）。</para>
    /// </summary>
    public int TransferSize => _session.TransferSize;

    /// <summary>
    /// Converts one encoded SEBOOT frame into the zero-padded DFU transfer block.
    /// <para>将一个已编码的 SEBOOT 帧转换为补零 DFU 传输块。</para>
    /// </summary>
    /// <param name="encodedFrame">A complete valid SEBOOT frame, at most <paramref name="transferSize"/> bytes.
    /// <para>完整有效的 SEBOOT 帧，最多 <paramref name="transferSize"/> 字节。</para></param>
    /// <param name="transferSize">The DFU transfer size in bytes, between 1 and 65535.
    /// <para>DFU 传输大小（字节），范围 1 至 65535。</para></param>
    /// <returns>A block of exactly <paramref name="transferSize"/> bytes: the frame followed by zero padding.
    /// <para>恰好 <paramref name="transferSize"/> 字节的块：帧后补零。</para></returns>
    /// <exception cref="ArgumentOutOfRangeException"><paramref name="transferSize"/> is outside 1..65535 or
    /// <paramref name="encodedFrame"/> is empty or longer than the transfer size.
    /// <para><paramref name="transferSize"/> 超出 1..65535，或 <paramref name="encodedFrame"/> 为空或长于传输大小。</para></exception>
    /// <exception cref="ArgumentException"><paramref name="encodedFrame"/> is not a complete valid SEBOOT frame.
    /// <para><paramref name="encodedFrame"/> 不是完整有效的 SEBOOT 帧。</para></exception>
    public static byte[] ConvertFrameToBlock(ReadOnlySpan<byte> encodedFrame, int transferSize)
    {
        if (transferSize is < 1 or > DfuConstants.MaximumTransferSize)
        {
            throw new ArgumentOutOfRangeException(nameof(transferSize), transferSize,
                $"The DFU transfer size must be between 1 and {DfuConstants.MaximumTransferSize} bytes.");
        }

        if (encodedFrame.IsEmpty || encodedFrame.Length > transferSize)
        {
            throw new ArgumentOutOfRangeException(nameof(encodedFrame), encodedFrame.Length,
                $"A SEBOOT frame block must contain between 1 and {transferSize} bytes.");
        }

        if (!HisiSebootFrameCodec.TryDecode(encodedFrame, out var frame, out var consumed) || frame is null ||
            consumed != encodedFrame.Length)
        {
            throw new ArgumentException("The bytes are not a complete valid HiSilicon SEBOOT frame.", nameof(encodedFrame));
        }

        var block = new byte[transferSize];
        encodedFrame.CopyTo(block);
        return block;
    }

    /// <summary>Sends a standalone command as block zero and waits for <c>dfuDNLOAD-IDLE</c> without a zero-length completion packet.
    /// <para>把独立命令作为块零发送并等待 <c>dfuDNLOAD-IDLE</c>，不发送零长结束包。</para></summary>
    /// <param name="encodedFrame">A complete valid SEBOOT frame, at most the negotiated transfer size.
    /// <para>完整有效的 SEBOOT 帧，最多为协商的传输大小。</para></param>
    /// <param name="confirmed">Explicit authorization for this device write; when false no device I/O occurs.
    /// <para>本次设备写入的明确授权；为 false 时不产生任何设备 I/O。</para></param>
    /// <param name="cancellationToken">Cancels the transfer. <para>取消传输。</para></param>
    /// <returns>A task completing after the command block reports <c>dfuDNLOAD-IDLE</c>.
    /// <para>命令块报告 <c>dfuDNLOAD-IDLE</c> 后完成的任务。</para></returns>
    /// <exception cref="InvalidOperationException">Missing confirmation. <para>缺少确认。</para></exception>
    /// <exception cref="ArgumentException"><paramref name="encodedFrame"/> is not a complete valid SEBOOT frame.
    /// <para><paramref name="encodedFrame"/> 不是完整有效的 SEBOOT 帧。</para></exception>
    /// <exception cref="ArgumentOutOfRangeException">The frame is longer than the negotiated transfer size.
    /// <para>帧长于协商的传输大小。</para></exception>
    /// <exception cref="DfuProtocolException">The device reported an error state or did not settle in
    /// <c>dfuDNLOAD-IDLE</c>. <para>设备上报错误状态或未稳定于 <c>dfuDNLOAD-IDLE</c>。</para></exception>
    /// <exception cref="TimeoutException">A status poll timed out. <para>状态轮询超时。</para></exception>
    /// <exception cref="OperationCanceledException">Cancellation was requested. <para>请求已取消。</para></exception>
    public async Task SendFrameAsync(ReadOnlyMemory<byte> encodedFrame, bool confirmed,
        CancellationToken cancellationToken = default)
    {
        HisiDfuValidation.RequireConfirmed(confirmed);
        var block = ConvertFrameToBlock(encodedFrame.Span, _session.TransferSize);
        cancellationToken.ThrowIfCancellationRequested();
        await SendBlockAsync(0, block, cancellationToken).ConfigureAwait(false);
    }

    /// <summary>
    /// Sends one SEBOOT download command frame followed by raw image payload through <c>DFU_DNLOAD</c> and ends the
    /// transfer with a zero-length packet.
    /// <para>经 <c>DFU_DNLOAD</c> 发送一个 SEBOOT 下载命令帧及其后的原始镜像负载，并以零长包结束传输。</para>
    /// </summary>
    /// <remarks>
    /// Block zero carries the zero-padded command frame; blocks 1..N carry the payload in transfer-size chunks, the
    /// last one possibly shorter; block N+1 is the zero-length completion packet followed by the manifestation wait.
    /// Every command and payload block must settle in <c>dfuDNLOAD-IDLE</c>. The content stream is read from its current
    /// position, left open, and must supply exactly <paramref name="contentLength"/> bytes.
    /// <para>块零携带补零的命令帧；块 1..N 以传输大小为块发送负载，最后一块可较短；块 N+1 是零长结束包，随后等待生效。
    /// 每个命令块与负载块都必须稳定于 <c>dfuDNLOAD-IDLE</c>。内容流从当前位置读取、不被关闭，且必须恰好提供
    /// <paramref name="contentLength"/> 字节。</para>
    /// </remarks>
    /// <param name="encodedFrame">A complete valid SEBOOT image download frame, at most the negotiated transfer size.
    /// <para>完整有效的 SEBOOT 镜像下载帧，最多为协商的传输大小。</para></param>
    /// <param name="content">Readable stream positioned at the first image byte; left open.
    /// <para>定位到镜像首字节的可读流；不被关闭。</para></param>
    /// <param name="contentLength">Exact image byte count sent after the command frame; must fit the 16-bit block space.
    /// <para>命令帧之后发送的精确镜像字节数；必须符合 16 位块号空间。</para></param>
    /// <param name="confirmed">Explicit authorization for this device write; when false no device I/O occurs.
    /// <para>本次设备写入的明确授权；为 false 时不产生任何设备 I/O。</para></param>
    /// <param name="progress">Optional sink receiving cumulative payload bytes after each data block.
    /// <para>可选进度接收器，每发送一个数据块后接收累计负载字节数。</para></param>
    /// <param name="cancellationToken">Cancels the transfer; no completion packet is sent when cancellation occurs.
    /// <para>取消传输；取消时不发送结束包。</para></param>
    /// <returns>A task completing after manifestation finishes or reports <c>dfuMANIFEST-WAIT-RESET</c>.
    /// <para>生效完成或报告 <c>dfuMANIFEST-WAIT-RESET</c> 后完成的任务。</para></returns>
    /// <exception cref="InvalidOperationException">Missing confirmation. <para>缺少确认。</para></exception>
    /// <exception cref="ArgumentException"><paramref name="encodedFrame"/> is not a complete valid frame or
    /// <paramref name="content"/> is not readable. <para><paramref name="encodedFrame"/> 不是完整有效的帧，或
    /// <paramref name="content"/> 不可读。</para></exception>
    /// <exception cref="ArgumentOutOfRangeException">The frame or image length is outside its allowed range.
    /// <para>帧或镜像长度超出允许范围。</para></exception>
    /// <exception cref="EndOfStreamException">The stream ended before <paramref name="contentLength"/> bytes.
    /// <para>流在 <paramref name="contentLength"/> 字节之前结束。</para></exception>
    /// <exception cref="DfuProtocolException">A block reported an error state or an unexpected state.
    /// <para>某块上报错误状态或意外状态。</para></exception>
    /// <exception cref="TimeoutException">A status poll or manifestation wait timed out.
    /// <para>状态轮询或生效等待超时。</para></exception>
    /// <exception cref="OperationCanceledException">Cancellation was requested. <para>请求已取消。</para></exception>
    public async Task WriteImageAsync(ReadOnlyMemory<byte> encodedFrame, Stream content, long contentLength,
        bool confirmed, IProgress<long>? progress = null, CancellationToken cancellationToken = default)
    {
        HisiDfuValidation.RequireConfirmed(confirmed);
        ArgumentNullException.ThrowIfNull(content);
        if (!content.CanRead)
        {
            throw new ArgumentException("The image stream must be readable.", nameof(content));
        }

        var transferSize = _session.TransferSize;
        HisiDfuValidation.ValidateImageLengthForTransfer(contentLength, transferSize, int.MaxValue);
        var commandBlock = ConvertFrameToBlock(encodedFrame.Span, transferSize);
        cancellationToken.ThrowIfCancellationRequested();
        await SendBlockAsync(0, commandBlock, cancellationToken).ConfigureAwait(false);
        var buffer = new byte[transferSize];
        long sent = 0;
        var block = 1;
        while (sent < contentLength)
        {
            cancellationToken.ThrowIfCancellationRequested();
            var chunk = (int)Math.Min(transferSize, contentLength - sent);
            await ReadExactlyAsync(content, buffer, chunk, cancellationToken).ConfigureAwait(false);
            await SendBlockAsync((ushort)block, buffer.AsMemory(0, chunk), cancellationToken).ConfigureAwait(false);
            block++;
            sent += chunk;
            progress?.Report(sent);
        }

        cancellationToken.ThrowIfCancellationRequested();
        try
        {
            await _session.DownloadAsync((ushort)block, ReadOnlyMemory<byte>.Empty, cancellationToken).ConfigureAwait(false);
        }
        catch (IOException error) when (error is not DfuProtocolException)
        {
            HisiDfuValidation.TagTransferFailure(error);
            throw;
        }

        await _session.WaitForManifestAsync(cancellationToken).ConfigureAwait(false);
    }

    private async Task SendBlockAsync(ushort blockNumber, ReadOnlyMemory<byte> data, CancellationToken cancellationToken)
    {
        try
        {
            await _session.DownloadAsync(blockNumber, data, cancellationToken).ConfigureAwait(false);
        }
        catch (IOException error) when (error is not DfuProtocolException)
        {
            HisiDfuValidation.TagTransferFailure(error);
            throw;
        }

        var settled = await _session.WaitForDownloadSettledAsync(cancellationToken).ConfigureAwait(false);
        if (settled.State != DfuState.DownloadIdle)
        {
            throw new DfuProtocolException(
                $"The DFU device reported {DfuDescriptions.Describe(settled.State)} instead of dfuDNLOAD-IDLE after a HiSilicon SEBOOT block.",
                settled);
        }
    }

    private static async Task ReadExactlyAsync(Stream source, byte[] buffer, int count,
        CancellationToken cancellationToken)
    {
        var offset = 0;
        while (offset < count)
        {
            var read = await source.ReadAsync(buffer.AsMemory(offset, count - offset), cancellationToken)
                .ConfigureAwait(false);
            if (read == 0)
            {
                throw ErrorCodeTag.Tag(
                    new EndOfStreamException("The HiSilicon image stream ended before its declared length."),
                    new ErrorCode(HisiDfuValidation.ImageInvalidErrorCode));
            }

            offset += read;
        }
    }
}