namespace UotanStudio.Comm.Protocols.Ftdi;

/// <summary>
/// Raised when an FTDI configuration-area operation cannot be carried out. The message is an English
/// diagnostic for the log; the code is the stable identifier a caller maps onto localized text.
/// <para>FTDI 配置区操作无法完成时抛出。消息是写入日志的英文诊断；代码是调用方映射本地化文案的稳定标识。</para>
/// </summary>
public sealed class FtdiException : Exception
{
    /// <summary>Creates an exception carrying a stable code and an English diagnostic.
    /// <para>创建携带稳定代码与英文诊断的异常。</para></summary>
    /// <param name="code">The stable error code. <para>稳定错误代码。</para></param>
    /// <param name="message">The English diagnostic. <para>英文诊断。</para></param>
    public FtdiException(string code, string message)
        : base(message)
    {
        Code = code;
    }

    /// <summary>Creates an exception with an inner cause. <para>创建带内部原因的异常。</para></summary>
    /// <param name="code">The stable error code. <para>稳定错误代码。</para></param>
    /// <param name="message">The English diagnostic. <para>英文诊断。</para></param>
    /// <param name="innerException">The underlying failure. <para>底层失败。</para></param>
    public FtdiException(string code, string message, Exception innerException)
        : base(message, innerException)
    {
        Code = code;
    }

    /// <summary>The stable error code. <para>稳定错误代码。</para></summary>
    public string Code { get; }

    /// <summary>Maps a D2XX status code onto an exception naming the operation that failed.
    /// <para>把 D2XX 状态码映射为指明失败操作的异常。</para></summary>
    /// <param name="operation">The action that failed, e.g. open. <para>失败的动作，例如 open。</para></param>
    /// <param name="status">The vendor status code. <para>厂商状态码。</para></param>
    /// <returns>The exception to throw. <para>要抛出的异常。</para></returns>
    public static FtdiException FromStatus(string operation, uint status) => status switch
    {
        1 => new FtdiException("Ftdi.Device.InvalidHandle", $"Could not {operation}: invalid handle."),
        2 => new FtdiException("Ftdi.Device.NotFound", $"Could not {operation}: device not found."),
        3 => new FtdiException("Ftdi.Device.NotOpened", $"Could not {operation}: device not opened."),
        4 => new FtdiException("Ftdi.Device.IoFailed", $"Could not {operation}: device I/O failed."),
        5 => new FtdiException("Ftdi.Device.InsufficientResources",
            $"Could not {operation}: insufficient resources."),
        6 => new FtdiException("Ftdi.Device.InvalidParameter", $"Could not {operation}: invalid parameter."),
        7 => new FtdiException("Ftdi.Device.InvalidBaudRate", $"Could not {operation}: invalid baud rate."),
        8 => new FtdiException("Ftdi.Device.NotFound", $"Could not {operation}: device not found."),
        10 => new FtdiException("Ftdi.Device.OtherError",
            $"Could not {operation}: the driver reported a failure."),
        11 => new FtdiException("Ftdi.Device.InvalidDevice", $"Could not {operation}: device is not recognized."),
        12 => new FtdiException("Ftdi.Device.InsufficientResources",
            $"Could not {operation}: insufficient resources."),
        13 => new FtdiException("Ftdi.Device.InvalidParameter", $"Could not {operation}: invalid parameter."),
        14 => new FtdiException("Ftdi.Eeprom.NotPresent", $"Could not {operation}: no EEPROM is present."),
        15 => new FtdiException("Ftdi.Eeprom.NotProgrammed",
            $"Could not {operation}: the EEPROM is not programmed."),
        _ => new FtdiException("Ftdi.Device.OtherError", $"Could not {operation}: status {status}.")
    };
}