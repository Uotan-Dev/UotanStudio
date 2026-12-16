using UotanStudio.FileSystem.Erofs.Models;
using UotanStudio.FileSystem.Erofs.Models.Inodes;

namespace UotanStudio.FileSystem.Erofs.Planner;

/// <summary>
/// One fragment recorded in the packed inode (<c>struct erofs_fragmentitem</c>): the fragment's full length, the
/// position of its end inside the staged packed data (zero while it only lives in memory) and the retained tail bytes
/// the matcher compares.
/// <para>packed inode 中记录的一段 fragment（<c>struct erofs_fragmentitem</c>）：条目的完整长度、其在暂存 packed
/// 数据中末端的偏移（仅存在于内存时为零），以及匹配器比较的保留尾部字节。</para>
/// </summary>
internal sealed class ErofsFragmentItem
{
    /// <summary>Tail bytes kept for matching (<c>fi-&gt;data</c>), at most
    /// <see cref="ErofsPackedInode.InMemorySizeMax"/> bytes.
    /// <para>用于匹配而保留的尾部字节（<c>fi-&gt;data</c>），至多 <see cref="ErofsPackedInode.InMemorySizeMax"/> 字节。</para></summary>
    internal byte[] Data { get; set; } = [];

    /// <summary>Full length of the fragment (<c>fi-&gt;length</c>).
    /// <para>该 fragment 的完整长度（<c>fi-&gt;length</c>）。</para></summary>
    internal long Length { get; set; }

    /// <summary>End of the fragment inside the staged packed data, or zero while it only lives in memory
    /// (<c>fi-&gt;pos</c>). <para>该 fragment 在暂存 packed 数据中的末端；仅存在于内存时为零（<c>fi-&gt;pos</c>）。</para></summary>
    internal long Position { get; set; }

    /// <summary>Whether the item is linked into a hash bucket (<c>!list_empty(&amp;fi-&gt;list)</c>).
    /// <para>该条目是否已链入哈希桶（<c>!list_empty(&amp;fi-&gt;list)</c>）。</para></summary>
    internal bool InBucket { get; set; }
}

/// <summary>
/// One bucket of the fragment matcher (<c>struct erofs_fragment_bucket</c>): the planner builds single-threaded, so
/// the list is the whole bucket. Entries keep insertion order because the matcher appends at the tail and scans from
/// the head.
/// <para>fragment 匹配器的一个桶（<c>struct erofs_fragment_bucket</c>）：规划器单线程构建，因此该表就是整个桶。
/// 条目保持插入顺序，因为匹配器在表尾追加并从表头扫描。</para>
/// </summary>
internal sealed class ErofsFragmentBucket
{
    /// <summary>Fragments whose tail hash lands in this bucket (<c>bk-&gt;hash</c>).
    /// <para>尾部哈希落在本桶中的 fragment（<c>bk-&gt;hash</c>）。</para></summary>
    internal List<ErofsFragmentItem> Items { get; } = [];
}

/// <summary>
/// The staged packed data: an append-only byte area whose length is the file position every fragment offset is derived
/// from. <para>暂存的 packed 数据：一个只追加的字节区，其长度正是推导每个 fragment 偏移所用的文件位置。</para>
/// </summary>
internal sealed class ErofsPackedStaging
{
    private byte[] _buffer = new byte[8192];

    /// <summary>Length of the staged file, i.e. the end of the last byte ever written
    /// (<c>fstat(epi-&gt;fd).st_size</c>), which is what the packed inode's size becomes.
    /// <para>暂存文件的长度，即最后一个已写出字节的末尾（<c>fstat(epi-&gt;fd).st_size</c>）；packed inode 的尺寸就是它。</para></summary>
    internal long Length { get; private set; }

    /// <summary>Position the next write lands at (<c>lseek(epi-&gt;fd, 0, SEEK_CUR)</c>). It can sit past
    /// <see cref="Length"/> after a seek over the padding of the long-prefix table, which is a hole until bytes are
    /// written there. <para>下一次写入所在的位置（<c>lseek(epi-&gt;fd, 0, SEEK_CUR)</c>）。跳过长前缀表的补齐字节后，
    /// 它可能落在 <see cref="Length"/> 之后；在写进字节之前那里是一个空洞。</para></summary>
    internal long Position { get; private set; }

    /// <summary>Appends bytes at the write position, zero-filling the hole a seek left behind
    /// (<c>write(epi-&gt;fd, ...)</c> after <c>lseek(epi-&gt;fd, 0, SEEK_CUR)</c>).
    /// <para>在写位置追加字节，并把 seek 留下的空洞按零填充（<c>lseek(epi-&gt;fd, 0, SEEK_CUR)</c> 之后的
    /// <c>write(epi-&gt;fd, ...)</c>）。</para></summary>
    /// <param name="data">Bytes to append. <para>待追加的字节。</para></param>
    /// <returns><see cref="ErofsPlannerStatus.Success"/> or <see cref="ErofsPlannerStatus.Overflow"/> when the
    /// area would exceed the managed array limit. <para>成功，或该区将超过托管数组上限时的
    /// <see cref="ErofsPlannerStatus.Overflow"/>。</para></returns>
    internal int Append(ReadOnlySpan<byte> data)
    {
        var start = Position;
        var required = start + data.Length;
        if (required > Array.MaxLength)
        {
            return ErofsPlannerStatus.Overflow;
        }

        if (required > _buffer.Length)
        {
            var capacity = _buffer.Length;
            while (capacity < required)
            {
                capacity = capacity > Array.MaxLength / 2 ? Array.MaxLength : capacity * 2;
            }

            Array.Resize(ref _buffer, (int)capacity);
        }

        if (start > Length)
        {
            // A seek past the end leaves a sparse hole; a tmpfile reads it back as zeros.
            // 越过末尾的 seek 留下稀疏空洞；tmpfile 读回时是零。
            Array.Clear(_buffer, (int)Length, (int)(start - Length));
        }

        data.CopyTo(_buffer.AsSpan((int)start));
        if (required > Length)
        {
            Length = required;
        }

        Position = required;
        return ErofsPlannerStatus.Success;
    }

    /// <summary>Moves the write position without writing (<c>lseek(epi-&gt;fd, position, SEEK_SET)</c>), which never
    /// extends the file: the skipped bytes stay a hole until the next append covers them.
    /// <para>不写入而移动写位置（<c>lseek(epi-&gt;fd, position, SEEK_SET)</c>），它从不扩展文件：被跳过的字节在下一次
    /// 追加覆盖之前一直是空洞。</para></summary>
    /// <param name="position">Absolute position the next write lands at.
    /// <para>下一次写入所在的绝对位置。</para></param>
    internal void Seek(long position) => Position = position < 0 ? 0 : position;

    /// <summary>Reads staged bytes back (<c>pread(epi-&gt;fd, ...)</c>).
    /// <para>读回已暂存的字节（<c>pread(epi-&gt;fd, ...)</c>）。</para></summary>
    /// <param name="position">Absolute position inside the staged area. <para>暂存区内的绝对位置。</para></param>
    /// <param name="destination">Buffer receiving the bytes. <para>接收字节的缓冲区。</para></param>
    /// <returns>The number of bytes copied, or <see cref="ErofsPlannerStatus.Corrupted"/> when the range lies
    /// outside the staged area. <para>复制的字节数；范围超出暂存区时为
    /// <see cref="ErofsPlannerStatus.Corrupted"/>。</para></returns>
    internal int ReadAt(long position, Span<byte> destination)
    {
        if (position < 0 || position + destination.Length > Length)
        {
            return ErofsPlannerStatus.Corrupted;
        }

        _buffer.AsSpan((int)position, destination.Length).CopyTo(destination);
        return destination.Length;
    }

    /// <summary>Returns a copy of every staged byte. <para>返回全部已暂存字节的副本。</para></summary>
    /// <returns>The staged area as a new array. <para>以新数组表示的暂存区。</para></returns>
    internal byte[] Snapshot() => _buffer.AsSpan(0, (int)Length).ToArray();

    /// <summary>Opens the staged area as a fragment source. <para>把暂存区作为 fragment 源打开。</para></summary>
    /// <returns>A source reading the staged bytes. <para>读取暂存字节的源。</para></returns>
    internal IErofsFragmentSource OpenSource() => new ErofsPackedStagingSource(this);

    private sealed class ErofsPackedStagingSource : IErofsFragmentSource
    {
        private readonly ErofsPackedStaging _staging;

        internal ErofsPackedStagingSource(ErofsPackedStaging staging) => _staging = staging;

        public long Length => _staging.Length;

        public int ReadAt(long position, Span<byte> destination) => _staging.ReadAt(position, destination);
    }
}

/// <summary>
/// Random-access read side of the file a fragment is taken from: positioned reads for the hash and match windows plus
/// the whole-file copy the packer performs.
/// <para>fragment 来源文件的随机读取面：用于哈希与匹配窗口的定位读取，以及打包时的整文件拷贝。</para>
/// </summary>
internal interface IErofsFragmentSource
{
    /// <summary>Length of the source (<c>inode-&gt;i_size</c>). <para>源的长度（<c>inode-&gt;i_size</c>）。</para></summary>
    long Length { get; }

    /// <summary>Reads bytes at an absolute position (<c>erofs_io_pread</c>).
    /// <para>读取绝对位置的字节（<c>erofs_io_pread</c>）。</para></summary>
    /// <param name="position">Absolute position inside the source. <para>源内的绝对位置。</para></param>
    /// <param name="destination">Buffer receiving the bytes. <para>接收字节的缓冲区。</para></param>
    /// <returns>The number of bytes copied, or a negative status.
    /// <para>复制的字节数，或负状态。</para></returns>
    int ReadAt(long position, Span<byte> destination);
}

/// <summary>
/// A fragment source over an in-memory byte range, used by the packed inode's own compression and by compressed
/// directories whose payload was generated in memory.
/// <para>基于内存字节区间的 fragment 源，用于 packed inode 自身的压缩，以及负载在内存中生成的压缩目录。</para>
/// </summary>
internal sealed class ErofsMemoryFragmentSource : IErofsFragmentSource
{
    private readonly byte[] _data;
    private readonly int _offset;
    private readonly int _length;

    /// <summary>Creates a source over one byte range. <para>在单个字节区间上创建源。</para></summary>
    /// <param name="data">Array holding the bytes. <para>承载字节的数组。</para></param>
    /// <param name="offset">First byte of the range. <para>区间的首字节。</para></param>
    /// <param name="length">Length of the range. <para>区间的长度。</para></param>
    internal ErofsMemoryFragmentSource(byte[] data, int offset, int length)
    {
        ArgumentNullException.ThrowIfNull(data);
        _data = data;
        _offset = offset;
        _length = length;
    }

    /// <inheritdoc/>
    public long Length => _length;

    /// <inheritdoc/>
    public int ReadAt(long position, Span<byte> destination)
    {
        if (position < 0 || position + destination.Length > _length)
        {
            return ErofsPlannerStatus.Corrupted;
        }

        _data.AsSpan(_offset + (int)position, destination.Length).CopyTo(destination);
        return destination.Length;
    }
}

/// <summary>
/// A fragment source over a seekable stream, used for host files. Each read restores the stream position, so the
/// segment loop keeps reading sequentially from where it was while the fragment matcher reads random windows.
/// <para>基于可定位流的 fragment 源，用于宿主文件。每次读取都恢复流位置，使段循环继续从原处顺序读取，而 fragment
/// 匹配器读取随机窗口。</para>
/// </summary>
internal sealed class ErofsStreamFragmentSource : IErofsFragmentSource
{
    private readonly Stream _stream;
    private readonly long _base;
    private readonly long _length;

    /// <summary>Creates a source over a stream range. <para>在流区间上创建源。</para></summary>
    /// <param name="stream">Seekable source stream. <para>可定位的源流。</para></param>
    /// <param name="position">First byte of the range inside the stream. <para>区间在流内的首字节。</para></param>
    /// <param name="length">Length of the range. <para>区间的长度。</para></param>
    internal ErofsStreamFragmentSource(Stream stream, long position, long length)
    {
        ArgumentNullException.ThrowIfNull(stream);
        _stream = stream;
        _base = position;
        _length = length;
    }

    /// <inheritdoc/>
    public long Length => _length;

    /// <inheritdoc/>
    public int ReadAt(long position, Span<byte> destination)
    {
        if (position < 0 || position + destination.Length > _length)
        {
            return ErofsPlannerStatus.Corrupted;
        }

        var saved = -1L;
        try
        {
            saved = _stream.Position;
            _stream.Seek(_base + position, SeekOrigin.Begin);
            var total = 0;
            while (total < destination.Length)
            {
                var read = _stream.Read(destination[total..]);
                if (read <= 0)
                {
                    return ErofsPlannerStatus.InputOutput;
                }

                total += read;
            }

            return total;
        }
        catch (Exception exception) when (exception is IOException or NotSupportedException)
        {
            return ErofsPlannerStatus.InputOutput;
        }
        finally
        {
            if (saved >= 0)
            {
                try
                {
                    _stream.Position = saved;
                }
                catch (Exception exception) when (exception is IOException or NotSupportedException)
                {
                    // A stream that refuses to be repositioned after a failed read has already failed the build.
                    // 读取失败后拒绝重定位的流已经使本次构建失败。
                }
            }
        }
    }
}

/// <summary>
/// The synthetic packed inode's build state (<c>struct erofs_packed_inode</c>): the staged packed data, the fragment
/// hash table (present only for fragment builds) and the nid the packed inode ends up with.
/// <para>合成 packed inode 的构建状态（<c>struct erofs_packed_inode</c>）：暂存的 packed 数据、fragment 哈希表
/// （仅 fragment 构建存在）以及 packed inode 最终取得的 nid。</para>
/// </summary>
internal sealed class ErofsPackedInode
{
    /// <summary>Source path the packed inode carries (<c>erofs_frags_packedname</c>).
    /// <para>packed inode 携带的源路径（<c>erofs_frags_packedname</c>）。</para></summary>
    internal const string PackedName = "packed_file";

    /// <summary>Largest fragment tail kept in memory (<c>EROFS_FRAGMENT_INMEM_SZ_MAX</c>).
    /// <para>内存中保留的最大 fragment 尾部（<c>EROFS_FRAGMENT_INMEM_SZ_MAX</c>）。</para></summary>
    internal const int InMemorySizeMax = 256 * 1024;

    /// <summary>Trailing bytes the tail hash covers (<c>EROFS_TOF_HASHLEN</c>).
    /// <para>尾部哈希覆盖的尾随字节数（<c>EROFS_TOF_HASHLEN</c>）。</para></summary>
    internal const int TailHashLength = 64;

    /// <summary>Number of fragment hash buckets (<c>FRAGMENT_HASHSIZE</c>).
    /// <para>fragment 哈希桶数（<c>FRAGMENT_HASHSIZE</c>）。</para></summary>
    internal const int BucketCount = 65536;

    private readonly ErofsFragmentBucket[]? _buckets;

    /// <summary>Creates the state of one build.
    /// <para>创建单次构建的状态。</para></summary>
    /// <param name="fragmentTable">Whether the fragment hash table is allocated, which happens for fragment builds
    /// and for compressed directories. <para>是否分配 fragment 哈希表；fragment 构建与压缩目录会分配它。</para></param>
    internal ErofsPackedInode(bool fragmentTable)
    {
        if (!fragmentTable)
        {
            return;
        }

        _buckets = new ErofsFragmentBucket[BucketCount];
        for (var index = 0; index < BucketCount; index++)
        {
            _buckets[index] = new ErofsFragmentBucket();
        }
    }

    /// <summary>Staged packed data (<c>epi-&gt;fd</c>). <para>暂存的 packed 数据（<c>epi-&gt;fd</c>）。</para></summary>
    internal ErofsPackedStaging Staging { get; } = new();

    /// <summary>Whether the fragment hash table exists. <para>fragment 哈希表是否存在。</para></summary>
    internal bool HasFragmentTable => _buckets is not null;

    /// <summary>Nid of the packed inode (<c>sbi-&gt;packed_nid</c>), zero until it is built.
    /// <para>packed inode 的 nid（<c>sbi-&gt;packed_nid</c>），构建之前为零。</para></summary>
    internal ulong Nid { get; set; }

    /// <summary>Bucket a tail hash selects (<c>&amp;epi-&gt;bks[FRAGMENT_HASH(tofh)]</c>).
    /// <para>尾部哈希所选的桶（<c>&amp;epi-&gt;bks[FRAGMENT_HASH(tofh)]</c>）。</para></summary>
    /// <param name="tofh">Tail hash computed by <c>z_erofs_fragments_tofh()</c>.
    /// <para><c>z_erofs_fragments_tofh()</c> 算出的尾部哈希。</para></param>
    /// <returns>The bucket for that hash. <para>该哈希对应的桶。</para></returns>
    /// <exception cref="InvalidOperationException">Thrown when no fragment table was allocated.
    /// <para>未分配 fragment 表时抛出。</para></exception>
    internal ErofsFragmentBucket Bucket(uint tofh)
        => _buckets is null
            ? throw new InvalidOperationException("A fragment bucket needs the fragment table of a fragment build.")
            : _buckets[tofh & (BucketCount - 1)];
}

/// <summary>
/// The synthetic packed inode of a build that configured no codec: the staged area leaves as ordinary flat-inline
/// payload and the only content it can carry is the long-prefix table.
/// <para>未配置编解码器的构建所使用的合成 packed inode：暂存区按普通平坦内联负载写出，它能承载的内容只有长前缀表。</para>
/// </summary>
/// <remarks>
/// <para>The staged packed file exists for a fragment build before any codec is involved, so fragments without
/// compression still carry the long-prefix table in that file, raise the fragments bit and point <c>packed_nid</c> at
/// the resulting inode. Only the encoder is optional: with <c>sbi-&gt;available_compr_algs</c> zero the whole staged
/// area leaves as ordinary flat-inline payload. The fragment hash table is left out because a build without a codec
/// can never commit a fragment: only the compression module packs file data, so the staged area holds nothing but the
/// long-prefix table.</para>
/// <para>暂存的 packed 文件在任何编解码器参与之前就为 fragment 构建存在，因此未压缩的 fragments 仍把长前缀表承载在
/// 该文件里、置起 fragments 位并让 <c>packed_nid</c> 指向随之产生的 inode。可选的只有编码器：
/// <c>sbi-&gt;available_compr_algs</c> 为零时整个暂存区按普通平坦内联负载写出。fragment 哈希表不在此分配，
/// 因为没有编解码器就永远提交不了 fragment：只有压缩模块会打包文件数据，暂存区里除长前缀表之外没有别的内容。</para>
/// </remarks>
internal sealed class ErofsPackedInodePlanner
{
    /// <summary>Creates the state of one build.
    /// <para>创建单次构建的状态。</para></summary>
    /// <param name="fragmentTable">Whether the fragment hash table is allocated
    /// (<c>params-&gt;fragments || params-&gt;compress_dir</c>), which only the compression module consults.
    /// <para>是否分配 fragment 哈希表（<c>params-&gt;fragments || params-&gt;compress_dir</c>），
    /// 而它只有压缩模块会用到。</para></param>
    internal ErofsPackedInodePlanner(bool fragmentTable) => Inode = new ErofsPackedInode(fragmentTable);

    /// <summary>Staged packed data of this build (<c>sbi-&gt;packedinode</c>).
    /// <para>本次构建暂存的 packed 数据（<c>sbi-&gt;packedinode</c>）。</para></summary>
    internal ErofsPackedInode Inode { get; }

    /// <summary>Incompat bits this build raised so far (<c>sbi-&gt;feature_incompat</c>), which for a build without
    /// a codec is the fragments bit alone. <para>本次构建至今置起的 incompat 位（<c>sbi-&gt;feature_incompat</c>）；
    /// 对没有编解码器的构建而言只有 fragments 位。</para></summary>
    internal uint FeatureIncompat { get; private set; }

    /// <summary>Nid of the packed inode (<c>sbi-&gt;packed_nid</c>), zero when no packed inode was written.
    /// <para>packed inode 的 nid（<c>sbi-&gt;packed_nid</c>）；未写出 packed inode 时为零。</para></summary>
    internal ulong PackedNid { get; private set; }

    /// <summary>Raises the fragments feature (<c>erofs_sb_set_fragments()</c>), which a build without a codec only
    /// reaches through the long-prefix table being hosted in the packed inode (<c>lib/xattr.c:898</c>).
    /// <para>置起 fragments 特性（<c>erofs_sb_set_fragments()</c>）；没有编解码器的构建只在长前缀表被承载进
    /// packed inode 时才会到达这里（<c>lib/xattr.c:898</c>）。</para></summary>
    internal void MarkFragments() => FeatureIncompat |= ErofsSuperblock.IncompatFragments;

    /// <summary>Writes the synthetic packed inode once the tree is complete (<c>erofs_flush_packed_inode()</c>,
    /// fragments.c:374). <para>整棵树完成后写出合成的 packed inode（<c>erofs_flush_packed_inode()</c>，
    /// fragments.c:374）。</para></summary>
    /// <param name="context">Planning state of the image. <para>镜像的规划状态。</para></param>
    /// <param name="inodePlanner">Record module that reserves and writes the packed inode.
    /// <para>预留并写出 packed inode 的记录模块。</para></param>
    /// <returns><see cref="ErofsPlannerStatus.Success"/> or a negative status.
    /// <para><see cref="ErofsPlannerStatus.Success"/> 或负状态。</para></returns>
    internal int FlushPackedInode(ErofsPlanContext context, IErofsInodePlanner inodePlanner)
    {
        ArgumentNullException.ThrowIfNull(context);
        ArgumentNullException.ThrowIfNull(inodePlanner);
        // fragments.c:380: no staged data or no fragments bit means there is nothing to publish at all.
        // fragments.c:380：没有暂存数据或没有 fragments 位，就完全没有需要发布的内容。
        if ((FeatureIncompat & ErofsSuperblock.IncompatFragments) == 0)
        {
            return ErofsPlannerStatus.Success;
        }

        if (Inode.Staging.Length <= 0)
        {
            return ErofsPlannerStatus.Success;
        }

        var inode = CreateInode(context, Inode);
        var state = new ErofsInodeRecordState
        {
            Owner = inode,
            IsDirectory = false,
            IsCompressed = false,
            Layout = ErofsDataLayout.Flat,
        };
        var status = inodePlanner.ResolveRecordWidth(context, inode, state);
        if (ErofsPlannerStatus.Failed(status))
        {
            return status;
        }

        inode.InodeISize = state.InodeIsize;
        // lib/inode.c:2386: the compression branch is what a codec licenses; without one the staged area is stored
        // verbatim by the plain writer below.
        // lib/inode.c:2386：编解码器许可的是压缩分支；没有它时暂存区由下方的明文写出方原样存放。
        status = WritePlain(context, Inode, inode, state);
        if (ErofsPlannerStatus.Failed(status))
        {
            return status;
        }

        status = inodePlanner.PrepareInodeBuffer(context, inode, state);
        if (ErofsPlannerStatus.Failed(status))
        {
            return status;
        }

        // A plain flat-inline packed inode never raises ztailpacking: that bit belongs to erofs_prepare_inode_buffer()'s
        // compressed branch, which this build does not enter.
        // 明文的平坦内联 packed inode 绝不置起 ztailpacking：该位属于 erofs_prepare_inode_buffer() 的压缩分支，
        // 而本次构建不会进入该分支。
        status = inodePlanner.WriteTailEnd(context, inode, state);
        if (ErofsPlannerStatus.Failed(status))
        {
            return status;
        }

        // sbi->packed_nid = erofs_lookupnid(inode) fixes the packed inode the moment it is fully reserved.
        // sbi->packed_nid = erofs_lookupnid(inode) 在 packed inode 完全预留时立即固定它。
        var nid = ErofsNidAllocator.LookupNid(context, state.Head, state.Nid, state.InMetabox, false);
        state.Nid = nid;
        inode.Nid = nid;
        Inode.Nid = nid;
        PackedNid = nid;
        return ErofsPlannerStatus.Success;
    }

    /// <summary>Creates the synthetic packed inode with the attributes <c>erofs_mkfs_build_special_from_fd()</c>
    /// produces: a root-owned regular file of mode 0644 whose timestamp is the build time and whose size is the
    /// staged length. <para>创建具有 <c>erofs_mkfs_build_special_from_fd()</c> 所产生属性的合成 packed inode：
    /// root 所有、模式 0644 的常规文件，时间戳为构建时间，尺寸为暂存长度。</para></summary>
    /// <param name="context">Planning state supplying the timestamp. <para>提供时间戳的规划状态。</para></param>
    /// <param name="packed">Staged packed data whose length becomes the inode size.
    /// <para>其长度成为 inode 尺寸的暂存 packed 数据。</para></param>
    /// <returns>The packed inode model. <para>packed inode 模型。</para></returns>
    internal static ErofsInode CreateInode(ErofsPlanContext context, ErofsPackedInode packed)
    {
        ArgumentNullException.ThrowIfNull(context);
        ArgumentNullException.ThrowIfNull(packed);
        // erofs_tmpfile() creates the staging file as mkstemp() + fchmod(0666 & ~umask), which is 0644 under
        // the default umask of the reference build; erofs_fill_inode() then keeps nlink at one and
        // erofs_should_use_inode_extended() forces the compact record for a packed inode (inode.c:1196).
        // erofs_tmpfile() 以 mkstemp() + fchmod(0666 & ~umask) 创建暂存文件，在参考构建的默认 umask 下为 0644；
        // erofs_fill_inode() 随后把 nlink 保持为一，erofs_should_use_inode_extended() 对 packed inode 强制紧凑
        // 记录（inode.c:1196）。
        return new ErofsInode
        {
            IsPacked = true,
            Name = ErofsPackedInode.PackedName,
            SourcePath = ErofsPackedInode.PackedName,
            FullPath = ErofsPackedInode.PackedName,
            Mode = (ushort)(ErofsInode.ModeRegularFile | 0x1A4),
            Uid = 0,
            Gid = 0,
            Nlink = 1,
            Size = (ulong)packed.Staging.Length,
            CTime = context.Epoch + context.BuildTime,
            DataLayout = ErofsDataLayout.Flat,
        };
    }

    /// <summary>Stores the staged packed data verbatim (<c>erofs_write_unencoded_data()</c>, inode.c:636), which is
    /// how a build without a codec carries its payload: full blocks as data blocks and the sub-block tail beside
    /// the record, so the resulting inode is flat-inline. <para>按明文存放暂存的 packed 数据
    /// （<c>erofs_write_unencoded_data()</c>，inode.c:636），没有编解码器的构建正是这样承载其负载：整块作为数据块、
    /// 不足一块的尾部放在记录旁，因此得到的 inode 是平坦内联布局。</para></summary>
    /// <param name="context">Planning state owning the buffer manager. <para>持有缓冲管理器的规划状态。</para></param>
    /// <param name="packed">Staged packed data whose bytes are written. <para>其字节被写出的暂存 packed 数据。</para></param>
    /// <param name="inode">Packed inode whose payload is stored. <para>待存放负载的 packed inode。</para></param>
    /// <param name="state">Record state receiving the data head. <para>接收数据头的记录状态。</para></param>
    /// <returns><see cref="ErofsPlannerStatus.Success"/> or a negative status.
    /// <para><see cref="ErofsPlannerStatus.Success"/> 或负状态。</para></returns>
    internal static int WritePlain(ErofsPlanContext context, ErofsPackedInode packed, ErofsInode inode,
        ErofsInodeRecordState state)
    {
        ArgumentNullException.ThrowIfNull(context);
        ArgumentNullException.ThrowIfNull(packed);
        ArgumentNullException.ThrowIfNull(inode);
        ArgumentNullException.ThrowIfNull(state);
        var manager = context.Manager
            ?? throw new InvalidOperationException("Packed data can only be written while a buffer manager owns the image.");
        var blockSize = (ulong)context.BlockSize;
        var size = inode.Size;
        var tail = (int)(size % blockSize);
        var blocks = size / blockSize;
        if (blocks == 0)
        {
            // erofs_write_unencoded_data() records EROFS_NULL_ADDR as the block address when the whole payload fits
            // in the tail, which is the eight-byte prefix table of a build that committed no fragment.
            // 整个负载都装得进尾部时 erofs_write_unencoded_data() 记下 EROFS_NULL_ADDR 作为块地址；那正是没有提交
            // 任何 fragment 的构建的 8 字节前缀表。
            inode.Idata = new ErofsFlatIdata { BlockAddress = uint.MaxValue };
        }
        else
        {
            var head = manager.Allocate(ErofsBufferType.Data, context.Position(blocks), 0, out var status);
            if (head is null)
            {
                return status;
            }

            head.Operations = ErofsBufferOps.SkipWrite;
            state.DataHead = head;
            manager.MapBlock(head.Block);
            var position = manager.Tell(head, false);
            var blockAddress = head.Block?.BlockAddress ?? ErofsLayoutConstants.NullAddress;
            if (blockAddress > uint.MaxValue)
            {
                return ErofsPlannerStatus.NotSupported;
            }

            inode.Idata = new ErofsFlatIdata
            {
                BlockAddress = (uint)blockAddress,
                Blocks = (uint)blocks,
            };
            var buffer = new byte[(int)blockSize];
            for (var index = 0UL; index < blocks; index++)
            {
                if (packed.Staging.ReadAt((long)(index * blockSize), buffer) != buffer.Length)
                {
                    return ErofsPlannerStatus.Corrupted;
                }

                var written = WriteImage(context, position + (index * blockSize), buffer);
                if (ErofsPlannerStatus.Failed(written))
                {
                    return written;
                }
            }
        }

        state.Layout = ErofsDataLayout.Inline;
        state.InlineSize = tail;
        inode.DataLayout = ErofsDataLayout.Inline;
        inode.InlineData = [];
        if (tail != 0)
        {
            var inline = new byte[tail];
            if (packed.Staging.ReadAt((long)(size - (ulong)tail), inline) != tail)
            {
                return ErofsPlannerStatus.Corrupted;
            }

            inode.InlineData = inline;
        }

        return ErofsPlannerStatus.Success;
    }

    /// <summary>Writes bytes at an absolute image position (<c>erofs_dev_write()</c>).
    /// <para>在绝对镜像位置写出字节（<c>erofs_dev_write()</c>）。</para></summary>
    /// <param name="context">Planning state whose device receives the bytes.
    /// <para>其设备接收字节的规划状态。</para></param>
    /// <param name="position">Absolute byte position. <para>绝对字节位置。</para></param>
    /// <param name="data">Bytes to write. <para>待写出的字节。</para></param>
    /// <returns><see cref="ErofsPlannerStatus.Success"/> or a negative status.
    /// <para><see cref="ErofsPlannerStatus.Success"/> 或负状态。</para></returns>
    private static int WriteImage(ErofsPlanContext context, ulong position, ReadOnlySpan<byte> data)
    {
        if (data.IsEmpty || context.Device is not IErofsPlannerByteSink sink)
        {
            return ErofsPlannerStatus.Success;
        }

        return sink.Write(position, data);
    }
}