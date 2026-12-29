using System.Buffers.Binary;
using System.Globalization;
using UotanStudio.Core;
using UotanStudio.Core.IO;

namespace UotanStudio.Firmware.Formats.HisiFwpkg;

/// <summary>
/// Detection, metadata reading and unpacking entry point for HiSilicon FWPKG firmware packages.
/// <para>海思 FWPKG 固件包的检测、元数据读取与解包入口。</para>
/// </summary>
/// <remarks>
/// FWPKG is read-only here: entries are listed and extracted as stored and never repacked. The CRC-16 recorded in
/// the header must match before metadata is reported or any payload is written. Legacy entry names decode as GB18030
/// (GBK superset) and new-format version/entry names as UTF-8, with <c>U+FFFD</c> replacing malformed bytes; exported
/// file names are then sanitized and de-duplicated. AES-encrypted packages are not decrypted; parsing such a package
/// fails explicitly and leaves the input file untouched.
/// <para>此处 FWPKG 只读：条目按存储原样列出并提取，不重打包。报告元数据或写出任何负载之前，头部记录的
/// CRC-16 必须一致。旧版条目名按 GB18030（GBK 超集）解码，新格式版本名与条目名按 UTF-8 解码，畸形字节替换为
/// <c>U+FFFD</c>；导出的文件名随后经过净化与去重。AES 加密包不解密；解析此类包会明确失败并保持输入文件不变。</para>
/// </remarks>
public sealed class HisiFwpkgFormatHandler : ReadonlyFormatHandlerBase
{
    private const int CopyBufferSize = 1024 * 1024;

    private readonly Func<string, Stream> _openRead;

    /// <summary>
    /// Initializes a handler that opens package payloads with the default read-only file stream.
    /// <para>初始化处理器，使用默认只读文件流打开包载荷。</para>
    /// </summary>
    public HisiFwpkgFormatHandler()
        : this(static path => OpenRead(path))
    {
    }

    internal HisiFwpkgFormatHandler(Func<string, Stream> openRead)
    {
        ArgumentNullException.ThrowIfNull(openRead);
        _openRead = openRead;
    }

    /// <summary>Display name of the HiSilicon FWPKG package format.
    /// <para>海思 FWPKG 包格式的显示名称。</para></summary>
    /// <value>The constant <c>HiSilicon FWPKG Package</c>, also the <see cref="FormatDetector"/> registration key.
    /// <para>常量 <c>HiSilicon FWPKG Package</c>，同时作为 <see cref="FormatDetector"/> 的注册键。</para></value>
    public override string FormatName => "HiSilicon FWPKG Package";

    /// <summary>Extensions this handler claims before content inspection.
    /// <para>在内容检查之前本处理器声明认领的扩展名。</para></summary>
    /// <value>The single extension <c>fwpkg</c>; the header flag and structural bounds still decide acceptance.
    /// <para>仅有 <c>fwpkg</c> 一个扩展名；是否接受仍由头部标志与结构边界决定。</para></value>
    public override IReadOnlyList<string> FileExtensions => ["fwpkg"];

    /// <summary>
    /// Determines whether the file starts with a supported FWPKG flag and leaves room for its declared header.
    /// <para>判断文件是否以受支持的 FWPKG 标志开头，并为声明的头部留出足够空间。</para>
    /// </summary>
    /// <param name="filePath">Candidate file path; blank, absent or unreadable paths never match.
    /// <para>候选文件路径；空白、不存在或不可读的路径绝不匹配。</para></param>
    /// <returns><see langword="true"/> when the first 12 bytes carry a supported legacy or new flag, the image count is
    /// at most <see cref="HisiFwpkgFormat.MaximumImageCount"/> and the file is at least as long as the declared header
    /// and entry table. The CRC is not checked here and path-encrypted content never matches.
    /// <para>前 12 字节携带受支持的旧版或新版标志、镜像数量不超过 <see cref="HisiFwpkgFormat.MaximumImageCount"/>，
    /// 且文件长度不少于声明的头部与条目表时为 <see langword="true"/>。此处不校验 CRC，加密内容绝不匹配。</para></returns>
    public override bool CanHandle(string filePath)
    {
        if (string.IsNullOrWhiteSpace(filePath) || !File.Exists(filePath))
        {
            return false;
        }
        try
        {
            using var stream = OpenRead(filePath);
            Span<byte> header = stackalloc byte[HisiFwpkgFormat.CommonHeaderSize];
            if (stream.ReadAtLeast(header, header.Length, throwOnEndOfStream: false) < header.Length)
            {
                return false;
            }
            var flag = BinaryPrimitives.ReadUInt32LittleEndian(header);
            if (!HisiFwpkgFormat.IsSupportedFlag(flag))
            {
                return false;
            }
            var imageCount = BinaryPrimitives.ReadUInt16LittleEndian(header[6..]);
            if (imageCount > HisiFwpkgFormat.MaximumImageCount)
            {
                return false;
            }
            var isNewFormat = HisiFwpkgFormat.IsNewFlag(flag);
            var versionNameLength = isNewFormat ? HisiFwpkgFormat.NewVersionNameLength : 0;
            var imageEntrySize = isNewFormat ? HisiFwpkgFormat.NewImageEntrySize : HisiFwpkgFormat.LegacyImageEntrySize;
            var headerSize = HisiFwpkgFormat.CommonHeaderSize + versionNameLength + ((long)imageEntrySize * imageCount);
            return stream.Length >= headerSize;
        }
        catch (Exception exception) when (exception is IOException or UnauthorizedAccessException or ArgumentException)
        {
            return false;
        }
    }

    /// <summary>
    /// Reads the FWPKG header, version name and image table without extracting payloads.
    /// <para>读取 FWPKG 头部、版本名与镜像表，不提取负载。</para>
    /// </summary>
    /// <param name="filePath">Package to inspect; opened read-only and never modified.
    /// <para>待检查的包；以只读方式打开且不会被修改。</para></param>
    /// <param name="cancellationToken">Cancels the read between header and table steps and between entries.
    /// <para>在头部与表读取步骤之间以及条目之间取消读取。</para></param>
    /// <returns>On success, the image names in <see cref="FirmwareOpResult.Entries"/> and the keys <c>Format</c>,
    /// <c>HeaderKind</c>, <c>Flag</c>, <c>ImageCount</c>, <c>TotalFileSize</c>, <c>HeaderSize</c>, <c>CrcStored</c>,
    /// <c>CrcComputed</c>, <c>CrcStatus</c> and, for a non-empty new-format version name, <c>Version</c>. A CRC mismatch,
    /// a malformed package, an encryption sidecar or an I/O failure returns a failure result.
    /// <para>成功时 <see cref="FirmwareOpResult.Entries"/> 为镜像名，<see cref="FirmwareOpResult.Metadata"/> 包含
    /// <c>Format</c>、<c>HeaderKind</c>、<c>Flag</c>、<c>ImageCount</c>、<c>TotalFileSize</c>、<c>HeaderSize</c>、
    /// <c>CrcStored</c>、<c>CrcComputed</c>、<c>CrcStatus</c>，新格式版本名非空时还包含 <c>Version</c>。CRC 不一致、
    /// 包畸形、存在加密旁文件或 I/O 失败时返回失败结果。</para></returns>
    /// <exception cref="OperationCanceledException"><paramref name="cancellationToken"/> was signalled.
    /// <para><paramref name="cancellationToken"/> 已被触发。</para></exception>
    public override Task<FirmwareOpResult> ReadMetadataAsync(string filePath, CancellationToken cancellationToken = default)
    {
        try
        {
            cancellationToken.ThrowIfCancellationRequested();
            var package = HisiFwpkgReader.Read(filePath, cancellationToken);
            if (!package.CrcMatches)
            {
                return Task.FromResult(FirmwareOpResult.Fail(CrcMismatchMessage(package)));
            }
            var metadata = new Dictionary<string, string>
            {
                ["Format"] = FormatName,
                ["HeaderKind"] = package.IsNewFormat ? "New" : "Legacy",
                ["Flag"] = "0x" + package.Flag.ToString("X8", CultureInfo.InvariantCulture),
                ["ImageCount"] = package.Images.Count.ToString(CultureInfo.InvariantCulture),
                ["TotalFileSize"] = package.TotalFileSize.ToString(CultureInfo.InvariantCulture),
                ["HeaderSize"] = package.HeaderSize.ToString(CultureInfo.InvariantCulture),
                ["CrcStored"] = "0x" + package.StoredCrc.ToString("X4", CultureInfo.InvariantCulture),
                ["CrcComputed"] = "0x" + package.ComputedCrc.ToString("X4", CultureInfo.InvariantCulture),
                ["CrcStatus"] = "Verified",
            };
            if (package.VersionName.Length > 0)
            {
                metadata["Version"] = package.VersionName;
            }
            var entries = new List<string>(package.Images.Count);
            foreach (var image in package.Images)
            {
                entries.Add(image.Name.Length > 0 ? image.Name : image.OutputFileName);
            }
            var versionPrefix = package.VersionName.Length > 0 ? " " + package.VersionName : string.Empty;
            return Task.FromResult(FirmwareOpResult.Ok(
                $"HiSilicon FWPKG{versionPrefix}: {package.Images.Count} images", entries: entries, metadata: metadata));
        }
        catch (OperationCanceledException)
        {
            throw;
        }
        catch (Exception exception) when (exception is IOException or InvalidDataException or ArgumentException or OverflowException or UnauthorizedAccessException)
        {
            return Task.FromResult(FirmwareOpResult.Fail(exception.Message));
        }
    }

    /// <summary>
    /// Extracts every selected FWPKG image into the output directory as a flat file.
    /// <para>把每个选中的 FWPKG 镜像作为平铺文件提取到输出目录。</para>
    /// </summary>
    /// <param name="filePath">Package to unpack; opened read-only and never overwritten even when the output directory
    /// also holds the input file. <para>待解包的包；以只读方式打开，即使输出目录也存放输入文件也不会被覆盖。</para></param>
    /// <param name="outputDirectory">Destination directory, created when absent. Every file lands directly inside it;
    /// entry names that are empty, traverse paths, collide case-insensitively or match an existing directory are
    /// sanitized or renamed, and the actual file names appear in the result entries.
    /// <para>目标目录，不存在时创建。所有文件都直接落在其中；为空、含路径穿越、忽略大小写重复或与已有目录同名的
    /// 条目名会被净化或改名，实际文件名出现在结果条目中。</para></param>
    /// <param name="options">Entry selection (matched case-insensitively against the stored name and the sanitized export
    /// name), per-entry output ceiling, overwrite policy and progress sink; <see langword="null"/> extracts everything
    /// with defaults. <see cref="UnpackOptions.Overwrite"/> <see langword="false"/> fails before writing when a target
    /// file already exists. <see cref="UnpackOptions.VerifyChecksums"/> is always satisfied because the FWPKG header
    /// CRC is verified unconditionally.
    /// <para>条目选择（按存储名与净化后的导出名忽略大小写匹配）、单条目输出上限、覆盖策略与进度回调；传
    /// <see langword="null"/> 时按默认值全部解出。<see cref="UnpackOptions.Overwrite"/> 为 <see langword="false"/>
    /// 且目标文件已存在时会在写出前失败。FWPKG 头部 CRC 始终校验，因此
    /// <see cref="UnpackOptions.VerifyChecksums"/> 恒被满足。</para></param>
    /// <param name="cancellationToken">Observed before and during each entry copy; cancellation rethrows
    /// <see cref="OperationCanceledException"/> and removes the unfinished staging file.
    /// <para>在每个条目复制前后与复制过程中观察；取消会重抛 <see cref="OperationCanceledException"/> 并删除未完成的
    /// 暂存文件。</para></param>
    /// <returns>On success, the written file names in <see cref="FirmwareOpResult.Entries"/>, their sizes in
    /// <see cref="FirmwareOpResult.Components"/>, and a count summary. A CRC mismatch, a malformed package, an
    /// unsupported or encrypted package, an exceeded output limit or an I/O failure returns a failure result.
    /// <para>成功时 <see cref="FirmwareOpResult.Entries"/> 为已写出文件名，<see cref="FirmwareOpResult.Components"/>
    /// 为其大小，并给出数量摘要。CRC 不一致、包畸形、不支持的格式或加密包、超出输出上限或 I/O 失败时返回失败结果。</para></returns>
    /// <exception cref="OperationCanceledException"><paramref name="cancellationToken"/> was signalled.
    /// <para><paramref name="cancellationToken"/> 已被触发。</para></exception>
    public override async Task<FirmwareOpResult> UnpackAsync(string filePath, string outputDirectory,
        UnpackOptions? options = null, CancellationToken cancellationToken = default)
    {
        cancellationToken.ThrowIfCancellationRequested();
        var written = new List<string>();
        var components = new List<FirmwareComponent>();
        try
        {
            options ??= new UnpackOptions();
            var selected = options.CreateSelectedEntrySet();
            Directory.CreateDirectory(outputDirectory);
            var package = HisiFwpkgReader.Read(filePath, cancellationToken);
            if (!package.CrcMatches)
            {
                return FirmwareOpResult.Fail(CrcMismatchMessage(package));
            }
            var planned = PlanOutputs(package, selected, outputDirectory, filePath, options);
            if (planned.Count == 0)
            {
                return FirmwareOpResult.Ok($"Extracted 0 images from FWPKG to {outputDirectory}");
            }
            var buffer = new byte[CopyBufferSize];
            await using var stream = _openRead(filePath);
            foreach (var item in planned)
            {
                cancellationToken.ThrowIfCancellationRequested();
                var staging = TempFileHelper.CreateAdjacentPath(item.Destination);
                try
                {
                    await CopyImageAsync(stream, item.Image, staging, buffer, cancellationToken).ConfigureAwait(false);
                    AtomicPublish.Publish(staging, item.Destination);
                }
                finally
                {
                    TempFileHelper.SafeDelete(staging);
                }
                written.Add(item.Name);
                components.Add(FirmwareComponent.Of(item.Name, item.Image.ImageSize));
                options.Progress?.Report(written.Count * 100.0 / planned.Count, item.Name);
            }
            return FirmwareOpResult.Ok($"Extracted {written.Count} images from FWPKG to {outputDirectory}",
                entries: written, components: components);
        }
        catch (OperationCanceledException)
        {
            throw;
        }
        catch (Exception exception) when (exception is IOException or InvalidDataException or ArgumentException or OverflowException or UnauthorizedAccessException)
        {
            return FirmwareOpResult.Fail(exception.Message);
        }
    }

    private static List<PlannedOutput> PlanOutputs(HisiFwpkgPackage package, HashSet<string>? selected,
        string outputDirectory, string inputPath, UnpackOptions options)
    {
        var root = Path.GetFullPath(outputDirectory);
        var inputFullPath = Path.GetFullPath(inputPath);
        var comparison = OperatingSystem.IsWindows() ? StringComparison.OrdinalIgnoreCase : StringComparison.Ordinal;
        var reserved = new HashSet<string>(package.Images.Select(image => image.OutputFileName), StringComparer.OrdinalIgnoreCase);
        var used = new HashSet<string>(StringComparer.OrdinalIgnoreCase);
        var result = new List<PlannedOutput>();
        foreach (var image in package.Images)
        {
            if (selected is not null && !selected.Contains(image.Name) && !selected.Contains(image.OutputFileName))
            {
                continue;
            }
            if (image.ImageSize > options.MaximumOutputBytes)
            {
                throw new InvalidDataException(
                    $"FWPKG image '{image.Name}' declares {image.ImageSize} bytes, above the {options.MaximumOutputBytes}-byte limit.");
            }
            var candidate = image.OutputFileName;
            var destination = BuildContainedPath(root, candidate);
            if (Directory.Exists(destination) || used.Contains(candidate)
                || string.Equals(destination, inputFullPath, comparison))
            {
                candidate = FindAlternateName(image.OutputFileName, reserved, used, root, inputFullPath, comparison);
                destination = BuildContainedPath(root, candidate);
            }
            used.Add(candidate);
            if (!options.Overwrite && File.Exists(destination))
            {
                throw new IOException($"Output already exists: {destination}");
            }
            result.Add(new PlannedOutput(image, candidate, destination));
        }
        return result;
    }

    private static string FindAlternateName(string baseName, HashSet<string> reserved, HashSet<string> used,
        string root, string inputFullPath, StringComparison comparison)
    {
        var stem = Path.GetFileNameWithoutExtension(baseName);
        var extension = Path.GetExtension(baseName);
        for (var suffix = 2; suffix < 10000; suffix++)
        {
            var candidate = stem + "_" + suffix.ToString(CultureInfo.InvariantCulture) + extension;
            if (reserved.Contains(candidate) || used.Contains(candidate))
            {
                continue;
            }
            var destination = BuildContainedPath(root, candidate);
            if (Directory.Exists(destination) || string.Equals(destination, inputFullPath, comparison))
            {
                continue;
            }
            return candidate;
        }
        throw new IOException($"Unable to find a free output name for FWPKG image '{baseName}'.");
    }

    private static string BuildContainedPath(string root, string fileName)
    {
        var prefix = Path.EndsInDirectorySeparator(root) ? root : root + Path.DirectorySeparatorChar;
        var full = Path.GetFullPath(Path.Combine(root, fileName));
        var comparison = OperatingSystem.IsWindows() ? StringComparison.OrdinalIgnoreCase : StringComparison.Ordinal;
        if (full.Length <= prefix.Length || !full.StartsWith(prefix, comparison))
        {
            throw new InvalidDataException($"FWPKG output name '{fileName}' escapes the output directory.");
        }
        return full;
    }

    private static async Task CopyImageAsync(Stream source, HisiFwpkgImage image, string stagingPath, byte[] buffer,
        CancellationToken cancellationToken)
    {
        source.Position = image.StartIndex;
        var remaining = (long)image.ImageSize;
        await using var output = new FileStream(stagingPath, FileMode.CreateNew, FileAccess.Write, FileShare.None,
            buffer.Length, FileOptions.Asynchronous | FileOptions.SequentialScan);
        while (remaining > 0)
        {
            cancellationToken.ThrowIfCancellationRequested();
            var chunk = (int)Math.Min(buffer.Length, remaining);
            var read = await source.ReadAsync(buffer.AsMemory(0, chunk), cancellationToken).ConfigureAwait(false);
            if (read <= 0)
            {
                throw new InvalidDataException(
                    $"FWPKG image '{image.Name}' ends before its declared {image.ImageSize} bytes.");
            }
            await output.WriteAsync(buffer.AsMemory(0, read), cancellationToken).ConfigureAwait(false);
            remaining -= read;
        }
        await output.FlushAsync(cancellationToken).ConfigureAwait(false);
    }

    private static string CrcMismatchMessage(HisiFwpkgPackage package)
        => $"FWPKG CRC mismatch: stored 0x{package.StoredCrc.ToString("X4", CultureInfo.InvariantCulture)}, computed 0x{package.ComputedCrc.ToString("X4", CultureInfo.InvariantCulture)}.";

    private static FileStream OpenRead(string filePath)
        => new(filePath, FileMode.Open, FileAccess.Read, FileShare.Read, 64 * 1024,
            FileOptions.Asynchronous | FileOptions.SequentialScan);

    private readonly record struct PlannedOutput(HisiFwpkgImage Image, string Name, string Destination);
}