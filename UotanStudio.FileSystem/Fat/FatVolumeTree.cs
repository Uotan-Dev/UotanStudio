using System.Buffers;
using DiscUtils;
using UotanStudio.Core;

namespace UotanStudio.FileSystem.Fat;

/// <summary>
/// Shared bounded directory walk, file copy and tree extraction over a mounted FAT-family volume. The
/// on-disk decoding belongs to the managed the managed filesystem implementation file system; this class only enforces the limits the
/// firmware pipeline requires for untrusted images: an entry-count ceiling, a depth ceiling, a cumulative
/// output budget, and per-file backing checks supplied by the calling parser.
/// <para>FAT 家族卷挂载之后共用的有界目录遍历、文件复制与整树解包。磁盘解码由托管的托管文件系统实现
/// 文件系统完成，本类只负责固件流水线面对不可信镜像时必须施加的约束：条目数上限、深度上限、累计输出预算，
/// 以及由调用方解析器提供的逐文件数据区间校验。</para>
/// </summary>
internal static class FatVolumeTree
{
    internal const int MaximumEntries = 200_000;
    internal const int MaximumDepth = 64;
    internal const int CopyChunkBytes = 81_920;

    /// <summary>
    /// Raised when a declared file extent cannot be fully served because the volume image ends early.
    /// <para>因镜像提前结束而无法读完声明的文件数据区间时抛出。</para>
    /// </summary>
    internal sealed class FatVolumeTruncatedException(string message) : IOException(message);

    /// <summary>
    /// Path index of the entries discovered during a walk, keyed the same way the file system is:
    /// case-insensitively.
    /// <para>遍历过程中发现的条目路径索引；与文件系统一致，按不区分大小写比较。</para>
    /// </summary>
    internal sealed class Index
    {
        private readonly Dictionary<string, string> _libraryPaths = new(StringComparer.OrdinalIgnoreCase);
        private readonly Dictionary<string, FatVolumeEntry> _entriesByPath = new(StringComparer.OrdinalIgnoreCase);
        private readonly List<FatVolumeEntry> _entries = [];

        internal IReadOnlyList<FatVolumeEntry> Entries => _entries;

        /// <summary>Gets the cumulative byte size of the files recorded so far, accumulated during the walk so
        /// extraction does not enumerate the entry list again.
        /// <para>获取已记录文件的累计字节数；在遍历时累加，使解包无需再次枚举条目列表。</para>
        /// </summary>
        internal long TotalFileBytes { get; private set; }

        internal void Add(FatVolumeEntry entry, string libraryPath)
        {
            _entries.Add(entry);
            _entriesByPath[entry.Path] = entry;
            _libraryPaths[entry.Path] = libraryPath;
            if (entry.Kind == FatVolumeEntryKind.File)
            {
                TotalFileBytes = checked(TotalFileBytes + entry.Size);
            }
        }

        internal (FatVolumeEntry? Entry, string? LibraryPath) Find(string path) =>
            _entriesByPath.TryGetValue(path, out var entry) && _libraryPaths.TryGetValue(path, out var libraryPath)
                ? (entry, libraryPath)
                : (null, null);

        internal string LibraryPath(string path)
        {
            if (_libraryPaths.TryGetValue(path, out var libraryPath))
            {
                return libraryPath;
            }

            throw new FileNotFoundException($"The volume has no entry at '{path}'.", path);
        }
    }

    /// <summary>
    /// Walks the volume tree depth-first, recording every entry under its image-relative path.
    /// <para>深度优先遍历卷目录树，按镜像相对路径记录每个条目。</para>
    /// </summary>
    /// <param name="filesystem">Mounted volume; only metadata is read here.
    /// <para>已挂载的卷；此处只读取元数据。</para></param>
    /// <param name="libraryPath">Library path of the directory to expand; empty for the volume root.
    /// <para>待展开目录的库路径；卷根目录为空字符串。</para></param>
    /// <param name="prefix">Image-relative path prefix of <paramref name="libraryPath"/>.
    /// <para><paramref name="libraryPath"/> 的镜像相对路径前缀。</para></param>
    /// <param name="depth">Current nesting depth, starting at zero for the root.
    /// <para>当前嵌套深度；根目录为 0。</para></param>
    /// <param name="index">Collecting index. <para>收集用索引。</para></param>
    /// <exception cref="FileSystemCorruptedException">The tree exceeds the depth or entry-count limits.
    /// <para>目录树超出深度或条目数上限。</para></exception>
    internal static void Walk(DiscFileSystem filesystem, string libraryPath, string prefix, int depth, Index index)
    {
        if (depth > MaximumDepth)
        {
            throw new FileSystemCorruptedException("The directory tree exceeds the supported depth.");
        }

        foreach (var child in Children(filesystem, libraryPath))
        {
            if (index.Entries.Count >= MaximumEntries)
            {
                throw new FileSystemCorruptedException("The volume stores more entries than the supported limit.");
            }

            var name = child.Name.Trim('\0', ' ');
            if (name.Length == 0 || name.AsSpan().IndexOfAnyExcept('.') < 0)
            {
                continue;
            }

            var path = prefix.Length == 0 ? name : prefix + "/" + name;
            var isDirectory = child.IsDirectory;
            var size = isDirectory
                ? 0L
                : child is DiscFileInfo fileInfo ? fileInfo.Length : filesystem.GetFileLength(child.FullName);
            index.Add(new FatVolumeEntry(path, size, isDirectory ? FatVolumeEntryKind.Directory : FatVolumeEntryKind.File,
                child.Attributes, child.LastWriteTimeUtc), child.FullName);

            if (isDirectory)
            {
                Walk(filesystem, child.FullName, path, depth + 1, index);
            }
        }
    }

    /// <summary>
    /// Copies one entry's declared bytes, refusing to report success on a truncated volume.
    /// <para>复制单个条目声明的字节；卷被截断时不会报告成功。</para>
    /// </summary>
    /// <param name="filesystem">Mounted volume. <para>已挂载的卷。</para></param>
    /// <param name="libraryPath">Library path of the entry.
    /// <para>条目的库路径。</para></param>
    /// <param name="output">Destination stream; never closed here.
    /// <para>目标流；此处不关闭。</para></param>
    /// <param name="size">Declared byte length to copy. <para>需要复制的声明长度。</para></param>
    /// <exception cref="FatVolumeTruncatedException">The stream ended before <paramref name="size"/> bytes
    /// were served. <para>流在交付 <paramref name="size"/> 字节之前结束。</para></exception>
    internal static void Copy(DiscFileSystem filesystem, string libraryPath, Stream output, long size)
    {
        using var input = filesystem.OpenFile(libraryPath, FileMode.Open, FileAccess.Read);
        var buffer = ArrayPool<byte>.Shared.Rent((int)Math.Clamp(size, 1, CopyChunkBytes));
        try
        {
            long copied = 0;
            int read;
            while (copied < size && (read = input.Read(buffer, 0, (int)Math.Min((long)buffer.Length, size - copied))) > 0)
            {
                output.Write(buffer, 0, read);
                copied += read;
            }

            if (copied != size)
            {
                throw new FatVolumeTruncatedException(
                    $"The file '{libraryPath}' ended after {copied} of {size} declared bytes.");
            }
        }
        finally
        {
            ArrayPool<byte>.Shared.Return(buffer);
        }
    }

    /// <summary>
    /// Copies one file by walking its allocation extents exactly once: every extent is validated against the
    /// image length and streamed from the image into the destination as it is reached, so the extent walk
    /// doubles as the truncation proof instead of requiring a second path resolution and cluster-chain walk.
    /// <para>只遍历一次分配区间来复制单个文件：每个区间在到达时即校验其在镜像长度之内并从镜像流写入目标，
    /// 使区间遍历同时充当截断证明，无需再做一次路径解析与簇链遍历。</para>
    /// </summary>
    /// <param name="filesystem">Mounted volume that owns the extent map.
    /// <para>持有区间映射的已挂载卷。</para></param>
    /// <param name="image">Seekable image stream the extents address.
    /// <para>区间所寻址的可定位镜像流。</para></param>
    /// <param name="libraryPath">Library path of the file. <para>文件的库路径。</para></param>
    /// <param name="output">Destination stream; never closed here.
    /// <para>目标流；此处不关闭。</para></param>
    /// <param name="size">Declared byte length the extents must cover.
    /// <para>区间必须覆盖的声明长度。</para></param>
    /// <exception cref="FatVolumeTruncatedException">An extent or the extent total lies beyond the image.
    /// <para>某个区间或区间总量超出镜像时抛出。</para></exception>
    internal static void CopyExtents(IAllocationExtentsFileSystem filesystem, Stream image, string libraryPath, Stream output, long size)
    {
        var imageLength = image.Length;
        var buffer = ArrayPool<byte>.Shared.Rent(CopyChunkBytes);
        var copied = 0L;
        try
        {
            foreach (var extent in filesystem.PathToExtents(libraryPath))
            {
                if (extent.Start < 0 || extent.Length < 0 || extent.Start > imageLength - extent.Length)
                {
                    throw new FatVolumeTruncatedException(
                        $"The file '{libraryPath}' stores clusters beyond the end of the image.");
                }

                var position = extent.Start;
                var remaining = Math.Min(extent.Length, size - copied);
                while (remaining > 0)
                {
                    var take = (int)Math.Min((long)buffer.Length, remaining);
                    image.Position = position;
                    image.ReadExactly(buffer.AsSpan(0, take));
                    output.Write(buffer, 0, take);
                    position += take;
                    remaining -= take;
                    copied += take;
                }

                if (copied == size)
                {
                    break;
                }
            }
        }
        finally
        {
            ArrayPool<byte>.Shared.Return(buffer);
        }

        if (copied != size)
        {
            throw new FatVolumeTruncatedException(
                $"The file '{libraryPath}' ended after {copied} of {size} declared bytes.");
        }
    }

    /// <summary>
    /// Extracts a walked tree into a host directory.
    /// <para>把已遍历的目录树解包到主机目录。</para>
    /// </summary>
    /// <param name="filesystem">Mounted volume. <para>已挂载的卷。</para></param>
    /// <param name="index">Walk result to extract. <para>待解包的遍历结果。</para></param>
    /// <param name="outputDirectory">Destination root; entry names resolve through
    /// <see cref="FileExtraction"/> so no entry can escape it.
    /// <para>目标根目录；条目名经 <see cref="FileExtraction"/> 解析，任何条目都无法逃逸。</para></param>
    /// <param name="overwrite">Whether an existing destination file may be replaced.
    /// <para>是否允许替换已存在的目标文件。</para></param>
    /// <param name="maximumOutputBytes">Cumulative write budget.
    /// <para>累计写入预算。</para></param>
    /// <param name="byteProgress">Receives cumulative processed and total bytes; <see langword="null"/>
    /// reports nothing. <para>接收累计已处理与总字节数；<see langword="null"/> 表示不报告。</para></param>
    /// <param name="isBacked">Optional per-entry check that the declared bytes lie inside the image;
    /// <see langword="null"/> lets the copy itself discover a truncated tail.
    /// <para>可选的逐文件校验，用于判断声明字节是否落在镜像之内；为 <see langword="null"/> 时由复制过程发现截断尾部。</para></param>
    /// <param name="cancellationToken">Checked per entry and per copy chunk.
    /// <para>按条目和按复制块检查。</para></param>
    /// <param name="image">Optional seekable image stream; when supplied, files are copied from the extent map
    /// in one walk instead of reopening each file through the file system.
    /// <para>可选的可定位镜像流；提供时按区间映射一次遍历复制文件，无需经文件系统重新打开每个文件。</para></param>
    /// <returns>The image paths of the written files plus the paths that could not be read.
    /// <para>已写出文件的镜像路径，以及无法读取的路径。</para></returns>
    /// <exception cref="ArgumentException"><paramref name="outputDirectory"/> is blank.
    /// <para><paramref name="outputDirectory"/> 为空白。</para></exception>
    /// <exception cref="FileSystemCorruptedException">A file exceeds the output budget.
    /// <para>文件超出输出预算。</para></exception>
    /// <exception cref="OperationCanceledException"><paramref name="cancellationToken"/> was signaled.
    /// <para><paramref name="cancellationToken"/> 已被触发。</para></exception>
    internal static (IReadOnlyList<string> Extracted, IReadOnlyList<string> Unreadable) Extract(
        DiscFileSystem filesystem,
        Index index,
        string outputDirectory,
        bool overwrite,
        long maximumOutputBytes,
        IProgress<(long Processed, long Total)>? byteProgress,
        Func<FatVolumeEntry, bool>? isBacked,
        CancellationToken cancellationToken,
        Stream? image = null)
    {
        ArgumentException.ThrowIfNullOrWhiteSpace(outputDirectory);
        var entries = index.Entries;
        var total = index.TotalFileBytes;
        var extracted = new List<string>();
        var unreadable = new List<string>();
        var processed = 0L;
        var throttle = new ProgressThrottle(total, byteProgress, cancellationToken);
        throttle.Report((0, total));

        foreach (var entry in entries)
        {
            cancellationToken.ThrowIfCancellationRequested();
            var target = FileExtraction.ResolvePath(outputDirectory, entry.Path);
            if (entry.Kind == FatVolumeEntryKind.Directory)
            {
                Directory.CreateDirectory(target);
                continue;
            }

            if (isBacked is not null && !isBacked(entry))
            {
                unreadable.Add(entry.Path);
                processed = checked(processed + entry.Size);
                throttle.Report((processed, total));
                continue;
            }

            var remaining = Math.Max(0, maximumOutputBytes - processed);
            if (entry.Size > remaining)
            {
                throw new FileSystemCorruptedException(
                    $"Extraction of '{entry.Path}' would exceed the {maximumOutputBytes}-byte output budget.");
            }

            try
            {
                var libraryPath = index.LibraryPath(entry.Path);
                FileExtraction.WriteAtomic(target,
                    image is null
                        ? stream => Copy(filesystem, libraryPath, stream, entry.Size)
                        : stream => CopyExtents((IAllocationExtentsFileSystem)filesystem, image, libraryPath, stream, entry.Size),
                    overwrite, cancellationToken);
                extracted.Add(entry.Path);
            }
            catch (IOException)
            {
                unreadable.Add(entry.Path);
            }

            processed = checked(processed + entry.Size);
            throttle.Report((processed, total));
        }

        throttle.Complete();
        return (extracted, unreadable);
    }

    /// <summary>
    /// Describes how the volume's declared capacity relates to the bytes actually shipped in the image.
    /// <para>描述卷的声明容量与镜像实际携带字节数之间的关系。</para>
    /// </summary>
    /// <param name="declaredBytes">Capacity declared by the boot record.
    /// <para>引导记录声明的容量。</para></param>
    /// <param name="imageBytes">Bytes available in the image.
    /// <para>镜像中可用的字节数。</para></param>
    /// <returns>A one-line verdict naming the unreadable or unaddressed tail.
    /// <para>指出不可读或未寻址尾部的一行判定。</para></returns>
    internal static string CapacityText(long declaredBytes, long imageBytes) => declaredBytes == imageBytes
        ? "declared capacity matches the image length"
        : declaredBytes > imageBytes
            ? "declared capacity exceeds the image length; the tail is unreadable"
            : "declared capacity is smaller than the image length; the tail is unaddressed";

    private static IEnumerable<DiscFileSystemInfo> Children(DiscFileSystem filesystem, string libraryPath) =>
        libraryPath.Length == 0 ? filesystem.Root.GetFileSystemInfos() : filesystem.GetDirectoryInfo(libraryPath).GetFileSystemInfos();
}