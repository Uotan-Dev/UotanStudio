namespace UotanStudio.FileSystem.Erofs.Planner;

internal static class ErofsBufferAlignment
{
    internal const int PlacementKindCount = 2;

    /// <summary>Resolves the alignment and placement kind of a requested buffer kind.
    /// <para>解析请求缓冲种类的对齐与放置种类。</para></summary>
    /// <param name="requested">Kind the caller asks for. <para>调用方请求的种类。</para></param>
    /// <param name="blockSize">Filesystem block size in bytes. <para>文件系统块大小（字节）。</para></param>
    /// <param name="resolved">Placement kind the buffer is bucketed by, either <see cref="ErofsBufferType.Data"/>
    /// or <see cref="ErofsBufferType.Meta"/>. <para>该缓冲分桶所用的放置种类，为
    /// <see cref="ErofsBufferType.Data"/> 或 <see cref="ErofsBufferType.Meta"/>。</para></param>
    /// <returns>The alignment in bytes, or <see cref="ErofsPlannerStatus.InvalidArgument"/> when the kind is
    /// not supported. <para>以字节计的对齐；种类不受支持时为 <see cref="ErofsPlannerStatus.InvalidArgument"/>。</para></returns>
    internal static int GetAlignSize(ErofsBufferType requested, int blockSize, out ErofsBufferType resolved)
    {
        switch (requested)
        {
            case ErofsBufferType.Data:
                resolved = ErofsBufferType.Data;
                return blockSize;
            case ErofsBufferType.Inode:
                resolved = ErofsBufferType.Meta;
                return ErofsLayoutConstants.CompactInodeSize;
            case ErofsBufferType.Directory:
                resolved = ErofsBufferType.Meta;
                return blockSize;
            case ErofsBufferType.Xattr:
                resolved = ErofsBufferType.Meta;
                return ErofsLayoutConstants.XattrEntrySize;
            case ErofsBufferType.DeviceTable:
                resolved = ErofsBufferType.Meta;
                return ErofsLayoutConstants.DeviceSlotSize;
            case ErofsBufferType.Meta:
                resolved = ErofsBufferType.Meta;
                return 1;
            default:
                resolved = ErofsBufferType.Meta;
                return ErofsPlannerStatus.InvalidArgument;
        }
    }
}