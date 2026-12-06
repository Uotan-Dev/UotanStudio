namespace UotanStudio.Services.WindowsImage;

/// <summary>
/// Bounded, cancellable directory enumeration over one opened Windows image filesystem.
/// <para>对已打开的 Windows 镜像文件系统进行有界、可取消的目录枚举。</para>
/// </summary>
public interface IWindowsImageTreeSource : IAsyncDisposable
{
    /// <summary>
    /// Enumerates the direct children of one canonical image-relative directory.
    /// <para>枚举一个规范化映像相对目录下的直接子项。</para>
    /// </summary>
    /// <param name="directoryPath">The canonical directory path. <para>规范化的目录路径。</para></param>
    /// <param name="cancellationToken">The cancellation token. <para>取消令牌。</para></param>
    /// <returns>The validated child entries. <para>验证后的子项条目。</para></returns>
    IAsyncEnumerable<WindowsImageTreeEntry> EnumerateAsync(string directoryPath, CancellationToken cancellationToken);
}