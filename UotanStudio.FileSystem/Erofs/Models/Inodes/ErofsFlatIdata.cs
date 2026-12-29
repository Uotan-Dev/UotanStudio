namespace UotanStudio.FileSystem.Erofs.Models.Inodes;

internal sealed class ErofsFlatIdata
{
    internal uint BlockAddress { get; set; }

    internal uint Blocks { get; set; }
}