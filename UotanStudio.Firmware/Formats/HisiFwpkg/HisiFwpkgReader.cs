using System.Buffers;
using System.Buffers.Binary;
using System.Globalization;
using System.Text;
using UotanStudio.Diagnostics;
using UotanStudio.Hash.Crc16Xmodem;

namespace UotanStudio.Firmware.Formats.HisiFwpkg;

/// <summary>
/// Bounded parser for legacy and new HiSilicon FWPKG headers, image tables and CRC-16 checks.
/// <para>旧版与新版海思 FWPKG 头部、镜像表与 CRC-16 校验的有界解析器。</para>
/// </summary>
/// <remarks>
/// Only the header and entry table are read into memory, bounded by the 0xFF image limit. The CRC-16 covers
/// <c>imageNum</c> through the final entry byte, which includes the total file size, the new-format version name and
/// every entry record, and uses polynomial <c>0x1021</c> with seed <c>0</c> via
/// <see cref="Crc16Xmodem.Compute(ReadOnlySpan{byte})"/>. A CRC mismatch is reported in
/// <see cref="HisiFwpkgPackage.CrcMatches"/> instead of being thrown; structural violations and unsupported flags throw
/// <see cref="InvalidDataException"/>. Legacy entry names use GB18030, while new-format version and
/// entry names use UTF-8. Malformed sequences become <c>U+FFFD</c> in both cases.
/// The last byte of each entry-name field is reserved for NUL.
/// <para>仅把头部与条目表读入内存，并由 0xFF 镜像上限约束。CRC-16 覆盖从 <c>imageNum</c> 到最后一个条目字节，
/// 其中包括文件总长度、新格式版本名和每个条目记录，使用多项式 <c>0x1021</c>、初值 <c>0</c>，经
/// <see cref="Crc16Xmodem.Compute(ReadOnlySpan{byte})"/> 计算。CRC 不一致通过
/// <see cref="HisiFwpkgPackage.CrcMatches"/> 报告而不抛出；结构违规与不支持的标志抛出
/// <see cref="InvalidDataException"/>。旧版条目名按 GB18030 解码，新格式版本名与条目名按 UTF-8 解码；
/// 两种情况下畸形序列都变为 <c>U+FFFD</c>，且每个条目名字段的末尾字节保留给 NUL。</para>
/// </remarks>
public static class HisiFwpkgReader
{
    private const int CrcOffset = 4;
    private const int CrcStartOffset = 6;
    private const int ImageCountOffset = 6;
    private const int TotalFileSizeOffset = 8;
    private const int NameFieldLimit = 200;
    private const int HeaderReadChunkSize = 4096;

    private static readonly SearchValues<char> InvalidFileNameChars = SearchValues.Create(Path.GetInvalidFileNameChars());
    private static readonly Encoding LegacyNameEncoding = CreateLegacyNameEncoding();
    private static readonly Encoding NewNameEncoding = new UTF8Encoding(encoderShouldEmitUTF8Identifier: false, throwOnInvalidBytes: false);

    /// <summary>
    /// Reads and validates the FWPKG package at a file path.
    /// <para>读取并校验指定文件路径处的 FWPKG 包。</para>
    /// </summary>
    /// <param name="filePath">Package to parse; opened read-only and never modified.
    /// <para>待解析的包；以只读方式打开且不会被修改。</para></param>
    /// <param name="cancellationToken">Cancels the read before and after each chunked header read and between entries.
    /// <para>在每个分块头部读取前后以及条目之间取消读取。</para></param>
    /// <returns>The parsed package model, including a CRC mismatch flag rather than throwing for a bad CRC.
    /// <para>解析后的包模型；CRC 错误时通过标志报告而不是抛出。</para></returns>
    /// <exception cref="ArgumentException"><paramref name="filePath"/> is null, empty or whitespace.
    /// <para><paramref name="filePath"/> 为 null、空或空白。</para></exception>
    /// <exception cref="InvalidDataException">The file is truncated, uses an unknown flag, exceeds the image limit, has
    /// inconsistent total length or contains an entry outside the package bounds. An unrecognized flag next to a
    /// <c>produce.ciphertext</c> sidecar reports that the package appears AES-encrypted.
    /// <para>文件被截断、使用未知标志、超出镜像上限、总长度不一致或条目越出包边界。未知标志旁存在
    /// <c>produce.ciphertext</c> 旁文件时会报告该包疑似 AES 加密。</para></exception>
    /// <exception cref="IOException">The file cannot be opened or read. <para>文件无法打开或读取。</para></exception>
    /// <exception cref="UnauthorizedAccessException">The caller lacks read permission. <para>调用方没有读取权限。</para></exception>
    public static HisiFwpkgPackage Read(string filePath, CancellationToken cancellationToken = default)
    {
        ArgumentException.ThrowIfNullOrWhiteSpace(filePath);
        cancellationToken.ThrowIfCancellationRequested();
        using var stream = new FileStream(filePath, FileMode.Open, FileAccess.Read, FileShare.Read,
            64 * 1024, FileOptions.SequentialScan);
        return ReadCore(stream, filePath, cancellationToken);
    }

    /// <summary>
    /// Reads and validates a FWPKG package from a readable, seekable stream starting at its current position reset to zero.
    /// <para>从可读、可寻址的流读取并校验 FWPKG 包，读取前将流位置重置到零。</para>
    /// </summary>
    /// <param name="stream">Seekable source stream; positioned at 0 and left after the last header byte read.
    /// <para>可寻址的源流；读取前定位到 0，读取后停在最后读到的头部字节之后。</para></param>
    /// <param name="cancellationToken">Cancels the read before and after each chunked header read and between entries.
    /// <para>在每个分块头部读取前后以及条目之间取消读取。</para></param>
    /// <returns>The parsed package model, including a CRC mismatch flag rather than throwing for a bad CRC.
    /// <para>解析后的包模型；CRC 错误时通过标志报告而不是抛出。</para></returns>
    /// <exception cref="ArgumentNullException"><paramref name="stream"/> is null. <para><paramref name="stream"/> 为 null。</para></exception>
    /// <exception cref="ArgumentException"><paramref name="stream"/> is not readable or not seekable.
    /// <para><paramref name="stream"/> 不可读或不可寻址。</para></exception>
    /// <exception cref="InvalidDataException">The stream is truncated, uses an unknown flag, exceeds the image limit, has
    /// inconsistent total length or contains an entry outside the package bounds.
    /// <para>流被截断、使用未知标志、超出镜像上限、总长度不一致或条目越出包边界。</para></exception>
    /// <exception cref="IOException">The stream cannot be read. <para>流无法读取。</para></exception>
    public static HisiFwpkgPackage Read(Stream stream, CancellationToken cancellationToken = default)
    {
        ArgumentNullException.ThrowIfNull(stream);
        if (!stream.CanRead || !stream.CanSeek)
        {
            throw new ArgumentException("FWPKG reading requires a readable, seekable stream.", nameof(stream));
        }
        return ReadCore(stream, null, cancellationToken);
    }

    internal static HisiFwpkgPackage ReadCore(Stream stream, string? sourcePath, CancellationToken cancellationToken)
    {
        cancellationToken.ThrowIfCancellationRequested();
        var length = stream.Length;
        if (length < HisiFwpkgFormat.CommonHeaderSize)
        {
            throw new InvalidDataException(
                $"FWPKG header is truncated: {length} bytes available, {HisiFwpkgFormat.CommonHeaderSize} required.");
        }
        if (length > uint.MaxValue)
        {
            throw new InvalidDataException(
                $"FWPKG package length {length} exceeds the 32-bit limit supported by the format.");
        }
        var common = new byte[HisiFwpkgFormat.CommonHeaderSize];
        stream.Position = 0;
        ReadExactly(stream, common, cancellationToken);
        var flag = BinaryPrimitives.ReadUInt32LittleEndian(common);
        if (!HisiFwpkgFormat.IsSupportedFlag(flag))
        {
            if (sourcePath is not null && HasCiphertextSibling(sourcePath))
            {
                throw ErrorCodeTag.Tag(new InvalidDataException(
                    "FWPKG package appears encrypted: a 'produce.ciphertext' sidecar exists next to the file and no plaintext FWPKG header flag was found; AES-encrypted FWPKG packages are not supported."),
                    FirmwareErrorCodes.UnsupportedFormat);
            }
            throw ErrorCodeTag.Tag(new InvalidDataException(
                $"FWPKG magic 0x{flag:X8} is not a supported legacy or new FWPKG header flag."),
                FirmwareErrorCodes.UnsupportedFormat);
        }
        var storedCrc = BinaryPrimitives.ReadUInt16LittleEndian(common.AsSpan(CrcOffset, 2));
        var imageCount = BinaryPrimitives.ReadUInt16LittleEndian(common.AsSpan(ImageCountOffset, 2));
        if (imageCount > HisiFwpkgFormat.MaximumImageCount)
        {
            throw new InvalidDataException(
                $"FWPKG declares {imageCount} images, above the {HisiFwpkgFormat.MaximumImageCount}-image limit accepted by BurnTool.");
        }
        var totalFileSize = BinaryPrimitives.ReadUInt32LittleEndian(common.AsSpan(TotalFileSizeOffset, 4));
        var isNewFormat = HisiFwpkgFormat.IsNewFlag(flag);
        var versionNameLength = isNewFormat ? HisiFwpkgFormat.NewVersionNameLength : 0;
        var imageNameLength = isNewFormat ? HisiFwpkgFormat.NewImageNameLength : HisiFwpkgFormat.LegacyImageNameLength;
        var imageEntrySize = isNewFormat ? HisiFwpkgFormat.NewImageEntrySize : HisiFwpkgFormat.LegacyImageEntrySize;
        var headerSize = HisiFwpkgFormat.CommonHeaderSize + versionNameLength + (imageEntrySize * imageCount);
        if (headerSize > length)
        {
            throw new InvalidDataException(
                $"FWPKG header is truncated: {length} bytes available, {headerSize} required for {imageCount} images.");
        }
        if (totalFileSize < (uint)headerSize)
        {
            throw new InvalidDataException(
                $"FWPKG declares totalFileSize {totalFileSize}, below its {headerSize}-byte header.");
        }
        if (totalFileSize > (ulong)length)
        {
            throw new InvalidDataException(
                $"FWPKG declares totalFileSize {totalFileSize}, above the {length}-byte file.");
        }
        var header = new byte[headerSize];
        common.CopyTo(header, 0);
        if (headerSize > HisiFwpkgFormat.CommonHeaderSize)
        {
            stream.Position = HisiFwpkgFormat.CommonHeaderSize;
            ReadExactly(stream, header.AsSpan(HisiFwpkgFormat.CommonHeaderSize, headerSize - HisiFwpkgFormat.CommonHeaderSize),
                cancellationToken);
        }
        var versionName = isNewFormat
            ? DecodeName(header.AsSpan(HisiFwpkgFormat.CommonHeaderSize, versionNameLength), reserveTrailingNul: false, NewNameEncoding)
            : string.Empty;
        var computedCrc = Crc16Xmodem.Compute(header.AsSpan(CrcStartOffset));
        var entriesStart = HisiFwpkgFormat.CommonHeaderSize + versionNameLength;
        var images = new List<HisiFwpkgImage>(imageCount);
        var usedNames = new HashSet<string>(StringComparer.OrdinalIgnoreCase);
        for (var index = 0; index < imageCount; index++)
        {
            cancellationToken.ThrowIfCancellationRequested();
            var raw = header.AsSpan(entriesStart + (index * imageEntrySize), imageEntrySize);
            var name = DecodeName(raw[..imageNameLength], reserveTrailingNul: true,
                isNewFormat ? NewNameEncoding : LegacyNameEncoding);
            var fields = raw[imageNameLength..];
            var startIndex = BinaryPrimitives.ReadUInt32LittleEndian(fields);
            var imageSize = BinaryPrimitives.ReadUInt32LittleEndian(fields[4..]);
            var burnAddress = BinaryPrimitives.ReadUInt32LittleEndian(fields[8..]);
            var burnSize = BinaryPrimitives.ReadUInt32LittleEndian(fields[12..]);
            var typeCode = BinaryPrimitives.ReadUInt32LittleEndian(fields[16..]);
            if (imageSize > 0)
            {
                if (startIndex < (uint)headerSize)
                {
                    throw new InvalidDataException(
                        $"FWPKG image {index} '{name}' starts at {startIndex}, inside the {headerSize}-byte header.");
                }
                if ((ulong)startIndex + imageSize > totalFileSize)
                {
                    throw new InvalidDataException(
                        $"FWPKG image {index} '{name}' declares bytes {startIndex}+{imageSize}, beyond the {totalFileSize}-byte package.");
                }
            }
            else if (startIndex > totalFileSize)
            {
                throw new InvalidDataException(
                    $"FWPKG image {index} '{name}' starts at {startIndex}, beyond the {totalFileSize}-byte package.");
            }
            var outputFileName = BuildUniqueOutputName(name, index, usedNames);
            images.Add(new HisiFwpkgImage(index, name, outputFileName, startIndex, imageSize,
                burnAddress, burnSize, MapImageType(typeCode), typeCode));
        }
        return new HisiFwpkgPackage(flag, isNewFormat, versionName, storedCrc, computedCrc,
            storedCrc == computedCrc, imageCount, totalFileSize, headerSize, images);
    }

    private static void ReadExactly(Stream stream, Span<byte> buffer, CancellationToken cancellationToken)
    {
        var offset = 0;
        while (offset < buffer.Length)
        {
            cancellationToken.ThrowIfCancellationRequested();
            var chunk = Math.Min(buffer.Length - offset, HeaderReadChunkSize);
            var read = stream.Read(buffer.Slice(offset, chunk));
            cancellationToken.ThrowIfCancellationRequested();
            if (read <= 0)
            {
                throw new InvalidDataException("FWPKG header ended before the declared structure completed.");
            }
            offset += read;
        }
    }

    private static bool HasCiphertextSibling(string filePath)
    {
        try
        {
            var directory = Path.GetDirectoryName(Path.GetFullPath(filePath));
            if (string.IsNullOrEmpty(directory) || !Directory.Exists(directory))
            {
                return false;
            }
            foreach (var candidate in Directory.EnumerateFiles(directory))
            {
                if (Path.GetFileName(candidate).Contains("produce.ciphertext", StringComparison.OrdinalIgnoreCase))
                {
                    return true;
                }
            }
        }
        catch (Exception exception) when (exception is IOException or UnauthorizedAccessException or ArgumentException)
        {
        }
        return false;
    }

    private static string DecodeName(ReadOnlySpan<byte> field, bool reserveTrailingNul, Encoding encoding)
    {
        var usable = reserveTrailingNul && field.Length > 0 ? field[..^1] : field;
        var terminator = usable.IndexOf((byte)0);
        if (terminator >= 0)
        {
            usable = usable[..terminator];
        }
        return encoding.GetString(usable);
    }

    private static Encoding CreateLegacyNameEncoding()
    {
        Encoding.RegisterProvider(CodePagesEncodingProvider.Instance);
        return Encoding.GetEncoding(54936, EncoderFallback.ReplacementFallback, new DecoderReplacementFallback("\uFFFD"));
    }

    private static HisiFwpkgImageType MapImageType(uint typeCode) => typeCode switch
    {
        0 => HisiFwpkgImageType.Loader,
        1 => HisiFwpkgImageType.Normal,
        2 => HisiFwpkgImageType.KvNv,
        3 => HisiFwpkgImageType.Efuse,
        4 => HisiFwpkgImageType.Otp,
        5 => HisiFwpkgImageType.FlashBoot,
        6 => HisiFwpkgImageType.Factory,
        7 => HisiFwpkgImageType.Version,
        8 => HisiFwpkgImageType.SecurityA,
        9 => HisiFwpkgImageType.SecurityB,
        10 => HisiFwpkgImageType.SecurityC,
        11 => HisiFwpkgImageType.ProtocolA,
        12 => HisiFwpkgImageType.AppsA,
        13 => HisiFwpkgImageType.RadioConfig,
        14 => HisiFwpkgImageType.Rom,
        15 => HisiFwpkgImageType.Emmc,
        16 => HisiFwpkgImageType.Database,
        17 => HisiFwpkgImageType.FlashBoot3892,
        18 => HisiFwpkgImageType.App3321,
        19 => HisiFwpkgImageType.AppSign3321,
        20 => HisiFwpkgImageType.Bt3321,
        21 => HisiFwpkgImageType.BtSign3321,
        22 => HisiFwpkgImageType.Dsp3321,
        23 => HisiFwpkgImageType.DspSign3321,
        24 => HisiFwpkgImageType.SsbSha3321,
        25 => HisiFwpkgImageType.SsbSign3321,
        26 => HisiFwpkgImageType.Dsp1_3321,
        27 => HisiFwpkgImageType.Dsp1Sign_3321,
        28 => HisiFwpkgImageType.SmallSsb,
        29 => HisiFwpkgImageType.SmallSsbSha,
        30 => HisiFwpkgImageType.SsbAddKeystore,
        31 => HisiFwpkgImageType.SsbAddCertificate,
        32 => HisiFwpkgImageType.DfuBs25,
        33 => HisiFwpkgImageType.InitSpi2131,
        40 => HisiFwpkgImageType.Ddr,
        41 => HisiFwpkgImageType.UbootOrigin,
        42 => HisiFwpkgImageType.EsbcUart,
        43 => HisiFwpkgImageType.EsbcFastboot,
        44 => HisiFwpkgImageType.AllFastboot,
        45 => HisiFwpkgImageType.Esbc,
        46 => HisiFwpkgImageType.Uboot,
        47 => HisiFwpkgImageType.Kernel,
        48 => HisiFwpkgImageType.RootfsRw,
        49 => HisiFwpkgImageType.RootfsRo,
        50 => HisiFwpkgImageType.FwkJffs2,
        51 => HisiFwpkgImageType.FwkSquashfs,
        100 => HisiFwpkgImageType.FlashBin3321,
        101 => HisiFwpkgImageType.EmmcBin3321,
        102 => HisiFwpkgImageType.Sha3321,
        103 => HisiFwpkgImageType.OtpBin3321,
        104 => HisiFwpkgImageType.CompressedBin,
        _ => HisiFwpkgImageType.Unknown,
    };

    private static string BuildUniqueOutputName(string name, int index, HashSet<string> usedNames)
    {
        var fallback = "image-" + index.ToString(CultureInfo.InvariantCulture) + ".bin";
        var trimmed = name.Trim();
        var separator = trimmed.LastIndexOfAny(['/', '\\']);
        if (separator >= 0)
        {
            trimmed = trimmed[(separator + 1)..];
        }
        trimmed = trimmed.Trim();
        var builder = new StringBuilder(trimmed.Length);
        foreach (var character in trimmed)
        {
            if (character < ' ' || character is '/' or '\\' || InvalidFileNameChars.Contains(character))
            {
                builder.Append('_');
            }
            else
            {
                builder.Append(character);
            }
        }
        var safe = builder.ToString().TrimEnd(' ', '.');
        if (safe.Length == 0 || safe is "." or "..")
        {
            safe = fallback;
        }
        if (IsReservedDeviceName(safe))
        {
            safe = "_" + safe;
        }
        if (safe.Length > NameFieldLimit)
        {
            safe = safe[..NameFieldLimit].TrimEnd(' ', '.');
            if (safe.Length == 0)
            {
                safe = fallback;
            }
        }
        var candidate = safe;
        var suffix = 1;
        while (!usedNames.Add(candidate))
        {
            var stem = Path.GetFileNameWithoutExtension(safe);
            var extension = Path.GetExtension(safe);
            candidate = stem + "-" + suffix.ToString(CultureInfo.InvariantCulture) + extension;
            suffix++;
        }
        return candidate;
    }

    private static bool IsReservedDeviceName(string name)
    {
        var dot = name.IndexOf('.');
        var stem = (dot >= 0 ? name[..dot] : name).TrimEnd(' ');
        if (stem.Length == 3)
        {
            return stem.Equals("CON", StringComparison.OrdinalIgnoreCase)
                || stem.Equals("PRN", StringComparison.OrdinalIgnoreCase)
                || stem.Equals("AUX", StringComparison.OrdinalIgnoreCase)
                || stem.Equals("NUL", StringComparison.OrdinalIgnoreCase);
        }
        if (stem.Length == 4
            && (stem.StartsWith("COM", StringComparison.OrdinalIgnoreCase)
                || stem.StartsWith("LPT", StringComparison.OrdinalIgnoreCase)))
        {
            return stem[3] is >= '1' and <= '9';
        }
        return false;
    }
}