namespace UotanStudio.FileSystem.Erofs.Planner;

internal static class ErofsPlannerStatus
{
    internal const int Success = 0;

    internal const int NoSpace = -28;

    internal const int InvalidArgument = -22;

    internal const int DeviceBusy = -16;

    internal const int OutOfMemory = -12;

    internal const int Overflow = -75;

    internal const int Fault = -14;

    internal const int InputOutput = -5;

    internal const int NotSupported = -95;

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