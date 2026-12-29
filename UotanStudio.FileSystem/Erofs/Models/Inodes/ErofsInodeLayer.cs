namespace UotanStudio.FileSystem.Erofs.Models.Inodes;

internal enum ErofsInodeLayer
{
    /// <summary>Inode decoded from a source image and replayed by a preserved rebuild.
    /// <para>从源镜像解码、并由保留式重建重放的 inode。</para></summary>
    Source = 0,

    /// <summary>Inode the current build created because the source image had no matching entry.
    /// <para>源镜像没有对应条目时由本次构建创建的 inode。</para></summary>
    Added = 1,
}