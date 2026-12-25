using System.Xml.Linq;
using UotanStudio.Firmware.Formats.PartitionTable;

namespace UotanStudio.Comm.Protocols.Mtk;

public sealed partial class MtkSession
{
    /// <summary>
    /// Requests the agent-authored partition table with <c>CMD:READ-PARTITION-TABLE</c> and validates its
    /// <c>&lt;pt&gt;</c> document, without writing storage.
    /// <para>通过 <c>CMD:READ-PARTITION-TABLE</c> 请求代理生成的分区表并校验其 <c>&lt;pt&gt;</c> 文档，不写入存储。</para>
    /// </summary>
    /// <remarks>
    /// The destination is a fixed host-selected in-memory window (<c>MEM://0x2000000:0x20000</c>), never a target
    /// host path. The device must deliver the bounded XML document through the negotiated upload callback; the
    /// session completes the END/START exchange before returning and faults on any protocol or timeout error.
    /// <para>目标为主机选定的固定内存窗口（<c>MEM://0x2000000:0x20000</c>），绝不使用目标提供的主机路径。设备必须
    /// 经协商的上传回调交付有界 XML 文档；会话在返回前完成 END/START 交换，协议或超时错误会使会话故障。</para>
    /// </remarks>
    /// <param name="timeoutMs">Cooperative whole-operation deadline, from one millisecond through 24 hours.
    /// <para>整个操作的协作式截止时间，范围从 1 毫秒到 24 小时。</para></param>
    /// <param name="cancellationToken">Cancellation propagated through the exchange.
    /// <para>取消信号会传播到整个交换过程。</para></param>
    /// <returns>The validated partition entries in document order.
    /// <para>按文档顺序排列的已校验分区条目。</para></returns>
    /// <exception cref="InvalidOperationException">XML storage geometry has not been discovered or no XML channel is attached.
    /// <para>尚未发现 XML 存储几何信息，或未附加 XML 通道。</para></exception>
    /// <exception cref="ArgumentOutOfRangeException"><paramref name="timeoutMs"/> is outside its bounds.
    /// <para><paramref name="timeoutMs"/> 越界。</para></exception>
    /// <exception cref="InvalidDataException">The DA returned a malformed partition-table document.
    /// <para>DA 返回了畸形的分区表文档。</para></exception>
    /// <exception cref="TimeoutException">The cooperative deadline expired.
    /// <para>协作式截止时间到期。</para></exception>
    /// <exception cref="MtkProtocolException">The exchange faulted.
    /// <para>交换过程进入故障状态。</para></exception>
    public async Task<IReadOnlyList<MtkXmlPartitionEntry>> ReadXmlPartitionTableAsync(int timeoutMs = 120000,
        CancellationToken cancellationToken = default)
    {
        ValidateXmlSetupTimeout(timeoutMs);
        await _operation.WaitAsync(cancellationToken).ConfigureAwait(false);
        try
        {
            RequireState(MtkSessionState.XmlStorageGeometryKnown);
            cancellationToken.ThrowIfCancellationRequested();
            var channel = _xml ?? throw new InvalidOperationException("The XML DA channel was not attached.");
            using var deadline = CancellationTokenSource.CreateLinkedTokenSource(cancellationToken);
            deadline.CancelAfter(timeoutMs);
            var token = deadline.Token;
            try
            {
                const string destination = "MEM://0x2000000:0x20000";
                var command = new XElement("da", new XElement("version", "1.0"),
                    new XElement("command", "CMD:READ-PARTITION-TABLE"),
                    new XElement("arg", new XElement("target_file", destination)));
                await SendXmlControlCommandOwnedAsync(channel, XmlHostCapabilities(download: false, upload: true),
                    token).ConfigureAwait(false);
                await channel.SendCommandAsync(command, token).ConfigureAwait(false);
                await RequireXmlOkAsync(channel, token).ConfigureAwait(false);
                var text = await ReceiveXmlDocumentOwnedAsync(channel, destination,
                    MtkXmlPartitionTable.MaximumDocumentBytes, token).ConfigureAwait(false);
                if (!MtkXmlPartitionTable.TryParse(text, out var table) || table is null)
                {
                    throw new InvalidDataException("The XML DA returned an invalid partition-table document.");
                }

                await CompleteXmlCommandOwnedAsync(channel, token).ConfigureAwait(false);
                ThrowIfDisposed();
                return table;
            }
            catch (OperationCanceledException error) when (deadline.IsCancellationRequested
                && !cancellationToken.IsCancellationRequested)
            {
                FaultXml();
                throw new TimeoutException("The XML partition-table exchange deadline expired.", error);
            }
            catch
            {
                FaultXml();
                throw;
            }
        }
        finally
        {
            _operation.Release();
        }
    }
}