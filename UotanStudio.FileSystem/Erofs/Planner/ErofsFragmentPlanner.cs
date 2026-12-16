using System.Buffers.Binary;
using System.Numerics;
using UotanStudio.Hash.Crc32c;
using UotanStudio.Hash.Digests;

namespace UotanStudio.FileSystem.Erofs.Planner;

/// <summary>
/// The fragment planner: it owns the staged packed data and two dedupe tables, and it decides which file tails and
/// sub-block files are packed, which encoded pclusters and extents are reused, and how a fragment is committed.
/// Every buffer allocation stays with the module that calls it.
/// <para>fragment 规划器：它拥有暂存的 packed 数据与两张去重表，决定哪些文件尾部与不足一块的文件被打包、
/// 哪些编码后的 pcluster 与 extent 被复用，以及 fragment 如何提交。所有缓冲分配仍归调用它的模块所有。</para>
/// </summary>
/// <remarks>
/// <para>Fragment buckets are not locked: one file is prepared, compressed and committed before the next one starts,
/// so the observable order is that of a single directory-walk worker.</para>
/// <para>fragment 桶不加锁：一个文件被准备、压缩并提交之后才开始下一个，因此可观测的顺序等同于单一目录遍历
/// 工作者所产生的顺序。</para>
/// </remarks>
internal sealed class ErofsFragmentPlanner
{
    private readonly ErofsPackedInode _packed;
    private readonly ErofsDedupeExtTable? _dedupeExt;

    /// <summary>Creates the planner for one build (<c>erofs_packedfile_init()</c> plus the dedupe initialisation
    /// of <c>erofs_importer_init()</c> and <c>mkfs/main.c</c>).
    /// <para>为单次构建创建规划器（<c>erofs_packedfile_init()</c> 加上 <c>erofs_importer_init()</c> 与
    /// <c>mkfs/main.c</c> 的去重初始化）。</para></summary>
    /// <param name="packed">Staged packed data this planner fills. <para>本规划器填充的暂存 packed 数据。</para></param>
    /// <param name="fragmentDedupe">Whether <c>-E fragments</c> asked for encoded extent reuse
    /// (<c>z_erofs_dedupe_ext_init()</c> runs for fragment builds).
    /// <para><c>-E fragments</c> 是否要求编码 extent 复用（fragment 构建会运行
    /// <c>z_erofs_dedupe_ext_init()</c>）。</para></param>
    internal ErofsFragmentPlanner(ErofsPackedInode packed, bool fragmentDedupe)
    {
        ArgumentNullException.ThrowIfNull(packed);
        _packed = packed;
        if (fragmentDedupe)
        {
            _dedupeExt = new ErofsDedupeExtTable();
        }
    }

    /// <summary>Staged packed data this planner fills (<c>epi-&gt;fd</c>).
    /// <para>本规划器填充的暂存 packed 数据（<c>epi-&gt;fd</c>）。</para></summary>
    internal ErofsPackedInode Packed => _packed;

    /// <summary>The encoded extent table, or <see langword="null"/> without <c>-E fragments</c>
    /// (<c>dupl_ext</c>). <para>编码 extent 表；未启用 <c>-E fragments</c> 时为 <see langword="null"/>
    /// （<c>dupl_ext</c>）。</para></summary>
    internal ErofsDedupeExtTable? DedupeExt => _dedupeExt;

    /// <summary>Computes the tail hash of one file (<c>z_erofs_fragments_tofh()</c>, fragments.c:56).
    /// <para>计算单个文件的尾部哈希（<c>z_erofs_fragments_tofh()</c>，fragments.c:56）。</para></summary>
    /// <param name="size">File length (<c>inode-&gt;i_size</c>). <para>文件长度（<c>inode-&gt;i_size</c>）。</para></param>
    /// <param name="source">File the tail is read from. <para>读取尾部的文件。</para></param>
    /// <param name="fpos">Base offset of the payload (<c>ictx-&gt;fpos</c>).
    /// <para>负载的基准偏移（<c>ictx-&gt;fpos</c>）。</para></param>
    /// <returns>The tail hash, <c>~0U</c> for a file that is too short, or zero when the hash is <c>~0U</c>.
    /// <para>尾部哈希；文件过短时为 <c>~0U</c>，哈希恰为 <c>~0U</c> 时为零。</para></returns>
    internal uint FragmentsTofh(ulong size, IErofsFragmentSource source, long fpos)
    {
        ArgumentNullException.ThrowIfNull(source);
        if (size <= ErofsPackedInode.TailHashLength)
        {
            return uint.MaxValue;
        }

        Span<byte> dataToHash = stackalloc byte[ErofsPackedInode.TailHashLength];
        var read = source.ReadAt(fpos + (long)size - ErofsPackedInode.TailHashLength, dataToHash);
        if (read != ErofsPackedInode.TailHashLength)
        {
            // A short read becomes -EIO, which the caller propagates as a build failure.
            // 读取不足视为 -EIO，由调用方作为构建失败传播。
            throw new InvalidOperationException("The tail hash window could not be read from the source file.");
        }

        var hash = Crc32c.Compute(dataToHash, Crc32c.InitialSeed);
        return hash != uint.MaxValue ? hash : 0;
    }

    /// <summary>Looks for an earlier fragment whose tail matches this file (<c>erofs_fragment_findmatch()</c>,
    /// fragments.c:123), storing the match on the inode state. <para>查找尾部与本文件相同的既有 fragment
    /// （<c>erofs_fragment_findmatch()</c>，fragments.c:123），并把命中写入 inode 状态。</para></summary>
    /// <param name="state">Per-inode compression fields updated with the match.
    /// <para>写入命中结果的逐 inode 压缩字段。</para></param>
    /// <param name="source">File the tail is read from. <para>读取尾部的文件。</para></param>
    /// <param name="fpos">Base offset of the payload (<c>ictx-&gt;fpos</c>).
    /// <para>负载的基准偏移（<c>ictx-&gt;fpos</c>）。</para></param>
    /// <param name="tofh">Tail hash of this file. <para>本文件的尾部哈希。</para></param>
    /// <returns><see cref="ErofsPlannerStatus.Success"/> or a negative status.
    /// <para><see cref="ErofsPlannerStatus.Success"/> 或负状态。</para></returns>
    internal int FindMatch(ErofsCompressInodeState state, IErofsFragmentSource source, long fpos, uint tofh)
    {
        ArgumentNullException.ThrowIfNull(state);
        ArgumentNullException.ThrowIfNull(source);
        if (state.Size <= ErofsPackedInode.TailHashLength)
        {
            return ErofsPlannerStatus.Success;
        }

        if (!_packed.HasFragmentTable)
        {
            return ErofsPlannerStatus.Success;
        }

        var bucket = _packed.Bucket(tofh);
        if (bucket.Items.Count == 0)
        {
            return ErofsPlannerStatus.Success;
        }

        var window = (int)Math.Min(ErofsPackedInode.InMemorySizeMax, (long)state.Size);
        var data = new byte[window];
        var read = source.ReadAt(fpos + (long)state.Size - window, data);
        if (read != window)
        {
            return ErofsPlannerStatus.InputOutput;
        }

        var e1 = window - ErofsPackedInode.TailHashLength;
        long deduped = 0;
        ErofsFragmentItem? matched = null;
        foreach (var candidate in bucket.Items)
        {
            var inmax = candidate.Position != 0
                ? Math.Min(candidate.Length, ErofsPackedInode.InMemorySizeMax)
                : candidate.Length;
            var e2 = (int)(inmax - ErofsPackedInode.TailHashLength);
            if (!data.AsSpan(e1, ErofsPackedInode.TailHashLength)
                    .SequenceEqual(candidate.Data.AsSpan(e2, ErofsPackedInode.TailHashLength)))
            {
                continue;
            }

            var length = 0;
            var common = Math.Min(e1, e2);
            while (length < common && candidate.Data[e2 - length - 1] == data[e1 - length - 1])
            {
                ++length;
            }

            length += ErofsPackedInode.TailHashLength;
            long extentLength = length;
            if (length >= window)
            {
                // The short window matched completely, so the comparison continues into the packed data.
                // 短窗口完全匹配，因此比较继续延伸到 packed 数据中。
                extentLength = LongMatch(state.Size, candidate, window, source, fpos);
            }

            if (extentLength <= deduped)
            {
                continue;
            }

            matched = candidate;
            deduped = extentLength;
            if (deduped == (long)state.Size)
            {
                break;
            }
        }

        if (deduped != 0)
        {
            state.FragmentSize = (ulong)deduped;
            state.Fragment = matched;
        }

        return ErofsPlannerStatus.Success;
    }

    /// <summary>Extends a matched tail backwards through both files (<c>erofs_fragment_longmatch()</c>,
    /// fragments.c:78). <para>在两个文件中反向延伸已匹配的尾部（<c>erofs_fragment_longmatch()</c>，
    /// fragments.c:78）。</para></summary>
    /// <returns>The number of leading bytes of the tail that match. <para>尾部中匹配的前导字节数。</para></returns>
    private int LongMatch(ulong size, ErofsFragmentItem candidate, long matched, IErofsFragmentSource source,
        long fpos)
    {
        var total = Math.Min(candidate.Length, (long)size);
        var inMemory = candidate.Position == 0;
        var position = inMemory ? candidate.Length - matched : candidate.Position - matched;
        var fileBuffer = new byte[16384];
        var packedBuffer = new byte[16384];
        while (matched < total)
        {
            if (!inMemory && position <= total - matched)
            {
                // An in-memory item must never reach past its own bytes.
                // 仅存在于内存的条目绝不会越过自己的字节范围。
                return (int)matched;
            }

            var size2 = (int)Math.Min(total - matched, 16384);
            if (source.ReadAt(fpos + (long)size - matched - size2, fileBuffer.AsSpan(0, size2)) != size2)
            {
                break;
            }

            if (!inMemory)
            {
                if (_packed.Staging.ReadAt(position - size2, packedBuffer.AsSpan(0, size2)) != size2)
                {
                    break;
                }

                if (!fileBuffer.AsSpan(0, size2).SequenceEqual(packedBuffer.AsSpan(0, size2)))
                {
                    break;
                }
            }
            else if (!fileBuffer.AsSpan(0, size2)
                         .SequenceEqual(candidate.Data.AsSpan((int)(position - size2), size2)))
            {
                break;
            }

            position -= size2;
            matched += size2;
        }

        return (int)matched;
    }

    /// <summary>Records one fragment (<c>erofs_fragment_pack()</c>, fragments.c:197).
    /// <para>登记一段 fragment（<c>erofs_fragment_pack()</c>，fragments.c:197）。</para></summary>
    /// <param name="state">Per-inode compression fields receiving the item.
    /// <para>接收该条目的逐 inode 压缩字段。</para></param>
    /// <param name="data">Fragment bytes, or the bytes ending at the fragment end (<c>pos</c> is <c>-1</c> for an
    /// in-memory item). <para>fragment 字节，或结束于 fragment 末端的一段字节（内存条目时 <c>pos</c> 为
    /// <c>-1</c>）。</para></param>
    /// <param name="position">End of the fragment inside the staged packed data, or <c>-1</c> for an in-memory
    /// item. <para>fragment 在暂存 packed 数据中的末端；内存条目为 <c>-1</c>。</para></param>
    /// <param name="length">Fragment length. <para>fragment 长度。</para></param>
    /// <param name="tofh">Tail hash selecting the bucket. <para>选择桶的尾部哈希。</para></param>
    /// <param name="tail">Whether <paramref name="data"/> already holds only the tail bytes.
    /// <para><paramref name="data"/> 是否已只包含尾部字节。</para></param>
    /// <returns><see cref="ErofsPlannerStatus.Success"/> or a negative status.
    /// <para><see cref="ErofsPlannerStatus.Success"/> 或负状态。</para></returns>
    internal int Pack(ErofsCompressInodeState state, ReadOnlySpan<byte> data, long position, long length,
        uint tofh, bool tail)
    {
        ArgumentNullException.ThrowIfNull(state);
        var inMemory = position < 0;
        var item = new ErofsFragmentItem { Length = length };
        var kept = length;
        if (!inMemory)
        {
            position += length;
            if (length > ErofsPackedInode.InMemorySizeMax)
            {
                if (!tail)
                {
                    data = data[(int)(length - ErofsPackedInode.InMemorySizeMax)..];
                }

                kept = ErofsPackedInode.InMemorySizeMax;
            }
        }

        item.Data = data[..(int)kept].ToArray();
        item.Position = inMemory ? 0 : position;
        if (kept > ErofsPackedInode.TailHashLength)
        {
            _packed.Bucket(tofh).Items.Add(item);
            item.InBucket = true;
        }

        state.Fragment = item;
        state.FragmentSize = (ulong)item.Length;
        return ErofsPlannerStatus.Success;
    }

    /// <summary>Moves a whole file into the packed inode (<c>erofs_pack_file_from_fd()</c>, fragments.c:237).
    /// <para>把整个文件搬进 packed inode（<c>erofs_pack_file_from_fd()</c>，fragments.c:237）。</para></summary>
    /// <param name="state">Per-inode compression fields receiving the item.
    /// <para>接收该条目的逐 inode 压缩字段。</para></param>
    /// <param name="source">File to copy. <para>待拷贝的文件。</para></param>
    /// <param name="fpos">Base offset of the payload. <para>负载的基准偏移。</para></param>
    /// <param name="tofh">Tail hash selecting the bucket. <para>选择桶的尾部哈希。</para></param>
    /// <returns><see cref="ErofsPlannerStatus.Success"/> or a negative status.
    /// <para><see cref="ErofsPlannerStatus.Success"/> 或负状态。</para></returns>
    internal int PackFileFromFd(ErofsCompressInodeState state, IErofsFragmentSource source, long fpos, uint tofh)
    {
        ArgumentNullException.ThrowIfNull(state);
        ArgumentNullException.ThrowIfNull(source);
        var size = (long)state.Size;
        if (size == 0)
        {
            return ErofsPlannerStatus.Success;
        }

        // fragments.c:335: the packed offset of a fragment is the current file position, which a build whose
        // long-prefix table was hosted here leaves past the table's padding.
        // fragments.c:335：fragment 的 packed 偏移是当前文件位置；长前缀表承载在此的构建会把它留在表的补齐字节之后。
        var offset = _packed.Staging.Position;
        var buffer = new byte[1 << 16];
        var copied = 0L;
        while (copied < size)
        {
            var chunk = (int)Math.Min(size - copied, buffer.Length);
            if (source.ReadAt(fpos + copied, buffer.AsSpan(0, chunk)) != chunk)
            {
                return ErofsPlannerStatus.InputOutput;
            }

            var status = _packed.Staging.Append(buffer.AsSpan(0, chunk));
            if (ErofsPlannerStatus.Failed(status))
            {
                return status;
            }

            copied += chunk;
        }

        var tailLength = (int)Math.Min(size, ErofsPackedInode.InMemorySizeMax);
        var tail = new byte[tailLength];
        if (source.ReadAt(fpos + size - tailLength, tail) != tailLength)
        {
            return ErofsPlannerStatus.InputOutput;
        }

        return Pack(state, tail, offset, size, tofh, true);
    }

    /// <summary>Commits a fragment and fixes its packed offset (<c>erofs_fragment_commit()</c>, fragments.c:312).
    /// <para>提交一段 fragment 并确定其 packed 偏移（<c>erofs_fragment_commit()</c>，fragments.c:312）。</para></summary>
    /// <param name="state">Per-inode compression fields of the fragment owner.
    /// <para>fragment 所有者的逐 inode 压缩字段。</para></param>
    /// <param name="tofh">Tail hash of the owning file. <para>所属文件的尾部哈希。</para></param>
    /// <returns><see cref="ErofsPlannerStatus.Success"/> or a negative status.
    /// <para><see cref="ErofsPlannerStatus.Success"/> 或负状态。</para></returns>
    internal int Commit(ErofsCompressInodeState state, uint tofh)
    {
        ArgumentNullException.ThrowIfNull(state);
        var length = (long)state.FragmentSize;
        if (length == 0)
        {
            return ErofsPlannerStatus.Success;
        }

        var item = state.Fragment
            ?? throw new InvalidOperationException("A committed fragment needs the item that was packed for it.");
        if (item.Position != 0)
        {
            state.FragmentOff = (ulong)(item.Position - length);
            if (!item.InBucket)
            {
                item.Data = [];
            }

            return ErofsPlannerStatus.Success;
        }

        var offset = _packed.Staging.Position;
        var status = _packed.Staging.Append(item.Data.AsSpan(0, (int)Math.Min(item.Length, item.Data.Length)));
        if (ErofsPlannerStatus.Failed(status))
        {
            return status;
        }

        offset += length;
        if (item.InBucket)
        {
            item.Position = offset;
            state.FragmentOff = (ulong)(offset - length);
            return ErofsPlannerStatus.Success;
        }

        state.FragmentOff = (ulong)(offset - length);
        item.Data = [];
        _ = tofh;
        return ErofsPlannerStatus.Success;
    }
}
/// <summary>
/// One inserted encoded pcluster (<c>struct z_erofs_dedupe_item</c>): the rolling hash, the two prefix hashes the
/// matcher compares, the physical address the frame was written to and the bytes after the window.
/// <para>一条已插入的编码 pcluster（<c>struct z_erofs_dedupe_item</c>）：滚动哈希、匹配器比较的两种前缀哈希、
/// 该帧写入的物理地址，以及窗口之后的字节。</para>
/// </summary>
internal sealed class ErofsDedupeItem
{
    /// <summary>Rolling hash of the first window (<c>hash</c>). <para>首个窗口的滚动哈希（<c>hash</c>）。</para></summary>
    internal long Hash { get; set; }

    /// <summary>SHA-256 of the first window (<c>prefix_sha256</c>).
    /// <para>首个窗口的 SHA-256（<c>prefix_sha256</c>）。</para></summary>
    internal byte[] PrefixSha256 { get; set; } = new byte[32];

    /// <summary>xxHash64 of the first window (<c>prefix_xxh64</c>).
    /// <para>首个窗口的 xxHash64（<c>prefix_xxh64</c>）。</para></summary>
    internal ulong PrefixXxh64 { get; set; }

    /// <summary>Physical address of the frame (<c>pstart</c>). <para>该帧的物理地址（<c>pstart</c>）。</para></summary>
    internal long Pstart { get; set; }

    /// <summary>Physical length of the frame (<c>plen</c>). <para>该帧的物理长度（<c>plen</c>）。</para></summary>
    internal int Plen { get; set; }

    /// <summary>Decoded length the frame covered (<c>original_length</c>).
    /// <para>该帧覆盖的解码长度（<c>original_length</c>）。</para></summary>
    internal int OriginalLength { get; set; }

    /// <summary>Whether the frame refers to part of an earlier pcluster (<c>partial</c>).
    /// <para>该帧是否引用较早 pcluster 的一部分（<c>partial</c>）。</para></summary>
    internal bool Partial { get; set; }

    /// <summary>Whether the frame stores its payload verbatim (<c>raw</c>).
    /// <para>该帧是否原样存放负载（<c>raw</c>）。</para></summary>
    internal bool Raw { get; set; }

    /// <summary>Bytes after the first window (<c>extra_data[]</c>).
    /// <para>首个窗口之后的字节（<c>extra_data[]</c>）。</para></summary>
    internal byte[] ExtraData { get; set; } = [];

    /// <summary>Next item inserted by the same file (<c>chain</c>). <para>同一文件插入的下一条（<c>chain</c>）。</para></summary>
    internal ErofsDedupeItem? Chain { get; set; }
}

/// <summary>
/// The encoded-pcluster dedupe table: a rolling-hash index of earlier frames plus the list of items the current file
/// inserted, which are either kept or dropped at commit time.
/// <para>编码 pcluster 去重表：既有帧的滚动哈希索引，加上当前文件插入的条目表，这些条目在提交时保留或丢弃。</para>
/// </summary>
/// <remarks>
/// <para>The window is one filesystem block, so a candidate is only compared when the same 4 KiB occurs at a byte
/// offset; the prefix xxHash64 skips most candidates, the SHA-256 confirms the window and the retained bytes after
/// it extend the match. Only the length of the common prefix is derived, which is what the planner uses.</para>
/// <para>窗口为一个文件系统块，因此只有相同的 4 KiB 出现在某个字节偏移时才比较候选；前缀 xxHash64 跳过大多数候选，
/// SHA-256 确认窗口，窗口之后保留的字节进一步延伸匹配。推导出的只是公共前缀长度，这正是规划器使用的语义。</para>
/// </remarks>
internal sealed class ErofsDedupeTable
{
    private const long PrimeNumber = 4294967295L;
    private const int Radix = 256;
    private const int TreeSize = 65536;

    private readonly List<ErofsDedupeItem>[] _tree = new List<ErofsDedupeItem>[TreeSize];
    private readonly byte[] _shaBuffer = new byte[32];
    private ErofsDedupeItem? _subtree;
    private int _windowSize;
    private long _rollingHashRemove;

    /// <summary>Creates the empty table (<c>z_erofs_dedupe_init()</c> initialises the buckets).
    /// <para>创建空表（<c>z_erofs_dedupe_init()</c> 初始化各桶）。</para></summary>
    internal ErofsDedupeTable()
    {
        for (var index = 0; index < TreeSize; index++)
        {
            _tree[index] = [];
        }
    }

    /// <summary>Window length in bytes (<c>window_size</c>), zero while deduplication is off.
    /// <para>窗口字节长度（<c>window_size</c>），去重关闭时为零。</para></summary>
    internal int WindowSize => _windowSize;

    /// <summary>Initialises the rolling hash for one window length (<c>z_erofs_dedupe_init()</c>, dedupe.c:208).
    /// <para>为给定窗口长度初始化滚动哈希（<c>z_erofs_dedupe_init()</c>，dedupe.c:208）。</para></summary>
    /// <param name="windowSize">Window length in bytes, which is the filesystem block size.
    /// <para>窗口字节长度，即文件系统块大小。</para></param>
    internal void Init(int windowSize)
    {
        _windowSize = windowSize;
        _rollingHashRemove = CalcRemove(windowSize);
    }

    /// <summary>Looks for an earlier frame that covers the bytes at or before the current position
    /// (<c>z_erofs_dedupe_match()</c>, dedupe.c:83). <para>在前面查找覆盖当前位置之前字节的帧
    /// （<c>z_erofs_dedupe_match()</c>，dedupe.c:83）。</para></summary>
    /// <param name="queue">Read queue the file was loaded into. <para>文件读入的读队列。</para></param>
    /// <param name="start">First position the scan may look at (<c>ctx-&gt;start</c>).
    /// <para>扫描可查看的首个位置（<c>ctx-&gt;start</c>）。</para></param>
    /// <param name="end">End of the loaded bytes (<c>ctx-&gt;end</c>).
    /// <para>已加载字节的末端（<c>ctx-&gt;end</c>）。</para></param>
    /// <param name="current">Position of the pending extent start, updated on a match (<c>ctx-&gt;cur</c>).
    /// <para>待定 extent 起点的位置，命中时更新（<c>ctx-&gt;cur</c>）。</para></param>
    /// <param name="result">Matched extent description (<c>ctx-&gt;e</c>).
    /// <para>命中的 extent 描述（<c>ctx-&gt;e</c>）。</para></param>
    /// <returns><see langword="true"/> when a frame was reused. <para>复用了既有帧时为 <see langword="true"/>。</para></returns>
    internal bool Match(byte[] queue, int start, int end, ref int current, ErofsInMemExtent result)
    {
        ArgumentNullException.ThrowIfNull(queue);
        ArgumentNullException.ThrowIfNull(result);
        if (_windowSize == 0)
        {
            return false;
        }

        var position = current > end - _windowSize ? end - _windowSize : current;
        var hash = 0L;
        var initial = true;
        for (; position >= start; --position)
        {
            if (initial)
            {
                hash = RollingHashInit(queue, position, _windowSize, true);
                initial = false;
            }
            else
            {
                hash = RollingHashAdvance(hash, _rollingHashRemove, queue[position + _windowSize], queue[position]);
            }

            var bucket = _tree[(int)(hash & (TreeSize - 1))];
            ErofsDedupeItem? hit = null;
            var prefixXxh64 = 0UL;
            var haveXxh64 = false;
            foreach (var candidate in bucket)
            {
                if (candidate.Hash != hash)
                {
                    continue;
                }

                if (!haveXxh64)
                {
                    prefixXxh64 = ErofsXxh64.Compute(queue.AsSpan(position, _windowSize));
                    haveXxh64 = true;
                }

                if (candidate.PrefixXxh64 == prefixXxh64)
                {
                    hit = candidate;
                    break;
                }
            }

            if (hit is null)
            {
                continue;
            }

            Sha256.ComputeHash(queue.AsSpan(position, _windowSize), _shaBuffer);
            if (!_shaBuffer.AsSpan().SequenceEqual(hit.PrefixSha256))
            {
                continue;
            }

            var extra = Math.Min(end - position - _windowSize, hit.OriginalLength - _windowSize);
            extra = queue.AsSpan(position + _windowSize, extra).CommonPrefixLength(hit.ExtraData);
            if (_windowSize + extra <= current - position)
            {
                continue;
            }

            current = position;
            result.Length = _windowSize + extra;
            result.Partial = hit.Partial || _windowSize + extra < hit.OriginalLength;
            result.Raw = hit.Raw;
            result.Inlined = false;
            result.Pstart = (ulong)hit.Pstart;
            result.Plen = hit.Plen;
            return true;
        }

        return false;
    }

    /// <summary>Records one accepted frame for later files (<c>z_erofs_dedupe_insert()</c>, dedupe.c:152).
    /// <para>为后续文件登记一个已接受的帧（<c>z_erofs_dedupe_insert()</c>，dedupe.c:152）。</para></summary>
    /// <param name="extent">Extent that was just written. <para>刚写出的 extent。</para></param>
    /// <param name="originalData">Decoded bytes the extent covers. <para>该 extent 覆盖的解码字节。</para></param>
    /// <returns><see cref="ErofsPlannerStatus.Success"/> or a negative status.
    /// <para><see cref="ErofsPlannerStatus.Success"/> 或负状态。</para></returns>
    internal int Insert(ErofsInMemExtent extent, ReadOnlySpan<byte> originalData)
    {
        ArgumentNullException.ThrowIfNull(extent);
        if (_windowSize == 0 || extent.Length < _windowSize)
        {
            return ErofsPlannerStatus.Success;
        }

        var item = new ErofsDedupeItem
        {
            PrefixXxh64 = ErofsXxh64.Compute(originalData[.._windowSize]),
            Hash = RollingHashInit(originalData, 0, _windowSize, true),
        };
        var bucket = _tree[(int)(item.Hash & (TreeSize - 1))];
        foreach (var candidate in bucket)
        {
            if (candidate.PrefixXxh64 == item.PrefixXxh64)
            {
                // A candidate whose window hashes the same is skipped, because it would never be useful.
                // 窗口哈希相同的候选被跳过，因为它永远不会有额外收益。
                return ErofsPlannerStatus.Success;
            }
        }

        item.OriginalLength = extent.Length;
        Sha256.ComputeHash(originalData[.._windowSize], item.PrefixSha256);
        item.ExtraData = originalData[_windowSize..extent.Length].ToArray();
        item.Pstart = (long)extent.Pstart;
        item.Plen = extent.Plen;
        item.Partial = extent.Partial;
        item.Raw = extent.Raw;
        item.Chain = _subtree;
        _subtree = item;
        bucket.Add(item);
        return ErofsPlannerStatus.Success;
    }

    /// <summary>Keeps or drops the frames one file inserted (<c>z_erofs_dedupe_commit()</c>, dedupe.c:192).
    /// <para>保留或丢弃单个文件插入的帧（<c>z_erofs_dedupe_commit()</c>，dedupe.c:192）。</para></summary>
    /// <param name="drop">Whether the file fell back, so its frames are not in the image.
    /// <para>文件是否回退，因而其帧并不在镜像中。</para></param>
    internal void Commit(bool drop)
    {
        if (_subtree is null)
        {
            return;
        }

        if (drop)
        {
            for (var item = _subtree; item is not null; item = item.Chain)
            {
                _tree[(int)(item.Hash & (TreeSize - 1))].Remove(item);
            }
        }

        _subtree = null;
    }

    /// <summary>Releases the table (<c>z_erofs_dedupe_exit()</c>, dedupe.c:221).
    /// <para>释放整张表（<c>z_erofs_dedupe_exit()</c>，dedupe.c:221）。</para></summary>
    internal void Exit()
    {
        Commit(true);
        foreach (var bucket in _tree)
        {
            bucket.Clear();
        }
    }

    private static long RollingHashInit(ReadOnlySpan<byte> input, int offset, int length, bool backwards)
    {
        var hash = 0L;
        if (!backwards)
        {
            for (var index = 0; index < length; index++)
            {
                hash = (Radix * hash + input[offset + index]) % PrimeNumber;
            }

            return hash;
        }

        while (length != 0)
        {
            hash = (Radix * hash + input[offset + --length]) % PrimeNumber;
        }

        return hash;
    }

    private static long RollingHashAdvance(long oldHash, long remove, byte toRemove, byte toAdd)
    {
        var removed = toRemove * remove % PrimeNumber;
        var hash = Radix * (oldHash - removed) % PrimeNumber;
        hash = (hash + toAdd) % PrimeNumber;
        if (hash < 0)
        {
            hash += PrimeNumber;
        }

        return hash;
    }

    private static long CalcRemove(int windowSize)
    {
        var remove = 1L;
        for (var index = 0; index < windowSize - 1; index++)
        {
            remove = remove * Radix % PrimeNumber;
        }

        return remove;
    }
}

/// <summary>
/// One inserted encoded extent (<c>struct z_erofs_dedupe_ext_item</c>): the xxHash64 of the encoded bytes, the extent
/// description and the bytes themselves, which are kept here instead of being read back from the device.
/// <para>一条已插入的编码 extent（<c>struct z_erofs_dedupe_ext_item</c>）：编码字节的 xxHash64、extent 描述以及字节
/// 本身——字节保留在内存中而不是从设备读回。</para>
/// </summary>
internal sealed class ErofsDedupeExtItem
{
    /// <summary>xxHash64 of the encoded bytes (<c>xxh64</c>). <para>编码字节的 xxHash64（<c>xxh64</c>）。</para></summary>
    internal ulong Xxh64 { get; set; }

    /// <summary>Description of the extent that was written (<c>e</c>).
    /// <para>已写出的 extent 描述（<c>e</c>）。</para></summary>
    internal ErofsInMemExtent Extent { get; set; } = new();

    /// <summary>Encoded bytes at the extent's physical address, as a match compares them.
    /// <para>该 extent 物理地址处的编码字节，即匹配所比较的字节。</para></summary>
    internal byte[] Encoded { get; set; } = [];

    /// <summary>Next inserted item, for revoking the current file's insertions (<c>revoke</c>).
    /// <para>下一条已插入条目，用于撤销当前文件的插入（<c>revoke</c>）。</para></summary>
    internal ErofsDedupeExtItem? Revoke { get; set; }
}

/// <summary>
/// The encoded-extent dedupe table: the frames earlier files already wrote, so a fragment build can point a new extent
/// at an identical frame.
/// <para>编码 extent 去重表：较早文件已写出的帧，使 fragment 构建能把新 extent 指向完全相同的帧。</para>
/// </summary>
internal sealed class ErofsDedupeExtTable
{
    private const int TableSize = 65536;

    private readonly List<ErofsDedupeExtItem>[] _table = new List<ErofsDedupeExtItem>[TableSize];
    private ErofsDedupeExtItem? _revokeList;

    /// <summary>Creates the empty table (<c>z_erofs_dedupe_ext_init()</c>).
    /// <para>创建空表（<c>z_erofs_dedupe_ext_init()</c>）。</para></summary>
    internal ErofsDedupeExtTable()
    {
        for (var index = 0; index < TableSize; index++)
        {
            _table[index] = [];
        }
    }

    /// <summary>Records one written frame (<c>z_erofs_dedupe_ext_insert()</c>, dedupe_ext.c:16).
    /// <para>登记一个已写出的帧（<c>z_erofs_dedupe_ext_insert()</c>，dedupe_ext.c:16）。</para></summary>
    /// <param name="extent">Extent that was written. <para>已写出的 extent。</para></param>
    /// <param name="encoded">Bytes at its physical address. <para>其物理地址处的字节。</para></param>
    /// <param name="hash">xxHash64 of those bytes. <para>这些字节的 xxHash64。</para></param>
    /// <returns><see cref="ErofsPlannerStatus.Success"/> or a negative status.
    /// <para><see cref="ErofsPlannerStatus.Success"/> 或负状态。</para></returns>
    internal int Insert(ErofsInMemExtent extent, ReadOnlySpan<byte> encoded, ulong hash)
    {
        ArgumentNullException.ThrowIfNull(extent);
        var item = new ErofsDedupeExtItem
        {
            Xxh64 = hash,
            Encoded = encoded.ToArray(),
            Extent = new ErofsInMemExtent
            {
                Length = extent.Length,
                Plen = extent.Plen,
                Raw = extent.Raw,
                Partial = extent.Partial,
                Inlined = extent.Inlined,
                Pstart = extent.Pstart,
            },
        };
        _table[(int)(hash & (TableSize - 1))].Add(item);
        item.Revoke = _revokeList;
        _revokeList = item;
        return ErofsPlannerStatus.Success;
    }

    /// <summary>Looks for an earlier frame with the same bytes (<c>z_erofs_dedupe_ext_match()</c>,
    /// dedupe_ext.c:35). <para>查找字节相同的既有帧（<c>z_erofs_dedupe_ext_match()</c>，dedupe_ext.c:35）。</para></summary>
    /// <param name="encoded">Bytes about to be written. <para>即将写出的字节。</para></param>
    /// <param name="raw">Whether those bytes are a verbatim pcluster (<c>e-&gt;raw</c>).
    /// <para>这些字节是否为原样 pcluster（<c>e-&gt;raw</c>）。</para></param>
    /// <param name="hash">xxHash64 of those bytes, always written. <para>这些字节的 xxHash64，总会写入。</para></param>
    /// <returns>The physical address of the matching frame, or zero. <para>匹配帧的物理地址；无匹配时为零。</para></returns>
    internal ulong Match(ReadOnlySpan<byte> encoded, bool raw, out ulong hash)
    {
        hash = ErofsXxh64.Compute(encoded);
        foreach (var item in _table[(int)(hash & (TableSize - 1))])
        {
            if (item.Xxh64 != hash || item.Extent.Plen != encoded.Length || item.Extent.Raw != raw)
            {
                continue;
            }

            if (item.Encoded.AsSpan().SequenceEqual(encoded))
            {
                return (ulong)item.Extent.Pstart;
            }
        }

        return 0;
    }

    /// <summary>Keeps or drops the frames one file inserted (<c>z_erofs_dedupe_ext_commit()</c>, dedupe_ext.c:66).
    /// <para>保留或丢弃单个文件插入的帧（<c>z_erofs_dedupe_ext_commit()</c>，dedupe_ext.c:66）。</para></summary>
    /// <param name="drop">Whether the file fell back, so its frames are not in the image.
    /// <para>文件是否回退，因而其帧并不在镜像中。</para></param>
    internal void Commit(bool drop)
    {
        if (drop)
        {
            for (var item = _revokeList; item is not null; item = item.Revoke)
            {
                _table[(int)(item.Xxh64 & (TableSize - 1))].Remove(item);
            }
        }

        _revokeList = null;
    }

    /// <summary>Releases the table (<c>z_erofs_dedupe_ext_exit()</c>, dedupe_ext.c:89).
    /// <para>释放整张表（<c>z_erofs_dedupe_ext_exit()</c>，dedupe_ext.c:89）。</para></summary>
    internal void Exit()
    {
        Commit(true);
        foreach (var bucket in _table)
        {
            bucket.Clear();
        }
    }
}

/// <summary>
/// The xxHash64 the dedupe tables use, matching the <c>xxh64(input, length, 0)</c> calls of <c>lib/dedupe.c</c>
/// and <c>lib/dedupe_ext.c</c>. It is a dedupe filter only: a collision costs one extra SHA-256 or byte comparison
/// and never changes the chosen layout, so no test vector is pinned here. <c>lib/liberofs_xxhash.h:21</c>.
/// <para>去重表使用的 xxHash64，与 <c>lib/dedupe.c</c> 和 <c>lib/dedupe_ext.c</c> 中的
/// <c>xxh64(input, length, 0)</c> 调用一致。它只作去重过滤器：碰撞只多花一次 SHA-256 或字节比较，绝不改变所选
/// 布局，因此此处不钉测试向量。<c>lib/liberofs_xxhash.h:21</c>。</para>
/// </summary>
internal static class ErofsXxh64
{
    private const ulong Prime1 = 11400714785074694791UL;
    private const ulong Prime2 = 14029467366897019727UL;
    private const ulong Prime3 = 1609587929392839161UL;
    private const ulong Prime4 = 9650029242287828579UL;
    private const ulong Prime5 = 2870177450012600261UL;

    /// <summary>Computes the 64-bit xxHash of the data. <para>计算数据的 64 位 xxHash。</para></summary>
    /// <param name="input">Bytes to hash. <para>参与哈希的字节。</para></param>
    /// <returns>The 64-bit hash. <para>64 位哈希值。</para></returns>
    internal static ulong Compute(ReadOnlySpan<byte> input) => Compute(input, 0);

    private static ulong Compute(ReadOnlySpan<byte> input, ulong seed)
    {
        var length = input.Length;
        var offset = 0;
        ulong hash;
        if (length >= 32)
        {
            var v1 = seed + Prime1 + Prime2;
            var v2 = seed + Prime2;
            var v3 = seed;
            var v4 = seed - Prime1;
            var limit = length - 32;
            do
            {
                v1 = Round(v1, BinaryPrimitives.ReadUInt64LittleEndian(input[offset..]));
                offset += 8;
                v2 = Round(v2, BinaryPrimitives.ReadUInt64LittleEndian(input[offset..]));
                offset += 8;
                v3 = Round(v3, BinaryPrimitives.ReadUInt64LittleEndian(input[offset..]));
                offset += 8;
                v4 = Round(v4, BinaryPrimitives.ReadUInt64LittleEndian(input[offset..]));
                offset += 8;
            }
            while (offset <= limit);
            hash = BitOperations.RotateLeft(v1, 1) + BitOperations.RotateLeft(v2, 7)
                + BitOperations.RotateLeft(v3, 12) + BitOperations.RotateLeft(v4, 18);
            hash = MergeRound(hash, v1);
            hash = MergeRound(hash, v2);
            hash = MergeRound(hash, v3);
            hash = MergeRound(hash, v4);
        }
        else
        {
            hash = seed + Prime5;
        }

        hash += (ulong)length;
        while (offset + 8 <= length)
        {
            hash ^= Round(0, BinaryPrimitives.ReadUInt64LittleEndian(input[offset..]));
            hash = BitOperations.RotateLeft(hash, 27) * Prime1 + Prime4;
            offset += 8;
        }

        if (offset + 4 <= length)
        {
            hash ^= BinaryPrimitives.ReadUInt32LittleEndian(input[offset..]) * Prime1;
            hash = BitOperations.RotateLeft(hash, 23) * Prime2 + Prime3;
            offset += 4;
        }

        while (offset < length)
        {
            hash ^= input[offset] * Prime5;
            hash = BitOperations.RotateLeft(hash, 11) * Prime1;
            offset++;
        }

        hash ^= hash >> 33;
        hash *= Prime2;
        hash ^= hash >> 29;
        hash *= Prime3;
        hash ^= hash >> 32;
        return hash;
    }

    private static ulong Round(ulong accumulator, ulong input)
        => BitOperations.RotateLeft(accumulator + (input * Prime2), 31) * Prime1;

    private static ulong MergeRound(ulong accumulator, ulong value)
        => (accumulator ^ Round(0, value)) * Prime1 + Prime4;
}