using UotanStudio.Comm.Contracts;
using UotanStudio.Comm.Transports.Usb.Abstractions;
using Xunit;

namespace UotanStudio.Tests.Usb;

public sealed class UsbDeviceIdentityCompositeKeyTests
{
    [Fact]
    public void BuildPhysicalKey_SiblingCompositeInterfaces_KeepDistinctKeys()
    {
        var mi01 = CompositeInfo("mi_01", "a&99a5cf&0&0001");
        var mi03 = CompositeInfo("mi_03", "a&99a5cf&0&0003");

        var key01 = UsbDeviceIdentity.BuildPhysicalKey(mi01);
        var key03 = UsbDeviceIdentity.BuildPhysicalKey(mi03);

        Assert.NotEqual(key01, key03);
        Assert.EndsWith("|MI01", key01);
        Assert.EndsWith("|MI03", key03);
    }

    [Fact]
    public void BuildPhysicalKey_SameCompositeInterfaceUnderTwoClassGuids_ShareKey()
    {
        var winusb = CompositeInfo("mi_03", "a&99a5cf&0&0003",
            "{dee824ef-729b-4a0e-9c14-b7117d33a817}");
        var newCombi = CompositeInfo("mi_03", "a&99a5cf&0&0003",
            "{7eaff726-34cc-4204-b09d-f95471b873cf}");

        Assert.Equal(UsbDeviceIdentity.BuildPhysicalKey(winusb), UsbDeviceIdentity.BuildPhysicalKey(newCombi));
    }

    [Fact]
    public void BuildPhysicalKey_DeviceWithoutCompositeInterface_KeepsExistingShape()
    {
        var info = new UsbDeviceInfo
        {
            ApiName = "native",
            SourceApiKind = UsbApiKind.Native,
            DevicePath = "\\\\?\\usb#vid_18d1&pid_4ee7#serial",
            SerialNumber = "serial",
            VendorId = 0x18D1,
            ProductId = 0x4EE7
        };

        Assert.Equal("18D1|4EE7|||serial", UsbDeviceIdentity.BuildPhysicalKey(info));
    }

    [Fact]
    public void BuildPhysicalKey_SeriallessCompositeInterfaces_KeepDistinctKeys()
    {
        var mi01 = CompositeInfo("mi_01", "a&99a5cf&0&0001", serial: null);
        var mi03 = CompositeInfo("mi_03", "a&99a5cf&0&0003", serial: null);

        Assert.NotEqual(UsbDeviceIdentity.BuildPhysicalKey(mi01), UsbDeviceIdentity.BuildPhysicalKey(mi03));
    }

    private static UsbDeviceInfo CompositeInfo(string interfaceTag, string instanceTail,
        string classGuid = "{dee824ef-729b-4a0e-9c14-b7117d33a817}", string? serial = "00000011C27499CF0000000000000000")
        => new()
        {
            ApiName = "native",
            SourceApiKind = UsbApiKind.Native,
            DevicePath = $"\\\\?\\usb#vid_0421&pid_0661&{interfaceTag}#{instanceTail}#{classGuid}",
            SerialNumber = serial,
            VendorId = 0x0421,
            ProductId = 0x0661,
            InterfaceClass = 0xff,
            InterfaceSubClass = 0xff,
            InterfaceProtocol = 0xff
        };
}