using UotanStudio.Comm.Transports.Usb.Abstractions;
using UotanStudio.ViewModels.Shell;
using Xunit;

namespace UotanStudio.Tests.Usb;

/// <summary>
/// Verifies that a USB tree row offers only the device-configuration action and that the action is hidden
/// once the access is configured or the row is not eligible.
/// <para>验证 USB 树行只提供设备配置操作，且访问已配置或行不符合条件时隐藏该操作。</para>
/// </summary>
public sealed class UsbTreeDriverActionTests
{
    [Fact]
    public void ConfigureAction_EligibleNode_IsOffered()
    {
        var viewModel = new UsbTreeNodeViewModel(CreateNode(), CreateCapabilities(), [], depth: 0)
        {
            ShowDriverAction = true
        };

        Assert.True(viewModel.CanConfigureDevice);
    }

    [Fact]
    public void ConfigureAction_ConfiguredNode_IsHidden()
    {
        var viewModel = new UsbTreeNodeViewModel(CreateNode(), CreateCapabilities(), [], depth: 0)
        {
            ShowDriverAction = true,
            IsConfigured = true
        };

        Assert.False(viewModel.CanConfigureDevice);
    }

    [Fact]
    public void ConfigureAction_UnsupportedRow_IsHidden()
    {
        var capabilities = new UsbTopologyCapabilities { Backend = UsbTopologyBackendKind.MacOSIoRegistry };
        var viewModel = new UsbTreeNodeViewModel(CreateNode(), capabilities, [], depth: 0);

        Assert.False(viewModel.CanConfigureDevice);
    }

    private static UsbTopologyNode CreateNode() => new()
    {
        InstanceId = @"USB\VID_1782&PID_4D00\5&2A1B3C4D&0&1",
        Kind = UsbTopologyNodeKind.Device,
        HardwareIds = [@"USB\VID_1782&PID_4D00"]
    };

    private static UsbTopologyCapabilities CreateCapabilities() => new()
    {
        Backend = UsbTopologyBackendKind.WindowsPnp,
        SupportsDriverInfo = true,
        SupportsDriverInfPath = true
    };
}