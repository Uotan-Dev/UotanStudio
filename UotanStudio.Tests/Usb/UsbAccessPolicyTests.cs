using UotanStudio.Comm.Transports.Usb.Core;
using Xunit;

namespace UotanStudio.Tests.Usb;

public sealed class UsbAccessPolicyTests
{
    [Theory]
    [InlineData(0xff, 0x42, 1)]
    [InlineData(0xff, 0x50, 1)]
    [InlineData(0xDC, 0x02, 1)]
    public void RequireDirect_NoConfiguredPolicy_RejectsDebugBridgeInterface(byte interfaceClass, byte subclass, byte protocol)
    {
        Assert.Throws<IOException>(() =>
            UsbAccessPolicy.RequireDirect(interfaceClass, subclass, protocol, serial: null, configuredCheck: null));
    }

    [Theory]
    [InlineData(0xff, 0x00, 1)]
    [InlineData(0xff, 0x42, 2)]
    [InlineData(0xDC, 0x03, 1)]
    [InlineData(0xDC, 0x02, 2)]
    [InlineData(0x08, 0x06, 0x50)]
    public void RequireDirect_NoConfiguredPolicy_AllowsNonDebugInterface(byte interfaceClass, byte subclass, byte protocol)
    {
        UsbAccessPolicy.RequireDirect(interfaceClass, subclass, protocol, serial: null, configuredCheck: null);
    }

    [Fact]
    public void RequireDirect_ConfiguredPolicy_DelegatesDebugCableTriple()
    {
        byte? observedClass = null;
        byte? observedSubclass = null;
        byte? observedProtocol = null;
        string? observedSerial = null;

        UsbAccessPolicy.RequireDirect(0xDC, 0x02, 1, "SERIAL", (interfaceClass, subclass, protocol, serial) =>
        {
            observedClass = interfaceClass;
            observedSubclass = subclass;
            observedProtocol = protocol;
            observedSerial = serial;
        });

        Assert.Equal((byte?)0xDC, observedClass);
        Assert.Equal((byte?)0x02, observedSubclass);
        Assert.Equal((byte?)1, observedProtocol);
        Assert.Equal("SERIAL", observedSerial);
    }

    [Fact]
    public void RequireDirect_ConfiguredPolicyThrows_PropagatesIOException()
    {
        Assert.Throws<IOException>(() =>
            UsbAccessPolicy.RequireDirect(0xDC, 0x02, 1, "SERIAL", (_, _, _, _) => throw new IOException("refused")));
    }
}