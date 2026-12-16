using System.Collections.Concurrent;

namespace UotanStudio.Compress.Processor.Lz4.Internal;

/// <summary>
/// Pinned LZ4 state of a frame encoder stream : the fast hash table, and the HC tables (allocated on first need).
/// Pinned, since the block encoder of a frame keeps pointers to them : they can't come from <see cref="System.Buffers.ArrayPool{T}"/>.
/// Pooled across streams : at most one instance per processor is kept. Their content is reset at each frame start.
/// </summary>
internal sealed class FrameEncoderResources
{
    private static readonly ConcurrentQueue<FrameEncoderResources> s_pool = new();
    private static int s_pooledCount;

    public readonly ulong[] FastTable = GC.AllocateArray<ulong>(LZ4Fast.LZ4_HASHTABLESIZE / sizeof(ulong), pinned: true);

    public LZ4HC.Workspace? HcWorkspace { get; private set; }

    /// <summary>Takes resources from the pool (or new ones), with HC tables if <paramref name="hc"/>.</summary>
    public static FrameEncoderResources Rent(bool hc)
    {
        if (!s_pool.TryDequeue(out FrameEncoderResources? resources))
        {
            resources = new FrameEncoderResources();
        }
        else
        {
            Interlocked.Decrement(ref s_pooledCount);
        }

        if (hc)
        {
            resources.HcWorkspace ??= new LZ4HC.Workspace();
        }

        return resources;
    }

    /// <summary>Gives resources back to the pool : they must no longer be used.</summary>
    public static void Return(FrameEncoderResources resources)
    {
        if (Interlocked.Increment(ref s_pooledCount) <= Environment.ProcessorCount)
        {
            s_pool.Enqueue(resources);
        }
        else
        {
            Interlocked.Decrement(ref s_pooledCount);
        }
    }
}