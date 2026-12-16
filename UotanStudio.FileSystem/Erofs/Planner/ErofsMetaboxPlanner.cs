using UotanStudio.FileSystem.Erofs.Models.Inodes;

namespace UotanStudio.FileSystem.Erofs.Planner;

/// <summary>
/// Switches of the metadata box and metadata zone: the subset of the importer parameters and the build options that
/// the metadata placement rules read.
/// <para>元数据盒与元数据区的开关：元数据放置规则所读取的导入参数与构建选项的子集。</para>
/// </summary>
internal sealed class ErofsMetadataPlanOptions
{
    /// <summary>Whether <c>-m#</c> requested the metadata box (<c>sbi-&gt;mxgr</c>).
    /// <para>是否由 <c>-m#</c> 请求元数据盒（<c>sbi-&gt;mxgr</c>）。</para></summary>
    internal bool Metabox { get; init; }

    /// <summary>Whether the container is required even when no resident is selected (<c>-m</c> always is).
    /// <para>即使没有常驻 inode 也要求建立容器（<c>-m</c> 总是如此）。</para></summary>
    internal bool MetaboxRequired { get; init; }

    /// <summary>Physical cluster size of the container in filesystem blocks (<c>pclusterblks_metabox</c>).
    /// <para>容器的物理簇大小，以文件系统块数计（<c>pclusterblks_metabox</c>）。</para></summary>
    internal int MetaboxPclusterBlocks { get; init; } = 1;

    /// <summary>Codec the container is encoded with (<c>c_mkfs_metabox_algid</c>), or <see langword="null"/> for
    /// the algorithm this build selected. <para>容器编码所用的编解码器（<c>c_mkfs_metabox_algid</c>）；为
    /// <see langword="null"/> 时取本次构建选中的算法。</para></summary>
    internal ErofsCompressionAlgorithm? MetaboxAlgorithm { get; init; }

    /// <summary>Whether inode metadata lives in the metadata zone (<c>--MZ=i</c>, <c>mkfscfg.inode_metazone</c>).
    /// <para>inode 元数据是否存放于元数据区（<c>--MZ=i</c>，<c>mkfscfg.inode_metazone</c>）。</para></summary>
    internal bool Metazone { get; init; }

    /// <summary>Whether directory data blocks also live in the metadata zone (<c>--MZ=d</c>,
    /// <c>params-&gt;dirdata_in_metazone</c>). <para>目录数据块是否也存放于元数据区（<c>--MZ=d</c>，
    /// <c>params-&gt;dirdata_in_metazone</c>）。</para></summary>
    internal bool DirectoryDataInMetazone { get; init; }
}

/// <summary>
/// One metadata backing store: the managed stand-in for the temporary file <c>erofs_metamgr_init()</c> opens with
/// <c>erofs_tmpfile()</c> and hands to <c>erofs_buffer_init()</c> as the manager's <c>vfile</c>. It is both the
/// device the buffer manager pads through (<see cref="IErofsPlannerDevice"/>, <c>erofs_io_fallocate</c>) and the
/// sink the inode module writes records through (<see cref="IErofsPlannerByteSink"/>, <c>erofs_io_pwrite</c>).
/// <para>一个元数据后备存储：替代 <c>erofs_metamgr_init()</c> 用 <c>erofs_tmpfile()</c> 打开、并作为管理器
/// <c>vfile</c> 交给 <c>erofs_buffer_init()</c> 的临时文件。它既是缓冲管理器填充块所用的设备
/// （<see cref="IErofsPlannerDevice"/>，<c>erofs_io_fallocate</c>），也是 inode 模块写出记录所用的出口
/// （<see cref="IErofsPlannerByteSink"/>，<c>erofs_io_pwrite</c>）。</para>
/// </summary>
internal sealed class ErofsMetadataStore : IErofsPlannerDevice, IErofsPlannerByteSink, IDisposable
{
    private readonly string _path;
    private readonly FileStream _stream;
    private readonly byte[] _zeros;

    /// <summary>Creates a store in the host temporary directory.
    /// <para>在宿主临时目录中创建存储。</para></summary>
    /// <param name="blockSize">Filesystem block size, used to size the zero padding chunk.
    /// <para>文件系统块大小，用于确定零填充块的大小。</para></param>
    internal ErofsMetadataStore(int blockSize)
    {
        _zeros = new byte[blockSize];
        _path = Path.Combine(Path.GetTempPath(), $"uotan-erofs-metadata-{Guid.NewGuid():N}.tmp");
        _stream = new FileStream(_path, FileMode.CreateNew, FileAccess.ReadWrite, FileShare.ReadWrite,
            1 << 16, FileOptions.None);
    }

    /// <summary>Current length of the store, which is what <c>erofs_io_lseek(&amp;vf, 0, SEEK_END)</c> reports.
    /// <para>存储的当前长度，正是 <c>erofs_io_lseek(&amp;vf, 0, SEEK_END)</c> 报告的值。</para></summary>
    internal ulong Length => (ulong)_stream.Length;

    /// <summary>Seekable stream the compression module reads a container body from.
    /// <para>压缩模块读取容器本体所用的可定位流。</para></summary>
    internal Stream Stream => _stream;

    /// <inheritdoc/>
    public int Fallocate(ulong offset, int length, bool zeroOut)
    {
        ArgumentOutOfRangeException.ThrowIfNegative(length);
        if (length == 0)
        {
            return ErofsPlannerStatus.Success;
        }

        var remaining = length;
        var position = offset;
        while (remaining > 0)
        {
            var chunk = remaining < _zeros.Length ? remaining : _zeros.Length;
            var written = Write(position, _zeros.AsSpan(0, chunk));
            if (ErofsPlannerStatus.Failed(written))
            {
                return written;
            }

            position += (ulong)chunk;
            remaining -= chunk;
        }

        return ErofsPlannerStatus.Success;
    }

    /// <inheritdoc/>
    public int Write(ulong position, ReadOnlySpan<byte> data)
    {
        try
        {
            _stream.Seek((long)position, SeekOrigin.Begin);
            _stream.Write(data);
        }
        catch (IOException)
        {
            return ErofsPlannerStatus.InputOutput;
        }
        catch (NotSupportedException)
        {
            return ErofsPlannerStatus.NotSupported;
        }

        return ErofsPlannerStatus.Success;
    }

    /// <summary>Reads bytes at an absolute position of the store.
    /// <para>在存储的绝对位置读取字节。</para></summary>
    /// <param name="position">Byte position to read from. <para>读取的字节位置。</para></param>
    /// <param name="destination">Buffer receiving the bytes; a short read is an error.
    /// <para>接收字节的缓冲；读到短数据即为错误。</para></param>
    /// <returns><see cref="ErofsPlannerStatus.Success"/> or a negative status.
    /// <para><see cref="ErofsPlannerStatus.Success"/> 或负状态。</para></returns>
    internal int ReadAt(ulong position, Span<byte> destination)
    {
        try
        {
            _stream.Seek((long)position, SeekOrigin.Begin);
        }
        catch (IOException)
        {
            return ErofsPlannerStatus.InputOutput;
        }

        var filled = 0;
        while (filled < destination.Length)
        {
            var read = _stream.Read(destination[filled..]);
            if (read <= 0)
            {
                return ErofsPlannerStatus.InputOutput;
            }

            filled += read;
        }

        return ErofsPlannerStatus.Success;
    }

    /// <summary>Copies a prefix of the store into another byte sink.
    /// <para>把存储的前缀复制到另一个字节出口。</para></summary>
    /// <param name="sink">Sink receiving the bytes. <para>接收字节的出口。</para></param>
    /// <param name="destination">Byte position in the sink. <para>出口中的字节位置。</para></param>
    /// <param name="length">Number of bytes to copy. <para>待复制的字节数。</para></param>
    /// <returns><see cref="ErofsPlannerStatus.Success"/> or a negative status.
    /// <para><see cref="ErofsPlannerStatus.Success"/> 或负状态。</para></returns>
    internal int CopyTo(IErofsPlannerByteSink sink, ulong destination, ulong length)
    {
        var buffer = new byte[1 << 16];
        var copied = 0UL;
        while (copied < length)
        {
            var wanted = (int)Math.Min((ulong)buffer.Length, length - copied);
            var status = ReadAt((ulong)copied, buffer.AsSpan(0, wanted));
            if (ErofsPlannerStatus.Failed(status))
            {
                return status;
            }

            status = sink.Write(destination + copied, buffer.AsSpan(0, wanted));
            if (ErofsPlannerStatus.Failed(status))
            {
                return status;
            }

            copied += (ulong)wanted;
        }

        return ErofsPlannerStatus.Success;
    }

    /// <summary>Disposes the stream and removes the backing file.
    /// <para>释放流并删除后备文件。</para></summary>
    public void Dispose()
    {
        _stream.Dispose();
        try
        {
            File.Delete(_path);
        }
        catch (IOException)
        {
            _ = _path;
        }
        catch (UnauthorizedAccessException)
        {
            _ = _path;
        }
    }
}

/// <summary>
/// The metadata module of the planner. It owns two extra buffer managers whose backing stores are temporary files,
/// so the inode module can reserve records in a container or zone instead of the image's metadata area, and it
/// applies the placement rule that selects one of them for every inode record.
/// <para>规划器的元数据模块。它拥有两个后备存储为临时文件的额外缓冲管理器，使 inode 模块能把记录预留进容器或
/// 元数据区而不是镜像的元数据区；它并对每条 inode 记录应用选取其中之一来承载的放置规则。</para>
/// </summary>
internal sealed class ErofsMetaboxPlanner : IDisposable
{
    /// <summary>Value <c>sbi-&gt;meta_blkaddr</c> and <c>sbi-&gt;metazone_startblk</c> carry until the zone is
    /// placed (<c>EROFS_META_NEW_ADDR</c>). <para>元数据区落位之前 <c>sbi-&gt;meta_blkaddr</c> 与
    /// <c>sbi-&gt;metazone_startblk</c> 携带的值（<c>EROFS_META_NEW_ADDR</c>）。</para></summary>
    private const uint NewAddress = uint.MaxValue;

    /// <summary>Permission bits of the container inode: <c>erofs_tmpfile()</c> creates the body file with
    /// <c>0666 &amp; ~umask</c>, and the reference mkfs runs with the usual <c>022</c> umask.
    /// <para>容器 inode 的权限位：<c>erofs_tmpfile()</c> 以 <c>0666 &amp; ~umask</c> 创建本体文件，而参考 mkfs
    /// 以常见的 <c>022</c> umask 运行。</para></summary>
    private const ushort ContainerMode = 0x81A4;

    private readonly ErofsPlanContext _context;
    private readonly ErofsMetadataPlanOptions _options;
    private readonly HashSet<ErofsInode> _metazoneData = new(ReferenceEqualityComparer.Instance);
    private ErofsMetadataStore? _metazoneStore;
    private ErofsMetadataStore? _metaboxStore;
    private ErofsBufferManager? _metazoneManager;
    private ErofsBufferManager? _metaboxManager;
    private ulong _metaboxNid;
    private bool _initialized;

    /// <summary>Creates the module for one image.
    /// <para>为单个镜像创建本模块。</para></summary>
    /// <param name="context">Planning state of the image (<c>sbi</c>).
    /// <para>镜像的规划状态（<c>sbi</c>）。</para></param>
    /// <param name="options">Metadata box and zone switches. <para>元数据盒与元数据区开关。</para></param>
    /// <exception cref="ArgumentNullException">Thrown when an argument is <see langword="null"/>.
    /// <para>任一参数为 <see langword="null"/> 时抛出。</para></exception>
    internal ErofsMetaboxPlanner(ErofsPlanContext context, ErofsMetadataPlanOptions options)
    {
        ArgumentNullException.ThrowIfNull(context);
        ArgumentNullException.ThrowIfNull(options);
        _context = context;
        _options = options;
    }

    /// <summary>Whether the image has a metadata zone (<c>sbi-&gt;m2gr</c>).
    /// <para>镜像是否拥有元数据区（<c>sbi-&gt;m2gr</c>）。</para></summary>
    internal bool HasMetazone => _metazoneManager is not null;

    /// <summary>Whether the image has a metadata box (<c>sbi-&gt;mxgr</c>).
    /// <para>镜像是否拥有元数据盒（<c>sbi-&gt;mxgr</c>）。</para></summary>
    internal bool HasMetabox => _metaboxManager is not null;

    /// <summary>Whether directory payload blocks are placed in the metadata zone
    /// (<c>params-&gt;dirdata_in_metazone</c>). <para>目录负载块是否放置在元数据区
    /// （<c>params-&gt;dirdata_in_metazone</c>）。</para></summary>
    internal bool DirectoryDataInMetazone => HasMetazone && _options.DirectoryDataInMetazone;

    /// <summary>Nid of the container inode (<c>sbi-&gt;metabox_nid</c>), decided by <see cref="FlushMetabox"/>.
    /// <para>容器 inode 的 nid（<c>sbi-&gt;metabox_nid</c>），由 <see cref="FlushMetabox"/> 决定。</para></summary>
    internal ulong MetaboxNid => _metaboxNid;

    /// <summary>Byte sink of the metadata zone, for modules that must write zone-resident payloads.
    /// <para>元数据区的字节出口，供必须写出区内负载的模块使用。</para></summary>
    internal IErofsPlannerByteSink? MetazoneSink => SinkOf(_metazoneManager);

    /// <summary>Byte sink of the metadata box, for modules that must write container-resident payloads.
    /// <para>元数据盒的字节出口，供必须写出容器内负载的模块使用。</para></summary>
    internal IErofsPlannerByteSink? MetaboxSink => SinkOf(_metaboxManager);

    /// <summary>Buffer manager of the metadata zone (<c>sbi-&gt;m2gr-&gt;bmgr</c>), or <see langword="null"/>.
    /// <para>元数据区的缓冲管理器（<c>sbi-&gt;m2gr-&gt;bmgr</c>），没有时为 <see langword="null"/>。</para></summary>
    internal ErofsBufferManager? MetazoneManager => _metazoneManager;

    /// <summary>Buffer manager of the metadata box (<c>sbi-&gt;mxgr-&gt;bmgr</c>), or <see langword="null"/>.
    /// <para>元数据盒的缓冲管理器（<c>sbi-&gt;mxgr-&gt;bmgr</c>），没有时为 <see langword="null"/>。</para></summary>
    internal ErofsBufferManager? MetaboxManager => _metaboxManager;

    /// <summary>Creates the two metadata managers and publishes the state <c>erofs_metadata_init()</c> sets
    /// (<c>sbi-&gt;meta_blkaddr = EROFS_META_NEW_ADDR</c> for a zone build). Idempotent.
    /// <para>创建两个元数据管理器并发布 <c>erofs_metadata_init()</c> 设置的状态（元数据区构建把
    /// <c>sbi-&gt;meta_blkaddr</c> 置为 <c>EROFS_META_NEW_ADDR</c>）。幂等。</para></summary>
    /// <returns><see cref="ErofsPlannerStatus.Success"/>; the creation itself cannot fail on this host.
    /// <para><see cref="ErofsPlannerStatus.Success"/>；在宿主上创建本身不会失败。</para></returns>
    internal int Initialize()
    {
        if (_initialized)
        {
            return ErofsPlannerStatus.Success;
        }

        _initialized = true;
        if (_options.Metazone)
        {
            _metazoneStore = new ErofsMetadataStore(_context.BlockSize);
            var zoneContext = new ErofsPlanContext(_context.BlockBits, _metazoneStore);
            _metazoneManager = ErofsBufferManager.Create(zoneContext, 0);
            _context.HasMetazone = true;
            _context.MetadataZoneStartBlock = NewAddress;
            _context.MetaBlockAddress = -1;
        }

        if (_options.Metabox)
        {
            _metaboxStore = new ErofsMetadataStore(_context.BlockSize);
            var boxContext = new ErofsPlanContext(_context.BlockBits, _metaboxStore);
            _metaboxManager = ErofsBufferManager.Create(boxContext, 0);
            _context.HasMetadataBox = true;
            if (!_options.Metazone)
            {
                // erofs_metadata_init() only seeds meta_blkaddr for a zone build; without a zone it stays the
                // zero-initialised value, so every special record in the image manager is nid = offset / 32.
                // erofs_metadata_init() 只为元数据区构建写入 meta_blkaddr；没有区时它保持零初始化值，因此镜像
                // 管理器中的每个特殊记录都是 nid = 偏移 / 32。
                _context.MetaBlockAddress = 0;
            }
        }

        return ErofsPlannerStatus.Success;
    }

    /// <summary>Manager one inode record is reserved from
    /// (<c>erofs_metadata_bmgr(sbi, inode-&gt;in_metabox) ?: sbi-&gt;bmgr</c>).
    /// <para>某个 inode 记录从其预留的管理器（<c>erofs_metadata_bmgr(sbi, inode-&gt;in_metabox) ?: sbi-&gt;bmgr</c>）。</para></summary>
    /// <param name="isSpecialIdentifier">Whether the source path is a special identifier, which never moves a
    /// record into the box. <para>源路径是否为特殊标识；这类记录永不进入盒。</para></param>
    /// <returns>The manager to reserve the record from. <para>用于预留记录的管理器。</para></returns>
    internal ErofsBufferManager RecordManager(bool isSpecialIdentifier)
    {
        if (!isSpecialIdentifier && _metaboxManager is not null)
        {
            return _metaboxManager;
        }

        return _metazoneManager ?? MainManager();
    }

    /// <summary>Manager a directory payload block is reserved from
    /// (<c>erofs_allocate_inode_bh_data(..., in_metazone)</c>).
    /// <para>目录负载块从其预留的管理器（<c>erofs_allocate_inode_bh_data(..., in_metazone)</c>）。</para></summary>
    /// <param name="isDirectory">Whether the inode is a directory.
    /// <para>该 inode 是否为目录。</para></param>
    /// <returns>The manager to reserve the payload block from. <para>用于预留负载块的管理器。</para></returns>
    internal ErofsBufferManager DataManager(bool isDirectory)
        => isDirectory && DirectoryDataInMetazone && _metazoneManager is not null
            ? _metazoneManager
            : MainManager();

    /// <summary>Records that an inode's payload blocks were reserved in the metadata zone, so the record has to
    /// write the device id form and gain the zone start block when it is flushed
    /// (<c>erofs_inode_map_flat_blkaddr()</c>). <para>记录某 inode 的负载块已预留进元数据区，因此其记录必须
    /// 写成携带设备号的形态，并在刷出时加上元数据区起始块（<c>erofs_inode_map_flat_blkaddr()</c>）。</para></summary>
    /// <param name="inode">Inode whose payload lives in the zone. <para>负载位于区内的 inode。</para></param>
    internal void MarkMetazoneData(ErofsInode inode) => _metazoneData.Add(inode);

    /// <summary>Resolves a zone-resident payload address into its absolute block after the zone was placed. Returns
    /// <see cref="ErofsPlannerStatus.DeviceBusy"/> while the zone start block is still undecided, which defers the
    /// record (<c>-EBUSY</c>). <para>在元数据区落位后把区内负载地址解析为绝对块地址。区起始块尚未决定时返回
    /// <see cref="ErofsPlannerStatus.DeviceBusy"/>，从而推迟该记录（<c>-EBUSY</c>）。</para></summary>
    /// <param name="inode">Inode about to be serialized. <para>即将序列化的 inode。</para></param>
    /// <returns><see cref="ErofsPlannerStatus.Success"/>, <see cref="ErofsPlannerStatus.DeviceBusy"/> or another
    /// negative status. <para><see cref="ErofsPlannerStatus.Success"/>、
    /// <see cref="ErofsPlannerStatus.DeviceBusy"/> 或其它负状态。</para></returns>
    internal int ResolveMetazoneDataAddress(ErofsInode inode)
    {
        if (!_metazoneData.Contains(inode))
        {
            return ErofsPlannerStatus.Success;
        }

        if (inode.Idata is not ErofsFlatIdata flat || flat.BlockAddress == uint.MaxValue)
        {
            return ErofsPlannerStatus.Success;
        }

        if (_context.MetadataZoneStartBlock == NewAddress)
        {
            // Returning -EBUSY here leaves the block pending in the flush. 在此返回 -EBUSY，刷出据此把该块留作待定。
            return ErofsPlannerStatus.DeviceBusy;
        }

        var absolute = (ulong)flat.BlockAddress + _context.MetadataZoneStartBlock;
        if (absolute > uint.MaxValue)
        {
            return ErofsPlannerStatus.NotSupported;
        }

        flat.BlockAddress = (uint)absolute;
        inode.FlatBlockAddr = (long)absolute;
        return ErofsPlannerStatus.Success;
    }

    /// <summary>Manager that owns a buffer head (<c>bh-&gt;block-&gt;buffers.fsprivate</c>).
    /// <para>拥有某个缓冲头的管理器（<c>bh-&gt;block-&gt;buffers.fsprivate</c>）。</para></summary>
    /// <param name="head">Attached head. <para>已附着的头。</para></param>
    /// <param name="fallback">Manager to use when the head carries none. <para>头未携带管理器时使用的管理器。</para></param>
    /// <returns>The owning manager. <para>拥有它的管理器。</para></returns>
    internal static ErofsBufferManager OwnerOf(ErofsBufferHead? head, ErofsBufferManager fallback)
        => head?.Block?.Buffers.FsPrivate as ErofsBufferManager ?? fallback;

    /// <summary>Byte sink of a manager's backing store, or <see langword="null"/> for a dry run.
    /// <para>某个管理器后备存储的字节出口；试运行时为 <see langword="null"/>。</para></summary>
    /// <param name="manager">Manager whose store receives the bytes. <para>其存储接收字节的管理器。</para></param>
    /// <returns>The sink, or <see langword="null"/>. <para>出口，或 <see langword="null"/>。</para></returns>
    internal static IErofsPlannerByteSink? SinkOf(ErofsBufferManager? manager)
        => manager?.Context.Device as IErofsPlannerByteSink;

    /// <summary>Writes through a manager's store (<c>erofs_io_pwrite(bmgr-&gt;vf, ...)</c>), doing nothing for a
    /// dry run. <para>经某个管理器的存储写出（<c>erofs_io_pwrite(bmgr-&gt;vf, ...)</c>），试运行时不写任何字节。</para></summary>
    /// <param name="manager">Manager whose store receives the bytes. <para>其存储接收字节的管理器。</para></param>
    /// <param name="position">Byte position inside the store. <para>存储内的字节位置。</para></param>
    /// <param name="data">Bytes to write. <para>待写出的字节。</para></param>
    /// <returns><see cref="ErofsPlannerStatus.Success"/> or a negative status.
    /// <para><see cref="ErofsPlannerStatus.Success"/> 或负状态。</para></returns>
    internal static int WriteThroughStore(ErofsBufferManager manager, ulong position, ReadOnlySpan<byte> data)
        => SinkOf(manager) is { } sink ? sink.Write(position, data) : ErofsPlannerStatus.Success;

    /// <summary>Pins a head's block in its own manager, the point <c>erofs_lookupnid()</c> reaches through
    /// <c>erofs_mapbh(NULL, bh-&gt;block)</c>. <para>在头所属的管理器中钉住其块，即 <c>erofs_lookupnid()</c> 经
    /// <c>erofs_mapbh(NULL, bh-&gt;block)</c> 到达的点。</para></summary>
    /// <param name="head">Head whose block is pinned. <para>待钉住其块的头。</para></param>
    internal void MapHead(ErofsBufferHead? head)
    {
        if (head is null)
        {
            return;
        }

        OwnerOf(head, MainManager()).MapBlock(head.Block);
    }

    /// <summary>Builds and writes the container inode after the box was flushed
    /// (<c>erofs_metabox_iflush()</c>, <c>lib/metabox.c:97</c>).
    /// <para>在盒刷出之后构建并写出容器 inode（<c>erofs_metabox_iflush()</c>，<c>lib/metabox.c:97</c>）。</para></summary>
    /// <param name="inodePlanner">Inode module that reserves and serializes the container record.
    /// <para>预留并序列化容器记录的 inode 模块。</para></param>
    /// <param name="compressPlanner">Compression module that may encode the container body, or
    /// <see langword="null"/> for an uncompressed build. <para>可能编码容器本体的压缩模块；未压缩构建为
    /// <see langword="null"/>。</para></param>
    /// <param name="fixedNanoseconds">Nanosecond part of the container timestamp (<c>sbi-&gt;fixed_nsec</c>).
    /// <para>容器时间戳的纳秒部分（<c>sbi-&gt;fixed_nsec</c>）。</para></param>
    /// <returns><see cref="ErofsPlannerStatus.Success"/> or the first negative status.
    /// <para><see cref="ErofsPlannerStatus.Success"/> 或首个负状态。</para></returns>
    internal int FlushMetabox(IErofsInodePlanner inodePlanner, ErofsCompressPlanner? compressPlanner,
        uint fixedNanoseconds)
    {
        ArgumentNullException.ThrowIfNull(inodePlanner);
        if (_metaboxManager is null || _metaboxStore is null)
        {
            return ErofsPlannerStatus.Success;
        }

        var status = _metaboxManager.Flush(null);
        if (ErofsPlannerStatus.Failed(status))
        {
            return status;
        }

        var length = _metaboxStore.Length;
        if (length == 0)
        {
            return ErofsPlannerStatus.Success;
        }

        var inode = new ErofsInode
        {
            IsMetaboxContainer = true,
            Mode = ContainerMode,
            Uid = 0,
            Gid = 0,
            Nlink = 1,
            Size = length,
            CTime = _context.Epoch + _context.BuildTime,
            CTimeNsec = fixedNanoseconds,
        };
        var state = new ErofsInodeRecordState
        {
            Owner = inode,
            Layout = ErofsDataLayout.Inline,
        };
        status = inodePlanner.ResolveRecordWidth(_context, inode, state);
        if (ErofsPlannerStatus.Failed(status))
        {
            return status;
        }

        var blockSize = _context.BlockSize;
        var inlineSize = (int)(length % (ulong)blockSize);
        var blocks = length / (ulong)blockSize;
        if (compressPlanner is not null && _options.MetaboxPclusterBlocks > 0)
        {
            status = compressPlanner.WriteMetaboxContainer(_context, inode, state, _metaboxStore.Stream,
                _options.MetaboxPclusterBlocks);
            if (ErofsPlannerStatus.Failed(status) && status != ErofsCompressPlanner.Fallback)
            {
                return status;
            }
        }

        if (!state.IsCompressed)
        {
            status = WriteContainerBody(inode, state, _metaboxStore, blocks, inlineSize);
            if (ErofsPlannerStatus.Failed(status))
            {
                return status;
            }
        }

        status = inodePlanner.PrepareInodeBuffer(_context, inode, state);
        if (ErofsPlannerStatus.Failed(status))
        {
            return status;
        }

        if (state.IsCompressed)
        {
            if (state.InlineHead is not null)
            {
                compressPlanner?.MarkZtailpacking();
            }
            else if (state.InlineSize > 0)
            {
                if (compressPlanner is null)
                {
                    return ErofsPlannerStatus.NotSupported;
                }

                status = compressPlanner.WriteCompressedTailEnd(_context, inode, state);
                if (ErofsPlannerStatus.Failed(status))
                {
                    return status;
                }
            }
        }

        status = inodePlanner.WriteTailEnd(_context, inode, state);
        if (ErofsPlannerStatus.Failed(status))
        {
            return status;
        }

        MapHead(state.Head);
        _metaboxNid = ErofsNidAllocator.LookupNid(_context, state.Head, ErofsLayoutConstants.UnallocatedNid,
            inMetabox: false, isRoot: false);
        // erofs_lookupnid() caches the value in inode->nid; the record writer installs it back on the state.
        // erofs_lookupnid() 把该值缓存进 inode->nid；记录写出方把它装回状态。
        state.Nid = _metaboxNid;
        return ErofsPlannerStatus.Success;
    }

    /// <summary>Copies the zone into the image and publishes its block
    /// (<c>erofs_metazone_flush()</c>, <c>lib/metabox.c:120</c>).
    /// <para>把元数据区复制进镜像并发布其块地址（<c>erofs_metazone_flush()</c>，<c>lib/metabox.c:120</c>）。</para></summary>
    /// <returns><see cref="ErofsPlannerStatus.Success"/> or the first negative status.
    /// <para><see cref="ErofsPlannerStatus.Success"/> 或首个负状态。</para></returns>
    internal int FlushMetazone()
    {
        if (_metazoneManager is null || _metazoneStore is null)
        {
            return ErofsPlannerStatus.Success;
        }

        var main = MainManager();
        var head = main.Allocate(ErofsBufferType.Data, 0, 0, out var status);
        if (head is null)
        {
            return status;
        }

        main.MapBlock(head.Block);
        var position = main.Tell(head, false);
        if (position == ErofsLayoutConstants.NullAddress)
        {
            main.Drop(head, true);
            return ErofsPlannerStatus.Fault;
        }

        var zoneStart = _context.BlockNumber(position);
        _context.MetadataZoneStartBlock = unchecked((uint)zoneStart);
        status = _metazoneManager.Flush(null);
        if (ErofsPlannerStatus.Failed(status))
        {
            return status;
        }

        var length = _metazoneManager.MapBlock(null) << _context.BlockBits;
        status = main.Balloon(head, length);
        if (ErofsPlannerStatus.Failed(status))
        {
            return status;
        }

        if (_context.Device is IErofsPlannerByteSink sink)
        {
            status = _metazoneStore.CopyTo(sink, position, length);
            if (ErofsPlannerStatus.Failed(status))
            {
                return status;
            }
        }

        head.Operations = ErofsBufferOps.DropDirectly;
        main.Drop(head, false);
        _context.MetaBlockAddress = unchecked((int)((uint)_context.MetaBlockAddress + (uint)zoneStart));
        return ErofsPlannerStatus.Success;
    }

    /// <summary>Disposes both stores and removes their backing files
    /// (<c>erofs_metadata_exit()</c>). <para>释放两个存储并删除其后备文件（<c>erofs_metadata_exit()</c>）。</para></summary>
    public void Dispose()
    {
        _metazoneStore?.Dispose();
        _metazoneStore = null;
        _metaboxStore?.Dispose();
        _metaboxStore = null;
    }

    /// <summary>Writes the plain container body: the block-aligned prefix into a data block and the tail into the
    /// record state (<c>erofs_write_unencoded_data()</c> over the container's backing file).
    /// <para>写出明文容器本体：按块对齐的前缀写进数据块，尾部写进记录状态（对容器后备文件执行
    /// <c>erofs_write_unencoded_data()</c>）。</para></summary>
    /// <param name="inode">Container inode. <para>容器 inode。</para></param>
    /// <param name="state">Record state of the container. <para>容器的记录状态。</para></param>
    /// <param name="store">Backing store holding the body. <para>持有本体的后备存储。</para></param>
    /// <param name="blocks">Number of whole blocks the body occupies. <para>本体占用的整块数。</para></param>
    /// <param name="inlineSize">Bytes of the trailing partial block. <para>末尾不完整块的字节数。</para></param>
    /// <returns><see cref="ErofsPlannerStatus.Success"/> or a negative status.
    /// <para><see cref="ErofsPlannerStatus.Success"/> 或负状态。</para></returns>
    private int WriteContainerBody(ErofsInode inode, ErofsInodeRecordState state, ErofsMetadataStore store,
        ulong blocks, int inlineSize)
    {
        var blockSize = _context.BlockSize;
        var main = MainManager();
        inode.DataLayout = ErofsDataLayout.Inline;
        state.Layout = ErofsDataLayout.Inline;
        state.InlineSize = inlineSize;
        if (blocks == 0)
        {
            inode.Idata = new ErofsFlatIdata { BlockAddress = uint.MaxValue, Blocks = 0 };
        }
        else
        {
            var head = main.Allocate(ErofsBufferType.Data, _context.Position(blocks), 0, out var status);
            if (head is null)
            {
                return status;
            }

            head.Operations = ErofsBufferOps.SkipWrite;
            state.DataHead = head;
            main.MapBlock(head.Block);
            var position = main.Tell(head, false);
            if (_context.Device is IErofsPlannerByteSink sink)
            {
                status = store.CopyTo(sink, position, blocks * (ulong)blockSize);
                if (ErofsPlannerStatus.Failed(status))
                {
                    return status;
                }
            }

            var blockAddress = head.Block!.BlockAddress;
            if (blockAddress > uint.MaxValue)
            {
                return ErofsPlannerStatus.NotSupported;
            }

            inode.Idata = new ErofsFlatIdata { BlockAddress = (uint)blockAddress, Blocks = (uint)blocks };
            inode.FlatBlockAddr = (long)blockAddress;
            inode.FlatBlocks = (long)blocks;
        }

        if (inlineSize != 0)
        {
            var tail = new byte[inlineSize];
            var status = store.ReadAt(blocks * (ulong)blockSize, tail);
            if (ErofsPlannerStatus.Failed(status))
            {
                return status;
            }

            inode.InlineData = tail;
        }
        else
        {
            inode.InlineData = [];
        }

        return ErofsPlannerStatus.Success;
    }

    /// <summary>Returns the image's main buffer manager (<c>sbi-&gt;bmgr</c>).
    /// <para>返回镜像的主缓冲管理器（<c>sbi-&gt;bmgr</c>）。</para></summary>
    /// <returns>The manager the planning context owns. <para>规划上下文拥有的管理器。</para></returns>
    /// <exception cref="InvalidOperationException">Thrown when the context has no manager.
    /// <para>上下文没有管理器时抛出。</para></exception>
    private ErofsBufferManager MainManager()
        => _context.Manager
            ?? throw new InvalidOperationException("The metadata module needs the image buffer manager.");
}