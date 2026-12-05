using DiscUtils;
using DiscUtils.Iso9660;
using DiscUtils.Udf;

namespace UotanStudio.WindowsImage.Iso;

/// <summary>Describes one entry in a Windows optical image. <para>描述 Windows 光盘映像中的一个条目。</para></summary>
public sealed record WindowsImageFileEntry
{
    /// <summary>Gets the normalized image-relative path. <para>获取规范化的映像相对路径。</para></summary>
    public required string Path { get; init; }
    /// <summary>Gets a value indicating whether the entry is a directory. <para>获取条目是否为目录。</para></summary>
    public required bool IsDirectory { get; init; }
    /// <summary>Gets the file length. <para>获取文件长度。</para></summary>
    public long Length { get; init; }
}

/// <summary>Provides bounded file access over ISO9660, Joliet, or UDF content. <para>提供 ISO9660、Joliet 或 UDF 内容的有界文件访问。</para></summary>
public interface IWindowsImageFileSystem : IAsyncDisposable
{
    /// <summary>Enumerates entries below a directory. <para>枚举目录下的条目。</para></summary>
    /// <param name="path">The image-relative directory path. <para>映像相对目录路径。</para></param>
    /// <param name="recursive">A value indicating whether descendants are included. <para>指示是否包含后代条目。</para></param>
    /// <param name="cancellationToken">The cancellation token. <para>取消令牌。</para></param>
    /// <returns>The enumerated entries. <para>枚举得到的条目。</para></returns>
    IAsyncEnumerable<WindowsImageFileEntry> EnumerateAsync(string path = "\\", bool recursive = false, CancellationToken cancellationToken = default);

    /// <summary>Opens a file for read access. <para>打开文件进行读取。</para></summary>
    /// <param name="path">The image-relative file path. <para>映像相对文件路径。</para></param>
    /// <returns>A readable stream. <para>可读流。</para></returns>
    Stream OpenRead(string path);
}

/// <summary>Opens the filesystem present in a Windows optical image. <para>打开 Windows 光盘映像中的文件系统。</para></summary>
public static class WindowsImageFileSystem
{
    /// <summary>Opens UDF when detected, otherwise ISO9660/Joliet. <para>检测到 UDF 时打开 UDF，否则打开 ISO9660/Joliet。</para></summary>
    /// <param name="stream">A seekable image stream. <para>可寻址的映像流。</para></param>
    /// <param name="leaveOpen">A value indicating whether the caller retains ownership of the stream. <para>指示是否由调用方继续拥有流。</para></param>
    /// <returns>A managed image filesystem. <para>托管映像文件系统。</para></returns>
    public static IWindowsImageFileSystem Open(Stream stream, bool leaveOpen = false)
    {
        ArgumentNullException.ThrowIfNull(stream);
        if (!stream.CanRead || !stream.CanSeek) { throw new ArgumentException("The image stream must be readable and seekable.", nameof(stream)); }
        var origin = stream.Position;
        try
        {
            stream.Position = 0;
            if (UdfReader.Detect(stream))
            {
                stream.Position = 0;
                return new DiscFileSystemAdapter(new UdfReader(stream), stream, leaveOpen);
            }
            stream.Position = 0;
            if (CDReader.Detect(stream))
            {
                stream.Position = 0;
                return new DiscFileSystemAdapter(new CDReader(stream, joliet: true, hideVersions: true), stream, leaveOpen);
            }
            throw new InvalidDataException("The stream does not contain a supported ISO9660 or UDF filesystem.");
        }
        catch
        {
            stream.Position = origin;
            throw;
        }
    }

    private sealed class DiscFileSystemAdapter(DiscFileSystem fileSystem, Stream backingStream, bool leaveOpen) : IWindowsImageFileSystem
    {
        public async IAsyncEnumerable<WindowsImageFileEntry> EnumerateAsync(string path = "\\", bool recursive = false, [System.Runtime.CompilerServices.EnumeratorCancellation] CancellationToken cancellationToken = default)
        {
            var option = recursive ? SearchOption.AllDirectories : SearchOption.TopDirectoryOnly;
            foreach (var entry in fileSystem.GetFileSystemEntries(Normalize(path), "*", option))
            {
                cancellationToken.ThrowIfCancellationRequested();
                var isDirectory = fileSystem.DirectoryExists(entry);
                yield return new WindowsImageFileEntry { Path = entry.Replace('\\', '/'), IsDirectory = isDirectory, Length = isDirectory ? 0 : fileSystem.GetFileLength(entry) };
                await Task.Yield();
            }
        }

        public Stream OpenRead(string path) => fileSystem.OpenFile(Normalize(path), FileMode.Open, FileAccess.Read);

        public ValueTask DisposeAsync()
        {
            fileSystem.Dispose();
            if (!leaveOpen) { backingStream.Dispose(); }
            return ValueTask.CompletedTask;
        }

        private static string Normalize(string path) => string.IsNullOrWhiteSpace(path) ? "\\" : path.Replace('\\', '/');
    }
}
