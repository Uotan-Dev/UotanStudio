using System.Runtime.Versioning;

namespace UotanStudio.Comm.Protocols.Ftdi;

[SupportedOSPlatform("windows")]
internal sealed class FtdiVendorTransport : IFtdiEepromTransport
{
    private readonly FtdiVendorIoctl.VendorHandle _handle;
    private bool _disposed;

    /// <summary>Creates a transport over an opened vendor endpoint. <para>在已打开的厂商端点上创建传输。</para></summary>
    /// <param name="endpoint">The endpoint the handle belongs to. <para>句柄所属的端点。</para></param>
    /// <param name="handle">The open vendor handle. <para>已打开的厂商句柄。</para></param>
    public FtdiVendorTransport(FtdiVendorEndpoint endpoint, FtdiVendorIoctl.VendorHandle handle)
    {
        ArgumentNullException.ThrowIfNull(endpoint);
        ArgumentNullException.ThrowIfNull(handle);
        var family = FtdiChipInfo.FamilyFromIds(endpoint.VendorId, endpoint.ProductId, handle.ReadWord(3));
        Family = family == FtdiChipFamily.Unknown ? endpoint.Family : family;
        SerialNumber = handle.Serial;
        Description = handle.Description;
        _handle = handle;
    }

    /// <inheritdoc />
    public FtdiChipFamily Family { get; }

    /// <inheritdoc />
    public string SerialNumber { get; }

    /// <inheritdoc />
    public string Description { get; }

    /// <inheritdoc />
    public ushort ReadWord(int wordOffset) => _handle.ReadWord(wordOffset);

    /// <inheritdoc />
    public void WriteWord(int wordOffset, ushort value) => _handle.WriteWord(wordOffset, value);

    /// <inheritdoc />
    public void EraseAll() => _handle.EraseAll();

    /// <inheritdoc />
    public void Dispose()
    {
        if (_disposed)
        {
            return;
        }

        _disposed = true;
        _handle.Dispose();
    }
}