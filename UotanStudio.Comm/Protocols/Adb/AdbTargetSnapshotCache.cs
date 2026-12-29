using System.Collections.Concurrent;

namespace UotanStudio.Comm.Protocols.Adb;

internal static class AdbTargetSnapshotCache
{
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