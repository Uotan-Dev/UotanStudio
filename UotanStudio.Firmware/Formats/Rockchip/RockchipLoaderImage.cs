using System.Buffers;
using System.Buffers.Binary;
using System.Globalization;
using System.Text;
using UotanStudio.Core.Text;
using UotanStudio.Diagnostics;
using UotanStudio.Hash.RockchipCrc32;

namespace UotanStudio.Firmware.Formats.Rockchip;

internal enum RockchipLoaderEntryStage
{
    /// <summary>0x471 first-stage entries uploaded to the boot ROM (USB head and DDR init blob).
    /// <para>上传到 boot ROM 的 0x471 第一阶段条目（USB 头与 DDR 初始化数据）。</para></summary>
    Stage471,

    /// <summary>0x472 second-stage entries (USB plug).
    /// <para>0x472 第二阶段条目（USB plug）。</para></summary>
    Stage472,

    /// <summary>Loader entries stored on flash (flash head, data and boot).
    /// <para>落盘使用的 loader 条目（flash 头、数据与启动）。</para></summary>
    Loader,
}

internal sealed record RockchipLoaderEntry(
    RockchipLoaderEntryStage Stage,
    int Index,
    uint Type,
    string Name,
    uint DataOffset,
    uint DataSize,
    uint DataDelay)
{
    private const int MaximumNameLength = 48;

    internal string StageLabel => Stage switch
    {
        RockchipLoaderEntryStage.Stage471 => "471",
        RockchipLoaderEntryStage.Stage472 => "472",
        _ => "loader",
    };

    internal string FileName =>
        $"{StageLabel}_{Index.ToString(CultureInfo.InvariantCulture)}_{SanitizeName(Name)}.bin";

    private static readonly SearchValues<char> InvalidFileNameChars = SearchValues.Create(Path.GetInvalidFileNameChars());

    private static string SanitizeName(string name)
    {
        var text = name.Trim();
        var separator = text.LastIndexOfAny(['/', '\\']);
        if (separator >= 0)
        {
            text = text[(separator + 1)..];
        }

        var builder = new StringBuilder(text.Length);
        foreach (var character in text)
        {
            builder.Append(char.IsControl(character) || InvalidFileNameChars.Contains(character) ? '_' : character);
        }

        var clean = builder.ToString().Trim();
        if (clean.Length == 0 || clean is "." or "..")
        {
            return "entry";
        }

        return clean.Length > MaximumNameLength ? clean[..MaximumNameLength] : clean;
    }
}

internal sealed class RockchipLoaderImage
{
    internal const int HeaderSize = 102;

    internal const int EntrySize = 57;

    internal const int ChecksumSize = 4;

    private const int EntryNameOffset = 5;
    private const int EntryNameLength = 40;
    private const int MaximumEntrySize = 1024;
    private const int ChecksumChunkSize = 64 * 1024;

    private static ReadOnlySpan<byte> MagicBoot => "BOOT"u8;
    private static ReadOnlySpan<byte> MagicLdr => "LDR "u8;

    private RockchipLoaderImage()
    {
    }

    internal string Tag { get; private init; } = string.Empty;

    internal uint Version { get; private init; }

    internal uint MergeVersion { get; private init; }

    internal string ReleaseTime { get; private init; } = string.Empty;

    internal string Chip { get; private init; } = string.Empty;

    internal bool Signed { get; private init; }

    internal bool Rc4Disabled { get; private init; }

    internal int DeclaredHeaderSize { get; private init; }

    internal IReadOnlyList<RockchipLoaderEntry> Entries { get; private init; } = [];

    internal int EntryCount471 { get; private init; }

    internal int EntryCount472 { get; private init; }

    internal int EntryCountLoader { get; private init; }

    internal uint StoredChecksum { get; private init; }

    internal uint ComputedChecksum { get; private init; }

    internal bool ChecksumMatches => StoredChecksum == ComputedChecksum;

    internal string VersionText => ((Version >> 8) & 0xFF).ToString(CultureInfo.InvariantCulture) + "." +
        (Version & 0xFF).ToString(CultureInfo.InvariantCulture);

    internal string MergeVersionText => string.Create(CultureInfo.InvariantCulture,
        $"{(MergeVersion >> 24) & 0xFF}.{(MergeVersion >> 16) & 0xFF}.{MergeVersion & 0xFFFF}");

    /// <summary>Reads the header, both entry tables and the trailing checksum from a loader image.
    /// <para>从 loader 镜像读取头部、两张条目表与末尾校验和。</para>
    /// </summary>
    /// <param name="stream">Seekable stream over the image; it is read from offset zero and left open.
    /// <para>镜像的可寻址流；从偏移零开始读取，读取后保持打开。</para></param>
    /// <param name="cancellationToken">Cancels between entry tables and between checksum chunks.
    /// <para>在各条目表之间以及校验和数据块之间取消。</para></param>
    /// <returns>The parsed image; a checksum mismatch is reported through <see cref="ChecksumMatches"/> rather than
    /// thrown. <para>解析结果；校验和不一致通过 <see cref="ChecksumMatches"/> 报告而不会抛出。</para></returns>
    /// <exception cref="InvalidDataException">The stream is shorter than one header plus checksum, the tag is neither
    /// <c>BOOT</c> nor <c>LDR </c>, or a declared header, entry-table or payload range lies outside the image.
    /// <para>流短于一个头部加校验和、标签既非 <c>BOOT</c> 也非 <c>LDR </c>，或声明的头部、条目表、负载范围超出镜像。</para></exception>
    internal static RockchipLoaderImage Read(Stream stream, CancellationToken cancellationToken = default)
    {
        ArgumentNullException.ThrowIfNull(stream);
        var length = stream.Length;
        var bodyLength = length - ChecksumSize;
        if (length < HeaderSize + ChecksumSize)
        {
            throw new InvalidDataException(
                $"Rockchip loader image is {length} bytes, below the {HeaderSize + ChecksumSize}-byte minimum.");
        }

        var header = new byte[HeaderSize];
        stream.Position = 0;
        stream.ReadExactly(header);
        cancellationToken.ThrowIfCancellationRequested();

        if (!header.AsSpan(0, 4).SequenceEqual(MagicBoot) && !header.AsSpan(0, 4).SequenceEqual(MagicLdr))
        {
            throw ErrorCodeTag.Tag(new InvalidDataException("Rockchip loader image does not start with the BOOT or LDR tag."), FirmwareErrorCodes.UnsupportedFormat);
        }

        var declaredHeaderSize = BinaryPrimitives.ReadUInt16LittleEndian(header.AsSpan(4));
        if (declaredHeaderSize < HeaderSize || declaredHeaderSize > bodyLength)
        {
            throw new InvalidDataException(
                $"Rockchip loader header declares {declaredHeaderSize} bytes, outside the {length}-byte image.");
        }

        (int Count, long Offset, int EntrySize)[] tables =
        [
            (Count: (int)header[25], Offset: (long)BinaryPrimitives.ReadUInt32LittleEndian(header.AsSpan(26)), EntrySize: (int)header[30]),
            (Count: (int)header[31], Offset: (long)BinaryPrimitives.ReadUInt32LittleEndian(header.AsSpan(32)), EntrySize: (int)header[36]),
            (Count: (int)header[37], Offset: (long)BinaryPrimitives.ReadUInt32LittleEndian(header.AsSpan(38)), EntrySize: (int)header[42]),
        ];
        RockchipLoaderEntryStage[] stages =
        [
            RockchipLoaderEntryStage.Stage471,
            RockchipLoaderEntryStage.Stage472,
            RockchipLoaderEntryStage.Loader,
        ];

        List<RockchipLoaderEntry> entries = [];
        for (var index = 0; index < tables.Length; index++)
        {
            entries.AddRange(ReadEntries(stream, tables[index], stages[index], bodyLength, cancellationToken));
        }

        stream.Position = bodyLength;
        Span<byte> stored = stackalloc byte[ChecksumSize];
        stream.ReadExactly(stored);
        var storedChecksum = BinaryPrimitives.ReadUInt32LittleEndian(stored);

        return new RockchipLoaderImage
        {
            Tag = Encoding.ASCII.GetString(header, 0, 4),
            Version = BinaryPrimitives.ReadUInt32LittleEndian(header.AsSpan(6)),
            MergeVersion = BinaryPrimitives.ReadUInt32LittleEndian(header.AsSpan(10)),
            ReleaseTime = DescribeReleaseTime(header.AsSpan(14, 7)),
            Chip = DescribeChip(header),
            Signed = header[43] == (byte)'S',
            Rc4Disabled = header[44] != 0,
            DeclaredHeaderSize = declaredHeaderSize,
            Entries = entries,
            EntryCount471 = tables[0].Count,
            EntryCount472 = tables[1].Count,
            EntryCountLoader = tables[2].Count,
            StoredChecksum = storedChecksum,
            ComputedChecksum = ComputeChecksum(stream, bodyLength, cancellationToken),
        };
    }

    /// <summary>Rejects a header prefix that is not a loader header, so detection never claims another format.
    /// <para>拒绝不是 loader 头部的头部前缀，使格式识别不会误认其它格式。</para>
    /// </summary>
    /// <param name="header">Leading image bytes; shorter prefixes never match.
    /// <para>镜像起始字节；更短的前缀绝不匹配。</para></param>
    /// <returns><see langword="true"/> when the tag, the declared header length and the first entry-table stride are
    /// self-consistent. <para>当标签、声明的头部长度与首个条目表步长自洽时为 <see langword="true"/>。</para></returns>
    internal static bool HasHeader(ReadOnlySpan<byte> header)
    {
        if (header.Length < HeaderSize)
        {
            return false;
        }

        if (!header[..4].SequenceEqual(MagicBoot) && !header[..4].SequenceEqual(MagicLdr))
        {
            return false;
        }

        var declaredHeaderSize = BinaryPrimitives.ReadUInt16LittleEndian(header[4..]);
        if (declaredHeaderSize < HeaderSize)
        {
            return false;
        }

        return header[25] == 0 || ((int)header[30] is >= EntrySize and <= MaximumEntrySize);
    }

    private static List<RockchipLoaderEntry> ReadEntries(Stream stream, (int Count, long Offset, int EntrySize) table,
        RockchipLoaderEntryStage stage, long bodyLength, CancellationToken cancellationToken)
    {
        if (table.Count == 0)
        {
            return [];
        }

        if (table.EntrySize is < EntrySize or > MaximumEntrySize)
        {
            throw new InvalidDataException(
                $"Rockchip loader {stage} table declares {table.EntrySize}-byte entries.");
        }

        var tableLength = (long)table.Count * table.EntrySize;
        if (table.Offset < 0 || table.Offset > bodyLength || tableLength > bodyLength - table.Offset)
        {
            throw new InvalidDataException(
                $"Rockchip loader {stage} entry table of {tableLength} bytes does not fit inside the image.");
        }

        var bytes = new byte[table.Count * table.EntrySize];
        stream.Position = table.Offset;
        stream.ReadExactly(bytes);

        var entries = new List<RockchipLoaderEntry>(table.Count);
        for (var index = 0; index < table.Count; index++)
        {
            cancellationToken.ThrowIfCancellationRequested();
            var raw = bytes.AsSpan(index * table.EntrySize, EntrySize);
            if (raw[0] < EntrySize)
            {
                throw new InvalidDataException(
                    $"Rockchip loader entry {index} of {stage} declares a {raw[0]}-byte stride.");
            }

            var dataOffset = BinaryPrimitives.ReadUInt32LittleEndian(raw[45..]);
            var dataSize = BinaryPrimitives.ReadUInt32LittleEndian(raw[49..]);
            if ((ulong)dataOffset + dataSize > (ulong)bodyLength)
            {
                throw new InvalidDataException(
                    $"Rockchip loader entry {index} of {stage} declares payload bytes outside the image.");
            }

            entries.Add(new RockchipLoaderEntry(
                stage,
                index,
                BinaryPrimitives.ReadUInt32LittleEndian(raw[1..]),
                Encoding.Unicode.GetStringTrimNul(raw.Slice(EntryNameOffset, EntryNameLength)),
                dataOffset,
                dataSize,
                BinaryPrimitives.ReadUInt32LittleEndian(raw[53..])));
        }

        return entries;
    }

    private static string DescribeReleaseTime(ReadOnlySpan<byte> time)
    {
        var year = BinaryPrimitives.ReadUInt16LittleEndian(time);
        int month = time[2];
        int day = time[3];
        int hour = time[4];
        int minute = time[5];
        int second = time[6];
        if (year is < 1 or > 9999 || month is < 1 or > 12 || day < 1 || day > DateTime.DaysInMonth(year, month) ||
            hour > 23 || minute > 59 || second > 59)
        {
            return string.Empty;
        }

        return string.Create(CultureInfo.InvariantCulture,
            $"{year:D4}-{month:D2}-{day:D2} {hour:D2}:{minute:D2}:{second:D2}");
    }

    private static string DescribeChip(ReadOnlySpan<byte> header)
    {
        var chip = BinaryPrimitives.ReadUInt32LittleEndian(header[21..]);
        Span<char> text = stackalloc char[4];
        for (var index = 0; index < text.Length; index++)
        {
            var value = (byte)(chip >> (24 - (index * 8)));
            if (value is < 0x20 or > 0x7E)
            {
                return "0x" + chip.ToString("X8", CultureInfo.InvariantCulture);
            }

            text[index] = (char)value;
        }

        return new string(text).TrimEnd();
    }

    private static uint ComputeChecksum(Stream stream, long bodyLength, CancellationToken cancellationToken)
    {
        var buffer = ArrayPool<byte>.Shared.Rent(ChecksumChunkSize);
        try
        {
            stream.Position = 0;
            var checksum = 0U;
            var remaining = bodyLength;
            while (remaining > 0)
            {
                cancellationToken.ThrowIfCancellationRequested();
                var chunk = (int)Math.Min(buffer.Length, remaining);
                var read = stream.ReadAtLeast(buffer.AsSpan(0, chunk), chunk, throwOnEndOfStream: false);
                if (read <= 0)
                {
                    throw ErrorCodeTag.Tag(new InvalidDataException("Rockchip loader image ends before its declared length."), FirmwareErrorCodes.UnsupportedFormat);
                }

                checksum = RockchipCrc32.Compute(buffer.AsSpan(0, read), checksum);
                remaining -= read;
            }

            return checksum;
        }
        finally
        {
            ArrayPool<byte>.Shared.Return(buffer);
        }
    }
}