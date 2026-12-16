namespace UotanStudio.FileSystem.Erofs.Planner;

/// <summary>
/// One queued unit of the mkfs tree walk (<c>struct erofs_mkfs_jobitem</c>). The payload is either an inode or a
/// non-directory context; they are kept as two nullable fields, of which exactly one is used according to
/// <see cref="Type"/>.
/// <para>mkfs 目录树遍历中的一个待执行单元（<c>struct erofs_mkfs_jobitem</c>）。载荷要么是 inode，要么是
/// 非目录上下文；两者保留为可空字段，按 <see cref="Type"/> 只用其一。</para>
/// </summary>
internal sealed class ErofsMkfsJob
{
    /// <summary>Kind of work this job performs (<c>item-&gt;type</c>).
    /// <para>该作业执行的工作种类（<c>item-&gt;type</c>）。</para></summary>
    internal required ErofsMkfsJobType Type { get; init; }

    /// <summary>Inode the job operates on (<c>item-&gt;u.inode</c>), used by the directory kinds.
    /// <para>作业操作的 inode（<c>item-&gt;u.inode</c>），目录种类使用它。</para></summary>
    internal ErofsInodeRecordState? Inode { get; init; }

    /// <summary>Non-directory context (<c>item-&gt;u.ndir</c>), carrying the data source bound before the job was
    /// queued; the planner leaves its shape to the inode and compression modules.
    /// <para>非目录上下文（<c>item-&gt;u.ndir</c>），携带入队前绑定的数据源；其形状由 inode 与压缩模块决定。</para></summary>
    internal object? NondirectoryContext { get; init; }
}