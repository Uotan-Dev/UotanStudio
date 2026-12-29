using UotanStudio.Comm.Transports.Usb.Abstractions;

namespace UotanStudio.Comm.Transports.Usb.Backend.Linux;

internal sealed class LinuxSysfsTopologyProvider : IUsbTopologyProvider
{
    /// <summary>The shared instance. <para>共享实例。</para></summary>
    public static LinuxSysfsTopologyProvider Instance { get; } = new();

    /// <inheritdoc />
    public UsbTopologyCapabilities Capabilities { get; } = new()
    {
        Backend = UsbTopologyBackendKind.LinuxSysfs,
        SupportsDriverInfo = true,
        SupportsInterfaceNodes = true,
        SupportsHostControllerNodes = true,
        SupportsDeviceInterfaceGuids = false,
        SupportsProblemCodes = false,
        SupportsClassGuid = false,
        SupportsDriverInfPath = false,
        SupportsContainerId = false,
        SupportsCompatibleIds = true
    };

    /// <inheritdoc />
    public bool IsAvailable =>
        OperatingSystem.IsLinux() && Directory.Exists(LinuxSysfsTopology.DefaultDevicesRoot);

    /// <inheritdoc />
    public IReadOnlyList<UsbTopologyNode> ReadFlatNodes() =>
        LinuxSysfsTopology.ReadFlatNodes(LinuxSysfsTopology.DefaultDevicesRoot);
}