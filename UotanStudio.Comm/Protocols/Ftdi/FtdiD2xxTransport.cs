namespace UotanStudio.Comm.Protocols.Ftdi;

internal sealed class FtdiD2xxTransport : IFtdiEepromTransport
{
    private readonly FtdiD2xxApi _api;
    private nint _handle;

    /// <summary>Opens one enumerated chip. <para>打开一个已枚举的芯片。</para></summary>
    /// <param name="api">The loaded vendor library. <para>已装载的厂商库。</para></param>
    /// <param name="device">The device to open. <para>要打开的设备。</para></param>
    /// <exception cref="FtdiException">The driver refused the open. <para>驱动拒绝打开。</para></exception>
    public FtdiD2xxTransport(FtdiD2xxApi api, FtdiD2xxDevice device)
    {
        ArgumentNullException.ThrowIfNull(api);
        ArgumentNullException.ThrowIfNull(device);
        _api = api;
        Family = device.Family;
        SerialNumber = device.SerialNumber;
        Description = device.Description;
        _handle = api.Open(device.Index);
    }

    /// <inheritdoc />
    public FtdiChipFamily Family { get; }

    /// <inheritdoc />
    public string SerialNumber { get; }

    /// <inheritdoc />
    public string Description { get; }

    /// <inheritdoc />
    public ushort ReadWord(int wordOffset) => _api.ReadWord(_handle, wordOffset);

    /// <inheritdoc />
    public void WriteWord(int wordOffset, ushort value) => _api.WriteWord(_handle, wordOffset, value);

    /// <inheritdoc />
    public void EraseAll() => _api.Erase(_handle);

    /// <inheritdoc />
    public void Dispose()
    {
        var handle = _handle;
        _handle = 0;
        _api.Close(handle);
    }
}