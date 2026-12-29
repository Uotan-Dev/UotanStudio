using System.Buffers;
using System.Runtime.ExceptionServices;

namespace UotanStudio.FileSystem.Erofs.Parser;

/// <summary>
/// EROFS parser part that owns the bounded pcluster decode pipeline: a ring of reusable slots with one
/// long-lived decode worker per slot, and the shared lane budget that nests the pipeline under the parallel
/// extraction workers instead of on top of them.
/// <para>EROFS 解析器的组成部分，提供有界 pcluster 解码流水线：环形的可复用槽位、每个槽位一个长期工作者，
/// 以及把流水线嵌套在并行解包工作者之下而不是叠加在其上的共享通道预算。</para>
/// </summary>
public sealed partial class ErofsParser
{
    private const int PipelinedDecodeMinInodeBytes = 64 * 1024;

    private static class DecodeLaneBudget
    {
        private static int _claimedLanes;

        /// <summary>Reserves the lane the calling inode writer occupies while it prefetches and writes.
        /// <para>为调用方 inode 写出者预留其在预取与写出期间占用的通道。</para>
        /// </summary>
        internal static void EnterFile() => Interlocked.Increment(ref _claimedLanes);

        /// <summary>Releases the lane reserved by <see cref="EnterFile"/>.
        /// <para>释放由 <see cref="EnterFile"/> 预留的通道。</para>
        /// </summary>
        internal static void ExitFile() => Interlocked.Decrement(ref _claimedLanes);

        /// <summary>
        /// Claims decode workers for one inode out of the lanes no other writer holds, capped by the inode's own
        /// frame count. The claim is best effort: a writer that finds no spare lane keeps decoding sequentially.
        /// <para>从其他写出者未占用的通道中为单个 inode 申领解码工作者，并按该 inode 的帧数封顶。申领是尽力而为的：
        /// 找不到空闲通道的写出者继续顺序解码。</para>
        /// </summary>
        /// <param name="requested">Workers the memory budget would allow. <para>内存预算允许的工作者数量。</para></param>
        /// <param name="frameCount">Frames the inode can decode in parallel. <para>该 inode 可并行解码的帧数。</para></param>
        /// <returns>The claimed worker count, zero when no lane is spare. <para>申领到的工作者数量；没有空闲通道时为零。</para></returns>
        internal static int ClaimWorkers(int requested, int frameCount)
        {
            var wanted = Math.Min(requested, Math.Max(0, frameCount - 1));
            while (wanted > 0)
            {
                var claimed = Volatile.Read(ref _claimedLanes);
                var available = Core.FirmwareParallelism.Workers - claimed;
                if (claimed == 0)
                {
                    available--;
                }

                var take = Math.Min(wanted, available);
                if (take <= 0)
                {
                    return 0;
                }

                if (Interlocked.CompareExchange(ref _claimedLanes, claimed + take, claimed) == claimed)
                {
                    return take;
                }
            }

            return 0;
        }

        /// <summary>Returns decode workers claimed by <see cref="ClaimWorkers"/>.
        /// <para>归还由 <see cref="ClaimWorkers"/> 申领的解码工作者。</para>
        /// </summary>
        /// <param name="workers">Claimed worker count; non-positive values are ignored.
        /// <para>已申领的工作者数量；非正值被忽略。</para></param>
        internal static void ReleaseWorkers(int workers)
        {
            if (workers > 0)
            {
                Interlocked.Add(ref _claimedLanes, -workers);
            }
        }
    }

    private sealed class CompressedDecodePipeline : IDisposable
    {
        private readonly ErofsParser _parser;
        private readonly ulong _nid;
        private readonly DecodeSlot[] _slots;
        private readonly Task[] _workers;
        private readonly SemaphoreSlim _filled = new(0);
        private int _produced;
        private int _nextFrame = -1;
        private int _stop;
        private bool _disposed;

        /// <summary>Creates the slots and starts one decode worker per slot.
        /// <para>创建槽位并为每个槽位启动一个解码工作者。</para>
        /// </summary>
        /// <param name="parser">Parser owning the decoder state the workers borrow.
        /// <para>工作者借用其解码器状态的解析器。</para></param>
        /// <param name="nid">Inode whose frames the workers decode. <para>工作者解码其帧的 inode。</para></param>
        /// <param name="workers">Number of slots and decode workers; at least <c>2</c>.
        /// <para>槽位与解码工作者的数量；至少为 <c>2</c>。</para></param>
        internal CompressedDecodePipeline(ErofsParser parser, ulong nid, int workers)
        {
            _parser = parser;
            _nid = nid;
            _slots = new DecodeSlot[workers];
            _workers = new Task[workers];
            for (var slot = 0; slot < workers; slot++)
            {
                _slots[slot] = new DecodeSlot();
            }

            try
            {
                for (var worker = 0; worker < workers; worker++)
                {
                    _workers[worker] = Task.Run(DecodeLoop);
                }
            }
            catch
            {
                Interlocked.Exchange(ref _stop, 1);
                _filled.Release(workers);
                throw;
            }
        }

        /// <summary>Slot carrying the frame at <paramref name="index"/>.
        /// <para>承载第 <paramref name="index"/> 帧的槽位。</para>
        /// </summary>
        /// <param name="index">Zero-based logical frame index. <para>从零开始的逻辑帧索引。</para></param>
        /// <returns>The slot the frame occupies. <para>该帧占用的槽位。</para></returns>
        internal DecodeSlot SlotAt(int index) => _slots[index % _slots.Length];

        /// <summary>Publishes the frame staged in the newest slot to a decode worker.
        /// <para>把最新槽位中暂存的帧发布给一个解码工作者。</para>
        /// </summary>
        /// <param name="count">Number of frames published so far, including this one.
        /// <para>迄今已发布的帧数，含本次。</para></param>
        internal void Publish(int count)
        {
            Volatile.Write(ref _produced, count);
            _filled.Release();
        }

        /// <summary>Wakes every worker and waits until all of them stopped.
        /// <para>唤醒全部工作者并等待它们全部停止。</para>
        /// </summary>
        internal void Stop()
        {
            if (Interlocked.Exchange(ref _stop, 1) != 0)
            {
                return;
            }

            _filled.Release(_workers.Length);
            for (var worker = 0; worker < _workers.Length; worker++)
            {
                try
                {
                    _workers[worker].Wait();
                }
                catch (AggregateException)
                {
                }
            }
        }

        /// <inheritdoc/>
        public void Dispose()
        {
            if (_disposed)
            {
                return;
            }

            _disposed = true;
            Stop();
            _filled.Dispose();
            foreach (var slot in _slots)
            {
                slot.Dispose();
            }
        }

        private void DecodeLoop()
        {
            while (true)
            {
                _filled.Wait();
                if (Volatile.Read(ref _stop) != 0)
                {
                    return;
                }

                var index = Interlocked.Increment(ref _nextFrame);
                if (index >= Volatile.Read(ref _produced))
                {
                    return;
                }

                var slot = _slots[index % _slots.Length];
                try
                {
                    _parser.DecodeEncodedPcluster(_nid, slot.Frame);
                    slot.Failure = null;
                }
                catch (Exception ex)
                {
                    slot.Failure = ExceptionDispatchInfo.Capture(ex);
                }

                slot.Ready.Set();
            }
        }
    }

    private sealed class DecodeSlot : IDisposable
    {
        internal byte[] Compressed = [];

        internal byte[] Decoded = [];

        internal EncodedPcluster Frame;

        internal ExceptionDispatchInfo? Failure;

        internal ManualResetEventSlim Ready { get; } = new(false);

        /// <summary>Clears the completion signal before the slot carries another frame.
        /// <para>在槽位承载另一帧前清除完成信号。</para>
        /// </summary>
        internal void Prepare() => Ready.Reset();

        /// <inheritdoc/>
        public void Dispose()
        {
            Ready.Dispose();
            if (Compressed.Length > 0)
            {
                ArrayPool<byte>.Shared.Return(Compressed);
                Compressed = [];
            }

            if (Decoded.Length > 0)
            {
                ArrayPool<byte>.Shared.Return(Decoded);
                Decoded = [];
            }
        }
    }
}