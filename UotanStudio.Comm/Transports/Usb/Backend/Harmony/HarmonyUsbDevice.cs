using UotanStudio.Comm.Transports.Usb.Abstractions;

namespace UotanStudio.Comm.Transports.Usb.Backend.Harmony;

internal sealed class HarmonyUsbDevice : UsbDevice
{
    private const string Tag = "harmony-usb";

    /// <summary>Gets the backend tag for the form in use, so a trace names the surface that served it.
    /// <para>获取所用形态的后端标签，使跟踪能指出是哪个接口层服务的。</para>
    /// </summary>
    protected override string BackendName => Tag;

    /// <inheritdoc/>
    public override bool ResetReenumeratesDevice => true;

    internal HarmonyUsbDeviceRecord? Record { get; set; }

    internal string? ProtocolName { get; set; }

    internal byte InterfaceId { get; set; }

    internal HarmonyUsbEndpointRecord ReadEndpoint { get; set; }

    internal HarmonyUsbEndpointRecord WriteEndpoint { get; set; }

    /// <inheritdoc/>
    public override byte EndpointIn => ReadEndpoint.Address;

    /// <inheritdoc/>
    public override byte EndpointOut => WriteEndpoint.Address;

    /// <inheritdoc/>
    protected override bool IsOpen => _session is not null;

    private IHarmonyUsbSession? _session;
    private bool _disposed;

    /// <summary>
    /// Opens the device through the surface and claims the interface the bulk endpoints belong to.
    /// <para>经接口层打开设备并申请批量端点所属的接口。</para>
    /// </summary>
    /// <returns>Zero on success; otherwise a negative backend error.
    /// <para>成功返回零；否则返回负数后端错误码。</para></returns>
    public override int CreateHandle()
    {
        if (_session is not null)
        {
            return 0;
        }

        var record = Record;
        if (record is null)
        {
            OpenFailureDetail = "the platform device record is no longer valid";
            return -1;
        }

        var surface = HarmonyUsbSurfaceRegistry.Current;
        if (surface is null || !surface.IsAvailable)
        {
            OpenFailureDetail = "no HarmonyOS USB surface can serve this process";
            return -2;
        }

        var session = surface.Open(record);
        if (session is null)
        {
            OpenFailureDetail = $"the USB Manager service refused to open {record.Name}";
            return -3;
        }

        if (!session.ClaimInterface(InterfaceId, force: true))
        {
            session.Dispose();
            OpenFailureDetail = $"claiming interface {InterfaceId} on {record.Name} was refused";
            return -4;
        }

        _session = session;
        return 0;
    }

    /// <summary>
    /// Reports that neither supported surface publishes a serial string to a third-party process: the field is
    /// unavailable without a control transfer, and the C API exposes no string accessor.
    /// <para>报告两种受支持接口均不向第三方进程公开序列号字符串：不经控制传输该字段不可用，而 C API 不提供
    /// 字符串访问器。</para>
    /// </summary>
    /// <returns>Always <c>0</c>; <see cref="UsbDevice.SerialNumber"/> stays <see langword="null"/>.
    /// <para>恒为 <c>0</c>；<see cref="UsbDevice.SerialNumber"/> 保持 <see langword="null"/>。</para></returns>
    public override int GetSerialNumber()
    {
        SerialNumber = null;
        return 0;
    }

    /// <inheritdoc/>
    protected override UsbChunkResult ReadChunk(IntPtr buffer, int length, int timeoutMs)
        => Transfer(buffer, length, timeoutMs, ReadEndpoint, isRead: true);

    /// <inheritdoc/>
    protected override UsbChunkResult WriteChunk(IntPtr buffer, int length, int timeoutMs)
        => Transfer(buffer, length, timeoutMs, WriteEndpoint, isRead: false);

    private UsbChunkResult Transfer(IntPtr buffer, int length, int timeoutMs, HarmonyUsbEndpointRecord endpoint, bool isRead)
    {
        var session = _session;
        if (session is null)
        {
            return UsbChunkResult.Fatal(ErrorNoDevice);
        }

        if (endpoint.Address == 0)
        {
            return UsbChunkResult.Fatal(ErrorInvalidEndpoint);
        }

        var staging = new byte[length];
        if (!isRead)
        {
            System.Runtime.InteropServices.Marshal.Copy(buffer, staging, 0, length);
        }

        var transferred = session.BulkTransfer(endpoint, staging, 0, length, timeoutMs);
        if (transferred < 0)
        {
            return isRead && timeoutMs > 0 ? UsbChunkResult.Timeout(ErrorTimeout) : UsbChunkResult.Fatal(ErrorTransfer);
        }

        if (isRead && transferred > 0)
        {
            System.Runtime.InteropServices.Marshal.Copy(staging, 0, buffer, transferred);
        }

        return UsbChunkResult.Success(transferred);
    }

    /// <summary>
    /// Reads data from the device using the default timeout.
    /// <para>使用默认超时从设备读取数据。</para>
    /// </summary>
    /// <param name="length">The number of bytes to read. <para>要读取的字节数。</para></param>
    /// <returns>The received data. <para>接收到的数据。</para></returns>
    public override byte[] Read(int length) => Read(length, DefaultTimeoutMs);

    /// <summary>
    /// Reads data from the device with a specified timeout.
    /// <para>使用指定超时从设备读取数据。</para>
    /// </summary>
    /// <param name="length">The number of bytes to read. <para>要读取的字节数。</para></param>
    /// <param name="timeoutMs">The timeout in milliseconds. <para>超时（毫秒）。</para></param>
    /// <returns>The received data. <para>接收到的数据。</para></returns>
    public override byte[] Read(int length, int timeoutMs)
    {
        var buffer = new byte[length];
        var count = ReadPacket(buffer, 0, length, timeoutMs).Count;
        if (count <= 0)
        {
            return [];
        }

        if (count == length)
        {
            return buffer;
        }

        var trimmed = new byte[count];
        Buffer.BlockCopy(buffer, 0, trimmed, 0, count);
        return trimmed;
    }

    /// <summary>
    /// Writes data to the device using the default timeout.
    /// <para>使用默认超时向设备写入数据。</para>
    /// </summary>
    /// <param name="data">The data to write. <para>要写入的数据。</para></param>
    /// <param name="length">The number of bytes to write. <para>要写入的字节数。</para></param>
    /// <returns>The number of bytes written. <para>实际写入的字节数。</para></returns>
    public override long Write(byte[] data, int length) => Write(data, 0, length, DefaultTimeoutMs);

    /// <summary>
    /// Performs one control transfer through the surface.
    /// <para>经接口层执行一次控制传输。</para>
    /// </summary>
    /// <param name="setupPacket">The setup packet. <para>setup 包。</para></param>
    /// <param name="buffer">The data buffer, or <see langword="null"/> for a zero-length transfer.
    /// <para>数据缓冲区；零长度传输时为 <see langword="null"/>。</para></param>
    /// <param name="offset">The buffer offset. <para>缓冲区偏移。</para></param>
    /// <param name="length">The transfer length. <para>传输长度。</para></param>
    /// <param name="timeoutMs">The timeout in milliseconds. <para>超时（毫秒）。</para></param>
    /// <returns>The number of bytes transferred. <para>实际传输字节数。</para></returns>
    public override int ControlTransfer(UsbSetupPacket setupPacket, byte[]? buffer, int offset, int length, int timeoutMs)
    {
        var session = _session;
        if (session is null)
        {
            throw new UsbDeviceDisconnectedException("The HarmonyOS USB session is not open.", ErrorNoDevice);
        }

        var transferred = session.ControlTransfer(
            (byte)setupPacket.RequestType,
            (byte)setupPacket.Request,
            (ushort)setupPacket.Value,
            (ushort)setupPacket.Index,
            buffer,
            offset,
            length,
            timeoutMs);

        if (transferred < 0)
        {
            throw new IOException($"The HarmonyOS control transfer failed with error {transferred}.");
        }

        return transferred;
    }

    /// <summary>
    /// Resets by closing the session: neither surface offers a pipe-level reset, so the caller reopens the device
    /// afterwards, which is consistent with its reported re-enumeration.
    /// <para>以关闭会话的方式复位：两种接口都不提供管道级复位，调用方随后重开设备，与其上报的重新枚举一致。</para>
    /// </summary>
    public override void Reset()
    {
        ReleaseSession();
    }

    /// <inheritdoc/>
    public override void Dispose()
    {
        if (_disposed)
        {
            return;
        }

        _disposed = true;
        ReleaseSession();
    }

    private void ReleaseSession()
    {
        var session = _session;
        _session = null;
        session?.Dispose();
    }

    private const int ErrorNoDevice = 19;
    private const int ErrorInvalidEndpoint = 22;
    private const int ErrorTimeout = 110;
    private const int ErrorTransfer = 5;
}