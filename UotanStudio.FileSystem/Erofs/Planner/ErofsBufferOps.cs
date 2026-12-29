namespace UotanStudio.FileSystem.Erofs.Planner;

internal abstract class ErofsBufferOps
{
    internal static ErofsBufferOps DropDirectly { get; } = new ErofsDropDirectlyOps();

    internal static ErofsBufferOps SkipWrite { get; } = new ErofsSkipWriteOps();

    /// <summary>Flushes one head through the installed flush handler.
    /// <para>刷出一个头，执行已安装的刷出处理器。</para></summary>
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

internal sealed class ErofsDropDirectlyOps : ErofsBufferOps
{
    /// <inheritdoc/>
    internal override int Flush(ErofsBufferHead head, bool abort)
    {
        _ = abort;
        GenericEnd(head);
        return ErofsPlannerStatus.Success;
    }
}

internal sealed class ErofsSkipWriteOps : ErofsBufferOps
{
    /// <inheritdoc/>
    internal override int Flush(ErofsBufferHead head, bool abort)
    {
        _ = head;
        _ = abort;
        return ErofsPlannerStatus.DeviceBusy;
    }
}