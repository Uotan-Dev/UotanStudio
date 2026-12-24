using System.Runtime.InteropServices;
using System.Text;

namespace UotanStudio.Comm.Protocols.Ftdi;

/// <summary>
/// A fully managed implementation of the FTDI vendor driver's configuration-area protocol, without loading
/// <c>ftd2xx.dll</c>. It opens the COM-capable USB interface of a VCP-bound FTDI bridge with the platform
/// APIs and sends the private I/O controls to <c>ftdibus.sys</c>. A bridge still bound to the vendor driver
/// is reached through the driver interface.
/// <para>FTDI 厂商驱动配置区协议的纯托管实现，不加载 <c>ftd2xx.dll</c>。它用平台 API 打开仍绑定 VCP 的
/// FTDI 桥接芯片的串口型 USB 接口，并向 <c>ftdibus.sys</c> 发送私有 I/O 控制码。仍绑定厂商驱动的芯片经驱动接口到达。</para>
/// </summary>
/// <remarks>
/// The control codes and buffer layouts below are device-interface contracts verified against real hardware;
/// they are not documented FTDI APIs.
/// <para>下列控制码与缓冲区布局是已在真机验证的设备接口契约，而非 FTDI 公开文档化的 API。</para>
/// </remarks>
internal static partial class FtdiVendorIoctl
{
    private const uint GenericRead = 0x80000000;
    private const uint GenericWrite = 0x40000000;
    private const uint FileShareRead = 0x00000001;
    private const uint FileShareWrite = 0x00000002;
    private const uint OpenExisting = 3;

    /// <summary>Reads the vendor identity block into a 104-byte buffer; the serial starts at byte 24 and
    /// the description at byte 40.</summary>
    /// <para>把厂商身份块读入 104 字节缓冲；序列号自第 24 字节起，描述自第 40 字节起。</para>
    private const uint IoctlGetDeviceInfo = 0x00222198;

    /// <summary>Opens/initializes a handle on the interface (4 bytes in and out).
    /// <para>在接口上打开/初始化一个句柄（进出各 4 字节）。</para></summary>
    private const uint IoctlOpen = 0x002220A4;

    /// <summary>Reads one EEPROM word: 4-byte offset in, 2-byte value out.
    /// <para>读取一个 EEPROM 字：输入 4 字节偏移，输出 2 字节值。</para></summary>
    private const uint IoctlReadEeprom = 0x00222080;

    /// <summary>Writes one EEPROM word: 4-byte offset plus 2-byte value in.
    /// <para>写入一个 EEPROM 字：输入 4 字节偏移加 2 字节值。</para></summary>
    private const uint IoctlWriteEeprom = 0x00222084;

    /// <summary>Erases the EEPROM with the vendor magic 0xADEE0BAD in a 4-byte buffer.
    /// <para>用 4 字节缓冲中的厂商魔数 0xADEE0BAD 擦除 EEPROM。</para></summary>
    private const uint IoctlEraseEeprom = 0x00222088;
    private const uint EraseMagic = 0xADEE0BAD;

    /// <summary>The device interface class the vendor VCP driver publishes for its serial interfaces.
    /// <para>厂商 VCP 驱动为其串口接口发布的设备接口类。</para></summary>
    private static readonly Guid VendorSerialInterfaceGuid = new("219d0508-57a8-4ff5-97a1-bd86587c6c7e");

    /// <summary>The maximum number of interfaces walked by the enumeration.
    /// <para>枚举时遍历的接口数上限。</para></summary>
    private const int MaxInterfaces = 256;

    /// <summary>
    /// Enumerates the vendor-driver endpoints of FTDI bridges currently attached. Each endpoint is one
    /// channel of one chip, addressed by its USB interface path; a multi-channel chip yields one endpoint
    /// per channel, all sharing the same configuration area.
    /// <para>枚举当前所接 FTDI 桥接芯片的厂商驱动端点。每个端点是芯片的一个通道，按其 USB 接口路径寻址；
    /// 多通道芯片会为每个通道产生一个端点，它们共享同一配置区。</para></summary>
    /// <returns>The endpoints; empty when no VCP-bound bridge is present.
    /// <para>端点列表；没有 VCP 绑定的桥接芯片时为空。</para></returns>
    public static IReadOnlyList<FtdiVendorEndpoint> Enumerate()
    {
        if (!OperatingSystem.IsWindows())
        {
            return [];
        }

        List<FtdiVendorEndpoint> endpoints = [];
        var interfaceGuid = VendorSerialInterfaceGuid;
        var deviceInfoSet = SetupDiGetClassDevs(ref interfaceGuid, IntPtr.Zero, IntPtr.Zero,
            DigcfPresent | DigcfDeviceinterface);
        if (deviceInfoSet == IntPtr.Zero || deviceInfoSet == new IntPtr(-1))
        {
            return endpoints;
        }

        try
        {
            var interfaceData = new SpDeviceInterfaceData();
            interfaceData.CbSize = Marshal.SizeOf<SpDeviceInterfaceData>();
            for (var index = 0; index < MaxInterfaces; index++)
            {
                if (!SetupDiEnumDeviceInterfaces(deviceInfoSet, IntPtr.Zero, ref interfaceGuid,
                        (uint)index, ref interfaceData))
                {
                    break;
                }

                var detail = new SpDeviceInterfaceDetailData
                {
                    CbSize = IntPtr.Size == 8 ? 8 : 5
                };
                var required = 0u;
                _ = SetupDiGetDeviceInterfaceDetail(deviceInfoSet, ref interfaceData, IntPtr.Zero, 0,
                    ref required, IntPtr.Zero);
                if (required == 0)
                {
                    continue;
                }

                var detailBuffer = Marshal.AllocHGlobal((int)required);
                try
                {
                    Marshal.WriteInt32(detailBuffer, 0, detail.CbSize);
                    if (!SetupDiGetDeviceInterfaceDetail(deviceInfoSet, ref interfaceData, detailBuffer,
                            required, ref required, IntPtr.Zero))
                    {
                        continue;
                    }

                    var pathOffset = Marshal.OffsetOf<SpDeviceInterfaceDetailData>(
                        nameof(SpDeviceInterfaceDetailData.DevicePath)).ToInt32();
                    var path = Marshal.PtrToStringAnsi(detailBuffer + pathOffset);
                    if (string.IsNullOrWhiteSpace(path) || !TryParseInterface(path, out var endpoint))
                    {
                        continue;
                    }

                    endpoints.Add(endpoint);
                }
                finally
                {
                    Marshal.FreeHGlobal(detailBuffer);
                }
            }
        }
        finally
        {
            SetupDiDestroyDeviceInfoList(deviceInfoSet);
        }

        return endpoints;
    }

    /// <summary>
    /// Parses VID/PID and the interface number out of a device interface path of the form
    /// <c>\\?\usb#vid_0403&amp;pid_6010&amp;mi_01#...#{guid}</c>.
    /// <para>从形如 <c>\\?\usb#vid_0403&amp;pid_6010&amp;mi_01#...#{guid}</c> 的设备接口路径中解析
    /// VID/PID 与接口号。</para></summary>
    private static bool TryParseInterface(string path, out FtdiVendorEndpoint endpoint)
    {
        endpoint = null!;
        var lower = path.ToLowerInvariant();
        var vidIndex = lower.IndexOf("vid_", StringComparison.Ordinal);
        var pidIndex = lower.IndexOf("pid_", StringComparison.Ordinal);
        if (vidIndex < 0 || pidIndex < 0 || vidIndex + 8 > lower.Length || pidIndex + 8 > lower.Length)
        {
            return false;
        }

        if (!ushort.TryParse(path.AsSpan(vidIndex + 4, 4), System.Globalization.NumberStyles.HexNumber,
                null, out var vendorId) ||
            !ushort.TryParse(path.AsSpan(pidIndex + 4, 4), System.Globalization.NumberStyles.HexNumber,
                null, out var productId))
        {
            return false;
        }

        if (!FtdiDeviceRecognizer.IsEepromBridge(vendorId, productId))
        {
            return false;
        }

        var channelIndex = 0;
        var miIndex = lower.IndexOf("mi_", StringComparison.Ordinal);
        if (miIndex >= 0 && miIndex + 5 <= lower.Length &&
            int.TryParse(path.AsSpan(miIndex + 3, 2), System.Globalization.NumberStyles.HexNumber,
                null, out var mi))
        {
            channelIndex = mi;
        }

        var family = FtdiChipInfo.FamilyFromIds(vendorId, productId, null);
        if (family is FtdiChipFamily.Unknown)
        {
            return false;
        }

        endpoint = new FtdiVendorEndpoint(path, vendorId, productId, channelIndex, family);
        return true;
    }

    /// <summary>
    /// Extracts the PnP instance segment from a device interface path such as
    /// <c>\\?\usb#vid_0403&amp;pid_6010&amp;mi_01#6&amp;1a2b&amp;0&amp;2#{guid}</c>. Every channel of one
    /// bridge shares the segment prefix before its final interface index, so it groups endpoints onto one
    /// physical chip without trusting serials.
    /// <para>从形如 <c>\\?\usb#vid_0403&amp;pid_6010&amp;mi_01#6&amp;1a2b&amp;0&amp;2#{guid}</c> 的设备接口
    /// 路径中提取 PnP 实例段。一颗桥接芯片的所有通道共享最终接口索引之前的实例段前缀，因此可在不依赖
    /// 序列号的情况下把端点归到同一芯片。</para>
    /// </summary>
    /// <param name="path">The interface path. <para>接口路径。</para></param>
    /// <returns>The shared chip instance key, or <see langword="null"/> when the path has no such segment.
    /// <para>共享的芯片实例键；路径不含该段时为 <see langword="null"/>。</para></returns>
    internal static string? ParseInstanceId(string path)
    {
        var first = path.IndexOf('#');
        if (first < 0)
        {
            return null;
        }

        var second = path.IndexOf('#', first + 1);
        if (second < 0)
        {
            return null;
        }

        var third = path.IndexOf('#', second + 1);
        if (third < 0)
        {
            return null;
        }

        var instance = path[(second + 1)..third];
        var separator = instance.LastIndexOf('&');
        return separator > 0 ? instance[..separator] : instance;
    }

    /// <summary>Resolves a known interface path into an endpoint without opening it.
    /// <para>把已知接口路径解析为端点，不打开设备。</para></summary>
    internal static FtdiVendorEndpoint? TryResolveEndpoint(string path)
        => TryParseInterface(path, out var endpoint) ? endpoint : null;

    /// <summary>
    /// Opens one endpoint, performs the vendor initialization sequence and reads the chip identity block,
    /// which carries the serial and description the vendor driver assigned.
    /// <para>打开一个端点，执行厂商初始化序列并读取芯片身份块，其中带有厂商驱动分配的序列号与描述。</para></summary>
    public static VendorHandle Open(FtdiVendorEndpoint endpoint)
    {
        var handle = CreateFileW(endpoint.Path, GenericRead | GenericWrite, FileShareRead | FileShareWrite,
            IntPtr.Zero, OpenExisting, 0, IntPtr.Zero);
        if (handle == IntPtr.Zero || handle == new IntPtr(-1))
        {
            var error = Marshal.GetLastWin32Error();
            throw new FtdiException("Ftdi.Vendor.OpenFailed",
                $"Could not open vendor endpoint {endpoint.Path}: Win32 error {error}.");
        }

        try
        {
            var scratch = Marshal.AllocHGlobal(104);
            try
            {
                Marshal.WriteInt32(scratch, 0, 0);
                _ = DeviceIoControl(handle, IoctlGetDeviceInfo, scratch, 104, scratch, 104,
                    out _, IntPtr.Zero);
                Marshal.WriteInt32(scratch, 0, 1);
                if (!DeviceIoControl(handle, IoctlGetDeviceInfo, scratch, 104, scratch, 104,
                        out var returned, IntPtr.Zero) || returned < 16)
                {
                    throw new FtdiException("Ftdi.Vendor.IdentityFailed",
                        $"The vendor endpoint {endpoint.Path} did not return its identity.");
                }

                var serial = ReadAscii(scratch, 24, 16);
                var description = ReadAscii(scratch, 40, 64);

                var openIn = Marshal.AllocHGlobal(4);
                try
                {
                    Marshal.WriteInt32(openIn, 0, 0);
                    _ = DeviceIoControl(handle, IoctlOpen, openIn, 4, openIn, 4, out _, IntPtr.Zero);
                }
                finally
                {
                    Marshal.FreeHGlobal(openIn);
                }

                return new VendorHandle(handle, serial, description);
            }
            finally
            {
                Marshal.FreeHGlobal(scratch);
            }
        }
        catch
        {
            CloseHandle(handle);
            throw;
        }
    }

    private static string ReadAscii(IntPtr buffer, int offset, int maxLength)
    {
        var bytes = new byte[maxLength];
        Marshal.Copy(buffer + offset, bytes, 0, maxLength);
        var end = Array.IndexOf(bytes, (byte)0);
        return Encoding.ASCII.GetString(bytes, 0, end < 0 ? bytes.Length : end).Trim();
    }

    /// <summary>An opened handle on a vendor-driver endpoint. <para>在厂商驱动端点上打开的句柄。</para></summary>
    internal sealed class VendorHandle : IDisposable
    {
        private nint _handle;
        private readonly IntPtr _ioBuffer;
        private bool _disposed;

        internal VendorHandle(nint handle, string serial, string description)
        {
            _handle = handle;
            Serial = serial;
            Description = description;
            _ioBuffer = Marshal.AllocHGlobal(8);
        }

        /// <summary>The driver-assigned serial number. <para>驱动分配的序列号。</para></summary>
        public string Serial { get; }

        /// <summary>The driver-assigned description. <para>驱动分配的描述。</para></summary>
        public string Description { get; }


        /// <summary>Reads one EEPROM word. <para>读取一个 EEPROM 字。</para></summary>
        public ushort ReadWord(int wordOffset)
        {
            EnsureOpen();
            Marshal.WriteInt32(_ioBuffer, 0, wordOffset);
            if (!DeviceIoControl(_handle, IoctlReadEeprom, _ioBuffer, 4, _ioBuffer, 2,
                    out var returned, IntPtr.Zero) || returned < 2)
            {
                var error = Marshal.GetLastWin32Error();
                throw new FtdiException("Ftdi.Vendor.ReadFailed",
                    $"Could not read EEPROM word 0x{wordOffset:X4}: Win32 error {error}.");
            }

            return (ushort)Marshal.ReadInt16(_ioBuffer);
        }

        /// <summary>Writes one EEPROM word. <para>写入一个 EEPROM 字。</para></summary>
        public void WriteWord(int wordOffset, ushort value)
        {
            EnsureOpen();
            Marshal.WriteInt32(_ioBuffer, 0, wordOffset);
            Marshal.WriteInt16(_ioBuffer, 4, unchecked((short)value));
            if (!DeviceIoControl(_handle, IoctlWriteEeprom, _ioBuffer, 6, IntPtr.Zero, 0,
                    out _, IntPtr.Zero))
            {
                var error = Marshal.GetLastWin32Error();
                throw new FtdiException("Ftdi.Vendor.WriteFailed",
                    $"Could not write EEPROM word 0x{wordOffset:X4}: Win32 error {error}.");
            }
        }

        /// <summary>Erases the configuration area. <para>擦除配置区。</para></summary>
        public void EraseAll()
        {
            EnsureOpen();
            Marshal.WriteInt32(_ioBuffer, 0, unchecked((int)EraseMagic));
            if (!DeviceIoControl(_handle, IoctlEraseEeprom, _ioBuffer, 4, IntPtr.Zero, 0,
                    out _, IntPtr.Zero))
            {
                var error = Marshal.GetLastWin32Error();
                throw new FtdiException("Ftdi.Vendor.EraseFailed",
                    $"Could not erase the EEPROM: Win32 error {error}.");
            }
        }

        private void EnsureOpen()
        {
            if (_disposed || _handle == 0)
            {
                throw new ObjectDisposedException(nameof(VendorHandle));
            }
        }

        /// <inheritdoc />
        public void Dispose()
        {
            if (_disposed)
            {
                return;
            }

            _disposed = true;
            Marshal.FreeHGlobal(_ioBuffer);
            var handle = _handle;
            _handle = 0;
            if (handle != 0)
            {
                CloseHandle(handle);
            }
        }
    }

    private const uint DigcfPresent = 0x00000002;
    private const uint DigcfDeviceinterface = 0x00000010;

    [StructLayout(LayoutKind.Sequential)]
    private struct SpDeviceInterfaceData
    {
        public int CbSize;
        public Guid InterfaceClassGuid;
        public int Flags;
        public IntPtr Reserved;
    }

    [StructLayout(LayoutKind.Sequential, CharSet = CharSet.Ansi)]
    private struct SpDeviceInterfaceDetailData
    {
        public int CbSize;
        [MarshalAs(UnmanagedType.ByValTStr, SizeConst = 1)] public string DevicePath;
    }

    [LibraryImport("kernel32.dll", EntryPoint = "CreateFileW", SetLastError = true, StringMarshalling = StringMarshalling.Utf16)]
    private static partial nint CreateFileW(string fileName, uint access, uint shareMode, IntPtr security,
        uint disposition, uint flags, IntPtr template);

    [LibraryImport("kernel32.dll", SetLastError = true)]
    [return: MarshalAs(UnmanagedType.Bool)]
    private static partial bool DeviceIoControl(nint device, uint code, IntPtr inBuffer, uint inBufferSize,
        IntPtr outBuffer, uint outBufferSize, out uint bytesReturned, IntPtr overlapped);

    [LibraryImport("kernel32.dll", SetLastError = true)]
    [return: MarshalAs(UnmanagedType.Bool)]
    private static partial bool CloseHandle(nint handle);

    [LibraryImport("setupapi.dll", EntryPoint = "SetupDiGetClassDevsW", SetLastError = true)]
    private static partial nint SetupDiGetClassDevs(ref Guid classGuid, IntPtr enumerator, IntPtr parent, uint flags);

    [LibraryImport("setupapi.dll", EntryPoint = "SetupDiEnumDeviceInterfaces", SetLastError = true)]
    [return: MarshalAs(UnmanagedType.Bool)]
    private static partial bool SetupDiEnumDeviceInterfaces(nint deviceInfoSet, IntPtr deviceInfoData,
        ref Guid interfaceClassGuid, uint memberIndex, ref SpDeviceInterfaceData deviceInterfaceData);

    [LibraryImport("setupapi.dll", EntryPoint = "SetupDiGetDeviceInterfaceDetailA", SetLastError = true)]
    [return: MarshalAs(UnmanagedType.Bool)]
    private static partial bool SetupDiGetDeviceInterfaceDetail(nint deviceInfoSet,
        ref SpDeviceInterfaceData deviceInterfaceData, IntPtr deviceInterfaceDetailData,
        uint deviceInterfaceDetailDataSize, ref uint requiredSize, IntPtr deviceInfoData);

    [LibraryImport("setupapi.dll", SetLastError = true)]
    [return: MarshalAs(UnmanagedType.Bool)]
    private static partial bool SetupDiDestroyDeviceInfoList(nint deviceInfoSet);
}

/// <summary>One vendor-driver endpoint: a channel of an FTDI bridge addressed by its USB interface path.</summary>
/// <para>一个厂商驱动端点：经其 USB 接口路径寻址的 FTDI 桥接芯片通道。</para>
/// <param name="Path">The Win32 device interface path. <para>Win32 设备接口路径。</para></param>
/// <param name="VendorId">The USB vendor id. <para>USB 厂商 ID。</para></param>
/// <param name="ProductId">The USB product id. <para>USB 产品 ID。</para></param>
/// <param name="ChannelIndex">The USB interface number, used as the channel index. <para>用作通道号的 USB 接口编号。</para></param>
/// <param name="Family">The chip family the VID/PID pair names. <para>VID/PID 组合指向的芯片系列。</para></param>
internal sealed record FtdiVendorEndpoint(string Path, ushort VendorId, ushort ProductId, int ChannelIndex,
    FtdiChipFamily Family);