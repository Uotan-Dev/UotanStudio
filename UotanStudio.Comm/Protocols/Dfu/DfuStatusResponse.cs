namespace UotanStudio.Comm.Protocols.Dfu;

/// <summary>
/// One decoded six-byte <c>DFU_GETSTATUS</c> reply: status code, three-byte poll timeout, state and string index.
/// <para>一条已解码的六字节 <c>DFU_GETSTATUS</c> 应答：状态码、三字节轮询超时、状态与字符串索引。</para>
/// </summary>
/// <param name="Status">The <c>bStatus</c> code. <para><c>bStatus</c> 状态码。</para></param>
/// <param name="PollTimeoutMilliseconds">The little-endian three-byte <c>bwPollTimeout</c> in milliseconds.
/// <para>小端三字节 <c>bwPollTimeout</c>，单位毫秒。</para></param>
/// <param name="State">The <c>bState</c> state machine value. <para><c>bState</c> 状态机取值。</para></param>
/// <param name="StringIndex">The <c>iString</c> descriptor index, zero when unused. <para><c>iString</c> 描述符索引，未使用时为零。</para></param>
public readonly record struct DfuStatusResponse(DfuStatus Status, int PollTimeoutMilliseconds, DfuState State, byte StringIndex)
{
    /// <summary>Gets whether <c>bStatus</c> is <see cref="DfuStatus.Ok"/>.
    /// <para>获取 <c>bStatus</c> 是否为 <see cref="DfuStatus.Ok"/>。</para></summary>
    public bool IsOk => Status == DfuStatus.Ok;

    /// <summary>Parses a six-byte <c>DFU_GETSTATUS</c> payload.
    /// <para>解析六字节 <c>DFU_GETSTATUS</c> 负载。</para>
    /// </summary>
    /// <param name="payload">Reply bytes; must be exactly six. <para>应答字节；必须恰好六个。</para></param>
    /// <returns>The decoded status. <para>解码后的状态。</para></returns>
    /// <exception cref="DfuProtocolException">The payload length is not six bytes. <para>负载长度不是六字节。</para></exception>
    public static DfuStatusResponse Parse(ReadOnlySpan<byte> payload)
    {
        if (!TryParse(payload, out var status))
        {
            throw new DfuProtocolException($"The DFU_GETSTATUS reply carries {payload.Length} bytes; exactly 6 are required.");
        }

        return status;
    }

    /// <summary>Attempts to parse a six-byte <c>DFU_GETSTATUS</c> payload.
    /// <para>尝试解析六字节 <c>DFU_GETSTATUS</c> 负载。</para></summary>
    /// <param name="payload">Reply bytes. <para>应答字节。</para></param>
    /// <param name="status">Receives the decoded status; default when false. <para>接收解码后的状态；返回 false 时为默认值。</para></param>
    /// <returns><see langword="true"/> when the payload is exactly six bytes. <para>负载恰好六字节时为 <see langword="true"/>。</para></returns>
    public static bool TryParse(ReadOnlySpan<byte> payload, out DfuStatusResponse status)
    {
        if (payload.Length != DfuConstants.GetStatusLength)
        {
            status = default;
            return false;
        }

        var pollTimeout = payload[1] | (payload[2] << 8) | (payload[3] << 16);
        status = new DfuStatusResponse((DfuStatus)payload[0], pollTimeout, (DfuState)payload[4], payload[5]);
        return true;
    }

    /// <summary>Writes the six-byte <c>DFU_GETSTATUS</c> wire layout of this status.
    /// <para>把本状态写为六字节 <c>DFU_GETSTATUS</c> 线路布局。</para>
    /// </summary>
    /// <param name="destination">Destination span of exactly six bytes. <para>恰好六字节的目标跨度。</para></param>
    /// <exception cref="ArgumentException">The destination is not six bytes long. <para>目标长度不是六字节。</para></exception>
    public void WriteTo(Span<byte> destination)
    {
        if (destination.Length != DfuConstants.GetStatusLength)
        {
            throw new ArgumentException("The DFU status layout requires exactly 6 bytes.", nameof(destination));
        }

        destination[0] = (byte)Status;
        destination[1] = (byte)(PollTimeoutMilliseconds & 0xFF);
        destination[2] = (byte)((PollTimeoutMilliseconds >> 8) & 0xFF);
        destination[3] = (byte)((PollTimeoutMilliseconds >> 16) & 0xFF);
        destination[4] = (byte)State;
        destination[5] = StringIndex;
    }
}