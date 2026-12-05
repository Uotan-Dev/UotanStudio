using System.Xml.Linq;
using DiscUtils.Wim;

namespace UotanStudio.WindowsImage.Wim;

/// <summary>Provides bounded read access to a WIM or ESD container. <para>提供 WIM 或 ESD 容器的有界只读访问。</para></summary>
public sealed class WimContainer : IWimImage
{
    private readonly Stream _stream;
    private readonly WimFile _file;
    private readonly bool _leaveOpen;
    private bool _disposed;

    private WimContainer(Stream stream, bool isEsd, bool leaveOpen)
    {
        _stream = stream;
        _file = new WimFile(stream);
        IsEsd = isEsd;
        _leaveOpen = leaveOpen;
    }

    /// <summary>Gets a value indicating whether the container uses the ESD extension. <para>获取容器是否使用 ESD 扩展名。</para></summary>
    public bool IsEsd { get; }

    /// <summary>Gets the embedded manifest XML. <para>获取嵌入的清单 XML。</para></summary>
    public string Manifest => _file.Manifest;

    /// <summary>Gets the zero-based boot image index, or -1 when none is declared. <para>获取从零开始的启动映像索引；未声明时为 -1。</para></summary>
    public int BootImage => _file.BootImage;

    /// <summary>Opens a WIM or ESD stream. <para>打开 WIM 或 ESD 流。</para></summary>
    /// <param name="stream">A seekable WIM stream. <para>可寻址的 WIM 流。</para></param>
    /// <param name="isEsd">A value indicating whether the source is an ESD container. <para>指示源是否为 ESD 容器。</para></param>
    /// <param name="leaveOpen">A value indicating whether the caller retains ownership of the stream. <para>指示是否由调用方继续拥有流。</para></param>
    /// <returns>A managed WIM container. <para>托管 WIM 容器。</para></returns>
    public static WimContainer Open(Stream stream, bool isEsd = false, bool leaveOpen = false)
    {
        ArgumentNullException.ThrowIfNull(stream);
        if (!stream.CanRead || !stream.CanSeek) { throw new ArgumentException("The WIM stream must be readable and seekable.", nameof(stream)); }
        return new WimContainer(stream, isEsd, leaveOpen);
    }

    /// <summary>Opens a WIM or ESD file. <para>打开 WIM 或 ESD 文件。</para></summary>
    /// <param name="path">The image path. <para>映像路径。</para></param>
    /// <returns>A managed WIM container. <para>托管 WIM 容器。</para></returns>
    public static WimContainer Open(string path)
    {
        ArgumentException.ThrowIfNullOrWhiteSpace(path);
        return Open(File.Open(path, FileMode.Open, FileAccess.Read, FileShare.Read), string.Equals(Path.GetExtension(path), ".esd", StringComparison.OrdinalIgnoreCase));
    }

    /// <inheritdoc />
    public async IAsyncEnumerable<WimImageInfo> EnumerateImagesAsync([System.Runtime.CompilerServices.EnumeratorCancellation] CancellationToken cancellationToken = default)
    {
        ThrowIfDisposed();
        var manifest = ParseManifest(Manifest);
        for (var i = 0; i < _file.ImageCount; i++)
        {
            cancellationToken.ThrowIfCancellationRequested();
            var image = manifest.Root?.Elements().FirstOrDefault(e => string.Equals(e.Name.LocalName, "IMAGE", StringComparison.OrdinalIgnoreCase) && (string?)e.Attribute("INDEX") == (i + 1).ToString(System.Globalization.CultureInfo.InvariantCulture));
            var windows = image?.Elements().FirstOrDefault(e => string.Equals(e.Name.LocalName, "WINDOWS", StringComparison.OrdinalIgnoreCase));
            var languages = windows?.Elements().FirstOrDefault(e => string.Equals(e.Name.LocalName, "LANGUAGES", StringComparison.OrdinalIgnoreCase));
            var version = windows?.Elements().FirstOrDefault(e => string.Equals(e.Name.LocalName, "VERSION", StringComparison.OrdinalIgnoreCase));
            var name = Value(image, "NAME");
            var description = Value(image, "DESCRIPTION");
            var displayName = Value(image, "DISPLAYNAME");
            var displayDescription = Value(image, "DISPLAYDESCRIPTION");
            var edition = Value(windows, "EDITIONID");
            var architecture = Value(windows, "ARCH");
            var buildText = Value(version, "BUILD");
            var language = Value(languages, "DEFAULT");
            yield return new WimImageInfo
            {
                Index = i + 1, Name = name, Description = description, DisplayName = displayName,
                DisplayDescription = displayDescription, EditionId = edition, Architecture = architecture,
                Build = int.TryParse(buildText, System.Globalization.CultureInfo.InvariantCulture, out var build) ? build : null,
                Language = language,
            };
            await Task.Yield();
        }
    }

    /// <summary>Opens one image index as a read-only filesystem. <para>以只读文件系统打开一个映像索引。</para></summary>
    /// <param name="oneBasedIndex">The one-based image index. <para>从一开始的映像索引。</para></param>
    /// <returns>A WIM image filesystem. <para>WIM 映像文件系统。</para></returns>
    public IWimFileSystem OpenImage(int oneBasedIndex)
    {
        ThrowIfDisposed();
        if (oneBasedIndex < 1 || oneBasedIndex > _file.ImageCount) { throw new ArgumentOutOfRangeException(nameof(oneBasedIndex)); }
        return new WimFileSystemAdapter(_file.GetImage(oneBasedIndex - 1));
    }

    /// <inheritdoc />
    public ValueTask DisposeAsync()
    {
        if (!_disposed)
        {
            _disposed = true;
            if (!_leaveOpen) { _stream.Dispose(); }
        }
        return ValueTask.CompletedTask;
    }

    private static XDocument ParseManifest(string manifest)
    {
        const int maximumCharacters = 4 * 1024 * 1024;
        if (manifest.Length > maximumCharacters) { throw new InvalidDataException("The WIM manifest exceeds the configured XML size limit."); }
        using var text = new StringReader(manifest);
        using var reader = System.Xml.XmlReader.Create(text, new System.Xml.XmlReaderSettings
        {
            DtdProcessing = System.Xml.DtdProcessing.Prohibit, XmlResolver = null,
            MaxCharactersInDocument = maximumCharacters, MaxCharactersFromEntities = 1024,
        });
        return XDocument.Load(reader, LoadOptions.PreserveWhitespace);
    }

    private static string? Value(XElement? parent, string name) =>
        parent?.Elements().FirstOrDefault(e => string.Equals(e.Name.LocalName, name, StringComparison.OrdinalIgnoreCase))?.Value;
    private void ThrowIfDisposed() => ObjectDisposedException.ThrowIf(_disposed, this);

    private sealed class WimFileSystemAdapter(WimFileSystem fileSystem) : IWimFileSystem
    {
        public IEnumerable<string> GetEntries(string path, bool recursive) => fileSystem.GetFileSystemEntries(Normalize(path), "*", recursive ? SearchOption.AllDirectories : SearchOption.TopDirectoryOnly).Select(static x => x.Replace('\\', '/'));
        public bool DirectoryExists(string path) => fileSystem.DirectoryExists(Normalize(path));
        public long GetFileLength(string path) => fileSystem.GetFileLength(Normalize(path));
        public Stream OpenRead(string path) => fileSystem.OpenFile(Normalize(path), FileMode.Open, FileAccess.Read);
        public void Dispose() => fileSystem.Dispose();
        private static string Normalize(string path) => string.IsNullOrWhiteSpace(path) ? "\\" : path.Replace('\\', '/');
    }
}

/// <summary>Defines read-only access to one WIM image filesystem. <para>定义一个 WIM 映像文件系统的只读访问。</para></summary>
public interface IWimFileSystem : IDisposable
{
    /// <summary>Enumerates filesystem entries. <para>枚举文件系统条目。</para></summary>
    IEnumerable<string> GetEntries(string path = "\\", bool recursive = false);
    /// <summary>Gets whether a directory exists. <para>获取目录是否存在。</para></summary>
    bool DirectoryExists(string path);
    /// <summary>Gets a file length. <para>获取文件长度。</para></summary>
    long GetFileLength(string path);
    /// <summary>Opens a file for reading. <para>打开文件进行读取。</para></summary>
    Stream OpenRead(string path);
}
