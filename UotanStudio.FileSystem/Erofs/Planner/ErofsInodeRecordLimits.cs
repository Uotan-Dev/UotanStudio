namespace UotanStudio.FileSystem.Erofs.Planner;

internal sealed class ErofsInodeRecordLimits
{
    internal ulong Size { get; init; }

    internal uint Uid { get; init; }

    internal uint Gid { get; init; }

    internal uint Nlink { get; init; }

    internal long Mtime { get; set; }
}