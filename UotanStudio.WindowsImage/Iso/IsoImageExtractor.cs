using System.Buffers;
using UotanStudio.Firmware.Core;

namespace UotanStudio.WindowsImage.Iso;

/// <summary>Extracts files from ISO9660, Joliet, or UDF streams. <para>从 ISO9660、Joliet 或 UDF 流提取文件。</para></summary>
public static class IsoImageExtractor
{
    private const int BufferSize = 1024 * 1024;

    /// <summary>Extracts one image file through bounded, atomic publication. <para>通过有界、原子发布提取一个映像文件。</para></summary>
    /// <param name="fileSystem">An opened ISO/UDF filesystem. <para>已打开的 ISO/UDF 文件系统。</para></param>
    /// <param name="imagePath">An image-relative path; a leading slash is optional. <para>映像相对路径；前导斜杠可选。</para></param>
    /// <param name="outputDirectory">The destination root. <para>目标根目录。</para></param>
    /// <param name="maximumBytes">The maximum bytes to write. <para>最大写出字节数。</para></param>
    /// <param name="overwrite">A value that permits replacing an existing destination. <para>是否允许替换已有目标。</para></param>
    /// <param name="progress">An optional sink for bytes written. <para>接收已写字节数的可选回调。</para></param>
    /// <param name="cancellationToken">Cancels extraction. <para>取消提取。</para></param>
    /// <returns>The number of bytes extracted. <para>已提取的字节数。</para></returns>
    public static async Task<long> ExtractFileAsync(IWindowsImageFileSystem fileSystem, string imagePath, string outputDirectory, long maximumBytes = 64L * 1024 * 1024 * 1024, bool overwrite = true, IProgress<long>? progress = null, CancellationToken cancellationToken = default)
    {
        ArgumentNullException.ThrowIfNull(fileSystem);
        ArgumentOutOfRangeException.ThrowIfNegative(maximumBytes);
        var normalized = NormalizeImagePath(imagePath);
        var destination = FileExtraction.ResolvePath(outputDirectory, normalized[1..]);
        long total = 0;
        await FileExtraction.WriteAtomicAsync(destination, async output =>
        {
            await using var input = fileSystem.OpenRead(normalized);
            if (input.CanSeek && input.Length > maximumBytes) { throw new InvalidDataException("The image file exceeds the configured extraction limit."); }
            var buffer = ArrayPool<byte>.Shared.Rent(BufferSize);
            try
            {
                while (true)
                {
                    cancellationToken.ThrowIfCancellationRequested();
                    var read = await input.ReadAsync(buffer.AsMemory(0, BufferSize), cancellationToken).ConfigureAwait(false);
                    if (read == 0) { break; }
                    if (total > maximumBytes - read) { throw new InvalidDataException("The image file exceeds the configured extraction limit."); }
                    await output.WriteAsync(buffer.AsMemory(0, read), cancellationToken).ConfigureAwait(false);
                    total += read;
                    progress?.Report(total);
                }
            }
            finally { ArrayPool<byte>.Shared.Return(buffer); }
        }, overwrite, cancellationToken).ConfigureAwait(false);
        return total;
    }

    private static string NormalizeImagePath(string path)
    {
        ArgumentException.ThrowIfNullOrWhiteSpace(path);
        var normalized = path.Replace(Path.DirectorySeparatorChar, '/').Replace(Path.AltDirectorySeparatorChar, '/');
        if (!normalized.StartsWith('/')) { normalized = "/" + normalized; }
        var segments = normalized[1..].Split('/');
        if (segments.Length == 0 || segments.Any(segment => segment is "" or "." or ".." || segment.Contains(':') || segment.IndexOf((char)0) >= 0))
        {
            throw new InvalidDataException("The image-relative path is unsafe.");
        }
        return normalized;
    }
}
