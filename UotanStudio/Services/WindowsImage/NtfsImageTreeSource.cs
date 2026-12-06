using System.Runtime.CompilerServices;
using UotanStudio.FileSystem.Ntfs;

namespace UotanStudio.Services.WindowsImage;

/// <summary>
/// Directory source over an NTFS volume image.
/// <para>基于 NTFS 卷镜像的目录数据源。</para>
/// </summary>
/// <remarks>
/// NTFS enumeration reports paths only; a child is classified as a directory when its length probe is
/// rejected by the volume. Empty directories are therefore the one case that can be reported as files.
/// <para>NTFS 枚举只给出路径；当卷拒绝长度探测时把子项判定为目录。因此空目录是唯一可能显示为文件的情形。</para>
/// </remarks>
public sealed class NtfsImageTreeSource : IWindowsImageTreeSource
{
    private readonly NtfsVolume _volume;

    /// <summary>
    /// Wraps an opened NTFS volume; ownership passes to this source.
    /// <para>包装已打开的 NTFS 卷；所有权随之转移到本数据源。</para>
    /// </summary>
    /// <param name="volume">The opened volume. <para>已打开的卷。</para></param>
    public NtfsImageTreeSource(NtfsVolume volume)
        => _volume = volume ?? throw new ArgumentNullException(nameof(volume));

    /// <inheritdoc/>
    public async IAsyncEnumerable<WindowsImageTreeEntry> EnumerateAsync(string directoryPath,
        [EnumeratorCancellation] CancellationToken cancellationToken)
    {
        var candidates = new List<WindowsImageTreeEntry>();
        foreach (var raw in _volume.Enumerate(directoryPath, recursive: false))
        {
            cancellationToken.ThrowIfCancellationRequested();
            var isDirectory = false;
            var length = 0L;
            try
            {
                length = _volume.GetFileLength(raw);
            }
            catch (Exception ex) when (ex is IOException or UnauthorizedAccessException
                or ArgumentException or InvalidOperationException or NotSupportedException)
            {
                isDirectory = true;
            }

            if (WindowsImageTreeEntryFactory.TryCreate(raw, isDirectory, length) is { } entry)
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
    public ValueTask DisposeAsync()
    {
        _volume.Dispose();
        return ValueTask.CompletedTask;
    }
}