using UotanStudio.Compress.Formats.Zip;
using UotanStudio.Core;
using UotanStudio.Core.Repacking;
using UotanStudio.Core.Streams;
using UotanStudio.Firmware.Formats.Apk;

namespace UotanStudio.Firmware.Formats.Xapk;

internal sealed class XapkFormatHandler : PackableFormatHandlerBase
{
    public override string FormatName => "Android Package Set (XAPK)";

    public override IReadOnlyList<string> FileExtensions { get; } = ["xapk", "apkm"];

    public override bool CanHandle(string filePath)
        => AndroidPackageParser.DetectKind(filePath) == AndroidPackageKind.Xapk;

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
            return Task.FromResult(FirmwareOpResult.Fail($"XAPK analysis failed: {ex.Message}"));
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
            var metadataPath = Path.Combine(metadataDirectory, "xapk-metadata.txt");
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
                            $"XAPK entry '{entry.FullName}' exceeds the remaining output budget ({maximumOutputBytes - totalBytes} bytes left, declared {length}).");
                    }

                    await FileExtraction.WriteAtomicAsync(target, async output =>
                    {
                        await using var counting = new CountingWriteStream(output, length, leaveOpen: true, cancellationToken);
                        await using var entryStream = entry.Open();
                        await entryStream.CopyToAsync(counting, cancellationToken).ConfigureAwait(false);
                        if (counting.BytesWritten != length)
                        {
                            throw new InvalidDataException(
                                $"XAPK entry '{entry.FullName}' produced {counting.BytesWritten} bytes; expected {length}.");
                        }
                    }, overwrite, cancellationToken).ConfigureAwait(false);

                    totalBytes += length;
                    extractedFiles.Add(target);
                }
            }

            File.WriteAllText(metadataPath, FormatInfo(info));
            extractedFiles.Insert(0, metadataPath);
            return FirmwareOpResult.Ok(
                $"XAPK unpacked to {outputDirectory} ({extractedFiles.Count} files)",
                [.. extractedFiles]);
        }
        catch (OperationCanceledException)
        {
            throw;
        }
        catch (Exception ex)
        {
            return FirmwareOpResult.Fail($"XAPK unpack failed: {ex.Message}");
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
                AndroidPackageRepacker.Repack(inputPath, outputPath, AndroidPackageKind.Xapk, cancellationToken);
                return Task.FromResult(FirmwareOpResult.Ok($"XAPK repacked to {outputPath}", [outputPath]));
            }

            File.Copy(inputPath, outputPath, overwrite: true);
            return Task.FromResult(FirmwareOpResult.Ok($"Copied XAPK to {outputPath}", [outputPath]));
        }
        catch (OperationCanceledException)
        {
            throw;
        }
        catch (Exception ex)
        {
            return Task.FromResult(FirmwareOpResult.Fail($"XAPK pack failed: {ex.Message}"));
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