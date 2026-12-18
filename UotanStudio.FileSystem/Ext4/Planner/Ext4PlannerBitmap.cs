namespace UotanStudio.FileSystem.Ext4.Planner;

/// <summary>Compact block and inode bit map with LSB-first packed ranges.
/// <para>采用 LSB 优先打包区间的紧凑块与 inode 位图。</para></summary>
internal sealed class Ext4PlannerBitmap
{
    private readonly long start;
    private readonly long end;
    private readonly long realEnd;
    private readonly byte[] bits;

    public Ext4PlannerBitmap(long start, long end, long realEnd)
    {
        this.start = start;
        this.end = end;
        this.realEnd = realEnd;
        var count = realEnd - start + 1;
        if (count <= 0)
        {
            throw new ArgumentOutOfRangeException(nameof(realEnd));
        }
        bits = new byte[(count + 7) / 8];
    }

    public long Start => start;

    public long End => end;

    public long RealEnd => realEnd;

    private bool InRange(long bit) => bit >= start && bit <= realEnd;

    public bool Test(long bit)
    {
        if (!InRange(bit))
        {
            return false;
        }
        var index = bit - start;
        return (bits[index >> 3] & (1 << (int)(index & 7))) != 0;
    }

    public void Set(long bit)
    {
        if (!InRange(bit))
        {
            return;
        }
        var index = bit - start;
        bits[index >> 3] |= (byte)(1 << (int)(index & 7));
    }

    public void Clear(long bit)
    {
        if (!InRange(bit))
        {
            return;
        }
        var index = bit - start;
        bits[index >> 3] &= (byte)~(1 << (int)(index & 7));
    }

    public void SetRange(long first, long count)
    {
        for (long i = 0; i < count; i++)
        {
            Set(first + i);
        }
    }

    public void ClearRange(long first, long count)
    {
        for (long i = 0; i < count; i++)
        {
            Clear(first + i);
        }
    }

    public bool TestFreeRange(long first, long count)
    {
        for (long i = 0; i < count; i++)
        {
            if (Test(first + i))
            {
                return false;
            }
        }
        return true;
    }

    public bool FindFirstZero(long from, long to, out long found)
    {
        if (from < start)
        {
            from = start;
        }
        if (to > end)
        {
            to = end;
        }
        for (var i = from; i <= to; i++)
        {
            if (!Test(i))
            {
                found = i;
                return true;
            }
        }
        found = 0;
        return false;
    }

    public bool FindFirstSet(long from, long to, out long found)
    {
        if (from < start)
        {
            from = start;
        }
        if (to > end)
        {
            to = end;
        }
        for (var i = from; i <= to; i++)
        {
            if (Test(i))
            {
                found = i;
                return true;
            }
        }
        found = 0;
        return false;
    }

    public void GetPackedBits(long firstBit, int count, Span<byte> dest)
    {
        var bytes = count / 8;
        dest[..bytes].Clear();
        for (var i = 0; i < count; i++)
        {
            if (Test(firstBit + i))
            {
                dest[i >> 3] |= (byte)(1 << (i & 7));
            }
        }
    }

    public void SetPackedBits(long firstBit, int count, ReadOnlySpan<byte> source)
    {
        for (var i = 0; i < count; i++)
        {
            if ((source[i >> 3] & (1 << (i & 7))) != 0)
            {
                Set(firstBit + i);
            }
            else
            {
                Clear(firstBit + i);
            }
        }
    }
}