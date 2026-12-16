namespace UotanStudio.FileSystem.Erofs.Planner;

/// <summary>
/// Ordered job kinds of the mkfs tree walk (<c>enum erofs_mkfs_jobtype</c>). The order of these values matters:
/// the walk enqueues a directory before its children and writes a directory's data and record only after its
/// subtree has been queued.
/// <para>mkfs 目录树遍历的有序作业种类（<c>enum erofs_mkfs_jobtype</c>）。取值顺序很重要：遍历先入队目录、
/// 再入队其子项，而目录的数据与记录只在其子树入队之后才写出。</para>
/// </summary>
internal enum ErofsMkfsJobType
{
    /// <summary>Write one non-directory: data blocks first, then its record
    /// (<c>EROFS_MKFS_JOB_NDIR</c>). <para>写出一个非目录：先数据块，后记录（<c>EROFS_MKFS_JOB_NDIR</c>）。</para></summary>
    Nondirectory = 0,

    /// <summary>Prepare one directory: import its entries, then reserve its record and inline tail
    /// (<c>EROFS_MKFS_JOB_DIR</c>). <para>准备一个目录：导入其表项，然后预留记录与内联尾部
    /// （<c>EROFS_MKFS_JOB_DIR</c>）。</para></summary>
    Directory = 1,

    /// <summary>Write one directory's data and record (<c>EROFS_MKFS_JOB_DIR_BH</c>).
    /// <para>写出一个目录的数据与记录（<c>EROFS_MKFS_JOB_DIR_BH</c>）。</para></summary>
    DirectoryData = 2,

    /// <summary>Sentinel past the last real kind (<c>EROFS_MKFS_JOB_MAX</c>); the worker stops on it.
    /// <para>最后一个真实种类之后的哨兵（<c>EROFS_MKFS_JOB_MAX</c>），工作者遇到它即停止。</para></summary>
    Invalid = 3,
}