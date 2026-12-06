using System.Runtime.CompilerServices;
using UotanStudio.FileSystem.Fat;

namespace UotanStudio.Services.WindowsImage;

/// <summary>
/// Directory source over a FAT12/FAT16/FAT32/exFAT image, including EFI system partitions.
/// <para>基于 FAT12/FAT16/FAT32/exFAT 镜像（含 EFI 系统分区）的目录数据源。</para>
/// </summary>
public sealed class FatImageTreeSource : IWindowsImageTreeSource
{
    private readonly FatParser _parser;
    private IReadOnlyList<WindowsImageTreeEntry>? _entries;

    /// <summary>
    /// Wraps an opened FAT volume parser; ownership passes to this source.
    /// <para>包装已打开的 FAT 卷解析器；所有权随之转移到本数据源。</para>
    /// </summary>
    /// <param name="parser">The opened parser. <para>已打开的解析器。</para></param>
    public FatImageTreeSource(FatParser parser)
        => _parser = parser ?? throw new ArgumentNullException(nameof(parser));

    /// <inheritdoc/>
    public async IAsyncEnumerable<WindowsImageTreeEntry> EnumerateAsync(string directoryPath,
        [EnumeratorCancellation] CancellationToken cancellationToken)
    {
        var candidates = GetEntries();
        await foreach (var entry in WindowsImageTreeEnumeration.BoundAsync(candidates, directoryPath, cancellationToken))
        {
            yield return entry;
        }
    }

    /// <inheritdoc/>
    public ValueTask DisposeAsync()
    {
        _parser.Dispose();
        return ValueTask.CompletedTask;
    }

    private IReadOnlyList<WindowsImageTreeEntry> GetEntries()
    {
        if (_entries is not null)
        {
            return _entries;
        }

        var result = new List<WindowsImageTreeEntry>();
        foreach (var raw in _parser.ListFiles())
        {
            if (WindowsImageTreeEntryFactory.TryCreate(raw.Path, raw.Kind == FatVolumeEntryKind.Directory, raw.Size) is { } entry)
            {
                result.Add(entry);
            }
        }

        _entries = result;
        return result;
    }
}