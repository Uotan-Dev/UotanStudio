using UotanStudio.Comm.Contracts;
using UotanStudio.Comm.Devices.Services.Relink;

namespace UotanStudio.Comm.Devices.Services;

/// <summary>
/// Coarse, protocol-independent lifecycle state of a device session.
/// <para>设备会话的粗粒度、与协议无关的生命周期状态。</para>
/// </summary>
public enum DeviceSessionState
{
    /// <summary>The session is usable for protocol work. <para>会话可用于协议工作。</para></summary>
    Active,

    /// <summary>The session published a relink offer and must be replaced through the device layer.
    /// <para>会话已发布重链提议，必须经设备层替换。</para></summary>
    RelinkPending,

    /// <summary>The session is closed and no longer owns a usable transport.
    /// <para>会话已关闭，不再持有可用传输。</para></summary>
    Closed
}

/// <summary>
/// Protocol-independent capabilities a session advertises for lifecycle decisions. The flags describe
/// lifecycle behaviour only; protocol features stay on the concrete session.
/// <para>会话为生命周期决策公布的、与协议无关的能力。这些标志只描述生命周期行为；
/// 协议特性仍留在具体会话上。</para>
/// </summary>
[Flags]
public enum DeviceSessionCapability
{
    /// <summary>No optional lifecycle capability. <para>不具备可选的生命周期能力。</para></summary>
    None = 0,

    /// <summary>The session can send its own wire-format farewell before the transport is released.
    /// <para>会话能在传输释放前发送自身线协议格式的告别。</para></summary>
    GracefulShutdown = 1,

    /// <summary>The session can publish a one-shot <see cref="IRelinkOffer"/> for a replacement endpoint.
    /// <para>会话能发布一次性 <see cref="IRelinkOffer"/> 以指向替代端点。</para></summary>
    Relink = 2,

    /// <summary>The session carries streaming work that a lease must close before teardown.
    /// <para>会话承载流式工作，租约在清理前必须先关闭它。</para></summary>
    Streaming = 4
}

/// <summary>
/// Strongly typed view of a protocol session owned by a <see cref="DeviceLease"/>. A lease still exposes
/// the boxed instance through <see cref="DeviceLease.Session"/>, so object-based consumers remain valid;
/// this contract only adds a typed way to read session state, capabilities and the one-shot relink offer.
/// <para>由 <see cref="DeviceLease"/> 持有的协议会话的强类型视图。租约仍通过
/// <see cref="DeviceLease.Session"/> 暴露装箱实例，基于 object 的消费方继续有效；
/// 本契约只增加读取会话状态、能力与一次性重链提议的强类型方式。</para>
/// </summary>
public interface IDeviceSession : IAsyncDisposable
{
    /// <summary>
    /// Gets the protocol kind this session was opened for.
    /// <para>获取本会话开启时对应的协议类型。</para>
    /// </summary>
    /// <value>The negotiated session kind. <para>已协商确定的会话类型。</para></value>
    DeviceSessionKind Kind { get; }

    /// <summary>
    /// Gets the coarse lifecycle state; protocol-specific states remain on the concrete session.
    /// <para>获取粗粒度生命周期状态；协议专属状态仍留在具体会话上。</para>
    /// </summary>
    /// <value>The current coarse state. <para>当前粗粒度状态。</para></value>
    DeviceSessionState State { get; }

    /// <summary>
    /// Gets the lifecycle capabilities advertised by this session.
    /// <para>获取本会话公布的生命周期能力。</para>
    /// </summary>
    /// <value>A combination of <see cref="DeviceSessionCapability"/> flags; never <see langword="null"/>.
    /// <para><see cref="DeviceSessionCapability"/> 标志的组合；绝不为 <see langword="null"/>。</para></value>
    DeviceSessionCapability Capabilities { get; }

    /// <summary>
    /// Takes the pending relink offer once, clearing it so exactly one caller can act on the evidence.
    /// Reading state or capabilities never consumes the offer, and taking it is allowed after the session
    /// has been disposed because the replacement evidence must survive into the next operation.
    /// <para>一次性取出待处理的重链提议并清空，使恰好一个调用方能依据该证据行动。读取状态或能力
    /// 不会消费提议；会话释放后仍可取出，因为替代端点的证据必须延续到下一次操作。</para>
    /// </summary>
    /// <returns>The unconsumed offer, or <see langword="null"/> when none was published or an earlier
    /// caller already took it.
    /// <para>尚未消费的提议；未发布过提议或已被更早的调用方取走时为 <see langword="null"/>。</para></returns>
    IRelinkOffer? TryTakeRelinkOffer();
}