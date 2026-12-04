namespace UotanStudio.Comm.Devices.Streams;

/// <summary>The device or its protocol cannot provide the requested stream.
/// <para>设备或其协议无法提供所请求的流。</para>
/// </summary>
public sealed class DeviceStreamNotSupportedException : NotSupportedException
{
    /// <summary>Creates the exception with a diagnostic message.
    /// <para>以诊断消息创建异常。</para></summary>
    /// <param name="message">English diagnostic text. <para>英文诊断文本。</para></param>
    public DeviceStreamNotSupportedException(string message) : base(message)
    {
    }
}

/// <summary>The device already holds as many streams as its protocol allows.
/// <para>该设备已持有其协议允许的最大流数量。</para>
/// </summary>
public sealed class DeviceStreamCapacityException : InvalidOperationException
{
    /// <summary>Creates the exception with a diagnostic message.
    /// <para>以诊断消息创建异常。</para></summary>
    /// <param name="message">English diagnostic text. <para>英文诊断文本。</para></param>
    public DeviceStreamCapacityException(string message) : base(message)
    {
    }
}