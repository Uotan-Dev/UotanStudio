namespace UotanStudio.Comm.Protocols.Dfu;

/// <summary>
/// Failure raised by the DFU protocol layer, carrying the status code and state the device reported when it answered.
/// <para>DFU 协议层抛出的失败，携带设备应答时上报的状态码与状态机值。</para>
/// </summary>
public sealed class DfuProtocolException : IOException
{
    /// <summary>Initializes a new instance carrying only a message.
    /// <para>初始化仅携带消息的新实例。</para></summary>
    /// <param name="message">The English failure description. <para>英文失败描述。</para></param>
    public DfuProtocolException(string message)
        : base(message)
    {
    }

    /// <summary>Initializes a new instance carrying a message and the underlying cause.
    /// <para>初始化携带消息与底层原因的新实例。</para></summary>
    /// <param name="message">The English failure description. <para>英文失败描述。</para></param>
    /// <param name="innerException">The underlying cause. <para>底层原因。</para></param>
    public DfuProtocolException(string message, Exception innerException)
        : base(message, innerException)
    {
    }

    /// <summary>Initializes a new instance from a device status report whose status is not OK.
    /// <para>从状态码非 OK 的设备状态报告初始化新实例。</para>
    /// </summary>
    /// <param name="response">The reported status and state. <para>上报的状态与状态机值。</para></param>
    public DfuProtocolException(DfuStatusResponse response)
        : this(BuildMessage(response), response, null)
    {
    }

    /// <summary>Initializes a new instance from a status report and an explicit failure description.
    /// <para>从状态报告与显式失败描述初始化新实例。</para>
    /// </summary>
    /// <param name="message">The English failure description. <para>英文失败描述。</para></param>
    /// <param name="response">The reported status and state. <para>上报的状态与状态机值。</para></param>
    public DfuProtocolException(string message, DfuStatusResponse response)
        : this(message, response, null)
    {
    }

    private DfuProtocolException(string message, DfuStatusResponse response, Exception? innerException)
        : base(message, innerException)
    {
        Status = response.Status;
        State = response.State;
        PollTimeoutMilliseconds = response.PollTimeoutMilliseconds;
    }

    /// <summary>Gets the reported <c>bStatus</c> code, or <see langword="null"/> when the failure carried no status report.
    /// <para>获取上报的 <c>bStatus</c> 状态码；失败不携带状态报告时为 <see langword="null"/>。</para></summary>
    public DfuStatus? Status { get; }

    /// <summary>Gets the reported <c>bState</c> value, or <see langword="null"/> when the failure carried no status report.
    /// <para>获取上报的 <c>bState</c> 值；失败不携带状态报告时为 <see langword="null"/>。</para></summary>
    public DfuState? State { get; }

    /// <summary>Gets the reported <c>bwPollTimeout</c> in milliseconds, or <see langword="null"/> when the failure carried no status report.
    /// <para>获取上报的 <c>bwPollTimeout</c>（毫秒）；失败不携带状态报告时为 <see langword="null"/>。</para></summary>
    public int? PollTimeoutMilliseconds { get; }

    private static string BuildMessage(DfuStatusResponse response) =>
        $"The DFU device reported status {(byte)response.Status} ({response.Status}, 0x{(byte)response.Status:X2}): "
        + $"{DfuDescriptions.Describe(response.Status)} State {(byte)response.State} ({DfuDescriptions.Describe(response.State)}).";
}