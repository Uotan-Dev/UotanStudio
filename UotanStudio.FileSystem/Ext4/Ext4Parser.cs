using System.Buffers;
using System.Buffers.Binary;
using System.Text;
using UotanStudio.FileSystem.Ext4.Models;
using UotanStudio.FileSystem.Metadata;

namespace UotanStudio.FileSystem.Ext4;

/// <summary>
/// Read-only parser for raw ext4 images. The image is treated as untrusted: superblock geometry, block size, feature flags, backup-group identity, group descriptor table size, inode numbers, directory depth, cycles, extend trees, xattr values, metadata checksums and journal replay are bounds-checked and verified before content is produced.
/// <para>原始 ext4 镜像的只读解析器。镜像视为不可信输入：超级块几何、块大小、特性标志、备份组标识、组描述符表大小、inode 号、目录深度、环路、extent 树、xattr 值、元数据校验和与日志重放在产出内容前均做上限检查与校验。</para>
/// </summary>
public sealed partial class Ext4Parser : IDisposable
{
    /// <summary>Classifies an entry found while walking the ext4 directory tree.
    /// <para>对 ext4 目录树遍历过程中发现的条目进行分类。</para></summary>
    public enum Ext4EntryKind
    {
        /// <summary>Regular file, or a special node reported as a file. <para>常规文件，或以文件形式上报的特殊节点。</para></summary>
        File,

        /// <summary>Directory node. <para>目录节点。</para></summary>
        Directory,

        /// <summary>Symbolic link whose decoded target sits in <c>SymlinkTarget</c>. <para>符号链接，其解码后的目标位于 <c>SymlinkTarget</c>。</para></summary>
        Symlink,
    }

    /// <summary>
    /// One filesystem entry collected by the directory walk, identified by its relative path.
    /// <para>目录树遍历收集到的单个文件系统条目，以相对路径标识。</para>
    /// </summary>
    /// <param name="Path">Slash-separated path relative to the filesystem root, without a leading "./". <para>相对文件系统根目录、以 <c>/</c> 分隔的路径，不含开头的 "./"。</para></param>
    /// <param name="Size">Logical inode size in bytes as stored in the image. <para>镜像中记录的 inode 逻辑字节大小。</para></param>
    /// <param name="Inode">Inode number within the image. <para>镜像内的 inode 编号。</para></param>
    /// <param name="Kind">Entry type classification. <para>条目类型分类。</para></param>
    /// <param name="SymlinkTarget">Decoded UTF-8 link target, or <see langword="null"/> for non-symlink entries. <para>解码后的 UTF-8 链接目标；非符号链接条目为 <see langword="null"/>。</para></param>
    /// <param name="Xattrs">Inline and external extended attributes merged under full names, or <see langword="null"/> when the inode has none; values are capped at 64 KiB. <para>已按完整名称合并的内联与外部扩展属性；inode 无属性时为 <see langword="null"/>；值上限为 64 KiB。</para></param>
    /// <param name="Uid">Owner user identifier from the inode. <para>来自 inode 的所有者用户 ID。</para></param>
    /// <param name="Gid">Owner group identifier from the inode. <para>来自 inode 的所有者组 ID。</para></param>
    /// <param name="Mode">Raw inode mode including the file-type bits. <para>含文件类型位的原始 inode 模式。</para></param>
    /// <param name="DeviceId">Encoded device number for character and block device nodes, or zero for every other entry. <para>字符与块设备节点的设备号编码；其他条目的值为零。</para></param>
    /// <param name="Flags">Raw inode flags as stored in the image. <para>镜像中记录的原始 inode 标志。</para></param>
    public sealed record Ext4FileEntry(string Path, long Size, uint Inode, Ext4EntryKind Kind, string? SymlinkTarget = null, IReadOnlyDictionary<string, byte[]>? Xattrs = null, uint Uid = 0, uint Gid = 0, ushort Mode = 0, uint DeviceId = 0, uint Flags = 0)
    {
        /// <summary>Gets the source timestamps and inode identity attributes.
        /// <para>获取源时间戳与 inode 身份属性。</para></summary>
        /// <value>The metadata preserved in the inode's extra space, or <see langword="null"/> when the inode carries none.
        /// <para>保留在 inode 额外空间中的元数据；inode 未携带时为 <see langword="null"/>。</para></value>
        public FileSystemInodeMetadata? Metadata { get; init; }
    }

    /// <summary>Default upper bound on directory entries visited by one parser instance.
    /// <para>单个解析器实例访问目录条目数的默认上限。</para></summary>
    public const int DefaultMaximumEntries = 100_000;

    /// <summary>Default upper bound on the summed character length of all visited paths.
    /// <para>全部已访问路径字符长度累计总和的默认上限。</para></summary>
    public const long DefaultMaximumPathCharacters = 16L * 1024 * 1024;

    private const int MaximumEntriesCeiling = 1_000_000;
    private const long MaximumPathCharactersCeiling = 64L * 1024 * 1024;
    private const int SuperblockReadLength = 1024 + 1024;
    private const uint RootInodeNumber = 2;
    private const int MaxExtentLeafPointers = 12;
    private const long MaximumGroupDescriptorTableSize = 512L * 1024 * 1024;
    private const int MaxDirectoryDepth = 256;
    private const int MaxSymlinkTargetBytes = 64 * 1024;
    private const int MaxCachedMetadataBlocks = 64;
    private const uint MaximumJournalBlocks = 16_000_000;

    private const uint SupportedIncompatFeatures = Ext4Superblock.IncompatFiletype
        | Ext4Superblock.IncompatRecover
        | Ext4Superblock.IncompatExtents
        | Ext4Superblock.Incompat64Bit
        | Ext4Superblock.IncompatFlexBg
        | Ext4Superblock.IncompatEaInode
        | Ext4Superblock.IncompatCsumSeed
        | Ext4Superblock.IncompatLargedir
        | Ext4Superblock.IncompatInlineData;

    private const uint SupportedRoCompatFeatures = Ext4Superblock.RoCompatSparseSuper
        | Ext4Superblock.RoCompatLargeFile
        | Ext4Superblock.RoCompatBtreeDir
        | Ext4Superblock.RoCompatHugeFile
        | Ext4Superblock.RoCompatGdtCsum
        | Ext4Superblock.RoCompatDirNlink
        | Ext4Superblock.RoCompatExtraIsize
        | Ext4Superblock.RoCompatQuota
        | Ext4Superblock.RoCompatMetadataCsum
        | Ext4Superblock.RoCompatReadOnly
        | Ext4Superblock.RoCompatProject;

    private const uint UnsupportedInodeFlags = 0x0000_0004
        | 0x0000_0200
        | 0x0000_0400
        | 0x0000_0800
        | 0x0010_0000
        | 0x0100_0000
        | 0x0400_0000
        | 0x0800_0000
        | 0x4000_0000;

    private static readonly uint[] SparseSuperGroupBases = [3, 5, 7];

    private static readonly string[] XattrNameIndexPrefixes =
    [
        "",
        "user.",
        "system.posix_acl_access",
        "system.posix_acl_default",
        "trusted.",
        "lustre.",
        "security.",
        "system.",
        "system.richacl",
        "encryption.",
    ];

    private readonly Stream _stream;
    private Ext4Superblock _superblock = null!;
    private Ext4BlockGroup[] _groups = [];
    private int _blockSize;
    private int _inodeSize;
    private byte[] _inodeBuffer = [];
    private uint _checksumSeed;
    private bool _metadataChecksum;
    private readonly Dictionary<string, Ext4FileEntry> _entries = new(StringComparer.Ordinal);
    private bool _walked;
    private readonly int _maximumEntries;
    private readonly long _maximumPathCharacters;
    private readonly long _maximumOutputBytes;
    private readonly CancellationToken _readCancellation;
    private int _visitedEntries;
    private long _pathCharacters;
    private Journal.JournalOverlay _journalOverlay = Journal.JournalOverlay.Empty;
    private int _symlinkFallbacks;
    private int _hardlinkFallbacks;
    private int _specialFileFallbacks;
    private int _metadataFallbacks;

    private long _cacheTick;

    private readonly Dictionary<ulong, (byte[] Data, long Stamp)> _metadataBlockCache = new();

    /// <summary>
    /// Opens an ext4 image file for parsing with the default finite entry, path and output budgets.
    /// <para>使用默认有限条目、路径与输出预算打开 ext4 镜像文件进行解析。</para>
    /// </summary>
    /// <param name="imagePath">
    /// Path to a readable raw ext4 image; the file is opened for shared reading and stays open until <see cref="Dispose"/>.
    /// <para>可读的 ext4 原始镜像路径；文件以共享读方式打开，直到 <see cref="Dispose"/> 才关闭。</para>
    /// </param>
    /// <exception cref="ArgumentException"><paramref name="imagePath"/> is blank.
    /// <para><paramref name="imagePath"/> 为空白。</para></exception>
    public Ext4Parser(string imagePath)
        : this(imagePath, DefaultMaximumEntries, DefaultMaximumPathCharacters,
            Rebuilding.FileSystemPreservation.RequestedMaximumOutputBytes, CancellationToken.None)
    {
    }

    /// <summary>
    /// Opens an ext4 image file with explicit entry, path and output budgets and cancellable reads.
    /// <para>按显式的条目、路径与输出预算打开 ext4 镜像文件，读取过程可取消。</para>
    /// </summary>
    /// <param name="imagePath">Path to a readable raw ext4 image; the file is opened for shared reading and closed by <see cref="Dispose"/>.
    /// <para>可读的 ext4 原始镜像路径；文件以共享读方式打开并由 <see cref="Dispose"/> 关闭。</para></param>
    /// <param name="maximumEntries">Positive upper bound on visited directory entries; larger values are clamped to one million.
    /// <para>已访问目录条目数的正整数上限；更大的取值会被限制到一百万。</para></param>
    /// <param name="maximumPathCharacters">Positive upper bound on the accumulated total of all entry path lengths; larger values are clamped to 64 million.
    /// <para>所有条目路径长度累计总和的正整数上限；更大的取值会被限制到六千四百万。</para></param>
    /// <param name="maximumOutputBytes">Positive byte ceiling applied to one file read and to the cumulative output of one extraction.
    /// <para>单次文件读取与单次解包累计输出共同使用的正字节上限。</para></param>
    /// <param name="cancellationToken">Cancels initialization and every subsequent metadata or content read; an already-cancelled token throws immediately.
    /// <para>取消初始化及其后所有元数据/内容读取；传入已取消的令牌会立即抛出。</para></param>
    /// <exception cref="FileSystemCorruptedException">The image is truncated, corrupted, fails a metadata checksum, or has inconsistent structures.
    /// <para>镜像被截断、损坏、未通过元数据校验和，或结构不一致。</para></exception>
    /// <exception cref="FileSystemUnsupportedFeatureException">The image uses an ext4 feature or inode flag that cannot be read with correct semantics.
    /// <para>镜像使用了无法按正确语义读取的 ext4 特性或 inode 标志。</para></exception>
    /// <exception cref="OperationCanceledException"><paramref name="cancellationToken"/> was already signalled.
    /// <para><paramref name="cancellationToken"/> 已被触发。</para></exception>
    public Ext4Parser(string imagePath, int maximumEntries, long maximumPathCharacters, long maximumOutputBytes,
        CancellationToken cancellationToken)
    {
        ArgumentException.ThrowIfNullOrWhiteSpace(imagePath);
        ArgumentOutOfRangeException.ThrowIfNegativeOrZero(maximumEntries);
        ArgumentOutOfRangeException.ThrowIfNegativeOrZero(maximumPathCharacters);
        ArgumentOutOfRangeException.ThrowIfNegativeOrZero(maximumOutputBytes);
        cancellationToken.ThrowIfCancellationRequested();
        _stream = new FileStream(imagePath, FileMode.Open, FileAccess.Read, FileShare.Read, 64 * 1024,
            FileOptions.SequentialScan);
        _maximumEntries = Math.Min(maximumEntries, MaximumEntriesCeiling);
        _maximumPathCharacters = Math.Min(maximumPathCharacters, MaximumPathCharactersCeiling);
        _maximumOutputBytes = maximumOutputBytes;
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
    /// Parses an ext4 image from an existing stream with the default finite entry, path and output budgets; ownership is transferred and the stream is closed by <see cref="Dispose"/>.
    /// <para>使用默认有限条目、路径与输出预算从既有流解析 ext4 镜像；所有权转移并由 <see cref="Dispose"/> 关闭流。</para>
    /// </summary>
    /// <param name="stream">
    /// Readable, seekable image stream; a non-readable or non-seekable stream throws <see cref="ArgumentException"/>.
    /// <para>可读、可寻址的镜像流；不可读或不可寻址的流抛出 <see cref="ArgumentException"/>。</para>
    /// </param>
    /// <exception cref="ArgumentNullException"><paramref name="stream"/> is <see langword="null"/>.
    /// <para><paramref name="stream"/> 为 <see langword="null"/>。</para></exception>
    /// <exception cref="ArgumentException"><paramref name="stream"/> is not readable or not seekable.
    /// <para><paramref name="stream"/> 不可读或不可寻址。</para></exception>
    public Ext4Parser(Stream stream)
        : this(stream, DefaultMaximumEntries, DefaultMaximumPathCharacters,
            Rebuilding.FileSystemPreservation.RequestedMaximumOutputBytes, CancellationToken.None)
    {
    }

    /// <summary>Parses a stream with explicit finite entry/path budgets and cancellable metadata/content reads.
    /// <para>按显式的有限条目/路径预算解析流，元数据与内容读取可取消。</para></summary>
    /// <param name="stream">Readable and seekable stream; ownership transfers and it is closed by <see cref="Dispose"/>. A non-readable or non-seekable stream throws <see cref="ArgumentException"/>.
    /// <para>可读且可寻址的流；所有权转移并由 <see cref="Dispose"/> 关闭。流不可读或不可寻址时抛出 <see cref="ArgumentException"/>。</para></param>
    /// <param name="maximumEntries">Positive upper bound on visited directory entries; larger values are clamped to one million; exceeding it during a walk throws <see cref="FileSystemCorruptedException"/>.
    /// <para>已访问目录条目数的正整数上限；更大的取值会被限制到一百万；遍历中超出时抛出 <see cref="FileSystemCorruptedException"/>。</para></param>
    /// <param name="maximumPathCharacters">Positive upper bound on the accumulated total of all entry path lengths; larger values are clamped to 64 million.
    /// <para>所有条目路径长度累计总和的正整数上限；更大的取值会被限制到六千四百万。</para></param>
    /// <param name="cancellationToken">Cancels initialization and every subsequent metadata or content read; an already-cancelled token throws immediately.
    /// <para>取消初始化及其后所有元数据/内容读取；传入已取消的令牌会立即抛出。</para></param>
    public Ext4Parser(Stream stream, int maximumEntries, long maximumPathCharacters, CancellationToken cancellationToken)
        : this(stream, maximumEntries, maximumPathCharacters,
            Rebuilding.FileSystemPreservation.RequestedMaximumOutputBytes, cancellationToken)
    {
    }

    /// <summary>Parses a stream with explicit finite entry, path and output budgets and cancellable metadata/content reads.
    /// <para>按显式的有限条目、路径与输出预算解析流，元数据与内容读取可取消。</para></summary>
    /// <param name="stream">Readable and seekable stream; ownership transfers and it is closed by <see cref="Dispose"/>. A non-readable or non-seekable stream throws <see cref="ArgumentException"/>.
    /// <para>可读且可寻址的流；所有权转移并由 <see cref="Dispose"/> 关闭。流不可读或不可寻址时抛出 <see cref="ArgumentException"/>。</para></param>
    /// <param name="maximumEntries">Positive upper bound on visited directory entries; larger values are clamped to one million; exceeding it during a walk throws <see cref="FileSystemCorruptedException"/>.
    /// <para>已访问目录条目数的正整数上限；更大的取值会被限制到一百万；遍历中超出时抛出 <see cref="FileSystemCorruptedException"/>。</para></param>
    /// <param name="maximumPathCharacters">Positive upper bound on the accumulated total of all entry path lengths; larger values are clamped to 64 million.
    /// <para>所有条目路径长度累计总和的正整数上限；更大的取值会被限制到六千四百万。</para></param>
    /// <param name="maximumOutputBytes">Positive byte ceiling applied to one file read and to the cumulative output of one extraction.
    /// <para>单次文件读取与单次解包累计输出共同使用的正字节上限。</para></param>
    /// <param name="cancellationToken">Cancels initialization and every subsequent metadata or content read; an already-cancelled token throws immediately.
    /// <para>取消初始化及其后所有元数据/内容读取；传入已取消的令牌会立即抛出。</para></param>
    public Ext4Parser(Stream stream, int maximumEntries, long maximumPathCharacters, long maximumOutputBytes,
        CancellationToken cancellationToken)
    {
        ArgumentNullException.ThrowIfNull(stream);
        ArgumentOutOfRangeException.ThrowIfNegativeOrZero(maximumEntries);
        ArgumentOutOfRangeException.ThrowIfNegativeOrZero(maximumPathCharacters);
        ArgumentOutOfRangeException.ThrowIfNegativeOrZero(maximumOutputBytes);
        cancellationToken.ThrowIfCancellationRequested();
        if (!stream.CanRead || !stream.CanSeek)
        {
            throw new ArgumentException("Stream must be readable and seekable.", nameof(stream));
        }

        _stream = stream;
        _maximumEntries = Math.Min(maximumEntries, MaximumEntriesCeiling);
        _maximumPathCharacters = Math.Min(maximumPathCharacters, MaximumPathCharactersCeiling);
        _maximumOutputBytes = maximumOutputBytes;
        _readCancellation = cancellationToken;
        try
        {
            Initialize();
        }
        catch
        {
            stream.Dispose();
            throw;
        }
    }

    /// <summary>Total filesystem size derived from the superblock.
    /// <para>由超级块推导的文件系统总字节大小。</para></summary>
    /// <value>Block count multiplied by block size, with overflow checking.
    /// <para>总块数乘以块大小，带溢出检查。</para></value>
    public long PartitionSize => checked((long)_superblock.BlocksCount * _blockSize);

    internal byte[] SourceUuid => _superblock.Uuid;
    internal string SourceVolumeName => _superblock.VolumeName;

    /// <summary>The parsed superblock used for metadata inspection. <para>用于元数据检视的已解析超级块。</para></summary>
    internal Ext4Superblock Superblock => _superblock;

    /// <summary>Filesystem block size in bytes.
    /// <para>文件系统块大小（字节）。</para></summary>
    /// <value>A power-of-two size between 1024 and 65536; images reporting any other value are rejected at open time.
    /// <para>1024 到 65536 之间的 2 的幂；报告其他取值的镜像在打开时即被拒绝。</para></value>
    public long BlockSize => _blockSize;

    /// <summary>Total block count reported by the superblock.
    /// <para>超级块报告的总块数。</para></summary>
    /// <value>The filesystem's logical block capacity, independent of the underlying stream length.
    /// <para>文件系统的逻辑块容量，与底层流长度无关。</para></value>
    public ulong BlockCount => _superblock.BlocksCount;

    /// <summary>Total inode count reported by the superblock.
    /// <para>超级块报告的 inode 总数。</para></summary>
    /// <value>The addressable inode upper bound; inode numbers run from 1 to this value.
    /// <para>可寻址的 inode 上界；inode 编号范围为 1 到该值。</para></value>
    public uint InodeCount => _superblock.InodesCount;

    /// <summary>Effective upper bound on directory entries visited by this parser.
    /// <para>本解析器实际采用的已访问目录条目数上限。</para></summary>
    /// <value>The requested positive budget clamped to one million.
    /// <para>请求的正预算被限制到一百万后的取值。</para></value>
    public int MaximumEntries => _maximumEntries;

    /// <summary>Effective upper bound on the accumulated character length of all visited paths.
    /// <para>本解析器实际采用的已访问路径字符长度累计上限。</para></summary>
    /// <value>The requested positive budget clamped to 64 million characters.
    /// <para>请求的正预算被限制到六千四百万字符后的取值。</para></value>
    public long MaximumPathCharacters => _maximumPathCharacters;

    /// <summary>Byte ceiling applied to one file read and to the cumulative output of one extraction.
    /// <para>单次文件读取与单次解包累计输出使用的字节上限。</para></summary>
    /// <value>The positive value supplied at construction, or the active unpack budget when the default constructor overload was used.
    /// <para>构造时提供的正值；使用默认构造重载时取当前解包预算。</para></value>
    public long MaximumOutputBytes => _maximumOutputBytes;

    /// <summary>Number of symbolic link entries materialized as plain files because the host could not create a link or the target was absolute.
    /// <para>因宿主无法创建链接或目标为绝对路径而物化为普通文件的符号链接条目数。</para></summary>
    /// <value>Accumulated by extraction calls on this parser; zero when every eligible link was created.
    /// <para>本解析器各次解包累计的数量；所有符合条件的链接都创建成功时为零。</para></value>
    public int SymlinkFallbacks => Volatile.Read(ref _symlinkFallbacks);

    /// <summary>Number of hard link entries written as independent files because the host could not create a link.
    /// <para>因宿主无法创建链接而写成独立文件的硬链接条目数。</para></summary>
    /// <value>Accumulated by extraction calls on this parser; zero when every hard link was created.
    /// <para>本解析器各次解包累计的数量；所有硬链接都创建成功时为零。</para></value>
    public int HardlinkFallbacks => Volatile.Read(ref _hardlinkFallbacks);

    /// <summary>Number of special node entries written as empty placeholder files because the host could not create the node.
    /// <para>因宿主无法创建节点而写成空占位文件的特殊节点条目数。</para></summary>
    /// <value>Accumulated by extraction calls on this parser; zero when every special node was created.
    /// <para>本解析器各次解包累计的数量；所有特殊节点都创建成功时为零。</para></value>
    public int SpecialFileFallbacks => Volatile.Read(ref _specialFileFallbacks);

    /// <summary>Number of extracted entries for which at least one attempted mode, ownership, timestamp or extended-attribute application failed.
    /// <para>至少一项已尝试的模式、属主、时间戳或扩展属性应用失败的已解出条目数。</para></summary>
    /// <value>Accumulated on hosts where the attribute kind can be attempted; operations outside the host capability are not counted.
    /// <para>在可尝试该属性类别的宿主上累计；超出宿主能力的操作不计入。</para></value>
    public int MetadataFallbacks => Volatile.Read(ref _metadataFallbacks);

    private int? _fileCountCache;
    private int? _directoryCountCache;

    private void EnsureWalked()
    {
        if (!_walked)
        {
            WalkDirectory(RootInodeNumber, string.Empty, new HashSet<uint>(), 0);
            _walked = true;
        }
    }

    /// <summary>Number of non-directory entries in the image.
    /// <para>镜像中非目录条目的数量。</para></summary>
    /// <value>A cached count; reading it first walks the whole directory tree if that has not happened yet.
    /// <para>缓存计数；若尚未遍历，首次读取会先完整遍历目录树。</para></value>
    public int FileCount
    {
        get
        {
            EnsureWalked();
            _fileCountCache ??= _entries.Values.Count(e => e.Kind != Ext4EntryKind.Directory);
            return _fileCountCache.Value;
        }
    }

    /// <summary>Number of directory entries in the image, excluding the root.
    /// <para>镜像中目录条目的数量，不含根目录。</para></summary>
    /// <value>A cached count; reading it first walks the whole directory tree if that has not happened yet.
    /// <para>缓存计数；若尚未遍历，首次读取会先完整遍历目录树。</para></value>
    public int DirectoryCount
    {
        get
        {
            EnsureWalked();
            _directoryCountCache ??= _entries.Values.Count(e => e.Kind == Ext4EntryKind.Directory);
            return _directoryCountCache.Value;
        }
    }

    private void Initialize()
    {
        var prefix = new byte[SuperblockReadLength];
        try
        {
            _stream.Position = 0;
            _stream.ReadExactly(prefix);
        }
        catch (EndOfStreamException ex)
        {
            throw new FileSystemCorruptedException("ext4 image is too small to hold a superblock.", ex);
        }

        var initial = Ext4Superblock.FromBytes(prefix);
        ValidateGeometry(initial, out _blockSize);
        ValidateFeatures(initial);
        Ext4Checksums.ValidateSuperblockChecksum(prefix, initial);
        _superblock = initial;
        _checksumSeed = Ext4Checksums.ComputeSeed(initial);
        _metadataChecksum = initial.HasMetadataCsum;
        _inodeSize = ResolveInodeSize(initial, _blockSize);
        _inodeBuffer = new byte[_inodeSize];
        ValidateOrphanState(initial);
        var descSize = initial.EffectiveDescSize;
        var groupCount = GetGroupCount(initial);
        _groups = ReadGroupDescriptors(initial, descSize, groupCount, useOverlay: false, validateChecksums: false);

        _journalOverlay = ReplayJournalIfNeeded();
        _metadataBlockCache.Clear();

        var finalPrefix = ReadSuperblockBytes(prefix);
        var finalSuperblock = Ext4Superblock.FromBytes(finalPrefix);
        ValidateGeometry(finalSuperblock, out var finalBlockSize);
        if (finalBlockSize != _blockSize
            || finalSuperblock.InodesCount != initial.InodesCount
            || finalSuperblock.BlocksCount != initial.BlocksCount
            || finalSuperblock.BlocksPerGroup != initial.BlocksPerGroup
            || finalSuperblock.InodesPerGroup != initial.InodesPerGroup
            || finalSuperblock.FirstDataBlock != initial.FirstDataBlock
            || finalSuperblock.EffectiveDescSize != descSize
            || ResolveInodeSize(finalSuperblock, _blockSize) != _inodeSize)
        {
            throw new FileSystemCorruptedException("ext4 journal replay changed the filesystem geometry.");
        }

        ValidateFeatures(finalSuperblock);
        Ext4Checksums.ValidateSuperblockChecksum(finalPrefix, finalSuperblock);
        _superblock = finalSuperblock;
        _checksumSeed = Ext4Checksums.ComputeSeed(finalSuperblock);
        _metadataChecksum = finalSuperblock.HasMetadataCsum;
        ValidateOrphanState(finalSuperblock);
        _groups = ReadGroupDescriptors(finalSuperblock, descSize, groupCount, useOverlay: true, validateChecksums: _metadataChecksum);
        ValidateBitmapChecksums();
        _metadataBlockCache.Clear();
    }

    private static void ValidateGeometry(Ext4Superblock superblock, out int blockSize)
    {
        if (superblock.LogBlockSize > 6)
        {
            throw new FileSystemUnsupportedFeatureException(
                $"Unsupported ext4 block size exponent {superblock.LogBlockSize}.");
        }

        var candidate = 1024L << (int)superblock.LogBlockSize;
        if (candidate is not (1024 or 2048 or 4096 or 8192 or 16384 or 32768 or 65536))
        {
            throw new FileSystemUnsupportedFeatureException($"Unsupported ext4 block size {candidate}.");
        }

        blockSize = (int)candidate;
        if (superblock.BlocksCount == 0 || superblock.InodesCount == 0)
        {
            throw new FileSystemCorruptedException("ext4 superblock declares zero blocks or inodes.");
        }

        if (superblock.BlocksPerGroup == 0 || superblock.InodesPerGroup == 0)
        {
            throw new FileSystemCorruptedException("ext4 superblock declares a zero blocks/inodes-per-group count.");
        }

        if (superblock.BlocksCount > (ulong)(long.MaxValue / blockSize))
        {
            throw new FileSystemCorruptedException("ext4 filesystem byte size overflows.");
        }

        if (superblock.FirstDataBlock >= superblock.BlocksCount)
        {
            throw new FileSystemCorruptedException("ext4 first data block lies outside the filesystem.");
        }

        if ((ulong)superblock.BlocksPerGroup > (ulong)blockSize * 8
            || (ulong)superblock.InodesPerGroup > (ulong)blockSize * 8)
        {
            throw new FileSystemCorruptedException("ext4 blocks or inodes per group exceed the bitmap capacity.");
        }

        if (superblock.InodeSize != 0
            && (superblock.InodeSize < 128 || superblock.InodeSize > blockSize || (superblock.InodeSize & 3) != 0))
        {
            throw new FileSystemCorruptedException($"ext4 superblock has invalid inode size {superblock.InodeSize}.");
        }

        if (superblock.InodeSize == 0 && 256 > blockSize)
        {
            throw new FileSystemCorruptedException("ext4 default inode size exceeds the block size.");
        }

        if (superblock.DescSize != 0
            && (superblock.DescSize < 32 || superblock.DescSize > blockSize || (superblock.DescSize & 3) != 0))
        {
            throw new FileSystemCorruptedException($"ext4 superblock has invalid group descriptor size {superblock.DescSize}.");
        }

        var groups = GetGroupCount(superblock);
        if (groups <= 0)
        {
            throw new FileSystemCorruptedException("ext4 image has no block groups.");
        }

        if (superblock.HasSparseSuper2)
        {
            if (superblock.FirstDataBlock != 0)
            {
                throw new FileSystemCorruptedException(
                    $"ext4 sparse_super2 requires s_first_data_block to be 0, found {superblock.FirstDataBlock}.");
            }

            if (superblock.BackupGroup1 >= (uint)groups || superblock.BackupGroup2 >= (uint)groups)
            {
                throw new FileSystemCorruptedException(
                    $"ext4 sparse_super2 backup group ids {superblock.BackupGroup1} and {superblock.BackupGroup2} exceed the {groups} block groups of the image.");
            }
        }
    }

    private static int GetGroupCount(Ext4Superblock superblock)
    {
        var blocksPerGroup = (ulong)superblock.BlocksPerGroup;
        var count = superblock.BlocksCount / blocksPerGroup
            + (superblock.BlocksCount % blocksPerGroup != 0 ? 1UL : 0UL);
        if (count == 0 || count > int.MaxValue)
        {
            throw new FileSystemCorruptedException("ext4 block group count is invalid.");
        }

        return (int)count;
    }

    private static int ResolveInodeSize(Ext4Superblock superblock, int blockSize)
    {
        var size = superblock.InodeSize == 0 ? 256 : superblock.InodeSize;
        if (size < 128 || size > blockSize || (size & 3) != 0)
        {
            throw new FileSystemCorruptedException($"ext4 inode size {size} is invalid.");
        }

        return size;
    }

    private static void ValidateFeatures(Ext4Superblock superblock)
    {
        if ((superblock.FeatureIncompat & Ext4Superblock.IncompatCompression) != 0)
        {
            throw new FileSystemUnsupportedFeatureException("ext4 compression is not supported.");
        }

        if ((superblock.FeatureIncompat & Ext4Superblock.IncompatJournalDev) != 0)
        {
            throw new FileSystemUnsupportedFeatureException("ext4 external journal devices are not supported.");
        }

        if ((superblock.FeatureIncompat & Ext4Superblock.IncompatMmp) != 0)
        {
            throw new FileSystemUnsupportedFeatureException("ext4 MMP is not supported.");
        }

        if ((superblock.FeatureIncompat & 0x0010) != 0)
        {
            throw new FileSystemUnsupportedFeatureException("ext4 meta_bg is not supported.");
        }

        if ((superblock.FeatureIncompat & Ext4Superblock.IncompatDirData) != 0)
        {
            throw new FileSystemUnsupportedFeatureException("ext4 directory data in directory entries is not supported.");
        }

        if ((superblock.FeatureIncompat & Ext4Superblock.IncompatEncrypt) != 0)
        {
            throw new FileSystemUnsupportedFeatureException("ext4 encryption is not supported.");
        }

        if ((superblock.FeatureIncompat & Ext4Superblock.IncompatCasefold) != 0)
        {
            throw new FileSystemUnsupportedFeatureException("ext4 casefold is not supported.");
        }

        if ((superblock.FeatureCompat & Ext4Superblock.CompatFastCommit) != 0)
        {
            throw new FileSystemUnsupportedFeatureException("ext4 fast commit is not supported.");
        }

        if ((superblock.FeatureRoCompat & Ext4Superblock.RoCompatHasSnapshot) != 0)
        {
            throw new FileSystemUnsupportedFeatureException("ext4 snapshots are not supported.");
        }

        if ((superblock.FeatureRoCompat & Ext4Superblock.RoCompatBigalloc) != 0)
        {
            throw new FileSystemUnsupportedFeatureException("ext4 bigalloc is not supported.");
        }

        if ((superblock.FeatureRoCompat & Ext4Superblock.RoCompatReplica) != 0)
        {
            throw new FileSystemUnsupportedFeatureException("ext4 replica is not supported.");
        }

        if ((superblock.FeatureRoCompat & Ext4Superblock.RoCompatSharedBlocks) != 0)
        {
            throw new FileSystemUnsupportedFeatureException("ext4 shared blocks are not supported.");
        }

        if ((superblock.FeatureRoCompat & Ext4Superblock.RoCompatVerity) != 0)
        {
            throw new FileSystemUnsupportedFeatureException("ext4 verity is not supported.");
        }

        if ((superblock.FeatureRoCompat & Ext4Superblock.RoCompatOrphanPresent) != 0)
        {
            throw new FileSystemUnsupportedFeatureException("ext4 orphan_present is not supported.");
        }

        var unsupportedIncompat = superblock.FeatureIncompat & ~SupportedIncompatFeatures;
        if (unsupportedIncompat != 0)
        {
            throw new FileSystemUnsupportedFeatureException(
                $"ext4 image has unsupported incompatible features: 0x{unsupportedIncompat:X8}.");
        }

        var unsupportedRoCompat = superblock.FeatureRoCompat & ~SupportedRoCompatFeatures;
        if (unsupportedRoCompat != 0)
        {
            throw new FileSystemUnsupportedFeatureException(
                $"ext4 image has unsupported read-only compatible features: 0x{unsupportedRoCompat:X8}.");
        }
    }

    private static void ValidateOrphanState(Ext4Superblock superblock)
    {
        var pending = superblock.LastOrphan != 0
            || (superblock.State & 0x0004) != 0
            || superblock.HasOrphanPresent;
        if (superblock.HasOrphanFile)
        {
            if (superblock.OrphanFileInum == 0 || superblock.OrphanFileInum > superblock.InodesCount)
            {
                throw new FileSystemCorruptedException("ext4 orphan file inode number is invalid.");
            }

            if (superblock.NeedsRecovery)
            {
                throw new FileSystemUnsupportedFeatureException("ext4 orphan file recovery is not supported.");
            }

            if (pending)
            {
                throw new FileSystemUnsupportedFeatureException("ext4 pending orphan recovery is not supported.");
            }
        }
        else if (pending)
        {
            throw new FileSystemUnsupportedFeatureException("ext4 pending orphan inode recovery is not supported.");
        }
    }

    private Ext4BlockGroup[] ReadGroupDescriptors(Ext4Superblock superblock, int descSize, int groupCount,
        bool useOverlay, bool validateChecksums)
    {
        var gdtOffset = checked((long)(superblock.FirstDataBlock + 1) * _blockSize);
        var gdtLength = checked((long)groupCount * descSize);
        if (gdtLength > MaximumGroupDescriptorTableSize || gdtOffset < 0
            || gdtOffset > _stream.Length || gdtLength > _stream.Length - gdtOffset)
        {
            throw new FileSystemCorruptedException(
                "ext4 group descriptor table exceeds the image bounds or supported metadata limit.");
        }

        var descriptorsPerBlock = _blockSize / descSize;
        if (descriptorsPerBlock <= 0)
        {
            throw new FileSystemCorruptedException("ext4 group descriptors exceed the filesystem block size.");
        }

        var groups = new Ext4BlockGroup[groupCount];
        var baseBlock = (ulong)(gdtOffset / _blockSize);
        var remaining = groupCount;
        var group = 0;
        long blockIndex = 0;
        while (remaining > 0)
        {
            var block = useOverlay
                ? ReadMetadataBlock(baseBlock + (ulong)blockIndex)
                : ReadStreamBlock(baseBlock + (ulong)blockIndex);
            var count = Math.Min(descriptorsPerBlock, remaining);
            for (var i = 0; i < count; i++)
            {
                var descriptor = block.AsSpan(i * descSize, descSize);
                if (validateChecksums)
                {
                    Ext4Checksums.ValidateGroupDescriptorChecksum(group, descriptor, descSize, _checksumSeed);
                }

                groups[group++] = Ext4BlockGroup.FromBytes(descriptor, descSize);
            }

            remaining -= count;
            blockIndex++;
        }

        return groups;
    }

    private byte[] ReadSuperblockBytes(byte[] original)
    {
        var result = (byte[])original.Clone();
        if (_blockSize == 1024)
        {
            if (_journalOverlay.TryGetBlock(1, out var overlayBlock))
            {
                if (overlayBlock.Length < 1024)
                {
                    throw new FileSystemCorruptedException("ext4 journal overlay superblock block is truncated.");
                }

                overlayBlock.AsSpan(0, 1024).CopyTo(result.AsSpan(1024, 1024));
            }
        }
        else if (_journalOverlay.TryGetBlock(0, out var block))
        {
            var copy = Math.Min(block.Length, result.Length);
            block.AsSpan(0, copy).CopyTo(result);
        }

        return result;
    }

    private void ValidateBitmapChecksums()
    {
        if (!_metadataChecksum)
        {
            return;
        }

        var descSize = _superblock.EffectiveDescSize;
        var hasHigh = descSize >= 64;
        var blockBitmapBytes = checked((int)(_superblock.BlocksPerGroup / 8));
        var inodeBitmapBytes = checked((int)((_superblock.InodesPerGroup + 7) / 8));
        if (blockBitmapBytes <= 0 || inodeBitmapBytes <= 0
            || blockBitmapBytes > _blockSize || inodeBitmapBytes > _blockSize)
        {
            throw new FileSystemCorruptedException("ext4 bitmap size exceeds one block or is empty.");
        }

        for (var group = 0; group < _groups.Length; group++)
        {
            var descriptor = _groups[group];
            if ((descriptor.Flags & Ext4BlockGroup.FlagBlockUninit) == 0)
            {
                var bitmap = ReadMetadataBlock(descriptor.BlockBitmap);
                var stored = (uint)descriptor.BlockBitmapChecksumLo
                    | (hasHigh ? (uint)descriptor.BlockBitmapChecksumHi << 16 : 0u);
                if (!Ext4Checksums.BitmapChecksumMatches(bitmap, blockBitmapBytes, stored, hasHigh, _checksumSeed))
                {
                    throw new FileSystemCorruptedException(
                        $"EXT4 block bitmap checksum mismatch in block group {group}.");
                }
            }

            if ((descriptor.Flags & Ext4BlockGroup.FlagInodeUninit) == 0)
            {
                var bitmap = ReadMetadataBlock(descriptor.InodeBitmap);
                var stored = (uint)descriptor.InodeBitmapChecksumLo
                    | (hasHigh ? (uint)descriptor.InodeBitmapChecksumHi << 16 : 0u);
                if (!Ext4Checksums.BitmapChecksumMatches(bitmap, inodeBitmapBytes, stored, hasHigh, _checksumSeed))
                {
                    throw new FileSystemCorruptedException(
                        $"EXT4 inode bitmap checksum mismatch in block group {group}.");
                }
            }
        }
    }

    private Journal.JournalOverlay ReplayJournalIfNeeded()
    {
        var superblock = _superblock;
        var needsRecovery = superblock.NeedsRecovery;
        if (needsRecovery && !superblock.HasJournal)
        {
            throw new FileSystemCorruptedException(
                "ext4 image requires journal recovery but does not declare a journal.");
        }

        if (!superblock.HasJournal)
        {
            return Journal.JournalOverlay.Empty;
        }

        if (superblock.JournalInum == 0)
        {
            if (superblock.JournalDev != 0)
            {
                if (needsRecovery)
                {
                    throw new FileSystemUnsupportedFeatureException("External journal recovery is not supported.");
                }

                return Journal.JournalOverlay.Empty;
            }

            throw new FileSystemCorruptedException("ext4 image declares a journal but names no journal inode.");
        }

        if (superblock.JournalDev != 0 && needsRecovery)
        {
            throw new FileSystemUnsupportedFeatureException("External journal recovery is not supported.");
        }

        var journalInode = ReadInode(superblock.JournalInum);
        if (!journalInode.IsRegularFile || journalInode.Size <= 0 || journalInode.Size % _blockSize != 0)
        {
            throw new FileSystemCorruptedException($"ext4 journal inode {superblock.JournalInum} is invalid.");
        }

        var journalSize = journalInode.Size;
        if (journalSize > PartitionSize)
        {
            throw new FileSystemCorruptedException("ext4 journal inode exceeds the filesystem size.");
        }

        var firstPhysical = MapBlock(journalInode, 0);
        if (firstPhysical is null)
        {
            throw new FileSystemCorruptedException("ext4 journal inode maps no superblock block.");
        }

        var jsbBlock = new byte[_blockSize];
        ReadBlockTo((ulong)firstPhysical, jsbBlock, jsbBlock.Length);
        var jsb = Journal.JournalSuperblock.FromBytes(jsbBlock);
        Journal.Jbd2Parser.ValidateSuperblock(jsb);
        if (!jsb.VerifyChecksum(jsbBlock))
        {
            throw new FileSystemCorruptedException("JBD2 journal superblock checksum mismatch.");
        }

        if (jsb.BlockSize != (uint)_blockSize)
        {
            throw new FileSystemCorruptedException(
                $"JBD2 journal block size {jsb.BlockSize} does not match filesystem block size {_blockSize}.");
        }

        if (!needsRecovery)
        {
            if (!jsb.IsEmpty)
            {
                throw new FileSystemCorruptedException(
                    "ext4 journal contains recovery data but the filesystem does not request recovery.");
            }

            return Journal.JournalOverlay.Empty;
        }

        if (jsb.IsEmpty)
        {
            return Journal.JournalOverlay.Empty;
        }

        if (jsb.MaxLen < 2 || jsb.MaxLen > MaximumJournalBlocks
            || (long)jsb.MaxLen * _blockSize > journalSize)
        {
            throw new FileSystemCorruptedException("JBD2 journal length exceeds the journal inode.");
        }

        var transactions = Journal.Jbd2Parser.ScanTransactions(jsb, blockNumber =>
        {
            if (blockNumber == 0 || blockNumber >= jsb.MaxLen)
            {
                throw new FileSystemCorruptedException(
                    $"JBD2 journal block {blockNumber} lies outside the journal log.");
            }

            var physical = MapBlock(journalInode, blockNumber);
            if (physical is null)
            {
                throw new FileSystemCorruptedException(
                    $"JBD2 journal block {blockNumber} is not mapped by the journal inode.");
            }

            var blockData = new byte[_blockSize];
            ReadBlockTo(checked((ulong)physical), blockData, blockData.Length);
            return blockData;
        });

        foreach (var transaction in transactions)
        {
            foreach (var blockNumber in transaction.BlockMap.Keys)
            {
                if (blockNumber < 0 || (ulong)blockNumber >= superblock.BlocksCount)
                {
                    throw new FileSystemCorruptedException(
                        $"JBD2 replayed block {blockNumber} lies outside the filesystem.");
                }
            }
        }

        return Journal.TransactionReplayer.Replay(transactions);
    }

    /// <summary>
    /// Reports whether one block group stores a backup superblock and descriptor table copy.
    /// <para>判断某个块组是否保存超级块与组描述符表备份。</para>
    /// </summary>
    /// <param name="group">Zero-based block group index. <para>从零开始的块组编号。</para></param>
    /// <returns><see langword="true"/> when the group stores superblock copies; otherwise <see langword="false"/>.
    /// <para>该组保存超级块备份时为 <see langword="true"/>，否则为 <see langword="false"/>。</para></returns>
    public bool GroupHasSuperblock(uint group)
    {
        if (group == 0)
        {
            return true;
        }

        if (_superblock.HasSparseSuper2)
        {
            return group == _superblock.BackupGroup1 || group == _superblock.BackupGroup2;
        }

        if (!_superblock.HasSparseSuper)
        {
            return false;
        }

        if (group is 1 or 3 or 5 or 7)
        {
            return true;
        }

        foreach (var @base in SparseSuperGroupBases)
        {
            for (var power = @base; power <= group && power <= uint.MaxValue / @base; power *= @base)
            {
                if (power == group)
                {
                    return true;
                }
            }
        }

        return false;
    }

    /// <summary>
    /// Walks the directory tree from the root inode (2) and returns all entries (files, directories and symlinks) with their relative paths.
    /// <para>从根 inode（2）遍历目录树，返回所有条目（文件、目录与符号链接）及其相对路径。</para>
    /// </summary>
    /// <returns>A snapshot list of every non-root entry in walk order; the root itself is not included.
    /// <para>除根目录外全部条目的快照列表，按遍历顺序排列；不包含根本身。</para></returns>
    public IReadOnlyList<Ext4FileEntry> ListFiles()
    {
        _readCancellation.ThrowIfCancellationRequested();
        if (!_walked)
        {
            WalkDirectory(RootInodeNumber, string.Empty, new HashSet<uint>(), 0);
            _walked = true;
        }

        return [.. _entries.Values];
    }

    /// <summary>Returns the root inode metadata together with the file-browser listing; <see cref="ListFiles"/> is unchanged.
    /// <para>返回文件浏览器列表并附带根 inode 的元数据；<see cref="ListFiles"/> 保持不变。</para>
    /// </summary>
    /// <returns>The root entry under path <c>"."</c> followed by the <see cref="ListFiles"/> snapshot.
    /// <para>以 <c>"."</c> 为路径的根条目，其后跟随 <see cref="ListFiles"/> 的快照。</para></returns>
    public IReadOnlyList<Ext4FileEntry> ListEntriesWithRoot()
    {
        var entries = ListFiles();
        return [CreateRootEntry(), .. entries];
    }

    private Ext4FileEntry CreateRootEntry()
    {
        var root = ReadInode(RootInodeNumber);
        if (!root.IsDirectory)
        {
            throw new FileSystemCorruptedException("ext4 root inode is not a directory.");
        }

        var xattrs = MergeXattrs(
            ParseInlineXattrs(_inodeBuffer, _inodeSize),
            ReadExternalXattrBlock(root));
        return new Ext4FileEntry(".", root.Size, RootInodeNumber, Ext4EntryKind.Directory,
            Xattrs: xattrs, Uid: root.Uid, Gid: root.Gid, Mode: root.Mode, Flags: root.Flags)
        {
            Metadata = root.Metadata,
        };
    }

    /// <summary>
    /// Writes the full content of the file at path to output, zero-filling sparse holes.
    /// <para>将 path 处文件的完整内容写入 output，稀疏洞补零；符号链接输出其目标字节。</para>
    /// </summary>
    /// <param name="path">Exact stored path as returned by <see cref="ListFiles"/>; a missing path throws <see cref="FileNotFoundException"/> and a directory is rejected with <see cref="InvalidOperationException"/>.
    /// <para>必须是 <see cref="ListFiles"/> 返回的精确存储路径；路径不存在时抛出 <see cref="FileNotFoundException"/>，目录会以 <see cref="InvalidOperationException"/> 拒绝。</para></param>
    /// <param name="output">Writable destination stream written at its current position; it is never flushed or closed here.
    /// <para>按当前位置写入的可写目标流；本方法不刷新也不关闭它。</para></param>
    /// <exception cref="FileSystemCorruptedException">The content exceeds <see cref="MaximumOutputBytes"/>, or a metadata checksum or extent structure is invalid.
    /// <para>内容超过 <see cref="MaximumOutputBytes"/>，或元数据校验和、extent 结构非法。</para></exception>
    public void ReadFile(string path, Stream output)
    {
        _readCancellation.ThrowIfCancellationRequested();
        ArgumentNullException.ThrowIfNull(output);
        var entry = FindEntry(path);
        if (entry.Kind == Ext4EntryKind.Directory)
        {
            throw new InvalidOperationException($"Cannot read a directory as a file: '{path}'.");
        }

        if (entry.Kind == Ext4EntryKind.Symlink)
        {
            var targetBytes = ReadSymlinkTargetBytes(ReadInode(entry.Inode));
            if (targetBytes.Length > _maximumOutputBytes)
            {
                throw new FileSystemCorruptedException(
                    $"EXT4 symlink target exceeds the {_maximumOutputBytes}-byte output budget.");
            }

            output.Write(targetBytes);
            return;
        }

        if (Ext4HostRestore.IsSpecialNode(entry.Mode))
        {
            return;
        }

        if (entry.Size > _maximumOutputBytes)
        {
            throw new FileSystemCorruptedException(
                $"EXT4 file '{path}' of {entry.Size} bytes exceeds the {_maximumOutputBytes}-byte output budget.");
        }

        if (entry.Size == 0)
        {
            return;
        }

        var inode = ReadInode(entry.Inode);
        if (inode.HasInlineData)
        {
            if (entry.Size > inode.InlineData.Length)
            {
                throw new FileSystemCorruptedException(
                    $"EXT4 inline file '{path}' exceeds its inline capacity.");
            }

            output.Write(inode.InlineData, 0, (int)entry.Size);
            return;
        }

        ReadInodeContent(inode, entry.Size, output);
    }

    /// <summary>
    /// Extracts the whole filesystem tree into outputDirectory.
    /// <para>将整个文件系统树提取到 outputDirectory。</para>
    /// </summary>
    /// <param name="outputDirectory">Host directory that receives the tree; created when absent. <para>接收目录树的主机目录；不存在时创建。</para></param>
    /// <param name="overwrite">When <c>false</c>, host entries that already exist are skipped. <para>为 <c>false</c> 时跳过主机上已存在的条目。</para></param>
    /// <param name="progress">Reports processed/total entry counts; <see langword="null"/> disables reporting. <para>报告 已处理条目数/总条目数；<see langword="null"/> 表示不报告。</para></param>
    public void ExtractToDirectory(string outputDirectory, bool overwrite = true, IProgress<(int processed, int total)>? progress = null)
        => ExtractToDirectory(outputDirectory, null, CancellationToken.None, overwrite, progress);

    /// <summary>Extracts with measured output bytes and cancellation, including writes within a large file.
    /// <para>带字节计量与取消的提取，取消粒度可深入单个大文件的写入过程。</para>
    /// </summary>
    /// <param name="outputDirectory">Host directory that receives the tree; created when absent. <para>接收目录树的主机目录；不存在时创建。</para></param>
    /// <param name="byteProgress">Receives counted output bytes against the estimated total; symbolic links contribute their UTF-8 target length and special nodes contribute nothing. <para>接收相对估算总量的已计输出字节；符号链接按其目标的 UTF-8 长度计入，特殊节点不计入。</para></param>
    /// <param name="cancellationToken">Checked before each entry and inside content writes; extraction is not rolled back on cancellation. <para>在每个条目前及内容写入过程中检查；取消时不回滚已提取内容。</para></param>
    /// <param name="overwrite">When <c>false</c>, host entries that already exist are skipped. <para>为 <c>false</c> 时跳过主机上已存在的条目。</para></param>
    /// <param name="progress">Reports processed/total entry counts; <see langword="null"/> disables reporting. <para>报告 已处理条目数/总条目数；<see langword="null"/> 表示不报告。</para></param>
    /// <remarks>
    /// Relative symbolic links become real host links when the host allows it and otherwise become text files, counted by <see cref="SymlinkFallbacks"/>. Hard-linked regular files become host hard links when possible and otherwise become independent files, counted by <see cref="HardlinkFallbacks"/>. Character devices, block devices, FIFOs and sockets are recreated when the host allows it and otherwise become empty placeholder files, counted by <see cref="SpecialFileFallbacks"/>. Modes, ownership, timestamps and extended attributes are applied within the host capabilities, with failures per entry counted by <see cref="MetadataFallbacks"/>; the source image remains the authoritative record for preserved rebuilds.
    /// <para>相对符号链接在宿主允许时建为真实链接，否则写成文本文件并计入 <see cref="SymlinkFallbacks"/>。硬链接常规文件在可行时建为宿主硬链接，否则写成独立文件并计入 <see cref="HardlinkFallbacks"/>。字符设备、块设备、FIFO 与套接字在宿主允许时重建，否则写成空占位文件并计入 <see cref="SpecialFileFallbacks"/>。模式、属主、时间戳与扩展属性在宿主能力范围内应用，逐条目失败计入 <see cref="MetadataFallbacks"/>；源镜像仍是保留重建的权威记录。</para>
    /// </remarks>
    /// <exception cref="FileSystemCorruptedException">The cumulative output would exceed <see cref="MaximumOutputBytes"/>, or a source structure or metadata checksum is invalid.
    /// <para>累计输出将超过 <see cref="MaximumOutputBytes"/>，或源结构、元数据校验和非法。</para></exception>
    public void ExtractToDirectory(string outputDirectory, IProgress<(long Processed, long Total)>? byteProgress,
        CancellationToken cancellationToken, bool overwrite = true, IProgress<(int processed, int total)>? progress = null)
    {
        ArgumentException.ThrowIfNullOrWhiteSpace(outputDirectory);
        _readCancellation.ThrowIfCancellationRequested();
        ExtractToDirectoryCore(outputDirectory, byteProgress, cancellationToken, overwrite, progress);
    }

    /// <summary>
    /// Releases resources owned by this instance.
    /// <para>释放此实例持有的资源。</para>
    /// </summary>
    public void Dispose()
    {
        _stream.Dispose();
    }

    private Ext4FileEntry FindEntry(string path)
    {
        ArgumentException.ThrowIfNullOrEmpty(path);
        ListFiles();
        if (!_entries.TryGetValue(path, out var entry))
        {
            throw new FileNotFoundException($"No such file in ext4 image: '{path}'.", path);
        }

        return entry;
    }

    private void WalkDirectory(uint dirInode, string prefix, HashSet<uint> visitedDirectories, int depth)
    {
        _readCancellation.ThrowIfCancellationRequested();
        if (depth > MaxDirectoryDepth)
        {
            throw new FileSystemCorruptedException($"ext4 directory tree exceeds the maximum depth of {MaxDirectoryDepth}.");
        }

        if (!visitedDirectories.Add(dirInode))
        {
            throw new FileSystemCorruptedException($"ext4 directory cycle detected at inode {dirInode}.");
        }

        var inode = ReadInode(dirInode);
        if (!inode.IsDirectory)
        {
            throw new FileSystemCorruptedException($"ext4 directory inode {dirInode} is not a directory.");
        }

        long blockCount;
        if (inode.HasInlineData)
        {
            blockCount = 2;
        }
        else
        {
            if (inode.Size < 0)
            {
                throw new FileSystemCorruptedException($"ext4 directory inode {dirInode} has a negative size.");
            }

            blockCount = (inode.Size + _blockSize - 1) / _blockSize;
            if (blockCount > (long)_superblock.BlocksCount || blockCount > uint.MaxValue)
            {
                throw new FileSystemCorruptedException($"ext4 directory inode {dirInode} exceeds the filesystem block count.");
            }
        }

        for (long logical = 0; logical < blockCount; logical++)
        {
            byte[] block;
            int blockLength;
            if (inode.HasInlineData)
            {
                if (inode.InlineData.Length < 60)
                {
                    throw new FileSystemCorruptedException($"ext4 inline directory inode {dirInode} has no inline area.");
                }

                if (logical == 0)
                {
                    block = inode.InlineData.AsSpan(4, 56).ToArray();
                    blockLength = 56;
                }
                else
                {
                    block = inode.InlineData.AsSpan(60).ToArray();
                    blockLength = block.Length;
                }
            }
            else
            {
                var physical = MapBlock(inode, (uint)logical);
                if (physical is null)
                {
                    continue;
                }

                block = ReadBlock((ulong)physical);
                blockLength = _blockSize;
                if (_metadataChecksum)
                {
                    Ext4Checksums.ValidateDirectoryBlockChecksum(block, inode.InodeNumber,
                        inode.Metadata.Generation, _checksumSeed);
                }
            }

            foreach (var entry in Ext4DirectoryEntry.Enumerate(block.AsSpan(0, blockLength)))
            {
                _readCancellation.ThrowIfCancellationRequested();
                if (entry.Inode == 0 || entry.Name.Length == 0)
                {
                    continue;
                }

                if (entry.Name is "." or "..")
                {
                    continue;
                }

                if (!IsSafeName(entry.Name))
                {
                    continue;
                }

                var childPath = prefix.Length == 0 ? entry.Name : prefix + "/" + entry.Name;
                if (_visitedEntries >= _maximumEntries || childPath.Length > _maximumPathCharacters - _pathCharacters)
                {
                    throw new FileSystemCorruptedException("ext4 directory enumeration exceeds its entry or path budget.");
                }

                _visitedEntries++;
                _pathCharacters += childPath.Length;
                var child = ReadInode(entry.Inode);
                var childXattrs = MergeXattrs(
                    ParseInlineXattrs(_inodeBuffer, _inodeSize),
                    ReadExternalXattrBlock(child));
                var kind = ClassifyKind(entry.FileType, child);
                var symlinkTarget = kind == Ext4EntryKind.Symlink ? ReadSymlinkTarget(child) : null;
                var deviceId = Ext4HostRestore.IsDeviceNode(child.Mode)
                    ? child.BlockPointers[0] != 0 ? child.BlockPointers[0] : child.BlockPointers[1]
                    : 0u;
                if (!_entries.TryAdd(childPath, new Ext4FileEntry(childPath, child.Size, entry.Inode, kind,
                        symlinkTarget, childXattrs, child.Uid, child.Gid, child.Mode, deviceId, child.Flags)
                {
                    Metadata = child.Metadata,
                }))
                {
                    throw new FileSystemCorruptedException($"Duplicate ext4 directory entry path '{childPath}'.");
                }

                if (kind == Ext4EntryKind.Directory)
                {
                    WalkDirectory(entry.Inode, childPath, visitedDirectories, depth + 1);
                }
            }
        }
    }

    private static Ext4EntryKind ClassifyKind(byte fileType, Ext4Inode inode)
        => fileType switch
        {
            Ext4DirectoryEntry.TypeRegular => Ext4EntryKind.File,
            Ext4DirectoryEntry.TypeDirectory => Ext4EntryKind.Directory,
            Ext4DirectoryEntry.TypeSymlink => Ext4EntryKind.Symlink,
            _ => inode.IsDirectory ? Ext4EntryKind.Directory : inode.IsSymlink ? Ext4EntryKind.Symlink : Ext4EntryKind.File,
        };

    private static bool IsSafeName(string name)
        => !name.Contains('/') && !name.Contains('\0') && name != "." && name != "..";

    private Dictionary<string, byte[]>? ParseInlineXattrs(byte[] inodeRaw, int inodeSize)
    {
        if (inodeSize <= 132)
        {
            return null;
        }

        var extraIsiz = BinaryPrimitives.ReadUInt16LittleEndian(inodeRaw.AsSpan(128, 2));
        if (extraIsiz < 4 || 128 + extraIsiz + 4 > inodeSize)
        {
            return null;
        }

        var xattrStart = 128 + extraIsiz;
        var magic = BinaryPrimitives.ReadUInt32LittleEndian(inodeRaw.AsSpan(xattrStart, 4));
        if (magic != Ext4Xattr.Magic)
        {
            return null;
        }

        return ReadXattrEntries(inodeRaw.AsSpan(0, inodeSize).ToArray(), xattrStart + 4, xattrStart + 4);
    }

    private static IReadOnlyDictionary<string, byte[]>? MergeXattrs(
        Dictionary<string, byte[]>? inline,
        Dictionary<string, byte[]>? external)
    {
        if (inline is null && external is null)
        {
            return null;
        }

        var merged = new Dictionary<string, byte[]>(StringComparer.Ordinal);
        if (inline is not null)
        {
            foreach (var pair in inline)
            {
                merged[pair.Key] = pair.Value;
            }
        }

        if (external is not null)
        {
            foreach (var pair in external)
            {
                if (!merged.TryAdd(pair.Key, pair.Value))
                {
                    throw new FileSystemCorruptedException($"Duplicate EXT4 xattr: {pair.Key}");
                }
            }
        }

        return merged;
    }

    private Dictionary<string, byte[]>? ReadExternalXattrBlock(Ext4Inode inode)
    {
        if (inode.FileAcl == 0)
        {
            return null;
        }

        var blockNumber = inode.FileAcl;
        if (blockNumber >= _superblock.BlocksCount)
        {
            throw new FileSystemCorruptedException(
                $"EXT4 external xattr block {blockNumber} lies outside the filesystem.");
        }

        var block = ReadBlock(blockNumber);
        var magic = BinaryPrimitives.ReadUInt32LittleEndian(block.AsSpan(0, 4));
        if (magic != Ext4Xattr.Magic)
        {
            throw new FileSystemCorruptedException("Invalid EXT4 external xattr magic.");
        }

        if (BinaryPrimitives.ReadUInt32LittleEndian(block.AsSpan(8)) != 1
            || BinaryPrimitives.ReadUInt32LittleEndian(block.AsSpan(4)) == 0)
        {
            throw new FileSystemCorruptedException("Invalid EXT4 external xattr block header.");
        }

        if (_metadataChecksum)
        {
            Ext4Checksums.ValidateXattrBlockChecksum(block, blockNumber, _checksumSeed);
        }

        return ReadXattrEntries(block, Ext4Xattr.ExternalHeaderSize, 0);
    }

    private Dictionary<string, byte[]>? ReadXattrEntries(byte[] bytes, int first, int valueBase)
    {
        var pending = new List<(string Name, uint Inode, int Absolute, int Size)>();
        var position = first;
        while (position <= bytes.Length - 4)
        {
            _readCancellation.ThrowIfCancellationRequested();
            if (BinaryPrimitives.ReadUInt32LittleEndian(bytes.AsSpan(position)) == 0)
            {
                var entriesEnd = position + 4;
                return MaterializeXattrEntries(pending, bytes, entriesEnd);
            }

            if (position > bytes.Length - Ext4Xattr.EntryHeaderSize)
            {
                throw new FileSystemCorruptedException("Truncated EXT4 xattr entry.");
            }

            var nameLength = bytes[position];
            var entryLength = (Ext4Xattr.EntryHeaderSize + nameLength + 3) & ~3;
            if (entryLength > bytes.Length - position)
            {
                throw new FileSystemCorruptedException("Truncated EXT4 xattr name.");
            }

            var nameIndex = bytes[position + 1];
            string suffix;
            try
            {
                suffix = Extraction.PortableExtractionPaths.NameEncoding.GetString(
                    bytes.AsSpan(position + Ext4Xattr.EntryHeaderSize, nameLength));
            }
            catch (DecoderFallbackException ex)
            {
                throw new FileSystemCorruptedException("EXT4 xattr name is not valid UTF-8.", ex);
            }

            var name = ResolveXattrName(nameIndex, suffix);
            var offset = BinaryPrimitives.ReadUInt16LittleEndian(bytes.AsSpan(position + 2));
            var inode = BinaryPrimitives.ReadUInt32LittleEndian(bytes.AsSpan(position + 4));
            var size = BinaryPrimitives.ReadUInt32LittleEndian(bytes.AsSpan(position + 8));
            if (size > Ext4Xattr.MaxValueSize)
            {
                throw new FileSystemCorruptedException("EXT4 xattr value exceeds the supported 64 KiB limit.");
            }

            int absolute;
            if (inode != 0)
            {
                if (!_superblock.HasEaInode || offset != 0)
                {
                    throw new FileSystemCorruptedException("Invalid EXT4 EA inode reference.");
                }

                absolute = -1;
            }
            else
            {
                var candidate = (long)valueBase + offset;
                if (size != 0 && (candidate < first || candidate > bytes.Length || size > bytes.Length - candidate))
                {
                    throw new FileSystemCorruptedException("EXT4 xattr value exceeds its container.");
                }

                absolute = candidate >= 0 && candidate <= bytes.Length ? (int)candidate : -1;
                if (size != 0 && absolute < 0)
                {
                    throw new FileSystemCorruptedException("EXT4 xattr value exceeds its container.");
                }
            }

            pending.Add((name, inode, absolute, (int)size));
            position += entryLength;
        }

        throw new FileSystemCorruptedException("Missing EXT4 xattr entry terminator.");
    }

    private Dictionary<string, byte[]>? MaterializeXattrEntries(
        List<(string Name, uint Inode, int Absolute, int Size)> pending, byte[] bytes, int entriesEnd)
    {
        if (pending.Count == 0)
        {
            return null;
        }

        var result = new Dictionary<string, byte[]>(StringComparer.Ordinal);
        var ranges = new List<(int Start, int End)>();
        foreach (var (name, inode, absolute, size) in pending)
        {
            byte[] value;
            if (inode != 0)
            {
                value = ReadEaInodeValue(inode, (uint)size);
            }
            else
            {
                if (size != 0)
                {
                    if (absolute < entriesEnd || absolute < 0 || absolute > bytes.Length
                        || size > bytes.Length - absolute)
                    {
                        throw new FileSystemCorruptedException("EXT4 xattr value overlaps its entries or exceeds its container.");
                    }

                    ranges.Add((absolute, absolute + size));
                    value = bytes.AsSpan(absolute, size).ToArray();
                }
                else
                {
                    value = [];
                }
            }

            if (!result.TryAdd(name, value))
            {
                throw new FileSystemCorruptedException($"Duplicate EXT4 xattr: {name}");
            }
        }

        ranges.Sort(static (left, right) => left.Start.CompareTo(right.Start));
        for (var i = 1; i < ranges.Count; i++)
        {
            if (ranges[i].Start < ranges[i - 1].End)
            {
                throw new FileSystemCorruptedException("EXT4 xattr values overlap.");
            }
        }

        return result;
    }

    private static string ResolveXattrName(byte nameIndex, string suffix)
    {
        if (nameIndex < XattrNameIndexPrefixes.Length)
        {
            var prefix = XattrNameIndexPrefixes[nameIndex];
            if (nameIndex is 2 or 3)
            {
                return prefix;
            }

            return prefix + suffix;
        }

        throw new NotSupportedException($"Unknown EXT4 xattr namespace index {nameIndex}.");
    }

    private byte[] ReadEaInodeValue(uint eaInodeNumber, uint expectedSize)
    {
        if (eaInodeNumber == 0)
        {
            throw new FileSystemCorruptedException("Invalid EXT4 EA inode number.");
        }

        var eaInode = ReadInode(eaInodeNumber);
        if (!eaInode.IsRegularFile || eaInode.Size != expectedSize || eaInode.Size > Ext4Xattr.MaxValueSize
            || (eaInode.Flags & Ext4Inode.FlagEaInode) == 0)
        {
            throw new FileSystemCorruptedException("Invalid EXT4 EA inode size, mode or flags.");
        }

        var size = checked((int)eaInode.Size);
        if (size <= 0)
        {
            return [];
        }

        using var ms = new MemoryStream(size);
        ReadInodeContent(eaInode, size, ms);
        return ms.GetBuffer().AsSpan(0, (int)ms.Length).ToArray();
    }

    private string? ReadSymlinkTarget(Ext4Inode inode)
    {
        var bytes = ReadSymlinkTargetBytes(inode);
        return Encoding.UTF8.GetString(bytes);
    }

    private byte[] ReadSymlinkTargetBytes(Ext4Inode inode)
    {
        if (inode.Size < 0 || inode.Size > MaxSymlinkTargetBytes)
        {
            throw new FileSystemCorruptedException($"EXT4 symlink target size {inode.Size} is invalid.");
        }

        var size = (int)inode.Size;
        if (inode.HasInlineData)
        {
            if (size > inode.InlineData.Length)
            {
                throw new FileSystemCorruptedException("EXT4 inline symlink target exceeds its inline capacity.");
            }

            return inode.InlineData.AsSpan(0, size).ToArray();
        }

        if (!inode.HasExtents && inode.BlocksLo == 0 && size <= 60)
        {
            return inode.BlockData.AsSpan(0, size).ToArray();
        }

        using var ms = new MemoryStream(size);
        ReadInodeContent(inode, size, ms);
        return ms.ToArray();
    }

    private void ReadInodeContent(Ext4Inode inode, long size, Stream output)
    {
        _readCancellation.ThrowIfCancellationRequested();
        if (size < 0)
        {
            throw new FileSystemCorruptedException("EXT4 inode declares a negative size.");
        }

        if (inode.HasInlineData)
        {
            if (size > inode.InlineData.Length)
            {
                throw new FileSystemCorruptedException("EXT4 inline file size exceeds the inline capacity.");
            }

            var length = (int)size;
            if (length > 0)
            {
                output.Write(inode.InlineData, 0, length);
            }

            return;
        }

        var blockCount = (size + _blockSize - 1) / _blockSize;
        if (blockCount > (long)_superblock.BlocksCount)
        {
            throw new FileSystemCorruptedException("EXT4 file extent exceeds the filesystem block count.");
        }

        var buffer = ArrayPool<byte>.Shared.Rent(_blockSize);
        try
        {
            var remaining = size;
            for (var logical = 0L; logical < blockCount; logical++)
            {
                _readCancellation.ThrowIfCancellationRequested();
                var physical = MapBlock(inode, checked((uint)logical));
                buffer.AsSpan(0, _blockSize).Clear();
                if (physical is not null)
                {
                    ReadBlockTo((ulong)physical, buffer, _blockSize);
                }

                var writeLength = (int)Math.Min(remaining, _blockSize);
                output.Write(buffer, 0, writeLength);
                remaining -= writeLength;
            }
        }
        finally
        {
            ArrayPool<byte>.Shared.Return(buffer);
        }
    }

    private Ext4Inode ReadInode(uint inodeNumber)
    {
        if (inodeNumber == 0 || inodeNumber > _superblock.InodesCount)
        {
            throw new FileSystemCorruptedException(
                $"ext4 inode number {inodeNumber} is out of range (1..{_superblock.InodesCount}).");
        }

        var group = (int)(((long)inodeNumber - 1) / _superblock.InodesPerGroup);
        if (group >= _groups.Length)
        {
            throw new FileSystemCorruptedException(
                $"ext4 inode number {inodeNumber} maps outside the {_groups.Length} block groups.");
        }

        var inodeTable = _groups[group].InodeTable;
        if (inodeTable >= _superblock.BlocksCount)
        {
            throw new FileSystemCorruptedException(
                $"ext4 inode table for inode {inodeNumber} lies outside the filesystem bounds.");
        }

        var localIndex = ((long)inodeNumber - 1) % _superblock.InodesPerGroup;
        var offset = checked((long)inodeTable * _blockSize + localIndex * _inodeSize);
        if (offset < 0 || offset > _stream.Length - _inodeSize
            || offset > PartitionSize - _inodeSize)
        {
            throw new FileSystemCorruptedException(
                $"ext4 inode table for inode {inodeNumber} lies outside the image bounds.");
        }

        ReadImageBytes(offset, _inodeBuffer);
        var inode = Ext4Inode.FromBytes(_inodeBuffer, _inodeSize) with { InodeNumber = inodeNumber };
        if ((inode.Flags & UnsupportedInodeFlags) != 0)
        {
            throw new FileSystemUnsupportedFeatureException(
                $"EXT4 inode {inodeNumber} uses unsupported flags 0x{inode.Flags & UnsupportedInodeFlags:X8}.");
        }

        if (_metadataChecksum)
        {
            Ext4Checksums.ValidateInodeChecksum(_inodeBuffer, _inodeSize, inodeNumber,
                inode.Metadata.Generation, _checksumSeed);
        }

        return inode;
    }

    private byte[] ReadBlock(ulong physicalBlock)
    {
        if (_metadataBlockCache.TryGetValue(physicalBlock, out var entry))
        {
            _metadataBlockCache[physicalBlock] = (entry.Data, ++_cacheTick);
            return entry.Data;
        }

        var buffer = new byte[_blockSize];
        ReadBlockTo(physicalBlock, buffer, buffer.Length);
        if (_metadataBlockCache.Count >= MaxCachedMetadataBlocks)
        {
            EvictLeastRecentlyUsedMetadataBlock();
        }

        _metadataBlockCache[physicalBlock] = (buffer, ++_cacheTick);
        return buffer;
    }

    private void EvictLeastRecentlyUsedMetadataBlock()
    {
        var oldestStamp = long.MaxValue;
        ulong oldestKey = 0;
        foreach (var (key, value) in _metadataBlockCache)
        {
            if (value.Stamp < oldestStamp)
            {
                oldestStamp = value.Stamp;
                oldestKey = key;
            }
        }

        _metadataBlockCache.Remove(oldestKey);
    }

    private byte[] ReadMetadataBlock(ulong physicalBlock)
    {
        var buffer = new byte[_blockSize];
        ReadBlockTo(physicalBlock, buffer, buffer.Length);
        return buffer;
    }

    private byte[] ReadStreamBlock(ulong physicalBlock)
    {
        var buffer = new byte[_blockSize];
        ReadStreamBlockTo(physicalBlock, buffer);
        return buffer;
    }

    private void ReadStreamBlockTo(ulong physicalBlock, byte[] buffer)
    {
        if (physicalBlock >= _superblock.BlocksCount)
        {
            throw new FileSystemCorruptedException(
                $"ext4 block {physicalBlock} lies outside the filesystem bounds.");
        }

        var offset = PhysicalOffset(physicalBlock);
        ReadStreamAt(offset, buffer);
    }

    private void ReadBlockTo(ulong physicalBlock, byte[] buffer, int length)
    {
        if (physicalBlock >= _superblock.BlocksCount)
        {
            throw new FileSystemCorruptedException(
                $"ext4 block {physicalBlock} lies outside the filesystem bounds.");
        }

        if (_journalOverlay.TryGetBlock((long)physicalBlock, out var overlayData))
        {
            if (length < 0 || overlayData.Length < length)
            {
                throw new FileSystemCorruptedException("ext4 journal overlay block is truncated.");
            }

            overlayData.AsSpan(0, length).CopyTo(buffer.AsSpan(0, length));
            return;
        }

        var offset = PhysicalOffset(physicalBlock);
        ReadStreamAt(offset, buffer.AsSpan(0, length));
    }

    private long PhysicalOffset(ulong physicalBlock)
    {
        if (physicalBlock > (ulong)(long.MaxValue / _blockSize))
        {
            throw new FileSystemCorruptedException("ext4 physical block offset overflows.");
        }

        return checked((long)physicalBlock * _blockSize);
    }

    private void ReadStreamAt(long offset, Span<byte> destination)
    {
        _readCancellation.ThrowIfCancellationRequested();
        if (offset < 0 || offset > _stream.Length || destination.Length > _stream.Length - offset)
        {
            throw new FileSystemCorruptedException(
                $"ext4 read range at {offset} of {destination.Length} bytes lies outside the image (length {_stream.Length}).");
        }

        _stream.Position = offset;
        try
        {
            _stream.ReadExactly(destination);
        }
        catch (EndOfStreamException ex)
        {
            throw new FileSystemCorruptedException("ext4 read was truncated by the image.", ex);
        }
    }

    private void ReadImageBytes(long offset, Span<byte> destination)
    {
        _readCancellation.ThrowIfCancellationRequested();
        if (offset < 0 || offset > _stream.Length || destination.Length > _stream.Length - offset)
        {
            throw new FileSystemCorruptedException(
                $"ext4 read range at {offset} of {destination.Length} bytes lies outside the image (length {_stream.Length}).");
        }

        var copied = 0;
        while (copied < destination.Length)
        {
            var absolute = offset + copied;
            var block = (ulong)(absolute / _blockSize);
            var within = (int)(absolute % _blockSize);
            var chunk = Math.Min(destination.Length - copied, _blockSize - within);
            if (_journalOverlay.TryGetBlock((long)block, out var overlayData))
            {
                if (within + chunk > overlayData.Length)
                {
                    throw new FileSystemCorruptedException("ext4 journal overlay block is truncated.");
                }

                overlayData.AsSpan(within, chunk).CopyTo(destination.Slice(copied, chunk));
            }
            else
            {
                _stream.Position = absolute;
                try
                {
                    _stream.ReadExactly(destination.Slice(copied, chunk));
                }
                catch (EndOfStreamException ex)
                {
                    throw new FileSystemCorruptedException("ext4 read was truncated by the image.", ex);
                }
            }

            copied += chunk;
        }
    }

    private long? MapBlock(Ext4Inode inode, uint logicalBlock)
    {
        if (inode.HasInlineData)
        {
            return null;
        }

        if (inode.HasExtents)
        {
            Action<ulong, ReadOnlySpan<byte>>? validate = _metadataChecksum
                ? (_, block) => Ext4Checksums.ValidateExtentBlockChecksum(block, inode.InodeNumber,
                    inode.Metadata.Generation, _checksumSeed)
                : null;
            return Ext4Extent.Resolve(inode.BlockData, logicalBlock, ReadBlock, validate);
        }

        return MapIndirect(inode, logicalBlock);
    }

    private long? MapIndirect(Ext4Inode inode, uint logicalBlock)
    {
        var pointersPerBlock = _blockSize / 4;
        var pointers = inode.BlockPointers;
        if (logicalBlock < MaxExtentLeafPointers)
        {
            return pointers[logicalBlock] == 0 ? null : pointers[logicalBlock];
        }

        var x = (long)logicalBlock - MaxExtentLeafPointers;
        if (x < pointersPerBlock)
        {
            return pointers[12] == 0 ? null : ReadPointerBlock(pointers[12], (int)x);
        }

        x -= pointersPerBlock;
        var perDouble = (long)pointersPerBlock * pointersPerBlock;
        if (x < perDouble)
        {
            if (pointers[13] == 0)
            {
                return null;
            }

            var level1 = (int)(x / pointersPerBlock);
            var level2 = (int)(x % pointersPerBlock);
            var next1 = ReadPointerBlock(pointers[13], level1);
            if (next1 is null || next1 == 0)
            {
                return null;
            }

            return ReadPointerBlock(next1.Value, level2);
        }

        x -= perDouble;
        if (x >= perDouble * pointersPerBlock)
        {
            return null;
        }

        if (pointers[14] == 0)
        {
            return null;
        }

        var level1Double = (int)(x / perDouble);
        x %= perDouble;
        var nextDouble = ReadPointerBlock(pointers[14], level1Double);
        if (nextDouble is null || nextDouble == 0)
        {
            return null;
        }

        var next2 = ReadPointerBlock(nextDouble.Value, (int)(x / pointersPerBlock));
        if (next2 is null || next2 == 0)
        {
            return null;
        }

        return ReadPointerBlock(next2.Value, (int)(x % pointersPerBlock));
    }

    private uint? ReadPointerBlock(uint blockNumber, int index)
    {
        var data = ReadBlock(blockNumber);
        var address = BinaryPrimitives.ReadUInt32LittleEndian(data.AsSpan(index * 4, 4));
        return address == 0 ? null : address;
    }
}