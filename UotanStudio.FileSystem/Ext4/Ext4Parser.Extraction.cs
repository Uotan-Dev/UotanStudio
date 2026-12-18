using System.Text;
using UotanStudio.FileSystem.Extraction;
using UotanStudio.FileSystem.Rebuilding;

namespace UotanStudio.FileSystem.Ext4;

public sealed partial class Ext4Parser
{
    private void ExtractToDirectoryCore(string outputDirectory,
        IProgress<(long Processed, long Total)>? byteProgress, CancellationToken cancellationToken,
        bool overwrite, IProgress<(int processed, int total)>? progress)
    {
        _readCancellation.ThrowIfCancellationRequested();
        cancellationToken.ThrowIfCancellationRequested();
        var comparer = OperatingSystem.IsWindows() ? StringComparer.OrdinalIgnoreCase : StringComparer.Ordinal;
        var outputExisted = Directory.Exists(outputDirectory);
        Directory.CreateDirectory(outputDirectory);
        var entries = ListFiles();
        var root = CreateRootEntry();
        var totalCount = entries.Count;
        var hostPaths = new PortableExtractionPaths(outputDirectory, entries.Select(static entry => entry.Path));
        var targets = new string[entries.Count];
        for (var index = 0; index < entries.Count; index++)
        {
            cancellationToken.ThrowIfCancellationRequested();
            targets[index] = hostPaths.Resolve(entries[index].Path);
        }

        var preservedDirectories = new HashSet<string>(comparer);
        if (!overwrite && outputExisted)
        {
            preservedDirectories.Add(Path.GetFullPath(outputDirectory));
        }

        var totalBytes = 0L;
        var seenHardlinkInodes = new HashSet<uint>();
        for (var index = 0; index < entries.Count; index++)
        {
            var entry = entries[index];
            if (entry.Kind == Ext4EntryKind.Directory)
            {
                if (!overwrite && Directory.Exists(targets[index]))
                {
                    preservedDirectories.Add(targets[index]);
                }

                continue;
            }

            if (!overwrite && Ext4HostRestore.EntryExists(targets[index]))
            {
                continue;
            }

            if (entry.Kind == Ext4EntryKind.Symlink)
            {
                totalBytes = checked(totalBytes + Encoding.UTF8.GetByteCount(entry.SymlinkTarget ?? string.Empty));
                continue;
            }

            if (Ext4HostRestore.IsSpecialNode(entry.Mode))
            {
                continue;
            }

            if ((entry.Mode & Ext4HostRestore.TypeMask) == 0x8000)
            {
                if (seenHardlinkInodes.Add(entry.Inode))
                {
                    totalBytes = checked(totalBytes + entry.Size);
                }
            }
            else
            {
                totalBytes = checked(totalBytes + entry.Size);
            }
        }

        var bytes = new Core.ExtractionByteCounter(totalBytes, byteProgress, cancellationToken);
        var entrySink = progress is null ? null : new Core.EntryCountProgress(progress);
        var entryProgress = entrySink is null ? null : new Core.ProgressThrottle(totalCount, entrySink, cancellationToken);
        var written = new bool[entries.Count];
        var hostSymlink = new bool[entries.Count];
        var hardlinkTargets = new Dictionary<uint, string>();
        var processedCount = 0;
        var outputBytes = 0L;

        for (var index = 0; index < entries.Count; index++)
        {
            cancellationToken.ThrowIfCancellationRequested();
            _readCancellation.ThrowIfCancellationRequested();
            var entry = entries[index];
            var targetPath = targets[index];
            if (entry.Kind == Ext4EntryKind.Directory)
            {
                Directory.CreateDirectory(targetPath);
                processedCount++;
                entryProgress?.Report((processedCount, totalCount));
                continue;
            }

            var parentDirectory = Path.GetDirectoryName(targetPath);
            if (!string.IsNullOrEmpty(parentDirectory))
            {
                Directory.CreateDirectory(parentDirectory);
            }

            if (!overwrite && Ext4HostRestore.EntryExists(targetPath))
            {
                processedCount++;
                entryProgress?.Report((processedCount, totalCount));
                continue;
            }

            if (entry.Kind == Ext4EntryKind.Symlink)
            {
                var targetText = entry.SymlinkTarget ?? string.Empty;
                var targetLength = Encoding.UTF8.GetByteCount(targetText);
                if (targetLength > _maximumOutputBytes - outputBytes)
                {
                    throw new FileSystemCorruptedException(
                        $"Extraction of '{entry.Path}' would exceed the {_maximumOutputBytes}-byte output budget.");
                }

                if (Ext4HostRestore.TryCreateSymbolicLink(targetPath, targetText, overwrite))
                {
                    written[index] = true;
                    hostSymlink[index] = true;
                    outputBytes += targetLength;
                    bytes.Add(targetLength);
                }
                else
                {
                    if (overwrite)
                    {
                        Ext4HostRestore.RemoveExistingSymbolicLink(targetPath);
                    }

                    Core.FileExtraction.WriteAtomic(targetPath,
                        output =>
                        {
                            using var counted = bytes.Wrap(output);
                            counted.Write(Encoding.UTF8.GetBytes(targetText));
                        }, overwrite);
                    written[index] = true;
                    outputBytes += targetLength;
                    Interlocked.Increment(ref _symlinkFallbacks);
                    FileSystemPreservation.RecordSymlinkFallback();
                }

                processedCount++;
                entryProgress?.Report((processedCount, totalCount));
                continue;
            }

            if (Ext4HostRestore.IsSpecialNode(entry.Mode))
            {
                if (!Ext4HostRestore.TryCreateSpecialFile(targetPath, entry.Mode, entry.DeviceId, overwrite))
                {
                    if (overwrite)
                    {
                        Ext4HostRestore.RemoveExistingSymbolicLink(targetPath);
                    }

                    Core.FileExtraction.WriteAtomic(targetPath, _ => { }, overwrite);
                    Interlocked.Increment(ref _specialFileFallbacks);
                    FileSystemPreservation.RecordSpecialFileFallback();
                }

                written[index] = true;
                processedCount++;
                entryProgress?.Report((processedCount, totalCount));
                continue;
            }

            if ((entry.Mode & Ext4HostRestore.TypeMask) == 0x8000
                && hardlinkTargets.TryGetValue(entry.Inode, out var existingTarget))
            {
                if (overwrite)
                {
                    Ext4HostRestore.TryRemoveExisting(targetPath);
                }

                var linked = Ext4HostRestore.TryCreateHardLink(targetPath, existingTarget);
                if (!linked)
                {
                    if (entry.Size > _maximumOutputBytes - outputBytes)
                    {
                        throw new FileSystemCorruptedException(
                            $"Extraction of '{entry.Path}' would exceed the {_maximumOutputBytes}-byte output budget.");
                    }

                    if (overwrite)
                    {
                        Ext4HostRestore.RemoveExistingSymbolicLink(targetPath);
                    }

                    Core.FileExtraction.WriteAtomic(targetPath,
                        output =>
                        {
                            using var counted = bytes.Wrap(output);
                            ReadFile(entry.Path, counted);
                        }, overwrite);
                    outputBytes += entry.Size;
                    Interlocked.Increment(ref _hardlinkFallbacks);
                    FileSystemPreservation.RecordHardlinkFallback();
                }

                written[index] = true;
                processedCount++;
                entryProgress?.Report((processedCount, totalCount));
                continue;
            }

            if ((entry.Mode & Ext4HostRestore.TypeMask) == 0x8000)
            {
                hardlinkTargets[entry.Inode] = targetPath;
            }

            if (entry.Size > _maximumOutputBytes - outputBytes)
            {
                throw new FileSystemCorruptedException(
                    $"Extraction of '{entry.Path}' would exceed the {_maximumOutputBytes}-byte output budget.");
            }

            if (overwrite)
            {
                Ext4HostRestore.RemoveExistingSymbolicLink(targetPath);
            }

            Core.FileExtraction.WriteAtomic(targetPath,
                output =>
                {
                    using var counted = bytes.Wrap(output);
                    ReadFile(entry.Path, counted);
                }, overwrite);
            written[index] = true;
            outputBytes += entry.Size;
            processedCount++;
            entryProgress?.Report((processedCount, totalCount));
        }

        for (var index = 0; index < entries.Count; index++)
        {
            cancellationToken.ThrowIfCancellationRequested();
            if (!written[index])
            {
                continue;
            }

            var entry = entries[index];
            var applied = Ext4HostRestore.ApplyMetadata(targets[index], entry.Mode, entry.Uid, entry.Gid,
                entry.Xattrs, entry.Metadata, isDirectory: false, isSymlink: hostSymlink[index]);
            if (!applied)
            {
                Interlocked.Increment(ref _metadataFallbacks);
                FileSystemPreservation.RecordMetadataFallback();
            }
        }

        var directories = new List<(string HostPath, Ext4FileEntry Entry)>();
        for (var index = 0; index < entries.Count; index++)
        {
            if (entries[index].Kind == Ext4EntryKind.Directory && !preservedDirectories.Contains(targets[index]))
            {
                directories.Add((targets[index], entries[index]));
            }
        }

        var rootHostPath = Path.GetFullPath(outputDirectory);
        if (!preservedDirectories.Contains(rootHostPath))
        {
            directories.Add((rootHostPath, root));
        }

        foreach (var (hostPath, entry) in directories.OrderByDescending(item => item.HostPath.Length))
        {
            cancellationToken.ThrowIfCancellationRequested();
            if (!Directory.Exists(hostPath))
            {
                continue;
            }

            var applied = Ext4HostRestore.ApplyMetadata(hostPath, entry.Mode, entry.Uid, entry.Gid,
                entry.Xattrs, entry.Metadata, isDirectory: true, isSymlink: false);
            if (!applied)
            {
                Interlocked.Increment(ref _metadataFallbacks);
                FileSystemPreservation.RecordMetadataFallback();
            }
        }

        entryProgress?.Complete();
        bytes.Complete();
    }
}