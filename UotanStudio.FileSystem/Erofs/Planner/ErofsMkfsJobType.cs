namespace UotanStudio.FileSystem.Erofs.Planner;

internal enum ErofsMkfsJobType
{
    /// <summary>Write one non-directory: data blocks first, then its record.
    /// <para>写出一个非目录：先数据块，后记录。</para></summary>
    Nondirectory = 0,

    /// <summary>Prepare one directory: import its entries, then reserve its record and inline tail.
    /// <para>准备一个目录：导入其表项，然后预留记录与内联尾部。</para></summary>
    Directory = 1,

    /// <summary>Write one directory's data and record.
    /// <para>写出一个目录的数据与记录。</para></summary>
    DirectoryData = 2,

    /// <summary>Sentinel past the last real kind; the worker stops on it.
    /// <para>最后一个真实种类之后的哨兵，工作者遇到它即停止。</para></summary>
    Invalid = 3,
}