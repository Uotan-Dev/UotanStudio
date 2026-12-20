using System.Buffers;
using System.IO.Compression;
using UotanStudio.Compress.Formats.Zip;
using UotanStudio.Core.IO;
using UotanStudio.Core.Repacking;

namespace UotanStudio.Firmware.Formats.Apk;

internal static class AndroidPackageRepacker
{
    private const int MaximumEntries = 0xFFFF;

    internal static void Repack(string inputDirectory, string outputPath, AndroidPackageKind kind, CancellationToken cancellationToken)
    {
        if (string.IsNullOrWhiteSpace(inputDirectory) || !Directory.Exists(inputDirectory))
        {
            throw new DirectoryNotFoundException($"Input directory not found: {inputDirectory}.");
        }
        if (string.IsNullOrWhiteSpace(outputPath))
        {
            throw new ArgumentException("Output path must be provided.", nameof(outputPath));
        }

        cancellationToken.ThrowIfCancellationRequested();
        var root = Path.GetFullPath(inputDirectory);
        var outputFullPath = Path.GetFullPath(outputPath);
        var comparison = OperatingSystem.IsWindows() ? StringComparison.OrdinalIgnoreCase : StringComparison.Ordinal;
        var files = new List<SourceFile>();
        var totalBytes = 0L;
        Collect(root, root, outputFullPath, comparison, files, ref totalBytes, cancellationToken);
        files.Sort(static (a, b) => string.CompareOrdinal(a.EntryName, b.EntryName));
        if (files.Count > MaximumEntries)
        {
            throw new InvalidDataException($"Too many entries for a non-ZIP64 {(kind == AndroidPackageKind.Xapk ? "XAPK" : "APKS")} container ({files.Count}).");
        }
        if (totalBytes > uint.MaxValue)
        {
            throw new InvalidDataException($"The {(kind == AndroidPackageKind.Xapk ? "XAPK" : "APKS")} input exceeds the 32-bit ZIP size limit.");
        }
        ValidateRequiredEntries(files, kind);

        var directory = Path.GetDirectoryName(outputFullPath);
        if (!string.IsNullOrEmpty(directory))
        {
            Directory.CreateDirectory(directory);
        }
        var tempPath = TempFileHelper.CreateAdjacentPath(outputFullPath);
        try
        {
            using (var archive = ZipContainer.Create(tempPath))
            {
                var buffer = ArrayPool<byte>.Shared.Rent(AndroidPackageLimits.CopyBufferBytes);
                try
                {
                    foreach (var file in files)
                    {
                        cancellationToken.ThrowIfCancellationRequested();
                        var entry = archive.CreateEntry(file.EntryName, CompressionLevel.Optimal);
                        var modified = File.GetLastWriteTime(file.FullPath);
                        if (modified.Year is >= 1980 and <= 2107)
                        {
                            entry.LastWriteTime = modified;
                        }
                        using var input = new FileStream(file.FullPath, FileMode.Open, FileAccess.Read, FileShare.Read, buffer.Length, FileOptions.SequentialScan);
                        using var output = entry.Open();
                        int read;
                        while ((read = input.Read(buffer, 0, buffer.Length)) > 0)
                        {
                            cancellationToken.ThrowIfCancellationRequested();
                            output.Write(buffer, 0, read);
                        }
                    }
                }
                finally
                {
                    ArrayPool<byte>.Shared.Return(buffer);
                }
            }
            cancellationToken.ThrowIfCancellationRequested();
            AtomicPublish.Publish(tempPath, outputFullPath);
        }
        catch
        {
            TempFileHelper.SafeDelete(tempPath);
            throw;
        }
    }

    private static void Collect(string directory, string root, string outputFullPath, StringComparison comparison,
        List<SourceFile> files, ref long totalBytes, CancellationToken cancellationToken)
    {
        foreach (var path in Directory.EnumerateFileSystemEntries(directory))
        {
            cancellationToken.ThrowIfCancellationRequested();
            var fullPath = Path.GetFullPath(path);
            if (string.Equals(fullPath, outputFullPath, comparison))
            {
                continue;
            }
            var attributes = File.GetAttributes(fullPath);
            if ((attributes & FileAttributes.ReparsePoint) != 0)
            {
                throw new IOException($"Cannot archive a linked entry: {fullPath}");
            }
            if ((attributes & FileAttributes.Directory) != 0)
            {
                Collect(fullPath, root, outputFullPath, comparison, files, ref totalBytes, cancellationToken);
                continue;
            }
            var relative = Path.GetRelativePath(root, fullPath).Replace('\\', '/');
            if (RepackMetadata.IsMetadataFile(fullPath))
            {
                continue;
            }
            if (relative.IndexOf('/') < 0 && IsGeneratedMetadataText(relative))
            {
                continue;
            }
            var entryName = ZipContainer.NormalizeEntryPath(relative);
            var length = new FileInfo(fullPath).Length;
            if (length > uint.MaxValue)
            {
                throw new InvalidDataException($"Entry '{entryName}' exceeds the 32-bit ZIP entry size limit.");
            }
            if (length > uint.MaxValue - totalBytes)
            {
                throw new InvalidDataException("The input directory exceeds the 32-bit ZIP size limit.");
            }
            totalBytes += length;
            files.Add(new SourceFile(entryName, fullPath, length));
        }
    }

    private static void ValidateRequiredEntries(IReadOnlyList<SourceFile> files, AndroidPackageKind kind)
    {
        var hasApk = false;
        var hasRootManifest = false;
        var hasRootToc = false;
        var hasRootSaiMeta = false;
        var hasRootBundleConfig = false;
        var hasBaseProtoManifest = false;
        foreach (var file in files)
        {
            if (file.EntryName.EndsWith(".apk", StringComparison.OrdinalIgnoreCase))
            {
                hasApk = true;
            }
            if (file.EntryName.Equals("base/manifest/AndroidManifest.xml", StringComparison.OrdinalIgnoreCase))
            {
                hasBaseProtoManifest = true;
            }
            if (!AndroidPackageEntries.IsRootLevel(file.EntryName))
            {
                continue;
            }
            if (file.EntryName.Equals("manifest.json", StringComparison.OrdinalIgnoreCase)
                || file.EntryName.Equals("info.json", StringComparison.OrdinalIgnoreCase))
            {
                hasRootManifest = true;
            }
            if (file.EntryName.Equals("toc.pb", StringComparison.OrdinalIgnoreCase))
            {
                hasRootToc = true;
            }
            if (file.EntryName.Equals("meta.sai_v1.json", StringComparison.OrdinalIgnoreCase)
                || file.EntryName.Equals("meta.sai_v2.json", StringComparison.OrdinalIgnoreCase))
            {
                hasRootSaiMeta = true;
            }
            if (file.EntryName.Equals("BundleConfig.pb", StringComparison.OrdinalIgnoreCase))
            {
                hasRootBundleConfig = true;
            }
        }
        if (kind == AndroidPackageKind.Xapk && (!hasRootManifest || !hasApk))
        {
            throw new InvalidDataException("XAPK input must contain a root manifest.json or info.json and at least one .apk file.");
        }
        if (kind == AndroidPackageKind.Apks && (!(hasRootToc || hasRootSaiMeta) || !hasApk))
        {
            throw new InvalidDataException("APKS input must contain a root toc.pb, meta.sai_v1.json or meta.sai_v2.json and at least one .apk file.");
        }
        if (kind == AndroidPackageKind.Aab && (!hasRootBundleConfig || !hasBaseProtoManifest))
        {
            throw new InvalidDataException("AAB input must contain a root BundleConfig.pb and base/manifest/AndroidManifest.xml.");
        }
    }

    private static bool IsGeneratedMetadataText(string fileName)
        => fileName.Equals("xapk-metadata.txt", StringComparison.OrdinalIgnoreCase)
            || fileName.Equals("apks-metadata.txt", StringComparison.OrdinalIgnoreCase)
            || fileName.Equals("apk-metadata.txt", StringComparison.OrdinalIgnoreCase)
            || fileName.Equals("aab-metadata.txt", StringComparison.OrdinalIgnoreCase);

    private readonly record struct SourceFile(string EntryName, string FullPath, long Length);
}