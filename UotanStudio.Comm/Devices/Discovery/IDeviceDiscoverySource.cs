using UotanStudio.Comm.Contracts;

namespace UotanStudio.Comm.Devices.Discovery;

internal interface IDeviceDiscoverySource
{
    string Name { get; }
    Task<IReadOnlyList<DeviceEndpoint>> DiscoverAsync(CancellationToken cancellationToken);
}