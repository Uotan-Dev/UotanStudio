using System.Buffers.Binary;
using UotanStudio.Hash.Crc32Register;

namespace UotanStudio.FileSystem.F2fs.Planner;

/// <summary>
/// F2FS checksum helpers: the reflected CRC-32 register without final inversion, checkpoint checksums, checkpoint CRC values and inode checksums.
/// <para>F2FS 校验和辅助：无最终取反的反射 CRC-32 寄存器、checkpoint 校验和、checkpoint CRC 值与 inode 校验和。</para>
/// </summary>
internal static class F2fsPlannerChecksum
{
    internal static uint Crc32(uint seed, ReadOnlySpan<byte> data) => Crc32Register.Compute(data, seed);

    /// <summary>
    /// Computes the checkpoint checksum: CRC over the checkpoint up to its checksum offset, continuing after the four-byte checksum word when the offset is not the last word.
    /// <para>计算 checkpoint 校验和：从 checkpoint 起始到校验和偏移处，并在偏移不在末字时跳过 4 字节校验和字继续计算。</para>
    /// </summary>
    /// <param name="checkpointBlock">Full 4096-byte checkpoint page. <para>完整的 4096 字节 checkpoint 页。</para></param>
    /// <returns>The CRC-32 register value. <para>CRC-32 寄存器值。</para></returns>
    internal static uint CheckpointChecksum(ReadOnlySpan<byte> checkpointBlock)
    {
        var checksumOffset = (int)BinaryPrimitives.ReadUInt32LittleEndian(checkpointBlock[164..]);
        var crc = Crc32(F2fsPlannerConstants.SuperblockMagic, checkpointBlock[..checksumOffset]);
        if (checksumOffset < F2fsPlannerConstants.CheckpointChecksumOffset)
        {
            crc = Crc32(crc, checkpointBlock[(checksumOffset + 4)..]);
        }

        return crc;
    }

    /// <summary>
    /// Computes the checkpoint checksum and stores it at the checkpoint's <c>checksum_offset</c>.
    /// <para>计算 checkpoint 校验和并写入 checkpoint 的 <c>checksum_offset</c>。</para>
    /// </summary>
    /// <param name="checkpointBlock">Mutable 4096-byte checkpoint page whose checksum offset field is already set. <para>校验和偏移字段已设置的可变 4096 字节 checkpoint 页。</para></param>
    /// <returns>The stored checksum. <para>已存入的校验和。</para></returns>
    internal static uint WriteCheckpointChecksum(Span<byte> checkpointBlock)
    {
        var checksumOffset = checked((int)BinaryPrimitives.ReadUInt32LittleEndian(checkpointBlock[164..]));
        var crc = CheckpointChecksum(checkpointBlock);
        BinaryPrimitives.WriteUInt32LittleEndian(checkpointBlock[checksumOffset..], crc);
        return crc;
    }

    /// <summary>
    /// Builds <c>get_cp_crc(cp)</c>: the checkpoint version in the low 32 bits and the stored checksum word in the high 32 bits.
    /// <para>构造 <c>get_cp_crc(cp)</c>：低 32 位为 checkpoint 版本，高 32 位为已写入的校验和字。</para>
    /// </summary>
    /// <param name="checkpointBlock">Checkpoint page whose checksum word is already written. <para>已写入校验和字的 checkpoint 页。</para></param>
    /// <returns>The little-endian value stored at the start of the NAT bits pages. <para>写入 NAT 位图页起始处的小端值。</para></returns>
    internal static ulong GetCheckpointCrcValue(ReadOnlySpan<byte> checkpointBlock)
    {
        var version = BinaryPrimitives.ReadUInt64LittleEndian(checkpointBlock);
        var offset = (int)BinaryPrimitives.ReadUInt32LittleEndian(checkpointBlock[164..]);
        var crc = BinaryPrimitives.ReadUInt32LittleEndian(checkpointBlock[offset..]);
        return version | ((ulong)crc << 32);
    }

    /// <summary>
    /// Computes the inode checksum over a 4096-byte node page using the UUID-derived seed.
    /// <para>使用 UUID 派生的种子在 4096 字节节点页上计算 inode 校验和。</para>
    /// </summary>
    /// <param name="checksumSeed">Seed computed from the superblock UUID. <para>由超级块 UUID 计算的种子。</para></param>
    /// <param name="node">Full node page with the checksum word at offset 368 treated as zero. <para>完整节点页，偏移 368 的校验和字按零处理。</para></param>
    /// <returns>The inode checksum. <para>inode 校验和。</para></returns>
    internal static uint InodeChecksum(uint checksumSeed, ReadOnlySpan<byte> node)
    {
        var crc = Crc32(checksumSeed, node.Slice(F2fsPlannerConstants.FooterInoOffset, 4));
        crc = Crc32(crc, node.Slice(F2fsPlannerConstants.InodeGenerationOffset, 4));
        crc = Crc32(crc, node[..F2fsPlannerConstants.InodeChecksumOffset]);
        Span<byte> dummy = stackalloc byte[4];
        crc = Crc32(crc, dummy);
        return Crc32(crc, node[(F2fsPlannerConstants.InodeChecksumOffset + 4)..]);
    }
}