namespace UotanStudio.FileSystem.Erofs.Models.Inodes;

internal sealed class ErofsCompressedIdata
{
    internal uint Blocks { get; set; }

    internal ErofsPclusterPlan[]? Pclusters { get; set; }

    internal uint ClusterCount { get; set; }

    internal int LogicalClusterSize { get; set; }

    internal bool CompactedIndexes { get; set; }

    internal bool Compiled2B { get; set; }

    internal bool BigPcluster { get; set; }

    internal bool InlineCompressedTail { get; set; }

    internal bool InterlacedPlainPclusters { get; set; }

    internal bool HasExtents { get; set; }

    internal int ExtentRecordSize { get; set; }

    internal int ExtentClusterSize { get; set; }

    internal ulong ExtentCount { get; set; }
}