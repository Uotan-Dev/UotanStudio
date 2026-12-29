using UotanStudio.Comm.Contracts;
using UotanStudio.Comm.Devices.BringUp;
using UotanStudio.Comm.Diagnostics;
using UotanStudio.Comm.Transports.Serial;

namespace UotanStudio.Comm.Protocols.Unisoc;

internal sealed class UnisocBringUpPolicy : IDeviceBringUpPolicy, ISerialArrivalPolicy
{
    private const byte CheckBaudHeader = 0x7E;

    private const int AttachCommandTimeoutMs = 10_000;

    private const int ArrivalCommandTimeoutMs = 2_000;

    private const int ArrivalFdl1StartDelayMs = 100;

    private const int ArrivalEntryProbeTimeoutMs = 500;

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
            TransferBaudRate: attach ? 0 : requested?.TransferBaudRate ?? 0)
        {
            UseLegacyCommandSum = requested?.UseLegacyCommandSum ?? false
        };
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