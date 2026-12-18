using System.Buffers.Binary;
using UotanStudio.Core.IO;
using UotanStudio.FileSystem.Erofs.Maintenance;
using UotanStudio.FileSystem.Erofs.Models;
using UotanStudio.FileSystem.Erofs.Parser;
using UotanStudio.FileSystem.Extraction;
using UotanStudio.Hash.Crc32c;
using UotanStudio.Paths;

namespace UotanStudio.FileSystem.Erofs;

/// <summary>
/// Managed maintenance entry point for EROFS images: read-only consistency checking, structured dumping,
/// safe metadata repair on a private copy, and optional extraction verification. Capacity resize and
/// minimization are not provided because the format has no capacity metadata to rewrite.
/// <para>EROFS 镜像的托管维护入口：只读一致性检查、结构化转储、私有副本上的安全元数据修复以及可选的解包验证。
/// 格式没有可改写的容量元数据，因此不提供容量调整与最小化。</para>
/// </summary>
public static class ErofsImageMaintenance
{
    /// <summary>Capability boundary of the entry point. <para>入口的能力边界。</para></summary>
    public static ErofsMaintenanceCapabilities Capabilities => ErofsMaintenanceCapabilities.Instance;

    /// <summary>Checks an EROFS image file for full-image consistency without modifying it.
    /// <para>检查 EROFS 镜像文件的整盘一致性，不修改镜像。</para></summary>
    /// <param name="inputPath">Existing image file opened read-only. <para>以只读方式打开的现存镜像文件。</para></param>
    /// <param name="options">Check budgets and payload-verification switch; <see langword="null"/> uses defaults.
    /// <para>检查预算与负载验证开关；为 <see langword="null"/> 时使用默认值。</para></param>
    /// <param name="cancellationToken">Token observed by metadata reads, traversal and verification.
    /// <para>元数据读取、遍历与验证所观察的取消令牌。</para></param>
    /// <returns>A structured report; corruption is reported as findings rather than thrown.
    /// <para>结构化报告；损坏以发现项的形式报告而不是抛出。</para></returns>
    /// <exception cref="ArgumentException"><paramref name="inputPath"/> is empty or whitespace.
    /// <para><paramref name="inputPath"/> 为空或仅空白。</para></exception>
    /// <exception cref="ArgumentOutOfRangeException">A budget in <paramref name="options"/> is not positive.
    /// <para><paramref name="options"/> 中的预算不是正数。</para></exception>
    /// <exception cref="OperationCanceledException"><paramref name="cancellationToken"/> was signalled.
    /// <para><paramref name="cancellationToken"/> 已被触发。</para></exception>
    public static async Task<ErofsCheckReport> CheckAsync(string inputPath, ErofsCheckOptions? options = null,
        CancellationToken cancellationToken = default)
    {
        RequirePath(inputPath, nameof(inputPath));
        options ??= new ErofsCheckOptions();
        ValidateCheckOptions(options);
        cancellationToken.ThrowIfCancellationRequested();
        var fullPath = Path.GetFullPath(inputPath);
        return await Task.Run(() =>
        {
            using var source = ErofsMaintenanceSource.OpenPath(fullPath);
            return ErofsMaintenanceInspector.Analyze(source, options, collectDump: false, cancellationToken).Report;
        }, cancellationToken).ConfigureAwait(false);
    }

    /// <summary>Checks an EROFS image read from a seekable stream without modifying or closing it.
    /// <para>检查从可寻址流读取的 EROFS 镜像，不修改也不关闭该流。</para></summary>
    /// <param name="image">Readable, seekable stream covering the complete image from its current position.
    /// <para>从当前位置起覆盖完整镜像的可读可寻址流。</para></param>
    /// <param name="options">Check budgets and payload-verification switch; <see langword="null"/> uses defaults.
    /// <para>检查预算与负载验证开关；为 <see langword="null"/> 时使用默认值。</para></param>
    /// <param name="cancellationToken">Token observed by metadata reads, traversal and verification.
    /// <para>元数据读取、遍历与验证所观察的取消令牌。</para></param>
    /// <returns>A structured report; corruption is reported as findings rather than thrown.
    /// <para>结构化报告；损坏以发现项的形式报告而不是抛出。</para></returns>
    /// <exception cref="ArgumentException"><paramref name="image"/> is not readable and seekable.
    /// <para><paramref name="image"/> 不可读或不可寻址。</para></exception>
    /// <exception cref="ArgumentOutOfRangeException">A budget in <paramref name="options"/> is not positive.
    /// <para><paramref name="options"/> 中的预算不是正数。</para></exception>
    /// <exception cref="OperationCanceledException"><paramref name="cancellationToken"/> was signalled.
    /// <para><paramref name="cancellationToken"/> 已被触发。</para></exception>
    public static async Task<ErofsCheckReport> CheckAsync(Stream image, ErofsCheckOptions? options = null,
        CancellationToken cancellationToken = default)
    {
        ArgumentNullException.ThrowIfNull(image);
        options ??= new ErofsCheckOptions();
        ValidateCheckOptions(options);
        using var source = ErofsMaintenanceSource.FromStream(image);
        cancellationToken.ThrowIfCancellationRequested();
        return await Task.Run(() => ErofsMaintenanceInspector.Analyze(source, options, false, cancellationToken).Report,
            cancellationToken).ConfigureAwait(false);
    }

    /// <summary>Checks an EROFS image together with its extra device streams without modifying or closing them.
    /// <para>连同额外设备流一起检查 EROFS 镜像，不修改也不关闭这些流。</para></summary>
    /// <param name="deviceStreams">Device streams indexed by device id; index zero is the primary image. Missing streams are reported as unavailable devices.
    /// <para>按设备 id 索引的设备流；索引零为主镜像。缺失的流会作为不可用设备报告。</para></param>
    /// <param name="options">Check budgets and payload-verification switch; <see langword="null"/> uses defaults.
    /// <para>检查预算与负载验证开关；为 <see langword="null"/> 时使用默认值。</para></param>
    /// <param name="cancellationToken">Token observed by metadata reads, traversal and verification.
    /// <para>元数据读取、遍历与验证所观察的取消令牌。</para></param>
    /// <returns>A structured report; corruption is reported as findings rather than thrown.
    /// <para>结构化报告；损坏以发现项的形式报告而不是抛出。</para></returns>
    /// <exception cref="ArgumentException">The list is empty or a stream is not readable and seekable.
    /// <para>列表为空，或某个流不可读或不可寻址。</para></exception>
    /// <exception cref="OperationCanceledException"><paramref name="cancellationToken"/> was signalled.
    /// <para><paramref name="cancellationToken"/> 已被触发。</para></exception>
    public static async Task<ErofsCheckReport> CheckAsync(IReadOnlyList<Stream> deviceStreams,
        ErofsCheckOptions? options = null, CancellationToken cancellationToken = default)
    {
        ArgumentNullException.ThrowIfNull(deviceStreams);
        options ??= new ErofsCheckOptions();
        ValidateCheckOptions(options);
        using var source = ErofsMaintenanceSource.FromStreams(deviceStreams);
        cancellationToken.ThrowIfCancellationRequested();
        return await Task.Run(() => ErofsMaintenanceInspector.Analyze(source, options, false, cancellationToken).Report,
            cancellationToken).ConfigureAwait(false);
    }

    /// <summary>Dumps geometry, devices, metadata, inodes, directory trees, extents, chunks, xattrs and compression statistics.
    /// <para>转储几何、设备、元数据、inode、目录树、extent、chunk、扩展属性与压缩统计。</para></summary>
    /// <param name="inputPath">Existing image file opened read-only. <para>以只读方式打开的现存镜像文件。</para></param>
    /// <param name="options">Dump budgets and inconsistency switch; <see langword="null"/> uses defaults.
    /// <para>转储预算与不一致镜像开关；为 <see langword="null"/> 时使用默认值。</para></param>
    /// <param name="cancellationToken">Token observed by inspection. <para>检查所观察的取消令牌。</para></param>
    /// <returns>The structured dump. <para>结构化转储。</para></returns>
    /// <exception cref="FileSystemCorruptedException">The image cannot be dumped, or contains error findings while <see cref="ErofsDumpOptions.AllowInconsistent"/> is clear.
    /// <para>镜像无法转储，或在 <see cref="ErofsDumpOptions.AllowInconsistent"/> 未置位时存在 Error 级发现。</para></exception>
    /// <exception cref="OperationCanceledException"><paramref name="cancellationToken"/> was signalled.
    /// <para><paramref name="cancellationToken"/> 已被触发。</para></exception>
    public static async Task<ErofsDumpReport> DumpAsync(string inputPath, ErofsDumpOptions? options = null,
        CancellationToken cancellationToken = default)
    {
        RequirePath(inputPath, nameof(inputPath));
        options ??= new ErofsDumpOptions();
        ValidateDumpOptions(options);
        cancellationToken.ThrowIfCancellationRequested();
        var fullPath = Path.GetFullPath(inputPath);
        return await Task.Run(() =>
        {
            using var source = ErofsMaintenanceSource.OpenPath(fullPath);
            var analysis = ErofsMaintenanceInspector.Analyze(source, ToCheckOptions(options), collectDump: true,
                cancellationToken);
            return BuildDump(analysis, options.AllowInconsistent);
        }, cancellationToken).ConfigureAwait(false);
    }

    /// <summary>Dumps geometry, metadata and data layout of an EROFS image read from a seekable stream.
    /// <para>转储从可寻址流读取的 EROFS 镜像的几何、元数据与数据布局。</para></summary>
    /// <param name="image">Readable, seekable stream covering the complete image; it is not modified or closed.
    /// <para>覆盖完整镜像的可读可寻址流；不修改也不关闭。</para></param>
    /// <param name="options">Dump budgets and inconsistency switch; <see langword="null"/> uses defaults.
    /// <para>转储预算与不一致镜像开关；为 <see langword="null"/> 时使用默认值。</para></param>
    /// <param name="cancellationToken">Token observed by inspection. <para>检查所观察的取消令牌。</para></param>
    /// <returns>The structured dump. <para>结构化转储。</para></returns>
    /// <exception cref="FileSystemCorruptedException">The image cannot be dumped, or contains error findings while <see cref="ErofsDumpOptions.AllowInconsistent"/> is clear.
    /// <para>镜像无法转储，或在 <see cref="ErofsDumpOptions.AllowInconsistent"/> 未置位时存在 Error 级发现。</para></exception>
    /// <exception cref="OperationCanceledException"><paramref name="cancellationToken"/> was signalled.
    /// <para><paramref name="cancellationToken"/> 已被触发。</para></exception>
    public static async Task<ErofsDumpReport> DumpAsync(Stream image, ErofsDumpOptions? options = null,
        CancellationToken cancellationToken = default)
    {
        ArgumentNullException.ThrowIfNull(image);
        options ??= new ErofsDumpOptions();
        ValidateDumpOptions(options);
        using var source = ErofsMaintenanceSource.FromStream(image);
        cancellationToken.ThrowIfCancellationRequested();
        return await Task.Run(() =>
        {
            var analysis = ErofsMaintenanceInspector.Analyze(source, ToCheckOptions(options), collectDump: true,
                cancellationToken);
            return BuildDump(analysis, options.AllowInconsistent);
        }, cancellationToken).ConfigureAwait(false);
    }

    /// <summary>Dumps an EROFS image together with its extra device streams, without modifying or closing them.
    /// <para>连同额外设备流一起转储 EROFS 镜像，不修改也不关闭这些流。</para></summary>
    /// <param name="deviceStreams">Device streams indexed by device id; index zero is the primary image.
    /// <para>按设备 id 索引的设备流；索引零为主镜像。</para></param>
    /// <param name="options">Dump budgets and inconsistency switch; <see langword="null"/> uses defaults.
    /// <para>转储预算与不一致镜像开关；为 <see langword="null"/> 时使用默认值。</para></param>
    /// <param name="cancellationToken">Token observed by inspection. <para>检查所观察的取消令牌。</para></param>
    /// <returns>The structured dump. <para>结构化转储。</para></returns>
    /// <exception cref="FileSystemCorruptedException">The image cannot be dumped, or contains error findings while <see cref="ErofsDumpOptions.AllowInconsistent"/> is clear.
    /// <para>镜像无法转储，或在 <see cref="ErofsDumpOptions.AllowInconsistent"/> 未置位时存在 Error 级发现。</para></exception>
    /// <exception cref="OperationCanceledException"><paramref name="cancellationToken"/> was signalled.
    /// <para><paramref name="cancellationToken"/> 已被触发。</para></exception>
    public static async Task<ErofsDumpReport> DumpAsync(IReadOnlyList<Stream> deviceStreams,
        ErofsDumpOptions? options = null, CancellationToken cancellationToken = default)
    {
        ArgumentNullException.ThrowIfNull(deviceStreams);
        options ??= new ErofsDumpOptions();
        ValidateDumpOptions(options);
        using var source = ErofsMaintenanceSource.FromStreams(deviceStreams);
        cancellationToken.ThrowIfCancellationRequested();
        return await Task.Run(() =>
        {
            var analysis = ErofsMaintenanceInspector.Analyze(source, ToCheckOptions(options), collectDump: true,
                cancellationToken);
            return BuildDump(analysis, options.AllowInconsistent);
        }, cancellationToken).ConfigureAwait(false);
    }

    /// <summary>Repairs safely correctable metadata on a private copy and publishes the result atomically.
    /// <para>在私有副本上修复可安全纠正的元数据，并原子发布结果。</para></summary>
    /// <param name="inputPath">Source image; it is never modified directly. <para>源镜像；绝不会被直接修改。</para></param>
    /// <param name="outputPath">Destination image published only when the repaired copy is healthy; an existing file is replaced on success.
    /// <para>目标镜像；仅在修复后的副本健康时发布，成功时替换已存在文件。</para></param>
    /// <param name="options">Repair switches and check budgets; <see langword="null"/> uses defaults.
    /// <para>修复开关与检查预算；为 <see langword="null"/> 时使用默认值。</para></param>
    /// <param name="cancellationToken">Token observed by reading, repair and the final verification check.
    /// <para>读取、修复与最终验证检查所观察的取消令牌。</para></param>
    /// <returns>A structured repair report; unrepairable findings leave <see cref="ErofsRepairReport.OutputWritten"/> false.
    /// <para>结构化修复报告；不可修复的发现会使 <see cref="ErofsRepairReport.OutputWritten"/> 为 <see langword="false"/>。</para></returns>
    /// <exception cref="ArgumentException"><paramref name="inputPath"/> or <paramref name="outputPath"/> is empty, or a repair switch holder is invalid.
    /// <para><paramref name="inputPath"/> 或 <paramref name="outputPath"/> 为空，或预算参数非法。</para></exception>
    /// <exception cref="OperationCanceledException"><paramref name="cancellationToken"/> was signalled.
    /// <para><paramref name="cancellationToken"/> 已被触发。</para></exception>
    public static async Task<ErofsRepairReport> RepairAsync(string inputPath, string outputPath,
        ErofsRepairOptions? options = null, CancellationToken cancellationToken = default)
    {
        RequirePath(inputPath, nameof(inputPath));
        RequirePath(outputPath, nameof(outputPath));
        options ??= new ErofsRepairOptions();
        if (options.CheckOptions is null)
        {
            throw new ArgumentException("CheckOptions must not be null.", nameof(options));
        }

        ValidateCheckOptions(options.CheckOptions);
        cancellationToken.ThrowIfCancellationRequested();
        var sourcePath = Path.GetFullPath(inputPath);
        var destinationPath = Path.GetFullPath(outputPath);
        return await Task.Run(() => RunRepair(sourcePath, destinationPath, options, cancellationToken), cancellationToken)
            .ConfigureAwait(false);
    }

    /// <summary>Verifies the image and extracts its entries into a host directory.
    /// <para>验证镜像并把其条目解包到宿主目录。</para></summary>
    /// <param name="inputPath">Source image file; it is not modified. <para>源镜像文件；不修改。</para></param>
    /// <param name="outputDirectory">Host directory receiving the extracted tree; created when missing.
    /// <para>接收解包树的宿主目录；缺失时创建。</para></param>
    /// <param name="options">Extraction switches and check budgets; <see langword="null"/> uses defaults.
    /// <para>解包开关与检查预算；为 <see langword="null"/> 时使用默认值。</para></param>
    /// <param name="cancellationToken">Token observed by checking and extraction. <para>检查与解包所观察的取消令牌。</para></param>
    /// <returns>An extraction report whose check section records the pre-extraction findings.
    /// <para>解包报告，其检查部分记录解包前发现的问题。</para></returns>
    /// <exception cref="FileSystemCorruptedException">The image is inconsistent or an entry cannot be extracted or verified.
    /// <para>镜像不一致，或某条目无法解出或验证。</para></exception>
    /// <exception cref="FileSystemUnsupportedFeatureException">The image layout cannot be expanded for extraction, such as compressed directory payloads.
    /// <para>镜像布局无法展开解包，例如压缩目录负载。</para></exception>
    /// <exception cref="OperationCanceledException"><paramref name="cancellationToken"/> was signalled.
    /// <para><paramref name="cancellationToken"/> 已被触发。</para></exception>
    public static async Task<ErofsExtractionReport> ExtractAsync(string inputPath, string outputDirectory,
        ErofsExtractOptions? options = null, CancellationToken cancellationToken = default)
    {
        RequirePath(inputPath, nameof(inputPath));
        RequirePath(outputDirectory, nameof(outputDirectory));
        options ??= new ErofsExtractOptions();
        if (options.CheckOptions is null)
        {
            throw new ArgumentException("CheckOptions must not be null.", nameof(options));
        }

        ValidateCheckOptions(options.CheckOptions);
        cancellationToken.ThrowIfCancellationRequested();
        var sourcePath = Path.GetFullPath(inputPath);
        var destinationPath = Path.GetFullPath(outputDirectory);
        return await Task.Run(() => RunExtract(sourcePath, destinationPath, options, cancellationToken), cancellationToken)
            .ConfigureAwait(false);
    }

    /// <summary>Verifies the image and extracts it into a temporary directory that is removed before returning.
    /// <para>验证镜像并解包到临时目录，返回前删除该目录。</para></summary>
    /// <param name="inputPath">Source image file; it is not modified. <para>源镜像文件；不修改。</para></param>
    /// <param name="options">Extraction switches and check budgets; <see langword="null"/> uses defaults.
    /// <para>解包开关与检查预算；为 <see langword="null"/> 时使用默认值。</para></param>
    /// <param name="cancellationToken">Token observed by checking, extraction and verification.
    /// <para>检查、解包与验证所观察的取消令牌。</para></param>
    /// <returns>An extraction report whose output directory names the removed temporary directory.
    /// <para>解包报告，其输出目录指向已删除的临时目录。</para></returns>
    /// <exception cref="FileSystemCorruptedException">The image is inconsistent or an entry cannot be extracted or verified.
    /// <para>镜像不一致，或某条目无法解出或验证。</para></exception>
    /// <exception cref="FileSystemUnsupportedFeatureException">The image layout cannot be expanded for extraction, such as compressed directory payloads.
    /// <para>镜像布局无法展开解包，例如压缩目录负载。</para></exception>
    /// <exception cref="OperationCanceledException"><paramref name="cancellationToken"/> was signalled.
    /// <para><paramref name="cancellationToken"/> 已被触发。</para></exception>
    public static async Task<ErofsExtractionReport> VerifyExtractionAsync(string inputPath,
        ErofsExtractOptions? options = null, CancellationToken cancellationToken = default)
    {
        RequirePath(inputPath, nameof(inputPath));
        options ??= new ErofsExtractOptions();
        if (options.CheckOptions is null)
        {
            throw new ArgumentException("CheckOptions must not be null.", nameof(options));
        }

        ValidateCheckOptions(options.CheckOptions);
        cancellationToken.ThrowIfCancellationRequested();
        var sourcePath = Path.GetFullPath(inputPath);
        var temporary = Path.Combine(PathRoots.TempRoot, "uotan-erofs-verify-" + Guid.NewGuid().ToString("N"));
        try
        {
            return await Task.Run(() =>
            {
                Directory.CreateDirectory(temporary);
                return RunExtract(sourcePath, temporary, options, cancellationToken);
            }, cancellationToken).ConfigureAwait(false);
        }
        finally
        {
            try
            {
                if (Directory.Exists(temporary))
                {
                    Directory.Delete(temporary, recursive: true);
                }
            }
            catch (IOException)
            {
            }
            catch (UnauthorizedAccessException)
            {
            }
        }
    }

    private static void RequirePath(string path, string parameterName)
    {
        ArgumentNullException.ThrowIfNull(path, parameterName);
        if (string.IsNullOrWhiteSpace(path))
        {
            throw new ArgumentException("A non-empty path is required.", parameterName);
        }
    }

    private static void ValidateCheckOptions(ErofsCheckOptions options)
    {
        ArgumentOutOfRangeException.ThrowIfNegativeOrZero(options.MaximumEntries);
        ArgumentOutOfRangeException.ThrowIfNegativeOrZero(options.MaximumPathCharacters);
        ArgumentOutOfRangeException.ThrowIfNegativeOrZero(options.MaximumDepth);
        ArgumentOutOfRangeException.ThrowIfNegativeOrZero(options.MaximumIssues);
        ArgumentOutOfRangeException.ThrowIfNegativeOrZero(options.MaximumVerifiedBytes);
        ArgumentOutOfRangeException.ThrowIfNegativeOrZero(options.MaximumExtentRecords);
    }

    private static void ValidateDumpOptions(ErofsDumpOptions options)
    {
        ArgumentOutOfRangeException.ThrowIfNegativeOrZero(options.MaximumEntries);
        ArgumentOutOfRangeException.ThrowIfNegativeOrZero(options.MaximumPathCharacters);
        ArgumentOutOfRangeException.ThrowIfNegativeOrZero(options.MaximumDepth);
        ArgumentOutOfRangeException.ThrowIfNegativeOrZero(options.MaximumIssues);
        ArgumentOutOfRangeException.ThrowIfNegativeOrZero(options.MaximumExtentRecords);
    }

    private static ErofsCheckOptions ToCheckOptions(ErofsDumpOptions options)
        => new()
        {
            VerifyPayloads = false,
            MaximumEntries = options.MaximumEntries,
            MaximumPathCharacters = options.MaximumPathCharacters,
            MaximumDepth = options.MaximumDepth,
            MaximumIssues = options.MaximumIssues,
            MaximumExtentRecords = options.MaximumExtentRecords,
        };

    private static ErofsDumpReport BuildDump(ErofsAnalysis analysis, bool allowInconsistent)
    {
        var report = analysis.Report;
        if (analysis.Dump is null)
        {
            var first = report.Issues.FirstOrDefault(issue => issue.Severity >= ErofsCheckSeverity.Error);
            throw new FileSystemCorruptedException(
                "EROFS image cannot be dumped: " + (first is null ? "the superblock is unavailable." : $"{first.Code}: {first.Message}"));
        }

        if (report.HasErrors && !allowInconsistent)
        {
            throw new FileSystemCorruptedException(BuildInconsistentMessage("dump", report));
        }

        return analysis.Dump;
    }

    private static string BuildInconsistentMessage(string operation, ErofsCheckReport report)
    {
        var first = report.Issues.FirstOrDefault(issue => issue.Severity >= ErofsCheckSeverity.Error);
        var detail = first is null ? "no error detail is available" : $"{first.Code}: {first.Message}";
        return $"EROFS image is inconsistent for {operation}: {report.ErrorCount} error(s), {report.CriticalCount} critical issue(s); first: {detail}";
    }

    private static ErofsRepairReport RunRepair(string inputPath, string outputPath, ErofsRepairOptions options,
        CancellationToken cancellationToken)
    {
        var checkOptions = options.CheckOptions;
        ErofsCheckReport initialReport;
        IReadOnlyList<ErofsRepairEdit> initialEdits;
        using (var initialSource = ErofsMaintenanceSource.OpenPath(inputPath))
        {
            var initialAnalysis = ErofsMaintenanceInspector.Analyze(initialSource, checkOptions, collectDump: false,
                cancellationToken);
            initialReport = initialAnalysis.Report;
            initialEdits = initialAnalysis.RepairEdits;
        }
        var enabledActions = new HashSet<ErofsRepairAction>();
        if (options.RepairSuperblockChecksum)
        {
            enabledActions.Add(ErofsRepairAction.SuperblockChecksum);
        }

        if (options.RepairDirectoryFileTypes)
        {
            enabledActions.Add(ErofsRepairAction.DirectoryFileType);
        }

        if (options.RepairXattrNameFilters)
        {
            enabledActions.Add(ErofsRepairAction.XattrNameFilter);
        }

        var issueEdits = new HashSet<(ErofsRepairAction Action, long Offset)>();
        foreach (var issue in initialReport.Issues)
        {
            if (issue.RepairAction != ErofsRepairAction.None && issue.Offset is { } offset)
            {
                issueEdits.Add((issue.RepairAction, offset));
            }
        }

        var selectedEdits = new List<ErofsRepairEdit>();
        var seenEdits = new HashSet<(ErofsRepairAction Action, long Offset)>();
        foreach (var edit in initialEdits)
        {
            if (!enabledActions.Contains(edit.Action))
            {
                continue;
            }

            if (edit.Action != ErofsRepairAction.SuperblockChecksum && !issueEdits.Contains((edit.Action, edit.Offset)))
            {
                continue;
            }

            if (seenEdits.Add((edit.Action, edit.Offset)))
            {
                selectedEdits.Add(edit);
            }
        }

        var hasUnrepairableError = false;
        foreach (var issue in initialReport.Issues)
        {
            if (issue.Severity < ErofsCheckSeverity.Error)
            {
                continue;
            }

            var enabled = enabledActions.Contains(issue.RepairAction);
            var hasEdit = issue.Offset is { } issueOffset && issueEdits.Contains((issue.RepairAction, issueOffset));
            if (!enabled || !hasEdit)
            {
                hasUnrepairableError = true;
                break;
            }
        }

        if (hasUnrepairableError)
        {
            return new ErofsRepairReport
            {
                InputPath = inputPath,
                OutputPath = outputPath,
                Status = ErofsRepairStatus.Unrepairable,
                OutputWritten = false,
                InitialCheck = initialReport,
                FinalCheck = initialReport,
                Repairs = [],
            };
        }

        if (selectedEdits.Count == 0)
        {
            var status = initialReport.HasErrors
                ? ErofsRepairStatus.Unrepairable
                : initialReport.WarningCount > 0 ? ErofsRepairStatus.NoChanges : ErofsRepairStatus.Healthy;
            return new ErofsRepairReport
            {
                InputPath = inputPath,
                OutputPath = outputPath,
                Status = status,
                OutputWritten = false,
                InitialCheck = initialReport,
                FinalCheck = initialReport,
                Repairs = [],
            };
        }

        var geometry = initialReport.Geometry;
        var destinationDirectory = Path.GetDirectoryName(outputPath);
        if (string.IsNullOrEmpty(destinationDirectory))
        {
            throw new ArgumentException("The output path must name a file in a directory.", nameof(outputPath));
        }

        Directory.CreateDirectory(destinationDirectory);
        var temporary = Path.Combine(destinationDirectory,
            $".{Path.GetFileName(outputPath)}.{Guid.NewGuid():N}.tmp");
        try
        {
            CopyFile(inputPath, temporary, cancellationToken);
            var records = new List<ErofsRepairRecord>();
            using (var file = new FileStream(temporary, FileMode.Open, FileAccess.ReadWrite, FileShare.None, 1 << 16,
                FileOptions.RandomAccess))
            {
                foreach (var edit in selectedEdits)
                {
                    cancellationToken.ThrowIfCancellationRequested();
                    if (edit.Action == ErofsRepairAction.SuperblockChecksum)
                    {
                        continue;
                    }

                    if (edit.Offset < 0 || edit.Offset > file.Length - edit.Value.Length)
                    {
                        throw new FileSystemCorruptedException(
                            $"Repair edit {edit.Action} at offset {edit.Offset} lies outside the private copy.");
                    }

                    file.Seek(edit.Offset, SeekOrigin.Begin);
                    file.Write(edit.Value);
                    records.Add(new ErofsRepairRecord
                    {
                        Action = edit.Action,
                        Offset = edit.Offset,
                        Path = edit.Path,
                        Inode = edit.Inode,
                        Description = edit.Description,
                    });
                }

                if (geometry is { HasSuperblockChecksum: true })
                {
                    RecomputeSuperblockChecksum(file, geometry, records, cancellationToken);
                }

                file.Flush(flushToDisk: true);
            }

            ErofsCheckReport finalReport;
            using (var finalSource = ErofsMaintenanceSource.OpenPath(temporary))
            {
                var finalAnalysis = ErofsMaintenanceInspector.Analyze(finalSource, checkOptions, collectDump: false,
                    cancellationToken);
                finalReport = finalAnalysis.Report;
            }

            if (finalReport.HasErrors)
            {
                return new ErofsRepairReport
                {
                    InputPath = inputPath,
                    OutputPath = outputPath,
                    Status = ErofsRepairStatus.Unrepairable,
                    OutputWritten = false,
                    InitialCheck = initialReport,
                    FinalCheck = finalReport,
                    Repairs = records,
                };
            }

            cancellationToken.ThrowIfCancellationRequested();
            AtomicPublish.Publish(temporary, outputPath);
            return new ErofsRepairReport
            {
                InputPath = inputPath,
                OutputPath = outputPath,
                Status = finalReport.WarningCount > 0
                    ? ErofsRepairStatus.RepairedWithWarnings : ErofsRepairStatus.Repaired,
                OutputWritten = true,
                InitialCheck = initialReport,
                FinalCheck = finalReport,
                Repairs = records,
            };
        }
        finally
        {
            if (File.Exists(temporary))
            {
                File.Delete(temporary);
            }
        }
    }

    private static void RecomputeSuperblockChecksum(FileStream file, ErofsImageGeometry geometry,
        List<ErofsRepairRecord> records, CancellationToken cancellationToken)
    {
        cancellationToken.ThrowIfCancellationRequested();
        var blockSize = geometry.BlockSize;
        var windowLength = (int)Math.Min(blockSize > ErofsSuperblock.SuperblockOffset
            ? blockSize - ErofsSuperblock.SuperblockOffset : blockSize,
            file.Length - ErofsSuperblock.SuperblockOffset);
        if (windowLength < 8)
        {
            throw new FileSystemCorruptedException("The superblock checksum window is shorter than eight bytes.");
        }

        var window = new byte[windowLength];
        file.Seek(ErofsSuperblock.SuperblockOffset, SeekOrigin.Begin);
        file.ReadExactly(window);
        var computed = Crc32c.Compute(window.AsSpan(8), ErofsMaintenanceBinary.SuperblockChecksumSeed);
        var storedSpan = window.AsSpan(4, 4);
        var stored = BinaryPrimitives.ReadUInt32LittleEndian(storedSpan);
        if (stored == computed)
        {
            return;
        }

        Span<byte> value = stackalloc byte[4];
        BinaryPrimitives.WriteUInt32LittleEndian(value, computed);
        file.Seek(ErofsSuperblock.SuperblockOffset + 4, SeekOrigin.Begin);
        file.Write(value);
        records.Add(new ErofsRepairRecord
        {
            Action = ErofsRepairAction.SuperblockChecksum,
            Offset = ErofsSuperblock.SuperblockOffset + 4,
            Description = $"Recomputed superblock checksum 0x{computed:X8}.",
        });
    }

    private static void CopyFile(string sourcePath, string destinationPath, CancellationToken cancellationToken)
    {
        cancellationToken.ThrowIfCancellationRequested();
        using var source = new FileStream(sourcePath, FileMode.Open, FileAccess.Read, FileShare.Read, 1 << 16,
            FileOptions.SequentialScan);
        using var destination = new FileStream(destinationPath, FileMode.CreateNew, FileAccess.Write, FileShare.None,
            1 << 16, FileOptions.SequentialScan);
        var buffer = new byte[1 << 20];
        while (true)
        {
            cancellationToken.ThrowIfCancellationRequested();
            var read = source.Read(buffer, 0, buffer.Length);
            if (read <= 0)
            {
                break;
            }

            destination.Write(buffer, 0, read);
        }

        destination.Flush(flushToDisk: true);
    }

    private static ErofsExtractionReport RunExtract(string inputPath, string outputDirectory, ErofsExtractOptions options,
        CancellationToken cancellationToken)
    {
        var checkOptions = options.CheckOptions;
        using var source = ErofsMaintenanceSource.OpenPath(inputPath);
        var analysis = ErofsMaintenanceInspector.Analyze(source, checkOptions, collectDump: false, cancellationToken);
        var report = analysis.Report;
        if (report.HasErrors)
        {
            throw new FileSystemCorruptedException(BuildInconsistentMessage("extraction", report));
        }

        var entries = analysis.TreeEntries;
        var imagePaths = new List<string>(entries.Count);
        foreach (var entry in entries)
        {
            if (entry.Path != ".")
            {
                imagePaths.Add(entry.Path);
            }
        }

        PortableExtractionPaths? hostPaths = null;
        HashSet<string>? preexistingFiles = null;
        if (options.VerifyExtractedFiles && imagePaths.Count > 0)
        {
            hostPaths = new PortableExtractionPaths(outputDirectory, imagePaths);
            preexistingFiles = new HashSet<string>(
                OperatingSystem.IsWindows() ? StringComparer.OrdinalIgnoreCase : StringComparer.Ordinal);
            foreach (var entry in entries)
            {
                if (entry.Kind == ErofsEntryKind.RegularFile && File.Exists(hostPaths.Resolve(entry.Path)))
                {
                    preexistingFiles.Add(entry.Path);
                }
            }
        }

        Directory.CreateDirectory(outputDirectory);
        using var stream = new FileStream(inputPath, FileMode.Open, FileAccess.Read, FileShare.Read, 1 << 16,
            FileOptions.SequentialScan);
        using var parser = new ErofsParser(stream, checkOptions.MaximumEntries, checkOptions.MaximumPathCharacters,
            cancellationToken);
        var fallbacksBefore = parser.SymlinkFallbacks;
        try
        {
            parser.ExtractToDirectory(outputDirectory, null, cancellationToken, options.Overwrite);
        }
        catch (FileSystemUnsupportedFeatureException ex)
        {
            throw new FileSystemUnsupportedFeatureException(
                $"EROFS extraction cannot expand this image layout: {ex.Message}", ex);
        }

        var fallbackCount = parser.SymlinkFallbacks - fallbacksBefore;
        var fileCount = 0;
        var directoryCount = 0;
        var symlinkCount = 0;
        var specialCount = 0;
        long extractedBytes = 0;
        var verifiedFiles = 0;
        long verifiedBytes = 0;
        foreach (var entry in entries)
        {
            switch (entry.Kind)
            {
                case ErofsEntryKind.RegularFile:
                    fileCount++;
                    extractedBytes = SaturatingAdd(extractedBytes, entry.Size);
                    if (hostPaths is not null && !preexistingFiles!.Contains(entry.Path))
                    {
                        var hostPath = hostPaths.Resolve(entry.Path);
                        var info = new FileInfo(hostPath);
                        if (!info.Exists)
                        {
                            throw new FileSystemCorruptedException(
                                $"Extracted file for '{entry.Path}' is missing at the host path.");
                        }

                        if (entry.Size > (ulong)long.MaxValue || info.Length != (long)entry.Size)
                        {
                            throw new FileSystemCorruptedException(
                                $"Extracted file for '{entry.Path}' has length {info.Length}; expected {entry.Size}.");
                        }

                        verifiedFiles++;
                        verifiedBytes = SaturatingAdd(verifiedBytes, entry.Size);
                    }

                    break;
                case ErofsEntryKind.Directory:
                    if (entry.Path != ".")
                    {
                        directoryCount++;
                    }

                    break;
                case ErofsEntryKind.Symlink:
                    symlinkCount++;
                    break;
                case ErofsEntryKind.CharacterDevice:
                case ErofsEntryKind.BlockDevice:
                case ErofsEntryKind.Fifo:
                case ErofsEntryKind.Socket:
                    specialCount++;
                    break;
            }
        }

        return new ErofsExtractionReport
        {
            InputPath = inputPath,
            OutputDirectory = outputDirectory,
            Check = report,
            EntryCount = entries.Count,
            FileCount = fileCount,
            DirectoryCount = directoryCount,
            SymlinkCount = symlinkCount,
            SpecialFileCount = specialCount,
            ExtractedBytes = extractedBytes,
            VerifiedRegularFileCount = verifiedFiles,
            VerifiedBytes = verifiedBytes,
            SymlinkFallbackCount = fallbackCount,
            IsVerified = options.VerifyExtractedFiles,
        };
    }

    private static long SaturatingAdd(long left, ulong right)
        => right > (ulong)Math.Max(0, long.MaxValue - left) ? long.MaxValue : left + (long)right;
}