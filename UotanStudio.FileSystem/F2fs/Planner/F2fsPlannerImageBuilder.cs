using System.Globalization;
using System.Text;
using UotanStudio.Core.IO;
using UotanStudio.Core.Repacking;
using UotanStudio.FileSystem.Metadata;
using UotanStudio.FileSystem.Rebuilding;
using UotanStudio.Paths;

namespace UotanStudio.FileSystem.F2fs.Planner;

/// <summary>
/// Builds a complete F2FS image from a host tree by running the format and tree-loading planners in sequence: the
/// selected profile defaults, superblock identity and feature bits, layout tuning, optional cluster compression and
/// permission, SELinux and extended-attribute overrides.
/// <para>依次运行格式化与目录树装载规划器从宿主目录树构建完整 F2FS 镜像：应用所选配置档默认值、超级块身份与特性位、
/// 布局调节、可选簇压缩，以及权限、SELinux 与扩展属性覆盖。</para>
/// </summary>
internal static class F2fsPlannerImageBuilder
{
    private const long SegmentBytes = 2L * 1024 * 1024;
    private const int BlockSize = 4096;
    private const int MaximumCapacityAttempts = 16;
    private const ushort DefaultFileMode = 0x1A4;
    private const ushort DefaultDirectoryMode = 0x1ED;
    private const ushort DefaultSymlinkMode = 0x1FF;
    private const uint InodeFlagCasefold = 0x4000_0000;

    internal static void Build(string sourceDirectory, string outputPath, F2fsOptions options,
        IProgress<(long Processed, long Total)>? progress = null)
    {
        ArgumentNullException.ThrowIfNull(options);
        ArgumentException.ThrowIfNullOrWhiteSpace(sourceDirectory);
        ArgumentNullException.ThrowIfNull(outputPath);
        var fullSource = Path.GetFullPath(sourceDirectory);
        if (!Directory.Exists(fullSource))
        {
            throw new DirectoryNotFoundException($"Source directory not found: '{sourceDirectory}'.");
        }

        var fullOutputPath = Path.GetFullPath(outputPath);
        var outputDirectory = Path.GetDirectoryName(fullOutputPath)!;
        var temporaryPath = Path.Combine(outputDirectory, $".{Path.GetFileName(fullOutputPath)}.{Guid.NewGuid():N}.tmp");
        var cancellationToken = options.CancellationToken;
        cancellationToken.ThrowIfCancellationRequested();
        var scan = Scan(fullSource, [fullOutputPath, temporaryPath], options);
        Directory.CreateDirectory(outputDirectory);
        try
        {
            using (var temporary = new FileStream(temporaryPath, FileMode.CreateNew, FileAccess.ReadWrite,
                       FileShare.None, 1 << 16, FileOptions.SequentialScan))
            {
                BuildPlanned(temporary, scan, options);
                cancellationToken.ThrowIfCancellationRequested();
                temporary.Flush(flushToDisk: true);
            }

            ReportProgress(progress, scan.Manifest);
            cancellationToken.ThrowIfCancellationRequested();
            AtomicPublish.Publish(temporaryPath, fullOutputPath);
        }
        finally
        {
            try { File.Delete(temporaryPath); } catch { }
        }
    }

    internal static void Build(string sourceDirectory, Stream output, F2fsOptions options,
        IProgress<(long Processed, long Total)>? progress = null)
    {
        ArgumentNullException.ThrowIfNull(options);
        ArgumentNullException.ThrowIfNull(output);
        if (!output.CanWrite)
        {
            throw new ArgumentException("The output stream must be writable.", nameof(output));
        }

        ArgumentException.ThrowIfNullOrWhiteSpace(sourceDirectory);
        var fullSource = Path.GetFullPath(sourceDirectory);
        if (!Directory.Exists(fullSource))
        {
            throw new DirectoryNotFoundException($"Source directory not found: '{sourceDirectory}'.");
        }

        string[] excludedPaths = output is FileStream fileStream ? [Path.GetFullPath(fileStream.Name)] : [];
        var stagingPath = Path.Combine(PathRoots.TempRoot, $"uotan-f2fs-{Guid.NewGuid():N}.tmp");
        var cancellationToken = options.CancellationToken;
        cancellationToken.ThrowIfCancellationRequested();
        var scan = Scan(fullSource, excludedPaths, options);
        try
        {
            using (var staging = new FileStream(stagingPath, FileMode.CreateNew, FileAccess.ReadWrite,
                       FileShare.None, 1 << 16, FileOptions.SequentialScan))
            {
                BuildPlanned(staging, scan, options);
                cancellationToken.ThrowIfCancellationRequested();
                staging.Flush(flushToDisk: true);
                ReportProgress(progress, scan.Manifest);
                staging.Position = 0;
                staging.CopyTo(output);
                output.Flush();
            }
        }
        finally
        {
            try { File.Delete(stagingPath); } catch { }
        }
    }

    private sealed class ScanResult
    {
        public required F2fsSloadManifest Manifest { get; init; }

        public Dictionary<string, F2fsSloadFsConfigEntry>? SyntheticFsConfig { get; init; }

        public byte[]? RootSelinuxLabel { get; init; }

        public IReadOnlyDictionary<string, byte[]>? RootXattrs { get; init; }
    }

    private sealed class ScanContext
    {
        public required F2fsOptions Options { get; init; }

        public FileSystemEditPlan? Plan { get; init; }

        public HashSet<string>? Exclusions { get; init; }

        public Dictionary<string, F2fsSloadFsConfigEntry>? CollectedFsConfig { get; init; }

        public HashSet<string> CasefoldDirectories { get; init; } = new(StringComparer.Ordinal);

        public Dictionary<string, IReadOnlyDictionary<string, byte[]>>? FileXattrs { get; init; }

        public IReadOnlyDictionary<string, string>? SelinuxLabels { get; init; }
    }

    private static ScanResult Scan(string sourceDirectory, string[] excludedPaths, F2fsOptions options)
    {
        var fullRoot = Path.GetFullPath(sourceDirectory);
        var exclusions = excludedPaths.Length == 0
            ? null
            : new HashSet<string>(excludedPaths.Select(Path.GetFullPath),
                OperatingSystem.IsWindows() ? StringComparer.OrdinalIgnoreCase : StringComparer.Ordinal);
        var plan = FileSystemEditPlan.Current;
        var collected = plan is null ? null : new Dictionary<string, F2fsSloadFsConfigEntry>(StringComparer.Ordinal);
        var casefold = new HashSet<string>(StringComparer.Ordinal);
        if (options.CasefoldDirectories is { } casefoldDirectories)
        {
            foreach (var directory in casefoldDirectories)
            {
                casefold.Add(F2fsSloadManifest.NormalizeRelativePath(directory));
            }
        }

        Dictionary<string, IReadOnlyDictionary<string, byte[]>>? fileXattrs = null;
        IReadOnlyDictionary<string, byte[]>? rootXattrs = null;
        if (options.FileXattrs is { Count: > 0 } explicitXattrs)
        {
            fileXattrs = new Dictionary<string, IReadOnlyDictionary<string, byte[]>>(StringComparer.Ordinal);
            foreach (var pair in explicitXattrs)
            {
                var key = F2fsSloadManifest.NormalizeRelativePath(pair.Key);
                if (key.Length == 0)
                {
                    rootXattrs = pair.Value;
                }
                else
                {
                    fileXattrs[key] = pair.Value;
                }
            }
        }

        var context = new ScanContext
        {
            Options = options,
            Plan = plan,
            Exclusions = exclusions,
            CollectedFsConfig = collected,
            CasefoldDirectories = casefold,
            FileXattrs = fileXattrs,
            SelinuxLabels = options.FileContexts,
        };
        var children = ScanDirectory(fullRoot, string.Empty, context);
        var rootSelinuxLabel = options.RootSelinuxLabel ?? CollectRootLabel(plan);
        if (rootSelinuxLabel is null && options.FileContexts is { } labels
            && labels.TryGetValue(string.Empty, out var rootLabel) && rootLabel.Length > 0)
        {
            rootSelinuxLabel = Encoding.UTF8.GetBytes(rootLabel);
        }

        var rootAttributes = CollectRootXattrs(plan, rootXattrs);
        return new ScanResult
        {
            Manifest = new F2fsSloadManifest { RootChildren = children, FixedTime = options.BuildTime },
            SyntheticFsConfig = collected,
            RootSelinuxLabel = rootSelinuxLabel,
            RootXattrs = rootAttributes,
        };
    }

    private static IReadOnlyDictionary<string, byte[]>? CollectRootXattrs(FileSystemEditPlan? plan,
        IReadOnlyDictionary<string, byte[]>? explicitRoot)
    {
        Dictionary<string, byte[]>? result = null;
        if (plan is not null && plan.Entries.TryGetValue(string.Empty, out var rootEntry)
            && rootEntry.Xattrs is { Count: > 0 } preserved)
        {
            result = new Dictionary<string, byte[]>(preserved, StringComparer.Ordinal);
        }

        if (explicitRoot is { Count: > 0 })
        {
            result ??= new Dictionary<string, byte[]>(StringComparer.Ordinal);
            foreach (var pair in explicitRoot)
            {
                result[pair.Key] = pair.Value;
            }
        }

        return result is { Count: > 0 } ? result : null;
    }

    private static List<F2fsSloadEntry> ScanDirectory(string fullPath, string relativePrefix, ScanContext context)
    {
        var options = context.Options;
        var entries = new List<F2fsSloadEntry>();
        foreach (var child in Directory.EnumerateFileSystemEntries(fullPath))
        {
            options.CancellationToken.ThrowIfCancellationRequested();
            var childFull = Path.GetFullPath(child);
            if (context.Exclusions?.Contains(childFull) == true)
            {
                continue;
            }

            if (context.Plan is null && RepackMetadata.IsMetadataFile(childFull))
            {
                continue;
            }

            PreservedInodeEntry? preserved = null;
            if (context.Plan is not null)
            {
                if (!context.Plan.Includes(childFull))
                {
                    continue;
                }

                preserved = context.Plan.Get(childFull);
            }

            var name = preserved is not null ? FileSystemEditPlan.Name(preserved.Path) : Path.GetFileName(childFull);
            FileSystemNameLimits.ValidateEntryName(name, "F2FS");
            var relative = relativePrefix.Length == 0 ? name : relativePrefix + "/" + name;
            var attributes = File.GetAttributes(childFull);
            var preservedType = preserved is null ? (ushort)0 : (ushort)(preserved.Mode & 0xF000);
            var isSymlink = preserved is not null ? preservedType == 0xA000 : (attributes & FileAttributes.ReparsePoint) != 0;
            var isDirectory = preserved is not null
                ? preservedType == 0x4000
                : !isSymlink && (attributes & FileAttributes.Directory) != 0;
            var host = F2fsPlannerHostInfo.Read(childFull, attributes, isDirectory, isSymlink);
            var preservedMetadata = preserved?.Metadata;
            var uid = preserved is not null ? preserved.Uid : host.Uid;
            var gid = preserved is not null ? preserved.Gid : host.Gid;
            var mtime = preservedMetadata?.ModificationTime;
            var mtimeSeconds = mtime?.Seconds ?? host.Mtime;
            var mtimeNanoseconds = mtime?.Nanoseconds ?? host.MtimeNanoseconds;
            var atime = preservedMetadata?.AccessTime;
            var atimeSeconds = atime?.Seconds ?? host.Atime;
            var atimeNanoseconds = atime?.Nanoseconds ?? host.AtimeNanoseconds;
            var ctime = preservedMetadata?.ChangeTime;
            var ctimeSeconds = ctime?.Seconds ?? host.Ctime;
            var ctimeNanoseconds = ctime?.Nanoseconds ?? host.CtimeNanoseconds;
            var birthTime = preservedMetadata?.BirthTime;
            var birthTimeSeconds = birthTime?.Seconds ?? host.BirthTime;
            var birthTimeNanoseconds = birthTime?.Nanoseconds ?? (birthTimeSeconds is null ? 0 : host.BirthTimeNanoseconds);
            var xattrs = MergeXattrs(host.Xattrs, preserved?.Xattrs, context.FileXattrs, relative);
            var exactLabel = context.SelinuxLabels is { } labels && labels.TryGetValue(relative, out var mapped)
                ? Encoding.UTF8.GetBytes(mapped)
                : null;
            var selinuxLabel = SelectSelinuxLabel(xattrs, exactLabel);
            if (isSymlink)
            {
                var target = preserved?.SymlinkTarget
                    ?? new FileInfo(childFull).LinkTarget
                    ?? new DirectoryInfo(childFull).LinkTarget
                    ?? string.Empty;
                var mode = preserved is not null ? (ushort)(preserved.Mode & 0xFFF) : DefaultSymlinkMode;
                entries.Add(new F2fsSloadEntry
                {
                    Name = name,
                    Kind = F2fsSloadEntryKind.SymbolicLink,
                    Mode = mode,
                    Uid = uid,
                    Gid = gid,
                    Mtime = ClampSeconds(mtimeSeconds),
                    MtimeNanoseconds = mtimeNanoseconds,
                    AtimeSeconds = atimeSeconds,
                    AtimeNanoseconds = atimeNanoseconds,
                    CtimeSeconds = ctimeSeconds,
                    CtimeNanoseconds = ctimeNanoseconds,
                    BirthTimeSeconds = birthTimeSeconds,
                    BirthTimeNanoseconds = birthTimeNanoseconds,
                    SymlinkTarget = Encoding.UTF8.GetBytes(target),
                    SelinuxLabel = selinuxLabel,
                    Xattrs = xattrs,
                });
                context.CollectedFsConfig?.TryAdd(relative, new F2fsSloadFsConfigEntry(uid, gid, mode, 0));
                continue;
            }

            if (isDirectory)
            {
                var mode = preserved is not null ? (ushort)(preserved.Mode & 0xFFF) : host.Mode;
                if (mode == 0)
                {
                    mode = DefaultDirectoryMode;
                }

                var casefold = context.CasefoldDirectories.Contains(relative)
                    || (preserved is not null && (preserved.Flags & InodeFlagCasefold) != 0);
                entries.Add(new F2fsSloadEntry
                {
                    Name = name,
                    Kind = F2fsSloadEntryKind.Directory,
                    Mode = mode,
                    Uid = uid,
                    Gid = gid,
                    Mtime = ClampSeconds(mtimeSeconds),
                    MtimeNanoseconds = mtimeNanoseconds,
                    AtimeSeconds = atimeSeconds,
                    AtimeNanoseconds = atimeNanoseconds,
                    CtimeSeconds = ctimeSeconds,
                    CtimeNanoseconds = ctimeNanoseconds,
                    BirthTimeSeconds = birthTimeSeconds,
                    BirthTimeNanoseconds = birthTimeNanoseconds,
                    SelinuxLabel = selinuxLabel,
                    Xattrs = xattrs,
                    Casefold = casefold,
                    Children = ScanDirectory(childFull, relative, context),
                });
                context.CollectedFsConfig?.TryAdd(relative, new F2fsSloadFsConfigEntry(uid, gid, mode, 0));
                continue;
            }

            var isRegular = preserved is not null ? preservedType == 0x8000 : File.Exists(childFull);
            if (isRegular)
            {
                var sourcePath = preserved is not null ? context.Plan!.ContentSource(childFull) : childFull;
                string? hardlinkKey = null;
                if (preserved is not null && preserved.HardlinkIdentity != 0)
                {
                    hardlinkKey = "plan:" + preserved.HardlinkIdentity.ToString(CultureInfo.InvariantCulture);
                }
                else if (host.LinkCount > 1 && (host.Device != 0 || host.Inode != 0))
                {
                    hardlinkKey = "host:" + host.Device.ToString(CultureInfo.InvariantCulture)
                        + ":" + host.Inode.ToString(CultureInfo.InvariantCulture);
                }

                var mode = preserved is not null ? (ushort)(preserved.Mode & 0xFFF) : host.Mode;
                if ((mode & 0xF000) != 0 || mode == 0)
                {
                    mode = (ushort)((preserved is not null ? preserved.Mode & 0xFFF : host.Mode & 0xFFF) | 0x8000);
                }

                mode &= 0x0FFF;
                if (mode == 0)
                {
                    mode = DefaultFileMode;
                }

                entries.Add(new F2fsSloadEntry
                {
                    Name = name,
                    Kind = F2fsSloadEntryKind.RegularFile,
                    Mode = mode,
                    Uid = uid,
                    Gid = gid,
                    Mtime = ClampSeconds(mtimeSeconds),
                    MtimeNanoseconds = mtimeNanoseconds,
                    AtimeSeconds = atimeSeconds,
                    AtimeNanoseconds = atimeNanoseconds,
                    CtimeSeconds = ctimeSeconds,
                    CtimeNanoseconds = ctimeNanoseconds,
                    BirthTimeSeconds = birthTimeSeconds,
                    BirthTimeNanoseconds = birthTimeNanoseconds,
                    SourcePath = sourcePath,
                    HardlinkKey = hardlinkKey,
                    SelinuxLabel = selinuxLabel,
                    Xattrs = xattrs,
                });
                context.CollectedFsConfig?.TryAdd(relative, new F2fsSloadFsConfigEntry(uid, gid, mode, 0));
                continue;
            }

            entries.Add(new F2fsSloadEntry
            {
                Name = name,
                Kind = F2fsSloadEntryKind.Special,
                Mode = preserved is not null ? (ushort)(preserved.Mode & 0xFFF) : DefaultFileMode,
                Uid = uid,
                Gid = gid,
                Mtime = ClampSeconds(mtimeSeconds),
                MtimeNanoseconds = mtimeNanoseconds,
                AtimeSeconds = atimeSeconds,
                AtimeNanoseconds = atimeNanoseconds,
                CtimeSeconds = ctimeSeconds,
                CtimeNanoseconds = ctimeNanoseconds,
                BirthTimeSeconds = birthTimeSeconds,
                BirthTimeNanoseconds = birthTimeNanoseconds,
                SelinuxLabel = selinuxLabel,
                Xattrs = xattrs,
            });
        }

        return entries;
    }

    private static IReadOnlyDictionary<string, byte[]>? MergeXattrs(
        IReadOnlyDictionary<string, byte[]>? host,
        IReadOnlyDictionary<string, byte[]>? preserved,
        Dictionary<string, IReadOnlyDictionary<string, byte[]>>? explicitXattrs,
        string relative)
    {
        Dictionary<string, byte[]>? result = null;
        if (host is { Count: > 0 })
        {
            result = new Dictionary<string, byte[]>(host, StringComparer.Ordinal);
        }

        if (preserved is { Count: > 0 })
        {
            result ??= new Dictionary<string, byte[]>(StringComparer.Ordinal);
            foreach (var pair in preserved)
            {
                result[pair.Key] = pair.Value;
            }
        }

        if (explicitXattrs is not null && explicitXattrs.TryGetValue(relative, out var overrides))
        {
            result ??= new Dictionary<string, byte[]>(StringComparer.Ordinal);
            foreach (var pair in overrides)
            {
                result[pair.Key] = pair.Value;
            }
        }

        return result is { Count: > 0 } ? result : null;
    }

    private static byte[]? SelectSelinuxLabel(IReadOnlyDictionary<string, byte[]>? xattrs, byte[]? exactLabel)
    {
        if (xattrs is not null && xattrs.TryGetValue("security.selinux", out var direct) && direct.Length > 0)
        {
            return direct;
        }

        return exactLabel is { Length: > 0 } ? exactLabel : null;
    }

    private static uint ClampSeconds(long seconds) => unchecked((uint)Math.Max(0, seconds));

    private static void BuildPlanned(FileStream stream, ScanResult scan, F2fsOptions options)
    {
        var cancellationToken = options.CancellationToken;
        var explicitCapacity = options.ImageSizeBytes;
        var capacity = explicitCapacity ?? ChooseAutomaticCapacity(scan.Manifest, options);
        var fileContexts = options.FileContexts is null ? OpenFileContexts(options.FileContextsPath) : null;
        for (var attempt = 0; ; attempt++)
        {
            cancellationToken.ThrowIfCancellationRequested();
            stream.SetLength(0);
            stream.Position = 0;
            try
            {
                var configuration = CreateConfiguration(options, checked((ulong)capacity), options.Uuid);
                F2fsMkfsPlanner.Format(stream, configuration, out var device);
                F2fsSloadPlanner.Run(device, scan.Manifest,
                    CreateSloadOptions(options, scan, fileContexts));
                stream.Flush();
                return;
            }
            catch (F2fsPlannerCapacityExceededException) when (explicitCapacity is null && attempt < MaximumCapacityAttempts)
            {
                capacity = GrowCapacity(capacity);
            }
        }
    }

    private static F2fsPlannerConfiguration CreateConfiguration(F2fsOptions options, ulong deviceSizeBytes, Guid? uuid)
    {
        var features = ResolveFeatures(options);
        var (encoding, encodingFlags) = ResolveEncoding(options, features);
        return new F2fsPlannerConfiguration
        {
            DeviceSizeBytes = deviceSizeBytes,
            VolumeLabel = options.VolumeName ?? string.Empty,
            Uuid = uuid,
            FixedTime = options.BuildTime,
            FakeSeed = options.FakeSeed,
            RootUid = options.RootUid,
            RootGid = options.RootGid,
            Features = features,
            Encoding = encoding,
            EncodingFlags = encodingFlags,
            OverprovisionPercent = options.OverprovisionPercent,
            LargeNatBitmap = options.LargeNatBitmap,
            Trimmed = options.Trimmed,
            Version = options.KernelVersion ?? string.Empty,
            ColdExtensions = options.ColdExtensions,
            HotExtensions = options.HotExtensions,
            AndroidDefaults = options.Profile == F2fsProfile.Android,
            WithAndroid = options.Profile != F2fsProfile.Standard,
        };
    }

    private static F2fsPlannerFeature ResolveFeatures(F2fsOptions options)
    {
        var features = (F2fsPlannerFeature)(uint)options.Features;
        if (options.ReadOnly)
        {
            features |= F2fsPlannerFeature.ReadOnly | F2fsPlannerFeature.ExtraAttr | F2fsPlannerFeature.ProjectQuota;
        }

        if (options.EnableCompression)
        {
            features |= F2fsPlannerFeature.ExtraAttr | F2fsPlannerFeature.Compression;
        }

        return features;
    }

    private static (ushort Encoding, ushort Flags) ResolveEncoding(F2fsOptions options, F2fsPlannerFeature features)
    {
        if (!string.IsNullOrEmpty(options.Encoding))
        {
            return F2fsPlannerEncoding.Parse(options.Encoding);
        }

        return (features & F2fsPlannerFeature.Casefold) != 0
            ? (F2fsPlannerEncoding.Utf8, (ushort)0)
            : ((ushort)0, (ushort)0);
    }

    private static F2fsSloadCompressionAlgorithm ResolveCompressionAlgorithm(CompressionAlgorithm algorithm)
        => algorithm switch
        {
            CompressionAlgorithm.Lz4 => F2fsSloadCompressionAlgorithm.Lz4,
            CompressionAlgorithm.Lzo => F2fsSloadCompressionAlgorithm.Lzo,
            CompressionAlgorithm.Zstd => F2fsSloadCompressionAlgorithm.Zstd,
            _ => throw new ArgumentOutOfRangeException(nameof(algorithm), "Unsupported F2FS compression algorithm."),
        };

    private static F2fsSloadOptions CreateSloadOptions(F2fsOptions options, ScanResult scan,
        SelinuxFileContexts? fileContexts)
        => new()
        {
            WithAndroid = options.Profile != F2fsProfile.Standard,
            MountPoint = options.MountPoint,
            KernelVersion = options.KernelVersion,
            Compression = options.EnableCompression
                ? new F2fsSloadCompressionOptions
                {
                    Enabled = true,
                    Algorithm = ResolveCompressionAlgorithm(options.CompressionAlgorithm),
                    LogClusterSize = options.CompressionLogClusterSize,
                    MinBlocks = options.CompressionMinBlocks,
                    ReadOnly = options.CompressionReadOnly,
                    IncludeExtensions = options.CompressionIncludeExtensions ?? [],
                    ExcludeExtensions = options.CompressionExcludeExtensions ?? [],
                }
                : null,
            FsConfig = LoadFsConfig(options, scan.SyntheticFsConfig),
            FileContexts = fileContexts,
            RootSelinuxLabel = scan.RootSelinuxLabel,
            RootXattrs = scan.RootXattrs,
            QuotaRebuildTime = options.BuildTime,
            QuotaRebuildUid = 0,
            QuotaRebuildGid = 0,
            CancellationToken = options.CancellationToken,
        };

    private static IReadOnlyDictionary<string, F2fsSloadFsConfigEntry>? LoadFsConfig(F2fsOptions options,
        Dictionary<string, F2fsSloadFsConfigEntry>? syntheticFsConfig)
    {
        Dictionary<string, F2fsSloadFsConfigEntry>? result = syntheticFsConfig is null
            ? null
            : new Dictionary<string, F2fsSloadFsConfigEntry>(syntheticFsConfig, StringComparer.Ordinal);
        if (options.FsConfig is { } preloaded)
        {
            foreach (var pair in preloaded)
            {
                result ??= new Dictionary<string, F2fsSloadFsConfigEntry>(StringComparer.Ordinal);
                result[F2fsSloadManifest.NormalizeRelativePath(pair.Key)] = new F2fsSloadFsConfigEntry(
                    pair.Value.Uid,
                    pair.Value.Gid,
                    pair.Value.Mode,
                    0);
            }
        }
        else if (options.FsConfigPath is not null)
        {
            var loaded = F2fsSloadFsConfigLoader.Load(options.FsConfigPath);
            if (loaded.Count > 0)
            {
                result ??= new Dictionary<string, F2fsSloadFsConfigEntry>(StringComparer.Ordinal);
                foreach (var pair in loaded)
                {
                    result[pair.Key] = pair.Value;
                }
            }
        }

        return result is { Count: > 0 } ? result : null;
    }

    private static byte[]? CollectRootLabel(FileSystemEditPlan? plan)
    {
        if (plan is null || !plan.Entries.TryGetValue(string.Empty, out var rootEntry))
        {
            return null;
        }

        return PreservedSelinuxLabel(rootEntry);
    }

    private static byte[]? PreservedSelinuxLabel(PreservedInodeEntry? preserved)
    {
        if (preserved?.Xattrs is not { } xattrs || !xattrs.TryGetValue("security.selinux", out var raw) || raw.Length == 0)
        {
            return null;
        }

        return raw;
    }

    private static SelinuxFileContexts? OpenFileContexts(string? paths)
    {
        if (string.IsNullOrEmpty(paths))
        {
            return null;
        }

        var tokens = paths.Split(',', StringSplitOptions.RemoveEmptyEntries);
        if (tokens.Length == 0)
        {
            return null;
        }

        if (tokens.Length > 8)
        {
            throw new ArgumentException("F2FS tree loading accepts at most 8 file_contexts paths.", nameof(paths));
        }

        var resolved = new string[tokens.Length];
        for (var i = 0; i < tokens.Length; i++)
        {
            var token = tokens[i];
            resolved[i] = token.StartsWith('/') || Path.IsPathFullyQualified(token) ? token : Path.GetFullPath(token);
        }

        return SelinuxFileContexts.Open(resolved);
    }

    private static long ChooseAutomaticCapacity(F2fsSloadManifest manifest, F2fsOptions options)
    {
        var requiredBlocks = EstimateRequiredBlocks(manifest);
        var contentSegments = (requiredBlocks + F2fsPlannerConstants.BlocksPerSegment - 1) / F2fsPlannerConstants.BlocksPerSegment;
        var guessedSegments = contentSegments + contentSegments / 2 + 24;
        var bytes = checked(SegmentBytes + guessedSegments * SegmentBytes);
        var maximum = (long)F2fsPlannerConstants.MaximumDeviceBytes;
        while (bytes <= maximum)
        {
            try
            {
                var probe = CreateConfiguration(options, (ulong)bytes, Guid.Empty);
                var layout = F2fsPlannerGeometry.Prepare(probe);
                var usable = layout.UsableSegments;
                if (usable > layout.ReservedSegments)
                {
                    var overprovRaw = (uint)((usable - layout.ReservedSegments) * layout.Overprovision / 100.0);
                    var overprovSegments = Math.Max(layout.ReservedSegments, overprovRaw) + 6u * F2fsPlannerConstants.SegmentsPerSection;
                    if (usable > overprovSegments)
                    {
                        var userBlocks = (long)(usable - overprovSegments) * F2fsPlannerConstants.BlocksPerSegment;
                        if (userBlocks >= requiredBlocks)
                        {
                            return bytes;
                        }

                        var missingSegments = (requiredBlocks - userBlocks + F2fsPlannerConstants.BlocksPerSegment - 1)
                            / F2fsPlannerConstants.BlocksPerSegment;
                        bytes = checked(bytes + Math.Max(SegmentBytes, missingSegments * SegmentBytes));
                        continue;
                    }
                }
            }
            catch (InvalidOperationException)
            {
            }

            bytes += SegmentBytes;
        }

        throw new FileSystemUnsupportedFeatureException("The source tree is too large to fit in an F2FS image.");
    }

    private static long GrowCapacity(long capacity)
    {
        var maximum = (long)F2fsPlannerConstants.MaximumDeviceBytes;
        var step = (capacity / 8 + SegmentBytes - 1) / SegmentBytes * SegmentBytes;
        step = Math.Max(SegmentBytes, step);
        return capacity > maximum - step ? maximum : capacity + step;
    }

    private static long EstimateRequiredBlocks(F2fsSloadManifest manifest)
    {
        var blocks = 64L;
        Walk(manifest.RootChildren);
        return blocks;

        void Walk(IReadOnlyList<F2fsSloadEntry> children)
        {
            foreach (var entry in children)
            {
                switch (entry.Kind)
                {
                    case F2fsSloadEntryKind.Directory:
                        blocks += 1 + Math.Max(1, (entry.Children.Count + 2 + 63) / 64) + 1;
                        Walk(entry.Children);
                        break;
                    case F2fsSloadEntryKind.RegularFile:
                        blocks += EstimateFileBlocks(entry.ResolveSize());
                        break;
                    case F2fsSloadEntryKind.SymbolicLink:
                        blocks += 1 + ((entry.SymlinkTarget?.Length ?? 0) > 3500 ? 1 : 0);
                        break;
                }
            }
        }
    }

    private static long EstimateFileBlocks(long size)
    {
        if (size <= 3344)
        {
            return 1;
        }

        var dataBlocks = (size + BlockSize - 1) / BlockSize;
        var directNodes = (Math.Max(0, dataBlocks - 923) + 1017) / 1018;
        var indirect = (directNodes + 1017) / 1018;
        var doubleIndirect = (indirect + 1017) / 1018;
        return 1 + dataBlocks + directNodes + indirect + doubleIndirect + 2;
    }

    private static void ReportProgress(IProgress<(long Processed, long Total)>? progress, F2fsSloadManifest manifest)
    {
        if (progress is null)
        {
            return;
        }

        var total = 0L;
        foreach (var size in manifest.EnumeratePayloadSizes())
        {
            total += size;
        }

        var processed = 0L;
        foreach (var size in manifest.EnumeratePayloadSizes())
        {
            processed += size;
            progress.Report((processed, total));
        }
    }
}