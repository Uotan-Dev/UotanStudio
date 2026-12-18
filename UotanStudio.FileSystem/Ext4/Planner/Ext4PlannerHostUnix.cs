using System.Runtime.InteropServices;
using System.Text;

namespace UotanStudio.FileSystem.Ext4.Planner;

/// <summary>Host metadata and extended-attribute access for Unix-like hosts.
/// <para>类 Unix 宿主上的元数据与扩展属性访问。</para></summary>
internal static unsafe partial class Ext4PlannerHostUnix
{
    private const int AtFdCwd = -100;
    private const int AtSymlinkNofollow = 0x100;
    private const uint StatxBasicStats = 0x7FF;
    private const uint StatxBtime = 0x800;
    private const int XattrNoFollow = 0x0001;
    private const int MaxListBytes = 1 << 20;
    private const int MaxNameBytes = 4096;
    private const int MaxValueBytes = 1 << 16;
    private const int MaxLinkBytes = 16 * 1024;

    [StructLayout(LayoutKind.Sequential)]
    private struct StatxTimestamp
    {
        public long Seconds;
        public uint Nanoseconds;
        public int Reserved;
    }

    [StructLayout(LayoutKind.Sequential, Size = 256)]
    private struct Statx
    {
        public uint Mask;
        public uint BlockSize;
        public ulong Attributes;
        public uint Nlink;
        public uint Uid;
        public uint Gid;
        public ushort Mode;
        public ushort Spare0;
        public ulong Ino;
        public ulong Size;
        public ulong Blocks;
        public ulong AttributesMask;
        public StatxTimestamp Atime;
        public StatxTimestamp Btime;
        public StatxTimestamp Ctime;
        public StatxTimestamp Mtime;
        public uint RdevMajor;
        public uint RdevMinor;
        public uint DevMajor;
        public uint DevMinor;
        public fixed ulong Spare[14];
    }

    [LibraryImport("libc", EntryPoint = "statx", SetLastError = true, StringMarshalling = StringMarshalling.Utf8)]
    private static partial int StatxCall(int dirFd, string path, int flags, uint mask, out Statx stat);

    [LibraryImport("libc", EntryPoint = "readlink", SetLastError = true, StringMarshalling = StringMarshalling.Utf8)]
    private static partial nint ReadLinkCall(string path, byte* buffer, nuint size);

    [LibraryImport("libc", EntryPoint = "llistxattr", SetLastError = true, StringMarshalling = StringMarshalling.Utf8)]
    private static partial nint LListXattrLinux(string path, byte* list, nuint size);

    [LibraryImport("libc", EntryPoint = "lgetxattr", SetLastError = true, StringMarshalling = StringMarshalling.Utf8)]
    private static partial nint LGetXattrLinux(string path, string name, byte* value, nuint size);

    [LibraryImport("libc", EntryPoint = "listxattr", SetLastError = true, StringMarshalling = StringMarshalling.Utf8)]
    private static partial nint ListXattrMacOs(string path, byte* list, nuint size, int options);

    [LibraryImport("libc", EntryPoint = "getxattr", SetLastError = true, StringMarshalling = StringMarshalling.Utf8)]
    private static partial nint GetXattrMacOs(string path, string name, byte* value, nuint size, uint position, int options);

    internal static Ext4PlannerSourceEntry CreateEntry(string path)
    {
        if (OperatingSystem.IsLinux())
        {
            return CreateStatxEntry(path);
        }

        return CreateFallbackEntry(path);
    }

    private static string NameFromPath(string path)
        => Path.GetFileName(path.TrimEnd(Path.DirectorySeparatorChar, Path.AltDirectorySeparatorChar));

    private static Ext4PlannerSourceEntry CreateStatxEntry(string path)
    {
        if (StatxCall(AtFdCwd, path, AtSymlinkNofollow, StatxBasicStats | StatxBtime, out var stat) != 0)
        {
            var error = Marshal.GetLastPInvokeError();
            throw new IOException($"Unable to stat host entry '{path}' (errno {error}).");
        }

        var type = (uint)(stat.Mode & 0xF000);
        string? linkTarget = null;
        if (type == 0xA000)
        {
            linkTarget = ReadLinkTarget(path);
        }

        return new Ext4PlannerSourceEntry
        {
            FullPath = path,
            Name = NameFromPath(path),
            Mode = stat.Mode,
            Uid = stat.Uid,
            Gid = stat.Gid,
            Dev = ((ulong)stat.DevMajor << 32) | stat.DevMinor,
            Ino = stat.Ino,
            Nlink = stat.Nlink == 0 ? 1u : stat.Nlink,
            RdevMajor = stat.RdevMajor,
            RdevMinor = stat.RdevMinor,
            Size = type == 0x8000 ? checked((long)stat.Size) : 0,
            Atime = stat.Atime.Seconds,
            Ctime = stat.Ctime.Seconds,
            Mtime = stat.Mtime.Seconds,
            AtimeNsec = stat.Atime.Nanoseconds,
            CtimeNsec = stat.Ctime.Nanoseconds,
            MtimeNsec = stat.Mtime.Nanoseconds,
            SymlinkTarget = linkTarget,
        };
    }

    private static string ReadLinkTarget(string path)
    {
        var buffer = new byte[MaxLinkBytes];
        nint read;
        fixed (byte* pointer = buffer)
        {
            read = ReadLinkCall(path, pointer, (nuint)buffer.Length);
        }

        if (read <= 0)
        {
            throw new FileSystemUnsupportedFeatureException($"Symbolic link '{NameFromPath(path)}' has no readable target on this host.");
        }

        if (read > buffer.Length)
        {
            throw new FileSystemUnsupportedFeatureException($"Symbolic link '{NameFromPath(path)}' target is too long.");
        }

        return Encoding.UTF8.GetString(buffer, 0, (int)read);
    }

    private static Ext4PlannerSourceEntry CreateFallbackEntry(string path)
    {
        var attributes = File.GetAttributes(path);
        var name = NameFromPath(path);
        var isLink = (attributes & FileAttributes.ReparsePoint) != 0;
        var atime = new DateTimeOffset(File.GetLastAccessTimeUtc(path)).ToUnixTimeSeconds();
        var mtime = new DateTimeOffset(File.GetLastWriteTimeUtc(path)).ToUnixTimeSeconds();
        var ctime = new DateTimeOffset(File.GetCreationTimeUtc(path)).ToUnixTimeSeconds();
        if (isLink)
        {
            var target = new FileInfo(path).LinkTarget ?? new DirectoryInfo(path).LinkTarget ?? ReadLinkTarget(path);
            return new Ext4PlannerSourceEntry
            {
                FullPath = path,
                Name = name,
                Mode = 0xA000 | 0x1FF,
                Nlink = 1,
                Size = Encoding.UTF8.GetByteCount(target),
                Atime = atime,
                Ctime = ctime,
                Mtime = mtime,
                SymlinkTarget = target,
            };
        }

        var permissions = 0u;
        if (!OperatingSystem.IsWindows())
        {
            try
            {
                permissions = (uint)File.GetUnixFileMode(path);
            }
            catch (IOException)
            {
                permissions = 0;
            }
            catch (UnauthorizedAccessException)
            {
                permissions = 0;
            }
        }

        if ((attributes & FileAttributes.Directory) != 0)
        {
            return new Ext4PlannerSourceEntry
            {
                FullPath = path,
                Name = name,
                Mode = 0x4000 | (permissions == 0 ? 0x1EDu : permissions),
                Atime = atime,
                Ctime = ctime,
                Mtime = mtime,
            };
        }

        return new Ext4PlannerSourceEntry
        {
            FullPath = path,
            Name = name,
            Mode = 0x8000 | (permissions == 0 ? 0x1A4u : permissions),
            Nlink = 1,
            Size = new FileInfo(path).Length,
            Atime = atime,
            Ctime = ctime,
            Mtime = mtime,
        };
    }

    internal static IReadOnlyDictionary<string, byte[]> ReadExtendedAttributes(string path)
    {
        var result = new Dictionary<string, byte[]>(StringComparer.Ordinal);
        if (OperatingSystem.IsWindows() || !(OperatingSystem.IsLinux() || OperatingSystem.IsMacOS()))
        {
            return result;
        }

        try
        {
            var listLength = ProbeListLength(path);
            if (listLength <= 0 || listLength > MaxListBytes)
            {
                return result;
            }

            var buffer = new byte[(int)listLength];
            nint read;
            fixed (byte* pointer = buffer)
            {
                read = OperatingSystem.IsMacOS()
                    ? ListXattrMacOs(path, pointer, (nuint)buffer.Length, XattrNoFollow)
                    : LListXattrLinux(path, pointer, (nuint)buffer.Length);
            }

            if (read <= 0 || read > buffer.Length)
            {
                return result;
            }

            var start = 0;
            for (var index = 0; index < read; index++)
            {
                if (buffer[index] != 0)
                {
                    continue;
                }

                if (index > start && index - start <= MaxNameBytes)
                {
                    var name = Encoding.UTF8.GetString(buffer, start, index - start);
                    if (TryReadValue(path, name, out var value))
                    {
                        result[name] = value;
                    }
                }

                start = index + 1;
            }
        }
        catch (IOException)
        {
            return result;
        }
        catch (UnauthorizedAccessException)
        {
            return result;
        }
        catch (NotSupportedException)
        {
            return result;
        }

        return result;
    }

    private static nint ProbeListLength(string path)
        => OperatingSystem.IsMacOS()
            ? ListXattrMacOs(path, null, 0, XattrNoFollow)
            : LListXattrLinux(path, null, 0);

    private static bool TryReadValue(string path, string name, out byte[] value)
    {
        value = [];
        var length = OperatingSystem.IsMacOS()
            ? GetXattrMacOs(path, name, null, 0, 0, XattrNoFollow)
            : LGetXattrLinux(path, name, null, 0);
        if (length < 0)
        {
            return false;
        }

        if (length == 0)
        {
            value = [];
            return true;
        }

        if (length > MaxValueBytes)
        {
            throw new FileSystemUnsupportedFeatureException(
                $"Host extended attribute '{name}' on '{path}' exceeds {MaxValueBytes} bytes.");
        }

        var buffer = new byte[(int)length];
        nint read;
        fixed (byte* pointer = buffer)
        {
            read = OperatingSystem.IsMacOS()
                ? GetXattrMacOs(path, name, pointer, (nuint)buffer.Length, 0, XattrNoFollow)
                : LGetXattrLinux(path, name, pointer, (nuint)buffer.Length);
        }

        if (read < 0)
        {
            return false;
        }

        value = read == buffer.Length ? buffer : buffer[..(int)read];
        return true;
    }
}