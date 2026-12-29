using UotanStudio.Diagnostics;

namespace UotanStudio.Archive;

/// <summary>
/// Represents an archive failure with a stable <see cref="DiagnosticException.ErrorCode"/> for localization and an English diagnostic message for logging.
/// <para>表示归档操作失败，提供用于本地化的稳定错误码 <see cref="DiagnosticException.ErrorCode"/> 和用于日志的英文诊断消息。</para>
/// </summary>
public abstract class ArchiveException : DiagnosticException
{
    /// <summary>Initializes an archive exception with a stable code and a diagnostic message.
    /// <para>使用稳定错误码和诊断消息初始化归档异常。</para></summary>
    /// <param name="errorCode">The stable failure code. <para>稳定错误码。</para></param>
    /// <param name="message">The diagnostic message. <para>诊断消息。</para></param>
    protected ArchiveException(ErrorCode errorCode, string message)
        : base(errorCode, message)
    {
    }

    /// <summary>Initializes an archive exception with a stable code and a diagnostic message and preserves the underlying exception.
    /// <para>使用稳定错误码和诊断消息初始化归档异常，并保留内部异常。</para></summary>
    /// <param name="errorCode">The stable failure code. <para>稳定错误码。</para></param>
    /// <param name="message">The diagnostic message. <para>诊断消息。</para></param>
    /// <param name="innerException">The underlying exception, if any. <para>导致失败的内部异常（如有）。</para></param>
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