namespace UotanStudio.Comm.Protocols.Dfu;

/// <summary>
/// Bounds and defaults for one USB DFU device session.
/// <para>单个 USB DFU 设备会话的边界与默认值。</para>
/// </summary>
public sealed class DfuSessionOptions
{
    /// <summary>Gets or sets the interface number used as <c>wIndex</c>; <see langword="null"/> resolves it from the USB device metadata.
    /// <para>获取或设置作为 <c>wIndex</c> 使用的接口号；<see langword="null"/> 表示从 USB 设备元数据解析。</para></summary>
    public byte? InterfaceNumber { get; set; }

    /// <summary>Gets or sets an explicit transfer size in bytes; <see langword="null"/> uses the functional descriptor, then 4096.
    /// <para>获取或设置显式传输大小（字节）；<see langword="null"/> 使用功能描述符，再回退到 4096。</para></summary>
    public int? TransferSize { get; set; }

    /// <summary>Gets or sets the timeout of one control request in milliseconds; must be positive.
    /// <para>获取或设置单次控制请求的超时（毫秒）；必须为正。</para></summary>
    public int RequestTimeoutMilliseconds { get; set; } = DfuConstants.DefaultRequestTimeoutMilliseconds;

    /// <summary>Gets or sets the maximum number of status polls one wait operation performs; must be positive.
    /// <para>获取或设置单次等待操作执行的状态轮询上限；必须为正。</para></summary>
    public int MaximumPollAttempts { get; set; } = DfuConstants.DefaultMaximumPollAttempts;

    /// <summary>Gets or sets the cap on one <c>bwPollTimeout</c> delay in milliseconds; must be positive.
    /// <para>获取或设置单次 <c>bwPollTimeout</c> 延迟上限（毫秒）；必须为正。</para></summary>
    public int MaximumPollTimeoutMilliseconds { get; set; } = DfuConstants.DefaultMaximumPollTimeoutMilliseconds;

    /// <summary>Gets or sets the pause between manifestation status polls when the device reports a zero poll timeout; may be zero.
    /// <para>获取或设置设备报告零轮询超时时，manifestation 状态轮询之间的暂停（毫秒）；可以为零。</para></summary>
    public int ManifestRetryDelayMilliseconds { get; set; } = DfuConstants.DefaultManifestRetryDelayMilliseconds;

    /// <summary>Gets or sets the largest byte count one upload call may buffer; must be positive.
    /// <para>获取或设置单次上传调用可缓冲的最大字节数；必须为正。</para></summary>
    public int MaximumTransferLength { get; set; } = DfuConstants.DefaultMaximumTransferLength;

    /// <summary>Gets or sets whether opening reads the functional descriptor through <c>GET_DESCRIPTOR</c> (type 0x21).
    /// <para>获取或设置打开会话时是否经 <c>GET_DESCRIPTOR</c>（类型 0x21）读取功能描述符。</para></summary>
    public bool ReadFunctionalDescriptor { get; set; } = true;

    internal DfuSessionOptions Clone() => (DfuSessionOptions)MemberwiseClone();

    internal void Validate()
    {
        if (TransferSize is < 1 or > DfuConstants.MaximumTransferSize)
        {
            throw new ArgumentOutOfRangeException(nameof(TransferSize),
                $"The DFU transfer size must be between 1 and {DfuConstants.MaximumTransferSize} bytes.");
        }

        if (RequestTimeoutMilliseconds <= 0)
        {
            throw new ArgumentOutOfRangeException(nameof(RequestTimeoutMilliseconds), "The DFU request timeout must be positive.");
        }

        if (MaximumPollAttempts <= 0)
        {
            throw new ArgumentOutOfRangeException(nameof(MaximumPollAttempts), "The DFU status poll limit must be positive.");
        }

        if (MaximumPollTimeoutMilliseconds <= 0)
        {
            throw new ArgumentOutOfRangeException(nameof(MaximumPollTimeoutMilliseconds), "The DFU poll timeout cap must be positive.");
        }

        if (ManifestRetryDelayMilliseconds < 0)
        {
            throw new ArgumentOutOfRangeException(nameof(ManifestRetryDelayMilliseconds), "The DFU manifestation retry delay must not be negative.");
        }

        if (MaximumTransferLength <= 0)
        {
            throw new ArgumentOutOfRangeException(nameof(MaximumTransferLength), "The DFU upload length limit must be positive.");
        }
    }
}

/// <summary>
/// Scope of one DfuSe binary download: whether pages are erased first and the page granularity used for erasing.
/// <para>一次 DfuSe 二进制下载的范围：是否先擦除页，以及擦除使用的页粒度。</para>
/// </summary>
public sealed class DfuSeDownloadOptions
{
    /// <summary>Gets or sets the flash page size in bytes; must be a non-zero power of two when <see cref="ErasePages"/> is set.
    /// <para>获取或设置闪存页大小（字节）；<see cref="ErasePages"/> 为真时必须是非零的 2 的幂。</para></summary>
    public uint PageSize { get; set; }

    /// <summary>Gets or sets whether each page touched by the payload is erased before it is written; the default is <see langword="true"/>.
    /// <para>获取或设置是否在写入前擦除负载触及的每一页；默认为 <see langword="true"/>。</para></summary>
    public bool ErasePages { get; set; } = true;

    internal void Validate()
    {
        if (ErasePages && (PageSize == 0 || (PageSize & (PageSize - 1)) != 0))
        {
            throw new ArgumentOutOfRangeException(nameof(PageSize), "The DfuSe page size must be a non-zero power of two when pages are erased.");
        }
    }
}