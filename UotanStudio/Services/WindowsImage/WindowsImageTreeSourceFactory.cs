using UotanStudio.FileSystem.Fat;
using UotanStudio.FileSystem.Ntfs;
using UotanStudio.WindowsImage.Iso;

namespace UotanStudio.Services.WindowsImage;

/// <summary>
/// Opens a bounded directory source for a FAT/ESP image, an NTFS volume image or a Windows optical image.
/// <para>为 FAT/ESP 镜像、NTFS 卷镜像或 Windows 光盘镜像打开有界目录数据源。</para>
/// </summary>
public static class WindowsImageTreeSourceFactory
{
    /// <summary>
    /// Detects the image format from bounded header probes and returns the matching directory source.
    /// <para>从有界头部探测中识别镜像格式，并返回对应的目录数据源。</para>
    /// </summary>
    /// <param name="imagePath">Path of the image file to browse. <para>要浏览的镜像文件路径。</para></param>
    /// <param name="cancellationToken">The cancellation token. <para>取消令牌。</para></param>
    /// <returns>The opened source; the caller owns it. <para>已打开的数据源；所有权归调用方。</para></returns>
    /// <exception cref="ArgumentException">The path is blank. <para>路径为空白。</para></exception>
    /// <exception cref="FileNotFoundException">The image file does not exist. <para>镜像文件不存在。</para></exception>
    /// <exception cref="InvalidDataException">No supported filesystem was detected. <para>未检测到受支持的文件系统。</para></exception>
    public static Task<IWindowsImageTreeSource> OpenAsync(string imagePath, CancellationToken cancellationToken)
    {
        ArgumentException.ThrowIfNullOrWhiteSpace(imagePath);
        cancellationToken.ThrowIfCancellationRequested();
        if (!File.Exists(imagePath))
        {
            throw new FileNotFoundException("The Windows image file does not exist.", imagePath);
        }

        try
        {
            if (FatParser.IsFatImage(imagePath))
            {
                cancellationToken.ThrowIfCancellationRequested();
                return Task.FromResult<IWindowsImageTreeSource>(new FatImageTreeSource(new FatParser(imagePath)));
            }
        }
        catch (Exception ex) when (ex is not (OperationCanceledException or OutOfMemoryException))
        {
            // A header probe failure only means this is not a FAT image; continue with the other formats.
        }

        cancellationToken.ThrowIfCancellationRequested();
        FileStream? stream = null;
        try
        {
            stream = new FileStream(imagePath, FileMode.Open, FileAccess.Read, FileShare.Read, 4096,
                FileOptions.RandomAccess);
            if (NtfsVolume.Detect(stream))
            {
                return Task.FromResult<IWindowsImageTreeSource>(new NtfsImageTreeSource(NtfsVolume.Open(stream)));
            }

            stream.Position = 0;
            return Task.FromResult<IWindowsImageTreeSource>(
                new WindowsImageIsoTreeSource(WindowsImageFileSystem.Open(stream)));
        }
        catch (InvalidDataException ex)
        {
            stream?.Dispose();
            throw new InvalidDataException(
                "The image is not a supported FAT, NTFS or Windows optical filesystem.", ex);
        }
        catch
        {
            stream?.Dispose();
            throw;
        }
    }
}