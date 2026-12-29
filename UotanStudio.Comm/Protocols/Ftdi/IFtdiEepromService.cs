namespace UotanStudio.Comm.Protocols.Ftdi;

/// <summary>
/// Reads and writes the configuration area of attached FTDI chips. Every operation resolves an access
/// path first, so the same layout logic serves a chip still bound to FTDI's driver and one this
/// application took over with WinUSB.
/// <para>读写所接 FTDI 芯片的配置区。每个操作都先解析访问路径，因此同一套布局逻辑既能服务仍绑定 FTDI 驱动的
/// 芯片，也能服务被本应用 WinUSB 接管的芯片。</para>
/// </summary>
public interface IFtdiEepromService
{
    /// <summary>
    /// Whether any access path is available on this host. A caller that sees <see langword="false"/>
    /// must hide the configuration action instead of offering one that cannot run.
    /// <para>本机是否存在任何可用访问路径。看到 <see langword="false"/> 的调用方必须隐藏配置操作，而不是提供
    /// 一个无法运行的操作。</para>
    /// </summary>
    bool IsAvailable { get; }

    /// <summary>
    /// Enumerates the FTDI chips this host can reach, on either access path.
    /// <para>枚举本机可到达的 FTDI 芯片，覆盖两条访问路径。</para>
    /// </summary>
    /// <returns>The reachable chips; empty when none is attached. <para>可到达的芯片；未接入时为空。</para></returns>
    IReadOnlyList<FtdiDeviceDescriptor> Enumerate();

    /// <summary>
    /// Reads the configuration area of one chip. <para>读取一颗芯片的配置区。</para>
    /// </summary>
    /// <param name="device">The chip to read. <para>要读取的芯片。</para></param>
    /// <param name="cancellationToken">A cancellation token. <para>取消令牌。</para></param>
    /// <returns>The area, its decoded view and its checksum state. <para>区域、解码视图与校验状态。</para></returns>
    /// <exception cref="FtdiException">The chip cannot be opened or read. <para>芯片无法打开或读取。</para></exception>
    Task<FtdiEepromImage> ReadAsync(FtdiDeviceDescriptor device, CancellationToken cancellationToken = default);

    /// <summary>
    /// Writes one configuration area and reads it back to prove what landed. The erase is issued first,
    /// because a 93Cxx word write cannot clear bits left set by a previous value.
    /// <para>写入一个配置区并读回以证明落地内容。先发出擦除，因为 93Cxx 的按字写入无法清除旧值遗留的置位。</para>
    /// </summary>
    /// <param name="device">The chip to write. <para>要写入的芯片。</para></param>
    /// <param name="bytes">The complete area to write. <para>要写入的完整区域。</para></param>
    /// <param name="cancellationToken">A cancellation token. <para>取消令牌。</para></param>
    /// <returns>What the read-back found. <para>读回得到的结果。</para></returns>
    /// <exception cref="FtdiException">The chip cannot be opened or written. <para>芯片无法打开或写入。</para></exception>
    Task<FtdiEepromWriteResult> WriteAsync(FtdiDeviceDescriptor device, IReadOnlyList<byte> bytes,
        CancellationToken cancellationToken = default);

    /// <summary>
    /// Reads an area and returns the bytes a write of <paramref name="configuration"/> would produce,
    /// without touching the device. The window previews and saves with this so a draft never depends on
    /// a device round trip.
    /// <para>读取一个区域并返回写入 <paramref name="configuration"/> 会产生的字节，且不触碰设备。窗口用它在
    /// 预览与保存时生成内容，使草稿不依赖设备往返。</para>
    /// </summary>
    /// <param name="original">The area read earlier from the same chip. <para>早前从同一芯片读到的区域。</para></param>
    /// <param name="configuration">The field values to encode. <para>要编码的字段值。</para></param>
    /// <param name="info">The layout of the chip. <para>芯片布局。</para></param>
    /// <returns>The area bytes to write, already sealed with the checksum.
    /// <para>要写入的区域字节，已带校验和封存。</para></returns>
    /// <exception cref="FtdiException">The family does not support the requested FT1284 or DBUS7 option.
    /// <para>所选芯片系列不支持请求的 FT1284 模式或 DBUS7 挂起选项。</para></exception>
    byte[] BuildImage(IReadOnlyList<byte> original, FtdiEepromConfiguration configuration, FtdiChipInfo info);

    /// <summary>
    /// Writes bytes into the EEPROM user area and verifies them by read-back, leaving the configuration
    /// fields untouched. The implementation replaces the user segment in the already-read area, reseals
    /// the checksum and runs the same verified whole-area writer, so no vendor library is required.
    /// <para>把字节写入 EEPROM 用户区并经读回校验，保持配置字段不变。实现会在已读区域中替换用户段、重新封存
    /// 校验和，再走同一套带校验的整块写入器，因此无需厂商库。</para>
    /// </summary>
    /// <param name="device">The chip to write. <para>要写入的芯片。</para></param>
    /// <param name="image">The whole area as read from this chip. <para>早前从该芯片读到的整块区域。</para></param>
    /// <param name="userArea">The bytes to place in the user area. <para>要写入用户区的字节。</para></param>
    /// <param name="cancellationToken">A cancellation token. <para>取消令牌。</para></param>
    /// <returns>What the read-back found. <para>读回得到的结果。</para></returns>
    /// <exception cref="FtdiException">The chip has no user area, or the buffer has the wrong size.
    /// <para>芯片没有用户区，或缓冲区大小不符。</para></exception>
    Task<FtdiEepromWriteResult> WriteUserAreaAsync(FtdiDeviceDescriptor device, IReadOnlyList<byte> image,
        IReadOnlyList<byte> userArea, CancellationToken cancellationToken = default);
}