using UotanStudio.Comm.Contracts;
using UotanStudio.Comm.Devices.BringUp;
using UotanStudio.Comm.Knowledge.Ports;
using UotanStudio.Comm.Protocols.Mtk;
using UotanStudio.Comm.Protocols.WindowsPhone;
using UotanStudio.Comm.Transports.Usb.Abstractions;
using UotanStudio.Services.Devices;
using UotanStudio.ViewModels.Shell.Devices;
using Xunit;

namespace UotanStudio.Tests.Devices;

[CollectionDefinition("Composite device cards", DisableParallelization = true)]
public sealed class CompositeDeviceCollection;

[Collection("Composite device cards")]
public sealed class CompositeDeviceTests
{
    [Fact]
    public void SelectedConnection_PhoneAndTunnelRoundTrip_RestoresEachReadAcrossReplacement()
    {
        var phone = Endpoint(DeviceProtocolKind.WindowsPhone);
        var tunnel = Endpoint(DeviceProtocolKind.IpOverUsb);
        var card = new DeviceInfo([tunnel, phone]);
        Assert.Same(phone, card.SelectedConnection);
        card.ApplyWindowsPhoneInfo(new WindowsPhoneDeviceInfo
        {
            ManufacturerModelName = "Lumia",
            ProductCode = "059TEST",
            SoftwareVersion = "1.2.3"
        });
        card.RememberSelectedEndpointDetails();
        card.SelectedConnection = tunnel;
        Assert.Empty(card.WpProductCode);
        Assert.False(card.HasCollectedDetails);
        var partner = Guid.Parse("ff112233-4455-6677-8899-aabbccddeeff");
        card.ApplyIpOverUsbInfo(new IpOverUsbDeviceInfo
        {
            PartnerGuid = partner,
            ConnectionBufferSize = 4096,
            OsMajor = 10,
            OsBuild = 15254
        });
        card.RememberSelectedEndpointDetails();
        card.SelectedConnection = phone;
        Assert.True(card.HasCollectedDetails);
        Assert.Equal("059TEST", card.WpProductCode);
        Assert.Equal("1.2.3", card.WpSoftwareVersion);
        Assert.Empty(card.IpPartnerGuid);
        card.SelectedConnection = tunnel;
        Assert.Equal("10.0.15254", card.IpOsVersion);
        var replacement = new DeviceInfo([phone, tunnel]);
        replacement.AdoptCollectedDetails(card);
        Assert.Equal("Lumia", replacement.WpModel);
        replacement.SelectedConnection = tunnel;
        Assert.True(replacement.HasCollectedDetails);
        Assert.Equal(partner.ToString("D"), replacement.IpPartnerGuid);
        Assert.Equal("4096", replacement.IpBufferSize);
        Assert.Empty(replacement.WpSoftwareVersion);
        Assert.False(new DeviceInfo(phone).HasCollectedDetails);
    }

    [Theory]
    [InlineData("00", "diag")]
    [InlineData("01", null)]
    [InlineData("02", null)]
    [InlineData("03", null)]
    [InlineData("04", null)]
    [InlineData("05", "adb")]
    public void Classify_QualcommComposite_OnlyExposesCommunicationFunctions(string number, string? expected)
    {
        var path = $"usb#vid_05c6&pid_90db&mi_{number}#unit";
        Assert.Equal(expected, UsbProtocolClassifier.ClassifyPath(path));
        Assert.Equal(expected, UsbProtocolClassifier.Classify(UsbInfo(path)));
        Assert.Null(UsbProtocolClassifier.ClassifyPath("usb#vid_05c6&pid_90db#unit"));
    }

    [Theory]
    [InlineData("COM21")]
    [InlineData(null)]
    public void GroupPhysicalDevices_ServerAdbAndDiag_PrefersAdbAndUsesExactDiagRoute(string? port)
    {
        var diag = Endpoint(DeviceProtocolKind.Diagnostic, port);
        var adb = DeviceMonitorService.AdbDevice(new DeviceEndpoint
        {
            Source = "adb-server",
            Transport = "adb-server",
            Address = "unit",
            TargetTransport = "USB",
            State = "device"
        }, [UsbInfo("usb#vid_05c6&pid_90db&mi_05#unit")], null)!;
        var group = Assert.Single(DeviceMonitorService.GroupPhysicalDevices([diag, adb]));
        var card = new DeviceInfo(group);
        Assert.Same(adb, card.Device);
        Assert.Contains("mi_05", card.LinkPort);
        card.Model = "Android";
        card.RememberSelectedEndpointDetails();
        card.SelectedConnection = diag;
        Assert.True(DeviceBringUpPolicyRegistry.Default.SupportsSerialTransport("diag"));
        Assert.Equal(port ?? "usb#vid_05c6&pid_90db&mi_00#unit", card.LinkPort);
        Assert.Equal(card.LinkPort, card.DiagPortPath);
        Assert.Empty(card.Model);
        card.SelectedConnection = adb;
        Assert.Equal("Android", card.Model);
        Assert.Same(diag, new DeviceInfo([diag]).Device);
    }

    [Fact]
    public void SelectedConnection_DiagCardOnlyShowsForDiagAndUsesProbeState()
    {
        var diag = Endpoint(DeviceProtocolKind.Diagnostic, "COM21");
        var adb = Endpoint(DeviceProtocolKind.Adb);
        var card = new DeviceInfo([adb, diag]);

        Assert.False(card.IsDiagnostic);
        card.SelectedConnection = diag;
        card.ApplyDiagInfo(new DiagInfoSnapshot(NvReadable: true, Efs2Accessible: false));

        Assert.True(card.IsDiagnostic);
        Assert.Equal("unit", card.DiagDeviceSerial);
        Assert.NotEmpty(card.DiagNvStatus);
        Assert.NotEmpty(card.DiagEfs2Status);

        card.SelectedConnection = adb;

        Assert.False(card.IsDiagnostic);
        Assert.NotEqual("unit", card.DiagDeviceSerial);
    }

    [Fact]
    public void SelectedConnection_DiagRoundTrip_RestoresReadIdentityAndLeavesUnreadValuesMarked()
    {
        var adb = Endpoint(DeviceProtocolKind.Adb);
        var diag = Endpoint(DeviceProtocolKind.Diagnostic, "COM21");
        var card = new DeviceInfo([adb, diag]);
        var unavailable = UotanStudio.Services.LanguageService.Instance.GetString("Device_DiagUnavailable");

        Assert.Equal(unavailable, card.DiagImei);
        card.SelectedConnection = diag;
        card.ApplyDiagInfo(new DiagInfoSnapshot(NvReadable: true, Efs2Accessible: true)
        {
            ChipPlatform = "SM7150",
            ModemVersion = "MPSS.AT.4.3-00393.11-SM7150_GEN_TEST-1T",
            BuildId = "Feb 11 2019 21:33:39",
        });
        card.SelectedConnection = adb;

        Assert.False(card.IsDiagnostic);
        card.SelectedConnection = diag;

        Assert.Equal("SM7150", card.DiagChipPlatform);
        Assert.Equal("MPSS.AT.4.3-00393.11-SM7150_GEN_TEST-1T", card.DiagModemVersion);
        Assert.Equal("Feb 11 2019 21:33:39", card.DiagBuildId);
        Assert.Equal(unavailable, card.DiagImei);
        Assert.Equal(unavailable, card.DiagMeid);
        Assert.Equal(UotanStudio.Services.LanguageService.Instance.GetString("Device_DiagNvReadable"), card.DiagNvStatus);
        Assert.Equal(UotanStudio.Services.LanguageService.Instance.GetString("Device_DiagEfsAccessible"), card.DiagEfs2Status);
        Assert.True(card.HasCollectedDetails);
    }

    [Fact]
    public void ApplyDiagInfo_UndeterminedProbe_ReportsUnavailableInsteadOfNegativeResult()
    {
        var card = new DeviceInfo([Endpoint(DeviceProtocolKind.Diagnostic, "COM21")]);
        var unavailable = UotanStudio.Services.LanguageService.Instance.GetString("Device_DiagUnavailable");

        card.ApplyDiagInfo(new DiagInfoSnapshot(NvReadable: null, Efs2Accessible: null));

        Assert.Equal(unavailable, card.DiagNvStatus);
        Assert.Equal(unavailable, card.DiagEfs2Status);
    }

    [Theory]
    [InlineData(0x6582, "MT6582/MT6574/MT8382", "Legacy", "")]
    [InlineData(0x0766, "MT6765/MT8768t", "XFlash", "0x6765")]
    [InlineData(0x1172, "MT6895", "XML", "")]
    [InlineData(0x8163, "MT8163", "Legacy", "")]
    [InlineData(0x0326, "MT6755/MT6750/M/T/S", "XFlash", "0x6755")]
    [InlineData(0x0507, "MT6759", "XFlash", "0x6758")]
    [InlineData(0x0571, "MT0571", null, "")]
    [InlineData(0x2523, "MT2523", "Legacy (IoT)", "")]
    [InlineData(0x6261, "MT6261/MT2503", "Legacy (IoT)", "")]
    [InlineData(0x625A, "MT625A", "Legacy (IoT)", "")]
    [InlineData(0x7686, "MT7686", "Legacy (IoT)", "")]
    [InlineData(0x8173, "MT8173", "Legacy", "")]
    [InlineData(0x8172, "MT8173", "Legacy", "0x8173")]
    [InlineData(0x0950, "MT6891/MT6891Z/MT6893", "XFlash", "0x6893")]
    [InlineData(0x1066, "MT6781", "XFlash", "0x6781")]
    [InlineData(0x1007, "MT6879", null, "")]
    [InlineData(0x1529, "MT6995", null, "")]
    [InlineData(0x1585, "MT6858", null, "")]
    [InlineData(0x8188, "MT8188", null, "")]
    [InlineData(0x6765, null, null, "")]
    [InlineData(0x6588, "MT6588", null, "")]
    [InlineData(0xFFFF, null, null, "")]
    public void SetMtkInfo_HardwareCode_ShowsCandidatesAndProtocolIndependently(int code, string? models,
        string? protocol, string daCode)
    {
        var device = Endpoint(DeviceProtocolKind.Mtk);
        device.State = "preloader";
        var card = new DeviceInfo(device);
        var unknown = UotanStudio.Services.LanguageService.Instance.GetString("Device_ProtocolUnknown");

        card.SetMtkInfo(new MtkDeviceInfo((ushort)code, 0x8A00, 1, 2, 0));

        Assert.Equal(models ?? unknown, card.MtkChipModels);
        Assert.Equal(protocol ?? unknown, card.MtkExpectedDa);
        Assert.Equal(daCode, card.MtkDaCode);
        Assert.Equal("Preloader", card.MtkCurrentMode);
        Assert.Equal("0x00000000", card.MtkTargetConfig);
        Assert.Empty(card.MtkMeidHex);
        Assert.Empty(card.MtkSocidHex);
    }

    [Fact]
    public void SelectedConnection_MtkIdentity_RestoresConfigurationAndIdentifiersOnlyForItsEndpoint()
    {
        var mtk = Endpoint(DeviceProtocolKind.Mtk);
        var adb = Endpoint(DeviceProtocolKind.Adb);
        var card = new DeviceInfo([adb, mtk]) { SelectedConnection = mtk };
        card.SetMtkInfo(new MtkDeviceInfo(0x6582, 0x8A00, 3, 7, 0x800000A8, 1, 2, [0xAA], [0x0B]));
        card.SelectedConnection = adb;
        Assert.Empty(card.MtkChipModels);
        Assert.Empty(card.MtkTargetConfig);
        Assert.Empty(card.MtkReadAuth);
        card.SelectedConnection = mtk;

        Assert.Equal("0x800000A8", card.MtkTargetConfig);
        Assert.Equal("Legacy", card.MtkExpectedDa);
        Assert.Equal("3 / 7", card.MtkFirmware);
        Assert.Equal("aa", card.MtkMeidHex);
        Assert.Equal("0b", card.MtkSocidHex);
        Assert.Equal(UotanStudio.Services.LanguageService.Instance.GetString("Device_Enabled"), card.MtkReadAuth);
        Assert.Equal(card.MtkReadAuth, card.MtkEpp);
        Assert.Equal(card.MtkReadAuth, card.MtkC8Blocked);
        Assert.Equal(UotanStudio.Services.LanguageService.Instance.GetString("Device_Disabled"), card.MtkWriteAuth);
    }

    [Fact]
    public void SelectedConnection_ProtocolDetailsRestoreFromEndpointSnapshot()
    {
        var adb = Endpoint(DeviceProtocolKind.Adb);
        var mtk = Endpoint(DeviceProtocolKind.Mtk);
        var diag = Endpoint(DeviceProtocolKind.Diagnostic, "COM21");
        var card = new DeviceInfo([adb, mtk, diag]);

        card.SelectedConnection = mtk;
        card.MtkHardware = "0x8A00 / 0x0001";
        card.MtkFirmware = "1 / 2";
        card.RkdlChipName = "not-rkdl";
        card.RememberSelectedEndpointDetails();

        card.SelectedConnection = diag;
        card.ApplyDiagInfo(new DiagInfoSnapshot(NvReadable: true, Efs2Accessible: true));
        card.SelectedConnection = mtk;

        Assert.Equal("0x8A00 / 0x0001", card.MtkHardware);
        Assert.Equal("1 / 2", card.MtkFirmware);
        Assert.Equal("not-rkdl", card.RkdlChipName);
        Assert.False(card.IsDiagnostic);
    }

    [Fact]
    public void ReconcileDevices_AdbArrivesAfterDiag_ReplacesFallbackButKeepsManualSelection()
    {
        using var vm = new DeviceViewModel(monitorDevices: false);
        var diag = Endpoint(DeviceProtocolKind.Diagnostic);
        var adb = Endpoint(DeviceProtocolKind.Adb);
        vm.ReconcileDevices([[diag]]);
        Assert.Same(diag, Assert.Single(vm.Devices).Device);
        vm.ReconcileDevices([[adb, diag]]);
        var card = Assert.Single(vm.Devices);
        Assert.Same(adb, card.Device);
        card.SelectedConnection = diag;
        var rebound = Endpoint(DeviceProtocolKind.Diagnostic, "COM7");
        vm.ReconcileDevices([[adb, rebound]]);
        Assert.Same(rebound, Assert.Single(vm.Devices).Device);
    }

    [Fact]
    public void DescribeCompositeInterfaces_SameProductDifferentContainers_ListsOnlyOwnFunctionsInOrder()
    {
        var card = new DeviceInfo(Endpoint(DeviceProtocolKind.Diagnostic));
        var node = new UsbTopologyNode
        {
            InstanceId = "a",
            Kind = UsbTopologyNodeKind.Function,
            ContainerId = Container,
            VendorId = 0x05C6,
            ProductId = 0x90DB,
            InterfaceNumber = 3,
            FriendlyName = "DPL",
            DriverService = "qdbusb"
        };
        var text = DeviceViewModel.DescribeCompositeInterfaces(card,
            [node, node with { ContainerId = Guid.Empty, FriendlyName = "Other" },
            node with { InterfaceNumber = 1, FriendlyName = "Modem", DriverService = null }]);
        Assert.Equal($"MI_01 · Modem{Environment.NewLine}MI_03 · DPL · qdbusb", text);
        Assert.Single(card.Connections);
    }

    private static readonly Guid Container = Guid.Parse("12345678-1234-1234-1234-123456789abc");

    private static UsbDeviceInfo UsbInfo(string path) => new()
    {
        VendorId = 0x05C6,
        ProductId = 0x90DB,
        SerialNumber = "unit",
        DevicePath = path,
        ContainerId = Container
    };

    private static DetectedDevice Endpoint(DeviceProtocolKind protocol, string? port = null) => new()
    {
        Key = protocol.ToString(),
        Serial = "unit",
        Protocol = protocol,
        Transport = DeviceTransportKind.Usb,
        PhysicalId = $"usb-container:{Container:N}",
        BoundSerialPort = port,
        VendorId = protocol is DeviceProtocolKind.Diagnostic or DeviceProtocolKind.Adb ? (ushort)0x05C6 : (ushort)0x0421,
        ProductId = protocol is DeviceProtocolKind.Diagnostic or DeviceProtocolKind.Adb ? (ushort)0x90DB : (ushort)0x0661,
        Endpoint = new DeviceEndpoint
        {
            Source = "usb",
            Transport = "USB",
            Address = protocol.ToString(),
            UsbInfo = protocol == DeviceProtocolKind.Diagnostic ? UsbInfo("usb#vid_05c6&pid_90db&mi_00#unit") : null
        }
    };
}