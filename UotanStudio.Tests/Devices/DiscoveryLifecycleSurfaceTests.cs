using System.Reflection;
using UotanStudio.Comm.Contracts;
using UotanStudio.Comm.Devices.BringUp;
using UotanStudio.Comm.Devices.Services;
using UotanStudio.Comm.Protocols.WindowsPhone;
using Xunit;

namespace UotanStudio.Tests.Devices;

/// <summary>
/// Freezes the public bring-up surface: one generic entry point, no vendor-named entry points. Without this gate the
/// special cases the lifecycle replaced would creep back as "just one more public method".
/// <para>冻结公开拉起面：一个通用入口，没有厂商命名入口。缺少本门禁时，生命周期所替代的特判会以"再加一个公开方法"
/// 的形式回潮。</para>
/// </summary>
public sealed class DiscoveryLifecycleSurfaceTests
{
    private static readonly string[] ForbiddenNameFragments =
    [
        "HandshakeMtk",
        "HandshakeUnisoc",
        "AttachUnisocFdl2",
        "OpenVcomLease",
        "ResolveMtkSerialPort",
    ];

    [Fact]
    public void DeviceControllerPublicSurface_CarriesNoVendorNamedBringUpEntryPoint()
    {
        var publicMethodNames = typeof(DeviceController)
            .GetMethods(BindingFlags.Public | BindingFlags.Instance | BindingFlags.Static)
            .Select(method => method.Name)
            .Distinct(StringComparer.Ordinal)
            .ToArray();

        Assert.NotEmpty(publicMethodNames);
        foreach (var fragment in ForbiddenNameFragments)
        {
            Assert.DoesNotContain(publicMethodNames, name => name.Contains(fragment, StringComparison.Ordinal));
        }
    }

    [Fact]
    public void DeviceControllerPublicSurface_ExposesTheSingleGenericBringUpEntryPoint()
    {
        var method = typeof(DeviceController).GetMethod(
            "BringUpAsync",
            [typeof(DeviceBringUpSignal), typeof(CancellationToken)]);

        Assert.NotNull(method);
        Assert.Equal(typeof(Task<DeviceLease?>), method!.ReturnType);
    }

    [Fact]
    public void DeviceControllerPublicSurface_ResolvesBoundSerialPortsUnderANeutralName()
    {
        var method = typeof(DeviceController).GetMethod(
            "ResolveBoundSerialPort",
            [typeof(UotanStudio.Comm.Contracts.UsbDeviceInfo)]);

        Assert.NotNull(method);
        Assert.Equal(typeof(string), method!.ReturnType);
    }

    [Fact]
    public void DeviceControllerPublicSurface_ExposesCustodyCommandOperationAndStreamPorts()
    {
        var types = typeof(DeviceController);

        Assert.NotNull(types.GetProperty("SettledDevices"));
        Assert.NotNull(types.GetProperty("Commands"));
        Assert.NotNull(types.GetProperty("Operations"));
        Assert.NotNull(types.GetProperty("Streams"));
        Assert.NotNull(types.GetMethod("SettleAsync", [typeof(DeviceBringUpSignal), typeof(CancellationToken)]));
        Assert.NotNull(types.GetMethod("SettleByKeyAsync",
            [typeof(string), typeof(DeviceSessionKind), typeof(CancellationToken)]));
        Assert.NotNull(types.GetMethod("SettleLease", [typeof(DeviceLease), typeof(DeviceSessionKind)]));
        Assert.NotNull(types.GetMethod("ReleaseSettledDeviceAsync",
            [typeof(DeviceEndpointId), typeof(CancellationToken)]));
    }

    [Fact]
    public void DeviceControllerPublicSurface_ExposesTheWindowsPhoneInfoQuery()
    {
        var method = typeof(DeviceController).GetMethod(
            "QueryWindowsPhoneInfoAsync",
            [typeof(string), typeof(CancellationToken)]);

        Assert.NotNull(method);
        Assert.Equal(typeof(Task<WindowsPhoneDeviceInfo>), method!.ReturnType);
    }

    [Fact]
    public void IDeviceBringUpPolicy_SeparatesProtocolIdentityFromVendorIdentity()
    {
        var properties = typeof(IDeviceBringUpPolicy).GetProperties().Select(property => property.Name).ToArray();

        Assert.Equal(["ProtocolToken", "SessionKind", "SupportsSerialTransport"], properties.Order(StringComparer.Ordinal));
    }
}