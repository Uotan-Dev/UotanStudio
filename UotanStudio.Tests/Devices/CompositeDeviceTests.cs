using UotanStudio.Comm.Contracts;
using UotanStudio.Comm.Devices.BringUp;
using UotanStudio.Comm.Knowledge.Ports;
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