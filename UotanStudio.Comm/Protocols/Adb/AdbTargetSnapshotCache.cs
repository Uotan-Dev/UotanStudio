using System.Collections.Concurrent;

namespace UotanStudio.Comm.Protocols.Adb;

/// <summary>
/// Shares one <c>host:devices-l</c> listing across the ownership decisions of a short window, so a command path
/// does not pay a fresh control-socket exchange every time it asks whether the server owns a serial. A caller that
/// just paid for a listing (a discovery pass) publishes it instead of letting the next decision repeat the exchange.
/// <para>在短窗口内把一次 <c>host:devices-l</c> 列表共享给多条归属判定，使命令路径不必每次询问 server 是否拥有
/// 某序列号都重付一次控制套接字往返。刚刚付过代价取得列表的调用方（一次发现遍历）改为发布该列表，使下一次判定
/// 不必重复这次往返。</para>
/// </summary>
/// <remarks>
/// The holding is process-global because the route snapshot and the adb server it describes are both process-global.
/// A holding expires after <see cref="TtlMilliseconds"/>, so a hotplug is observed by the next command at the latest
/// one window later. A listing that failed is never recorded and drops the previous holding: a caller whose listing
/// failed must report that failure instead of answering from an older list.
/// <para>条目是进程级的，因为它所描述的路由快照与 adb server 都是进程级的。条目在 <see cref="TtlMilliseconds"/>
/// 后过期，因此热插拔最迟在一个窗口之后的下一条命令被观察到。失败的列表绝不登记，并丢弃上一条条目：列出目标失败的
/// 调用方必须如实报告该失败，而不是用更旧的列表作答。</para>
/// </remarks>
internal static class AdbTargetSnapshotCache
{
    /// <summary>
    /// How long a listing stays authoritative for ownership decisions. A command batch finishes well inside this
    /// window, and one window is short enough that a device that just appeared is owned by the next command.
    /// <para>一份列表在归属判定中保持权威的时长。一批命令远在这个窗口之内完成，而一个窗口足够短，
    /// 使刚出现的设备在下一条命令就被认领。</para>
    /// </summary>
    internal const int TtlMilliseconds = 1000;

    private static readonly ConcurrentDictionary<(string Host, int Port), Holding> Holdings = [];

    private sealed record Holding(IReadOnlyList<AdbTargetInfo> Targets, long Ticks);

    /// <summary>
    /// Reads the unexpired listing for an endpoint; a miss reports <see langword="false"/> and leaves the caller to
    /// probe the server itself.
    /// <para>读取某端点未过期的列表；未命中返回 <see langword="false"/>，由调用方自行探测 server。</para>
    /// </summary>
    /// <param name="host">adb server host.<para>adb server 主机。</para></param>
    /// <param name="port">adb server TCP port.<para>adb server 的 TCP 端口。</para></param>
    /// <param name="targets">The shared listing when this method returned <see langword="true"/>.
    /// <para>本方法返回 <see langword="true"/> 时的共享列表。</para></param>
    /// <returns><see langword="true"/> when an unexpired holding answered the request.
    /// <para>由未过期的条目作答时为 <see langword="true"/>。</para></returns>
    internal static bool TryGet(string host, int port, out IReadOnlyList<AdbTargetInfo> targets)
    {
        if (Holdings.TryGetValue((host, port), out var holding) &&
            Environment.TickCount64 - holding.Ticks < TtlMilliseconds)
        {
            targets = holding.Targets;
            return true;
        }

        targets = [];
        return false;
    }

    /// <summary>Answers whether a listing owns the serial, applying the rule the live decision uses.
    /// <para>依据列表判定其是否拥有该序列号，沿用实时判定所使用的规则。</para>
    /// </summary>
    /// <param name="targets">The listing to search.<para>要搜索的列表。</para></param>
    /// <param name="serial">Exact serial to look for; blank asks for "any target".
    /// <para>要查找的精确序列号；空白表示“任意目标”。</para></param>
    /// <returns><see langword="true"/> when the serial is listed, or the list is nonempty for a blank serial.
    /// <para>序列号在列表中，或在序列号为空时列表非空，返回 <see langword="true"/>。</para></returns>
    internal static bool Owns(IReadOnlyList<AdbTargetInfo> targets, string? serial)
        => string.IsNullOrWhiteSpace(serial)
            ? targets.Count != 0
            : targets.Any(target => string.Equals(target.Serial, serial, StringComparison.Ordinal));

    /// <summary>Records a listing the caller already paid for, so the next decisions of the window reuse it.
    /// <para>登记调用方已经付过代价取得的列表，使该窗口之后的判定复用它。</para>
    /// </summary>
    /// <param name="host">adb server host.<para>adb server 主机。</para></param>
    /// <param name="port">adb server TCP port.<para>adb server 的 TCP 端口。</para></param>
    /// <param name="targets">The authoritative listing to share.<para>要共享的权威列表。</para></param>
    internal static void Publish(string host, int port, IReadOnlyList<AdbTargetInfo> targets)
        => Holdings[(host, port)] = new Holding(targets, Environment.TickCount64);

    /// <summary>Drops the holding for one endpoint, after an explicit server lifecycle change or a failed listing.
    /// <para>丢弃某端点的条目；在显式 server 生命周期变化或列表读取失败之后调用。</para>
    /// </summary>
    /// <param name="host">adb server host.<para>adb server 主机。</para></param>
    /// <param name="port">adb server TCP port.<para>adb server 的 TCP 端口。</para></param>
    internal static void Invalidate(string host, int port) => Holdings.TryRemove((host, port), out _);

    /// <summary>Drops every holding so an isolated test observes no residue from another case.
    /// <para>丢弃全部条目，使隔离测试观察不到其它用例的残留。</para>
    /// </summary>
    internal static void Clear() => Holdings.Clear();

    /// <summary>How many endpoints currently hold a listing, for diagnostics and tests.
    /// <para>当前持有列表的端点数，供诊断与测试使用。</para>
    /// </summary>
    internal static int Count => Holdings.Count;

    /// <summary>
    /// Reads a listing from the server and records it; a failed read drops the previous holding and rethrows, so the
    /// caller reports the failure instead of receiving an older list.
    /// <para>从 server 读取一份列表并登记；读取失败会丢弃上一条条目并重新抛出，使调用方报告失败而不是拿到更旧的列表。</para>
    /// </summary>
    /// <param name="host">adb server host.<para>adb server 主机。</para></param>
    /// <param name="port">adb server TCP port.<para>adb server 的 TCP 端口。</para></param>
    /// <returns>The listing reported by <c>host:devices-l</c>.<para><c>host:devices-l</c> 报告的列表。</para></returns>
    /// <exception cref="IOException">The server could not be reached or answered with an invalid list.
    /// <para>无法连接 server，或其应答的列表非法。</para></exception>
    internal static IReadOnlyList<AdbTargetInfo> Load(string host, int port)
    {
        try
        {
            var targets = new AdbServerServices(string.Empty, host, port).ListTargets();
            Publish(host, port, targets);
            return targets;
        }
        catch
        {
            Invalidate(host, port);
            throw;
        }
    }
}