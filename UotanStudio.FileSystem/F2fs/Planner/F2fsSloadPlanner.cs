using UotanStudio.Diagnostics;
using UotanStudio.FileSystem.Metadata;

namespace UotanStudio.FileSystem.F2fs.Planner;

/// <summary>
/// Thrown when the tree-loading tree does not fit the formatted image's user or node block capacity, allowing the caller to enlarge the image and retry.
/// <para>目录树装载超出已格式化镜像的用户块或节点块容量时抛出，供调用方扩容镜像后重试。</para>
/// </summary>
internal sealed class F2fsPlannerCapacityExceededException : FileSystemException
{
    /// <summary>Creates the exception with a diagnostic message. <para>以诊断消息创建异常。</para></summary>
    /// <param name="message">English diagnostic text. <para>英文诊断文本。</para></param>
    internal F2fsPlannerCapacityExceededException(string message)
        : base(FirmwareErrorCodes.LimitExceeded, message)
    {
    }
}

/// <summary>
/// Inputs for one tree-loading run on an already formatted image: optional cluster compression and cancellation.
/// <para>在已格式化镜像上运行一次目录树装载的输入：可选簇压缩与取消令牌。</para>
/// </summary>
internal sealed record F2fsSloadOptions
{
    /// <summary>Compression options; <see langword="null"/> disables compression. <para>压缩选项；为 <see langword="null"/> 时禁用压缩。</para></summary>
    public F2fsSloadCompressionOptions? Compression { get; init; }

    /// <summary>Token observed while loading the tree. <para>加载目录树期间观察的取消令牌。</para></summary>
    public CancellationToken CancellationToken { get; init; }

    /// <summary>
    /// When <see langword="true"/>, applies the Android image profile: the post-load pass runs with version checking enabled, updates the superblock version timestamp and rebuilds quota files when the image enables quota inodes.
    /// <para>为 <see langword="true"/> 时应用 Android 镜像配置：装载后阶段启用版本检查、更新超级块版本时间戳，并在镜像启用 quota inode 时重建 quota 文件。</para>
    /// </summary>
    public bool WithAndroid { get; init; }

    /// <summary>Target mount point used as the path prefix for fs_config and SELinux lookups (default <c>/</c>). <para>用作 fs_config 与 SELinux 查找路径前缀的目标挂载点（默认 <c>/</c>）。</para></summary>
    public string MountPoint { get; init; } = "/";

    /// <summary>Version string written to the superblock version by the post-load pass; <see langword="null"/> keeps the existing superblock version bytes. <para>装载后阶段写入超级块版本的字符串；为 <see langword="null"/> 时保留现有超级块版本字节。</para></summary>
    public string? KernelVersion { get; init; }

    /// <summary>Canned fs_config overrides keyed by image-relative path (no leading or trailing slash; root empty); <see langword="null"/> keeps entry metadata (or the Android default table when the Android profile is enabled). A missing path fails explicitly. <para>以镜像内相对路径（无前导/尾随斜杠，root 为空）为键的 canned fs_config 覆盖表；为 <see langword="null"/> 时保留条目元数据（启用 Android 配置档时改用 Android 默认表）。缺失路径会明确失败。</para></summary>
    public IReadOnlyDictionary<string, F2fsSloadFsConfigEntry>? FsConfig { get; init; }

    /// <summary>Opened file-contexts engine for label lookups; <see langword="null"/> performs no lookup and writes only direct per-entry or root labels. A lookup that does not produce a context fails the run. <para>用于标签查找的已打开 file-contexts 引擎；为 <see langword="null"/> 时不做查找，只写入逐条目或根的直接标签。查找未产生上下文时使运行失败。</para></summary>
    public SelinuxFileContexts? FileContexts { get; init; }

    /// <summary>Raw direct <c>security.selinux</c> bytes for the root inode (application edit and preserved rebuild only); <see langword="null"/> lets the engine resolve the root, and a non-null value skips the engine root lookup and is written verbatim. <para>根 inode 的直接 <c>security.selinux</c> 原始字节（仅应用层编辑与保留重建）；为 <see langword="null"/> 时由引擎解析根，非空时跳过引擎根查找并原样写入。</para></summary>
    public byte[]? RootSelinuxLabel { get; init; }

    /// <summary>Extended attributes written verbatim to the root inode, keyed by prefixed name; when the map carries
    /// <c>security.selinux</c> it replaces <see cref="RootSelinuxLabel"/> and the file-contexts root lookup.
    /// <para>原样写入根 inode 的扩展属性，按带前缀名称索引；当表内包含 <c>security.selinux</c> 时替代
    /// <see cref="RootSelinuxLabel"/> 与 file-contexts 的根查找。</para></summary>
    public IReadOnlyDictionary<string, byte[]>? RootXattrs { get; init; }

    /// <summary>Requests the Android sparse image mode; the raw planner rejects it because sparse output belongs to the outer container layer. <para>请求 Android 稀疏镜像模式；原始镜像规划器会拒绝，因为稀疏输出属于外层容器层。</para></summary>
    public bool SparseMode { get; init; }

    /// <summary>Wall-clock seconds used when the post-load pass rebuilds quota inodes; <see langword="null"/> uses the current UTC second. <para>装载后阶段重建 quota inode 时使用的墙钟秒；为 <see langword="null"/> 时使用当前 UTC 秒。</para></summary>
    public long? QuotaRebuildTime { get; init; }

    /// <summary>Owner uid written into quota inodes rebuilt by the post-load pass; defaults to 0. <para>装载后阶段重建 quota inode 时写入的属主 uid；默认 0。</para></summary>
    public uint QuotaRebuildUid { get; init; }

    /// <summary>Owner gid written into quota inodes rebuilt by the post-load pass; defaults to 0. <para>装载后阶段重建 quota inode 时写入的属组 gid；默认 0。</para></summary>
    public uint QuotaRebuildGid { get; init; }
}

/// <summary>
/// Summary of the checkpoint state left by one tree-loading run.
/// <para>一次目录树装载运行留下的 checkpoint 状态摘要。</para>
/// </summary>
internal sealed record F2fsSloadResult
{
    /// <summary>Checkpoint version, unchanged by tree loading. <para>checkpoint 版本，目录树装载不改变它。</para></summary>
    public uint CheckpointVersion { get; init; }

    /// <summary>Final checkpoint flags. <para>最终 checkpoint 标志。</para></summary>
    public uint CheckpointFlags { get; init; }

    /// <summary>Valid block count written to the checkpoint. <para>写入 checkpoint 的有效块数。</para></summary>
    public uint ValidBlockCount { get; init; }

    /// <summary>Valid node block count written to the checkpoint. <para>写入 checkpoint 的有效节点块数。</para></summary>
    public uint ValidNodeCount { get; init; }

    /// <summary>Valid inode count written to the checkpoint. <para>写入 checkpoint 的有效 inode 数。</para></summary>
    public uint ValidInodeCount { get; init; }

    /// <summary>Free main segment count written to the checkpoint. <para>写入 checkpoint 的空闲主段数。</para></summary>
    public uint FreeSegmentCount { get; init; }

    /// <summary>Current segment numbers in curseg order (hot/warm/cold data, hot/warm/cold node). <para>按 curseg 顺序（热/温/冷数据、热/温/冷节点）排列的当前段号。</para></summary>
    public IReadOnlyList<uint> CurSeg { get; init; } = [];
}

/// <summary>
/// Loads a prepared source tree into an already formatted F2FS image stream, then flushes journals, moves current segments, writes SIT entries and rewrites both checkpoint packs.
/// <para>把准备好的源目录树加载进已格式化的 F2FS 镜像流，随后刷新日志、移动当前段、写回 SIT 条目并重写 checkpoint 包。</para>
/// </summary>
internal static class F2fsSloadPlanner
{
    /// <summary>
    /// Runs tree loading on an image already formatted in <paramref name="device"/>.
    /// <para>对已在 <paramref name="device"/> 中格式化好的镜像运行目录树装载。</para>
    /// </summary>
    /// <param name="device">Block device over the formatted image. <para>已格式化镜像上的块设备。</para></param>
    /// <param name="manifest">Source tree entries and fixed build time. <para>源目录树条目与固定构建时间。</para></param>
    /// <param name="options">Optional compression and cancellation settings; <see langword="null"/> uses none. <para>可选的压缩与取消设置；为 <see langword="null"/> 时不启用。</para></param>
    /// <returns>Checkpoint summary after tree loading. <para>目录树装载后的 checkpoint 摘要。</para></returns>
    /// <exception cref="F2fsPlannerCapacityExceededException">The tree does not fit the image capacity; enlarge the image and retry. <para>目录树超出镜像容量；需扩容镜像后重试。</para></exception>
    internal static F2fsSloadResult Run(F2fsPlannerBlockDevice device, F2fsSloadManifest manifest, F2fsSloadOptions? options = null)
    {
        ArgumentNullException.ThrowIfNull(device);
        ArgumentNullException.ThrowIfNull(manifest);
        options ??= new F2fsSloadOptions();
        ValidateManifest(manifest);
        if (options.SparseMode)
        {
            throw new FileSystemUnsupportedFeatureException("The F2FS sload planner writes raw images and does not implement the Android sparse (-S) output mode.");
        }

        var compression = options.Compression ?? new F2fsSloadCompressionOptions();
        compression.Validate();
        var state = F2fsSloadState.Load(device);
        state.FlushJournalEntries();
        state.BuildTree(manifest, compression, options);
        state.ApplyRootSelinux();
        state.MoveCursegInfo(state.MainBlkaddr, 0);
        state.ZeroJournalEntries();
        state.WriteCursegInfo();
        state.FlushSitEntries();
        state.WriteCheckpoint();
        state = state.ApplyPostFsck();
        device.Flush();
        return state.CreateResult();
    }

    /// <summary>
    /// Runs tree loading on a formatted image held in a seekable stream region.
    /// <para>对可定位流区域中已格式化的镜像运行目录树装载。</para>
    /// </summary>
    /// <param name="stream">Stream whose region holds the formatted image. <para>持有已格式化镜像区域的流。</para></param>
    /// <param name="manifest">Source tree entries and fixed build time. <para>源目录树条目与固定构建时间。</para></param>
    /// <param name="options">Optional compression and cancellation settings. <para>可选的压缩与取消设置。</para></param>
    /// <param name="baseOffset">Byte offset of the image within <paramref name="stream"/>; defaults to zero. <para>镜像在 <paramref name="stream"/> 内的字节偏移；默认零。</para></param>
    /// <returns>Checkpoint summary after tree loading. <para>目录树装载后的 checkpoint 摘要。</para></returns>
    internal static F2fsSloadResult Run(Stream stream, F2fsSloadManifest manifest, F2fsSloadOptions? options = null, long baseOffset = 0)
    {
        ArgumentNullException.ThrowIfNull(stream);
        ArgumentOutOfRangeException.ThrowIfNegative(baseOffset);
        var imageBytes = checked((ulong)(stream.Length - baseOffset));
        var device = new F2fsPlannerBlockDevice(stream, imageBytes, baseOffset);
        var result = Run(device, manifest, options);
        stream.Position = baseOffset;
        return result;
    }

    /// <summary>
    /// Runs tree loading on a formatted image file in place.
    /// <para>就地运行目录树装载处理已格式化的镜像文件。</para>
    /// </summary>
    /// <param name="imagePath">Path of the formatted image file. <para>已格式化镜像文件的路径。</para></param>
    /// <param name="manifest">Source tree entries and fixed build time. <para>源目录树条目与固定构建时间。</para></param>
    /// <param name="options">Optional compression and cancellation settings. <para>可选的压缩与取消设置。</para></param>
    /// <returns>Checkpoint summary after tree loading. <para>目录树装载后的 checkpoint 摘要。</para></returns>
    internal static F2fsSloadResult Run(string imagePath, F2fsSloadManifest manifest, F2fsSloadOptions? options = null)
    {
        ArgumentException.ThrowIfNullOrEmpty(imagePath);
        using var stream = new FileStream(imagePath, FileMode.Open, FileAccess.ReadWrite, FileShare.None);
        return Run(stream, manifest, options, 0);
    }

    private static void ValidateManifest(F2fsSloadManifest manifest)
    {
        if (manifest.FixedTime is { } fixedTime && (fixedTime < 0 || fixedTime > uint.MaxValue))
        {
            throw new ArgumentOutOfRangeException(nameof(manifest), "F2FS fixed time must fit the 32-bit inode timestamp range.");
        }

        foreach (var child in manifest.RootChildren)
        {
            ValidateEntry(child);
        }
    }

    private static void ValidateEntry(F2fsSloadEntry entry)
    {
        ArgumentNullException.ThrowIfNull(entry);
        FileSystemNameLimits.ValidateEntryName(entry.Name, "F2FS");
        if (entry.Kind == F2fsSloadEntryKind.Special)
        {
            return;
        }

        if (entry.Kind == F2fsSloadEntryKind.Directory)
        {
            foreach (var child in entry.Children)
            {
                ValidateEntry(child);
            }

            return;
        }

        if (entry.Kind == F2fsSloadEntryKind.SymbolicLink)
        {
            if (entry.SymlinkTarget is null)
            {
                throw new ArgumentException($"F2FS symbolic link '{entry.Name}' has no target bytes.", nameof(entry));
            }

            if (entry.SymlinkTarget.Length > F2fsPlannerConstants.BlockSize - 1)
            {
                throw new ArgumentException($"F2FS symbolic link '{entry.Name}' target exceeds 4095 bytes.", nameof(entry));
            }

            return;
        }

        if (entry.Kind == F2fsSloadEntryKind.RegularFile && entry.Content is null && entry.SourcePath is null)
        {
            throw new ArgumentException($"F2FS regular file '{entry.Name}' has neither content nor a source path.", nameof(entry));
        }

        if (entry.Kind == F2fsSloadEntryKind.RegularFile && entry.HardlinkKey is null && entry.Content is null && entry.SourcePath is not null && !File.Exists(entry.SourcePath))
        {
            throw new FileNotFoundException($"F2FS source file not found: '{entry.SourcePath}'.");
        }
    }

    internal static F2fsSloadResult CreateResult(this F2fsSloadState state)
    {
        return new F2fsSloadResult
        {
            CheckpointVersion = (uint)state.CheckpointVer,
            CheckpointFlags = state.CkptFlags,
            ValidBlockCount = state.TotalValidBlockCount,
            ValidNodeCount = state.TotalValidNodeCount,
            ValidInodeCount = state.TotalValidInodeCount,
            FreeSegmentCount = state.GetFreeSegments(),
            CurSeg = state.GetCurSegSnapshot(),
        };
    }

    internal static IReadOnlyList<uint> GetCurSegSnapshot(this F2fsSloadState state) => state.CurSegNumbers.ToArray();
}