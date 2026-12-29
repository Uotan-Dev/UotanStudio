namespace UotanStudio.Hash.Sums;

/// <summary>
/// Ones-complement checksum of the UNISOC FDL link. Words are little-endian, with an odd tail added as a byte.
/// <para>紫光展锐 FDL 链路的一补数校验和。按小端字累加，奇数尾字节按单字节累加。</para>
/// </summary>
/// <remarks>
/// Replies use CHK_ORIG; commands use CHK_FIXZERO, which omits the final swap for odd lengths.
/// <para>应答使用 CHK_ORIG，命令使用 CHK_FIXZERO，后者在奇数长度时省略最终字节交换。</para>
/// </remarks>
public static class SprdChecksum16
{
    /// <summary>
    /// Computes the folded, complemented and byte-swapped word sum of <paramref name="data"/>.
    /// <para>计算 <paramref name="data"/> 的折叠、取反并交换字节后的字和。</para>
    /// </summary>
    /// <param name="data">
    /// The checksummed region (command, length and payload bytes, excluding the checksum field itself); an empty
    /// span yields <c>0xFFFF</c>.
    /// <para>参与校验的区间（命令、长度与负载字节，不含校验字段自身）；空区间返回 <c>0xFFFF</c>。</para>
    /// </param>
    /// <returns>
    /// The value of the big-endian reply checksum field.
    /// <para>应答的大端校验字段值。</para>
    /// </returns>
    public static ushort Compute(ReadOnlySpan<byte> data) => ComputeCore(data, swap: true);

    /// <summary>Computes the FDL command checksum. <para>计算 FDL 命令校验和。</para></summary>
    /// <param name="data">Command, length and payload bytes. <para>命令、长度及负载字节。</para></param>
    /// <returns>The big-endian command checksum field value. <para>命令的大端校验字段值。</para></returns>
    public static ushort ComputeCommand(ReadOnlySpan<byte> data) => ComputeCore(data, swap: (data.Length & 1) == 0);

    private static ushort ComputeCore(ReadOnlySpan<byte> data, bool swap)
    {
        uint sum = 0;
        var offset = 0;
        for (; offset + 2 <= data.Length; offset += 2)
        {
            sum += (uint)((data[offset + 1] << 8) | data[offset]);
        }

        if (offset < data.Length)
        {
            sum += data[offset];
        }

        sum = (sum >> 16) + (sum & 0xFFFF);
        sum += sum >> 16;
        var complemented = (ushort)~sum;
        return swap ? (ushort)((complemented >> 8) | (complemented << 8)) : complemented;
    }
}