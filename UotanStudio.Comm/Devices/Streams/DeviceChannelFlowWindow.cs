namespace UotanStudio.Comm.Devices.Streams;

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