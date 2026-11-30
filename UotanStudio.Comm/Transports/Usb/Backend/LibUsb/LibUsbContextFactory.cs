using LibUsbDotNet.LibUsb;
using UotanStudio.Comm.Diagnostics;

namespace UotanStudio.Comm.Transports.Usb.Backend.LibUsb;

/// <summary>
/// Creates the LibUsbDotNet context this backend uses, with finalization suppressed so a disposal failure can never
/// abort the process.
/// <para>创建本后端使用的 LibUsbDotNet 上下文，并抑制终结，使释放失败绝不会中止进程。</para>
/// </summary>
/// <remarks>
/// LibUsbDotNet 3.0.224's <c>UsbContext</c> has a finalizer whose body is <c>Dispose()</c> with no exception guard: it
/// joins the hot-plug thread, closes every open device and ends the native context. An exception escaping a finalizer
/// makes the .NET runtime call <c>abort()</c> on the finalizer thread, which is a process crash with no managed stack.
/// Every context created here is disposed deterministically by its owner (<c>using</c>, <c>LibUsbDevice.Dispose</c> or
/// <c>UsbLibUsbHotplugMonitor.Dispose</c>), so the finalizer only adds that abort path; suppressing it turns a missed
/// disposal into a diagnosable handle leak instead.
/// <para>LibUsbDotNet 3.0.224 的 <c>UsbContext</c> 带终结器，其方法体是无异常保护的 <c>Dispose()</c>：它会 Join 热插拔
/// 线程、关闭所有已打开设备并结束原生上下文。异常逃出终结器会让 .NET 运行时在终结器线程调用 <c>abort()</c>，表现为
/// 没有托管栈的进程崩溃。此处创建的每个上下文都由其属主确定性释放（<c>using</c>、<c>LibUsbDevice.Dispose</c> 或
/// <c>UsbLibUsbHotplugMonitor.Dispose</c>），终结器只会增加这条中止路径；抑制它能把漏掉的释放变成可诊断的句柄泄漏。</para>
/// <b>Finalizer safety.</b> A failed constructor never reaches <see cref="GC.SuppressFinalize"/>: the runtime still
/// finalizes the half-built object and <c>Dispose(false)</c> dereferences the never-assigned <c>OpenDevices</c> list,
/// which aborts the process. Preflighting constructor preconditions cannot close that window - a native init can still
/// fail after a successful probe (a time-of-check/time-of-use race), especially while several enumerations run during
/// a hot-plug event. Contexts therefore use <see cref="FinalizerSafeUsbContext"/>, whose <c>Dispose(bool)</c> override
/// contains any failure before it can reach the runtime, whether the object was fully constructed or not.
/// <para><b>终结器安全。</b>构造失败时永远不会执行 <see cref="GC.SuppressFinalize"/>：运行时仍会终结半构造对象，
/// 而 <c>Dispose(false)</c> 会解引用从未赋值的 <c>OpenDevices</c> 列表并中止进程。预先检查构造前置条件无法消除这个窗口——
/// 原生初始化仍可能在探测成功后失败（检查与使用之间的竞态），热插拔事件期间的并发枚举尤其容易触发。因此上下文统一使用
/// <see cref="FinalizerSafeUsbContext"/>，它的 <c>Dispose(bool)</c> 重写会拦下任何异常，无论对象是否完全构造。</para>
/// <b>Preconditions.</b> The native runtime must load and LibUsbDotNet's own import probing of the application directory
/// must bind a usable image before the allocation; both are checked here so the usual resolution failure surfaces as a
/// <see cref="DllNotFoundException"/> with an actionable message instead of a native load error from the constructor.
/// <para><b>前置条件。</b>分配前先确认原生运行库可加载，且 LibUsbDotNet 自身对程序目录的导入探测能绑定到可用映像，
/// 使常见的解析失败以可操作的 <see cref="DllNotFoundException"/> 消息上报，而不是从构造函数抛出原生加载错误。</para>
/// </remarks>
internal static class LibUsbContextFactory
{
    /// <summary>
    /// Creates an initialized context whose finalizer is suppressed.
    /// <para>创建已初始化且终结被抑制的上下文。</para>
    /// </summary>
    /// <returns>The context the caller owns and must dispose. <para>调用方拥有且必须释放的上下文。</para></returns>
    /// <exception cref="DllNotFoundException">The native libusb runtime cannot be resolved - neither the caller
    /// registered path nor the application-adjacent platform file loads, or LibUsbDotNet's own import probing has no
    /// usable image to bind.
    /// <para>无法解析原生 libusb 运行库——调用者注册的路径与程序目录中的平台文件都无法加载，或 LibUsbDotNet
    /// 自身的导入探测没有可用映像可绑定。</para></exception>
    /// <exception cref="UsbException">The native runtime failed to initialize.
    /// <para>原生运行库初始化失败。</para></exception>
    internal static UsbContext Create()
    {
        if (!LibUsbNativeLoader.TryEnsureLoaded(out _))
        {
            throw new DllNotFoundException(
                "The native libusb runtime could not be loaded from the caller-registered path or the platform file " +
                "next to the application (libusb-1.0.dylib, libusb-1.0.0.dylib, libusb-1.0.dll, libusb-1.0.so, " +
                "libusb-1.0.so.0); place a compatible libusb next to the application or register its absolute path " +
                "with UsbCommunicationLayer.SetLibusbLibraryPath (or CommKit.SetLibusbLibraryPath).");
        }

        if (!LibUsbNativeLoader.TryLoadApplicationDirectoryLibrary())
        {
            throw new DllNotFoundException(
                "LibUsbDotNet resolves its own libusb import from the application directory, which contains no " +
                "loadable platform file (libusb-1.0.dylib, libusb-1.0.0.dylib, libusb-1.0.dll, libusb-1.0.so, " +
                "libusb-1.0.so.0); a registered external path serves only this assembly's imports. Place a " +
                "compatible libusb next to the application.");
        }

        var context = new FinalizerSafeUsbContext();
        GC.SuppressFinalize(context);
        return context;
    }
}

/// <summary>
/// A LibUsbDotNet context whose disposal cannot escape into the finalizer thread.
/// <para>释放异常不会逃到终结器线程的 LibUsbDotNet 上下文。</para>
/// </summary>
/// <remarks>
/// <c>UsbContext.Finalize</c> calls <c>Dispose(bool)</c> through a virtual dispatch with no exception guard. When the
/// base constructor throws before assigning <c>OpenDevices</c>, that call throws a
/// <see cref="NullReferenceException"/> and the runtime aborts the process. Overriding the virtual method lets this
/// type contain the exception in every finalization path, including a half-built object whose derived fields were never
/// initialized. The override touches no derived state, so it is safe on such objects.
/// <para><c>UsbContext.Finalize</c> 通过虚调用无异常保护地调用 <c>Dispose(bool)</c>。基类构造在赋值 <c>OpenDevices</c>
/// 之前抛异常时，该调用会抛出 <see cref="NullReferenceException"/>，运行时随即中止进程。重写此虚方法使本类型在所有
/// 终结路径上拦下异常，包括派生字段从未初始化的半构造对象；重写不访问任何派生状态，因此对这些对象同样安全。</para>
/// </remarks>
internal sealed class FinalizerSafeUsbContext : UsbContext
{
    /// <inheritdoc />
    protected override void Dispose(bool disposeManagedObjects)
    {
        try
        {
            base.Dispose(disposeManagedObjects);
        }
        catch (Exception ex)
        {
            try
            {
                UsbTrace.LogErrorFormatted(
                    $"LibUsb context disposal ignored: {ex.GetType().Name}: {ex.Message}");
            }
            catch
            {
            }
        }
    }
}