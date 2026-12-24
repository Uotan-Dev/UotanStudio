using UotanStudio.Comm.Transports.Usb.Backend.Android;
using UotanStudio.Comm.Transports.Usb.Backend.MacOS;
using Xunit;

namespace UotanStudio.Tests.Usb;

public sealed class UsbMaxPacketSizeTests
{
    [Fact]
    public void ParseEndpointDescriptors_AdbBulkPair_ReadsOutboundMaxPacketSize()
    {
        var descriptor = BuildConfiguration(
            InterfaceBlock(0, 0, 0xff, 0x42, 0x01, (0x81, 0x02, 512), (0x02, 0x02, 512)),
            InterfaceBlock(1, 0, 0xff, 0x50, 0x01, (0x82, 0x02, 512), (0x03, 0x02, 512)));

        var endpoints = UsbHostDevice.ParseEndpointDescriptors(descriptor, interfaceNumber: 0, alternateSetting: 0, numEndpoints: 2);

        Assert.Equal(2, endpoints.Count);
        Assert.Equal((byte)0x81, endpoints[0].Address);
        Assert.Equal((byte)0x02, endpoints[0].Type);
        Assert.Equal((ushort)512, endpoints[0].MaxPacketSize);
        Assert.Equal((byte)0x02, endpoints[1].Address);
        Assert.Equal((byte)0x02, endpoints[1].Type);
        Assert.Equal((ushort)512, endpoints[1].MaxPacketSize);
    }

    [Fact]
    public void ParseEndpointDescriptors_SuperSpeedCompanion_IsSkippedBetweenEndpoints()
    {
        var interfaceBlock = new byte[]
        {
            9, 0x04, 0x00, 0x00, 0x02, 0xff, 0x42, 0x01, 0x00,
            7, 0x05, 0x02, 0x02, 0x00, 0x02, 0x00,
            6, 0x30, 0x00, 0x00, 0x00, 0x00,
            7, 0x05, 0x81, 0x02, 0x00, 0x02, 0x00
        };
        var descriptor = BuildConfiguration(interfaceBlock);

        var endpoints = UsbHostDevice.ParseEndpointDescriptors(descriptor, interfaceNumber: 0, alternateSetting: 0, numEndpoints: 2);

        Assert.Equal(2, endpoints.Count);
        Assert.Equal((byte)0x02, endpoints[0].Address);
        Assert.Equal((byte)0x81, endpoints[1].Address);
        Assert.Equal((ushort)512, endpoints[1].MaxPacketSize);
    }

    [Fact]
    public void ParseEndpointDescriptors_AlternateSettingOne_SelectsThatSettingEndpoints()
    {
        var descriptor = BuildConfiguration(
            InterfaceBlock(0, 0, 0xff, 0x42, 0x01, (0x81, 0x02, 64), (0x02, 0x02, 64)),
            InterfaceBlock(0, 1, 0xff, 0x42, 0x01, (0x81, 0x02, 512), (0x02, 0x02, 512)));

        var endpoints = UsbHostDevice.ParseEndpointDescriptors(descriptor, interfaceNumber: 0, alternateSetting: 1, numEndpoints: 2);

        Assert.Equal(2, endpoints.Count);
        Assert.Equal((ushort)512, endpoints[0].MaxPacketSize);
        Assert.Equal((ushort)512, endpoints[1].MaxPacketSize);
    }

    [Fact]
    public void BuildEndpointInfos_AndroidInterfaceRecord_KeepsPlatformMaxPacketSize()
    {
        var source = new AndroidUsbInterfaceRecord(
            0,
            0xff,
            0x42,
            0x01,
            [new AndroidUsbEndpointRecord(0x02, 512), new AndroidUsbEndpointRecord(0x81, 512)]);

        var endpoints = AndroidUsbFinder.BuildEndpointInfos(source);

        Assert.Equal(2, endpoints.Count);
        Assert.Equal((byte)0x02, endpoints[0].EndpointAddress);
        Assert.Equal((ushort)512, endpoints[0].MaxPacketSize);
        Assert.Equal((byte)0x81, endpoints[1].EndpointAddress);
        Assert.Equal((ushort)512, endpoints[1].MaxPacketSize);
    }

    private static byte[] BuildConfiguration(params byte[][] interfaceBlocks)
    {
        var body = interfaceBlocks.SelectMany(block => block).ToArray();
        var total = 9 + body.Length;
        var configuration = new List<byte>
        {
            9, 0x02, (byte)(total & 0xff), (byte)(total >> 8),
            (byte)interfaceBlocks.Length, 1, 0x00, 0x80, 0x32
        };
        configuration.AddRange(body);
        return [.. configuration];
    }

    private static byte[] InterfaceBlock(
        byte number,
        byte alternateSetting,
        byte interfaceClass,
        byte subClass,
        byte protocol,
        params (byte Address, byte Attributes, ushort MaxPacketSize)[] endpoints)
    {
        var block = new List<byte>
        {
            9, 0x04, number, alternateSetting, (byte)endpoints.Length,
            interfaceClass, subClass, protocol, 0x00
        };
        foreach (var (address, attributes, maxPacketSize) in endpoints)
        {
            block.AddRange([7, 0x05, address, attributes, (byte)(maxPacketSize & 0xff), (byte)(maxPacketSize >> 8), 0x00]);
        }

        return [.. block];
    }
}