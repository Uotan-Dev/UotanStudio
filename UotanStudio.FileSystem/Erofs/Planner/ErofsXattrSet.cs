using System.Buffers.Binary;
using System.Text;

namespace UotanStudio.FileSystem.Erofs.Planner;

internal sealed class ErofsXattrItem
{
    /// <summary>Creates an item over an immutable key/value buffer.
    /// <para>在不可变的键值缓冲区之上创建条目。</para>
    /// </summary>
    /// <param name="keyValue">Key bytes, one NUL byte and the value bytes.
    /// <para>键字节、一个 NUL 字节与值字节。</para></param>
    /// <param name="keyLength">Key length without its NUL terminator (<c>len[0]</c>).
    /// <para>不含 NUL 终止符的键长度（<c>len[0]</c>）。</para></param>
    /// <param name="valueLength">Value length (<c>len[1]</c>). <para>值长度（<c>len[1]</c>）。</para></param>
    /// <param name="keyHash">BKDR hash of the key bytes. <para>键字节的 BKDR 哈希。</para></param>
    /// <param name="valueHash">BKDR hash of the value bytes. <para>值字节的 BKDR 哈希。</para></param>
    internal ErofsXattrItem(byte[] keyValue, uint keyLength, uint valueLength, uint keyHash, uint valueHash)
    {
        KeyValue = keyValue;
        KeyLength = keyLength;
        ValueLength = valueLength;
        KeyHash = keyHash;
        ValueHash = valueHash;
        Count = 1;
    }

    internal byte[] KeyValue { get; }

    internal uint KeyLength { get; }

    internal uint ValueLength { get; }

    internal uint KeyHash { get; }

    internal uint ValueHash { get; }

    internal uint Count { get; set; }

    internal int SharedXattrId { get; set; } = -1;

    internal uint Prefix { get; set; }

    internal uint BaseIndex { get; set; }

    internal uint PrefixLength { get; set; }

    internal uint KeyValueSize => KeyLength + 1 + ValueLength;

    internal ReadOnlySpan<byte> Key => KeyValue.AsSpan(0, (int)KeyLength);

    internal ReadOnlySpan<byte> StoredName
        => KeyValue.AsSpan((int)PrefixLength, (int)(KeyLength - PrefixLength));

    internal ReadOnlySpan<byte> Value => KeyValue.AsSpan((int)KeyLength + 1, (int)ValueLength);
}

internal sealed class ErofsXattrPrefix
{
    /// <summary>Creates a registered prefix.
    /// <para>创建一条已登记的前缀。</para>
    /// </summary>
    /// <param name="textBytes">Whole prefix text in its on-disk encoding.
    /// <para>按盘上编码的完整前缀文本。</para></param>
    /// <param name="index">On-disk name index, <c>0x80 | table position</c>.
    /// <para>盘上名称索引，即 <c>0x80 | 表内位置</c>。</para></param>
    /// <param name="baseIndex">Built-in prefix index the text starts with, or zero.
    /// <para>文本开头命中的内置前缀索引，未命中为零。</para></param>
    /// <param name="baseLength">Bytes of the built-in prefix, zero when none matched.
    /// <para>内置前缀的字节数，未命中时为零。</para></param>
    internal ErofsXattrPrefix(byte[] textBytes, uint index, uint baseIndex, uint baseLength)
    {
        TextBytes = textBytes;
        Index = index;
        BaseIndex = baseIndex;
        BaseLength = baseLength;
    }

    internal byte[] TextBytes { get; }

    internal uint Index { get; }

    internal uint BaseIndex { get; }

    internal uint BaseLength { get; }

    internal ReadOnlySpan<byte> Infix => TextBytes.AsSpan((int)BaseLength);
}

internal sealed class ErofsXattrManager
{
    internal const int BucketCount = 1 << 14;

    private const uint HashSeed = 131313;

    internal const uint LongPrefixFlag = 0x80;

    internal const int MaxPrefixCount = 0x80;

    private static readonly byte[][] DefaultPrefixes =
    [
        [],
        "user."u8.ToArray(),
        "system.posix_acl_access"u8.ToArray(),
        "system.posix_acl_default"u8.ToArray(),
        "trusted."u8.ToArray(),
        [],
        "security."u8.ToArray(),
    ];

    private readonly List<ErofsXattrItem>?[] _buckets = new List<ErofsXattrItem>?[BucketCount];

    private readonly List<ErofsXattrPrefix> _namePrefixes = [];

    internal IReadOnlyList<ErofsXattrPrefix> NamePrefixes => _namePrefixes;

    /// <summary>Length in bytes of one entry of the built-in prefix table, which is what the name filter
    /// hashes past (<c>xattr_types[base_index].prefix_len</c>).
    /// <para>内置前缀表某一项的长度（字节），即名称过滤器所跳过部分
    /// （<c>xattr_types[base_index].prefix_len</c>）。</para>
    /// </summary>
    /// <param name="baseIndex">Built-in prefix index, normally 0 through 6.
    /// <para>内置前缀索引，通常为 0 到 6。</para></param>
    /// <returns>The prefix length, or zero for an index the table does not define.
    /// <para>前缀长度；索引不在表内时为零。</para></returns>
    internal static uint BasePrefixLength(uint baseIndex)
        => baseIndex < (uint)DefaultPrefixes.Length ? (uint)DefaultPrefixes[baseIndex].Length : 0u;

    /// <summary>Finds the built-in prefix a key starts with. The table is scanned from index one upward, so the empty
    /// namespace and the empty lustre slot never match.
    /// <para>查找键开头的内置前缀。表从索引一向上扫描，因此空命名空间与空的 lustre 槽永不命中。</para>
    /// </summary>
    /// <param name="key">Key bytes without the NUL terminator. <para>不含 NUL 终止符的键字节。</para></param>
    /// <param name="index">Matched table index, zero when nothing matched.
    /// <para>命中的表索引；未命中时为零。</para></param>
    /// <param name="length">Matched prefix length, zero when nothing matched.
    /// <para>命中的前缀长度；未命中时为零。</para></param>
    /// <returns><see langword="true"/> when a built-in prefix matched.
    /// <para>命中某个内置前缀时为 <see langword="true"/>。</para></returns>
    internal static bool MatchDefaultPrefix(ReadOnlySpan<byte> key, out uint index, out uint length)
    {
        for (var i = 1; i < DefaultPrefixes.Length; i++)
        {
            var prefix = DefaultPrefixes[i];
            if (prefix.Length != 0 && key.StartsWith(prefix))
            {
                index = (uint)i;
                length = (uint)prefix.Length;
                return true;
            }
        }

        index = 0;
        length = 0;
        return false;
    }

    /// <summary>Computes the BKDR hash used to bucket attributes. Bytes at or above <c>0x80</c> are sign-extended
    /// before they are added.
    /// <para>计算用于分桶的 BKDR 哈希。<c>0x80</c> 及以上的字节在相加前会先做符号扩展。</para>
    /// </summary>
    /// <param name="data">Bytes to hash. <para>待哈希的字节。</para></param>
    /// <returns>The 32-bit hash. <para>32 位哈希值。</para></returns>
    internal static uint BkdrHash(ReadOnlySpan<byte> data)
    {
        var hash = 0u;
        foreach (var value in data)
        {
            hash = unchecked((hash * HashSeed) + (uint)(sbyte)value);
        }

        return hash;
    }

    /// <summary>Orders two attributes: byte-wise comparison of the common prefix of the two key/value buffers,
    /// then a length comparison. Both the shared set and every inode's own list are sorted with this rule.
    /// <para>排序两个属性：先逐字节比较两个键值缓冲区的公共前缀，再比较长度。共享集合与每个 inode 自己的条目表
    /// 都用这条规则排序。</para>
    /// </summary>
    /// <param name="left">Left attribute. <para>左属性。</para></param>
    /// <param name="right">Right attribute. <para>右属性。</para></param>
    /// <returns>A negative value when <paramref name="left"/> sorts first, zero when the buffers are equal and
    /// a positive value otherwise. <para><paramref name="left"/> 排在前面时为负，缓冲区相等为零，否则为正。</para></returns>
    internal static int Compare(ErofsXattrItem left, ErofsXattrItem right)
    {
        ArgumentNullException.ThrowIfNull(left);
        ArgumentNullException.ThrowIfNull(right);
        var common = (int)Math.Min(left.KeyValueSize, right.KeyValueSize);
        var leftBytes = left.KeyValue.AsSpan(0, common);
        var rightBytes = right.KeyValue.AsSpan(0, common);
        for (var i = 0; i < common; i++)
        {
            if (leftBytes[i] != rightBytes[i])
            {
                return leftBytes[i] < rightBytes[i] ? -1 : 1;
            }
        }

        return ErofsPlannerMath.CompareSign(left.KeyValueSize, right.KeyValueSize);
    }

    /// <summary>Registers a long name prefix. The prefix is stored verbatim and its built-in base is derived from the
    /// text, so a caller that already knows the exact prefix does not have to split it.
    /// <para>登记一条长名称前缀。前缀按原样存储，其内置基座由文本推导，因此已确切知道前缀的调用方无需自行拆分。</para>
    /// </summary>
    /// <param name="prefix">Whole prefix text to register. <para>待登记的完整前缀文本。</para></param>
    /// <returns>The zero-based table position on success, or a negative <see cref="ErofsPlannerStatus"/> value:
    /// <c>-EOVERFLOW</c> when the table is full or the text exceeds 255 bytes.
    /// <para>成功时为从零起的表内位置，否则为负的 <see cref="ErofsPlannerStatus"/> 值：表已满或文本超过
    /// 255 字节时为 <c>-EOVERFLOW</c>。</para></returns>
    /// <exception cref="ArgumentNullException">Thrown when <paramref name="prefix"/> is <see langword="null"/>.
    /// <para><paramref name="prefix"/> 为 <see langword="null"/> 时抛出。</para></exception>
    internal int RegisterNamePrefix(string prefix)
    {
        ArgumentNullException.ThrowIfNull(prefix);
        var textBytes = Encoding.UTF8.GetBytes(prefix);
        if (_namePrefixes.Count >= MaxPrefixCount || textBytes.Length > byte.MaxValue)
        {
            return ErofsXattrFormat.StatusOverflow;
        }

        if (!MatchDefaultPrefix(textBytes, out var baseIndex, out var baseLength))
        {
            baseIndex = 0;
            baseLength = 0;
        }

        var index = LongPrefixFlag | (uint)_namePrefixes.Count;
        _namePrefixes.Add(new ErofsXattrPrefix(textBytes, index, baseIndex, baseLength));
        return _namePrefixes.Count - 1;
    }

    /// <summary>Returns the registered attribute for one key/value pair, creating and bucketing it when it is
    /// new and incrementing its reference count when it already exists.
    /// <para>返回某个键值对对应的已登记属性：新键值对创建并放入桶中，已有条目则递增引用计数。</para>
    /// </summary>
    /// <param name="key">Key bytes without the NUL terminator. <para>不含 NUL 终止符的键字节。</para></param>
    /// <param name="value">Value bytes. <para>值字节。</para></param>
    /// <returns>The shared registry object for the pair. <para>该键值对在登记表中的对象。</para></returns>
    /// <exception cref="InvalidOperationException">Thrown when a matched long prefix is longer than the key,
    /// which the format cannot represent. <para>命中的长前缀长于键时抛出，格式无法表示该情形。</para></exception>
    internal ErofsXattrItem GetOrAddItem(ReadOnlySpan<byte> key, ReadOnlySpan<byte> value)
    {
        var keyHash = BkdrHash(key);
        var valueHash = BkdrHash(value);
        var bucket = (keyHash ^ valueHash) & (uint)(BucketCount - 1);
        var items = _buckets[bucket] ??= [];
        foreach (var existing in items)
        {
            if (existing.KeyLength != (uint)key.Length
                || existing.ValueLength != (uint)value.Length
                || existing.KeyHash != keyHash
                || existing.ValueHash != valueHash
                || !existing.Key.SequenceEqual(key)
                || !existing.Value.SequenceEqual(value))
            {
                continue;
            }

            ++existing.Count;
            return existing;
        }

        var keyValue = new byte[key.Length + 1 + value.Length];
        key.CopyTo(keyValue);
        value.CopyTo(keyValue.AsSpan(key.Length + 1));
        var item = new ErofsXattrItem(keyValue, (uint)key.Length, (uint)value.Length, keyHash, valueHash);
        if (!MatchDefaultPrefix(key, out var baseIndex, out var prefixLength))
        {
            baseIndex = 0;
            prefixLength = 0;
        }

        item.BaseIndex = baseIndex;
        item.Prefix = baseIndex;
        item.PrefixLength = prefixLength;
        foreach (var prefix in _namePrefixes)
        {
            if (item.BaseIndex == prefix.BaseIndex && key.StartsWith(prefix.TextBytes))
            {
                item.Prefix = prefix.Index;
                item.PrefixLength = (uint)prefix.TextBytes.Length;
                break;
            }
        }

        if (item.KeyLength < item.PrefixLength)
        {
            throw new InvalidOperationException("A registered xattr long prefix must not exceed the attribute name.");
        }

        items.Add(item);
        return item;
    }

    /// <summary>Splits the registered attributes into the ones that stay shared and the ones only one or two paths
    /// carried: an attribute is shared when its reference count exceeds <paramref name="tolerance"/>, and everything
    /// else leaves the registry.
    /// <para>把已登记属性划分为继续共享者与仅一两个路径携带者：引用计数超过 <paramref name="tolerance"/> 的属性进入
    /// 共享集，其余全部离开登记表。</para>
    /// </summary>
    /// <param name="tolerance">The <c>inlinexattr_tolerance</c> in effect; the default of two means an attribute must
    /// appear on at least three paths to be shared. <para>生效的 <c>inlinexattr_tolerance</c>；默认值二表示属性至少
    /// 出现在三条路径上才会被共享。</para></param>
    /// <returns>The shared attributes in bucket order; the caller sorts them with <see cref="Compare"/>.
    /// <para>按桶顺序排列的共享属性；调用方用 <see cref="Compare"/> 对它们排序。</para></returns>
    internal List<ErofsXattrItem> CleanXattrs(long tolerance)
    {
        var shared = new List<ErofsXattrItem>();
        foreach (var items in _buckets)
        {
            if (items is null)
            {
                continue;
            }

            for (var i = items.Count - 1; i >= 0; i--)
            {
                var item = items[i];
                if ((long)item.Count > tolerance)
                {
                    shared.Add(item);
                    continue;
                }

                items.RemoveAt(i);
            }
        }

        return shared;
    }
}

internal static class ErofsXattrFormat
{
    internal const int IbodyHeaderSize = 12;

    internal const int EntrySize = 4;

    internal const int MaxSharedCount = byte.MaxValue;

    internal const uint FilterSeed = 0x25BBE08F;

    internal const int FilterBits = 32;

    internal const int FilterMask = FilterBits - 1;

    internal const int StatusOverflow = -75;

    /// <summary>Rounds a position up to the next entry boundary (<c>EROFS_XATTR_ALIGN()</c>).
    /// <para>把位置向上取整到下一个条目边界（<c>EROFS_XATTR_ALIGN()</c>）。</para>
    /// </summary>
    /// <param name="position">Byte position to round. <para>待取整的字节位置。</para></param>
    /// <returns>The smallest entry boundary at or after <paramref name="position"/>.
    /// <para>不小于 <paramref name="position"/> 的最小条目边界。</para></returns>
    internal static int Align(int position) => (position + (EntrySize - 1)) & ~(EntrySize - 1);

    /// <summary>Advances a position past one entry: header, stored name and value, rounded up to the next entry
    /// boundary. <para>把位置推进过一条条目：条目头、存储名与值，再向上取整到下一个条目边界。</para>
    /// </summary>
    /// <param name="position">Position the entry starts at. <para>条目起始位置。</para></param>
    /// <param name="item">Entry to advance past. <para>待跨过的条目。</para></param>
    /// <returns>The position right after the entry, entry-aligned.
    /// <para>条目之后（已按条目对齐）的位置。</para></returns>
    internal static int NextAlign(int position, ErofsXattrItem item)
    {
        ArgumentNullException.ThrowIfNull(item);
        var length = EntrySize + (int)item.KeyLength + (int)item.ValueLength - (int)item.PrefixLength;
        return Align(position + length);
    }

    /// <summary>Writes one entry: the four-byte entry header, the name with its prefix removed and the raw value.
    /// Trailing alignment bytes are the caller's zeros.
    /// <para>写出一条条目：四字节条目头、去掉前缀的名称与原始值。末尾的对齐字节由调用方保持为零。</para>
    /// </summary>
    /// <param name="destination">Buffer holding the entry, large enough for header, name, value and padding.
    /// <para>容纳该条目的缓冲区，需足够放下头部、名称、值与填充。</para></param>
    /// <param name="position">Byte position the entry starts at. <para>条目起始的字节位置。</para></param>
    /// <param name="item">Entry to write. <para>待写出的条目。</para></param>
    /// <exception cref="InvalidOperationException">Thrown when the stored name or the value does not fit its
    /// on-disk field. <para>存储名或值放不进其盘上字段时抛出。</para></exception>
    internal static void WriteEntry(Span<byte> destination, int position, ErofsXattrItem item)
    {
        ArgumentNullException.ThrowIfNull(item);
        var storedName = item.StoredName;
        if (storedName.Length > byte.MaxValue)
        {
            throw new InvalidOperationException("An xattr name stored without its prefix must not exceed 255 bytes.");
        }

        if (item.ValueLength > ushort.MaxValue || item.Prefix > byte.MaxValue)
        {
            throw new InvalidOperationException("An xattr value must not exceed 65535 bytes and its name index one byte.");
        }

        destination[position] = (byte)storedName.Length;
        destination[position + 1] = (byte)item.Prefix;
        BinaryPrimitives.WriteUInt16LittleEndian(destination[(position + 2)..], (ushort)item.ValueLength);
        storedName.CopyTo(destination[(position + EntrySize)..]);
        item.Value.CopyTo(destination[(position + EntrySize + storedName.Length)..]);
    }

    /// <summary>Converts an ibody size into the on-disk <c>i_xattr_icount</c>, the inverse of
    /// <c>erofs_xattr_ibody_size()</c>: twelve bytes of header plus four bytes per additional slot.
    /// <para>把 ibody 尺寸换算为盘上 <c>i_xattr_icount</c>，即 <c>erofs_xattr_ibody_size()</c> 的逆运算：
    /// 十二字节头部，其后每个槽位再占四字节。</para>
    /// </summary>
    /// <param name="size">Ibody size in bytes. <para>以字节计的 ibody 尺寸。</para></param>
    /// <returns>The entry count, or zero when there is no body.
    /// <para>条目数；没有内联体时为零。</para></returns>
    internal static ushort IcountForSize(int size)
        => size <= 0 ? (ushort)0 : checked((ushort)((size / EntrySize) - 2));
}