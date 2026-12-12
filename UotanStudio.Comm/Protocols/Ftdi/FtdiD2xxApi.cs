using System.Runtime.InteropServices;

namespace UotanStudio.Comm.Protocols.Ftdi;

/// <summary>
/// The minimum a configuration-area access path must provide: the identity of the chip it reached, and
/// word-level reads, word-level writes and a whole-area erase. Both access paths implement it so the
/// service above them is written once against the layout, never against a transport.
/// <para>配置区访问路径必须提供的最小能力：所到达芯片的身份，以及按字读取、按字写入与整区擦除。两条访问路径
/// 都实现它，使上层服务只针对布局编写一次，永不针对传输编写。</para>
/// </summary>
internal interface IFtdiEepromTransport : IDisposable
{
    /// <summary>The chip family the transport reached. <para>传输所到达的芯片系列。</para></summary>
    FtdiChipFamily Family { get; }

    /// <summary>The serial number reported for the reached device. <para>所到达设备上报的序列号。</para></summary>
    string SerialNumber { get; }

    /// <summary>The product description reported for the reached device. <para>所到达设备上报的产品描述。</para></summary>
    string Description { get; }

    /// <summary>Reads one 16-bit word of the configuration area. <para>读取配置区的一个 16 位字。</para></summary>
    /// <param name="wordOffset">The word offset from the start of the area. <para>距区域起始的字偏移。</para></param>
    /// <returns>The word as the chip returned it. <para>芯片返回的字。</para></returns>
    ushort ReadWord(int wordOffset);

    /// <summary>Writes one 16-bit word of the configuration area. <para>写入配置区的一个 16 位字。</para></summary>
    /// <param name="wordOffset">The word offset from the start of the area. <para>距区域起始的字偏移。</para></param>
    /// <param name="value">The word to write. <para>要写入的字。</para></param>
    void WriteWord(int wordOffset, ushort value);

    /// <summary>Marks the whole area erased before a rewrite. <para>在重写前把整个区域标记为已擦除。</para></summary>
    void EraseAll();
}

/// <summary>
/// The D2XX vendor library resolved at run time. Nothing links against it at build time: the module is
/// loaded on first use and every entry point is resolved by name, so a host without the vendor driver
/// simply reports the path unavailable instead of failing to start.
/// <para>运行期解析的 D2XX 厂商库。构建期不链接它：首次使用时装载模块并按名解析每个入口，因此没有厂商驱动的
/// 主机只会报告该路径不可用，而不会启动失败。</para>
/// </summary>
internal sealed class FtdiD2xxApi
{
    private const int MaximumDevices = 128;
    private const int SerialBufferBytes = 16;
    private const int DescriptionBufferBytes = 64;

    [UnmanagedFunctionPointer(CallingConvention.StdCall)]
    private delegate uint CreateDeviceInfoListSignature(out uint count);

    [UnmanagedFunctionPointer(CallingConvention.StdCall)]
    private delegate uint GetDeviceInfoDetailSignature(uint index, out uint flags, out uint deviceType,
        out uint id, out uint locationId, byte[] serialNumber, byte[] description, out IntPtr handle);

    [UnmanagedFunctionPointer(CallingConvention.StdCall)]
    private delegate uint OpenSignature(int index, out IntPtr handle);

    [UnmanagedFunctionPointer(CallingConvention.StdCall)]
    private delegate uint CloseSignature(IntPtr handle);

    [UnmanagedFunctionPointer(CallingConvention.StdCall)]
    private delegate uint ReadEepromSignature(IntPtr handle, uint wordOffset, out ushort value);

    [UnmanagedFunctionPointer(CallingConvention.StdCall)]
    private delegate uint WriteEepromSignature(IntPtr handle, uint wordOffset, ushort value);

    [UnmanagedFunctionPointer(CallingConvention.StdCall)]
    private delegate uint EraseEepromSignature(IntPtr handle);

    private static readonly Lock _probeLock = new();
    private static FtdiD2xxApi? _instance;
    private static bool _probed;
    private static long _lastFailedProbeTicks;
    private static readonly long ProbeRetryMilliseconds = 2000;

    private readonly CreateDeviceInfoListSignature _createList;
    private readonly GetDeviceInfoDetailSignature _getDetail;
    private readonly OpenSignature _open;
    private readonly CloseSignature _close;
    private readonly ReadEepromSignature _readEeprom;
    private readonly WriteEepromSignature _writeEeprom;
    private readonly EraseEepromSignature _eraseEeprom;

    private FtdiD2xxApi(nint module)
    {
        _createList = Bind<CreateDeviceInfoListSignature>(module, "FT_CreateDeviceInfoList");
        _getDetail = Bind<GetDeviceInfoDetailSignature>(module, "FT_GetDeviceInfoDetail");
        _open = Bind<OpenSignature>(module, "FT_Open");
        _close = Bind<CloseSignature>(module, "FT_Close");
        _readEeprom = Bind<ReadEepromSignature>(module, "FT_ReadEE");
        _writeEeprom = Bind<WriteEepromSignature>(module, "FT_WriteEE");
        _eraseEeprom = Bind<EraseEepromSignature>(module, "FT_EraseEE");
    }

    /// <summary>
    /// Gets the loaded library, or <see langword="null"/> when the vendor library or one of the entry
    /// points it needs is absent on this host. A successful load is cached for the process; a failed
    /// probe is retried after a short interval so a driver installed after the first scan can still be
    /// picked up by a later enumeration.
    /// <para>获取已装载的库；本机缺少厂商库或其所需入口之一时为 <see langword="null"/>。成功装载后进程内缓存；
    /// 失败的探测会在短间隔后重试，使首次扫描之后才安装的驱动仍能被后续枚举发现。</para>
    /// </summary>
    public static FtdiD2xxApi? Instance
    {
        get
        {
            lock (_probeLock)
            {
                if (_instance is not null || _probed &&
                    Environment.TickCount64 - Interlocked.Read(ref _lastFailedProbeTicks) < ProbeRetryMilliseconds)
                {
                    return _instance;
                }

                _instance = TryLoad();
                _probed = _instance is not null;
                if (_instance is null)
                {
                    Interlocked.Exchange(ref _lastFailedProbeTicks, Environment.TickCount64);
                }

                return _instance;
            }
        }
    }

    /// <summary>Enumerates the chips the vendor driver currently reports. <para>枚举厂商驱动当前上报的芯片。</para>
    /// </summary>
    /// <returns>The reported devices, in driver order. <para>按驱动顺序排列的上报设备。</para></returns>
    public IReadOnlyList<FtdiD2xxDevice> Enumerate()
    {
        if (_createList(out var count) != 0 || count == 0)
        {
            return [];
        }

        var limit = (int)Math.Min(count, MaximumDevices);
        List<FtdiD2xxDevice> devices = [];
        for (var index = 0; index < limit; index++)
        {
            var serial = new byte[SerialBufferBytes];
            var description = new byte[DescriptionBufferBytes];
            if (_getDetail((uint)index, out _, out var deviceType, out var id, out var locationId,
                    serial, description, out _) != 0)
            {
                continue;
            }

            var device = new FtdiD2xxDevice(deviceType, id, ReadNullTerminated(serial),
                ReadNullTerminated(description), locationId, index);
            if (device.Family is FtdiChipFamily.Unknown && device.Description.Length == 0)
            {
                continue;
            }

            devices.Add(device);
        }

        return devices;
    }

    /// <summary>Opens one enumerated chip. <para>打开一个已枚举的芯片。</para></summary>
    /// <param name="index">The enumeration index the device was reported at. <para>该设备被上报时的枚举索引。</para></param>
    /// <returns>The native handle. <para>原生句柄。</para></returns>
    /// <exception cref="FtdiException">The driver refused the open. <para>驱动拒绝打开。</para></exception>
    public nint Open(int index)
    {
        var status = _open(index, out var handle);
        if (status != 0 || handle == 0)
        {
            throw FtdiException.FromStatus("open", status);
        }

        return handle;
    }

    /// <summary>Closes a handle without reporting a failure, because a close is never worth an exception.
    /// <para>关闭句柄且不报告失败，因为关闭失败不值得抛出。</para></summary>
    /// <param name="handle">The native handle. <para>原生句柄。</para></param>
    public void Close(nint handle)
    {
        if (handle != 0)
        {
            _ = _close(handle);
        }
    }

    /// <summary>Reads one word through the vendor driver. <para>经厂商驱动读取一个字。</para></summary>
    /// <param name="handle">The open handle. <para>已打开的句柄。</para></param>
    /// <param name="wordOffset">The word offset. <para>字偏移。</para></param>
    /// <returns>The word. <para>该字。</para></returns>
    /// <exception cref="FtdiException">The driver refused the read. <para>驱动拒绝读取。</para></exception>
    public ushort ReadWord(nint handle, int wordOffset)
    {
        var status = _readEeprom(handle, (uint)wordOffset, out var value);
        return status != 0 ? throw FtdiException.FromStatus("read the EEPROM", status) : value;
    }

    /// <summary>Writes one word through the vendor driver. <para>经厂商驱动写入一个字。</para></summary>
    /// <param name="handle">The open handle. <para>已打开的句柄。</para></param>
    /// <param name="wordOffset">The word offset. <para>字偏移。</para></param>
    /// <param name="value">The word to write. <para>要写入的字。</para></param>
    /// <exception cref="FtdiException">The driver refused the write. <para>驱动拒绝写入。</para></exception>
    public void WriteWord(nint handle, int wordOffset, ushort value)
    {
        var status = _writeEeprom(handle, (uint)wordOffset, value);
        if (status != 0)
        {
            throw FtdiException.FromStatus("write the EEPROM", status);
        }
    }

    /// <summary>Erases the area through the vendor driver. <para>经厂商驱动擦除区域。</para></summary>
    /// <param name="handle">The open handle. <para>已打开的句柄。</para></param>
    /// <exception cref="FtdiException">The driver refused the erase. <para>驱动拒绝擦除。</para></exception>
    public void Erase(nint handle)
    {
        var status = _eraseEeprom(handle);
        if (status != 0)
        {
            throw FtdiException.FromStatus("erase the EEPROM", status);
        }
    }

    private static FtdiD2xxApi? TryLoad()
    {
        foreach (var candidate in CandidateNames())
        {
            if (!NativeLibrary.TryLoad(candidate, out var module))
            {
                continue;
            }

            try
            {
                return new FtdiD2xxApi(module);
            }
            catch (FtdiException)
            {
                continue;
            }
        }

        return null;
    }

    private static IEnumerable<string> CandidateNames()
    {
        yield return "ftd2xx.dll";
        yield return "libftd2xx.so";
        yield return "libftd2xx.so.1";
        yield return "libftd2xx.dylib";
        yield return "ftd2xx";
    }

    private static TDelegate Bind<TDelegate>(nint module, string name)
        where TDelegate : Delegate
    {
        if (!NativeLibrary.TryGetExport(module, name, out var address))
        {
            throw new FtdiException("Ftdi.Library.EntryPoint",
                $"The vendor library does not export '{name}'.");
        }

        return Marshal.GetDelegateForFunctionPointer<TDelegate>(address);
    }

    private static string ReadNullTerminated(ReadOnlySpan<byte> buffer)
    {
        var end = buffer.IndexOf((byte)0);
        return System.Text.Encoding.ASCII.GetString(end < 0 ? buffer : buffer[..end]);
    }
}