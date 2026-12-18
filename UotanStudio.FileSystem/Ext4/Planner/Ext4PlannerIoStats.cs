namespace UotanStudio.FileSystem.Ext4.Planner;

/// <summary>Simulates an 8-block write cache to compute the bytes-written accounting used by <c>s_kbytes_written</c>.
/// <para>模拟 8 块写入缓存，计算 <c>s_kbytes_written</c> 依赖的写入字节统计。</para></summary>
internal sealed class Ext4PlannerIoStats
{
    private const int CacheSize = 8;
    private const int WriteDirectSize = 4;
    private readonly CacheEntry[] cache = new CacheEntry[CacheSize];
    private long accessTime;
    private readonly int blockSize;

    private struct CacheEntry
    {
        public long Block;
        public bool InUse;
        public bool Dirty;
        public long AccessTime;
    }

    public Ext4PlannerIoStats(int blockSize)
    {
        this.blockSize = blockSize;
    }

    public long BytesWritten { get; private set; }

    public void RawWrite(long bytes) => BytesWritten += bytes;

    private CacheEntry Find(long block, out int slot)
    {
        var oldestSlot = -1;
        var unusedSlot = -1;
        for (var i = 0; i < CacheSize; i++)
        {
            if (!cache[i].InUse)
            {
                if (unusedSlot < 0)
                {
                    unusedSlot = i;
                }
                continue;
            }
            if (cache[i].Block == block)
            {
                cache[i].AccessTime = ++accessTime;
                slot = i;
                return cache[i];
            }
            if (oldestSlot < 0 || cache[i].AccessTime < cache[oldestSlot].AccessTime)
            {
                oldestSlot = i;
            }
        }
        slot = unusedSlot >= 0 ? unusedSlot : oldestSlot;
        return default;
    }

    private void Reuse(int slot, long block)
    {
        if (slot < 0)
        {
            return;
        }
        ref var entry = ref cache[slot];
        if (entry.InUse && entry.Dirty)
        {
            BytesWritten += blockSize;
        }
        entry.InUse = true;
        entry.Dirty = false;
        entry.Block = block;
        entry.AccessTime = ++accessTime;
    }

    public void ReadBlock(long block)
    {
        if (Find(block, out var slot).InUse)
        {
            return;
        }
        Reuse(slot, block);
    }

    public void WriteBlock(long block)
    {
        var found = Find(block, out var slot);
        if (!found.InUse)
        {
            Reuse(slot, block);
        }
        cache[slot].Dirty = true;
        cache[slot].AccessTime = ++accessTime;
    }

    public void WriteBlocks(long block, int count)
    {
        if (count < 0 || count > WriteDirectSize)
        {
            FlushAll(true);
            RawWrite(count == 1 ? blockSize : count < 0 ? -count : (long)count * blockSize);
            return;
        }
        for (var i = 0; i < count; i++)
        {
            WriteBlock(block + i);
        }
    }

    public void FlushAll(bool invalidate)
    {
        for (var i = 0; i < CacheSize; i++)
        {
            if (!cache[i].InUse || !cache[i].Dirty)
            {
                continue;
            }
            BytesWritten += blockSize;
            cache[i].Dirty = false;
            if (invalidate)
            {
                cache[i].InUse = false;
            }
        }
    }

    public void WriteSuperblockDirect(ReadOnlySpan<byte> data)
    {
        FlushAll(true);
        RawWrite(data.Length);
    }
}