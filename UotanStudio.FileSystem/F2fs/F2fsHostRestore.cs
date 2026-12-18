using System.Runtime.InteropServices;

namespace UotanStudio.FileSystem.F2fs;

internal static partial class F2fsHostRestore
{
    internal static bool PathExists(string path)
    {
        if (File.Exists(path) || Directory.Exists(path))
        {
            return true;
        }

        try
        {
            return (File.GetAttributes(path) & FileAttributes.ReparsePoint) != 0;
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

    internal static bool HasReparsePointAncestor(string root, string path)
    {
        var comparison = OperatingSystem.IsWindows() ? StringComparison.OrdinalIgnoreCase : StringComparison.Ordinal;
        var fullRoot = Path.TrimEndingDirectorySeparator(Path.GetFullPath(root));
        var current = Path.GetDirectoryName(Path.GetFullPath(path));
        while (current is not null
            && !current.Equals(fullRoot, comparison)
            && current.StartsWith(fullRoot + Path.DirectorySeparatorChar, comparison))
        {
            try
            {
                if ((File.GetAttributes(current) & FileAttributes.ReparsePoint) != 0)
                {
                    return true;
                }
            }
            catch (IOException)
            {
                return false;
            }
            catch (UnauthorizedAccessException)
            {
                return false;
            }

            current = Path.GetDirectoryName(current);
        }

        return false;
    }

    internal static bool IsReparsePoint(string path)
    {
        try
        {
            return (File.GetAttributes(path) & FileAttributes.ReparsePoint) != 0;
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

    internal static bool TryCreateSymbolicLink(string path, string target, bool overwrite)
    {
        if (Path.IsPathRooted(target) || target.Length == 0)
        {
            return false;
        }

        try
        {
            if (overwrite && !TryRemoveExisting(path))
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
        catch (UnauthorizedAccessException)
        {
            return false;
        }
        catch (IOException)
        {
            return false;
        }
        catch (ArgumentException)
        {
            return false;
        }
        catch (NotSupportedException)
        {
            return false;
        }
    }

    internal static bool TryCreateHardLink(string existingPath, string path, string outputRoot, bool overwrite)
    {
        if (HasReparsePointAncestor(outputRoot, path))
        {
            return false;
        }

        try
        {
            if (overwrite && !TryRemoveExisting(path))
            {
                return false;
            }

            if (OperatingSystem.IsWindows())
            {
                return CreateHardLinkW(path, existingPath, 0);
            }

            return Link(existingPath, path) == 0;
        }
        catch (DllNotFoundException)
        {
            return false;
        }
        catch (EntryPointNotFoundException)
        {
            return false;
        }
        catch (UnauthorizedAccessException)
        {
            return false;
        }
        catch (IOException)
        {
            return false;
        }
        catch (ArgumentException)
        {
            return false;
        }
        catch (NotSupportedException)
        {
            return false;
        }
    }

    internal static bool TryCreateSpecialFile(string path, ushort mode, uint deviceId, bool overwrite)
    {
        if (OperatingSystem.IsWindows())
        {
            return false;
        }

        var typeBits = (uint)(mode & 0xF000);
        if (typeBits is not (0x1000 or 0x2000 or 0x6000 or 0xC000))
        {
            return false;
        }

        try
        {
            if (overwrite && !TryRemoveExisting(path))
            {
                return false;
            }

            if (typeBits == 0x1000)
            {
                return MkFifo(path, (uint)(mode & 0x0FFF)) == 0;
            }

            if (!OperatingSystem.IsLinux())
            {
                return false;
            }

            var nodeMode = typeBits | (uint)(mode & 0x0FFF);
            var device = typeBits is 0x2000 or 0x6000 ? MakeDeviceNumber(deviceId) : 0UL;
            return Mknod(path, nodeMode, device) == 0;
        }
        catch (DllNotFoundException)
        {
            return false;
        }
        catch (EntryPointNotFoundException)
        {
            return false;
        }
        catch (UnauthorizedAccessException)
        {
            return false;
        }
        catch (IOException)
        {
            return false;
        }
        catch (ArgumentException)
        {
            return false;
        }
    }

    internal static ulong MakeDeviceNumber(uint deviceId)
    {
        var major = (deviceId >> 8) & 0xFFFu;
        var minor = (deviceId & 0xFFu) | ((deviceId >> 12) & 0xFFF00u);
        return ((ulong)(major & 0xFFFu) << 8)
            | (minor & 0xFFu)
            | ((ulong)(minor & ~0xFFu) << 12)
            | ((ulong)(major & ~0xFFFu) << 32);
    }

    internal static void ApplyMode(string path, ushort mode)
    {
        if (OperatingSystem.IsWindows())
        {
            return;
        }

        try
        {
            File.SetUnixFileMode(path, (UnixFileMode)(mode & 0x0FFF));
        }
        catch (IOException)
        {
        }
        catch (UnauthorizedAccessException)
        {
        }
        catch (PlatformNotSupportedException)
        {
        }
        catch (ArgumentException)
        {
        }
    }

    internal static void ApplyModificationTime(string path, DateTime time, bool isDirectory)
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
        catch (IOException)
        {
        }
        catch (UnauthorizedAccessException)
        {
        }
        catch (ArgumentOutOfRangeException)
        {
        }
    }

    internal static void ApplyAccessTime(string path, DateTime time, bool isDirectory)
    {
        try
        {
            if (isDirectory)
            {
                Directory.SetLastAccessTimeUtc(path, time);
            }
            else
            {
                File.SetLastAccessTimeUtc(path, time);
            }
        }
        catch (IOException)
        {
        }
        catch (UnauthorizedAccessException)
        {
        }
        catch (ArgumentOutOfRangeException)
        {
        }
    }

    internal static void ApplyOwnership(string path, uint uid, uint gid)
    {
        if (OperatingSystem.IsWindows())
        {
            return;
        }

        try
        {
            _ = LChown(path, uid, gid);
        }
        catch (DllNotFoundException)
        {
        }
        catch (EntryPointNotFoundException)
        {
        }
        catch (NotSupportedException)
        {
        }
    }

    internal static unsafe void ApplyXattrs(string path, IReadOnlyDictionary<string, byte[]>? xattrs)
    {
        if (!OperatingSystem.IsLinux() || xattrs is not { Count: > 0 })
        {
            return;
        }

        foreach (var pair in xattrs)
        {
            try
            {
                fixed (byte* value = pair.Value)
                {
                    byte dummy = 0;
                    var pointer = pair.Value.Length == 0 ? &dummy : value;
                    _ = LSetXattr(path, pair.Key, pointer, (nuint)pair.Value.Length, 0);
                }
            }
            catch (DllNotFoundException)
            {
            }
            catch (EntryPointNotFoundException)
            {
            }
            catch (NotSupportedException)
            {
            }
        }
    }

    internal static bool TryRemoveExisting(string path)
    {
        if (!PathExists(path))
        {
            return true;
        }

        try
        {
            var fileLink = new FileInfo(path).LinkTarget is not null;
            var directoryLink = new DirectoryInfo(path).LinkTarget is not null;
            if (fileLink || directoryLink)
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

            File.Delete(path);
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

    [LibraryImport("kernel32.dll", EntryPoint = "CreateHardLinkW", SetLastError = true, StringMarshalling = StringMarshalling.Utf16)]
    [return: MarshalAs(UnmanagedType.Bool)]
    private static partial bool CreateHardLinkW(string newFileName, string existingFileName, nint securityAttributes);

    [LibraryImport("libc", EntryPoint = "link", SetLastError = true, StringMarshalling = StringMarshalling.Utf8)]
    private static partial int Link(string existingPath, string newPath);

    [LibraryImport("libc", EntryPoint = "mknod", SetLastError = true, StringMarshalling = StringMarshalling.Utf8)]
    private static partial int Mknod(string path, uint mode, ulong device);

    [LibraryImport("libc", EntryPoint = "mkfifo", SetLastError = true, StringMarshalling = StringMarshalling.Utf8)]
    private static partial int MkFifo(string path, uint mode);

    [LibraryImport("libc", EntryPoint = "lchown", SetLastError = true, StringMarshalling = StringMarshalling.Utf8)]
    private static partial int LChown(string path, uint owner, uint group);

    [LibraryImport("libc", EntryPoint = "lsetxattr", SetLastError = true, StringMarshalling = StringMarshalling.Utf8)]
    private static unsafe partial int LSetXattr(string path, string name, byte* value, nuint size, int flags);
}