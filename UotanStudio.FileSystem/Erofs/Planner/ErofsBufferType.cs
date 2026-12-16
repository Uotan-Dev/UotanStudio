namespace UotanStudio.FileSystem.Erofs.Planner;

/// <summary>
/// Requested buffer kind, transcribed from the <c>DATA</c>/<c>META</c>/<c>INODE</c>/<c>DIRA</c>/<c>XATTR</c>/
/// <c>DEVT</c> constants of <c>lib/liberofs_cache.h</c>. A requested kind selects an alignment and collapses to
/// one of the two placement kinds (<see cref="Data"/> or <see cref="Meta"/>) that buffer blocks are bucketed by.
/// <para>请求的缓冲种类，取自 <c>lib/liberofs_cache.h</c> 的 <c>DATA</c>/<c>META</c>/<c>INODE</c>/<c>DIRA</c>/
/// <c>XATTR</c>/<c>DEVT</c> 常量。请求种类决定对齐，并归并到缓冲块分桶所用的两种放置种类之一
/// （<see cref="Data"/> 或 <see cref="Meta"/>）。</para>
/// </summary>
internal enum ErofsBufferType
{
    /// <summary>File data, aligned to a block and bucketed as data (<c>DATA</c>).
    /// <para>文件数据，按块对齐并按数据分桶（<c>DATA</c>）。</para></summary>
    Data = 0,

    /// <summary>Unspecified metadata, aligned to one byte and bucketed as metadata (<c>META</c>).
    /// <para>未细分的元数据，按单字节对齐并按元数据分桶（<c>META</c>）。</para></summary>
    Meta = 1,

    /// <summary>An inode record with its inline xattrs and extent, aligned to a 32-byte slot
    /// (<c>INODE</c>). <para>带内联 xattr 与 extent 的 inode 记录，按 32 字节槽对齐（<c>INODE</c>）。</para></summary>
    Inode = 2,

    /// <summary>Directory data, aligned to a block and bucketed as metadata (<c>DIRA</c>).
    /// <para>目录数据，按块对齐并按元数据分桶（<c>DIRA</c>）。</para></summary>
    Directory = 3,

    /// <summary>Shared xattr data, aligned to a 4-byte entry (<c>XATTR</c>).
    /// <para>共享 xattr 数据，按 4 字节条目对齐（<c>XATTR</c>）。</para></summary>
    Xattr = 4,

    /// <summary>Device table slot, aligned to a 128-byte slot (<c>DEVT</c>).
    /// <para>设备表槽，按 128 字节槽对齐（<c>DEVT</c>）。</para></summary>
    DeviceTable = 5,
}