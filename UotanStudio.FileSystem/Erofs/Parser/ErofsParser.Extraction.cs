using System.Runtime.InteropServices;
using UotanStudio.FileSystem.Erofs.Models;

namespace UotanStudio.FileSystem.Erofs.Parser;

/// <summary>
/// Extraction helpers that map image metadata onto host capabilities: hard-link publication, device/FIFO/socket
/// nodes, path validation and the metadata pass applied after content is written.
/// <para>把镜像元数据映射到宿主能力的解包辅助：硬链接发布、设备/FIFO/套接字节点、路径校验，以及内容写出后施加的
/// 元数据阶段。</para>
/// </summary>
public sealed partial class ErofsParser
{
    private static StringComparison HostPathComparison
        => OperatingSystem.IsWindows() ? StringComparison.OrdinalIgnoreCase : StringComparison.Ordinal;

    private static void EnsureSafeHostPath(string outputDirectory, string path)
    {
        var root = Path.GetFullPath(outputDirectory);
        var full = Path.GetFullPath(path);
        if (string.Equals(full, root, HostPathComparison))
        {
            return;
        }

        _ = Core.FileExtraction.ResolvePath(root, Path.GetRelativePath(root, full));
    }

    private static void EnsureSafeHostParentPath(string outputDirectory, string path)
    {
        var parent = Path.GetDirectoryName(Path.GetFullPath(path));
        if (!string.IsNullOrEmpty(parent))
        {
            EnsureSafeHostPath(outputDirectory, parent);
        }
    }

    private static bool TryCreateHardLinkAlias(string outputDirectory, string target, string primaryTarget, bool overwrite)
    {
        try
        {
            EnsureSafeHostPath(outputDirectory, target);
            var existingLink = new FileInfo(target).LinkTarget is not null;
            if (existingLink || File.Exists(target))
            {
                if (!overwrite)
                {
                    return false;
                }

                File.Delete(target);
            }
            else if (Directory.Exists(target))
            {
                return false;
            }

            File.CreateHardLink(target, primaryTarget);
            return true;
        }
        catch (Exception ex) when (ex is IOException or UnauthorizedAccessException or NotSupportedException
            or InvalidDataException or ArgumentException)
        {
            return false;
        }
    }

    private static bool MaterializeSpecialFile(string target, ErofsFileEntry entry, bool overwrite)
    {
        if (!overwrite && File.Exists(target))
        {
            return false;
        }

        if (overwrite)
        {
            var existingLink = new FileInfo(target).LinkTarget is not null;
            if (existingLink || File.Exists(target))
            {
                File.Delete(target);
            }
            else if (Directory.Exists(target))
            {
                throw new IOException($"Cannot replace directory '{target}' with a special file entry.");
            }
        }

        if (ErofsHostExtraction.TryCreateSpecialNode(target, entry.Mode, entry.DeviceId))
        {
            return true;
        }

        Core.FileExtraction.WriteAtomic(target, _ => { }, overwrite);
        return false;
    }

    private void RestoreHostMetadata(IReadOnlyList<ErofsFileEntry> entries, IReadOnlyList<string> targets,
        IReadOnlyList<bool> written, IReadOnlyList<bool> hostSpecial, IReadOnlySet<string> preservedDirectories,
        Extraction.PortableExtractionPaths hostPaths, string outputDirectory, CancellationToken cancellationToken)
    {
        var unix = !OperatingSystem.IsWindows();
        for (var index = 0; index < entries.Count; index++)
        {
            cancellationToken.ThrowIfCancellationRequested();
            var entry = entries[index];
            if (!written[index] || entry.IsSpecialFile && !hostSpecial[index])
            {
                continue;
            }

            var path = targets[index];
            if (entry.IsSymlink)
            {
                if (unix)
                {
                    ErofsHostExtraction.TrySetOwner(path, entry.Uid, entry.Gid);
                    ErofsHostExtraction.ApplyXattrs(path, entry.Xattrs);
                }

                if (TryGetModificationTime(entry, out var linkTime))
                {
                    ErofsHostExtraction.TrySetSymlinkTime(path, linkTime);
                }

                continue;
            }

            if (new FileInfo(path).LinkTarget is not null)
            {
                continue;
            }

            if (unix)
            {
                ErofsHostExtraction.TrySetOwner(path, entry.Uid, entry.Gid);
                ErofsHostExtraction.ApplyXattrs(path, entry.Xattrs);
                ErofsHostExtraction.TrySetMode(path, entry.Mode);
            }

            if (entry.IsSpecialFile)
            {
                if (TryGetModificationTime(entry, out var specialTime))
                {
                    ErofsHostExtraction.TrySetLastWriteTime(path, specialTime, isDirectory: false);
                }

                continue;
            }

            if (TryGetModificationTime(entry, out var time))
            {
                File.SetLastWriteTimeUtc(path, time);
            }
        }

        var directories = new List<(string Path, ErofsFileEntry Entry)>();
        foreach (var entry in _directoryEntries)
        {
            var path = entry.Path == "."
                ? Path.GetFullPath(outputDirectory)
                : hostPaths.Resolve(entry.Path);
            if (!preservedDirectories.Contains(path))
            {
                directories.Add((path, entry));
            }
        }

        foreach (var (path, entry) in directories.OrderByDescending(item => item.Path.Length))
        {
            cancellationToken.ThrowIfCancellationRequested();
            if (unix)
            {
                ErofsHostExtraction.TrySetOwner(path, entry.Uid, entry.Gid);
                ErofsHostExtraction.ApplyXattrs(path, entry.Xattrs);
            }

            if (TryGetModificationTime(entry, out var time))
            {
                Directory.SetLastWriteTimeUtc(path, time);
            }

            if (unix)
            {
                ErofsHostExtraction.TrySetMode(path, entry.Mode);
            }
        }
    }
}

/// <summary>
/// Host operations used while restoring extracted metadata. Linux and macOS expose these calls through the C runtime;
/// every call is best effort, so an unsupported filesystem or insufficient privilege leaves the extracted entry in
/// place without failing the extraction.
/// <para>还原解出元数据时使用的宿主操作。Linux 与 macOS 通过 C 运行时提供这些调用；每次调用都是尽力而为，因此文件系统
/// 不支持或权限不足时只是保留已解出的条目，不使解包失败。</para>
/// </summary>
internal static unsafe partial class ErofsHostExtraction
{
    private const uint ModeTypeMask = 0xF000;

    private const uint ModeFifo = 0x1000;

    private const uint ModeCharacterDevice = 0x2000;

    private const uint ModeBlockDevice = 0x6000;

    private const uint ModeSocket = 0xC000;

    private const uint ModePermissionsMask = 0x0FFF;

    private const int AtFdcwdLinux = -100;

    private const int AtFdcwdMac = -2;

    private const int AtSymlinkNofollowLinux = 0x100;

    private const int AtSymlinkNofollowMac = 0x20;

    private const long UtimeOmit = (1L << 30) - 2;

    private const int XattrNoFollowMac = 0x0001;

    [StructLayout(LayoutKind.Sequential)]
    private struct Timespec
    {
        internal long Seconds;
        internal long Nanoseconds;
    }

    [StructLayout(LayoutKind.Sequential)]
    private struct TimespecPair
    {
        internal Timespec Access;
        internal Timespec Modify;
    }

    internal static bool TryCreateSpecialNode(string path, ushort mode, uint device)
    {
        if (OperatingSystem.IsWindows())
        {
            return false;
        }

        var type = (uint)(mode & ModeTypeMask);
        if (type is not (ModeFifo or ModeCharacterDevice or ModeBlockDevice or ModeSocket))
        {
            return false;
        }

        var nodeMode = type | (uint)(mode & ModePermissionsMask);
        var nodeDevice = type is ModeFifo or ModeSocket ? 0UL : device;
        try
        {
            return Mknod(path, nodeMode, nodeDevice) == 0;
        }
        catch (Exception ex) when (ex is DllNotFoundException or EntryPointNotFoundException)
        {
            return false;
        }
    }

    internal static void TrySetOwner(string path, uint uid, uint gid)
    {
        if (OperatingSystem.IsWindows())
        {
            return;
        }

        try
        {
            _ = LChown(path, uid, gid);
        }
        catch (Exception ex) when (ex is DllNotFoundException or EntryPointNotFoundException)
        {
        }
    }

    internal static void TrySetMode(string path, ushort mode)
    {
        if (OperatingSystem.IsWindows())
        {
            return;
        }

        try
        {
            File.SetUnixFileMode(path, (UnixFileMode)(mode & ModePermissionsMask));
        }
        catch (Exception ex) when (ex is UnauthorizedAccessException or IOException or NotSupportedException
            or ArgumentException)
        {
        }
    }

    internal static void ApplyXattrs(string path, IReadOnlyList<ErofsXattrEntry>? xattrs)
    {
        if (OperatingSystem.IsWindows() || xattrs is not { Count: > 0 })
        {
            return;
        }

        foreach (var attribute in xattrs)
        {
            if (string.IsNullOrEmpty(attribute.Name) || attribute.Name.Contains('\0'))
            {
                continue;
            }

            try
            {
                fixed (byte* value = attribute.Value)
                {
                    if (OperatingSystem.IsLinux())
                    {
                        _ = LSetXAttr(path, attribute.Name, value, (nuint)attribute.Value.Length, 0);
                    }
                    else if (OperatingSystem.IsMacOS())
                    {
                        _ = SetXAttrMac(path, attribute.Name, value, (nuint)attribute.Value.Length, 0, XattrNoFollowMac);
                    }
                    else
                    {
                        return;
                    }
                }
            }
            catch (Exception ex) when (ex is DllNotFoundException or EntryPointNotFoundException)
            {
                return;
            }
        }
    }

    internal static void TrySetLastWriteTime(string path, DateTime time, bool isDirectory)
    {
        try
        {
            if (isDirectory)
            {
                Directory.SetLastWriteTimeUtc(path, time);
            }
            else
            {
                File.SetLastWriteTimeUtc(path, time);
            }
        }
        catch (Exception ex) when (ex is UnauthorizedAccessException or IOException or NotSupportedException)
        {
        }
    }

    internal static void TrySetSymlinkTime(string path, DateTime time)
    {
        if (!OperatingSystem.IsLinux() && !OperatingSystem.IsMacOS())
        {
            return;
        }

        var ticks = time.Ticks - DateTime.UnixEpoch.Ticks;
        if (ticks < 0)
        {
            return;
        }

        var pair = new TimespecPair
        {
            Access = new Timespec { Seconds = 0, Nanoseconds = UtimeOmit },
            Modify = new Timespec
            {
                Seconds = ticks / TimeSpan.TicksPerSecond,
                Nanoseconds = ticks % TimeSpan.TicksPerSecond * 100,
            },
        };
        try
        {
            _ = UtimensAt(OperatingSystem.IsLinux() ? AtFdcwdLinux : AtFdcwdMac, path, ref pair,
                OperatingSystem.IsLinux() ? AtSymlinkNofollowLinux : AtSymlinkNofollowMac);
        }
        catch (Exception ex) when (ex is DllNotFoundException or EntryPointNotFoundException)
        {
        }
    }

    [LibraryImport("libc", EntryPoint = "mknod", SetLastError = true, StringMarshalling = StringMarshalling.Utf8)]
    private static partial int Mknod(string path, uint mode, ulong device);

    [LibraryImport("libc", EntryPoint = "lchown", SetLastError = true, StringMarshalling = StringMarshalling.Utf8)]
    private static partial int LChown(string path, uint owner, uint group);

    [LibraryImport("libc", EntryPoint = "lsetxattr", SetLastError = true, StringMarshalling = StringMarshalling.Utf8)]
    private static partial int LSetXAttr(string path, string name, byte* value, nuint size, int flags);

    [LibraryImport("libc", EntryPoint = "setxattr", SetLastError = true, StringMarshalling = StringMarshalling.Utf8)]
    private static partial int SetXAttrMac(string path, string name, byte* value, nuint size, uint position, int options);

    [LibraryImport("libc", EntryPoint = "utimensat", SetLastError = true, StringMarshalling = StringMarshalling.Utf8)]
    private static partial int UtimensAt(int directoryFd, string path, ref TimespecPair times, int flags);
}