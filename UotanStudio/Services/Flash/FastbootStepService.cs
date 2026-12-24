using UotanStudio.Services.Devices;

namespace UotanStudio.Services.Flash;

/// <summary>Executes non-image steps from a validated plan on a selected Fastboot device.<para>在所选 Fastboot 设备上执行已校验计划中的非镜像步骤。</para></summary>
public static class FastbootStepService
{
    /// <summary>Deletes only device-reported logical COW partitions in Fastbootd.<para>在 Fastbootd 中只删除设备上报的逻辑 COW 分区。</para></summary>
    /// <param name="device">The Fastboot device to change.<para>要改动的 Fastboot 设备。</para></param>
    /// <param name="ct">Token cancelling the removal.<para>用于取消删除的令牌。</para></param>
    /// <returns>The number of logical partitions deleted.<para>被删除的逻辑分区数量。</para></returns>
    public static Task<int> DeleteCowAsync(DetectedDevice device, CancellationToken ct)
    {
        if (device.Protocol != DeviceProtocolKind.Fastboot)
        {
            throw new ArgumentException("A Fastboot device is required.", nameof(device));
        }

        return Task.Run(() =>
        {
            ct.ThrowIfCancellationRequested();
            return App.DeviceMonitor.RunFastboot(device, session =>
            {
                if (session.GetVariable("is-userspace", useCache: false) != "yes")
                {
                    throw new InvalidOperationException("COW partition removal requires fastbootd.");
                }
                var names = ParseCowPartitions(session.GetAllVariables());
                foreach (var name in names)
                {
                    ct.ThrowIfCancellationRequested();
                    session.DeleteLogicalPartition(name).ThrowIfFailed();
                }
                return names.Count;
            }, ct);
        }, ct);
    }

    /// <summary>Filters getvar:all to specifically reported logical COW partitions.<para>从 getvar:all 结果中筛出明确上报的逻辑 COW 分区。</para></summary>
    /// <param name="variables">Reported device variables to filter.<para>要筛选的设备上报变量。</para></param>
    /// <returns>The distinct logical COW partition names.<para>去重后的逻辑 COW 分区名。</para></returns>
    public static IReadOnlyList<string> ParseCowPartitions(IReadOnlyDictionary<string, string> variables)
    {
        const string prefix = "is-logical:";
        return [.. variables.Where(pair => pair.Key.StartsWith(prefix, StringComparison.OrdinalIgnoreCase) &&
                                       pair.Value.Equals("yes", StringComparison.OrdinalIgnoreCase))
            .Select(pair => pair.Key[prefix.Length..])
            .Where(name => name.Length is > 4 and <= 128 &&
                           name.EndsWith("-cow", StringComparison.OrdinalIgnoreCase) &&
                           name.All(c => char.IsAsciiLetterOrDigit(c) || c is '_' or '-'))
            .Distinct(StringComparer.OrdinalIgnoreCase)
            .Order(StringComparer.OrdinalIgnoreCase)];
    }

    /// <summary>Returns failure as an exception; no external process or shell is used.<para>失败以异常返回，不使用外部进程或 shell。</para></summary>
    /// <param name="device">The Fastboot device to drive.<para>要驱动的 Fastboot 设备。</para></param>
    /// <param name="step">The validated non-image step to run.<para>要执行的已校验非镜像步骤。</para></param>
    /// <param name="ct">Token cancelling the step.<para>用于取消步骤的令牌。</para></param>
    /// <remarks>
    /// A <c>create</c> step uses <see cref="FlashStep.ImageLength"/> as the logical partition
    /// size, creates the partition with it and then resizes it to the same size. A create step that
    /// carries no size fails explicitly: <c>create-logical-partition</c> is never sent with size 0.
    /// <para><c>create</c> 步骤把 <see cref="FlashStep.ImageLength"/> 作为逻辑分区尺寸，以该尺寸创建
    /// 分区后再调整到同一尺寸。未携带尺寸的 create 步骤会明确失败：绝不会以 size 0 发送
    /// <c>create-logical-partition</c>。</para>
    /// </remarks>
    /// <exception cref="NotSupportedException">A <c>create</c> step carries no logical partition size.
    /// <para><c>create</c> 步骤未携带逻辑分区尺寸。</para></exception>
    public static Task ExecuteAsync(DetectedDevice device, FlashStep step, CancellationToken ct)
    {
        if (device.Protocol != DeviceProtocolKind.Fastboot)
        {
            throw new ArgumentException("A Fastboot device is required.", nameof(device));
        }

        return Task.Run(() =>
        {
            ct.ThrowIfCancellationRequested();
            App.DeviceMonitor.RunFastboot(device, session =>
            {
                switch (step.Command)
                {
                    case "create":
                    case "delete":
                        if (session.GetVariable("is-userspace", useCache: false) != "yes")
                        {
                            throw new InvalidOperationException("Logical partition operations require fastbootd.");
                        }
                        var name = ResolveLogicalPartitionName(step.Partition,
                            session.GetVariable("current-slot", useCache: false));
                        ct.ThrowIfCancellationRequested();
                        if (step.Command == "create")
                        {
                            if (step.ImageLength <= 0)
                            {
                                throw new NotSupportedException(
                                    "The flash step carries no logical partition size, so create-logical-partition is not sent with size 0. 刷写步骤未携带逻辑分区尺寸，不会以 size 0 发送 create-logical-partition。");
                            }

                            session.CreateLogicalPartition(name, step.ImageLength).ThrowIfFailed();
                            session.ResizeLogicalPartition(name, step.ImageLength).ThrowIfFailed();
                        }
                        else
                        {
                            session.DeleteLogicalPartition(name).ThrowIfFailed();
                        }
                        break;
                    case "set_active":
                        var target = string.Equals(step.Partition, "other", StringComparison.Ordinal)
                            ? ResolveSetActiveTarget(step.Partition,
                                session.GetVariable("current-slot", useCache: false))
                            : ResolveSetActiveTarget(step.Partition, null);
                        ct.ThrowIfCancellationRequested();
                        session.SetActiveSlot(target).ThrowIfFailed();
                        break;
                    case "reboot":
                        ct.ThrowIfCancellationRequested();
                        session.Reboot().ThrowIfFailed();
                        break;
                    default:
                        throw new InvalidDataException($"Unsupported step: {step.Command}");
                }
            }, ct);
        }, ct);
    }

    /// <summary>
    /// Resolves the logical partition name from a base name and the normalized current slot: a slot-capable
    /// base name receives <c>_a</c> or <c>_b</c>, while a name already carrying an explicit slot suffix is kept.
    /// <para>由基础名与归一化后的当前槽位解析逻辑分区名：支持槽位的基础名追加 <c>_a</c> 或 <c>_b</c>，
    /// 已带显式槽位后缀的名称则保持不变。</para>
    /// </summary>
    /// <param name="partition">Partition name from the flash step. <para>刷写步骤中的分区名。</para></param>
    /// <param name="currentSlot">Raw value reported by <c>current-slot</c>. <para><c>current-slot</c> 上报的原始值。</para></param>
    /// <returns>The logical partition name to address. <para>要寻址的逻辑分区名。</para></returns>
    internal static string ResolveLogicalPartitionName(string partition, string? currentSlot)
    {
        var slot = FastbootSlotService.NormalizeSlot(currentSlot);
        return slot is "a" or "b" &&
               !partition.EndsWith("_a", StringComparison.Ordinal) &&
               !partition.EndsWith("_b", StringComparison.Ordinal)
            ? partition + "_" + slot
            : partition;
    }

    /// <summary>
    /// Resolves the <c>set_active</c> step target: <c>other</c> maps the normalized current slot to the other
    /// one, and an explicit slot target is normalized before validation.
    /// <para>解析 <c>set_active</c> 步骤目标：<c>other</c> 把归一化后的当前槽位映射到另一个槽位，
    /// 显式槽位目标先归一化再校验。</para>
    /// </summary>
    /// <param name="partition">Target text from the flash step, including <c>other</c>. <para>刷写步骤中的目标文本，可为 <c>other</c>。</para></param>
    /// <param name="currentSlot">Raw value reported by <c>current-slot</c>, used only for <c>other</c>.
    /// <para><c>current-slot</c> 上报的原始值，仅在目标为 <c>other</c> 时使用。</para></param>
    /// <returns>The normalized <c>a</c> or <c>b</c> target. <para>归一化后的 <c>a</c> 或 <c>b</c> 目标。</para></returns>
    /// <exception cref="InvalidOperationException"><paramref name="partition"/> is <c>other</c> and the current slot is not recognized.
    /// <para><paramref name="partition"/> 为 <c>other</c> 且当前槽位无法识别。</para></exception>
    /// <exception cref="InvalidDataException">An explicit target is not a recognized slot. <para>显式目标不是可识别的槽位。</para></exception>
    internal static string ResolveSetActiveTarget(string partition, string? currentSlot)
    {
        if (string.Equals(partition, "other", StringComparison.Ordinal))
        {
            return FastbootSlotService.NormalizeSlot(currentSlot) switch
            {
                "a" => "b",
                "b" => "a",
                _ => throw new InvalidOperationException("Cannot determine the other active slot.")
            };
        }

        var target = FastbootSlotService.NormalizeSlot(partition);
        return target is "a" or "b" ? target : throw new InvalidDataException("Invalid slot.");
    }

    /// <summary>Reboots the Fastboot device to the specified target.
    /// <para>把 Fastboot 设备重启到指定目标。</para></summary>
    /// <param name="device">Fastboot device to reboot.<para>要重启的 Fastboot 设备。</para></param>
    /// <param name="target">Reboot target suffix (e.g. "bootloader", "recovery", "fastboot", "edl") or null for system.<para>重启目标后缀（如 "bootloader"、"recovery"、"fastboot"、"edl"），为 null 则重启至系统。</para></param>
    /// <param name="ct">Token cancelling the reboot.<para>用于取消重启的令牌。</para></param>
    public static Task RebootAsync(DetectedDevice device, string? target, CancellationToken ct)
    {
        if (device.Protocol != DeviceProtocolKind.Fastboot)
        {
            throw new ArgumentException("A Fastboot device is required.", nameof(device));
        }

        return Task.Run(() =>
        {
            ct.ThrowIfCancellationRequested();
            App.DeviceMonitor.RunFastboot(device, session =>
            {
                ct.ThrowIfCancellationRequested();
                session.Reboot(target).ThrowIfFailed();
            }, ct);
        }, ct);
    }
}