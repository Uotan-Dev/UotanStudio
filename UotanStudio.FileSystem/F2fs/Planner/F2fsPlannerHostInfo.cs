using System.Runtime.InteropServices;
using System.Text;
using Microsoft.Win32.SafeHandles;

namespace UotanStudio.FileSystem.F2fs.Planner;

/// <summary>
/// Host metadata read for one source tree entry: ownership, permissions, timestamps, hardlink identity and extended
/// attributes.
/// <para>一个源树条目的宿主元数据读取结果：属主、权限、时间戳、硬链接身份与扩展属性。</para>
/// </summary>
internal sealed class F2fsHostEntryInfo
{
    public ulong Device { get; init; }

    public ulong Inode { get; init; }

    public uint LinkCount { get; init; }

    public ushort Mode { get; init; }

    public uint Uid { get; init; }

    public uint Gid { get; init; }

    public long Mtime { get; init; }

    public uint MtimeNanoseconds { get; init; }

    public long Atime { get; init; }

    public uint AtimeNanoseconds { get; init; }

    public long Ctime { get; init; }

    public uint CtimeNanoseconds { get; init; }

    public long? BirthTime { get; init; }

    public uint BirthTimeNanoseconds { get; init; }

    public IReadOnlyDictionary<string, byte[]>? Xattrs { get; init; }
}

/// <summary>
/// Reads host filesystem metadata without following symbolic links: on Windows through file identity handles and
/// file times, on Linux through <c>lstat</c> plus the extended-attribute calls; other hosts fall back to the managed
/// file information and expose no extended attributes.
/// <para>不跟随符号链接读取宿主文件系统元数据：Windows 经文件身份句柄与文件时间，Linux 经 <c>lstat</c> 及扩展属性
/// 调用；其它宿主回退到托管文件信息且不暴露扩展属性。</para>
/// </summary>
internal static unsafe partial class F2fsPlannerHostInfo
{
    private const int MaximumListBytes = 1 << 16;

    private const int MaximumValueBytes = 1 << 16;

    private const ushort ModeDirectory = 0x4000;

    private const ushort ModeRegularFile = 0x8000;

    private const ushort ModeSymbolicLink = 0xA000;

    /// <summary>
    /// Reads metadata for one host path; unreadable or unsupported hosts yield a fallback record and never fail.
    /// <para>读取一个宿主路径的元数据；不可读或不受支持的宿主返回回退记录且不会失败。</para>
    /// </summary>
    /// <param name="path">Host path. <para>宿主路径。</para></param>
    /// <param name="attributes">File attributes that were already read for the path. <para>已为该路径读取的文件属性。</para></param>
    /// <param name="isDirectory">Whether the path is handled as a directory. <para>路径是否按目录处理。</para></param>
    /// <param name="isSymlink">Whether the path is handled as a symbolic link. <para>路径是否按符号链接处理。</para></param>
    /// <returns>The metadata record. <para>元数据记录。</para></returns>
    internal static F2fsHostEntryInfo Read(string path, FileAttributes attributes, bool isDirectory, bool isSymlink)
    {
        if (OperatingSystem.IsLinux())
        {
            try
            {
                if (LStat(path, out var stat) == 0)
                {
                    return new F2fsHostEntryInfo
                    {
                        Device = stat.st_dev,
                        Inode = stat.st_ino,
                        LinkCount = unchecked((uint)stat.st_nlink),
                        Mode = (ushort)stat.st_mode,
                        Uid = unchecked((uint)stat.st_uid),
                        Gid = unchecked((uint)stat.st_gid),
                        Mtime = stat.st_mtime,
                        MtimeNanoseconds = unchecked((uint)stat.st_mtime_nsec),
                        Atime = stat.st_atime,
                        AtimeNanoseconds = unchecked((uint)stat.st_atime_nsec),
                        Ctime = stat.st_ctime,
                        CtimeNanoseconds = unchecked((uint)stat.st_ctime_nsec),
                        Xattrs = ReadLinuxXattrs(path),
                    };
                }
            }
            catch (Exception exception) when (exception is DllNotFoundException or EntryPointNotFoundException)
            {
            }
        }

        return ReadManaged(path, attributes, isDirectory, isSymlink);
    }

    private static F2fsHostEntryInfo ReadManaged(string path, FileAttributes attributes, bool isDirectory, bool isSymlink)
    {
        var mtime = ReadUnixSeconds(File.GetLastWriteTimeUtc(path), out var mtimeNanoseconds);
        var atime = ReadUnixSeconds(File.GetLastAccessTimeUtc(path), out var atimeNanoseconds);
        var ctime = ReadUnixSeconds(File.GetLastWriteTimeUtc(path), out var ctimeNanoseconds);
        long? birth = null;
        var birthNanoseconds = 0u;
        try
        {
            birth = ReadUnixSeconds(File.GetCreationTimeUtc(path), out birthNanoseconds);
        }
        catch (Exception exception) when (exception is IOException or UnauthorizedAccessException)
        {
        }

        var mode = isSymlink
            ? (ushort)(ModeSymbolicLink | 0x1FF)
            : isDirectory
                ? (ushort)(ModeDirectory | 0x1ED)
                : (ushort)(ModeRegularFile | 0x1A4);
        if (!OperatingSystem.IsWindows())
        {
            try
            {
                mode = (ushort)((int)File.GetUnixFileMode(path) & 0xFFF);
                mode |= isSymlink ? ModeSymbolicLink : isDirectory ? ModeDirectory : ModeRegularFile;
            }
            catch (Exception exception) when (exception is PlatformNotSupportedException or IOException or UnauthorizedAccessException)
            {
            }
        }

        ulong device = 0;
        ulong inode = 0;
        var linkCount = 0u;
        if (!isSymlink && !isDirectory)
        {
            TryReadWindowsIdentity(path, out device, out inode, out linkCount);
        }

        return new F2fsHostEntryInfo
        {
            Device = device,
            Inode = inode,
            LinkCount = linkCount,
            Mode = mode,
            Mtime = mtime,
            MtimeNanoseconds = mtimeNanoseconds,
            Atime = atime,
            AtimeNanoseconds = atimeNanoseconds,
            Ctime = ctime,
            CtimeNanoseconds = ctimeNanoseconds,
            BirthTime = birth,
            BirthTimeNanoseconds = birthNanoseconds,
        };
    }

    private static long ReadUnixSeconds(DateTime value, out uint nanoseconds)
    {
        var utc = value.Kind == DateTimeKind.Utc ? value : value.ToUniversalTime();
        if (utc <= DateTime.UnixEpoch)
        {
            nanoseconds = 0;
            return 0;
        }

        var ticks = utc.Ticks - DateTime.UnixEpoch.Ticks;
        nanoseconds = (uint)((ticks % TimeSpan.TicksPerSecond) * 100);
        return ticks / TimeSpan.TicksPerSecond;
    }

    private static bool TryReadWindowsIdentity(string fullPath, out ulong device, out ulong identity, out uint linkCount)
    {
        device = 0;
        identity = 0;
        linkCount = 0;
        if (!OperatingSystem.IsWindows())
        {
            return false;
        }

        try
        {
            using var handle = File.OpenHandle(fullPath, FileMode.Open, FileAccess.Read,
                FileShare.ReadWrite | FileShare.Delete);
            if (!GetFileInformationByHandle(handle, out var information))
            {
                return false;
            }

            device = information.VolumeSerialNumber;
            identity = ((ulong)information.FileIndexHigh << 32) | information.FileIndexLow;
            linkCount = information.NumberOfLinks;
            return identity != 0;
        }
        catch (Exception exception) when (exception is IOException or UnauthorizedAccessException
            or DllNotFoundException or EntryPointNotFoundException)
        {
            return false;
        }
    }

    private static IReadOnlyDictionary<string, byte[]>? ReadLinuxXattrs(string path)
    {
        var length = ListXattr(path, null, 0);
        if (length < 0)
        {
            return null;
        }

        if (length <= 1 || length > MaximumListBytes)
        {
            return null;
        }

        var buffer = new byte[(int)length];
        nint read;
        fixed (byte* pointer = buffer)
        {
            read = ListXattr(path, pointer, (nuint)buffer.Length);
        }

        if (read <= 0 || read > buffer.Length)
        {
            return null;
        }

        var result = new Dictionary<string, byte[]>(StringComparer.Ordinal);
        var limit = (int)read;
        var cursor = 0;
        while (cursor < limit)
        {
            var terminator = Array.IndexOf(buffer, (byte)0, cursor, limit - cursor);
            if (terminator < 0)
            {
                break;
            }

            if (terminator > cursor)
            {
                var name = Encoding.UTF8.GetString(buffer, cursor, terminator - cursor);
                var valueLength = GetXattr(path, name, null, 0);
                if (valueLength >= 0 && valueLength <= MaximumValueBytes)
                {
                    if (valueLength == 0)
                    {
                        result[name] = [];
                    }
                    else
                    {
                        var value = new byte[(int)valueLength];
                        nint valueRead;
                        fixed (byte* pointer = value)
                        {
                            valueRead = GetXattr(path, name, pointer, (nuint)value.Length);
                        }

                        if (valueRead >= 0 && valueRead <= value.Length)
                        {
                            result[name] = valueRead == value.Length ? value : value[..(int)valueRead];
                        }
                    }
                }
            }

            cursor = terminator + 1;
        }

        return result.Count == 0 ? null : result;
    }

    [LibraryImport("libc", EntryPoint = "lstat", SetLastError = true, StringMarshalling = StringMarshalling.Utf8)]
    private static partial int LStat(string path, out LinuxStat buffer);

    [LibraryImport("libc", EntryPoint = "llistxattr", SetLastError = true, StringMarshalling = StringMarshalling.Utf8)]
    private static partial nint ListXattr(string path, byte* list, nuint size);

    [LibraryImport("libc", EntryPoint = "lgetxattr", SetLastError = true, StringMarshalling = StringMarshalling.Utf8)]
    private static partial nint GetXattr(string path, string name, byte* value, nuint size);

    [LibraryImport("kernel32.dll", SetLastError = true)]
    [return: MarshalAs(UnmanagedType.Bool)]
    private static partial bool GetFileInformationByHandle(SafeFileHandle file, out ByHandleFileInformation information);

    [StructLayout(LayoutKind.Sequential)]
    private struct ByHandleFileInformation
    {
        public uint FileAttributes;
        public ulong CreationTime;
        public ulong LastAccessTime;
        public ulong LastWriteTime;
        public uint VolumeSerialNumber;
        public uint FileSizeHigh;
        public uint FileSizeLow;
        public uint NumberOfLinks;
        public uint FileIndexHigh;
        public uint FileIndexLow;
    }

    [StructLayout(LayoutKind.Sequential)]
    private struct LinuxStat
    {
        public ulong st_dev;
        public ulong st_ino;
        public ulong st_nlink;
        public uint st_mode;
        public int st_uid;
        public int st_gid;
        public int __pad0;
        public ulong st_rdev;
        public long st_size;
        public long st_blksize;
        public long st_blocks;
        public long st_atime;
        public long st_atime_nsec;
        public long st_mtime;
        public long st_mtime_nsec;
        public long st_ctime;
        public long st_ctime_nsec;
        public long __unused0;
        public long __unused1;
        public long __unused2;
    }
}