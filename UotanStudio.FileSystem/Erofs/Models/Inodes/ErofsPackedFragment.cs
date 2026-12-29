namespace UotanStudio.FileSystem.Erofs.Models.Inodes;

internal sealed class ErofsPackedFragment
{
    internal required ErofsInode Owner { get; init; }

    internal long Offset { get; set; }

    internal long SourceOffset { get; set; }

    internal long Length { get; set; }
}