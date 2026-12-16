using CommunityToolkit.Mvvm.Messaging;
using UotanStudio.Messages;
using UotanStudio.Pipeline.Projects;
using UotanStudio.Services;
using UotanStudio.Services.Firmware;
using UotanStudio.Services.Projects;
using UotanStudio.Services.Ui;

namespace UotanStudio.ViewModels.Workspace;

internal partial class ImageViewModel
{
    /// <summary>Copies the given external files into the project <c>images/</c> directory (auto-suffixing on name collision), creating image entries and recording history.
    /// <para>将若干外部文件复制进项目 <c>images/</c> 目录（重名自动加后缀），建立镜像条目并登记历史。</para></summary>
    /// <param name="paths">Source file paths to import.<para>要导入的源文件路径列表。</para></param>
    /// <param name="progress">Overall weighted percentage (0–100) computed against the total bytes of all files; monotonic
    /// <para>整体加权百分比（0–100）：按所有待复制文件总字节数折算，跨文件单调递增，不会回跳。</para>across files so the progress bar never jumps back.</param>
    /// <param name="byteProgress">Overall byte progress: <c>Processed</c> is accumulated completed bytes, <c>Total</c> is the
    /// <para>整体字节进度：<c>Processed</c> 为累计已完成字节数，<c>Total</c> 为所有待复制文件总字节数。</para>total bytes of all files to copy.</param>
    public async Task ImportAsync(string[] paths, IProgress<double>? progress = null,
        IProgress<(long Processed, long Total)>? byteProgress = null, CancellationToken cancellationToken = default)
    {
        if (paths is null || paths.Length == 0)
        {
            return;
        }

        var context = ProjectContextService.Instance;
        if (!context.IsProjectOpen || context.ActiveSubProject is null)
        {

            LogService.Instance.Write(LogLevel.Warn, "Images",
                $"Import aborted: no project is open  导入中止：尚未打开工程 "
                + $"[solutionOpen={context.IsProjectOpen}, solutionPath={context.CurrentSolutionPath ?? "<null>"}, activeSubProject={context.ActiveSubProject?.Name ?? "<null>"}]");
            return;
        }

        if (IsOperating) return;
        IsOperating = true;
        StatusText = LanguageService.Instance.GetString("NewProject_Copying");
        var generation = _progressGeneration;
        List<string> copiedPaths = [];
        List<ImageEntryViewModel> imported = [];
        var committed = false;
        try
        {
            var imagesDir = context.EnsureImagesDirectory();

            var existingPaths = paths.Where(File.Exists).ToList();
            if (IsDerivedContainerProject(context)
                && await FindContainerImportsAsync(existingPaths, cancellationToken) is { Count: > 0 } containers
                && DialogService.GetOwnerWindow() is { } owner)
            {
                var language = LanguageService.Instance;
                var confirmed = await DialogService.ConfirmYesNoAsync(owner,
                    language.GetString("Image_ContainerImportTitle"),
                    string.Format(language.GetString("Image_ContainerImportMessage"),
                        string.Join(Environment.NewLine, containers.Select(Path.GetFileName))),
                    language.GetString("Image_ContainerImportCreate"));
                if (confirmed) WeakReferenceMessenger.Default.Send(new AddSubProjectRequestMessage(containers));
                return;
            }

            var totalBytes = existingPaths.Sum(p => new FileInfo(p).Length);
            var completedBytes = 0L;
            ReportByteStatistics(0, totalBytes);
            if (totalBytes > 0)
            {
                progress?.Report(0);
                byteProgress?.Report((0, totalBytes));
            }

            foreach (var path in existingPaths)
            {
                cancellationToken.ThrowIfCancellationRequested();
                var fileSize = new FileInfo(path).Length;

                var destination = Path.Combine(imagesDir, GetUniqueFileName(imagesDir, Path.GetFileName(path)));
                var completedBeforeFile = completedBytes;
                await ProjectFiles.CopyAsync(path, destination, cancellationToken: cancellationToken, progress: new Progress<double>(fraction =>
                {
                    if (generation != _progressGeneration || !double.IsFinite(fraction)) return;
                    if (totalBytes > 0)
                    {

                        var overallBytes = completedBeforeFile + fraction / 100.0 * fileSize;
                        var reportedBytes = Math.Max(completedBytes, (long)overallBytes);
                        ReportByteStatistics(reportedBytes, totalBytes);
                        progress?.Report(reportedBytes * 100.0 / totalBytes);
                        byteProgress?.Report((reportedBytes, totalBytes));
                    }
                }));

                copiedPaths.Add(destination);
                completedBytes += fileSize;
                ReportByteStatistics(completedBytes, totalBytes);
                progress?.Report(totalBytes > 0 ? completedBytes * 100.0 / totalBytes : 100);
                byteProgress?.Report((completedBytes, totalBytes));

                var relative = context.RelativePath(destination);
                if (relative is null)
                {
                    File.Delete(destination);
                    continue;
                }

                var format = await Task.Run(() => ImageInputService.DetectFormat(destination));
                var kind = ImageInputService.ParseFormatLabel(format);
                if (!ImageInputService.SupportsUnpack(destination, kind))
                {
                    LogService.Instance.Write(LogLevel.Warn, "Images",
                        $"Imported file is not unpackable and was not added to the image list: {destination}");
                    continue;
                }

                imported.Add(new ImageEntryViewModel
                {
                    DisplayName = Path.GetFileName(destination),
                    RelativePath = relative,
                    SizeBytes = new FileInfo(destination).Length,
                    Format = format
                });
            }

            if (imported.Count == 0)
            {
                StatusText = LanguageService.Instance.GetString("ImageView_NoSelection");
                committed = true;
                if (progress is null && byteProgress is null)
                    await ShowPromptAsync(StatusText);
                return;
            }

            foreach (var entry in imported)
            {
                Images.Add(entry);
            }

            var firstFs = imported.FirstOrDefault(e => e.Format is "ext4" or "erofs");
            if (firstFs is not null)
            {
                ProjectSettingViewModel.Instance?.ApplySourceFormat(firstFs.Format);
            }

            LogService.Instance.Write(LogLevel.Info, "Images", $"Imported {imported.Count} image(s)  已导入 {imported.Count} 个镜像");
            StatusText = LanguageService.Instance.GetString("ImageView_OperationDone");
            var history = CreateOutputOperation(HistoryOperationKind.ImportImages,
                $"Import {imported.Count} image(s)", imported.Select(e => context.ResolvePath(e.RelativePath)!));
            history?.Count = imported.Count;
            history?.RelativePaths = [.. imported.Select(e => e.RelativePath)];
            OperationHistoryService.Instance.Record(
                $"Import {imported.Count} image(s)", history,
                () =>
                {
                    if (history is not null) UndoOutput(history);
                    foreach (var entry in imported)
                    {
                        Images.Remove(entry);
                    }
                },
                () =>
                {
                    if (history is not null) RedoOutput(history);
                    foreach (var entry in imported)
                    {
                        Images.Add(entry);
                    }
                });
            committed = true;
        }
        catch (Exception ex)
        {
            StatusText = UserError.Describe(ex);
            LogService.Instance.Write(LogLevel.Error, "Images", $"Import failed: {ex.Message}  导入失败：{ex.Message}");
            if (progress is not null || byteProgress is not null) throw;
            await ShowPromptAsync(StatusText, Ursa.Controls.MessageBoxIcon.Error);
        }
        finally
        {
            if (!committed)
            {
                foreach (var entry in imported)
                {
                    Images.Remove(entry);
                }
                foreach (var path in copiedPaths)
                {
                    File.Delete(path);
                }
            }
            IsOperating = false;
        }
    }

    /// <summary>
    /// Reports whether the active sub-project was unpacked from a Super or Payload container.
    /// <para>报告活动子项目是否由 Super 或 Payload 容器解包而来。</para>
    /// </summary>
    /// <param name="context">The host project context. <para>宿主工程上下文。</para></param>
    /// <returns>True when source-container metadata is present. <para>存在源容器元数据时为 true。</para></returns>
    internal static bool IsDerivedContainerProject(ProjectContextService context)
    {
        if (!context.IsProjectOpen || context.ActiveSubProject?.RootPath is not { } root) return false;
        try
        {
            return SourceContainerMetadataService.HasConfig(root, "super")
                || SourceContainerMetadataService.HasConfig(root, "payload");
        }
        catch (Exception ex) when (ex is IOException or UnauthorizedAccessException)
        {
            LogService.Instance.Write(LogLevel.Warn, "Images", $"Container source probe failed: {ex.Message}");
            return false;
        }
    }

    /// <summary>
    /// Probes the selected files and returns those identified as Super or Payload containers.
    /// <para>探测所选文件，返回被识别为 Super 或 Payload 容器的文件。</para>
    /// </summary>
    /// <param name="paths">Candidate file paths. <para>候选文件路径。</para></param>
    /// <param name="cancellationToken">Cancels the probe. <para>取消探测。</para></param>
    /// <returns>The container paths, in selection order. <para>按选择顺序排列的容器路径。</para></returns>
    internal static async Task<List<string>> FindContainerImportsAsync(IEnumerable<string> paths,
        CancellationToken cancellationToken)
    {
        var result = new List<string>();
        var comparison = OperatingSystem.IsWindows() ? StringComparer.OrdinalIgnoreCase : StringComparer.Ordinal;
        foreach (var path in paths.Distinct(comparison))
        {
            cancellationToken.ThrowIfCancellationRequested();
            if (!File.Exists(path)) continue;
            var format = await Task.Run(() => ImageInputService.ProbeFormat(path), cancellationToken).ConfigureAwait(true);
            if (format is ImageFormatKind.Super or ImageFormatKind.Payload) result.Add(path);
        }

        return result;
    }

    /// <summary>
    /// Imports a single container file into the project and registers its image entry.
    /// <para>把单个容器文件导入工程并登记对应的镜像条目。</para>
    /// </summary>
    /// <param name="sourcePath">Source container path. <para>容器源文件路径。</para></param>
    /// <param name="formatLabel">Format column text (super / payload / zip / update.bin). <para>格式列显示文本（super / payload / zip / update.bin）。</para></param>
    /// <returns>The registered entry; null when no project is open or the source is missing. <para>登记的镜像条目；未打开工程或源不存在时为 null。</para></returns>
    public async Task<ImageEntryViewModel?> ImportContainerAsync(string sourcePath, string formatLabel, IProgress<double>? progress = null,
        IProgress<(long Processed, long Total)>? byteProgress = null, CancellationToken cancellationToken = default)
    {
        var context = ProjectContextService.Instance;
        if (!context.IsProjectOpen || context.ActiveSubProject is null || !File.Exists(sourcePath))
        {
            return null;
        }

        if (IsOperating) return null;
        IsOperating = true;
        StatusText = LanguageService.Instance.GetString("NewProject_Copying");
        var generation = _progressGeneration;
        string? copiedPath = null;
        ImageEntryViewModel? addedEntry = null;
        var committed = false;
        try
        {
            var imagesDir = context.EnsureImagesDirectory();
            var destination = Path.Combine(imagesDir, GetUniqueFileName(imagesDir, Path.GetFileName(sourcePath)));
            var totalBytes = new FileInfo(sourcePath).Length;
            ReportByteStatistics(0, totalBytes);
            byteProgress?.Report((0, totalBytes));
            await ProjectFiles.CopyAsync(sourcePath, destination, cancellationToken: cancellationToken, progress: new Progress<double>(percent =>
            {
                if (generation != _progressGeneration || !double.IsFinite(percent)) return;
                ReportByteStatistics((long)(totalBytes * Math.Clamp(percent, 0, 100) / 100), totalBytes);
                progress?.Report(percent);
                byteProgress?.Report(((long)(totalBytes * percent / 100), totalBytes));
            })).ConfigureAwait(true);
            copiedPath = destination;
            ReportByteStatistics(totalBytes, totalBytes);
            progress?.Report(100);
            byteProgress?.Report((totalBytes, totalBytes));
            StatusText = LanguageService.Instance.GetString("ImageView_OperationDone");
            var relative = context.RelativePath(destination);
            if (relative is null)
            {
                File.Delete(destination);
                return null;
            }

            var entry = new ImageEntryViewModel
            {
                DisplayName = Path.GetFileName(destination),
                RelativePath = relative,
                SizeBytes = new FileInfo(destination).Length,
                Format = formatLabel
            };
            Images.Add(entry);
            addedEntry = entry;
            var history = CreateOutputOperation(HistoryOperationKind.ImportImages,
                $"Import {entry.DisplayName}", [destination]);
            if (history is not null)
            {
                history.Count = 1;
                history.RelativePaths = [relative];
            }
            OperationHistoryService.Instance.Record(
                history?.Description ?? $"Import {entry.DisplayName}", history,
                () =>
                {
                    if (history is not null) UndoOutput(history);
                    Images.Remove(entry);
                },
                () =>
                {
                    if (history is not null) RedoOutput(history);
                    if (!Images.Contains(entry)) Images.Add(entry);
                });
            committed = true;
            return entry;
        }
        catch (Exception ex)
        {
            StatusText = UserError.Describe(ex);
            throw;
        }
        finally
        {
            if (!committed)
            {
                if (addedEntry is not null)
                {
                    Images.Remove(addedEntry);
                }
                if (copiedPath is not null)
                {
                    File.Delete(copiedPath);
                }
            }
            IsOperating = false;
        }
    }

    /// <summary>
    /// Registers an extracted file already inside the project (images/) as an image entry (no copy). Content
    /// that probes as <c>unknown</c> (an ELF executable extracted under an <c>.img</c> name, for example) or an
    /// empty file is left unregistered, because container extraction names every partition
    /// <c>&lt;name&gt;.img</c> by convention and the name says nothing about the payload.
    /// <para>把已在工程内（images/）的提取产物登记为镜像条目（不复制文件）。探测结果为 <c>unknown</c>
    /// 的内容（例如以 <c>.img</c> 命名的 ELF 可执行文件）或空文件不予登记：容器提取按约定把每个分区
    /// 都命名为 <c>&lt;名字&gt;.img</c>，名称本身不能说明载荷，只有内容探测能判定格式。</para>
    /// </summary>
    /// <param name="absolutePath">Absolute path of the extracted file. <para>提取产物的绝对路径。</para></param>
    /// <returns>The registered entry; null when the path is outside the project or the content is not a recognized image. <para>登记的镜像条目；路径不在工程内或内容不是可识别镜像时为 null。</para></returns>
    public ImageEntryViewModel? AddExtractedImage(string absolutePath)
        => AddExtractedImage(absolutePath, sourceFormat: null);

    /// <summary>
    /// Registers an extracted file already inside the project (images/) as an image entry, falling back to the
    /// format of the source container entry when content probing cannot identify it. Vendor packages routinely
    /// carry payloads such as <c>.sin</c>, <c>.fex</c> or <c>.mbn</c> whose bytes are not a standalone image, and
    /// dropping them would silently discard a user selection.
    /// <para>把已在工程内（images/）的提取产物登记为镜像条目；内容探测无法识别时回退到来源容器条目的格式。
    /// 厂商包常带有 <c>.sin</c>、<c>.fex</c>、<c>.mbn</c> 等并非独立镜像的负载，直接丢弃会静默吞掉用户的选择。</para>
    /// </summary>
    /// <param name="absolutePath">Absolute path of the extracted file. <para>提取产物的绝对路径。</para></param>
    /// <param name="sourceFormat">Format label carried by the selected container entry, or null when unknown.
    /// <para>所选容器条目的格式标签；未知时为 null。</para></param>
    /// <returns>The registered entry; null when the path is outside the project, the file is empty, or neither
    /// content nor <paramref name="sourceFormat"/> identifies a format.
    /// <para>登记的镜像条目；路径不在工程内、文件为空，或内容与来源格式都无法识别时为 null。</para></returns>
    public ImageEntryViewModel? AddExtractedImage(string absolutePath, string? sourceFormat)
    {
        var context = ProjectContextService.Instance;
        if (!context.IsProjectOpen || !File.Exists(absolutePath))
        {
            return null;
        }

        var relative = context.RelativePath(absolutePath);
        if (relative is null)
        {
            return null;
        }

        var size = new FileInfo(absolutePath).Length;
        var format = ImageInputService.DetectFormat(absolutePath);
        var known = ImageInputService.ParseFormatLabel(format) != ImageFormatKind.Unknown;
        if (size == 0 || !known && string.IsNullOrWhiteSpace(sourceFormat))
        {
            LogService.Instance.Write(LogLevel.Warn, "Images",
                $"Extracted file carries no recognized image content and was not registered: {absolutePath}  "
                + $"提取产物不是可识别镜像，未登记：{absolutePath}");
            return null;
        }

        var entry = new ImageEntryViewModel
        {
            DisplayName = Path.GetFileName(absolutePath),
            RelativePath = relative,
            SizeBytes = size,
            Format = known ? format : sourceFormat!
        };
        Images.Add(entry);
        return entry;
    }

    /// <summary>
    /// Copies the currently selected image from the project directory to the target path.
    /// <para>将当前选中的镜像从项目目录复制到目标路径。</para>
    /// </summary>
    /// <param name="targetPath">
    /// The target export file path.
    /// <para>导出目标文件路径。</para>
    /// </param>
    public async Task ExportAsync(string targetPath)
    {
        var image = SelectedImage;
        if (image is null || string.IsNullOrEmpty(targetPath))
        {
            return;
        }

        var source = GetSelectedSourcePath(image, "Export");
        if (source is null)
        {
            return;
        }

        if (IsOperating) return;
        IsOperating = true;
        StatusText = image.DisplayName;
        var generation = _progressGeneration;
        Exception? failure = null;
        try
        {
            var total = new FileInfo(source).Length;
            ReportByteStatistics(0, total);
            await ProjectFiles.CopyAsync(source, targetPath, overwrite: true, progress: new Progress<double>(percent =>
            {
                if (generation == _progressGeneration && double.IsFinite(percent))
                    ReportByteStatistics((long)(total * Math.Clamp(percent, 0, 100) / 100), total);
            }));
            ReportByteStatistics(total, total);
            StatusText = LanguageService.Instance.GetString("ImageView_OperationDone");
            LogService.Instance.Write(LogLevel.Info, "Images", $"Exported {image.DisplayName} -> {targetPath}  已导出 {image.DisplayName}");
        }
        catch (Exception ex)
        {
            failure = ex;
            StatusText = UserError.Describe(ex);
            LogService.Instance.Write(LogLevel.Error, "Images", $"Export failed: {ex.Message}  导出失败：{ex.Message}");
        }
        finally { IsOperating = false; }
        if (failure is not null)
            await ShowPromptAsync(StatusText, Ursa.Controls.MessageBoxIcon.Error);
    }
}