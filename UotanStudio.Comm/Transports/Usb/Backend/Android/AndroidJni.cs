using System.Runtime.InteropServices;

namespace UotanStudio.Comm.Transports.Usb.Backend.Android;

/// <summary>
/// JNI surface used to reach the Android USB Host API from managed code that targets plain <c>net11.0</c>.
/// <para>用于在目标框架为纯 <c>net11.0</c> 的托管代码中访问 Android USB Host API 的 JNI 表面。</para>
/// </summary>
/// <remarks>
/// The managed process never links <c>libandroid.so</c> or a Java VM directly. A JNI-capable runtime registers
/// the process VM, and every call below is made through the <c>JNIEnv</c> function table of that VM. Each
/// argument is therefore described at the JNI level: object references are <see cref="IntPtr"/> handles,
/// method ids are resolved from their name and signature, and every local reference created by a call is
/// released in the same frame that created it.
/// <para>托管进程从不直接链接 <c>libandroid.so</c> 或 Java VM。具备 JNI 能力的运行时会注册进程 VM，下述每次
/// 调用都经由该 VM 的 <c>JNIEnv</c> 函数表完成。因此每个参数都在 JNI 层面描述：对象引用为 <see cref="IntPtr"/>
/// 句柄，方法 ID 由名称与签名解析，每次调用创建的局部引用都在创建它的同一帧内释放。</para>
/// <para>Desktop processes have no Java runtime: <see cref="JavaVm"/> stays <see cref="IntPtr.Zero"/> and the
/// Android backend reports itself unsupported instead of failing.
/// 桌面进程没有 Java 运行时：<see cref="JavaVm"/> 保持 <see cref="IntPtr.Zero"/>，Android 后端因此报告自身不可用，
/// 而不是失败。</para>
/// </remarks>
internal static partial class AndroidJni
{
    /// <summary>
    /// The shared library exporting <c>JNI_GetCreatedJavaVMs</c> on Android.
    /// <para>在 Android 上导出 <c>JNI_GetCreatedJavaVMs</c> 的共享库。</para>
    /// </summary>
    /// <remarks>
    /// <c>libnativehelper.so</c> is the platform library that exports the JNI creation entry points; the
    /// <c>libart</c>/<c>libdvm</c> libraries do not export them.
    /// <para><c>libnativehelper.so</c> 是导出 JNI 创建入口的平台库；<c>libart</c>/<c>libdvm</c> 并不导出这些符号。</para>
    /// </remarks>
    private const string LibJni = "libnativehelper.so";

    /// <summary>
    /// <c>jint JNI_GetCreatedJavaVMs(JavaVM **vmBuf, jsize bufLen, jsize *nVMs)</c>; the only stable way to
    /// obtain the VM of the current process without linking it.
    /// <para><c>jint JNI_GetCreatedJavaVMs(JavaVM **vmBuf, jsize bufLen, jsize *nVMs)</c>；在不链接的情况下
    /// 取得当前进程 VM 的唯一稳定途径。</para>
    /// </summary>
    /// <param name="vmBuf">Receives the first created VM. <para>接收首个已创建的 VM。</para></param>
    /// <param name="bufLen">Capacity of <paramref name="vmBuf"/>. <para><paramref name="vmBuf"/> 的容量。</para></param>
    /// <param name="nVMs">Receives the number of created VMs. <para>接收已创建 VM 的数量。</para></param>
    /// <returns><c>JNI_OK</c> (0) on success. <para>成功时返回 <c>JNI_OK</c>（0）。</para></returns>
    [LibraryImport(LibJni)]
    private static partial int GetCreatedJavaVms(out IntPtr vmBuf, int bufLen, out int nVMs);

    /// <summary>
    /// The VM handle of this process, or <see cref="IntPtr.Zero"/> when the process has no Java runtime.
    /// <para>本进程的 VM 句柄；进程没有 Java 运行时时为 <see cref="IntPtr.Zero"/>。</para>
    /// </summary>
    /// <remarks>
    /// The probe runs at most once per process: a desktop process has no <c>libnativehelper.so</c> and must not
    /// pay for a failed load on every enumeration pass, while an Android process keeps the same VM for its
    /// whole lifetime.
    /// <para>每个进程至多探测一次：桌面进程没有 <c>libnativehelper.so</c>，不应在每轮枚举上重复承担失败的加载
    /// 开销；而 Android 进程在其整个生命周期内保持同一个 VM。</para>
    /// </remarks>
    public static IntPtr JavaVm => Probe().Vm;

    /// <summary>
    /// <c>jint (*AttachCurrentThread)(JavaVM*, void**, void*)</c>, index 4 of the <c>JNIInvokeInterface</c>
    /// table.
    /// <para><c>jint (*AttachCurrentThread)(JavaVM*, void**, void*)</c>，<c>JNIInvokeInterface</c> 表的第 4 项。</para>
    /// </summary>
    private delegate int AttachCurrentThreadDelegate(IntPtr vm, out IntPtr env, IntPtr args);

    /// <summary>
    /// <c>jint (*DetachCurrentThread)(JavaVM*)</c>, index 5 of the <c>JNIInvokeInterface</c> table.
    /// <para><c>jint (*DetachCurrentThread)(JavaVM*)</c>，<c>JNIInvokeInterface</c> 表的第 5 项。</para>
    /// </summary>
    private delegate int DetachCurrentThreadDelegate(IntPtr vm);

    /// <summary>
    /// Resolves the environment of the calling thread and reports whether the thread was already attached.
    /// <para>解析调用线程的环境，并报告该线程此前是否已经附加。</para>
    /// </summary>
    /// <param name="env">Receives the JNI environment. <para>接收 JNI 环境。</para></param>
    /// <returns><see langword="true"/> when the environment is usable.
    /// <para>环境可用时返回 <see langword="true"/>。</para></returns>
    /// <remarks>
    /// <c>AttachCurrentThread</c> is idempotent: it reports <c>JNI_OK</c> for an already attached thread and
    /// writes that thread's environment again, so no separate "is attached" call is needed and the thread must
    /// never be detached afterwards — a thread the runtime owns keeps its environment.
    /// <para><c>AttachCurrentThread</c> 是幂等的：对已附加的线程同样返回 <c>JNI_OK</c> 并再次写出该线程的环境，
    /// 因此不需要单独的"是否已附加"调用，并且之后绝不分离线程——运行时自有的线程会保留其环境。</para>
    /// </remarks>
    public static bool TryGetEnvironment(out IntPtr env)
    {
        env = IntPtr.Zero;
        var vm = JavaVm;
        if (vm == IntPtr.Zero)
        {
            return false;
        }

        var table = Marshal.ReadIntPtr(vm);
        if (table == IntPtr.Zero)
        {
            return false;
        }

        var attach = Marshal.GetDelegateForFunctionPointer<AttachCurrentThreadDelegate>(
            Marshal.ReadIntPtr(table, 4 * IntPtr.Size));
        return attach(vm, out env, IntPtr.Zero) == 0 && env != IntPtr.Zero;
    }

    /// <summary>
    /// Detaches the calling thread from the VM.
    /// <para>把调用线程从 VM 分离。</para>
    /// </summary>
    internal static void DetachCurrentThread()
    {
        var vm = JavaVm;
        if (vm == IntPtr.Zero)
        {
            return;
        }

        var table = Marshal.ReadIntPtr(vm);
        if (table == IntPtr.Zero)
        {
            return;
        }

        var detach = Marshal.GetDelegateForFunctionPointer<DetachCurrentThreadDelegate>(
            Marshal.ReadIntPtr(table, 5 * IntPtr.Size));
        _ = detach(vm);
    }

    private static int FetchCreatedVm(out IntPtr vm, out int count) => GetCreatedJavaVms(out vm, 1, out count);

    private static (IntPtr Vm, bool Available) Probe()
    {
        try
        {
            return FetchCreatedVm(out var vm, out var count) == 0 && count > 0
                ? (vm, true)
                : (IntPtr.Zero, false);
        }
        catch (DllNotFoundException)
        {
            return (IntPtr.Zero, false);
        }
        catch (EntryPointNotFoundException)
        {
            return (IntPtr.Zero, false);
        }
    }
}
