using UotanStudio.Diagnostics;

namespace UotanStudio.Firmware.Shared.Archive;

/// <summary>
/// Base type for failures caused by damaged or unsupported archive container data thrown by this library.
/// <para>本库抛出的、由数据损坏或不受支持导致的失败的基类型。</para>
/// Every subclass carries a stable <see cref="DiagnosticException.ErrorCode"/> so the host can localize the dialog while
/// the English text keeps going to the log.
/// </summary>
public abstract class ArchiveException : DiagnosticException
{
    /// <summary>
    /// Initializes a new instance of the ArchiveException class with a stable code and a specified error message.
    /// </summary>
    /// <param name="errorCode">The stable failure code.</param>
    /// <param name="message">Error message describing the failure.</param>
    protected ArchiveException(ErrorCode errorCode, string message)
        : base(errorCode, message)
    {
    }

    /// <summary>
    /// Initializes a new instance of the ArchiveException class with a stable code, a specified error message and a reference to the inner exception that is the cause of this exception.
    /// </summary>
    /// <param name="errorCode">The stable failure code.</param>
    /// <param name="message">Error message describing the failure.</param>
    /// <param name="innerException">The exception that caused this failure.</param>
    protected ArchiveException(ErrorCode errorCode, string message, Exception? innerException)
        : base(errorCode, message, innerException)
    {
    }
}

/// <summary>
/// Thrown when an archive container or its stored metadata is truncated, malformed, inconsistent or otherwise corrupt.
/// <para>对应的数据损坏或不受支持特性失败。</para>
/// </summary>
public sealed class ArchiveCorruptedException : ArchiveException
{
    /// <summary>
    /// Initializes a new instance of the ArchiveCorruptedException class with a specified error message.
    /// <para>使用给定的错误消息初始化 ArchiveCorruptedException。</para>
    /// </summary>
    /// <param name="message">Error message describing the failure.</param>
    public ArchiveCorruptedException(string message)
        : base(FirmwareErrorCodes.ArchiveCorrupted, message)
    {
    }

    /// <summary>
    /// Initializes a new instance of the ArchiveCorruptedException class with a specified error message and a reference to the inner exception that is the cause of this exception.
    /// <para>使用给定的错误消息与内部异常初始化 ArchiveCorruptedException。</para>
    /// </summary>
    /// <param name="message">Error message describing the failure.</param>
    /// <param name="innerException">The exception that caused this failure.</param>
    public ArchiveCorruptedException(string message, Exception? innerException)
        : base(FirmwareErrorCodes.ArchiveCorrupted, message, innerException)
    {
    }
}

/// <summary>
/// Thrown when an archive uses a container, dialect or compression feature that this library does not support reading, editing or reproducing.
/// <para>对应的数据损坏或不受支持特性失败。</para>
/// </summary>
public sealed class ArchiveUnsupportedFeatureException : ArchiveException
{
    /// <summary>
    /// Initializes a new instance of the ArchiveUnsupportedFeatureException class with a specified error message.
    /// <para>使用给定的错误消息初始化 ArchiveUnsupportedFeatureException。</para>
    /// </summary>
    /// <param name="message">Error message describing the failure.</param>
    public ArchiveUnsupportedFeatureException(string message)
        : base(FirmwareErrorCodes.ArchiveUnsupported, message)
    {
    }

    /// <summary>
    /// Initializes a new instance of the ArchiveUnsupportedFeatureException class with a specified error message and a reference to the inner exception that is the cause of this exception.
    /// <para>使用给定的错误消息与内部异常初始化 ArchiveUnsupportedFeatureException。</para>
    /// </summary>
    /// <param name="message">Error message describing the failure.</param>
    /// <param name="innerException">The exception that caused this failure.</param>
    public ArchiveUnsupportedFeatureException(string message, Exception? innerException)
        : base(FirmwareErrorCodes.ArchiveUnsupported, message, innerException)
    {
    }
}