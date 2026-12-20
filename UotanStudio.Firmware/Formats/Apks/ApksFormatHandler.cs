using UotanStudio.Compress.Formats.Zip;
using UotanStudio.Core;
using UotanStudio.Core.Repacking;
using UotanStudio.Core.Streams;
using UotanStudio.Firmware.Formats.Apk;

namespace UotanStudio.Firmware.Formats.Apks;

/// <summary>
/// Handles APKS containers: bundletool archives marked by a root <c>toc.pb</c> and Split APKs Installer (SAI)
/// archives marked by root <c>meta.sai_v1.json</c> or <c>meta.sai_v2.json</c>.
/// <para>处理 APKS 容器：以根级 <c>toc.pb</c> 标识的 bundletool 归档，以及以根级 <c>meta.sai_v1.json</c>
/// 或 <c>meta.sai_v2.json</c> 标识的 Split APKs Installer（SAI）归档。</para>
/// </summary>
internal sealed class ApksFormatHandler : PackableFormatHandlerBase
{
    public override string FormatName => "Android App Bundle Set (APKS)";

    public override IReadOnlyList<string> FileExtensions { get; } = ["apks"];

    public override bool CanHandle(string filePath)
        => AndroidPackageParser.DetectKind(filePath) == AndroidPackageKind.Apks;

    public override Task<FirmwareOpResult> ReadMetadataAsync(string filePath, CancellationToken cancellationToken = default)
    {
        try
        {
            cancellationToken.ThrowIfCancellationRequested();
            var info = AndroidPackageParser.Analyze(filePath);
            return Task.FromResult(FirmwareOpResult.Ok(info.Describe()));
        }
        catch (OperationCanceledException)
        {
            throw;
        }
        catch (Exception ex)
        {
            return Task.FromResult(FirmwareOpResult.Fail($"APKS analysis failed: {ex.Message}"));
        }
    }

    public override Task<FirmwareOpResult> UnpackAsync(string filePath, string outputDirectory, UnpackOptions? options = null, CancellationToken cancellationToken = default)
        => RepackMetadata.UnpackAsync(this, filePath, outputDirectory, options,
            cancellationToken, () => UnpackCoreAsync(filePath, outputDirectory, options, cancellationToken));

    private async Task<FirmwareOpResult> UnpackCoreAsync(string filePath, string outputDirectory, UnpackOptions? options, CancellationToken cancellationToken)
    {
        try
        {
            cancellationToken.ThrowIfCancellationRequested();
            if (string.IsNullOrWhiteSpace(outputDirectory))
            {
                return FirmwareOpResult.Fail("Output directory is empty");
            }

            var info = AndroidPackageParser.AnalyzeForUnpack(filePath, cancellationToken);
            Directory.CreateDirectory(outputDirectory);
            var metadataDirectory = RepackMetadata.DefaultMetadataRoot is { Length: > 0 } root
                ? Path.Combine(root, RepackMetadata.DetectPartitionName(Path.GetFileName(filePath)))
                : outputDirectory;
            Directory.CreateDirectory(metadataDirectory);
            var metadataPath = Path.Combine(metadataDirectory, "apks-metadata.txt");
            var overwrite = options?.Overwrite ?? true;
            if (File.Exists(metadataPath) && !overwrite)
            {
                return FirmwareOpResult.Fail($"Output exists and overwrite is disabled: {metadataPath}");
            }

            var maximumOutputBytes = options?.MaximumOutputBytes ?? new UnpackOptions().MaximumOutputBytes;
            long totalBytes = 0;
            var extractedFiles = new List<string>();
            using (var stream = new FileStream(filePath, FileMode.Open, FileAccess.Read, FileShare.Read, 81920))
            using (var archive = ZipContainer.OpenRead(stream))
            {
                foreach (var entry in archive.Entries)
                {
                    cancellationToken.ThrowIfCancellationRequested();
                    if (string.IsNullOrEmpty(entry.Name) && entry.FullName.EndsWith('/'))
                    {
                        FileExtraction.ResolvePath(outputDirectory, entry.FullName);
                        continue;
                    }

                    var target = FileExtraction.ResolvePath(outputDirectory, entry.FullName);
                    var length = entry.Length;
                    if (length < 0 || length > maximumOutputBytes - totalBytes)
                    {
                        throw new InvalidDataException(
                            $"APKS entry '{entry.FullName}' exceeds the remaining output budget ({maximumOutputBytes - totalBytes} bytes left, declared {length}).");
                    }

                    await FileExtraction.WriteAtomicAsync(target, async output =>
                    {
                        await using var counting = new CountingWriteStream(output, length, leaveOpen: true, cancellationToken);
                        await using var entryStream = entry.Open();
                        await entryStream.CopyToAsync(counting, cancellationToken).ConfigureAwait(false);
                        if (counting.BytesWritten != length)
                        {
                            throw new InvalidDataException(
                                $"APKS entry '{entry.FullName}' produced {counting.BytesWritten} bytes; expected {length}.");
                        }
                    }, overwrite, cancellationToken).ConfigureAwait(false);

                    totalBytes += length;
                    extractedFiles.Add(target);
                }
            }

            File.WriteAllText(metadataPath, FormatInfo(info));
            extractedFiles.Insert(0, metadataPath);
            return FirmwareOpResult.Ok(
                $"APKS unpacked to {outputDirectory} ({extractedFiles.Count} files)",
                [.. extractedFiles]);
        }
        catch (OperationCanceledException)
        {
            throw;
        }
        catch (Exception ex)
        {
            return FirmwareOpResult.Fail($"APKS unpack failed: {ex.Message}");
        }
    }

    public override Task<FirmwareOpResult> PackAsync(string inputPath, string outputPath, CancellationToken cancellationToken = default)
    {
        try
        {
            cancellationToken.ThrowIfCancellationRequested();
            if (string.IsNullOrWhiteSpace(outputPath))
            {
                return Task.FromResult(FirmwareOpResult.Fail("Output path is empty"));
            }
            var directory = Path.GetDirectoryName(outputPath);
            if (!string.IsNullOrEmpty(directory))
            {
                Directory.CreateDirectory(directory);
            }

            if (Directory.Exists(inputPath))
            {
                AndroidPackageRepacker.Repack(inputPath, outputPath, AndroidPackageKind.Apks, cancellationToken);
                return Task.FromResult(FirmwareOpResult.Ok($"APKS repacked to {outputPath}", [outputPath]));
            }

            File.Copy(inputPath, outputPath, overwrite: true);
            return Task.FromResult(FirmwareOpResult.Ok($"Copied APKS to {outputPath}", [outputPath]));
        }
        catch (OperationCanceledException)
        {
            throw;
        }
        catch (Exception ex)
        {
            return Task.FromResult(FirmwareOpResult.Fail($"APKS pack failed: {ex.Message}"));
        }
    }

    private static string FormatInfo(ApkInfo info)
    {
        var sb = new System.Text.StringBuilder();
        sb.AppendLine(info.Describe());
        sb.Append("Package: ").AppendLine(info.PackageName);
        sb.Append("Version: ").Append(info.VersionName).Append(" (").Append(info.VersionCode).AppendLine(")");
        sb.Append("Min SDK: ").Append(info.MinSdkVersion).Append("  Target SDK: ").Append(info.TargetSdkVersion).AppendLine();
        sb.Append("ABIs: ").AppendLine(string.Join(", ", info.Abis));
        sb.AppendLine("Permissions:");
        foreach (var permission in info.Permissions)
        {
            sb.Append("  ").AppendLine(permission);
        }
        sb.AppendLine("Split APKs:");
        foreach (var split in info.SplitApkPaths)
        {
            sb.Append("  ").AppendLine(split);
        }
        return sb.ToString().TrimEnd();
    }
}