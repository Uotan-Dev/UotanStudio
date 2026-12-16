namespace UotanStudio.FileSystem.Erofs.Planner;

/// <summary>
/// Flush handler a buffer head installs (<c>struct erofs_bhops</c>). The planner modules that own a head supply
/// their own handler; the two handlers below are the defaults a head falls back to while it has no
/// writer yet or must survive the current flush.
/// <para>缓冲头安装的刷出处理器（<c>struct erofs_bhops</c>）。拥有头的规划模块提供自己的处理器；
/// 下面两个处理器是默认值，供头在尚未有写入器或需要跨过一次刷出时使用。</para>
/// </summary>
internal abstract class ErofsBufferOps
{
    /// <summary>Handler that drops the head without writing anything
    /// (<c>erofs_drop_directly_bhops</c>). <para>不写任何数据直接丢弃该头的处理器
    /// （<c>erofs_drop_directly_bhops</c>）。</para></summary>
    internal static ErofsBufferOps DropDirectly { get; } = new ErofsDropDirectlyOps();

    /// <summary>Handler that keeps the head pending by failing with
    /// <see cref="ErofsPlannerStatus.DeviceBusy"/> (<c>erofs_skip_write_bhops</c>).
    /// <para>以 <see cref="ErofsPlannerStatus.DeviceBusy"/> 失败从而让头保持待定的处理器
    /// （<c>erofs_skip_write_bhops</c>）。</para></summary>
    internal static ErofsBufferOps SkipWrite { get; } = new ErofsSkipWriteOps();

    /// <summary>Flushes one head, mirroring the <c>flush</c> member of <c>struct erofs_bhops</c>.
    /// <para>刷出一个头，对应 <c>struct erofs_bhops</c> 的 <c>flush</c> 成员。</para></summary>
    /// <param name="head">Head to flush. <para>待刷出的头。</para></param>
    /// <param name="abort">Whether the flush is aborting the image, in which case pending heads are dropped
    /// instead of deferred. <para>本次刷出是否在放弃镜像；为真时待定头被丢弃而不是延后。</para></param>
    /// <returns><see cref="ErofsPlannerStatus.Success"/>, <see cref="ErofsPlannerStatus.DeviceBusy"/> to defer
    /// the head, or another negative status to fail the flush.
    /// <para><see cref="ErofsPlannerStatus.Success"/>；返回 <see cref="ErofsPlannerStatus.DeviceBusy"/> 表示延后该头；
    /// 其他负状态表示刷出失败。</para></returns>
    internal abstract int Flush(ErofsBufferHead head, bool abort);

    /// <summary>Unlinks a flushed head; the managed release of the head is leaving it to the collector.
    /// <para>把已刷出的头摘下；托管环境下由垃圾回收释放该头。</para></summary>
    /// <param name="head">Head whose content was written. <para>内容已写出的头。</para></param>
    internal static void GenericEnd(ErofsBufferHead head) => ErofsBufferList.Delete(head.Links);
}

/// <summary>Handler that drops a head without writing it (<c>erofs_bh_flush_drop_directly</c>).
/// <para>不写数据即丢弃头的处理器（<c>erofs_bh_flush_drop_directly</c>）。</para></summary>
internal sealed class ErofsDropDirectlyOps : ErofsBufferOps
{
    /// <inheritdoc/>
    internal override int Flush(ErofsBufferHead head, bool abort)
    {
        // The abort flag is ignored here: dropping is the same in both directions.
        // 此处忽略 abort 标志：无论是否放弃，丢弃动作相同。
        _ = abort;
        GenericEnd(head);
        return ErofsPlannerStatus.Success;
    }
}

/// <summary>Handler that always defers a head.
/// <para>总是延后某个头的处理器。</para></summary>
internal sealed class ErofsSkipWriteOps : ErofsBufferOps
{
    /// <inheritdoc/>
    internal override int Flush(ErofsBufferHead head, bool abort)
    {
        // The handler reports -EBUSY and touches neither argument; the flush path turns that into a deferral
        // unless it is aborting, in which case it swaps this handler for the drop handler first.
        // 本处理器返回 -EBUSY 且不触碰任何参数；刷出路径据此延后，除非正在放弃——此时会先把本处理器换成丢弃处理器。
        _ = head;
        _ = abort;
        return ErofsPlannerStatus.DeviceBusy;
    }
}