using System.IO.Compression;
using UotanStudio.Compress.Methods.Zstd;

namespace UotanStudio.Compress.Packs;

/// <summary>
/// One file inside an asset pack: a relative <c>/</c>-separated entry name and the payload bytes it carries.
/// <para>资源包内的一个文件：相对的 <c>/</c> 分隔条目名与其承载的负载字节。</para>
/// </summary>
/// <param name="Path">Entry name inside the pack, for example <c>x64/usb2ser.sys</c>; it never starts with
/// <c>/</c> and never contains an empty, <c>.</c> or <c>..</c> segment.
/// <para>资源包内的条目名，例如 <c>x64/usb2ser.sys</c>；不以 <c>/</c> 开头，也不含空、<c>.</c> 或 <c>..</c> 段。</para></param>
/// <param name="Payload">Exact file bytes; the pack records this length and reproduces it byte for byte.
/// <para>精确的文件字节；资源包记录该长度并逐字节复现。</para></param>
public sealed record AssetPackFile(string Path, byte[] Payload);

/// <summary>
/// Whole-bundle asset pack: every file of one bundle inside a single stored ZIP archive, itself wrapped in one zstd
/// frame. <para>整包资源：把一个资源包的全部文件放进单个不压缩的 ZIP 归档，再把该归档整体包进一个 zstd 帧。</para>
/// </summary>
/// <remarks>
/// A bundle ships as exactly one frame instead of one frame per file, so the encoder sees every file in one session
/// and the deflate stage of the ZIP would only hide that redundancy from zstd: entries are stored, never deflated, and
/// the frame is written at the maximum level with a long window. The ZIP layer keeps per-entry CRCs and the central
/// directory, so truncation, missing entries and entry-name escapes are caught before any caller sees a payload.
/// <para>一个资源包恰好以一个帧分发，而不是每个文件一个帧，因此编码器在一个会话里看到全部文件；ZIP 自身的 deflate
/// 只会把这份冗余对 zstd 藏起来，所以条目一律以存储方式写入，帧再以最高级别与长窗口产出。ZIP 层保留逐条 CRC 与中央
/// 目录，使截断、条目缺失与条目名越界在任何调用方拿到负载之前就被发现。</para>
/// </remarks>
public static class AssetPack
{
    /// <summary>The highest zstd level the pack writer accepts. <para>资源包写入器接受的最高 zstd 级别。</para></summary>
    public const int MaximumLevel = 22;

    /// <summary>The window log a pack frame declares by default: a 32 MiB window.
    /// <para>资源包帧默认声明的窗口对数：32 MiB 窗口。</para></summary>
    /// <remarks>
    /// The window has to span the longest match a bundle offers across its whole archive, and the largest bundle this
    /// product ships decodes to roughly 20 MB, which a <c>23</c> (8 MiB) window cannot span. Re-packing the
    /// <c>fonts/misans</c> frame at <c>25</c> rather than <c>23</c> produced 13,077,219 bytes instead of 13,081,664,
    /// while <c>26</c> and above emitted exactly the same bytes, so <c>25</c> is where the curve flattens. Packs decode
    /// through the sized span path, whose bound comes from the declared content size rather than from this window, so
    /// raising it costs encoder memory while packing and nothing while decoding.
    /// <para>窗口必须覆盖资源包整体能提供的最长匹配，而本产品随包的最大资源包解压后约 20 MB，<c>23</c>（8 MiB）窗口
    /// 覆盖不到。把 <c>fonts/misans</c> 帧改用 <c>25</c> 而非 <c>23</c> 重打包得到 13,077,219 字节而不是
    /// 13,081,664，而 <c>26</c> 及以上窗口产出完全相同的字节，因此 <c>25</c> 正是曲线走平的位置。资源包经带尺寸的 span
    /// 路径解码，其上界来自声明的内容尺寸而非本窗口，因此抬高它只消耗打包期的编码器内存，解码期不消耗任何内存。</para>
    /// </remarks>
    public const int LongWindowLog = 25;

    /// <summary>Maximum number of files one pack may carry. <para>一个资源包可承载的文件数上限。</para></summary>
    public const int MaximumFiles = 4096;

    /// <summary>Maximum decoded length of one pack frame, which is the size of the stored ZIP inside it and therefore
    /// also the bound on the sum of its files. <para>一个资源包帧的解码长度上限，即其内部存储的 ZIP 的大小，因此也是
    /// 其文件总和的限制。</para></summary>
    public const long MaximumFrameBytes = 256L * 1024 * 1024;

    /// <summary>Maximum decoded length of a single file inside a pack.
    /// <para>资源包内单个文件的解码长度上限。</para></summary>
    public const long MaximumFileBytes = 256L * 1024 * 1024;

    /// <summary>
    /// Packs the files into one stored ZIP archive and wraps that archive in a single zstd frame.
    /// <para>把文件打包为一个存储式 ZIP 归档，并把它整体包进一个 zstd 帧。</para>
    /// </summary>
    /// <param name="files">Files to pack; their order is not significant, and every entry name must be unique.
    /// <para>要打包的文件；顺序无关，且每个条目名必须唯一。</para></param>
    /// <param name="level">Zstd level clamped into <c>-5</c> to <see cref="MaximumLevel"/>; the default is the maximum.
    /// <para>夹取到 <c>-5</c> 至 <see cref="MaximumLevel"/> 的 zstd 级别；默认取最高级别。</para></param>
    /// <param name="windowLog">Window log written into the frame header; values below <c>10</c> keep the engine default.
    /// <para>写入帧头的窗口对数；小于 <c>10</c> 时保持引擎默认窗口。</para></param>
    /// <returns>The complete frame bytes, ready to be embedded or published.
    /// <para>完整的帧字节，可直接内嵌或发布。</para></returns>
    /// <exception cref="ArgumentNullException"><paramref name="files"/> is <see langword="null"/>.
    /// <para><paramref name="files"/> 为 <see langword="null"/>。</para></exception>
    /// <exception cref="ArgumentException">A file has no payload, a name that is not a relative entry path, or the same
    /// name appears twice. <para>某个文件没有负载、名称不是合法相对条目名，或同名出现两次。</para></exception>
    /// <exception cref="InvalidDataException">The pack exceeds <see cref="MaximumFiles"/> or
    /// <see cref="MaximumFrameBytes"/>. <para>资源包超出 <see cref="MaximumFiles"/> 或
    /// <see cref="MaximumFrameBytes"/>。</para></exception>
    public static byte[] CreateFrame(IEnumerable<AssetPackFile> files, int level = MaximumLevel, int windowLog = LongWindowLog)
    {
        ArgumentNullException.ThrowIfNull(files);
        var ordered = new List<AssetPackFile>();
        var seen = new HashSet<string>(StringComparer.Ordinal);
        foreach (var file in files)
        {
            ArgumentNullException.ThrowIfNull(file);
            if (!seen.Add(ValidateEntryPath(file.Path)))
            {
                throw new ArgumentException($"The asset pack declares '{file.Path}' more than once.", nameof(files));
            }

            if (file.Payload.Length == 0)
            {
                throw new ArgumentException(
                    $"The asset pack file '{file.Path}' carries no payload. 资源包文件 '{file.Path}' 没有负载。",
                    nameof(files));
            }

            if (file.Payload.LongLength > MaximumFileBytes)
            {
                throw new InvalidDataException(
                    $"The asset pack file '{file.Path}' declares {file.Payload.LongLength} bytes, above {MaximumFileBytes}. "
                    + $"资源包文件 '{file.Path}' 声明 {file.Payload.LongLength} 字节，超过 {MaximumFileBytes}。");
            }

            ordered.Add(file);
            if (ordered.Count > MaximumFiles)
            {
                throw new InvalidDataException(
                    $"The asset pack declares more than {MaximumFiles} files. 资源包声明的文件数超过 {MaximumFiles}。");
            }
        }

        var archive = WriteArchive(ordered);
        try
        {
            var frame = new byte[ZstdEncoder.MaximumCompressedSize(archive.Length)];
            var written = ZstdBlockCodec.Compress(archive, frame, level, windowLog);
            return written == frame.Length ? frame : frame[..written];
        }
        finally
        {
            Array.Clear(archive);
        }
    }

    /// <summary>
    /// Decodes one pack frame into its files, rejecting anything whose decoded length, entry names or entry lengths do
    /// not match what the caller declared. <para>把一个资源包帧解码成它的文件；解码长度、条目名或条目长度与调用方声明
    /// 不符时一律拒绝。</para>
    /// </summary>
    /// <param name="frame">Complete frame bytes, treated as untrusted input.
    /// <para>完整的帧字节，按不可信输入处理。</para></param>
    /// <param name="expectedLength">Decoded length the manifest declares for this frame.
    /// <para>清单为该帧声明的解码长度。</para></param>
    /// <returns>The packed files, in central-directory order.
    /// <para>打包的文件，按中央目录顺序。</para></returns>
    /// <exception cref="ArgumentOutOfRangeException"><paramref name="expectedLength"/> is zero or negative.
    /// <para><paramref name="expectedLength"/> 为零或负数。</para></exception>
    /// <exception cref="InvalidDataException">The frame is not a zstd frame of the declared length, the archive is not
    /// a readable ZIP, an entry name is unusable, or an entry fails its CRC or declared length.
    /// <para>帧不是声明长度的 zstd 帧、归档不是可读 ZIP、条目名不可用，或条目 CRC 与声明长度不符。</para></exception>
    public static IReadOnlyList<AssetPackFile> OpenFrame(ReadOnlySpan<byte> frame, int expectedLength)
    {
        var files = new List<AssetPackFile>();
        using var archive = OpenArchive(frame, expectedLength);
        foreach (var entry in archive.Entries)
        {
            var name = ValidateEntryPath(entry.FullName);
            if (entry.Length > MaximumFileBytes)
            {
                throw new InvalidDataException(
                    $"The asset pack entry '{name}' declares {entry.Length} bytes, above {MaximumFileBytes}. "
                    + $"资源包条目 '{name}' 声明 {entry.Length} 字节，超过 {MaximumFileBytes}。");
            }

            using var source = entry.Open();
            var payload = GC.AllocateUninitializedArray<byte>(checked((int)entry.Length));
            try
            {
                source.ReadExactly(payload);
            }
            catch (EndOfStreamException error)
            {
                throw new InvalidDataException(
                    $"The asset pack entry '{name}' is shorter than its declared {entry.Length} bytes. "
                    + $"资源包条目 '{name}' 短于其声明的 {entry.Length} 字节。", error);
            }

            files.Add(new AssetPackFile(name, payload));
        }

        return files;
    }

    /// <summary>
    /// Decodes one entry of a pack frame without materializing the others.
    /// <para>解码资源包帧中的单个条目，不物化其它条目。</para>
    /// </summary>
    /// <param name="frame">Complete frame bytes, treated as untrusted input.
    /// <para>完整的帧字节，按不可信输入处理。</para></param>
    /// <param name="expectedLength">Decoded length the manifest declares for this frame.
    /// <para>清单为该帧声明的解码长度。</para></param>
    /// <param name="path">Entry name to read.<para>要读取的条目名。</para></param>
    /// <returns>The verified payload of that entry. <para>该条目已校验的负载。</para></returns>
    /// <exception cref="ArgumentNullException"><paramref name="path"/> is <see langword="null"/>.
    /// <para><paramref name="path"/> 为 <see langword="null"/>。</para></exception>
    /// <exception cref="InvalidDataException">The frame or the archive is unusable, or the entry fails its CRC or
    /// declared length. <para>帧或归档不可用，或条目 CRC 与声明长度不符。</para></exception>
    /// <exception cref="KeyNotFoundException">The pack holds no such entry.
    /// <para>资源包中没有该条目。</para></exception>
    public static byte[] ReadFile(ReadOnlySpan<byte> frame, int expectedLength, string path)
    {
        ArgumentNullException.ThrowIfNull(path);
        var name = ValidateEntryPath(path);
        using var archive = OpenArchive(frame, expectedLength);
        var entry = archive.GetEntry(name)
            ?? throw new KeyNotFoundException(
                $"The asset pack holds no entry '{name}'. 资源包中没有条目 '{name}'。");
        if (entry.Length > MaximumFileBytes)
        {
            throw new InvalidDataException(
                $"The asset pack entry '{name}' declares {entry.Length} bytes, above {MaximumFileBytes}. "
                + $"资源包条目 '{name}' 声明 {entry.Length} 字节，超过 {MaximumFileBytes}。");
        }

        using var source = entry.Open();
        var payload = GC.AllocateUninitializedArray<byte>(checked((int)entry.Length));
        try
        {
            source.ReadExactly(payload);
        }
        catch (EndOfStreamException error)
        {
            throw new InvalidDataException(
                $"The asset pack entry '{name}' is shorter than its declared {entry.Length} bytes. "
                + $"资源包条目 '{name}' 短于其声明的 {entry.Length} 字节。", error);
        }

        return payload;
    }

    /// <summary>
    /// Extracts every entry of a pack frame into an existing directory, writing each file through a same-directory
    /// temporary file before an atomic replace. <para>把资源包帧的每个条目抽取到已存在的目录，每个文件先写同目录临时文件
    /// 再原子替换。</para>
    /// </summary>
    /// <param name="frame">Complete frame bytes, treated as untrusted input.
    /// <para>完整的帧字节，按不可信输入处理。</para></param>
    /// <param name="expectedLength">Decoded length the manifest declares for this frame.
    /// <para>清单为该帧声明的解码长度。</para></param>
    /// <param name="destinationDirectory">Directory that receives the files; it must already exist.
    /// <para>接收文件的目录；必须已存在。</para></param>
    /// <param name="cancellationToken">Cancels the loop between entries. <para>在条目之间取消循环。</para></param>
    /// <returns>The written entry names, in central-directory order.
    /// <para>已写入的条目名，按中央目录顺序。</para></returns>
    /// <exception cref="ArgumentException"><paramref name="destinationDirectory"/> is empty or white space.
    /// <para><paramref name="destinationDirectory"/> 为空或空白。</para></exception>
    /// <exception cref="DirectoryNotFoundException"><paramref name="destinationDirectory"/> does not exist.
    /// <para><paramref name="destinationDirectory"/> 不存在。</para></exception>
    /// <exception cref="InvalidDataException">The frame or an entry is unusable.
    /// <para>帧或某个条目不可用。</para></exception>
    /// <exception cref="OperationCanceledException"><paramref name="cancellationToken"/> was cancelled.
    /// <para><paramref name="cancellationToken"/> 被取消。</para></exception>
    public static IReadOnlyList<string> ExtractFrame(ReadOnlySpan<byte> frame, int expectedLength,
        string destinationDirectory, CancellationToken cancellationToken = default)
    {
        ArgumentException.ThrowIfNullOrWhiteSpace(destinationDirectory);
        if (!Directory.Exists(destinationDirectory))
        {
            throw new DirectoryNotFoundException(
                $"The asset destination '{destinationDirectory}' does not exist. 资源目标目录 '{destinationDirectory}' 不存在。");
        }

        var names = new List<string>();
        using var archive = OpenArchive(frame, expectedLength);
        foreach (var entry in archive.Entries)
        {
            cancellationToken.ThrowIfCancellationRequested();
            var name = ValidateEntryPath(entry.FullName);
            var target = Path.Combine(destinationDirectory, name.Replace('/', Path.DirectorySeparatorChar));
            Directory.CreateDirectory(Path.GetDirectoryName(target)!);
            var temporary = target + ".tmp";
            try
            {
                using (var source = entry.Open())
                using (var destination = new FileStream(temporary, FileMode.Create, FileAccess.Write, FileShare.None))
                {
                    source.CopyTo(destination);
                }

                File.Move(temporary, target, overwrite: true);
            }
            finally
            {
                if (File.Exists(temporary))
                {
                    File.Delete(temporary);
                }
            }

            names.Add(name);
        }

        return names;
    }

    internal static ZipArchive OpenArchive(ReadOnlySpan<byte> frame, int expectedLength)
    {
        ArgumentOutOfRangeException.ThrowIfNegativeOrZero(expectedLength);
        byte[] archive;
        try
        {
            archive = ZstdBlockCodec.Decompress(frame, expectedLength);
        }
        catch (CompressionException error)
        {
            throw new InvalidDataException(
                $"The asset pack frame is not a zstd frame that decodes to {expectedLength} bytes. "
                + $"资源包帧不是可解出 {expectedLength} 字节的 zstd 帧。", error);
        }

        try
        {
            return new ZipArchive(new MemoryStream(archive, writable: false), ZipArchiveMode.Read, leaveOpen: false);
        }
        catch (InvalidDataException error)
        {
            throw new InvalidDataException("The asset pack frame does not hold a readable ZIP archive.", error);
        }
    }

    private static byte[] WriteArchive(IReadOnlyList<AssetPackFile> files)
    {
        var buffer = new MemoryStream();
        try
        {
            using (var archive = new ZipArchive(buffer, ZipArchiveMode.Create, leaveOpen: true))
            {
                foreach (var file in files)
                {
                    var entry = archive.CreateEntry(ValidateEntryPath(file.Path), CompressionLevel.NoCompression);
                    entry.LastWriteTime = s_packTimestamp;
                    using var destination = entry.Open();
                    destination.Write(file.Payload, 0, file.Payload.Length);
                }
            }

            if (buffer.Length > MaximumFrameBytes)
            {
                throw new InvalidDataException(
                    $"The asset pack archive declares {buffer.Length} bytes, above {MaximumFrameBytes}. "
                    + $"资源包归档声明 {buffer.Length} 字节，超过 {MaximumFrameBytes}。");
            }

            return buffer.ToArray();
        }
        finally
        {
            buffer.Dispose();
        }
    }

    private static readonly DateTimeOffset s_packTimestamp = new(2000, 1, 1, 0, 0, 0, TimeSpan.Zero);

    internal static string ValidateEntryPath(string path)
    {
        ArgumentException.ThrowIfNullOrWhiteSpace(path);
        var normalized = path.Replace('\\', '/');
        if (normalized.Contains(':'))
        {
            throw new ArgumentException(
                "An asset pack entry name cannot contain a drive letter or stream separator, and must be a relative "
                + "path with no empty, '.' or '..' segment.", nameof(path));
        }

        if (normalized[0] == '/')
        {
            throw new ArgumentException(
                "An asset pack entry name must be relative and cannot contain empty, '.' or '..' segments.", nameof(path));
        }

        var source = normalized.AsSpan();
        foreach (var range in source.Split('/'))
        {
            var segment = source[range];
            if (segment.IsEmpty || segment.SequenceEqual(".") || segment.SequenceEqual(".."))
            {
                throw new ArgumentException(
                    "An asset pack entry name must be relative and cannot contain empty, '.' or '..' segments.",
                    nameof(path));
            }

            if (segment.Length > 128)
            {
                throw new ArgumentException(
                    $"An asset pack entry segment is {segment.Length} characters long, above 128. "
                    + $"资源包条目名的某一段长 {segment.Length} 个字符，超过 128。", nameof(path));
            }

            foreach (var character in segment)
            {
                if (char.IsControl(character) || character is '/' or '\\' or ':' or '\0')
                {
                    throw new ArgumentException(
                        "An asset pack entry name cannot contain control characters.", nameof(path));
                }
            }
        }

        return normalized;
    }
}