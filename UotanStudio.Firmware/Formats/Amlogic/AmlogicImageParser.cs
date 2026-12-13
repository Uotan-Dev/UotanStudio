using System.Buffers;
using System.Buffers.Binary;
using System.Security.Cryptography;
using System.Text;
using UotanStudio.Core;
using UotanStudio.Diagnostics;
using UotanStudio.Hash.Crc32Register;
using UotanStudio.Hash.Digests;

namespace UotanStudio.Firmware.Formats.Amlogic;

/// <summary>
/// On-disk field offsets and size limits of the AMLogic ampack container, taken from Amlogic's own
/// <c>image_packer</c> sources. Both header generations share one field order; only the item type-name
/// width differs (32 bytes for v1, 256 bytes for v2).
/// <para>AMLogic ampack 容器的落盘字段偏移与大小限制，取自 Amlogic 官方 <c>image_packer</c> 源码。
/// 两代头部共用同一字段顺序，只有条目类型名宽度不同（v1 为 32 字节，v2 为 256 字节）。</para>
/// </summary>
internal static class AmlogicImageLayout
{
    /// <summary>The magic word stored at byte offset 8.<para>存放于偏移 8 字节处的魔数。</para></summary>
    internal const uint Magic = 0x27B51956;

    /// <summary>Size of the fixed image header; identical for v1 and v2.<para>固定镜像头部大小；v1 与 v2 相同。</para></summary>
    internal const int HeaderSize = 64;

    /// <summary>Byte offset of the first item info record, directly after the header.
    /// <para>首条条目信息记录的字节偏移，紧随头部之后。</para></summary>
    internal const int ItemTableOffset = HeaderSize;

    /// <summary>Size of one v1 item info record.<para>单条 v1 条目信息记录的大小。</para></summary>
    internal const int ItemRecordSizeV1 = 128;

    /// <summary>Size of one v2 item info record.<para>单条 v2 条目信息记录的大小。</para></summary>
    internal const int ItemRecordSizeV2 = 576;

    /// <summary>Type-name capacity of a v1 record.<para>v1 记录的类型名容量。</para></summary>
    internal const int TypeLengthV1 = 32;

    /// <summary>Type-name capacity of a v2 record.<para>v2 记录的类型名容量。</para></summary>
    internal const int TypeLengthV2 = 256;

    /// <summary>Offset of the CRC-32 field inside the image header.<para>镜像头部内 CRC-32 字段的偏移。</para></summary>
    internal const int HeaderCrcOffset = 0;

    /// <summary>Offset of the version field inside the image header.<para>镜像头部内版本字段的偏移。</para></summary>
    internal const int HeaderVersionOffset = 4;

    /// <summary>Offset of the magic field inside the image header.<para>镜像头部内魔数字段的偏移。</para></summary>
    internal const int HeaderMagicOffset = 8;

    /// <summary>Offset of the declared image length inside the image header.<para>镜像头部内声明镜像长度的偏移。</para></summary>
    internal const int HeaderLengthOffset = 12;

    /// <summary>Offset of the item alignment inside the image header.<para>镜像头部内条目对齐的偏移。</para></summary>
    internal const int HeaderAlignmentOffset = 20;

    /// <summary>Offset of the item count inside the image header.<para>镜像头部内条目数的偏移。</para></summary>
    internal const int HeaderItemCountOffset = 24;

    /// <summary>The CRC-32 register seed and the first byte covered by the checksum; the four CRC bytes
    /// themselves are excluded.<para>CRC-32 寄存器初值与校验覆盖的首字节；四个 CRC 字节本身不参与。</para></summary>
    internal const uint CrcSeed = uint.MaxValue;

    /// <summary>First byte covered by the image CRC-32, counted from the start of the image.
    /// <para>镜像 CRC-32 覆盖的首字节，从镜像起始处计算。</para></summary>
    internal const int CrcCoveredOffset = 4;

    /// <summary>Item info field: identifier.<para>条目信息字段：标识。</para></summary>
    internal const int ItemIdOffset = 0;

    /// <summary>Item info field: file type (0 normal, 0xFE sparse, 0x1FE UBI, 0x2FE UBIFS).
    /// <para>条目信息字段：文件类型（0 普通、0xFE 稀疏、0x1FE UBI、0x2FE UBIFS）。</para></summary>
    internal const int ItemFileTypeOffset = 4;

    /// <summary>Item info field: read cursor inside the item, zero in a freshly packed image.
    /// <para>条目信息字段：条目内读取游标，新打包的镜像中为 0。</para></summary>
    internal const int ItemCurrentOffsetOffset = 8;

    /// <summary>Item info field: byte offset of the item data inside the image.
    /// <para>条目信息字段：条目数据在镜像内的字节偏移。</para></summary>
    internal const int ItemOffsetOffset = 16;

    /// <summary>Item info field: item data size in bytes.<para>条目信息字段：条目数据的字节大小。</para></summary>
    internal const int ItemSizeOffset = 24;

    /// <summary>Item info field: main type name.<para>条目信息字段：主类型名。</para></summary>
    internal const int ItemMainTypeOffset = 32;

    /// <summary>Item info field: verify flag.<para>条目信息字段：校验标记。</para></summary>
    internal const int ItemVerifyOffsetV1 = 96;

    /// <summary>Item info field: verify flag.<para>条目信息字段：校验标记。</para></summary>
    internal const int ItemVerifyOffsetV2 = 544;

    /// <summary>Item info field: backup marker.<para>条目信息字段：备份标记。</para></summary>
    internal const int ItemIsBackupOffsetV1 = 100;

    /// <summary>Item info field: backup marker.<para>条目信息字段：备份标记。</para></summary>
    internal const int ItemIsBackupOffsetV2 = 548;

    /// <summary>Item info field: identifier of the item whose data this backup reuses.
    /// <para>条目信息字段：该备份复用其数据的条目标识。</para></summary>
    internal const int ItemBackupIdOffsetV1 = 102;

    /// <summary>Item info field: identifier of the item whose data this backup reuses.
    /// <para>条目信息字段：该备份复用其数据的条目标识。</para></summary>
    internal const int ItemBackupIdOffsetV2 = 550;

    /// <summary>Size in bytes of one SHA-1 VERIFY record payload.<para>单条 SHA-1 VERIFY 记录负载的字节大小。</para></summary>
    internal const int VerifyRecordSize = 48;

    /// <summary>Upper bound on the payload size of one item; a larger declared size is rejected as untrusted input.
    /// <para>单个条目负载大小的上限；更大的声明值按不可信输入拒绝。</para></summary>
    internal const long MaximumItemBytes = 16L * 1024 * 1024 * 1024;

    /// <summary>Upper bound on the item count declared by a header.<para>头部可声明条目数的上限。</para></summary>
    internal const int MaximumItems = 65_536;

    /// <summary>Upper bound on the accepted item alignment; the reference packer accepts any multiple of four.
    /// <para>可接受条目对齐的上限；参考打包器接受任意 4 的倍数。</para></summary>
    internal const uint MaximumAlignment = 4096;

    /// <summary>Returns the item info record size of a header generation.
    /// <para>返回某代头部的条目信息记录大小。</para></summary>
    /// <param name="version">Header generation.<para>头部版本。</para></param>
    /// <returns>The record size in bytes.<para>记录的字节大小。</para></returns>
    internal static int GetItemRecordSize(AmlogicImageVersion version)
        => version == AmlogicImageVersion.V1 ? ItemRecordSizeV1 : ItemRecordSizeV2;

    /// <summary>Returns the type-name capacity of a header generation.
    /// <para>返回某代头部的类型名容量。</para></summary>
    /// <param name="version">Header generation.<para>头部版本。</para></param>
    /// <returns>The capacity in bytes.<para>容量的字节数。</para></returns>
    internal static int GetTypeLength(AmlogicImageVersion version)
        => version == AmlogicImageVersion.V1 ? TypeLengthV1 : TypeLengthV2;

    /// <summary>Returns the verify-flag field offset of a header generation.
    /// <para>返回某代头部的校验标记字段偏移。</para></summary>
    /// <param name="version">Header generation.<para>头部版本。</para></param>
    /// <returns>The byte offset inside one record.<para>单条记录内的字节偏移。</para></returns>
    internal static int GetVerifyOffset(AmlogicImageVersion version)
        => version == AmlogicImageVersion.V1 ? ItemVerifyOffsetV1 : ItemVerifyOffsetV2;

    /// <summary>Returns the backup-marker field offset of a header generation.
    /// <para>返回某代头部的备份标记字段偏移。</para></summary>
    /// <param name="version">Header generation.<para>头部版本。</para></param>
    /// <returns>The byte offset inside one record.<para>单条记录内的字节偏移。</para></returns>
    internal static int GetIsBackupOffset(AmlogicImageVersion version)
        => version == AmlogicImageVersion.V1 ? ItemIsBackupOffsetV1 : ItemIsBackupOffsetV2;

    /// <summary>Returns the backup-identifier field offset of a header generation.
    /// <para>返回某代头部的备份标识字段偏移。</para></summary>
    /// <param name="version">Header generation.<para>头部版本。</para></param>
    /// <returns>The byte offset inside one record.<para>单条记录内的字节偏移。</para></returns>
    internal static int GetBackupIdOffset(AmlogicImageVersion version)
        => version == AmlogicImageVersion.V1 ? ItemBackupIdOffsetV1 : ItemBackupIdOffsetV2;

    /// <summary>Returns the default item alignment of a header generation.
    /// <para>返回某代头部的默认条目对齐。</para></summary>
    /// <param name="version">Header generation.<para>头部版本。</para></param>
    /// <returns><c>4</c> for v1 and <c>8</c> for v2.<para>v1 为 <c>4</c>，v2 为 <c>8</c>。</para></returns>
    internal static uint GetDefaultAlignment(AmlogicImageVersion version)
        => version == AmlogicImageVersion.V1 ? 4u : 8u;

    /// <summary>Rounds a byte position up to the item alignment.<para>把字节位置向上取整到条目对齐。</para></summary>
    /// <param name="value">Byte position to round.<para>待取整的字节位置。</para></param>
    /// <param name="alignment">Item alignment, a non-zero multiple of four.<para>条目对齐，非零且为 4 的倍数。</para></param>
    /// <returns>The aligned position, never smaller than <paramref name="value"/>.
    /// <para>对齐后的位置，绝不小于 <paramref name="value"/>。</para></returns>
    internal static long Align(long value, uint alignment) => checked((value + alignment - 1) / alignment * alignment);
}

/// <summary>
/// One verified item info record of a parsed AMLogic ampack image, including the identity and geometry
/// facts the metadata reader and the public reader report.
/// <para>解析出的 AMLogic ampack 镜像中的单条条目信息记录，包含元数据读取器与公共读取器上报的身份与几何事实。</para>
/// </summary>
internal sealed class AmlogicItem
{
    /// <summary>Declared item identifier.<para>声明的条目标识。</para></summary>
    internal required int Id { get; init; }

    /// <summary>Declared file type: <c>0</c> normal, <c>0xFE</c> sparse, <c>0x1FE</c> UBI, <c>0x2FE</c> UBIFS.
    /// <para>声明的文件类型：<c>0</c> 普通、<c>0xFE</c> 稀疏、<c>0x1FE</c> UBI、<c>0x2FE</c> UBIFS。</para></summary>
    internal required uint FileType { get; init; }

    /// <summary>Declared read cursor inside the item; zero in a freshly packed image.
    /// <para>声明的条目内读取游标；新打包的镜像中为 0。</para></summary>
    internal required ulong CurrentOffset { get; init; }

    /// <summary>Byte offset of the item data inside the image.<para>条目数据在镜像内的字节偏移。</para></summary>
    internal required long Offset { get; init; }

    /// <summary>Item data size in bytes.<para>条目数据的字节大小。</para></summary>
    internal required long Size { get; init; }

    /// <summary>Main type name as stored.<para>落盘的主类型名。</para></summary>
    internal required string MainType { get; init; }

    /// <summary>Sub type name as stored.<para>落盘的子类型名。</para></summary>
    internal required string SubType { get; init; }

    /// <summary>Raw verify flag; in v2 a non-zero value marks a payload item that owns a SHA-1 record.
    /// <para>原始校验标记；v2 中非零值标记该负载条目拥有 SHA-1 记录。</para></summary>
    internal required uint VerifyFlag { get; init; }

    /// <summary>Whether the record reuses another item's data.<para>该记录是否复用其他条目的数据。</para></summary>
    internal required bool IsBackup { get; init; }

    /// <summary>Identifier of the reused item; <c>0</c> when the record is not a backup.
    /// <para>被复用条目的标识；不是备份时为 <c>0</c>。</para></summary>
    internal required ushort BackupId { get; init; }

    /// <summary>Whether this record is the SHA-1 VERIFY record itself, decided solely by the main type.
    /// <para>该记录本身是否 SHA-1 VERIFY 记录，仅由主类型判定。</para></summary>
    internal bool IsVerify => MainType.Equals("VERIFY", StringComparison.OrdinalIgnoreCase);

    /// <summary>Whether a VERIFY record with the same sub type exists for this payload item.
    /// <para>是否存在同子类型的 VERIFY 记录覆盖该负载条目。</para></summary>
    internal bool HasVerifyRecord { get; set; }

    /// <summary>Stable display and file identity: <c>sub.main</c>.<para>稳定的显示与文件身份：<c>sub.main</c>。</para></summary>
    internal string Name => $"{SubType}.{MainType}";
}

/// <summary>Header facts of a parsed AMLogic ampack image without any item data read.
/// <para>解析出的 AMLogic ampack 镜像头部事实，未读取任何条目数据。</para></summary>
internal sealed class AmlogicImage
{
    /// <summary>Header generation.<para>头部版本。</para></summary>
    internal required AmlogicImageVersion Version { get; init; }

    /// <summary>Stored CRC-32 value covering bytes <c>[4, EOF)</c>.<para>覆盖 <c>[4, EOF)</c> 字节的已存 CRC-32 值。</para></summary>
    internal required uint Crc32 { get; init; }

    /// <summary>Declared total image length.<para>声明的镜像总长度。</para></summary>
    internal required ulong DeclaredSize { get; init; }

    /// <summary>Item data alignment.<para>条目数据对齐。</para></summary>
    internal required uint Alignment { get; init; }

    /// <summary>Parsed item records in on-disk order.<para>按落盘顺序解析出的条目记录。</para></summary>
    internal required IReadOnlyList<AmlogicItem> Items { get; init; }

    /// <summary>Actual file length.<para>实际文件长度。</para></summary>
    internal required long Length { get; init; }

    /// <summary>Byte offset where the item data area starts.<para>条目数据区的起始字节偏移。</para></summary>
    internal long ItemTableEnd => AmlogicImageLayout.ItemTableOffset + (long)Items.Count * AmlogicImageLayout.GetItemRecordSize(Version);
}

/// <summary>
/// Shared, bounded parser and validator for AMLogic ampack images; both the format handler and the
/// public <see cref="AmlogicImageReader"/> consume it so the byte conventions live in exactly one place.
/// <para>AMLogic ampack 镜像的共享有界解析器与校验器；格式处理器与公共 <see cref="AmlogicImageReader"/> 都消费它，
/// 使字节约定只存在于一处。</para>
/// </summary>
internal static class AmlogicImageParser
{
    /// <summary>Parses the header and item table of an image without touching item data.
    /// <para>解析镜像的头部与条目表，不接触条目数据。</para></summary>
    /// <param name="path">Image path.<para>镜像路径。</para></param>
    /// <param name="cancellationToken">Cancels the read.<para>取消读取。</para></param>
    /// <returns>The parsed header facts and item records.<para>解析出的头部事实与条目记录。</para></returns>
    /// <exception cref="InvalidDataException">The file is too small, the magic or version is unknown, the
    /// alignment or item count is outside the limits, the table overflows the file, or an item name is invalid.
    /// <para>文件过小、魔数或版本未知、对齐或条目数越限、条目表超出文件，或条目名非法。</para></exception>
    /// <exception cref="OperationCanceledException">The token is signaled.<para>令牌被触发。</para></exception>
    internal static async Task<AmlogicImage> ParseAsync(string path, CancellationToken cancellationToken)
    {
        await using var stream = new FileStream(path, FileMode.Open, FileAccess.Read, FileShare.Read,
            64 * 1024, FileOptions.Asynchronous | FileOptions.RandomAccess);
        return await ParseStreamAsync(stream, cancellationToken).ConfigureAwait(false);
    }

    /// <summary>Parses the header and item table synchronously, for synchronous metadata hooks.
    /// <para>同步解析头部与条目表，供同步元数据钩子使用。</para></summary>
    /// <param name="path">Image path.<para>镜像路径。</para></param>
    /// <returns>The parsed header facts and item records.<para>解析出的头部事实与条目记录。</para></returns>
    /// <exception cref="InvalidDataException">The header or item table is invalid or truncated.
    /// <para>头部或条目表非法或被截断。</para></exception>
    internal static AmlogicImage Parse(string path)
    {
        using var stream = new FileStream(path, FileMode.Open, FileAccess.Read, FileShare.Read,
            64 * 1024, FileOptions.RandomAccess);
        return ParseStreamAsync(stream, CancellationToken.None).GetAwaiter().GetResult();
    }

    /// <summary>Parses an image from an already opened stream without touching item data.
    /// <para>从已打开的流解析镜像，不接触条目数据。</para></summary>
    /// <param name="stream">Readable, seekable image stream.<para>可读、可定位的镜像流。</para></param>
    /// <param name="cancellationToken">Cancels the read.<para>取消读取。</para></param>
    /// <returns>The parsed header facts and item records.<para>解析出的头部事实与条目记录。</para></returns>
    /// <exception cref="InvalidDataException">The header or item table is invalid or truncated.
    /// <para>头部或条目表非法或被截断。</para></exception>
    internal static async Task<AmlogicImage> ParseStreamAsync(Stream stream, CancellationToken cancellationToken)
    {
        if (stream.Length < AmlogicImageLayout.HeaderSize)
        {
            throw ErrorCodeTag.Tag(new InvalidDataException("AMLogic header is truncated."), FirmwareErrorCodes.UnsupportedFormat);
        }

        var header = new byte[AmlogicImageLayout.HeaderSize];
        await stream.ReadExactlyAsync(header, cancellationToken).ConfigureAwait(false);
        if (BinaryPrimitives.ReadUInt32LittleEndian(header.AsSpan(AmlogicImageLayout.HeaderMagicOffset)) != AmlogicImageLayout.Magic)
        {
            throw ErrorCodeTag.Tag(new InvalidDataException("AMLogic magic is invalid."), FirmwareErrorCodes.UnsupportedFormat);
        }

        var versionValue = BinaryPrimitives.ReadUInt32LittleEndian(header.AsSpan(AmlogicImageLayout.HeaderVersionOffset));
        if (versionValue is not ((uint)AmlogicImageVersion.V1) and not ((uint)AmlogicImageVersion.V2))
        {
            throw new InvalidDataException($"Unsupported AMLogic image version: {versionValue}.");
        }

        var version = (AmlogicImageVersion)versionValue;
        var alignment = BinaryPrimitives.ReadUInt32LittleEndian(header.AsSpan(AmlogicImageLayout.HeaderAlignmentOffset));
        var count = BinaryPrimitives.ReadUInt32LittleEndian(header.AsSpan(AmlogicImageLayout.HeaderItemCountOffset));
        if (alignment == 0 || alignment % 4 != 0 || alignment > AmlogicImageLayout.MaximumAlignment)
        {
            throw new InvalidDataException($"Unsupported AMLogic item alignment: {alignment}.");
        }

        if (count == 0 || count > AmlogicImageLayout.MaximumItems)
        {
            throw ErrorCodeTag.Tag(new InvalidDataException("AMLogic item count is outside the limit."), FirmwareErrorCodes.UnsupportedFormat);
        }

        var recordSize = AmlogicImageLayout.GetItemRecordSize(version);
        var tableLength = checked((long)count * recordSize);
        FileExtraction.ValidateRange(AmlogicImageLayout.ItemTableOffset, tableLength, stream.Length, "AMLogic item table");

        stream.Position = AmlogicImageLayout.ItemTableOffset;
        var typeLength = AmlogicImageLayout.GetTypeLength(version);
        var verifyOffset = AmlogicImageLayout.GetVerifyOffset(version);
        var isBackupOffset = AmlogicImageLayout.GetIsBackupOffset(version);
        var backupIdOffset = AmlogicImageLayout.GetBackupIdOffset(version);
        var record = new byte[recordSize];
        var items = new List<AmlogicItem>(checked((int)count));
        for (var index = 0; index < count; index++)
        {
            cancellationToken.ThrowIfCancellationRequested();
            await stream.ReadExactlyAsync(record, cancellationToken).ConfigureAwait(false);
            var typeSpan = record.AsSpan(AmlogicImageLayout.ItemMainTypeOffset, typeLength);
            var main = ReadName(typeSpan, "main type");
            var sub = ReadName(record.AsSpan(AmlogicImageLayout.ItemMainTypeOffset + typeLength, typeLength), "sub type");
            var rawId = BinaryPrimitives.ReadUInt32LittleEndian(record.AsSpan(AmlogicImageLayout.ItemIdOffset));
            var rawOffset = BinaryPrimitives.ReadUInt64LittleEndian(record.AsSpan(AmlogicImageLayout.ItemOffsetOffset));
            var rawSize = BinaryPrimitives.ReadUInt64LittleEndian(record.AsSpan(AmlogicImageLayout.ItemSizeOffset));
            if (rawId > int.MaxValue || rawOffset > long.MaxValue || rawSize > long.MaxValue)
            {
                throw ErrorCodeTag.Tag(
                    new InvalidDataException("AMLogic item geometry is outside the supported range."),
                    FirmwareErrorCodes.UnsupportedFormat);
            }

            items.Add(new AmlogicItem
            {
                Id = (int)rawId,
                FileType = BinaryPrimitives.ReadUInt32LittleEndian(record.AsSpan(AmlogicImageLayout.ItemFileTypeOffset)),
                CurrentOffset = BinaryPrimitives.ReadUInt64LittleEndian(record.AsSpan(AmlogicImageLayout.ItemCurrentOffsetOffset)),
                Offset = (long)rawOffset,
                Size = (long)rawSize,
                MainType = main,
                SubType = sub,
                VerifyFlag = BinaryPrimitives.ReadUInt32LittleEndian(record.AsSpan(verifyOffset)),
                IsBackup = BinaryPrimitives.ReadUInt16LittleEndian(record.AsSpan(isBackupOffset)) != 0,
                BackupId = BinaryPrimitives.ReadUInt16LittleEndian(record.AsSpan(backupIdOffset)),
            });
        }

        PairVerifyRecords(items);
        return new AmlogicImage
        {
            Version = version,
            Crc32 = BinaryPrimitives.ReadUInt32LittleEndian(header.AsSpan(AmlogicImageLayout.HeaderCrcOffset)),
            DeclaredSize = BinaryPrimitives.ReadUInt64LittleEndian(header.AsSpan(AmlogicImageLayout.HeaderLengthOffset)),
            Alignment = alignment,
            Items = items,
            Length = stream.Length,
        };
    }

    /// <summary>Validates the container geometry, the whole-image CRC-32 and, on request, the SHA-1 records.
    /// <para>校验容器几何结构、整镜像 CRC-32，并按要求校验 SHA-1 记录。</para></summary>
    /// <param name="path">Image path.<para>镜像路径。</para></param>
    /// <param name="image">Already parsed image.<para>已解析的镜像。</para></param>
    /// <param name="verifyPartitionHashes">Whether every VERIFY record must match its payload bytes.
    /// <para>是否要求每条 VERIFY 记录与其负载字节一致。</para></param>
    /// <param name="cancellationToken">Cancels the passes.<para>取消各遍处理。</para></param>
    /// <returns>A task completed after all requested checks pass.<para>所有请求的校验通过后结束的任务。</para></returns>
    /// <exception cref="InvalidDataException">A size, alignment, overlap, bounds, CRC or SHA-1 check fails.
    /// <para>大小、对齐、重叠、边界、CRC 或 SHA-1 校验失败。</para></exception>
    /// <exception cref="OperationCanceledException">The token is signaled.<para>令牌被触发。</para></exception>
    internal static async Task VerifyAsync(string path, AmlogicImage image, bool verifyPartitionHashes, CancellationToken cancellationToken)
    {
        if (image.DeclaredSize != checked((ulong)image.Length))
        {
            throw new InvalidDataException($"AMLogic image size declares {image.DeclaredSize}, actual length is {image.Length}.");
        }

        var tableEnd = image.ItemTableEnd;
        foreach (var item in image.Items)
        {
            cancellationToken.ThrowIfCancellationRequested();
            if (item.Offset < tableEnd)
            {
                throw new InvalidDataException($"AMLogic item '{item.Name}' overlaps the metadata area.");
            }

            if (!item.IsVerify && item.Offset % image.Alignment != 0)
            {
                throw new InvalidDataException($"AMLogic item '{item.Name}' is misaligned.");
            }

            if (item.Size > AmlogicImageLayout.MaximumItemBytes)
            {
                throw new InvalidDataException($"AMLogic item '{item.Name}' exceeds the size limit.");
            }

            FileExtraction.ValidateRange(item.Offset, item.Size, image.Length, $"AMLogic item '{item.Name}'");
        }

        var ranges = image.Items.OrderBy(item => item.Offset).ThenBy(item => item.Size).ToArray();
        for (var index = 1; index < ranges.Length; index++)
        {
            var previous = ranges[index - 1];
            var current = ranges[index];
            var exactDuplicate = previous.Offset == current.Offset && previous.Size == current.Size;
            if (!exactDuplicate && current.Offset < checked(previous.Offset + previous.Size))
            {
                throw new InvalidDataException($"AMLogic items '{previous.Name}' and '{current.Name}' overlap.");
            }
        }

        await using var input = new FileStream(path, FileMode.Open, FileAccess.Read, FileShare.Read,
            128 * 1024, FileOptions.Asynchronous | FileOptions.SequentialScan);
        var computedCrc = await ComputeCrcAsync(input, cancellationToken).ConfigureAwait(false);
        if (computedCrc != image.Crc32)
        {
            throw new InvalidDataException($"AMLogic CRC mismatch: stored 0x{image.Crc32:X8}, computed 0x{computedCrc:X8}.");
        }

        if (!verifyPartitionHashes)
        {
            return;
        }

        var payloadBySubType = image.Items.Where(item => !item.IsVerify)
            .GroupBy(item => item.SubType, StringComparer.Ordinal)
            .ToDictionary(group => group.Key, group => group.ToArray(), StringComparer.Ordinal);
        foreach (var verifyItem in image.Items.Where(item => item.IsVerify))
        {
            cancellationToken.ThrowIfCancellationRequested();
            if (verifyItem.Size != AmlogicImageLayout.VerifyRecordSize)
            {
                throw new InvalidDataException($"AMLogic VERIFY item '{verifyItem.SubType}' must contain exactly {AmlogicImageLayout.VerifyRecordSize} bytes.");
            }

            if (!payloadBySubType.TryGetValue(verifyItem.SubType, out var matches) || matches.Length != 1)
            {
                throw new InvalidDataException($"AMLogic VERIFY item '{verifyItem.SubType}' does not identify exactly one payload item.");
            }

            input.Position = verifyItem.Offset;
            var verifyData = new byte[AmlogicImageLayout.VerifyRecordSize];
            await input.ReadExactlyAsync(verifyData, cancellationToken).ConfigureAwait(false);
            var expected = ParseVerifyDigest(verifyData, verifyItem.SubType);
            input.Position = matches[0].Offset;
            using var sha1 = Sha1.CreateAccumulator();
            await CopyExactlyAsync(input, Stream.Null, matches[0].Size, sha1, cancellationToken).ConfigureAwait(false);
            var actual = sha1.GetHashAndReset();
            if (!CryptographicOperations.FixedTimeEquals(expected, actual))
            {
                throw new InvalidDataException($"AMLogic SHA-1 mismatch for '{matches[0].Name}'.");
            }
        }
    }

    /// <summary>Computes the CRC-32 of bytes <c>[4, EOF)</c> with the reference register semantics.
    /// <para>以参考实现的寄存器语义计算 <c>[4, EOF)</c> 字节的 CRC-32。</para></summary>
    /// <param name="stream">Readable, seekable image stream.<para>可读、可定位的镜像流。</para></param>
    /// <param name="cancellationToken">Cancels the calculation.<para>取消计算。</para></param>
    /// <returns>The computed register value, without a final XOR.<para>计算出的寄存器值，无最终异或。</para></returns>
    internal static async Task<uint> ComputeCrcAsync(Stream stream, CancellationToken cancellationToken)
    {
        stream.Position = AmlogicImageLayout.CrcCoveredOffset;
        var buffer = new byte[128 * 1024];
        var crc = AmlogicImageLayout.CrcSeed;
        int read;
        while ((read = await stream.ReadAsync(buffer, cancellationToken).ConfigureAwait(false)) > 0)
        {
            crc = Crc32Register.Compute(buffer.AsSpan(0, read), crc);
        }

        return crc;
    }

    /// <summary>Parses the 48-byte VERIFY payload text into the SHA-1 digest it carries.
    /// <para>把 48 字节的 VERIFY 负载文本解析为其中的 SHA-1 摘要。</para></summary>
    /// <param name="data">The 48 bytes read from the VERIFY record.<para>从 VERIFY 记录读出的 48 字节。</para></param>
    /// <param name="subType">Sub type name used in error messages.<para>错误信息中使用的子类型名。</para></param>
    /// <returns>The 20-byte digest.<para>20 字节摘要。</para></returns>
    /// <exception cref="InvalidDataException">The text is not <c>sha1sum </c> followed by 40 lower-case hex digits.
    /// <para>文本不是 <c>sha1sum </c> 后接 40 位小写十六进制数字。</para></exception>
    internal static byte[] ParseVerifyDigest(ReadOnlySpan<byte> data, string subType)
    {
        var terminator = data.IndexOf((byte)0);
        var text = Encoding.ASCII.GetString(terminator >= 0 ? data[..terminator] : data).TrimEnd();
        const string prefix = "sha1sum ";
        if (!text.StartsWith(prefix, StringComparison.Ordinal) || text.Length != prefix.Length + 40)
        {
            throw new InvalidDataException($"AMLogic VERIFY item '{subType}' has an invalid SHA-1 record.");
        }

        try
        {
            return Convert.FromHexString(text[prefix.Length..]);
        }
        catch (FormatException ex)
        {
            throw new InvalidDataException($"AMLogic VERIFY item '{subType}' has an invalid SHA-1 digest.", ex);
        }
    }

    /// <summary>Copies exactly <paramref name="length"/> bytes, feeding the optional hash and honoring cancellation.
    /// <para>精确复制 <paramref name="length"/> 字节，向可选哈希供给数据并遵循取消。</para></summary>
    /// <param name="input">Source stream.<para>来源流。</para></param>
    /// <param name="output">Destination stream.<para>目标流。</para></param>
    /// <param name="length">Exact byte count.<para>精确字节数。</para></param>
    /// <param name="hash">Optional digest accumulator.<para>可选的摘要累加器。</para></param>
    /// <param name="cancellationToken">Cancels the copy.<para>取消复制。</para></param>
    /// <returns>A task completed after the exact byte count is copied.<para>精确字节数复制完成后结束的任务。</para></returns>
    /// <exception cref="EndOfStreamException">The source ends early.<para>来源提前结束。</para></exception>
    internal static async Task CopyExactlyAsync(Stream input, Stream output, long length, DigestAccumulator? hash,
        CancellationToken cancellationToken)
    {
        var buffer = new byte[128 * 1024];
        while (length > 0)
        {
            var read = await input.ReadAsync(buffer.AsMemory(0, (int)Math.Min(buffer.Length, length)), cancellationToken)
                .ConfigureAwait(false);
            if (read == 0)
            {
                throw new EndOfStreamException("AMLogic item data is truncated.");
            }

            hash?.Append(buffer.AsSpan(0, read));
            await output.WriteAsync(buffer.AsMemory(0, read), cancellationToken).ConfigureAwait(false);
            length -= read;
        }
    }

    /// <summary>Reads a NUL-terminated UTF-8 type name and rejects unsafe or over-wide names.
    /// <para>读取以 NUL 结尾的 UTF-8 类型名，并拒绝不安全或超宽的名称。</para></summary>
    /// <param name="bytes">The fixed-width name field.<para>定宽名称字段。</para></param>
    /// <param name="description">Field description used in error messages.<para>错误信息中使用的字段描述。</para></param>
    /// <returns>The decoded name.<para>解码后的名称。</para></returns>
    /// <exception cref="InvalidDataException">The name is blank, contains a path separator or NUL, cannot be
    /// decoded as UTF-8, or fills the whole field.<para>名称为空白、含路径分隔符或 NUL、无法按 UTF-8 解码，或占满整个字段。</para></exception>
    internal static string ReadName(ReadOnlySpan<byte> bytes, string description)
    {
        var terminator = bytes.IndexOf((byte)0);
        var span = terminator >= 0 ? bytes[..terminator] : bytes;
        if (span.Length >= bytes.Length || span.IsEmpty)
        {
            throw new InvalidDataException($"AMLogic {description} is invalid.");
        }

        string value;
        try
        {
            value = StrictUtf8.GetString(span);
        }
        catch (DecoderFallbackException ex)
        {
            throw new InvalidDataException($"AMLogic {description} is not valid UTF-8.", ex);
        }

        ValidateName(value, bytes.Length, description);
        return value;
    }

    /// <summary>Validates a type name against the field capacity and the unsafe-character set.
    /// <para>按字段容量与不安全字符集校验类型名。</para></summary>
    /// <param name="value">Name to validate.<para>待校验的名称。</para></param>
    /// <param name="capacity">Field capacity in bytes.<para>字段的字节容量。</para></param>
    /// <param name="description">Field description used in error messages.<para>错误信息中使用的字段描述。</para></param>
    /// <exception cref="InvalidDataException">The name is blank, contains a forbidden character, or does not fit.
    /// <para>名称为空白、含禁用字符或无法容纳。</para></exception>
    internal static void ValidateName(string value, int capacity, string description)
    {
        if (string.IsNullOrWhiteSpace(value) || value.AsSpan().ContainsAny(ForbiddenNameChars)
            || Encoding.UTF8.GetByteCount(value) >= capacity)
        {
            throw new InvalidDataException($"AMLogic {description} '{value}' is invalid for the selected version.");
        }
    }

    private static void PairVerifyRecords(List<AmlogicItem> items)
    {
        var verifiedSubTypes = new HashSet<string>(StringComparer.Ordinal);
        foreach (var item in items)
        {
            if (item.IsVerify)
            {
                verifiedSubTypes.Add(item.SubType);
            }
        }

        if (verifiedSubTypes.Count == 0)
        {
            return;
        }

        foreach (var item in items)
        {
            if (!item.IsVerify && verifiedSubTypes.Contains(item.SubType))
            {
                item.HasVerifyRecord = true;
            }
        }
    }

    private static readonly SearchValues<char> ForbiddenNameChars = SearchValues.Create(['\0', '/', '\\']);

    private static readonly UTF8Encoding StrictUtf8 = new(encoderShouldEmitUTF8Identifier: false, throwOnInvalidBytes: true);
}