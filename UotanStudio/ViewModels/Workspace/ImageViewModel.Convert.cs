using UotanStudio.Compress.Processor.Brotli;
using UotanStudio.Firmware.Formats.Dat;
using UotanStudio.Firmware.Formats.Sparse;
using UotanStudio.Firmware.Formats.Sparse.IO;
using UotanStudio.Pipeline.Projects;
using UotanStudio.Services;
using UotanStudio.Services.Firmware;
using UotanStudio.Services.Projects;

namespace UotanStudio.ViewModels.Workspace;

internal partial class ImageViewModel
{
    internal const string ConvertSparse = "sparse";

    internal const string ConvertImgToDat = "dat";

    internal const string ConvertImgToBr = "br";

    /// <summary>Whether the file can be converted between sparse, raw, dat and br forms, which decides whether the conversion menu is offered.
    /// <para>判断该文件能否在 sparse、raw、dat 与 br 形式之间转换，用于决定是否显示转换菜单。</para></summary>
    /// <param name="path">File path to test. <para>待判断的文件路径。</para></param>
    /// <returns><see langword="true"/> when at least one conversion applies. <para>至少一种转换适用时为 <see langword="true"/>。</para></returns>
    internal static bool SupportsFormatConversion(string path) => ImageInputService.SupportsFormatConversion(path);

    internal sealed record FormatConversionPreview(string Operation, string OutputDirectory, IReadOnlyList<string> OutputPaths);

    /// <summary>
    /// Computes the expected result of a format conversion for the context-menu confirmation dialog
    /// (operation description and expected output files).
    /// <para>计算一次格式转换的预期结果，供右键菜单弹出确认对话框展示操作内容与预期输出文件。</para>
    /// </summary>
    /// <param name="sourcePath">Absolute path of the source image. <para>源镜像的绝对路径。</para></param>
    /// <param name="direction">Conversion direction: <see cref="ConvertSparse"/>, <see cref="ConvertImgToDat"/> or <see cref="ConvertImgToBr"/>.
    /// <para>转换方向：<see cref="ConvertSparse"/>、<see cref="ConvertImgToDat"/>、<see cref="ConvertImgToBr"/>。</para></param>
    /// <returns>Expected output description. Validation fails if the source is outside the active subproject.
    /// <para>预期输出描述；源不属于活动子项目等校验不通过时抛出异常。</para></returns>
    internal FormatConversionPreview GetFormatConversionPreview(string sourcePath, string direction)
    {
        var (full, project) = ValidateConversionSource(sourcePath);
        var outputDir = Directory.CreateDirectory(project.OutputDir).FullName;
        var baseName = Path.GetFileNameWithoutExtension(full);
        var format = ImageInputService.ProbeFormat(full);

        string[] outputPaths;
        if (direction == ConvertSparse)
        {
            var toSparse = format != ImageFormatKind.Sparse;
            outputPaths = [Path.Combine(outputDir, baseName + (toSparse ? ".sparse" : ".raw"))];
        }
        else if (direction == ConvertImgToDat)
        {
            outputPaths = [Path.Combine(outputDir, baseName + ".new.dat"), Path.Combine(outputDir, baseName + ".transfer.list")];
        }
        else if (direction == ConvertImgToBr)
        {
            outputPaths = [Path.Combine(outputDir, baseName + ".new.dat.br"), Path.Combine(outputDir, baseName + ".transfer.list")];
        }
        else
        {
            throw new ArgumentOutOfRangeException(nameof(direction), direction, "Unknown conversion direction.");
        }

        return new FormatConversionPreview(GetOperationLabel(direction, format, baseName), outputDir, outputPaths);
    }

    /// <summary>Runs one image format conversion and reports byte progress to the image manager panel's progress display (percentage, visual progress, speed, processed size and estimated time left).
    /// <para>执行一次镜像格式转换并把按字节进度上报到镜像管理面板的进度显示 （百分比、可视化进度、速度、已处理大小与预计剩余时间）。</para></summary>
    /// <param name="sourcePath">Absolute path of the source image. <para>源镜像的绝对路径。</para></param>
    /// <param name="direction">Conversion direction (same as <see cref="GetFormatConversionPreview"/>). <para>转换方向（同 <see cref="GetFormatConversionPreview"/>）。</para></param>
    /// <returns>Absolute paths written to <c>output/</c> by this conversion. <para>本次转换产出到 <c>output/</c> 的绝对路径列表。</para></returns>
    /// <exception cref="IOException">The source is outside the active subproject or conversion failed. <para>源不属于活动子项目或转换失败时抛出。</para></exception>
    internal async Task<IReadOnlyList<string>> RunExplorerFormatConversionAsync(string sourcePath, string direction)
    {
        if (IsOperating)
        {
            throw new InvalidOperationException("Another image operation is in progress.");
        }

        var (full, project) = ValidateConversionSource(sourcePath);
        var outputDir = Directory.CreateDirectory(project.OutputDir).FullName;
        var baseName = Path.GetFileNameWithoutExtension(full);
        var format = ImageInputService.ProbeFormat(full);

        IsOperating = true;

        var generation = _progressGeneration;
        ProgressPercent = -1;
        _meter.Reset();
        try
        {
            StatusText = string.Format(LanguageService.Instance.GetString("Image_ConvertStage"),
                GetOperationLabel(direction, format, baseName));
            IReadOnlyList<string> produced = direction switch
            {
                ConvertSparse => await ConvertSparseImageAsync(full, outputDir, baseName, format, generation),
                ConvertImgToDat => await ConvertToDatOrBrAsync(full, outputDir, baseName, format, br: false, generation),
                ConvertImgToBr => await ConvertToDatOrBrAsync(full, outputDir, baseName, format, br: true, generation),
                _ => throw new ArgumentOutOfRangeException(nameof(direction), direction, "Unknown conversion direction.")
            };
            StatusText = string.Format(LanguageService.Instance.GetString("Image_ConvertSummary"), string.Join("  ·  ", produced));
            LogService.Instance.Write(LogLevel.Info, "Images", StatusText);
            return produced;
        }
        catch
        {
            StatusText = LanguageService.Instance.GetString("Image_ConvertFailed");
            LogService.Instance.Write(LogLevel.Error, "Images", $"Format conversion ({direction}) failed: {sourcePath}");
            throw;
        }
        finally
        {
            IsOperating = false;
        }
    }

    /// <summary>Resolves and validates the source image of a conversion against the active sub-project. <para>根据活动子项目解析并校验待转换的源镜像。</para></summary>
    private static (string Full, SubProjectContext Project) ValidateConversionSource(string sourcePath)
    {
        var context = ProjectContextService.Instance;
        var project = context.ActiveSubProject ?? throw new IOException("Select a sub-project before converting.");
        var root = Path.TrimEndingDirectorySeparator(Path.GetFullPath(project.RootPath));
        var full = Path.GetFullPath(sourcePath);
        if (!full.StartsWith(root + Path.DirectorySeparatorChar, StringComparison.OrdinalIgnoreCase))
            throw new IOException("Select the sub-project containing this image before converting.");
        if (!File.Exists(full))
            throw new FileNotFoundException("Image file not found.", full);
        return (full, project);
    }

    /// <summary>Builds the localized operation label shown in the confirmation dialog and progress text.
    /// <para>生成确认对话框和进度提示使用的本地化操作名称。</para></summary>
    private static string GetOperationLabel(string direction, ImageFormatKind format, string baseName)
    {
        var language = LanguageService.Instance;
        if (direction == ConvertSparse)
        {
            var toSparse = format != ImageFormatKind.Sparse;
            return language.GetString(toSparse ? "Image_ConvertRawToSparse" : "Image_ConvertSparseToRaw");
        }
        return string.Format(language.GetString(direction == ConvertImgToBr ? "Image_ConvertImgToBr" : "Image_ConvertImgToDat"), baseName);
    }

    /// <summary>Creates a phase progress that reports the UTC context and maps a phase-local byte count onto the overall total.
    /// <para>创建阶段进度，将阶段字节数映射到总进度并报告 UTC 上下文。</para></summary>
    private IProgress<long> CreateConversionByteProgress(long baseOffset, long globalTotal, int generation)
        => new Progress<long>(local =>
        {
            if (generation != _progressGeneration || !IsOperating) return;
            ReportByteStatistics(baseOffset + local, globalTotal);
        });

    private async Task<IReadOnlyList<string>> ConvertSparseImageAsync(string source, string outputDir, string baseName, ImageFormatKind format, int generation)
    {
        var toSparse = format != ImageFormatKind.Sparse;
        var output = Path.Combine(outputDir, baseName + (toSparse ? ".sparse" : ".raw"));
        if (toSparse)
        {
            var total = new FileInfo(source).Length;
            var progress = CreateConversionByteProgress(0, total, generation);
            await Task.Run(() =>
            {
                using var input = new FileStream(source, FileMode.Open, FileAccess.Read, FileShare.Read, 1024 * 1024, FileOptions.SequentialScan);
                using var paced = new ProgressReadStream(input, total, progress);
                using var outputStream = File.Create(output);
                SparseImageConverter.ConvertRawToSparse(paced, outputStream, 4096, total);
            });
        }
        else
        {
            using var input = new SparseReadStream(SparseReader.FromImageFile(source));
            var total = input.Length;
            var progress = CreateConversionByteProgress(0, total, generation);
            using var outputStream = File.Create(output);
            await Task.Run(() => CopyWithProgress(input, outputStream, total, progress));
        }
        return [output];
    }

    private async Task<IReadOnlyList<string>> ConvertToDatOrBrAsync(string source, string outputDir, string baseName, ImageFormatKind format, bool br, int generation)
    {
        var datPath = Path.Combine(outputDir, baseName + ".new.dat");
        var transferPath = Path.Combine(outputDir, baseName + ".transfer.list");

        var rawInput = source;
        string? stagingRaw = null;
        var rawPhases = 1;
        long rawSize;
        if (format == ImageFormatKind.Sparse)
        {
            stagingRaw = Path.Combine(outputDir, ".convert-" + Guid.NewGuid().ToString("N") + ".raw");
            rawPhases = 2;
            using (var logical = new SparseReadStream(SparseReader.FromImageFile(source)))
            {
                rawSize = logical.Length;
            }
            var expandBase = 0L;
            var expandTotal = checked(rawPhases * rawSize);
            var expandProgress = CreateConversionByteProgress(expandBase, expandTotal, generation);
            using (var input = new SparseReadStream(SparseReader.FromImageFile(source)))
            using (var outputStream = File.Create(stagingRaw))
            {
                await Task.Run(() => CopyWithProgress(input, outputStream, rawSize, expandProgress));
            }
        }
        else
        {
            rawSize = new FileInfo(source).Length;
        }

        var succeeded = false;
        try
        {

            var datBase = (rawPhases - 1) * rawSize;
            var datTotal = checked(rawPhases * rawSize);
            var datProgress = new Progress<(long Processed, long Total)>(p =>
            {
                if (generation != _progressGeneration || !IsOperating) return;
                ReportByteStatistics(datBase + p.Processed, datTotal);
            });
            await Task.Run(() => DatWriter.Write(rawInput, datPath, transferPath, new DatWriteOptions(), datProgress));

            if (!br)
            {
                succeeded = true;
                return [datPath, transferPath];
            }

            var datSize = new FileInfo(datPath).Length;
            var brPath = datPath + ".br";
            var brBase = checked(rawPhases * rawSize);
            var brTotal = checked(brBase + datSize);
            var brProgress = CreateConversionByteProgress(brBase, brTotal, generation);
            await Task.Run(() =>
            {
                using var input = new FileStream(datPath, FileMode.Open, FileAccess.Read, FileShare.Read, 1024 * 1024, FileOptions.SequentialScan);
                using var paced = new ProgressReadStream(input, datSize, brProgress);
                using var output = File.Create(brPath);
                BrotliCompressor.Instance.Compress(paced, output);
            });
            File.Delete(datPath);
            succeeded = true;
            return [brPath, transferPath];
        }
        finally
        {

            if (stagingRaw is not null) TryDelete(stagingRaw);
            if (!succeeded)
            {
                TryDelete(datPath);
                TryDelete(datPath + ".br");
                TryDelete(transferPath);
            }
        }
    }

    /// <summary>Streams bytes from source to destination while reporting cumulative processed bytes. <para>流式复制数据并报告累计处理字节数。</para></summary>
    private static void CopyWithProgress(Stream source, Stream destination, long total, IProgress<long> progress)
    {
        var buffer = new byte[1024 * 1024];
        long processed = 0;
        int read;
        while ((read = source.Read(buffer, 0, buffer.Length)) > 0)
        {
            destination.Write(buffer, 0, read);
            processed += read;
            progress.Report(Math.Min(processed, total));
        }
    }

    private static void TryDelete(string path)
    {
        try
        {
            if (File.Exists(path)) File.Delete(path);
        }
        catch (Exception ex)
        {
            LogService.Instance.Write(LogLevel.Warn, "Images", $"Conversion cleanup failed for {path}: {ex.Message}  转换清理失败：{ex.Message}");
        }
    }

    private sealed class ProgressReadStream : Stream
    {
        private readonly Stream _inner;
        private readonly long _total;
        private readonly IProgress<long>? _progress;
        private long _read;

        internal ProgressReadStream(Stream inner, long total, IProgress<long>? progress)
        {
            _inner = inner;
            _total = Math.Max(0, total);
            _progress = progress;
        }

        public override bool CanRead => true;
        public override bool CanSeek => true;
        public override bool CanWrite => false;
        public override long Length => _inner.Length;

        public override long Position
        {
            get => _inner.Position;
            set => _inner.Position = value;
        }

        public override int Read(byte[] buffer, int offset, int count)
        {
            var read = _inner.Read(buffer, offset, count);
            if (read > 0) Note(read);
            return read;
        }

        public override int Read(Span<byte> buffer)
        {
            var read = _inner.Read(buffer);
            if (read > 0) Note(read);
            return read;
        }

        public override long Seek(long offset, SeekOrigin origin) => _inner.Seek(offset, origin);
        public override void Flush() => _inner.Flush();
        public override void SetLength(long value) => _inner.SetLength(value);
        public override void Write(byte[] buffer, int offset, int count) => _inner.Write(buffer, offset, count);

        private void Note(int read)
        {
            _read = Math.Min(_read + read, _total);
            _progress?.Report(_read);
        }

        protected override void Dispose(bool disposing)
        {
            if (disposing) _inner.Dispose();
            base.Dispose(disposing);
        }
    }
}