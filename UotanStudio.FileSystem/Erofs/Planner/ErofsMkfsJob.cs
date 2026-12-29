namespace UotanStudio.FileSystem.Erofs.Planner;

internal sealed class ErofsMkfsJob
{
    internal required ErofsMkfsJobType Type { get; init; }

    internal ErofsInodeRecordState? Inode { get; init; }

    internal object? NondirectoryContext { get; init; }
}