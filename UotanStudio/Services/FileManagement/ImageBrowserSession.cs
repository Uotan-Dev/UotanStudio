namespace UotanStudio.Services.FileManagement;

internal sealed partial class ImageBrowserSession : IDisposable
{
    private readonly IDisposable _parser;
    private readonly IDisposable? _ownedSource;
    private readonly IReadOnlyList<ImageBrowserEntry> _flatEntries;
    private readonly Lock _lifetime = new();
    private readonly Lock _extraction = new();
    private int _leases;
    private bool _closed;

    internal string FormatName { get; }
    internal long ImageSize { get; }
    internal IReadOnlyList<ImageBrowserEntry> Entries => _flatEntries;

    internal ImageBrowserSession(string formatName, long imageSize, IDisposable parser,
        IReadOnlyList<ImageBrowserEntry> entries, IDisposable? ownedSource = null)
    {
        FormatName = formatName;
        ImageSize = imageSize;
        _parser = parser;
        _flatEntries = entries;
        _ownedSource = ownedSource;
    }

    /// <summary>Extracts a selection as one operation, serializing access to parser streams.<para>将选定内容作为一次操作解包，串行访问解析器流。</para></summary>
    /// <param name="paths">Entry paths to extract.<para>待解包的条目路径。</para></param>
    /// <param name="targetDirectory">Directory receiving the extracted files.<para>接收解包文件的目录。</para></param>
    internal void Extract(IReadOnlyList<string> paths, string targetDirectory)
    {
        using var lease = AcquireLease();
        lock (_extraction)
        {
            foreach (var path in paths) ExtractEntryCore(path, targetDirectory);
        }
    }

    /// <summary>Keeps resources alive until an accepted operation completes.<para>让资源存活直到被接受的操作完成。</para></summary>
    /// <returns>A lease released when the operation ends.<para>操作结束时释放的租约。</para></returns>
    internal IDisposable AcquireLease()
    {
        lock (_lifetime)
        {
            ObjectDisposedException.ThrowIf(_closed, this);
            _leases++;
            return new Lease(this);
        }
    }

    private void ReleaseLease()
    {
        bool release;
        lock (_lifetime) release = --_leases == 0 && _closed;
        if (release) ReleaseResources();
    }

    /// <summary>Closes the session and releases resources once outstanding leases finish.<para>关闭会话，并在未决租约结束后释放资源。</para></summary>
    public void Dispose()
    {
        bool release;
        lock (_lifetime)
        {
            if (_closed) return;
            _closed = true;
            release = _leases == 0;
        }
        if (release) ReleaseResources();
    }

    private void ReleaseResources()
    {
        try { _parser.Dispose(); }
        finally { _ownedSource?.Dispose(); }
    }

    private sealed class Lease(ImageBrowserSession owner) : IDisposable
    {
        private ImageBrowserSession? _owner = owner;
        public void Dispose() => Interlocked.Exchange(ref _owner, null)?.ReleaseLease();
    }
}