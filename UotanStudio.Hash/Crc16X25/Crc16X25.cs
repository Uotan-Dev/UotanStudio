namespace UotanStudio.Hash.Crc16X25;

/// <summary>
/// Reflected CRC-16/X-25 (reflected polynomial <c>0x8408</c>, initial register <c>0xFFFF</c>, final XOR <c>0xFFFF</c>)
/// used by the HiSilicon USB Update frame protocol.
/// <para>反射式 CRC-16/X-25（反射多项式 <c>0x8408</c>，寄存器初值 <c>0xFFFF</c>，最终异或 <c>0xFFFF</c>），
/// 麒麟 USB Update 帧协议使用该算法。</para>
/// </summary>
/// <remarks>
/// The result is the 16-bit checksum value; a wire format that stores it little-endian writes the low byte first.
/// Empty input yields <c>0x0000</c> after the final XOR, and the ASCII bytes <c>123456789</c> yield <c>0x906E</c>.
/// <para>返回值是 16 位校验和数值；按小端存放的线路格式先写低字节。空输入经最终异或后得到 <c>0x0000</c>，
/// ASCII 字节 <c>123456789</c> 的校验值为 <c>0x906E</c>。</para>
/// </remarks>
public static class Crc16X25
{
    private const int TableEntries = 256;

    private static readonly ushort[] Table = BuildTable();

    /// <summary>
    /// Computes the CRC-16/X-25 checksum of <paramref name="data"/>.
    /// <para>计算 <paramref name="data"/> 的 CRC-16/X-25 校验和。</para>
    /// </summary>
    /// <param name="data">Bytes to fold into the checksum; an empty span returns <c>0x0000</c>.
    /// <para>参与校验的字节；空区间返回 <c>0x0000</c>。</para></param>
    /// <returns>The final 16-bit checksum after the register is complemented.
    /// <para>寄存器取反后的最终 16 位校验和。</para></returns>
    public static ushort Compute(ReadOnlySpan<byte> data)
    {
        var crc = (ushort)0xFFFF;
        var table = Table;
        foreach (var value in data)
        {
            crc = (ushort)((crc >> 8) ^ table[(byte)crc ^ value]);
        }

        return (ushort)~crc;
    }

    private static ushort[] BuildTable()
    {
        var table = new ushort[TableEntries];
        for (var value = 0; value < TableEntries; value++)
        {
            var entry = (ushort)value;
            for (var bit = 0; bit < 8; bit++)
            {
                entry = (entry & 0x0001) != 0 ? (ushort)((entry >> 1) ^ 0x8408) : (ushort)(entry >> 1);
            }

            table[value] = entry;
        }

        return table;
    }
}