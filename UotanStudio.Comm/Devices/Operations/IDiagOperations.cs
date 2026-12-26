using UotanStudio.Comm.Protocols.Diag;

namespace UotanStudio.Comm.Devices.Operations;

/// <summary>
/// Runs DIAG operations through a scoped Comm-owned lease without exposing the protocol session.
/// <para>通过 Comm 持有的作用域租约执行 DIAG 操作，但不暴露协议会话。</para>
/// </summary>
public interface IDiagOperations
{
    /// <summary>Reads one numbered NV item. <para>读取一条编号 NV 条目。</para></summary>
    /// <param name="deviceKey">Stable device key. <para>稳定设备键。</para></param>
    /// <param name="itemId">NV item id. <para>NV 条目号。</para></param>
    /// <param name="cancellationToken">Cancellation token. <para>取消令牌。</para></param>
    /// <returns>The item and its data. <para>条目及其数据。</para></returns>
    Task<DiagNvItem> ReadNvItemAsync(string deviceKey, ushort itemId, CancellationToken cancellationToken = default);

    /// <summary>Writes one numbered NV item after explicit confirmation. <para>在显式确认后写入一条编号 NV 条目。</para></summary>
    /// <param name="deviceKey">Stable device key. <para>稳定设备键。</para></param>
    /// <param name="item">Item to write. <para>待写入条目。</para></param>
    /// <param name="confirm">Must be <see langword="true"/> to permit the write. <para>必须为 <see langword="true"/> 才允许写入。</para></param>
    /// <param name="cancellationToken">Cancellation token. <para>取消令牌。</para></param>
    Task WriteNvItemAsync(string deviceKey, DiagNvItem item, bool confirm, CancellationToken cancellationToken = default);

    /// <summary>Sends an SPC after explicit confirmation. <para>在显式确认后发送 SPC。</para></summary>
    /// <param name="deviceKey">Stable device key. <para>稳定设备键。</para></param>
    /// <param name="spc">Six ASCII digits. <para>六位 ASCII 数字。</para></param>
    /// <param name="confirm">Must be <see langword="true"/> to permit the write. <para>必须为 <see langword="true"/> 才允许写入。</para></param>
    /// <param name="cancellationToken">Cancellation token. <para>取消令牌。</para></param>
    Task SendSpcAsync(string deviceKey, string spc, bool confirm, CancellationToken cancellationToken = default);

    /// <summary>Backs up numbered NV items to a QCN file. <para>把编号 NV 条目备份到 QCN 文件。</para></summary>
    /// <param name="deviceKey">Stable device key. <para>稳定设备键。</para></param>
    /// <param name="path">Destination QCN path. <para>目标 QCN 路径。</para></param>
    /// <param name="itemIds">Items to read. <para>要读取的条目号。</para></param>
    /// <param name="progress">Optional completed-item progress. <para>可选的已完成条目进度。</para></param>
    /// <param name="cancellationToken">Cancellation token. <para>取消令牌。</para></param>
    /// <returns>NV ids refused by the device. <para>设备拒绝的 NV 条目号。</para></returns>
    Task<IReadOnlyList<ushort>> BackupQcnAsync(string deviceKey, string path, IReadOnlyList<ushort> itemIds,
        IProgress<int>? progress = null, CancellationToken cancellationToken = default);

    /// <summary>Restores a QCN file after explicit confirmation. <para>在显式确认后恢复 QCN 文件。</para></summary>
    /// <param name="deviceKey">Stable device key. <para>稳定设备键。</para></param>
    /// <param name="path">Source QCN path. <para>源 QCN 路径。</para></param>
    /// <param name="confirm">Must be <see langword="true"/> to permit restoration. <para>必须为 <see langword="true"/> 才允许恢复。</para></param>
    /// <param name="progress">Optional completed-item progress. <para>可选的已完成条目进度。</para></param>
    /// <param name="cancellationToken">Cancellation token. <para>取消令牌。</para></param>
    /// <returns>NV ids refused by the device. <para>设备拒绝的 NV 条目号。</para></returns>
    Task<IReadOnlyList<ushort>> RestoreQcnAsync(string deviceKey, string path, bool confirm,
        IProgress<int>? progress = null, CancellationToken cancellationToken = default);

    /// <summary>Lists one EFS directory. <para>列出一个 EFS 目录。</para></summary>
    /// <param name="deviceKey">Stable device key. <para>稳定设备键。</para></param>
    /// <param name="path">Absolute EFS directory path. <para>绝对 EFS 目录路径。</para></param>
    /// <param name="cancellationToken">Cancellation token. <para>取消令牌。</para></param>
    /// <returns>Entry names and directory flags. <para>条目名称与目录标志。</para></returns>
    Task<IReadOnlyList<(string Name, bool IsDirectory)>> ListEfsDirectoryAsync(string deviceKey, string path,
        CancellationToken cancellationToken = default);

    /// <summary>Reads an EFS file with a caller-supplied size limit. <para>按调用方给定上限读取 EFS 文件。</para></summary>
    /// <param name="deviceKey">Stable device key. <para>稳定设备键。</para></param>
    /// <param name="path">Absolute EFS file path. <para>绝对 EFS 文件路径。</para></param>
    /// <param name="maximumBytes">Maximum bytes to materialize. <para>允许物化的最大字节数。</para></param>
    /// <param name="cancellationToken">Cancellation token. <para>取消令牌。</para></param>
    /// <returns>File bytes. <para>文件字节。</para></returns>
    Task<byte[]> ReadEfsFileAsync(string deviceKey, string path, long maximumBytes, CancellationToken cancellationToken = default);

    /// <summary>Writes an EFS file after explicit confirmation. <para>在显式确认后写入 EFS 文件。</para></summary>
    /// <param name="deviceKey">Stable device key. <para>稳定设备键。</para></param>
    /// <param name="path">Absolute EFS file path. <para>绝对 EFS 文件路径。</para></param>
    /// <param name="content">Bytes to write. <para>要写入的字节。</para></param>
    /// <param name="confirm">Must be <see langword="true"/> to permit the write. <para>必须为 <see langword="true"/> 才允许写入。</para></param>
    /// <param name="cancellationToken">Cancellation token. <para>取消令牌。</para></param>
    Task WriteEfsFileAsync(string deviceKey, string path, ReadOnlyMemory<byte> content, bool confirm,
        CancellationToken cancellationToken = default);

    /// <summary>Deletes an EFS file after explicit confirmation. <para>在显式确认后删除 EFS 文件。</para></summary>
    /// <param name="deviceKey">Stable device key. <para>稳定设备键。</para></param>
    /// <param name="path">Absolute EFS file path. <para>绝对 EFS 文件路径。</para></param>
    /// <param name="confirm">Must be <see langword="true"/> to permit deletion. <para>必须为 <see langword="true"/> 才允许删除。</para></param>
    /// <param name="cancellationToken">Cancellation token. <para>取消令牌。</para></param>
    Task DeleteEfsFileAsync(string deviceKey, string path, bool confirm, CancellationToken cancellationToken = default);

    /// <summary>Sends a validated read-only EFS2 request. <para>发送经过校验的只读 EFS2 请求。</para></summary>
    /// <param name="deviceKey">Stable device key. <para>稳定设备键。</para></param>
    /// <param name="opcode">EFS2 opcode. <para>EFS2 操作码。</para></param>
    /// <param name="body">Opcode body. <para>操作码参数体。</para></param>
    /// <param name="cancellationToken">Cancellation token. <para>取消令牌。</para></param>
    /// <returns>Complete response body. <para>完整应答体。</para></returns>
    Task<byte[]> SendEfs2Async(string deviceKey, ushort opcode, ReadOnlyMemory<byte> body,
        CancellationToken cancellationToken = default);

    /// <summary>Collects the read-only device information of a DIAG endpoint: build and version responses, numbered
    /// NV readability, IMEI, MEID and EFS2 root access. <para>收集 DIAG 端点的只读设备信息：构建与版本应答、
    /// 编号 NV 可读性、IMEI、MEID 与 EFS2 根目录访问。</para></summary>
    /// <param name="deviceKey">Stable device key. <para>稳定设备键。</para></param>
    /// <param name="cancellationToken">Cancellation token. <para>取消令牌。</para></param>
    /// <returns>The observed information with <see langword="null"/> for every member the device did not answer.
    /// <para>观察到的信息；设备未作答的成员为 <see langword="null"/>。</para></returns>
    Task<DiagDeviceInfo> QueryDeviceInfoAsync(string deviceKey, CancellationToken cancellationToken = default);
}