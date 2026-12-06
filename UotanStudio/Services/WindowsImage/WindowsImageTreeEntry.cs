namespace UotanStudio.Services.WindowsImage;

/// <summary>
/// One validated entry inside a Windows image filesystem tree.
/// <para>Windows 镜像文件系统目录树中一条已验证的条目。</para>
/// </summary>
/// <param name="Path">Canonical image-relative path. <para>规范化的映像相对路径。</para></param>
/// <param name="Name">The last path segment. <para>路径最后一段。</para></param>
/// <param name="IsDirectory">Whether the entry is a directory. <para>条目是否为目录。</para></param>
/// <param name="Length">File length in bytes, zero for directories. <para>文件字节数；目录为零。</para></param>
public sealed record WindowsImageTreeEntry(string Path, string Name, bool IsDirectory, long Length);

/// <summary>
/// Creates validated entries from raw image paths and applies the shared depth and length bounds.
/// <para>从镜像原始路径创建已验证条目，并套用共享的深度与长度上限。</para>
/// </summary>
internal static class WindowsImageTreeEntryFactory
{
    internal static WindowsImageTreeEntry? TryCreate(string? rawPath, bool isDirectory, long length)
    {
        if (!WindowsImageTreePath.TryValidate(rawPath, out var canonical))
        {
            return null;
        }

        if (WindowsImageTreePath.GetDepth(canonical) > WindowsImageTreeLimits.MaxDepth)
        {
            return null;
        }

        return new WindowsImageTreeEntry(canonical, WindowsImageTreePath.GetName(canonical),
            isDirectory, isDirectory ? 0 : Math.Max(0, length));
    }

    internal static bool IsDirectChild(string canonical, string directory)
        => WindowsImageTreePath.GetParent(canonical) == WindowsImageTreePath.Normalize(directory);
}