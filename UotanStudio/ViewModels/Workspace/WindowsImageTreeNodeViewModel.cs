using System.Collections.ObjectModel;
using CommunityToolkit.Mvvm.ComponentModel;

namespace UotanStudio.ViewModels.Workspace;

/// <summary>
/// One node in the Windows image directory tree; directory children are loaded lazily on expansion.
/// <para>Windows 镜像目录树中的节点；目录子节点在展开时按需加载。</para>
/// </summary>
public sealed partial class WindowsImageTreeNodeViewModel : ObservableObject
{
    /// <summary>
    /// Creates a tree node from a validated image entry.
    /// <para>从已验证的镜像条目创建树节点。</para>
    /// </summary>
    /// <param name="path">The canonical image-relative path. <para>规范化的映像相对路径。</para></param>
    /// <param name="name">The display name. <para>显示名称。</para></param>
    /// <param name="isDirectory">Whether the node is a directory. <para>节点是否为目录。</para></param>
    /// <param name="length">The file length in bytes. <para>文件字节数。</para></param>
    /// <param name="depth">The depth below the volume root. <para>卷根目录以下的深度。</para></param>
    public WindowsImageTreeNodeViewModel(string path, string name, bool isDirectory, long length, int depth)
    {
        Path = path;
        Name = name;
        IsDirectory = isDirectory;
        Length = length;
        Depth = depth;
    }

    /// <summary>Gets the canonical image-relative path.<para>获取规范化的映像相对路径。</para></summary>
    public string Path { get; }

    /// <summary>Gets the node display name.<para>获取节点显示名称。</para></summary>
    public string Name { get; }

    /// <summary>Gets whether the node is a directory.<para>获取节点是否为目录。</para></summary>
    public bool IsDirectory { get; }

    /// <summary>Gets the file length in bytes; directories report zero.<para>获取文件字节数；目录为零。</para></summary>
    public long Length { get; }

    /// <summary>Gets the depth below the volume root.<para>获取卷根目录以下的深度。</para></summary>
    public int Depth { get; }

    /// <summary>Gets the file length as a human readable string.<para>获取便于阅读的文件长度文本。</para></summary>
    public string DisplaySize
    {
        get
        {
            if (IsDirectory)
            {
                return string.Empty;
            }

            ReadOnlySpan<string> units = ["B", "KB", "MB", "GB", "TB", "PB"];
            var size = (double)Math.Max(0, Length);
            var index = 0;
            while (size >= 1024 && index < units.Length - 1)
            {
                size /= 1024d;
                index++;
            }

            return $"{size:0.##} {units[index]}";
        }
    }

    /// <summary>Gets or sets whether the directory node is expanded in the tree view.<para>获取或设置目录节点在树视图中是否展开。</para></summary>
    [ObservableProperty]
    private bool _isExpanded;

    /// <summary>Gets or sets whether this node's children are being loaded.<para>获取或设置本节点的子节点是否正在加载。</para></summary>
    [ObservableProperty]
    private bool _isChildrenLoading;

    /// <summary>Gets or sets whether this node's children have been materialized.<para>获取或设置本节点的子节点是否已物化。</para></summary>
    [ObservableProperty]
    private bool _childrenLoaded;

    /// <summary>Gets the loaded children.<para>获取已加载的子节点。</para></summary>
    public ObservableCollection<WindowsImageTreeNodeViewModel> Children { get; } = [];
}