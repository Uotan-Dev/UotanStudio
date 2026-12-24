using UotanStudio.Services.Devices;
using UotanStudio.ViewModels.Shell.Devices;
using Xunit;

namespace UotanStudio.Tests.Devices;

public class DeviceProtocolMappingTests
{
    [Fact]
    public void ProtocolLabel_EveryDefinedProtocol_ProducesANonEmptyLabel()
    {
        foreach (DeviceProtocolKind protocol in Enum.GetValues<DeviceProtocolKind>())
        {
            var device = new DetectedDevice
            {
                Key = "usb:test",
                Serial = "test",
                Protocol = protocol,
                Transport = DeviceTransportKind.Usb
            };

            Assert.False(string.IsNullOrWhiteSpace(device.ProtocolLabel), protocol.ToString());
        }
    }

    [Theory]
    [InlineData(DeviceProtocolKind.Adb, "ADB")]
    [InlineData(DeviceProtocolKind.Hdc, "HDC")]
    [InlineData(DeviceProtocolKind.Fastboot, "Fastboot")]
    [InlineData(DeviceProtocolKind.Edl, "EDL")]
    [InlineData(DeviceProtocolKind.Rkdl, "RKDL")]
    [InlineData(DeviceProtocolKind.Mtk, "MediaTek")]
    public void ProtocolLabel_KnownProtocol_ReportsItsDisplayName(DeviceProtocolKind protocol, string expected)
    {
        var device = new DetectedDevice
        {
            Key = "usb:test",
            Serial = "test",
            Protocol = protocol,
            Transport = DeviceTransportKind.Usb
        };

        Assert.Equal(expected, device.ProtocolLabel);
    }

    [Fact]
    public void ExpectedEndpointProtocol_EveryDefinedProtocol_MapsToADiscoveryProtocolText()
    {
        foreach (DeviceProtocolKind protocol in Enum.GetValues<DeviceProtocolKind>())
        {
            Assert.False(
                string.IsNullOrWhiteSpace(DeviceMonitorService.ExpectedEndpointProtocol(protocol)),
                protocol.ToString());
        }
    }

    [Theory]
    [InlineData(DeviceProtocolKind.Adb, "adb")]
    [InlineData(DeviceProtocolKind.Hdc, "hdc")]
    [InlineData(DeviceProtocolKind.Fastboot, "fastboot")]
    [InlineData(DeviceProtocolKind.Edl, "edl")]
    [InlineData(DeviceProtocolKind.Rkdl, "rkdl")]
    [InlineData(DeviceProtocolKind.Mtk, "mtk")]
    public void ExpectedEndpointProtocol_KnownProtocol_MatchesDiscoveryText(
        DeviceProtocolKind protocol, string expected)
        => Assert.Equal(expected, DeviceMonitorService.ExpectedEndpointProtocol(protocol));

    [Theory]
    [InlineData(DeviceProtocolKind.Adb, "usb:adb", "Android")]
    [InlineData(DeviceProtocolKind.Adb, "adb:serial", "ADB server")]
    [InlineData(DeviceProtocolKind.Hdc, "usb:hdc", "HarmonyOS")]
    [InlineData(DeviceProtocolKind.Hdc, "hdc:serial", "HDC server")]
    [InlineData(DeviceProtocolKind.WindowsPhone, "usb:wp", "Windows Phone")]
    public void DeviceInfoMode_DirectBridgesNamePlatformAndServerRoutesKeepTheirLabels(
        DeviceProtocolKind protocol, string key, string expected)
    {
        var device = new DeviceInfo(new DetectedDevice
        {
            Key = key,
            Serial = "test",
            Protocol = protocol,
            Transport = DeviceTransportKind.Usb
        });

        Assert.Equal(expected, device.Mode);
    }

    [Fact]
    public void DeviceInfoMode_MtkDevice_ReportsLabelWithoutThrowing()
    {
        var device = new DeviceInfo(new DetectedDevice
        {
            Key = "mtk:test",
            Serial = "test",
            Protocol = DeviceProtocolKind.Mtk,
            Transport = DeviceTransportKind.Usb,
            State = "brom"
        });

        Assert.True(device.IsMtk);
        Assert.Equal("MediaTek", device.Mode);
        Assert.Equal("MediaTek", device.MtkBadge);
        Assert.Contains("brom", device.Device.DisplayName, StringComparison.Ordinal);
    }

    [Fact]
    public void MtkInfo_SetThenSwitchEndpoint_ClearsEndpointSpecificValues()
    {
        var first = new DetectedDevice
        {
            Key = "mtk:first",
            Serial = "first",
            Protocol = DeviceProtocolKind.Mtk,
            Transport = DeviceTransportKind.Usb
        };
        var second = new DetectedDevice
        {
            Key = "mtk:second",
            Serial = "second",
            Protocol = DeviceProtocolKind.Mtk,
            Transport = DeviceTransportKind.Usb
        };
        var device = new DeviceInfo([first, second]);

        Assert.False(device.HasMtkInfo);
        device.SetMtkInfo(new UotanStudio.Comm.Protocols.Mtk.MtkDeviceInfo(0x8A00, 0x0001, 1, 2, 0x17,
            BlVersion: 0x1D, BromVersion: 0xFF,
            Meid: [0xA1, 0xB2, 0xC3, 0xD4], Socid: [0x0F]));
        Assert.True(device.HasMtkInfo);
        Assert.Equal("0x8A00 / 0x0001", device.MtkHardware);
        Assert.Equal("1 / 2", device.MtkFirmware);
        Assert.Equal("SBC=1 SLA=1 DAA=1 CERT=1", device.MtkSecurityBits);
        Assert.Equal("0x1D", device.MtkBootLoaderVersion);
        Assert.Equal("0xFF", device.MtkBootRomVersion);
        Assert.Equal("a1b2c3d4", device.MtkMeidHex);
        Assert.Equal("0f", device.MtkSocidHex);

        device.SelectedConnection = second;

        Assert.False(device.HasMtkInfo);
        Assert.Equal(string.Empty, device.MtkHardware);
        Assert.Equal(string.Empty, device.MtkFirmware);
        Assert.Equal(string.Empty, device.MtkSecurityBits);
        Assert.Equal(string.Empty, device.MtkBootLoaderVersion);
        Assert.Equal(string.Empty, device.MtkBootRomVersion);
        Assert.Equal(string.Empty, device.MtkMeidHex);
        Assert.Equal(string.Empty, device.MtkSocidHex);
    }

    [Fact]
    public void MtkInfo_HandshakeWithoutVersionBytes_LeavesTheVersionRowsEmpty()
    {
        var device = new DeviceInfo([new DetectedDevice
        {
            Key = "mtk:only",
            Serial = "only",
            Protocol = DeviceProtocolKind.Mtk,
            Transport = DeviceTransportKind.Usb
        }]);

        device.SetMtkInfo(new UotanStudio.Comm.Protocols.Mtk.MtkDeviceInfo(0x8A00, 0x0001, 1, 2, 0x17));

        Assert.True(device.HasMtkInfo);
        Assert.Equal(string.Empty, device.MtkBootLoaderVersion);
        Assert.Equal(string.Empty, device.MtkBootRomVersion);
    }

    [Fact]
    public void MtkInfo_HandshakeWithoutIdentifiers_LeavesTheIdentifierRowsEmpty()
    {
        var device = new DeviceInfo([new DetectedDevice
        {
            Key = "mtk:only",
            Serial = "only",
            Protocol = DeviceProtocolKind.Mtk,
            Transport = DeviceTransportKind.Usb
        }]);

        device.SetMtkInfo(new UotanStudio.Comm.Protocols.Mtk.MtkDeviceInfo(0x8A00, 0x0001, 1, 2, 0x17,
            BlVersion: 0x1D, BromVersion: 0xFF));

        Assert.Equal(string.Empty, device.MtkMeidHex);
        Assert.Equal(string.Empty, device.MtkSocidHex);
    }

    [Theory]
    [InlineData("brom", false, true)]
    [InlineData("preloader", false, true)]
    [InlineData("brom", true, false)]
    [InlineData("preloader", true, false)]
    [InlineData("da", false, false)]
    [InlineData("logging", false, false)]
    [InlineData("adb", false, false)]
    [InlineData("", false, false)]
    public void ShouldQueryMtkIdentity_GatedOnDescriptorStateAndFreshness(
        string state, bool hasMtkInfo, bool expected)
        => Assert.Equal(expected, DeviceViewModel.ShouldQueryMtkIdentity(state, hasMtkInfo));

    [Fact]
    public void SelectedConnection_AdbToEdl_ClearsSystemDetails()
    {
        var adb = new DetectedDevice
        {
            Key = "adb:first",
            Serial = "first",
            Protocol = DeviceProtocolKind.Adb,
            Transport = DeviceTransportKind.Usb
        };
        var edl = new DetectedDevice
        {
            Key = "edl:second",
            Serial = "second",
            Protocol = DeviceProtocolKind.Edl,
            Transport = DeviceTransportKind.Usb
        };
        var device = new DeviceInfo([adb, edl]);
        device.Brand = "OnePlus";
        device.Model = "OnePlus 13";
        device.SystemVersion = "15";
        device.BatteryText = "3.9 V";
        device.HasSu = true;

        device.SelectedConnection = edl;

        Assert.Equal(string.Empty, device.Model);
        Assert.Equal(string.Empty, device.Brand);
        Assert.Equal(string.Empty, device.SystemVersion);
        Assert.Equal("--", device.BatteryText);
        Assert.False(device.HasSu);
    }

    [Fact]
    public void SelectedConnection_ReadEndpointThenSwitchAwayAndBack_RestoresThatEndpointsReadings()
    {
        var adb = new DetectedDevice
        {
            Key = "adb:first",
            Serial = "first",
            Protocol = DeviceProtocolKind.Adb,
            Transport = DeviceTransportKind.Usb
        };
        var edl = new DetectedDevice
        {
            Key = "edl:second",
            Serial = "second",
            Protocol = DeviceProtocolKind.Edl,
            Transport = DeviceTransportKind.Usb
        };
        var device = new DeviceInfo([adb, edl]);
        device.Brand = "OnePlus";
        device.Model = "OnePlus 13";
        device.SystemVersion = "15";
        device.BatteryLevel = 64;
        device.BatteryText = "3.9 V";
        device.HasSu = true;

        device.SelectedConnection = edl;

        Assert.Equal(string.Empty, device.Model);
        Assert.Equal("--", device.BatteryText);

        device.SelectedConnection = adb;

        Assert.Equal("OnePlus", device.Brand);
        Assert.Equal("OnePlus 13", device.Model);
        Assert.Equal("15", device.SystemVersion);
        Assert.Equal(64, device.BatteryLevel);
        Assert.Equal("3.9 V", device.BatteryText);
        Assert.True(device.HasSu);
    }

    [Fact]
    public void SelectedConnection_UnreadEndpoint_DoesNotBorrowThePreviousEndpointsReadings()
    {
        var adb = new DetectedDevice
        {
            Key = "adb:first",
            Serial = "first",
            Protocol = DeviceProtocolKind.Adb,
            Transport = DeviceTransportKind.Usb
        };
        var edl = new DetectedDevice
        {
            Key = "edl:second",
            Serial = "second",
            Protocol = DeviceProtocolKind.Edl,
            Transport = DeviceTransportKind.Usb
        };
        var device = new DeviceInfo([adb, edl]);
        device.Model = "OnePlus 13";
        device.SystemVersion = "15";

        device.SelectedConnection = edl;

        Assert.Equal(string.Empty, device.Model);
        Assert.Equal(string.Empty, device.SystemVersion);
        Assert.Equal("--", device.BatteryText);
    }

    [Fact]
    public void AdoptCollectedDetails_ReplacementRowForSameEndpoint_KeepsTheReadingsAlreadyCollected()
    {
        var adb = new DetectedDevice
        {
            Key = "adb:first",
            Serial = "first",
            Protocol = DeviceProtocolKind.Adb,
            Transport = DeviceTransportKind.Usb
        };
        var edl = new DetectedDevice
        {
            Key = "edl:second",
            Serial = "second",
            Protocol = DeviceProtocolKind.Edl,
            Transport = DeviceTransportKind.Usb
        };
        var previous = new DeviceInfo([adb, edl]);
        previous.Model = "OnePlus 13";
        previous.SystemVersion = "15";
        previous.BatteryText = "3.9 V";

        var replacement = new DeviceInfo([adb, edl]);
        replacement.AdoptCollectedDetails(previous);

        Assert.Equal("OnePlus 13", replacement.Model);
        Assert.Equal("15", replacement.SystemVersion);
        Assert.Equal("3.9 V", replacement.BatteryText);

        replacement.SelectedConnection = edl;
        Assert.Equal(string.Empty, replacement.Model);
        replacement.SelectedConnection = adb;
        Assert.Equal("OnePlus 13", replacement.Model);
    }

    [Fact]
    public void SelectedConnection_EmptyPanelThenSwitchAwayAndBack_KeepsTheEarlierSnapshot()
    {
        var adb = new DetectedDevice
        {
            Key = "adb:first",
            Serial = "first",
            Protocol = DeviceProtocolKind.Adb,
            Transport = DeviceTransportKind.Usb
        };
        var edl = new DetectedDevice
        {
            Key = "edl:second",
            Serial = "second",
            Protocol = DeviceProtocolKind.Edl,
            Transport = DeviceTransportKind.Usb
        };
        var device = new DeviceInfo([adb, edl]);
        device.Model = "OnePlus 13";
        device.RememberSelectedEndpointDetails();

        device.Model = string.Empty;
        device.SelectedConnection = edl;
        device.SelectedConnection = adb;

        Assert.Equal("OnePlus 13", device.Model);
    }

    [Fact]
    public void Target_MultipleEndpoints_ReportsSelectedEndpointIdentity()
    {
        var first = new DetectedDevice
        {
            Key = "adb:first",
            Serial = "first",
            Protocol = DeviceProtocolKind.Adb,
            Transport = DeviceTransportKind.Usb
        };
        var second = new DetectedDevice
        {
            Key = "edl:second",
            Serial = "second",
            Protocol = DeviceProtocolKind.Edl,
            Transport = DeviceTransportKind.Usb
        };
        var device = new DeviceInfo([first, second]);

        var target = device.Target;

        Assert.Equal(2, target.Endpoints.Count);
        Assert.Same(device.Device, target.Endpoint);
        Assert.Equal(DeviceProtocolKind.Adb, target.Protocol);
        Assert.Equal(device.Serial, target.Serial);
        Assert.Equal(device.Mode, target.Mode);
        Assert.Equal(device.State, target.State);
    }

    [Fact]
    public void Target_SelectedConnectionChanged_FollowsTheNewEndpoint()
    {
        var first = new DetectedDevice
        {
            Key = "adb:first",
            Serial = "first",
            Protocol = DeviceProtocolKind.Adb,
            Transport = DeviceTransportKind.Usb
        };
        var second = new DetectedDevice
        {
            Key = "edl:second",
            Serial = "second",
            Protocol = DeviceProtocolKind.Edl,
            Transport = DeviceTransportKind.Usb
        };
        var device = new DeviceInfo([first, second]);

        device.SelectedConnection = second;

        Assert.Same(second, device.Target.Endpoint);
        Assert.Equal(DeviceProtocolKind.Edl, device.Target.Protocol);
        Assert.Equal("EDL", device.Target.Mode);
    }

    [Fact]
    public void Target_ImplicitConversion_UsesTheSelectedEndpoint()
    {
        var endpoint = new DetectedDevice
        {
            Key = "fastboot:test",
            Serial = "test",
            Protocol = DeviceProtocolKind.Fastboot,
            Transport = DeviceTransportKind.Usb
        };
        var device = new DeviceInfo(endpoint);

        DeviceTarget target = device;

        Assert.Same(endpoint, target.Endpoint);
        Assert.Same(device.Device, target.Endpoint);
    }
}