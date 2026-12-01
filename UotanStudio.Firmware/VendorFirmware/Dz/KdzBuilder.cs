using System.Buffers.Binary;
using System.Security.Cryptography;
using System.Text;
using UotanStudio.Diagnostics;
using UotanStudio.Firmware.Core;
using UotanStudio.Firmware.Core.Text;
using UotanStudio.Firmware.Diagnostics;
using UotanStudio.Hash.Digests;

namespace UotanStudio.Firmware.VendorFirmware.Dz;

/// <summary>Identifies one opaque member of a KDZ container.
/// <para>标识 KDZ 容器中的一个不透明成员。</para></summary>
/// <param name="Name">Safe relative name encoded as UTF-8 in the table.
/// <para>目录表中以 UTF-8 编码的安全相对名称。</para></param>
/// <param name="FilePath">Path of the member's complete bytes.
/// <para>包含成员完整字节的路径。</para></param>
internal sealed record KdzSource(string Name, string FilePath);

/// <summary>Builds LG KDZ outer containers without modifying or signing embedded members.
/// <para>构建 LG KDZ 外层容器，不修改或签名内嵌成员。</para></summary>
internal static class KdzBuilder
{
    internal const int MaximumEntries = 65536;
    internal const long MaximumLayoutBytes = 64 * 1024 * 1024;
    internal static readonly Encoding NameEncoding = new UTF8Encoding(false, true);

    /// <summary>
    /// Width of the KDZ record name slot: <see cref="KdzHeader.Size"/> minus the two 64-bit payload fields.
    /// <para>KDZ 记录名称槽位的宽度：<see cref="KdzHeader.Size"/> 减去两个 64 位负载字段。</para>
    /// </summary>
    private const int NameFieldBytes = 256;

    /// <summary>
    /// UTF-8 bytes a member name may use, one fewer than <see cref="NameFieldBytes"/> because the slot ends
    /// with the NUL that terminates it for readers scanning for the end of the name.
    /// <para>成员名可使用的 UTF-8 字节数，比 <see cref="NameFieldBytes"/> 少一字节，因为槽位末尾要保留 NUL，
    /// 供按名称结尾扫描的读取器识别终止符。</para>
    /// </summary>
    private const int MaximumNameBytes = NameFieldBytes - 1;

    /// <summary>Writes and verifies a KDZ v2 container before atomically replacing the destination.
    /// <para>写入并验证 KDZ v2 容器后原子替换目标文件。</para></summary>
    /// <param name="entries">Members in directory order; names must be unique.
    /// <para>按目录顺序排列的成员；名称必须唯一。</para></param>
    /// <param name="outputPath">Destination file, preserved on failure or cancellation.
    /// <para>目标文件，失败或取消时保留既有内容。</para></param>
    /// <param name="dataStart">First payload offset, at least the directory size and at most 64 MiB.
    /// <para>首个负载的偏移，至少容纳目录且不超过 64 MiB。</para></param>
    /// <param name="payloadOrder">Permutation of directory indexes specifying physical member order, or null.
    /// <para>指定物理成员顺序的目录索引排列；可为空。</para></param>
    /// <param name="cancellationToken">Cancels copying, hashing and publication.
    /// <para>取消复制、哈希计算和发布。</para></param>
    /// <returns>A task completing after verified publication.<para>经验证的输出发布完成后结束的任务。</para></returns>
    public static Task BuildAsync(IReadOnlyList<KdzSource> entries, string outputPath, long dataStart = 4096,
        IReadOnlyList<int>? payloadOrder = null, CancellationToken cancellationToken = default)
    {
        ArgumentNullException.ThrowIfNull(entries);
        var sources = entries.ToArray();
        var order = payloadOrder?.ToArray() ?? [.. Enumerable.Range(0, sources.Length)];
        return Task.Run(() =>
        {
            ValidateSources(sources, outputPath, cancellationToken);
            ValidateOrder(order, sources.Length);
            var tableSize = checked(9L + KdzHeader.Size * sources.Length);
            if (dataStart < tableSize || dataStart > MaximumLayoutBytes)
            {
                throw ErrorCodeTag.Tag(new InvalidDataException("KDZ data start cannot contain the table or exceeds the layout limit."), FirmwareErrorCodes.UnsupportedFormat);
            }

            var offsets = Enumerable.Range(0, sources.Length)
                .Select(index => 8L + index * KdzHeader.Size + (index == sources.Length - 1 ? 1 : 0)).ToArray();
            var gaps = new long[sources.Length + 1];
            gaps[0] = dataStart;
            Write(sources, outputPath, order, offsets, gaps, null, null, 2, cancellationToken);
        }, cancellationToken);
    }

    internal static void ValidateSources(KdzSource[] sources, string outputPath, CancellationToken token)
    {
        if (sources.Length is < 1 or > MaximumEntries)
        {
            throw ErrorCodeTag.Tag(new InvalidDataException("KDZ requires between 1 and 65536 members."), FirmwareErrorCodes.UnsupportedFormat);
        }

        var names = new HashSet<string>(StringComparer.OrdinalIgnoreCase);
        var output = Path.GetFullPath(outputPath);
        foreach (var source in sources)
        {
            token.ThrowIfCancellationRequested();
            ArgumentNullException.ThrowIfNull(source);
            ArgumentException.ThrowIfNullOrWhiteSpace(source.Name);
            ArgumentException.ThrowIfNullOrWhiteSpace(source.FilePath);
            var normalized = source.Name.Replace('\\', '/');
            if (!names.Add(normalized))
            {
                throw ErrorCodeTag.Tag(new InvalidDataException("KDZ member names must be unique."), FirmwareErrorCodes.UnsupportedFormat);
            }

            if (source.Name[0] is '\0' or '\x03')
            {
                throw ErrorCodeTag.Tag(new InvalidDataException("KDZ member names must not start with the directory terminator byte."), FirmwareErrorCodes.UnsupportedFormat);
            }

            ValidateNameField(source.Name);
            FileExtraction.ResolvePath(Path.GetTempPath(), source.Name);

            if (string.Equals(Path.GetFullPath(source.FilePath), output, StringComparison.OrdinalIgnoreCase))
            {
                throw ErrorCodeTag.Tag(new InvalidDataException("The KDZ output must not overwrite an input member."), FirmwareErrorCodes.UnsupportedFormat);
            }
        }
    }

    /// <summary>
    /// Checks that one member name survives the fixed record slot it is written into.
    /// <para>校验单个成员名能够存入它被写入的定宽记录槽位。</para>
    /// </summary>
    /// <param name="name">
    /// Directory name of the member, measured in its UTF-8 encoding because the slot stores UTF-8 bytes.
    /// <para>成员的目录名；按 UTF-8 编码计量，因为槽位存放的就是 UTF-8 字节。</para>
    /// </param>
    /// <exception cref="InvalidDataException">
    /// The name needs more than <see cref="MaximumNameBytes"/> UTF-8 bytes; it is reported with the offending
    /// value instead of writing a slot that leaves no room for its terminator.
    /// <para>名称需要的 UTF-8 字节数超过 <see cref="MaximumNameBytes"/>；连同原值一起报告，而不是写出没有结束符
    /// 空间的槽位。</para>
    /// </exception>
    private static void ValidateNameField(string name)
    {
        var bytes = NameEncoding.GetByteCount(name);
        if (bytes > MaximumNameBytes)
        {
            throw new InvalidDataException(
                $"KDZ member name is not representable: {bytes} UTF-8 bytes exceed the {MaximumNameBytes}-byte usable portion of the {NameFieldBytes}-byte Name field: '{name}'.");
        }
    }

    internal static void ValidateOrder(int[] order, int count)
    {
        if (order.Length != count || order.Any(index => index < 0 || index >= count)
            || order.Distinct().Count() != count)
        {
            throw ErrorCodeTag.Tag(new InvalidDataException("KDZ physical order must be a permutation of its directory indexes."), FirmwareErrorCodes.UnsupportedFormat);
        }
    }

    internal static void Write(KdzSource[] sources, string outputPath, int[] order, long[] recordOffsets,
        long[] gaps, string? layoutPath, string? layoutHash, int headerType, CancellationToken token)
    {
        var headerMagic = headerType switch
        {
            0 => DzConstants.KdzHeaderV0,
            1 => DzConstants.KdzHeaderV1,
            2 => DzConstants.KdzHeaderV2,
            _ => throw ErrorCodeTag.Tag(new InvalidDataException("Unsupported KDZ header type."), FirmwareErrorCodes.UnsupportedFormat)
        };
        ValidateSources(sources, outputPath, token);
        ValidateOrder(order, sources.Length);
        if (gaps.Length != sources.Length + 1 || gaps.Any(length => length < 0 || length > MaximumLayoutBytes)
            || gaps.Sum() > MaximumLayoutBytes || recordOffsets.Length != sources.Length)
        {
            throw ErrorCodeTag.Tag(new InvalidDataException("Invalid KDZ preservation layout."), FirmwareErrorCodes.UnsupportedFormat);
        }

        using var layout = layoutPath is null ? null : File.OpenRead(layoutPath);
        if (layout is not null)
        {
            if (layout.Length != gaps.Sum()
                || !string.Equals(Convert.ToHexString(HashRange(layout, layout.Length, token)), layoutHash,
                    StringComparison.OrdinalIgnoreCase))
            {
                throw ErrorCodeTag.Tag(new InvalidDataException("KDZ preservation bytes do not match their recorded digest."), FirmwareErrorCodes.UnsupportedFormat);
            }
            layout.Position = 0;
            ValidatePreservedHeader(layout, sources, recordOffsets, gaps[0], headerMagic, token);
            layout.Position = 0;
        }

        FileExtraction.WriteAtomic(outputPath, output =>
        {
            var buffer = new byte[64 * 1024];
            var offsets = new long[sources.Length];
            var lengths = new long[sources.Length];
            var hashes = new byte[sources.Length][];
            for (var physical = 0; physical <= order.Length; physical++)
            {
                CopyGap(layout, output, gaps[physical], buffer, token);
                if (physical == order.Length)
                {
                    break;
                }

                var index = order[physical];
                using var member = new FileStream(sources[index].FilePath, FileMode.Open, FileAccess.Read,
                    FileShare.Read, buffer.Length, FileOptions.SequentialScan);
                offsets[index] = output.Position;
                lengths[index] = member.Length;
                using var hash = Sha256.CreateAccumulator();
                Copy(member, output, member.Length, buffer, token, hash);
                if (member.ReadByte() != -1 || member.Length != lengths[index])
                {
                    throw ErrorCodeTag.Tag(new InvalidDataException("A KDZ source changed length during packing."), FirmwareErrorCodes.UnsupportedFormat);
                }
                hashes[index] = hash.GetHashAndReset();
            }

            if (layout is null)
            {
                output.Position = 0;
                output.Write(headerMagic);
                for (var index = 0; index < sources.Length; index++)
                {
                    token.ThrowIfCancellationRequested();
                    if (index == sources.Length - 1)
                    {
                        output.WriteByte(3);
                    }
                    var record = new byte[KdzHeader.Size];
                    NameEncoding.GetBytes(sources[index].Name, record.AsSpan(0, NameFieldBytes));
                    output.Write(record);
                }
            }

            Span<byte> numbers = stackalloc byte[16];
            for (var index = 0; index < sources.Length; index++)
            {
                token.ThrowIfCancellationRequested();
                if (recordOffsets[index] < 8 || recordOffsets[index] > gaps[0] - KdzHeader.Size)
                {
                    throw ErrorCodeTag.Tag(new InvalidDataException("A KDZ record is outside the preserved header."), FirmwareErrorCodes.UnsupportedFormat);
                }
                output.Position = recordOffsets[index] + NameFieldBytes;
                BinaryPrimitives.WriteUInt64LittleEndian(numbers, (ulong)lengths[index]);
                BinaryPrimitives.WriteUInt64LittleEndian(numbers[8..], (ulong)offsets[index]);
                output.Write(numbers);
            }
            output.Flush();
            var parsed = KdzExtractor.Parse(output, token);
            if (parsed.HeaderType != headerType || parsed.Partitions.Count != sources.Length)
            {
                throw ErrorCodeTag.Tag(new InvalidDataException("KDZ output directory verification failed."), FirmwareErrorCodes.UnsupportedFormat);
            }
            for (var index = 0; index < sources.Length; index++)
            {
                token.ThrowIfCancellationRequested();
                var part = parsed.Partitions[index];
                if (part.Name != sources[index].Name || part.Offset != (ulong)offsets[index]
                    || part.Length != (ulong)lengths[index])
                {
                    throw ErrorCodeTag.Tag(new InvalidDataException("KDZ output member layout verification failed."), FirmwareErrorCodes.UnsupportedFormat);
                }
                output.Position = offsets[index];
                if (!CryptographicOperations.FixedTimeEquals(HashRange(output, lengths[index], token), hashes[index]))
                {
                    throw ErrorCodeTag.Tag(new InvalidDataException("KDZ output member digest verification failed."), FirmwareErrorCodes.UnsupportedFormat);
                }
            }
            output.Flush(true);
        }, cancellationToken: token);
    }

    internal static byte[] HashRange(Stream input, long length, CancellationToken token)
    {
        using var hash = Sha256.CreateAccumulator();
        Copy(input, Stream.Null, length, new byte[64 * 1024], token, hash);
        return hash.GetHashAndReset();
    }

    private static void ValidatePreservedHeader(Stream layout, KdzSource[] sources, long[] recordOffsets,
        long prefixLength, byte[] headerMagic, CancellationToken token)
    {
        Span<byte> magic = stackalloc byte[8];
        layout.ReadExactly(magic);
        if (!magic.SequenceEqual(headerMagic))
        {
            throw ErrorCodeTag.Tag(new InvalidDataException("Preserved KDZ header is not version 2."), FirmwareErrorCodes.UnsupportedFormat);
        }
        var record = new byte[KdzHeader.Size];
        var finalMarker = false;
        for (var index = 0; index < sources.Length; index++)
        {
            token.ThrowIfCancellationRequested();
            var marker = layout.ReadByte();
            finalMarker = marker == 3;
            if (marker <= 0 || (finalMarker && index != sources.Length - 1))
            {
                throw ErrorCodeTag.Tag(new InvalidDataException("Preserved KDZ directory terminator does not match its member count."), FirmwareErrorCodes.UnsupportedFormat);
            }
            if (!finalMarker)
            {
                layout.Position--;
            }
            if (recordOffsets[index] != layout.Position || prefixLength - layout.Position < record.Length)
            {
                throw ErrorCodeTag.Tag(new InvalidDataException("Preserved KDZ record offsets are invalid."), FirmwareErrorCodes.UnsupportedFormat);
            }
            layout.ReadExactly(record);
            if (NameEncoding.GetStringTrimNul(record.AsSpan(0, NameFieldBytes)) != sources[index].Name)
            {
                throw ErrorCodeTag.Tag(new InvalidDataException("Preserved KDZ member name does not match its metadata."), FirmwareErrorCodes.UnsupportedFormat);
            }
        }
        if (!finalMarker && (layout.Position >= prefixLength || layout.ReadByte() != 0))
        {
            throw ErrorCodeTag.Tag(new InvalidDataException("Preserved KDZ directory has no valid terminator."), FirmwareErrorCodes.UnsupportedFormat);
        }
    }

    internal static void Copy(Stream input, Stream output, long length, byte[] buffer, CancellationToken token,
        DigestAccumulator? hash = null)
    {
        while (length > 0)
        {
            token.ThrowIfCancellationRequested();
            var read = input.Read(buffer, 0, (int)Math.Min(buffer.Length, length));
            if (read == 0)
            {
                throw new EndOfStreamException("A KDZ input ended before its declared length.");
            }
            hash?.Append(buffer.AsSpan(0, read));
            output.Write(buffer, 0, read);
            length -= read;
        }
        token.ThrowIfCancellationRequested();
    }

    private static void CopyGap(Stream? input, Stream output, long length, byte[] buffer, CancellationToken token)
    {
        if (input is not null)
        {
            Copy(input, output, length, buffer, token);
            return;
        }
        Array.Clear(buffer);
        while (length > 0)
        {
            token.ThrowIfCancellationRequested();
            var count = (int)Math.Min(buffer.Length, length);
            output.Write(buffer, 0, count);
            length -= count;
        }
    }
}