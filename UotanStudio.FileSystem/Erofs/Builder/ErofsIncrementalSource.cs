using UotanStudio.FileSystem.Erofs.Parser;
using UotanStudio.FileSystem.Erofs.Planner;
using UotanStudio.FileSystem.Metadata;
using UotanStudio.Paths;

namespace UotanStudio.FileSystem.Erofs.Builder;

/// <summary>
/// Stages an incremental rebuild of an existing EROFS image: it materializes the image tree, records every entry in
/// the source manifest, and overlays a host directory onto that tree. An overlay entry replaces the base entry at
/// the same path, a whiteout marker removes the base entry (and its descendants) and, unless overlay metadata is
/// stripped, publishes a whiteout node at that path, and an opaque marker removes the base descendants of one
/// directory. The caller builds the merged tree into a complete new image and replaces the original image atomically;
/// no block of the previous image is reused or appended to.
/// <para>为现有 EROFS 镜像暂存一次增量重建：把镜像目录树展开到宿主目录，将每个条目记入源清单，再把覆盖目录叠加到该树。
/// 覆盖条目替换同一路径的基础条目；whiteout 标记移除基础条目及其后代，并在未剥离 overlay 元数据时于该路径发布一个
/// whiteout 节点；opaque 标记移除某个目录的基础后代。调用方把合并后的树构建为完整新镜像并原子替换原镜像；原镜像的
/// 任何块都不会被复用或追加。</para>
/// </summary>
internal static class ErofsIncrementalSource
{
    internal sealed class StagedTree
    {
        internal required string TemporaryRoot { get; init; }

        internal required string TreeRoot { get; init; }

        internal required Dictionary<string, FileSystemSourceEntry> Entries { get; init; }
    }

    /// <summary>Materializes the base image and overlays the source directory onto it.</summary>
    /// <para>展开基础镜像并把源目录覆盖到其上。</para>
    /// <param name="imagePath">Existing single-device EROFS image. <para>现存的单设备 EROFS 镜像。</para></param>
    /// <param name="sourceDirectory">Host directory holding the overlay entries. <para>承载覆盖条目的宿主目录。</para></param>
    /// <param name="options">Build options carrying the overlay and cancellation switches.
    /// <para>携带 overlay 与取消开关的构建选项。</para></param>
    /// <param name="token">Cancels staging and extraction. <para>取消暂存与展开。</para></param>
    /// <returns>The temporary staging tree and its manifest. <para>临时暂存目录树及其清单。</para></returns>
    internal static StagedTree Stage(string imagePath, string sourceDirectory, ErofsOptions options,
        CancellationToken token)
    {
        var temporaryRoot = Path.Combine(PathRoots.TempRoot, $"uotan-erofs-incremental-{Guid.NewGuid():N}");
        var treeRoot = Path.Combine(temporaryRoot, "tree");
        Directory.CreateDirectory(treeRoot);
        try
        {
            using var input = new FileStream(imagePath, FileMode.Open, FileAccess.Read, FileShare.Read);
            using var parser = new ErofsParser(input, 1_000_000, 4_000_000, token);
            var entries = parser.EnumerateEntries();
            parser.ExtractToDirectory(treeRoot, null, token, overwrite: true);
            var manifest = BuildManifest(entries);
            token.ThrowIfCancellationRequested();
            OverlayDirectory(treeRoot, sourceDirectory, manifest, options.AufsWhiteouts,
                options.StripOverlayMetadata, token);
            return new StagedTree { TemporaryRoot = temporaryRoot, TreeRoot = treeRoot, Entries = manifest };
        }
        catch
        {
            TryDeleteDirectory(temporaryRoot);
            throw;
        }
    }

    /// <summary>Deletes a temporary staging tree, ignoring host deletion failures.
    /// <para>删除临时暂存目录树，忽略宿主删除失败。</para></summary>
    /// <param name="path">Directory to remove. <para>待移除目录。</para></param>
    internal static void TryDeleteDirectory(string path)
    {
        try
        {
            if (Directory.Exists(path))
            {
                Directory.Delete(path, recursive: true);
            }
        }
        catch (Exception exception) when (exception is IOException or UnauthorizedAccessException)
        {
        }
    }

    private static Dictionary<string, FileSystemSourceEntry> BuildManifest(IReadOnlyList<ErofsFileEntry> entries)
    {
        var manifest = new Dictionary<string, FileSystemSourceEntry>(StringComparer.Ordinal);
        var groups = new Dictionary<ulong, int>();
        var nextGroup = 1;
        foreach (var entry in entries)
        {
            var path = entry.Path == "." ? string.Empty : entry.Path.TrimStart('/');
            var kind = KindOf(entry.Mode);
            int? group = null;
            if (kind != FileSystemSourceEntryKind.Directory && entry.LinkCount > 1)
            {
                if (!groups.TryGetValue(entry.Nid, out var existing))
                {
                    existing = nextGroup++;
                    groups[entry.Nid] = existing;
                }

                group = existing;
            }

            var xattrs = entry.Xattrs is { Count: > 0 } recorded
                ? recorded.GroupBy(x => x.Name, StringComparer.Ordinal)
                    .ToDictionary(g => g.Key, g => g.First().Value, StringComparer.Ordinal)
                : null;
            manifest[path] = new FileSystemSourceEntry
            {
                Path = path,
                Kind = kind,
                Mode = entry.Mode,
                Uid = entry.Uid,
                Gid = entry.Gid,
                MtimeSeconds = entry.MTime > long.MaxValue ? 0 : (long)entry.MTime,
                MtimeNanoseconds = entry.MTimeNanoseconds,
                SymlinkTarget = kind == FileSystemSourceEntryKind.Symlink ? entry.SymlinkTarget ?? string.Empty : null,
                Rdev = kind is FileSystemSourceEntryKind.CharacterDevice or FileSystemSourceEntryKind.BlockDevice
                    ? entry.DeviceId
                    : 0,
                HardlinkGroup = group,
                Xattrs = xattrs,
            };
        }

        manifest.TryAdd(string.Empty, DefaultDirectory(string.Empty));
        return manifest;
    }

    private static FileSystemSourceEntryKind KindOf(ushort mode)
    {
        try
        {
            return FileSystemSourceEntry.KindOf(mode);
        }
        catch (InvalidDataException exception)
        {
            throw new FileSystemCorruptedException($"The EROFS image entry mode 0x{mode:X4} names no supported kind.", exception);
        }
    }

    private static void OverlayDirectory(string treeRoot, string sourceRoot,
        Dictionary<string, FileSystemSourceEntry> manifest, bool aufsWhiteouts, bool stripOverlayMetadata,
        CancellationToken token)
    {
        var sourceEntries = new List<OverlayEntry>();
        CollectOverlay(sourceRoot, string.Empty, sourceEntries, token);
        sourceEntries.Sort(static (left, right) => string.CompareOrdinal(left.RelativePath, right.RelativePath));
        var opaqueDirectories = new HashSet<string>(StringComparer.Ordinal);
        foreach (var entry in sourceEntries)
        {
            if (!aufsWhiteouts)
            {
                continue;
            }

            var separator = entry.RelativePath.LastIndexOf('/');
            var parent = separator < 0 ? string.Empty : entry.RelativePath[..separator];
            var name = separator < 0 ? entry.RelativePath : entry.RelativePath[(separator + 1)..];
            if (string.Equals(name, ".wh..wh..opq", StringComparison.Ordinal))
            {
                RemoveDescendants(manifest, parent);
                DeleteTreeDescendants(treeRoot, parent);
                opaqueDirectories.Add(parent);
                continue;
            }

            if (!name.StartsWith(".wh.", StringComparison.Ordinal) || name.Length <= 4)
            {
                continue;
            }

            var targetName = name[4..];
            if (targetName is "." or "..")
            {
                continue;
            }

            var target = parent.Length == 0 ? targetName : $"{parent}/{targetName}";
            RemoveSubtree(manifest, target);
            DeleteHostSubtree(treeRoot, target);
            if (!stripOverlayMetadata)
            {
                manifest[target] = new FileSystemSourceEntry
                {
                    Path = target,
                    Kind = FileSystemSourceEntryKind.CharacterDevice,
                    Mode = 0x21A4,
                    MtimeSeconds = 0,
                    Rdev = 0,
                };
            }
        }

        var sourceRootMtime = Directory.GetLastWriteTimeUtc(sourceRoot);
        var handled = new HashSet<string>(StringComparer.Ordinal);
        foreach (var entry in sourceEntries)
        {
            token.ThrowIfCancellationRequested();
            if (aufsWhiteouts && IsWhiteoutMarker(entry.RelativePath))
            {
                continue;
            }

            var relative = entry.RelativePath;
            if (entry.IsDirectory)
            {
                handled.Add(relative);
                RemoveDescendantsIfReplacedByDirectory(manifest, relative);
                var hostPath = HostPath(treeRoot, relative);
                if (manifest.TryGetValue(relative, out var previous) && previous.Kind != FileSystemSourceEntryKind.Directory)
                {
                    DeleteHostSubtree(treeRoot, relative);
                }

                if (File.Exists(hostPath))
                {
                    File.Delete(hostPath);
                }

                Directory.CreateDirectory(hostPath);
                CopyHostTimestamps(entry.FullPath, hostPath, directory: true);
                if (opaqueDirectories.Contains(relative))
                {
                    var xattrs = new Dictionary<string, byte[]>(StringComparer.Ordinal)
                    {
                        [ErofsPlannerTreeFilters.OverlayOpaqueAttribute] = "y"u8.ToArray(),
                    };
                    manifest[relative] = new FileSystemSourceEntry
                    {
                        Path = relative,
                        Kind = FileSystemSourceEntryKind.Directory,
                        Mode = DirectoryMode(entry.FullPath),
                        MtimeSeconds = ToUnixSeconds(entry.FullPath),
                        Xattrs = stripOverlayMetadata ? null : xattrs,
                    };
                }
                else
                {
                    manifest.Remove(relative);
                }

                continue;
            }

            if (handled.Contains(relative))
            {
                continue;
            }

            EnsureParents(treeRoot, manifest, relative, sourceRootMtime);
            if (entry.IsSymlink)
            {
                RemoveSubtree(manifest, relative);
                DeleteHostSubtree(treeRoot, relative);
                var target = ReadSymlinkTarget(entry.FullPath);
                manifest[relative] = new FileSystemSourceEntry
                {
                    Path = relative,
                    Kind = FileSystemSourceEntryKind.Symlink,
                    Mode = (ushort)(0xA000 | SymbolicMode(entry.FullPath)),
                    MtimeSeconds = ToUnixSeconds(entry.FullPath),
                    SymlinkTarget = target,
                };
                continue;
            }

            RemoveSubtree(manifest, relative);
            DeleteHostSubtree(treeRoot, relative);
            var destination = HostPath(treeRoot, relative);
            Directory.CreateDirectory(Path.GetDirectoryName(destination)!);
            File.Copy(entry.FullPath, destination, overwrite: true);
            CopyHostTimestamps(entry.FullPath, destination, directory: false);
        }

        foreach (var opaque in opaqueDirectories)
        {
            if (opaque.Length == 0 || string.IsNullOrEmpty(opaque))
            {
                continue;
            }

            if (!handled.Contains(opaque) && !manifest.ContainsKey(opaque))
            {
                var hostPath = HostPath(treeRoot, opaque);
                Directory.CreateDirectory(hostPath);
                manifest[opaque] = new FileSystemSourceEntry
                {
                    Path = opaque,
                    Kind = FileSystemSourceEntryKind.Directory,
                    Mode = DirectoryMode(hostPath),
                    MtimeSeconds = ToUnixSeconds(hostPath),
                    Xattrs = stripOverlayMetadata
                        ? null
                        : new Dictionary<string, byte[]>(StringComparer.Ordinal)
                        {
                            [ErofsPlannerTreeFilters.OverlayOpaqueAttribute] = "y"u8.ToArray(),
                        },
                };
            }
        }
    }

    private static bool IsWhiteoutMarker(string relativePath)
    {
        var separator = relativePath.LastIndexOf('/');
        var name = separator < 0 ? relativePath : relativePath[(separator + 1)..];
        return name.StartsWith(".wh.", StringComparison.Ordinal);
    }

    private static void CollectOverlay(string directory, string prefix, List<OverlayEntry> entries,
        CancellationToken token)
    {
        token.ThrowIfCancellationRequested();
        foreach (var path in Directory.EnumerateFileSystemEntries(directory))
        {
            token.ThrowIfCancellationRequested();
            var name = Path.GetFileName(path);
            var relative = prefix.Length == 0 ? name : $"{prefix}/{name}";
            var attributes = File.GetAttributes(path);
            var isLink = (attributes & FileAttributes.ReparsePoint) != 0;
            var isDirectory = !isLink && (attributes & FileAttributes.Directory) != 0;
            if (!isLink && !isDirectory && (attributes & FileAttributes.Device) != 0)
            {
                throw new FileSystemUnsupportedFeatureException(
                    $"The incremental overlay entry '{relative}' is a device or special file that cannot be staged.");
            }

            entries.Add(new OverlayEntry(relative, path, isDirectory, isLink));
            if (isDirectory)
            {
                CollectOverlay(path, relative, entries, token);
            }
        }
    }

    private static void EnsureParents(string treeRoot, Dictionary<string, FileSystemSourceEntry> manifest,
        string relativePath, DateTime sourceRootMtime)
    {
        var separator = relativePath.LastIndexOf('/');
        while (separator >= 0)
        {
            var parent = relativePath[..separator];
            if (!manifest.ContainsKey(parent) && !Directory.Exists(HostPath(treeRoot, parent)))
            {
                var host = HostPath(treeRoot, parent);
                Directory.CreateDirectory(host);
                Directory.SetLastWriteTimeUtc(host, sourceRootMtime);
            }

            separator = relativePath.LastIndexOf('/', separator - 1);
        }
    }

    private static void RemoveDescendantsIfReplacedByDirectory(Dictionary<string, FileSystemSourceEntry> manifest,
        string path)
    {
        if (manifest.TryGetValue(path, out var existing) && existing.Kind != FileSystemSourceEntryKind.Directory)
        {
            RemoveDescendants(manifest, path);
        }
    }

    private static void RemoveSubtree(Dictionary<string, FileSystemSourceEntry> manifest, string path)
    {
        RemoveDescendants(manifest, path);
        manifest.Remove(path);
    }

    private static void RemoveDescendants(Dictionary<string, FileSystemSourceEntry> manifest, string path)
    {
        var prefix = path.Length == 0 ? string.Empty : path + "/";
        var removed = manifest.Keys.Where(key => key.Length > 0
            && (prefix.Length == 0 || key.StartsWith(prefix, StringComparison.Ordinal))).ToList();
        foreach (var key in removed)
        {
            manifest.Remove(key);
        }
    }

    private static void DeleteHostSubtree(string treeRoot, string path)
    {
        var host = HostPath(treeRoot, path);
        try
        {
            if (Directory.Exists(host))
            {
                Directory.Delete(host, recursive: true);
            }
            else if (File.Exists(host))
            {
                File.Delete(host);
            }
        }
        catch (Exception exception) when (exception is IOException or UnauthorizedAccessException)
        {
            throw new FileSystemCorruptedException($"The incremental staging path '{path}' could not be replaced.", exception);
        }
    }

    private static void DeleteTreeDescendants(string treeRoot, string path)
    {
        var host = HostPath(treeRoot, path);
        if (!Directory.Exists(host))
        {
            return;
        }

        foreach (var child in Directory.EnumerateFileSystemEntries(host))
        {
            try
            {
                if (Directory.Exists(child))
                {
                    Directory.Delete(child, recursive: true);
                }
                else
                {
                    File.Delete(child);
                }
            }
            catch (Exception exception) when (exception is IOException or UnauthorizedAccessException)
            {
                throw new FileSystemCorruptedException(
                    $"The incremental staging descendants under '{path}' could not be removed.", exception);
            }
        }
    }

    private static string HostPath(string treeRoot, string relativePath)
        => Path.Combine(treeRoot, relativePath.Replace('/', Path.DirectorySeparatorChar));

    private static long ToUnixSeconds(string path)
    {
        var time = File.GetLastWriteTimeUtc(path);
        return time > DateTime.UnixEpoch ? new DateTimeOffset(time).ToUnixTimeSeconds() : 0;
    }

    private static long ToUnixSeconds(DateTime time)
        => time > DateTime.UnixEpoch ? new DateTimeOffset(time).ToUnixTimeSeconds() : 0;

    private static ushort DirectoryMode(string path)
    {
        if (!OperatingSystem.IsWindows())
        {
            try
            {
                return (ushort)(0x4000 | ((int)File.GetUnixFileMode(path) & 0xFFF));
            }
            catch (Exception exception) when (exception is IOException or UnauthorizedAccessException or PlatformNotSupportedException)
            {
            }
        }

        return 0x41ED;
    }

    private static ushort SymbolicMode(string path)
    {
        if (!OperatingSystem.IsWindows())
        {
            try
            {
                return (ushort)((int)File.GetUnixFileMode(path) & 0xFFF);
            }
            catch (Exception exception) when (exception is IOException or UnauthorizedAccessException or PlatformNotSupportedException)
            {
            }
        }

        return 0x1FF;
    }

    private static void CopyHostTimestamps(string source, string destination, bool directory)
    {
        try
        {
            var time = File.GetLastWriteTimeUtc(source);
            if (directory)
            {
                Directory.SetLastWriteTimeUtc(destination, time);
            }
            else
            {
                File.SetLastWriteTimeUtc(destination, time);
            }

            if (!OperatingSystem.IsWindows())
            {
                var mode = File.GetUnixFileMode(source);
                if (directory)
                {
                    Directory.CreateDirectory(destination);
                }

                File.SetUnixFileMode(destination, mode);
            }
        }
        catch (Exception exception) when (exception is IOException or UnauthorizedAccessException or PlatformNotSupportedException)
        {
        }
    }

    private static string ReadSymlinkTarget(string path)
    {
        try
        {
            return new FileInfo(path).LinkTarget ?? string.Empty;
        }
        catch (Exception exception) when (exception is IOException or UnauthorizedAccessException)
        {
            throw new FileSystemUnsupportedFeatureException(
                $"The incremental overlay symbolic link '{path}' target could not be read.", exception);
        }
    }

    private static FileSystemSourceEntry DefaultDirectory(string path) => new()
    {
        Path = path,
        Kind = FileSystemSourceEntryKind.Directory,
        Mode = 0x41ED,
        MtimeSeconds = 0,
    };

    private readonly record struct OverlayEntry(string RelativePath, string FullPath, bool IsDirectory, bool IsSymlink);
}