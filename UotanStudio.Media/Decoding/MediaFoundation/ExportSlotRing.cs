namespace UotanStudio.Media.Decoding.MediaFoundation;

internal sealed class MediaFoundationExportSlot
{
    internal required nint Texture { get; init; }
    internal required nint OutputView { get; init; }
    internal required nint KeyedMutex { get; init; }
    internal required nint SharedHandle { get; init; }
}

internal sealed class ExportSlotRing<TSlot> : IDisposable where TSlot : class
{
    private sealed class Entry(TSlot slot)
    {
        public readonly TSlot Slot = slot;
        public bool Open = true;
    }

    private readonly Lock _gateLock = new();
    private readonly List<Entry> _entries = [];
    private readonly Func<int, TSlot> _createSlot;
    private readonly Action<TSlot> _destroySlot;
    private readonly Func<TSlot, bool> _tryAcquire;
    private bool _disposed;
    private long _submitted, _dropped;

    /// <summary>
    /// Creates the ring; <paramref name="createSlot"/> runs once per index before the constructor returns.
    /// <para>创建槽位环；<paramref name="createSlot"/> 在构造函数返回前按索引逐个执行。</para>
    /// </summary>
    /// <exception cref="InvalidOperationException">
    /// A slot creation failed after earlier slots were created; created slots are destroyed before the
    /// exception propagates.
    /// <para>在先前槽位已创建后某个槽位创建失败；已创建的槽位会在异常传播前被销毁。</para>
    /// </exception>
    internal ExportSlotRing(int capacity, Func<int, TSlot> createSlot, Action<TSlot> destroySlot, Func<TSlot, bool> tryAcquire)
    {
        _createSlot = createSlot;
        _destroySlot = destroySlot;
        _tryAcquire = tryAcquire;
        try
        {
            for (var index = 0; index < capacity; index++) _entries.Add(new Entry(createSlot(index)));
        }
        catch
        {
            Dispose();
            throw;
        }
    }

    internal long SubmittedFrames => Interlocked.Read(ref _submitted);
    internal long DroppedFrames => Interlocked.Read(ref _dropped);

    /// <summary>
    /// Rents the first open slot the acquire probe accepts, or <see langword="null"/> (and counts a drop)
    /// when every slot is gated or acquisition fails.
    /// <para>租用第一个探针接受且闸门打开的槽位；全部槽位被关闭或获取失败时返回
    /// <see langword="null"/> 并计一次丢帧。</para>
    /// </summary>
    internal TSlot? Rent()
    {
        lock (_gateLock)
        {
            if (_disposed) return null;
            foreach (Entry entry in _entries)
            {
                if (!entry.Open || !_tryAcquire(entry.Slot)) continue;
                return entry.Slot;
            }
        }
        Interlocked.Increment(ref _dropped);
        return null;
    }

    /// <summary>
    /// Closes the gate after the producer handed the texture off to the consumer; the slot becomes
    /// rentable again once <see cref="MarkPresented(TSlot)"/> reports the compositor update finished.
    /// <para>生产方把纹理移交给消费方后关闭闸门；待 <see cref="MarkPresented(TSlot)"/> 报告合成器更新完成后槽位方可再次租用。</para>
    /// </summary>
    internal void CloseGate(TSlot slot)
    {
        lock (_gateLock)
        {
            if (_disposed) return;
            Find(slot).Open = false;
            Interlocked.Increment(ref _submitted);
        }
    }

    /// <summary>
    /// Opens the gate after the compositor update completed; idempotent per handoff, and a no-op after disposal.
    /// <para>合成器更新完成后打开闸门；每次移交只生效一次，销毁后为空操作。</para>
    /// </summary>
    internal void MarkPresented(TSlot slot) => MarkPresented(slot, open: true);

    /// <summary>
    /// Opens the gate only when <paramref name="open"/> is set, so a late duplicate report cannot reopen a
    /// newer handoff's gate.
    /// <para>仅在 <paramref name="open"/> 为真时打开闸门，迟到的重复报告不会打开更新一次移交的闸门。</para>
    /// </summary>
    internal void MarkPresented(TSlot slot, bool open)
    {
        lock (_gateLock)
        {
            if (_disposed || !open) return;
            Find(slot).Open = true;
        }
    }

    private Entry Find(TSlot slot)
    {
        foreach (Entry entry in _entries)
            if (ReferenceEquals(entry.Slot, slot)) return entry;
        throw new InvalidOperationException("The slot does not belong to this ring.");
    }

    public void Dispose()
    {
        TSlot[] leaked;
        lock (_gateLock)
        {
            if (_disposed) return;
            _disposed = true;
            leaked = new TSlot[_entries.Count];
            for (var index = 0; index < _entries.Count; index++) leaked[index] = _entries[index].Slot;
            _entries.Clear();
        }
        foreach (TSlot slot in leaked) _destroySlot(slot);
    }
}