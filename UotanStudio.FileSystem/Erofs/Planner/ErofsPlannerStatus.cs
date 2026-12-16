namespace UotanStudio.FileSystem.Erofs.Planner;

/// <summary>
/// Negative status codes the buffer manager returns, matching the negated Linux errno values the format and
/// the allocation paths use. The planner returns a status instead of throwing, because <c>-EBUSY</c>,
/// <c>-ENOSPC</c> and <c>-EINVAL</c> select ordinary control-flow branches in the allocation and flush paths;
/// only broken internal invariants throw.
/// <para>缓冲管理器返回的负状态码，与格式及分配路径使用的取负 Linux errno 值一致。在分配与刷出路径中，
/// <c>-EBUSY</c>、<c>-ENOSPC</c> 与 <c>-EINVAL</c> 只用于选择正常控制流分支，因此规划器返回状态而不是抛异常；
/// 只有被破坏的内部不变式才抛出异常。</para>
/// </summary>
internal static class ErofsPlannerStatus
{
    /// <summary>Operation completed. <para>操作已完成。</para></summary>
    internal const int Success = 0;

    /// <summary>The request cannot fit the current block (<c>-ENOSPC</c>); the caller tries another block.
    /// <para>请求放不进当前块（<c>-ENOSPC</c>），调用方应改用其他块。</para></summary>
    internal const int NoSpace = -28;

    /// <summary>The request violates the allocation contract (<c>-EINVAL</c>).
    /// <para>请求违反分配契约（<c>-EINVAL</c>）。</para></summary>
    internal const int InvalidArgument = -22;

    /// <summary>The buffer must stay pending (<c>-EBUSY</c>); the flush path defers it instead of failing.
    /// <para>缓冲必须保持待定（<c>-EBUSY</c>），刷出路径据此推迟而不是失败。</para></summary>
    internal const int DeviceBusy = -16;

    /// <summary>A host allocation failed (<c>-ENOMEM</c>); it is only produced at the contracts that model the
    /// condition, never from an actual allocation failure.
    /// <para>主机分配失败（<c>-ENOMEM</c>）；只在建模该情形的契约点产生该值，而不来自真实分配失败。</para></summary>
    internal const int OutOfMemory = -12;

    /// <summary>A value does not fit the on-disk field (<c>-EOVERFLOW</c>); the xattr path uses it when an
    /// inline body would overflow <c>i_xattr_icount</c>. <para>数值放不进盘上字段（<c>-EOVERFLOW</c>）；
    /// xattr 路径用它表示内联体会超出 <c>i_xattr_icount</c>。</para></summary>
    internal const int Overflow = -75;

    /// <summary>A memory copy touched an unmapped address (<c>-EFAULT</c>); the superblock path uses it
    /// when the reserved superblock did not end up in block 0. <para>内存复制触及不可映射地址（<c>-EFAULT</c>）；
    /// 超级块路径用它表示预留的超级块没有落在块 0。</para></summary>
    internal const int Fault = -14;

    /// <summary>A device write failed (<c>-EIO</c>). <para>设备写入失败（<c>-EIO</c>）。</para></summary>
    internal const int InputOutput = -5;

    /// <summary>The request is outside the format's support (<c>-EOPNOTSUPP</c>).
    /// <para>请求超出格式支持范围（<c>-EOPNOTSUPP</c>）。</para></summary>
    internal const int NotSupported = -95;

    /// <summary>The on-disk structure is inconsistent (<c>-EFSCORRUPTED</c>).
    /// <para>盘上结构不一致（<c>-EFSCORRUPTED</c>）。</para></summary>
    internal const int Corrupted = -117;

    /// <summary>Reports whether a returned status is a failure.
    /// <para>判断返回的状态是否为失败。</para></summary>
    /// <param name="status">Status returned by a planner operation. <para>规划操作返回的状态。</para></param>
    /// <returns><see langword="true"/> for a negative status. <para>状态为负时返回 <see langword="true"/>。</para></returns>
    internal static bool Failed(int status) => status < 0;

    /// <summary>Reports whether a returned status denotes success.
    /// <para>判断返回的状态是否表示成功。</para></summary>
    /// <param name="status">Status returned by a planner operation. <para>规划操作返回的状态。</para></param>
    /// <returns><see langword="true"/> for a non-negative status.
    /// <para>状态非负时返回 <see langword="true"/>。</para></returns>
    internal static bool Succeeded(int status) => status >= 0;
}