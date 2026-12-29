using System.Buffers.Binary;

namespace UotanStudio.Comm.Protocols.Dfu;

/// <summary>
/// Builds the DfuSe special-command frames carried by <c>DFU_DNLOAD</c> with <c>wValue</c> zero.
/// <para>构建由 <c>DFU_DNLOAD</c> 携带、<c>wValue</c> 为零的 DfuSe 特殊命令帧。</para>
/// </summary>
/// <remarks>
/// The wire layout follows the ST AN3156 DFU
/// bootloader: <c>SET_ADDRESS</c> and <c>ERASE_PAGE</c> are five bytes (opcode then a little-endian 32-bit
/// address), while <c>MASS_ERASE</c> is the single byte 0x41 and <c>READ_UNPROTECT</c> is the single byte 0x92.
/// <para>线路布局遵循 ST AN3156 DFU 引导加载程序：
/// <c>SET_ADDRESS</c> 与 <c>ERASE_PAGE</c> 为五字节（操作码后跟小端 32 位地址），而 <c>MASS_ERASE</c> 是单字节
/// 0x41、<c>READ_UNPROTECT</c> 是单字节 0x92。</para>
/// </remarks>
public static class DfuSeCommandFrames
{
    /// <summary>Builds the five-byte <c>SET_ADDRESS</c> frame: 0x21 followed by the little-endian address.
    /// <para>构建五字节 <c>SET_ADDRESS</c> 帧：0x21 后跟小端地址。</para></summary>
    /// <param name="address">The target address. <para>目标地址。</para></param>
    /// <returns>A new five-byte frame. <para>新的五字节帧。</para></returns>
    public static byte[] SetAddress(uint address) => BuildAddressFrame(DfuConstants.DfuSeSetAddress, address);

    /// <summary>Builds the five-byte <c>ERASE_PAGE</c> frame: 0x41 followed by the little-endian page address.
    /// <para>构建五字节 <c>ERASE_PAGE</c> 帧：0x41 后跟小端页地址。</para></summary>
    /// <param name="address">The page address to erase. <para>要擦除的页地址。</para></param>
    /// <returns>A new five-byte frame. <para>新的五字节帧。</para></returns>
    public static byte[] ErasePage(uint address) => BuildAddressFrame(DfuConstants.DfuSeErase, address);

    /// <summary>Builds the one-byte <c>MASS_ERASE</c> frame: a single 0x41 byte.
    /// <para>构建单字节 <c>MASS_ERASE</c> 帧：单个 0x41 字节。</para></summary>
    /// <returns>A new one-byte frame. <para>新的一字节帧。</para></returns>
    public static byte[] MassErase() => [DfuConstants.DfuSeErase];

    /// <summary>Builds the one-byte <c>READ_UNPROTECT</c> frame: a single 0x92 byte.
    /// <para>构建单字节 <c>READ_UNPROTECT</c> 帧：单个 0x92 字节。</para></summary>
    /// <returns>A new one-byte frame. <para>新的一字节帧。</para></returns>
    public static byte[] ReadUnprotect() => [DfuConstants.DfuSeReadUnprotect];

    /// <summary>Builds the legacy five-byte mass-erase frame (0x41 plus 0xFFFFFFFF) kept only for compatibility with tools that send it.
    /// <para>构建旧式五字节整片擦除帧（0x41 加 0xFFFFFFFF），仅为兼容发送该帧的工具而保留。</para></summary>
    /// <returns>A new five-byte frame. <para>新的五字节帧。</para></returns>
    public static byte[] LegacyMassErase() => BuildAddressFrame(DfuConstants.DfuSeErase, uint.MaxValue);

    /// <summary>Builds the legacy five-byte read-unprotect frame (0x41 plus zero address) kept only for compatibility.
    /// <para>构建旧式五字节读保护解除帧（0x41 加零地址），仅为兼容而保留。</para></summary>
    /// <returns>A new five-byte frame. <para>新的五字节帧。</para></returns>
    public static byte[] LegacyReadUnprotect() => BuildAddressFrame(DfuConstants.DfuSeErase, 0);

    private static byte[] BuildAddressFrame(byte opcode, uint address)
    {
        var frame = new byte[DfuConstants.DfuSeAddressFrameLength];
        frame[0] = opcode;
        BinaryPrimitives.WriteUInt32LittleEndian(frame.AsSpan(1), address);
        return frame;
    }
}