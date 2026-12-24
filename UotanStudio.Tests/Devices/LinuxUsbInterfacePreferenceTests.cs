using UotanStudio.Comm.Transports.Usb.Backend.Linux;
using Xunit;

namespace UotanStudio.Tests.Devices;

public sealed class LinuxUsbInterfacePreferenceTests
{
    [Fact]
    public void TryParseDescriptor_CompositePhoneWithPtpFirst_BindsTheAdbInterface()
    {
        var descriptor = BuildDescriptor([(0x00, 0x06, 0x01, 0x01), (0x01, 0xff, 0x42, 0x01)]);

        var info = LinuxUsbFinder.TryParseDescriptor(descriptor, descriptor.Length, filter: null);

        Assert.NotNull(info);
        Assert.Equal(0xff, info.InterfaceClass);
        Assert.Equal(0x42, info.InterfaceSubClass);
        Assert.Equal(0x01, info.InterfaceProtocol);
        Assert.Equal(0x01, info.InterfaceId);
        Assert.Equal(0x86, info.EndpointIn);
        Assert.Equal(0x03, info.EndpointOut);
    }

    [Fact]
    public void TryParseDescriptor_CompositeWithHdcAndAdb_PrefersTheFirstDebugBridgeInterface()
    {
        var descriptor = BuildDescriptor([(0x00, 0x06, 0x01, 0x01), (0x01, 0xff, 0x50, 0x01), (0x02, 0xff, 0x42, 0x01)]);

        var info = LinuxUsbFinder.TryParseDescriptor(descriptor, descriptor.Length, filter: null);

        Assert.NotNull(info);
        Assert.Equal(0xff, info.InterfaceClass);
        Assert.True(info.InterfaceSubClass is 0x42 or 0x50);
        Assert.NotEqual(0x06, info.InterfaceClass);
    }

    [Fact]
    public void TryParseDescriptor_PtpOnlyDevice_StillReturnsTheBulkInterface()
    {
        var descriptor = BuildDescriptor([(0x00, 0x06, 0x01, 0x01)]);

        var info = LinuxUsbFinder.TryParseDescriptor(descriptor, descriptor.Length, filter: null);

        Assert.NotNull(info);
        Assert.Equal(0x06, info.InterfaceClass);
        Assert.Equal(0x01, info.InterfaceProtocol);
    }

    [Fact]
    public void TryParseDescriptor_InterruptEndpointBeforeBulkPair_SelectsOnlyBulkEndpoints()
    {
        var descriptor = BuildDescriptorWithEndpoints(
            (0x01, 0xff, 0x42, 0x01),
            [(0x86, 0x03), (0x03, 0x02), (0x85, 0x02)]);

        var info = LinuxUsbFinder.TryParseDescriptor(descriptor, descriptor.Length, filter: null);

        Assert.NotNull(info);
        Assert.Equal(0x85, info.EndpointIn);
        Assert.Equal(0x03, info.EndpointOut);
    }

    [Fact]
    public void TryParseDescriptor_InterfaceWithOnlyInterruptInAndBulkOut_ReturnsNull()
    {
        var descriptor = BuildDescriptorWithEndpoints(
            (0x01, 0xff, 0x42, 0x01),
            [(0x86, 0x03), (0x03, 0x02)]);

        var info = LinuxUsbFinder.TryParseDescriptor(descriptor, descriptor.Length, filter: null);

        Assert.Null(info);
    }

    private static byte[] BuildDescriptor((byte Number, byte Class, byte SubClass, byte Protocol)[] interfaces)
    {
        var configuration = new List<byte>();
        var interfaceBlocks = new List<byte[]>();
        foreach (var iface in interfaces)
        {
            var block = new List<byte>
            {
                9, 0x04, iface.Number, 0x00, 0x02, iface.Class, iface.SubClass, iface.Protocol, 0x00,
                7, 0x05, 0x86, 0x02, 0x00, 0x02, 0x00,
                7, 0x05, 0x03, 0x02, 0x00, 0x02, 0x00
            };
            interfaceBlocks.Add([.. block]);
        }

        const byte configurationValue = 1;
        var totalLength = 9 + interfaceBlocks.Sum(static block => block.Length);
        configuration.AddRange([9, 0x02, (byte)(totalLength & 0xff), (byte)(totalLength >> 8),
            (byte)interfaces.Length, configurationValue, 0x00, 0x80, 0x32]);
        foreach (var block in interfaceBlocks)
        {
            configuration.AddRange(block);
        }

        var device = new byte[18];
        device[0] = 18;
        device[1] = 0x01;
        device[17] = 1;
        device[8] = 0xD1;
        device[9] = 0x18;
        device[10] = 0xE2;
        device[11] = 0x4E;

        return [.. device, .. configuration];
    }

    private static byte[] BuildDescriptorWithEndpoints(
        (byte Number, byte Class, byte SubClass, byte Protocol) iface,
        (byte Address, byte Attributes)[] endpoints)
    {
        var block = new List<byte>
        {
            9, 0x04, iface.Number, 0x00, (byte)endpoints.Length, iface.Class, iface.SubClass, iface.Protocol, 0x00
        };
        foreach (var (address, attributes) in endpoints)
        {
            block.AddRange([7, 0x05, address, attributes, 0x00, 0x02, 0x00]);
        }

        const byte configurationValue = 1;
        var totalLength = 9 + block.Count;
        var configuration = new List<byte>
        {
            9, 0x02, (byte)(totalLength & 0xff), (byte)(totalLength >> 8),
            1, configurationValue, 0x00, 0x80, 0x32
        };
        configuration.AddRange(block);

        var device = new byte[18];
        device[0] = 18;
        device[1] = 0x01;
        device[17] = 1;
        device[8] = 0xD1;
        device[9] = 0x18;
        device[10] = 0xE2;
        device[11] = 0x4E;

        return [.. device, .. configuration];
    }
}