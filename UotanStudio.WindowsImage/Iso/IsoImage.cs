namespace UotanStudio.WindowsImage.Iso;

/// <summary>Describes the bounded optical-image access contract. <para>描述有界光盘映像访问契约。</para></summary>
public interface IIsoImage
{
    /// <summary>Gets the sector size. <para>获取扇区大小。</para></summary>
    int SectorSize { get; }

    /// <summary>Gets the primary volume descriptor identifier. <para>获取主卷描述符标识。</para></summary>
    string VolumeDescriptorId { get; }

    /// <summary>Reads a sector without changing the public cursor. <para>读取扇区且不改变公共游标。</para></summary>
    /// <param name="logicalBlock">The logical block number. <para>逻辑块编号。</para></param>
    /// <param name="destination">The destination buffer. <para>目标缓冲区。</para></param>
    /// <param name="cancellationToken">The cancellation token. <para>取消令牌。</para></param>
    ValueTask ReadBlockAsync(long logicalBlock, Memory<byte> destination, CancellationToken cancellationToken = default);
}
