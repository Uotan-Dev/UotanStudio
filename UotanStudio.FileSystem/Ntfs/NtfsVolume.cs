using DiscUtils.Ntfs;

namespace UotanStudio.FileSystem.Ntfs;

/// <summary>Provides cross-platform NTFS access over a seekable stream. <para>基于可寻址流提供跨平台 NTFS 访问。</para></summary>
public sealed class NtfsVolume : IDisposable
{
    private readonly Stream _stream;
    private readonly NtfsFileSystem _fileSystem;
    private readonly bool _leaveOpen;
    private bool _disposed;

    private NtfsVolume(Stream stream, bool leaveOpen)
    {
        _stream = stream;
        _fileSystem = new NtfsFileSystem(stream);
        _leaveOpen = leaveOpen;
    }

    /// <summary>Gets whether the backing volume accepts writes. <para>获取底层卷是否接受写入。</para></summary>
    public bool CanWrite => _fileSystem.CanWrite;
    /// <summary>Gets the NTFS cluster size. <para>获取 NTFS 簇大小。</para></summary>
    public long ClusterSize => _fileSystem.ClusterSize;
    /// <summary>Gets the total cluster count. <para>获取总簇数。</para></summary>
    public long TotalClusters => _fileSystem.TotalClusters;

    /// <summary>Detects whether a seekable stream contains NTFS. <para>检测可寻址流是否包含 NTFS。</para></summary>
    public static bool Detect(Stream stream)
    {
        ArgumentNullException.ThrowIfNull(stream);
        if (!stream.CanRead || !stream.CanSeek) { return false; }
        var position = stream.Position;
        try { return NtfsFileSystem.Detect(stream); }
        finally { stream.Position = position; }
    }

    /// <summary>Opens an NTFS volume over a seekable stream. <para>通过可寻址流打开 NTFS 卷。</para></summary>
    /// <param name="stream">A stream containing an NTFS volume. <para>包含 NTFS 卷的流。</para></param>
    /// <param name="leaveOpen">A value indicating whether the caller retains the stream. <para>指示是否由调用方继续拥有流。</para></param>
    /// <returns>An NTFS volume adapter. <para>NTFS 卷适配器。</para></returns>
    public static NtfsVolume Open(Stream stream, bool leaveOpen = false)
    {
        ArgumentNullException.ThrowIfNull(stream);
        if (!stream.CanRead || !stream.CanSeek) { throw new ArgumentException("The NTFS stream must be readable and seekable.", nameof(stream)); }
        if (!NtfsFileSystem.Detect(stream)) { throw new InvalidDataException("The stream does not contain an NTFS filesystem."); }
        stream.Position = 0;
        return new NtfsVolume(stream, leaveOpen);
    }

    /// <summary>Enumerates files and directories below a path. <para>枚举路径下的文件和目录。</para></summary>
    public IEnumerable<string> Enumerate(string path = "\\", bool recursive = false)
    {
        ThrowIfDisposed();
        return _fileSystem.GetFileSystemEntries(Normalize(path), "*", recursive ? SearchOption.AllDirectories : SearchOption.TopDirectoryOnly).Select(static x => x.Replace('\\', '/'));
    }

    /// <summary>Creates a directory. <para>创建目录。</para></summary>
    public void CreateDirectory(string path) { ThrowIfDisposed(); _fileSystem.CreateDirectory(Normalize(path)); }
    /// <summary>Deletes a file. <para>删除文件。</para></summary>
    public void DeleteFile(string path) { ThrowIfDisposed(); _fileSystem.DeleteFile(Normalize(path)); }
    /// <summary>Opens a file with the requested access. <para>按请求的访问方式打开文件。</para></summary>
    public Stream OpenFile(string path, FileMode mode, FileAccess access) { ThrowIfDisposed(); return _fileSystem.OpenFile(Normalize(path), mode, access); }
    /// <summary>Gets a file length. <para>获取文件长度。</para></summary>
    public long GetFileLength(string path) { ThrowIfDisposed(); return _fileSystem.GetFileLength(Normalize(path)); }

    /// <inheritdoc />
    public void Dispose()
    {
        if (_disposed) { return; }
        _disposed = true;
        _fileSystem.Dispose();
        if (!_leaveOpen) { _stream.Dispose(); }
    }

    private static string Normalize(string path) => string.IsNullOrWhiteSpace(path) ? "\\" : path.Replace('\\', '/');
    private void ThrowIfDisposed() => ObjectDisposedException.ThrowIf(_disposed, this);
}
