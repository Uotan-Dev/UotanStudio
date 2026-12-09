using System.Globalization;

namespace UotanStudio.Comm.Routing;

/// <summary>
/// Identifies one immutable debug-bridge route snapshot. Zero marks an endpoint that is not gated by a route
/// snapshot. A route epoch is never comparable with any other generation token.
/// <para>标识一份不可变的调试桥路由快照。零表示不受路由快照门控的端点。路由 epoch 绝不与任何其他代际记号互相比较。</para>
/// </summary>
/// <param name="Value">The monotonic snapshot counter; zero means unstamped.
/// <para>单调递增的快照计数；零表示未盖章。</para></param>
public readonly record struct RouteEpoch(long Value)
{
    /// <summary>The unstamped epoch used by endpoints that are not route-gated.
    /// <para>不受路由门控的端点所用的未盖章 epoch。</para></summary>
    public static RouteEpoch Zero => new(0);

    /// <summary>Reports whether this epoch is unstamped.
    /// <para>本报告是否为未盖章。</para></summary>
    public bool IsZero => Value == 0;

    /// <summary>Reports whether two stamped epochs identify the same route snapshot.
    /// <para>判断两个已盖章 epoch 是否标识同一份路由快照。</para></summary>
    /// <param name="other">The epoch to compare with. <para>待比较的 epoch。</para></param>
    /// <returns><see langword="true"/> when both counters match.
    /// <para>两个计数相同时为 <see langword="true"/>。</para></returns>
    public bool Matches(RouteEpoch other) => Value == other.Value;

    /// <summary>Formats the counter with the invariant culture.
    /// <para>用不依赖区域性的格式输出计数值。</para></summary>
    /// <returns>The decimal counter text. <para>十进制计数文本。</para></returns>
    public override string ToString() => Value.ToString(CultureInfo.InvariantCulture);
}