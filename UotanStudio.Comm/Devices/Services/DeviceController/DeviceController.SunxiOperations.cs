using UotanStudio.Comm.Contracts;
using UotanStudio.Comm.Devices.Operations;
using UotanStudio.Comm.Protocols.Sunxi;
using UotanStudio.Core.IO;
using UotanStudio.Firmware.Formats.AllwinnerImageWty;

namespace UotanStudio.Comm.Devices.Services;

/// <summary>
/// Allwinner multi-step work orchestrated inside Comm: the host states what it wants done and Comm owns the device,
/// the session and the release, so no lease crosses the boundary.
/// <para>在 Comm 内部编排的全志多步工作：宿主只说明要做什么，Comm 持有设备、会话与释放，因此没有租约跨过边界。</para>
/// </summary>
public sealed partial class DeviceController
{
    /// <summary>
    /// Reads the identity and, in FES mode, the storage and security answers a status row shows. A failed flash-size
    /// probe only leaves that value empty, because some media cannot answer it without a flash-controller switch.
    /// <para>读取身份；FES 模式下再读取状态行显示的存储与安全应答。闪存容量探测失败只会让该值留空，因为部分介质
    /// 在未切换闪存控制器前无法应答。</para>
    /// </summary>
    /// <param name="deviceKey">Stable key of the Allwinner endpoint. <para>全志端点的稳定键。</para></param>
    /// <param name="cancellationToken">Cancels the query. <para>取消本次查询。</para></param>
    /// <returns>The reported identity and service answers. <para>上报的身份与服务应答。</para></returns>
    public Task<SunxiServiceStatus> QuerySunxiStatusAsync(string deviceKey,
        CancellationToken cancellationToken = default)
        => RunSunxiAsync(deviceKey, async (session, token) =>
        {
            if (!session.IsFes)
            {
                return new SunxiServiceStatus(session.Identity, null, null, null);
            }

            var fes = session.Fes;
            var storage = await fes.QueryStorageAsync(token).ConfigureAwait(false);
            uint? secure = null;
            uint? sectors = null;
            try
            {
                secure = await fes.QuerySecureAsync(token).ConfigureAwait(false);
            }
            catch (SunxiEfexException)
            {
            }

            try
            {
                sectors = await fes.ProbeFlashSizeWithControllerOffAsync(storage, token).ConfigureAwait(false);
            }
            catch (SunxiEfexException)
            {
            }

            return new SunxiServiceStatus(session.Identity, storage, sectors, secure);
        }, cancellationToken);

    /// <summary>
    /// Probes the flash capacity with the controller explicitly closed or opened, which is the only way to tell a
    /// medium the service cannot size from one it sizes only while its controller is off.
    /// <para>在显式关闭或打开控制器的状态下探测闪存容量，这是区分"服务无法测容的介质"与"仅在控制器关闭时才能测容
    /// 的介质"的唯一办法。</para>
    /// </summary>
    /// <param name="deviceKey">Stable key of the endpoint; it must answer as FES.
    /// <para>端点的稳定键；必须以 FES 应答。</para></param>
    /// <param name="storageType">Storage type word the device reported.
    /// <para>设备上报的存储类型字。</para></param>
    /// <param name="controllerOn">Whether to leave the controller open while probing.
    /// <para>探测时是否让控制器保持打开。</para></param>
    /// <param name="cancellationToken">Cancels the switch and the probe.
    /// <para>取消控制器切换与容量探测。</para></param>
    /// <returns>The capacity in 512-byte sectors. <para>扇区容量。</para></returns>
    /// <exception cref="InvalidOperationException">The device is not running FES.
    /// <para>设备未运行 FES。</para></exception>
    public Task<uint> ProbeSunxiCapacityAsync(string deviceKey, uint storageType, bool controllerOn,
        CancellationToken cancellationToken = default)
        => RunSunxiAsync(deviceKey, async (session, token) =>
        {
            RequireSunxiFes(session);
            await session.Fes.SetFlashAsync(storageType, controllerOn, token).ConfigureAwait(false);
            return await session.Fes.ProbeFlashSizeAsync(token).ConfigureAwait(false);
        }, cancellationToken);

    /// <summary>
    /// Reads the vendor MBR partition table (the 16 KiB starting at sector 0) straight off FES storage.
    /// <para>直接从 FES 存储读取厂商 MBR 分区表（扇区 0 起的 16 KiB）。</para>
    /// </summary>
    /// <param name="deviceKey">Stable key of the endpoint; it must answer as FES.
    /// <para>端点的稳定键；必须以 FES 应答。</para></param>
    /// <param name="cancellationToken">Cancels the read. <para>取消本次读取。</para></param>
    /// <returns>The raw table bytes. <para>原始表字节。</para></returns>
    public Task<byte[]> ReadSunxiMbrAsync(string deviceKey, CancellationToken cancellationToken = default)
        => RunSunxiAsync(deviceKey, async (session, token) =>
        {
            RequireSunxiFes(session);
            var table = new byte[SunxiMbrTable.TableSize];
            await session.Fes.UploadAsync(0, table, SunxiFesDataTag.Flash, token).ConfigureAwait(false);
            return table;
        }, cancellationToken);

    /// <summary>
    /// Reads the requested partitions off FES storage in one operation: every request streams its range into a
    /// temporary sibling of its destination file and moves the file into place only after the whole range arrived.
    /// <para>在一次操作内从 FES 存储读取请求的分区：每个请求把区间流式写入目标文件的临时同目录文件，整段到达后才
    /// 移动到位。</para>
    /// </summary>
    /// <param name="deviceKey">Stable key of the endpoint; it must answer as FES.
    /// <para>端点的稳定键；必须以 FES 应答。</para></param>
    /// <param name="requests">Partitions to pull, with their first sector, byte count and destination file.
    /// <para>待拉取的分区，含首扇区、字节数与目标文件。</para></param>
    /// <param name="progress">Optional per-partition byte progress. <para>可选的逐分区字节进度。</para></param>
    /// <param name="cancellationToken">Cancels the reads and the moves. <para>取消读取与移动。</para></param>
    /// <returns>A task completing when every request landed. <para>每个请求都落盘后完成的任务。</para></returns>
    public Task ReadSunxiPartitionsAsync(string deviceKey, IReadOnlyList<SunxiPartitionReadRequest> requests,
        IProgress<SunxiFlashProgress>? progress, CancellationToken cancellationToken = default)
    {
        ArgumentNullException.ThrowIfNull(requests);
        if (requests.Count == 0)
        {
            return Task.CompletedTask;
        }

        var batch = requests.ToArray();
        foreach (var request in batch)
        {
            cancellationToken.ThrowIfCancellationRequested();
            ArgumentNullException.ThrowIfNull(request);
            SunxiFesSession.ValidateUploadRange(request.FirstSector, request.ByteCount);
        }

        return RunSunxiAsync(deviceKey, async (session, token) =>
        {
            RequireSunxiFes(session);
            foreach (var request in batch)
            {
                token.ThrowIfCancellationRequested();
                var directory = Path.GetDirectoryName(Path.GetFullPath(request.DestinationPath)) ?? string.Empty;
                var temporary = Path.Combine(directory,
                    "." + Path.GetFileName(request.DestinationPath) + "." + Guid.NewGuid().ToString("N") + ".tmp");
                try
                {
                    await using (var output = File.Create(temporary))
                    {
                        var inner = progress is null
                            ? null
                            : new Progress<long>(done => progress.Report(
                                new SunxiFlashProgress("upload", request.Name, done, request.ByteCount,
                                    "Reading partition '" + request.Name + "'.")));
                        await session.Fes.UploadStreamAsync(request.FirstSector, output, request.ByteCount, inner,
                            token).ConfigureAwait(false);
                    }

                    AtomicPublish.Publish(temporary, request.DestinationPath);
                }
                catch
                {
                    try
                    {
                        File.Delete(temporary);
                    }
                    catch (Exception cleanup) when (cleanup is IOException or UnauthorizedAccessException)
                    {
                    }

                    throw;
                }
            }

            return true;
        }, cancellationToken);
    }

    /// <summary>Reads device memory through the FEL session. <para>经 FEL 会话读取设备内存。</para></summary>
    /// <param name="deviceKey">Stable key of the endpoint. <para>端点的稳定键。</para></param>
    /// <param name="address">First source address. <para>首个源地址。</para></param>
    /// <param name="length">Byte count to read; must be positive. <para>要读取的字节数；必须为正。</para></param>
    /// <param name="cancellationToken">Cancels the read. <para>取消本次读取。</para></param>
    /// <returns>The bytes read from <paramref name="address"/>. <para>从 <paramref name="address"/> 读到的字节。</para></returns>
    public Task<byte[]> ReadSunxiMemoryAsync(string deviceKey, uint address, int length,
        CancellationToken cancellationToken = default)
    {
        ArgumentOutOfRangeException.ThrowIfNegativeOrZero(length);
        return RunSunxiAsync(deviceKey, async (session, token) =>
        {
            RequireSunxiFel(session);
            var buffer = new byte[length];
            await session.Fel.ReadAsync(address, buffer, token).ConfigureAwait(false);
            return buffer;
        }, cancellationToken);
    }

    /// <summary>Writes host bytes into device memory through the FEL session.
    /// <para>经 FEL 会话把主机字节写入设备内存。</para></summary>
    /// <param name="deviceKey">Stable key of the endpoint. <para>端点的稳定键。</para></param>
    /// <param name="address">First destination address. <para>首个目标地址。</para></param>
    /// <param name="data">Bytes to write; must not be empty. <para>待写入的字节；不能为空。</para></param>
    /// <param name="cancellationToken">Cancels the write. <para>取消本次写入。</para></param>
    /// <returns>A task that completes when every stage is acknowledged.
    /// <para>所有阶段都被确认后完成的任务。</para></returns>
    public Task WriteSunxiMemoryAsync(string deviceKey, uint address, ReadOnlyMemory<byte> data,
        CancellationToken cancellationToken = default)
    {
        if (data.IsEmpty)
        {
            throw new ArgumentException("A memory write needs at least one byte.", nameof(data));
        }

        return RunSunxiAsync(deviceKey, async (session, token) =>
        {
            RequireSunxiFel(session);
            await session.Fel.WriteAsync(address, data, token).ConfigureAwait(false);
            return true;
        }, cancellationToken);
    }

    /// <summary>Calls an address through the FEL session; the caller writes the code first.
    /// <para>经 FEL 会话调用一个地址；调用方负责先写入代码。</para></summary>
    /// <param name="deviceKey">Stable key of the endpoint. <para>端点的稳定键。</para></param>
    /// <param name="address">Entry address. <para>入口地址。</para></param>
    /// <param name="cancellationToken">Cancels the command. <para>取消本次命令。</para></param>
    /// <returns>A task that completes when the device acknowledged the call.
    /// <para>设备确认调用后完成的任务。</para></returns>
    public Task ExecuteSunxiAsync(string deviceKey, uint address, CancellationToken cancellationToken = default)
        => RunSunxiAsync(deviceKey, async (session, token) =>
        {
            RequireSunxiFel(session);
            await session.Fel.ExecuteAsync(address, token).ConfigureAwait(false);
            return true;
        }, cancellationToken);

    /// <summary>
    /// Leaves the FES service by asking it to reboot, which is the only way back to the boot ROM from the host: a
    /// device that answered as FES has already replaced its ROM code in DRAM, so no command returns it to FEL
    /// without a power cycle. <para>通过请求 FES 服务重启来离开 FES，这是从主机侧回到引导 ROM 的唯一途径：已以 FES
    /// 应答的设备已经把其 ROM 代码换到 DRAM 中运行，因此除断电外没有命令能让它回到 FEL。</para>
    /// </summary>
    /// <param name="deviceKey">Stable key of the endpoint answering as FES.
    /// <para>以 FES 应答的端点的稳定键。</para></param>
    /// <param name="cancellationToken">Cancels the request. <para>取消本次请求。</para></param>
    /// <returns>A task that completes once the service accepted the reboot request.
    /// <para>服务接受重启请求后完成的任务。</para></returns>
    public Task RebootSunxiServiceAsync(string deviceKey, CancellationToken cancellationToken = default)
        => RunSunxiAsync(deviceKey, async (session, token) =>
        {
            if (!session.IsFes)
            {
                throw new InvalidOperationException(
                    "The device reports mode " + session.Mode + " but rebooting requires FES mode.");
            }

            await session.Fes.SetToolModeAsync(SunxiToolMode.Normal, SunxiToolMode.Reboot, token)
                .ConfigureAwait(false);
            return true;
        }, cancellationToken);

    /// <summary>
    /// Runs one Allwinner image against a FES endpoint: loads the download plan, applies the selected erase and
    /// partition scope, switches flash access around the partition writes and requests the completion tool mode.
    /// <para>在 FES 端点上运行一个全志镜像：加载下载计划、应用所选的擦除与分区范围、在分区写入前后切换闪存访问，
    /// 并请求完成用的工具模式。</para>
    /// </summary>
    /// <param name="deviceKey">Stable key of the endpoint; it must answer as FES.
    /// <para>端点的稳定键；必须以 FES 应答。</para></param>
    /// <param name="imagePath">Vendor package or card image to write. <para>待写入的厂商包或卡镜像。</para></param>
    /// <param name="options">Flash scope, confirmation and completion mode.
    /// <para>烧录范围、确认短语与完成模式。</para></param>
    /// <param name="progress">Optional progress sink. <para>可选的进度接收器。</para></param>
    /// <param name="cancellationToken">Cancels opening, the plan load and the run.
    /// <para>取消打开、计划加载与运行。</para></param>
    /// <returns>A task completing when the image was written. <para>镜像写入完成后完成的任务。</para></returns>
    /// <exception cref="FileNotFoundException">The image does not exist. <para>镜像不存在。</para></exception>
    public Task FlashSunxiAsync(string deviceKey, string imagePath, SunxiFlashOptions options,
        IProgress<SunxiFlashProgress>? progress, CancellationToken cancellationToken = default)
    {
        ArgumentNullException.ThrowIfNull(options);
        if (!File.Exists(imagePath))
        {
            throw new FileNotFoundException("The Allwinner image '" + imagePath + "' does not exist.", imagePath);
        }

        return RunSunxiAsync(deviceKey, async (session, token) =>
        {
            if (!session.IsFes)
            {
                throw new InvalidOperationException(
                    "The device reports mode " + session.Mode + " but flashing requires FES mode.");
            }

            using var plan = await Task.Run(() => SunxiFlashPlan.Load(imagePath, token), token)
                .ConfigureAwait(false);
            await new SunxiFlasher(plan, options).ExecuteAsync(session.Fes, progress, token).ConfigureAwait(false);
            return true;
        }, cancellationToken);
    }

    private Task<TResult> RunSunxiAsync<TResult>(string deviceKey,
        Func<SunxiDeviceSession, CancellationToken, Task<TResult>> body, CancellationToken cancellationToken)
        => Operations.RunAsync(new DeviceOperationRequest
        {
            DeviceKey = deviceKey,
            Kind = DeviceSessionKind.Sunxi,
        }, async (lease, token) =>
        {
            if (!lease.TryGetSession<SunxiDeviceSession>(out var session))
            {
                throw new IOException("The selected device does not expose a Sunxi session.");
            }

            return await body(session, token).ConfigureAwait(false);
        }, cancellationToken);

    private static void RequireSunxiFel(SunxiDeviceSession session)
    {
        if (!session.IsFel)
        {
            throw new InvalidOperationException(
                "The device reports mode " + session.Mode + " but this operation requires FEL mode.");
        }
    }

    private static void RequireSunxiFes(SunxiDeviceSession session)
    {
        if (!session.IsFes)
        {
            throw new InvalidOperationException(
                "The device reports mode " + session.Mode + " but this operation requires FES mode.");
        }
    }
}