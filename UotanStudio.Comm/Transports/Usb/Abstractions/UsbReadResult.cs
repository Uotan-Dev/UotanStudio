namespace UotanStudio.Comm.Transports.Usb.Abstractions;

internal readonly struct UsbReadResult(int count, bool isTimeout, bool isShortPacket)
{
    /// <summary>
    /// Gets the number of bytes actually read.
    /// <para>获取实际读取的字节数。</para>
    /// </summary>
    public int Count { get; } = count;

    /// <summary>
    /// Gets a value indicating whether the operation timed out (no data within the deadline).
    /// <para>获取一个值，指示操作是否超时（期限内没有数据）。</para>
    /// When <c>true</c>, <see cref="Count"/> holds any bytes that arrived before the deadline
    /// (possibly zero).
    /// <para>为 <c>true</c> 时，<see cref="Count"/> 保存超时前到达的字节数（可能为零）。</para>
    /// </summary>
    public bool IsTimeout { get; } = isTimeout;

    /// <summary>
    /// Gets a value indicating whether the device ended the transfer with fewer bytes than
    /// requested (a short packet — the USB Message boundary).
    /// <para>获取一个值，指示设备是否以少于请求的字节数结束传输（短包——USB 消息边界）。</para>
    /// A short packet is a successful, complete USB transfer; it is mutually exclusive with
    /// <see cref="IsTimeout"/>.
    /// <para>短包是成功且完整的 USB 传输；它与 <see cref="IsTimeout"/> 互斥。</para>
    /// </summary>
    public bool IsShortPacket { get; } = isShortPacket;

    /// <inheritdoc />
    public override string ToString()
    {
        return IsTimeout ? $"UsbReadResult(Count={Count}, Timeout)"
            : IsShortPacket ? $"UsbReadResult(Count={Count}, ShortPacket)"
            : $"UsbReadResult(Count={Count})";
    }
}