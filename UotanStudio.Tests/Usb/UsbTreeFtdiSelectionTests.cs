using UotanStudio.Comm.Contracts;
using UotanStudio.Comm.Knowledge.Ports;
using UotanStudio.Comm.Protocols.Ftdi;
using UotanStudio.Comm.Transports.Usb.Abstractions;
using UotanStudio.Comm.Transports.Usb.Backend.Linux;
using UotanStudio.Comm.Transports.Usb.Drivers;
using UotanStudio.Services.Devices;
using UotanStudio.ViewModels.Shell;
using UotanStudio.ViewModels.Shell.Devices;
using Xunit;

namespace UotanStudio.Tests.Usb;

/// <summary>
/// Verifies that the USB tree stays a read-only information view, that driver access can be
/// pre-installed by device interface without an attached chip, and that an FTDI card names the bridge
/// chip rather than the serial device's descriptor string.
/// <para>验证 USB 树保持只读信息视图，可按设备接口在无需接入芯片时预装驱动，且 FTDI 卡片显示桥接芯片型号
/// 而非串口设备的描述符字符串。</para>
/// </summary>
public sealed class UsbTreeFtdiSelectionTests
{
    [Fact]
    public void Tree_ExposesNoEepromOrDeviceConfigurationSurface()
    {
        Assert.Null(typeof(UsbTreeViewModel).GetProperty("Eeprom"));
        Assert.Null(typeof(UsbTreeViewModel).GetProperty("ShowEepromEditor"));
        Assert.Null(typeof(UsbTreeViewModel).GetProperty("HasEepromConfiguration"));
        Assert.Null(typeof(UsbTreeNodeViewModel).GetProperty("CanConfigureDevice"));
        Assert.Null(typeof(UsbTreeNodeViewModel).GetProperty("ShowDriverAction"));
    }

    [Fact]
    public void SelectingBridge_DoesNotReportUnreachableDevice()
    {
        using var viewModel = new UsbTreeViewModel(
            monitorDeviceChanges: false,
            topologySource: () => null,
            driverConfig: new StubDriverConfig());

        var topology = new UsbTopologyNode
        {
            InstanceId = @"USB\VID_0403&PID_6010\FT000001",
            Kind = UsbTopologyNodeKind.Device,
            VendorId = 0x0403,
            ProductId = 0x6010,
            SerialNumber = "FT000001"
        };
        var node = new UsbTreeNodeViewModel(topology,
            new UsbTopologyCapabilities { Backend = UsbTopologyBackendKind.WindowsPnp }, [], depth: 0);
        viewModel.SelectedNode = node;

        Assert.DoesNotContain("not reachable", viewModel.StatusText, StringComparison.OrdinalIgnoreCase);
        Assert.Same(node, viewModel.SelectedNode);
        Assert.NotEmpty(node.DetailRows);
    }

    [Fact]
    public void SignatureEntry_IsPlatformGatedAndOffersDeviceInterfaces()
    {
        using var viewModel = new UsbTreeViewModel(
            monitorDeviceChanges: false,
            topologySource: () => null,
            driverConfig: new StubDriverConfig());

        Assert.Equal(OperatingSystem.IsWindows() || OperatingSystem.IsLinux(),
            viewModel.IsSignatureInstallSupported);
        Assert.Contains(viewModel.InterfaceProfiles, profile => profile.Token == "mtk");
        Assert.Contains(viewModel.InterfaceProfiles, profile => profile.Token == "unisoc");
        Assert.Equal("mtk", viewModel.SelectedInterface.Token);
    }

    [Fact]
    public void InterfaceCatalog_CoversShortLivedBootPorts()
    {
        var mtk = Assert.Single(UsbInterfaceCatalog.All, profile => profile.Token == "mtk");
        var unisoc = Assert.Single(UsbInterfaceCatalog.All, profile => profile.Token == "unisoc");

        Assert.Contains("USB\\VID_0E8D&PID_0003", mtk.HardwareIds);
        Assert.Contains("USB\\VID_0E8D&PID_2000", mtk.HardwareIds);
        Assert.Contains("USB\\VID_1782&PID_4D00", unisoc.HardwareIds);
        Assert.All(UsbInterfaceCatalog.All, profile => Assert.NotEmpty(profile.HardwareIds));
    }

    [Fact]
    public async Task InstallSignature_ForwardsSelectedInterfaceHardwareIds()
    {
        var driverConfig = new StubDriverConfig();
        using var viewModel = new UsbTreeViewModel(
            monitorDeviceChanges: false,
            topologySource: () => null,
            driverConfig: driverConfig);
        viewModel.SelectedInterface = UsbInterfaceCatalog.All[1];

        await viewModel.InstallSignatureCommand.ExecuteAsync(null);

        Assert.True(viewModel.IsSignatureInstallSupported
            ? driverConfig.SignatureCalls == 1
            : driverConfig.SignatureCalls == 0);
        if (viewModel.IsSignatureInstallSupported)
        {
            Assert.Equal("UNISOC", driverConfig.LastDeviceName);
            Assert.Equal(viewModel.SelectedInterface.HardwareIds, driverConfig.LastHardwareIds);
        }
    }

    [Fact]
    public async Task AttachingEepromCards_NamesBridgeChipNotSerialDescriptor()
    {
        var descriptor = CreateDescriptor();
        var editor = new UsbTreeEepromViewModel(new StubFtdiService([descriptor]));
        await editor.LoadAsync(descriptor, TestContext.Current.CancellationToken);
        var card = new DeviceInfo(new DetectedDevice
        {
            Key = @"USB\VID_0403&PID_6010\FT000001",
            Serial = descriptor.SerialNumber,
            Protocol = DeviceProtocolKind.Ftdi,
            Transport = DeviceTransportKind.Usb,
            VendorId = descriptor.VendorId,
            ProductId = descriptor.ProductId,
            State = "bridge",
            Endpoint = new DeviceEndpoint
            {
                Source = "usb",
                Transport = "Native",
                Address = @"USB\VID_0403&PID_6010\FT000001",
                Protocol = "ftdi",
                Usb = new UsbEndpointDetails(UsbApiKind.Native, descriptor.DeviceInstanceId!, descriptor.VendorId,
                    descriptor.ProductId, null, null, null)
            }
        });

        card.AttachFtdiConfiguration(editor);

        Assert.Equal("FTDI", card.Brand);
        Assert.Equal("FT2232H", card.Model);
        Assert.DoesNotContain("Serial Converter", card.Model, StringComparison.OrdinalIgnoreCase);
    }

    private static FtdiDeviceDescriptor CreateDescriptor() => new()
    {
        Family = FtdiChipFamily.Ft2232H,
        VendorId = 0x0403,
        ProductId = 0x6010,
        SerialNumber = "FT000001",
        Description = "USB <-> Serial Converter B",
        AccessPath = FtdiAccessPath.WinUsb,
        DeviceInstanceId = @"USB\VID_0403&PID_6010\A"
    };

    private sealed class StubFtdiService(IReadOnlyList<FtdiDeviceDescriptor> devices) : IFtdiEepromHostService
    {
        public bool IsSupported => true;

        public IReadOnlyList<FtdiDeviceDescriptor> Enumerate() => devices;

        public Task<FtdiEepromImage> ReadAsync(FtdiDeviceDescriptor device,
            CancellationToken cancellationToken = default)
            => Task.FromResult(new FtdiEepromImage
            {
                Device = device,
                ChipInfo = FtdiChipInfo.For(device.Family),
                Bytes = new byte[256],
                Configuration = new FtdiEepromConfiguration(),
                ChecksumValid = true,
                ReadAt = DateTimeOffset.UtcNow
            });

        public Task<FtdiEepromWriteResult> WriteAsync(FtdiDeviceDescriptor device,
            IReadOnlyList<byte> bytes, CancellationToken cancellationToken = default)
            => Task.FromResult(new FtdiEepromWriteResult { Verified = true, ByteCount = bytes.Count });

        public byte[] BuildImage(IReadOnlyList<byte> original, FtdiEepromConfiguration configuration,
            FtdiChipInfo info)
            => [.. original];

        public Task<FtdiEepromWriteResult> WriteUserAreaAsync(FtdiDeviceDescriptor device,
            IReadOnlyList<byte> image, IReadOnlyList<byte> userArea, CancellationToken cancellationToken = default)
            => Task.FromResult(new FtdiEepromWriteResult { Verified = true, ByteCount = userArea.Count });
    }

#pragma warning disable CA1416
    private sealed class StubDriverConfig : IUsbDriverConfigService
    {
        public int SignatureCalls { get; private set; }
        public string? LastDeviceName { get; private set; }
        public IReadOnlyList<string>? LastHardwareIds { get; private set; }

        public bool IsSupported => true;
        public bool IsElevated => false;

        public WinUsbDriverState QueryState(string instanceId) => new() { DevicePresent = false };

        public WinUsbDriverOperationResult InstallTakeover(WinUsbTakeoverRequest request)
            => new(WinUsbDriverOperationStatus.Failed);

        public UsbSignatureInstallResult InstallInterfaceSignature(string deviceName,
            IReadOnlyList<string> hardwareIds)
        {
            SignatureCalls++;
            LastDeviceName = deviceName;
            LastHardwareIds = hardwareIds;
            return new UsbSignatureInstallResult(UsbSignatureInstallStatus.Succeeded, "staged");
        }

        public WinUsbDriverOperationResult UninstallTakeover(string instanceId)
            => new(WinUsbDriverOperationStatus.Failed);

        public bool IsUdevRuleInstalled() => false;

        public LinuxDeviceAccessResult InstallUdevRule()
            => new(LinuxDeviceAccessStatus.Failed, "stub");

        public LinuxDeviceAccessResult UninstallUdevRule()
            => new(LinuxDeviceAccessStatus.Failed, "stub");
    }
#pragma warning restore CA1416
}