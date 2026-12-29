using UotanStudio.Comm.Transports.Usb.Abstractions;

namespace UotanStudio.Comm.Transports.Usb.Backend.MacOS;

internal sealed class MacIoRegistryTopologyProvider : IUsbTopologyProvider
{
    /// <summary>The shared instance. <para>共享实例。</para></summary>
    public static MacIoRegistryTopologyProvider Instance { get; } = new();

    /// <inheritdoc />
    public UsbTopologyCapabilities Capabilities { get; } = new()
    {
        Backend = UsbTopologyBackendKind.MacOSIoRegistry,
        SupportsDriverInfo = true,
        SupportsInterfaceNodes = true,
        SupportsHostControllerNodes = true,
        SupportsDeviceInterfaceGuids = false,
        SupportsProblemCodes = false,
        SupportsClassGuid = false,
        SupportsDriverInfPath = false,
        SupportsContainerId = false,
        SupportsCompatibleIds = false
    };

    /// <inheritdoc />
    public bool IsAvailable => MacIoRegistryNative.IsAvailable;

    /// <inheritdoc />
    public IReadOnlyList<UsbTopologyNode> ReadFlatNodes()
    {
        var bags = MacIoRegistryNative.Enumerate();
        if (bags.Count == 0)
        {
            return [];
        }

        var byId = new Dictionary<string, MacIoRegistryEntry>(StringComparer.Ordinal);
        foreach (var bag in bags)
        {
            byId[bag.InstanceId] = bag;
        }

        var nodes = new List<UsbTopologyNode>(bags.Count);
        foreach (var bag in bags)
        {
            var parent = bag.ParentInstanceId is { Length: > 0 } parentId &&
                byId.TryGetValue(parentId, out var parentBag)
                ? parentBag
                : null;
            nodes.Add(MacIoRegistryTopology.Shape(bag, parent));
        }

        return nodes;
    }
}