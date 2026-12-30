namespace UotanStudio.Firmware.Formats.UpdateApp;

/// <summary>
/// Package-authorization unlock code recovered from an <c>update.app</c> entry header signature, together with the
/// absolute stream offset of that signature.
/// <para>从 <c>update.app</c> 条目头部签名处恢复出的包授权解锁码，以及该签名在流中的绝对偏移。</para>
/// </summary>
public sealed class UpdateAppUnlockCode
{
    /// <summary>The eight raw bytes stored twelve bytes after the matched entry signature.
    /// <para>匹配到的条目签名之后 12 字节处存储的 8 个原始字节。</para></summary>
    /// <value>Always eight bytes; the value is a fresh copy, never a view over an internal buffer.
    /// <para>始终为 8 字节；返回值是新副本，不是内部缓冲区的视图。</para></value>
    public required byte[] Code { get; init; }

    /// <summary>The offset of the first byte of the matched <c>55 AA 5A A5</c> signature.
    /// <para>匹配到的 <c>55 AA 5A A5</c> 签名首字节的偏移。</para></summary>
    /// <value>For a seekable stream, the absolute position from the stream origin; for a non-seekable stream, the
    /// number of bytes from the position where the scan started. <para>可寻址流中为相对流起点的绝对位置；
    /// 不可寻址流中为相对开始扫描位置的字节数。</para></value>
    public required long HeaderOffset { get; init; }
}

/// <summary>
/// Bounded streaming locator for the package-authorization unlock code of an <c>update.app</c> container. It scans
/// forward from the current stream position for a <c>55 AA 5A A5</c> entry signature and reads the eight ASCII bytes
/// stored twelve bytes after that signature; a signature only qualifies when those eight bytes contain an adjacent,
/// case-insensitive <c>hw</c> pair.
/// <para>有界的流式定位器，用于读取 <c>update.app</c> 容器的包授权解锁码。它从当前流位置向前扫描
/// <c>55 AA 5A A5</c> 条目签名，并读取签名后 12 字节处的 8 个 ASCII 字节；仅当这 8 字节包含相邻且不区分大小写的
/// <c>hw</c> 字节对时，该签名才算命中。</para>
/// </summary>
public static class UpdateAppUnlockCodeReader
{
    /// <summary>The length in bytes of the unlock-code field. <para>解锁码字段的字节长度。</para></summary>
    public const int CodeLength = 8;

    /// <summary>The distance in bytes from an entry signature to the unlock-code field.
    /// <para>条目签名到解锁码字段之间的字节距离。</para></summary>
    public const int CodeOffset = 12;

    /// <summary>The default upper bound on bytes scanned from the starting position, 64 MiB.
    /// <para>从起始位置起扫描字节数的默认上限，即 64 MiB。</para></summary>
    public const long DefaultMaximumScanBytes = 64L * 1024 * 1024;

    /// <summary>The default upper bound on entry-signature candidates inspected during one scan, 4096.
    /// <para>单次扫描检查的条目签名候选数量默认上限，即 4096。</para></summary>
    public const int DefaultMaximumCandidates = 4096;

    private const int ScanChunkSize = 64 * 1024;
    private const int RequiredWindow = CodeOffset + CodeLength;
    private const int RetainedBytes = RequiredWindow - 1;

    /// <summary>
    /// Searches a container at a file path for the unlock code using the default scan bounds.
    /// <para>使用默认扫描限制在文件路径处搜索容器的解锁码。</para>
    /// </summary>
    /// <param name="sourcePath">Read-only container path; a missing file yields <see langword="null"/>.
    /// <para>只读容器路径；文件不存在时返回 <see langword="null"/>。</para></param>
    /// <param name="cancellationToken">Cancels before opening and between read chunks.
    /// <para>在打开前与读取分块之间取消。</para></param>
    /// <returns>The matched unlock code and signature offset, or <see langword="null"/> when the file is missing or no
    /// qualifying signature appears within the scan bounds. <para>匹配到的解锁码与签名偏移；文件不存在或扫描限制内
    /// 未出现符合条件的签名时返回 <see langword="null"/>。</para></returns>
    /// <exception cref="ArgumentException"><paramref name="sourcePath"/> is null, empty or whitespace.
    /// <para><paramref name="sourcePath"/> 为 null、空或空白。</para></exception>
    /// <exception cref="OperationCanceledException"><paramref name="cancellationToken"/> is signaled.
    /// <para><paramref name="cancellationToken"/> 被触发。</para></exception>
    /// <exception cref="IOException">The file cannot be opened or read.
    /// <para>文件无法打开或读取。</para></exception>
    public static UpdateAppUnlockCode? Find(string sourcePath, CancellationToken cancellationToken = default)
        => Find(sourcePath, DefaultMaximumScanBytes, DefaultMaximumCandidates, cancellationToken);

    /// <summary>
    /// Searches a container at a file path for the unlock code using explicit scan bounds.
    /// <para>使用显式扫描限制在文件路径处搜索容器的解锁码。</para>
    /// </summary>
    /// <param name="sourcePath">Read-only container path; a missing file yields <see langword="null"/>.
    /// <para>只读容器路径；文件不存在时返回 <see langword="null"/>。</para></param>
    /// <param name="maximumScanBytes">Non-negative upper bound on bytes inspected from the start of the file; a candidate
    /// must lie entirely inside this window. <para>从文件开头起检查字节数的非负上限；候选必须完全位于该窗口内。</para></param>
    /// <param name="maximumCandidates">Non-negative upper bound on entry-signature candidates inspected before the scan
    /// stops and reports <see langword="null"/>. <para>扫描停止并报告 <see langword="null"/> 前可检查的条目签名候选数的非负上限。</para></param>
    /// <param name="cancellationToken">Cancels before opening and between read chunks.
    /// <para>在打开前与读取分块之间取消。</para></param>
    /// <returns>The matched unlock code and file offset, or <see langword="null"/> when no qualifying signature appears
    /// within both bounds. <para>匹配到的解锁码与文件偏移；两个限制内均未出现符合条件的签名时返回
    /// <see langword="null"/>。</para></returns>
    /// <exception cref="ArgumentException"><paramref name="sourcePath"/> is null, empty or whitespace.
    /// <para><paramref name="sourcePath"/> 为 null、空或空白。</para></exception>
    /// <exception cref="ArgumentOutOfRangeException"><paramref name="maximumScanBytes"/> or
    /// <paramref name="maximumCandidates"/> is negative. <para><paramref name="maximumScanBytes"/> 或
    /// <paramref name="maximumCandidates"/> 为负数。</para></exception>
    /// <exception cref="OperationCanceledException"><paramref name="cancellationToken"/> is signaled.
    /// <para><paramref name="cancellationToken"/> 被触发。</para></exception>
    /// <exception cref="IOException">The file cannot be opened or read.
    /// <para>文件无法打开或读取。</para></exception>
    public static UpdateAppUnlockCode? Find(string sourcePath, long maximumScanBytes, int maximumCandidates,
        CancellationToken cancellationToken = default)
    {
        ArgumentException.ThrowIfNullOrWhiteSpace(sourcePath);
        ArgumentOutOfRangeException.ThrowIfNegative(maximumScanBytes);
        ArgumentOutOfRangeException.ThrowIfNegative(maximumCandidates);
        cancellationToken.ThrowIfCancellationRequested();
        if (!File.Exists(sourcePath))
            return null;
        using var stream = new FileStream(sourcePath, FileMode.Open, FileAccess.Read, FileShare.Read,
            ScanChunkSize, FileOptions.SequentialScan);
        return Find(stream, maximumScanBytes, maximumCandidates, cancellationToken);
    }

    /// <summary>
    /// Searches a readable stream for the unlock code using the default scan bounds, starting at the current position.
    /// <para>从当前流位置开始使用默认扫描限制搜索可读流的解锁码。</para>
    /// </summary>
    /// <param name="source">Readable stream; it is consumed forward and never buffered in full. The stream is left
    /// positioned after the read chunk that contained the match. <para>可读流；只向前消费，不会被完整缓冲。
    /// 流位置停在包含匹配结果的读取分块之后。</para></param>
    /// <param name="cancellationToken">Cancels before each chunk and before each candidate inspection.
    /// <para>在每个分块读取前与每次候选检查前取消。</para></param>
    /// <returns>The matched unlock code and signature offset, or <see langword="null"/> when the stream ends or the
    /// bounds are exhausted. <para>匹配到的解锁码与签名偏移；流结束或达到限制时返回 <see langword="null"/>。</para></returns>
    /// <exception cref="ArgumentNullException"><paramref name="source"/> is <see langword="null"/>.
    /// <para><paramref name="source"/> 为 <see langword="null"/>。</para></exception>
    /// <exception cref="ArgumentException"><paramref name="source"/> is not readable.
    /// <para><paramref name="source"/> 不可读。</para></exception>
    /// <exception cref="OperationCanceledException"><paramref name="cancellationToken"/> is signaled.
    /// <para><paramref name="cancellationToken"/> 被触发。</para></exception>
    /// <exception cref="IOException">The stream cannot be read. <para>无法读取流。</para></exception>
    public static UpdateAppUnlockCode? Find(Stream source, CancellationToken cancellationToken = default)
        => Find(source, DefaultMaximumScanBytes, DefaultMaximumCandidates, cancellationToken);

    /// <summary>
    /// Searches a readable stream for the unlock code using explicit scan bounds, starting at the current position.
    /// <para>从当前流位置开始使用显式扫描限制搜索可读流的解锁码。</para>
    /// </summary>
    /// <param name="source">Readable stream; it is consumed forward and never buffered in full. The stream is left
    /// positioned after the read chunk that contained the match. <para>可读流；只向前消费，不会被完整缓冲。
    /// 流位置停在包含匹配结果的读取分块之后。</para></param>
    /// <param name="maximumScanBytes">Non-negative upper bound on bytes inspected from the starting position; a
    /// candidate must lie entirely inside this window. <para>从起始位置起检查字节数的非负上限；候选必须完全位于该窗口内。</para></param>
    /// <param name="maximumCandidates">Non-negative upper bound on entry-signature candidates inspected before the scan
    /// stops and reports <see langword="null"/>. <para>扫描停止并报告 <see langword="null"/> 前可检查的条目签名候选数的非负上限。</para></param>
    /// <param name="cancellationToken">Cancels before each chunk and before each candidate inspection.
    /// <para>在每个分块读取前与每次候选检查前取消。</para></param>
    /// <returns>The matched unlock code and signature offset, or <see langword="null"/> when the stream ends or the
    /// bounds are exhausted. <para>匹配到的解锁码与签名偏移；流结束或达到限制时返回 <see langword="null"/>。</para></returns>
    /// <exception cref="ArgumentNullException"><paramref name="source"/> is <see langword="null"/>.
    /// <para><paramref name="source"/> 为 <see langword="null"/>。</para></exception>
    /// <exception cref="ArgumentException"><paramref name="source"/> is not readable.
    /// <para><paramref name="source"/> 不可读。</para></exception>
    /// <exception cref="ArgumentOutOfRangeException"><paramref name="maximumScanBytes"/> or
    /// <paramref name="maximumCandidates"/> is negative. <para><paramref name="maximumScanBytes"/> 或
    /// <paramref name="maximumCandidates"/> 为负数。</para></exception>
    /// <exception cref="OperationCanceledException"><paramref name="cancellationToken"/> is signaled.
    /// <para><paramref name="cancellationToken"/> 被触发。</para></exception>
    /// <exception cref="IOException">The stream cannot be read. <para>无法读取流。</para></exception>
    public static UpdateAppUnlockCode? Find(Stream source, long maximumScanBytes, int maximumCandidates,
        CancellationToken cancellationToken = default)
    {
        ArgumentNullException.ThrowIfNull(source);
        if (!source.CanRead)
            throw new ArgumentException("The UPDATE.APP source stream must be readable.", nameof(source));
        ArgumentOutOfRangeException.ThrowIfNegative(maximumScanBytes);
        ArgumentOutOfRangeException.ThrowIfNegative(maximumCandidates);
        cancellationToken.ThrowIfCancellationRequested();
        if (maximumScanBytes == 0 || maximumCandidates == 0)
            return null;

        var startOffset = source.CanSeek ? source.Position : 0L;
        var buffer = new byte[ScanChunkSize + RetainedBytes];
        long scanned = 0;
        long windowOffset = 0;
        var carried = 0;
        var candidateCount = 0;
        while (scanned < maximumScanBytes)
        {
            cancellationToken.ThrowIfCancellationRequested();
            var toRead = (int)Math.Min(ScanChunkSize, maximumScanBytes - scanned);
            var filled = 0;
            while (filled < toRead)
            {
                cancellationToken.ThrowIfCancellationRequested();
                var read = source.Read(buffer, carried + filled, toRead - filled);
                if (read == 0)
                    break;
                filled += read;
            }

            if (filled == 0)
                break;
            scanned += filled;
            var total = carried + filled;
            for (var index = 0; index <= total - RequiredWindow; index++)
            {
                if (!buffer.AsSpan(index, 4).SequenceEqual(UpdateAppProcessor.MagicBytes))
                    continue;
                cancellationToken.ThrowIfCancellationRequested();
                if (candidateCount >= maximumCandidates)
                    return null;
                candidateCount++;
                var code = buffer.AsSpan(index + CodeOffset, CodeLength);
                if (!ContainsHuaweiMarker(code))
                    continue;
                return new UpdateAppUnlockCode
                {
                    Code = code.ToArray(),
                    HeaderOffset = startOffset + windowOffset + index
                };
            }

            var keep = Math.Min(total, RetainedBytes);
            Buffer.BlockCopy(buffer, total - keep, buffer, 0, keep);
            windowOffset += total - keep;
            carried = keep;
            if (filled < toRead)
                break;
        }

        return null;
    }

    private static bool ContainsHuaweiMarker(ReadOnlySpan<byte> code)
    {
        for (var index = 0; index + 1 < code.Length; index++)
        {
            var first = code[index];
            var second = code[index + 1];
            if ((first == (byte)'h' || first == (byte)'H') && (second == (byte)'w' || second == (byte)'W'))
                return true;
        }

        return false;
    }
}