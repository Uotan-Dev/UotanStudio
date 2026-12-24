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
    [InlineData(0x0403, 0x6015)]
    [InlineData(0x0403, 0x6042)]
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
    public void FtdiDeviceCard_PrefersChipModelOverTopologyDeviceName()
    {
        var device = new DeviceInfo(CreateBridgeEndpoint(0x6010));
        device.UsbDeviceName = "USB <-> Serial Converter";

        Assert.Equal("FT2232", device.ListTitle);
        Assert.Equal("FT2232 (bridge)", device.DisplayName);
        Assert.Equal("FTDI · bridge", device.ListSubtitle);

        device.Model = "FT2232H";

        Assert.Equal("FT2232H", device.ListTitle);
        Assert.Equal("FT2232H (bridge)", device.DisplayName);
        Assert.Equal("FTDI · bridge", device.ListSubtitle);
    }

    [Fact]
    public void FtdiSerial_PlaceholderConnectionsBeforePhysicalEndpoint_FindsRealSerial()
    {
        var port = CreateBridgeEndpoint(0x6010, "0000",
            @"\\?\ftdibus#vid_0403+pid_6010+ft2232hlb#0000#{86e0d1e0-8089-11d0-9ce4-08003e301f73}",
            "port", "usb-ftdi:0403:6010");
        var child = CreateBridgeEndpoint(0x6010, "0403:6010",
            @"\\?\usb#vid_0403&pid_6010&mi_00#a&27e111f9&0&0000#{219d0508-57a8-4ff5-97a1-bd86587c6c7e}",
            "mi00", "usb-ftdi:0403:6010");
        var physical = CreateBridgeEndpoint(0x6010, "ft2232hl",
            @"\\?\usb#vid_0403&pid_6010#ft2232hl#{a5dcbf10-6530-11d2-901f-00c04fb951ed}",
            "usb", "usb-ftdi:0403:6010");
        var device = new DeviceInfo([port, child, physical]);

        Assert.Equal("ft2232hl", device.FtdiSerial);
    }

    [Fact]
    public void EnsureFtdiConfiguration_NoLoader_MarksFailureWithoutLoadingState()
    {
        var device = new DeviceInfo(CreateBridgeEndpoint(0x6010));

        device.EnsureFtdiConfiguration();

        Assert.False(device.HasFtdiConfiguration);
        Assert.False(device.IsLoadingFtdiConfiguration);
        Assert.True(device.HasFtdiConfigurationFailed);
    }

    [Fact]
    public void EnsureFtdiConfiguration_SubscribedRequest_StartsOnceAndFailureClearsLoading()
    {
        var device = new DeviceInfo(CreateBridgeEndpoint(0x6010));
        var requests = 0;
        device.FtdiConfigurationRequested += (_, _) => requests++;

        device.EnsureFtdiConfiguration();
        device.EnsureFtdiConfiguration();

        Assert.Equal(1, requests);
        Assert.True(device.IsLoadingFtdiConfiguration);
        Assert.False(device.HasFtdiConfigurationFailed);

        device.MarkFtdiConfigurationFailed();

        Assert.False(device.IsLoadingFtdiConfiguration);
        Assert.True(device.HasFtdiConfigurationFailed);
    }

    [Fact]
    public void GroupPhysicalDevices_FtdiBridge_LeadsWithPhysicalUsbParent()
    {
        var port = CreateBridgeEndpoint(0x6010, "0000",
            @"\\?\ftdibus#vid_0403+pid_6010+ft2232hlb#0000#{86e0d1e0-8089-11d0-9ce4-08003e301f73}",
            "port", "usb-ftdi:0403:6010");
        var child = CreateBridgeEndpoint(0x6010, "0403:6010",
            @"\\?\usb#vid_0403&pid_6010&mi_00#a&27e111f9&0&0000#{219d0508-57a8-4ff5-97a1-bd86587c6c7e}",
            "mi00", "usb-ftdi:0403:6010");
        var physical = CreateBridgeEndpoint(0x6010, "ft2232hl",
            @"\\?\usb#vid_0403&pid_6010#ft2232hl#{a5dcbf10-6530-11d2-901f-00c04fb951ed}",
            "usb", "usb-ftdi:0403:6010");

        var groups = DeviceMonitorService.GroupPhysicalDevices([port, child, physical]);
        var group = Assert.Single(groups);

        Assert.Same(physical, group[0]);
        Assert.Equal(3, group.Count);
        var card = new DeviceInfo(group);
        Assert.Equal("ft2232hl", card.FtdiSerial);
        Assert.Equal("FT2232", card.Model);
        Assert.Equal("FT2232", card.ListTitle);
        Assert.Equal("FT2232HL · bridge", card.ListSubtitle);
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

    private static DetectedDevice CreateBridgeEndpoint(ushort productId, string serial = "FTDI",
        string? path = null, string? key = null, string? physicalId = null)
    {
        var identity = key ?? $"USB\\VID_0403&PID_{productId:X4}\\FTDI";
        var devicePath = path ?? $"usb#vid_0403&pid_{productId:x4}#ftdi";
        return new DetectedDevice
        {
            Key = identity,
            Serial = serial,
            PhysicalId = physicalId,
            Protocol = DeviceProtocolKind.Ftdi,
            Transport = DeviceTransportKind.Usb,
            VendorId = 0x0403,
            ProductId = productId,
            State = "bridge",
            Endpoint = new DeviceEndpoint
            {
                Source = "usb",
                Transport = "Native",
                Address = identity,
                Protocol = "ftdi",
                Usb = new UsbEndpointDetails(UsbApiKind.Native, devicePath, 0x0403, productId, null, null, null)
            }
        };
    }
}