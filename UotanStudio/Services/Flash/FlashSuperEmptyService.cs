using System.Text;
using UotanStudio.Comm.Protocols.Fastboot;
using UotanStudio.Firmware.Formats.Lp;
using UotanStudio.Firmware.Formats.Sparse;
using UotanStudio.Services.Devices;

namespace UotanStudio.Services.Flash;

internal sealed record PreparedSuperEmpty(byte[] MetadataImage, long DeviceSize);

/// <summary>Applies a validated standalone super_empty metadata image in Fastbootd.
/// <para>在 Fastbootd 中应用已校验的独立 super_empty 元数据镜像。</para></summary>
public static class FlashSuperEmptyService
{
    /// <summary>Validates the complete standalone layout before opening any device session.
    /// <para>在打开任何设备会话之前校验完整的独立布局。</para></summary>
    /// <param name="imagePath">Path of the standalone super_empty image file. <para>独立 super_empty 镜像文件的路径。</para></param>
    /// <returns>The validated metadata bytes and required capacity. <para>已校验的元数据字节与所需容量。</para></returns>
    internal static PreparedSuperEmpty Prepare(string imagePath)
    {
        using var input = File.OpenRead(imagePath);
        LpMetadata metadata;
        try { metadata = MetadataReader.ReadFromImageStream(input); }
        catch (EndOfStreamException ex)
        {
            throw new InvalidDataException("The standalone empty Super metadata is truncated.", ex);
        }
        if (metadata.BlockDevices.Count != 1 || metadata.Extents.Count != 0 ||
            metadata.Partitions.Any(partition => partition.NumExtents != 0) ||
            Encoding.ASCII.GetString(metadata.BlockDevices[0].PartitionName).TrimEnd('\0') != "super" ||
            metadata.BlockDevices[0].Size is 0 or > long.MaxValue)
            throw new InvalidDataException("The file is not a standalone empty Super metadata image.");

        var geometry = MetadataWriter.SerializeGeometry(metadata.Geometry);
        var table = MetadataWriter.SerializeMetadata(metadata);
        if (input.Length != geometry.LongLength + table.LongLength)
            throw new InvalidDataException("The Super image contains data or is not a standalone empty image.");
        return new PreparedSuperEmpty([.. geometry, .. table], (long)metadata.BlockDevices[0].Size);
    }

    /// <summary>Checks the device mode and capacity before sending the validated metadata.
    /// <para>在发送已校验元数据之前检查设备模式与容量。</para></summary>
    /// <param name="session">An open Fastboot session. <para>已打开的 Fastboot 会话。</para></param>
    /// <param name="prepared">Validated metadata and required capacity. <para>已校验的元数据与所需容量。</para></param>
    /// <param name="ct">Cancellation around the update transfer. <para>环绕更新传输的取消令牌。</para></param>
    /// <param name="progress">Optional receiver of the cumulative downloaded bytes. <para>可选的已下载累计字节接收器。</para></param>
    internal static void Apply(FastbootSession session, PreparedSuperEmpty prepared, CancellationToken ct,
        IProgress<long>? progress = null)
    {
        ct.ThrowIfCancellationRequested();
        if (session.GetVariable("is-userspace", useCache: false) != "yes")
            throw new InvalidOperationException("Applying super_empty requires Fastbootd.");
        var deviceSize = session.GetPartitionSizeLong("super");
        if (deviceSize <= 0 || deviceSize != prepared.DeviceSize)
            throw new InvalidDataException("The device Super size does not match super_empty metadata.");
        ct.ThrowIfCancellationRequested();
        using var stream = new MemoryStream(prepared.MetadataImage, writable: false);
        session.UpdateSuper("super", stream, wipe: true, progress: progress, cancellationToken: ct).ThrowIfFailed();
    }

    /// <summary>Opens only the selected Fastboot target after file validation.
    /// <para>文件校验完成后仅打开所选 Fastboot 目标。</para></summary>
    /// <param name="device">The selected Fastboot device. <para>所选的 Fastboot 设备。</para></param>
    /// <param name="prepared">Validated metadata and required capacity. <para>已校验的元数据与所需容量。</para></param>
    /// <param name="ct">Cancellation for the whole wipe operation. <para>整个清除操作的取消令牌。</para></param>
    /// <param name="progress">Optional wipe progress reporter carrying the super metadata transfer. <para>可选的清除进度报告器，携带 super 元数据传输进度。</para></param>
    internal static Task WipeAsync(DetectedDevice device, PreparedSuperEmpty prepared, CancellationToken ct,
        IProgress<FlashProgress>? progress = null)
    {
        if (device.Protocol != DeviceProtocolKind.Fastboot)
            throw new ArgumentException("A Fastboot device is required.", nameof(device));
        return Task.Run(() =>
        {
            ct.ThrowIfCancellationRequested();
            var totalBytes = 0L;
            var status = FlashLogText.Format("Flash_Progress_Erasing", "super");
            progress?.Report(new FlashProgress("super", 0, status));
            App.DeviceMonitor.RunFastboot(device, session =>
            {
                if (session.GetVariable("is-userspace", useCache: false) == "yes")
                {
                    totalBytes = prepared.MetadataImage.Length;
                    Apply(session, prepared, ct, progress is null
                        ? null
                        : new SynchronousFlashProgress(written =>
                        {
                            progress.Report(new FlashProgress("super", Percent(written, totalBytes), status,
                                written, totalBytes));
                        }));
                }
                else
                {
                    ApplyBootloader(session, prepared, ct, progress is null
                        ? null
                        : new SynchronousFlashProgress(written =>
                        {
                            progress.Report(new FlashProgress("super", Percent(written, totalBytes), status,
                                written, totalBytes));
                        }),
                        length => totalBytes = length);
                }
            }, ct);
            progress?.Report(new FlashProgress("super", 100,
                FlashLogText.Format("Flash_Progress_EraseDone", "super"),
                totalBytes > 0 ? totalBytes : null, totalBytes > 0 ? totalBytes : null));
        }, ct);
    }

    /// <summary>Flashes the canonical physical empty Super image without expanding its data to disk.
    /// <para>刷写规范的物理空 Super 镜像，且不解压其数据到磁盘。</para></summary>
    /// <param name="session">An open bootloader-mode Fastboot session. <para>已打开的引导模式 Fastboot 会话。</para></param>
    /// <param name="prepared">Validated metadata and required capacity. <para>已校验的元数据与所需容量。</para></param>
    /// <param name="ct">Cancellation around every chunk flash. <para>环绕每块刷写的取消令牌。</para></param>
    /// <param name="progress">Optional receiver of the cumulative flashed bytes. <para>可选的已刷写累计字节接收器。</para></param>
    internal static void ApplyBootloader(FastbootSession session, PreparedSuperEmpty prepared, CancellationToken ct,
        IProgress<long>? progress = null)
        => ApplyBootloader(session, prepared, ct, progress, totalKnown: null);

    private static void ApplyBootloader(FastbootSession session, PreparedSuperEmpty prepared, CancellationToken ct,
        IProgress<long>? progress, Action<long>? totalKnown)
    {
        ct.ThrowIfCancellationRequested();
        if (session.GetVariable("is-userspace", useCache: false) == "yes")
            throw new InvalidOperationException("Physical Super flashing requires bootloader Fastboot.");
        if (session.GetPartitionSizeLong("super") != prepared.DeviceSize)
            throw new InvalidDataException("The device Super size does not match super_empty metadata.");

        using var sparse = FlashSuperEmptySparse.BuildModel(prepared, ct);
        var maxDownload = session.GetMaxDownloadSize();
        using var image = new UotanStudio.Firmware.Formats.Sparse.IO.SparseContainerReadStream(sparse);
        totalKnown?.Invoke(image.Length);
        if (image.Length <= maxDownload)
        {
            session.FlashPartition("super", image, image.Length, progress: progress,
                cancellationToken: ct, resolveSlot: false,
                options: FlashPartitionOptions.NoPreflight).ThrowIfFailed();
            return;
        }

        var sent = 0L;
        var chunkCount = 0;
        SparseImageConverter.ResparseModelToStreams(sparse, maxDownload,
            (chunk, length) =>
            {
                ct.ThrowIfCancellationRequested();
                var offset = sent;
                var chunkProgress = progress is null
                    ? null
                    : new SynchronousFlashProgress(written => progress.Report(offset + written));
                session.FlashPartition("super", chunk, length, progress: chunkProgress,
                    cancellationToken: ct, resolveSlot: false,
                    options: FlashPartitionOptions.NoPreflight).ThrowIfFailed();
                sent += length;
                chunkCount++;
            },
            cancellationToken: ct);
        if (chunkCount == 0) throw new InvalidDataException("Super image resparse produced no chunks.");
    }

    private static int Percent(long completed, long total) =>
        total > 0 ? (int)Math.Clamp(completed * 100L / total, 0, 100) : 0;
}