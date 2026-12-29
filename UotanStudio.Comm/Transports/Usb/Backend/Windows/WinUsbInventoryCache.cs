using System.Diagnostics.CodeAnalysis;

namespace UotanStudio.Comm.Transports.Usb.Backend.Windows;

internal static class WinUsbInventoryCache
{
    private const int Capacity = 1024;

    private static readonly TimeSpan DeviceClassMapLifetime = TimeSpan.FromSeconds(60);

    private static readonly TimeSpan RecordLifetime = TimeSpan.FromMinutes(10);

    private static readonly Lock Sync = new();

    private static readonly Dictionary<string, Record> ByInstance = new(StringComparer.OrdinalIgnoreCase);

    private static Dictionary<string, List<Guid>>? _deviceClassGuidMap;
    private static long _deviceClassGuidMapTicks;
    private static bool _completedFullPass;

    internal sealed record Record(
        ushort VendorId,
        ushort ProductId,
        byte? InterfaceClass,
        byte? InterfaceSubClass,
        byte? InterfaceProtocol,
        bool? MetadataObserved,
        Guid? ContainerId,
        bool ContainerRead,
        string BackendKind,
        IReadOnlyList<Guid>? InterfaceGuids,
        long Stamp);

    internal static bool HasCompletedFullPass
    {
        get
        {
            lock (Sync)
            {
                return _completedFullPass;
            }
        }
    }

    /// <summary>
    /// Gets the learned record for one instance id.
    /// <para>取出某个实例 ID 已学到的记录。</para>
    /// </summary>
    /// <param name="instanceId">PnP instance id; blank never matches.
    /// <para>PnP 实例 ID；空白永不匹配。</para></param>
    /// <param name="record">The remembered record when the method returns <see langword="true"/>.
    /// <para>方法返回 <see langword="true"/> 时记住的记录。</para></param>
    /// <returns><see langword="true"/> when an earlier pass recorded this instance.
    /// <para>更早一轮确实记录过该实例时为 <see langword="true"/>。</para></returns>
    internal static bool TryGet(string? instanceId, [NotNullWhen(true)] out Record? record)
    {
        record = null;
        if (string.IsNullOrWhiteSpace(instanceId))
        {
            return false;
        }

        lock (Sync)
        {
            if (!ByInstance.TryGetValue(instanceId, out record))
            {
                return false;
            }

            if (Environment.TickCount64 - record.Stamp > RecordLifetime.TotalMilliseconds)
            {
                ByInstance.Remove(instanceId);
                record = null;
                return false;
            }

            return true;
        }
    }

    /// <summary>
    /// Records the device interface GUIDs one node registers, creating the node's record when needed.
    /// <para>记录某节点注册的设备接口 GUID，必要时创建该节点的记录。</para>
    /// </summary>
    /// <param name="instanceId">PnP instance id; blank values are ignored.
    /// <para>PnP 实例 ID；空白值被忽略。</para></param>
    /// <param name="vendorId">Vendor id parsed from the interface path.
    /// <para>从接口路径解析的厂商 ID。</para></param>
    /// <param name="productId">Product id parsed from the interface path.
    /// <para>从接口路径解析的产品 ID。</para></param>
    /// <param name="interfaceGuids">The GUIDs the node registers; may be empty.
    /// <para>节点注册的 GUID；可以为空。</para></param>
    internal static void RememberInterfaceGuids(
        string? instanceId,
        ushort vendorId,
        ushort productId,
        IReadOnlyList<Guid> interfaceGuids)
    {
        ArgumentNullException.ThrowIfNull(interfaceGuids);
        Update(instanceId, (ref record) => record = record with
        {
            VendorId = vendorId != 0 ? vendorId : record.VendorId,
            ProductId = productId != 0 ? productId : record.ProductId,
            InterfaceGuids = interfaceGuids,
            Stamp = Environment.TickCount64
        });
    }

    /// <summary>
    /// Records the interface classification learned for one instance, merging with the GUIDs and backend the
    /// node already carries so neither pass erases the other.
    /// <para>记录为该接口学到的分类信息，并与节点已有的 GUID 与后端合并，使任意一轮都不会抹掉另一轮的成果。</para>
    /// </summary>
    /// <param name="instanceId">PnP instance id; blank values are ignored.
    /// <para>PnP 实例 ID；空白值被忽略。</para></param>
    /// <param name="vendorId">Vendor id parsed from the interface path.
    /// <para>从接口路径解析的厂商 ID。</para></param>
    /// <param name="productId">Product id parsed from the interface path.
    /// <para>从接口路径解析的产品 ID。</para></param>
    /// <param name="interfaceClass">Recovered interface class.
    /// <para>恢复出的接口类。</para></param>
    /// <param name="interfaceSubClass">Recovered interface subclass.
    /// <para>恢复出的接口子类。</para></param>
    /// <param name="interfaceProtocol">Recovered interface protocol.
    /// <para>恢复出的接口协议。</para></param>
    /// <param name="metadataObserved">Whether the triple was recovered from <c>CompatibleIDs</c>.
    /// <para>三元组是否由 <c>CompatibleIDs</c> 恢复。</para></param>
    /// <param name="containerId">Container id read for the node, or <see langword="null"/>.
    /// <para>为该节点读到的容器 ID，或 <see langword="null"/>。</para></param>
    /// <param name="backendKind">Backend the interface was opened through; empty when it was not opened, in
    /// which case a previously learned backend is kept.
    /// <para>打开该接口所用的后端；未打开时为空，此时保留先前学到的后端。</para></param>
    internal static void RememberInterfaceMetadata(
        string? instanceId,
        ushort vendorId,
        ushort productId,
        byte? interfaceClass,
        byte? interfaceSubClass,
        byte? interfaceProtocol,
        bool metadataObserved,
        Guid? containerId,
        string backendKind)
    {
        Update(instanceId, (ref record) => record = record with
        {
            VendorId = vendorId != 0 ? vendorId : record.VendorId,
            ProductId = productId != 0 ? productId : record.ProductId,
            InterfaceClass = interfaceClass,
            InterfaceSubClass = interfaceSubClass,
            InterfaceProtocol = interfaceProtocol,
            MetadataObserved = metadataObserved,
            ContainerId = containerId,
            ContainerRead = true,
            BackendKind = string.IsNullOrEmpty(backendKind) ? record.BackendKind : backendKind,
            Stamp = Environment.TickCount64
        });
    }

    /// <summary>
    /// Drops the records for one instance and every instance sharing its hardware-id prefix, so a PnP change
    /// event on a composite parent also invalidates the interfaces under it.
    /// <para>丢弃该实例以及共享其硬件 ID 前缀的全部实例记录，使组合父节点的 PnP 变化事件也能使其下属接口失效。</para>
    /// </summary>
    /// <param name="instanceId">Instance id reported by the change event; blank invalidates nothing.
    /// <para>变化事件报告的实例 ID；空白时不使任何记录失效。</para></param>
    /// <remarks>
    /// A composite device reports "USB\VID_x&amp;PID_y\serial" while its interfaces report
    /// "USB\VID_x&amp;PID_y&amp;MI_nn\..."; dropping the shared hardware-id prefix covers both.
    /// <para>组合设备报告 "USB\VID_x&amp;PID_y\serial"，而其接口报告 "USB\VID_x&amp;PID_y&amp;MI_nn\..."；
    /// 丢弃共享的硬件 ID 前缀即可同时覆盖两者。</para>
    /// </remarks>
    internal static void InvalidateInstance(string? instanceId)
    {
        if (string.IsNullOrWhiteSpace(instanceId))
        {
            return;
        }

        var separator = instanceId.LastIndexOf('\\');
        var prefix = separator > 0 ? instanceId[..separator] : instanceId;
        lock (Sync)
        {
            foreach (var key in ByInstance.Keys
                         .Where(key => key.StartsWith(prefix, StringComparison.OrdinalIgnoreCase) ||
                                       prefix.StartsWith(key, StringComparison.OrdinalIgnoreCase))
                         .ToArray())
            {
                ByInstance.Remove(key);
            }
        }
    }

    /// <summary>
    /// Drops every record the pass did not observe, so an interface that left the bus stops being reported
    /// from the cache. Only an unfiltered pass may call this: a pass that searched one exact path
    /// legitimately observed nothing else.
    /// <para>丢弃本轮没有观测到的全部记录，使已下总线的接口不再由缓存上报。只有无过滤的一轮可以调用：
    /// 只查找某条精确路径的一轮本就不应观测到其它接口。</para>
    /// </summary>
    /// <param name="observedInstanceIds">Instance ids seen by this pass.
    /// <para>本轮观测到的实例 ID 集合。</para></param>
    internal static void PruneUnobserved(HashSet<string> observedInstanceIds)
    {
        ArgumentNullException.ThrowIfNull(observedInstanceIds);
        lock (Sync)
        {
            foreach (var key in ByInstance.Keys.Where(key => !observedInstanceIds.Contains(key)).ToArray())
            {
                ByInstance.Remove(key);
            }
        }
    }

    /// <summary>
    /// Forgets every record and forces the next pass to be complete, which is what an explicit user refresh
    /// asks for.
    /// <para>遗忘全部记录并强制下一轮为完整遍历，这正是用户显式刷新所要求的。</para>
    /// </summary>
    internal static void Reset()
    {
        lock (Sync)
        {
            ByInstance.Clear();
            _deviceClassGuidMap = null;
            _deviceClassGuidMapTicks = 0;
            _completedFullPass = false;
        }
    }

    /// <summary>
    /// Marks the pass that just finished, so the following passes may run incrementally.
    /// <para>标记刚结束的这一轮，使后续轮可以按增量执行。</para>
    /// </summary>
    internal static void CompleteFullPass()
    {
        lock (Sync)
        {
            _completedFullPass = true;
        }
    }

    /// <summary>
    /// Gets the remembered <c>Control\DeviceClasses</c> reverse map, or <see langword="null"/> when it was not
    /// built yet, has expired, or was invalidated. The map only changes when device interfaces are added or
    /// removed, which the hotplug monitor reports and invalidates at once, so it survives across passes; the
    /// lifetime bound covers the polling fallback, where no event carries a path.
    /// <para>取出记住的 <c>Control\DeviceClasses</c> 反向映射；尚未构建、已过期或已失效时返回
    /// <see langword="null"/>。该映射只在设备接口增删时变化，而热插拔监视会立刻报告并使其失效，因此可跨轮复用；
    /// 时限用于覆盖没有路径事件的轮询回退路径。</para>
    /// </summary>
    /// <returns>The cached map, or <see langword="null"/>.
    /// <para>缓存的映射，或 <see langword="null"/>。</para></returns>
    internal static Dictionary<string, List<Guid>>? GetDeviceClassGuidMap()
    {
        lock (Sync)
        {
            if (_deviceClassGuidMap is null)
            {
                return null;
            }

            if (Environment.TickCount64 - _deviceClassGuidMapTicks > DeviceClassMapLifetime.TotalMilliseconds)
            {
                _deviceClassGuidMap = null;
                return null;
            }

            return _deviceClassGuidMap;
        }
    }

    /// <summary>
    /// Remembers the built reverse map so later passes skip the full registry walk.
    /// <para>记住构建出的反向映射，使后续轮跳过整棵注册表树遍历。</para>
    /// </summary>
    /// <param name="map">The map produced by this pass. <para>本轮构建出的映射。</para></param>
    internal static void RememberDeviceClassGuidMap(Dictionary<string, List<Guid>> map)
    {
        ArgumentNullException.ThrowIfNull(map);
        lock (Sync)
        {
            _deviceClassGuidMap = map;
            _deviceClassGuidMapTicks = Environment.TickCount64;
        }
    }

    /// <summary>
    /// Forgets the reverse map so the next pass that needs it rebuilds it, which the hotplug monitor does for
    /// every arrival or removal because those are the only events that change the device-interface tree.
    /// <para>遗忘反向映射，使下一轮需要时重新构建；热插拔监视对每次插入或移除都这样做，因为这正是改变设备接口树的唯一事件。</para>
    /// </summary>
    internal static void InvalidateDeviceClassGuidMap()
    {
        lock (Sync)
        {
            _deviceClassGuidMap = null;
            _deviceClassGuidMapTicks = 0;
        }
    }

    /// <summary>
    /// Clears the learned records for the instances a device-change event touched: the reported node itself,
    /// its composite parent and its interfaces, so the next pass re-reads exactly what changed.
    /// <para>清除设备变化事件所涉及实例的已学记录：被报告的节点本身、其组合父节点及其各接口，使下一轮只重读真正变化之处。</para>
    /// </summary>
    /// <param name="instanceIds">Instance ids touched by the event.
    /// <para>事件所涉及的实例 ID。</para></param>
    internal static void InvalidateInstances(IEnumerable<string> instanceIds)
    {
        ArgumentNullException.ThrowIfNull(instanceIds);
        lock (Sync)
        {
            foreach (var instanceId in instanceIds)
            {
                ByInstance.Remove(instanceId);
            }
        }
    }

    /// <summary>Updates the inventory entry for a device instance. <para>更新设备实例的清单项。</para></summary>
    /// <remarks>
    /// Dictionary insertion order is stable for keys that are never removed, so the first key
    /// is the oldest entry; evicting it bounds growth without a separate timestamp list.
    /// <para>从不移除键时字典保持插入序，因此首个键即最旧条目；驱逐它即可限制增长，无需额外的时间戳列表。</para>
    /// </remarks>
    private static void Update(string? instanceId, UpdateCallback apply)
    {
        if (string.IsNullOrWhiteSpace(instanceId))
        {
            return;
        }

        lock (Sync)
        {
            if (!ByInstance.TryGetValue(instanceId, out var record))
            {
                if (ByInstance.Count >= Capacity)
                {
                    ByInstance.Remove(ByInstance.Keys.First());
                }

                record = new Record(0, 0, null, null, null, null, null, false, string.Empty, null, 0);
            }

            apply(ref record);
            ByInstance[instanceId] = record;
        }
    }

    private delegate void UpdateCallback(ref Record record);
}