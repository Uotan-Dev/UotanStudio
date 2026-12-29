namespace UotanStudio.Comm.Devices.Services.DriverArbitration;

/// <summary>Opening an exclusively bound serial port failed; native USB is not a valid fallback.
/// <para>独占打开已绑定的串口失败，不允许回退至原生 USB。</para></summary>
public sealed class SerialPortUnavailableException : IOException
{
    internal SerialPortUnavailableException(string port, Exception cause)
        : base($"The bound serial port '{port}' could not be opened exclusively (0x{cause.HResult:X8}): {cause.Message}", cause)
    {
    }
}