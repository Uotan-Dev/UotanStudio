namespace UotanStudio.FileSystem.Erofs.Models.Inodes;

internal sealed class ErofsChunkIdata
{
    internal ushort ChunkFormat { get; set; }

    internal ulong[]? ChunkIndex { get; set; }

    internal uint DeviceId { get; set; }
}