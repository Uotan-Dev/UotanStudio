using UotanStudio.Comm.Transports.Usb;
using UotanStudio.Comm.Transports.Usb.Backend.MacOS;
using UotanStudio.Comm.Transports.Usb.Backend.Windows;
using Xunit;

namespace UotanStudio.Tests.Usb;

public sealed class UsbTimeoutMappingTests
{
    [Fact]
    public void IOKitPipeTimeout_InfiniteSentinel_MapsToKernelNoTimeout()
    {
        Assert.Equal(0u, IOKitUsbDevice.ToPipeTimeoutMs(UsbTransferPolicies.InfiniteTimeoutMs));
    }

    [Fact]
    public void IOKitPipeTimeout_PositiveBudget_IsPreserved()
    {
        Assert.Equal(1500u, IOKitUsbDevice.ToPipeTimeoutMs(1500));
    }

    [Fact]
    public void HostCompletionTimeout_InfiniteSentinel_MapsToFrameworkNoTimeout()
    {
        Assert.Equal(0d, UsbHostAPI.ToTimeoutSeconds(UsbTransferPolicies.InfiniteTimeoutMs));
    }

    [Fact]
    public void HostCompletionTimeout_PositiveBudget_ConvertsMillisecondsToSeconds()
    {
        Assert.Equal(2.5, UsbHostAPI.ToTimeoutSeconds(2500));
    }

    [Fact]
    public void RockusbWaitTimeout_InfiniteSentinel_MapsToWin32Infinite()
    {
        Assert.Equal(uint.MaxValue, RockusbDevice.ToWaitTimeoutMs(UsbTransferPolicies.InfiniteTimeoutMs));
    }

    [Fact]
    public void RockusbWaitTimeout_PositiveBudget_IsPreserved()
    {
        Assert.Equal(30000u, RockusbDevice.ToWaitTimeoutMs(30000));
    }

    [Fact]
    public void WinUsbPipeTimeout_InfiniteSentinel_MapsToNoTimeout()
    {
        Assert.Equal(0, WinUSBDevice.ToPipeTimeoutMs(UsbTransferPolicies.InfiniteTimeoutMs, 60000));
    }

    [Fact]
    public void WinUsbPipeTimeout_ZeroBudget_FallsBackToDefault()
    {
        Assert.Equal(60000, WinUSBDevice.ToPipeTimeoutMs(0, 60000));
    }

    [Fact]
    public void WinUsbPipeTimeout_PositiveBudget_IsPreserved()
    {
        Assert.Equal(1200, WinUSBDevice.ToPipeTimeoutMs(1200, 60000));
    }
}