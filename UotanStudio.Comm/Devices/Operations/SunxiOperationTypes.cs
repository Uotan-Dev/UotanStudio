using UotanStudio.Comm.Protocols.Sunxi;

namespace UotanStudio.Comm.Devices.Operations;

/// <summary>
/// One Allwinner endpoint as the identity handshake reported it, plus the service answers that are only available in
/// FES mode. <para>身份握手上报的一个全志端点，以及仅在 FES 模式下可得到的服务应答。</para>
/// </summary>
/// <param name="Identity">Identity the device reported during the handshake.
/// <para>设备在握手期间上报的身份信息。</para></param>
/// <param name="StorageType">Storage type word, or <see langword="null"/> in FEL mode.
/// <para>存储类型字；FEL 模式下为 <see langword="null"/>。</para></param>
/// <param name="FlashSectors">Flash capacity in 512-byte sectors, or <see langword="null"/> when the probe failed.
/// <para>闪存容量（512 字节扇区数）；探测失败时为 <see langword="null"/>。</para></param>
/// <param name="SecureWord">Secure-boot and boot-media mode word, or <see langword="null"/> in FEL mode.
/// <para>安全启动与启动介质模式字；FEL 模式下为 <see langword="null"/>。</para></param>
public sealed record SunxiServiceStatus(SunxiDeviceIdentity Identity, uint? StorageType, uint? FlashSectors,
    uint? SecureWord);

/// <summary>
/// One partition a FES read-back pulls: its name, first 512-byte sector, byte count (a sector multiple) and the
/// destination file the bytes land in. <para>FES 回读拉取的一个分区：名称、首个 512 字节扇区、字节数（扇区的倍数）
/// 与字节落盘的目标文件。</para>
/// </summary>
/// <param name="Name">Partition name the progress reports carry. <para>进度上报携带的分区名。</para></param>
/// <param name="FirstSector">First 512-byte sector of the range. <para>区间的首个 512 字节扇区。</para></param>
/// <param name="ByteCount">Byte count to read; a multiple of the sector size.
/// <para>要读取的字节数；为扇区大小的倍数。</para></param>
/// <param name="DestinationPath">File the read bytes are moved into. <para>读取字节最终移动到的文件。</para></param>
public sealed record SunxiPartitionReadRequest(string Name, uint FirstSector, long ByteCount,
    string DestinationPath);