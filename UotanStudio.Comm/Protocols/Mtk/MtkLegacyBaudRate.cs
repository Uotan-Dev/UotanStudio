namespace UotanStudio.Comm.Protocols.Mtk;

internal static class MtkLegacyBaudRate
{
    internal const byte SpeedCommand = 0xD2;

    private static readonly (int Baudrate, byte Code)[] Table =
    [
        (921600, 0x01), (460800, 0x02), (230400, 0x03), (115200, 0x04),
        (57600, 0x05), (38400, 0x06), (19200, 0x07), (9600, 0x08),
        (4800, 0x09), (2400, 0x0A), (1200, 0x0B), (300, 0x0C), (110, 0x0D)
    ];

    /// <summary>Resolves the speed code for a host baud rate.
    /// <para>为给定主机波特率解析速度码。</para></summary>
    /// <param name="baudrate">The requested rate.<para>请求的速率。</para></param>
    /// <returns>The one-byte code the agent expects.
    /// <para>代理期望的一字节码。</para></returns>
    /// <exception cref="ArgumentOutOfRangeException">The rate is absent from the vendor table; no byte was sent.
    /// <para>该速率不在厂商表中；未发送任何字节。</para></exception>
    internal static byte FromBaudrate(int baudrate)
    {
        foreach (var (rate, code) in Table)
        {
            if (rate == baudrate)
            {
                return code;
            }
        }
        throw new ArgumentOutOfRangeException(nameof(baudrate),
            "The requested baud rate is absent from the download agent's fixed speed table.");
    }

    internal static int FastestBaudrate => Table[0].Baudrate;
}