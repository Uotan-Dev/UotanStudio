using System.Buffers;
using System.IO.Compression;

using UotanStudio.Compress.Formats.Zip;
using UotanStudio.Core;
using UotanStudio.Diagnostics;
using UotanStudio.Firmware.Formats.Gpt;
using UotanStudio.Firmware.Formats.Lp;

namespace UotanStudio.Firmware.Application.Containers;

/// <summary>
/// Result of one targeted extraction: extracted inner entries and their output file paths.
/// <para>一次定向提取的结果：成功提取的容器内部条目及其输出文件路径。</para>
/// </summary>
/// <param name="Entries">Inner entry names (partition names or ZIP paths). <para>内部条目名（分区名或 ZIP 内路径）。</para></param>
/// <param name="OutputPaths">Output absolute paths, one-to-one with <paramref name="Entries"/>. <para>输出文件绝对路径，与 <paramref name="Entries"/> 一一对应。</para></param>
public sealed record ContainerExtractionResult(IReadOnlyList<string> Entries, IReadOnlyList<string> OutputPaths)
{
    /// <summary>Empty result (nothing extracted or all failed). <para>空结果（无提取或全部失败）。</para></summary>
    /// <value>Shared immutable empty instance with both lists empty. <para>共享的不可变空实例，两个列表均为空。</para></value>
    public static ContainerExtractionResult Empty { get; } = new([], []);
}

/// <summary>
/// Extracts selected entries from a container into an explicit output directory, defaulting to the directory beside the container when none is given. Super partitions are stream-cropped by LP extents, payload partitions through PayloadParser.ExtractAsync, ZIP members by entry path, HarmonyOS update.bin components through the registered update.bin handler, and vendor or archive packages through the format handler that accepted them.
/// <para>把容器中选定的条目解包到显式输出目录，未指定时默认输出到容器旁。Super 分区按 LP extent 流式裁剪，payload 分区经 PayloadParser.ExtractAsync，ZIP 成员按条目路径流式解出，HarmonyOS update.bin 组件经已注册的 update.bin 处理器解出，厂商或归档包则经接受该文件的格式处理器解出。</para>
/// </summary>
public static class ContainerEntryExtractor
{
    /// <summary>Default extraction budget: 64 GiB of decompressed output per call.
    /// <para>默认提取预算：每次调用最多 64 GiB 解压输出。</para></summary>
    public const long DefaultMaximumOutputBytes = 64L * 1024 * 1024 * 1024;

    /// <summary>Deepest sub-directory the produced-file lookup walks below the output directory.
    /// <para>产物文件查找在输出目录下允许下探的最深层级。</para></summary>
    private const int MaximumProducedPathDepth = 4;

    /// <summary>Number of directory entries the produced-file lookup may inspect per call.
    /// <para>单次调用中产物文件查找最多检查的目录项数量。</para></summary>
    private const int MaximumProducedFileCandidates = 4096;

    /// <summary>Extracts the selected entries from a container (sync wrapper for background threads).
    /// <para>从容器按勾选条目定向提取（同步包装，供后台线程调用）。</para></summary>
    /// <param name="containerPath">Container file path.<para>容器文件路径。</para></param>
    /// <param name="selectedNames">Selected inner entries: super/payload partition names, update.bin component names, or full ZIP entry paths.
    /// <para>勾选的内部条目：super/payload 分区名、update.bin 组件名，或 ZIP 条目完整路径。</para></param>
    /// <param name="fromPayloadOnly">Extract payload partitions only (true when a ZIP's payload section alone is selected).
    /// <para>仅提取 payload 分区（ZIP 容器只勾选 payload 部分时为 true）。</para></param>
    /// <param name="cancellationToken">Cancellation token.<para>取消令牌。</para></param>
    /// <param name="outputDirectory">Output directory; when <see langword="null"/>, next to the container.
    /// <para>输出目录；<see langword="null"/> 时输出到容器所在目录。</para></param>
    /// <param name="progress">0-100 percent progress.<para>0-100 百分比进度。</para></param>
    /// <param name="byteProgress">Cumulative processed bytes and total.<para>累计已处理字节与总量。</para></param>
    /// <param name="maximumOutputBytes">Decompressed output byte budget; exceeded is rejected so an untrusted container cannot fill the disk.
    /// <para>解压输出字节上限；超过即拒绝，防止不可信容器耗尽磁盘。</para></param>
    /// <returns>The extraction result.<para>提取结果。</para></returns>
    public static async Task<ContainerExtractionResult> ExtractAsync(
        string containerPath,
        IReadOnlyList<string> selectedNames,
        bool fromPayloadOnly = false,
        CancellationToken cancellationToken = default, string? outputDirectory = null, IProgress<double>? progress = null,
        IProgress<(long Processed, long Total)>? byteProgress = null, long maximumOutputBytes = DefaultMaximumOutputBytes)
    {
        if (string.IsNullOrWhiteSpace(containerPath) || !File.Exists(containerPath)
            || selectedNames is null || selectedNames.Count == 0)
        {
            return ContainerExtractionResult.Empty;
        }

        outputDirectory ??= Path.GetDirectoryName(containerPath) ?? ".";
        Directory.CreateDirectory(outputDirectory);
        var kind = ContainerStructureAnalyzer.Analyze(containerPath).Kind;
        return kind switch
        {
            ContainerKind.Super => await ExtractSuperAsync(containerPath, selectedNames, cancellationToken, outputDirectory, progress, byteProgress, maximumOutputBytes).ConfigureAwait(false),
            ContainerKind.Payload => await ExtractPayloadAsync(containerPath, selectedNames, cancellationToken, outputDirectory, progress, byteProgress).ConfigureAwait(false),
            ContainerKind.Zip => await ExtractZipAsync(containerPath, selectedNames, fromPayloadOnly, cancellationToken, outputDirectory, progress, byteProgress, maximumOutputBytes).ConfigureAwait(false),
            ContainerKind.UpdateBin => await ExtractUpdateBinAsync(containerPath, selectedNames, cancellationToken, outputDirectory, progress, byteProgress, maximumOutputBytes).ConfigureAwait(false),
            ContainerKind.Vendor => await ExtractVendorAsync(containerPath, selectedNames, cancellationToken, outputDirectory, progress, byteProgress, maximumOutputBytes).ConfigureAwait(false),
            _ => ContainerExtractionResult.Empty
        };
    }

    /// <summary>
    /// Crops standalone imgs from a super image by partition names (LP extents located from metadata,
    /// copied segment by segment).
    /// <para>从 super 镜像按分区名流式裁剪出独立 img（读取 LP 元数据定位 extent，逐段复制）。</para>
    /// </summary>
    private static async Task<ContainerExtractionResult> ExtractSuperAsync(
        string containerPath, IReadOnlyList<string> partitionNames, CancellationToken cancellationToken, string outputDirectory, IProgress<double>? progress, IProgress<(long Processed, long Total)>? byteProgress, long maximumOutputBytes)
    {
        var metadata = MetadataReader.ReadFromImageFile(containerPath);
        var sectorSize = (long)MetadataFormat.LP_SECTOR_SIZE;
        var names = new HashSet<string>(partitionNames, StringComparer.OrdinalIgnoreCase);
        var outputNames = new List<string>();
        var outputPaths = new List<string>();

        var selectedPartitions = metadata.Partitions.Where(partition => names.Contains(partition.NameString)).ToArray();
        if (selectedPartitions.Length != names.Count) throw ErrorCodeTag.Tag(new InvalidDataException("A selected LP partition is missing."), FirmwareErrorCodes.UnsupportedFormat);
        long totalBytes = 0;
        foreach (var partition in selectedPartitions)
            foreach (var extent in metadata.Extents.GetRange(checked((int)partition.FirstExtentIndex), checked((int)partition.NumExtents)))
                totalBytes = checked(totalBytes + checked((long)extent.NumSectors * sectorSize));
        if (totalBytes > maximumOutputBytes) throw ErrorCodeTag.Tag(new InvalidDataException("Selected LP partitions exceed the extraction budget."), FirmwareErrorCodes.UnsupportedFormat);
        long copiedBytes = 0;
        progress?.Report(0);
        byteProgress?.Report((0, totalBytes));
        await using var container = MetadataReader.OpenImage(containerPath);
        foreach (var partition in metadata.Partitions)
        {
            if (!names.Contains(partition.NameString))
            {
                continue;
            }

            cancellationToken.ThrowIfCancellationRequested();
            var outputPath = BuildOutputPath(Path.Combine(outputDirectory, Path.GetFileName(containerPath)), partition.NameString);
            var temporary = outputPath + ".extract-" + Guid.NewGuid().ToString("N");
            try
            {
                await using (var output = new FileStream(temporary, FileMode.CreateNew, FileAccess.Write, FileShare.None, 64 * 1024, FileOptions.Asynchronous))
                {

                    ulong sectors = 0;
                    for (var i = 0; i < partition.NumExtents; i++)
                    {
                        var extent = metadata.Extents[(int)partition.FirstExtentIndex + i];
                        var extentBytes = checked((long)extent.NumSectors * sectorSize);
                        if (extent.TargetType == MetadataFormat.LP_TARGET_TYPE_ZERO)
                        {
                            output.Seek(extentBytes, SeekOrigin.Current);
                        }
                        else
                        {
                            if (extent.TargetType != MetadataFormat.LP_TARGET_TYPE_LINEAR || extent.TargetSource != 0)
                                throw ErrorCodeTag.Tag(new InvalidDataException("Missing backing device or unsupported LP extent."), FirmwareErrorCodes.UnsupportedFormat);
                            var offset = checked((long)extent.TargetData * sectorSize);
                            if (offset > container.Length || extentBytes > container.Length - offset)
                                throw ErrorCodeTag.Tag(new InvalidDataException("LP extent exceeds the source image."), FirmwareErrorCodes.UnsupportedFormat);
                            container.Seek(offset, SeekOrigin.Begin);
                            await CopyWithProgressAsync(container, output, extentBytes, copiedBytes, totalBytes, progress, cancellationToken, byteProgress).ConfigureAwait(false);
                        }

                        copiedBytes = checked(copiedBytes + extentBytes);
                        progress?.Report(totalBytes > 0 ? copiedBytes * 100.0 / totalBytes : 100);
                        byteProgress?.Report((copiedBytes, totalBytes));
                        sectors = checked(sectors + extent.NumSectors);
                    }

                    output.SetLength(checked((long)sectors * sectorSize));
                }
                cancellationToken.ThrowIfCancellationRequested();
                File.Move(temporary, outputPath);
            }
            finally { File.Delete(temporary); }
            outputNames.Add(partition.NameString);
            outputPaths.Add(outputPath);
        }

        progress?.Report(100);
        byteProgress?.Report((totalBytes, totalBytes));
        return new ContainerExtractionResult(outputNames, outputPaths);
    }

    /// <summary>
    /// Extracts partitions from a payload by name via <c>PayloadParser.ExtractAsync</c>
    /// (output next to the container).
    /// <para>经 <c>PayloadParser.ExtractAsync</c> 按分区名从 payload 提取（输出到容器所在目录）。</para>
    /// </summary>
    private static async Task<ContainerExtractionResult> ExtractPayloadAsync(
        string containerPath, IReadOnlyList<string> partitionNames, CancellationToken cancellationToken, string outputDirectory,
        IProgress<double>? progress, IProgress<(long Processed, long Total)>? byteProgress = null)
    {
        var outputDir = outputDirectory;
        await global::UotanStudio.Firmware.Formats.Payload.PayloadParser.ExtractAsync(
            containerPath, [.. partitionNames], outputDir, cancellationToken, byteProgress: new CallbackProgress<(long Processed, long Total)>(sample =>
            {
                progress?.Report(sample.Total > 0 ? sample.Processed * 100.0 / sample.Total : 0);
                byteProgress?.Report(sample);
            })).ConfigureAwait(false);
        progress?.Report(100);

        List<string> outputNames = new(partitionNames.Count);
        List<string> outputPaths = new(partitionNames.Count);
        foreach (var name in partitionNames)
        {
            var path = Path.Combine(outputDir, name + ".img");
            if (File.Exists(path))
            {
                outputNames.Add(name);
                outputPaths.Add(path);
            }
            else
            {
                throw new InvalidOperationException($"Payload partition '{name}' was not extracted.");
            }
        }

        await Task.CompletedTask.ConfigureAwait(false);
        return new ContainerExtractionResult(outputNames, outputPaths);
    }

    /// <summary>
    /// Extracts selected components from a HarmonyOS update.bin through its registered handler, writing the
    /// package's own output names (for example <c>system.img</c> and <c>BOARD.list</c>) into the output directory.
    /// <para>经已注册的 HarmonyOS update.bin 处理器解出选中组件，按包自身的输出名（如 <c>system.img</c> 与
    /// <c>BOARD.list</c>）写入输出目录。</para>
    /// </summary>
    private static async Task<ContainerExtractionResult> ExtractUpdateBinAsync(
        string containerPath, IReadOnlyList<string> selectedNames, CancellationToken cancellationToken,
        string outputDirectory, IProgress<double>? progress,
        IProgress<(long Processed, long Total)>? byteProgress, long maximumOutputBytes)
    {
        var names = new HashSet<string>(selectedNames, StringComparer.OrdinalIgnoreCase);
        long totalBytes;
        using (var stream = new FileStream(containerPath, FileMode.Open, FileAccess.Read, FileShare.Read,
            64 * 1024, FileOptions.SequentialScan))
        {
            var package = global::UotanStudio.Firmware.Formats.HarmonyUpdateBin.HarmonyUpdateBinReader.Read(stream, stream.Length,
                cancellationToken);
            var selected = package.Components
                .Where(component => names.Contains(component.Name) || names.Contains(component.OutputName))
                .ToArray();
            if (selected.Length != names.Count)
            {
                throw ErrorCodeTag.Tag(new InvalidDataException("A selected update.bin component is missing or duplicated."), FirmwareErrorCodes.UnsupportedFormat);
            }

            totalBytes = selected.Sum(component => component.Size);
        }

        if (totalBytes > maximumOutputBytes)
        {
            throw ErrorCodeTag.Tag(new InvalidDataException("Selected update.bin components exceed the extraction budget."), FirmwareErrorCodes.UnsupportedFormat);
        }

        var options = new UnpackOptions
        {
            SelectedEntries = [.. names],
            Overwrite = true,
            MaximumOutputBytes = maximumOutputBytes,
            Progress = progress is null && byteProgress is null
                ? null
                : new UpdateBinProgress(progress, byteProgress, totalBytes)
        };
        var unpacked = await new global::UotanStudio.Firmware.Formats.HarmonyUpdateBin.HarmonyUpdateBinFormatHandler()
            .UnpackComponentsAsync(containerPath, outputDirectory, options, cancellationToken).ConfigureAwait(false);
        if (!unpacked.Success)
        {
            throw new InvalidDataException(unpacked.Summary);
        }

        progress?.Report(100);
        byteProgress?.Report((totalBytes, totalBytes));
        var outputPaths = new List<string>(unpacked.Entries.Count);
        foreach (var name in unpacked.Entries)
        {
            var path = Path.Combine(outputDirectory, name);
            if (!File.Exists(path))
            {
                throw new InvalidOperationException($"update.bin component '{name}' was not extracted.");
            }

            outputPaths.Add(path);
        }

        return new ContainerExtractionResult([.. unpacked.Entries], outputPaths);
    }

    /// <summary>
    /// Maps the update.bin handler's percentage reports to the container extractor's percent and byte sinks.
    /// <para>把 update.bin 处理器的百分比报告映射到容器提取器的百分比与字节输出槽。</para>
    /// </summary>
    private sealed class UpdateBinProgress(
        IProgress<double>? percent,
        IProgress<(long Processed, long Total)>? bytes,
        long totalBytes) : IFirmwareProgress
    {
        public void Report(double percentValue, string message)
        {
            var clamped = Math.Clamp(percentValue, 0, 100);
            percent?.Report(clamped);
            if (bytes is not null && totalBytes > 0)
            {
                bytes.Report(((long)(totalBytes * clamped / 100), totalBytes));
            }
        }
    }

    /// <summary>
    /// Extracts selected entries from a vendor or archive package through the format handler that accepted it:
    /// <see cref="UnpackOptions.SelectedEntries"/> carries the selection, and each written file is reported back
    /// with the path it actually occupies in the output directory. A handler may flatten a nested entry name or
    /// write it into a sub-directory, so every reported entry is resolved on disk; a requested entry that
    /// produced no file fails the call instead of being silently dropped.
    /// <para>经接受该文件的格式处理器，从厂商包或归档包解出选定条目：勾选内容由
    /// <see cref="UnpackOptions.SelectedEntries"/> 承载，每个写出的文件按其实际落在输出目录中的路径回报。
    /// 处理器可能把嵌套条目名压平或写入子目录，因此每条上报条目都在磁盘上解析；请求的条目最终没有产出文件时
    /// 让调用失败，而不是静默丢弃。</para>
    /// </summary>
    /// <param name="containerPath">The vendor or archive package path. <para>厂商包或归档包路径。</para></param>
    /// <param name="selectedNames">Selected entry names as listed by the analyzer. <para>分析器列出的选定条目名。</para></param>
    /// <param name="cancellationToken">Cancellation token. <para>取消令牌。</para></param>
    /// <param name="outputDirectory">Output directory. <para>输出目录。</para></param>
    /// <param name="progress">0-100 percent progress. <para>0-100 百分比进度。</para></param>
    /// <param name="byteProgress">Cumulative processed bytes and total. <para>累计已处理字节与总量。</para></param>
    /// <param name="maximumOutputBytes">Decompressed output byte budget. <para>解压输出字节上限。</para></param>
    /// <returns>The extraction result, empty when no handler claims the package.
    /// <para>提取结果；没有处理器接受该包时为空。</para></returns>
    /// <exception cref="InvalidDataException">The handler reported a failed unpack, or one of the requested
    /// entries produced no file. <para>处理器报告解包失败，或某个请求的条目没有产出文件。</para></exception>
    private static async Task<ContainerExtractionResult> ExtractVendorAsync(
        string containerPath, IReadOnlyList<string> selectedNames, CancellationToken cancellationToken,
        string outputDirectory, IProgress<double>? progress,
        IProgress<(long Processed, long Total)>? byteProgress, long maximumOutputBytes)
    {
        var handler = FormatDetector.Detect(containerPath);
        if (handler is null)
        {
            return ContainerExtractionResult.Empty;
        }

        var names = new HashSet<string>(selectedNames, StringComparer.OrdinalIgnoreCase);
        var options = new UnpackOptions
        {
            SelectedEntries = [.. names],
            Overwrite = true,
            MaximumOutputBytes = maximumOutputBytes,
            Progress = progress is null && byteProgress is null
                ? null
                : new ContainerUnpackProgress(progress, byteProgress)
        };

        progress?.Report(0);
        var unpacked = await handler.UnpackAsync(containerPath, outputDirectory, options, cancellationToken)
            .ConfigureAwait(false);
        if (!unpacked.Success)
        {
            throw new InvalidDataException(unpacked.Summary);
        }

        progress?.Report(100);

        var reported = unpacked.Entries.Count > 0 ? unpacked.Entries : [.. names];
        List<string> outputNames = new(reported.Count);
        List<string> outputPaths = new(reported.Count);
        var resolvedPaths = new HashSet<string>(PathComparer);
        var producedNames = new HashSet<string>(StringComparer.OrdinalIgnoreCase);
        var producedBaseNames = new HashSet<string>(StringComparer.OrdinalIgnoreCase);
        foreach (var name in reported)
        {
            cancellationToken.ThrowIfCancellationRequested();
            var path = ResolveProducedPath(outputDirectory, name);
            if (path is null)
            {
                continue;
            }

            producedNames.Add(name);
            producedBaseNames.Add(Path.GetFileName(path));
            if (!resolvedPaths.Add(path))
            {
                continue;
            }

            outputNames.Add(name);
            outputPaths.Add(path);
        }

        var missing = names
            .Where(name => !IsProduced(name, outputDirectory, producedNames, producedBaseNames))
            .Order(StringComparer.OrdinalIgnoreCase)
            .ToArray();
        if (missing.Length > 0)
        {
            throw new InvalidDataException(
                $"The container '{Path.GetFileName(containerPath)}' produced no file for the selected entry/entries: {string.Join(", ", missing)}.");
        }

        return new ContainerExtractionResult(outputNames, outputPaths);
    }

    /// <summary>
    /// Reports whether one requested entry ended up as a file, accepting either the reported name, the produced
    /// base name (a handler may flatten a nested name) or the sanitized base name it would land under.
    /// <para>判断某个请求条目是否落成了文件：接受上报名、产物基础名（处理器可能压平嵌套名）或该条目会落成的
    /// 规范化基础名。</para>
    /// </summary>
    private static bool IsProduced(string requestedName, string outputDirectory, HashSet<string> producedNames,
        HashSet<string> producedBaseNames)
    {
        if (producedNames.Contains(requestedName))
        {
            return true;
        }

        var normalized = requestedName.Replace('\\', '/');
        var baseName = SanitizeFileName(Path.GetFileName(normalized));
        return producedBaseNames.Contains(baseName)
            || File.Exists(Path.Combine(outputDirectory, baseName));
    }

    /// <summary>Platform-appropriate path equality for the produced-file bookkeeping.
    /// <para>产物文件记账所用的与平台一致的路径相等比较。</para></summary>
    private static StringComparer PathComparer => OperatingSystem.IsWindows()
        ? StringComparer.OrdinalIgnoreCase
        : StringComparer.Ordinal;

    /// <summary>
    /// Locates the file one handler-reported entry produced inside the output directory. The lookup tries the
    /// sanitized base name in the output directory, then the entry's own normalized relative path, then a bounded
    /// recursive search by base name; names that are absolute, rooted or leave the directory are never accepted
    /// for the relative-path step.
    /// <para>在输出目录中定位处理器上报条目实际产出的文件。查找依次尝试输出目录下的规范化基础名、条目自身的
    /// 规范化相对路径，以及按基础名的有界递归查找；绝对路径、根路径或会逃出目录的名称不会被相对路径一步接受。</para>
    /// </summary>
    /// <param name="outputDirectory">Directory the handler wrote into. <para>处理器写入的目录。</para></param>
    /// <param name="reportedName">Entry name or path the handler reported. <para>处理器上报的条目名或路径。</para></param>
    /// <returns>The existing file path, or <see langword="null"/> when nothing on disk matches.
    /// <para>已存在的文件路径；磁盘上没有匹配项时为 <see langword="null"/>。</para></returns>
    private static string? ResolveProducedPath(string outputDirectory, string reportedName)
    {
        if (string.IsNullOrWhiteSpace(reportedName))
        {
            return null;
        }

        var normalized = reportedName.Replace('\\', '/');
        var baseName = SanitizeFileName(Path.GetFileName(normalized));
        var direct = Path.Combine(outputDirectory, baseName);
        if (File.Exists(direct))
        {
            return direct;
        }

        try
        {
            var relative = FileExtraction.ResolvePath(outputDirectory, normalized);
            if (File.Exists(relative))
            {
                return relative;
            }
        }
        catch (Exception ex) when (ex is InvalidDataException or ArgumentException or IOException
            or UnauthorizedAccessException or NotSupportedException)
        {
        }

        return FindProducedByBaseName(outputDirectory, baseName);
    }

    /// <summary>
    /// Searches the output directory breadth-first for a produced file with the given base name, bounded by
    /// depth and inspected-entry count; reparse points are not followed.
    /// <para>在输出目录内按广度优先查找指定基础名的产物文件，受深度与检查项数上限约束；不跟随重解析点。</para>
    /// </summary>
    /// <param name="outputDirectory">Root of the search. <para>查找根目录。</para></param>
    /// <param name="baseName">File name to match, compared case-insensitively.
    /// <para>待匹配的文件名，按忽略大小写比较。</para></param>
    /// <returns>The first matching path, or <see langword="null"/> when the bound is reached.
    /// <para>第一个匹配路径；触及上限时为 <see langword="null"/>。</para></returns>
    private static string? FindProducedByBaseName(string outputDirectory, string baseName)
    {
        if (!Directory.Exists(outputDirectory))
        {
            return null;
        }

        var pending = new Queue<(string Directory, int Depth)>();
        pending.Enqueue((outputDirectory, 0));
        var inspected = 0;
        while (pending.Count > 0)
        {
            var (directory, depth) = pending.Dequeue();
            try
            {
                foreach (var file in Directory.EnumerateFiles(directory))
                {
                    if (++inspected > MaximumProducedFileCandidates)
                    {
                        return null;
                    }

                    if (string.Equals(Path.GetFileName(file), baseName, StringComparison.OrdinalIgnoreCase))
                    {
                        return file;
                    }
                }

                if (depth >= MaximumProducedPathDepth)
                {
                    continue;
                }

                foreach (var child in Directory.EnumerateDirectories(directory))
                {
                    if (++inspected > MaximumProducedFileCandidates)
                    {
                        return null;
                    }

                    if ((File.GetAttributes(child) & FileAttributes.ReparsePoint) == 0)
                    {
                        pending.Enqueue((child, depth + 1));
                    }
                }
            }
            catch (Exception ex) when (ex is IOException or UnauthorizedAccessException
                or DirectoryNotFoundException)
            {
            }
        }

        return null;
    }

    /// <summary>
    /// Maps a handler's percentage reports onto the container extractor's percent and byte sinks; the byte
    /// sink reports the percentage itself because a vendor handler does not expose its own totals.
    /// <para>把处理器的百分比报告映射到容器提取器的百分比与字节输出槽；厂商处理器不暴露自身总量，
    /// 因此字节槽直接回报百分比。</para>
    /// </summary>
    private sealed class ContainerUnpackProgress(
        IProgress<double>? percent,
        IProgress<(long Processed, long Total)>? bytes) : IFirmwareProgress
    {
        public void Report(double percentValue, string message)
        {
            var clamped = Math.Clamp(percentValue, 0, 100);
            percent?.Report(clamped);
            bytes?.Report(((long)clamped, 100));
        }
    }

    /// <summary>
    /// Stream-extracts images from a ZIP by entry path; when <paramref name="fromPayloadOnly"/> is
    /// true, instead extracts payload partitions from the contained payload.bin.
    /// <para>从 ZIP 按条目路径流式解出镜像；<paramref name="fromPayloadOnly"/> 为 true 时
    /// 转而对内含 payload.bin 执行 payload 分区提取。</para>
    /// </summary>
    private static async Task<ContainerExtractionResult> ExtractZipAsync(
        string containerPath, IReadOnlyList<string> selectedNames, bool fromPayloadOnly, CancellationToken cancellationToken, string outputDirectory, IProgress<double>? progress, IProgress<(long Processed, long Total)>? byteProgress, long maximumOutputBytes)
    {
        if (fromPayloadOnly)
        {
            return await ExtractPayloadAsync(containerPath, selectedNames, cancellationToken, outputDirectory, progress, byteProgress).ConfigureAwait(false);
        }

        var names = new HashSet<string>(selectedNames, StringComparer.OrdinalIgnoreCase);
        var outputNames = new List<string>();
        var outputPaths = new List<string>();
        var destinationDirectory = ResolveZipDestinationDirectory(outputDirectory, containerPath);

        await using var stream = new FileStream(containerPath, FileMode.Open, FileAccess.Read, FileShare.Read, 64 * 1024, FileOptions.SequentialScan);
        using var archive = ZipContainer.OpenRead(stream);
        var nestedUpdateNames = names
            .Where(name => name.StartsWith("update.bin/", StringComparison.OrdinalIgnoreCase))
            .ToArray();
        if (nestedUpdateNames.Length > 0)
        {
            var nested = await ExtractNestedUpdateBinAsync(archive, nestedUpdateNames, outputDirectory, progress, byteProgress,
                maximumOutputBytes, cancellationToken).ConfigureAwait(false);
            outputNames.AddRange(nested.Entries);
            outputPaths.AddRange(nested.OutputPaths);
            foreach (var name in nestedUpdateNames)
            {
                names.Remove(name);
            }

            if (names.Count == 0)
            {
                return new ContainerExtractionResult(outputNames, outputPaths);
            }

            long nestedBytes = 0;
            foreach (var nestedPath in nested.OutputPaths)
            {
                if (File.Exists(nestedPath))
                {
                    nestedBytes += new FileInfo(nestedPath).Length;
                }
            }

            maximumOutputBytes = Math.Max(0, maximumOutputBytes - nestedBytes);
        }

        var gptSelections = new List<(ZipArchiveEntry Entry, List<GptImageRegion> Regions)>();
        foreach (var entry in archive.Entries)
        {
            if (string.IsNullOrEmpty(entry.Name)
                || !string.Equals(Path.GetExtension(entry.FullName), ".bin", StringComparison.OrdinalIgnoreCase))
            {
                continue;
            }

            var prefix = entry.FullName + "/";
            if (!names.Any(name => name.StartsWith(prefix, StringComparison.OrdinalIgnoreCase))
                || !GptHeaderProbe.TryReadZipMemberLayout(entry, out var layout))
            {
                continue;
            }

            var regions = new List<GptImageRegion>();
            foreach (var name in names.Where(candidate => candidate.StartsWith(prefix, StringComparison.OrdinalIgnoreCase)).ToArray())
            {
                var imageName = name[prefix.Length..];
                if (imageName.Length == 0 || imageName.Contains('/') || imageName.Contains('\\'))
                {
                    continue;
                }

                if (layout.TryGetRegion(imageName, out var region)
                    && !regions.Any(existing => string.Equals(existing.Name, region.Name, StringComparison.OrdinalIgnoreCase)))
                {
                    regions.Add(region);
                    names.Remove(name);
                }
            }

            if (regions.Count > 0)
            {
                gptSelections.Add((entry, regions));
            }
        }

        var selectedEntries = archive.Entries.Where(entry => names.Contains(entry.FullName) && !string.IsNullOrEmpty(entry.Name)).ToArray();
        if (selectedEntries.Length != names.Count)
        {
            throw ErrorCodeTag.Tag(new InvalidDataException("A selected ZIP entry is missing or duplicated."), FirmwareErrorCodes.UnsupportedFormat);
        }

        long totalBytes = 0;
        foreach (var entry in selectedEntries)
        {
            totalBytes = checked(totalBytes + entry.Length);
        }

        foreach (var (_, regions) in gptSelections)
        {
            foreach (var region in regions)
            {
                totalBytes = checked(totalBytes + region.ByteLength);
            }
        }

        if (totalBytes > maximumOutputBytes)
        {
            throw ErrorCodeTag.Tag(new InvalidDataException("Selected ZIP entries exceed the extraction budget."), FirmwareErrorCodes.UnsupportedFormat);
        }

        long copiedBytes = 0;
        progress?.Report(0);
        byteProgress?.Report((0, totalBytes));
        foreach (var entry in selectedEntries)
        {
            cancellationToken.ThrowIfCancellationRequested();
            var outputPath = BuildOutputPath(destinationDirectory, entry.Name);
            var temporary = outputPath + ".extract-" + Guid.NewGuid().ToString("N");
            try
            {
                await using (var output = new FileStream(temporary, FileMode.CreateNew, FileAccess.Write, FileShare.None, 64 * 1024, FileOptions.Asynchronous))
                {
                    await using var entryStream = entry.Open();
                    await CopyWithProgressAsync(entryStream, output, entry.Length, copiedBytes, totalBytes, progress, cancellationToken, byteProgress).ConfigureAwait(false);
                    copiedBytes += entry.Length;
                }

                cancellationToken.ThrowIfCancellationRequested();
                File.Move(temporary, outputPath);
            }
            finally
            {
                File.Delete(temporary);
            }

            outputNames.Add(entry.FullName);
            outputPaths.Add(ResolveProducedPath(destinationDirectory, entry.FullName) ?? outputPath);
        }

        foreach (var (entry, regions) in gptSelections)
        {
            copiedBytes = await ExtractGptZipRegionsAsync(entry, regions, destinationDirectory, outputNames, outputPaths,
                copiedBytes, totalBytes, progress, byteProgress, cancellationToken).ConfigureAwait(false);
        }

        progress?.Report(100);
        byteProgress?.Report((totalBytes, totalBytes));
        return new ContainerExtractionResult(outputNames, outputPaths);
    }

    /// <summary>
    /// Streams selected GPT regions out of one compressed ZIP disk-image member in a single decompression pass. The
    /// regions are copied in ascending byte order: gaps are skipped without buffering and each region is published
    /// atomically under its own unique <c>.img</c> name.
    /// <para>在单次解压中从一个压缩的 ZIP 整盘镜像成员切出所选 GPT 区域。区域按字节顺序复制：间隙经读取丢弃而不缓存，
    /// 每个区域以各自唯一的 <c>.img</c> 名称原子发布。</para>
    /// </summary>
    /// <param name="entry">Compressed disk-image member. <para>压缩的整盘镜像成员。</para></param>
    /// <param name="regions">Selected regions of the member. <para>成员中所选的区域。</para></param>
    /// <param name="destinationDirectory">Directory that receives the carved images. <para>接收切出镜像的目录。</para></param>
    /// <param name="outputNames">Result names appended for every written region. <para>每个写出区域追加的结果条目名。</para></param>
    /// <param name="outputPaths">Result paths appended for every written region. <para>每个写出区域追加的结果路径。</para></param>
    /// <param name="copiedBytes">Bytes already copied by earlier entries. <para>先前条目已复制的字节数。</para></param>
    /// <param name="totalBytes">Total output bytes of the call. <para>本次调用的总输出字节数。</para></param>
    /// <param name="progress">Optional percentage sink. <para>可选的百分比进度接收器。</para></param>
    /// <param name="byteProgress">Optional cumulative byte sink. <para>可选的累计字节进度接收器。</para></param>
    /// <param name="cancellationToken">Cancels reading between and inside regions. <para>在区域之间与内部读取时取消。</para></param>
    /// <returns>The updated copied-byte count. <para>更新后的已复制字节数。</para></returns>
    private static async Task<long> ExtractGptZipRegionsAsync(ZipArchiveEntry entry, IReadOnlyList<GptImageRegion> regions,
        string destinationDirectory, List<string> outputNames, List<string> outputPaths, long copiedBytes, long totalBytes,
        IProgress<double>? progress, IProgress<(long Processed, long Total)>? byteProgress, CancellationToken cancellationToken)
    {
        var ordered = regions.OrderBy(region => region.ByteOffset).ToArray();
        await using var source = entry.Open();
        long position = 0;
        foreach (var region in ordered)
        {
            cancellationToken.ThrowIfCancellationRequested();
            if (region.ByteOffset < position || region.ByteOffset > entry.Length || region.ByteLength > entry.Length - region.ByteOffset)
            {
                throw new InvalidDataException("Selected GPT regions are out of order or outside the disk image.");
            }

            if (region.ByteOffset > position)
            {
                await SkipAsync(source, region.ByteOffset - position, cancellationToken).ConfigureAwait(false);
                position = region.ByteOffset;
            }

            var outputPath = BuildOutputPath(destinationDirectory, region.Name);
            var temporary = outputPath + ".extract-" + Guid.NewGuid().ToString("N");
            try
            {
                await using (var output = new FileStream(temporary, FileMode.CreateNew, FileAccess.Write, FileShare.None, 64 * 1024, FileOptions.Asynchronous))
                {
                    await CopyWithProgressAsync(source, output, region.ByteLength, copiedBytes, totalBytes, progress, cancellationToken, byteProgress).ConfigureAwait(false);
                    copiedBytes += region.ByteLength;
                }

                cancellationToken.ThrowIfCancellationRequested();
                File.Move(temporary, outputPath);
            }
            finally
            {
                File.Delete(temporary);
            }

            position += region.ByteLength;
            outputNames.Add(entry.FullName + "/" + region.Name);
            outputPaths.Add(outputPath);
        }

        return copiedBytes;
    }

    /// <summary>
    /// Streams selected components from a ZIP-wrapped <c>update.bin</c> without materializing the outer entry.
    /// <para>不物化外层条目的情况下，从 ZIP 包裹的 <c>update.bin</c> 流式提取选中组件。</para>
    /// </summary>
    private static async Task<ContainerExtractionResult> ExtractNestedUpdateBinAsync(
        System.IO.Compression.ZipArchive archive, IReadOnlyList<string> selectedNames, string outputDirectory,
        IProgress<double>? progress, IProgress<(long Processed, long Total)>? byteProgress,
        long maximumOutputBytes, CancellationToken cancellationToken)
    {
        var entry = archive.Entries.SingleOrDefault(item =>
            string.Equals(item.Name, "update.bin", StringComparison.OrdinalIgnoreCase));
        if (entry is null)
        {
            throw ErrorCodeTag.Tag(new InvalidDataException("The ZIP does not contain update.bin."), FirmwareErrorCodes.UnsupportedFormat);
        }

        var requested = new HashSet<string>(selectedNames.Select(name => name["update.bin/".Length..]),
            StringComparer.OrdinalIgnoreCase);
        using var source = new global::UotanStudio.Firmware.Formats.HarmonyUpdateBin.ForwardSeekableStream(entry.Open(), entry.Length);
        var package = global::UotanStudio.Firmware.Formats.HarmonyUpdateBin.HarmonyUpdateBinReader.Read(source, entry.Length, cancellationToken);
        source.Position = package.DataOffset;
        var selected = package.Components.Where(component =>
            requested.Contains(component.Name) || requested.Contains(component.OutputName)).ToArray();
        if (selected.Length != requested.Count)
        {
            throw ErrorCodeTag.Tag(new InvalidDataException("A selected nested update.bin component is missing or duplicated."), FirmwareErrorCodes.UnsupportedFormat);
        }

        var totalBytes = selected.Sum(component => component.Size);
        if (totalBytes > maximumOutputBytes)
        {
            throw ErrorCodeTag.Tag(new InvalidDataException("Selected nested update.bin components exceed the extraction budget."), FirmwareErrorCodes.UnsupportedFormat);
        }

        var outputNames = new List<string>(selected.Length);
        var outputPaths = new List<string>(selected.Length);
        var selectedSet = selected.ToHashSet();
        long copiedBytes = 0;
        progress?.Report(0);
        byteProgress?.Report((0, totalBytes));
        foreach (var component in package.Components)
        {
            cancellationToken.ThrowIfCancellationRequested();
            if (selectedSet.Contains(component))
            {
                var outputPath = BuildOutputPath(Path.Combine(outputDirectory, "update.bin"), component.OutputName);
                var temporary = outputPath + ".extract-" + Guid.NewGuid().ToString("N");
                try
                {
                    await using (var output = new FileStream(temporary, FileMode.CreateNew, FileAccess.Write, FileShare.None,
                        64 * 1024, FileOptions.Asynchronous))
                    {
                        await CopyWithProgressAsync(source, output, component.Size, copiedBytes, totalBytes,
                            progress, cancellationToken, byteProgress).ConfigureAwait(false);
                    }
                    cancellationToken.ThrowIfCancellationRequested();
                    File.Move(temporary, outputPath);
                }
                finally
                {
                    File.Delete(temporary);
                }
                copiedBytes += component.Size;
                outputNames.Add(component.OutputName);
                outputPaths.Add(outputPath);
            }
            else
            {
                await SkipAsync(source, component.Size, cancellationToken).ConfigureAwait(false);
            }
        }

        progress?.Report(100);
        byteProgress?.Report((totalBytes, totalBytes));
        return new ContainerExtractionResult(outputNames, outputPaths);
    }

    private static async Task SkipAsync(Stream source, long length, CancellationToken cancellationToken)
    {
        var buffer = ArrayPool<byte>.Shared.Rent(64 * 1024);
        try
        {
            var remaining = length;
            while (remaining > 0)
            {
                cancellationToken.ThrowIfCancellationRequested();
                var read = await source.ReadAsync(buffer.AsMemory(0, (int)Math.Min(buffer.Length, remaining)), cancellationToken)
                    .ConfigureAwait(false);
                if (read == 0)
                {
                    throw new EndOfStreamException("The nested update.bin payload is truncated.");
                }
                remaining -= read;
            }
        }
        finally
        {
            ArrayPool<byte>.Shared.Return(buffer);
        }
    }

    /// <summary>
    /// Picks the directory that receives extracted ZIP members. The preferred name is the container file name under
    /// the output directory; when that name is taken by a regular file (the create-project flow copies the container
    /// into the images directory before extracting from the copy) the members go to a sibling
    /// <c>&lt;stem&gt;_unpacked</c> directory instead, so the copied container and the extraction output never collide.
    /// <para>选择接收 ZIP 提取成员的目标目录。首选名是输出目录下的容器文件名；当该名称已被普通文件占用时
    /// （创建项目流程会先把容器复制进 images 目录再从副本提取），成员改放到同级的
    /// <c>&lt;stem&gt;_unpacked</c> 目录，使已复制的容器与提取输出不会同名冲突。</para>
    /// </summary>
    /// <param name="outputDirectory">Directory that holds the extraction output. <para>承载提取输出的目录。</para></param>
    /// <param name="containerPath">ZIP archive being extracted. <para>待提取的 ZIP 归档。</para></param>
    /// <returns>The destination directory path; it may already exist and be reused. <para>目标目录路径；可以已存在并被复用。</para></returns>
    private static string ResolveZipDestinationDirectory(string outputDirectory, string containerPath)
    {
        var fileName = Path.GetFileName(containerPath);
        var preferred = Path.Combine(outputDirectory, fileName);
        if (!File.Exists(preferred))
        {
            return preferred;
        }

        var stem = Path.GetFileNameWithoutExtension(fileName) + "_unpacked";
        var candidate = Path.Combine(outputDirectory, stem);
        for (var index = 2; File.Exists(candidate); index++)
        {
            candidate = Path.Combine(outputDirectory, $"{stem}_{index}");
        }

        return candidate;
    }

    /// <summary>
    /// Builds the output path of one entry inside the destination directory: the sanitized name gains an
    /// <c>.img</c> suffix only when it has no extension, and a name already taken gets a numeric suffix.
    /// <para>在目标目录内构造单条目输出路径：规范化名称仅在没有扩展名时追加 <c>.img</c>，已被占用的名称追加序号。</para>
    /// </summary>
    /// <param name="directory">Destination directory, created on demand. <para>目标目录，按需创建。</para></param>
    /// <param name="entryName">Entry name the handler produced. <para>处理器产出的条目名。</para></param>
    /// <returns>The file path to write. <para>待写入的文件路径。</para></returns>
    private static string BuildOutputPath(string directory, string entryName)
    {
        var safeEntry = SanitizeFileName(entryName);
        if (!Path.HasExtension(safeEntry))
        {
            safeEntry += ".img";
        }

        var candidate = Path.Combine(directory, safeEntry);
        Directory.CreateDirectory(directory);

        var index = 1;
        while (File.Exists(candidate))
        {
            var withoutExtension = Path.GetFileNameWithoutExtension(safeEntry);
            var extension = Path.GetExtension(safeEntry);
            candidate = Path.Combine(directory, $"{withoutExtension}_{index++}{extension}");
        }

        return candidate;
    }

    /// <summary>Copies an exact byte range with throttled progress and bounded memory. <para>按精确字节范围复制，进度上报带节流，内存占用有界。</para></summary>
    private static async Task CopyWithProgressAsync(Stream source, Stream output, long length,
        long completed, long total, IProgress<double>? progress, CancellationToken cancellationToken, IProgress<(long Processed, long Total)>? byteProgress)
    {
        var buffer = new byte[65536];
        var lastReport = Environment.TickCount64;
        while (length > 0)
        {
            var read = await source.ReadAsync(buffer.AsMemory(0, (int)Math.Min(buffer.Length, length)), cancellationToken).ConfigureAwait(false);
            if (read == 0) throw new EndOfStreamException("Container entry was truncated.");
            await output.WriteAsync(buffer.AsMemory(0, read), cancellationToken).ConfigureAwait(false);
            length -= read;
            completed += read;
            if (Environment.TickCount64 - lastReport >= 100 || length == 0)
            {
                progress?.Report(total > 0 ? completed * 100.0 / total : 100);
                byteProgress?.Report((completed, total));
                lastReport = Environment.TickCount64;
            }
        }
    }

    private static readonly SearchValues<char> InvalidFileNameChars = SearchValues.Create(Path.GetInvalidFileNameChars());

    /// <summary>Replaces invalid filename characters in an internal entry name. <para>替换内部条目名中的非法文件名字符。</para></summary>
    private static string SanitizeFileName(string name)
    {
        if (name.Length > 0 && !name.AsSpan().ContainsAny(InvalidFileNameChars)
            && !char.IsWhiteSpace(name[0]) && !char.IsWhiteSpace(name[^1]))
        {
            return name;
        }

        var sanitized = string.Create(name.Length, name, static (span, source) =>
        {
            for (var i = 0; i < source.Length; i++)
            {
                var c = source[i];
                span[i] = InvalidFileNameChars.Contains(c) ? '_' : c;
            }
        }).Trim();
        return sanitized.Length == 0 ? "entry" : sanitized;
    }
}