using UotanStudio.Comm.Contracts;
using UotanStudio.Comm.Devices.Services;
using UotanStudio.Comm.Protocols.Diag;

namespace UotanStudio.Comm.Devices.Operations;

/// <summary>Implements the DIAG facade on top of scoped device operations. <para>在作用域设备操作之上实现 DIAG 门面。</para></summary>
/// <param name="operations">Operation port used to borrow each device for one call. <para>用于为每次调用借用设备的操作端口。</para></param>
public sealed class DiagOperations(IDeviceOperationPort operations) : IDiagOperations
{
    private readonly IDeviceOperationPort _operations = operations ?? throw new ArgumentNullException(nameof(operations));

    private DeviceOperationRequest Request(string deviceKey) => new() { DeviceKey = deviceKey, Kind = DeviceSessionKind.Diagnostic };

    /// <summary>Reads one numbered NV item through a scoped DIAG lease. <para>通过作用域 DIAG 租约读取一条编号 NV 条目。</para></summary>
    /// <param name="deviceKey">Stable device key. <para>稳定设备键。</para></param>
    /// <param name="itemId">NV item id. <para>NV 条目号。</para></param>
    /// <param name="cancellationToken">Cancellation token. <para>取消令牌。</para></param>
    /// <returns>The item and its data. <para>条目及其数据。</para></returns>
    public Task<DiagNvItem> ReadNvItemAsync(string deviceKey, ushort itemId, CancellationToken cancellationToken = default) =>
        _operations.RunAsync(Request(deviceKey), (lease, token) => Session(lease).ReadNvItemAsync(itemId, token), cancellationToken);

    /// <summary>Writes one numbered NV item after explicit confirmation. <para>在显式确认后写入一条编号 NV 条目。</para></summary>
    /// <param name="deviceKey">Stable device key. <para>稳定设备键。</para></param>
    /// <param name="item">Item to write. <para>待写入条目。</para></param>
    /// <param name="confirm">Must be true to permit the write. <para>必须为 true 才允许写入。</para></param>
    /// <param name="cancellationToken">Cancellation token. <para>取消令牌。</para></param>
    public Task WriteNvItemAsync(string deviceKey, DiagNvItem item, bool confirm, CancellationToken cancellationToken = default) =>
        _operations.RunAsync(Request(deviceKey), async (lease, token) =>
        {
            await Session(lease).WriteNvItemAsync(item, confirm, token).ConfigureAwait(false);
            return true;
        }, cancellationToken);

    /// <summary>Sends an SPC after explicit confirmation. <para>在显式确认后发送 SPC。</para></summary>
    /// <param name="deviceKey">Stable device key. <para>稳定设备键。</para></param>
    /// <param name="spc">Six ASCII digits. <para>六位 ASCII 数字。</para></param>
    /// <param name="confirm">Must be true to permit the write. <para>必须为 true 才允许写入。</para></param>
    /// <param name="cancellationToken">Cancellation token. <para>取消令牌。</para></param>
    public Task SendSpcAsync(string deviceKey, string spc, bool confirm, CancellationToken cancellationToken = default) =>
        _operations.RunAsync(Request(deviceKey), async (lease, token) =>
        {
            await Session(lease).SendSpcAsync(spc, confirm, token).ConfigureAwait(false);
            return true;
        }, cancellationToken);

    /// <summary>Backs up numbered NV items into a QCN file. <para>把编号 NV 条目备份到 QCN 文件。</para></summary>
    /// <param name="deviceKey">Stable device key. <para>稳定设备键。</para></param>
    /// <param name="path">Destination QCN path. <para>目标 QCN 路径。</para></param>
    /// <param name="itemIds">Items to read. <para>要读取的条目号。</para></param>
    /// <param name="progress">Optional completed-item progress. <para>可选的已完成条目进度。</para></param>
    /// <param name="cancellationToken">Cancellation token. <para>取消令牌。</para></param>
    /// <returns>NV ids refused by the device. <para>设备拒绝的 NV 条目号。</para></returns>
    public Task<IReadOnlyList<ushort>> BackupQcnAsync(string deviceKey, string path, IReadOnlyList<ushort> itemIds,
        IProgress<int>? progress = null, CancellationToken cancellationToken = default) =>
        _operations.RunAsync(Request(deviceKey), (lease, token) => Session(lease).BackupQcnAsync(path, itemIds, progress, token), cancellationToken);

    /// <summary>Restores a QCN file after explicit confirmation. <para>在显式确认后恢复 QCN 文件。</para></summary>
    /// <param name="deviceKey">Stable device key. <para>稳定设备键。</para></param>
    /// <param name="path">Source QCN path. <para>源 QCN 路径。</para></param>
    /// <param name="confirm">Must be true to permit restoration. <para>必须为 true 才允许恢复。</para></param>
    /// <param name="progress">Optional completed-item progress. <para>可选的已完成条目进度。</para></param>
    /// <param name="cancellationToken">Cancellation token. <para>取消令牌。</para></param>
    /// <returns>NV ids refused by the device. <para>设备拒绝的 NV 条目号。</para></returns>
    public Task<IReadOnlyList<ushort>> RestoreQcnAsync(string deviceKey, string path, bool confirm,
        IProgress<int>? progress = null, CancellationToken cancellationToken = default) =>
        _operations.RunAsync(Request(deviceKey), (lease, token) => Session(lease).RestoreQcnAsync(path, confirm, progress, token), cancellationToken);

    /// <summary>Lists one EFS directory. <para>列出一个 EFS 目录。</para></summary>
    /// <param name="deviceKey">Stable device key. <para>稳定设备键。</para></param>
    /// <param name="path">Absolute EFS directory path. <para>绝对 EFS 目录路径。</para></param>
    /// <param name="cancellationToken">Cancellation token. <para>取消令牌。</para></param>
    /// <returns>Entry names and directory flags. <para>条目名称与目录标志。</para></returns>
    public Task<IReadOnlyList<(string Name, bool IsDirectory)>> ListEfsDirectoryAsync(string deviceKey, string path,
        CancellationToken cancellationToken = default) =>
        _operations.RunAsync(Request(deviceKey), (lease, token) => Session(lease).ListEfsDirectoryAsync(path, token), cancellationToken);

    /// <summary>Reads an EFS file with a size limit. <para>按大小上限读取 EFS 文件。</para></summary>
    /// <param name="deviceKey">Stable device key. <para>稳定设备键。</para></param>
    /// <param name="path">Absolute EFS file path. <para>绝对 EFS 文件路径。</para></param>
    /// <param name="maximumBytes">Maximum bytes to materialize. <para>允许物化的最大字节数。</para></param>
    /// <param name="cancellationToken">Cancellation token. <para>取消令牌。</para></param>
    /// <returns>File bytes. <para>文件字节。</para></returns>
    public Task<byte[]> ReadEfsFileAsync(string deviceKey, string path, long maximumBytes, CancellationToken cancellationToken = default) =>
        _operations.RunAsync(Request(deviceKey), (lease, token) => Session(lease).ReadEfsFileAsync(path, maximumBytes, token), cancellationToken);

    /// <summary>Writes an EFS file after explicit confirmation. <para>在显式确认后写入 EFS 文件。</para></summary>
    /// <param name="deviceKey">Stable device key. <para>稳定设备键。</para></param>
    /// <param name="path">Absolute EFS file path. <para>绝对 EFS 文件路径。</para></param>
    /// <param name="content">Bytes to write. <para>要写入的字节。</para></param>
    /// <param name="confirm">Must be true to permit the write. <para>必须为 true 才允许写入。</para></param>
    /// <param name="cancellationToken">Cancellation token. <para>取消令牌。</para></param>
    public Task WriteEfsFileAsync(string deviceKey, string path, ReadOnlyMemory<byte> content, bool confirm,
        CancellationToken cancellationToken = default) =>
        _operations.RunAsync(Request(deviceKey), async (lease, token) =>
        {
            await Session(lease).WriteEfsFileAsync(path, content, confirm, token).ConfigureAwait(false);
            return true;
        }, cancellationToken);

    /// <summary>Deletes an EFS file after explicit confirmation. <para>在显式确认后删除 EFS 文件。</para></summary>
    /// <param name="deviceKey">Stable device key. <para>稳定设备键。</para></param>
    /// <param name="path">Absolute EFS file path. <para>绝对 EFS 文件路径。</para></param>
    /// <param name="confirm">Must be true to permit deletion. <para>必须为 true 才允许删除。</para></param>
    /// <param name="cancellationToken">Cancellation token. <para>取消令牌。</para></param>
    public Task DeleteEfsFileAsync(string deviceKey, string path, bool confirm, CancellationToken cancellationToken = default) =>
        _operations.RunAsync(Request(deviceKey), async (lease, token) =>
        {
            await Session(lease).DeleteEfsFileAsync(path, confirm, token).ConfigureAwait(false);
            return true;
        }, cancellationToken);

    /// <summary>Sends a validated read-only EFS2 request. <para>发送经过校验的只读 EFS2 请求。</para></summary>
    /// <param name="deviceKey">Stable device key. <para>稳定设备键。</para></param>
    /// <param name="opcode">EFS2 opcode. <para>EFS2 操作码。</para></param>
    /// <param name="body">Opcode body. <para>操作码参数体。</para></param>
    /// <param name="cancellationToken">Cancellation token. <para>取消令牌。</para></param>
    /// <returns>Complete response body. <para>完整应答体。</para></returns>
    public Task<byte[]> SendEfs2Async(string deviceKey, ushort opcode, ReadOnlyMemory<byte> body,
        CancellationToken cancellationToken = default) =>
        _operations.RunAsync(Request(deviceKey), (lease, token) => Session(lease).SendEfs2Async(opcode, body, token), cancellationToken);

    /// <summary>Collects the read-only device information through one scoped DIAG lease.
    /// <para>经单次作用域 DIAG 租约收集只读设备信息。</para></summary>
    /// <param name="deviceKey">Stable device key. <para>稳定设备键。</para></param>
    /// <param name="cancellationToken">Cancellation token. <para>取消令牌。</para></param>
    /// <returns>The observed information with <see langword="null"/> for every member the device did not answer.
    /// <para>观察到的信息；设备未作答的成员为 <see langword="null"/>。</para></returns>
    public Task<DiagDeviceInfo> QueryDeviceInfoAsync(string deviceKey, CancellationToken cancellationToken = default) =>
        _operations.RunAsync(Request(deviceKey), (lease, token) => Session(lease).ReadDeviceInfoAsync(token), cancellationToken);

    private static DiagSession Session(DeviceLease lease) =>
        lease.TryGetSession<DiagSession>(out var session) && session is not null
            ? session
            : throw new IOException("The selected device does not expose a DIAG session.");
}