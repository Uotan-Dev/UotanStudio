namespace UotanStudio.Firmware.Formats.UpdateApp;

/// <summary>
/// Normalizes an <c>update.app</c> entry header into the form used by USB firmware-update transfers: the two header
/// CRC bytes at offsets 92 and 93 are zeroed when present and one trailing zero byte is appended. The source header
/// is never modified.
/// <para>把 <c>update.app</c> 条目头规范化为 USB 固件更新传输使用的形式：存在时清零偏移 92 与 93 处的头部 CRC
/// 字节，并在末尾追加一个 0 字节。源头部不会被修改。</para>
/// </summary>
public static class UpdateAppUsbHeader
{
    private const int HeaderCrcOffset = 92;
    private const int MinimumZeroedLength = 94;

    /// <summary>
    /// Creates a normalized copy of raw entry header bytes.
    /// <para>创建原始条目头字节的规范化副本。</para>
    /// </summary>
    /// <param name="header">Non-empty raw entry header bytes; passed as a span so the source array is not mutated.
    /// <para>非空的原始条目头字节；以跨度接收，因此源数组不会被修改。</para></param>
    /// <returns>A new array holding the input bytes unchanged, with offsets 92 and 93 zeroed when the input is at least
    /// 94 bytes long, plus one trailing zero byte. <para>新数组包含未改动（除下述清零外）的输入字节，
    /// 输入至少 94 字节时偏移 92 与 93 被清零，并在末尾追加一个 0 字节。</para></returns>
    /// <exception cref="ArgumentException"><paramref name="header"/> is empty.
    /// <para><paramref name="header"/> 为空。</para></exception>
    public static byte[] Normalize(ReadOnlySpan<byte> header)
    {
        if (header.IsEmpty)
            throw new ArgumentException("The UPDATE.APP entry header must not be empty.", nameof(header));
        var result = new byte[header.Length + 1];
        header.CopyTo(result);
        if (header.Length >= MinimumZeroedLength)
        {
            result[HeaderCrcOffset] = 0;
            result[HeaderCrcOffset + 1] = 0;
        }

        return result;
    }

    /// <summary>
    /// Creates a normalized copy of a captured raw entry header.
    /// <para>创建已捕获原始条目头的规范化副本。</para>
    /// </summary>
    /// <param name="entry">Captured entry whose <see cref="UpdateAppRawEntry.HeaderBytes"/> are normalized.
    /// <para>待规范化的已捕获条目，其 <see cref="UpdateAppRawEntry.HeaderBytes"/> 被处理。</para></param>
    /// <returns>The normalized header bytes produced by <see cref="Normalize(ReadOnlySpan{byte})"/>.
    /// <para>由 <see cref="Normalize(ReadOnlySpan{byte})"/> 产生的规范化头部字节。</para></returns>
    /// <exception cref="ArgumentNullException"><paramref name="entry"/> is <see langword="null"/>.
    /// <para><paramref name="entry"/> 为 <see langword="null"/>。</para></exception>
    /// <exception cref="ArgumentException">The captured header is empty. <para>已捕获的头部为空。</para></exception>
    public static byte[] Normalize(UpdateAppRawEntry entry)
    {
        ArgumentNullException.ThrowIfNull(entry);
        return Normalize(entry.HeaderBytes);
    }
}