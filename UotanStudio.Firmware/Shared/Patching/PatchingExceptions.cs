using UotanStudio.Diagnostics;

namespace UotanStudio.Firmware.Shared.Patching;

/// <summary>
/// Base type for failures caused by damaged or unsupported configuration text, binary patterns or image metadata thrown by this library.
/// <para>本库抛出的、由数据损坏或不受支持导致的失败的基类型。</para>
/// Every subclass carries a stable <see cref="DiagnosticException.ErrorCode"/> so the host can localize the dialog while
/// the English text keeps going to the log.
/// </summary>
public abstract class PatchingException : DiagnosticException
{
    /// <summary>
    /// Initializes a new instance of the PatchingException class with a stable code and a specified error message.
    /// <para>使用稳定错误码、错误消息初始化异常实例。</para>
    /// </summary>
    /// <param name="errorCode">The stable failure code.<para>稳定错误码。</para></param>
    /// <param name="message">Error message describing the failure.<para>描述失败的错误消息。</para></param>
    protected PatchingException(ErrorCode errorCode, string message)
        : base(errorCode, message)
    {
    }

    /// <summary>
    /// Initializes a new instance of the PatchingException class with a stable code, a specified error message and a reference to the inner exception that is the cause of this exception.
    /// <para>使用稳定错误码、错误消息和内部异常初始化异常实例。</para>
    /// </summary>
    /// <param name="errorCode">The stable failure code.<para>稳定错误码。</para></param>
    /// <param name="message">Error message describing the failure.<para>描述失败的错误消息。</para></param>
    /// <param name="innerException">The exception that caused this failure.<para>导致失败的内部异常。</para></param>
    protected PatchingException(ErrorCode errorCode, string message, Exception? innerException)
        : base(errorCode, message, innerException)
    {
    }
}

/// <summary>
/// Thrown when configuration text, a binary pattern or image metadata is truncated, malformed or otherwise corrupt.
/// <para>对应的数据损坏或不受支持特性失败。</para>
/// </summary>
public sealed class PatchingCorruptedException : PatchingException
{
    /// <summary>
    /// Initializes a new instance of the PatchingCorruptedException class with a specified error message.
    /// <para>使用给定的错误消息初始化 PatchingCorruptedException。</para>
    /// </summary>
    /// <param name="message">Error message describing the failure.</param>
    public PatchingCorruptedException(string message)
        : base(FirmwareErrorCodes.PatchingCorrupted, message)
    {
    }

    /// <summary>
    /// Initializes a new instance of the PatchingCorruptedException class with a specified error message and a reference to the inner exception that is the cause of this exception.
    /// <para>使用给定的错误消息与内部异常初始化 PatchingCorruptedException。</para>
    /// </summary>
    /// <param name="message">Error message describing the failure.</param>
    /// <param name="innerException">The exception that caused this failure.</param>
    public PatchingCorruptedException(string message, Exception? innerException)
        : base(FirmwareErrorCodes.PatchingCorrupted, message, innerException)
    {
    }
}

/// <summary>
/// Thrown when a patch uses an operation this library does not support applying.
/// <para>对应的数据损坏或不受支持特性失败。</para>
/// </summary>
public sealed class PatchingUnsupportedFeatureException : PatchingException
{
    /// <summary>
    /// Initializes a new instance of the PatchingUnsupportedFeatureException class with a specified error message.
    /// <para>使用给定的错误消息初始化 PatchingUnsupportedFeatureException。</para>
    /// </summary>
    /// <param name="message">Error message describing the failure.</param>
    public PatchingUnsupportedFeatureException(string message)
        : base(FirmwareErrorCodes.PatchingUnsupported, message)
    {
    }

    /// <summary>
    /// Initializes a new instance of the PatchingUnsupportedFeatureException class with a specified error message and a reference to the inner exception that is the cause of this exception.
    /// <para>使用给定的错误消息与内部异常初始化 PatchingUnsupportedFeatureException。</para>
    /// </summary>
    /// <param name="message">Error message describing the failure.</param>
    /// <param name="innerException">The exception that caused this failure.</param>
    public PatchingUnsupportedFeatureException(string message, Exception? innerException)
        : base(FirmwareErrorCodes.PatchingUnsupported, message, innerException)
    {
    }
}