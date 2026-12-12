using UotanStudio.Comm.Transports.Usb.Abstractions;

namespace UotanStudio.Comm.Protocols.Ftdi;

/// <summary>
/// The WinUSB-backed transport: it sends the same vendor requests FTDI's own tools send, so a chip that
/// this application took over with its WinUSB package is configured through exactly the channel the
/// vendor driver would have used.
/// <para>由 WinUSB 承载的传输：发送与 FTDI 自家工具相同的厂商请求，因此被本应用 WinUSB 包接管的芯片，
/// 正是经厂商驱动本会使用的同一通道完成配置。</para>
/// </summary>
internal sealed class FtdiWinUsbTransport : IFtdiEepromTransport
{
    private readonly IUsbDeviceSession _session;
    private readonly bool _ownsSession;
    private bool _disposed;

    /// <summary>Creates a transport over an already opened device session. <para>在已打开的设备会话上创建传输。</para></summary>
    /// <param name="session">The open session on a WinUSB-bound FTDI chip. <para>在 WinUSB 绑定的 FTDI 芯片上打开的会话。</para></param>
    /// <param name="family">The chip family the session belongs to. <para>该会话所属的芯片系列。</para></param>
    /// <param name="serialNumber">The serial number reported for the chip. <para>该芯片上报的序列号。</para></param>
    /// <param name="description">The product description reported for the chip. <para>该芯片上报的产品描述。</para></param>
    /// <param name="ownsSession">Whether disposing this transport also disposes the session.
    /// <para>释放本传输时是否一并释放会话。</para></param>
    public FtdiWinUsbTransport(IUsbDeviceSession session, FtdiChipFamily family, string serialNumber,
        string description, bool ownsSession)
    {
        ArgumentNullException.ThrowIfNull(session);
        _session = session;
        _ownsSession = ownsSession;
        Family = family;
        SerialNumber = serialNumber;
        Description = description;
    }

    /// <inheritdoc />
    public FtdiChipFamily Family { get; }

    /// <inheritdoc />
    public string SerialNumber { get; }

    /// <inheritdoc />
    public string Description { get; }

    /// <inheritdoc />
    public ushort ReadWord(int wordOffset)
    {
        var setup = new UsbSetupPacket
        {
            RequestType = FtdiConstants.VendorInRequestType,
            Request = FtdiConstants.ReadEepromRequest,
            Value = 0,
            Index = (ushort)wordOffset,
            Length = 2
        };
        var buffer = new byte[2];
        var transferred = _session.ControlTransfer(setup, buffer, 0, buffer.Length,
            FtdiConstants.DefaultTransferTimeoutMs);
        if (transferred != 2)
        {
            throw new FtdiException("Ftdi.WinUsb.ShortRead",
                $"The device returned {transferred} bytes for word 0x{wordOffset:X4}.");
        }

        return (ushort)(buffer[0] | (buffer[1] << 8));
    }

    /// <inheritdoc />
    public void WriteWord(int wordOffset, ushort value)
    {
        var setup = new UsbSetupPacket
        {
            RequestType = FtdiConstants.VendorOutRequestType,
            Request = FtdiConstants.WriteEepromRequest,
            Value = value,
            Index = (ushort)wordOffset,
            Length = 0
        };
        _ = _session.ControlTransfer(setup, null, 0, 0, FtdiConstants.DefaultTransferTimeoutMs);
    }

    /// <inheritdoc />
    public void EraseAll()
    {
        var setup = new UsbSetupPacket
        {
            RequestType = FtdiConstants.VendorOutRequestType,
            Request = FtdiConstants.EraseEepromRequest,
            Value = 0,
            Index = 0,
            Length = 0
        };
        _ = _session.ControlTransfer(setup, null, 0, 0, FtdiConstants.DefaultTransferTimeoutMs);
    }

    /// <inheritdoc />
    public void Dispose()
    {
        if (_disposed)
        {
            return;
        }

        _disposed = true;
        if (_ownsSession)
        {
            _session.Dispose();
        }
    }
}