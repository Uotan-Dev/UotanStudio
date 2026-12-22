using UotanStudio.Comm.Transports.Usb.Backend.Linux;
using Xunit;

namespace UotanStudio.Tests.Devices;

public sealed class LinuxUsbDisconnectFallbackTests
{
    [Fact]
    public void ShouldFallBackToLegacyDisconnect_OnlyUnsupportedIoctlErrno_AllowsFallback()
    {
        Assert.Equal(25, LinuxUsbAPI.ENOTTY);
        Assert.True(LinuxUsbDevice.ShouldFallBackToLegacyDisconnect(LinuxUsbAPI.ENOTTY));
        Assert.False(LinuxUsbDevice.ShouldFallBackToLegacyDisconnect(LinuxUsbAPI.EBUSY));
        Assert.False(LinuxUsbDevice.ShouldFallBackToLegacyDisconnect(LinuxUsbAPI.EACCES));
        Assert.False(LinuxUsbDevice.ShouldFallBackToLegacyDisconnect(0));
    }

    [Fact]
    public void IsLegacyDisconnectTarget_KernelDriverOrUnknown_RejectsUsbfsAndMissingDriver()
    {
        Assert.True(LinuxUsbDevice.IsLegacyDisconnectTarget("qcserial"));
        Assert.True(LinuxUsbDevice.IsLegacyDisconnectTarget("cdc_acm"));
        Assert.False(LinuxUsbDevice.IsLegacyDisconnectTarget("usbfs"));
        Assert.False(LinuxUsbDevice.IsLegacyDisconnectTarget(null));
        Assert.False(LinuxUsbDevice.IsLegacyDisconnectTarget(""));
    }

    [Fact]
    public void ReadInterfaceDriverName_UnprovableMapping_ReturnsNull()
    {
        var missingRoot = Path.Combine(Path.GetTempPath(), "uotan-usb-sysfs-missing-" + Guid.NewGuid().ToString("N"));

        Assert.Null(LinuxDriverBindingProbe.ReadInterfaceDriverName(null, 0, missingRoot));
        Assert.Null(LinuxDriverBindingProbe.ReadInterfaceDriverName("/dev/bus/usb/001/005", 0, missingRoot));
    }
}