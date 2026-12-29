using UotanStudio.Comm.Contracts;
using UotanStudio.Comm.Devices.Operations;
using UotanStudio.Comm.Protocols.Unisoc;

using UotanStudio.Core.IO;

namespace UotanStudio.Comm.Devices.Services;

/// <summary>
/// UNISOC multi-step work orchestrated inside Comm. The host states what it wants done; Comm owns the device, runs
/// the plan and returns the result, so no session or lease crosses the boundary.
/// <para>在 Comm 内部编排的紫光展锐多步工作。宿主只说明要做什么；Comm 持有设备、执行计划并返回结果，因此没有会话或
/// 租约跨过边界。</para>
/// </summary>
public sealed partial class DeviceController
{
    /// <summary>Reads the loader-stage identity the handshake captured; no extra device command is issued.
    /// <para>读取握手捕获的加载阶段身份；不再发出额外设备命令。</para>
    /// </summary>
    /// <param name="deviceKey">Stable key of the UNISOC endpoint. <para>紫光端点的稳定键。</para></param>
    /// <param name="cancellationToken">Cancels the query. <para>取消本次查询。</para></param>
    /// <returns>The handshake identity. <para>握手身份。</para></returns>
    /// <exception cref="IOException">The endpoint exposes no UNISOC session.
    /// <para>端点未提供紫光会话。</para></exception>
    public Task<UnisocDeviceStatus> QueryUnisocStatusAsync(string deviceKey,
        CancellationToken cancellationToken = default)
        => RunUnisocAsync(deviceKey, static (session, token) =>
            Task.FromResult(new UnisocDeviceStatus(session.Stage, session.Identity.Version,
                session.Identity.SecureBoot)), cancellationToken);

    /// <summary>Reads the chip UID. <para>读取芯片 UID。</para></summary>
    /// <param name="deviceKey">Stable key of the UNISOC endpoint. <para>紫光端点的稳定键。</para></param>
    /// <param name="cancellationToken">Cancels the query. <para>取消本次查询。</para></param>
    /// <returns>The raw UID bytes. <para>原始 UID 字节。</para></returns>
    public Task<byte[]> ReadUnisocChipUidAsync(string deviceKey, CancellationToken cancellationToken = default)
        => RunUnisocAsync(deviceKey, static (session, token) => session.ReadChipUidAsync(token), cancellationToken);

    /// <summary>Resolves the partitions the device exposes: the validated <c>user_partition</c> GPT when present,
    /// otherwise the native table. <para>解析设备暴露的分区：有校验通过的 <c>user_partition</c> GPT 时用它，否则用原生表。</para>
    /// </summary>
    /// <param name="deviceKey">Stable key of the endpoint; it must be connected to FDL2.
    /// <para>端点的稳定键；必须已连接到 FDL2。</para></param>
    /// <param name="cancellationToken">Cancels the resolution. <para>取消解析。</para></param>
    /// <returns>The resolved partition targets. <para>解析出的分区目标。</para></returns>
    public Task<IReadOnlyList<UnisocPartitionTarget>> ResolveUnisocPartitionsAsync(string deviceKey,
        CancellationToken cancellationToken = default)
        => RunUnisocAsync(deviceKey,
            static (session, token) => new UnisocFlasher(session).ResolvePartitionsAsync(token), cancellationToken);

    /// <summary>
    /// Reads the requested partitions in one operation; every request streams into a temporary sibling and moves the
    /// file into place only after the whole range arrived. <para>在一次操作内读取请求的分区；每个请求流式写入临时同目录
    /// 文件，整段到达后才移动到位。</para>
    /// </summary>
    /// <param name="deviceKey">Stable key of the endpoint. <para>端点的稳定键。</para></param>
    /// <param name="requests">Partitions to pull. <para>待拉取的分区。</para></param>
    /// <param name="progress">Optional per-partition byte progress. <para>可选的逐分区字节进度。</para></param>
    /// <param name="cancellationToken">Cancels the reads and the moves. <para>取消读取与移动。</para></param>
    /// <returns>A task completing when every request landed. <para>每个请求都落盘后完成的任务。</para></returns>
    public Task ReadUnisocPartitionsAsync(string deviceKey, IReadOnlyList<UnisocPartitionReadRequest> requests,
        IProgress<UnisocFlashProgress>? progress, CancellationToken cancellationToken = default)
    {
        ArgumentNullException.ThrowIfNull(requests);
        if (requests.Count == 0)
        {
            return Task.CompletedTask;
        }

        return RunUnisocAsync(deviceKey, async (session, token) =>
        {
            var storage = session.OpenStorage();
            foreach (var request in requests)
            {
                await SaveUnisocPartitionAsync(storage, request, progress, token).ConfigureAwait(false);
            }

            return true;
        }, cancellationToken);
    }

    internal static async Task SaveUnisocPartitionAsync(UnisocStorageSession storage, UnisocPartitionReadRequest request,
        IProgress<UnisocFlashProgress>? progress, CancellationToken token)
    {
        token.ThrowIfCancellationRequested();
        var target = Path.GetFullPath(request.DestinationPath);
        var temporary = TempFileHelper.CreateAdjacentPath(target);
        progress?.Report(new UnisocFlashProgress(UnisocFlashPhase.Flash, request.Name, 0, request.Length));
        var output = new FileStream(temporary, FileMode.CreateNew, FileAccess.Write, FileShare.None, 65536, FileOptions.Asynchronous);
        try
        {
            await using (output.ConfigureAwait(false))
            {
                var byteProgress = new ReadByteProgress(request.Name, request.Length, progress);
                var read = await storage.ReadPartitionAsync(request.Name, request.Offset, request.Length,
                    output, token, byteProgress).ConfigureAwait(false);
                if (read != request.Length)
                {
                    throw new EndOfStreamException($"Incomplete Unisoc backup of {request.Name}: received {read} of {request.Length} bytes.");
                }
            }

            token.ThrowIfCancellationRequested();
        }
        catch
        {
            TempFileHelper.SafeDelete(temporary);
            throw;
        }

        AtomicPublish.Publish(temporary, target);
        progress?.Report(new UnisocFlashProgress(UnisocFlashPhase.Flash, request.Name, request.Length, request.Length));
    }

    /// <summary>
    /// Erases the named partitions without writing any image: the plan's loaders bring the link to FDL2 and each
    /// partition is erased in turn. NV partitions are skipped rather than aborting the run.
    /// <para>擦除指定分区而不写入任何镜像：计划的加载器把链路提升到 FDL2，随后逐个擦除。NV 分区被跳过而不是中断运行。</para>
    /// </summary>
    /// <param name="deviceKey">Stable key of the endpoint. <para>端点的稳定键。</para></param>
    /// <param name="packagePath">PAC package that supplies the loaders. <para>提供加载器的 PAC 包。</para></param>
    /// <param name="partitionNames">Partition names to erase. <para>要擦除的分区名。</para></param>
    /// <param name="confirmation">The exact flash confirmation phrase. <para>精确的刷写确认短语。</para></param>
    /// <param name="progress">Optional progress sink. <para>可选的进度接收器。</para></param>
    /// <param name="cancellationToken">Cancels the run. <para>取消本次运行。</para></param>
    /// <returns>A task completing when every requested partition was erased or skipped.
    /// <para>每个请求的分区都被擦除或跳过后完成的任务。</para></returns>
    /// <exception cref="ArgumentException">The confirmation phrase does not match.
    /// <para>确认短语不匹配。</para></exception>
    /// <exception cref="FileNotFoundException">The package does not exist. <para>包不存在。</para></exception>
    public Task EraseUnisocPartitionsAsync(string deviceKey, string packagePath,
        IReadOnlyList<string> partitionNames, string confirmation, IProgress<UnisocFlashProgress>? progress,
        CancellationToken cancellationToken = default)
    {
        ArgumentNullException.ThrowIfNull(partitionNames);
        if (!string.Equals(confirmation, UnisocFlashOptions.ConfirmationPhrase, StringComparison.Ordinal))
        {
            throw new ArgumentException("The erase request is not confirmed with the exact phrase.",
                nameof(confirmation));
        }

        if (!File.Exists(packagePath))
        {
            throw new FileNotFoundException("The UNISOC package '" + packagePath + "' does not exist.", packagePath);
        }

        return RunUnisocAsync(deviceKey, async (session, token) =>
        {
            using var plan = await Task.Run(() => UnisocFlashPlan.Load(packagePath, token), token)
                .ConfigureAwait(false);
            var storage = session.OpenStorage();
            foreach (var name in partitionNames)
            {
                token.ThrowIfCancellationRequested();
                if (name.Contains("nv", StringComparison.OrdinalIgnoreCase))
                {
                    progress?.Report(new UnisocFlashProgress(UnisocFlashPhase.Skip, name, 0, 0,
                        "NV partitions are never erased."));
                    continue;
                }

                progress?.Report(new UnisocFlashProgress(UnisocFlashPhase.Erase, name, 0, 0));
                await storage.ErasePartitionAsync(name, confirmation, token).ConfigureAwait(false);
            }

            return true;
        }, cancellationToken);
    }

    /// <summary>Runs one PAC package against the endpoint. <para>在端点上运行一个 PAC 包。</para></summary>
    /// <param name="deviceKey">Stable key of the endpoint. <para>端点的稳定键。</para></param>
    /// <param name="packagePath">PAC package to write. <para>待写入的 PAC 包。</para></param>
    /// <param name="options">Flash scope, confirmation and completion mode.
    /// <para>烧录范围、确认短语与完成模式。</para></param>
    /// <param name="selectedNames">Partition names to write; <see langword="null"/> writes every matching image.
    /// <para>要写入的分区名；<see langword="null"/> 表示写入全部匹配镜像。</para></param>
    /// <param name="progress">Optional progress sink. <para>可选的进度接收器。</para></param>
    /// <param name="cancellationToken">Cancels opening, the plan load and the run.
    /// <para>取消打开、计划加载与运行。</para></param>
    /// <param name="externalImages">Per-partition external image overrides.
    /// <para>逐分区的外部镜像覆盖。</para></param>
    /// <returns>A task completing when the package finished. <para>包执行完成后完成的任务。</para></returns>
    /// <exception cref="FileNotFoundException">The package does not exist. <para>包不存在。</para></exception>
    public Task FlashUnisocAsync(string deviceKey, string packagePath, UnisocFlashOptions options,
        IReadOnlyList<string>? selectedNames, IProgress<UnisocFlashProgress>? progress,
        CancellationToken cancellationToken = default,
        IReadOnlyDictionary<string, string>? externalImages = null)
    {
        ArgumentNullException.ThrowIfNull(options);
        if (!File.Exists(packagePath))
        {
            throw new FileNotFoundException("The UNISOC package '" + packagePath + "' does not exist.", packagePath);
        }

        return RunUnisocAsync(deviceKey, async (session, token) =>
        {
            using var plan = await Task.Run(() => UnisocFlashPlan.Load(packagePath, token), token)
                .ConfigureAwait(false);
            await new UnisocFlasher(session, progress)
                .ExecuteAsync(plan, options, selectedNames, token, externalImages).ConfigureAwait(false);
            return true;
        }, cancellationToken);
    }

    private Task<TResult> RunUnisocAsync<TResult>(string deviceKey,
        Func<UnisocDeviceSession, CancellationToken, Task<TResult>> body, CancellationToken cancellationToken)
        => Operations.RunAsync(new DeviceOperationRequest
        {
            DeviceKey = deviceKey,
            Kind = DeviceSessionKind.Unisoc,
        }, async (lease, token) =>
        {
            if (!lease.TryGetSession<UnisocDeviceSession>(out var session))
            {
                throw new IOException("The selected device does not expose a UNISOC session.");
            }

            return await body(session, token).ConfigureAwait(false);
        }, cancellationToken);

    private sealed class ReadByteProgress(string name, long total, IProgress<UnisocFlashProgress>? progress)
        : IProgress<long>
    {
        public void Report(long value)
            => progress?.Report(new UnisocFlashProgress(UnisocFlashPhase.Flash, name, value, total));
    }
}