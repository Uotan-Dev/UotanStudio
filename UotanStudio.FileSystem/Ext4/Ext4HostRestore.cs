using System.Runtime.InteropServices;
using UotanStudio.FileSystem.Metadata;

namespace UotanStudio.FileSystem.Ext4;

/// <summary>
/// Creates host links and special nodes and applies POSIX attributes within the running host's capabilities.
/// <para>在运行宿主的能力范围内创建宿主链接、特殊节点并应用 POSIX 属性。</para>
/// </summary>
internal static partial class Ext4HostRestore
{
    internal const int TypeMask = 0xF000;

    internal const int TypeFifo = 0x1000;

    internal const int TypeCharacterDevice = 0x2000;

    internal const int TypeBlockDevice = 0x6000;

    internal const int TypeSocket = 0xC000;

    internal static bool IsSpecialNode(ushort mode)
        => (mode & TypeMask) is TypeFifo or TypeCharacterDevice or TypeBlockDevice or TypeSocket;

    internal static bool IsDeviceNode(ushort mode)
        => (mode & TypeMask) is TypeCharacterDevice or TypeBlockDevice;

    internal static bool EntryExists(string path)
    {
        try
        {
            return File.Exists(path) || Directory.Exists(path) || new FileInfo(path).LinkTarget is not null;
        }
        catch (Exception ex) when (ex is IOException or UnauthorizedAccessException or NotSupportedException)
        {
            return false;
        }
    }

    internal static bool TryCreateHardLink(string linkPath, string existingPath)
    {
        try
        {
            if (OperatingSystem.IsWindows())
            {
                return CreateHardLinkW(linkPath, existingPath, 0);
            }

            if (OperatingSystem.IsLinux() || OperatingSystem.IsMacOS() || OperatingSystem.IsFreeBSD())
            {
                return Link(existingPath, linkPath) == 0;
            }
        }
        catch (Exception ex) when (ex is IOException or UnauthorizedAccessException or NotSupportedException
            or DllNotFoundException or EntryPointNotFoundException)
        {
            return false;
        }

        return false;
    }

    internal static bool TryCreateSymbolicLink(string path, string target, bool overwrite)
    {
        if (Path.IsPathRooted(target))
        {
            return false;
        }

        try
        {
            if (overwrite)
            {
                if (!TryRemoveExisting(path))
                {
                    return false;
                }
            }
            else if (EntryExists(path))
            {
                return false;
            }

            var parent = Path.GetDirectoryName(path);
            var resolved = string.IsNullOrEmpty(parent)
                ? target
                : Path.GetFullPath(Path.Combine(parent, target));
            if (Directory.Exists(resolved))
            {
                Directory.CreateSymbolicLink(path, target);
            }
            else
            {
                File.CreateSymbolicLink(path, target);
            }

            return true;
        }
        catch (Exception ex) when (ex is IOException or UnauthorizedAccessException or ArgumentException
            or NotSupportedException)
        {
            return false;
        }
    }

    internal static bool TryRemoveExisting(string path)
    {
        try
        {
            var info = new FileInfo(path);
            if (info.LinkTarget is not null)
            {
                if (Directory.Exists(path))
                {
                    Directory.Delete(path, recursive: false);
                }
                else
                {
                    File.Delete(path);
                }

                return true;
            }

            if (Directory.Exists(path))
            {
                return false;
            }

            if (File.Exists(path))
            {
                File.Delete(path);
            }

            return true;
        }
        catch (Exception ex) when (ex is IOException or UnauthorizedAccessException or NotSupportedException)
        {
            return false;
        }
    }

    internal static void RemoveExistingSymbolicLink(string path)
    {
        try
        {
            if (new FileInfo(path).LinkTarget is not null)
            {
                TryRemoveExisting(path);
            }
        }
        catch (Exception ex) when (ex is IOException or UnauthorizedAccessException or NotSupportedException)
        {
        }
    }

    internal static bool TryCreateSpecialFile(string path, ushort mode, uint deviceId, bool overwrite)
    {
        if (OperatingSystem.IsWindows())
        {
            return false;
        }

        if (EntryExists(path))
        {
            if (!overwrite || !TryRemoveExisting(path))
            {
                return false;
            }
        }

        try
        {
            var type = mode & TypeMask;
            if (type == TypeFifo)
            {
                return MkFifo(path, (uint)(mode & 0x0FFF)) == 0;
            }

            if (!OperatingSystem.IsLinux())
            {
                return false;
            }

            if (type is TypeCharacterDevice or TypeBlockDevice)
            {
                return MkNod(path, mode, deviceId) == 0;
            }

            if (type == TypeSocket)
            {
                return MkNod(path, (uint)(TypeSocket | (mode & 0x0FFF)), 0) == 0;
            }
        }
        catch (Exception ex) when (ex is IOException or UnauthorizedAccessException or NotSupportedException
            or DllNotFoundException or EntryPointNotFoundException)
        {
            return false;
        }

        return false;
    }

    internal static bool ApplyMetadata(string path, ushort mode, uint uid, uint gid,
        IReadOnlyDictionary<string, byte[]>? xattrs, FileSystemInodeMetadata? metadata,
        bool isDirectory, bool isSymlink)
    {
        var success = true;
        var unix = !OperatingSystem.IsWindows();
        if (unix && !isSymlink)
        {
            try
            {
                File.SetUnixFileMode(path, (UnixFileMode)(mode & 0x0FFF));
            }
            catch (Exception ex) when (ex is IOException or UnauthorizedAccessException or NotSupportedException
                or ArgumentException)
            {
                success = false;
            }

            try
            {
                if (LChown(path, uid, gid) != 0)
                {
                    success = false;
                }
            }
            catch (Exception ex) when (ex is DllNotFoundException or EntryPointNotFoundException
                or NotSupportedException)
            {
                success = false;
            }
        }
        else if (unix)
        {
            try
            {
                if (LChown(path, uid, gid) != 0)
                {
                    success = false;
                }
            }
            catch (Exception ex) when (ex is DllNotFoundException or EntryPointNotFoundException
                or NotSupportedException)
            {
                success = false;
            }
        }

        if (OperatingSystem.IsLinux() && xattrs is { Count: > 0 })
        {
            foreach (var pair in xattrs)
            {
                if (!TrySetXattr(path, pair.Key, pair.Value))
                {
                    success = false;
                }
            }
        }

        if (!isSymlink && metadata is not null)
        {
            if (TryConvertTimestamp(metadata.ModificationTime, out var mtime))
            {
                try
                {
                    if (isDirectory)
                    {
                        Directory.SetLastWriteTimeUtc(path, mtime);
                    }
                    else
                    {
                        File.SetLastWriteTimeUtc(path, mtime);
                    }
                }
                catch (Exception ex) when (ex is IOException or UnauthorizedAccessException or ArgumentException
                    or NotSupportedException)
                {
                    success = false;
                }
            }

            if (TryConvertTimestamp(metadata.AccessTime, out var atime))
            {
                try
                {
                    if (isDirectory)
                    {
                        Directory.SetLastAccessTimeUtc(path, atime);
                    }
                    else
                    {
                        File.SetLastAccessTimeUtc(path, atime);
                    }
                }
                catch (Exception ex) when (ex is IOException or UnauthorizedAccessException or ArgumentException
                    or NotSupportedException)
                {
                    success = false;
                }
            }
        }

        return success;
    }

    internal static bool TryConvertTimestamp(FileSystemTimestamp? timestamp, out DateTime utc)
    {
        utc = default;
        if (timestamp is null || timestamp.Nanoseconds >= 1_000_000_000)
        {
            return false;
        }

        const long minimumSeconds = -62_135_596_800;
        const long maximumSeconds = 253_402_300_799;
        if (timestamp.Seconds < minimumSeconds || timestamp.Seconds > maximumSeconds)
        {
            return false;
        }

        try
        {
            utc = DateTime.UnixEpoch
                .AddSeconds(timestamp.Seconds)
                .AddTicks(timestamp.Nanoseconds / 100);
            return true;
        }
        catch (ArgumentOutOfRangeException)
        {
            return false;
        }
    }

    private static unsafe bool TrySetXattr(string path, string name, byte[] value)
    {
        try
        {
            fixed (byte* valuePointer = value)
            {
                byte dummy = 0;
                var pointer = value.Length == 0 ? &dummy : valuePointer;
                return LSetXattr(path, name, pointer, (nuint)value.Length, 0) == 0;
            }
        }
        catch (Exception ex) when (ex is IOException or UnauthorizedAccessException or NotSupportedException
            or DllNotFoundException or EntryPointNotFoundException)
        {
            return false;
        }
    }

    [LibraryImport("kernel32.dll", EntryPoint = "CreateHardLinkW", SetLastError = true,
        StringMarshalling = StringMarshalling.Utf16)]
    [return: MarshalAs(UnmanagedType.Bool)]
    private static partial bool CreateHardLinkW(string fileName, string existingFileName, nint securityAttributes);

    [LibraryImport("libc", EntryPoint = "link", SetLastError = true, StringMarshalling = StringMarshalling.Utf8)]
    private static partial int Link(string existingPath, string newPath);

    [LibraryImport("libc", EntryPoint = "mkfifo", SetLastError = true, StringMarshalling = StringMarshalling.Utf8)]
    private static partial int MkFifo(string path, uint mode);

    [LibraryImport("libc", EntryPoint = "mknod", SetLastError = true, StringMarshalling = StringMarshalling.Utf8)]
    private static partial int MkNod(string path, uint mode, ulong device);

    [LibraryImport("libc", EntryPoint = "lchown", SetLastError = true, StringMarshalling = StringMarshalling.Utf8)]
    private static partial int LChown(string path, uint owner, uint group);

    [LibraryImport("libc", EntryPoint = "lsetxattr", SetLastError = true, StringMarshalling = StringMarshalling.Utf8)]
    private static unsafe partial int LSetXattr(string path, string name, byte* value, nuint size, int flags);
}