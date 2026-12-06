using System.Runtime.CompilerServices;
using UotanStudio.WindowsImage.Iso;

namespace UotanStudio.Services.WindowsImage;

/// <summary>
/// Directory source over an ISO9660/Joliet/UDF Windows image.
/// <para>基于 ISO9660/Joliet/UDF Windows 映像的目录数据源。</para>
/// </summary>
public sealed class WindowsImageIsoTreeSource : IWindowsImageTreeSource
{
    private readonly IWindowsImageFileSystem _fileSystem;

    /// <summary>
    /// Wraps an opened optical image filesystem; ownership passes to this source.
    /// <para>包装已打开的光盘映像文件系统；所有权随之转移到本数据源。</para>
    /// </summary>
    /// <param name="fileSystem">The opened image filesystem. <para>已打开的映像文件系统。</para></param>
    public WindowsImageIsoTreeSource(IWindowsImageFileSystem fileSystem)
        => _fileSystem = fileSystem ?? throw new ArgumentNullException(nameof(fileSystem));

    /// <inheritdoc/>
    public async IAsyncEnumerable<WindowsImageTreeEntry> EnumerateAsync(string directoryPath,
        [EnumeratorCancellation] CancellationToken cancellationToken)
    {
        var candidates = new List<WindowsImageTreeEntry>();
        await foreach (var raw in _fileSystem.EnumerateAsync(directoryPath, recursive: false,
            cancellationToken: cancellationToken))
        {
            cancellationToken.ThrowIfCancellationRequested();
            if (WindowsImageTreeEntryFactory.TryCreate(raw.Path, raw.IsDirectory, raw.Length) is { } entry)
            {
                candidates.Add(entry);
            }
        }

        await foreach (var entry in WindowsImageTreeEnumeration.BoundAsync(candidates, directoryPath, cancellationToken))
        {
            yield return entry;
        }
    }

    /// <inheritdoc/>
    public ValueTask DisposeAsync() => _fileSystem.DisposeAsync();
}