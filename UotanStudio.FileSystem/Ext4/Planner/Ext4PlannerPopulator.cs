using System.Buffers.Binary;
using System.Runtime.InteropServices;
using System.Text;
using Microsoft.Win32.SafeHandles;
using UotanStudio.FileSystem.F2fs.Planner;
using UotanStudio.FileSystem.Metadata;

namespace UotanStudio.FileSystem.Ext4.Planner;

/// <summary>Host source entry metadata used by the populate layer. <para>填充层使用的宿主源条目元数据。</para></summary>
internal sealed class Ext4PlannerSourceEntry
{
    internal required string FullPath { get; init; }
    internal required string Name { get; init; }
    /// <summary>POSIX <c>st_mode</c> type and permission bits. <para>POSIX <c>st_mode</c> 类型与权限位。</para></summary>
    internal required uint Mode { get; init; }
    internal uint Uid { get; init; }
    internal uint Gid { get; init; }
    internal ulong Dev { get; init; }
    internal ulong Ino { get; init; }
    internal uint Nlink { get; init; } = 1;
    internal uint RdevMajor { get; init; }
    internal uint RdevMinor { get; init; }
    internal long Size { get; init; }
    internal long Atime { get; init; }
    internal long Ctime { get; init; }
    internal long Mtime { get; init; }
    internal uint AtimeNsec { get; init; }
    internal uint CtimeNsec { get; init; }
    internal uint MtimeNsec { get; init; }
    internal string? SymlinkTarget { get; init; }
}

/// <summary>Source tree provider consumed by the populate layer. <para>填充层消费的源目录树提供者。</para></summary>
internal interface IExt4PlannerSourceProvider
{
    /// <summary>Enumerates direct children of <paramref name="directoryPath"/> without following symlinks. <para>枚举 <paramref name="directoryPath"/> 的直接子项且不跟随符号链接。</para></summary>
    internal IReadOnlyList<Ext4PlannerSourceEntry> ReadDirectory(string directoryPath, CancellationToken cancellationToken);

    /// <summary>Stats one path as with <c>lstat(2)</c>. <para>像 <c>lstat(2)</c> 一样获取单个路径状态。</para></summary>
    internal Ext4PlannerSourceEntry Stat(string path);

    /// <summary>Opens a regular source file for reading. <para>打开常规源文件供读取。</para></summary>
    internal Stream OpenRead(Ext4PlannerSourceEntry entry);

    /// <summary>Reads the readable extended attributes of one source entry. <para>读取一个源条目可读的扩展属性。</para></summary>
    internal IReadOnlyDictionary<string, byte[]> ReadExtendedAttributes(Ext4PlannerSourceEntry entry);
}

/// <summary>Windows and cross-platform host provider backed by <see cref="System.IO"/>. <para>基于 <see cref="System.IO"/> 的宿主源提供者。</para></summary>
internal sealed partial class Ext4PlannerHostSourceProvider : IExt4PlannerSourceProvider
{
    internal static readonly Ext4PlannerHostSourceProvider Instance = new();

    [StructLayout(LayoutKind.Sequential)]
    private struct ByHandleFileInformation
    {
        public uint FileAttributes;
        public uint CreationTimeLow;
        public uint CreationTimeHigh;
        public uint LastAccessTimeLow;
        public uint LastAccessTimeHigh;
        public uint LastWriteTimeLow;
        public uint LastWriteTimeHigh;
        public uint VolumeSerialNumber;
        public uint FileSizeHigh;
        public uint FileSizeLow;
        public uint NumberOfLinks;
        public uint FileIndexHigh;
        public uint FileIndexLow;
    }

    [LibraryImport("kernel32.dll", SetLastError = true)]
    [return: MarshalAs(UnmanagedType.Bool)]
    private static partial bool GetFileInformationByHandle(SafeFileHandle fileHandle, out ByHandleFileInformation fileInformation);

    private const uint FsctlGetReparsePoint = 0x000900A8;
    private const uint FileFlagOpenReparsePoint = 0x00200000;
    private const uint FileFlagBackupSemantics = 0x02000000;
    private const uint OpenExisting = 3;
    private const uint FileAttributeNormal = 0x80;
    private const uint ReparseTagLxSymlink = 0xA000001D;

    [LibraryImport("kernel32.dll", SetLastError = true, StringMarshalling = StringMarshalling.Utf16)]
    private static partial SafeFileHandle CreateFileW(string fileName, uint desiredAccess, uint shareMode, nint securityAttributes, uint creationDisposition, uint flagsAndAttributes, nint templateFile);

    [LibraryImport("kernel32.dll", SetLastError = true)]
    [return: MarshalAs(UnmanagedType.Bool)]
    private static unsafe partial bool DeviceIoControl(SafeFileHandle device, uint ioControlCode, void* inBuffer, uint inBufferSize, void* outBuffer, uint outBufferSize, out uint bytesReturned, void* overlapped);

    private static unsafe string? TryReadReparseSymlinkTarget(string path)
    {
        if (!OperatingSystem.IsWindows())
        {
            return null;
        }

        try
        {
            using var handle = CreateFileW(path, 0, 7, 0, OpenExisting, FileFlagOpenReparsePoint | FileFlagBackupSemantics | FileAttributeNormal, 0);
            if (handle.IsInvalid)
            {
                return null;
            }

            var buffer = new byte[16 * 1024];
            fixed (byte* pointer = buffer)
            {
                if (!DeviceIoControl(handle, FsctlGetReparsePoint, null, 0, pointer, (uint)buffer.Length, out var returned, null))
                {
                    return null;
                }

                if (returned < 8)
                {
                    return null;
                }

                var tag = BinaryPrimitives.ReadUInt32LittleEndian(buffer.AsSpan(0, 4));
                var dataLength = BinaryPrimitives.ReadUInt16LittleEndian(buffer.AsSpan(4, 2));
                if (tag != ReparseTagLxSymlink || dataLength < 4 || 8 + dataLength > returned)
                {
                    return null;
                }

                return Encoding.UTF8.GetString(buffer, 12, dataLength - 4);
            }
        }
        catch (IOException)
        {
            return null;
        }
        catch (UnauthorizedAccessException)
        {
            return null;
        }
    }

    private static bool TryGetWindowsIdentity(string path, out ulong device, out ulong inode, out uint linkCount)
    {
        device = 0;
        inode = 0;
        linkCount = 1;
        if (!OperatingSystem.IsWindows())
        {
            return false;
        }

        try
        {
            using var handle = File.OpenHandle(path, FileMode.Open, FileAccess.Read, FileShare.ReadWrite | FileShare.Delete);
            if (!GetFileInformationByHandle(handle, out var information))
            {
                return false;
            }

            device = information.VolumeSerialNumber;
            inode = ((ulong)information.FileIndexHigh << 32) | information.FileIndexLow;
            linkCount = information.NumberOfLinks;
            return true;
        }
        catch (IOException)
        {
            return false;
        }
        catch (UnauthorizedAccessException)
        {
            return false;
        }
    }

    private static string Normalize(string path) => Path.DirectorySeparatorChar == '/' ? path : path.Replace('/', Path.DirectorySeparatorChar);

    public IReadOnlyList<Ext4PlannerSourceEntry> ReadDirectory(string directoryPath, CancellationToken cancellationToken)
    {
        var entries = new List<Ext4PlannerSourceEntry>();
        foreach (var path in Directory.EnumerateFileSystemEntries(Normalize(directoryPath)))
        {
            cancellationToken.ThrowIfCancellationRequested();
            entries.Add(CreateEntry(path));
        }

        return entries;
    }

    public Ext4PlannerSourceEntry Stat(string path) => CreateEntry(Normalize(path));

    public Stream OpenRead(Ext4PlannerSourceEntry entry) => new FileStream(entry.FullPath, FileMode.Open, FileAccess.Read, FileShare.Read);

    public IReadOnlyDictionary<string, byte[]> ReadExtendedAttributes(Ext4PlannerSourceEntry entry)
        => OperatingSystem.IsWindows() || !(OperatingSystem.IsLinux() || OperatingSystem.IsMacOS())
            ? new Dictionary<string, byte[]>(StringComparer.Ordinal)
            : Ext4PlannerHostUnix.ReadExtendedAttributes(entry.FullPath);

    private static Ext4PlannerSourceEntry CreateEntry(string path)
    {
        if (!OperatingSystem.IsWindows())
        {
            return Ext4PlannerHostUnix.CreateEntry(path);
        }

        var attributes = File.GetAttributes(path);
        var name = Path.GetFileName(path.TrimEnd(Path.DirectorySeparatorChar, Path.AltDirectorySeparatorChar));
        var isLink = (attributes & FileAttributes.ReparsePoint) != 0;
        string? linkTarget = null;
        if (isLink)
        {
            try
            {
                linkTarget = new FileInfo(path).LinkTarget ?? new DirectoryInfo(path).LinkTarget;
            }
            catch (IOException)
            {
                linkTarget = null;
            }
            catch (UnauthorizedAccessException)
            {
                linkTarget = null;
            }

            if (linkTarget is not null)
            {
                linkTarget = linkTarget.Replace('\\', '/');
            }
            else
            {
                linkTarget = TryReadReparseSymlinkTarget(path);
            }

            if (linkTarget is null)
            {
                throw new FileSystemUnsupportedFeatureException($"Reparse point '{name}' has no readable symbolic-link target on this host; stage the tree with native symbolic links.");
            }
        }

        var atime = new DateTimeOffset(File.GetLastAccessTimeUtc(path)).ToUnixTimeSeconds();
        var mtime = new DateTimeOffset(File.GetLastWriteTimeUtc(path)).ToUnixTimeSeconds();
        var ctime = new DateTimeOffset(File.GetCreationTimeUtc(path)).ToUnixTimeSeconds();
        if (isLink)
        {
            return new Ext4PlannerSourceEntry
            {
                FullPath = path,
                Name = name,
                Mode = 0xA000 | 0x1FF,
                Size = Encoding.UTF8.GetByteCount(linkTarget!),
                Atime = atime,
                Ctime = ctime,
                Mtime = mtime,
                SymlinkTarget = linkTarget,
            };
        }

        if ((attributes & FileAttributes.Directory) != 0)
        {
            return new Ext4PlannerSourceEntry
            {
                FullPath = path,
                Name = name,
                Mode = 0x4000 | 0x1ED,
                Atime = atime,
                Ctime = ctime,
                Mtime = mtime,
            };
        }

        _ = TryGetWindowsIdentity(path, out var device, out var inode, out var linkCount);
        return new Ext4PlannerSourceEntry
        {
            FullPath = path,
            Name = name,
            Mode = 0x8000 | 0x1A4,
            Dev = device,
            Ino = inode,
            Nlink = linkCount,
            Size = new FileInfo(path).Length,
            Atime = atime,
            Ctime = ctime,
            Mtime = mtime,
        };
    }
}

/// <summary>Inputs of one populate plus configure-stage run. <para>一次填充与配置阶段运行的输入。</para></summary>
internal sealed class Ext4PlannerPopulateRequest
{
    /// <summary>Source directory passed with <c>-f</c>; <see langword="null"/> skips populate. <para><c>-f</c> 指定的源目录；<see langword="null"/> 时跳过填充。</para></summary>
    internal string? SourceDirectory { get; init; }

    /// <summary>Mount point passed with <c>-a</c>; defaults to <c>"/"</c>. <para><c>-a</c> 指定的挂载点；默认 <c>"/"</c>。</para></summary>
    internal string MountPoint { get; init; } = "/";

    /// <summary>Path to the canned <c>fs_config</c> file passed with <c>-C</c>. <para><c>-C</c> 指定的 canned <c>fs_config</c> 文件路径。</para></summary>
    internal string? FsConfigPath { get; init; }

    /// <summary>Preloaded <c>fs_config</c> table that takes precedence over <see cref="FsConfigPath"/>. <para>预加载的 <c>fs_config</c> 表，优先于 <see cref="FsConfigPath"/>。</para></summary>
    internal Ext4PlannerFsConfig? FsConfig { get; init; }

    /// <summary>Comma-separated SELinux file-context paths; <see langword="null"/> writes no labels. <para>逗号分隔的 SELinux file_contexts 路径；<see langword="null"/> 表示不写标签。</para></summary>
    internal string? FileContextsPath { get; init; }

    /// <summary>Product output path passed with <c>-p</c>. <para><c>-p</c> 指定的 product out 路径。</para></summary>
    internal string? ProductOut { get; init; }

    /// <summary>Fixed timestamp passed with <c>-T</c>; <c>-1</c> selects source mtimes. <para><c>-T</c> 指定的固定时间戳；<c>-1</c> 表示使用源文件 mtime。</para></summary>
    internal long FixedTime { get; init; } = -1;

    /// <summary>Whether to run the configure pass. <para>是否运行配置阶段。</para></summary>
    internal bool AndroidConfigure { get; init; } = true;

    /// <summary>Whether readable host extended attributes are copied into inodes. <para>是否把宿主可读扩展属性复制到 inode。</para></summary>
    internal bool CopyHostExtendedAttributes { get; init; } = true;

    /// <summary>Optional source provider override; defaults to the host filesystem. <para>可选的源提供者覆盖；默认使用宿主文件系统。</para></summary>
    internal IExt4PlannerSourceProvider? SourceProvider { get; init; }

    /// <summary>Cancellation token observed throughout populate and configure. <para>在填充与配置过程中观察的取消令牌。</para></summary>
    internal CancellationToken CancellationToken { get; init; }

    /// <summary>Source-root-relative paths skipped by populate; a directory entry skips its whole subtree. <para>填充时跳过的相对源根路径；目录条目会跳过整棵子树。</para></summary>
    internal IReadOnlySet<string>? ExcludePaths { get; init; }

    /// <summary>Per-image-path extended attributes injected after populate and configure. <para>填充与配置后按镜像路径注入的扩展属性。</para></summary>
    internal IReadOnlyDictionary<string, IReadOnlyDictionary<string, byte[]>>? FileXattrs { get; init; }

    /// <summary>Per-image-path inode metadata injected after populate and configure. <para>填充与配置后按镜像路径注入的 inode 元数据。</para></summary>
    internal IReadOnlyDictionary<string, UotanStudio.FileSystem.Metadata.FileSystemInodeMetadata>? FileMetadata { get; init; }

    /// <summary>Host-relative path to image-relative path mapping for entries whose extracted host name was renamed. <para>解包时宿主名被改写的条目所用的宿主机相对路径到镜像相对路径映射。</para></summary>
    internal IReadOnlyDictionary<string, string>? RenamedHostPaths { get; init; }
}

/// <summary>
/// Source tree populate and configure passes: traversal, directory/symlink/file/special inode creation, hardlinks,
/// host extended-attribute copy, and the two-phase timestamp/permission/capability walk.
/// <para>源目录树填充与配置阶段：遍历、目录/符号链接/文件/特殊 inode 创建、硬链接、宿主扩展属性复制，以及时间戳/权限/能力的两阶段遍历。</para>
/// </summary>
internal static class Ext4PlannerPopulator
{
    private const int MaxDepth = 1024;
    private const int CopyBufferLength = 65536;
    private const uint TypeMask = 0xF000;

    private sealed class HardlinkEntry
    {
        internal ulong Device;
        internal ulong Inode;
        internal uint DestinationInode;
    }

    /// <summary>Executes the configured populate and configure passes. <para>执行配置好的填充与配置阶段。</para></summary>
    internal static void Run(Ext4PlannerFileSystem fs, Ext4PlannerPopulateRequest request)
    {
        ArgumentNullException.ThrowIfNull(fs);
        ArgumentNullException.ThrowIfNull(request);
        // The populate stage uses a 022 umask.
        fs.Umask = 0x12;
        var cancellationToken = request.CancellationToken;
        if (!fs.ExtentsEnabled)
        {
            throw new FileSystemUnsupportedFeatureException("The ext4 planner populate layer requires the extent feature.");
        }

        var provider = request.SourceProvider ?? Ext4PlannerHostSourceProvider.Instance;
        SelinuxFileContexts? selinux = null;
        Ext4PlannerFsConfig? fsConfig = null;
        if (request.AndroidConfigure)
        {
            selinux = Ext4PlannerSelinux.Open(request.FileContextsPath);
            if (request.FsConfig is not null)
            {
                fsConfig = request.FsConfig;
            }
            else if (request.FsConfigPath is not null)
            {
                using var reader = new StreamReader(request.FsConfigPath);
                fsConfig = Ext4PlannerFsConfig.Parse(reader, request.FsConfigPath);
            }
        }

        if (request.SourceDirectory is not null)
        {
            PopulateFs2(fs, Ext4PlannerConstants.RootInode, request.SourceDirectory, Ext4PlannerConstants.RootInode, provider, request.ExcludePaths, request.RenamedHostPaths, request.FixedTime, request.CopyHostExtendedAttributes, cancellationToken);
        }

        if (request.AndroidConfigure)
        {
            AndroidConfigureFs(fs, request.SourceDirectory, request.ProductOut, request.MountPoint, fsConfig, selinux, request.FixedTime, provider, cancellationToken);
        }

        ApplyFileXattrs(fs, request.FileXattrs, cancellationToken);
        ApplyFileMetadata(fs, request.FileMetadata, cancellationToken);
    }

    private static void PopulateFs2(Ext4PlannerFileSystem fs, uint parentInode, string source, uint root, IExt4PlannerSourceProvider provider,
        IReadOnlySet<string>? excludePaths, IReadOnlyDictionary<string, string>? renamedHostPaths, long fixedTime, bool copyHostExtendedAttributes, CancellationToken cancellationToken)
    {
        var hardlinks = new List<HardlinkEntry>();
        PopulateDirectory(fs, parentInode, source, root, hardlinks, provider, 0, string.Empty, excludePaths, renamedHostPaths, fixedTime, copyHostExtendedAttributes, cancellationToken);
    }

    private static void PopulateDirectory(
        Ext4PlannerFileSystem fs,
        uint parentInode,
        string sourceDirectory,
        uint root,
        List<HardlinkEntry> hardlinks,
        IExt4PlannerSourceProvider provider,
        int depth,
        string relativePath,
        IReadOnlySet<string>? excludePaths,
        IReadOnlyDictionary<string, string>? renamedHostPaths,
        long fixedTime,
        bool copyHostExtendedAttributes,
        CancellationToken cancellationToken)
    {
        if (depth > MaxDepth)
        {
            throw new FileSystemCorruptedException($"Source directory depth exceeds {MaxDepth}.");
        }

        var entries = new List<Ext4PlannerSourceEntry>(provider.ReadDirectory(sourceDirectory, cancellationToken));
        entries.Sort((left, right) => Ext4PlannerAlphasort.Instance.Compare(left.Name, right.Name));
        foreach (var entry in entries)
        {
            cancellationToken.ThrowIfCancellationRequested();
            if (entry.Name is "." or "..")
            {
                continue;
            }

            if (entry.Name.Contains('/', StringComparison.Ordinal) || entry.Name.Contains('\0', StringComparison.Ordinal))
            {
                throw new FileSystemCorruptedException("Source entry name contains a path separator or NUL.");
            }

            var entryRelativePath = relativePath.Length == 0 ? entry.Name : relativePath + "/" + entry.Name;
            if (excludePaths is { Count: > 0 } && excludePaths.Contains(entryRelativePath))
            {
                continue;
            }

            var imageEntryPath = renamedHostPaths is not null && renamedHostPaths.TryGetValue(entryRelativePath, out var mappedEntry)
                ? mappedEntry : entryRelativePath;
            var entryName = imageEntryPath[(imageEntryPath.LastIndexOf('/') + 1)..];

            var saveInode = false;
            var type = entry.Mode & TypeMask;
            if (type != 0x4000 && type != 0xA000 && entry.Nlink > 1)
            {
                var hardlink = FindHardlink(hardlinks, entry.Dev, entry.Ino);
                if (hardlink >= 0)
                {
                    AddLink(fs, parentInode, hardlinks[hardlink].DestinationInode, entryName, cancellationToken);
                    continue;
                }

                saveInode = true;
            }

            switch (type)
            {
                case 0x2000:
                case 0x6000:
                case 0x1000:
                case 0xC000:
                    DoMknodInternal(fs, parentInode, entryName, entry.Mode, entry.RdevMajor, entry.RdevMinor);
                    break;
                case 0xA000:
                    DoSymlinkInternal(fs, parentInode, entryName, entry.SymlinkTarget ?? string.Empty, root, cancellationToken);
                    break;
                case 0x8000:
                    DoWriteInternal(fs, parentInode, entry, entryName, root, provider, cancellationToken);
                    break;
                case 0x4000:
                    {
                        uint childInode;
                        if (!(parentInode == Ext4PlannerConstants.RootInode && string.Equals(entryName, "lost+found", StringComparison.Ordinal)))
                        {
                            DoMkdirInternal(fs, parentInode, entryName, root, cancellationToken);
                        }

                        if (!Lookup(fs, parentInode, entryName, out childInode))
                        {
                            throw new FileSystemCorruptedException($"Unable to look up directory '{entryName}' after creation.");
                        }

                        PopulateDirectory(fs, childInode, entry.FullPath, root, hardlinks, provider, depth + 1, entryRelativePath, excludePaths, renamedHostPaths, fixedTime, copyHostExtendedAttributes, cancellationToken);
                        break;
                    }
                default:
                    throw new FileSystemUnsupportedFeatureException($"Unsupported source file type 0x{entry.Mode & TypeMask:X4} for '{entryName}'.");
            }

            if (!Lookup(fs, parentInode, entryName, out var inode))
            {
                throw new FileSystemCorruptedException($"Unable to look up '{entryName}' after creation.");
            }

            SetInodeExtra(fs, inode, entry, fixedTime);
            if (copyHostExtendedAttributes)
            {
                ApplyHostExtendedAttributes(fs, provider, entry, inode, cancellationToken);
            }

            if (saveInode)
            {
                hardlinks.Add(new HardlinkEntry { Device = entry.Dev, Inode = entry.Ino, DestinationInode = inode });
            }
        }
    }

    private static void ApplyHostExtendedAttributes(Ext4PlannerFileSystem fs, IExt4PlannerSourceProvider provider,
        Ext4PlannerSourceEntry entry, uint inodeNumber, CancellationToken cancellationToken)
    {
        var attributes = provider.ReadExtendedAttributes(entry);
        if (attributes.Count == 0)
        {
            return;
        }

        if (!fs.HasFeature(Ext4PlannerFeature.ExtAttr))
        {
            throw new FileSystemUnsupportedFeatureException(
                $"Host extended attributes on '{entry.Name}' require the ext_attr feature.");
        }

        var handle = Ext4PlannerXattrHandle.Open(fs, inodeNumber);
        foreach (var attribute in attributes.OrderBy(static pair => pair.Key, StringComparer.Ordinal))
        {
            cancellationToken.ThrowIfCancellationRequested();
            handle.Set(attribute.Key, attribute.Value);
        }
    }

    private static void ApplyFileXattrs(Ext4PlannerFileSystem fs,
        IReadOnlyDictionary<string, IReadOnlyDictionary<string, byte[]>>? fileXattrs, CancellationToken cancellationToken)
    {
        if (fileXattrs is not { Count: > 0 })
        {
            return;
        }

        foreach (var pair in fileXattrs.OrderBy(static pair => pair.Key, StringComparer.Ordinal))
        {
            cancellationToken.ThrowIfCancellationRequested();
            var inodeNumber = ResolveInodePath(fs, pair.Key, cancellationToken);
            var handle = Ext4PlannerXattrHandle.Open(fs, inodeNumber);
            foreach (var attribute in pair.Value.OrderBy(static pair => pair.Key, StringComparer.Ordinal))
            {
                cancellationToken.ThrowIfCancellationRequested();
                handle.Set(attribute.Key, attribute.Value);
            }
        }
    }

    private static uint EncodeTimeExtra(long seconds, uint nanoseconds)
    {
        var epoch = (uint)(((seconds - (long)(int)unchecked((uint)seconds)) >> 32) & Ext4PlannerConstants.Ext4EpochMask);
        return epoch | (nanoseconds << Ext4PlannerConstants.Ext4NsecShift);
    }

    private static void ApplyFileMetadata(Ext4PlannerFileSystem fs,
        IReadOnlyDictionary<string, UotanStudio.FileSystem.Metadata.FileSystemInodeMetadata>? fileMetadata,
        CancellationToken cancellationToken)
    {
        if (fileMetadata is not { Count: > 0 })
        {
            return;
        }

        foreach (var pair in fileMetadata.OrderBy(static pair => pair.Key, StringComparer.Ordinal))
        {
            cancellationToken.ThrowIfCancellationRequested();
            var inodeNumber = ResolveInodePath(fs, pair.Key, cancellationToken);
            var inode = fs.ReadInodeFull(inodeNumber);
            var metadata = pair.Value;
            if (metadata.AccessTime is { } access)
            {
                inode.Atime = unchecked((uint)access.Seconds);
                inode.AtimeExtra = EncodeTimeExtra(access.Seconds, access.Nanoseconds);
            }

            if (metadata.ChangeTime is { } change)
            {
                inode.Ctime = unchecked((uint)change.Seconds);
                inode.CtimeExtra = EncodeTimeExtra(change.Seconds, change.Nanoseconds);
            }

            if (metadata.ModificationTime is { } modification)
            {
                inode.Mtime = unchecked((uint)modification.Seconds);
                inode.MtimeExtra = EncodeTimeExtra(modification.Seconds, modification.Nanoseconds);
            }

            if (metadata.BirthTime is { } birth)
            {
                inode.Crtime = unchecked((uint)birth.Seconds);
                inode.CrtimeExtra = EncodeTimeExtra(birth.Seconds, birth.Nanoseconds);
            }

            inode.Generation = metadata.Generation;
            if (metadata.ProjectId is { } projectId)
            {
                inode.Projid = projectId;
            }

            if (metadata.Version is { } version)
            {
                inode.Osd1 = (uint)version;
                inode.VersionHi = (uint)(version >> 32);
            }

            fs.WriteInodeFull(inodeNumber, inode);
        }
    }

    private static uint ResolveInodePath(Ext4PlannerFileSystem fs, string imagePath, CancellationToken cancellationToken)
    {
        uint current = Ext4PlannerConstants.RootInode;
        foreach (var segment in imagePath.Split('/', StringSplitOptions.RemoveEmptyEntries))
        {
            cancellationToken.ThrowIfCancellationRequested();
            if (!Lookup(fs, current, segment, out var next))
            {
                throw new FileSystemCorruptedException($"Path component '{segment}' does not exist in directory inode {current}.");
            }

            current = next;
        }

        return current;
    }

    private static int FindHardlink(List<HardlinkEntry> hardlinks, ulong device, ulong inode)
    {
        for (var index = 0; index < hardlinks.Count; index++)
        {
            if (hardlinks[index].Device == device && hardlinks[index].Inode == inode)
            {
                return index;
            }
        }

        return -1;
    }

    private static void AddLink(Ext4PlannerFileSystem fs, uint parentInode, uint inode, string name, CancellationToken cancellationToken)
    {
        var target = fs.ReadInode(inode);
        var fileType = Ext4PlannerDirectory.FileTypeFromMode(target.Mode);
        if (!Link(fs, parentInode, name, inode, fileType, cancellationToken))
        {
            ExpandDir(fs, parentInode, cancellationToken);
            if (!Link(fs, parentInode, name, inode, fileType, cancellationToken))
            {
                throw new FileSystemCorruptedException($"Unable to link '{name}' into directory inode {parentInode}.");
            }
        }

        target.LinksCount++;
        fs.WriteInode(inode, target);
    }

    private static void SetInodeExtra(Ext4PlannerFileSystem fs, uint inodeNumber, Ext4PlannerSourceEntry entry, long fixedTime)
    {
        var inode = fs.ReadInode(inodeNumber);
        inode.Uid = entry.Uid;
        inode.Gid = entry.Gid;
        inode.Mode = (ushort)((inode.Mode & TypeMask) | (entry.Mode & 0xFFFF));
        if (fixedTime == -1)
        {
            inode.SetXTime(Ext4PlannerTimeKind.Atime, entry.Atime, entry.AtimeNsec);
            inode.SetXTime(Ext4PlannerTimeKind.Ctime, entry.Ctime, entry.CtimeNsec);
            inode.SetXTime(Ext4PlannerTimeKind.Mtime, entry.Mtime, entry.MtimeNsec);
            if (entry.AtimeNsec != 0 || entry.CtimeNsec != 0 || entry.MtimeNsec != 0)
            {
                fs.WriteInodeFull(inodeNumber, inode);
                return;
            }
        }
        else
        {
            inode.SetTimeClamped(Ext4PlannerTimeKind.Atime, fixedTime);
            inode.SetTimeClamped(Ext4PlannerTimeKind.Ctime, fixedTime);
            inode.SetTimeClamped(Ext4PlannerTimeKind.Mtime, fixedTime);
        }

        fs.WriteInode(inodeNumber, inode);
    }


    private static void DoMknodInternal(Ext4PlannerFileSystem fs, uint cwd, string name, uint sourceMode, uint rdevMajor, uint rdevMinor)
    {
        ushort mode;
        byte fileType;
        switch (sourceMode & TypeMask)
        {
            case 0x2000:
                mode = 0x2000;
                fileType = 3;
                break;
            case 0x6000:
                mode = 0x6000;
                fileType = 4;
                break;
            case 0x1000:
                mode = 0x1000;
                fileType = 5;
                break;
            case 0xC000:
                mode = 0xC000;
                fileType = 6;
                break;
            default:
                throw new FileSystemCorruptedException($"Invalid special file mode 0x{sourceMode:X}.");
        }

        var inodeNumber = fs.NewInode(cwd, 0x1ED);
        if (!Link(fs, cwd, name, inodeNumber, fileType, CancellationToken.None))
        {
            ExpandDir(fs, cwd, CancellationToken.None);
            if (!Link(fs, cwd, name, inodeNumber, fileType, CancellationToken.None))
            {
                throw new FileSystemCorruptedException($"Unable to link special file '{name}'.");
            }
        }

        fs.InodeAllocStats(inodeNumber, 1, false);
        var inode = new Ext4PlannerInode { Mode = mode };
        var now = fs.Now;
        inode.SetTimeClamped(Ext4PlannerTimeKind.Atime, now);
        inode.SetTimeClamped(Ext4PlannerTimeKind.Ctime, now);
        inode.SetTimeClamped(Ext4PlannerTimeKind.Mtime, now);
        if (rdevMajor < 256 && rdevMinor < 256)
        {
            inode.IBlock[0] = (byte)((rdevMajor * 256 + rdevMinor) & 0xFF);
            inode.IBlock[1] = (byte)(((rdevMajor * 256 + rdevMinor) >> 8) & 0xFF);
            inode.IBlock[2] = 0;
            inode.IBlock[3] = 0;
            inode.IBlock[4] = 0;
            inode.IBlock[5] = 0;
            inode.IBlock[6] = 0;
            inode.IBlock[7] = 0;
        }
        else
        {
            for (var index = 0; index < 4; index++)
            {
                inode.IBlock[index] = 0;
            }

            var encoded = (rdevMinor & 0xFF) | (rdevMajor << 8) | ((rdevMinor & ~0xFFu) << 12);
            BinaryPrimitives.WriteUInt32LittleEndian(inode.IBlock.AsSpan(4, 4), encoded);
        }

        inode.LinksCount = 1;
        fs.WriteNewInode(inodeNumber, inode);
    }

    private static void DoSymlinkInternal(Ext4PlannerFileSystem fs, uint cwd, string name, string target, uint root, CancellationToken cancellationToken)
    {
        _ = root;
        if (!Symlink(fs, cwd, 0, name, target, cancellationToken))
        {
            ExpandDir(fs, cwd, cancellationToken);
            if (!Symlink(fs, cwd, 0, name, target, cancellationToken))
            {
                throw new FileSystemCorruptedException($"Unable to create symlink '{name}'.");
            }
        }
    }

    private static bool Symlink(Ext4PlannerFileSystem fs, uint parent, uint inodeNumber, string name, string target, CancellationToken cancellationToken)
    {
        if (fs.InlineDataEnabled)
        {
            throw new FileSystemUnsupportedFeatureException("Inline data symlinks are not supported by the ext4 planner.");
        }

        var targetBytes = Encoding.UTF8.GetBytes(target);
        var targetLength = targetBytes.Length;
        if (targetLength >= fs.BlockSize)
        {
            throw new FileSystemCorruptedException("Symbolic link target is too long.");
        }

        var blockBuffer = new byte[fs.BlockSize];
        targetBytes.CopyTo(blockBuffer, 0);
        var inode = new Ext4PlannerInode();
        var fastLink = targetLength < 60;
        long block = 0;
        if (!fastLink)
        {
            block = fs.NewBlock2(Ext4PlannerExtentTree.FindInodeGoal(fs, inodeNumber, inode, 0));
        }

        var allocatedInode = inodeNumber;
        if (allocatedInode == 0)
        {
            allocatedInode = fs.NewInode(parent, 0xA1ED);
        }

        inode.Mode = 0xA1FF;
        inode.Uid = 0;
        inode.Gid = 0;
        inode.LinksCount = 1;
        inode.Size = targetLength;
        var dropRefCount = true;
        try
        {
            if (fastLink)
            {
                targetBytes.CopyTo(inode.IBlock, 0);
            }
            else
            {
                fs.IblkSet(inode, 1);
                inode.Flags |= Ext4PlannerConstants.ExtentsFlag;
            }

            fs.WriteNewInode(allocatedInode, inode);
            if (!fastLink)
            {
                var physical = block;
                var status = Ext4PlannerExtentTree.Bmap(fs, allocatedInode, inode, Ext4PlannerExtentTree.BmapSet, 0, out _, ref physical);
                if (status != Ext4PlannerExtentStatus.Ok)
                {
                    throw new FileSystemCorruptedException($"Unable to map symlink data block for inode {allocatedInode}.");
                }

                fs.WriteBlock(block, blockBuffer);
                fs.BlockAllocStats(block, 1);
            }

            fs.InodeAllocStats(allocatedInode, 1, false);
            if (Lookup(fs, parent, name, out _))
            {
                throw new FileSystemCorruptedException($"Symbolic link '{name}' already exists.");
            }

            if (!Link(fs, parent, name, allocatedInode, Ext4PlannerDirectory.TypeSymlink, cancellationToken))
            {
                if (!fastLink)
                {
                    fs.BlockAllocStats(block, -1);
                }

                fs.InodeAllocStats(allocatedInode, -1, false);
                dropRefCount = false;
                return false;
            }

            dropRefCount = false;
            return true;
        }
        finally
        {
            if (dropRefCount)
            {
                if (!fastLink)
                {
                    fs.BlockAllocStats(block, -1);
                }

                fs.InodeAllocStats(allocatedInode, -1, false);
            }
        }
    }

    private static void DoMkdirInternal(Ext4PlannerFileSystem fs, uint cwd, string name, uint root, CancellationToken cancellationToken)
    {
        _ = root;
        if (!Mkdir(fs, cwd, 0, name, cancellationToken))
        {
            ExpandDir(fs, cwd, cancellationToken);
            if (!Mkdir(fs, cwd, 0, name, cancellationToken))
            {
                throw new FileSystemCorruptedException($"Unable to create directory '{name}'.");
            }
        }
    }

    private static bool Mkdir(Ext4PlannerFileSystem fs, uint parent, uint requestedInode, string name, CancellationToken cancellationToken)
    {
        if (fs.InlineDataEnabled)
        {
            throw new FileSystemUnsupportedFeatureException("Inline data directories are not supported by the ext4 planner.");
        }

        var inodeNumber = requestedInode;
        if (inodeNumber == 0)
        {
            inodeNumber = fs.NewInode(parent, 0x41ED);
        }

        var inode = new Ext4PlannerInode();
        var block = fs.NewBlock2(Ext4PlannerExtentTree.FindInodeGoal(fs, inodeNumber, inode, 0));
        var blockBuffer = Ext4PlannerDirectory.BuildNewDirectoryBlock(fs.BlockSize, inodeNumber, parent, fs.FiletypeEnabled, fs.MetadataCsum);
        var parentInode = parent != inodeNumber ? fs.ReadInode(parent) : new Ext4PlannerInode();
        inode.Mode = (ushort)(0x4000 | (0x1FF & ~fs.Umask));
        inode.Uid = 0;
        inode.Gid = 0;
        if (fs.ExtentsEnabled)
        {
            inode.Flags |= Ext4PlannerConstants.ExtentsFlag;
        }
        else
        {
            inode.SetBlockPointer(0, (uint)block);
        }

        inode.Size = fs.BlockSize;
        fs.IblkSet(inode, 1);
        inode.LinksCount = 2;
        var dropRefCount = true;
        try
        {
            fs.WriteNewInode(inodeNumber, inode);
            if (!Ext4PlannerDirectory.SetDirBlockChecksum(blockBuffer, fs.BlockSize, inodeNumber, inode.Generation, fs.CsumSeed, fs.MetadataCsum))
            {
                throw new FileSystemCorruptedException("Directory block has no space for a checksum.");
            }

            fs.WriteBlock(block, blockBuffer);
            if (fs.ExtentsEnabled)
            {
                var status = Ext4PlannerExtentTree.Open(fs, inodeNumber, inode, out var handle);
                if (status != Ext4PlannerExtentStatus.Ok)
                {
                    throw new FileSystemCorruptedException($"Unable to open extent tree for directory inode {inodeNumber}.");
                }

                status = Ext4PlannerExtentTree.SetBmap(handle, 0, block, 0);
                if (status != Ext4PlannerExtentStatus.Ok)
                {
                    throw new FileSystemCorruptedException($"Unable to map first directory block for inode {inodeNumber}.");
                }
            }

            fs.BlockAllocStats(block, 1);
            fs.InodeAllocStats(inodeNumber, 1, true);
            if (Lookup(fs, parent, name, out _))
            {
                return false;
            }

            if (!Link(fs, parent, name, inodeNumber, Ext4PlannerDirectory.TypeDirectory, cancellationToken))
            {
                fs.BlockAllocStats(block, -1);
                fs.InodeAllocStats(inodeNumber, -1, true);
                dropRefCount = false;
                return false;
            }

            if (parent != inodeNumber)
            {
                parentInode = fs.ReadInode(parent);
                parentInode.LinksCount++;
                fs.WriteInode(parent, parentInode);
            }

            dropRefCount = false;
            return true;
        }
        finally
        {
            if (dropRefCount)
            {
                fs.BlockAllocStats(block, -1);
                fs.InodeAllocStats(inodeNumber, -1, true);
            }
        }
    }

    private static void DoWriteInternal(
        Ext4PlannerFileSystem fs,
        uint cwd,
        Ext4PlannerSourceEntry entry,
        string dest,
        uint root,
        IExt4PlannerSourceProvider provider,
        CancellationToken cancellationToken)
    {
        _ = root;
        using var stream = provider.OpenRead(entry);
        if (Lookup(fs, cwd, dest, out _))
        {
            throw new FileSystemCorruptedException($"File '{dest}' already exists.");
        }

        var newFile = fs.NewInode(cwd, 0x1ED);
        if (!Link(fs, cwd, dest, newFile, Ext4PlannerDirectory.TypeRegularFile, cancellationToken))
        {
            ExpandDir(fs, cwd, cancellationToken);
            if (!Link(fs, cwd, dest, newFile, Ext4PlannerDirectory.TypeRegularFile, cancellationToken))
            {
                throw new FileSystemCorruptedException($"Unable to link file '{dest}'.");
            }
        }

        fs.InodeAllocStats(newFile, 1, false);
        var inode = new Ext4PlannerInode
        {
            Mode = (ushort)((entry.Mode & ~TypeMask) | 0x8000),
            LinksCount = 1,
        };
        var now = fs.Now;
        inode.SetTimeClamped(Ext4PlannerTimeKind.Atime, now);
        inode.SetTimeClamped(Ext4PlannerTimeKind.Ctime, now);
        inode.SetTimeClamped(Ext4PlannerTimeKind.Mtime, now);
        fs.InodeSizeSet(inode, entry.Size);
        if (fs.InlineDataEnabled)
        {
            throw new FileSystemUnsupportedFeatureException("Inline data files are not supported by the ext4 planner.");
        }

        if (fs.ExtentsEnabled)
        {
            inode.Flags &= ~Ext4PlannerConstants.ExtentsFlag;
            var status = Ext4PlannerExtentTree.Open(fs, newFile, inode, out _);
            if (status != Ext4PlannerExtentStatus.Ok)
            {
                throw new FileSystemCorruptedException($"Unable to initialize extent tree for inode {newFile}.");
            }
        }

        fs.WriteNewInode(newFile, inode);
        CopyFile(fs, stream, entry.Size, newFile, cancellationToken);
    }

    private static void CopyFile(Ext4PlannerFileSystem fs, Stream source, long size, uint inode, CancellationToken cancellationToken)
    {
        var handle = Ext4PlannerFileHandle.Open(fs, inode);
        var buffer = new byte[CopyBufferLength];
        try
        {
            long offset = 0;
            while (offset < size)
            {
                cancellationToken.ThrowIfCancellationRequested();
                var wanted = (int)Math.Min(CopyBufferLength, size - offset);
                var got = ReadUpTo(source, buffer, wanted);
                if (got < 0)
                {
                    throw new IOException($"Failed to read source file for inode {inode}.");
                }

                if (got == 0)
                {
                    break;
                }

                for (var position = 0; position < got; position += fs.BlockSize)
                {
                    var length = Math.Min(fs.BlockSize, got - position);
                    if (IsAllZero(buffer.AsSpan(position, length)))
                    {
                        continue;
                    }

                    handle.Seek(offset + position);
                    handle.Write(buffer.AsSpan(position, length));
                }

                offset += got;
            }
        }
        finally
        {
            handle.Close();
        }
    }

    private static int ReadUpTo(Stream stream, byte[] buffer, int count)
    {
        var total = 0;
        while (total < count)
        {
            var read = stream.Read(buffer, total, count - total);
            if (read == 0)
            {
                break;
            }

            total += read;
        }

        return total;
    }

    private static bool IsAllZero(ReadOnlySpan<byte> data)
    {
        foreach (var value in data)
        {
            if (value != 0)
            {
                return false;
            }
        }

        return true;
    }

    private static List<Ext4PlannerExtent> CollectDirectoryExtents(Ext4PlannerFileSystem fs, uint inodeNumber, Ext4PlannerInode inode)
    {
        var extents = new List<Ext4PlannerExtent>();
        var status = Ext4PlannerExtentTree.Open(fs, inodeNumber, inode, out var handle);
        if (status != Ext4PlannerExtentStatus.Ok)
        {
            throw new FileSystemUnsupportedFeatureException($"Inode {inodeNumber} is not an extent-mapped directory.");
        }

        status = Ext4PlannerExtentTree.Get(handle, Ext4PlannerExtentTree.OpRoot, out var extent);
        while (status == Ext4PlannerExtentStatus.Ok)
        {
            if ((extent.Flags & Ext4PlannerExtentTree.FlagLeaf) != 0)
            {
                extents.Add(extent);
            }

            status = Ext4PlannerExtentTree.Get(handle, Ext4PlannerExtentTree.OpNext, out extent);
        }

        if (status != Ext4PlannerExtentStatus.NoNext)
        {
            throw new FileSystemCorruptedException($"Failed to iterate extents of directory inode {inodeNumber}.");
        }

        return extents;
    }

    private static IEnumerable<long> EnumerateDirectoryBlocks(Ext4PlannerFileSystem fs, uint inodeNumber, Ext4PlannerInode inode)
    {
        foreach (var extent in CollectDirectoryExtents(fs, inodeNumber, inode))
        {
            for (var index = 0; index < extent.Length; index++)
            {
                yield return extent.PhysicalBlock + index;
            }
        }
    }

    private static bool Link(Ext4PlannerFileSystem fs, uint directory, string name, uint inode, byte fileType, CancellationToken cancellationToken)
    {
        var directoryInode = fs.ReadInode(directory);
        if ((directoryInode.Flags & Ext4PlannerConstants.IndexFlag) != 0)
        {
            throw new FileSystemUnsupportedFeatureException("Indexed (htree) directory linking is not supported by the ext4 planner.");
        }

        var nameBytes = Ext4PlannerNameEncoding.Encode(name);
        foreach (var physical in EnumerateDirectoryBlocks(fs, directory, directoryInode))
        {
            cancellationToken.ThrowIfCancellationRequested();
            var block = fs.ReadBlock(physical);
            var result = Ext4PlannerDirectory.LinkInBlock(
                block,
                fs.BlockSize,
                nameBytes,
                inode,
                fileType,
                fs.FiletypeEnabled,
                fs.MetadataCsum,
                directory,
                directoryInode.Generation,
                fs.CsumSeed);
            if (result.Changed)
            {
                fs.WriteBlock(physical, block);
            }

            if (result.Linked)
            {
                return true;
            }
        }

        return false;
    }

    private static void ExpandDir(Ext4PlannerFileSystem fs, uint directory, CancellationToken cancellationToken)
    {
        var inode = fs.ReadInode(directory);
        if ((inode.Mode & TypeMask) != 0x4000)
        {
            throw new FileSystemCorruptedException($"Inode {directory} is not a directory.");
        }

        if (fs.InlineDataEnabled)
        {
            throw new FileSystemUnsupportedFeatureException("Expanding inline data directories is not supported by the ext4 planner.");
        }

        var goal = Ext4PlannerExtentTree.FindInodeGoal(fs, directory, inode, 0);
        var iterateInode = fs.ReadInode(directory);
        var status = Ext4PlannerExtentTree.Open(fs, directory, iterateInode, out var handle);
        if (status != Ext4PlannerExtentStatus.Ok)
        {
            throw new FileSystemCorruptedException($"Unable to open extent tree of directory inode {directory}.");
        }

        long blockCount = 0;
        var extentStatus = Ext4PlannerExtentTree.Get(handle, Ext4PlannerExtentTree.OpRoot, out var extent);
        while (extentStatus == Ext4PlannerExtentStatus.Ok)
        {
            cancellationToken.ThrowIfCancellationRequested();
            if ((extent.Flags & Ext4PlannerExtentTree.FlagLeaf) != 0)
            {
                if (extent.LogicalBlock + extent.Length <= blockCount)
                {
                    // Earlier extents already covered this logical range.
                }
                else
                {
                    if (extent.LogicalBlock > blockCount)
                    {
                        blockCount = extent.LogicalBlock;
                    }

                    for (var index = 0; index < extent.Length; index++)
                    {
                        goal = extent.PhysicalBlock + index;
                        blockCount++;
                    }
                }
            }

            extentStatus = Ext4PlannerExtentTree.Get(handle, Ext4PlannerExtentTree.OpNext, out extent);
        }

        if (extentStatus != Ext4PlannerExtentStatus.NoNext)
        {
            throw new FileSystemCorruptedException($"Failed to iterate extents of directory inode {directory}.");
        }

        var clusterBits = (int)fs.SuperBlock.LogClusterSize - (int)fs.SuperBlock.LogBlockSize;
        var clusterRatio = 1L << Math.Max(0, clusterBits);
        var clusterMask = clusterBits > 0 ? clusterRatio - 1 : 0;
        long newBlock;
        var newBlocks = 0;
        if (blockCount != 0 && (goal >> clusterBits) == ((goal + 1) >> clusterBits))
        {
            newBlock = goal + 1;
        }
        else
        {
            goal &= ~clusterMask;
            newBlock = fs.NewBlock2(goal);
            newBlocks++;
            fs.BlockAllocStats(newBlock, 1);
        }

        if (blockCount > 0)
        {
            var block = Ext4PlannerDirectory.BuildNewDirectoryBlock(fs.BlockSize, 0, 0, fs.FiletypeEnabled, fs.MetadataCsum);
            if (!Ext4PlannerDirectory.SetDirBlockChecksum(block, fs.BlockSize, directory, iterateInode.Generation, fs.CsumSeed, fs.MetadataCsum))
            {
                throw new FileSystemCorruptedException("Expanded directory block has no space for a checksum.");
            }

            fs.WriteBlock(newBlock, block);
        }
        else
        {
            fs.ZeroBlocks(newBlock, 1);
        }

        status = Ext4PlannerExtentTree.SetBmap(handle, blockCount, newBlock, 0);
        if (status != Ext4PlannerExtentStatus.Ok)
        {
            throw new FileSystemCorruptedException($"Unable to map the expanded block of directory inode {directory}.");
        }

        var updated = fs.ReadInode(directory);
        fs.InodeSizeSet(updated, updated.Size + fs.BlockSize);
        fs.IblkAddBlocks(updated, newBlocks);
        fs.WriteInode(directory, updated);
    }

    private static bool Lookup(Ext4PlannerFileSystem fs, uint directory, string name, out uint inode)
    {
        inode = 0;
        var directoryInode = fs.ReadInode(directory);
        var nameBytes = Ext4PlannerNameEncoding.Encode(name);
        foreach (var physical in EnumerateDirectoryBlocks(fs, directory, directoryInode))
        {
            var block = fs.ReadBlock(physical);
            if (Ext4PlannerDirectory.TryLookupInBlock(block, fs.BlockSize, nameBytes, out inode, out _))
            {
                return true;
            }
        }

        return false;
    }

    private static uint Namei(Ext4PlannerFileSystem fs, uint root, uint cwd, string path)
    {
        var current = path.StartsWith('/') ? root : cwd;
        foreach (var segment in path.Split('/', StringSplitOptions.RemoveEmptyEntries))
        {
            if (!Lookup(fs, current, segment, out current))
            {
                throw new FileSystemCorruptedException($"Path component '{segment}' does not exist in directory inode {current}.");
            }
        }

        return current;
    }

    private static void AndroidConfigureFs(
        Ext4PlannerFileSystem fs,
        string? sourceDirectory,
        string? targetOut,
        string mountpoint,
        Ext4PlannerFsConfig? fsConfig,
        SelinuxFileContexts? selinux,
        long fixedTime,
        IExt4PlannerSourceProvider provider,
        CancellationToken cancellationToken)
    {
        _ = targetOut;
        var path = mountpoint;
        if (mountpoint.Length == 1 && mountpoint[0] == '/')
        {
            path = string.Empty;
        }

        ConfigureInode(fs, Ext4PlannerConstants.RootInode, mountpoint, mountpoint, sourceDirectory, mountpoint, fsConfig, selinux, fixedTime, provider);
        WalkDirectory(fs, Ext4PlannerConstants.RootInode, path, mountpoint, sourceDirectory, mountpoint, fsConfig, selinux, fixedTime, provider, cancellationToken);
    }

    private static void WalkDirectory(
        Ext4PlannerFileSystem fs,
        uint directory,
        string pathPrefix,
        string mountpoint,
        string? sourceDirectory,
        string mountRoot,
        Ext4PlannerFsConfig? fsConfig,
        SelinuxFileContexts? selinux,
        long fixedTime,
        IExt4PlannerSourceProvider provider,
        CancellationToken cancellationToken)
    {
        var directoryInode = fs.ReadInode(directory);
        var blockSize = fs.BlockSize;
        foreach (var physical in EnumerateDirectoryBlocks(fs, directory, directoryInode))
        {
            cancellationToken.ThrowIfCancellationRequested();
            var block = fs.ReadBlock(physical);
            var offset = 0;
            while (offset < blockSize - 8)
            {
                var recLen = Ext4PlannerDirectory.GetRecLen(blockSize, block, offset);
                if (recLen < 8 || (recLen & 3) != 0 || offset + recLen > blockSize ||
                    Ext4PlannerDirectory.GetNameLength(block, offset) + 8 > recLen)
                {
                    throw new FileSystemCorruptedException($"Directory inode {directory} has a malformed entry at offset {offset}.");
                }

                var entryInode = BinaryPrimitives.ReadUInt32LittleEndian(block.AsSpan(offset, 4));
                var nameLength = Ext4PlannerDirectory.GetNameLength(block, offset);
                if (entryInode != 0)
                {
                    var name = Encoding.UTF8.GetString(block.AsSpan(offset + 8, nameLength));
                    if (name is not ("." or ".."))
                    {
                        var filename = pathPrefix + "/" + name;
                        if (name.StartsWith("lost+found", StringComparison.Ordinal))
                        {
                            // The configure stage updates only the SELinux label for lost+found.
                            SetSelinuxXattr(fs, entryInode, filename, selinux);
                        }
                        else
                        {
                            ConfigureInode(fs, entryInode, filename, mountpoint, sourceDirectory, mountRoot, fsConfig, selinux, fixedTime, provider);
                            var child = fs.ReadInode(entryInode);
                            if ((child.Mode & TypeMask) == 0x4000)
                            {
                                WalkDirectory(fs, entryInode, filename, mountpoint, sourceDirectory, mountRoot, fsConfig, selinux, fixedTime, provider, cancellationToken);
                            }
                        }
                    }
                }

                offset += recLen;
            }
        }
    }

    private static void ConfigureInode(
        Ext4PlannerFileSystem fs,
        uint inodeNumber,
        string filename,
        string mountpoint,
        string? sourceDirectory,
        string mountRoot,
        Ext4PlannerFsConfig? fsConfig,
        SelinuxFileContexts? selinux,
        long fixedTime,
        IExt4PlannerSourceProvider provider)
    {
        SetTimestamp(fs, inodeNumber, filename, mountpoint, sourceDirectory, mountRoot, fixedTime, provider);
        SetSelinuxXattr(fs, inodeNumber, filename, selinux);
        SetPermsAndCaps(fs, inodeNumber, filename, mountpoint, fsConfig);
    }

    private static void SetSelinuxXattr(Ext4PlannerFileSystem fs, uint inodeNumber, string filename, SelinuxFileContexts? selinux)
    {
        if (selinux is null)
        {
            return;
        }

        var inode = fs.ReadInode(inodeNumber);
        var value = Ext4PlannerSelinux.EncodeXattrValue(selinux, filename, inode.Mode);
        var handle = Ext4PlannerXattrHandle.Open(fs, inodeNumber);
        handle.Set("security.selinux", value);
    }

    private static void SetTimestamp(
        Ext4PlannerFileSystem fs,
        uint inodeNumber,
        string filename,
        string mountpoint,
        string? sourceDirectory,
        string mountRoot,
        long fixedTime,
        IExt4PlannerSourceProvider provider)
    {
        var inode = fs.ReadInode(inodeNumber);
        if (fixedTime == -1 && sourceDirectory is not null)
        {
            var relative = filename.Length >= mountpoint.Length ? filename[mountpoint.Length..] : filename;
            var sourcePath = sourceDirectory + "/" + relative;
            var entry = provider.Stat(sourcePath);
            inode.SetXTime(Ext4PlannerTimeKind.Atime, entry.Mtime, entry.MtimeNsec);
            inode.SetXTime(Ext4PlannerTimeKind.Ctime, entry.Mtime, entry.MtimeNsec);
            inode.SetXTime(Ext4PlannerTimeKind.Mtime, entry.Mtime, entry.MtimeNsec);
            _ = mountRoot;
            if (entry.MtimeNsec != 0)
            {
                fs.WriteInodeFull(inodeNumber, inode);
            }
            else
            {
                fs.WriteInode(inodeNumber, inode);
            }

            return;
        }

        var value = unchecked((uint)fixedTime);
        inode.Atime = value;
        inode.Ctime = value;
        inode.Mtime = value;

        _ = mountRoot;
        fs.WriteInode(inodeNumber, inode);
    }

    private static void SetPermsAndCaps(Ext4PlannerFileSystem fs, uint inodeNumber, string filename, string mountpoint, Ext4PlannerFsConfig? fsConfig)
    {
        var inode = fs.ReadInode(inodeNumber);
        var lookupName = string.Equals(filename, mountpoint, StringComparison.Ordinal) ? string.Empty : filename;
        uint uid;
        uint gid;
        uint mode;
        ulong capabilities;
        if (fsConfig is not null)
        {
            var entry = fsConfig.Resolve(lookupName);
            uid = entry.Uid;
            gid = entry.Gid;
            mode = entry.Mode;
            capabilities = entry.Capabilities;
        }
        else
        {
            // The built-in default fs_config strips one leading slash and tests the directory bit on the mode
            // before permissions are rewritten; unmatched paths fall back to 0:0 with 0755/0644.
            var builtinPath = lookupName.Length > 0 && lookupName[0] == '/' ? lookupName[1..] : lookupName;
            var isDirectory = (inode.Mode & TypeMask) == 0x4000;
            var entry = F2fsSloadDefaultFsConfig.Resolve(builtinPath, isDirectory);
            uid = entry.Uid;
            gid = entry.Gid;
            mode = entry.Mode;
            capabilities = entry.Capabilities;
        }

        inode.Uid = uid;
        inode.Gid = gid;
        inode.Mode = (ushort)((inode.Mode & TypeMask) | (mode & 0xFFFF));
        fs.WriteInode(inodeNumber, inode);
        if (capabilities != 0)
        {
            var handle = Ext4PlannerXattrHandle.Open(fs, inodeNumber);
            handle.Set("security.capability", Ext4PlannerCapabilities.EncodeVfsCapDataV2(capabilities));
        }
    }
}