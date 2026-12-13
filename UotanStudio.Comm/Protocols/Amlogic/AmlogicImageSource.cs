using UotanStudio.Firmware.Formats.Amlogic;

namespace UotanStudio.Comm.Protocols.Amlogic;

/// <summary>
/// One entry of an Amlogic ampack image as the flash plan consumes it.
/// <para>烧录计划所消费的一个 Amlogic ampack 镜像条目。</para>
/// </summary>
/// <param name="Id">Declared item identifier, used to resolve a backup to the entry it reuses.
/// <para>声明的条目标识，用于把备份解析到它所复用的条目。</para></param>
/// <param name="Name">Identity name, <c>sub.main</c>. <para>身份名，格式为 <c>sub.main</c>。</para></param>
/// <param name="MainType">Main type such as <c>USB</c>, <c>PARTITION</c> or <c>VERIFY</c>.
/// <para>主类型，例如 <c>USB</c>、<c>PARTITION</c> 或 <c>VERIFY</c>。</para></param>
/// <param name="SubType">Sub type, which is the partition or stage name. <para>子类型，即分区或阶段名。</para></param>
/// <param name="FileType">File-type word: <c>0</c> plain, <c>0xFE</c> Android sparse, <c>0x1FE</c> UBI or <c>0x2FE</c> UBIFS.
/// <para>文件类型字：<c>0</c> 普通、<c>0xFE</c> Android 稀疏、<c>0x1FE</c> UBI 或 <c>0x2FE</c> UBIFS。</para></param>
/// <param name="Offset">Absolute byte offset of the payload inside the image. <para>负载在镜像内的绝对字节偏移。</para></param>
/// <param name="SizeBytes">Payload byte count. <para>负载字节数。</para></param>
/// <param name="IsVerify">Whether the entry is a <c>VERIFY</c> record. <para>该条目是否为 <c>VERIFY</c> 记录。</para></param>
/// <param name="IsBackup">Whether the record reuses another entry data. <para>该记录是否复用其他条目的数据。</para></param>
/// <param name="BackupId">Identifier of the entry a backup reuses, or <c>-1</c> when it is not a backup.
/// <para>备份所复用条目的标识；不是备份时为 <c>-1</c>。</para></param>
internal sealed record AmlogicImageItem(int Id, string Name, string MainType, string SubType, uint FileType,
    long Offset, long SizeBytes, bool IsVerify, bool IsBackup, int BackupId);

/// <summary>
/// Header and item table of one ampack image, read through this project's single image seam.
/// <para>一个 ampack 镜像的头部与条目表，经本项目唯一的镜像缝隙读取。</para>
/// </summary>
/// <param name="Version">Header generation, <c>1</c> or <c>2</c>. <para>头部版本，<c>1</c> 或 <c>2</c>。</para></param>
/// <param name="Alignment">Item alignment in bytes, a non-zero multiple of four.
/// <para>条目对齐字节数，非零且为 4 的倍数。</para></param>
/// <param name="Crc32">Stored CRC-32 of the image. <para>镜像中存储的 CRC-32。</para></param>
/// <param name="Length">Image length in bytes. <para>镜像字节长度。</para></param>
/// <param name="Entries">Item table in image order. <para>按镜像顺序排列的条目表。</para></param>
internal sealed record AmlogicImageSummary(uint Version, uint Alignment, uint Crc32, long Length,
    IReadOnlyList<AmlogicImageItem> Entries);

/// <summary>
/// The single seam between the Amlogic flash plan and the ampack container format. The header and item table are
/// read by the firmware library's bounded reader, and the whole-image CRC-32 is checked here before a flash run;
/// this adapter only projects what those calls report, so no second parser exists in the device layer.
/// <para>烧录计划与 ampack 容器格式之间的唯一缝隙。头部与条目表由固件库的有界读取器读取，整镜像 CRC-32 在烧录运行前
/// 由本适配器校验；它只投影这些调用的结果，因此设备层不存在第二份解析器。</para>
/// </summary>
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