using UotanStudio.Comm.Contracts;

namespace UotanStudio.Comm.Devices.Services;

internal interface IDeviceTransportOpener
{
    Task<IAsyncDisposable> OpenAsync(DeviceEndpoint endpoint, CancellationToken cancellationToken);
}