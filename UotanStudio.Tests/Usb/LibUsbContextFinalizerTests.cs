using System.Reflection;
using System.Runtime.CompilerServices;
using LibUsbDotNet.LibUsb;
using UotanStudio.Comm.Transports.Usb.Backend.LibUsb;
using Xunit;

namespace UotanStudio.Tests.Usb;

/// <summary>
/// Verifies that a context whose LibUsbDotNet constructor failed cannot abort the process from the finalizer thread.
/// <para>验证构造函数失败的 LibUsbDotNet 上下文不会从终结器线程中止进程。</para>
/// </summary>
public sealed class LibUsbContextFinalizerTests
{
    [Fact]
    public void HalfBuiltContext_Finalize_DoesNotEscape()
    {
        var context = (UsbContext)RuntimeHelpers.GetUninitializedObject(typeof(FinalizerSafeUsbContext));
        var finalize = typeof(UsbContext).GetMethod(
            "Finalize",
            BindingFlags.Instance | BindingFlags.NonPublic);

        Assert.NotNull(finalize);

        var error = Record.Exception(() => finalize!.Invoke(context, null));
        GC.SuppressFinalize(context);

        Assert.Null(error);
    }

    [Fact]
    public void HalfBuiltContext_DisposeTrue_DoesNotEscape()
    {
        var context = (UsbContext)RuntimeHelpers.GetUninitializedObject(typeof(FinalizerSafeUsbContext));
        var dispose = typeof(UsbContext).GetMethod(
            "Dispose",
            BindingFlags.Instance | BindingFlags.NonPublic,
            null,
            [typeof(bool)],
            null);

        Assert.NotNull(dispose);

        var error = Record.Exception(() => dispose!.Invoke(context, [true]));
        GC.SuppressFinalize(context);

        Assert.Null(error);
    }
}