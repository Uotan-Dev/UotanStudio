using UotanStudio.FileSystem.Erofs.Models;
using UotanStudio.FileSystem.Erofs.Models.Inodes;

namespace UotanStudio.FileSystem.Erofs.Planner;

internal sealed class ErofsFragmentItem
{
    internal byte[] Data { get; set; } = [];

    internal long Length { get; set; }

    internal long Position { get; set; }

    internal bool InBucket { get; set; }
}

internal sealed class ErofsFragmentBucket
{
    internal List<ErofsFragmentItem> Items { get; } = [];
}

internal sealed class ErofsPackedStaging
{
    private byte[] _buffer = new byte[8192];

    internal long Length { get; private set; }

    internal long Position { get; private set; }

    /// <summary>Appends bytes at the write position, zero-filling the hole a seek left behind.
    /// <para>在写位置追加字节，并把 seek 留下的空洞按零填充。</para></summary>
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

    /// <summary>Moves the write position without writing, which never extends the file: the skipped bytes stay a
    /// hole until the next append covers them.
    /// <para>不写入而移动写位置，它从不扩展文件：被跳过的字节在下一次追加覆盖之前一直是空洞。</para></summary>
    /// <param name="position">Absolute position the next write lands at.
    /// <para>下一次写入所在的绝对位置。</para></param>
    internal void Seek(long position) => Position = position < 0 ? 0 : position;

    /// <summary>Reads staged bytes back.
    /// <para>读回已暂存的字节。</para></summary>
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

internal interface IErofsFragmentSource
{
    /// <summary>Length of the source. <para>源的长度。</para></summary>
    long Length { get; }

    /// <summary>Reads bytes at an absolute position.
    /// <para>读取绝对位置的字节。</para></summary>
    /// <param name="position">Absolute position inside the source. <para>源内的绝对位置。</para></param>
    /// <param name="destination">Buffer receiving the bytes. <para>接收字节的缓冲区。</para></param>
    /// <returns>The number of bytes copied, or a negative status.
    /// <para>复制的字节数，或负状态。</para></returns>
    int ReadAt(long position, Span<byte> destination);
}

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
                }
            }
        }
    }
}

internal sealed class ErofsPackedInode
{
    internal const string PackedName = "packed_file";

    internal const int InMemorySizeMax = 256 * 1024;

    internal const int TailHashLength = 64;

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

    internal ErofsPackedStaging Staging { get; } = new();

    internal bool HasFragmentTable => _buckets is not null;

    internal ulong Nid { get; set; }

    /// <summary>Bucket a tail hash selects.
    /// <para>尾部哈希所选的桶。</para></summary>
    /// <param name="tofh">Tail hash computed for the fragment tail.
    /// <para>为 fragment 尾部算出的尾部哈希。</para></param>
    /// <returns>The bucket for that hash. <para>该哈希对应的桶。</para></returns>
    /// <exception cref="InvalidOperationException">Thrown when no fragment table was allocated.
    /// <para>未分配 fragment 表时抛出。</para></exception>
    internal ErofsFragmentBucket Bucket(uint tofh)
        => _buckets is null
            ? throw new InvalidOperationException("A fragment bucket needs the fragment table of a fragment build.")
            : _buckets[tofh & (BucketCount - 1)];
}

internal sealed class ErofsPackedInodePlanner
{
    /// <summary>Creates the state of one build.
    /// <para>创建单次构建的状态。</para></summary>
    /// <param name="fragmentTable">Whether the fragment hash table is allocated,
    /// which only the compression module consults.
    /// <para>是否分配 fragment 哈希表，而它只有压缩模块会用到。</para></param>
    internal ErofsPackedInodePlanner(bool fragmentTable) => Inode = new ErofsPackedInode(fragmentTable);

    internal ErofsPackedInode Inode { get; }

    internal uint FeatureIncompat { get; private set; }

    internal ulong PackedNid { get; private set; }

    /// <summary>Raises the fragments feature, which a build without a codec only
    /// reaches through the long-prefix table being hosted in the packed inode.
    /// <para>置起 fragments 特性；没有编解码器的构建只在长前缀表被承载进
    /// packed inode 时才会到达这里。</para></summary>
    internal void MarkFragments() => FeatureIncompat |= ErofsSuperblock.IncompatFragments;

    /// <summary>Writes the synthetic packed inode once the tree is complete.
    /// <para>整棵树完成后写出合成的 packed inode。</para></summary>
    /// <param name="context">Planning state of the image. <para>镜像的规划状态。</para></param>
    /// <param name="inodePlanner">Record module that reserves and writes the packed inode.
    /// <para>预留并写出 packed inode 的记录模块。</para></param>
    /// <returns><see cref="ErofsPlannerStatus.Success"/> or a negative status.
    /// <para><see cref="ErofsPlannerStatus.Success"/> 或负状态。</para></returns>
    internal int FlushPackedInode(ErofsPlanContext context, IErofsInodePlanner inodePlanner)
    {
        ArgumentNullException.ThrowIfNull(context);
        ArgumentNullException.ThrowIfNull(inodePlanner);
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

        status = inodePlanner.WriteTailEnd(context, inode, state);
        if (ErofsPlannerStatus.Failed(status))
        {
            return status;
        }

        var nid = ErofsNidAllocator.LookupNid(context, state.Head, state.Nid, state.InMetabox, false);
        state.Nid = nid;
        inode.Nid = nid;
        Inode.Nid = nid;
        PackedNid = nid;
        return ErofsPlannerStatus.Success;
    }

    /// <summary>Creates the synthetic packed inode with these attributes: a root-owned regular file of mode 0644
    /// whose timestamp is the build time and whose size is the
    /// staged length. <para>创建具有这些属性的合成 packed inode：
    /// root 所有、模式 0644 的常规文件，时间戳为构建时间，尺寸为暂存长度。</para></summary>
    /// <param name="context">Planning state supplying the timestamp. <para>提供时间戳的规划状态。</para></param>
    /// <param name="packed">Staged packed data whose length becomes the inode size.
    /// <para>其长度成为 inode 尺寸的暂存 packed 数据。</para></param>
    /// <returns>The packed inode model. <para>packed inode 模型。</para></returns>
    internal static ErofsInode CreateInode(ErofsPlanContext context, ErofsPackedInode packed)
    {
        ArgumentNullException.ThrowIfNull(context);
        ArgumentNullException.ThrowIfNull(packed);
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

    /// <summary>Stores the staged packed data verbatim, which is
    /// how a build without a codec carries its payload: full blocks as data blocks and the sub-block tail beside
    /// the record, so the resulting inode is flat-inline. <para>按明文存放暂存的 packed 数据，
    /// 没有编解码器的构建正是这样承载其负载：整块作为数据块、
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

    /// <summary>Writes bytes at an absolute image position.
    /// <para>在绝对镜像位置写出字节。</para></summary>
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