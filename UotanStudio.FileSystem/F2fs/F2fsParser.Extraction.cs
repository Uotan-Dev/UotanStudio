using System.Text;

namespace UotanStudio.FileSystem.F2fs;

public sealed partial class F2fsParser
{
    /// <summary>
    /// Extracts the whole filesystem tree into outputDirectory.
    /// <para>将整个文件系统树提取到 outputDirectory。</para>
    /// </summary>
    /// <param name="outputDirectory">Host directory to receive the tree; created when missing.
    /// <para>接收目录树的宿主目录；不存在时自动创建。</para></param>
    /// <param name="overwrite"><see langword="true"/> (default) replaces existing host files; <see langword="false"/> skips entries whose host path already exists.
    /// <para><see langword="true"/>（默认）覆盖已存在的宿主文件；<see langword="false"/> 跳过宿主已存在对应路径的条目。</para></param>
    /// <param name="progress">Receives (processed, total) entry counts after each entry; <see langword="null"/> reports nothing.
    /// <para>每处理完一个条目上报（已处理数, 总数）；为 <see langword="null"/> 时不上报。</para></param>
    /// <remarks>
    /// Relative symlink targets become real links when the host allows it and fall back to text files otherwise, which <see cref="SymlinkFallbacks"/> counts. Regular files sharing an inode become hard links when the host allows it and independent copies otherwise, which <see cref="HardlinkFallbacks"/> counts. Device nodes, FIFOs and sockets become real nodes on a host that supports creating them and empty placeholder files otherwise; their type and device number stay in the entry metadata. Mode bits, ownership, access and modification times and extended attributes are applied where the host supports them, with directories written after their children; values the host refuses or cannot represent remain in the entry metadata.
    /// <para>相对符号链接目标在宿主允许时建为真实链接，否则回退为文本文件并由 <see cref="SymlinkFallbacks"/> 计数。共享同一 inode 的常规文件在宿主允许时建为硬链接，否则写成独立副本并由 <see cref="HardlinkFallbacks"/> 计数。设备节点、FIFO 与 socket 在支持创建它们的宿主上建为真实节点，否则写为空占位文件；其类型与设备号保留在条目元数据中。模式位、属主、访问与修改时间以及扩展属性在宿主支持时应用，目录在其子项之后写入；宿主拒绝或无法表示的值保留在条目元数据中。</para>
    /// </remarks>
    /// <exception cref="ArgumentException"><paramref name="outputDirectory"/> is <see langword="null"/> or whitespace.
    /// <para><paramref name="outputDirectory"/> 为 <see langword="null"/> 或仅含空白。</para></exception>
    /// <exception cref="FileSystemCorruptedException">A tree entry is corrupt while being read, or extraction would traverse a symbolic link.
    /// <para>读取过程中发现树条目损坏，或解包将穿过符号链接。</para></exception>
    public void ExtractToDirectory(string outputDirectory, bool overwrite = true, IProgress<(int processed, int total)>? progress = null)
        => ExtractToDirectory(outputDirectory, null, CancellationToken.None, overwrite, progress);

    /// <summary>Extracts with measured output bytes and cancellation, including writes within a large file.
    /// <para>带字节计量与取消的提取，取消可作用于大文件内部的写入。</para></summary>
    /// <param name="outputDirectory">Host directory to receive the tree; created when missing.
    /// <para>接收目录树的宿主目录；不存在时自动创建。</para></param>
    /// <param name="byteProgress">Receives (processed, total) output bytes; symlink targets count as their UTF-8 length, hardlink aliases count their logical size and non-regular payloads count as zero. <see langword="null"/> reports nothing.
    /// <para>上报（已处理字节, 总字节）；符号链接目标按 UTF-8 长度计数，硬链接别名按逻辑大小计数，非常规载荷按零计数。为 <see langword="null"/> 时不上报。</para></param>
    /// <param name="cancellationToken">Checked before each entry and inside large-file writes; partial host files are written atomically so a cancelled entry leaves no truncated output.
    /// <para>在每个条目之前及大文件写入内部进行检查；宿主文件以原子方式写入，被取消的条目不会留下截断输出。</para></param>
    /// <param name="overwrite"><see langword="true"/> (default) replaces existing host files; <see langword="false"/> skips entries whose host path already exists.
    /// <para><see langword="true"/>（默认）覆盖已存在的宿主文件；<see langword="false"/> 跳过宿主已存在对应路径的条目。</para></param>
    /// <param name="progress">Receives (processed, total) entry counts after each entry; <see langword="null"/> reports nothing.
    /// <para>每处理完一个条目上报（已处理数, 总数）；为 <see langword="null"/> 时不上报。</para></param>
    /// <exception cref="ArgumentException"><paramref name="outputDirectory"/> is <see langword="null"/> or whitespace.
    /// <para><paramref name="outputDirectory"/> 为 <see langword="null"/> 或仅含空白。</para></exception>
    /// <exception cref="OperationCanceledException">The token was cancelled mid-extraction.
    /// <para>提取过程中令牌被取消。</para></exception>
    /// <exception cref="FileSystemCorruptedException">A tree entry is corrupt while being read, or extraction would traverse a symbolic link.
    /// <para>读取过程中发现树条目损坏，或解包将穿过符号链接。</para></exception>
    public void ExtractToDirectory(string outputDirectory, IProgress<(long Processed, long Total)>? byteProgress,
        CancellationToken cancellationToken, bool overwrite = true, IProgress<(int processed, int total)>? progress = null)
    {
        ArgumentException.ThrowIfNullOrWhiteSpace(outputDirectory);
        using var linked = LinkTokens(_readCancellation, cancellationToken, out var token);
        token.ThrowIfCancellationRequested();
        var comparer = OperatingSystem.IsWindows() ? StringComparer.OrdinalIgnoreCase : StringComparer.Ordinal;
        var outputExisted = Directory.Exists(outputDirectory);
        Directory.CreateDirectory(outputDirectory);
        var entries = ListFiles();
        var rootInode = ReadInode(_superblock.RootIno);
        var rootXattrs = ReadXattrs(_superblock.RootIno, rootInode);
        ValidateInodeSupport(".", rootInode, rootXattrs);
        var hostPaths = new Extraction.PortableExtractionPaths(outputDirectory, entries.Select(entry => entry.Path));
        var targets = new string[entries.Count];
        var hardlinkCounts = new Dictionary<uint, int>();
        for (var index = 0; index < entries.Count; index++)
        {
            var entry = entries[index];
            targets[index] = hostPaths.Resolve(entry.Path);
            if (entry.Kind == F2fsEntryKind.File && (entry.Mode & 0xF000) == 0x8000)
            {
                hardlinkCounts[entry.Inode] = hardlinkCounts.GetValueOrDefault(entry.Inode) + 1;
            }
        }

        var totalBytes = 0L;
        for (var index = 0; index < entries.Count; index++)
        {
            var entry = entries[index];
            if (entry.Kind == F2fsEntryKind.Directory)
            {
                continue;
            }

            if (entry.Kind == F2fsEntryKind.Symlink)
            {
                totalBytes += Encoding.UTF8.GetByteCount(entry.SymlinkTarget ?? string.Empty);
                continue;
            }

            if (!overwrite && F2fsHostRestore.PathExists(targets[index]))
            {
                continue;
            }

            if ((entry.Mode & 0xF000) == 0x8000)
            {
                totalBytes += Math.Max(0, entry.Size);
            }
        }

        var bytes = new Core.ExtractionByteCounter(totalBytes, byteProgress, token);
        var entrySink = progress is null ? null : new Core.EntryCountProgress(progress);
        var entryProgress = entrySink is null ? null : new Core.ProgressThrottle(entries.Count, entrySink, token);
        var preservedDirectories = new HashSet<string>(comparer);
        var rootPath = Path.GetFullPath(outputDirectory);
        var directoryMetadata = new List<(string Path, ushort Mode, uint Uid, uint Gid, IReadOnlyDictionary<string, byte[]>? Xattrs, Metadata.FileSystemInodeMetadata? Metadata)>();
        if (!overwrite && outputExisted)
        {
            preservedDirectories.Add(rootPath);
        }
        else
        {
            directoryMetadata.Add((rootPath, rootInode.Mode, rootInode.Uid, rootInode.Gid, rootXattrs, rootInode.Metadata));
        }

        var written = new bool[entries.Count];
        var hardlinkAnchors = new Dictionary<uint, string>();
        var processedCount = 0;
        for (var index = 0; index < entries.Count; index++)
        {
            token.ThrowIfCancellationRequested();
            var entry = entries[index];
            var target = targets[index];
            if (entry.Kind == F2fsEntryKind.Directory)
            {
                if (F2fsHostRestore.IsReparsePoint(target))
                {
                    if (!overwrite || !F2fsHostRestore.TryRemoveExisting(target))
                    {
                        if (!overwrite)
                        {
                            preservedDirectories.Add(target);
                            processedCount++;
                            entryProgress?.Report((processedCount, entries.Count));
                            continue;
                        }

                        throw new IOException($"Cannot replace existing entry at '{target}' with a directory.");
                    }
                }

                if (Directory.Exists(target))
                {
                    if (!overwrite)
                    {
                        preservedDirectories.Add(target);
                    }
                }
                else
                {
                    Directory.CreateDirectory(target);
                    written[index] = true;
                }

                if (!preservedDirectories.Contains(target))
                {
                    directoryMetadata.Add((target, entry.Mode, entry.Uid, entry.Gid, entry.Xattrs, entry.Metadata));
                }

                processedCount++;
                entryProgress?.Report((processedCount, entries.Count));
                continue;
            }

            var parentDirectory = Path.GetDirectoryName(target);
            if (!string.IsNullOrEmpty(parentDirectory))
            {
                Directory.CreateDirectory(parentDirectory);
            }

            if (F2fsHostRestore.HasReparsePointAncestor(outputDirectory, target))
            {
                throw new FileSystemCorruptedException($"Extraction of '{entry.Path}' would traverse a symbolic link.");
            }

            if (entry.Kind == F2fsEntryKind.Symlink)
            {
                if (!overwrite && F2fsHostRestore.PathExists(target))
                {
                    processedCount++;
                    entryProgress?.Report((processedCount, entries.Count));
                    continue;
                }

                MaterializeSymlink(target, entry.SymlinkTarget, overwrite, bytes, token);
                written[index] = true;
                processedCount++;
                entryProgress?.Report((processedCount, entries.Count));
                continue;
            }

            if ((entry.Mode & 0xF000) is 0x1000 or 0x2000 or 0x6000 or 0xC000)
            {
                if (!overwrite && F2fsHostRestore.PathExists(target))
                {
                    processedCount++;
                    entryProgress?.Report((processedCount, entries.Count));
                    continue;
                }

                if (!F2fsHostRestore.TryCreateSpecialFile(target, entry.Mode, entry.DeviceId, overwrite))
                {
                    Core.FileExtraction.WriteAtomic(target, _ => { }, overwrite, token);
                }

                written[index] = true;
                processedCount++;
                entryProgress?.Report((processedCount, entries.Count));
                continue;
            }

            if (!overwrite && F2fsHostRestore.PathExists(target))
            {
                processedCount++;
                entryProgress?.Report((processedCount, entries.Count));
                continue;
            }

            var regularFile = (entry.Mode & 0xF000) == 0x8000;
            if (regularFile
                && hardlinkCounts.TryGetValue(entry.Inode, out var groupCount) && groupCount > 1
                && hardlinkAnchors.TryGetValue(entry.Inode, out var anchor))
            {
                if (F2fsHostRestore.TryCreateHardLink(anchor, target, outputDirectory, overwrite))
                {
                    written[index] = true;
                    bytes.Add(entry.Size);
                    processedCount++;
                    entryProgress?.Report((processedCount, entries.Count));
                    continue;
                }

                Interlocked.Increment(ref _hardlinkFallbacks);
                Rebuilding.FileSystemPreservation.RecordHardlinkFallback();
            }

            Core.FileExtraction.WriteAtomic(target,
                output => { using var counted = bytes.Wrap(output); ReadFileCore(entry, counted, token); }, overwrite, token);
            written[index] = true;
            if (regularFile && hardlinkCounts.TryGetValue(entry.Inode, out var anchorCount) && anchorCount > 1)
            {
                hardlinkAnchors[entry.Inode] = target;
            }

            processedCount++;
            entryProgress?.Report((processedCount, entries.Count));
        }

        bytes.Complete();
        entryProgress?.Complete();
        RestoreHostMetadata(entries, targets, written, directoryMetadata, token);
    }

    private void ReadFileCore(F2fsFileEntry entry, Stream output, CancellationToken cancellationToken)
    {
        cancellationToken.ThrowIfCancellationRequested();
        ValidateContentSupport(entry.Path, entry.Xattrs);
        var inode = ReadInode(entry.Inode);
        WriteFileData(entry.Inode, inode, output, cancellationToken);
    }

    private void MaterializeSymlink(string path, string? target, bool overwrite, Core.ExtractionByteCounter bytes, CancellationToken cancellationToken)
    {
        var text = target ?? string.Empty;
        cancellationToken.ThrowIfCancellationRequested();
        if (text.Length > 0 && F2fsHostRestore.TryCreateSymbolicLink(path, text, overwrite))
        {
            bytes.Add(Encoding.UTF8.GetByteCount(text));
            return;
        }

        if (!overwrite && F2fsHostRestore.PathExists(path))
        {
            return;
        }

        if (F2fsHostRestore.PathExists(path) && !F2fsHostRestore.TryRemoveExisting(path))
        {
            throw new IOException($"Cannot replace existing entry at '{path}'.");
        }

        Core.FileExtraction.WriteAtomic(path,
            output => { using var counted = bytes.Wrap(output); counted.Write(Encoding.UTF8.GetBytes(text)); }, overwrite: true, cancellationToken);
        Interlocked.Increment(ref _symlinkFallbacks);
        Rebuilding.FileSystemPreservation.RecordSymlinkFallback();
    }

    private static void RestoreHostMetadata(IReadOnlyList<F2fsFileEntry> entries, IReadOnlyList<string> targets,
        IReadOnlyList<bool> written,
        IReadOnlyList<(string Path, ushort Mode, uint Uid, uint Gid, IReadOnlyDictionary<string, byte[]>? Xattrs, Metadata.FileSystemInodeMetadata? Metadata)> directories,
        CancellationToken cancellationToken)
    {
        for (var index = 0; index < entries.Count; index++)
        {
            cancellationToken.ThrowIfCancellationRequested();
            var entry = entries[index];
            if (!written[index] || entry.Kind is F2fsEntryKind.Directory or F2fsEntryKind.Symlink)
            {
                continue;
            }

            if (TryGetModificationTime(entry.Metadata, out var time))
            {
                F2fsHostRestore.ApplyModificationTime(targets[index], time, isDirectory: false);
            }

            if (TryGetAccessTime(entry.Metadata, out var accessTime))
            {
                F2fsHostRestore.ApplyAccessTime(targets[index], accessTime, isDirectory: false);
            }

            F2fsHostRestore.ApplyOwnership(targets[index], entry.Uid, entry.Gid);
            F2fsHostRestore.ApplyXattrs(targets[index], entry.Xattrs);
            F2fsHostRestore.ApplyMode(targets[index], entry.Mode);
        }

        foreach (var directory in directories.OrderByDescending(item => item.Path.Length))
        {
            cancellationToken.ThrowIfCancellationRequested();
            if (TryGetModificationTime(directory.Metadata, out var time))
            {
                F2fsHostRestore.ApplyModificationTime(directory.Path, time, isDirectory: true);
            }

            if (TryGetAccessTime(directory.Metadata, out var accessTime))
            {
                F2fsHostRestore.ApplyAccessTime(directory.Path, accessTime, isDirectory: true);
            }

            F2fsHostRestore.ApplyOwnership(directory.Path, directory.Uid, directory.Gid);
            F2fsHostRestore.ApplyXattrs(directory.Path, directory.Xattrs);
            F2fsHostRestore.ApplyMode(directory.Path, directory.Mode);
        }
    }

    private static bool TryGetModificationTime(Metadata.FileSystemInodeMetadata? metadata, out DateTime time)
        => TryConvertTimestamp(metadata?.ModificationTime, out time);

    private static bool TryGetAccessTime(Metadata.FileSystemInodeMetadata? metadata, out DateTime time)
        => TryConvertTimestamp(metadata?.AccessTime, out time);

    private static bool TryConvertTimestamp(Metadata.FileSystemTimestamp? stamp, out DateTime time)
    {
        time = default;
        if (stamp is null
            || stamp.Nanoseconds >= 1_000_000_000u
            || stamp.Seconds is < -62135596800L or > 253402300799L)
        {
            return false;
        }

        try
        {
            time = DateTimeOffset.FromUnixTimeSeconds(stamp.Seconds).UtcDateTime.AddTicks(stamp.Nanoseconds / 100);
            return true;
        }
        catch (ArgumentOutOfRangeException)
        {
            time = default;
            return false;
        }
    }
}