using UotanStudio.Core;

namespace UotanStudio.Firmware.Formats.Amlogic;

/// <summary>
/// One item info record of an AMLogic ampack image as reported by <see cref="AmlogicImageReader"/>.
/// <para><see cref="AmlogicImageReader"/> 上报的单条 AMLogic ampack 镜像条目信息记录。</para>
/// </summary>
public sealed class AmlogicImageEntry
{
    /// <summary>Declared item identifier.<para>声明的条目标识。</para></summary>
    /// <value>The identifier stored in the record.<para>记录中存储的标识。</para></value>
    public required int Id { get; init; }

    /// <summary>Stable identity name in <c>sub.main</c> form.<para>形如 <c>sub.main</c> 的稳定身份名。</para></summary>
    /// <value>The sub type, a dot, then the main type.<para>子类型、点号，然后是主类型。</para></value>
    public required string Name { get; init; }

    /// <summary>Main type name, for example <c>PARTITION</c>, <c>USB</c> or <c>VERIFY</c>.
    /// <para>主类型名，例如 <c>PARTITION</c>、<c>USB</c> 或 <c>VERIFY</c>。</para></summary>
    /// <value>The main type as stored.<para>落盘的主类型。</para></value>
    public required string MainType { get; init; }

    /// <summary>Sub type name, typically the partition or boot-component name.
    /// <para>子类型名，通常是分区名或引导组件名。</para></summary>
    /// <value>The sub type as stored.<para>落盘的子类型。</para></value>
    public required string SubType { get; init; }

    /// <summary>Declared file type: <c>0</c> normal, <c>0xFE</c> sparse, <c>0x1FE</c> UBI or <c>0x2FE</c> UBIFS.
    /// <para>声明的文件类型：<c>0</c> 普通、<c>0xFE</c> 稀疏、<c>0x1FE</c> UBI 或 <c>0x2FE</c> UBIFS。</para></summary>
    /// <value>The file type stored in the record.<para>记录中存储的文件类型。</para></value>
    public required uint FileType { get; init; }

    /// <summary>Byte offset of this entry's data inside the image.<para>该条目数据在镜像内的字节偏移。</para></summary>
    /// <value>The <c>offsetInImage</c> field of the record.<para>记录的 <c>offsetInImage</c> 字段。</para></value>
    public required long Offset { get; init; }

    /// <summary>Entry data size in bytes.<para>条目数据的字节大小。</para></summary>
    /// <value>The <c>itemSz</c> field of the record.<para>记录的 <c>itemSz</c> 字段。</para></value>
    public required long SizeBytes { get; init; }

    /// <summary>Whether this entry is the 48-byte SHA-1 VERIFY record itself.
    /// <para>该条目本身是否为 48 字节的 SHA-1 VERIFY 记录。</para></summary>
    /// <value><see langword="true"/> when the main type is <c>VERIFY</c>, decided solely by the main type.
    /// <para>主类型为 <c>VERIFY</c> 时为 <see langword="true"/>，仅由主类型判定。</para></value>
    public required bool IsVerify { get; init; }

    /// <summary>Raw verify flag as stored in the record.<para>记录中存储的原始校验标记。</para></summary>
    /// <value>
    /// For a v2 image a non-zero value marks the payload item that owns the following SHA-1 record; the
    /// VERIFY record itself stores <c>0</c>. For a v1 image the VERIFY record stores <c>1</c> and payload
    /// items store <c>0</c>. It never decides <see cref="IsVerify"/>.
    /// <para>v2 镜像中非零值标记拥有后继 SHA-1 记录的负载条目，VERIFY 记录自身存 <c>0</c>；v1 镜像中
    /// VERIFY 记录存 <c>1</c>，负载条目存 <c>0</c>。它绝不用于判定 <see cref="IsVerify"/>。</para>
    /// </value>
    public required uint VerifyFlag { get; init; }

    /// <summary>Whether a SHA-1 VERIFY record with the same sub type exists for this payload item.
    /// <para>是否存在同子类型的 SHA-1 VERIFY 记录覆盖该负载条目。</para></summary>
    /// <value>
    /// <see langword="true"/> when the image carries a VERIFY record whose sub type equals this entry's sub
    /// type; always <see langword="false"/> on a VERIFY record itself.
    /// <para>镜像中存在子类型等于该条目子类型的 VERIFY 记录时为 <see langword="true"/>；VERIFY 记录自身恒为
    /// <see langword="false"/>。</para>
    /// </value>
    public required bool HasVerifyRecord { get; init; }

    /// <summary>Whether this entry reuses another entry's data instead of owning its own bytes.
    /// <para>该条目是否复用其他条目的数据而非拥有自己的字节。</para></summary>
    /// <value>The backup marker stored in the record.<para>记录中存储的备份标记。</para></value>
    public required bool IsBackup { get; init; }

    /// <summary>Identifier of the entry whose data this backup reuses; <c>0</c> when not a backup.
    /// <para>该备份复用的条目标识；不是备份时为 <c>0</c>。</para></summary>
    /// <value>The backup identifier stored in the record.<para>记录中存储的备份标识。</para></value>
    public required int BackupItemId { get; init; }
}

/// <summary>
/// Header facts and item records of an AMLogic ampack image, read without touching item data and without
/// verifying the whole-image CRC-32.
/// <para>AMLogic ampack 镜像的头部事实与条目记录；读取时不接触条目数据，也不校验整镜像 CRC-32。</para>
/// </summary>
public sealed class AmlogicImageDescriptor
{
    /// <summary>Header generation of the image.<para>镜像的头部版本。</para></summary>
    /// <value><see cref="AmlogicImageVersion.V1"/> or <see cref="AmlogicImageVersion.V2"/>.
    /// <para><see cref="AmlogicImageVersion.V1"/> 或 <see cref="AmlogicImageVersion.V2"/>。</para></value>
    public required AmlogicImageVersion Version { get; init; }

    /// <summary>Item data alignment declared by the header.<para>头部声明的条目数据对齐。</para></summary>
    /// <value>A non-zero multiple of four; Amlogic's own packer uses <c>4</c> for v1 and <c>8</c> for v2.
    /// <para>非零的 4 的倍数；Amlogic 官方打包器对 v1 使用 <c>4</c>，对 v2 使用 <c>8</c>。</para></value>
    public required uint Alignment { get; init; }

    /// <summary>CRC-32 stored in the header, covering bytes <c>[4, EOF)</c> with register seed
    /// <c>0xFFFFFFFF</c> and no final XOR.<para>头部存储的 CRC-32，覆盖 <c>[4, EOF)</c> 字节，寄存器初值
    /// <c>0xFFFFFFFF</c> 且无最终异或。</para></summary>
    /// <value>The recorded value; callers that need proof of integrity must recompute it.
    /// <para>记录值；需要完整性证明的调用方必须自行重算。</para></value>
    public required uint Crc32 { get; init; }

    /// <summary>Actual image file length in bytes.<para>镜像文件的实际字节长度。</para></summary>
    /// <value>The length of the file that was read.<para>被读取文件的长度。</para></value>
    public required long Length { get; init; }

    /// <summary>Item records in on-disk order, including VERIFY and backup records.
    /// <para>按落盘顺序排列的条目记录，包含 VERIFY 与备份记录。</para></summary>
    /// <value>The item records; never <see langword="null"/>.<para>条目记录；绝不为 <see langword="null"/>。</para></value>
    public required IReadOnlyList<AmlogicImageEntry> Entries { get; init; }
}

/// <summary>
/// Public, bounded reader for AMLogic ampack images, shared with the device-communication layer.
/// <para>供设备通信层复用的 AMLogic ampack 镜像公共有界读取器。</para>
/// </summary>
public sealed class AmlogicImageReader
{
    /// <summary>Reads the header and item table of an AMLogic ampack image.
    /// <para>读取 AMLogic ampack 镜像的头部与条目表。</para>
    /// </summary>
    /// <param name="path">
    /// Path of the image to read; the file is opened for shared reading and never modified.
    /// <para>要读取的镜像路径；文件以共享读方式打开且绝不修改。</para>
    /// </param>
    /// <param name="ct">
    /// Cancels the read; a canceled read surfaces as <see cref="OperationCanceledException"/>.
    /// <para>取消读取；取消时以 <see cref="OperationCanceledException"/> 呈现。</para>
    /// </param>
    /// <returns>
    /// The parsed header facts and item records in on-disk order.
    /// <para>解析出的头部事实与按落盘顺序排列的条目记录。</para>
    /// </returns>
    /// <exception cref="ArgumentException"><paramref name="path"/> is blank.<para><paramref name="path"/> 为空白。</para></exception>
    /// <exception cref="FileNotFoundException"><paramref name="path"/> does not exist.<para><paramref name="path"/> 不存在。</para></exception>
    /// <exception cref="InvalidDataException">
    /// The file is not an AMLogic ampack image, its version, alignment or item count is outside the limits, its
    /// item table overflows the file, or an item name is unsafe.
    /// <para>文件不是 AMLogic ampack 镜像、版本/对齐/条目数越限、条目表超出文件，或条目名不安全。</para>
    /// </exception>
    /// <exception cref="OperationCanceledException"><paramref name="ct"/> is signaled.<para><paramref name="ct"/> 被触发。</para></exception>
    public static async Task<AmlogicImageDescriptor> ReadAsync(string path, CancellationToken ct = default)
    {
        ArgumentException.ThrowIfNullOrWhiteSpace(path);
        var image = await AmlogicImageParser.ParseAsync(path, ct).ConfigureAwait(false);
        var entries = new AmlogicImageEntry[image.Items.Count];
        for (var index = 0; index < entries.Length; index++)
        {
            var item = image.Items[index];
            entries[index] = new AmlogicImageEntry
            {
                Id = item.Id,
                Name = item.Name,
                MainType = item.MainType,
                SubType = item.SubType,
                FileType = item.FileType,
                Offset = item.Offset,
                SizeBytes = item.Size,
                IsVerify = item.IsVerify,
                VerifyFlag = item.VerifyFlag,
                HasVerifyRecord = item.HasVerifyRecord,
                IsBackup = item.IsBackup,
                BackupItemId = item.BackupId,
            };
        }

        return new AmlogicImageDescriptor
        {
            Version = image.Version,
            Alignment = image.Alignment,
            Crc32 = image.Crc32,
            Length = image.Length,
            Entries = entries,
        };
    }

    /// <summary>
    /// Verifies a complete AMLogic ampack image and reports the outcome instead of throwing for data or
    /// integrity failures: the declared length, every item's range, payload alignment, item overlap, the
    /// whole-image CRC-32 and, on request, every SHA-1 VERIFY record.
    /// <para>校验完整的 AMLogic ampack 镜像，并对数据或完整性失败以结果回报而不是抛出：声明长度、每条目范围、
    /// 负载对齐、条目重叠、整镜像 CRC-32，以及按要求校验每条 SHA-1 VERIFY 记录。</para>
    /// </summary>
    /// <param name="path">
    /// Path of the image to verify; the file is opened for shared reading and never modified.
    /// <para>要校验的镜像路径；文件以共享读方式打开且绝不修改。</para>
    /// </param>
    /// <param name="verifyHashes">
    /// Whether every 48-byte VERIFY record must match its payload bytes; <see langword="false"/> checks
    /// only the container geometry and CRC-32. Defaults to <see langword="true"/>.
    /// <para>是否要求每条 48 字节 VERIFY 记录与其负载字节一致；<see langword="false"/> 只检查容器几何与
    /// CRC-32。默认值为 <see langword="true"/>。</para>
    /// </param>
    /// <param name="ct">
    /// Cancels the passes; a canceled verification surfaces as <see cref="OperationCanceledException"/>.
    /// <para>取消各遍处理；取消时以 <see cref="OperationCanceledException"/> 呈现。</para>
    /// </param>
    /// <returns>
    /// A successful result naming the version and verified item count, or a failed result whose summary is
    /// the integrity or parse failure message. Data, CRC and SHA-1 failures never throw.
    /// <para>成功结果注明版本与被校验条目数；失败结果的摘要为完整性或解析失败信息。数据、CRC 与 SHA-1
    /// 失败绝不抛出。</para>
    /// </returns>
    /// <exception cref="ArgumentException"><paramref name="path"/> is blank.<para><paramref name="path"/> 为空白。</para></exception>
    /// <exception cref="OperationCanceledException"><paramref name="ct"/> is signaled.<para><paramref name="ct"/> 被触发。</para></exception>
    public static async Task<FirmwareOpResult> VerifyAsync(string path, bool verifyHashes = true,
        CancellationToken ct = default)
    {
        ArgumentException.ThrowIfNullOrWhiteSpace(path);
        try
        {
            var image = await AmlogicImageParser.ParseAsync(path, ct).ConfigureAwait(false);
            await AmlogicImageParser.VerifyAsync(path, image, verifyHashes, ct).ConfigureAwait(false);
            var hashSummary = verifyHashes ? " and VERIFY SHA-1 records" : string.Empty;
            return FirmwareOpResult.Ok(
                $"AMLogic ampack v{(uint)image.Version} CRC{hashSummary} verified for {image.Items.Count} items.");
        }
        catch (OperationCanceledException)
        {
            throw;
        }
        catch (Exception ex) when (ex is InvalidDataException or IOException or UnauthorizedAccessException)
        {
            return FirmwareOpResult.Fail(ex.Message);
        }
    }
}