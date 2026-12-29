using UotanStudio.Comm.Contracts;
using UotanStudio.Comm.Devices.BringUp;
using UotanStudio.Comm.Devices.Services.Sessions;
using UotanStudio.Comm.Transports.Usb.Abstractions;

namespace UotanStudio.Comm.Protocols.Dfu;

internal sealed class DfuDeviceSessionFactory(IDeviceBringUpPolicy? bringUpPolicy = null) : IDeviceSessionFactory
{
    /// <inheritdoc/>
    public DeviceSessionKind Kind => DeviceSessionKind.Dfu;

    internal IDeviceBringUpPolicy? BringUpPolicy { get; } = bringUpPolicy;

    /// <inheritdoc/>
    public Task<object> CreateAsync(DeviceEndpoint endpoint, IAsyncDisposable transport,
        CancellationToken cancellationToken)
        => CreateWithOptionsAsync(endpoint, transport, null, cancellationToken);

    /// <inheritdoc/>
    public Task<object> CreateAsync(DeviceEndpoint endpoint, IAsyncDisposable transport, object? options,
        CancellationToken cancellationToken)
        => CreateWithOptionsAsync(endpoint, transport, options as DfuSessionOptions, cancellationToken);

    /// <summary>Opens the session with explicit options, resolving the DFU interface and validating class 0xFE subclass 0x01.
    /// <para>用显式选项打开会话，解析 DFU 接口并校验类 0xFE 子类 0x01。</para></summary>
    /// <param name="endpoint">The leased endpoint carrying the observed DFU protocol. <para>携带已观测 DFU 协议的已租用端点。</para></param>
    /// <param name="transport">The exact transport opened for the endpoint. <para>为该端点打开的精确传输。</para></param>
    /// <param name="options">Session options, or <see langword="null"/> for defaults. <para>会话选项；默认值时为 <see langword="null"/>。</para></param>
    /// <param name="cancellationToken">Cancels the open. <para>取消打开。</para></param>
    /// <returns>The boxed <see cref="DfuDeviceSession"/>. <para>装箱的 <see cref="DfuDeviceSession"/>。</para></returns>
    internal async Task<object> CreateWithOptionsAsync(DeviceEndpoint endpoint, IAsyncDisposable transport,
        DfuSessionOptions? options, CancellationToken cancellationToken)
    {
        cancellationToken.ThrowIfCancellationRequested();
        LeasedTransport.RequireProtocol(endpoint, ProtocolId.Dfu);
        var usb = LeasedTransport.Require<IUsbDeviceSession>(transport, Kind);
        var resolvedInterface = DfuBringUpPolicy.ResolveInterface(usb.DeviceInfo);
        var effective = (options ?? new DfuSessionOptions()).Clone();
        effective.InterfaceNumber ??= resolvedInterface;
        return await DfuDeviceSession.OpenAsync(usb, effective, cancellationToken).ConfigureAwait(false);
    }
}