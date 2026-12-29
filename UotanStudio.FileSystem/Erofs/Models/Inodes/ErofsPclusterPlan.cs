namespace UotanStudio.FileSystem.Erofs.Models.Inodes;

internal sealed class ErofsPclusterPlan
{
    internal long SourceOffset { get; set; }

    internal int SourceLength { get; set; }

    internal int CompressedLength { get; set; }

    internal uint BlockAddress { get; set; }

    internal bool Plain { get; set; }

    internal long StagedOffset { get; set; } = -1;

    internal bool Fragment { get; set; }

    internal int InterlacedOffset { get; set; }
}