namespace UotanStudio.Comm.Protocols.Edl.Streaming;

internal sealed class StreamingException : EdlException
{
    /// <summary>
    /// Initializes a new instance of the <see cref="StreamingException"/> class.
    /// <para>初始化 <see cref="StreamingException"/> 类的新实例。</para>
    /// </summary>
    /// <param name="errorCode">The error code. <para>错误码。</para></param>
    /// <param name="message">The error message. <para>错误消息。</para></param>
    internal StreamingException(EdlErrorCode errorCode, string message)
        : base(errorCode, message)
    {
    }

    /// <summary>
    /// Initializes a new instance of the <see cref="StreamingException"/> class.
    /// <para>初始化 <see cref="StreamingException"/> 类的新实例。</para>
    /// </summary>
    /// <param name="errorCode">The error code. <para>错误码。</para></param>
    /// <param name="message">The error message. <para>错误消息。</para></param>
    /// <param name="inner">The inner exception. <para>内部异常。</para></param>
    internal StreamingException(EdlErrorCode errorCode, string message, Exception inner)
        : base(errorCode, message, inner)
    {
    }
}