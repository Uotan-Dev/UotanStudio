using UotanStudio.Comm.Contracts;
using UotanStudio.Comm.Knowledge.Ports;
using UotanStudio.Services.Devices;
using UotanStudio.ViewModels.Shell.Devices;
using Xunit;

namespace UotanStudio.Tests.Devices;

/// <summary>
/// Guards the mapping that lets an FTDI bridge survive device discovery: the shared classifier names it
/// "ftdi", the monitor maps that token to a protocol kind, and the device row renders a stable label
/// instead of throwing on an unhandled protocol.
/// <para>守护让 FTDI 桥接芯片得以通过设备发现的映射链路：共享分类器命名为「ftdi」，监视器把该标记映射为协议类型，
/// 设备行渲染稳定标签而不是因未处理的协议抛异常。</para>
/// </summary>
public sealed class FtdiDiscoveryTests
{
    [Theory]
    [InlineData(0x0403, 0x6010)]
    [InlineData(0x0403, 0x6014)]
    [InlineData(0x0403, 0x6001)]
    public void Classifier_NamesKnownBridge_Ftdi(ushort vendorId, ushort productId)
    {
        Assert.Equal("ftdi", UsbProtocolClassifier.Classify(vendorId, productId, null, null, null));
    }

    [Fact]
    public void MonitorMapsFtdiTokenToProtocol()
    {
        Assert.Equal(DeviceProtocolKind.Ftdi, DeviceMonitorService.ProtocolKindFromToken("ftdi"));
    }

    [Fact]
    public void FtdiDeviceRow_HasStableModeLabelAndNoServerRoute()
    {
        var device = new DetectedDevice
        {
            Key = @"USB\VID_0403&PID_6010\FT2232HL",
            Serial = "FT2232HL",
            Protocol = DeviceProtocolKind.Ftdi,
            Transport = DeviceTransportKind.Usb,
            VendorId = 0x0403,
            ProductId = 0x6010,
            State = "bridge"
        };

        Assert.Equal("FTDI", device.ProtocolLabel);
        Assert.False(device.UsesServer);
        Assert.Contains("FTDI", device.ConnectionLabel);
    }

    [Fact]
    public void ExpectedEndpointProtocol_Ftdi_DoesNotThrow()
    {
        Assert.Equal("ftdi", DeviceMonitorService.ExpectedEndpointProtocol(DeviceProtocolKind.Ftdi));
    }

    [Fact]
    public void FtdiDeviceCard_HasBrandAndConservativeModelBeforeEepromRead()
    {
        var device = new DeviceInfo(CreateBridgeEndpoint(0x6010));

        Assert.True(device.IsFtdiBridge);
        Assert.Equal("FTDI", device.Brand);
        Assert.Equal("FT2232", device.Model);
    }

    [Fact]
    public void FtdiDeviceCard_KeepsBrandAndModelWhenConnectionChanges()
    {
        var device = new DeviceInfo(CreateBridgeEndpoint(0x6014));
        Assert.Equal("FTDI", device.Brand);
        Assert.Equal("FT232H", device.Model);

        device.ResetSystemDetails();

        Assert.Equal("FTDI", device.Brand);
        Assert.Equal("FT232H", device.Model);
    }

    [Fact]
    public void NonFtdiDeviceCard_UsesUsbVendorAsBrandWithoutInventingAModel()
    {
        var device = new DeviceInfo(new DetectedDevice
        {
            Key = "adb:serial",
            Serial = "serial",
            Protocol = DeviceProtocolKind.Adb,
            Transport = DeviceTransportKind.Usb,
            VendorId = 0x1782,
            ProductId = 0x4D00,
            Endpoint = new DeviceEndpoint
            {
                Source = "usb",
                Transport = "Native",
                Address = "adb:serial",
                Protocol = "adb",
                Usb = new UsbEndpointDetails(UsbApiKind.Native, "usb#vid_1782&pid_4d00#serial", 0x1782, 0x4D00,
                    null, null, null)
            }
        });

        Assert.False(device.IsFtdiBridge);
        Assert.Equal("UNISOC", device.Brand);
        Assert.Empty(device.Model);
        Assert.False(device.HasDistinctVendorName);
    }

    [Theory]
    [InlineData(0x05C6, DeviceProtocolKind.Edl, "Qualcomm")]
    [InlineData(0x18D1, DeviceProtocolKind.Fastboot, "Google")]
    [InlineData(0x0E8D, DeviceProtocolKind.Mtk, "MediaTek")]
    [InlineData(0x1F3A, DeviceProtocolKind.Sunxi, "Allwinner")]
    public void DownloadModeCards_SeedBrandFromUsbVendor(ushort vendorId, DeviceProtocolKind protocol,
        string brand)
    {
        var device = new DeviceInfo(new DetectedDevice
        {
            Key = $"usb:{vendorId:X4}",
            Serial = "serial",
            Protocol = protocol,
            Transport = DeviceTransportKind.Usb,
            VendorId = vendorId,
            ProductId = 0x1234
        });

        Assert.Equal(brand, device.Brand);
        Assert.Empty(device.Model);
    }

    [Fact]
    public void DeviceCard_KeepsUsbVendorBrandAcrossConnectionReset()
    {
        var device = new DeviceInfo(new DetectedDevice
        {
            Key = "usb:05C6",
            Serial = "serial",
            Protocol = DeviceProtocolKind.Edl,
            Transport = DeviceTransportKind.Usb,
            VendorId = 0x05C6,
            ProductId = 0x9008
        });

        device.ResetSystemDetails();

        Assert.Equal("Qualcomm", device.Brand);
    }

    [Fact]
    public void DeviceCard_ShowsDistinctVendorRowAfterProtocolOverridesBrand()
    {
        var device = new DeviceInfo(new DetectedDevice
        {
            Key = "usb:2717",
            Serial = "serial",
            Protocol = DeviceProtocolKind.Adb,
            Transport = DeviceTransportKind.Usb,
            VendorId = 0x2717,
            ProductId = 0x4D00
        });

        Assert.False(device.HasDistinctVendorName);
        device.Brand = "Redmi";
        Assert.True(device.HasDistinctVendorName);
    }

    private static DetectedDevice CreateBridgeEndpoint(ushort productId) => new()
    {
        Key = $"USB\\VID_0403&PID_{productId:X4}\\FTDI",
        Serial = "FTDI",
        Protocol = DeviceProtocolKind.Ftdi,
        Transport = DeviceTransportKind.Usb,
        VendorId = 0x0403,
        ProductId = productId,
        State = "bridge",
        Endpoint = new DeviceEndpoint
        {
            Source = "usb",
            Transport = "Native",
            Address = $"USB\\VID_0403&PID_{productId:X4}\\FTDI",
            Protocol = "ftdi",
            Usb = new UsbEndpointDetails(UsbApiKind.Native, $"usb#vid_0403&pid_{productId:x4}#ftdi", 0x0403,
                productId, null, null, null)
        }
    };
}