namespace UotanStudio.Firmware.BlockImage.Gpt;

/// <summary>Provides safe EFI System Partition type operations. <para>提供安全的 EFI 系统分区类型操作。</para></summary>
public static class GptEspOperations
{
    /// <summary>Returns a partition copy with the standard EFI System Partition type. <para>返回将类型设置为标准 EFI 系统分区类型的分区副本。</para></summary>
    /// <param name="partition">The partition metadata. <para>分区元数据。</para></param>
    /// <returns>A partition with the EFI type and unchanged identity, range, attributes, and name. <para>类型为 EFI 且身份、范围、属性和名称不变的分区。</para></returns>
    public static GptPartition SetEfiSystemPartitionType(GptPartition partition)
    {
        ArgumentNullException.ThrowIfNull(partition);
        return partition with { TypeId = GptTypePresets.EfiSystemPartition };
    }

    /// <summary>Checks whether a partition has the standard EFI System Partition type. <para>检查分区是否具有标准 EFI 系统分区类型。</para></summary>
    public static bool IsEfiSystemPartition(GptPartition partition) => partition is not null && partition.TypeId == GptTypePresets.EfiSystemPartition;
}
