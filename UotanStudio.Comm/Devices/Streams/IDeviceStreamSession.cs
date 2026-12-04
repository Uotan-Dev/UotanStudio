using UotanStudio.Comm.Contracts;

namespace UotanStudio.Comm.Devices.Streams;

/// <summary>
/// One long-lived stream a caller holds. Comm still owns the device; disposing this handle closes only this stream.
/// <para>调用方持有的一条长期流。设备仍由 Comm 持有；释放本句柄只关闭这条流。</para>
/// </summary>
public interface IDeviceStreamSession : IAsyncDisposable
{
    /// <summary>The device this stream belongs to. <para>本流所属的设备。</para></summary>
    /// <value>A settled endpoint identity. <para>已稳定的端点身份。</para></value>
    DeviceEndpointId Device { get; }

    /// <summary>Monotonic identifier assigned by the port, for diagnostics.
    /// <para>由端口分配的单调标识，供诊断使用。</para></summary>
    /// <value>A process-unique stream id. <para>进程内唯一的流标识。</para></value>
    long StreamId { get; }

    /// <summary>Which channel this is. <para>这是哪条通道。</para></summary>
    /// <value>The requested stream kind. <para>请求的流类型。</para></value>
    DeviceStreamKind Kind { get; }

    /// <summary>Write side; a read-only channel throws when written. <para>写入侧；只读通道写入时抛出。</para></summary>
    /// <value>The service input stream. <para>服务输入流。</para></value>
    Stream Input { get; }

    /// <summary>Read side of the channel. <para>通道的读取侧。</para></summary>
    /// <value>The service output stream. <para>服务输出流。</para></value>
    Stream Output { get; }

    /// <summary>Completes when the channel closes on its own. <para>通道自行关闭时完成。</para></summary>
    /// <value>A task carrying the peer's exit code, or <c>-1</c>. <para>携带对端退出码（或 <c>-1</c>）的任务。</para></value>
    Task<int> Completion { get; }

    /// <summary>Resizes the pseudo-terminal; unsupported channels throw.
    /// <para>调整伪终端尺寸；不支持的通道抛出。</para></summary>
    /// <param name="columns">Terminal columns. <para>终端列数。</para></param>
    /// <param name="rows">Terminal rows. <para>终端行数。</para></param>
    void Resize(ushort columns, ushort rows);
}