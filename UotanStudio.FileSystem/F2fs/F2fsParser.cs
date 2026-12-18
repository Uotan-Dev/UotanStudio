using System.Buffers;
using System.Buffers.Binary;
using System.Runtime.ExceptionServices;
using System.Text;
using UotanStudio.FileSystem.F2fs.Models;
using UotanStudio.Hash.Crc32Register;

namespace UotanStudio.FileSystem.F2fs;

/// <summary>One directory-tree entry of a parsed F2FS image, addressed by its image-relative path.
/// <para>已解析 F2FS 镜像目录树中的一个条目，以镜像内相对路径定位。</para></summary>
/// <param name="Path">Image-relative path with <c>/</c> separators and no leading slash.
/// <para>镜像内相对路径，以 <c>/</c> 分隔且无前导斜杠。</para></param>
/// <param name="Size">Logical size in bytes; for directories this is the dentry data size.
/// <para>逻辑大小（字节）；目录为 dentry 数据大小。</para></param>
/// <param name="Inode">Inode number (nid) backing this entry.
/// <para>该条目对应的 inode 号（nid）。</para></param>
/// <param name="Kind">Entry type: file, directory or symlink; character devices, block devices, FIFOs and sockets are reported as <see cref="F2fsParser.F2fsEntryKind.File"/> and distinguished by the type bits of <paramref name="Mode"/>.
/// <para>条目类型：文件、目录或符号链接；字符设备、块设备、FIFO 与 socket 上报为 <see cref="F2fsParser.F2fsEntryKind.File"/>，并由 <paramref name="Mode"/> 的类型位区分。</para></param>
/// <param name="SymlinkTarget">UTF-8-decoded link target for symlinks; <see langword="null"/> for every other kind.
/// <para>符号链接的 UTF-8 解码目标；其他类型均为 <see langword="null"/>。</para></param>
/// <param name="Uid">Owner user identifier recorded by the inode.
/// <para>inode 记录的所有者用户 ID。</para></param>
/// <param name="Gid">Owner group identifier recorded by the inode.
/// <para>inode 记录的所有者组 ID。</para></param>
/// <param name="Mode">POSIX mode bits (file type and permission) of the source inode.
/// <para>源 inode 的 POSIX 模式位（文件类型与权限）。</para></param>
/// <param name="Xattrs">Decoded extended attributes; empty when the entry carries none.
/// <para>解码后的扩展属性；条目无属性时为空。</para></param>
/// <param name="DeviceId">Device number for special nodes, resolved from the inode address fields; <c>0</c> for regular files.
/// <para>特殊节点的 dev 号（取自 inode 地址字段）；常规文件为 <c>0</c>。</para></param>
/// <param name="Flags">Raw F2FS inode flag bits of the source inode.
/// <para>源 inode 的原始 F2FS 标志位。</para></param>
public sealed record F2fsFileEntry(string Path, long Size, uint Inode, F2fsParser.F2fsEntryKind Kind, string? SymlinkTarget = null, uint Uid = 0, uint Gid = 0, ushort Mode = 0, IReadOnlyDictionary<string, byte[]>? Xattrs = null, uint DeviceId = 0, uint Flags = 0)
{
    /// <summary>Gets source timestamps, inode identity and per-file compression attributes.
    /// <para>获取源时间戳、inode 标识与按文件的压缩约定。</para></summary>
    /// <value>The metadata captured while walking the image, or <see langword="null"/> when the source inode exposed no preservable attributes.
    /// <para>遍历镜像时捕获的元数据；源 inode 无可保留属性时为 <see langword="null"/>。</para></value>
    public Metadata.FileSystemInodeMetadata? Metadata { get; init; }
}

/// <summary>
/// Read-only parser for raw F2FS images: superblock, checkpoint pack, NAT, inode nodes, dentry blocks, xattrs and compressed clusters. All block reads are bounds-checked, only a 4096-byte block size is accepted, and the parser owns and releases its stream.
/// <para>原始 F2FS 镜像的只读解析器：超级块、检查点包、NAT、inode 节点、dentry 块、xattr 与压缩簇。所有块读取均做上限检查，仅接受 4096 字节块大小，且解析器自行持有并释放其流。</para>
/// </summary>
/// <remarks>
/// A checkpoint that is not marked unmounted is accepted only when it carries no orphan inode list and no fsync roll-forward data; a valid image that still needs either recovery is rejected instead of being read from another checkpoint state.
/// <para>未标记已卸载的检查点仅在不带孤儿 inode 列表且没有 fsync 前滚数据时被接受；仍需要恢复的有效镜像会被明确拒绝，而不会静默改用另一检查点状态。</para>
/// </remarks>
/// <example>
/// <code>
/// using var parser = new F2fsParser(@"C:\images\system.img");
/// foreach (var entry in parser.ListFiles())
///     Console.WriteLine($"{entry.Path} {entry.Size}");
/// </code>
/// </example>
public sealed partial class F2fsParser : IDisposable
{
    /// <summary>
    /// Kind of a directory-tree entry reported by the parser.
    /// <para>解析器报告的目录树条目类型。</para>
    /// </summary>
    public enum F2fsEntryKind
    {
        /// <summary>Regular file or special node (device, FIFO or socket); the mode bits tell them apart. <para>常规文件或特殊节点（设备、FIFO 或 socket）；由模式位区分。</para></summary>
        File,

        /// <summary>Directory holding dentry blocks. <para>持有 dentry 块的目录。</para></summary>
        Directory,

        /// <summary>Symbolic link whose data is the UTF-8 target path. <para>数据为 UTF-8 目标路径的符号链接。</para></summary>
        Symlink,
    }

    private const long MaxDirectoryDataSize = 512L * 1024 * 1024;
    private const int MaxDirectoryDepth = 256;
    private const int HardMaxEntries = 1_000_000;
    private const int HardMaxPathCharacters = 4 * 1024 * 1024;
    private const int MaxSymlinkBytes = 1024 * 1024;
    private const int MaxRecoveryNodes = 1_000_000;
    private const int OrphanEntriesPerBlock = 1020;
    private const int OrphanFooterOffset = OrphanEntriesPerBlock * 4;
    private const uint DeviceAliasInodeFlag = 0x8000_0000;
    private const uint SupportedFeatureMask = F2fsSuperblock.FeatureAtomicWrite
        | F2fsSuperblock.FeatureEncrypt
        | F2fsSuperblock.FeatureExtraAttr
        | F2fsSuperblock.FeatureProjectQuota
        | F2fsSuperblock.FeatureInodeChecksum
        | F2fsSuperblock.FeatureFlexibleInlineXattr
        | F2fsSuperblock.FeatureQuotaIno
        | F2fsSuperblock.FeatureInodeCrtime
        | F2fsSuperblock.FeatureLostFound
        | F2fsSuperblock.FeatureVerity
        | F2fsSuperblock.FeatureSuperblockChecksum
        | F2fsSuperblock.FeatureCasefold
        | F2fsSuperblock.FeatureCompression
        | F2fsSuperblock.FeatureReadOnly;

    private readonly Stream _stream;
    private readonly Lock _streamLock = new();
    private long _imageSize;
    private F2fsSuperblock _superblock = null!;
    private F2fsCheckpoint _checkpoint = null!;
    private ulong _checkpointBlock;
    private uint _checkpointCrc;
    private byte[] _natVersionBitmap = [];
    private readonly Dictionary<uint, uint> _natJournal = [];
    private readonly HashSet<uint> _orphanInodes = [];
    private int _blockSize;
    private int _blocksPerSeg;
    private ulong _dataBlockEnd;
    private readonly int _maximumEntries;
    private readonly long _maximumPathCharacters;
    private readonly CancellationToken _readCancellation;
    private readonly Dictionary<string, F2fsFileEntry> _entries = new(StringComparer.Ordinal);
    private bool _walked;
    private int _visitedEntries;
    private long _pathCharacters;
    private int _symlinkFallbacks;
    private int _hardlinkFallbacks;

    /// <summary>
    /// Bounded cache of NAT blocks keyed by NAT block index; sequential file reads resolve
    /// many nids that share the same NAT block. Cleared wholesale when over capacity.
    /// <para>按 NAT 块号缓存 NAT 块的有界缓存——顺序读取大文件时大量 nid 共享同一 NAT 块；
    /// 超容量时整体清空。</para>
    /// </summary>
    private readonly Dictionary<ulong, byte[]> _natBlockCache = new();

    /// <summary>
    /// Bounded cache of node blocks keyed by nid. Guarded by <see cref="_streamLock"/> since node
    /// reads share the stream lock. Cleared wholesale when over capacity.
    /// <para>按 nid 缓存节点块的有界缓存；受 <see cref="_streamLock"/> 保护，超容量时整体清空。</para>
    /// </summary>
    private readonly Dictionary<uint, byte[]> _nodeBlockCache = new();

    /// <summary>
    /// Maximum number of blocks retained in each parser-level block cache.
    /// <para>解析器级块缓存各自保留的块数量上限。</para>
    /// </summary>
    private const int MaxCachedBlocks = 256;

    /// <summary>
    /// Opens an F2FS image file for parsing with unbounded entry and path budgets.
    /// <para>打开 F2FS 镜像文件进行解析，条目与路径预算不受限制。</para>
    /// </summary>
    /// <param name="imagePath">Path to the F2FS image file, opened read-shared.
    /// <para>F2FS 镜像文件路径，以可共享读取方式打开。</para></param>
    /// <exception cref="ArgumentException"><paramref name="imagePath"/> is <see langword="null"/>, empty, or whitespace.
    /// <para><paramref name="imagePath"/> 为 <see langword="null"/>、空字符串或仅含空白。</para></exception>
    /// <exception cref="FileNotFoundException">The file does not exist. <para>文件不存在。</para></exception>
    /// <exception cref="FileSystemException">The file is not a structurally valid F2FS image, or declares an unsupported feature or recovery state.
    /// <para>该文件不是结构有效的 F2FS 镜像，或声明了不支持的特性或恢复状态。</para></exception>
    public F2fsParser(string imagePath)
        : this(imagePath, int.MaxValue, long.MaxValue, CancellationToken.None)
    {
    }

    /// <summary>
    /// Opens an F2FS image file with explicit entry and path budgets and cancellable parsing.
    /// <para>按显式的条目与路径预算打开 F2FS 镜像文件，并支持取消解析。</para>
    /// </summary>
    /// <param name="imagePath">Path to the F2FS image file, opened read-shared.
    /// <para>F2FS 镜像文件路径，以可共享读取方式打开。</para></param>
    /// <param name="maximumEntries">Positive upper bound on visited directory entries; exceeding it during a walk throws <see cref="FileSystemCorruptedException"/>.
    /// <para>已访问目录条目数的正整数上限；遍历中超出时抛出 <see cref="FileSystemCorruptedException"/>。</para></param>
    /// <param name="maximumPathCharacters">Positive upper bound on the accumulated total of all entry path lengths.
    /// <para>所有条目路径长度累计总和的正整数上限。</para></param>
    /// <param name="cancellationToken">Cancels initialization and every subsequent metadata or content read; an already-cancelled token throws immediately.
    /// <para>取消初始化及其后所有元数据或内容读取；传入已取消的令牌会立即抛出。</para></param>
    /// <exception cref="ArgumentException"><paramref name="imagePath"/> is <see langword="null"/>, empty, or whitespace.
    /// <para><paramref name="imagePath"/> 为 <see langword="null"/>、空字符串或仅含空白。</para></exception>
    /// <exception cref="ArgumentOutOfRangeException"><paramref name="maximumEntries"/> or <paramref name="maximumPathCharacters"/> is zero or negative.
    /// <para><paramref name="maximumEntries"/> 或 <paramref name="maximumPathCharacters"/> 为零或负数。</para></exception>
    /// <exception cref="OperationCanceledException"><paramref name="cancellationToken"/> was already cancelled.
    /// <para><paramref name="cancellationToken"/> 已被取消。</para></exception>
    public F2fsParser(string imagePath, int maximumEntries, long maximumPathCharacters, CancellationToken cancellationToken)
    {
        ArgumentException.ThrowIfNullOrWhiteSpace(imagePath);
        ArgumentOutOfRangeException.ThrowIfNegativeOrZero(maximumEntries);
        ArgumentOutOfRangeException.ThrowIfNegativeOrZero(maximumPathCharacters);
        cancellationToken.ThrowIfCancellationRequested();
        _maximumEntries = maximumEntries;
        _maximumPathCharacters = maximumPathCharacters;
        _readCancellation = cancellationToken;
        _stream = new FileStream(imagePath, FileMode.Open, FileAccess.Read, FileShare.Read);
        try
        {
            Initialize();
        }
        catch
        {
            _stream.Dispose();
            throw;
        }
    }

    /// <summary>Parses an F2FS image from an existing stream with unbounded entry and path budgets; the parser takes ownership and disposes the stream.
    /// <para>从既有流解析 F2FS 镜像（条目与路径预算不受限制）；所有权转移，释放解析器时一并释放流。</para></summary>
    /// <param name="stream">Readable, seekable image stream; it is read from position 0 and its position afterwards is undefined. The parser assumes ownership and disposes it on failure or <see cref="Dispose"/>.
    /// <para>可读、可寻址的镜像流；从位置 0 开始读取，结束后位置不确定。所有权归解析器，初始化失败或 <see cref="Dispose"/> 时由其释放。</para></param>
    /// <exception cref="ArgumentNullException"><paramref name="stream"/> is <see langword="null"/>.
    /// <para><paramref name="stream"/> 为 <see langword="null"/>。</para></exception>
    /// <exception cref="ArgumentException">The stream cannot be read or cannot seek.
    /// <para>流不可读或不可寻址。</para></exception>
    /// <exception cref="FileSystemException">The stream is not a structurally valid F2FS image, or declares an unsupported feature or recovery state.
    /// <para>该流不是结构有效的 F2FS 镜像，或声明了不支持的特性或恢复状态。</para></exception>
    public F2fsParser(Stream stream)
        : this(stream, int.MaxValue, long.MaxValue, CancellationToken.None)
    {
    }

    /// <summary>
    /// Parses an F2FS image from an existing stream with explicit entry and path budgets and cancellable reads.
    /// <para>按显式的条目与路径预算从既有流解析 F2FS 镜像，并支持取消读取。</para>
    /// </summary>
    /// <param name="stream">Readable, seekable image stream; ownership transfers to the parser. A non-readable or non-seekable stream throws <see cref="ArgumentException"/>.
    /// <para>可读且可寻址的镜像流；所有权转移给解析器。流不可读或不可寻址时抛出 <see cref="ArgumentException"/>。</para></param>
    /// <param name="maximumEntries">Positive upper bound on visited directory entries; exceeding it during a walk throws <see cref="FileSystemCorruptedException"/>.
    /// <para>已访问目录条目数的正整数上限；遍历中超出时抛出 <see cref="FileSystemCorruptedException"/>。</para></param>
    /// <param name="maximumPathCharacters">Positive upper bound on the accumulated total of all entry path lengths.
    /// <para>所有条目路径长度累计总和的正整数上限。</para></param>
    /// <param name="cancellationToken">Cancels initialization and every subsequent metadata or content read; an already-cancelled token throws immediately.
    /// <para>取消初始化及其后所有元数据或内容读取；传入已取消的令牌会立即抛出。</para></param>
    /// <exception cref="ArgumentNullException"><paramref name="stream"/> is <see langword="null"/>.
    /// <para><paramref name="stream"/> 为 <see langword="null"/>。</para></exception>
    /// <exception cref="ArgumentOutOfRangeException"><paramref name="maximumEntries"/> or <paramref name="maximumPathCharacters"/> is zero or negative.
    /// <para><paramref name="maximumEntries"/> 或 <paramref name="maximumPathCharacters"/> 为零或负数。</para></exception>
    /// <exception cref="OperationCanceledException"><paramref name="cancellationToken"/> was already cancelled.
    /// <para><paramref name="cancellationToken"/> 已被取消。</para></exception>
    public F2fsParser(Stream stream, int maximumEntries, long maximumPathCharacters, CancellationToken cancellationToken)
    {
        ArgumentNullException.ThrowIfNull(stream);
        ArgumentOutOfRangeException.ThrowIfNegativeOrZero(maximumEntries);
        ArgumentOutOfRangeException.ThrowIfNegativeOrZero(maximumPathCharacters);
        cancellationToken.ThrowIfCancellationRequested();
        if (!stream.CanRead || !stream.CanSeek)
        {
            throw new ArgumentException("Stream must be readable and seekable.", nameof(stream));
        }

        _stream = stream;
        _maximumEntries = maximumEntries;
        _maximumPathCharacters = maximumPathCharacters;
        _readCancellation = cancellationToken;
        try
        {
            Initialize();
        }
        catch
        {
            _stream.Dispose();
            throw;
        }
    }

    /// <summary>
    /// Total byte length of the opened image.
    /// <para>已打开镜像的总字节长度。</para>
    /// </summary>
    /// <value>The stream length captured at initialization; every read is bounds-checked against it.
    /// <para>初始化时记录的流长度；所有读取都以其为边界。</para></value>
    public long ImageSize => _imageSize;

    internal byte[] SourceUuid => _superblock.Uuid;
    internal string SourceVolumeName => _superblock.VolumeName;
    internal uint SourceFeature => _superblock.Feature;
    internal byte SourceEncryptionLevel => _superblock.EncryptionLevel;
    internal byte[] SourceEncryptPasswordSalt => _superblock.EncryptPasswordSalt;
    internal uint[] SourceQuotaInodeNumbers => _superblock.QuotaInodeNumbers;
    internal byte SourceHotExtensionCount => _superblock.HotExtensionCount;
    internal ushort SourceEncoding => _superblock.Encoding;
    internal ushort SourceEncodingFlags => _superblock.EncodingFlags;

    /// <summary>
    /// Upper bound on bytes produced for one logical payload.
    /// <para>单个逻辑负载可产出的字节上限。</para>
    /// </summary>
    /// <value>Defaults to the <see cref="Core.UnpackOptions.MaximumOutputBytes"/> the active preservation unpack requested, or to that option's default when no unpack scope applies. It bounds every file, symlink and quota payload read.
    /// <para>默认取当前保留解包所请求的 <see cref="Core.UnpackOptions.MaximumOutputBytes"/>；没有解包作用域时取该选项的默认值。它约束每次文件、符号链接与配额负载的读取。</para></value>
    /// <exception cref="ArgumentOutOfRangeException">The assigned value is zero or negative.
    /// <para>赋值为零或负数。</para></exception>
    public long MaximumOutputBytes
    {
        get;
        init
        {
            ArgumentOutOfRangeException.ThrowIfNegativeOrZero(value);
            field = value;
        }
    } = Rebuilding.FileSystemPreservation.RequestedMaximumOutputBytes;

    /// <summary>Number of symlink entries materialized as text files because the host refused a real link.
    /// <para>因宿主拒绝真实链接而改用文本文件物化的符号链接条目数。</para></summary>
    /// <value>The count accumulated by extraction calls on this parser; zero when every relative target became a link.
    /// <para>本解析器各次解包累计的数量；当所有相对目标都建为链接时为零。</para></value>
    public int SymlinkFallbacks => Volatile.Read(ref _symlinkFallbacks);

    /// <summary>Number of hardlink entries materialized as independent files because the host refused a link.
    /// <para>因宿主拒绝链接而改用独立文件物化的硬链接条目数。</para></summary>
    /// <value>The count accumulated by extraction calls on this parser; zero when every alias became a hard link.
    /// <para>本解析器各次解包累计的数量；当所有别名都建为硬链接时为零。</para></value>
    public int HardlinkFallbacks => Volatile.Read(ref _hardlinkFallbacks);

    /// <summary>
    /// Reads an inode that is not referenced by any directory entry, such as a superblock quota inode.
    /// <para>读取未被任何目录条目引用的 inode，例如超级块 quota inode。</para>
    /// </summary>
    /// <param name="ino">Inode number validated against the reserved node range and the NAT area.
    /// <para>inode 号；会按保留节点区间与 NAT 区域校验。</para></param>
    /// <returns>The decoded inode and its metadata.<para>解码后的 inode 及其元数据。</para></returns>
    /// <exception cref="FileSystemCorruptedException">The inode is missing, not an inode node, or its node chain is corrupt.
    /// <para>inode 缺失、不是 inode 节点或其节点链损坏。</para></exception>
    internal F2fsInode ReadInodeByNumber(uint ino) => ReadInode(ino);

    internal uint ReadNodeBlockAddress(uint nid) => ReadNatBlockAddress(nid);

    /// <summary>
    /// Reads the complete data bytes of an inode that is not referenced by any directory entry.
    /// <para>读取未被任何目录条目引用的 inode 的完整数据字节。</para>
    /// </summary>
    /// <param name="ino">Inode number whose data is read through the normal node mapping.
    /// <para>要经普通节点映射读取数据的 inode 号。</para></param>
    /// <returns>The logical file content, zero-filling sparse holes.
    /// <para>逻辑文件内容，稀疏洞补零。</para></returns>
    /// <exception cref="FileSystemCorruptedException">The inode or its node chain is corrupt, or its size exceeds <see cref="MaximumOutputBytes"/>.
    /// <para>inode 或其节点链损坏，或其大小超过 <see cref="MaximumOutputBytes"/>。</para></exception>
    internal byte[] ReadInodeData(uint ino)
    {
        var inode = ReadInode(ino);
        ValidateContentSupport($"inode {ino}", ReadXattrs(ino, inode));
        using var output = new MemoryStream();
        WriteFileData(ino, inode, output, _readCancellation);
        return output.ToArray();
    }

    /// <summary>The parsed superblock used for metadata inspection. <para>用于元数据检视的已解析超级块。</para></summary>
    internal F2fsSuperblock Superblock => _superblock;

    /// <summary>The active checkpoint selected by the parser. <para>解析器选定的当前活动检查点。</para></summary>
    internal F2fsCheckpoint Checkpoint => _checkpoint;

    /// <summary>
    /// Filesystem block size in bytes.
    /// <para>文件系统块大小（字节）。</para>
    /// </summary>
    /// <value>Always <c>4096</c>; initialization fails for any other superblock value.
    /// <para>恒为 <c>4096</c>；超级块声明其他值时初始化失败。</para></value>
    public long BlockSize => _blockSize;

    /// <summary>
    /// Segment size in bytes.
    /// <para>段大小（字节）。</para>
    /// </summary>
    /// <value>Block size multiplied by the validated power-of-two blocks-per-segment count.
    /// <para>块大小乘以已校验为 2 的幂的每段块数。</para></value>
    public long SegmentSize => (long)_blockSize * _blocksPerSeg;

    /// <summary>
    /// Total block count declared by the superblock.
    /// <para>超级块声明的总块数。</para>
    /// </summary>
    /// <value>The raw i_total_blocks value; the image is verified to contain at least that many blocks.
    /// <para>原始 i_total_blocks 值；镜像已验证至少包含这么多块。</para></value>
    public ulong BlockCount => _superblock.BlockCount;

    /// <summary>
    /// Count of valid inodes.
    /// <para>有效 inode 数量。</para>
    /// </summary>
    /// <value>The valid inode counter read from the selected checkpoint.
    /// <para>从所选 checkpoint 读取的有效 inode 计数。</para></value>
    public uint InodeCount => _checkpoint.ValidInodeCount;

    /// <summary>
    /// Volume label stored in the superblock.
    /// <para>超级块中存储的卷标。</para>
    /// </summary>
    /// <value>The decoded NUL-trimmed volume name; empty when the superblock carries none.
    /// <para>解码并去除 NUL 后的卷标；超级块未填写时为空字符串。</para></value>
    public string VolumeName => _superblock.VolumeName;

    /// <summary>
    /// Inode number of the filesystem root directory.
    /// <para>根目录的 inode 号。</para>
    /// </summary>
    /// <value>The superblock root inode, validated to be above the reserved node range.
    /// <para>来自超级块的根 inode，已校验高于保留节点区间。</para></value>
    public uint RootIno => _superblock.RootIno;

    /// <summary>
    /// Number of non-directory entries discovered so far.
    /// <para>迄今已发现的目录条目外的条目数。</para>
    /// </summary>
    /// <value>Files, special nodes and symlinks in the entry table; <c>0</c> until the first directory walk
    /// (for example <see cref="ListFiles"/>) populates it.
    /// <para>条目表中的文件、特殊节点与符号链接；首次目录遍历（例如 <see cref="ListFiles"/>）填充之前为 <c>0</c>。</para></value>
    public int FileCount => _entries.Values.Count(static e => e.Kind != F2fsEntryKind.Directory);

    /// <summary>
    /// Number of directory entries discovered so far.
    /// <para>迄今已发现的目录条目数。</para>
    /// </summary>
    /// <value>Directories in the entry table, excluding the root inode itself; <c>0</c> before the
    /// first directory walk.
    /// <para>条目表中的目录，不含根 inode 本身；首次目录遍历之前为 <c>0</c>。</para></value>
    public int DirectoryCount => _entries.Values.Count(static e => e.Kind == F2fsEntryKind.Directory);

    private void Initialize()
    {
        _readCancellation.ThrowIfCancellationRequested();
        _imageSize = _stream.Length;
        if (_stream.Position != 0)
        {
            _stream.Position = 0;
        }

        _superblock = F2fsSuperblock.FromBytes(
            ReadBytes(F2fsSuperblock.SuperblockOffset, F2fsSuperblock.SuperblockSize, "Superblock"));
        ValidateSuperblockSupport();
        _blockSize = _superblock.BlockSize;
        if (_blockSize != F2fsNode.NodeSize)
        {
            throw new FileSystemUnsupportedFeatureException($"Unsupported F2FS block size {_blockSize} (only 4096 is supported).");
        }

        if (_superblock.SectorSize != 512 || _superblock.SectorsPerBlock != _blockSize / 512)
        {
            throw new FileSystemCorruptedException("F2FS superblock sector geometry is inconsistent with a 4096-byte block.");
        }

        _blocksPerSeg = _superblock.BlocksPerSeg;
        if (_blocksPerSeg <= 0 || !IsPowerOfTwo(_blocksPerSeg))
        {
            throw new FileSystemCorruptedException($"Invalid F2FS blocks-per-segment {_blocksPerSeg}.");
        }

        if (_superblock.SegmentCount == 0
            || _superblock.SegmentCountMain == 0
            || _superblock.Segment0Blkaddr == 0
            || _superblock.CpBlkaddr < _superblock.Segment0Blkaddr
            || _superblock.SitBlkaddr <= _superblock.CpBlkaddr
            || _superblock.NatBlkaddr <= _superblock.SitBlkaddr
            || _superblock.SsaBlkaddr <= _superblock.NatBlkaddr
            || _superblock.MainBlkaddr <= _superblock.SsaBlkaddr
            || _superblock.RootIno < F2fsNode.ReservedNodeCount)
        {
            throw new FileSystemCorruptedException("F2FS superblock metadata-area layout is inconsistent.");
        }

        if (_superblock.SegmentCountSit == 0 || (_superblock.SegmentCountSit & 1) != 0
            || _superblock.SegmentCountNat == 0 || (_superblock.SegmentCountNat & 1) != 0)
        {
            throw new FileSystemCorruptedException("F2FS SIT or NAT segment count is not a positive even number.");
        }

        var declaredImageBlocks = checked((ulong)_superblock.SegmentCount * (ulong)_blocksPerSeg + _superblock.Segment0Blkaddr);
        var declaredImageSize = checked(declaredImageBlocks * (ulong)_blockSize);
        if ((ulong)_imageSize < declaredImageSize)
        {
            throw new FileSystemCorruptedException(
                $"F2FS image is truncated: {_imageSize} bytes, but the superblock declares {declaredImageSize} bytes.");
        }

        var mainEnd = checked((ulong)_superblock.MainBlkaddr + (ulong)_superblock.SegmentCountMain * (ulong)_blocksPerSeg);
        var imageBlocks = (ulong)(_imageSize / _blockSize);
        _dataBlockEnd = Math.Min(mainEnd, Math.Min(_superblock.BlockCount, imageBlocks));
        if (_dataBlockEnd <= _superblock.MainBlkaddr)
        {
            throw new FileSystemCorruptedException("F2FS main area has no addressable blocks inside the image.");
        }

        _checkpoint = ReadCheckpoint();
        if (_checkpoint.ValidNodeCount == 0 && _checkpoint.ValidInodeCount == 0)
        {
            throw new FileSystemCorruptedException("F2FS checkpoint reports an empty filesystem.");
        }

        ValidateSuperblockChecksum();
    }

    private void ValidateSuperblockSupport()
    {
        var feature = _superblock.Feature;
        if ((feature & F2fsSuperblock.FeatureBlkZoned) != 0)
        {
            throw new FileSystemUnsupportedFeatureException("F2FS zoned block device layout is not supported.");
        }

        if ((feature & F2fsSuperblock.FeatureDeviceAlias) != 0)
        {
            throw new FileSystemUnsupportedFeatureException("F2FS device aliasing is not supported.");
        }

        var unsupported = feature & ~SupportedFeatureMask;
        if (unsupported != 0)
        {
            throw new FileSystemUnsupportedFeatureException($"F2FS image declares unsupported feature bits 0x{unsupported:X8}.");
        }

        for (var i = 1; i < F2fsSuperblock.MaxDevices; i++)
        {
            var path = i < _superblock.DevicePaths.Length ? _superblock.DevicePaths[i] : string.Empty;
            var segments = i < _superblock.DeviceSegmentCounts.Length ? _superblock.DeviceSegmentCounts[i] : 0;
            if (path.Length != 0 || segments != 0)
            {
                throw new FileSystemUnsupportedFeatureException("F2FS multi-device images are not supported.");
            }
        }
    }

    private void ValidateSuperblockChecksum()
    {
        var raw = ReadBytes(F2fsSuperblock.SuperblockOffset, F2fsSuperblock.SuperblockSize, "Superblock CRC");
        var storedCrc = BinaryPrimitives.ReadUInt32LittleEndian(raw.AsSpan(F2fsSuperblock.SuperblockSize - 4, 4));
        if (storedCrc == 0)
        {
            return;
        }

        var computed = ComputeCrc32(F2fsSuperblock.Magic, raw.AsSpan(0, F2fsSuperblock.SuperblockSize - 4));
        if (computed != storedCrc)
        {
            throw new FileSystemCorruptedException($"F2FS superblock CRC mismatch: stored=0x{storedCrc:X8}, computed=0x{computed:X8}.");
        }
    }

    private static uint ComputeCrc32(uint crc, ReadOnlySpan<byte> data) => Crc32Register.Compute(data, crc);

    /// <summary>
    /// Walks the directory tree from the root inode and returns all entries (files, directories, symlinks and special nodes) with their relative paths.
    /// <para>从根 inode 遍历目录树，返回所有条目（文件、目录、符号链接与特殊节点）及其相对路径。</para>
    /// </summary>
    /// <returns>A snapshot list of every walked entry; the root directory itself is not included
    /// until <see cref="ListEntriesWithRoot"/> is used. Repeated calls return the same cached walk.
    /// <para>全部已遍历条目的快照列表；不含根目录本身（需根节点请用 <see cref="ListEntriesWithRoot"/>）。重复调用复用同一份遍历缓存。</para></returns>
    /// <exception cref="FileSystemCorruptedException">The directory tree contains a cycle, an out-of-bounds
    /// block address, a dentry layout that exceeds the format limits, or the walk exceeds its entry or path budget.
    /// <para>目录树存在环、越界块地址、dentry 布局超出格式限制，或遍历超出条目或路径预算。</para></exception>
    /// <exception cref="FileSystemUnsupportedFeatureException">An inode carries an encrypted, verified, casefolded or unknown compression attribute.
    /// <para>某个 inode 携带加密、校验、casefold 或未知压缩算法属性。</para></exception>
    public IReadOnlyList<F2fsFileEntry> ListFiles()
    {
        _readCancellation.ThrowIfCancellationRequested();
        if (!_walked)
        {
            if (_orphanInodes.Contains(_superblock.RootIno))
            {
                throw new FileSystemCorruptedException("F2FS root inode is listed as an orphan.");
            }

            var root = ReadInode(_superblock.RootIno);
            if (!root.IsDirectory)
            {
                throw new FileSystemCorruptedException("F2FS root inode is not a directory.");
            }

            ValidateInodeSupport(".", root, ReadXattrs(_superblock.RootIno, root));
            var visited = new HashSet<uint>();
            WalkDirectory(_superblock.RootIno, string.Empty, visited, 0);
            _walked = true;
        }

        return [.. _entries.Values];
    }

    /// <summary>Includes root inode metadata without changing the file-browser listing contract.
    /// <para>附带根 inode 元数据，且不改变文件浏览器列表约定。</para></summary>
    /// <returns>A list whose first element is the root entry under the path <c>"."</c>, followed by
    /// all entries from <see cref="ListFiles"/>.
    /// <para>首个元素为路径 <c>"."</c> 的根条目，其后依次是 <see cref="ListFiles"/> 的全部条目。</para></returns>
    /// <exception cref="FileSystemCorruptedException">The root inode or the directory walk is structurally invalid.
    /// <para>根 inode 或目录遍历存在结构错误。</para></exception>
    public IReadOnlyList<F2fsFileEntry> ListEntriesWithRoot()
    {
        var entries = ListFiles();
        var root = ReadInode(_superblock.RootIno);
        return [new F2fsFileEntry(".", (long)root.Size, _superblock.RootIno, F2fsEntryKind.Directory, Uid: root.Uid, Gid: root.Gid, Mode: root.Mode, Xattrs: ReadXattrs(_superblock.RootIno, root), Flags: root.Flags) { Metadata = root.Metadata }, .. entries];
    }

    /// <summary>Reads the compression algorithms actually referenced by compressed file inodes. <para>读取压缩文件 inode 实际引用的压缩算法。</para></summary>
    internal IReadOnlySet<CompressionAlgorithm> ReadCompressionAlgorithms()
    {
        var algorithms = new HashSet<CompressionAlgorithm>();
        foreach (var entry in ListFiles())
        {
            if ((entry.Flags & F2fsInode.ComprFlag) == 0)
            {
                continue;
            }

            algorithms.Add(MapCompressAlgorithm(ReadInode(entry.Inode).CompressAlgorithm));
        }

        return algorithms;
    }

    /// <summary>Writes the full content of the file at path to output, zero-filling sparse holes; symlinks output their target bytes.
    /// <para>将 path 处文件的完整内容写入 output，稀疏洞补零；符号链接输出其目标字节。</para></summary>
    /// <param name="path">Image-relative path exactly as reported by <see cref="ListFiles"/>; matching is case-sensitive.
    /// <para>与 <see cref="ListFiles"/> 报告一致的镜像内相对路径；区分大小写。</para></param>
    /// <param name="output">Writable destination stream; its current position is used and advanced, and it is not closed by this call.
    /// <para>可写目标流；从当前 Position 写入并前移，本调用不关闭该流。</para></param>
    /// <exception cref="ArgumentException"><paramref name="path"/> is <see langword="null"/>, empty, or not a normalized image-relative path.
    /// <para><paramref name="path"/> 为 <see langword="null"/>、空字符串，或不是规范的镜像内相对路径。</para></exception>
    /// <exception cref="ArgumentNullException"><paramref name="output"/> is <see langword="null"/>.
    /// <para><paramref name="output"/> 为 <see langword="null"/>。</para></exception>
    /// <exception cref="FileNotFoundException">No entry with that path exists in the image.
    /// <para>镜像内不存在该路径的条目。</para></exception>
    /// <exception cref="InvalidOperationException"><paramref name="path"/> names a directory.
    /// <para><paramref name="path"/> 指向目录。</para></exception>
    /// <exception cref="FileSystemCorruptedException">The file's node chain, compression clusters or block addresses are corrupt, or its size exceeds <see cref="MaximumOutputBytes"/>.
    /// <para>文件的节点链、压缩簇或块地址已损坏，或其大小超过 <see cref="MaximumOutputBytes"/>。</para></exception>
    public void ReadFile(string path, Stream output)
        => ReadFile(path, output, CancellationToken.None);

    /// <summary>Writes the full content of one file while honoring an additional cancellation token.
    /// <para>在额外的取消令牌下写出单个文件的完整内容。</para></summary>
    /// <param name="path">Image-relative path exactly as reported by <see cref="ListFiles"/>; matching is case-sensitive.
    /// <para>与 <see cref="ListFiles"/> 报告一致的镜像内相对路径；区分大小写。</para></param>
    /// <param name="output">Writable destination stream; its current position is used and advanced, and it is not closed by this call.
    /// <para>可写目标流；从当前 Position 写入并前移，本调用不关闭该流。</para></param>
    /// <param name="cancellationToken">Stops block, cluster and write work; cancellation leaves whatever bytes were already written.
    /// <para>中止块、簇与写入工作；取消时已写出的字节保留。</para></param>
    /// <exception cref="ArgumentException"><paramref name="path"/> is <see langword="null"/>, empty, or not a normalized image-relative path.
    /// <para><paramref name="path"/> 为 <see langword="null"/>、空字符串，或不是规范的镜像内相对路径。</para></exception>
    /// <exception cref="ArgumentNullException"><paramref name="output"/> is <see langword="null"/>.
    /// <para><paramref name="output"/> 为 <see langword="null"/>。</para></exception>
    /// <exception cref="FileNotFoundException">No entry with that path exists in the image.
    /// <para>镜像内不存在该路径的条目。</para></exception>
    /// <exception cref="InvalidOperationException"><paramref name="path"/> names a directory.
    /// <para><paramref name="path"/> 指向目录。</para></exception>
    /// <exception cref="OperationCanceledException">The parser token or <paramref name="cancellationToken"/> was cancelled.
    /// <para>解析器令牌或 <paramref name="cancellationToken"/> 被取消。</para></exception>
    /// <exception cref="FileSystemCorruptedException">The file's node chain, compression clusters or block addresses are corrupt, or its size exceeds <see cref="MaximumOutputBytes"/>.
    /// <para>文件的节点链、压缩簇或块地址已损坏，或其大小超过 <see cref="MaximumOutputBytes"/>。</para></exception>
    public void ReadFile(string path, Stream output, CancellationToken cancellationToken)
    {
        ArgumentNullException.ThrowIfNull(output);
        using var linked = LinkTokens(_readCancellation, cancellationToken, out var token);
        token.ThrowIfCancellationRequested();
        var entry = FindEntry(path, token);
        if (entry.Kind == F2fsEntryKind.Directory)
        {
            throw new InvalidOperationException($"Cannot read a directory as a file: '{path}'.");
        }

        ValidateContentSupport(entry.Path, entry.Xattrs);
        var inode = ReadInode(entry.Inode);
        WriteFileData(entry.Inode, inode, output, token);
    }

    /// <summary>
    /// Releases resources owned by this instance.
    /// <para>释放此实例持有的资源。</para>
    /// </summary>
    public void Dispose()
    {
        _stream.Dispose();
        GC.SuppressFinalize(this);
    }

    private static bool IsPowerOfTwo(int value) => value > 0 && (value & (value - 1)) == 0;

    private static CancellationTokenSource? LinkTokens(CancellationToken first, CancellationToken second, out CancellationToken effective)
    {
        if (!first.CanBeCanceled)
        {
            effective = second;
            return null;
        }

        if (!second.CanBeCanceled || first == second)
        {
            effective = first;
            return null;
        }

        var source = CancellationTokenSource.CreateLinkedTokenSource(first, second);
        effective = source.Token;
        return source;
    }

    private F2fsFileEntry FindEntry(string path, CancellationToken cancellationToken)
    {
        ArgumentException.ThrowIfNullOrEmpty(path);
        if (path.Contains('\0') || path.StartsWith('/'))
        {
            throw new ArgumentException("F2FS entry path must be a normalized image-relative path.", nameof(path));
        }

        foreach (var part in path.Split('/'))
        {
            if (part is "" or "." or "..")
            {
                throw new ArgumentException("F2FS entry path must be a normalized image-relative path.", nameof(path));
            }
        }

        cancellationToken.ThrowIfCancellationRequested();
        ListFiles();
        cancellationToken.ThrowIfCancellationRequested();
        if (!_entries.TryGetValue(path, out var entry))
        {
            throw new FileNotFoundException($"No such file in F2FS image: '{path}'.", path);
        }

        return entry;
    }

    private void WalkDirectory(uint ino, string prefix, HashSet<uint> visited, int depth)
    {
        _readCancellation.ThrowIfCancellationRequested();
        if (depth > MaxDirectoryDepth)
        {
            throw new FileSystemCorruptedException($"F2FS directory tree exceeds the maximum depth of {MaxDirectoryDepth}.");
        }

        if (!visited.Add(ino))
        {
            throw new FileSystemCorruptedException($"Directory cycle detected at inode {ino}.");
        }

        var inode = ReadInode(ino);
        if (!inode.IsDirectory)
        {
            return;
        }

        foreach (var entry in ReadDirectory(ino, inode))
        {
            _readCancellation.ThrowIfCancellationRequested();
            if (entry.Name is "." or ".." || entry.Name.Length == 0)
            {
                continue;
            }

            if (!IsSafeName(entry.Name))
            {
                continue;
            }

            var childPath = prefix.Length == 0 ? entry.Name : prefix + "/" + entry.Name;
            var entryLimit = Math.Min(_maximumEntries, HardMaxEntries);
            var pathLimit = Math.Min(_maximumPathCharacters, HardMaxPathCharacters);
            if (_visitedEntries >= entryLimit || childPath.Length > pathLimit - _pathCharacters)
            {
                throw new FileSystemCorruptedException("F2FS directory enumeration exceeds its entry or path budget.");
            }

            _visitedEntries++;
            _pathCharacters += childPath.Length;
            if (_orphanInodes.Contains(entry.Ino))
            {
                throw new FileSystemCorruptedException($"F2FS directory entry '{childPath}' references orphan inode {entry.Ino}.");
            }

            var childInode = ReadInode(entry.Ino);
            var xattrs = ReadXattrs(entry.Ino, childInode);
            ValidateInodeSupport(childPath, childInode, xattrs);
            var kind = ClassifyKind(entry.FileType, childInode, childPath);
            var symlinkTarget = kind == F2fsEntryKind.Symlink ? ReadSymlinkTarget(entry.Ino, childInode, _readCancellation) : null;
            var deviceId = 0u;
            if (childInode.IsCharacterDevice || childInode.IsBlockDevice)
            {
                var word = childInode.ExtraIsizeWords;
                if (word + 1 >= F2fsNode.DefAddrsPerInode || childInode.Addr.Length < F2fsNode.DefAddrsPerInode)
                {
                    throw new FileSystemCorruptedException($"Special inode {entry.Ino} has no room for its device number.");
                }

                deviceId = childInode.Addr[word] != 0 ? childInode.Addr[word] : childInode.Addr[word + 1];
            }

            _entries[childPath] = new F2fsFileEntry(childPath, (long)childInode.Size, entry.Ino, kind, symlinkTarget, childInode.Uid, childInode.Gid, childInode.Mode, xattrs, deviceId, childInode.Flags) { Metadata = childInode.Metadata };
            if (kind == F2fsEntryKind.Directory)
            {
                WalkDirectory(entry.Ino, childPath, visited, depth + 1);
            }
        }
    }

    private void ValidateInodeSupport(string path, F2fsInode inode, IReadOnlyDictionary<string, byte[]> xattrs)
    {
        _ = xattrs;
        if ((inode.Flags & DeviceAliasInodeFlag) != 0)
        {
            throw new FileSystemUnsupportedFeatureException($"F2FS entry '{path}' is a device alias, which is not supported.");
        }

        if (inode.IsCompressed)
        {
            if (!inode.IsRegularFile)
            {
                throw new FileSystemCorruptedException($"F2FS entry '{path}' carries compression attributes on a non-regular inode.");
            }

            _ = MapCompressAlgorithm(inode.CompressAlgorithm);
        }
    }

    private static void ValidateContentSupport(string path, IReadOnlyDictionary<string, byte[]>? xattrs)
    {
        if (xattrs is null)
        {
            return;
        }

        foreach (var name in xattrs.Keys)
        {
            if (name.StartsWith("encryption.", StringComparison.Ordinal))
            {
                throw new FileSystemUnsupportedFeatureException($"F2FS entry '{path}' is encrypted; its content cannot be decrypted.");
            }

            if (name.StartsWith("f2fs.index11.", StringComparison.Ordinal))
            {
                throw new FileSystemUnsupportedFeatureException($"F2FS entry '{path}' carries fs-verity metadata; its content cannot be verified.");
            }
        }
    }

    private static F2fsEntryKind ClassifyKind(byte fileType, F2fsInode inode, string path)
    {
        _ = path;
        var type = (ushort)(inode.Mode & InodeTypeBits.FormatMask);
        if (type != 0)
        {
            return type == InodeTypeBits.Directory ? F2fsEntryKind.Directory
                : type == InodeTypeBits.SymbolicLink ? F2fsEntryKind.Symlink
                : F2fsEntryKind.File;
        }

        return fileType switch
        {
            F2fsDirectoryEntry.TypeRegularFile => F2fsEntryKind.File,
            F2fsDirectoryEntry.TypeDirectory => F2fsEntryKind.Directory,
            F2fsDirectoryEntry.TypeSymlink => F2fsEntryKind.Symlink,
            _ => F2fsEntryKind.File,
        };
    }

    private static bool IsSafeName(string name)
        => !name.Contains('/') && !name.Contains('\0') && name != "." && name != "..";

    private string? ReadSymlinkTarget(uint nid, F2fsInode inode, CancellationToken cancellationToken)
    {
        if (inode.Size > MaxSymlinkBytes)
        {
            throw new FileSystemCorruptedException($"F2FS symlink inode {nid} target size {inode.Size} exceeds the {MaxSymlinkBytes}-byte limit.");
        }

        using var output = new MemoryStream();
        WriteFileData(nid, inode, output, cancellationToken);
        try
        {
            return Extraction.PortableExtractionPaths.NameEncoding.GetString(output.GetBuffer().AsSpan(0, (int)output.Length));
        }
        catch (DecoderFallbackException)
        {
            throw new FileSystemCorruptedException($"F2FS symlink inode {nid} target is not valid UTF-8.");
        }
    }

    private List<F2fsDirectoryEntry> ReadDirectory(uint ino, F2fsInode inode)
    {
        if (inode.HasInlineDentry)
        {
            var inlineData = inode.MaxInlineData;
            var inlineSlots = inlineData * 8 / ((F2fsDirectoryEntry.DirectoryEntrySize + F2fsDirectoryEntry.SlotLength) * 8 + 1);
            var inlineBitmapSize = (inlineSlots + 7) / 8;
            var inlineReserved = inlineData - (F2fsDirectoryEntry.DirectoryEntrySize + F2fsDirectoryEntry.SlotLength) * inlineSlots - inlineBitmapSize;
            if (inlineSlots <= 0
                || inlineBitmapSize < 0
                || inlineReserved < 0
                || inode.InlineDataOffset < 0
                || inode.InlineDataOffset > F2fsNode.InodeEndOffset
                || inlineData < 0
                || inlineData > F2fsNode.InodeEndOffset - inode.InlineDataOffset)
            {
                throw new FileSystemCorruptedException("F2FS inline directory layout exceeds the inode bounds.");
            }

            var node = ReadInodeNode(ino);
            var area = node.AsSpan(inode.InlineDataOffset, inlineData);
            return F2fsDirectoryEntry.ParseArea(area, inlineBitmapSize, inlineReserved, inlineSlots, inlineData);
        }

        var dataLength = (long)inode.Size;
        if (inode.Size > MaxDirectoryDataSize || dataLength < 0)
        {
            throw new FileSystemCorruptedException(
                $"Directory data size {inode.Size} exceeds the limit of {MaxDirectoryDataSize} bytes.");
        }

        var blockCount = (uint)((dataLength + _blockSize - 1) / _blockSize);
        var result = new List<F2fsDirectoryEntry>();
        var blockBuffer = ArrayPool<byte>.Shared.Rent(_blockSize);
        try
        {
            var remaining = dataLength;
            for (var logical = 0u; logical < blockCount && remaining > 0; logical++)
            {
                _readCancellation.ThrowIfCancellationRequested();
                var physical = MapBlock(inode, logical);
                blockBuffer.AsSpan(0, _blockSize).Clear();
                if (physical is not null)
                {
                    if (physical == F2fsNode.CompressAddr)
                    {
                        throw new FileSystemCorruptedException($"Directory inode {ino} maps logical block {logical} to a compression marker.");
                    }

                    if (physical != F2fsNode.NewAddr)
                    {
                        ValidateDataBlock(physical.Value, $"Directory inode {ino} block {logical}");
                        ReadBlockTo((ulong)physical.Value, blockBuffer, _blockSize);
                    }
                }

                var blockLength = (int)Math.Min(_blockSize, remaining);
                result.AddRange(F2fsDirectoryEntry.ParseArea(blockBuffer.AsSpan(0, blockLength), F2fsDirectoryEntry.BitmapSize, F2fsDirectoryEntry.ReservedSize, F2fsDirectoryEntry.SlotsPerBlock, F2fsNode.NodeSize));
                if (result.Count > HardMaxEntries)
                {
                    throw new FileSystemCorruptedException("F2FS directory exceeds the supported entry limit.");
                }

                remaining -= blockLength;
            }
        }
        finally
        {
            ArrayPool<byte>.Shared.Return(blockBuffer);
        }

        return result;
    }

    private F2fsCheckpoint ReadCheckpoint()
    {
        var first = TryReadCheckpointPack(_superblock.CpBlkaddr, out var firstCrc);
        var secondBlock = checked((ulong)_superblock.CpBlkaddr + (ulong)_blocksPerSeg);
        var second = TryReadCheckpointPack(secondBlock, out var secondCrc);
        var useSecond = second is not null && (first is null || IsNewerVersion(second.CheckpointVer, first.CheckpointVer));
        var checkpoint = (useSecond ? second : first) ?? throw new FileSystemCorruptedException("Neither F2FS checkpoint pack is valid.");
        _checkpointBlock = useSecond ? secondBlock : _superblock.CpBlkaddr;
        _checkpointCrc = useSecond ? secondCrc : firstCrc;

        if ((checkpoint.CkptFlags & (F2fsCheckpoint.FlagError | F2fsCheckpoint.FlagFsckNeeded)) != 0)
        {
            throw new FileSystemCorruptedException("F2FS checkpoint records an error or requires fsck before reading.");
        }

        if ((checkpoint.CkptFlags & F2fsCheckpoint.FlagDisabled) != 0)
        {
            throw new FileSystemUnsupportedFeatureException("F2FS checkpointing is disabled in this image, so its state cannot be trusted.");
        }

        if ((checkpoint.CkptFlags & F2fsCheckpoint.FlagResizeFs) != 0)
        {
            throw new FileSystemUnsupportedFeatureException("F2FS checkpoint reports an interrupted resize that requires recovery.");
        }

        if (_superblock.CpPayload >= (uint)_blocksPerSeg - 2
            || checkpoint.CpPackTotalBlockCount <= 2
            || checkpoint.CpPackTotalBlockCount > (uint)_blocksPerSeg
            || checkpoint.CpPackStartSum <= _superblock.CpPayload
            || checkpoint.CpPackStartSum >= checkpoint.CpPackTotalBlockCount - 1)
        {
            throw new FileSystemCorruptedException("Invalid F2FS checkpoint payload, summary or pack range.");
        }

        ValidateCheckpointCurrentSegments(checkpoint);

        var expectedSitBytes = checked(((ulong)_superblock.SegmentCountSit / 2) * (ulong)_blocksPerSeg / 8);
        var expectedNatBytes = checked(((ulong)_superblock.SegmentCountNat / 2) * (ulong)_blocksPerSeg / 8);
        if (expectedNatBytes == 0 || expectedNatBytes > int.MaxValue || expectedSitBytes > int.MaxValue
            || checkpoint.SitVerBitmapBytesize != expectedSitBytes
            || checkpoint.NatVerBitmapBytesize != expectedNatBytes)
        {
            throw new FileSystemCorruptedException("F2FS checkpoint version bitmap sizes do not match the metadata segments.");
        }

        int bitmapOffset;
        if ((checkpoint.CkptFlags & F2fsCheckpoint.FlagLargeNatBitmap) != 0)
        {
            bitmapOffset = checked(checkpoint.VersionBitmapOffset + (checkpoint.ChecksumOffset == checkpoint.VersionBitmapOffset ? 4 : 0));
        }
        else if (_superblock.CpPayload == 0)
        {
            bitmapOffset = checked(checkpoint.VersionBitmapOffset + (int)checkpoint.SitVerBitmapBytesize);
        }
        else
        {
            bitmapOffset = checkpoint.VersionBitmapOffset;
        }

        var payloadBytes = checked((long)(_superblock.CpPayload + 1) * _blockSize);
        if (bitmapOffset > payloadBytes
            || checkpoint.NatVerBitmapBytesize > payloadBytes - bitmapOffset)
        {
            throw new FileSystemCorruptedException("F2FS NAT version bitmap exceeds the checkpoint payload.");
        }

        _natVersionBitmap = ReadBytes(checked((long)_checkpointBlock * _blockSize + bitmapOffset), checked((int)checkpoint.NatVerBitmapBytesize), "NAT version bitmap");
        ReadNatJournal(checkpoint);
        ReadOrphanBlocks(checkpoint);
        ValidateDirtyCheckpointRecovery(checkpoint);
        return checkpoint;
    }

    private void ValidateCheckpointCurrentSegments(F2fsCheckpoint checkpoint)
    {
        if (checkpoint.CurDataSegno.Length < 3 || checkpoint.CurDataBlkoff.Length < 3
            || checkpoint.CurNodeSegno.Length < 3 || checkpoint.CurNodeBlkoff.Length < 3)
        {
            throw new FileSystemCorruptedException("F2FS checkpoint current-segment arrays are incomplete.");
        }

        for (var i = 0; i < 3; i++)
        {
            if (checkpoint.CurDataSegno[i] >= _superblock.SegmentCountMain
                || checkpoint.CurDataBlkoff[i] >= _blocksPerSeg
                || checkpoint.CurNodeSegno[i] >= _superblock.SegmentCountMain
                || checkpoint.CurNodeBlkoff[i] >= _blocksPerSeg)
            {
                throw new FileSystemCorruptedException("F2FS checkpoint current-segment position lies outside the main area.");
            }
        }
    }

    private void ReadNatJournal(F2fsCheckpoint checkpoint)
    {
        _natJournal.Clear();
        var summary = ReadBlockChecked(_checkpointBlock + checkpoint.CpPackStartSum, "Checkpoint summary block");
        var journalOffset = (checkpoint.CkptFlags & F2fsCheckpoint.FlagCompactSum) != 0 ? 0 : 512 * 7;
        if (journalOffset > _blockSize - 2)
        {
            throw new FileSystemCorruptedException("F2FS checkpoint summary journal offset exceeds the block.");
        }

        var count = BinaryPrimitives.ReadUInt16LittleEndian(summary.AsSpan(journalOffset));
        const int maxJournalEntries = 38;
        if (count > maxJournalEntries || journalOffset + 2 + count * 13 > _blockSize)
        {
            throw new FileSystemCorruptedException("F2FS NAT journal exceeds the summary block.");
        }

        var maxNid = MaxNid;
        for (var i = 0; i < count; i++)
        {
            var entry = summary.AsSpan(journalOffset + 2 + i * 13, 13);
            var nid = BinaryPrimitives.ReadUInt32LittleEndian(entry);
            var blockAddress = BinaryPrimitives.ReadUInt32LittleEndian(entry[9..]);
            if (nid < F2fsNode.ReservedNodeCount || nid >= maxNid)
            {
                throw new FileSystemCorruptedException($"F2FS NAT journal entry {nid} lies outside the NAT area.");
            }

            if (blockAddress != 0 && (blockAddress < _superblock.MainBlkaddr || blockAddress >= _dataBlockEnd))
            {
                throw new FileSystemCorruptedException($"F2FS NAT journal entry for nid {nid} points outside the main area.");
            }

            if (!_natJournal.TryAdd(nid, blockAddress))
            {
                throw new FileSystemCorruptedException("Duplicate F2FS NAT journal entry.");
            }
        }
    }

    private void ReadOrphanBlocks(F2fsCheckpoint checkpoint)
    {
        _orphanInodes.Clear();
        if ((checkpoint.CkptFlags & F2fsCheckpoint.FlagOrphanPresent) == 0)
        {
            return;
        }

        var orphanBlockCount = checkpoint.CpPackStartSum - 1 - _superblock.CpPayload;
        if (orphanBlockCount == 0 || orphanBlockCount > checkpoint.CpPackTotalBlockCount)
        {
            throw new FileSystemCorruptedException("F2FS orphan block range is inconsistent with the checkpoint pack.");
        }

        var start = checked(_checkpointBlock + 1 + _superblock.CpPayload);
        var maxNid = MaxNid;
        for (var i = 0u; i < orphanBlockCount; i++)
        {
            var block = ReadBlockChecked(start + i, "Orphan inode block");
            var entryCount = BinaryPrimitives.ReadUInt32LittleEndian(block.AsSpan(OrphanFooterOffset + 8));
            if (entryCount > OrphanEntriesPerBlock)
            {
                throw new FileSystemCorruptedException("F2FS orphan block entry count exceeds its block.");
            }

            for (var j = 0u; j < entryCount; j++)
            {
                var ino = BinaryPrimitives.ReadUInt32LittleEndian(block.AsSpan((int)j * 4));
                if (ino < F2fsNode.ReservedNodeCount || ino >= maxNid)
                {
                    throw new FileSystemCorruptedException($"F2FS orphan inode {ino} lies outside the NAT area.");
                }

                if (!_orphanInodes.Add(ino))
                {
                    throw new FileSystemCorruptedException($"Duplicate F2FS orphan inode {ino}.");
                }
            }
        }

        if (_orphanInodes.Contains(_superblock.RootIno))
        {
            throw new FileSystemCorruptedException("F2FS root inode is listed in the orphan blocks.");
        }
    }

    private void ValidateDirtyCheckpointRecovery(F2fsCheckpoint checkpoint)
    {
        if ((checkpoint.CkptFlags & F2fsCheckpoint.FlagUnmount) != 0)
        {
            return;
        }

        var warmSegno = checkpoint.CurNodeSegno[1];
        var warmBlkoff = checkpoint.CurNodeBlkoff[1];
        var current = checked((ulong)_superblock.MainBlkaddr + (ulong)warmSegno * (ulong)_blocksPerSeg + warmBlkoff);
        var visited = new HashSet<ulong>();
        for (var step = 0; step < MaxRecoveryNodes; step++)
        {
            _readCancellation.ThrowIfCancellationRequested();
            if (current < _superblock.MainBlkaddr || current >= _dataBlockEnd)
            {
                return;
            }

            if (!visited.Add(current))
            {
                throw new FileSystemCorruptedException("F2FS roll-forward node chain contains a loop.");
            }

            var block = ReadBlockChecked(current, "Roll-forward node");
            var footer = F2fsNodeFooter.FromBytes(block);
            if (!IsRecoverableNode(checkpoint, footer))
            {
                return;
            }

            if (footer.IsFsync)
            {
                throw new FileSystemUnsupportedFeatureException("F2FS checkpoint is not marked unmounted and carries fsync roll-forward data; read-only parsing refuses to choose a state.");
            }

            if (footer.NextBlkaddr == 0)
            {
                return;
            }

            current = footer.NextBlkaddr;
        }

        throw new FileSystemCorruptedException("F2FS roll-forward node chain exceeds the scan limit.");
    }

    private bool IsRecoverableNode(F2fsCheckpoint checkpoint, F2fsNodeFooter footer)
    {
        var version = checkpoint.CheckpointVer;
        if ((checkpoint.CkptFlags & F2fsCheckpoint.FlagNoCrcRecovery) != 0)
        {
            return (footer.CpVersion & 0xFFFF_FFFFUL) == (version & 0xFFFF_FFFFUL);
        }

        if ((checkpoint.CkptFlags & F2fsCheckpoint.FlagCrcRecovery) != 0)
        {
            version |= (ulong)_checkpointCrc << 32;
        }

        return footer.CpVersion == version;
    }

    private F2fsCheckpoint? TryReadCheckpointPack(ulong block, out uint storedCrc)
    {
        storedCrc = 0;
        try
        {
            var header = ReadBlockChecked(block, "Checkpoint pack header");
            if (!HasValidCheckpointChecksum(header))
            {
                return null;
            }

            var checkpoint = F2fsCheckpoint.FromBytes(header);
            if (checkpoint.CpPackTotalBlockCount <= 2 || checkpoint.CpPackTotalBlockCount > (uint)_blocksPerSeg)
            {
                return null;
            }

            storedCrc = BinaryPrimitives.ReadUInt32LittleEndian(header.AsSpan((int)checkpoint.ChecksumOffset, 4));
            var trailer = ReadBlockChecked(block + checkpoint.CpPackTotalBlockCount - 1, "Checkpoint pack trailer");
            return HasValidCheckpointChecksum(trailer) && BinaryPrimitives.ReadUInt64LittleEndian(trailer) == checkpoint.CheckpointVer ? checkpoint : null;
        }
        catch (Exception ex) when (ex is InvalidDataException or FileSystemException or EndOfStreamException or OverflowException)
        {
            return null;
        }
    }

    private static bool IsNewerVersion(ulong candidate, ulong current)
        => unchecked((long)(candidate - current)) > 0;

    private static bool HasValidCheckpointChecksum(ReadOnlySpan<byte> block)
    {
        var offset = BinaryPrimitives.ReadUInt32LittleEndian(block[164..]);
        if (offset is < 192 or > 4092)
        {
            return false;
        }

        var crc = ComputeCrc32(F2fsSuperblock.Magic, block[..(int)offset]);
        if (offset < 4092)
        {
            crc = ComputeCrc32(crc, block[((int)offset + 4)..]);
        }

        return crc == BinaryPrimitives.ReadUInt32LittleEndian(block[(int)offset..]);
    }

    private ulong MaxNid => checked((ulong)_natVersionBitmap.Length * 8 * (ulong)F2fsNode.NatEntryPerBlock);

    private Dictionary<string, byte[]> ReadXattrs(uint nid, F2fsInode inode)
    {
        using var attributes = new MemoryStream();
        if (inode.InlineXattrAddrs > 0)
        {
            var node = ReadInodeNode(nid);
            if (inode.InlineXattrOffset < 0 || inode.InlineXattrOffset + inode.InlineXattrAddrs * 4 > F2fsNode.NodeSize)
            {
                throw new FileSystemCorruptedException($"F2FS inode {nid} inline xattr region exceeds the node.");
            }

            attributes.Write(node.AsSpan(inode.InlineXattrOffset, inode.InlineXattrAddrs * 4));
        }

        if (inode.XattrNid != 0)
        {
            var node = ReadNodeBlockCached(inode.XattrNid, "xattr node");
            var footer = F2fsNodeFooter.FromBytes(node);
            if (footer.Nid != inode.XattrNid || footer.Ino != nid)
            {
                throw new FileSystemCorruptedException("Invalid F2FS xattr owner.");
            }

            attributes.Write(node.AsSpan(0, F2fsNode.NodeSize - 24));
        }

        return F2fsXattrs.Decode(attributes.GetBuffer().AsSpan(0, (int)attributes.Length));
    }

    private F2fsInode ReadInode(uint nid)
    {
        var node = ReadInodeNode(nid);
        return F2fsInode.FromBytes(node, (_superblock.Feature & F2fsSuperblock.FeatureFlexibleInlineXattr) != 0);
    }

    private byte[] ReadInodeNode(uint nid)
    {
        var blockAddress = ReadNatBlockAddress(nid);
        var node = ReadBlockChecked(blockAddress, $"Inode nid {nid}");
        var footer = F2fsNodeFooter.FromBytes(node);
        if (!footer.IsInode)
        {
            throw new FileSystemCorruptedException($"Node nid {nid} is not an inode node (nid={footer.Nid}, ino={footer.Ino}).");
        }

        return node;
    }

    private uint ReadNatBlockAddress(uint nid)
    {
        if (nid < F2fsNode.ReservedNodeCount)
        {
            throw new FileSystemCorruptedException($"Invalid reserved nid {nid}.");
        }

        if (!_natJournal.TryGetValue(nid, out var blockAddress))
        {
            var natBlockIndex = nid / F2fsNode.NatEntryPerBlock;
            if (natBlockIndex >= (ulong)_natVersionBitmap.Length * 8)
            {
                throw new FileSystemCorruptedException("F2FS nid exceeds the NAT area.");
            }

            var segOff = natBlockIndex / (uint)_blocksPerSeg;
            var inSeg = natBlockIndex % (uint)_blocksPerSeg;
            var secondCopy = (_natVersionBitmap[natBlockIndex / 8] & (0x80 >> (int)(natBlockIndex % 8))) != 0;
            var natBlockAddress = checked(_superblock.NatBlkaddr + segOff * (uint)_blocksPerSeg * 2 + inSeg + (secondCopy ? (uint)_blocksPerSeg : 0));
            if (!_natBlockCache.TryGetValue(natBlockIndex, out var natBlock))
            {
                natBlock = ReadBlockChecked(natBlockAddress, $"NAT block for nid {nid}");
                if (_natBlockCache.Count >= MaxCachedBlocks)
                {
                    _natBlockCache.Clear();
                }

                _natBlockCache[natBlockIndex] = natBlock;
            }

            var entryOffset = checked((int)(nid % F2fsNode.NatEntryPerBlock) * F2fsNode.NatEntrySize);
            blockAddress = BinaryPrimitives.ReadUInt32LittleEndian(natBlock.AsSpan(entryOffset + F2fsNode.NatEntryBlockOffset, 4));
        }

        if (blockAddress < _superblock.MainBlkaddr || blockAddress >= _dataBlockEnd)
        {
            throw new FileSystemCorruptedException($"NAT entry for nid {nid} is missing.");
        }

        return blockAddress;
    }

    private byte[] ReadNodeBlockCached(uint nid, string what)
    {
        lock (_streamLock)
        {
            if (_nodeBlockCache.TryGetValue(nid, out var cached))
            {
                return cached;
            }
        }

        var node = ReadBlockChecked(ReadNatBlockAddress(nid), what);
        lock (_streamLock)
        {
            if (_nodeBlockCache.Count >= MaxCachedBlocks)
            {
                _nodeBlockCache.Clear();
            }

            _nodeBlockCache[nid] = node;
        }

        return node;
    }

    internal long? MapBlock(F2fsInode inode, uint logicalBlock)
    {
        if (inode.Extent.Contains(logicalBlock))
        {
            return inode.Extent.Map(logicalBlock);
        }

        if (logicalBlock < inode.AddressCount)
        {
            var direct = inode.Addr[logicalBlock + inode.ExtraIsizeWords];
            return direct == 0 ? null : direct;
        }

        var x = (long)logicalBlock - inode.AddressCount;
        var addressesPerNode = inode.DataAddressesPerNode;
        if (x < addressesPerNode)
        {
            return ReadDnodeAddress(inode.Nid[0], (int)x, logicalBlock);
        }

        x -= addressesPerNode;
        if (x < addressesPerNode)
        {
            return ReadDnodeAddress(inode.Nid[1], (int)x, logicalBlock);
        }

        x -= addressesPerNode;
        var perIndirect = (long)F2fsNode.AddrsPerBlock * addressesPerNode;
        if (x < perIndirect)
        {
            var level1 = (int)(x / addressesPerNode);
            var level2 = (int)(x % addressesPerNode);
            return ReadIndirectAddress(inode.Nid[2], level1, level2, logicalBlock);
        }

        x -= perIndirect;
        if (x < perIndirect)
        {
            return ReadIndirectAddress(inode.Nid[3], (int)(x / addressesPerNode), (int)(x % addressesPerNode), logicalBlock);
        }

        x -= perIndirect;
        var perDoubleIndirect = perIndirect * F2fsNode.AddrsPerBlock;
        if (x < perDoubleIndirect)
        {
            var level1 = (int)(x / perIndirect);
            var level2 = (int)(x % perIndirect);
            return ReadDoubleIndirectAddress(inode.Nid[4], level1, level2, logicalBlock, addressesPerNode);
        }

        return null;
    }

    private long? ReadDnodeAddress(uint nodeNid, int index, uint logicalBlock)
    {
        if (nodeNid == 0 || index < 0 || index >= F2fsNode.AddrsPerBlock)
        {
            return null;
        }

        var node = ReadNodeBlockCached(nodeNid, $"Direct node {nodeNid} (logical {logicalBlock})");
        var address = BinaryPrimitives.ReadUInt32LittleEndian(node.AsSpan(index * 4, 4));
        return address == 0 ? null : address;
    }

    private long? ReadIndirectAddress(uint indirectNid, int level1, int level2, uint logicalBlock)
    {
        if (indirectNid == 0 || level1 < 0 || level1 >= F2fsNode.AddrsPerBlock)
        {
            return null;
        }

        var node = ReadNodeBlockCached(indirectNid, $"Indirect node {indirectNid} (logical {logicalBlock})");
        var directNid = BinaryPrimitives.ReadUInt32LittleEndian(node.AsSpan(level1 * 4, 4));
        if (directNid == 0)
        {
            return null;
        }

        return ReadDnodeAddress(directNid, level2, logicalBlock);
    }

    private long? ReadDoubleIndirectAddress(uint doubleIndirectNid, int level1, int level2, uint logicalBlock, int addressesPerNode)
    {
        if (doubleIndirectNid == 0 || level1 < 0 || level1 >= F2fsNode.AddrsPerBlock)
        {
            return null;
        }

        var doubleNode = ReadNodeBlockCached(doubleIndirectNid, $"Double indirect node {doubleIndirectNid} (logical {logicalBlock})");
        var singleIndirectNid = BinaryPrimitives.ReadUInt32LittleEndian(doubleNode.AsSpan(level1 * 4, 4));
        if (singleIndirectNid == 0)
        {
            return null;
        }

        var siLevel1 = level2 / addressesPerNode;
        var siLevel2 = level2 % addressesPerNode;
        return ReadIndirectAddress(singleIndirectNid, siLevel1, siLevel2, logicalBlock);
    }

    private void ValidateDataBlock(long address, string what)
    {
        if (address < _superblock.MainBlkaddr || (ulong)address >= _dataBlockEnd)
        {
            throw new FileSystemCorruptedException($"{what} resolves to block {address} outside the main area.");
        }
    }

    private long? MapDataBlock(F2fsInode inode, uint logicalBlock, string what)
    {
        var mapped = MapBlock(inode, logicalBlock);
        if (mapped is null)
        {
            return null;
        }

        if (mapped == F2fsNode.CompressAddr)
        {
            throw new FileSystemCorruptedException($"{what} maps logical block {logicalBlock} to a compression marker.");
        }

        if (mapped == F2fsNode.NewAddr)
        {
            return null;
        }

        ValidateDataBlock(mapped.Value, $"{what} logical block {logicalBlock}");
        return mapped;
    }

    private void WriteFileData(uint nid, F2fsInode inode, Stream output, CancellationToken cancellationToken)
    {
        cancellationToken.ThrowIfCancellationRequested();
        if (inode.Size > (ulong)MaximumOutputBytes)
        {
            throw new FileSystemCorruptedException(
                $"F2FS inode {nid} declares {inode.Size} bytes, above the {MaximumOutputBytes}-byte output budget.");
        }

        if (inode.Size == 0)
        {
            return;
        }

        var perIndirect = (long)F2fsNode.AddrsPerBlock * F2fsNode.AddrsPerBlock;
        var perDoubleIndirect = perIndirect * F2fsNode.AddrsPerBlock;
        var maxSupportedBlocks = checked(
            inode.AddressCount + 2L * F2fsNode.AddrsPerBlock + 2 * perIndirect + perDoubleIndirect);
        var maxSupportedSize = checked(maxSupportedBlocks * _blockSize);
        if (inode.Size > (ulong)maxSupportedSize)
        {
            throw new FileSystemCorruptedException("F2FS file data exceeds the supported block-mapping depth.");
        }

        using var capped = new Core.Streams.CappedWriteStream(output, MaximumOutputBytes, cancellationToken);
        if (inode.HasInlineData)
        {
            if (inode.Size > (ulong)Math.Max(0, inode.MaxInlineData))
            {
                throw new FileSystemCorruptedException($"F2FS inline inode {nid} declares {inode.Size} bytes above its inline capacity.");
            }

            var node = ReadInodeNode(nid);
            var inline = inode.ReadInlineBytes(node, inode.Size);
            capped.Write(inline);
            return;
        }

        if (inode.IsCompressed)
        {
            WriteCompressedFileData(nid, inode, capped, cancellationToken);
            return;
        }

        Core.Streams.MappedBlockCopy.Copy(_stream, capped, checked((long)inode.Size), _blockSize,
            logical => MapDataBlock(inode, logical, $"F2FS inode {nid}"), cancellationToken);
    }

    private void WriteCompressedFileData(uint nid, F2fsInode inode, Stream output, CancellationToken cancellationToken)
    {
        var logShift = inode.LogClusterSize + 12;
        if (logShift is < 14 or > 20)
        {
            throw new FileSystemCorruptedException(
                $"F2FS compressed cluster log size {inode.LogClusterSize} is out of range.");
        }

        var clusterSize = 1 << logShift;
        var clusterPages = clusterSize / _blockSize;
        if (clusterPages <= 0)
        {
            throw new FileSystemCorruptedException("F2FS compressed cluster has non-positive page count.");
        }

        var blockSize = _blockSize;
        var remaining = (long)inode.Size;
        var blockCount = checked((uint)((remaining + blockSize - 1) / blockSize));
        var algorithm = MapCompressAlgorithm(inode.CompressAlgorithm);
        var clusterCount = checked((int)((blockCount + (uint)clusterPages - 1) / (uint)clusterPages));
        var workers = Core.FirmwareParallelism.BudgetedWorkers(
            bytesPerWorker: ResolveCompressedClusterWorkerBytes(clusterSize, blockSize),
            budgetBytes: Core.FirmwareParallelism.WorkerMemoryBudgetBytes,
            requestedWorkers: Core.FirmwareParallelism.Workers);
        if (workers > clusterCount)
        {
            workers = clusterCount;
        }

        if (workers <= 1)
        {
            for (var index = 0; index < clusterCount; index++)
            {
                cancellationToken.ThrowIfCancellationRequested();
                var pending = GatherCompressedCluster(nid, inode, index, clusterPages, clusterSize, blockSize, blockCount, remaining);
                if (pending is null)
                {
                    break;
                }

                var item = pending.Value;
                var decoded = item.IsCompressed
                    ? DecompressGatheredCluster(item, algorithm, clusterSize)
                    : item.Payload;
                cancellationToken.ThrowIfCancellationRequested();
                output.Write(decoded, 0, item.WriteLength);
                remaining -= item.WriteLength;
            }

            return;
        }

        var slots = new GatheredCluster?[workers];
        for (var cluster = 0; cluster < clusterCount; cluster += workers)
        {
            cancellationToken.ThrowIfCancellationRequested();
            var batch = Math.Min(workers, clusterCount - cluster);
            var gathered = 0;
            for (var slot = 0; slot < batch; slot++)
            {
                var pending = GatherCompressedCluster(nid, inode, cluster + slot, clusterPages, clusterSize, blockSize, blockCount, remaining);
                if (pending is null)
                {
                    break;
                }

                slots[slot] = pending;
                gathered++;
                remaining -= pending.Value.WriteLength;
            }

            if (gathered == 0)
            {
                break;
            }

            var degrees = Math.Min(gathered, workers);
            if (degrees > 1)
            {
                var pending = slots;
                try
                {
                    Parallel.For(0, gathered, new ParallelOptions { MaxDegreeOfParallelism = degrees, CancellationToken = cancellationToken }, slot =>
                    {
                        var item = pending[slot]!.Value;
                        pending[slot] = item with
                        {
                            Payload = item.IsCompressed
                                ? DecompressGatheredCluster(item, algorithm, clusterSize)
                                : item.Payload,
                        };
                    });
                }
                catch (AggregateException ex) when (ex.InnerExceptions.Count == 1)
                {
                    ExceptionDispatchInfo.Capture(ex.InnerExceptions[0]).Throw();
                    throw;
                }
            }

            for (var slot = 0; slot < gathered; slot++)
            {
                cancellationToken.ThrowIfCancellationRequested();
                var item = slots[slot]!.Value;
                output.Write(item.Payload, 0, item.WriteLength);
            }

            if (gathered < batch)
            {
                break;
            }
        }
    }

    private GatheredCluster? GatherCompressedCluster(uint nid, F2fsInode inode, int index, int clusterPages, int clusterSize,
        int blockSize, uint blockCount, long remaining)
    {
        _readCancellation.ThrowIfCancellationRequested();
        var logical = checked((uint)(index * clusterPages));
        var clusterBlocks = (int)Math.Min(clusterPages, blockCount - logical);
        var writeLength = (int)Math.Min(clusterSize, remaining);
        if (clusterBlocks <= 0 || writeLength <= 0)
        {
            return null;
        }

        var physical = MapBlock(inode, logical);
        if (physical != (long)F2fsNode.CompressAddr)
        {
            var clusterBuffer = new byte[clusterSize];
            var page = 0;
            while (page < clusterBlocks)
            {
                _readCancellation.ThrowIfCancellationRequested();
                var mapped = MapDataBlock(inode, logical + (uint)page, $"F2FS compressed inode {nid}");
                if (mapped is null)
                {
                    page++;
                    continue;
                }

                var first = (uint)mapped.Value;
                var run = 1;
                while (page + run < clusterBlocks
                       && MapBlock(inode, logical + (uint)(page + run)) == first + (long)run)
                {
                    run++;
                }

                if ((ulong)first + (ulong)run > _dataBlockEnd)
                {
                    throw new FileSystemCorruptedException($"F2FS inode {nid} cluster block run exceeds the main area.");
                }

                ReadBlockRunInto(first, clusterBuffer.AsSpan(page * blockSize, run * blockSize),
                    $"Uncompressed cluster block {page} (logical {logical + (uint)page})");
                page += run;
            }

            return new GatheredCluster(clusterBuffer, logical, writeLength, false, Header: null);
        }

        if (clusterBlocks <= 1)
        {
            throw new FileSystemCorruptedException($"F2FS compressed inode {nid} cluster at logical block {logical} has no payload capacity.");
        }

        var firstAddress = MapDataBlock(inode, logical + 1, $"F2FS compressed inode {nid}");
        if (firstAddress is null)
        {
            throw new FileSystemCorruptedException("F2FS compressed cluster has no payload block.");
        }

        var firstBlock = ReadBlockChecked((ulong)firstAddress.Value, "Compressed cluster header");
        var header = F2fsCompressedCluster.FromBytes(firstBlock);
        var compressedBytes = header.CompressedSize;
        if (compressedBytes <= 0 || compressedBytes > (clusterBlocks - 1) * blockSize - F2fsCompressedCluster.HeaderSize)
        {
            throw new FileSystemCorruptedException("F2FS compressed cluster length exceeds its reserved blocks.");
        }

        var compressed = new byte[compressedBytes];
        var headerPayload = firstBlock.AsSpan(F2fsCompressedCluster.HeaderSize);
        var copied = Math.Min(headerPayload.Length, compressedBytes);
        headerPayload[..copied].CopyTo(compressed);
        var blocksToRead = (F2fsCompressedCluster.HeaderSize + compressedBytes + blockSize - 1) / blockSize;
        if (blocksToRead > clusterBlocks - 1)
        {
            throw new FileSystemCorruptedException("F2FS compressed cluster payload exceeds its reserved blocks.");
        }

        var b = 1;
        while (b < blocksToRead && copied < compressedBytes)
        {
            _readCancellation.ThrowIfCancellationRequested();
            var blkAddr = MapDataBlock(inode, logical + 1 + (uint)b, $"F2FS compressed inode {nid}");
            if (blkAddr is null)
            {
                throw new FileSystemCorruptedException("F2FS compressed payload block is missing.");
            }

            var first = (uint)blkAddr.Value;
            var run = 1;
            while (b + run < blocksToRead
                   && MapBlock(inode, logical + 1 + (uint)(b + run)) == first + (long)run)
            {
                run++;
            }

            if ((ulong)first + (ulong)run > _dataBlockEnd)
            {
                throw new FileSystemCorruptedException($"F2FS compressed inode {nid} payload run exceeds the main area.");
            }

            var runBytes = checked(run * blockSize);
            var runBuffer = ArrayPool<byte>.Shared.Rent(runBytes);
            try
            {
                ReadBlockRunInto(first, runBuffer.AsSpan(0, runBytes),
                    $"Compressed cluster block {b} (logical {logical + 1u + (uint)b})");
                for (var k = 0; k < run && copied < compressedBytes; k++)
                {
                    var toCopy = Math.Min(blockSize, compressedBytes - copied);
                    runBuffer.AsSpan(k * blockSize, toCopy).CopyTo(compressed.AsSpan(copied));
                    copied += toCopy;
                }
            }
            finally
            {
                ArrayPool<byte>.Shared.Return(runBuffer);
            }

            b += run;
        }

        if (copied < compressedBytes)
        {
            throw new FileSystemCorruptedException(
                $"F2FS compressed cluster at logical block {logical} was truncated ({copied}/{compressedBytes} bytes).");
        }

        return new GatheredCluster(compressed, logical, writeLength, true, header);
    }

    private static byte[] DecompressGatheredCluster(GatheredCluster gathered, CompressionAlgorithm algorithm, int clusterSize)
    {
        var decompressed = F2fsCompression.DecompressCluster(gathered.Payload, algorithm, clusterSize, clusterSize);
        if (decompressed.Length < gathered.WriteLength || decompressed.Length > clusterSize)
        {
            throw new FileSystemCorruptedException(
                $"F2FS compressed cluster has an invalid decompressed length {decompressed.Length} (expected at least {gathered.WriteLength}).");
        }

        return decompressed;
    }

    /// <summary>
    /// A cluster whose payload blocks have already been read, together with the length the ordered writer
    /// needs. <para>载荷块已读取完毕的簇，连同顺序写出所需的长度。</para>
    /// </summary>
    private readonly record struct GatheredCluster(byte[] Payload, uint Logical, int WriteLength,
        bool IsCompressed, F2fsCompressedCluster? Header);

    private static long ResolveCompressedClusterWorkerBytes(int clusterSize, int blockSize)
        => checked(clusterSize * 2L + blockSize * 2L);

    /// <summary>
    /// Maps the algorithm id stored in the inode extra attributes: 0=LZO, 1=LZ4, 2=ZSTD, 3=LZORLE.
    /// <para>把 inode 扩展属性中的算法 ID 映射为 CompressionAlgorithm：0=LZO、1=LZ4、2=ZSTD、3=LZORLE。</para>
    /// </summary>
    private static CompressionAlgorithm MapCompressAlgorithm(byte algorithmId)
        => algorithmId switch
        {
            0 => CompressionAlgorithm.Lzo,
            1 => CompressionAlgorithm.Lz4,
            2 => CompressionAlgorithm.Zstd,
            3 => CompressionAlgorithm.Lzorle,
            _ => throw new FileSystemCorruptedException($"Unknown F2FS compression algorithm id {algorithmId}."),
        };

    private byte[] ReadBlockChecked(ulong blockAddress, string what)
    {
        var offset = checked((long)blockAddress * _blockSize);
        return ReadBytes(offset, _blockSize, what);
    }

    private void ReadBlockTo(ulong blockAddress, byte[] buffer, int length)
    {
        var offset = checked((long)blockAddress * _blockSize);
        lock (_streamLock)
        {
            _stream.Position = offset;
            _stream.ReadExactly(buffer.AsSpan(0, length));
        }
    }

    private void ReadBlockRunInto(uint firstAddress, Span<byte> destination, string what)
    {
        var offset = checked((long)firstAddress * _blockSize);
        if (offset < 0 || offset > _imageSize || destination.Length > _imageSize - offset)
        {
            throw new FileSystemCorruptedException($"{what} exceeds the image bounds.");
        }

        lock (_streamLock)
        {
            _stream.Position = offset;
            _stream.ReadExactly(destination);
        }
    }

    private byte[] ReadBytes(long offset, int length, string what)
    {
        if (offset < 0 || length < 0 || offset > _imageSize || length > _imageSize - offset)
        {
            throw new FileSystemCorruptedException($"{what} exceeds the image bounds.");
        }

        var buffer = new byte[length];
        lock (_streamLock)
        {
            _stream.Position = offset;
            _stream.ReadExactly(buffer);
        }

        return buffer;
    }
}