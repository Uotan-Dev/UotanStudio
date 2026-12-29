using System.Buffers.Binary;
using UotanStudio.Comm.Protocols.Common.Evidence;

namespace UotanStudio.Comm.Protocols.Mtk;

public sealed partial class MtkSession
{
    /// <summary>Reads a bounded Boot ROM memory window through read-only <c>0xD1</c> exchanges and returns the bytes in little-endian memory order.
    /// <para>通过只读 <c>0xD1</c> 交换读取有界的 Boot ROM 内存窗口，并按小端内存顺序返回字节。</para></summary>
    /// <remarks>
    /// The exchange uses the READ32 framing of <see cref="ReadPreloader32DirectAsync"/> but keeps the full
    /// <see cref="MtkDaMemoryAccess.MaximumWordLoopReadBytes"/> exchange ceiling instead of the smaller preloader
    /// handler chunk. It is accepted only while the session is in the preloader command stage: the bootloader
    /// state reached by <see cref="InitializeAsync"/> before any download-agent upload begins. This path issues
    /// no memory write, jump, reset or authentication exchange.
    /// <para>该交换使用 <see cref="ReadPreloader32DirectAsync"/> 的 READ32 帧结构，但保留完整的
    /// <see cref="MtkDaMemoryAccess.MaximumWordLoopReadBytes"/> 单次交换上限，而不是更小的 preloader 处理分块。
    /// 仅在会话处于 preloader 命令阶段（即 <see cref="InitializeAsync"/> 达成、且任何下载代理上传开始之前的
    /// bootloader 状态）时接受。此路径不发出内存写入、跳转、复位或认证交换。</para>
    /// </remarks>
    /// <param name="address">The first memory address, supplied four-byte aligned. <para>起始内存地址，按四字节对齐传入。</para></param>
    /// <param name="length">The positive byte count, at most <see cref="MtkDaMemoryAccess.MaximumBulkReadBytes"/>.
    /// <para>正数字节数，最多 <see cref="MtkDaMemoryAccess.MaximumBulkReadBytes"/>。</para></param>
    /// <param name="cancellationToken">The operation cancellation token. <para>操作取消令牌。</para></param>
    /// <returns>Exactly <paramref name="length"/> bytes in little-endian memory order.
    /// <para>按小端内存顺序排列的、恰好 <paramref name="length"/> 字节。</para></returns>
    /// <exception cref="InvalidOperationException">The transport is disconnected, the session is not in the bootloader state, or a download-agent upload has begun.
    /// <para>传输已断开、会话不处于 bootloader 状态，或下载代理上传已开始。</para></exception>
    /// <exception cref="ArgumentOutOfRangeException"><paramref name="length"/> is not positive or exceeds the read ceiling, <paramref name="address"/> is not four-byte aligned, or the window leaves the 32-bit address space or enters the eFuse window; no byte was sent.
    /// <para><paramref name="length"/> 非正或超过读取上限，<paramref name="address"/> 未按四字节对齐，或窗口越出 32 位地址空间或进入 eFuse 窗口；未发送任何字节。</para></exception>
    /// <exception cref="MtkProtocolException">An echo, status word or payload was refused, malformed or short; the session faults.
    /// <para>回显、状态字或载荷被拒绝、格式错误或过短；会话进入 fault 状态。</para></exception>
    /// <exception cref="OperationCanceledException">The caller cancelled at any cooperative point; the session faults when cancellation interrupts an exchange.
    /// <para>调用方在任一协作点取消；取消打断交换时会话进入 fault 状态。</para></exception>
    /// <exception cref="ObjectDisposedException">The session is disposed. <para>会话已被释放。</para></exception>
    public async Task<byte[]> ReadBootRomMemoryAsync(uint address, int length,
        CancellationToken cancellationToken = default)
    {
        RequirePreloaderCommandStage();
        ArgumentOutOfRangeException.ThrowIfNegativeOrZero(length);
        ArgumentOutOfRangeException.ThrowIfGreaterThan(length, MtkDaMemoryAccess.MaximumBulkReadBytes);
        if ((address & (MtkDaMemoryAccess.RegisterCellBytes - 1)) != 0)
        {
            throw new ArgumentOutOfRangeException(nameof(address), address,
                "The Boot ROM memory window must start at a four-byte aligned address.");
        }
        RequireDaMemoryWindow(address, checked((length + MtkDaMemoryAccess.RegisterCellBytes - 1)
            & ~(MtkDaMemoryAccess.RegisterCellBytes - 1)));
        await _operation.WaitAsync(cancellationToken).ConfigureAwait(false);
        try
        {
            try
            {
                var data = new byte[length];
                var position = 0;
                while (position < length)
                {
                    cancellationToken.ThrowIfCancellationRequested();
                    var chunkBytes = Math.Min(MtkDaMemoryAccess.MaximumWordLoopReadBytes, length - position);
                    var wordCount = MtkDaMemoryAccess.ComputeWordCount(chunkBytes);
                    var payload = await ReadPreloaderWordsOwnedAsync(PreloaderRead32Command,
                        checked(address + (uint)position), wordCount, MtkDaMemoryAccess.RegisterCellBytes,
                        cancellationToken).ConfigureAwait(false);
                    for (var word = 0; word < wordCount; word++)
                    {
                        var value = BinaryPrimitives.ReadUInt32BigEndian(
                            payload.AsSpan(word * MtkDaMemoryAccess.RegisterCellBytes));
                        var offsetInChunk = word * MtkDaMemoryAccess.RegisterCellBytes;
                        var destination = data.AsSpan(position + offsetInChunk,
                            Math.Min(MtkDaMemoryAccess.RegisterCellBytes, chunkBytes - offsetInChunk));
                        for (var index = 0; index < destination.Length; index++)
                        {
                            destination[index] = (byte)(value >> (index * 8));
                        }
                    }

                    position += chunkBytes;
                }

                RecordSecurityEvidence("preloader-command", CommandOutcomeKind.Completed,
                    $"bootrom READ32 0x{address:X8}+0x{length:X}.");
                return data;
            }
            catch
            {
                FaultPreloaderCommands();
                throw;
            }
        }
        finally
        {
            _operation.Release();
        }
    }
}