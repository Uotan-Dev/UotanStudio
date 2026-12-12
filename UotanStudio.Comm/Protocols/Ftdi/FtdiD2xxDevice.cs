namespace UotanStudio.Comm.Protocols.Ftdi;

/// <summary>
/// One entry of the D2XX device list: the stable identity the driver reports for an attached chip.
/// <para>D2XX 设备列表中的一项：驱动为所接芯片上报的稳定标识。</para>
/// </summary>
/// <param name="DeviceType">The FT_DEVICE code naming the chip generation. <para>标识芯片代次的 FT_DEVICE 代码。</para></param>
/// <param name="Id">The packed VID/PID (high word vendor, low word product). <para>打包的 VID/PID（高字为厂商，低字为产品）。</para></param>
/// <param name="SerialNumber">The serial number string. <para>序列号字符串。</para></param>
/// <param name="Description">The product description string. <para>产品描述字符串。</para></param>
/// <param name="LocationId">The driver-assigned location id. <para>驱动分配的定位 ID。</para></param>
/// <param name="Index">The enumeration index accepted by <c>FT_Open</c>. <para><c>FT_Open</c> 接受的枚举索引。</para></param>
public sealed record FtdiD2xxDevice(uint DeviceType, uint Id, string SerialNumber, string Description,
    uint LocationId, int Index)
{
    /// <summary>The USB vendor id packed into <see cref="Id"/>. <para><see cref="Id"/> 中打包的 USB 厂商 ID。</para></summary>
    public ushort VendorId => (ushort)(Id >> 16);

    /// <summary>The USB product id packed into <see cref="Id"/>. <para><see cref="Id"/> 中打包的 USB 产品 ID。</para></summary>
    public ushort ProductId => (ushort)(Id & 0xFFFF);

    /// <summary>The chip family this device type names. <para>该设备类型对应的芯片系列。</para></summary>
    public FtdiChipFamily Family => FtdiChipInfo.FamilyFromDeviceType(DeviceType);
}