using System.Reflection;
using UotanStudio.Comm.Devices.Services;
using Xunit;

namespace UotanStudio.Tests.Architecture;

/// <summary>
/// Guards the ownership invariant that keeps a single writer per device: Comm holds every lease, and the host keeps
/// only the borrows its own reuse machinery needs. The frozen set is the complete list of host fields that hold a
/// <see cref="DeviceLease"/> directly; adding one is a lifetime rule of its own and must be justified here. The ADB
/// shared pool is deliberately absent: it holds an <c>IDeviceLoan</c> instead, so returning it lets Comm's idle sweep
/// reclaim the device rather than letting the host decide the device's lifetime.
/// <para>只保留自身复用机制所需的借用。冻结集合是宿主直接持有 <see cref="DeviceLease"/> 的全部字段；新增一项即是
/// 一条独立的生命周期规则，必须在此说明。ADB 共享池刻意不在其中：它持有 <c>IDeviceLoan</c>，归还后由 Comm 的空闲
/// 清扫收回设备，而不是由宿主决定设备生命周期。</para>
/// </summary>
public sealed class DeviceOwnershipBoundaryTests
{
    private static readonly string[] FrozenLeaseHolders =
    [
        "UotanStudio.Services.Devices.EdlConnectionCache+Entry.Parked",
        "UotanStudio.Services.Devices.MtkConnectionCache+Entry.Parked"
    ];

    [Fact]
    public void HostAssembly_LeaseHolders_MatchTheFrozenSet()
    {
        var assembly = typeof(App).Assembly;
        var holders = new List<string>();

        foreach (var type in assembly.GetTypes())
        {
            if (type.FullName is not { } typeName || typeName.Contains('<'))
            {
                continue;
            }

            foreach (var field in type.GetFields(BindingFlags.Instance | BindingFlags.Static | BindingFlags.Public
                | BindingFlags.NonPublic | BindingFlags.DeclaredOnly))
            {
                if (field.FieldType == typeof(DeviceLease))
                {
                    holders.Add(typeName + "." + field.Name);
                }
            }
        }

        holders.Sort(StringComparer.Ordinal);
        Assert.Equal(FrozenLeaseHolders, holders);
    }
}