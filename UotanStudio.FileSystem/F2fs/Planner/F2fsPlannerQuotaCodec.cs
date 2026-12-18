using System.Buffers.Binary;

namespace UotanStudio.FileSystem.F2fs.Planner;

/// <summary>
/// Builds the default two-block VFS v1 quota file for user, group and project quotas.
/// <para>构造用户、组与项目配额的默认两块 VFS v1 配额文件。</para>
/// </summary>
internal static class F2fsPlannerQuotaCodec
{
    /// <summary>
    /// Builds the 8192 bytes written as two blocks for one quota type, including the header, info block, tree bytes and the root quota block.
    /// <para>构造某一配额类型按两个块写出的 8192 字节，包括头部、信息块、树字节与 root 配额块。</para>
    /// </summary>
    /// <param name="layout">Resolved layout supplying root owner and lost+found presence. <para>提供属主与 lost+found 存在性的解析布局。</para></param>
    /// <param name="quotaType">0 user, 1 group, 2 project. <para>0 用户，1 组，2 项目。</para></param>
    /// <param name="rawId">Quota identifier written to <c>dqb_id</c>. <para>写入 <c>dqb_id</c> 的配额标识。</para></param>
    internal static byte[] BuildFile(F2fsPlannerLayout layout, int quotaType, uint rawId)
    {
        ArgumentNullException.ThrowIfNull(layout);
        if ((uint)quotaType >= F2fsPlannerConstants.MaxQuotas)
        {
            throw new ArgumentOutOfRangeException(nameof(quotaType));
        }

        var file = new byte[F2fsPlannerConstants.BlockSize * F2fsPlannerConstants.QuotaDataBlocks];
        BinaryPrimitives.WriteUInt32LittleEndian(file, F2fsPlannerConstants.QuotaMagics[quotaType]);
        BinaryPrimitives.WriteUInt32LittleEndian(file.AsSpan(4), 1);
        BinaryPrimitives.WriteUInt32LittleEndian(file.AsSpan(F2fsPlannerConstants.QuotaInfoOffset), F2fsPlannerConstants.QuotaGraceSeconds);
        BinaryPrimitives.WriteUInt32LittleEndian(file.AsSpan(F2fsPlannerConstants.QuotaInfoOffset + 4), F2fsPlannerConstants.QuotaGraceSeconds);
        BinaryPrimitives.WriteUInt32LittleEndian(file.AsSpan(F2fsPlannerConstants.QuotaInfoOffset + 8), 0);
        BinaryPrimitives.WriteUInt32LittleEndian(file.AsSpan(F2fsPlannerConstants.QuotaInfoOffset + 12), 6);
        BinaryPrimitives.WriteUInt32LittleEndian(file.AsSpan(F2fsPlannerConstants.QuotaInfoOffset + 16), 0);
        BinaryPrimitives.WriteUInt32LittleEndian(file.AsSpan(F2fsPlannerConstants.QuotaInfoOffset + 20), 5);
        file[1024] = 2;
        file[2048] = 3;
        file[3072] = 4;
        file[4096] = 5;
        file[5120 + 8] = 1;
        var inodeCount = 1UL;
        var blockCount = 1UL;
        if (layout.LpfIno != 0)
        {
            inodeCount++;
            blockCount++;
        }

        var offset = F2fsPlannerConstants.QuotaBlockOffset;
        BinaryPrimitives.WriteUInt32LittleEndian(file.AsSpan(offset), rawId);
        BinaryPrimitives.WriteUInt32LittleEndian(file.AsSpan(offset + 4), 0);
        BinaryPrimitives.WriteUInt64LittleEndian(file.AsSpan(offset + 8), 0);
        BinaryPrimitives.WriteUInt64LittleEndian(file.AsSpan(offset + 16), 0);
        BinaryPrimitives.WriteUInt64LittleEndian(file.AsSpan(offset + 24), inodeCount);
        BinaryPrimitives.WriteUInt64LittleEndian(file.AsSpan(offset + 32), 0);
        BinaryPrimitives.WriteUInt64LittleEndian(file.AsSpan(offset + 40), 0);
        BinaryPrimitives.WriteUInt64LittleEndian(file.AsSpan(offset + 48), F2fsPlannerConstants.BlockSize * blockCount);
        BinaryPrimitives.WriteUInt64LittleEndian(file.AsSpan(offset + 56), 0);
        BinaryPrimitives.WriteUInt64LittleEndian(file.AsSpan(offset + 64), 0);
        return file;
    }

    /// <summary>Returns the quota identifier stored in the quota inode for a type (<c>i_uid</c>, <c>i_gid</c> or <c>i_projid</c>). <para>返回某配额类型配额 inode 中存储的配额标识（<c>i_uid</c>、<c>i_gid</c> 或 <c>i_projid</c>）。</para></summary>
    internal static uint RawQuotaId(F2fsPlannerLayout layout, int quotaType) => quotaType switch
    {
        0 => layout.RootUid,
        1 => layout.RootGid,
        _ => 0,
    };
}