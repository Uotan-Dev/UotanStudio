using System.Runtime.CompilerServices;

namespace UotanStudio.Services.WindowsImage;

/// <summary>
/// Shared bounded materialization used by every image filesystem adapter.
/// <para>所有镜像文件系统适配器共用的有界物化逻辑。</para>
/// </summary>
internal static class WindowsImageTreeEnumeration
{
    internal static async IAsyncEnumerable<WindowsImageTreeEntry> BoundAsync(
        IEnumerable<WindowsImageTreeEntry> candidates,
        string directory,
        [EnumeratorCancellation] CancellationToken cancellationToken)
    {
        if (!WindowsImageTreePath.TryValidate(directory, out var canonicalDirectory))
        {
            throw new ArgumentException("The directory path is not a valid image-relative path.", nameof(directory));
        }

        var count = 0;
        foreach (var entry in candidates)
        {
            cancellationToken.ThrowIfCancellationRequested();
            if (!WindowsImageTreeEntryFactory.IsDirectChild(entry.Path, canonicalDirectory))
            {
                continue;
            }

            count++;
            if (count > WindowsImageTreeLimits.MaxEntriesPerDirectory)
            {
                throw new InvalidOperationException("The directory exceeds the safe entry limit.");
            }

            yield return entry;
            if (count % 64 == 0)
            {
                await Task.Yield();
            }
        }
    }
}