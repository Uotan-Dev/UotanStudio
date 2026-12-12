namespace UotanStudio.Comm.Protocols.Ftdi;

/// <summary>
/// The result of reading one configuration area: the bytes exactly as the chip holds them, the decoded
/// field view, the chip it came from and whether the stored checksum matches.
/// <para>读取一个配置区的结果：芯片中所存字节原样、解码后的字段视图、来源芯片，以及存储的校验和是否匹配。</para>
/// </summary>
public sealed record FtdiEepromImage
{
    /// <summary>The descriptor of the chip this image was read from. <para>本镜像来源芯片的描述。</para></summary>
    public required FtdiDeviceDescriptor Device { get; init; }

    /// <summary>The chip layout this image was decoded against. <para>解码本镜像所用的芯片布局。</para></summary>
    public required FtdiChipInfo ChipInfo { get; init; }

    /// <summary>The raw area bytes, in chip order. <para>芯片顺序的原始区域字节。</para></summary>
    public required IReadOnlyList<byte> Bytes { get; init; }

    /// <summary>The decoded field view. <para>解码后的字段视图。</para></summary>
    public required FtdiEepromConfiguration Configuration { get; init; }

    /// <summary>Whether the stored checksum matches the one the chip would compute.
    /// <para>存储的校验和是否与芯片会计算出的值一致。</para></summary>
    public required bool ChecksumValid { get; init; }

    /// <summary>The read timestamp shown by the configuration window. <para>配置窗口显示的读取时刻。</para></summary>
    public required DateTimeOffset ReadAt { get; init; }
}

/// <summary>
/// The outcome of writing one configuration area, which reports what actually landed rather than what
/// was attempted: the written bytes are read back and compared before the result claims success.
/// <para>写入一个配置区的结果。它报告实际落地的内容而不是尝试的内容：写入后会把字节读回比对，之后结果才
/// 会声明成功。</para>
/// </summary>
public sealed record FtdiEepromWriteResult
{
    /// <summary>Whether the chip now holds exactly the requested bytes. <para>芯片当前是否恰好持有请求的字节。</para></summary>
    public required bool Verified { get; init; }

    /// <summary>The number of bytes written. <para>写入的字节数。</para></summary>
    public required int ByteCount { get; init; }

    /// <summary>The offset of the first mismatch, or <see langword="null"/> when none was found.
    /// <para>首个不一致处的偏移；未发现不一致时为 <see langword="null"/>。</para></summary>
    public int? MismatchOffset { get; init; }

    /// <summary>The value read back at the mismatch offset. <para>在不一致偏移处读回的值。</para></summary>
    public byte? MismatchActual { get; init; }

    /// <summary>The value written at the mismatch offset. <para>在不一致偏移处写入的值。</para></summary>
    public byte? MismatchExpected { get; init; }
}