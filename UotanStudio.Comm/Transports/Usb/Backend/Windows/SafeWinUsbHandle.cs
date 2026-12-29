using Microsoft.Win32.SafeHandles;

namespace UotanStudio.Comm.Transports.Usb.Backend.Windows;

internal sealed class SafeWinUsbHandle : SafeHandleZeroOrMinusOneIsInvalid
{
    public SafeWinUsbHandle(IntPtr handle)
        : base(ownsHandle: true)
    {
        SetHandle(handle);
    }

    protected override bool ReleaseHandle()
    {
        _ = WinUSBAPI.WinUsb_Free(handle);
        return true;
    }
}