using UotanStudio.Comm.Contracts;
using UotanStudio.Comm.Devices.BringUp;
using UotanStudio.Comm.Diagnostics;
using UotanStudio.Comm.Transports.Serial;

namespace UotanStudio.Comm.Protocols.Unisoc;

/// <summary>
/// Declares that the UNISOC BSL handshake runs unchanged over the vendor serial pipe a download gadget publishes,
/// and owns the wire preparation that must happen at the instant that pipe opens: the Boot ROM answers the first
/// CHECK_BAUD only once, inside a window of roughly two seconds after enumeration.
/// <para>声明紫光展锐 BSL 握手可在下载设备公布的厂商串口管道上原样运行，并拥有必须在管道打开瞬间完成的线路准备：
/// Boot ROM 仅在枚举后约两秒的窗口内对首次 CHECK_BAUD 应答一次。</para>
/// </summary>
internal sealed class UnisocBringUpPolicy : IDeviceBringUpPolicy, ISerialArrivalPolicy
{
    /// <summary>The single header byte of a CHECK_BAUD frame. <para>CHECK_BAUD 帧的单个头字节。</para></summary>
    private const byte CheckBaudHeader = 0x7E;

    /// <summary>Command budget used when re-attaching to a loader a previous process left running.
    /// <para>重新挂接上一个进程遗留加载器时使用的命令预算。</para></summary>
    private const int AttachCommandTimeoutMs = 10_000;

    /// <summary>Command budget for a first contact inside the arrival window.
    /// <para>到达窗口内首次接触使用的命令预算。</para></summary>
    private const int ArrivalCommandTimeoutMs = 2_000;

    /// <summary>First-stage loader start delay kept short so the whole arrival fits its work slice.
    /// <para>首阶段加载器启动延迟，保持很短以使整个到达过程落在工作片内。</para></summary>
    private const int ArrivalFdl1StartDelayMs = 100;

    /// <summary>Per-attempt entry probe budget for a first contact.
    /// <para>首次接触的每次进入探测预算。</para></summary>
    private const int ArrivalEntryProbeTimeoutMs = 500;

    /// <summary>CHECK_BAUD attempts a first contact spends before giving up.
    /// <para>首次接触在放弃前进行的 CHECK_BAUD 尝试次数。</para></summary>
    private const int ArrivalCheckBaudRetries = 2;

    /// <inheritdoc/>
    public string ProtocolToken => "unisoc";

    /// <inheritdoc/>
    public bool SupportsSerialTransport => true;

    /// <inheritdoc/>
    public DeviceSessionKind SessionKind => DeviceSessionKind.Unisoc;

    /// <summary>
    /// Clears both channel buffers, writes the immediate CHECK_BAUD header, and folds that fact into the session
    /// options so the session never sends a second probe the Boot ROM would ignore.
    /// <para>清空两个通道缓冲、写出即时 CHECK_BAUD 头字节，并把该事实并入会话选项，使会话不会重复发送
    /// Boot ROM 不会再应答的探测。</para>
    /// </summary>
    /// <param name="transport">The just-opened serial transport. <para>刚打开的串口传输。</para></param>
    /// <param name="intent">What bring-up should achieve. <para>拉起应达成的目标。</para></param>
    /// <param name="requestedOptions">Caller options whose budgets and transfer rate are preserved.
    /// <para>调用方选项，其预算与传输速率被保留。</para></param>
    /// <param name="cancellationToken">Cancels the preparation. <para>取消准备工作。</para></param>
    /// <returns>The options the session must use. <para>会话必须使用的选项。</para></returns>
    /// <exception cref="ArgumentNullException"><paramref name="transport"/> is <see langword="null"/>.
    /// <para><paramref name="transport"/> 为 <see langword="null"/>。</para></exception>
    public object? PrepareSerialArrival(SerialTransport transport, DeviceBringUpIntent intent,
        object? requestedOptions, CancellationToken cancellationToken)
    {
        ArgumentNullException.ThrowIfNull(transport);
        var requested = requestedOptions as UnisocSessionOptions;
        var attach = intent == DeviceBringUpIntent.AttachExistingStage;
        transport.Reset();
        var probeSent = !attach && TrySendCheckBaud(transport);

        return new UnisocSessionOptions(
            LoaderBlockSize: requested?.LoaderBlockSize ?? UnisocConstants.DefaultLoaderBlockSize,
            StorageBlockSize: requested?.StorageBlockSize ?? UnisocConstants.DefaultStorageBlockSize,
            CommandTimeoutMs: requested?.CommandTimeoutMs
                ?? (attach ? AttachCommandTimeoutMs : ArrivalCommandTimeoutMs),
            StorageChunkTimeoutMs: requested?.StorageChunkTimeoutMs ?? UnisocConstants.StorageChunkTimeoutMs,
            EraseTimeoutMs: requested?.EraseTimeoutMs ?? UnisocConstants.EraseTimeoutMs,
            Fdl1StartDelayMs: requested?.Fdl1StartDelayMs ?? ArrivalFdl1StartDelayMs,
            EntryProbeTimeoutMs: requested?.EntryProbeTimeoutMs ?? ArrivalEntryProbeTimeoutMs,
            CheckBaudRetries: requested?.CheckBaudRetries ?? ArrivalCheckBaudRetries,
            CheckBaudAlreadySent: probeSent,
            AttachExistingFdl2: attach,
            TransferBaudRate: attach ? 0 : requested?.TransferBaudRate ?? 0);
    }

    /// <summary>
    /// Does nothing: the factory's own open already runs the stage handshake, and running it twice would spend a
    /// second arrival window that does not exist. <para>不做任何事：工厂的打开过程已经执行阶段握手，重复执行只会
    /// 消耗并不存在的第二个到达窗口。</para>
    /// </summary>
    /// <param name="session">The boxed UNISOC session. <para>装箱的紫光会话。</para></param>
    /// <param name="cancellationToken">Ignored. <para>忽略。</para></param>
    /// <returns>A completed task. <para>已完成的任务。</para></returns>
    public Task CompleteSerialHandshakeAsync(object session, CancellationToken cancellationToken)
        => Task.CompletedTask;

    private static bool TrySendCheckBaud(SerialTransport transport)
    {
        try
        {
            var probe = new byte[] { CheckBaudHeader };
            transport.Write(probe, 0, probe.Length, 2000);
            UsbTrace.Log("UNISOC bring-up: immediate CHECK_BAUD wrote 0x7E.");
            return true;
        }
        catch (Exception error) when (error is not OutOfMemoryException)
        {
            UsbTrace.LogFormatted(
                $"UNISOC bring-up: immediate CHECK_BAUD write failed: {error.GetType().Name}: {error.Message}");
            return false;
        }
    }
}