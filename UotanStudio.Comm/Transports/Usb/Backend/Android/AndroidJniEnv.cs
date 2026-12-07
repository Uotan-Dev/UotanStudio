using System.Collections.Concurrent;
using System.Runtime.InteropServices;

namespace UotanStudio.Comm.Transports.Usb.Backend.Android;

/// <summary>
/// One argument of a JNI call, laid out as the native <c>jvalue</c> union.
/// <para>一次 JNI 调用的一个参数，按原生 <c>jvalue</c> 联合体布局。</para>
/// </summary>
/// <remarks>
/// <c>jvalue</c> is an 8-byte union on every 64-bit ABI: object references and <c>jlong</c> occupy all eight
/// bytes, while <c>jboolean</c>/<c>jint</c>/<c>jshort</c>/<c>jchar</c> occupy the low four. Writing the
/// narrower values into a full-width field therefore produces the layout the callee reads on the
/// little-endian ABIs Android ships (arm64, x86-64).
/// <para>在所有 64 位 ABI 上 <c>jvalue</c> 都是 8 字节联合体：对象引用与 <c>jlong</c> 占满八字节，
/// 而 <c>jboolean</c>/<c>jint</c>/<c>jshort</c>/<c>jchar</c> 占低四字节。因此把较窄的值写入整宽字段，
/// 在 Android 出货的小端 ABI（arm64、x86-64）上产生的布局与被调方读取的布局一致。</para>
/// </remarks>
[StructLayout(LayoutKind.Sequential)]
internal struct JniValue
{
    /// <summary>Gets or sets the 8-byte union payload. <para>获取或设置 8 字节联合体载荷。</para></summary>
    public long Payload;

    /// <summary>Creates an object-reference argument. <para>创建对象引用参数。</para></summary>
    /// <param name="handle">The object handle. <para>对象句柄。</para></param>
    /// <returns>The argument. <para>该参数。</para></returns>
    public static JniValue Object(IntPtr handle) => new() { Payload = handle.ToInt64() };

    /// <summary>Creates a 32-bit integer argument. <para>创建 32 位整数参数。</para></summary>
    /// <param name="value">The value. <para>值。</para></param>
    /// <returns>The argument. <para>该参数。</para></returns>
    public static JniValue Int(int value) => new() { Payload = value };

    /// <summary>Creates a boolean argument. <para>创建布尔参数。</para></summary>
    /// <param name="value">The value. <para>值。</para></param>
    /// <returns>The argument. <para>该参数。</para></returns>
    public static JniValue Boolean(bool value) => new() { Payload = value ? 1 : 0 };

    /// <summary>Creates a 64-bit integer argument. <para>创建 64 位整数参数。</para></summary>
    /// <param name="value">The value. <para>值。</para></param>
    /// <returns>The argument. <para>该参数。</para></returns>
    public static JniValue Long(long value) => new() { Payload = value };
}

/// <summary>
/// Thrown when a JNI call reported a pending Java exception that the caller could not recover from.
/// <para>当 JNI 调用报告了调用方无法恢复的 Java 异常时抛出。</para>
/// </summary>
public sealed class AndroidJniException : Exception
{
    /// <summary>Initializes the exception. <para>初始化异常。</para></summary>
    /// <param name="message">The diagnostic message. <para>诊断消息。</para></param>
    public AndroidJniException(string message) : base(message)
    {
    }
}

/// <summary>
/// The <c>JNIEnv</c> function-table subset this backend uses, resolved lazily from the table published by the
/// process Java VM.
/// <para>本后端使用的 <c>JNIEnv</c> 函数表子集，由进程 Java VM 公布的表按需解析。</para>
/// </summary>
/// <remarks>
/// Indices are the positions in <c>JNINativeInterface</c> from <c>jni.h</c> (four reserved slots, then
/// <c>GetVersion</c>, and so on), verified against the header rather than assumed. Every call uses a
/// <c>jvalue</c>-array variant (<c>...A</c>) rather than the <c>va_list</c> variant, because a managed caller
/// cannot build a portable <c>va_list</c>.
/// <para>下标是 <c>jni.h</c> 中 <c>JNINativeInterface</c> 的位置（四个保留槽位，随后是 <c>GetVersion</c>，依此类推），
/// 且已对照头文件核实而非假定。每次调用都使用 <c>jvalue</c> 数组变体（<c>...A</c>）而不是 <c>va_list</c> 变体，
/// 因为托管调用方无法构造可移植的 <c>va_list</c>。</para>
/// </remarks>
internal static class AndroidJniEnv
{
    private const int FindClassIndex = 6;
    private const int ExceptionOccurredIndex = 15;
    private const int ExceptionClearIndex = 17;
    private const int NewGlobalRefIndex = 21;
    private const int DeleteGlobalRefIndex = 22;
    private const int DeleteLocalRefIndex = 23;
    private const int NewObjectAIndex = 30;
    private const int GetObjectClassIndex = 31;
    private const int GetMethodIDIndex = 33;
    private const int CallObjectMethodAIndex = 36;
    private const int CallBooleanMethodAIndex = 39;
    private const int CallIntMethodAIndex = 51;
    private const int CallLongMethodAIndex = 54;
    private const int CallVoidMethodAIndex = 63;
    private const int GetStaticMethodIDIndex = 113;
    private const int CallStaticObjectMethodAIndex = 116;
    private const int NewStringUtfIndex = 167;
    private const int GetStringUtfCharsIndex = 169;
    private const int ReleaseStringUtfCharsIndex = 170;
    private const int GetArrayLengthIndex = 171;
    private const int GetObjectArrayElementIndex = 173;
    private const int NewByteArrayIndex = 176;
    private const int GetByteArrayElementsIndex = 184;
    private const int ReleaseByteArrayElementsIndex = 192;
    private const int GetByteArrayRegionIndex = 200;
    private const int SetByteArrayRegionIndex = 208;

    private static readonly ConcurrentDictionary<(IntPtr Env, int Index), Delegate> Resolved = new();

    private delegate IntPtr FindClassFn(IntPtr env, [MarshalAs(UnmanagedType.LPStr)] string name);

    private delegate IntPtr ExceptionOccurredFn(IntPtr env);

    private delegate void ExceptionClearFn(IntPtr env);

    private delegate IntPtr NewGlobalRefFn(IntPtr env, IntPtr obj);

    private delegate void DeleteGlobalRefFn(IntPtr env, IntPtr obj);

    private delegate void DeleteLocalRefFn(IntPtr env, IntPtr obj);

    private delegate IntPtr NewObjectAFn(IntPtr env, IntPtr clazz, IntPtr methodId, IntPtr args);

    private delegate IntPtr GetObjectClassFn(IntPtr env, IntPtr obj);

    private delegate IntPtr GetMethodIDFn(IntPtr env, IntPtr clazz, [MarshalAs(UnmanagedType.LPStr)] string name, [MarshalAs(UnmanagedType.LPStr)] string signature);

    private delegate IntPtr CallObjectMethodAFn(IntPtr env, IntPtr obj, IntPtr methodId, IntPtr args);

    private delegate byte CallBooleanMethodAFn(IntPtr env, IntPtr obj, IntPtr methodId, IntPtr args);

    private delegate int CallIntMethodAFn(IntPtr env, IntPtr obj, IntPtr methodId, IntPtr args);

    private delegate long CallLongMethodAFn(IntPtr env, IntPtr obj, IntPtr methodId, IntPtr args);

    private delegate void CallVoidMethodAFn(IntPtr env, IntPtr obj, IntPtr methodId, IntPtr args);

    private delegate IntPtr GetStaticMethodIDFn(IntPtr env, IntPtr clazz, [MarshalAs(UnmanagedType.LPStr)] string name, [MarshalAs(UnmanagedType.LPStr)] string signature);

    private delegate IntPtr CallStaticObjectMethodAFn(IntPtr env, IntPtr clazz, IntPtr methodId, IntPtr args);

    private delegate IntPtr NewStringUtfFn(IntPtr env, [MarshalAs(UnmanagedType.LPStr)] string text);

    private delegate IntPtr GetStringUtfCharsFn(IntPtr env, IntPtr str, IntPtr isCopy);

    private delegate void ReleaseStringUtfCharsFn(IntPtr env, IntPtr str, IntPtr utf);

    private delegate int GetArrayLengthFn(IntPtr env, IntPtr array);

    private delegate IntPtr GetObjectArrayElementFn(IntPtr env, IntPtr array, int index);

    private delegate IntPtr NewByteArrayFn(IntPtr env, int length);

    private delegate IntPtr GetByteArrayElementsFn(IntPtr env, IntPtr array, IntPtr isCopy);

    private delegate void ReleaseByteArrayElementsFn(IntPtr env, IntPtr array, IntPtr elements, int mode);

    private delegate void SetByteArrayRegionFn(IntPtr env, IntPtr array, int start, int length, IntPtr buffer);

    private delegate void GetByteArrayRegionFn(IntPtr env, IntPtr array, int start, int length, IntPtr buffer);

    private static T Resolve<T>(IntPtr env, int index) where T : Delegate
    {
        if (Resolved.TryGetValue((env, index), out var cached))
        {
            return (T)cached;
        }

        var table = Marshal.ReadIntPtr(env);
        if (table == IntPtr.Zero)
        {
            throw new AndroidJniException("The JNI environment published no function table.");
        }

        var entry = Marshal.ReadIntPtr(table, index * IntPtr.Size);
        if (entry == IntPtr.Zero)
        {
            throw new AndroidJniException($"The JNI function table has no entry at index {index}.");
        }

        var resolved = Marshal.GetDelegateForFunctionPointer<T>(entry);
        Resolved.TryAdd((env, index), resolved);
        return resolved;
    }

    /// <summary>Clears a pending Java exception and throws a managed diagnostic instead.
    /// <para>清除挂起的 Java 异常并改抛托管诊断。</para>
    /// </summary>
    /// <param name="env">The JNI environment. <para>JNI 环境。</para></param>
    /// <param name="operation">The operation name used in the message. <para>消息中使用的操作名。</para></param>
    internal static void ThrowIfPending(IntPtr env, string operation)
    {
        var occurred = Resolve<ExceptionOccurredFn>(env, ExceptionOccurredIndex)(env);
        if (occurred == IntPtr.Zero)
        {
            return;
        }

        Resolve<ExceptionClearFn>(env, ExceptionClearIndex)(env);
        Resolve<DeleteLocalRefFn>(env, DeleteLocalRefIndex)(env, occurred);
        throw new AndroidJniException($"The Android USB call '{operation}' raised a Java exception.");
    }

    /// <summary>Reports whether a Java exception is pending. <para>报告是否存在挂起的 Java 异常。</para></summary>
    /// <param name="env">The JNI environment. <para>JNI 环境。</para></param>
    /// <returns><see langword="true"/> while an exception is pending. <para>存在挂起异常时返回 <see langword="true"/>。</para></returns>
    internal static bool HasPending(IntPtr env) => Resolve<ExceptionOccurredFn>(env, ExceptionOccurredIndex)(env) != IntPtr.Zero;

    /// <summary>Clears any pending Java exception. <para>清除任何挂起的 Java 异常。</para></summary>
    /// <param name="env">The JNI environment. <para>JNI 环境。</para></param>
    internal static void ClearPending(IntPtr env)
    {
        var occurred = Resolve<ExceptionOccurredFn>(env, ExceptionOccurredIndex)(env);
        if (occurred != IntPtr.Zero)
        {
            Resolve<ExceptionClearFn>(env, ExceptionClearIndex)(env);
            Resolve<DeleteLocalRefFn>(env, DeleteLocalRefIndex)(env, occurred);
        }
    }

    /// <summary>Resolves a class by its JVM name (for example <c>android/hardware/usb/UsbManager</c>).
    /// <para>按 JVM 名称解析类（例如 <c>android/hardware/usb/UsbManager</c>）。</para>
    /// </summary>
    /// <param name="env">The JNI environment. <para>JNI 环境。</para></param>
    /// <param name="name">The class name. <para>类名。</para></param>
    /// <returns>The local class reference, or zero when the class is absent.
    /// <para>局部类引用；类不存在时为零。</para></returns>
    internal static IntPtr FindClass(IntPtr env, string name)
        => Resolve<FindClassFn>(env, FindClassIndex)(env, name);

    /// <summary>Creates a VM-lifetime reference out of a local one. <para>把局部引用变为 VM 生命周期引用。</para></summary>
    internal static IntPtr NewGlobalRef(IntPtr env, IntPtr obj)
        => Resolve<NewGlobalRefFn>(env, NewGlobalRefIndex)(env, obj);

    /// <summary>Releases a VM-lifetime reference. <para>释放 VM 生命周期引用。</para></summary>
    internal static void DeleteGlobalRef(IntPtr env, IntPtr obj)
        => Resolve<DeleteGlobalRefFn>(env, DeleteGlobalRefIndex)(env, obj);

    /// <summary>Releases a local reference. <para>释放局部引用。</para></summary>
    internal static void DeleteLocalRef(IntPtr env, IntPtr obj)
    {
        if (obj != IntPtr.Zero)
        {
            Resolve<DeleteLocalRefFn>(env, DeleteLocalRefIndex)(env, obj);
        }
    }

    /// <summary>Resolves an instance method id. <para>解析实例方法 ID。</para></summary>
    internal static IntPtr GetMethodId(IntPtr env, IntPtr clazz, string name, string signature)
        => Resolve<GetMethodIDFn>(env, GetMethodIDIndex)(env, clazz, name, signature);

    /// <summary>Resolves a static method id. <para>解析静态方法 ID。</para></summary>
    internal static IntPtr GetStaticMethodId(IntPtr env, IntPtr clazz, string name, string signature)
        => Resolve<GetStaticMethodIDFn>(env, GetStaticMethodIDIndex)(env, clazz, name, signature);

    /// <summary>Returns the class of an object. <para>返回对象的类。</para></summary>
    internal static IntPtr GetObjectClass(IntPtr env, IntPtr obj)
        => Resolve<GetObjectClassFn>(env, GetObjectClassIndex)(env, obj);

    /// <summary>Calls a method returning an object. <para>调用返回对象的方法。</para></summary>
    internal static IntPtr CallObject(IntPtr env, IntPtr obj, IntPtr methodId, params JniValue[] args)
    {
        using var argv = JniArgs.From(args);
        return Resolve<CallObjectMethodAFn>(env, CallObjectMethodAIndex)(env, obj, methodId, argv.Pointer);
    }

    /// <summary>Calls a method returning a boolean. <para>调用返回布尔的方法。</para></summary>
    internal static bool CallBoolean(IntPtr env, IntPtr obj, IntPtr methodId, params JniValue[] args)
    {
        using var argv = JniArgs.From(args);
        return Resolve<CallBooleanMethodAFn>(env, CallBooleanMethodAIndex)(env, obj, methodId, argv.Pointer) != 0;
    }

    /// <summary>Calls a method returning a 32-bit integer. <para>调用返回 32 位整数的方法。</para></summary>
    internal static int CallInt(IntPtr env, IntPtr obj, IntPtr methodId, params JniValue[] args)
    {
        using var argv = JniArgs.From(args);
        return Resolve<CallIntMethodAFn>(env, CallIntMethodAIndex)(env, obj, methodId, argv.Pointer);
    }

    /// <summary>Calls a method returning a 64-bit integer. <para>调用返回 64 位整数的方法。</para></summary>
    internal static long CallLong(IntPtr env, IntPtr obj, IntPtr methodId, params JniValue[] args)
    {
        using var argv = JniArgs.From(args);
        return Resolve<CallLongMethodAFn>(env, CallLongMethodAIndex)(env, obj, methodId, argv.Pointer);
    }

    /// <summary>Calls a void method. <para>调用无返回值方法。</para></summary>
    internal static void CallVoid(IntPtr env, IntPtr obj, IntPtr methodId, params JniValue[] args)
    {
        using var argv = JniArgs.From(args);
        Resolve<CallVoidMethodAFn>(env, CallVoidMethodAIndex)(env, obj, methodId, argv.Pointer);
    }

    /// <summary>Calls a static method returning an object. <para>调用返回对象的静态方法。</para></summary>
    internal static IntPtr CallStaticObject(IntPtr env, IntPtr clazz, IntPtr methodId, params JniValue[] args)
    {
        using var argv = JniArgs.From(args);
        return Resolve<CallStaticObjectMethodAFn>(env, CallStaticObjectMethodAIndex)(env, clazz, methodId, argv.Pointer);
    }

    /// <summary>Creates a Java string. <para>创建 Java 字符串。</para></summary>
    internal static IntPtr NewStringUtf(IntPtr env, string text)
        => Resolve<NewStringUtfFn>(env, NewStringUtfIndex)(env, text);

    /// <summary>Allocates a Java byte array. <para>分配 Java 字节数组。</para></summary>
    internal static IntPtr NewByteArray(IntPtr env, int length)
        => Resolve<NewByteArrayFn>(env, NewByteArrayIndex)(env, length);

    /// <summary>Returns the length of a Java array. <para>返回 Java 数组长度。</para></summary>
    internal static int GetArrayLength(IntPtr env, IntPtr array)
        => Resolve<GetArrayLengthFn>(env, GetArrayLengthIndex)(env, array);

    /// <summary>Reads one element of a Java object array. <para>读取 Java 对象数组的一个元素。</para></summary>
    internal static IntPtr GetObjectArrayElement(IntPtr env, IntPtr array, int index)
        => Resolve<GetObjectArrayElementFn>(env, GetObjectArrayElementIndex)(env, array, index);

    /// <summary>Copies Java bytes into native memory. <para>把 Java 字节复制到原生内存。</para></summary>
    internal static void GetByteArrayRegion(IntPtr env, IntPtr array, int start, int length, IntPtr buffer)
        => Resolve<GetByteArrayRegionFn>(env, GetByteArrayRegionIndex)(env, array, start, length, buffer);

    /// <summary>Copies native bytes into a Java array. <para>把原生字节复制到 Java 数组。</para></summary>
    internal static void SetByteArrayRegion(IntPtr env, IntPtr array, int start, int length, IntPtr buffer)
        => Resolve<SetByteArrayRegionFn>(env, SetByteArrayRegionIndex)(env, array, start, length, buffer);

    /// <summary>Pins a Java byte array for direct access. <para>固定 Java 字节数组以便直接访问。</para></summary>
    internal static IntPtr GetByteArrayElements(IntPtr env, IntPtr array, IntPtr isCopy)
        => Resolve<GetByteArrayElementsFn>(env, GetByteArrayElementsIndex)(env, array, isCopy);

    /// <summary>Unpins a previously pinned Java byte array. <para>解除先前固定的 Java 字节数组。</para></summary>
    internal static void ReleaseByteArrayElements(IntPtr env, IntPtr array, IntPtr elements, int mode)
        => Resolve<ReleaseByteArrayElementsFn>(env, ReleaseByteArrayElementsIndex)(env, array, elements, mode);

    /// <summary>Reads a Java string as modified UTF-8. <para>以修改版 UTF-8 读取 Java 字符串。</para></summary>
    /// <param name="env">The JNI environment. <para>JNI 环境。</para></param>
    /// <param name="str">The Java string. <para>Java 字符串。</para></param>
    /// <returns>The managed string, or <see langword="null"/> for a null reference.
    /// <para>托管字符串；空引用时为 <see langword="null"/>。</para></returns>
    internal static string? ReadString(IntPtr env, IntPtr str)
    {
        if (str == IntPtr.Zero)
        {
            return null;
        }

        var chars = Resolve<GetStringUtfCharsFn>(env, GetStringUtfCharsIndex)(env, str, IntPtr.Zero);
        if (chars == IntPtr.Zero)
        {
            return null;
        }

        try
        {
            return Marshal.PtrToStringUTF8(chars);
        }
        finally
        {
            Resolve<ReleaseStringUtfCharsFn>(env, ReleaseStringUtfCharsIndex)(env, str, chars);
        }
    }

    /// <summary>Builds a JNI object with a constructor. <para>用构造函数创建 JNI 对象。</para></summary>
    internal static IntPtr NewObject(IntPtr env, IntPtr clazz, IntPtr constructorId, params JniValue[] args)
    {
        using var argv = JniArgs.From(args);
        return Resolve<NewObjectAFn>(env, NewObjectAIndex)(env, clazz, constructorId, argv.Pointer);
    }

    /// <summary>
    /// Native storage for one call's <c>jvalue</c> argument array.
    /// <para>一次调用的 <c>jvalue</c> 参数数组的原生存储。</para>
    /// </summary>
    private sealed class JniArgs : IDisposable
    {
        private IntPtr _storage;

        private JniArgs(IntPtr storage) => _storage = storage;

        public IntPtr Pointer => _storage;

        public static JniArgs From(JniValue[] args)
        {
            if (args.Length == 0)
            {
                return new JniArgs(IntPtr.Zero);
            }

            var size = args.Length * Marshal.SizeOf<JniValue>();
            var storage = Marshal.AllocHGlobal(size);
            for (var i = 0; i < args.Length; i++)
            {
                Marshal.WriteInt64(storage, i * sizeof(long), args[i].Payload);
            }

            return new JniArgs(storage);
        }

        public void Dispose()
        {
            if (_storage != IntPtr.Zero)
            {
                Marshal.FreeHGlobal(_storage);
                _storage = IntPtr.Zero;
            }
        }
    }
}
