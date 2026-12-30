namespace UotanStudio.Comm.Protocols.HisiUpdate;

/// <summary>
/// Bounds, delays and reference timing defaults for one HiSilicon USB Update session. Values are validated when the
/// session is constructed and copied so later mutation of this instance has no effect.
/// <para>单个麒麟 USB Update 会话的边界、延迟与参考时序默认值。取值在构造会话时校验并复制，因此之后修改本实例不会影响会话。</para>
/// </summary>
public sealed class HisiUpdateSessionOptions
{
    /// <summary>Gets or sets the number of handshake attempts before the session is invalidated; 1 through 10.
    /// <para>获取或设置会话失效前的握手尝试次数；范围为 1 至 10。</para></summary>
    public int HandshakeAttempts { get; set; } = HisiUpdateConstants.HandshakeAttempts;

    /// <summary>Gets or sets the delay after a handshake write before reading its response, in milliseconds; 0 through 60000.
    /// <para>获取或设置握手写入后读取响应前的等待毫秒数；范围为 0 至 60000。</para></summary>
    public int HandshakeSettleDelayMilliseconds { get; set; } = HisiUpdateConstants.HandshakeSettleDelayMilliseconds;

    /// <summary>Gets or sets the delay between handshake attempts, in milliseconds; 0 through 60000.
    /// <para>获取或设置握手尝试之间的等待毫秒数；范围为 0 至 60000。</para></summary>
    public int HandshakeRetryDelayMilliseconds { get; set; } = HisiUpdateConstants.HandshakeRetryDelayMilliseconds;

    /// <summary>Gets or sets the total read budget of one handshake attempt, in milliseconds; 1 through 60000.
    /// <para>获取或设置单次握手尝试的总读取预算毫秒数；范围为 1 至 60000。</para></summary>
    public int HandshakeResponseTimeoutMilliseconds { get; set; } = HisiUpdateConstants.HandshakeResponseTimeoutMilliseconds;

    /// <summary>Gets or sets the delay after a successful command response before the next command, in milliseconds; 0 through 60000.
    /// <para>获取或设置命令成功响应后到下一条命令前的等待毫秒数；范围为 0 至 60000。</para></summary>
    public int CommandSettleDelayMilliseconds { get; set; } = HisiUpdateConstants.CommandSettleDelayMilliseconds;

    /// <summary>Gets or sets the timeout of one transport write request, in milliseconds; 1 through 600000.
    /// <para>获取或设置单次传输写入请求的超时毫秒数；范围为 1 至 600000。</para></summary>
    public int WriteTimeoutMilliseconds { get; set; } = HisiUpdateConstants.WriteTimeoutMilliseconds;

    /// <summary>Gets or sets the unlock command response timeout, in milliseconds; 1 through 600000.
    /// <para>获取或设置解锁命令响应超时的毫秒数；范围为 1 至 600000。</para></summary>
    public int UnlockTimeoutMilliseconds { get; set; } = HisiUpdateConstants.UnlockTimeoutMilliseconds;

    /// <summary>Gets or sets the partition header command response timeout, in milliseconds; 1 through 600000.
    /// <para>获取或设置分区头命令响应超时的毫秒数；范围为 1 至 600000。</para></summary>
    public int HeaderTimeoutMilliseconds { get; set; } = HisiUpdateConstants.HeaderTimeoutMilliseconds;

    /// <summary>Gets or sets the reboot command response timeout, in milliseconds; 1 through 600000.
    /// <para>获取或设置重启命令响应超时的毫秒数；范围为 1 至 600000。</para></summary>
    public int RebootTimeoutMilliseconds { get; set; } = HisiUpdateConstants.RebootTimeoutMilliseconds;

    /// <summary>Gets or sets the lower bound of a per-block data response timeout, in milliseconds; 1 through 600000 and not above the maximum.
    /// <para>获取或设置单块数据响应超时的下限毫秒数；范围为 1 至 600000，且不得高于上限。</para></summary>
    public int MinimumDataTimeoutMilliseconds { get; set; } = HisiUpdateConstants.MinimumDataTimeoutMilliseconds;

    /// <summary>Gets or sets the upper bound of a per-block data response timeout, in milliseconds; 1 through 600000 and not below the minimum.
    /// <para>获取或设置单块数据响应超时的上限毫秒数；范围为 1 至 600000，且不得低于下限。</para></summary>
    public int MaximumDataTimeoutMilliseconds { get; set; } = HisiUpdateConstants.MaximumDataTimeoutMilliseconds;

    /// <summary>Gets or sets the lower bound of a partition tail response timeout, in milliseconds; 1 through 600000 and not above the maximum.
    /// <para>获取或设置分区尾响应超时的下限毫秒数；范围为 1 至 600000，且不得高于上限。</para></summary>
    public int MinimumTailTimeoutMilliseconds { get; set; } = HisiUpdateConstants.MinimumTailTimeoutMilliseconds;

    /// <summary>Gets or sets the upper bound of a partition tail response timeout, in milliseconds; 1 through 600000 and not below the minimum.
    /// <para>获取或设置分区尾响应超时的上限毫秒数；范围为 1 至 600000，且不得低于下限。</para></summary>
    public int MaximumTailTimeoutMilliseconds { get; set; } = HisiUpdateConstants.MaximumTailTimeoutMilliseconds;

    /// <summary>Gets or sets the base term of the partition tail timeout, in milliseconds; 0 through 600000.
    /// <para>获取或设置分区尾超时的基础项毫秒数；范围为 0 至 600000。</para></summary>
    public int TailBaseTimeoutMilliseconds { get; set; } = HisiUpdateConstants.TailBaseTimeoutMilliseconds;

    /// <summary>Gets or sets the cap on one buffered device response, in bytes; 8 through 65536.
    /// <para>获取或设置单个缓存设备响应的上限字节数；范围为 8 至 65536。</para></summary>
    public int MaximumResponseBytes { get; set; } = HisiUpdateConstants.DefaultMaximumResponseBytes;

    /// <summary>Gets or sets the zlib compression level passed to <c>CompressionService</c>; 0 through 9.
    /// <para>获取或设置传给 <c>CompressionService</c> 的 zlib 压缩等级；范围为 0 至 9。</para></summary>
    public int CompressionLevel { get; set; } = HisiUpdateConstants.DefaultCompressionLevel;

    internal HisiUpdateSessionOptions Clone() => (HisiUpdateSessionOptions)MemberwiseClone();

    internal void Validate()
    {
        ValidateRange(HandshakeAttempts, 1, 10, nameof(HandshakeAttempts), "The handshake attempt count must be between 1 and 10.");
        ValidateRange(HandshakeSettleDelayMilliseconds, 0, 60000, nameof(HandshakeSettleDelayMilliseconds), "The handshake settle delay must be between 0 and 60000 milliseconds.");
        ValidateRange(HandshakeRetryDelayMilliseconds, 0, 60000, nameof(HandshakeRetryDelayMilliseconds), "The handshake retry delay must be between 0 and 60000 milliseconds.");
        ValidateRange(HandshakeResponseTimeoutMilliseconds, 1, 60000, nameof(HandshakeResponseTimeoutMilliseconds), "The handshake response timeout must be between 1 and 60000 milliseconds.");
        ValidateRange(CommandSettleDelayMilliseconds, 0, 60000, nameof(CommandSettleDelayMilliseconds), "The command settle delay must be between 0 and 60000 milliseconds.");
        ValidateRange(WriteTimeoutMilliseconds, 1, 600000, nameof(WriteTimeoutMilliseconds), "The write timeout must be between 1 and 600000 milliseconds.");
        ValidateRange(UnlockTimeoutMilliseconds, 1, 600000, nameof(UnlockTimeoutMilliseconds), "The unlock timeout must be between 1 and 600000 milliseconds.");
        ValidateRange(HeaderTimeoutMilliseconds, 1, 600000, nameof(HeaderTimeoutMilliseconds), "The header timeout must be between 1 and 600000 milliseconds.");
        ValidateRange(RebootTimeoutMilliseconds, 1, 600000, nameof(RebootTimeoutMilliseconds), "The reboot timeout must be between 1 and 600000 milliseconds.");
        ValidateRange(MinimumDataTimeoutMilliseconds, 1, 600000, nameof(MinimumDataTimeoutMilliseconds), "The minimum data timeout must be between 1 and 600000 milliseconds.");
        ValidateRange(MaximumDataTimeoutMilliseconds, 1, 600000, nameof(MaximumDataTimeoutMilliseconds), "The maximum data timeout must be between 1 and 600000 milliseconds.");
        ValidateRange(MinimumTailTimeoutMilliseconds, 1, 600000, nameof(MinimumTailTimeoutMilliseconds), "The minimum tail timeout must be between 1 and 600000 milliseconds.");
        ValidateRange(MaximumTailTimeoutMilliseconds, 1, 600000, nameof(MaximumTailTimeoutMilliseconds), "The maximum tail timeout must be between 1 and 600000 milliseconds.");
        ValidateRange(TailBaseTimeoutMilliseconds, 0, 600000, nameof(TailBaseTimeoutMilliseconds), "The tail base timeout must be between 0 and 600000 milliseconds.");
        ValidateRange(MaximumResponseBytes, 8, 65536, nameof(MaximumResponseBytes), "The maximum response size must be between 8 and 65536 bytes.");
        ValidateRange(CompressionLevel, 0, 9, nameof(CompressionLevel), "The compression level must be between 0 and 9.");
        if (MinimumDataTimeoutMilliseconds > MaximumDataTimeoutMilliseconds)
        {
            throw new ArgumentOutOfRangeException(nameof(MinimumDataTimeoutMilliseconds),
                "The minimum data timeout must not exceed the maximum data timeout.");
        }

        if (MinimumTailTimeoutMilliseconds > MaximumTailTimeoutMilliseconds)
        {
            throw new ArgumentOutOfRangeException(nameof(MinimumTailTimeoutMilliseconds),
                "The minimum tail timeout must not exceed the maximum tail timeout.");
        }
    }

    private static void ValidateRange(int value, int minimum, int maximum, string parameterName, string message)
    {
        if (value < minimum || value > maximum)
        {
            throw new ArgumentOutOfRangeException(parameterName, value, message);
        }
    }
}