using System.IO.Compression;

namespace UotanStudio.Compress.Application.Packs;

/// <summary>
/// An open asset pack: the ZIP archive a pack frame decodes to, kept in memory so several entries can be read from
/// one decompression. <para>已打开的资源包：资源包帧解出的 ZIP 归档，常驻内存，使多次读取条目只需一次解压。</para>
/// </summary>
/// <remarks>
/// Opening verifies that the frame decodes to exactly the length the manifest declares before the archive is parsed,
/// and every entry keeps its ZIP CRC and declared length, so a truncated or hand-edited pack fails on read instead of
/// yielding wrong bytes. An instance is read-only and safe to use from several threads; disposing it releases the
/// decoded archive. <para>打开时先确认帧解出的长度与清单声明完全一致，再解析归档；每个条目仍带自己的 ZIP CRC 与声明
/// 长度，因此被截断或被手改的包会在读取时失败，而不是交出错误字节。实例只读且可跨线程使用；释放它会释放已解码的归档。</para>
/// </remarks>
public sealed class AssetPackReader : IDisposable
{
    private readonly ZipArchive _archive;
    private readonly Dictionary<string, ZipArchiveEntry> _entries;
    private bool _disposed;

    private AssetPackReader(ZipArchive archive, IReadOnlyList<string> paths, Dictionary<string, ZipArchiveEntry> entries)
    {
        _archive = archive;
        Paths = paths;
        _entries = entries;
    }

    /// <summary>Entry names of this pack, in central-directory order.
    /// <para>本资源包的条目名，按中央目录顺序。</para>
    /// </summary>
    public IReadOnlyList<string> Paths { get; }

    /// <summary>
    /// Opens a pack frame for repeated reads. <para>打开一个资源包帧以便重复读取。</para>
    /// </summary>
    /// <param name="frame">Complete frame bytes, treated as untrusted input.
    /// <para>完整的帧字节，按不可信输入处理。</para></param>
    /// <param name="expectedLength">Decoded length the manifest declares for this frame, which is the size of the ZIP
    /// archive inside it. <para>清单为该帧声明的解码长度，即其内部 ZIP 归档的大小。</para></param>
    /// <returns>The open reader; dispose it to release the decoded archive.
    /// <para>已打开的读取器；释放它可释放已解码的归档。</para></returns>
    /// <exception cref="ArgumentOutOfRangeException"><paramref name="expectedLength"/> is zero or negative.
    /// <para><paramref name="expectedLength"/> 为零或负数。</para></exception>
    /// <exception cref="InvalidDataException">The frame is not a zstd frame of that length, the archive is unreadable,
    /// an entry name is unusable, or two entries share a name.
    /// <para>帧不是该长度的 zstd 帧、归档不可读、条目名不可用，或两个条目同名。</para></exception>
    public static AssetPackReader Open(ReadOnlySpan<byte> frame, int expectedLength)
    {
        var archive = AssetPack.OpenArchive(frame, expectedLength);
        var paths = new List<string>(archive.Entries.Count);
        var entries = new Dictionary<string, ZipArchiveEntry>(archive.Entries.Count, StringComparer.Ordinal);
        try
        {
            foreach (var entry in archive.Entries)
            {
                var name = AssetPack.ValidateEntryPath(entry.FullName);
                if (!entries.TryAdd(name, entry))
                {
                    throw new InvalidDataException(
                        $"The asset pack declares the entry '{name}' more than once. "
                        + $"资源包重复声明条目 '{name}'。");
                }

                paths.Add(name);
            }

            return new AssetPackReader(archive, paths, entries);
        }
        catch
        {
            archive.Dispose();
            throw;
        }
    }

    /// <summary>Declared byte length of one entry. <para>某个条目的声明字节长度。</para></summary>
    /// <param name="path">Entry name inside the pack. <para>资源包内的条目名。</para></param>
    /// <returns>The declared uncompressed length of that entry.
    /// <para>该条目的声明解压长度。</para></returns>
    /// <exception cref="KeyNotFoundException">The pack holds no such entry.
    /// <para>资源包中没有该条目。</para></exception>
    public long GetLength(string path) => Entry(path).Length;

    /// <summary>Reads one entry into a fresh array after the ZIP checks its CRC.
    /// <para>在 ZIP 校验其 CRC 后把一个条目读入新数组。</para>
    /// </summary>
    /// <param name="path">Entry name inside the pack. <para>资源包内的条目名。</para></param>
    /// <returns>The verified payload; callers own the array. <para>已校验的负载；数组由调用方持有。</para></returns>
    /// <exception cref="KeyNotFoundException">The pack holds no such entry.
    /// <para>资源包中没有该条目。</para></exception>
    /// <exception cref="InvalidDataException">The entry is larger than a pack entry may be, or it is shorter than the
    /// length it declares. <para>条目大于资源包条目允许的大小，或短于其声明长度。</para></exception>
    public byte[] ReadFile(string path)
    {
        ObjectDisposedException.ThrowIf(_disposed, this);
        var entry = Entry(path);
        if (entry.Length > AssetPack.MaximumFileBytes)
        {
            throw new InvalidDataException(
                $"The asset pack entry '{entry.FullName}' declares {entry.Length} bytes, above {AssetPack.MaximumFileBytes}. "
                + $"资源包条目 '{entry.FullName}' 声明 {entry.Length} 字节，超过 {AssetPack.MaximumFileBytes}。");
        }

        using var source = entry.Open();
        var payload = GC.AllocateUninitializedArray<byte>(checked((int)entry.Length));
        try
        {
            source.ReadExactly(payload);
            return payload;
        }
        catch (EndOfStreamException error)
        {
            throw new InvalidDataException(
                $"The asset pack entry '{entry.FullName}' is shorter than its declared {entry.Length} bytes. "
                + $"资源包条目 '{entry.FullName}' 短于其声明的 {entry.Length} 字节。", error);
        }
    }

    /// <summary>Copies one entry to a destination stream while the ZIP verifies its CRC.
    /// <para>在 ZIP 校验 CRC 的同时把一个条目复制到目标流。</para>
    /// </summary>
    /// <param name="path">Entry name inside the pack. <para>资源包内的条目名。</para></param>
    /// <param name="destination">Writable target receiving the entry bytes; it is neither flushed nor closed.
    /// <para>接收条目字节的可写目标；不会被刷新，也不会被关闭。</para></param>
    /// <exception cref="ArgumentNullException"><paramref name="destination"/> is <see langword="null"/>.
    /// <para><paramref name="destination"/> 为 <see langword="null"/>。</para></exception>
    /// <exception cref="KeyNotFoundException">The pack holds no such entry.
    /// <para>资源包中没有该条目。</para></exception>
    /// <exception cref="InvalidDataException">The entry produces more bytes than it declares.
    /// <para>条目产出的字节多于其声明值。</para></exception>
    public void CopyTo(string path, Stream destination)
    {
        ArgumentNullException.ThrowIfNull(destination);
        ObjectDisposedException.ThrowIf(_disposed, this);
        var entry = Entry(path);
        using var source = entry.Open();
        var before = 0L;
        var buffer = new byte[81920];
        while (true)
        {
            var read = source.Read(buffer, 0, buffer.Length);
            if (read == 0)
            {
                break;
            }

            before += read;
            if (before > entry.Length)
            {
                throw new InvalidDataException(
                    $"The asset pack entry '{entry.FullName}' produced more bytes than its declared {entry.Length}. "
                    + $"资源包条目 '{entry.FullName}' 产出的字节多于其声明的 {entry.Length}。");
            }

            destination.Write(buffer, 0, read);
        }
    }

    /// <summary>Releases the decoded archive. <para>释放已解码的归档。</para></summary>
    public void Dispose()
    {
        if (_disposed)
        {
            return;
        }

        _disposed = true;
        _archive.Dispose();
    }

    private ZipArchiveEntry Entry(string path)
    {
        ArgumentNullException.ThrowIfNull(path);
        ObjectDisposedException.ThrowIf(_disposed, this);
        return _entries.TryGetValue(path, out var entry)
            ? entry
            : throw new KeyNotFoundException(
                $"The asset pack holds no entry '{path}'. 资源包中没有条目 '{path}'。");
    }
}