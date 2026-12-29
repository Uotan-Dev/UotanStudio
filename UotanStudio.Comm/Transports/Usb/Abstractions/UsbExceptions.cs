namespace UotanStudio.Comm.Transports.Usb.Abstractions;

internal sealed class UsbDeviceHandleClosedException : InvalidOperationException
{
    /// <summary>
    /// Initializes the exception with the specified error message.
    /// <para>使用指定错误消息初始化异常。</para>
    /// </summary>
    /// <param name="message">
    /// The message that describes the error.
    /// <para>描述错误的消息。</para>
    /// </param>
    public UsbDeviceHandleClosedException(string message) : base(message)
    {
    }

    /// <summary>
    /// Initializes the exception with the specified error message and inner exception.
    /// <para>使用指定错误消息和内部异常初始化异常。</para>
    /// </summary>
    /// <param name="message">
    /// The message that describes the error.
    /// <para>描述错误的消息。</para>
    /// </param>
    /// <param name="innerException">
    /// The inner exception that caused the current exception.
    /// <para>导致当前异常的内部异常。</para>
    /// </param>
    public UsbDeviceHandleClosedException(string message, Exception innerException) : base(message, innerException)
    {
    }
}

internal sealed class UsbTransferException : IOException
{
    /// <summary>
    /// Gets or sets the backend name.
    /// <para>获取或设置后端名称。</para>
    /// </summary>
    public string? Backend { get; set; }

    /// <summary>
    /// Gets or sets the native error code.
    /// <para>获取或设置原生错误码。</para>
    /// </summary>
    public int? NativeErrorCode { get; set; }

    /// <summary>
    /// Initializes the exception with the specified error message.
    /// <para>使用指定错误消息初始化异常。</para>
    /// </summary>
    /// <param name="message">
    /// The message that describes the error.
    /// <para>描述错误的消息。</para>
    /// </param>
    public UsbTransferException(string message) : base(message)
    {
    }

    /// <summary>
    /// Initializes the exception with the specified error message and native error code.
    /// <para>使用指定错误消息和原生错误码初始化异常。</para>
    /// </summary>
    /// <param name="message">
    /// The message that describes the error.
    /// <para>描述错误的消息。</para>
    /// </param>
    /// <param name="nativeErrorCode">
    /// The native error code.
    /// <para>原生错误码。</para>
    /// </param>
    public UsbTransferException(string message, int nativeErrorCode) : base(message)
    {
        NativeErrorCode = nativeErrorCode;
    }

    /// <summary>
    /// Initializes the exception with the specified error message and inner exception.
    /// <para>使用指定错误消息和内部异常初始化异常。</para>
    /// </summary>
    /// <param name="message">
    /// The message that describes the error.
    /// <para>描述错误的消息。</para>
    /// </param>
    /// <param name="innerException">
    /// The inner exception that caused the current exception.
    /// <para>导致当前异常的内部异常。</para>
    /// </param>
    public UsbTransferException(string message, Exception innerException) : base(message, innerException)
    {
    }
}

internal sealed class UsbDeviceOpenException : InvalidOperationException
{
    /// <summary>
    /// Gets or sets the device path.
    /// <para>获取或设置设备路径。</para>
    /// </summary>
    public string? DevicePath { get; set; }

    /// <summary>
    /// Gets or sets the native error code.
    /// <para>获取或设置原生错误码。</para>
    /// </summary>
    public int? NativeErrorCode { get; set; }

    /// <summary>
    /// Initializes the exception with the specified error message.
    /// <para>使用指定错误消息初始化异常。</para>
    /// </summary>
    /// <param name="message">
    /// The message that describes the error.
    /// <para>描述错误的消息。</para>
    /// </param>
    public UsbDeviceOpenException(string message) : base(message)
    {
    }

    /// <summary>Initializes the exception with the specified error message, device path, and native error code.
    /// <para>使用指定错误消息、设备路径和原生错误码初始化异常。</para></summary>
    /// <param name="message">The message that describes the error.<para>描述错误的消息。</para></param>
    /// <param name="devicePath">The device path.<para>设备路径。</para></param>
    /// <param name="nativeErrorCode">The native error code.<para>原生错误码。</para></param>
    public UsbDeviceOpenException(string message, string devicePath, int nativeErrorCode) : base(message)
    {
        DevicePath = devicePath;
        NativeErrorCode = nativeErrorCode;
    }
}

internal sealed class UsbDeviceDisconnectedException : IOException
{
    /// <summary>
    /// Gets or sets the backend name.
    /// <para>获取或设置后端名称。</para>
    /// </summary>
    public string? Backend { get; set; }

    /// <summary>
    /// Gets or sets the native error code.
    /// <para>获取或设置原生错误码。</para>
    /// </summary>
    public int? NativeErrorCode { get; set; }

    /// <summary>
    /// Initializes the exception with the specified error message.
    /// <para>使用指定错误消息初始化异常。</para>
    /// </summary>
    /// <param name="message">
    /// The message that describes the error.
    /// <para>描述错误的消息。</para>
    /// </param>
    public UsbDeviceDisconnectedException(string message) : base(message)
    {
    }

    /// <summary>
    /// Initializes the exception with the specified error message and native error code.
    /// <para>使用指定错误消息和原生错误码初始化异常。</para>
    /// </summary>
    /// <param name="message">
    /// The message that describes the error.
    /// <para>描述错误的消息。</para>
    /// </param>
    /// <param name="nativeErrorCode">
    /// The native error code.
    /// <para>原生错误码。</para>
    /// </param>
    public UsbDeviceDisconnectedException(string message, int nativeErrorCode) : base(message)
    {
        NativeErrorCode = nativeErrorCode;
    }

    /// <summary>
    /// Initializes the exception with the specified error message and inner exception.
    /// <para>使用指定错误消息和内部异常初始化异常。</para>
    /// </summary>
    /// <param name="message">
    /// The message that describes the error.
    /// <para>描述错误的消息。</para>
    /// </param>
    /// <param name="innerException">
    /// The inner exception that caused the current exception.
    /// <para>导致当前异常的内部异常。</para>
    /// </param>
    public UsbDeviceDisconnectedException(string message, Exception innerException) : base(message, innerException)
    {
    }
}