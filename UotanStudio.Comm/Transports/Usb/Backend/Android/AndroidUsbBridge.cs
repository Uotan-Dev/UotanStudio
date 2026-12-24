using System.Runtime.InteropServices;

namespace UotanStudio.Comm.Transports.Usb.Backend.Android;

/// <summary>
/// One attached device as the platform's USB Host API reports it, with the references needed to open it.
/// <para>平台 USB Host API 报告的一台接入设备，以及打开它所需的引用。</para>
/// </summary>
/// <param name="DeviceName">The platform device name, unique per attached device.
/// <para>平台设备名，对每台接入设备唯一。</para></param>
/// <param name="VendorId">The vendor id. <para>厂商 ID。</para></param>
/// <param name="ProductId">The product id. <para>产品 ID。</para></param>
/// <param name="DeviceClass">The device-level class. <para>设备级类代码。</para></param>
/// <param name="Interfaces">The interface triples plus their endpoint addresses.
/// <para>接口三元组及其端点地址。</para></param>
/// <param name="Handle">The local reference to the platform device object.
/// <para>平台设备对象的局部引用。</para></param>
internal sealed record AndroidUsbDeviceRecord(
    string DeviceName,
    ushort VendorId,
    ushort ProductId,
    int DeviceClass,
    IReadOnlyList<AndroidUsbInterfaceRecord> Interfaces,
    IntPtr Handle);

/// <summary>
/// One interface of an attached device. <para>接入设备的一个接口。</para>
/// </summary>
/// <param name="InterfaceNumber">The interface number. <para>接口编号。</para></param>
/// <param name="Class">The interface class. <para>接口类代码。</para></param>
/// <param name="SubClass">The interface subclass. <para>接口子类代码。</para></param>
/// <param name="Protocol">The interface protocol. <para>接口协议代码。</para></param>
/// <param name="Endpoints">The endpoints declared by the interface, each with its address and maximum packet size.
/// <para>该接口声明的端点，每个端点含地址与最大包长。</para></param>
internal sealed record AndroidUsbInterfaceRecord(
    byte InterfaceNumber,
    byte Class,
    byte SubClass,
    byte Protocol,
    IReadOnlyList<AndroidUsbEndpointRecord> Endpoints);

/// <summary>
/// One endpoint of an interface as the platform reports it.
/// <para>平台报告的一个接口端点。</para>
/// </summary>
/// <param name="Address">The endpoint address including the direction bit. <para>含方向位的端点地址。</para></param>
/// <param name="MaxPacketSize">The endpoint <c>wMaxPacketSize</c> reported by <c>UsbEndpoint.getMaxPacketSize()</c>.
/// <para><c>UsbEndpoint.getMaxPacketSize()</c> 报告的端点 <c>wMaxPacketSize</c>。</para></param>
internal sealed record AndroidUsbEndpointRecord(byte Address, ushort MaxPacketSize);

/// <summary>
/// Drives the platform's <c>android.hardware.usb</c> object graph through JNI.
/// <para>通过 JNI 驱动平台的 <c>android.hardware.usb</c> 对象图。</para>
/// </summary>
/// <remarks>
/// Class and method ids are resolved once and cached as global references for the process lifetime: a
/// <c>jmethodID</c> stays valid while its class is loaded, and the platform keeps these classes loaded.
/// Object references returned by calls are local references released by this type before it returns, except
/// the device handles it hands back, which the caller releases.
/// <para>类与方法 ID 只解析一次，并作为全局引用缓存至进程结束：只要类仍被加载，<c>jmethodID</c> 就始终有效，
/// 而平台会保持这些类处于加载状态。调用返回的对象引用会由本类型在返回前释放，只有它交回的设备句柄由调用方释放。</para>
/// <para>Every call site passes a context object (an <c>android.content.Context</c>) obtained from the host
/// through <see cref="AndroidUsbHost.ContextHandle"/>; this backend never creates an activity of its own.
/// 每个调用点都传入宿主经 <see cref="AndroidUsbHost.ContextHandle"/> 提供的上下文对象（<c>android.content.Context</c>）；
/// 本后端从不自行创建 Activity。</para>
/// </remarks>
internal static class AndroidUsbBridge
{
    private const string ManagerClassName = "android/hardware/usb/UsbManager";
    private const string DeviceClassName = "android/hardware/usb/UsbDevice";
    private const string InterfaceClassName = "android/hardware/usb/UsbInterface";
    private const string EndpointClassName = "android/hardware/usb/UsbEndpoint";
    private const string ConnectionClassName = "android/hardware/usb/UsbDeviceConnection";
    private const string ContextClassName = "android/content/Context";
    private const string MapClassName = "java/util/HashMap";
    private const string CollectionClassName = "java/util/Collection";
    private const string SetClassName = "java/util/Set";
    private const string IteratorClassName = "java/util/Iterator";
    /// <summary>The service name <c>Context.getSystemService</c> expects for the USB manager.
    /// <para><c>Context.getSystemService</c> 期望的 USB 管理器服务名。</para>
    /// </summary>
    private const string ContextUsbService = "usb";

    private static readonly Lock Sync = new();
    private static Tables? _tables;

    /// <summary>
    /// Every id the bridge needs, resolved against the VM once.
    /// <para>桥接所需的全部 ID，针对 VM 解析一次。</para>
    /// </summary>
    private sealed class Tables
    {
        public IntPtr ManagerClass;
        public IntPtr DeviceClass;
        public IntPtr InterfaceClass;
        public IntPtr EndpointClass;
        public IntPtr ConnectionClass;
        public IntPtr MapClass;
        public IntPtr CollectionClass;
        public IntPtr SetClass;
        public IntPtr IteratorClass;

        public IntPtr GetSystemService;
        public IntPtr GetDeviceList;
        public IntPtr HasPermission;
        public IntPtr OpenDevice;
        public IntPtr GetDeviceName;
        public IntPtr GetVendorId;
        public IntPtr GetProductId;
        public IntPtr GetDeviceClass;
        public IntPtr GetInterfaceCount;
        public IntPtr GetDeviceInterface;
        public IntPtr GetSerialNumber;

        public IntPtr GetInterfaceNumber;
        public IntPtr GetInterfaceClass;
        public IntPtr GetInterfaceSubclass;
        public IntPtr GetInterfaceProtocol;
        public IntPtr GetEndpointCount;
        public IntPtr GetEndpoint;

        public IntPtr GetEndpointAddress;
        public IntPtr GetEndpointMaxPacketSize;

        public IntPtr GetFileDescriptor;
        public IntPtr CloseConnection;
        public IntPtr ClaimInterface;
        public IntPtr ReleaseInterface;
        public IntPtr BulkTransfer;
        public IntPtr ControlTransfer;

        public IntPtr MapValues;
        public IntPtr CollectionIterator;
        public IntPtr IteratorHasNext;
        public IntPtr IteratorNext;
    }

    private static IntPtr Resolve(IntPtr env, IntPtr clazz, string name, string signature)
    {
        var id = AndroidJniEnv.GetMethodId(env, clazz, name, signature);
        AndroidJniEnv.ThrowIfPending(env, name);
        return id;
    }

    private static Tables Build(IntPtr env)
    {
        var manager = AndroidJniEnv.FindClass(env, ManagerClassName);
        var device = AndroidJniEnv.FindClass(env, DeviceClassName);
        var iface = AndroidJniEnv.FindClass(env, InterfaceClassName);
        var endpoint = AndroidJniEnv.FindClass(env, EndpointClassName);
        var connection = AndroidJniEnv.FindClass(env, ConnectionClassName);
        var map = AndroidJniEnv.FindClass(env, MapClassName);
        var collection = AndroidJniEnv.FindClass(env, CollectionClassName);
        var set = AndroidJniEnv.FindClass(env, SetClassName);
        var iterator = AndroidJniEnv.FindClass(env, IteratorClassName);
        var context = AndroidJniEnv.FindClass(env, ContextClassName);
        AndroidJniEnv.ThrowIfPending(env, "FindClass");

        var tables = new Tables
        {
            ManagerClass = AndroidJniEnv.NewGlobalRef(env, manager),
            DeviceClass = AndroidJniEnv.NewGlobalRef(env, device),
            InterfaceClass = AndroidJniEnv.NewGlobalRef(env, iface),
            EndpointClass = AndroidJniEnv.NewGlobalRef(env, endpoint),
            ConnectionClass = AndroidJniEnv.NewGlobalRef(env, connection),
            MapClass = AndroidJniEnv.NewGlobalRef(env, map),
            CollectionClass = AndroidJniEnv.NewGlobalRef(env, collection),
            SetClass = AndroidJniEnv.NewGlobalRef(env, set),
            IteratorClass = AndroidJniEnv.NewGlobalRef(env, iterator),
            GetSystemService = Resolve(env, context, "getSystemService", "(Ljava/lang/String;)Ljava/lang/Object;"),
            GetDeviceList = Resolve(env, manager, "getDeviceList", "()Ljava/util/HashMap;"),
            HasPermission = Resolve(env, manager, "hasPermission", "(Landroid/hardware/usb/UsbDevice;)Z"),
            OpenDevice = Resolve(env, manager, "openDevice", "(Landroid/hardware/usb/UsbDevice;)Landroid/hardware/usb/UsbDeviceConnection;"),
            GetDeviceName = Resolve(env, device, "getDeviceName", "()Ljava/lang/String;"),
            GetVendorId = Resolve(env, device, "getVendorId", "()I"),
            GetProductId = Resolve(env, device, "getProductId", "()I"),
            GetDeviceClass = Resolve(env, device, "getDeviceClass", "()I"),
            GetInterfaceCount = Resolve(env, device, "getInterfaceCount", "()I"),
            GetDeviceInterface = Resolve(env, device, "getInterface", "(I)Landroid/hardware/usb/UsbInterface;"),
            GetSerialNumber = Resolve(env, device, "getSerialNumber", "()Ljava/lang/String;"),
            GetInterfaceNumber = Resolve(env, iface, "getInterfaceNumber", "()I"),
            GetInterfaceClass = Resolve(env, iface, "getInterfaceClass", "()I"),
            GetInterfaceSubclass = Resolve(env, iface, "getInterfaceSubclass", "()I"),
            GetInterfaceProtocol = Resolve(env, iface, "getInterfaceProtocol", "()I"),
            GetEndpointCount = Resolve(env, iface, "getEndpointCount", "()I"),
            GetEndpoint = Resolve(env, iface, "getEndpoint", "(I)Landroid/hardware/usb/UsbEndpoint;"),
            GetEndpointAddress = Resolve(env, endpoint, "getAddress", "()I"),
            GetEndpointMaxPacketSize = Resolve(env, endpoint, "getMaxPacketSize", "()I"),
            GetFileDescriptor = Resolve(env, connection, "getFileDescriptor", "()I"),
            CloseConnection = Resolve(env, connection, "close", "()V"),
            ClaimInterface = Resolve(env, connection, "claimInterface", "(Landroid/hardware/usb/UsbInterface;Z)Z"),
            ReleaseInterface = Resolve(env, connection, "releaseInterface", "(Landroid/hardware/usb/UsbInterface;)Z"),
            BulkTransfer = Resolve(env, connection, "bulkTransfer", "(Landroid/hardware/usb/UsbEndpoint;[BII)I"),
            ControlTransfer = Resolve(env, connection, "controlTransfer", "(IIII[BI)I"),
            MapValues = Resolve(env, map, "values", "()Ljava/util/Collection;"),
            CollectionIterator = Resolve(env, collection, "iterator", "()Ljava/util/Iterator;"),
            IteratorHasNext = Resolve(env, iterator, "hasNext", "()Z"),
            IteratorNext = Resolve(env, iterator, "next", "()Ljava/lang/Object;"),
        };

        foreach (var local in new[] { manager, device, iface, endpoint, connection, map, collection, set, iterator, context })
        {
            AndroidJniEnv.DeleteLocalRef(env, local);
        }

        return tables;
    }

    /// <summary>Gets the cached <c>controlTransfer</c> method id of a connection.
    /// <para>获取连接上缓存的 <c>controlTransfer</c> 方法 ID。</para>
    /// </summary>
    /// <param name="env">The JNI environment. <para>JNI 环境。</para></param>
    /// <returns>The method id. <para>方法 ID。</para></returns>
    public static IntPtr ControlTransferMethodId(IntPtr env) => TablesFor(env).ControlTransfer;

    private static Tables TablesFor(IntPtr env)
    {
        var tables = Volatile.Read(ref _tables);
        if (tables is not null)
        {
            return tables;
        }

        lock (Sync)
        {
            return _tables ??= Build(env);
        }
    }

    /// <summary>Creates a VM-lifetime reference to the manager of one context.
    /// <para>为某个上下文创建到其管理器的 VM 生命周期引用。</para>
    /// </summary>
    /// <param name="env">The JNI environment. <para>JNI 环境。</para></param>
    /// <param name="context">The context object. <para>上下文对象。</para></param>
    /// <returns>The manager reference, or zero. <para>管理器引用，或零。</para></returns>
    public static IntPtr AcquireManager(IntPtr env, IntPtr context)
    {
        var tables = TablesFor(env);
        var serviceName = AndroidJniEnv.NewStringUtf(env, ContextUsbService);
        AndroidJniEnv.ThrowIfPending(env, "NewStringUTF");
        var manager = AndroidJniEnv.CallObject(env, context, tables.GetSystemService, JniValue.Object(serviceName));
        AndroidJniEnv.ThrowIfPending(env, "getSystemService(usb)");
        AndroidJniEnv.DeleteLocalRef(env, serviceName);
        if (manager == IntPtr.Zero)
        {
            return IntPtr.Zero;
        }

        var global = AndroidJniEnv.NewGlobalRef(env, manager);
        AndroidJniEnv.DeleteLocalRef(env, manager);
        return global;
    }

    /// <summary>
    /// Enumerates every attached device. The returned records own one local reference each and must be released
    /// with <see cref="ReleaseDevice"/> by the caller before its JNI frame ends.
    /// <para>枚举全部接入设备。返回的每条记录各自持有一个局部引用，调用方必须在其 JNI 帧结束前用
    /// <see cref="ReleaseDevice"/> 释放。</para>
    /// </summary>
    /// <param name="env">The JNI environment. <para>JNI 环境。</para></param>
    /// <param name="manager">The global manager reference. <para>全局管理器引用。</para></param>
    /// <returns>The attached devices. <para>已接入的设备。</para></returns>
    public static List<AndroidUsbDeviceRecord> Enumerate(IntPtr env, IntPtr manager)
    {
        var tables = TablesFor(env);
        var devices = new List<AndroidUsbDeviceRecord>();
        var map = AndroidJniEnv.CallObject(env, manager, tables.GetDeviceList);
        AndroidJniEnv.ThrowIfPending(env, "getDeviceList");
        if (map == IntPtr.Zero)
        {
            return devices;
        }

        var values = AndroidJniEnv.CallObject(env, map, tables.MapValues);
        AndroidJniEnv.ThrowIfPending(env, "HashMap.values");
        AndroidJniEnv.DeleteLocalRef(env, map);
        if (values == IntPtr.Zero)
        {
            return devices;
        }

        var iterator = AndroidJniEnv.CallObject(env, values, tables.CollectionIterator);
        AndroidJniEnv.ThrowIfPending(env, "Collection.iterator");
        AndroidJniEnv.DeleteLocalRef(env, values);
        if (iterator == IntPtr.Zero)
        {
            return devices;
        }

        try
        {
            while (AndroidJniEnv.CallBoolean(env, iterator, tables.IteratorHasNext))
            {
                var device = AndroidJniEnv.CallObject(env, iterator, tables.IteratorNext);
                AndroidJniEnv.ThrowIfPending(env, "Iterator.next");
                if (device == IntPtr.Zero)
                {
                    continue;
                }

                var record = Describe(env, tables, device);
                if (record is null)
                {
                    AndroidJniEnv.DeleteLocalRef(env, device);
                    continue;
                }

                devices.Add(record);
            }
        }
        finally
        {
            AndroidJniEnv.DeleteLocalRef(env, iterator);
        }

        return devices;
    }

    /// <summary>Reads one device object into a record that owns the supplied reference.
    /// <para>把一个设备对象读入记录，记录随之持有传入的引用。</para>
    /// </summary>
    private static AndroidUsbDeviceRecord? Describe(IntPtr env, Tables tables, IntPtr device)
    {
        var nameReference = AndroidJniEnv.CallObject(env, device, tables.GetDeviceName);
        AndroidJniEnv.ThrowIfPending(env, "UsbDevice.getDeviceName");
        string? name;
        try
        {
            name = AndroidJniEnv.ReadString(env, nameReference);
        }
        finally
        {
            AndroidJniEnv.DeleteLocalRef(env, nameReference);
        }

        if (string.IsNullOrWhiteSpace(name))
        {
            AndroidJniEnv.DeleteLocalRef(env, device);
            return null;
        }

        var vendorId = (ushort)AndroidJniEnv.CallInt(env, device, tables.GetVendorId);
        var productId = (ushort)AndroidJniEnv.CallInt(env, device, tables.GetProductId);
        var deviceClass = AndroidJniEnv.CallInt(env, device, tables.GetDeviceClass);
        var interfaceCount = AndroidJniEnv.CallInt(env, device, tables.GetInterfaceCount);
        var interfaces = new List<AndroidUsbInterfaceRecord>(Math.Max(interfaceCount, 0));
        for (var index = 0; index < interfaceCount; index++)
        {
            var iface = AndroidJniEnv.CallObject(env, device, tables.GetDeviceInterface, JniValue.Int(index));
            AndroidJniEnv.ThrowIfPending(env, "UsbDevice.getInterface");
            if (iface == IntPtr.Zero)
            {
                continue;
            }

            try
            {
                var endpoints = new List<AndroidUsbEndpointRecord>();
                var endpointCount = AndroidJniEnv.CallInt(env, iface, tables.GetEndpointCount);
                for (var endpointIndex = 0; endpointIndex < endpointCount; endpointIndex++)
                {
                    var endpoint = AndroidJniEnv.CallObject(env, iface, tables.GetEndpoint, JniValue.Int(endpointIndex));
                    AndroidJniEnv.ThrowIfPending(env, "UsbInterface.getEndpoint");
                    if (endpoint == IntPtr.Zero)
                    {
                        continue;
                    }

                    var address = (byte)AndroidJniEnv.CallInt(env, endpoint, tables.GetEndpointAddress);
                    var maxPacketSize = (ushort)Math.Clamp(
                        AndroidJniEnv.CallInt(env, endpoint, tables.GetEndpointMaxPacketSize), 0, ushort.MaxValue);
                    endpoints.Add(new AndroidUsbEndpointRecord(address, maxPacketSize));
                    AndroidJniEnv.DeleteLocalRef(env, endpoint);
                }

                interfaces.Add(new AndroidUsbInterfaceRecord(
                    (byte)AndroidJniEnv.CallInt(env, iface, tables.GetInterfaceNumber),
                    (byte)AndroidJniEnv.CallInt(env, iface, tables.GetInterfaceClass),
                    (byte)AndroidJniEnv.CallInt(env, iface, tables.GetInterfaceSubclass),
                    (byte)AndroidJniEnv.CallInt(env, iface, tables.GetInterfaceProtocol),
                    endpoints));
            }
            finally
            {
                AndroidJniEnv.DeleteLocalRef(env, iface);
            }
        }

        return new AndroidUsbDeviceRecord(name, vendorId, productId, deviceClass, interfaces, device);
    }

    /// <summary>Releases the device reference a record owns. <para>释放记录持有的设备引用。</para></summary>
    /// <param name="env">The JNI environment. <para>JNI 环境。</para></param>
    /// <param name="record">The record. <para>记录。</para></param>
    public static void ReleaseDevice(IntPtr env, AndroidUsbDeviceRecord record)
        => AndroidJniEnv.DeleteLocalRef(env, record.Handle);

    /// <summary>Reports whether the process holds permission for a device.
    /// <para>报告进程是否持有某设备的权限。</para>
    /// </summary>
    /// <param name="env">The JNI environment. <para>JNI 环境。</para></param>
    /// <param name="manager">The manager reference. <para>管理器引用。</para></param>
    /// <param name="record">The device. <para>设备。</para></param>
    /// <returns><see langword="true"/> when permission is held. <para>持有权限时返回 <see langword="true"/>。</para></returns>
    public static bool HasPermission(IntPtr env, IntPtr manager, AndroidUsbDeviceRecord record)
    {
        var tables = TablesFor(env);
        var granted = AndroidJniEnv.CallBoolean(env, manager, tables.HasPermission, JniValue.Object(record.Handle));
        AndroidJniEnv.ThrowIfPending(env, "UsbManager.hasPermission");
        return granted;
    }

    /// <summary>Opens a device and returns its connection object, or zero when the platform refused.
    /// <para>打开设备并返回其连接对象；平台拒绝时返回零。</para>
    /// </summary>
    /// <param name="env">The JNI environment. <para>JNI 环境。</para></param>
    /// <param name="manager">The manager reference. <para>管理器引用。</para></param>
    /// <param name="record">The device. <para>设备。</para></param>
    /// <param name="connection">The connection object. <para>连接对象。</para></param>
    /// <returns><see langword="true"/> when the device opened. <para>设备打开成功时返回 <see langword="true"/>。</para></returns>
    public static bool TryOpenDevice(IntPtr env, IntPtr manager, AndroidUsbDeviceRecord record, out IntPtr connection)
    {
        var tables = TablesFor(env);
        connection = AndroidJniEnv.CallObject(env, manager, tables.OpenDevice, JniValue.Object(record.Handle));
        AndroidJniEnv.ThrowIfPending(env, "UsbManager.openDevice");
        return connection != IntPtr.Zero;
    }

    /// <summary>Reads the native file descriptor of a connection. <para>读取连接的原生文件描述符。</para></summary>
    public static int GetFileDescriptor(IntPtr env, IntPtr connection)
        => AndroidJniEnv.CallInt(env, connection, TablesFor(env).GetFileDescriptor);

    /// <summary>Closes a connection and releases its platform resources.
    /// <para>关闭连接并释放其平台资源。</para></summary>
    public static void CloseConnection(IntPtr env, IntPtr connection)
    {
        AndroidJniEnv.CallVoid(env, connection, TablesFor(env).CloseConnection);
        AndroidJniEnv.ThrowIfPending(env, "UsbDeviceConnection.close");
    }

    /// <summary>Claims one interface of an open connection. <para>申请已打开连接的一个接口。</para></summary>
    /// <param name="env">The JNI environment. <para>JNI 环境。</para></param>
    /// <param name="connection">The connection object. <para>连接对象。</para></param>
    /// <param name="device">The device object the interface belongs to. <para>该接口所属的设备对象。</para></param>
    /// <param name="interfaceNumber">The interface number to claim. <para>要申请的接口编号。</para></param>
    /// <param name="force">Whether to detach a kernel driver bound to the interface.
    /// <para>是否摘下绑定在该接口上的内核驱动。</para></param>
    /// <returns><see langword="true"/> when the interface was claimed. <para>接口申请成功时返回 <see langword="true"/>。</para></returns>
    public static bool ClaimInterface(IntPtr env, IntPtr connection, IntPtr device, byte interfaceNumber, bool force)
    {
        var tables = TablesFor(env);
        var iface = FindInterface(env, tables, device, interfaceNumber);
        if (iface == IntPtr.Zero)
        {
            return false;
        }

        try
        {
            var claimed = AndroidJniEnv.CallBoolean(env, connection, tables.ClaimInterface, JniValue.Object(iface), JniValue.Boolean(force));
            AndroidJniEnv.ThrowIfPending(env, "UsbDeviceConnection.claimInterface");
            return claimed;
        }
        finally
        {
            AndroidJniEnv.DeleteLocalRef(env, iface);
        }
    }

    /// <summary>Releases one claimed interface. <para>释放已申请的接口。</para></summary>
    public static bool ReleaseInterface(IntPtr env, IntPtr connection, IntPtr device, byte interfaceNumber)
    {
        var tables = TablesFor(env);
        var iface = FindInterface(env, tables, device, interfaceNumber);
        if (iface == IntPtr.Zero)
        {
            return false;
        }

        try
        {
            var released = AndroidJniEnv.CallBoolean(env, connection, tables.ReleaseInterface, JniValue.Object(iface));
            AndroidJniEnv.ThrowIfPending(env, "UsbDeviceConnection.releaseInterface");
            return released;
        }
        finally
        {
            AndroidJniEnv.DeleteLocalRef(env, iface);
        }
    }

    /// <summary>Finds the interface object of one number. <para>查找某个编号的接口对象。</para></summary>
    private static IntPtr FindInterface(IntPtr env, Tables tables, IntPtr device, byte interfaceNumber)
    {
        var count = AndroidJniEnv.CallInt(env, device, tables.GetInterfaceCount);
        for (var index = 0; index < count; index++)
        {
            var iface = AndroidJniEnv.CallObject(env, device, tables.GetDeviceInterface, JniValue.Int(index));
            AndroidJniEnv.ThrowIfPending(env, "UsbDevice.getInterface");
            if (iface == IntPtr.Zero)
            {
                continue;
            }

            var number = (byte)AndroidJniEnv.CallInt(env, iface, tables.GetInterfaceNumber);
            if (number == interfaceNumber)
            {
                return iface;
            }

            AndroidJniEnv.DeleteLocalRef(env, iface);
        }

        return IntPtr.Zero;
    }

    /// <summary>
    /// Performs one bulk transfer on the endpoint with the given address, copying from or into the supplied
    /// buffer.
    /// <para>在具有给定地址的端点上执行一次批量传输，从传入的缓冲区拷出或拷入。</para>
    /// </summary>
    /// <param name="env">The JNI environment. <para>JNI 环境。</para></param>
    /// <param name="connection">The connection object. <para>连接对象。</para></param>
    /// <param name="device">The device object. <para>设备对象。</para></param>
    /// <param name="interfaceNumber">The interface owning the endpoint. <para>拥有该端点的接口编号。</para></param>
    /// <param name="endpointAddress">The endpoint address. <para>端点地址。</para></param>
    /// <param name="buffer">The caller buffer. <para>调用方缓冲区。</para></param>
    /// <param name="offset">The offset inside <paramref name="buffer"/>. <para><paramref name="buffer"/> 内的偏移。</para></param>
    /// <param name="length">The transfer length. <para>传输长度。</para></param>
    /// <param name="timeoutMs">The transfer timeout in milliseconds. <para>传输超时（毫秒）。</para></param>
    /// <param name="isRead">Whether the transfer moves data device-to-host.
    /// <para>传输是否为设备到主机方向。</para></param>
    /// <returns>The number of bytes transferred, or a negative platform error.
    /// <para>实际传输的字节数，或负数的平台错误码。</para></returns>
    public static int BulkTransfer(
        IntPtr env,
        IntPtr connection,
        IntPtr device,
        byte interfaceNumber,
        byte endpointAddress,
        byte[] buffer,
        int offset,
        int length,
        int timeoutMs,
        bool isRead)
    {
        var tables = TablesFor(env);
        var endpoint = FindEndpoint(env, tables, device, interfaceNumber, endpointAddress);
        if (endpoint == IntPtr.Zero)
        {
            return -1;
        }

        try
        {
            var payload = AndroidJniEnv.NewByteArray(env, length);
            AndroidJniEnv.ThrowIfPending(env, "NewByteArray");
            if (payload == IntPtr.Zero)
            {
                return -1;
            }

            try
            {
                if (!isRead)
                {
                    var pinned = GCHandle.Alloc(buffer, GCHandleType.Pinned);
                    try
                    {
                        AndroidJniEnv.SetByteArrayRegion(env, payload, 0, length, IntPtr.Add(pinned.AddrOfPinnedObject(), offset));
                    }
                    finally
                    {
                        pinned.Free();
                    }
                }

                var transferred = AndroidJniEnv.CallInt(
                    env,
                    connection,
                    tables.BulkTransfer,
                    JniValue.Object(endpoint),
                    JniValue.Object(payload),
                    JniValue.Int(0),
                    JniValue.Int(length),
                    JniValue.Int(timeoutMs));
                AndroidJniEnv.ThrowIfPending(env, "UsbDeviceConnection.bulkTransfer");
                if (transferred > 0 && isRead)
                {
                    var pinned = GCHandle.Alloc(buffer, GCHandleType.Pinned);
                    try
                    {
                        AndroidJniEnv.GetByteArrayRegion(env, payload, 0, transferred, IntPtr.Add(pinned.AddrOfPinnedObject(), offset));
                    }
                    finally
                    {
                        pinned.Free();
                    }
                }

                return transferred;
            }
            finally
            {
                AndroidJniEnv.DeleteLocalRef(env, payload);
            }
        }
        finally
        {
            AndroidJniEnv.DeleteLocalRef(env, endpoint);
        }
    }

    /// <summary>Finds the endpoint object of one address on one interface.
    /// <para>在某个接口上查找某个地址的端点对象。</para>
    /// </summary>
    private static IntPtr FindEndpoint(IntPtr env, Tables tables, IntPtr device, byte interfaceNumber, byte endpointAddress)
    {
        var iface = FindInterface(env, tables, device, interfaceNumber);
        if (iface == IntPtr.Zero)
        {
            return IntPtr.Zero;
        }

        try
        {
            var count = AndroidJniEnv.CallInt(env, iface, tables.GetEndpointCount);
            for (var index = 0; index < count; index++)
            {
                var endpoint = AndroidJniEnv.CallObject(env, iface, tables.GetEndpoint, JniValue.Int(index));
                AndroidJniEnv.ThrowIfPending(env, "UsbInterface.getEndpoint");
                if (endpoint == IntPtr.Zero)
                {
                    continue;
                }

                if (AndroidJniEnv.CallInt(env, endpoint, tables.GetEndpointAddress) == endpointAddress)
                {
                    return endpoint;
                }

                AndroidJniEnv.DeleteLocalRef(env, endpoint);
            }
        }
        finally
        {
            AndroidJniEnv.DeleteLocalRef(env, iface);
        }

        return IntPtr.Zero;
    }
}