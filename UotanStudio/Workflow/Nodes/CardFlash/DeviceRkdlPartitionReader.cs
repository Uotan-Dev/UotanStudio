using UotanStudio.Comm.Devices.Operations;
using UotanStudio.Services.Devices;
using UotanStudio.Services.Flash;

namespace UotanStudio.Workflow.Nodes;

/// <summary>
/// Streams one Rockchip partition to a file over an RKDL session. This is the reusable subset the existing
/// RKDL flash path does not provide: the caller supplies the parameter-table entry, the reader publishes the
/// destination through a same-directory temporary file and never opens a USB handle itself.
/// <para>经 RKDL 会话把一个 Rockchip 分区流式读到文件。这是现有 RKDL 刷写路径未提供的可复用子集：调用方提供
/// parameter 表条目，读取器经同目录临时文件发布目标，自身不打开 USB 句柄。</para>
/// </summary>
internal static class RkdlPartitionReader
{
    /// <summary>
    /// Reads the whole partition declared by <paramref name="partition"/> into <paramref name="destinationPath"/>.
    /// <para>把 <paramref name="partition"/> 声明的整个分区读入 <paramref name="destinationPath"/>。</para>
    /// </summary>
    /// <param name="device">Target RKDL endpoint.<para>目标 RKDL 端点。</para></param>
    /// <param name="partition">Parameter-table entry supplying the start LBA and sector count.<para>提供起始 LBA 与扇区数的 parameter 表条目。</para></param>
    /// <param name="destinationPath">Final output file; an existing file is replaced after a successful read.<para>最终输出文件；读取成功后替换既有文件。</para></param>
    /// <param name="progress">Optional cumulative byte progress.<para>可选的累计字节进度。</para></param>
    /// <param name="cancellationToken">Cancellation token checked between transfer chunks.<para>在传输分块之间检查的取消令牌。</para></param>
    /// <returns>The number of bytes written.<para>写入的字节数。</para></returns>
    /// <exception cref="InvalidOperationException">The partition declares no sectors.<para>分区未声明扇区数。</para></exception>
    internal static async Task<long> ReadAsync(DetectedDevice device, RockchipPartition partition,
        string destinationPath, IProgress<long>? progress, CancellationToken cancellationToken)
    {
        ArgumentNullException.ThrowIfNull(device);
        ArgumentNullException.ThrowIfNull(partition);
        ArgumentException.ThrowIfNullOrWhiteSpace(destinationPath);
        if (partition.SizeSectors <= 0)
        {
            throw new InvalidOperationException(
                $"Partition '{partition.Name}' declares no sectors. 分区 '{partition.Name}' 未声明扇区数。");
        }

        var directory = Path.GetDirectoryName(destinationPath)
            ?? throw new InvalidOperationException("The output path has no parent directory.");
        Directory.CreateDirectory(directory);
        var relay = progress is null ? null : new ByteProgressRelay(progress);
        return await App.DeviceMonitor.RunRkdlAsync(device,
            session => RockchipOperations.ReadLbaRangeToFileAsync(session, partition.OffsetSectors,
                partition.SizeSectors, destinationPath, relay, cancellationToken),
            cancellationToken).ConfigureAwait(false);
    }

    /// <summary>
    /// Bridges the byte-oriented reporter this reader has always exposed onto the Rockchip operation progress
    /// entries, on the reporting thread. <para>把本读取器一直对外暴露的字节进度报告器接到 Rockchip 操作进度条目上，
    /// 在触发上报的线程上转发。</para>
    /// </summary>
    private sealed class ByteProgressRelay(IProgress<long> sink) : IProgress<RockchipProgress>
    {
        /// <inheritdoc/>
        public void Report(RockchipProgress value) => sink.Report(value.Completed);
    }
}