using System.Buffers.Binary;
using System.Security.Cryptography;
using System.Text;
using CommunityToolkit.Mvvm.Messaging;
using UotanStudio.Comm.Contracts;
using UotanStudio.Comm.Devices.Operations;
using UotanStudio.Comm.Protocols.Bootrom;
using UotanStudio.Comm.Protocols.Edl;
using UotanStudio.Comm.Protocols.Edl.FlashBundle;
using UotanStudio.Comm.Protocols.Edl.Programmer;
using UotanStudio.Comm.Protocols.Fastboot;
using UotanStudio.Firmware.Formats.Gpt;
using UotanStudio.Hash.Crc32Ieee;
using UotanStudio.Messages;
using UotanStudio.Services.Devices;

namespace UotanStudio.Services.Flash;

/// <summary>
/// Flashing service that writes an image to a device partition over the Fastboot, EDL, RKDL and ADB
/// protocol paths and reports progress for each phase.
/// <para>刷写服务：按 Fastboot、EDL、RKDL 与 ADB 协议路径把镜像写入设备分区，并上报各阶段进度。</para>
/// </summary>
public sealed class FlashService : IFlashService
{
    /// <summary>The default singleton instance. <para>默认单例实例。</para></summary>
    /// <value>The shared instance the static entry points delegate to. <para>静态入口委托使用的共享实例。</para></value>
    public static FlashService Default { get; } = new();

    private FlashService() { }

    /// <summary>
    /// Flashes an image to a device partition over the protocol the device reports; a failure is
    /// captured and returned as a failure result.
    /// <para>按设备所上报的协议把镜像刷写到分区；失败会被捕获并作为失败结果返回。</para>
    /// </summary>
    /// <param name="device">The target device whose protocol selects the flash path. <para>决定刷写路径的目标设备。</para></param>
    /// <param name="partition">The target partition name. <para>目标分区名。</para></param>
    /// <param name="imagePath">Full path of the image file to flash. <para>待刷写镜像文件的完整路径。</para></param>
    /// <param name="progress">Optional flash progress reporter. <para>可选的刷写进度报告器。</para></param>
    /// <param name="ct">Cancellation token. <para>取消令牌。</para></param>
    /// <returns>The flash result describing success or failure. <para>描述成功或失败的刷写结果。</para></returns>
    public async Task<FlashResult> FlashImageAsync(
        DeviceTarget device, string partition, string imagePath,
        IProgress<FlashProgress>? progress, CancellationToken ct)
    {
        try
        {
            ArgumentNullException.ThrowIfNull(device);
            if (string.IsNullOrWhiteSpace(partition))
            {
                throw new ArgumentException("Partition must not be empty.", nameof(partition));
            }

            if (string.IsNullOrWhiteSpace(imagePath))
            {
                throw new ArgumentException("Image path must not be empty.", nameof(imagePath));
            }

            return !File.Exists(imagePath)
                ? throw new FileNotFoundException($"Image file not found: {imagePath}", imagePath)
                : device.Protocol switch
                {
                    DeviceProtocolKind.Fastboot => await FlashFastbootAsync(device, partition, imagePath, progress, ct).ConfigureAwait(false),
                    DeviceProtocolKind.Edl => await FlashEdlAsync(device, partition, imagePath, progress, ct).ConfigureAwait(false),
                    DeviceProtocolKind.Rkdl => await FlashRkdlAsync(device, partition, imagePath, progress, ct).ConfigureAwait(false),
                    DeviceProtocolKind.Adb => await FlashAdbAsync(device, partition, imagePath, progress, ct).ConfigureAwait(false),
                    _ => new FlashResult
                    {
                        Success = false,
                        Summary = FlashLogText.Format("Flash_Service_UnsupportedFlashProtocol", device.Mode)
                    }
                };
        }
        catch (OperationCanceledException)
        {
            return new FlashResult { Success = false, Summary = FlashLogText.Get("Flash_Service_Canceled") };
        }
        catch (Exception ex)
        {
            LogService.Instance.Write(LogLevel.Error, "FlashService", $"Flash {partition} failed: {ex.Message}");
            return new FlashResult { Success = false, Summary = ex.Message };
        }
    }

    /// <summary>
    /// Erases a single partition (fastboot protocol only): opens a session via
    /// <see cref="DeviceMonitorService"/> and executes <c>erase &lt;partition&gt;</c>. Non-fastboot
    /// devices yield a failure result.
    /// <para>擦除单个分区（仅 fastboot 协议）：经 <see cref="DeviceMonitorService"/> 打开会话并执行
    /// <c>erase &lt;partition&gt;</c>。非 fastboot 设备返回失败结果。</para>
    /// </summary>
    /// <param name="device">The target device. <para>目标设备。</para></param>
    /// <param name="partition">The partition name to erase. <para>要擦除的分区名。</para></param>
    /// <param name="progress">Optional erase progress reporter. <para>可选的擦除进度报告器。</para></param>
    /// <param name="ct">Cancellation token. <para>取消令牌。</para></param>
    /// <returns>The erase result. <para>擦除结果。</para></returns>
    public async Task<FlashResult> ErasePartitionAsync(
        DeviceTarget device, string partition, IProgress<FlashProgress>? progress, CancellationToken ct)
    {
        try
        {
            ArgumentNullException.ThrowIfNull(device);
            if (string.IsNullOrWhiteSpace(partition))
            {
                throw new ArgumentException("Partition must not be empty.", nameof(partition));
            }

            if (device.Protocol == DeviceProtocolKind.Edl)
            {
                return await EdlGptPartitionService.EraseAsync(device, partition, progress, ct).ConfigureAwait(false);
            }

            if (device.Protocol != DeviceProtocolKind.Fastboot)
            {
                return new FlashResult { Success = false, Summary = FlashLogText.Get("Flash_Service_EraseFastbootOnly") };
            }

            Report(progress, partition, 0, FlashLogText.Get("Flash_Progress_FastbootOpening"));
            return await Task.Run(() => App.DeviceMonitor.RunFastboot(device.Endpoint, session =>
            {
                ct.ThrowIfCancellationRequested();
                Report(progress, partition, 30, FlashLogText.Format("Flash_Progress_Erasing", partition));
                var response = session.ErasePartition(partition);
                response.ThrowIfFailed();
                Report(progress, partition, 100, FlashLogText.Format("Flash_Progress_EraseDone", partition));
                return new FlashResult
                {
                    Success = true,
                    Summary = FlashLogText.Format("Flash_Result_ErasedViaFastboot", partition)
                };
            }, ct)).ConfigureAwait(false);
        }
        catch (OperationCanceledException)
        {
            return new FlashResult { Success = false, Summary = FlashLogText.Get("Flash_Service_Canceled") };
        }
        catch (Exception ex)
        {
            LogService.Instance.Write(LogLevel.Error, "FlashService", $"Erase {partition} failed: {ex.Message}");
            return new FlashResult { Success = false, Summary = ex.Message };
        }
    }

    /// <summary>
    /// Erases every partition on the device (fastboot protocol only): enumerates the partitions
    /// reported by <c>getvar:all</c> and erases each in turn with cumulative progress.
    /// <para>擦除设备上的全部分区（仅 fastboot 协议）：枚举 <c>getvar:all</c> 上报的分区，逐个擦除并汇报累计进度。</para>
    /// </summary>
    /// <param name="device">The target device. <para>目标设备。</para></param>
    /// <param name="progress">Optional erase progress reporter. <para>可选的擦除进度报告器。</para></param>
    /// <param name="ct">Cancellation token. <para>取消令牌。</para></param>
    /// <returns>The erase result. <para>擦除结果。</para></returns>
    public async Task<FlashResult> EraseAllAsync(
        DeviceTarget device, IProgress<FlashProgress>? progress, CancellationToken ct)
    {
        try
        {
            ArgumentNullException.ThrowIfNull(device);

            if (device.Protocol != DeviceProtocolKind.Fastboot)
            {
                return new FlashResult { Success = false, Summary = FlashLogText.Get("Flash_Service_EraseAllFastbootOnly") };
            }

            Report(progress, null, 0, FlashLogText.Get("Flash_Progress_FastbootOpening"));
            return await Task.Run(() => App.DeviceMonitor.RunFastboot(device.Endpoint, session =>
            {
                var partitions = EnumeratePartitions(session);
                if (partitions.Count == 0)
                {
                    throw new InvalidOperationException(
                        FlashLogText.Get("Flash_Exception_NoPartitions"));
                }

                var erased = 0;
                foreach (var partition in partitions)
                {
                    ct.ThrowIfCancellationRequested();
                    Report(progress, partition, (int)(erased * 100L / partitions.Count),
                        FlashLogText.Format("Flash_Progress_Erasing", partition));
                    var response = session.ErasePartition(partition);
                    response.ThrowIfFailed();
                    erased++;
                }

                Report(progress, null, 100, FlashLogText.Get("Flash_Progress_EraseAllDone"));
                return new FlashResult
                {
                    Success = true,
                    Summary = FlashLogText.Format("Flash_Result_EraseAll", erased)
                };
            }, ct)).ConfigureAwait(false);
        }
        catch (OperationCanceledException)
        {
            return new FlashResult { Success = false, Summary = FlashLogText.Get("Flash_Service_Canceled") };
        }
        catch (Exception ex)
        {
            LogService.Instance.Write(LogLevel.Error, "FlashService", $"Erase-all failed: {ex.Message}");
            return new FlashResult { Success = false, Summary = ex.Message };
        }
    }

    /// <summary>
    /// Pushes an OTA package to the device in recovery sideload mode via ADB: it reboots into
    /// sideload, waits for the device to reappear, then streams the package to the sideload node.
    /// <para>通过 ADB 把 OTA 包推送到 recovery sideload 模式：先重启进入 sideload 并等待设备重新出现，
    /// 再把包流式推送到 sideload 设备节点。</para>
    /// </summary>
    /// <param name="device">The target device. <para>目标设备。</para></param>
    /// <param name="otaPackagePath">Full path of the OTA (zip) package. <para>OTA 镜像（zip）完整路径。</para></param>
    /// <param name="progress">Optional push progress reporter. <para>可选的推送进度报告器。</para></param>
    /// <param name="ct">Cancellation token. <para>取消令牌。</para></param>
    /// <returns>The sideload result. <para>侧载结果。</para></returns>
    public async Task<FlashResult> FlashSideloadAsync(
        DeviceTarget device, string otaPackagePath, IProgress<FlashProgress>? progress, CancellationToken ct)
    {
        try
        {
            ArgumentNullException.ThrowIfNull(device);
            if (string.IsNullOrWhiteSpace(otaPackagePath))
            {
                throw new ArgumentException("OTA package path must not be empty.", nameof(otaPackagePath));
            }

            if (!File.Exists(otaPackagePath))
            {
                throw new FileNotFoundException(FlashLogText.Format("Flash_Exception_OtaMissing", otaPackagePath), otaPackagePath);
            }

            Report(progress, "sideload", 0, FlashLogText.Get("Flash_Progress_AdbOpening"));
            return await App.DeviceMonitor.RunAdbAsync(device.Endpoint, async adb =>
            {
                await RunMappedAsync(
                    () => FlashServiceOperations.SideloadAsync(adb, otaPackagePath,
                        ProgressRelay(progress, Path.GetFileName(otaPackagePath)), ct),
                    "sideload", null).ConfigureAwait(false);
                return new FlashResult
                {
                    Success = true,
                    Summary = FlashLogText.Format("Flash_Result_Sideloaded", Path.GetFileName(otaPackagePath))
                };
            }, ct).ConfigureAwait(false);
        }
        catch (OperationCanceledException)
        {
            return new FlashResult { Success = false, Summary = FlashLogText.Get("Flash_Service_Canceled") };
        }
        catch (Exception ex)
        {
            LogService.Instance.Write(LogLevel.Error, "FlashService", $"Sideload {Path.GetFileName(otaPackagePath)} failed: {ex.Message}");
            return new FlashResult { Success = false, Summary = ex.Message };
        }
    }

    /// <summary>
    /// Queries a device property: <c>getvar &lt;name&gt;</c> (<see cref="FastbootSession.GetVariable"/>)
    /// on fastboot, <c>getprop &lt;name&gt;</c> (GetProp on <see cref="IAdbDeviceSession.CreateDeviceServices"/>)
    /// on ADB; the value is placed into <see cref="FlashResult.Summary"/> as <c>name=value</c>.
    /// <para>查询设备属性：fastboot 走 <c>getvar &lt;name&gt;</c>（<see cref="FastbootSession.GetVariable"/>），
    /// ADB 走 <c>getprop &lt;name&gt;</c>（<see cref="IAdbDeviceSession.CreateDeviceServices"/> 的 GetProp），
    /// 结果以 <c>name=value</c> 形式放入 <see cref="FlashResult.Summary"/>。</para>
    /// </summary>
    /// <param name="device">The target device. <para>目标设备。</para></param>
    /// <param name="propertyName">The property/variable name. <para>属性/变量名。</para></param>
    /// <param name="ct">Cancellation token. <para>取消令牌。</para></param>
    /// <returns>The query result whose summary holds the <c>name=value</c> pair. <para>摘要中给出 name=value 的查询结果。</para></returns>
    public async Task<FlashResult> GetDevicePropertyAsync(
        DeviceTarget device, string propertyName, CancellationToken ct)
    {
        try
        {
            ArgumentNullException.ThrowIfNull(device);
            if (string.IsNullOrWhiteSpace(propertyName))
            {
                throw new ArgumentException("Property name must not be empty.", nameof(propertyName));
            }

            if (device.Protocol == DeviceProtocolKind.Hdc)
            {
                var value = await App.DeviceMonitor
                    .HdcPropertyAsync(device.Endpoint, propertyName, ct).ConfigureAwait(false);
                return new FlashResult { Success = true, Summary = $"{propertyName}={value}" };
            }

            return await Task.Run(() =>
            {
                if (device.Protocol == DeviceProtocolKind.Fastboot)
                {
                    Report(null, "fastboot", 0, FlashLogText.Format("Flash_Progress_QueryFastboot", propertyName));
                    var fbValue = App.DeviceMonitor.RunFastboot(device.Endpoint,
                        fastboot => fastboot.GetVariable(propertyName, useCache: false), ct);
                    Report(null, "fastboot", 100, FlashLogText.Format("Flash_Progress_FastbootVariable", propertyName, fbValue));
                    return new FlashResult { Success = true, Summary = $"{propertyName}={fbValue}" };
                }

                if (device.Protocol == DeviceProtocolKind.Adb)
                {
                    Report(null, "adb", 0, FlashLogText.Format("Flash_Progress_QueryProperty", propertyName));
                    var value = App.DeviceMonitor.RunAdb(device.Endpoint,
                        adb => adb.CreateDeviceServices().GetProp(propertyName), ct);
                    Report(null, "adb", 100, FlashLogText.Format("Flash_Progress_Property", propertyName, value));
                    return new FlashResult { Success = true, Summary = $"{propertyName}={value}" };
                }

                return new FlashResult { Success = false, Summary = FlashLogText.Get("Flash_Service_PropertyProtocol") };
            }, ct).ConfigureAwait(false);
        }
        catch (OperationCanceledException)
        {
            return new FlashResult { Success = false, Summary = FlashLogText.Get("Flash_Service_Canceled") };
        }
        catch (Exception ex)
        {
            LogService.Instance.Write(LogLevel.Error, "FlashService", $"Get property '{propertyName}' failed: {ex.Message}");
            return new FlashResult { Success = false, Summary = ex.Message };
        }
    }

    /// <summary>
    /// Enumerates the partition names reported by a fastboot device: parses the
    /// <c>partition-type:</c> / <c>partition-size:</c> prefixed variable keys from
    /// <c>getvar:all</c>, deduplicated.
    /// <para>枚举 fastboot 设备上报的分区名：解析 <c>getvar:all</c> 中 <c>partition-type:</c> /
    /// <c>partition-size:</c> 前缀的变量键，去重后返回。</para>
    /// </summary>
    /// <param name="session">An open fastboot session. <para>已打开的 fastboot 会话。</para></param>
    /// <returns>The deduplicated partition names. <para>去重后的分区名列表。</para></returns>
    private static List<string> EnumeratePartitions(FastbootSession session)
    {
        var names = new HashSet<string>(StringComparer.OrdinalIgnoreCase);
        var variables = session.GetAllVariables();
        foreach (var key in variables.Keys)
        {
            if (key.StartsWith(FastbootConstants.VarPartitionTypePrefix, StringComparison.OrdinalIgnoreCase))
            {
                var name = key[FastbootConstants.VarPartitionTypePrefix.Length..];
                if (!string.IsNullOrWhiteSpace(name))
                {
                    names.Add(name);
                }
            }
            else if (key.StartsWith(FastbootConstants.VarPartitionSizePrefix, StringComparison.OrdinalIgnoreCase))
            {
                var name = key[FastbootConstants.VarPartitionSizePrefix.Length..];
                if (!string.IsNullOrWhiteSpace(name))
                {
                    names.Add(name);
                }
            }
        }

        return [.. names];
    }

    /// <summary>
    /// Fastboot path: opens a session via <see cref="DeviceMonitorService"/> and executes
    /// <c>flash &lt;partition&gt; &lt;image&gt;</c>, reporting progress per chunk.
    /// <para>Fastboot 路径：经 <see cref="DeviceMonitorService"/> 打开会话并执行
    /// <c>flash &lt;partition&gt; &lt;image&gt;</c>，逐块上报进度。</para>
    /// </summary>
    /// <param name="device">The target fastboot device. <para>目标 fastboot 设备。</para></param>
    /// <param name="partition">The target partition name. <para>目标分区名。</para></param>
    /// <param name="imagePath">Full path of the image file. <para>镜像文件完整路径。</para></param>
    /// <param name="progress">Optional flash progress reporter. <para>可选的刷写进度报告器。</para></param>
    /// <param name="ct">Cancellation token. <para>取消令牌。</para></param>
    /// <returns>The flash result. <para>刷写结果。</para></returns>
    private static async Task<FlashResult> FlashFastbootAsync(
        DeviceTarget device, string partition, string imagePath,
        IProgress<FlashProgress>? progress, CancellationToken ct)
    {
        Report(progress, partition, 0, FlashLogText.Get("Flash_Progress_FastbootOpening"));
        return await Task.Run(() => App.DeviceMonitor.RunFastboot(device.Endpoint, session =>
        {
            var target = PrepareFlashTarget(session, partition, GetImageLogicalSize(imagePath), progress);
            var summary = FlashImageChunked(session, target, imagePath, progress, ct);
            Report(progress, target, 100, FlashLogText.Get("Flash_Progress_FlashDone"));
            return new FlashResult { Success = true, Summary = summary };
        }, ct)).ConfigureAwait(false);
    }

    /// <summary>
    /// Resolves the flash target slot and prepares a logical partition by resizing it to the
    /// image's logical size so the download accepts an oversized image. Physical partitions are
    /// left untouched.
    /// <para>解析刷写目标槽位，并在目标为逻辑分区时把它调整为镜像的逻辑尺寸，使下载接受更大的镜像。</para>
    /// </summary>
    /// <param name="session">A connected fastboot session. <para>已连接的 fastboot 会话。</para></param>
    /// <param name="partition">The target partition name, which may lack a slot suffix. <para>目标分区名，可能尚未带槽位后缀。</para></param>
    /// <param name="imageSize">The image's logical size in bytes. <para>镜像的逻辑尺寸（字节）。</para></param>
    /// <param name="progress">Optional flash progress reporter. <para>可选的刷写进度报告器。</para></param>
    /// <returns>The slot-resolved name for the following <c>flash:</c>. <para>后续 <c>flash:</c> 使用的槽位解析后分区名。</para></returns>
    public static string PrepareFlashTarget(
        FastbootSession session, string partition, long imageSize, IProgress<FlashProgress>? progress)
    {
        ArgumentNullException.ThrowIfNull(session);
        if (string.IsNullOrWhiteSpace(partition))
        {
            throw new ArgumentException("Partition must not be empty.", nameof(partition));
        }

        var target = session.ResolvePartition(partition);
        if (!session.IsLogical(target))
        {
            return target;
        }

        if (imageSize <= 0)
        {
            LogService.Instance.Write(LogLevel.Warn, "FlashService",
                FlashLogText.Format("Flash_Exception_LogicalSizeUnknown", target));
            return target;
        }

        Report(progress, target, 1, FlashLogText.Format("Flash_Progress_ResizingLogical", target, imageSize));
        var response = session.ResizeLogicalPartition(target, imageSize);
        if (!response.IsSuccess)
        {
            LogService.Instance.Write(LogLevel.Warn, "FlashService",
                FlashLogText.Format("Flash_Log_ResizeFailed", target, imageSize, response.Info));
        }

        return target;
    }

    /// <summary>
    /// Gets the image's logical size: the expanded size declared by a sparse header
    /// (<c>total_blks × blk_sz</c>) or the file length of a raw image. Logical partition sizing
    /// uses this expanded size.
    /// <para>获取镜像的逻辑尺寸：稀疏镜像取头部声明的展开大小（<c>total_blks × blk_sz</c>），
    /// 原始镜像取文件长度。逻辑分区调整使用该展开尺寸。</para>
    /// </summary>
    /// <param name="imagePath">Full path of the image file. <para>镜像文件完整路径。</para></param>
    /// <returns>The image's logical size in bytes. <para>镜像逻辑尺寸（字节）。</para></returns>
    public static long GetImageLogicalSize(string imagePath)
    {
        ArgumentException.ThrowIfNullOrEmpty(imagePath);
        try
        {
            var header = UotanStudio.Firmware.Formats.Sparse.IO.SparseReader.PeekHeader(imagePath);
            if (header.IsValid())
            {
                return checked((long)header.TotalBlocks * header.BlockSize);
            }
        }
        catch (IOException)
        {
        }

        return new FileInfo(imagePath).Length;
    }

    /// <summary>
    /// Flashes an image honoring the fastboot download limit, sending it in a single download or
    /// streaming sparse chunks sequentially with bounded memory and no temporary chunk files.
    /// <para>按 fastboot 下载上限刷写镜像：一次性上传，或以有界内存流式顺序发送稀疏分片，不产生任何临时分片文件。</para>
    /// </summary>
    /// <param name="session">An open fastboot session. <para>已打开的 fastboot 会话。</para></param>
    /// <param name="partition">The slot-resolved target partition. <para>已解析槽位的目标分区。</para></param>
    /// <param name="imagePath">Full path of the image file. <para>镜像文件完整路径。</para></param>
    /// <param name="progress">Optional flash progress reporter. <para>可选的刷写进度报告器。</para></param>
    /// <param name="ct">Cancellation token. <para>取消令牌。</para></param>
    /// <returns>A summary line describing the bytes flashed. <para>描述已刷写字节数的摘要文本。</para></returns>
    internal static string FlashImageChunked(
        FastbootSession session, string partition, string imagePath,
        IProgress<FlashProgress>? progress, CancellationToken ct)
    {
        var maxDownloadSize = session.GetMaxDownloadSize();
        var imageLength = new FileInfo(imagePath).Length;

        static bool IsSparseImage(string path)
        {
            using var fs = File.OpenRead(path);
            Span<byte> header = stackalloc byte[4];
            return fs.Read(header) == 4 && System.Buffers.Binary.BinaryPrimitives.ReadUInt32LittleEndian(header) == UotanStudio.Firmware.Formats.Sparse.SparseFormat.SparseHeaderMagic;
        }

        if (imageLength <= maxDownloadSize)
        {
            using var image = File.OpenRead(imagePath);
            Report(progress, partition, 5, FlashLogText.Get("Flash_Progress_Uploading"));
            var byteProgress = new SynchronousFlashProgress(written =>
                Report(progress, partition, imageLength > 0 ? (int)Math.Min(100, written * 100L / imageLength) : 0,
                    FlashLogText.Get("Flash_Progress_Uploading")));
            var response = session.FlashPartition(partition, image, imageLength, byteProgress, ct, resolveSlot: false,
                options: FlashPartitionOptions.PreparedTarget);
            response.ThrowIfFailed();
            return FlashLogText.Format("Flash_Result_FlashedViaFastboot", partition, imageLength);
        }

        using var sparseFile = IsSparseImage(imagePath)
            ? UotanStudio.Firmware.Formats.Sparse.IO.SparseReader.FromImageFile(imagePath)
            : UotanStudio.Firmware.Formats.Sparse.SparseImageConverter.BuildSparseModelFromRawFile(imagePath, cancellationToken: ct);

        Report(progress, partition, 4, FlashLogText.Get("Flash_Progress_SplittingSparse"));
        var totalChunks = 0;
        var totalBytes = 0L;
        var bytesDone = 0L;
        var chunkCount = 0;
        UotanStudio.Firmware.Formats.Sparse.SparseImageConverter.ResparseModelToStreams(
            sparseFile, maxDownloadSize,
            (chunkStream, chunkLength) =>
            {
                ct.ThrowIfCancellationRequested();
                var chunkBase = bytesDone;
                var index = chunkCount;
                var chunkProgress = new SynchronousFlashProgress(written =>
                    Report(progress, partition,
                        totalBytes > 0 ? (int)Math.Min(100, (chunkBase + written) * 100L / totalBytes) : 0,
                        FlashLogText.Format("Flash_Progress_UploadingChunk", index + 1, totalChunks)));
                var chunkResponse = session.FlashPartition(partition, chunkStream, chunkLength, chunkProgress, ct,
                    resolveSlot: false, options: FlashPartitionOptions.PreparedSparseChunks);
                chunkResponse.ThrowIfFailed();
                bytesDone += chunkLength;
                chunkCount++;
            },
            onPlan: (count, bytes) => { totalChunks = count; totalBytes = bytes; },
            ct);

        return FlashLogText.Format("Flash_Result_FlashedSparseChunks", partition, totalBytes, chunkCount);
    }

    /// <summary>
    /// EDL path: matches the partition in the image directory's rawprogram manifest and programs
    /// that single entry, locating it through the device partition table when no manifest is
    /// present.
    /// <para>EDL 路径：在镜像目录的 rawprogram 清单中匹配分区并单发编程该条目；没有清单时改用设备分区表定位。</para>
    /// </summary>
    /// <param name="device">The target EDL device. <para>目标 EDL 设备。</para></param>
    /// <param name="partition">The target partition name. <para>目标分区名。</para></param>
    /// <param name="imagePath">Full path of the image file. <para>镜像文件完整路径。</para></param>
    /// <param name="progress">Optional flash progress reporter. <para>可选的刷写进度报告器。</para></param>
    /// <param name="ct">Cancellation token. <para>取消令牌。</para></param>
    /// <returns>The flash result. <para>刷写结果。</para></returns>
    private static async Task<FlashResult> FlashEdlAsync(
        DeviceTarget device, string partition, string imagePath,
        IProgress<FlashProgress>? progress, CancellationToken ct)
    {
        Report(progress, partition, 0, FlashLogText.Get("Flash_Progress_EdlLookingBundle"));
        var imageDir = Path.GetDirectoryName(Path.GetFullPath(imagePath)) ?? string.Empty;
        var rawProgramPath = Directory.EnumerateFiles(imageDir, "rawprogram*.xml", SearchOption.TopDirectoryOnly).FirstOrDefault();
        if (rawProgramPath is null)
        {
            Report(progress, partition, 0, FlashLogText.Get("Flash_Progress_EdlNoRawprogram"));
            return await EdlGptPartitionService.FlashAsync(device, partition, imagePath, verify: false, progress, ct)
                .ConfigureAwait(false);
        }

        var entries = RawProgramParser.ParseAll([rawProgramPath], imageDir);
        var target = FindEdlTarget(entries, partition, imagePath);
        if (target is null)
        {
            Report(progress, partition, 0, FlashLogText.Format("Flash_Progress_EdlPartitionMissing", partition));
            return new FlashResult
            {
                Success = false,
                Summary = FlashLogText.Format("Flash_Progress_EdlPartitionMissing", partition)
            };
        }

        return await App.DeviceMonitor.RunEdlAsync(device.Endpoint, async edl =>
        {
            var outcome = await RunMappedResultAsync(
                () => FlashServiceOperations.FlashPartitionAsync(edl, target, imageDir, ProgressRelay(progress), ct),
                DisplayNameOf(target), null).ConfigureAwait(false);
            return ComposeEdlResult(target, outcome);
        }, ct).ConfigureAwait(false);
    }

    /// <summary>
    /// EDL single-partition flash: initializes the session and flashes a single rawprogram
    /// entry with one Firehose program.
    /// <para>EDL 单分区直刷：确保会话初始化后把单个 rawprogram 条目经 Firehose program
    /// 单发刷写。</para>
    /// </summary>
    /// <param name="session">The EDL session, initialized on demand. <para>已（或尚未）初始化的 EDL 会话。</para></param>
    /// <param name="entry">The target rawprogram entry. <para>目标 rawprogram 条目。</para></param>
    /// <param name="imageDir">The image file directory. <para>镜像文件所在目录。</para></param>
    /// <param name="progress">Optional flash progress reporter. <para>可选的刷写进度报告器。</para></param>
    /// <param name="ct">Cancellation token. <para>取消令牌。</para></param>
    /// <param name="chunkProgress">Optional per-chunk reporter of the Firehose program transfer. <para>可选的 Firehose program 逐块进度回调。</para></param>
    /// <returns>The flash result. <para>刷写结果。</para></returns>
    public async Task<FlashResult> FlashEdlPartitionAsync(
        EdlSession session, RawProgramEntry entry, string imageDir,
        IProgress<FlashProgress>? progress, CancellationToken ct,
        Action<EdlProgramChunkProgress>? chunkProgress = null)
        => await FlashEdlPartitionAsync(session, entry, imageDir, null, progress, ct,
            chunkProgress: chunkProgress).ConfigureAwait(false);

    /// <summary>
    /// Uploads a package-supplied Firehose programmer before programming a manifest entry.
    /// <para>编程清单条目前先上传包内自带的 Firehose programmer。</para>
    /// </summary>
    /// <param name="session">The EDL session, initialized on demand. <para>按需初始化的 EDL 会话。</para></param>
    /// <param name="entry">The target rawprogram entry. <para>目标 rawprogram 条目。</para></param>
    /// <param name="imageDir">The image file directory. <para>镜像文件所在目录。</para></param>
    /// <param name="programmerPath">Path of the Firehose programmer, or null to skip the upload. <para>Firehose programmer 路径，为 null 时跳过上传。</para></param>
    /// <param name="progress">Optional flash progress reporter. <para>可选的刷写进度报告器。</para></param>
    /// <param name="ct">Cancellation token. <para>取消令牌。</para></param>
    /// <param name="chunkProgress">Optional per-chunk reporter of the Firehose program transfer. <para>可选的 Firehose program 逐块进度回调。</para></param>
    /// <returns>The flash result. <para>刷写结果。</para></returns>
    public async Task<FlashResult> FlashEdlPartitionAsync(
        EdlSession session, RawProgramEntry entry, string imageDir, string? programmerPath,
        IProgress<FlashProgress>? progress, CancellationToken ct,
        Action<EdlProgramChunkProgress>? chunkProgress = null)
        => await FlashEdlPartitionAsync(session, entry, imageDir, programmerPath, progress, ct, verify: false,
            chunkProgress: chunkProgress).ConfigureAwait(false);

    /// <summary>Uploads a package-supplied Firehose programmer before programming a manifest entry, with an optional read-back verification after a successful write.
    /// <para>上传包内 Firehose programmer（可选）后编程清单条目，并可在写入成功后执行回读校验。</para></summary>
    /// <param name="session">The EDL session, initialized on demand.<para>按需初始化的 EDL 会话。</para></param>
    /// <param name="entry">The target rawprogram entry.<para>目标 rawprogram 条目。</para></param>
    /// <param name="imageDir">The image file directory.<para>镜像文件所在目录。</para></param>
    /// <param name="programmerPath">Path of the Firehose programmer, or null to skip the upload.
    /// <para>Firehose programmer 路径，为 null 时跳过上传。</para></param>
    /// <param name="progress">Optional flash progress reporter.<para>可选的刷写进度报告器。</para></param>
    /// <param name="ct">Cancellation token.<para>取消令牌。</para></param>
    /// <param name="verify">Whether to read the programmed range back and compare it with the source file.
    /// <para>是否回读已编程范围并与源文件比对。</para></param>
    /// <param name="initialization">Options governing session initialization, or null for the defaults.
    /// <para>控制会话初始化的选项，为 null 时使用默认值。</para></param>
    /// <param name="chunkProgress">Optional per-chunk reporter of the Firehose program transfer.
    /// <para>可选的 Firehose program 逐块进度回调。</para></param>
    /// <returns>The flash result.<para>刷写结果。</para></returns>
    public async Task<FlashResult> FlashEdlPartitionAsync(
        EdlSession session, RawProgramEntry entry, string imageDir, string? programmerPath,
        IProgress<FlashProgress>? progress, CancellationToken ct, bool verify,
        EdlInitializationOptions? initialization = null,
        Action<EdlProgramChunkProgress>? chunkProgress = null)
    {
        ArgumentNullException.ThrowIfNull(session);
        if (programmerPath is not null && !File.Exists(programmerPath))
        {
            throw new FileNotFoundException("Firehose programmer is missing.", programmerPath);
        }
        await EdlMaintenanceOperations.InitializeSessionAsync(session, programmerPath, initialization, null, ct).ConfigureAwait(false);
        var firehose = session.Firehose
            ?? throw new InvalidOperationException(FlashLogText.Get("Flash_Exception_NoFirehose"));
        return await FlashEdlPartitionAsync(firehose, entry, imageDir, progress, ct, verify, chunkProgress)
            .ConfigureAwait(false);
    }

    /// <summary>Uploads the supplied programmer image set before programming a manifest entry, with an optional
    /// read-back verification after a successful write; the set may be a multi-image mapping inferred in memory
    /// when a folder carries no vendor manifest.
    /// <para>上传所给的 programmer 镜像集合后编程清单条目，并可在写入成功后执行回读校验；该集合可以是目录没有
    /// 厂商清单时在内存推断出的多镜像映射。</para></summary>
    /// <param name="session">The EDL session, initialized on demand.<para>按需初始化的 EDL 会话。</para></param>
    /// <param name="entry">The target rawprogram entry.<para>目标 rawprogram 条目。</para></param>
    /// <param name="imageDir">The image file directory.<para>镜像文件所在目录。</para></param>
    /// <param name="programmerImages">The validated programmer image set to upload, or null to skip the upload.
    /// <para>要上传的已校验 programmer 镜像集合，为 null 时跳过上传。</para></param>
    /// <param name="progress">Optional flash progress reporter.<para>可选的刷写进度报告器。</para></param>
    /// <param name="ct">Cancellation token.<para>取消令牌。</para></param>
    /// <param name="verify">Whether to read the programmed range back and compare it with the source file.
    /// <para>是否回读已编程范围并与源文件比对。</para></param>
    /// <param name="initialization">Options governing session initialization, or null for the defaults.
    /// <para>控制会话初始化的选项，为 null 时使用默认值。</para></param>
    /// <param name="chunkProgress">Optional per-chunk reporter of the Firehose program transfer.
    /// <para>可选的 Firehose program 逐块进度回调。</para></param>
    /// <returns>The flash result.<para>刷写结果。</para></returns>
    public async Task<FlashResult> FlashEdlPartitionAsync(
        EdlSession session, RawProgramEntry entry, string imageDir, EdlProgrammerImageSet? programmerImages,
        IProgress<FlashProgress>? progress, CancellationToken ct, bool verify,
        EdlInitializationOptions? initialization = null,
        Action<EdlProgramChunkProgress>? chunkProgress = null)
    {
        ArgumentNullException.ThrowIfNull(session);
        await EdlMaintenanceOperations.InitializeSessionAsync(session, null, initialization, programmerImages, ct)
            .ConfigureAwait(false);
        var firehose = session.Firehose
            ?? throw new InvalidOperationException(FlashLogText.Get("Flash_Exception_NoFirehose"));
        return await FlashEdlPartitionAsync(firehose, entry, imageDir, progress, ct, verify, chunkProgress)
            .ConfigureAwait(false);
    }

    /// <summary>
    /// EDL single-partition flash core: issues a single Firehose program directly against
    /// a <see cref="FirehoseProtocol"/> without a session or Sahara stage.
    /// <para>EDL 单分区直刷核心：不经过会话与 Sahara 阶段，直接对 Firehose 协议实例单发一条 program 命令。</para>
    /// </summary>
    /// <param name="firehose">A configured Firehose protocol instance. <para>已配置的 Firehose 协议实例。</para></param>
    /// <param name="entry">The target rawprogram entry. <para>目标 rawprogram 条目。</para></param>
    /// <param name="imageDir">The image file directory. <para>镜像文件所在目录。</para></param>
    /// <param name="progress">Optional flash progress reporter. <para>可选的刷写进度报告器。</para></param>
    /// <param name="ct">Cancellation token. <para>取消令牌。</para></param>
    /// <param name="chunkProgress">Optional per-chunk reporter of the Firehose program transfer. <para>可选的 Firehose program 逐块进度回调。</para></param>
    /// <returns>The flash result. <para>刷写结果。</para></returns>
    public async Task<FlashResult> FlashEdlPartitionAsync(
        FirehoseProtocol firehose, RawProgramEntry entry, string imageDir,
        IProgress<FlashProgress>? progress, CancellationToken ct,
        Action<EdlProgramChunkProgress>? chunkProgress = null)
        => await FlashEdlPartitionAsync(firehose, entry, imageDir, progress, ct, verify: false,
            chunkProgress: chunkProgress).ConfigureAwait(false);

    /// <summary>
    /// EDL single-partition flash core with an optional read-back gate: programs one Firehose range
    /// and skips verification with a note when a byte-for-byte comparison has no well-defined basis.
    /// <para>带可选回读门的 EDL 单分区直刷核心：单发编程一个 Firehose 范围，逐字节比对缺少明确基准时跳过回读并在结果中说明原因。</para>
    /// </summary>
    /// <param name="firehose">A configured Firehose protocol instance. <para>已配置的 Firehose 协议实例。</para></param>
    /// <param name="entry">The target rawprogram entry. <para>目标 rawprogram 条目。</para></param>
    /// <param name="imageDir">The image file directory. <para>镜像文件所在目录。</para></param>
    /// <param name="progress">Optional flash progress reporter. <para>可选的刷写进度报告器。</para></param>
    /// <param name="ct">Cancellation token. <para>取消令牌。</para></param>
    /// <param name="verify">Whether to read the programmed range back and compare it with the source file. <para>写入成功后是否回读已编程范围并与源文件逐字节比对。</para></param>
    /// <param name="chunkProgress">Optional per-chunk reporter of the Firehose program transfer. <para>可选的 Firehose program 逐块进度回调。</para></param>
    /// <returns>The flash result. <para>刷写结果。</para></returns>
    public async Task<FlashResult> FlashEdlPartitionAsync(
        FirehoseProtocol firehose, RawProgramEntry entry, string imageDir,
        IProgress<FlashProgress>? progress, CancellationToken ct, bool verify,
        Action<EdlProgramChunkProgress>? chunkProgress = null)
    {
        ArgumentNullException.ThrowIfNull(firehose);
        ArgumentNullException.ThrowIfNull(entry);
        var outcome = await RunMappedResultAsync(
            () => FlashServiceOperations.FlashPartitionAsync(firehose, entry, imageDir, ProgressRelay(progress), ct,
                verify, chunkProgress),
            DisplayNameOf(entry), null).ConfigureAwait(false);
        return ComposeEdlResult(entry, outcome);
    }

    /// <summary>
    /// Matches the target partition in a list of rawprogram entries by label/filename.
    /// <para>在 rawprogram 条目列表中按 label/filename 匹配目标分区。</para>
    /// </summary>
    /// <param name="entries">The rawprogram entries. <para>rawprogram 条目列表。</para></param>
    /// <param name="partition">The target partition name. <para>目标分区名。</para></param>
    /// <param name="imagePath">Optional image path whose filename also participates in matching. <para>文件名同样参与匹配的可选镜像路径。</para></param>
    /// <returns>The matching entry, or <c>null</c> when none matches. <para>命中的条目，未命中时为 null。</para></returns>
    public static RawProgramEntry? FindEdlTarget(IEnumerable<RawProgramEntry> entries, string partition, string? imagePath)
    {
        if (entries is null || string.IsNullOrWhiteSpace(partition))
        {
            return null;
        }

        var imageName = string.IsNullOrWhiteSpace(imagePath) ? null : Path.GetFileName(imagePath);
        var imageNameWithoutExt = imageName is null ? null : Path.GetFileNameWithoutExtension(imageName);
        foreach (var entry in entries)
        {
            var fileName = Path.GetFileName(entry.Filename);
            if (string.Equals(entry.Label, partition, StringComparison.OrdinalIgnoreCase) ||
                string.Equals(fileName, partition, StringComparison.OrdinalIgnoreCase) ||
                (imageName is not null &&
                 (string.Equals(fileName, imageName, StringComparison.OrdinalIgnoreCase) ||
                  string.Equals(entry.Label, imageNameWithoutExt, StringComparison.OrdinalIgnoreCase))))
            {
                return entry;
            }
        }

        return null;
    }

    /// <summary>
    /// RKDL path: opens an RKDL session, downloads the loader required in maskrom mode, parses
    /// the Rockchip parameter partition table and writes the image at the target partition LBA.
    /// <para>RKDL 路径：打开 RKDL 会话，下载 maskrom 模式必需的 loader，解析 Rockchip parameter 分区表，并按目标分区 LBA 写入镜像。</para>
    /// </summary>
    /// <param name="device">The target device. <para>目标设备。</para></param>
    /// <param name="partition">The target partition name. <para>目标分区名。</para></param>
    /// <param name="imagePath">Full path of the image file. <para>镜像文件完整路径。</para></param>
    /// <param name="progress">Optional flash progress reporter. <para>可选的刷写进度报告器。</para></param>
    /// <param name="ct">Cancellation token. <para>取消令牌。</para></param>
    /// <returns>The flash result. <para>刷写结果。</para></returns>
    public static async Task<FlashResult> FlashRkdlAsync(
        DeviceTarget device, string partition, string imagePath,
        IProgress<FlashProgress>? progress, CancellationToken ct)
        => await FlashRkdlAsync(device, partition, imagePath, loaderPath: null, progress, ct).ConfigureAwait(false);

    /// <summary>RKDL path that programs a partition on a device that answers the storage commands; the loader must
    /// already be running, so this path never downloads one.
    /// <para>RKDL 路径：在能应答存储命令的设备上烧写分区；loader 必须已在运行，此路径绝不下载 loader。</para></summary>
    /// <remarks>
    /// Only the shared load-boot action transfers a loader; this path requires a device that answers the storage
    /// commands and refuses only a stage the descriptor proves to be mask ROM instead of guessing one, because the
    /// vendor driver usually exposes no <c>bcdUSB</c> value and a board already running a loader would otherwise be
    /// refused. The parameter lookup and <see cref="RkdlSession.WriteLBA"/> run on the selected device's own lease.
    /// <para>只有通用的发送引导程序动作会传输 loader；此路径要求设备能应答存储命令，并且只拒绝描述符证实为
    /// mask ROM 的阶段而不做猜测，因为厂商驱动通常不暴露 <c>bcdUSB</c> 取值，否则已运行 loader 的板子会被拒绝。
    /// parameter 查找与 <see cref="RkdlSession.WriteLBA"/> 在所选设备自身的租约上执行。</para>
    /// </remarks>
    /// <param name="device">The target device.<para>目标设备。</para></param>
    /// <param name="partition">The target partition name.<para>目标分区名。</para></param>
    /// <param name="imagePath">Full path of the image file.<para>镜像文件完整路径。</para></param>
    /// <param name="loaderPath">Unused; kept for call-site compatibility. <para>未使用；仅为调用点兼容保留。</para></param>
    /// <param name="progress">Optional flash progress reporter.<para>可选的刷写进度报告器。</para></param>
    /// <param name="ct">Cancellation token.<para>取消令牌。</para></param>
    /// <param name="verify">Whether to read the written range back and compare it with the source image.
    /// <para>写入成功后是否回读写入范围并与源镜像比对。</para></param>
    /// <param name="parameterPath">Partition table the caller already resolved, or <see langword="null"/> to search the
    /// image directory.<para>调用方已解析出的分区表；为 <see langword="null"/> 时在镜像目录中查找。</para></param>
    /// <returns>The flash result.<para>刷写结果。</para></returns>
    /// <exception cref="InvalidOperationException">The device is proven to be in mask ROM, or no partition table can be
    /// found.<para>设备被证实处于 mask ROM，或找不到分区表。</para></exception>
    public static async Task<FlashResult> FlashRkdlAsync(
        DeviceTarget device, string partition, string imagePath, string? loaderPath,
        IProgress<FlashProgress>? progress, CancellationToken ct, bool verify = false, string? parameterPath = null)
    {
        Report(progress, partition, 0, FlashLogText.Get("Flash_Progress_RkdlOpening"));
        var imageDir = Path.GetDirectoryName(Path.GetFullPath(imagePath)) ?? string.Empty;
        return await App.DeviceMonitor.RunRkdlAsync<FlashResult>(device.Endpoint, async rkdl =>
        {
            RequireRkdlLoaderStage(rkdl);
            var tablePath = parameterPath is { Length: > 0 } provided && File.Exists(provided)
                ? provided
                : FindParameterFile(imageDir);
            if (tablePath is null)
            {
                throw new InvalidOperationException(
                    FlashLogText.Get("Flash_Exception_RkParameterMissing"));
            }

            var partitions = RockchipParameterParser.Parse(tablePath);
            var imageName = Path.GetFileName(imagePath);
            var imageNameWithoutExt = Path.GetFileNameWithoutExtension(imageName);
            if (IsParameterTarget(partition, imageName, imageNameWithoutExt))
            {
                Report(progress, partition, 15,
                    FlashLogText.Format("Flash_Progress_RkdlParmWriting", RockchipParmContainer.FirmwareParameterStartLba));
                return await FlashRkdlParameterAsync(rkdl, imagePath, progress, ct).ConfigureAwait(false);
            }

            var target = partitions.FirstOrDefault(p =>
                string.Equals(p.Name, partition, StringComparison.OrdinalIgnoreCase) ||
                string.Equals(p.Name, imageName, StringComparison.OrdinalIgnoreCase) ||
                string.Equals(p.Name, imageNameWithoutExt, StringComparison.OrdinalIgnoreCase));
            if (target is null)
            {
                var available = string.Join(", ", partitions.Select(p => p.Name));
                throw new InvalidOperationException(
                    FlashLogText.Format("Flash_Exception_RkPartitionMissing", partition, available));
            }

            Report(progress, partition, 15, FlashLogText.Format("Flash_Progress_RkdlWritingTo",
                Path.GetFileName(imagePath), target.Name, target.OffsetSectors));
            var result = await FlashRkdlPartitionAsync(rkdl, target, imagePath, progress, ct).ConfigureAwait(false);
            if (!verify || !result.Success)
            {
                return result;
            }

            var imageLength = new FileInfo(imagePath).Length;
            if (imageLength <= 0)
            {
                result.Summary += FlashLogText.Get("Flash_Progress_VerifySkippedEmpty");
                return result;
            }

            Report(progress, target.Name, 100,
                FlashLogText.Format("Flash_Progress_VerifyingReadBackAtLba", target.Name, target.OffsetSectors));
            var readBack = await FlashServiceOperations.VerifyPartitionAsync(rkdl, target.OffsetSectors, imagePath,
                imageLength, ct).ConfigureAwait(false);
            switch (readBack.Status)
            {
                case FlashReadBackStatus.Mismatched:
                    LogService.Instance.Write(LogLevel.Warn, "FlashService",
                        $"RKDL read-back verification mismatch for '{target.Name}' at LBA 0x{target.OffsetSectors:X}.");
                    return new FlashResult
                    {
                        Success = false,
                        Summary = FlashLogText.Format("Flash_Result_RkdlReadBackMismatch", imageLength, target.Name)
                    };
                case FlashReadBackStatus.Failed:
                    LogService.Instance.Write(LogLevel.Warn, "FlashService",
                        $"RKDL read-back verification could not complete for '{target.Name}': {readBack.Diagnostic}");
                    return new FlashResult
                    {
                        Success = false,
                        Summary = FlashLogText.Format("Flash_Result_RkdlReadBackFailed", target.Name,
                            FlashLogText.Detail(readBack.Diagnostic))
                    };
                default:
                    result.Summary += FlashLogText.Get("Flash_Progress_VerifyPassed");
                    return result;
            }
        }, ct).ConfigureAwait(false);
    }

    /// <summary>
    /// RKDL path that writes one image at a logical block address on one storage medium, supporting the
    /// forced-address write so a package whose rows name no partition-table entry can still be restored.
    /// <para>RKDL 路径：把一幅镜像写入某个存储介质上的一个逻辑块地址，支持按地址直接写入，使行不指向
    /// 分区表条目的包也能刷入。</para>
    /// </summary>
    /// <remarks>
    /// The image starts at
    /// <paramref name="address"/> on the medium the parameter names, which the session switches to first and verifies
    /// through the read-back mask, because the device acknowledges CHANGE_STORAGE even for a medium it cannot serve.
    /// A <see langword="null"/> <paramref name="storageId"/> keeps the medium the device is already on. No partition table is involved,
    /// so the caller decides when this path is the right one.
    /// <para>镜像从参数指定的介质上的 <paramref name="address"/> 开始，会话
    /// 先切换到该介质并通过读回掩码校验，因为设备对无法服务的介质也会应答 CHANGE_STORAGE。存储标识为 0 时沿用设备
    /// 当前介质。此路径不涉及分区表，由调用方判断何时应当使用它。</para>
    /// </remarks>
    /// <remarks>
    /// NOR/NAND cells only go from 1 to 0 inside an erased block: a whole-range ERASE_LBA is refused and stalls
    /// the bulk pipe, so the blocks covering the target range are force-erased first, matching the SPI
    /// erase-before-write sequence.
    /// <para>NOR/NAND 单元只能按块从 1 写回 0：整段 ERASE_LBA 会被设备拒绝并让 bulk 管道停摆，
    /// 因此按覆盖目标范围的块执行 ERASE_FORCE，与写入 SPI 前的擦除顺序一致。</para>
    /// </remarks>
    /// <param name="device">The target device.<para>目标设备。</para></param>
    /// <param name="partition">Row name reported with progress and in the result.<para>用于进度与结果的行名。</para></param>
    /// <param name="address">Start LBA in 512-byte sectors.<para>起始 LBA（512 字节扇区）。</para></param>
    /// <param name="imagePath">Full path of the image file.<para>镜像文件完整路径。</para></param>
    /// <param name="storageId">Protocol storage identifier (1 eMMC, 9 SPI NOR, ...), or <see langword="null"/> to keep
    /// the medium the device is already on.<para>协议存储标识（1 为 eMMC、9 为 SPI NOR 等），<see langword="null"/>
    /// 表示沿用设备当前介质。</para></param>
    /// <param name="progress">Optional flash progress reporter.<para>可选的刷写进度报告器。</para></param>
    /// <param name="ct">Cancellation token.<para>取消令牌。</para></param>
    /// <returns>The write result, including the transferred byte count.<para>写入结果，含已传输字节数。</para></returns>
    /// <exception cref="FileNotFoundException">The image file is missing.
    /// <para>镜像文件不存在。</para></exception>
    /// <exception cref="InvalidOperationException">The device is proven to be in mask ROM, or the medium the caller
    /// named is not the one the device switched to.<para>设备被证实处于 mask ROM，或设备切换到的介质不是调用方指定的那个。</para></exception>
    public static async Task<FlashResult> FlashRkdlLbaAsync(DeviceTarget device, string partition, long address,
        string imagePath, int? storageId, IProgress<FlashProgress>? progress, CancellationToken ct)
    {
        ArgumentNullException.ThrowIfNull(device);
        ArgumentOutOfRangeException.ThrowIfNegative(address);
        if (!File.Exists(imagePath))
        {
            throw new FileNotFoundException(FlashLogText.Format("Flash_Exception_ImageMissing", imagePath), imagePath);
        }

        var length = new FileInfo(imagePath).Length;
        if (length <= 0)
        {
            throw new InvalidDataException(FlashLogText.Format("Flash_Exception_ImageEmpty", imagePath));
        }

        var mediumIndex = storageId is { } id ? Array.IndexOf(RkdlStorage.WireBits, (byte)id) : -1;
        if (storageId is not null && mediumIndex < 0)
        {
            throw new InvalidOperationException(
                FlashLogText.Format("Flash_Exception_RkStorageUnknown", storageId));
        }

        var medium = mediumIndex >= 0 ? RkdlStorage.Names[mediumIndex] : "current";
        Report(progress, partition, 0, FlashLogText.Format("Flash_Progress_RkdlLbaWriting",
            Path.GetFileName(imagePath), address, medium));
        var written = await RunMappedResultAsync(
            () => App.DeviceMonitor.RunRkdlAsync(device.Endpoint, rkdl =>
                FlashServiceOperations.WriteAtLbaAsync(rkdl, partition, address, imagePath, storageId,
                    ProgressRelay(progress, Path.GetFileName(imagePath), address, medium), ct), ct),
            partition, medium).ConfigureAwait(false);
        Report(progress, partition, 100,
            FlashLogText.Format("Flash_Progress_RkdlWroteAtLba", written, address, medium));
        return new FlashResult
        {
            Success = true,
            Summary = FlashLogText.Format("Flash_Result_RkdlWroteLba",
                written, Path.GetFileName(imagePath), address, medium)
        };
    }

    /// <summary>
    /// RKDL path that erases one partition's LBA range from the Rockchip parameter table on a device that answers the
    /// storage commands; the loader must already be running, so this path never downloads one.
    /// <para>RKDL 路径：在能应答存储命令的设备上按 Rockchip parameter 分区表擦除一个分区的 LBA 范围；loader 必须
    /// 已在运行，此路径绝不下载 loader。</para>
    /// </summary>
    /// <param name="device">The target device.<para>目标设备。</para></param>
    /// <param name="partition">Partition name as written in the parameter table.<para>parameter 表中记录的分区名。</para></param>
    /// <param name="parameterPath">Existing parameter file that holds the partition table.
    /// <para>承载分区表的既有 parameter 文件。</para></param>
    /// <param name="loaderPath">Unused; kept for call-site compatibility. <para>未使用；仅为调用点兼容保留。</para></param>
    /// <param name="ct">Cancellation token.<para>取消令牌。</para></param>
    /// <param name="progress">Optional erase progress reporter. <para>可选的擦除进度报告器。</para></param>
    /// <returns>The erase result; <see cref="FlashResult.Success"/> is false when the device refused the erase.
    /// <para>擦除结果；设备拒绝擦除时 <see cref="FlashResult.Success"/> 为 false。</para></returns>
    /// <exception cref="InvalidOperationException">The partition is absent from the parameter table or the device is
    /// proven to be in mask ROM.
    /// <para>分区不在 parameter 表中，或设备被证实处于 mask ROM 模式。</para></exception>
    public static async Task<FlashResult> EraseRkdlAsync(DeviceTarget device, string partition,
        string parameterPath, string? loaderPath, CancellationToken ct, IProgress<FlashProgress>? progress = null)
    {
        ArgumentNullException.ThrowIfNull(device);
        ArgumentNullException.ThrowIfNull(parameterPath);
        var partitions = RockchipParameterParser.Parse(parameterPath);
        var target = partitions.FirstOrDefault(p =>
            string.Equals(p.Name, partition, StringComparison.OrdinalIgnoreCase) ||
            string.Equals(p.BareName, partition, StringComparison.OrdinalIgnoreCase));
        if (target is null && !IsParameterTarget(partition, partition, partition))
        {
            throw new InvalidOperationException(
                FlashLogText.Format("Flash_Exception_RkPartitionMissing", partition,
                    string.Join(", ", partitions.Select(p => p.Name))));
        }
        Report(progress, partition, 0, FlashLogText.Format("Flash_Progress_Erasing", partition));
        var relay = EraseProgressRelay(progress, partition);
        var result = await App.DeviceMonitor.RunRkdlAsync(device.Endpoint, async rkdl =>
        {
            if (target is null)
            {
                await RunMappedAsync(
                    () => FlashServiceOperations.EraseLbaRangeAsync(rkdl,
                        RockchipParmContainer.FirmwareParameterStartLba, RockchipParmContainer.MaxParameterSectors,
                        cancellationToken: ct, progress: relay),
                    partition, null).ConfigureAwait(false);
                return new FlashResult
                {
                    Success = true,
                    Summary = FlashLogText.Format("Flash_Result_RkdlErasedParameterWindow",
                        RockchipParmContainer.FirmwareParameterStartLba, RockchipParmContainer.MaxParameterSectors)
                };
            }

            await RunMappedAsync(
                () => FlashServiceOperations.EraseLbaRangeAsync(rkdl, target.OffsetSectors, target.SizeSectors,
                    cancellationToken: ct, progress: relay),
                partition, null).ConfigureAwait(false);
            return new FlashResult
            {
                Success = true,
                Summary = FlashLogText.Format("Flash_Result_RkdlErasedPartition",
                    target.Name, target.OffsetSectors, target.SizeSectors)
            };
        }, ct).ConfigureAwait(false);
        Report(progress, partition, 100, FlashLogText.Format("Flash_Progress_EraseDone", partition));
        return result;
    }

    /// <summary>
    /// ADB path: recovery sideload (for .zip OTA or explicit "sideload" targets) or online
    /// install (push to /data/local/tmp + pm install / apply update).
    /// <para>ADB 路径：recovery sideload（.zip OTA / 显式 sideload 目标）或在线安装
    /// （push 到 /data/local/tmp + pm install / apply update）。</para>
    /// </summary>
    /// <param name="device">The target ADB device. <para>目标 ADB 设备。</para></param>
    /// <param name="partition">The target partition or sideload name. <para>目标分区或 sideload 名。</para></param>
    /// <param name="imagePath">Full path of the image file. <para>镜像文件完整路径。</para></param>
    /// <param name="progress">Optional flash progress reporter. <para>可选的刷写进度报告器。</para></param>
    /// <param name="ct">Cancellation token. <para>取消令牌。</para></param>
    /// <returns>The flash result. <para>刷写结果。</para></returns>
    private static async Task<FlashResult> FlashAdbAsync(
        DeviceTarget device, string partition, string imagePath,
        IProgress<FlashProgress>? progress, CancellationToken ct)
    {
        Report(progress, partition, 0, FlashLogText.Get("Flash_Progress_AdbOpening"));
        return await App.DeviceMonitor.RunAdbAsync(device.Endpoint, async adb =>
        {
            if (IsSideloadTarget(partition, imagePath))
            {
                await RunMappedAsync(
                    () => FlashServiceOperations.SideloadAsync(adb, imagePath,
                        ProgressRelay(progress, Path.GetFileName(imagePath)), ct),
                    partition, null).ConfigureAwait(false);
            }
            else
            {
                await RunMappedAsync(
                    () => FlashServiceOperations.InstallOnlineAsync(adb, imagePath,
                        ProgressRelay(progress, Path.GetFileName(imagePath)), ct),
                    partition, null).ConfigureAwait(false);
            }

            Report(progress, partition, 100, FlashLogText.Get("Flash_Progress_AdbDone"));
            return new FlashResult
            {
                Success = true,
                Summary = FlashLogText.Format("Flash_Result_AdbInstalled", Path.GetFileName(imagePath))
            };
        }, ct).ConfigureAwait(false);
    }

    /// <summary>
    /// Determines whether the target is a recovery sideload (explicit "sideload" partition
    /// or a .zip OTA image).
    /// <para>判断目标是否为 recovery sideload（显式分区名 "sideload" 或 .zip OTA 镜像）。</para>
    /// </summary>
    /// <param name="partition">The target partition name. <para>目标分区名。</para></param>
    /// <param name="imagePath">The image file path. <para>镜像文件路径。</para></param>
    /// <returns>True when the target is a recovery sideload. <para>目标为 recovery sideload 时返回 true。</para></returns>
    public static bool IsSideloadTarget(string partition, string imagePath)
        => string.Equals(partition, "sideload", StringComparison.OrdinalIgnoreCase)
           || string.Equals(Path.GetExtension(imagePath), ".zip", StringComparison.OrdinalIgnoreCase);

    /// <summary>
    /// Wraps the host flash progress reporter so the stage entries a Comm operation reports become the localized status
    /// text the page shows, or returns <see langword="null"/> when no reporter was supplied.
    /// <para>包装宿主刷写进度报告器，把 Comm 操作上报的阶段条目转成页面展示的本地化状态文本；未提供报告器时返回
    /// <see langword="null"/>。</para>
    /// </summary>
    /// <param name="progress">The host reporter, which may be null. <para>宿主报告器，可为 null。</para></param>
    /// <param name="fileName">File name the ADB push and RKDL write entries render.
    /// <para>ADB 推送与 RKDL 写入条目渲染的文件名。</para></param>
    /// <param name="address">Address the RKDL forced-address and parameter entries render.
    /// <para>RKDL 按地址写入与 parameter 条目渲染的地址。</para></param>
    /// <param name="medium">Storage medium name the RKDL entries render.
    /// <para>RKDL 条目渲染的存储介质名。</para></param>
    /// <returns>The relay, or null when no reporter was supplied.
    /// <para>中继；未提供报告器时为 null。</para></returns>
    private static IProgress<FlashServiceProgress>? ProgressRelay(IProgress<FlashProgress>? progress,
        string fileName = "", long address = 0, string medium = "")
    {
        return progress is null
            ? null
            : new FlashServiceProgressRelay(value =>
            {
                var status = DescribeCommProgress(value, fileName, address, medium);
                if (status is not null)
                {
                    var carriesBytes = value.Stage is FlashServiceStage.SideloadProgress
                        or FlashServiceStage.RkdlPartitionProgress or FlashServiceStage.RkdlLbaProgress;
                    Report(progress, value.Partition, value.Percent, status,
                        carriesBytes ? value.Completed : null, carriesBytes ? value.Total : null);
                }
            });
    }

    /// <summary>
    /// Wraps the reporter so an RKDL erase stage entry becomes a percent-only host entry; sector counts are not
    /// forwarded as bytes.
    /// <para>包装报告器，把 RKDL 擦除阶段条目转成只含百分比的宿主条目；扇区计数不作为字节转发。</para>
    /// </summary>
    /// <param name="progress">The host reporter, which may be null. <para>宿主报告器，可为 null。</para></param>
    /// <param name="partition">The partition name the host entry renders. <para>宿主条目渲染的分区名。</para></param>
    /// <returns>The relay, or null when no reporter was supplied. <para>中继；未提供报告器时为 null。</para></returns>
    private static IProgress<FlashServiceProgress>? EraseProgressRelay(IProgress<FlashProgress>? progress,
        string partition)
        => progress is null
            ? null
            : new FlashServiceProgressRelay(value =>
            {
                if (value.Stage == FlashServiceStage.RkdlErase)
                {
                    Report(progress, partition, value.Percent,
                        FlashLogText.Format("Flash_Progress_Erasing", partition));
                }
            });

    /// <summary>
    /// Renders the localized status text for one Comm stage entry, or null for a stage this call site does not show.
    /// <para>为一条 Comm 阶段条目渲染本地化状态文本；该调用点不展示的阶段返回 null。</para>
    /// </summary>
    /// <param name="value">The stage entry Comm reported. <para>Comm 上报的阶段条目。</para></param>
    /// <param name="fileName">File name the entry renders. <para>条目渲染的文件名。</para></param>
    /// <param name="address">Address the entry renders. <para>条目渲染的地址。</para></param>
    /// <param name="medium">Storage medium name the entry renders. <para>条目渲染的存储介质名。</para></param>
    /// <returns>The localized status text, or null. <para>本地化状态文本；或为 null。</para></returns>
    private static string? DescribeCommProgress(FlashServiceProgress value, string fileName, long address,
        string medium) => value.Stage switch
        {
            FlashServiceStage.SideloadReboot => FlashLogText.Get("Flash_Progress_SideloadReboot"),
            FlashServiceStage.SideloadProgress => FlashLogText.Get("Flash_Progress_SideloadPushing"),
            FlashServiceStage.SideloadDone => FlashLogText.Get("Flash_Progress_SideloadDone"),
            FlashServiceStage.AdbPush => FlashLogText.Format("Flash_Progress_PushingToTemp", fileName),
            FlashServiceStage.AdbCommand => FlashLogText.Format("Flash_Progress_RunningCommand", value.Detail),
            FlashServiceStage.EdlPartitionStart => FlashLogText.Format("Flash_Progress_EdlSinglePartition", value.Partition),
            FlashServiceStage.EdlProgramStart => FlashLogText.Format("Flash_Progress_EdlSendingProgram", value.Partition),
            FlashServiceStage.EdlVerify => FlashLogText.Format("Flash_Progress_VerifyingReadBack", value.Partition),
            FlashServiceStage.EdlVerifyMismatch => FlashLogText.Format("Flash_Progress_EdlReadBackMismatch", value.Partition),
            FlashServiceStage.EdlPartitionDone => FlashLogText.Format("Flash_Progress_EdlPartitionDone", value.Partition),
            FlashServiceStage.RkdlParameterWrite => FlashLogText.Get("Flash_Progress_ParmWriting"),
            FlashServiceStage.RkdlParameterWritten => FlashLogText.Format("Flash_Progress_ParmWritten", address),
            FlashServiceStage.RkdlPartitionProgress => FlashLogText.Get("Flash_Progress_RkdlWriteLba"),
            FlashServiceStage.RkdlStorageSwitch => FlashLogText.Format("Flash_Progress_RkdlSwitchingMedium", medium),
            FlashServiceStage.RkdlErase => FlashLogText.Format("Flash_Progress_RkdlErasingBlocks", value.Completed,
                value.Total, medium),
            FlashServiceStage.RkdlBadBlocks => FlashLogText.Format("Flash_Progress_RkdlBadBlocks", value.Completed,
                medium),
            FlashServiceStage.RkdlLbaProgress => FlashLogText.Format("Flash_Progress_RkdlLbaWriting", fileName, address,
                medium),
            _ => null,
        };

    /// <summary>
    /// Turns a refusal Comm reported into the localized exception shown for that failure.
    /// <para>把 Comm 上报的拒绝转成页面一直展示的本地化异常。</para>
    /// </summary>
    /// <param name="failure">The refusal Comm reported. <para>Comm 上报的拒绝。</para></param>
    /// <param name="displayName">Partition or entry name the message renders, when the failure names one.
    /// <para>消息渲染的分区或条目名，失败涉及该名称时才使用。</para></param>
    /// <param name="medium">Storage medium name the message renders, when the failure names one.
    /// <para>消息渲染的存储介质名，失败涉及该名称时才使用。</para></param>
    /// <returns>The localized exception to throw. <para>要抛出的本地化异常。</para></returns>
    private static Exception MapFailure(FlashServiceOperationException failure, string? displayName, string? medium)
        => failure.Failure switch
        {
            FlashServiceFailure.EntryNamesNoImage => new InvalidOperationException(
                FlashLogText.Format("Flash_Exception_EdlEntryNoImage", displayName), failure),
            FlashServiceFailure.ImageMissing => new FileNotFoundException(
                FlashLogText.Format("Flash_Exception_EdlImageMissing", displayName, failure.Diagnostic),
                failure.Diagnostic),
            FlashServiceFailure.SectorSizeRequired => new InvalidOperationException(
                FlashLogText.Get("Flash_Exception_SectorSizeRequired"), failure),
            FlashServiceFailure.SectorSizeMismatch => new InvalidDataException(
                FlashLogText.Get("Flash_Exception_SectorSizeMismatch"), failure),
            FlashServiceFailure.SparseOffset => new InvalidOperationException(
                FlashLogText.Get("Flash_Exception_SparseOffset"), failure),
            FlashServiceFailure.SourceOffset => new InvalidOperationException(
                FlashLogText.Get("Flash_Exception_SourceOffset"), failure),
            FlashServiceFailure.EmptyImage => new InvalidOperationException(
                FlashLogText.Format("Flash_Exception_EmptyImage", displayName), failure),
            FlashServiceFailure.DeviceSectorSize => new InvalidDataException(
                FlashLogText.Get("Flash_Exception_DeviceSectorSize"), failure),
            FlashServiceFailure.SparseProgramRejected => new InvalidOperationException(
                FlashLogText.Format("Flash_Exception_EdlSparseFailed", displayName, failure.Diagnostic), failure),
            FlashServiceFailure.ProgramRejected => new InvalidOperationException(
                FlashLogText.Format("Flash_Exception_EdlProgramFailed", displayName, failure.Diagnostic), failure),
            FlashServiceFailure.NoFirehose => new InvalidOperationException(
                FlashLogText.Get("Flash_Exception_NoFirehose"), failure),
            FlashServiceFailure.SideloadReconnect => new InvalidOperationException(
                FlashLogText.Get("Flash_Exception_SideloadMissing"), failure),
            FlashServiceFailure.DeviceCommandRejected => new InvalidOperationException(
                FlashLogText.Format("Flash_Exception_AdbInstallFailed", failure.Code, failure.Diagnostic), failure),
            FlashServiceFailure.Maskrom => new InvalidOperationException(
                FlashLogText.Get("Flash_Exception_RkMaskRom"), failure),
            FlashServiceFailure.StorageSwitch => new InvalidOperationException(
                FlashLogText.Format("Flash_Exception_RkStorageSwitch", failure.Diagnostic, medium), failure),
            _ => failure,
        };

    /// <summary>
    /// Runs one Comm operation, translating a refusal into the localized exception the page shows.
    /// <para>运行一次 Comm 操作，并把拒绝转成页面展示的本地化异常。</para>
    /// </summary>
    /// <param name="operation">The Comm operation to run. <para>要运行的 Comm 操作。</para></param>
    /// <param name="displayName">Partition or entry name a failure message renders.
    /// <para>失败消息渲染的分区或条目名。</para></param>
    /// <param name="medium">Storage medium name a failure message renders.
    /// <para>失败消息渲染的存储介质名。</para></param>
    /// <returns>A task completing with the operation. <para>随该操作完成的任务。</para></returns>
    private static async Task RunMappedAsync(Func<Task> operation, string? displayName, string? medium)
    {
        try
        {
            await operation().ConfigureAwait(false);
        }
        catch (FlashServiceOperationException failure)
        {
            throw MapFailure(failure, displayName, medium);
        }
    }

    /// <summary>
    /// Runs one Comm operation and returns its value, translating a refusal into the localized exception the page shows.
    /// <para>运行一次 Comm 操作并返回其取值，同时把拒绝转成页面展示的本地化异常。</para>
    /// </summary>
    /// <typeparam name="T">The value the operation returns. <para>操作返回的取值类型。</para></typeparam>
    /// <param name="operation">The Comm operation to run. <para>要运行的 Comm 操作。</para></param>
    /// <param name="displayName">Partition or entry name a failure message renders.
    /// <para>失败消息渲染的分区或条目名。</para></param>
    /// <param name="medium">Storage medium name a failure message renders.
    /// <para>失败消息渲染的存储介质名。</para></param>
    /// <returns>The operation result. <para>操作结果。</para></returns>
    private static async Task<T> RunMappedResultAsync<T>(Func<Task<T>> operation, string? displayName,
        string? medium)
    {
        try
        {
            return await operation().ConfigureAwait(false);
        }
        catch (FlashServiceOperationException failure)
        {
            throw MapFailure(failure, displayName, medium);
        }
    }

    /// <summary>
    /// Refuses the RKDL work before any lookup runs when the descriptor proves the device still sits in mask ROM.
    /// <para>描述符证实设备仍处于 mask ROM 时，在任何查找之前拒绝 RKDL 工作。</para>
    /// </summary>
    /// <param name="session">The session the work would run on. <para>工作将执行的会话。</para></param>
    /// <exception cref="InvalidOperationException">The device is proven to be in mask ROM.
    /// <para>设备被证实处于 mask ROM。</para></exception>
    private static void RequireRkdlLoaderStage(RkdlSession session)
    {
        try
        {
            FlashServiceOperations.EnsureLoaderStage(session);
        }
        catch (FlashServiceOperationException failure)
        {
            throw MapFailure(failure, null, null);
        }
    }

    /// <summary>
    /// Gets the name an EDL rawprogram entry is shown under.
    /// <para>获取 EDL rawprogram 条目展示用的名称。</para>
    /// </summary>
    /// <param name="entry">The manifest entry. <para>清单条目。</para></param>
    /// <returns>The label when one is declared, otherwise the file name.
    /// <para>已声明标签时为标签，否则为文件名。</para></returns>
    private static string DisplayNameOf(RawProgramEntry entry)
        => string.IsNullOrEmpty(entry.Label) ? entry.Filename : entry.Label;

    /// <summary>
    /// Builds the host result for one EDL manifest-entry program from the outcome Comm reported.
    /// <para>按 Comm 上报的结果为一次 EDL 清单条目编程构建宿主结果。</para>
    /// </summary>
    /// <param name="entry">The manifest entry that was programmed. <para>已编程的清单条目。</para></param>
    /// <param name="outcome">What the program and its read-back left behind.
    /// <para>编程及其回读留下的结果。</para></param>
    /// <returns>The flash result, a failure when the read-back disagreed.
    /// <para>刷写结果；回读不一致时为失败。</para></returns>
    private static FlashResult ComposeEdlResult(RawProgramEntry entry, EdlPartitionProgramOutcome outcome)
    {
        var displayName = DisplayNameOf(entry);
        var summary = $"EDL partition '{displayName}' flashed via Firehose program.";
        if (outcome.TruncatedByDeclaration)
        {
            summary += FlashLogText.Format("Flash_Progress_TruncatedNote", entry.NumPartitionSectors);
        }

        switch (outcome.ReadBack)
        {
            case FlashReadBackStatus.Skipped:
                summary += FlashLogText.Format("Flash_Progress_VerifySkipped", outcome.SkipReason);
                break;
            case FlashReadBackStatus.Passed:
                summary += FlashLogText.Get("Flash_Progress_VerifyPassed");
                break;
            case FlashReadBackStatus.Failed:
                LogService.Instance.Write(LogLevel.Warn, "FlashService",
                    $"EDL read-back verification failed for '{displayName}': {outcome.Diagnostic}");
                return new FlashResult
                {
                    Success = false,
                    Summary = FlashLogText.Format("Flash_Result_EdlReadBackFailed", displayName,
                        FlashLogText.Detail(outcome.Diagnostic))
                };
        }

        return new FlashResult { Success = true, Summary = summary };
    }

    /// <summary>
    /// Writes one image at a Rockchip partition address, keeping the size guard and the summary on the host side while
    /// Comm owns the transfer. <para>把一幅镜像写入 Rockchip 分区地址：容量校验与摘要留在宿主，传输由 Comm 持有。</para>
    /// </summary>
    /// <param name="session">The open RKDL session. <para>已打开的 RKDL 会话。</para></param>
    /// <param name="partitionInfo">The target entry from the parameter table. <para>parameter 表中的目标条目。</para></param>
    /// <param name="imagePath">Full path of the image file. <para>镜像文件完整路径。</para></param>
    /// <param name="progress">Optional flash progress reporter. <para>可选的刷写进度报告器。</para></param>
    /// <param name="ct">Cancellation token. <para>取消令牌。</para></param>
    /// <returns>The flash result. <para>刷写结果。</para></returns>
    /// <exception cref="InvalidOperationException">The image needs more 512-byte sectors than the partition declares.
    /// <para>镜像所需的 512 字节扇区数超过分区声明的容量。</para></exception>
    private static async Task<FlashResult> FlashRkdlPartitionAsync(
        RkdlSession session, RockchipPartition partitionInfo, string imagePath,
        IProgress<FlashProgress>? progress, CancellationToken ct)
    {
        ArgumentNullException.ThrowIfNull(session);
        ArgumentNullException.ThrowIfNull(partitionInfo);
        if (!File.Exists(imagePath))
        {
            throw new FileNotFoundException(FlashLogText.Format("Flash_Exception_ImageFileMissing", imagePath), imagePath);
        }

        var totalBytes = new FileInfo(imagePath).Length;
        var requiredSectors = totalBytes <= 0 ? 0 : ((totalBytes - 1) / RkdlConstants.SectorSize) + 1;
        if (requiredSectors > partitionInfo.SizeSectors)
        {
            throw new InvalidOperationException(
                FlashLogText.Format("Flash_Exception_RkImageTooLarge", Path.GetFileName(imagePath), requiredSectors,
                    totalBytes, partitionInfo.SizeSectors, partitionInfo.Name));
        }

        Report(progress, partitionInfo.Name, 40,
            FlashLogText.Format("Flash_Progress_RkdlWriteLbaAt", partitionInfo.OffsetSectors));
        var written = await RunMappedResultAsync(
            () => FlashServiceOperations.WritePartitionAsync(session, partitionInfo.Name,
                partitionInfo.OffsetSectors, imagePath, ProgressRelay(progress), ct),
            partitionInfo.Name, null).ConfigureAwait(false);
        Report(progress, partitionInfo.Name, 100,
            FlashLogText.Format("Flash_Progress_RkdlPartitionDone", partitionInfo.Name));
        return new FlashResult
        {
            Success = true,
            Summary = FlashLogText.Format("Flash_Result_RkdlWrotePartition", written, partitionInfo.Name,
                partitionInfo.OffsetSectors)
        };
    }

    /// <summary>
    /// Writes the parameter table wrapped in the vendor container, keeping the container on the host side while Comm
    /// owns the transfer. <para>把以厂商容器封装的 parameter 表写入设备：容器留在宿主，传输由 Comm 持有。</para>
    /// </summary>
    /// <param name="session">The open RKDL session. <para>已打开的 RKDL 会话。</para></param>
    /// <param name="imagePath">Full path of the parameter text file. <para>parameter 文本文件完整路径。</para></param>
    /// <param name="progress">Optional flash progress reporter. <para>可选的刷写进度报告器。</para></param>
    /// <param name="ct">Cancellation token. <para>取消令牌。</para></param>
    /// <returns>The flash result. <para>刷写结果。</para></returns>
    /// <exception cref="FileNotFoundException">The parameter file is missing. <para>parameter 文件不存在。</para></exception>
    private static async Task<FlashResult> FlashRkdlParameterAsync(
        RkdlSession session, string imagePath, IProgress<FlashProgress>? progress, CancellationToken ct)
    {
        ArgumentNullException.ThrowIfNull(session);
        if (!File.Exists(imagePath))
        {
            throw new FileNotFoundException(FlashLogText.Format("Flash_Exception_ParameterMissing", imagePath), imagePath);
        }

        using var stream = File.OpenRead(imagePath);
        var payloadLength = (int)Math.Min(stream.Length,
            RockchipParmContainer.MaxParameterSectors * RkdlConstants.SectorSize);
        var payload = new byte[payloadLength];
        Span<byte> payloadSpan = payload;
        var read = 0;
        while (read < payloadLength)
        {
            var chunk = stream.Read(payload, read, payloadLength - read);
            if (chunk == 0)
            {
                break;
            }

            read += chunk;
        }

        var wrapped = RockchipParmContainer.Wrap(payloadSpan[..read]);
        await RunMappedAsync(
            () => FlashServiceOperations.WriteParameterAsync(session, "parameter",
                RockchipParmContainer.FirmwareParameterStartLba, wrapped,
                ProgressRelay(progress, string.Empty, RockchipParmContainer.FirmwareParameterStartLba), ct),
            "parameter", null).ConfigureAwait(false);
        return new FlashResult
        {
            Success = true,
            Summary = FlashLogText.Format("Flash_Result_ParmWritten", wrapped.Length,
                RockchipParmContainer.FirmwareParameterStartLba)
        };
    }

    private sealed class FlashServiceProgressRelay(Action<FlashServiceProgress> report)
        : IProgress<FlashServiceProgress>
    {
        /// <summary>Forwards one entry to the callback on the calling thread.
        /// <para>在调用线程上把一条进度转发给回调。</para>
        /// </summary>
        /// <param name="value">The entry to forward. <para>要转发的条目。</para></param>
        public void Report(FlashServiceProgress value) => report(value);
    }

    private static readonly PartitionProgressThrottle ProgressThrottle = new();

    /// <summary>
    /// Reports a progress entry through the given progress sink and the shared progress message
    /// channel. Duplicate reports with the same status within 100 ms are coalesced.
    /// <para>既写入给定的进度接收对象，也发送共享的进度消息。相同状态在 100 毫秒内的重复上报会被合并。</para>
    /// </summary>
    /// <param name="progress">Optional progress sink, which may be null. <para>可选的进度接收对象，可为 null。</para></param>
    /// <param name="partition">The partition the entry refers to, or null. <para>该条进度对应的分区，可为 null。</para></param>
    /// <param name="percent">The progress percent from 0 to 100. <para>0 到 100 的进度百分比。</para></param>
    /// <param name="status">The status text to show. <para>要显示的状态文本。</para></param>
    /// <param name="bytesCompleted">Cumulative bytes completed for the transfer, or null when unavailable. <para>当前传输已完成的累计字节；不适用时为 null。</para></param>
    /// <param name="totalBytes">Total bytes of the transfer, or null when unknown. <para>当前传输的总字节；未知时为 null。</para></param>
    private static void Report(IProgress<FlashProgress>? progress, string? partition, int percent, string status,
        long? bytesCompleted = null, long? totalBytes = null)
    {
        if (!ProgressThrottle.ShouldReport(partition, percent, status, Environment.TickCount64)) return;
        progress?.Report(new FlashProgress(partition, percent, status, bytesCompleted, totalBytes));
        WeakReferenceMessenger.Default.Send(new FlashProgressMessage(partition, percent, status,
            bytesWritten: bytesCompleted, totalBytes: totalBytes));
    }

    /// <summary>
    /// Parses a rawprogram start_sector (decimal or 0x-hex).
    /// <para>解析 rawprogram 的 start_sector（支持十进制与 0x 十六进制）。</para>
    /// </summary>
    /// <param name="value">The literal start_sector text. <para>清单里的 start_sector 原文。</para></param>
    /// <returns>The parsed sector number. <para>解析出的扇区号。</para></returns>
    public static long ParseStartSectorValue(string value)
    {
        if (long.TryParse(value, System.Globalization.NumberStyles.Integer, System.Globalization.CultureInfo.InvariantCulture, out var dec))
        {
            return dec;
        }

        return value.StartsWith("0x", StringComparison.OrdinalIgnoreCase) &&
            long.TryParse(value[2..], System.Globalization.NumberStyles.HexNumber, System.Globalization.CultureInfo.InvariantCulture, out var hex)
            ? hex
            : throw new InvalidOperationException(
            FlashLogText.Format("Flash_Exception_StartSectorInvalid", value));
    }

    /// <summary>
    /// Whether a rawprogram start_sector is a <c>NUM_DISK_SECTORS-</c> relative expression (with an
    /// optional trailing dot), matching the address grammar used on the Firehose side.
    /// <para>判断 rawprogram 的 start_sector 是否为 <c>NUM_DISK_SECTORS-</c> 相对表达式
    /// （含可选结尾句点），与 Firehose 侧的地址文法保持一致。</para>
    /// </summary>
    /// <param name="value">The literal start_sector text. <para>清单里的 start_sector 原文。</para></param>
    /// <returns>True when the expression is disk-relative. <para>为相对表达式时返回 true。</para></returns>
    public static bool IsRelativeStartSector(string value)
        => value.Trim().TrimEnd('.').StartsWith("NUM_DISK_SECTORS-", StringComparison.Ordinal);

    /// <summary>Parses a rawprogram start_sector: absolute expressions return as-is, while <c>NUM_DISK_SECTORS-</c> relative expressions resolve against the LUN's sector count.
    /// <para>解析 rawprogram 的 start_sector：绝对表达式直接返回，<c>NUM_DISK_SECTORS-</c> 相对表达式 按该 LUN 的扇区总数求出绝对扇区。</para></summary>
    /// <param name="value">The literal start_sector text.<para>清单里的 start_sector 原文。</para></param>
    /// <param name="numDiskSectors">The physical partition's sector count used to resolve a relative expression.
    /// <para>用于解析相对表达式的物理分区扇区总数。</para></param>
    /// <returns>The absolute start sector.<para>绝对起始扇区。</para></returns>
    /// <exception cref="InvalidOperationException">A relative expression lacks a sector count, or the offset falls outside the disk.
    /// <para>相对表达式未提供扇区总数，或该偏移落在盘外。</para></exception>
    public static long ParseStartSectorValue(string value, long numDiskSectors)
    {
        if (!IsRelativeStartSector(value))
        {
            return ParseStartSectorValue(value);
        }

        if (numDiskSectors <= 0)
        {
            throw new InvalidOperationException(
                FlashLogText.Format("Flash_Exception_StartSectorNoLun", value));
        }

        var offset = ParseStartSectorValue(value.Trim().TrimEnd('.')["NUM_DISK_SECTORS-".Length..]);
        if (offset <= 0 || offset > numDiskSectors)
        {
            throw new InvalidOperationException(
                FlashLogText.Format("Flash_Exception_StartSectorOutOfRange", value, numDiskSectors));
        }

        return numDiskSectors - offset;
    }

    /// <summary>
    /// Locates a Rockchip loader file in the image directory. A declared path that no longer exists fails
    /// instead of silently substituting another loader file.
    /// <para>在镜像目录中查找 Rockchip loader 文件。已声明但缺失的路径直接失败，不会静默替换为其它 loader 文件。</para>
    /// </summary>
    /// <param name="loaderPath">The explicitly given loader path, which may be null. <para>显式给出的 loader 路径，可为 null。</para></param>
    /// <param name="imageDir">The directory to search for loader files. <para>搜索 loader 文件的目录。</para></param>
    /// <returns>The loader path, or null when none is found. <para>loader 路径，未找到时为 null。</para></returns>
    /// <exception cref="FileNotFoundException">The caller declared a loader path and the file is missing.
    /// <para>调用方已声明 loader 路径而该文件缺失。</para></exception>
    internal static string? ResolveLoaderPath(string? loaderPath, string imageDir)
    {
        if (!string.IsNullOrWhiteSpace(loaderPath))
        {
            if (!File.Exists(loaderPath))
            {
                throw new FileNotFoundException(
                    FlashLogText.Format("Flash_Exception_RkLoaderMissing", loaderPath),
                    loaderPath);
            }

            return Path.GetFullPath(loaderPath);
        }

        if (string.IsNullOrWhiteSpace(imageDir) || !Directory.Exists(imageDir))
        {
            return null;
        }

        var candidates = Directory.EnumerateFiles(imageDir, "*.bin", SearchOption.TopDirectoryOnly)
            .Concat(Directory.EnumerateFiles(imageDir, "*.loader", SearchOption.TopDirectoryOnly))
            .Where(f =>
            {
                var name = Path.GetFileName(f);
                return name.Contains("loader", StringComparison.OrdinalIgnoreCase) ||
                       name.StartsWith("MiniLoaderAll", StringComparison.OrdinalIgnoreCase) ||
                       name.StartsWith("rk", StringComparison.OrdinalIgnoreCase);
            })
            .OrderByDescending(f => Path.GetFileName(f).StartsWith("MiniLoaderAll", StringComparison.OrdinalIgnoreCase))
            .ThenBy(f => f, StringComparer.OrdinalIgnoreCase)
            .ToList();
        return candidates.Count > 0 ? candidates[0] : null;
    }

    /// <summary>
    /// Whether the requested target names the partition table itself: the exact name
    /// <c>parameter</c> or a file named <c>parameter</c>/<c>parameter.txt</c>.
    /// <para>请求的目标是否指向分区表本身：名称恰为 <c>parameter</c>，或文件名为
    /// <c>parameter</c>/<c>parameter.txt</c>。</para>
    /// </summary>
    /// <param name="partition">The requested target name.<para>请求的目标名。</para></param>
    /// <param name="imageName">The image file name.<para>镜像文件名。</para></param>
    /// <param name="imageNameWithoutExt">The image file name without its extension.
    /// <para>不含扩展名的镜像文件名。</para></param>
    /// <returns><see langword="true"/> when the target is the partition table.
    /// <para>目标是分区表时为 <see langword="true"/>。</para></returns>
    internal static bool IsParameterTarget(string partition, string imageName, string imageNameWithoutExt)
        => string.Equals(partition, "parameter", StringComparison.OrdinalIgnoreCase)
            || string.Equals(imageName, "parameter", StringComparison.OrdinalIgnoreCase)
            || string.Equals(imageNameWithoutExt, "parameter", StringComparison.OrdinalIgnoreCase)
            || string.Equals(imageName, "parameter.txt", StringComparison.OrdinalIgnoreCase);

    /// <summary>
    /// Reads the partition table the device currently answers from, probing the accepted layouts
    /// in order: a GPT at LBA 0, the private <c>RKFP</c> GPT variant at LBA 0, the PARM-wrapped
    /// parameter at the fixed address <see cref="RockchipParmContainer.FirmwareParameterStartLba"/> and the
    /// raw parameter at <see cref="RockchipParmContainer.LegacyParameterStartLba"/>.
    /// <para>读取设备当前应答的分区表，按设备接受的顺序探测：LBA 0 的 GPT、LBA 0 的私有 <c>RKFP</c>
    /// GPT 变体、固定地址 <see cref="RockchipParmContainer.FirmwareParameterStartLba"/> 的 PARM 封装
    /// parameter，以及 <see cref="RockchipParmContainer.LegacyParameterStartLba"/> 的裸 parameter。</para>
    /// </summary>
    /// <param name="session">An open RKDL session. <para>已打开的 RKDL 会话。</para></param>
    /// <param name="ct">Cancellation token. <para>取消令牌。</para></param>
    /// <returns>The probed layout: which source matched and its partitions.
    /// <para>探测结果：命中的来源及其分区。</para></returns>
    /// <exception cref="InvalidOperationException">None of the four layouts matched.
    /// <para>四种布局都不匹配。</para></exception>
    public static RkdlDeviceTable ReadRkdlDeviceTable(RkdlSession session, CancellationToken ct = default)
    {
        ArgumentNullException.ThrowIfNull(session);
        var failures = new List<string>();
        try
        {
            var gpt = session.ReadGpt(ct);
            var gptPartitions = gpt.Partitions
                .Select(p => new RockchipPartition(p.Name, unchecked((long)Math.Min(p.SectorCount, int.MaxValue)),
                    unchecked((long)Math.Min(p.FirstLba, int.MaxValue)),
                    p.UniqueGuid == Guid.Empty ? null : p.UniqueGuid))
                .ToList();
            if (gptPartitions.Count > 0)
            {
                return new RkdlDeviceTable(RkdlDeviceTableSource.Gpt, gptPartitions);
            }

            failures.Add("GPT: header present but no populated entries");
        }
        catch (Exception ex) when (ex is not OperationCanceledException)
        {
            failures.Add($"GPT: {ex.Message}");
        }

        try
        {
            var rkfpPartitions = ParseRkfpTable(session.ReadLbaSectors(0, RkfpHeaderSectors, ct));
            if (rkfpPartitions.Count > 0)
            {
                return new RkdlDeviceTable(RkdlDeviceTableSource.Rkfp, rkfpPartitions);
            }

            failures.Add("RKFP: header present but no populated entries");
        }
        catch (Exception ex) when (ex is not OperationCanceledException)
        {
            failures.Add($"RKFP: {ex.Message}");
        }

        foreach (var (source, startLba, sectorCount, requireMagic) in new[]
                 {
                     (RkdlDeviceTableSource.Parameter, RockchipParmContainer.FirmwareParameterStartLba,
                         RockchipParmContainer.FirmwareParameterReadSectors, true),
                     (RkdlDeviceTableSource.LegacyParameter, RockchipParmContainer.LegacyParameterStartLba,
                         RockchipParmContainer.LegacyParameterReadSectors, false)
                 })
        {
            try
            {
                var raw = session.ReadLbaSectors(startLba, sectorCount, ct);
                if (requireMagic && !RockchipParmContainer.HasMagic(raw))
                {
                    failures.Add($"PARM@0x{startLba:X}: no PARM magic");
                    continue;
                }

                IReadOnlyList<RockchipPartition> partitions;
                try
                {
                    partitions = RockchipParameterParser.ParseBytes(raw);
                }
                catch (Exception parseFailure) when (parseFailure is not OperationCanceledException)
                {
                    UserError.DescribeAt(parseFailure, raw, 0, "UserError_ParseFailed", "Rockchip parameter");
                    throw;
                }

                if (partitions.Count > 0)
                {
                    return new RkdlDeviceTable(source, partitions);
                }

                failures.Add($"{source}@0x{startLba:X}: parsed zero partitions");
            }
            catch (Exception ex) when (ex is not OperationCanceledException)
            {
                failures.Add($"{source}@0x{startLba:X}: {ex.Message}");
            }
        }

        throw new InvalidOperationException(
            FlashLogText.Format("Flash_Exception_NoPartitionTable", string.Join("; ", failures)));
    }

    /// <summary>
    /// Decodes the vendor private <c>RKFP</c> GPT variant listed as <c>rk_gpt</c>: the header
    /// begins with the little-endian magic and declares the entry-array start sector, entry size and entry
    /// count; each entry carries a UTF-16 name, a start sector and a sector count.
    /// <para>解码以 <c>rk_gpt</c> 列出的厂商私有 <c>RKFP</c> GPT 变体：头部以小端魔数开始，声明条目
    /// 数组起始扇区、条目大小与条目数量；每个条目携带 UTF-16 名称、起始扇区与扇区数。</para>
    /// </summary>
    /// <param name="block">The leading sectors read from LBA 0, large enough to cover the header and the entry
    /// array.<para>从 LBA 0 读出的前几个扇区，须覆盖头部与条目数组。</para></param>
    /// <returns>The decoded partitions; empty when the block does not carry the magic.
    /// <para>解码出的分区列表；数据块没有魔数时为空。</para></returns>
    /// <exception cref="InvalidDataException">The header or the entry array is truncated or declares values
    /// outside the supported bounds.
    /// <para>头部或条目数组被截断，或声明的值超出受支持边界。</para></exception>
    public static IReadOnlyList<RockchipPartition> ParseRkfpTable(ReadOnlySpan<byte> block)
    {
        if (block.Length < 4 || BinaryPrimitives.ReadUInt32LittleEndian(block) != RkfpMagic)
        {
            return [];
        }

        if (block.Length < RkfpHeaderLength)
        {
            throw new InvalidDataException(FlashLogText.Get("Flash_Exception_RkfpHeaderTruncated"));
        }

        var entryArraySector = BinaryPrimitives.ReadUInt32LittleEndian(block[20..]);
        var entrySize = BinaryPrimitives.ReadUInt32LittleEndian(block[28..]);
        var entryCount = BinaryPrimitives.ReadUInt32LittleEndian(block[32..]);
        if (entryCount == 0)
        {
            return [];
        }

        if (entrySize < RkfpEntryNameBytes + 12 || entrySize > RkdlConstants.SectorSize)
        {
            throw new InvalidDataException(
                FlashLogText.Format("Flash_Exception_RkfpEntrySize", entrySize,
                    RkfpEntryNameBytes + 12, RkdlConstants.SectorSize));
        }

        if (entryCount > MaxRkfpEntries)
        {
            throw new InvalidDataException(FlashLogText.Format("Flash_Exception_RkfpEntryCount", entryCount, MaxRkfpEntries));
        }

        var partitions = new List<RockchipPartition>();
        for (var i = 0; i < entryCount; i++)
        {
            var entryOffset = (long)entryArraySector * RkdlConstants.SectorSize + (long)i * entrySize;
            if (entryOffset + entrySize > block.Length)
            {
                throw new InvalidDataException(
                    FlashLogText.Format("Flash_Exception_RkfpEntryArray", entryOffset + entrySize, block.Length));
            }

            var entry = block.Slice((int)entryOffset, (int)entrySize);
            var name = DecodeRkfpName(entry[..RkfpEntryNameBytes]);
            if (IsZeroSpan(entry[..RkfpEntryNameBytes]))
            {
                break;
            }

            var startSector = BinaryPrimitives.ReadUInt32LittleEndian(entry[36..]);
            var sectorCount = BinaryPrimitives.ReadUInt32LittleEndian(entry[40..]);
            partitions.Add(new RockchipPartition(name, sectorCount, startSector));
        }

        return partitions;
    }

    /// <summary>Decodes a UTF-16LE entry name, stopping at the terminator or the field end.
    /// <para>解码 UTF-16LE 条目名，遇终止符或字段末尾停止。</para></summary>
    private static string DecodeRkfpName(ReadOnlySpan<byte> field)
    {
        var chars = new char[field.Length / 2];
        var count = 0;
        for (var offset = 0; offset + 1 < field.Length; offset += 2)
        {
            var value = BinaryPrimitives.ReadUInt16LittleEndian(field[offset..]);
            if (value == 0)
            {
                break;
            }

            chars[count++] = (char)value;
        }

        return new string(chars, 0, count);
    }

    private static bool IsZeroSpan(ReadOnlySpan<byte> span)
    {
        foreach (var value in span)
        {
            if (value != 0)
            {
                return false;
            }
        }

        return true;
    }

    /// <summary>
    /// Builds the 34-sector master GPT image from a parsed Rockchip parameter table the way the vendor
    /// <c>gpt</c> command converts a parameter: a protective MBR, a GPT header over a 128-entry array, entries
    /// named with the bare partition name, grow entries ending at the last usable sector and unique GUIDs taken
    /// from the table's <c>uuid:</c> records.
    /// <para>按厂商 <c>gpt</c> 命令转换 parameter 的方式，从解析出的 Rockchip parameter 表构建 34 扇区的
    /// 主 GPT 镜像：保护性 MBR、覆盖 128 条目数组与 GPT 头，条目以裸分区名命名，grow 条目结束于最后一个
    /// 可用扇区，唯一 GUID 取自表内的 <c>uuid:</c> 记录。</para>
    /// </summary>
    /// <param name="partitions">The parsed parameter table. <para>解析出的 parameter 表。</para></param>
    /// <param name="totalSectors">The target media size in 512-byte sectors.
    /// <para>目标介质大小（512 字节扇区）。</para></param>
    /// <returns>The 34-sector master GPT image, ready for
    /// <see cref="RkdlSession.WriteGPT(byte[], System.IProgress{long}?, System.Threading.CancellationToken)"/>.
    /// <para>34 扇区的主 GPT 镜像，可直接交给
    /// <see cref="RkdlSession.WriteGPT(byte[], System.IProgress{long}?, System.Threading.CancellationToken)"/>。</para></returns>
    /// <exception cref="ArgumentException">The table is empty, the media cannot hold a GPT, or an entry's
    /// range falls outside the usable area.
    /// <para>表为空、介质容纳不下 GPT，或某个条目的范围落在可用区域之外。</para></exception>
    public static byte[] BuildGptFromParameter(IReadOnlyList<RockchipPartition> partitions, long totalSectors)
    {
        ArgumentNullException.ThrowIfNull(partitions);
        if (partitions.Count == 0)
        {
            throw new ArgumentException("The parameter table declares no partitions.", nameof(partitions));
        }

        if (totalSectors <= GptBackupSectors + 1)
        {
            throw new ArgumentException($"The media size {totalSectors} sectors cannot hold a GPT.", nameof(totalSectors));
        }

        var image = new byte[GptPrimarySectors * RkdlConstants.SectorSize];
        var headerOffset = RkdlConstants.SectorSize;
        var entriesOffset = 2 * RkdlConstants.SectorSize;

        image[510] = 0x55;
        image[511] = 0xAA;

        GptLayout.Signature.CopyTo(image.AsSpan(headerOffset));
        BinaryPrimitives.WriteUInt32LittleEndian(image.AsSpan(headerOffset + 12), 92);
        BinaryPrimitives.WriteUInt64LittleEndian(image.AsSpan(headerOffset + 24), 1);
        BinaryPrimitives.WriteUInt64LittleEndian(image.AsSpan(headerOffset + 32), (ulong)totalSectors - 1);
        BinaryPrimitives.WriteUInt64LittleEndian(image.AsSpan(headerOffset + 40), 2 * (ulong)GptPrimarySectors - 1);
        BinaryPrimitives.WriteUInt64LittleEndian(image.AsSpan(headerOffset + 48), (ulong)totalSectors - 34);
        RandomNumberGenerator.Fill(image.AsSpan(headerOffset + 56, 16));
        BinaryPrimitives.WriteUInt64LittleEndian(image.AsSpan(headerOffset + 72), 2);
        BinaryPrimitives.WriteUInt32LittleEndian(image.AsSpan(headerOffset + 80), 128);
        BinaryPrimitives.WriteUInt32LittleEndian(image.AsSpan(headerOffset + 84), 128);

        var lastUsableLba = (ulong)totalSectors - 34;
        for (var i = 0; i < Math.Min(partitions.Count, 128); i++)
        {
            var partition = partitions[i];
            var entry = image.AsSpan(entriesOffset + i * 128, 128);
            RkdlBasicDataPartitionTypeBytes.CopyTo(entry);
            if (partition.UniqueGuid is { } guid)
            {
                guid.ToByteArray().CopyTo(entry[16..]);
            }
            else
            {
                RandomNumberGenerator.Fill(entry.Slice(16, 16));
            }

            var firstLba = (ulong)partition.OffsetSectors;
            var lastLba = partition.IsGrow ? lastUsableLba : (ulong)(partition.OffsetSectors + partition.SizeSectors - 1);
            if (partition.OffsetSectors < 0 || lastLba < firstLba || lastLba > lastUsableLba)
            {
                throw new ArgumentException(
                    $"Partition '{partition.Name}' spans [{partition.OffsetSectors}, {lastLba}] outside the usable area [{2 * GptPrimarySectors}, {lastUsableLba}].",
                    nameof(partitions));
            }

            if (partition.Name.Contains("bootable", StringComparison.OrdinalIgnoreCase))
            {
                BinaryPrimitives.WriteUInt64LittleEndian(entry[48..], 1UL << 2);
            }

            BinaryPrimitives.WriteUInt64LittleEndian(entry[32..], firstLba);
            BinaryPrimitives.WriteUInt64LittleEndian(entry[40..], lastLba);
            Encoding.Unicode.GetBytes(partition.BareName, entry[56..]);
        }

        BinaryPrimitives.WriteUInt32LittleEndian(image.AsSpan(headerOffset + 88),
            Crc32Ieee.Compute(image.AsSpan(entriesOffset, 128 * 128)));
        BinaryPrimitives.WriteUInt32LittleEndian(image.AsSpan(headerOffset + 16),
            Crc32Ieee.Compute(image.AsSpan(headerOffset, 92)));
        return image;
    }

    /// <summary>
    /// Writes a GPT built from a Rockchip parameter file to the device, the way the vendor <c>gpt</c> command
    /// converts a parameter file into a partition table; the session builds and writes the backup GPT.
    /// <para>把由 Rockchip parameter 文件构建的 GPT 写入设备，与厂商 <c>gpt</c> 命令把 parameter 文件转换为
    /// 分区表的方式一致；备份 GPT 由会话构建并写入。</para>
    /// </summary>
    /// <param name="session">An open RKDL session. <para>已打开的 RKDL 会话。</para></param>
    /// <param name="parameterPath">The parameter file to convert. <para>待转换的 parameter 文件。</para></param>
    /// <param name="ct">Cancellation token. <para>取消令牌。</para></param>
    /// <returns>The written byte count. <para>写入的字节数。</para></returns>
    public static long WriteRkdlGptFromParameter(RkdlSession session, string parameterPath, CancellationToken ct = default)
    {
        ArgumentNullException.ThrowIfNull(session);
        var partitions = RockchipParameterParser.Parse(parameterPath);
        var totalSectors = session.ReadFlashInfo().SectorCount;
        var gpt = BuildGptFromParameter(partitions, totalSectors);
        session.WriteGPT(gpt, null, ct);
        return gpt.Length;
    }

    /// <summary>
    /// Locates a Rockchip parameter file (parameter / parameter.txt) in the image directory.
    /// <para>在镜像目录中查找 Rockchip parameter 文件（parameter / parameter.txt）。</para>
    /// </summary>
    /// <param name="imageDir">The directory to search. <para>待搜索的目录。</para></param>
    /// <returns>The parameter file path, or null when none is found. <para>parameter 文件路径，未找到时为 null。</para></returns>
    internal static string? FindParameterFile(string imageDir)
    {
        if (string.IsNullOrWhiteSpace(imageDir) || !Directory.Exists(imageDir))
        {
            return null;
        }

        var exact = Directory.EnumerateFiles(imageDir, "parameter", SearchOption.TopDirectoryOnly)
            .Concat(Directory.EnumerateFiles(imageDir, "parameter.txt", SearchOption.TopDirectoryOnly))
            .FirstOrDefault();
        return exact is not null
            ? exact
            : Directory.EnumerateFiles(imageDir, "parameter*", SearchOption.TopDirectoryOnly)
            .FirstOrDefault(f => !Path.GetExtension(f).Equals(".xml", StringComparison.OrdinalIgnoreCase));
    }

    private const uint RkfpMagic = 0x50464B52;

    private const int RkfpHeaderLength = 36;

    private const int RkfpEntryNameBytes = 32;

    private const int MaxRkfpEntries = 128;

    private const int RkfpHeaderSectors = 36;

    private const int GptPrimarySectors = 34;

    private const int GptBackupSectors = 33;

    private static readonly byte[] RkdlBasicDataPartitionTypeBytes =
        new Guid("EBD0A0A2-B9E5-4433-87C0-68B6B72699C7").ToByteArray();
}

/// <summary>
/// Flash operation result.
/// <para>刷写操作结果。</para>
/// </summary>
public sealed class FlashResult
{
    /// <summary>
    /// Gets or sets whether the flash succeeded.
    /// <para>获取或设置刷写是否成功。</para>
    /// </summary>
    /// <value>Whether the flash succeeded. <para>刷写是否成功。</para></value>
    public bool Success { get; set; }

    /// <summary>
    /// Gets or sets the result summary (description on success, or the failure reason).
    /// <para>获取或设置结果摘要（成功时的描述或失败原因）。</para>
    /// </summary>
    /// <value>The description on success or the failure reason. <para>成功时的描述或失败原因。</para></value>
    public string Summary { get; set; } = string.Empty;
}

/// <summary>
/// Flash progress notification, aligned with <see cref="FlashProgressMessage"/> fields.
/// <para>刷写进度通知，与 <see cref="FlashProgressMessage"/> 字段对齐。</para>
/// </summary>
/// <param name="partition">The partition being flashed, or null. <para>正在刷写的分区，可为 null。</para></param>
/// <param name="percent">The progress percent from 0 to 100. <para>0 到 100 的进度百分比。</para></param>
/// <param name="status">The status text. <para>状态文本。</para></param>
/// <param name="bytesCompleted">Cumulative bytes completed for the current transfer, or null when byte counters are unavailable.
/// <para>当前传输已完成的累计字节数；无字节计数时为 null。</para></param>
/// <param name="totalBytes">Total bytes of the current transfer, or null when byte counters are unavailable.
/// <para>当前传输的总字节数；无字节计数时为 null。</para></param>
public sealed class FlashProgress(string? partition, int percent, string status,
    long? bytesCompleted = null, long? totalBytes = null)
{
    /// <summary>
    /// Gets the partition being flashed; null when not partition-specific.
    /// <para>正在刷写的分区；非分区级时为 null。</para>
    /// </summary>
    /// <value>The partition name, or null for a phase-level entry. <para>分区名，阶段级条目时为 null。</para></value>
    public string? Partition { get; } = partition;

    /// <summary>
    /// Gets the progress percent (0-100).
    /// <para>获取进度百分比（0-100）。</para>
    /// </summary>
    /// <value>The progress percent from 0 to 100. <para>0 到 100 的进度百分比。</para></value>
    public int Percent { get; } = percent;

    /// <summary>
    /// Gets the status text.
    /// <para>获取状态文本。</para>
    /// </summary>
    /// <value>The status text describing the current phase. <para>描述当前阶段的状态文本。</para></value>
    public string Status { get; } = status;

    /// <summary>
    /// Gets the cumulative bytes completed for the current transfer; null when byte counters are unavailable.
    /// <para>获取当前传输已完成的累计字节数；无字节计数时为 null。</para>
    /// </summary>
    /// <value>The completed byte count, or null. <para>已完成的字节数，或 null。</para></value>
    public long? BytesCompleted { get; } = bytesCompleted;

    /// <summary>
    /// Gets the total bytes of the current transfer; null when byte counters are unavailable.
    /// <para>获取当前传输的总字节数；无字节计数时为 null。</para>
    /// </summary>
    /// <value>The total byte count, or null. <para>总字节数，或 null。</para></value>
    public long? TotalBytes { get; } = totalBytes;
}

/// <summary>Identifies which on-device layout a partition-table probe matched.
/// <para>标识分区表探测命中的设备端布局。</para></summary>
public enum RkdlDeviceTableSource
{
    /// <summary>A GPT header at LBA 0. <para>LBA 0 处的 GPT 头。</para></summary>
    Gpt,

    /// <summary>The vendor private <c>RKFP</c> GPT variant at LBA 0.
    /// <para>LBA 0 处的厂商私有 <c>RKFP</c> GPT 变体。</para></summary>
    Rkfp,

    /// <summary>The PARM-wrapped parameter at the fixed vendor address.
    /// <para>固定厂商地址处 PARM 封装的 parameter。</para></summary>
    Parameter,

    /// <summary>The raw parameter at the <see cref="RockchipParmContainer.LegacyParameterStartLba"/> address.
    /// <para>位于 <see cref="RockchipParmContainer.LegacyParameterStartLba"/> 地址的裸 parameter。</para></summary>
    LegacyParameter
}

/// <summary>
/// The partition layout probed from the storage an RKDL device currently answers from.
/// <para>从 RKDL 设备当前应答的存储上探测到的分区布局。</para>
/// </summary>
/// <param name="Source">The layout that matched. <para>命中的布局。</para></param>
/// <param name="Partitions">The decoded partitions in table order. <para>按表内顺序解码出的分区。</para></param>
public sealed record RkdlDeviceTable(RkdlDeviceTableSource Source, IReadOnlyList<RockchipPartition> Partitions);