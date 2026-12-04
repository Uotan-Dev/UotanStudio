using UotanStudio.Comm.Contracts;

namespace UotanStudio.Comm.Devices.Services.Sessions;

/// <summary>
/// Builds a protocol session on top of the exact transport already opened for one leased endpoint.
/// <para>在已为单个租约端点打开的精确传输之上构建协议会话。</para>
/// Implementations must not open alternative transports or fall back to another route on failure.
/// <para>实现不得打开替代传输，也不得在失败时回退到其他路由。</para>
/// </summary>
internal interface IDeviceSessionFactory
{
    DeviceSessionKind Kind { get; }

    Task<object> CreateAsync(DeviceEndpoint endpoint, IAsyncDisposable transport, CancellationToken cancellationToken);

    /// <summary>
    /// Creates the session with explicit protocol options; a factory that accepts none ignores them. This is the
    /// only seam through which a bring-up policy can pass arrival tuning without a downcast in the controller.
    /// <para>以显式协议选项创建会话；不接受选项的工厂忽略它们。这是拉起策略无需在控制器里向下转型即可传入
    /// 到达调优参数的唯一缝隙。</para>
    /// </summary>
    /// <param name="endpoint">The leased endpoint. <para>被租用的端点。</para></param>
    /// <param name="transport">The exact transport already opened for it.
    /// <para>已为其打开的精确传输。</para></param>
    /// <param name="options">Protocol options, or <see langword="null"/> for the factory default.
    /// <para>协议选项；使用工厂默认值时为 <see langword="null"/>。</para></param>
    /// <param name="cancellationToken">Cancels the build. <para>取消构建。</para></param>
    /// <returns>The boxed protocol session. <para>装箱的协议会话。</para></returns>
    Task<object> CreateAsync(DeviceEndpoint endpoint, IAsyncDisposable transport, object? options,
        CancellationToken cancellationToken)
        => CreateAsync(endpoint, transport, cancellationToken);
}