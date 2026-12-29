namespace UotanStudio.Firmware.Formats.Oppo.Exceptions;

internal sealed class InvalidOppFormatException : OppException
{
    /// <summary>
    /// Initializes a new instance of the InvalidOppFormatException class with a specified error message.
    /// <para>使用指定错误消息初始化 InvalidOppFormatException 类的新实例。</para>
    /// </summary>
    /// <param name="message">The message that describes the format violation. <para>描述该格式违规的消息。</para></param>
    public InvalidOppFormatException(string message)
        : base(message)
    {
    }

    /// <summary>
    /// Initializes a new instance of the InvalidOppFormatException class with a specified error message and a reference to the inner exception.
    /// <para>使用指定错误消息和内部异常初始化 InvalidOppFormatException 类的新实例。</para>
    /// </summary>
    /// <param name="message">The message that describes the format violation. <para>描述该格式违规的消息。</para></param>
    /// <param name="innerException">The exception that caused this failure. <para>导致本次失败的内部异常。</para></param>
    public InvalidOppFormatException(string message, Exception innerException)
        : base(message, innerException)
    {
    }
}