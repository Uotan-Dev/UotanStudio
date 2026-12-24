using UotanStudio.Comm.Contracts;
using UotanStudio.Comm.Protocols.Edl;
using UotanStudio.Comm.Protocols.WindowsPhone;
using UotanStudio.Services.Devices;
using UotanStudio.ViewModels.Shell.Devices;
using Xunit;

namespace UotanStudio.Tests.Devices;

/// <summary>
/// Checks the device entry's user-facing state and link display against the enumerated endpoint data.
/// <para>校验设备条目面向用户的状态与链路显示是否与枚举到的端点数据一致。</para>
/// </summary>
public class DeviceLinkDisplayTests
{
    [Fact]
    public void DisplayName_ReadyAdbTarget_ShowsAndroidPlatform()
    {
        var device = Create(DeviceProtocolKind.Adb, DeviceTransportKind.Usb, "device");

        Assert.Equal("Android", device.StateLabel);
        Assert.EndsWith("(Android)", device.DisplayName, StringComparison.Ordinal);
    }

    [Fact]
    public void DisplayName_ReadyHdcTarget_ShowsHarmonyOsPlatform()
    {
        var device = Create(DeviceProtocolKind.Hdc, DeviceTransportKind.Usb, "device");

        Assert.Equal("HarmonyOS", device.StateLabel);
        Assert.EndsWith("(HarmonyOS)", device.DisplayName, StringComparison.Ordinal);
    }

    [Fact]
    public void DisplayName_ReadyTargetWithDetectedSlot_AppendsSlotLabel()
    {
        var device = Create(DeviceProtocolKind.Adb, DeviceTransportKind.Usb, "device");
        device.Slot = "Slot A";

        Assert.Equal("Android Slot A", device.StateLabel);
        Assert.EndsWith("(Android Slot A)", device.DisplayName, StringComparison.Ordinal);
    }

    [Fact]
    public void DisplayName_ReadyTargetWithoutSlot_OmitsSlotText()
    {
        var device = Create(DeviceProtocolKind.Adb, DeviceTransportKind.Usb, "device");
        device.Slot = "--";

        Assert.Equal("Android", device.StateLabel);
        Assert.EndsWith("(Android)", device.DisplayName, StringComparison.Ordinal);
    }

    [Fact]
    public void DisplayName_FastbootTargetWithDetectedSlot_AppendsSlotLabel()
    {
        var device = Create(DeviceProtocolKind.Fastboot, DeviceTransportKind.Usb, "fastboot");
        device.Slot = "Slot B";

        Assert.Equal("fastboot Slot B", device.StateLabel);
    }

    [Fact]
    public void Slot_Changes_NotifiesStateLabel()
    {
        var device = Create(DeviceProtocolKind.Hdc, DeviceTransportKind.Usb, "device");
        var changed = new List<string>();
        device.PropertyChanged += (_, args) => changed.Add(args.PropertyName ?? string.Empty);

        device.Slot = "Slot B";

        Assert.Contains(nameof(DeviceInfo.Slot), changed);
        Assert.Contains(nameof(DeviceInfo.StateLabel), changed);
        Assert.Contains(nameof(DeviceInfo.DisplayName), changed);
        Assert.Equal("HarmonyOS Slot B", device.StateLabel);
    }

    [Fact]
    public void SelectedDeviceTitle_ModelEnrichment_ShowsModelAndFallsBackToSerial()
    {
        using var viewModel = new DeviceViewModel(monitorDevices: false);
        var device = Create(DeviceProtocolKind.Adb, DeviceTransportKind.Usb, "device", "5xm0225c18001159");
        viewModel.Devices.Add(device);
        viewModel.SelectedDevice = device;
        var changed = new List<string?>();
        viewModel.PropertyChanged += (_, args) => changed.Add(args.PropertyName);

        Assert.Equal("5XM0225C18001159", viewModel.SelectedDeviceTitle);

        device.Model = "Pixel 9";

        Assert.Contains(nameof(DeviceViewModel.SelectedDeviceTitle), changed);
        Assert.Equal("Pixel 9", viewModel.SelectedDeviceTitle);
        Assert.Equal("5XM0225C18001159", device.SerialDisplay);
    }

    [Theory]
    [InlineData(DeviceProtocolKind.Adb, "offline")]
    [InlineData(DeviceProtocolKind.Adb, "unauthorized")]
    [InlineData(DeviceProtocolKind.Hdc, "offline")]
    public void DisplayName_TargetNotReady_KeepsReportedState(DeviceProtocolKind protocol, string state)
    {
        var device = Create(protocol, DeviceTransportKind.Usb, state);

        Assert.Equal(state, device.StateLabel);
        Assert.EndsWith($"({state})", device.DisplayName, StringComparison.Ordinal);
    }

    [Theory]
    [InlineData("maskrom", "RKDL · MaskROM")]
    [InlineData("usbplug", "RKDL · USBPlug")]
    [InlineData("bootrom", "RKDL · BootROM")]
    [InlineData("MASKROM", "RKDL · MaskROM")]
    [InlineData("USBPLUG", "RKDL · USBPlug")]
    [InlineData("device", "RKDL")]
    public void RkdlBadge_RockchipStage_AppendsWikiModeName(string state, string expected)
    {
        var device = Create(DeviceProtocolKind.Rkdl, DeviceTransportKind.Usb, state);

        Assert.Equal(expected, device.RkdlBadge);
    }

    [Fact]
    public void RkdlBadge_NonRockchipProtocol_KeepsPlainLabel()
    {
        var device = Create(DeviceProtocolKind.Edl, DeviceTransportKind.Usb, "edl");

        Assert.Equal("RKDL", device.RkdlBadge);
    }

    [Theory]
    [InlineData(EdlProtocolState.Sahara, "Qualcomm · Sahara")]
    [InlineData(EdlProtocolState.SaharaMemoryDebug, "Qualcomm · Sahara · memory debug")]
    [InlineData(EdlProtocolState.Firehose, "Qualcomm · Firehose")]
    [InlineData(EdlProtocolState.Streaming, "Qualcomm · Streaming DLOAD")]
    public void EdlBadge_VerifiedWireProtocol_AppendsTheReadableName(EdlProtocolState state, string expected)
    {
        var device = Create(DeviceProtocolKind.Edl, DeviceTransportKind.Usb, "edl");

        device.EdlProtocol = state;

        Assert.Equal(expected, device.EdlBadge);
    }

    [Fact]
    public void EdlBadge_NoVerifiedProtocol_KeepsPlainLabel()
    {
        Assert.Equal("Qualcomm", Create(DeviceProtocolKind.Edl, DeviceTransportKind.Usb, "edl").EdlBadge);
        Assert.Equal("Qualcomm", Create(DeviceProtocolKind.Rkdl, DeviceTransportKind.Usb, "maskrom").EdlBadge);
    }

    [Fact]
    public void EdlBadge_ProtocolBecomesVerified_NotifiesTheBadge()
    {
        var device = Create(DeviceProtocolKind.Edl, DeviceTransportKind.Usb, "edl");
        var changed = new List<string>();
        device.PropertyChanged += (_, args) => changed.Add(args.PropertyName ?? string.Empty);

        device.EdlProtocol = EdlProtocolState.Firehose;

        Assert.Contains(nameof(DeviceInfo.EdlBadge), changed);
        Assert.Contains(nameof(DeviceInfo.HasEdlProtocol), changed);
        Assert.Equal("Qualcomm · Firehose", device.EdlBadge);
    }

    [Fact]
    public void EdlBadge_NonEdlProtocol_StaysPlainDespiteVerifiedState()
    {
        var device = Create(DeviceProtocolKind.Rkdl, DeviceTransportKind.Usb, "maskrom");

        device.EdlProtocol = EdlProtocolState.Firehose;

        Assert.False(device.HasEdlProtocol);
        Assert.Equal("Qualcomm", device.EdlBadge);
    }

    [Theory]
    [InlineData("bootrom")]
    [InlineData("device")]
    public void RkdlBadge_RockchipSerialMarker_ProvesUsbplugStage(string state)
    {
        var device = Create(DeviceProtocolKind.Rkdl, DeviceTransportKind.Usb, state, "ROCKCHIP");

        Assert.Equal("RKDL · USBPlug", device.RkdlBadge);
    }

    [Fact]
    public void RkdlBadge_MaskromState_WinsOverSerialMarker()
    {
        var device = Create(DeviceProtocolKind.Rkdl, DeviceTransportKind.Usb, "maskrom", "ROCKCHIP");

        Assert.Equal("RKDL · MaskROM", device.RkdlBadge);
    }

    [Fact]
    public void Transport_SelectedServerEndpointWithoutLinkClass_UsesSiblingLinkEvidence()
    {
        var server = new DetectedDevice
        {
            Key = "adb:R58M12345",
            Serial = "R58M12345",
            Protocol = DeviceProtocolKind.Adb,
            Transport = DeviceTransportKind.Unknown,
            State = "device"
        };
        var direct = new DetectedDevice
        {
            Key = "usb:R58M12345",
            Serial = "R58M12345",
            Protocol = DeviceProtocolKind.Adb,
            Transport = DeviceTransportKind.Usb,
            State = "device"
        };
        var device = new DeviceInfo([server, direct]);

        Assert.Equal("USB", device.Transport);
        Assert.Equal("USB", device.LinkPort);
    }

    [Fact]
    public void DisplayName_MdnsInstanceSerialWithModel_UsesModelOnly()
    {
        var device = new DeviceInfo(new DetectedDevice
        {
            Key = "adb:adb-6a082bda-lZgxIP._adb-tls-connect._tcp",
            Serial = "adb-6a082bda-lZgxIP._adb-tls-connect._tcp",
            Protocol = DeviceProtocolKind.Adb,
            Transport = DeviceTransportKind.Tcp,
            State = "device"
        });
        device.Model = "24129PN74C";
        device.Slot = "Slot B";

        Assert.Equal("24129PN74C (Android Slot B)", device.DisplayName);
    }

    [Fact]
    public void DisplayName_MdnsInstanceWithoutModel_UsesDialableAlias()
    {
        var device = new DeviceInfo(new DetectedDevice
        {
            Key = "adb:adb-6a082bda-lZgxIP._adb-tls-connect._tcp",
            Serial = "adb-6a082bda-lZgxIP._adb-tls-connect._tcp",
            NetworkAlias = "192.168.1.144:40443",
            Protocol = DeviceProtocolKind.Adb,
            Transport = DeviceTransportKind.Tcp,
            State = "device"
        });

        Assert.Equal("192.168.1.144:40443 (Android)", device.DisplayName);
    }

    [Fact]
    public void DisplayName_MdnsInstanceWithoutModelOrAlias_TrimsTheServiceSuffix()
    {
        var device = new DeviceInfo(new DetectedDevice
        {
            Key = "adb:adb-6a082bda-lZgxIP._adb-tls-connect._tcp",
            Serial = "adb-6a082bda-lZgxIP._adb-tls-connect._tcp",
            Protocol = DeviceProtocolKind.Adb,
            Transport = DeviceTransportKind.Tcp,
            State = "device"
        });

        Assert.Equal("adb-6a082bda-lZgxIP (Android)", device.DisplayName);
    }

    [Fact]
    public void DisplayName_HardwareSerialWithModel_ShowsModelOnly()
    {
        var device = Create(DeviceProtocolKind.Adb, DeviceTransportKind.Usb, "device");
        device.Model = "SM_G9730";

        Assert.Equal("SM_G9730 (Android)", device.DisplayName);
        Assert.DoesNotContain("TEST", device.DisplayName, StringComparison.Ordinal);
    }

    [Fact]
    public void DisplayName_HarmonyOsSerialWithModelAndSlot_ShowsModelPlatformAndSlot()
    {
        var device = Create(DeviceProtocolKind.Hdc, DeviceTransportKind.Usb, "device", "23E0223830013261");
        device.Model = "ALN-AL80";
        device.Slot = "Slot A";

        Assert.Equal("ALN-AL80 (HarmonyOS Slot A)", device.DisplayName);
        Assert.DoesNotContain("23E0223830013261", device.DisplayName, StringComparison.Ordinal);
    }

    [Fact]
    public void ConfirmationIdentity_ConciseDisplayName_StillNamesTheSerial()
    {
        var device = Create(DeviceProtocolKind.Hdc, DeviceTransportKind.Usb, "device", "23E0223830013261");
        device.Model = "ALN-AL80";
        device.Slot = "Slot A";

        Assert.Equal("ALN-AL80 (HarmonyOS Slot A) · 23E0223830013261", device.ConfirmationIdentity);
    }

    [Fact]
    public void DisplayName_HardwareSerialWithoutModel_KeepsSerialForIdentification()
    {
        var device = Create(DeviceProtocolKind.Fastboot, DeviceTransportKind.Usb, "fastboot", "23E0223830013261");

        Assert.Equal("23E0223830013261 (fastboot)", device.DisplayName);
    }

    [Fact]
    public void SerialDisplay_HardwareSerial_UppercasesOnlyTheDisplayValue()
    {
        var device = Create(DeviceProtocolKind.Hdc, DeviceTransportKind.Usb, "device", "5xm0225c18001159");

        Assert.Equal("5xm0225c18001159", device.Serial);
        Assert.Equal("5XM0225C18001159", device.SerialDisplay);
        Assert.Equal("device", device.ListSubtitle);
        Assert.Equal("5XM0225C18001159", device.ListTitle);
    }

    [Fact]
    public void ListTitle_ModelKnown_ShowsModelWithSerialAndStateSubtitle()
    {
        var device = Create(DeviceProtocolKind.Adb, DeviceTransportKind.Usb, "device", "5xm0225c18001159");
        device.Model = "Pixel 9";
        device.UsbDeviceName = "USB Composite Device";

        Assert.Equal("Pixel 9", device.ListTitle);
        Assert.Equal("5XM0225C18001159 · device", device.ListSubtitle);
        Assert.Equal("Pixel 9 (Android)", device.DisplayName);

        device.Model = "--";

        Assert.Equal("5XM0225C18001159", device.ListTitle);
        Assert.Equal("device", device.ListSubtitle);
    }

    [Theory]
    [InlineData(DeviceProtocolKind.Adb)]
    [InlineData(DeviceProtocolKind.Hdc)]
    [InlineData(DeviceProtocolKind.WindowsPhone)]
    [InlineData(DeviceProtocolKind.Fastboot)]
    [InlineData(DeviceProtocolKind.Edl)]
    public void ListTitle_ProtocolModelKnown_UsesModel(DeviceProtocolKind protocol)
    {
        var device = Create(protocol, DeviceTransportKind.Usb, "device", "5xm0225c18001159");
        device.Model = "Model X";

        Assert.Equal("Model X", device.ListTitle);
        Assert.Equal("5XM0225C18001159 · device", device.ListSubtitle);
    }

    [Fact]
    public void WindowsPhoneInfo_ModelUpdate_RefreshesListTitleAndTopSelector()
    {
        using var viewModel = new DeviceViewModel(monitorDevices: false);
        var device = Create(DeviceProtocolKind.WindowsPhone, DeviceTransportKind.Usb, "connected", "1234567890");
        viewModel.Devices.Add(device);
        viewModel.SelectedDevice = device;
        var changed = new List<string?>();
        viewModel.PropertyChanged += (_, args) => changed.Add(args.PropertyName);

        device.ApplyWindowsPhoneInfo(new WindowsPhoneDeviceInfo { ManufacturerModelName = "Lumia 920" });

        Assert.Contains(nameof(DeviceViewModel.SelectedDeviceTitle), changed);
        Assert.Equal("Lumia 920", device.Model);
        Assert.Equal("Lumia 920", device.ListTitle);
        Assert.Equal("Lumia 920", viewModel.SelectedDeviceTitle);
        Assert.Equal("1234567890 · connected", device.ListSubtitle);
    }

    [Fact]
    public void SerialDisplay_MdnsInstance_KeepsOriginalCase()
    {
        var device = new DeviceInfo(new DetectedDevice
        {
            Key = "adb:adb-6a082bda-lZgxIP._adb-tls-connect._tcp",
            Serial = "adb-6a082bda-lZgxIP._adb-tls-connect._tcp",
            Protocol = DeviceProtocolKind.Adb,
            Transport = DeviceTransportKind.Tcp,
            State = "device"
        });

        Assert.Equal("adb-6a082bda-lZgxIP._adb-tls-connect._tcp", device.SerialDisplay);
    }

    [Fact]
    public void LinkPort_ResolvedNetworkAlias_ShowsDialableAddress()
    {
        var device = new DeviceInfo(new DetectedDevice
        {
            Key = "adb:adb-6a082bda-lZgxIP._adb-tls-connect._tcp",
            Serial = "adb-6a082bda-lZgxIP._adb-tls-connect._tcp",
            NetworkAlias = "192.168.1.144:40443",
            Protocol = DeviceProtocolKind.Adb,
            Transport = DeviceTransportKind.Tcp,
            State = "device"
        });

        Assert.Equal("Network", device.Transport);
        Assert.Equal("192.168.1.144:40443", device.LinkPort);
    }

    [Fact]
    public void State_ChangesFromReadyToOffline_NotifiesBothLabels()
    {
        var device = Create(DeviceProtocolKind.Adb, DeviceTransportKind.Usb, "device");
        var changed = new List<string>();
        device.PropertyChanged += (_, args) => changed.Add(args.PropertyName ?? string.Empty);

        device.State = "offline";

        Assert.Contains(nameof(DeviceInfo.State), changed);
        Assert.Contains(nameof(DeviceInfo.StateLabel), changed);
        Assert.Contains(nameof(DeviceInfo.DisplayName), changed);
        Assert.Equal("offline", device.StateLabel);
    }

    [Theory]
    [InlineData("USB", DeviceTransportKind.Usb)]
    [InlineData("usb", DeviceTransportKind.Usb)]
    [InlineData("TCP", DeviceTransportKind.Tcp)]
    [InlineData("tcp", DeviceTransportKind.Tcp)]
    [InlineData("UART", DeviceTransportKind.Unknown)]
    [InlineData(null, DeviceTransportKind.Unknown)]
    public void MapServerTransport_ServerReportedLabel_MapsCaseInsensitively(
        string? label, DeviceTransportKind expected)
        => Assert.Equal(expected, DeviceMonitorService.MapServerTransport(label));

    [Fact]
    public void LinkPort_DirectUsbEndpoint_ShowsBackendRecordedDevicePath()
    {
        var device = new DeviceInfo(new DetectedDevice
        {
            Key = "native|Native|18D1|4EE7|bus-1-dev-073",
            Serial = "R58M12345",
            Protocol = DeviceProtocolKind.Adb,
            Transport = DeviceTransportKind.Usb,
            State = "device",
            Endpoint = UsbEndpoint("native|Native|18D1|4EE7|bus-1-dev-073", "/dev/bus/usb/001/073")
        });

        Assert.Equal("/dev/bus/usb/001/073", device.LinkPort);
    }

    [Fact]
    public void LinkPort_ServerUsbEndpointWithoutPath_UsesSiblingDirectUsbPath()
    {
        var server = new DetectedDevice
        {
            Key = "adb:R58M12345",
            Serial = "R58M12345",
            Protocol = DeviceProtocolKind.Adb,
            Transport = DeviceTransportKind.Usb,
            State = "device",
            Endpoint = UsbEndpoint("R58M12345", string.Empty)
        };
        var direct = new DetectedDevice
        {
            Key = "native|Native|18D1|4EE7|bus-1-dev-073",
            Serial = "R58M12345",
            Protocol = DeviceProtocolKind.Adb,
            Transport = DeviceTransportKind.Usb,
            State = "device",
            Endpoint = UsbEndpoint("native|Native|18D1|4EE7|bus-1-dev-073", "/dev/bus/usb/001/073")
        };
        var device = new DeviceInfo([server, direct]);

        Assert.Equal("/dev/bus/usb/001/073", device.LinkPort);
    }

    [Fact]
    public void LinkPort_UsbEndpointWithoutRecordedPath_KeepsTransportLabel()
    {
        var device = new DeviceInfo(new DetectedDevice
        {
            Key = "native|Native|18D1|4EE7|bus-1-dev-073",
            Serial = "R58M12345",
            Protocol = DeviceProtocolKind.Adb,
            Transport = DeviceTransportKind.Usb,
            State = "device",
            Endpoint = UsbEndpoint("native|Native|18D1|4EE7|bus-1-dev-073", string.Empty)
        });

        Assert.Equal("USB", device.LinkPort);
    }

    private static DeviceEndpoint UsbEndpoint(string address, string path) => new()
    {
        Source = "usb",
        Transport = nameof(UsbApiKind.Native),
        Address = address,
        DisplayName = "TEST",
        Protocol = "adb",
        Route = "direct-usb",
        Usb = new UsbEndpointDetails(UsbApiKind.Native, path, 0x18D1, 0x4EE7, null, null, null)
    };

    [Fact]
    public void EnrichmentSignature_AdbHdcConnectionsRebuilt_ChangesSoDetailsAreReadAgain()
    {
        var hdc = new DetectedDevice
        {
            Key = "hdc:CONNECT-KEY",
            Serial = "CONNECT-KEY",
            Protocol = DeviceProtocolKind.Hdc,
            Transport = DeviceTransportKind.Usb,
            State = "device",
            PhysicalId = "usb:12D1:5000:SHARED",
        };
        var adb = new DetectedDevice
        {
            Key = "adb:SERIAL",
            Serial = "SERIAL",
            Protocol = DeviceProtocolKind.Adb,
            Transport = DeviceTransportKind.Usb,
            State = "device",
            PhysicalId = "usb:12D1:5000:SHARED",
        };
        var hdcOnly = new DeviceInfo([hdc]);
        var hdcWithAdb = new DeviceInfo([hdc, adb]);

        Assert.Equal(hdcOnly.Key, hdcWithAdb.Key);
        Assert.Equal(hdcOnly.Protocol, hdcWithAdb.Protocol);
        Assert.Equal(hdcOnly.State, hdcWithAdb.State);
        Assert.NotEqual(
            DeviceViewModel.EnrichmentSignature(hdcOnly),
            DeviceViewModel.EnrichmentSignature(hdcWithAdb));
    }

    [Fact]
    public void DiagBadge_SingleDiagnosticEndpoint_ReportsBadgeAndOwnPath()
    {
        var device = new DeviceInfo(new DetectedDevice
        {
            Key = "usb:05C6:901D:0A1B2C3D",
            Serial = "0A1B2C3D",
            Protocol = DeviceProtocolKind.Diagnostic,
            Transport = DeviceTransportKind.Usb,
            State = "diag",
            Endpoint = new DeviceEndpoint
            {
                Source = "usb",
                Transport = "Native",
                Address = "usb:05C6:901D:0A1B2C3D",
                Protocol = "diag",
                Usb = new UsbEndpointDetails(UsbApiKind.Native, "usb#vid_05c6&pid_901d#0a1b2c3d", 0x05C6, 0x901D,
                    null, null, null),
            },
        });

        Assert.True(device.IsDiagnostic);
        Assert.True(device.HasDiagnosticConnection);
        Assert.Equal("Qualcomm · Diag", device.DiagnosticBadge);
        Assert.Equal("usb#vid_05c6&pid_901d#0a1b2c3d", device.DiagPortPath);
        Assert.DoesNotContain("Diag:", device.LinkPort, StringComparison.Ordinal);
    }

    [Fact]
    public void DiagBadge_AdbDeviceWithoutDiagnosticPort_ReportsNoBadgeOrPath()
    {
        var device = Create(DeviceProtocolKind.Adb, DeviceTransportKind.Usb, "device");

        Assert.False(device.IsDiagnostic);
        Assert.False(device.HasDiagnosticConnection);
        Assert.Empty(device.DiagPortPath);
    }

    [Fact]
    public void DiagBadge_DeviceWithDiagnosticSibling_AppendsDiagPathToLinkPort()
    {
        var adb = new DetectedDevice
        {
            Key = "usb:05C6:9008:0A1B2C3D",
            Serial = "0A1B2C3D",
            Protocol = DeviceProtocolKind.Adb,
            Transport = DeviceTransportKind.Usb,
            State = "device",
            PhysicalId = "usb:05C6:9008:0A1B2C3D",
            Endpoint = new DeviceEndpoint
            {
                Source = "usb",
                Transport = "Native",
                Address = "usb:05C6:9008:0A1B2C3D",
                Protocol = "adb",
                Usb = new UsbEndpointDetails(UsbApiKind.Native, "adb-path", 0x05C6, 0x9008, null, null, null),
            },
        };
        var diag = new DetectedDevice
        {
            Key = "usb:05C6:901D:0A1B2C3D",
            Serial = "0A1B2C3D",
            Protocol = DeviceProtocolKind.Diagnostic,
            Transport = DeviceTransportKind.Usb,
            State = "diag",
            PhysicalId = "usb:05C6:9008:0A1B2C3D",
            Endpoint = new DeviceEndpoint
            {
                Source = "usb",
                Transport = "Native",
                Address = "usb:05C6:901D:0A1B2C3D",
                Protocol = "diag",
                Usb = new UsbEndpointDetails(UsbApiKind.Native, "diag-path", 0x05C6, 0x901D, null, null, null),
            },
        };
        var device = new DeviceInfo([adb, diag]);

        Assert.False(device.IsDiagnostic);
        Assert.True(device.HasDiagnosticConnection);
        Assert.Equal("diag-path", device.DiagPortPath);
        Assert.Equal("adb-path · Diag: diag-path", device.LinkPort);
    }

    private static DeviceInfo Create(DeviceProtocolKind protocol, DeviceTransportKind transport, string state,
        string? serial = null)
        => new(new DetectedDevice
        {
            Key = protocol == DeviceProtocolKind.Hdc ? "hdc:test" : "adb:test",
            Serial = serial ?? "test",
            Protocol = protocol,
            Transport = transport,
            State = state
        });
}