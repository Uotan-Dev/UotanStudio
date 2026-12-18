using UotanStudio.Core;

namespace UotanStudio.Firmware.Formats.Gpt;

/// <summary>
/// Carves a validated GPT whole-disk image into the primary GPT table image, one <c>.img</c> per partition and the
/// backup GPT table image, publishing each output atomically and respecting the output budget and overwrite policy.
/// <para>把已校验的 GPT 整盘镜像切分为主 GPT 表镜像、每个分区一份 <c>.img</c> 与备份 GPT 表镜像；
/// 每个产物原子发布，并遵守输出预算与覆盖策略。</para>
/// </summary>
internal static class GptImageCarver
{
    private const int CopyBufferSize = 64 * 1024;

    /// <summary>
    /// Writes all requested regions of a seekable disk image into <paramref name="outputDirectory"/>.
    /// <para>把可定位磁盘镜像的全部请求区域写入 <paramref name="outputDirectory"/>。</para>
    /// </summary>
    /// <param name="sourcePath">Disk image to carve, opened read-only. <para>待切分的磁盘镜像，只读打开。</para></param>
    /// <param name="outputDirectory">Destination directory, created on demand. <para>目标目录，按需创建。</para></param>
    /// <param name="regions">Regions to write in order. <para>按顺序写出的区域。</para></param>
    /// <param name="overwrite">Whether existing output files may be replaced. <para>是否允许替换已有输出文件。</para></param>
    /// <param name="maximumOutputBytes">Total output byte budget. <para>输出总字节预算。</para></param>
    /// <param name="cancellationToken">Cancels between and during region copies. <para>在区域之间与复制中取消。</para></param>
    /// <returns>The written absolute output paths. <para>写出的绝对输出路径。</para></returns>
    /// <exception cref="InvalidDataException">The requested regions exceed the budget or the image is truncated.
    /// <para>请求的区域超出预算或镜像被截断。</para></exception>
    /// <exception cref="OperationCanceledException">Cancellation was requested. <para>请求了取消。</para></exception>
    internal static List<string> WriteFileRegions(string sourcePath, string outputDirectory,
        IReadOnlyList<GptImageRegion> regions, bool overwrite, long maximumOutputBytes, CancellationToken cancellationToken)
    {
        long totalBytes = 0;
        foreach (var region in regions)
        {
            totalBytes = checked(totalBytes + region.ByteLength);
        }

        if (totalBytes > maximumOutputBytes)
        {
            throw new InvalidDataException("Selected GPT images exceed the extraction budget.");
        }

        Directory.CreateDirectory(outputDirectory);
        var written = new List<string>(regions.Count);
        using var source = new FileStream(sourcePath, FileMode.Open, FileAccess.Read, FileShare.Read,
            CopyBufferSize, FileOptions.SequentialScan);
        foreach (var region in regions)
        {
            cancellationToken.ThrowIfCancellationRequested();
            if (region.ByteOffset < 0 || region.ByteLength < 0 || region.ByteOffset > source.Length
                || region.ByteLength > source.Length - region.ByteOffset)
            {
                throw new InvalidDataException($"GPT region '{region.Name}' lies outside the disk image.");
            }

            var target = Path.Combine(outputDirectory, region.Name);
            FileExtraction.WriteAtomic(target, output =>
            {
                source.Position = region.ByteOffset;
                CopyRange(source, output, region.ByteLength, cancellationToken);
            }, overwrite, cancellationToken);
            written.Add(target);
        }

        return written;
    }

    private static void CopyRange(Stream source, Stream output, long length, CancellationToken cancellationToken)
    {
        var buffer = new byte[CopyBufferSize];
        while (length > 0)
        {
            cancellationToken.ThrowIfCancellationRequested();
            var read = source.Read(buffer, 0, (int)Math.Min(buffer.Length, length));
            if (read <= 0)
            {
                throw new EndOfStreamException("The GPT disk image was truncated.");
            }

            output.Write(buffer, 0, read);
            length -= read;
        }
    }
}