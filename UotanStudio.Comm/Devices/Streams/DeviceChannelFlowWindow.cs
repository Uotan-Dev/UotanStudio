namespace UotanStudio.Comm.Devices.Streams;

/// <summary>
/// Per-channel flow-control window. Reservations are bounded by the channel's declared ceiling so a producer
/// cannot queue more in-flight bytes than the channel advertises. Instances are not thread-safe; the owning channel
/// serializes access.
/// <para>每通道流控窗口。预留受通道声明的上限约束，使生产者不能在途排队超过通道宣告的字节数。实例不保证线程安全，
/// 由所属通道串行访问。</para>
/// </summary>
/// <param name="ceilingBytes">Maximum in-flight bytes; must be positive.
/// <para>在途字节上限；必须为正数。</para></param>
internal sealed class DeviceChannelFlowWindow(int ceilingBytes)
{
    /// <summary>Gets the declared ceiling for in-flight bytes.
    /// <para>获取在途字节的声明上限。</para></summary>
    /// <value>A positive byte count supplied at construction.
    /// <para>构造时提供的正字节数。</para></value>
    public int CeilingBytes { get; } = ceilingBytes > 0
        ? ceilingBytes
        : throw new ArgumentOutOfRangeException(nameof(ceilingBytes));

    /// <summary>Gets the bytes currently reserved in the window.
    /// <para>获取当前窗口中已预留的字节数。</para></summary>
    /// <value>A value between zero and <see cref="CeilingBytes"/>.
    /// <para>介于零与 <see cref="CeilingBytes"/> 之间的值。</para></value>
    public int OutstandingBytes { get; private set; }

    /// <summary>Tries to reserve bytes within the window.
    /// <para>尝试在窗口内预留字节数。</para></summary>
    /// <param name="bytes">Bytes to reserve; must be non-negative.
    /// <para>要预留的字节数；必须非负。</para></param>
    /// <returns><see langword="true"/> when the reservation fits; <see langword="false"/> when it would exceed the ceiling.
    /// <para>预留未超限时为 <see langword="true"/>；会超过上限时为 <see langword="false"/>。</para></returns>
    public bool TryReserve(int bytes)
    {
        ArgumentOutOfRangeException.ThrowIfNegative(bytes);
        if (bytes > CeilingBytes - OutstandingBytes)
        {
            return false;
        }

        OutstandingBytes += bytes;
        return true;
    }

    /// <summary>Releases previously reserved bytes back to the window.
    /// <para>将先前预留的字节归还窗口。</para></summary>
    /// <param name="bytes">Bytes to release; must be non-negative.
    /// <para>要归还的字节数；必须非负。</para></param>
    /// <exception cref="ArgumentOutOfRangeException"><paramref name="bytes"/> exceeds
    /// <see cref="OutstandingBytes"/>. <para><paramref name="bytes"/> 超过 <see cref="OutstandingBytes"/>。</para></exception>
    public void Release(int bytes)
    {
        ArgumentOutOfRangeException.ThrowIfNegative(bytes);
        if (bytes > OutstandingBytes)
        {
            throw new ArgumentOutOfRangeException(nameof(bytes), "Cannot release more bytes than are outstanding.");
        }

        OutstandingBytes -= bytes;
    }

    /// <summary>Drains all outstanding reservations, for example when the channel faults.
    /// <para>清空所有未归还的预留，例如在通道故障时。</para></summary>
    public void Reset() => OutstandingBytes = 0;
}