using UotanStudio.Firmware.Formats.Amlogic;

namespace UotanStudio.Comm.Protocols.Amlogic;

internal sealed record AmlogicImageItem(int Id, string Name, string MainType, string SubType, uint FileType,
    long Offset, long SizeBytes, bool IsVerify, bool IsBackup, int BackupId);

internal sealed record AmlogicImageSummary(uint Version, uint Alignment, uint Crc32, long Length,
    IReadOnlyList<AmlogicImageItem> Entries);

internal static class AmlogicImageSource
{
    /// <summary>
    /// Reads one ampack image's header and item table.
    /// <para>读取一个 ampack 镜像的头部与条目表。</para>
    /// </summary>
    /// <param name="path">Path of the image. <para>镜像路径。</para></param>
    /// <param name="cancellationToken">Cancels the read. <para>取消本次读取。</para></param>
    /// <returns>The projected summary. <para>投影后的摘要。</para></returns>
    /// <exception cref="FileNotFoundException">The image does not exist. <para>镜像不存在。</para></exception>
    /// <exception cref="InvalidDataException">The reader rejected the container. <para>读取器拒绝了该容器。</para></exception>
    public static async Task<AmlogicImageSummary> ReadAsync(string path, CancellationToken cancellationToken)
    {
        var descriptor = await AmlogicImageReader.ReadAsync(path, cancellationToken).ConfigureAwait(false);
        var entries = new AmlogicImageItem[descriptor.Entries.Count];
        for (var index = 0; index < entries.Length; index++)
        {
            var entry = descriptor.Entries[index];
            entries[index] = new AmlogicImageItem(entry.Id, entry.Name, entry.MainType, entry.SubType, entry.FileType,
                entry.Offset, entry.SizeBytes, entry.IsVerify, entry.IsBackup,
                entry.IsBackup ? entry.BackupItemId : -1);
        }

        return new AmlogicImageSummary((uint)descriptor.Version, descriptor.Alignment, descriptor.Crc32,
            descriptor.Length, entries);
    }

    /// <summary>
    /// Verifies the whole image through the firmware library: container geometry, every item range and alignment,
    /// item overlap and the whole-image CRC-32, so a corrupted image is refused before a flash run writes anything.
    /// <para>经固件库校验整个镜像：容器几何、每个条目范围与对齐、条目重叠以及整镜像 CRC-32，使损坏镜像在烧录写入任何内容之前被拒绝。</para>
    /// </summary>
    /// <param name="path">Path of the image. <para>镜像路径。</para></param>
    /// <param name="cancellationToken">Cancels the pass. <para>取消本次校验。</para></param>
    /// <returns>A task that completes when the image verified. <para>镜像校验通过后完成的任务。</para></returns>
    /// <exception cref="InvalidDataException">The image is truncated or corrupted. <para>镜像被截断或损坏。</para></exception>
    /// <exception cref="OperationCanceledException">The token was canceled. <para>令牌被取消。</para></exception>
    public static async Task VerifyAsync(string path, CancellationToken cancellationToken)
    {
        var result = await AmlogicImageReader.VerifyAsync(path, verifyHashes: false, cancellationToken)
            .ConfigureAwait(false);
        if (!result.Success)
        {
            throw new InvalidDataException(
                $"The Amlogic image '{path}' failed verification: {result.Summary}");
        }
    }
}