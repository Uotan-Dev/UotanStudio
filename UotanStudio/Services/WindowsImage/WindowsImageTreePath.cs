using System.Text;

namespace UotanStudio.Services.WindowsImage;

/// <summary>
/// Hard caps applied while browsing image filesystems that are treated as untrusted input.
/// <para>浏览按不可信输入处理的镜像文件系统时使用的硬性上限。</para>
/// </summary>
public static class WindowsImageTreeLimits
{
    /// <summary>Maximum number of characters in one image-relative path.<para>单条映像相对路径的最大字符数。</para></summary>
    public const int MaxPathLength = 1024;

    /// <summary>Maximum number of characters in one path segment.<para>单个路径段的最大字符数。</para></summary>
    public const int MaxNameLength = 255;

    /// <summary>Maximum directory depth below the volume root.<para>卷根目录以下的最大目录深度。</para></summary>
    public const int MaxDepth = 64;

    /// <summary>Maximum number of entries materialized for one directory.<para>单个目录最多物化的条目数。</para></summary>
    public const int MaxEntriesPerDirectory = 2048;

    /// <summary>Maximum number of nodes kept in one tree view model.<para>单个目录树视图模型最多保留的节点数。</para></summary>
    public const int MaxNodes = 20000;
}

/// <summary>
/// Canonical path handling for image-relative tree paths: forward slashes, one leading separator and no
/// parent segments; every path coming from an image is validated before it becomes a node.
/// <para>映像相对目录树路径的规范化处理：正斜杠、单个前导分隔符且不含上级目录段；来自镜像的每条路径在成为节点前都要验证。</para>
/// </summary>
public static class WindowsImageTreePath
{
    /// <summary>The canonical volume root.<para>规范化的卷根。</para></summary>
    public const string Root = "/";

    /// <summary>
    /// Normalizes a path coming from an image or from the UI into the canonical form, without validating it.
    /// <para>把来自镜像或界面的路径规范化为统一形式，但不做合法性校验。</para>
    /// </summary>
    /// <param name="path">The raw path; blank input denotes the root.<para>原始路径；空白输入表示根目录。</para></param>
    /// <returns>The canonical path. <para>规范化后的路径。</para></returns>
    public static string Normalize(string? path)
    {
        if (string.IsNullOrWhiteSpace(path))
        {
            return Root;
        }

        var segments = path.Replace('\\', '/').Split('/', StringSplitOptions.RemoveEmptyEntries);
        return segments.Length == 0 ? Root : Root + string.Join('/', segments);
    }

    /// <summary>
    /// Validates and normalizes an image-relative path, rejecting traversal, control characters, alternate
    /// data streams, over-long paths and excessive depth.
    /// <para>验证并规范化映像相对路径，拒绝上级目录跳转、控制字符、备用数据流、超长路径与过深层级。</para>
    /// </summary>
    /// <param name="path">The untrusted path. <para>不可信路径。</para></param>
    /// <param name="canonical">The canonical path when validation succeeds. <para>验证成功时的规范化路径。</para></param>
    /// <returns><c>true</c> when the path is safe to use. <para>路径可安全使用时返回 <c>true</c>。</para></returns>
    public static bool TryValidate(string? path, out string canonical)
    {
        canonical = Root;
        if (string.IsNullOrWhiteSpace(path) || path.Length > WindowsImageTreeLimits.MaxPathLength)
        {
            return false;
        }

        var segments = path.Replace('\\', '/').Split('/', StringSplitOptions.RemoveEmptyEntries);
        if (segments.Length > WindowsImageTreeLimits.MaxDepth)
        {
            return false;
        }

        foreach (var segment in segments)
        {
            if (segment.Length is 0 or > WindowsImageTreeLimits.MaxNameLength)
            {
                return false;
            }

            if (segment is "." or "..")
            {
                return false;
            }

            foreach (var c in segment)
            {
                if (c < 0x20 || c is ':' or '\0')
                {
                    return false;
                }
            }
        }

        canonical = segments.Length == 0 ? Root : Root + string.Join('/', segments);
        return true;
    }

    /// <summary>Gets the parent directory of a canonical path.<para>获取规范化路径的父目录。</para></summary>
    /// <param name="canonical">A canonical path. <para>规范化路径。</para></param>
    /// <returns>The parent path. <para>父目录路径。</para></returns>
    public static string GetParent(string canonical)
    {
        if (string.IsNullOrEmpty(canonical) || canonical == Root)
        {
            return Root;
        }

        var index = canonical.LastIndexOf('/');
        return index <= 0 ? Root : canonical[..index];
    }

    /// <summary>Gets the last segment of a canonical path.<para>获取规范化路径的最后一段。</para></summary>
    /// <param name="canonical">A canonical path. <para>规范化路径。</para></param>
    /// <returns>The segment name; the root returns <c>"/"</c>. <para>段名；根目录返回 <c>"/"</c>。</para></returns>
    public static string GetName(string canonical)
    {
        if (string.IsNullOrEmpty(canonical) || canonical == Root)
        {
            return Root;
        }

        return canonical[(canonical.LastIndexOf('/') + 1)..];
    }

    /// <summary>Combines a canonical directory with one segment name.<para>把规范化目录与单个段名拼接。</para></summary>
    /// <param name="directory">The canonical directory. <para>规范化目录。</para></param>
    /// <param name="name">The segment name. <para>段名。</para></param>
    /// <returns>The combined canonical path. <para>拼接后的规范化路径。</para></returns>
    public static string Combine(string directory, string name)
    {
        if (string.IsNullOrEmpty(name))
        {
            return Normalize(directory);
        }

        return Normalize(directory) is Root ? Root + name : Normalize(directory) + "/" + name;
    }

    /// <summary>Counts the directory levels below the root.<para>计算根目录以下的层级数。</para></summary>
    /// <param name="canonical">A canonical path. <para>规范化路径。</para></param>
    /// <returns>The depth; the root is zero. <para>深度；根目录为零。</para></returns>
    public static int GetDepth(string canonical)
    {
        if (string.IsNullOrEmpty(canonical) || canonical == Root)
        {
            return 0;
        }

        return canonical.Count(static c => c == '/');
    }

    /// <summary>Whether a canonical path is the directory itself or one of its descendants.<para>判断规范化路径是否为该目录本身或其后代。</para></summary>
    /// <param name="canonical">The candidate path. <para>待判定的路径。</para></param>
    /// <param name="directory">The canonical directory. <para>规范化目录。</para></param>
    /// <returns><c>true</c> when the candidate is inside the directory. <para>候选路径位于该目录内时返回 <c>true</c>。</para></returns>
    public static bool IsSameOrUnder(string canonical, string directory)
    {
        var normalizedDirectory = Normalize(directory);
        var normalizedPath = Normalize(canonical);
        return normalizedPath == normalizedDirectory
            || normalizedDirectory == Root
            || normalizedPath.StartsWith(normalizedDirectory + "/", StringComparison.OrdinalIgnoreCase);
    }
}