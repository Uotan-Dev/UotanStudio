using Avalonia.Platform.Storage;
using CommunityToolkit.Mvvm.Input;
using UotanStudio.Archive;
using UotanStudio.Core.Repacking;
using UotanStudio.FileSystem.Erofs;
using UotanStudio.Pipeline.Projects;
using UotanStudio.Services;
using UotanStudio.Services.Firmware;
using UotanStudio.Services.Projects;
using UotanStudio.Services.Ui;
using FormatDetector = UotanStudio.Core.FormatDetector;

namespace UotanStudio.ViewModels.Workspace;

internal partial class ImageViewModel
{
    private static readonly Firmware.Formats.BootImage.BootImageFormatHandler BootImageHandler = new();

    private readonly ProgressMeter _meter = new();

    /// <summary>
    /// Extracts the clicked entry or checked entries.
    /// <para>提取右键条目或勾选条目。</para>
    /// </summary>
    [RelayCommand]
    private Task ExtractSelectedAsync(ImageEntryViewModel? image = null) => RunImagesAsync("extract", image);

    /// <summary>
    /// Builds images using directory metadata.
    /// <para>按目录元数据构建镜像。</para>
    /// </summary>
    [RelayCommand]
    private Task SynthesizeImgAsync(ImageEntryViewModel? image = null) => RunImagesAsync("img", image);

    /// <summary>
    /// Builds a FAT12/FAT16/FAT32 image from the selected directory, reproducing recorded geometry when the
    /// directory was extracted from a FAT volume.
    /// <para>从所选目录构建 FAT12/FAT16/FAT32 镜像；目录由 FAT 卷解包而来时复现其记录的几何。</para>
    /// </summary>
    /// <param name="image">Directory entry to pack; <see langword="null"/> packs the checked entries.
    /// <para>待打包的目录条目；为 <see langword="null"/> 时打包已勾选条目。</para></param>
    /// <returns>A task completed when the pack finishes. <para>打包完成后结束的任务。</para></returns>
    [RelayCommand]
    private Task SynthesizeFatAsync(ImageEntryViewModel? image = null) => RunImagesAsync("fat", image);

    /// <summary>
    /// Builds Brotli-compressed DAT output.
    /// <para>构建 Brotli 压缩的 DAT 输出。</para>
    /// </summary>
    [RelayCommand]
    private Task SynthesizeBrAsync(ImageEntryViewModel? image = null) => RunImagesAsync("br", image);

    internal async Task RunExplorerOperationAsync(string path, bool pack)
    {
        try
        {
            if (IsOperating) return;
            var context = ProjectContextService.Instance;
            var standalone = !pack && !context.IsProjectOpen;
            var source = Path.GetFullPath(path);
            var root = standalone ? Path.GetDirectoryName(source) : context.ActiveSubProject?.RootPath;
            if (root is null || !standalone && !source.StartsWith(
                    Path.TrimEndingDirectorySeparator(Path.GetFullPath(root)) + Path.DirectorySeparatorChar,
                    StringComparison.OrdinalIgnoreCase))
            {
                throw new IOException("Select the sub-project containing this entry before operating on it.");
            }

            var entry = new ImageEntryViewModel
            {
                RelativePath = standalone ? Path.GetFileName(source) : context.RelativePath(source)
                    ?? throw new IOException("The selected path is outside the project."),
                DisplayName = Path.GetFileName(source),
                IsDirectory = pack,
                Format = pack ? "folder" : ImageInputService.DetectFormat(source)
            };
            var completed = standalone
                ? await RunImageRequestsAsync("extract", [(entry, new ImageOperationPaths(source, false, root, root))], standalone: true)
                : await RunImagesAsync(pack ? "img" : "extract", entry);

            if (completed && TopLevelExtensions.GetTopLevel() is Avalonia.Controls.Window owner)
                await DialogService.ShowAsync(owner, LanguageService.Instance.GetString("Dock_ImagesView"), StatusText,
                    Ursa.Controls.MessageBoxIcon.Information);
        }
        catch (Exception ex)
        {
            LogService.Instance.Write(LogLevel.Error, "Explorer", ex.Message);
            if (TopLevelExtensions.GetTopLevel() is Avalonia.Controls.Window owner)
                await DialogService.ShowAsync(owner, LanguageService.Instance.GetString("Dock_ImagesView"), UserError.Describe(ex),
                    Ursa.Controls.MessageBoxIcon.Error);
        }
    }

    private async Task<bool> RunImagesAsync(string operation, ImageEntryViewModel? clicked)
    {
        if (IsOperating) return false;
        var entries = clicked is null ? GetSelectedImages() : [clicked];
        if (entries.Count == 0)
        {
            StatusText = LanguageService.Instance.GetString("ImageView_NoSelection");
            await ShowPromptAsync(StatusText);
            return false;
        }

        var context = ProjectContextService.Instance;
        var project = context.ActiveSubProject;
        if (project is null) return false;
        var requests = entries.Select(entry => (Entry: entry, Paths: new ImageOperationPaths(
            context.ResolvePath(entry.RelativePath) ?? string.Empty, entry.IsDirectory, project.RootPath, project.OutputDir))).ToArray();
        return await RunImageRequestsAsync(operation, requests, standalone: false);
    }

    private async Task<bool> RunImageRequestsAsync(string operation,
        (ImageEntryViewModel Entry, ImageOperationPaths Paths)[] requests, bool standalone)
    {
        var brotliLevel = ProjectSettingViewModel.Instance?.BRComGrade ?? 3;
        IsOperating = true;
        var succeeded = 0;
        var failed = 0;
        var skipped = 0;
        ProgressPercent = 0;
        ReportItemStatistics(0, requests.Length);
        try
        {
            for (var index = 0; index < requests.Length; index++)
            {
                var (entry, paths) = requests[index];
                ReportBusyPosition(index + 1, requests.Length);
                StatusText = string.Format(LanguageService.Instance.GetString("Image_BusyProcessing"),
                    entry.DisplayName);

                var itemProgress = CreateItemProgress(index, requests.Length);
                try
                {
                    _ = paths.UnpackedDirectory;
                    if (operation == "extract")
                    {
                        var hadExistingTarget = File.Exists(paths.UnpackedDirectory) || Directory.Exists(paths.UnpackedDirectory);
                        var (success, skippedEntry, targetDirectory) = await ExtractEntryAsync(entry, paths, itemProgress, standalone: standalone);
                        if (skippedEntry) skipped++;
                        else if (success)
                        {
                            succeeded++;
                            entry.IsUnpacked = true;
                            if (!standalone && !hadExistingTarget && CreateOutputOperation(HistoryOperationKind.ExtractImage,
                                    $"Extract {entry.DisplayName}", [targetDirectory]) is { } history)
                            {
                                OperationHistoryService.Instance.Record(history.Description, history,
                                    () => UndoOutput(history), () => RedoOutput(history));
                            }
                        }
                        else failed++;
                    }
                    else
                    {
                        Directory.CreateDirectory(paths.OutputRoot);

                        var conflicts = ImageOutputService.GetPlannedOutputs(paths, operation).Where(File.Exists).ToArray();
                        if (!await ConfirmPackOverwriteAsync(conflicts))
                        {
                            skipped++;
                            continue;
                        }
                        var byteProgress = CreateFileSystemProgress(entry.DisplayName);
                        var allowUnsigned = await ConfirmUnsignedAvbRepackAsync(entry, paths);
                        using var avbScope = allowUnsigned
                            ? RepackMetadata.UsePackingOverrides(new Dictionary<string, string> { ["AllowUnsignedAvbRepack"] = "1" })
                            : null;
                        var result = await Task.Run(() => ImageOutputService.Build(paths, operation, brotliLevel, byteProgress));
                        if (result.Success) succeeded++;
                        else failed++;
                        LogService.Instance.Write(result.Success ? LogLevel.Info : LogLevel.Error, "Images", result.Summary);
                        if (operation == "img" && result.Success)
                        {
                            LogService.Instance.Write(LogLevel.Info, "Images",
                                FirmwareEquivalencePresenter.FormatLogLine(entry.DisplayName, result.Equivalence));
                        }
                        if (result.Success && conflicts.Length == 0)
                        {
                            var kind = operation switch
                            {
                                "img" or "fat" => HistoryOperationKind.SynthesizeImg,
                                "br" => HistoryOperationKind.SynthesizeBr,
                                _ => HistoryOperationKind.SynthesizeDat
                            };
                            if (CreateOutputOperation(kind, $"Synthesize {operation} for {entry.DisplayName}",
                                    ImageOutputService.GetPlannedOutputs(paths, operation)) is { } history)
                            {
                                OperationHistoryService.Instance.Record(history.Description, history,
                                    () => UndoOutput(history), () => RedoOutput(history));
                            }
                        }
                    }
                }
                catch (Exception ex)
                {
                    failed++;
                    LogService.Instance.Write(LogLevel.Error, "Images", $"{entry.DisplayName}: {ex.Message}");
                }
                finally
                {
                    _progressGeneration++;
                    if (_fileSystemStage is null)
                    {
                        ProgressPercent = (double)(index + 1) / requests.Length * 100;
                        ReportItemStatistics(index + 1, requests.Length);
                    }
                }
            }
            StatusText = string.Format(LanguageService.Instance.GetString("Image_OperationSummary"), succeeded, failed, skipped);
            LogService.Instance.Write(failed > 0 ? LogLevel.Warn : LogLevel.Info, "Images", StatusText);
        }
        finally { IsOperating = false; }
        if (failed > 0)
            await ShowPromptAsync(StatusText, Ursa.Controls.MessageBoxIcon.Warning);
        return failed == 0;
    }

    /// <summary>
    /// Asks the user before rebuilding an AVB-signed boot directory as an unsigned image. Returns
    /// <see langword="false"/> when the directory has no AVB footer or the user declines.
    /// <para>重建带 AVB 签名的 boot 目录前询问用户；目录无 AVB footer 或用户取消时返回 <see langword="false"/>。</para>
    /// </summary>
    private static async Task<bool> ConfirmUnsignedAvbRepackAsync(ImageEntryViewModel entry, ImageOperationPaths paths)
    {
        if (!Directory.Exists(paths.UnpackedDirectory)) return false;
        var metadata = RepackMetadata.Read(paths.UnpackedDirectory);
        if (metadata is null || metadata.CanPackDirectory)
        {
            return false;
        }

        if (metadata.Configuration["footer"] is null) return false;
        if (TopLevelExtensions.GetTopLevel() is not Avalonia.Controls.Window owner) return false;
        var language = LanguageService.Instance;
        return await DialogService.ConfirmAsync(owner,
            language.GetString("Image_AvbUnsignedRepackTitle"),
            string.Format(language.GetString("Image_AvbUnsignedRepackMessage"), entry.DisplayName),
            language.GetString("Image_ExtractOverwrite"),
            language.GetString("Image_ExtractSkip"));
    }

    /// <summary>Maps item progress into a batch slice, preserving the dynamic queue's completion cap.
    /// <para>把单项进度映射到批次区间，并遵守动态队列的完成进度上限。</para></summary>
    private IProgress<double> CreateItemProgress(int completed, int total, bool growingQueue = false)
    {
        var denominator = growingQueue ? Math.Max(1, total) : total;
        var itemBase = (double)completed / denominator * 100;
        var itemSlice = 100.0 / denominator;
        var generation = _progressGeneration;
        return new Progress<double>(percent =>
        {
            if (generation != _progressGeneration || !IsOperating || !double.IsFinite(percent)) return;
            var value = itemBase + Math.Clamp(percent, 0, 99.9) / 100 * itemSlice;
            if (growingQueue) value = Math.Min(99.9, value);
            ProgressPercent = Math.Max(ProgressPercent, value);
        });
    }

    /// <summary>
    /// Unpacks a single image entry: validates ranges, detects the format, confirms overwrite on
    /// demand and dispatches by format; the result summary goes to the unified log.
    /// <para>解包单个镜像条目：校验范围、检测格式、按需确认覆盖并按格式分派解包；
    /// 结果摘要写入统一日志。</para>
    /// </summary>
    /// <param name="entry">The image entry (used for format dispatch). <para>镜像条目（用于按格式分派）。</para></param>
    /// <param name="paths">Operation paths (source file and unpacked directory). <para>操作路径（源文件与解包目录）。</para></param>
    /// <param name="itemProgress">Optional in-item progress (0-100); the caller scales it into overall progress. <para>条目内进度（0-100，可选），由调用方换算为总进度。</para></param>
    /// <param name="cancellationToken">Cancels extraction.<para>取消解包。</para></param>
    /// <param name="standalone">Allow archive fallback for a document outside a solution.<para>独立文档允许回退到归档解压。</para></param>
    /// <returns>Whether extraction succeeded, whether the user skipped it, and the directory actually used (suffixed when a duplicate name was found).
    /// <para>解包是否成功、是否被用户跳过，以及实际使用的解包目录（重名时已加后缀）。</para></returns>
    private async Task<(bool Success, bool Skipped, string TargetDirectory)> ExtractEntryAsync(ImageEntryViewModel entry, ImageOperationPaths paths, IProgress<double>? itemProgress = null,
        CancellationToken cancellationToken = default, bool standalone = false)
    {
        paths.ValidateExtraction();
        var targetDirectory = ResolveUnpackTargetDirectory(paths);
        using var metadataScope = Core.Repacking.RepackMetadata.UseContext(
            ProjectContextService.Instance.CaptureMetadataContext(targetDirectory));
        Firmware.Application.Formats.FirmwareFormatRegistry.RegisterAll();
        var format = ImageInputService.ParseFormatLabel(entry.Format);
        var handler = ImageInputService.IsBootFamilyFormat(format)
            ? BootImageHandler
            : FormatDetector.Detect(paths.Source);
        if (handler is null && (!standalone || !ArchiveBrowser.SupportsPath(paths.Source)))
        {
            throw new IOException("Unsupported firmware format.");
        }
        if (Directory.Exists(targetDirectory)
            && !await RequestExtractOverwriteAsync(targetDirectory))
        {
            return (false, true, targetDirectory);
        }

        IReadOnlyList<string>? erofsDevices = null;
        if (format is ImageFormatKind.Ext4 or ImageFormatKind.Erofs or ImageFormatKind.F2fs or ImageFormatKind.Raw
            && ImageInputService.ProbeFilesystemHeader(paths.Source) == RawImageLayout.Erofs)
        {
            erofsDevices = await SelectErofsDevicesAsync(paths.Source, cancellationToken);
            if (erofsDevices is null) return (false, true, targetDirectory);
        }

        var sourceInfo = new FileInfo(paths.Source);
        LogService.Instance.Write(LogLevel.Info, "Images",
            $"Extracting {entry.DisplayName} | source={paths.Source} | size={ProgressMeter.FormatSize(sourceInfo.Length)} | format={handler?.FormatName ?? "archive"} | target={targetDirectory}");

        var byteProgress = CreateFileSystemProgress(entry.DisplayName);

        var result = await ExtractionDirectory.ReplaceAsync(targetDirectory, async () => format switch
        {
            ImageFormatKind.Boot or ImageFormatKind.InitBoot or ImageFormatKind.Recovery or ImageFormatKind.VendorBoot => await Task.Run(() => _firmware.UnpackBootAsync(paths.Source, targetDirectory), cancellationToken),
            ImageFormatKind.Sparse => await Task.Run(() => _firmware.UnpackSparseImageAsync(paths.Source, targetDirectory, byteProgress: byteProgress, cancellationToken: cancellationToken), cancellationToken),
            ImageFormatKind.Ext4 or ImageFormatKind.Erofs or ImageFormatKind.F2fs or ImageFormatKind.Raw => await ExtractRawAsync(paths.Source, targetDirectory, paths.Name,
                byteProgress: byteProgress, erofsExtraDevicePaths: erofsDevices, cancellationToken: cancellationToken),
            _ => await Task.Run(async () =>
            {
                if (handler is null)
                {
                    using var archive = ArchiveBrowser.Open(paths.Source, cancellationToken);
                    archive.Extract(".", targetDirectory, cancellationToken);
                    return new FirmwareOperationResult { Success = true, Summary = $"Extracted {archive.FormatName} archive." };
                }

                var options = new Core.UnpackOptions { FileSystemProgress = byteProgress };
                if (itemProgress is not null) options.Progress = new FirmwareItemProgress(itemProgress);
                var unpacked = await handler.UnpackAsync(paths.Source, targetDirectory, options, cancellationToken);
                return FirmwareOperationResult.From(unpacked);
            })
        });
        LogService.Instance.Write(result.Success ? LogLevel.Info : LogLevel.Error, "Images", result.Summary);
        if (result.Success) LogExtractionContents(targetDirectory);
        return (result.Success, false, targetDirectory);
    }

    private static async Task<IReadOnlyList<string>?> SelectErofsDevicesAsync(string imagePath, CancellationToken cancellationToken)
    {
        var count = ErofsFormatHandler.ReadExtraDeviceCount(imagePath);
        if (count == 0) return [];
        var topLevel = TopLevelExtensions.GetTopLevel()
            ?? throw new InvalidOperationException(LanguageService.Instance.GetString("Image_ErofsDevicePickerUnavailable"));
        var language = LanguageService.Instance;
        var paths = new List<string>(count);
        var seen = new HashSet<string>(OperatingSystem.IsWindows() ? StringComparer.OrdinalIgnoreCase : StringComparer.Ordinal)
        {
            Path.GetFullPath(imagePath)
        };
        for (var id = 1; id <= count; id++)
        {
            cancellationToken.ThrowIfCancellationRequested();
            var files = await topLevel.StorageProvider.OpenFilePickerAsync(new FilePickerOpenOptions
            {
                Title = string.Format(language.GetString("Image_ErofsSelectDevice"), id, count),
                AllowMultiple = false,
                FileTypeFilter = [FilePickerFileTypes.All]
            });
            if (files.Count == 0) return null;
            using var file = files[0];
            var path = file.TryGetLocalPath()
                ?? throw new IOException(language.GetString("Image_ErofsDeviceMustBeLocal"));
            if (!seen.Add(Path.GetFullPath(path)))
                throw new InvalidDataException(language.GetString("Image_ErofsDuplicateDevice"));
            paths.Add(path);
        }
        return paths;
    }

    /// <summary>
    /// Returns the directory actually used for this extraction: when the standard unpacked directory
    /// is already occupied by a same-named file (a file/directory conflict that cannot be unpacked
    /// into), the original name is automatically given a <c>(1)</c>/<c>(2)</c> style suffix to avoid
    /// the collision; otherwise the standard unpacked directory is returned unchanged.
    /// <para>返回本次解包实际使用的目标目录：当标准解包目录已被同名文件占用（文件与目录冲突，
    /// 无法作为目录解包）时，自动在原名称后追加 <c>(1)</c>/<c>(2)</c> 形式的后缀以避开冲突；
    /// 否则原样返回标准解包目录。</para>
    /// </summary>
    private static string ResolveUnpackTargetDirectory(ImageOperationPaths paths)
    {
        var basePath = paths.UnpackedDirectory;

        if (!File.Exists(basePath))
        {
            return basePath;
        }

        var parent = Path.GetDirectoryName(basePath)!;
        var name = Path.GetFileName(basePath);
        for (var i = 1; ; i++)
        {
            var candidate = Path.Combine(parent, $"{name}({i})");
            if (!File.Exists(candidate) && !Directory.Exists(candidate))
            {
                return candidate;
            }
        }
    }

    /// <summary>
    /// Unpacks the imported images into the project directory for the new-project flow. Per-image
    /// unpack failures are logged and returned as a warning summary instead of aborting project creation.
    /// <para>供新建项目流程使用，把导入的镜像解包到工程目录。单个镜像解包失败只记日志并作为警告摘要返回，
    /// 不中断项目创建流程。</para>
    /// </summary>
    /// <param name="entries">The image entries to unpack. <para>要解包的镜像条目。</para></param>
    /// <param name="unpackFully">Whether to unpack nested images recursively. <para>是否递归解包嵌套镜像。</para></param>
    /// <param name="cancellationToken">Cancels unpacking. <para>取消解包。</para></param>
    /// <returns>
    /// The localized failure summary when one or more images failed to unpack, or <see langword="null"/> when
    /// nothing failed. <para>一个或多个镜像解包失败时的本地化摘要；没有失败时为 <see langword="null"/>。</para>
    /// </returns>
    public async Task<string?> UnpackFromProjectCreationAsync(IReadOnlyList<ImageEntryViewModel> entries, bool unpackFully, CancellationToken cancellationToken = default)
    {
        if (IsOperating || entries.Count == 0) return null;
        var context = ProjectContextService.Instance;
        var project = context.ActiveSubProject;
        if (project is null) return null;

        IsOperating = true;
        var succeeded = 0;
        var failed = 0;
        string? summary = null;
        ProgressPercent = 0;
        _meter.Reset();
        try
        {
            var queue = new Queue<ImageEntryViewModel>(entries);
            var processed = new HashSet<string>(StringComparer.OrdinalIgnoreCase);

            var seenNames = new HashSet<string>(entries.Select(entry => entry.DisplayName), StringComparer.OrdinalIgnoreCase);
            var done = 0;
            var total = queue.Count;
            while (queue.Count > 0)
            {
                cancellationToken.ThrowIfCancellationRequested();
                var entry = queue.Dequeue();
                var source = context.ResolvePath(entry.RelativePath) ?? string.Empty;
                if (!processed.Add(source)) continue;
                ReportBusyPosition(done + 1, total);
                StatusText = string.Format(LanguageService.Instance.GetString("Image_FsStageFile"),
                    LanguageService.Instance.GetString("Image_FsExtracting"), entry.DisplayName);

                var itemProgress = CreateItemProgress(done, total, growingQueue: true);
                try
                {
                    var paths = new ImageOperationPaths(source, entry.IsDirectory, project.RootPath, project.OutputDir);
                    var (success, skippedEntry, targetDirectory) = await ExtractEntryAsync(entry, paths, itemProgress, cancellationToken);
                    if (skippedEntry) continue;
                    if (success)
                    {
                        succeeded++;
                        entry.IsUnpacked = true;
                        if (unpackFully)
                        {
                            var nestedImages = await Task.Run(() => CollectNestedImages(targetDirectory));
                            foreach (var nested in nestedImages)
                            {
                                if (!seenNames.Add(nested.DisplayName)) continue;
                                total++;
                                queue.Enqueue(nested);
                            }
                        }
                    }
                    else failed++;
                }
                catch (Exception ex)
                {
                    failed++;
                    LogService.Instance.Write(LogLevel.Error, "Images", $"{entry.DisplayName}: {ex.Message}");
                }
                finally
                {
                    _progressGeneration++;
                    done++;
                    if (_fileSystemStage is null) ProgressPercent = (double)done / total * 100;
                }
            }
            StatusText = string.Format(LanguageService.Instance.GetString("Image_OperationSummary"), succeeded, failed, 0);
            LogService.Instance.Write(failed > 0 ? LogLevel.Warn : LogLevel.Info, "Images", StatusText);
            if (failed > 0) summary = StatusText;
        }
        finally { IsOperating = false; }
        return summary;
    }

    /// <summary>
    /// Writes a single unified-log line with the root-level extraction tally (directory and file
    /// counts) instead of listing entries one by one, so recursive unpacking of nested images
    /// does not flood the log.
    /// <para>把解包目录根层的产物统计（目录与文件数量）写成一行统一日志，不逐条展开条目，
    /// 避免递归解包大量嵌套镜像时刷屏。</para>
    /// </summary>
    /// <param name="directory">Extraction target directory. <para>解包目标目录。</para></param>
    private static void LogExtractionContents(string directory)
    {
        try
        {
            var directories = 0;
            var files = 0;
            foreach (var path in Directory.EnumerateFileSystemEntries(directory))
            {
                if (Directory.Exists(path)) directories++;
                else files++;
            }
            LogService.Instance.Write(LogLevel.Info, "Images",
                $"Extracted contents: {directories} dir(s), {files} file(s)");
        }
        catch (Exception ex) when (ex is IOException or UnauthorizedAccessException)
        {
            LogService.Instance.Write(LogLevel.Warn, "Images", $"Cannot list extraction contents of {directory}: {ex.Message}");
        }
    }

    /// <summary>
    /// Scans the unpacked directory root and first-level subdirectories for nested images that can be
    /// unpacked further; <c>unknown</c>/<c>raw</c> formats and files outside the project are skipped.
    /// Only regular files are considered, so symbolic links, other reparse points and directories cannot
    /// abort the scan.
    /// <para>扫描解包目录根层与一级子目录，收集可继续解包的嵌套镜像条目；
    /// <c>unknown</c>/<c>raw</c> 格式与工程外的文件被跳过。只处理常规文件，因此符号链接、其他重解析点与目录
    /// 不会中断扫描。</para>
    /// </summary>
    /// <param name="directory">The unpacked directory to scan. <para>待扫描的解包目录。</para></param>
    /// <returns>The nested image entries. <para>嵌套镜像条目。</para></returns>
    private static List<ImageEntryViewModel> CollectNestedImages(string directory)
        => CollectNestedImages(directory, ProjectContextService.Instance.RelativePath);

    /// <summary>
    /// Scans the unpacked directory for nested images using the supplied project-relative path resolver.
    /// <para>使用给定的工程相对路径解析器扫描解包目录中的嵌套镜像。</para>
    /// </summary>
    /// <param name="directory">The unpacked directory to scan. <para>待扫描的解包目录。</para></param>
    /// <param name="relativePath">Maps an absolute file path to a project-relative path, or null when it is outside the project. <para>把绝对文件路径映射为工程相对路径；工程外返回 null。</para></param>
    /// <returns>The nested image entries found in regular files. <para>在常规文件中找到的嵌套镜像条目。</para></returns>
    internal static List<ImageEntryViewModel> CollectNestedImages(string directory, Func<string, string?> relativePath)
    {
        List<ImageEntryViewModel> nested = [];
        foreach (var file in EnumerateRegularNestedFiles(directory))
        {
            var format = ImageInputService.ProbeFormat(file);
            if (format is ImageFormatKind.Unknown or ImageFormatKind.Raw)
            {
                continue;
            }

            var relative = relativePath(file);
            if (relative is null) continue;
            nested.Add(new ImageEntryViewModel
            {
                DisplayName = Path.GetFileName(file),
                RelativePath = relative,
                SizeBytes = 0,
                Format = ImageInputService.GetFormatLabel(format)
            });
        }
        return nested;
    }

    /// <summary>
    /// Enumerates regular files in the directory root and its first-level regular subdirectories,
    /// skipping symbolic links, other reparse points and directories; enumeration failures are logged
    /// per directory and do not abort the remaining scan.
    /// <para>枚举目录根层与一级常规子目录中的常规文件，跳过符号链接、其他重解析点与目录；
    /// 枚举失败按目录记日志，不中断其余扫描。</para>
    /// </summary>
    /// <param name="directory">The unpacked directory to scan. <para>待扫描的解包目录。</para></param>
    /// <returns>The regular file paths to probe. <para>待探测的常规文件路径。</para></returns>
    internal static List<string> EnumerateRegularNestedFiles(string directory)
    {
        List<string> candidates = [];
        if (!Directory.Exists(directory))
        {
            return candidates;
        }

        AddRegularFiles(directory, candidates);
        try
        {
            foreach (var sub in Directory.EnumerateDirectories(directory))
            {
                if (IsRegularDirectory(sub))
                {
                    AddRegularFiles(sub, candidates);
                }
            }
        }
        catch (Exception ex) when (ex is IOException or UnauthorizedAccessException)
        {
            LogService.Instance.Write(LogLevel.Warn, "Images", $"Nested image scan failed for {directory}: {ex.Message}  嵌套镜像扫描失败：{ex.Message}");
        }

        return candidates;
    }

    private static void AddRegularFiles(string sourceDirectory, List<string> candidates)
    {
        try
        {
            foreach (var file in Directory.EnumerateFiles(sourceDirectory))
            {
                if (ImageInputService.IsRegularFile(file))
                {
                    candidates.Add(file);
                }
            }
        }
        catch (Exception ex) when (ex is IOException or UnauthorizedAccessException)
        {
            LogService.Instance.Write(LogLevel.Warn, "Images", $"Nested image scan failed for {sourceDirectory}: {ex.Message}  嵌套镜像扫描失败：{ex.Message}");
        }
    }

    private static bool IsRegularDirectory(string path)
    {
        try
        {
            var attributes = File.GetAttributes(path);
            return (attributes & (FileAttributes.Directory | FileAttributes.ReparsePoint)) == FileAttributes.Directory;
        }
        catch (Exception ex) when (ex is IOException or UnauthorizedAccessException or NotSupportedException or System.Security.SecurityException)
        {
            return false;
        }
    }
}