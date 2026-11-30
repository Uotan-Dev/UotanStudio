using System.Globalization;

namespace UotanStudio.Comm.Devices.Services;

/// <summary>
/// Factories for the distinct generation tokens used by the device service. Each token is a separate
/// value type with no implicit conversion to a number or to another token, so a snapshot commit, a
/// route snapshot, a transport instantiation, an endpoint release and the controller lifecycle can
/// never be compared with one another by accident.
/// <para>设备服务所用各类代际记号的工厂。每种记号都是独立值类型，不能隐式转换为数字或其他记号，
/// 因此清单提交、路由快照、传输实例化、端点释放与控制器生命周期绝不会被意外互相比较。</para>
/// </summary>
public static class DeviceGenerations
{
    /// <summary>Wraps a committed snapshot counter as a snapshot generation.</summary>
    /// <para>把已提交的清单计数值包装为清单代际。</para>
    /// <param name="value">The raw counter value.<para>原始计数值。</para></param>
    /// <returns>The strongly typed generation.<para>强类型代际。</para></returns>
    public static SnapshotGeneration Snapshot(long value) => new(value);

    /// <summary>Wraps a debug-bridge route snapshot counter as a route epoch.</summary>
    /// <para>把调试桥路由快照计数值包装为路由 epoch。</para>
    /// <param name="value">The raw epoch value.<para>原始 epoch 值。</para></param>
    /// <returns>The strongly typed epoch.<para>强类型 epoch。</para></returns>
    public static RouteEpoch Route(long value) => new(value);

    /// <summary>Wraps an endpoint release counter as a release generation.</summary>
    /// <para>把端点释放计数值包装为释放代际。</para>
    /// <param name="value">The raw counter value.<para>原始计数值。</para></param>
    /// <returns>The strongly typed generation.<para>强类型代际。</para></returns>
    public static ReleaseGeneration Release(long value) => new(value);

    /// <summary>Wraps the controller lifecycle state as a lifecycle token.</summary>
    /// <para>把控制器生命周期状态包装为生命周期记号。</para>
    /// <param name="value">The raw atomic state.<para>原始原子状态值。</para></param>
    /// <returns>The strongly typed lifecycle token.<para>强类型生命周期记号。</para></returns>
    public static ControllerLifecycle Lifecycle(int value) => new(value);
}

/// <summary>
/// Identifies one committed device snapshot. Zero is the pre-refresh empty snapshot. This type is
/// deliberately not comparable with <see cref="RouteEpoch"/>, <see cref="ReleaseGeneration"/> or
/// <see cref="TransportGeneration"/> even though all of them are counters.
/// <para>标识一次已提交的设备清单。零表示刷新前的空清单。本类型刻意不与
/// <see cref="RouteEpoch"/>、<see cref="ReleaseGeneration"/> 或 <see cref="TransportGeneration"/>
/// 互相比较，即使它们都是计数器。</para>
/// </summary>
/// <param name="Value">The 1-based commit counter; zero marks the empty snapshot.
/// <para>从 1 开始的提交计数；零表示空清单。</para></param>
public readonly record struct SnapshotGeneration(long Value)
{
    /// <summary>The pre-refresh empty snapshot generation.</summary>
    /// <para>刷新前空清单的代际。</para>
    public static SnapshotGeneration Empty => new(0);

    /// <summary>Reports whether this is the pre-refresh empty generation.</summary>
    /// <para>本报告是否为刷新前的空代际。</para>
    public bool IsEmpty => Value == 0;

    /// <summary>Reports whether this generation was committed after another one.</summary>
    /// <para>本报告是否晚于另一代际提交。</para>
    /// <param name="other">The earlier generation to compare with.<para>待比较的较早代际。</para></param>
    /// <returns><see langword="true"/> when this counter is greater.<para>本计数更大时为 <see langword="true"/>。</para></returns>
    public bool IsAfter(SnapshotGeneration other) => Value > other.Value;

    /// <summary>Formats the counter with the invariant culture.</summary>
    /// <para>用不依赖区域性的格式输出计数值。</para>
    /// <returns>The decimal counter text.<para>十进制计数文本。</para></returns>
    public override string ToString() => Value.ToString(CultureInfo.InvariantCulture);
}

/// <summary>
/// Identifies one immutable debug-bridge route snapshot. Zero marks an endpoint that is not gated by
/// a route snapshot. A route epoch is never comparable with any other generation token.
/// <para>标识一份不可变的调试桥路由快照。零表示不受路由快照门控的端点。路由 epoch 绝不与任何其他
/// 代际记号互相比较。</para>
/// </summary>
/// <param name="Value">The monotonic snapshot counter; zero means unstamped.
/// <para>单调递增的快照计数；零表示未盖章。</para></param>
public readonly record struct RouteEpoch(long Value)
{
    /// <summary>The unstamped epoch used by endpoints that are not route-gated.</summary>
    /// <para>不受路由门控的端点所用的未盖章 epoch。</para>
    public static RouteEpoch Zero => new(0);

    /// <summary>Reports whether this epoch is unstamped.</summary>
    /// <para>本报告是否为未盖章。</para>
    public bool IsZero => Value == 0;

    /// <summary>Reports whether two stamped epochs identify the same route snapshot.</summary>
    /// <para>判断两个已盖章 epoch 是否标识同一份路由快照。</para>
    /// <param name="other">The epoch to compare with.<para>待比较的 epoch。</para></param>
    /// <returns><see langword="true"/> when both counters match.<para>两个计数相同时为 <see langword="true"/>。</para></returns>
    public bool Matches(RouteEpoch other) => Value == other.Value;

    /// <summary>Formats the counter with the invariant culture.</summary>
    /// <para>用不依赖区域性的格式输出计数值。</para>
    /// <returns>The decimal counter text.<para>十进制计数文本。</para></returns>
    public override string ToString() => Value.ToString(CultureInfo.InvariantCulture);
}

/// <summary>
/// Identifies one observed return of an endpoint reservation. A waiter captures it at rejection and
/// compares it only with another release generation; it is never comparable with snapshot, route or
/// transport generations.
/// <para>标识一次端点占用的归还观测。等待方在拒绝时捕获它，且只与另一个释放代际比较；
/// 绝不与清单、路由或传输代际互相比较。</para>
/// </summary>
/// <param name="Value">The monotonic release counter; zero means none observed.
/// <para>单调递增的释放计数；零表示尚未观测。</para></param>
public readonly record struct ReleaseGeneration(long Value)
{
    /// <summary>The generation used when no release has been observed.</summary>
    /// <para>尚未观测到释放时使用的代际。</para>
    public static ReleaseGeneration Zero => new(0);

    /// <summary>Reports whether this generation is the initial one.</summary>
    /// <para>本报告是否为初始代际。</para>
    public bool IsZero => Value == 0;

    /// <summary>Formats the counter with the invariant culture.</summary>
    /// <para>用不依赖区域性的格式输出计数值。</para>
    /// <returns>The decimal counter text.<para>十进制计数文本。</para></returns>
    public override string ToString() => Value.ToString(CultureInfo.InvariantCulture);
}

/// <summary>
/// Identifies the atomic lifecycle state of a <see cref="DeviceController"/>. It is kept separate
/// from every generation counter so a lifecycle transition can never be mistaken for a release or
/// snapshot change.
/// <para>标识 <see cref="DeviceController"/> 的原子生命周期状态。它与所有代际计数分离，
/// 因此生命周期转换绝不会被误认成释放或清单变化。</para>
/// </summary>
/// <param name="Value">The raw atomic state; zero is active, nonzero is disposed.
/// <para>原始原子状态；零为活动，非零为已释放。</para></param>
public readonly record struct ControllerLifecycle(int Value)
{
    /// <summary>The active, not-yet-disposed state.</summary>
    /// <para>活动、尚未释放的状态。</para>
    public static ControllerLifecycle Active => new(0);

    /// <summary>The disposed state exchanged into the controller on teardown.</summary>
    /// <para>清理时写入控制器的已释放状态。</para>
    public static ControllerLifecycle Disposed => new(1);

    /// <summary>Reports whether the controller has been disposed.</summary>
    /// <para>报告控制器是否已释放。</para>
    public bool IsDisposed => Value != 0;

    /// <summary>Formats the raw state with the invariant culture.</summary>
    /// <para>用不依赖区域性的格式输出原始状态。</para>
    /// <returns>The decimal state text.<para>十进制状态文本。</para></returns>
    public override string ToString() => Value.ToString(CultureInfo.InvariantCulture);
}