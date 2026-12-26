namespace UotanStudio.Comm.Protocols.Diag;

/// <summary>
/// Base type for DIAG protocol failures thrown by this library.
/// <para>本库抛出的 DIAG 协议失败基类型。</para>
/// </summary>
public class DiagException(string message) : Exception(message)
{
    /// <summary>
    /// Error response command byte the device answered with instead of the requested reply, or <see langword="null"/>
    /// when the device sent no error response.
    /// <para>设备代替所请求应答而返回的错误响应命令字节；设备没有返回错误响应时为 <see langword="null"/>。</para>
    /// </summary>
    public byte? RejectionCode { get; init; }

    /// <summary>
    /// Non-zero NV status the device reported for a numbered NV request, or <see langword="null"/> when the failure
    /// is not an NV status failure.
    /// <para>设备为编号 NV 请求返回的非零 NV 状态；失败不是 NV 状态失败时为 <see langword="null"/>。</para>
    /// </summary>
    public ushort? NvStatus { get; init; }

    /// <summary>
    /// Whether the reply deadline expired without any matching frame; a device that answered an error response
    /// leaves this <see langword="false"/>.
    /// <para>是否在没有任何匹配帧的情况下超时；设备已返回错误响应时为 <see langword="false"/>。</para>
    /// </summary>
    public bool TimedOut { get; init; }
}

/// <summary>
/// Thrown when a DIAG reply frame is malformed or fails its checksum.
/// <para>当 DIAG 应答帧畸形或校验失败时抛出。</para>
/// </summary>
public sealed class InvalidDiagFrameException(string message) : DiagException(message)
{
}