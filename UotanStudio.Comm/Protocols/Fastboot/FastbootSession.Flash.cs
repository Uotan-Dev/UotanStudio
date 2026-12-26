using System.Globalization;
using UotanStudio.Comm.Transports.Usb.Abstractions;

namespace UotanStudio.Comm.Protocols.Fastboot;

public sealed partial class FastbootSession
{
    /// <summary>Updates the super partition metadata: downloads the metadata image and sends update-super:&lt;partition&gt;[:wipe].
    /// <para>更新 super 分区元数据：下载元数据镜像并发送 update-super:&lt;分区&gt;[:wipe]。</para></summary>
    /// <param name="partition">Super partition name to update; must not be empty.
    /// <para>要更新的 super 分区名；不得为空。</para></param>
    /// <param name="metadataImage">Metadata image stream read from its current position for its whole <see cref="Stream.Length"/>; the caller retains ownership.
    /// <para>元数据镜像流，从当前位置按整个 <see cref="Stream.Length"/> 读取；所有权由调用方保留。</para></param>
    /// <param name="wipe">When <see langword="true"/>, appends <c>:wipe</c> so the device also wipes the partition contents.
    /// <para>为 <see langword="true"/> 时追加 <c>:wipe</c>，使设备同时清除分区内容。</para></param>
    /// <param name="progress">Receives the cumulative downloaded byte count; may be <see langword="null"/>.
    /// <para>接收累计已下载字节数；可为 <see langword="null"/>。</para></param>
    /// <param name="cancellationToken">Cancels the download between chunks; an in-flight device write is not interrupted.
    /// <para>在分块下载的各块之间取消；不会打断正在进行的设备写入。</para></param>
    /// <returns>The parsed update-super response.<para>解析后的 update-super 响应。</para></returns>
    /// <exception cref="ArgumentException"><paramref name="partition"/> is empty.
    /// <para><paramref name="partition"/> 为空。</para></exception>
    /// <exception cref="ObjectDisposedException">The session has been disposed.
    /// <para>会话已释放。</para></exception>
    public FastbootResponse UpdateSuper(string partition, Stream metadataImage, bool wipe = false, IProgress<long>? progress = null, CancellationToken cancellationToken = default)
    {
        using var exchange = EnterExchange();
        ThrowIfDisposed();
        if (string.IsNullOrEmpty(partition))
        {
            throw new ArgumentException("Partition name must not be empty.", nameof(partition));
        }

        DownloadData(metadataImage, metadataImage.Length, progress, null, cancellationToken).ThrowIfFailed();
        cancellationToken.ThrowIfCancellationRequested();
        return ExecuteCommand(wipe
            ? FastbootConstants.CommandUpdateSuper + partition + ":wipe"
            : FastbootConstants.CommandUpdateSuper + partition);
    }

    /// <summary>Updates the super partition metadata from a metadata image file.
    /// <para>从元数据镜像文件更新 super 分区元数据。</para></summary>
    /// <param name="partition">Super partition name to update; must not be empty.
    /// <para>要更新的 super 分区名；不得为空。</para></param>
    /// <param name="metadataImagePath">Path to the metadata image file, opened for reading and closed when the call returns.
    /// <para>元数据镜像文件路径；以只读方式打开，调用返回时关闭。</para></param>
    /// <param name="wipe">When <see langword="true"/>, requests a super wipe alongside the metadata update.
    /// <para>为 <see langword="true"/> 时在更新元数据的同时请求清除 super。</para></param>
    /// <param name="progress">Receives the cumulative downloaded byte count; may be <see langword="null"/>.
    /// <para>接收累计已下载字节数；可为 <see langword="null"/>。</para></param>
    /// <param name="cancellationToken">Cancels the download between chunks.
    /// <para>在分块下载的各块之间取消。</para></param>
    /// <returns>The parsed update-super response.<para>解析后的 update-super 响应。</para></returns>
    public FastbootResponse UpdateSuper(string partition, string metadataImagePath, bool wipe = false, IProgress<long>? progress = null, CancellationToken cancellationToken = default)
    {
        using var fs = File.OpenRead(metadataImagePath);
        return UpdateSuper(partition, fs, wipe, progress, cancellationToken);
    }

    /// <summary>
    /// Creates a logical partition with the specified size. Requires userspace fastboot mode.
    /// <para>创建指定大小的逻辑分区。需要用户空间 fastboot 模式。</para>
    /// </summary>
    /// <param name="partition">Logical partition name to create. <para>要创建的逻辑分区名。</para></param>
    /// <param name="size">Requested partition size in bytes. <para>请求的分区大小（字节）。</para></param>
    /// <returns>The parsed create-logical-partition response. <para>解析后的 create-logical-partition 响应。</para></returns>
    public FastbootResponse CreateLogicalPartition(string partition, long size)
    {
        using var exchange = EnterExchange();
        var response = ExecuteCommand($"{FastbootConstants.CommandCreateLogicalPartition}{partition}:{size}");
        if (response.IsSuccess)
        {
            InvalidateVariableCache();
        }

        return response;
    }

    /// <summary>
    /// Deletes a logical partition. Requires userspace fastboot mode.
    /// <para>删除逻辑分区。需要用户空间 fastboot 模式。</para>
    /// </summary>
    /// <param name="partition">Logical partition name to delete. <para>要删除的逻辑分区名。</para></param>
    /// <returns>The parsed delete-logical-partition response. <para>解析后的 delete-logical-partition 响应。</para></returns>
    public FastbootResponse DeleteLogicalPartition(string partition)
    {
        using var exchange = EnterExchange();
        var response = ExecuteCommand(FastbootConstants.CommandDeleteLogicalPartition + partition);
        if (response.IsSuccess)
        {
            InvalidateVariableCache();
        }

        return response;
    }

    /// <summary>
    /// Resizes a logical partition to the specified size. Requires userspace fastboot mode.
    /// <para>将逻辑分区调整为指定大小。需要用户空间 fastboot 模式。</para>
    /// </summary>
    /// <param name="partition">Logical partition name to resize. <para>要调整大小的逻辑分区名。</para></param>
    /// <param name="size">New partition size in bytes. <para>新分区大小（字节）。</para></param>
    /// <returns>The parsed resize-logical-partition response. <para>解析后的 resize-logical-partition 响应。</para></returns>
    public FastbootResponse ResizeLogicalPartition(string partition, long size)
    {
        using var exchange = EnterExchange();
        var response = ExecuteCommand($"{FastbootConstants.CommandResizeLogicalPartition}{partition}:{size}");
        if (response.IsSuccess)
        {
            InvalidateVariableCache();
        }

        return response;
    }

    /// <summary>
    /// Wipes the super partition by sending <c>update-super:&lt;partition&gt;:wipe</c>. There is no
    /// <c>wipe-super:</c> wire command.
    /// <para>通过发送 <c>update-super:&lt;分区&gt;:wipe</c> 清除 super 分区。线协议中不存在
    /// <c>wipe-super:</c> 命令。</para>
    /// </summary>
    /// <param name="partition">Super partition name to wipe. <para>要清除的 super 分区名。</para></param>
    /// <returns>The parsed update-super response. <para>解析后的 update-super 响应。</para></returns>
    public FastbootResponse WipeSuper(string partition)
        => ExecuteCommand(FastbootConstants.CommandUpdateSuper + partition + ":wipe");

    /// <summary>
    /// Sends a flashing sub-command to the device (e.g. unlock, lock, get_unlock_ability).
    /// <para>向设备发送 flashing 子命令（如 unlock、lock、get_unlock_ability）。</para>
    /// </summary>
    /// <param name="subCommand">Sub-command appended after the <c>flashing:</c> prefix. <para>追加在 <c>flashing:</c> 前缀之后的子命令。</para></param>
    /// <returns>The parsed flashing response. <para>解析后的 flashing 响应。</para></returns>
    public FastbootResponse FlashingCommand(string subCommand)
        => ExecuteCommand(FastbootConstants.CommandFlashing + subCommand);

    /// <summary>
    /// Gets the flashing unlock ability value. Returns 0 if unavailable or on failure.
    /// <para>获取 flashing 解锁能力值。不可用或失败时返回 0。</para>
    /// </summary>
    /// <returns>The parsed unlock-ability value, or 0 when the command fails or the value is not an integer.
    /// <para>解析出的解锁能力值；命令失败或值非整数时返回 0。</para></returns>
    public int FlashingGetUnlockAbility()
    {
        var response = FlashingCommand("get_unlock_ability");
        return response.State == FastbootResponseState.Success &&
               int.TryParse(response.Info.Trim(), NumberStyles.Integer, CultureInfo.InvariantCulture, out var ability)
            ? ability
            : 0;
    }

    /// <summary>
    /// Returns whether the bootloader allows unlocking (get_unlock_ability == 1).
    /// <para>返回 bootloader 是否允许解锁（get_unlock_ability == 1）。</para>
    /// </summary>
    /// <returns><see langword="true"/> when the unlock-ability value is 1. <para>解锁能力值为 1 时返回 <see langword="true"/>。</para></returns>
    public bool IsUnlockAbilityEnabled() => FlashingGetUnlockAbility() == 1;

    /// <summary>
    /// Unlocks the device via flashing command.
    /// <para>通过 flashing 命令解锁设备。</para>
    /// </summary>
    /// <returns>The parsed flashing unlock response. <para>解析后的 flashing 解锁响应。</para></returns>
    public FastbootResponse FlashingUnlock() => FlashingCommand("unlock");

    /// <summary>
    /// Locks the device via flashing command.
    /// <para>通过 flashing 命令锁定设备。</para>
    /// </summary>
    /// <returns>The parsed flashing lock response. <para>解析后的 flashing 锁定响应。</para></returns>
    public FastbootResponse FlashingLock() => FlashingCommand("lock");

    /// <summary>
    /// Unlocks critical partitions via flashing command.
    /// <para>通过 flashing 命令解锁关键分区。</para>
    /// </summary>
    /// <returns>The parsed flashing unlock_critical response. <para>解析后的 flashing unlock_critical 响应。</para></returns>
    public FastbootResponse FlashingUnlockCritical() => FlashingCommand("unlock_critical");

    /// <summary>
    /// Locks critical partitions via flashing command.
    /// <para>通过 flashing 命令锁定关键分区。</para>
    /// </summary>
    /// <returns>The parsed flashing lock_critical response. <para>解析后的 flashing lock_critical 响应。</para></returns>
    public FastbootResponse FlashingLockCritical() => FlashingCommand("lock_critical");

    /// <summary>
    /// Sends a GSI (Generic System Image) sub-command to the device.
    /// <para>向设备发送 GSI（通用系统镜像）子命令。</para>
    /// </summary>
    /// <param name="subCommand">Sub-command appended after the <c>gsi:</c> prefix. <para>追加在 <c>gsi:</c> 前缀之后的子命令。</para></param>
    /// <returns>The parsed gsi response. <para>解析后的 gsi 响应。</para></returns>
    public FastbootResponse GsiCommand(string subCommand)
        => ExecuteCommand(FastbootConstants.CommandGsi + subCommand);

    /// <summary>
    /// Enables the GSI on the device.
    /// <para>启用设备上的 GSI。</para>
    /// </summary>
    /// <returns>The parsed gsi enable response. <para>解析后的 gsi enable 响应。</para></returns>
    public FastbootResponse GsiEnable() => GsiCommand("enable");

    /// <summary>
    /// Disables the GSI on the device.
    /// <para>禁用设备上的 GSI。</para>
    /// </summary>
    /// <returns>The parsed gsi disable response. <para>解析后的 gsi disable 响应。</para></returns>
    public FastbootResponse GsiDisable() => GsiCommand("disable");

    /// <summary>
    /// Queries the GSI installation status on the device.
    /// <para>查询设备上的 GSI 安装状态。</para>
    /// </summary>
    /// <returns>The parsed gsi status response. <para>解析后的 gsi status 响应。</para></returns>
    public FastbootResponse GsiStatus() => GsiCommand("status");

    /// <summary>
    /// Wipes the GSI installation on the device.
    /// <para>清除设备上的 GSI 安装。</para>
    /// </summary>
    /// <returns>The parsed gsi wipe response. <para>解析后的 gsi wipe 响应。</para></returns>
    public FastbootResponse GsiWipe() => GsiCommand("wipe");

    /// <summary>
    /// Performs a snapshot update action on the device; "cancel" aborts an in-progress update.
    /// <para>在设备上执行快照更新操作；"cancel" 用于中止正在进行的更新。</para>
    /// </summary>
    /// <remarks>
    /// A bootloader that can only complete the action from fastbootd says so in free-form reply
    /// text; that request is reported on <see cref="FastbootResponse.RequestsFastbootReboot"/> and
    /// deliberately not acted on here, because a reboot invalidates the caller's session and the hint comes
    /// from untrusted text.
    /// <para>只能在 fastbootd 中完成该操作的 bootloader 会以自由文本应答说明这一点；该请求通过
    /// <see cref="FastbootResponse.RequestsFastbootReboot"/> 上报，并且刻意不在此处执行，因为重启会使
    /// 调用方的会话失效，而该提示来自不可信文本。</para>
    /// </remarks>
    /// <param name="action">Snapshot-update action sent after the <c>snapshot-update:</c> prefix; defaults to <c>cancel</c>.
    /// <para>追加在 <c>snapshot-update:</c> 前缀之后的操作；默认为 <c>cancel</c>。</para></param>
    /// <returns>The parsed snapshot-update response. <para>解析后的 snapshot-update 响应。</para></returns>
    /// <exception cref="ObjectDisposedException">The session has been disposed. <para>会话已释放。</para></exception>
    public FastbootResponse SnapshotUpdate(string action = "cancel")
        => ExecuteCommand(FastbootConstants.CommandSnapshotUpdate + action);

    /// <summary>
    /// Sends an OEM-specific command to the device. INFO/TEXT frames emitted by the command
    /// are accumulated on the returned response (InfoLines/Text).
    /// <para>向设备发送 OEM 特定命令。命令产生的 INFO/TEXT 帧累积到返回响应的
    /// InfoLines/Text 中。</para>
    /// </summary>
    /// <param name="oemCommand">Command body sent after the <c>oem </c> prefix. <para>在 <c>oem </c> 前缀之后发送的命令体。</para></param>
    /// <returns>The parsed OEM response with accumulated INFO/TEXT content. <para>解析后的 OEM 响应，含累积的 INFO/TEXT 内容。</para></returns>
    public FastbootResponse OemCommand(string oemCommand)
        => ExecuteCommand(FastbootConstants.CommandOem + oemCommand);

    /// <summary>Boots the device using a boot image from a stream: downloads the image and sends the boot command.
    /// <para>使用来自流的启动镜像启动设备：下载镜像并发送 boot 命令。</para></summary>
    /// <param name="stream">Boot image stream read for <paramref name="length"/> bytes from its current position; the caller retains ownership.
    /// <para>启动镜像流，从当前位置读取 <paramref name="length"/> 字节；所有权由调用方保留。</para></param>
    /// <param name="length">Exact byte length to download; must be positive and not exceed the negotiated max download size.
    /// <para>要下载的精确字节长度；必须为正且不超过协商的最大下载大小。</para></param>
    /// <param name="progress">Receives the cumulative downloaded byte count; may be <see langword="null"/>.
    /// <para>接收累计已下载字节数；可为 <see langword="null"/>。</para></param>
    /// <param name="cancellationToken">Cancels the download between chunks.
    /// <para>在分块下载的各块之间取消。</para></param>
    /// <returns>The parsed boot response.<para>解析后的 boot 响应。</para></returns>
    /// <exception cref="ObjectDisposedException">The session has been disposed.
    /// <para>会话已释放。</para></exception>
    public FastbootResponse Boot(Stream stream, long length, IProgress<long>? progress = null, CancellationToken cancellationToken = default)
    {
        using var exchange = EnterExchange();
        ThrowIfDisposed();
        DownloadData(stream, length, progress, null, cancellationToken).ThrowIfFailed();
        cancellationToken.ThrowIfCancellationRequested();
        return ExecuteCommand(FastbootConstants.CommandBoot);
    }

    /// <summary>
    /// Boots the device using the specified boot image data.
    /// <para>使用指定的启动镜像数据启动设备。</para>
    /// </summary>
    /// <param name="data">Boot image bytes to download; its full length is used. <para>要下载的启动镜像字节；使用其完整长度。</para></param>
    /// <param name="progress">Receives the cumulative downloaded byte count; may be <see langword="null"/>.
    /// <para>接收累计已下载字节数；可为 <see langword="null"/>。</para></param>
    /// <param name="cancellationToken">Cancels the download between chunks. <para>在分块下载的各块之间取消。</para></param>
    /// <returns>The parsed boot response. <para>解析后的 boot 响应。</para></returns>
    public FastbootResponse Boot(byte[] data, IProgress<long>? progress = null, CancellationToken cancellationToken = default)
    {
        using var ms = new MemoryStream(data);
        return Boot(ms, data.Length, progress, cancellationToken);
    }

    /// <summary>
    /// Boots the device using a boot image file.
    /// <para>使用启动镜像文件启动设备。</para>
    /// </summary>
    /// <param name="filePath">Path to the boot image file, opened for reading and closed when the call returns.
    /// <para>启动镜像文件路径；以只读方式打开，调用返回时关闭。</para></param>
    /// <param name="progress">Receives the cumulative downloaded byte count; may be <see langword="null"/>.
    /// <para>接收累计已下载字节数；可为 <see langword="null"/>。</para></param>
    /// <param name="cancellationToken">Cancels the download between chunks. <para>在分块下载的各块之间取消。</para></param>
    /// <returns>The parsed boot response. <para>解析后的 boot 响应。</para></returns>
    public FastbootResponse BootFromFile(string filePath, IProgress<long>? progress = null, CancellationToken cancellationToken = default)
    {
        using var fs = File.OpenRead(filePath);
        return Boot(fs, fs.Length, progress, cancellationToken);
    }

    /// <summary>
    /// Shuts down the device.
    /// <para>关闭设备。</para>
    /// </summary>
    /// <returns>The parsed shutdown response. <para>解析后的 shutdown 响应。</para></returns>
    public FastbootResponse Shutdown()
        => ExecuteCommand(FastbootConstants.CommandShutdown);

    /// <summary>
    /// Flashes a partition with data from a stream.
    /// <para>用流中的数据刷写分区。</para>
    /// Before any payload is transferred the target is validated against the device through the read-only
    /// queries selected by <paramref name="options"/> (see <see cref="FlashPartitionPreflight"/>), so a
    /// rejected flash leaves the device untouched instead of failing after a full image transfer.
    /// <para>在传输任何负载之前，先通过 <paramref name="options"/> 选定的只读查询对照设备校验目标
    /// （见 <see cref="FlashPartitionPreflight"/>），因此被拒绝的刷写不会改动设备，而不是在整镜像传完
    /// 之后才失败。</para>
    /// </summary>
    /// <param name="partition">Target partition name; resolved against A/B slots unless <paramref name="resolveSlot"/> is <see langword="false"/>.
    /// <para>目标分区名；除 <paramref name="resolveSlot"/> 为 <see langword="false"/> 外，按 A/B 槽位解析。</para></param>
    /// <param name="stream">Image stream read for <paramref name="length"/> bytes from its current position; the caller retains ownership.
    /// <para>镜像流，从当前位置读取 <paramref name="length"/> 字节；所有权由调用方保留。</para></param>
    /// <param name="length">Exact byte length to download; must be positive and not exceed the negotiated max download size.
    /// <para>要下载的精确字节长度；必须为正且不超过协商的最大下载大小。</para></param>
    /// <param name="progress">Receives the cumulative downloaded byte count; may be <see langword="null"/>.
    /// <para>接收累计已下载字节数；可为 <see langword="null"/>。</para></param>
    /// <param name="cancellationToken">Cancels before the preflight queries and between download chunks. <para>在预检查询之前以及下载各分块之间取消。</para></param>
    /// <param name="resolveSlot">When <see langword="true"/>, the partition name is slot-resolved before the preflight and the flash.
    /// <para>为 <see langword="true"/> 时，预检与刷写前先对分区名做槽位解析。</para></param>
    /// <param name="options">Preflight policy; <see langword="null"/> means <see cref="FlashPartitionOptions.Default"/>, which enables every check.
    /// Callers that already validated the target pass a narrowed policy (or
    /// <see cref="FlashPartitionOptions.NoPreflight"/>) instead of paying duplicate getvar round trips.
    /// <para>预检策略；<see langword="null"/> 表示 <see cref="FlashPartitionOptions.Default"/>，即启用全部检查。
    /// 已自行校验目标的调用方应传入收窄后的策略（或 <see cref="FlashPartitionOptions.NoPreflight"/>），
    /// 而不是重复支付 getvar 往返。</para></param>
    /// <returns>The parsed flash response. <para>解析后的 flash 响应。</para></returns>
    /// <exception cref="FastbootException">An enabled preflight check was not satisfied, the payload exceeds the negotiated max-download-size, or the device rejected the download or the flash.
    /// <para>某项已启用的预检未通过、负载超过协商的 max-download-size，或设备拒绝了下载或刷写。</para></exception>
    /// <exception cref="OperationCanceledException"><paramref name="cancellationToken"/> was cancelled. <para><paramref name="cancellationToken"/> 被取消。</para></exception>
    /// <exception cref="ObjectDisposedException">The session has been disposed. <para>会话已释放。</para></exception>
    public FastbootResponse FlashPartition(string partition, Stream stream, long length, IProgress<long>? progress = null,
        CancellationToken cancellationToken = default, bool resolveSlot = true, FlashPartitionOptions? options = null)
    {
        using var exchange = EnterExchange();
        ThrowIfDisposed();
        var target = resolveSlot ? ResolvePartitionWithSlot(partition) : partition;
        FlashPartitionPreflight.Validate(this, target, length, options ?? FlashPartitionOptions.Default, cancellationToken);
        DownloadData(stream, length, progress, null, cancellationToken).ThrowIfFailed();
        cancellationToken.ThrowIfCancellationRequested();
        return ExecuteCommand(FastbootConstants.CommandFlash + target);
    }

    /// <summary>
    /// Erases the specified partition.
    /// <para>擦除指定分区。</para>
    /// </summary>
    /// <param name="partition">Partition name to erase; resolved against A/B slots like AOSP's <c>erase</c> command, so an explicit slot suffix is kept and a slot-capable name receives the current slot. <para>要擦除的分区名；像 AOSP 的 <c>erase</c> 命令一样按 A/B 槽位解析：显式槽位后缀保持不变，支持槽位的分区追加当前槽位。</para></param>
    /// <returns>The parsed erase response. <para>解析后的 erase 响应。</para></returns>
    /// <exception cref="FastbootException">The partition is slot-capable but the current slot cannot be determined. <para>分区支持槽位但无法确定当前槽位。</para></exception>
    /// <exception cref="ObjectDisposedException">The session has been disposed. <para>会话已释放。</para></exception>
    public FastbootResponse ErasePartition(string partition)
    {
        using var exchange = EnterExchange();
        ThrowIfDisposed();
        var target = ResolvePartitionWithSlot(partition);
        return ExecuteCommand(FastbootConstants.CommandErase + target);
    }

    /// <summary>
    /// Reboots the device. Optionally into a target (recovery, bootloader, fastbootd, etc.). A successful
    /// reboot into fastbootd re-enumerates the device, so the cached variables are dropped.
    /// <para>重启设备，可指定目标（recovery、bootloader、fastbootd 等）。成功重启到 fastbootd 会重新
    /// 枚举设备，因此缓存变量会被清空。</para>
    /// </summary>
    /// <param name="target">Reboot target suffix, or <see langword="null"/> for a plain reboot. <para>重启目标后缀；为 <see langword="null"/> 时执行普通重启。</para></param>
    /// <returns>The parsed reboot response. <para>解析后的 reboot 响应。</para></returns>
    public FastbootResponse Reboot(string? target = null) => Reboot(target, timeout: null);

    /// <summary>
    /// Reboots the device with an explicit response timeout, optionally into a target. The command write
    /// and the wait for the terminal frame both use <paramref name="timeout"/>; a link reset before the
    /// bootloader answers is treated as a successful reboot exactly like <see cref="Reboot(string?)"/>.
    /// <para>以显式响应超时重启设备，可指定目标。命令写入与等待终止帧都使用 <paramref name="timeout"/>；
    /// bootloader 应答前链路复位，与 <see cref="Reboot(string?)"/> 一样视为重启成功。</para>
    /// </summary>
    /// <param name="target">Reboot target suffix, or <see langword="null"/> for a plain reboot. <para>重启目标后缀；为 <see langword="null"/> 时执行普通重启。</para></param>
    /// <param name="timeout">Response timeout applied to the command write and the terminal-frame wait; <see langword="null"/> keeps the session timeout. Must be positive when specified. <para>应用于命令写入与终止帧等待的响应超时；为 <see langword="null"/> 时沿用会话超时。指定时必须为正数。</para></param>
    /// <returns>The parsed reboot response. <para>解析后的 reboot 响应。</para></returns>
    /// <exception cref="ArgumentOutOfRangeException"><paramref name="timeout"/> is zero, negative, or too large to express in milliseconds. <para><paramref name="timeout"/> 为零、负数或超出毫秒可表示范围。</para></exception>
    /// <exception cref="ObjectDisposedException">The session has been disposed. <para>会话已释放。</para></exception>
    public FastbootResponse Reboot(string? target, TimeSpan? timeout)
    {
        using var exchange = EnterExchange();
        ThrowIfDisposed();
        var timeoutMs = ResolveRebootTimeoutMs(timeout);
        var command = string.IsNullOrEmpty(target)
            ? FastbootConstants.CommandReboot
            : FastbootConstants.CommandReboot + "-" + target;
        SendCommand(command, timeoutMs);
        FastbootResponse response;
        try
        {
            response = ReceiveResponse(timeoutMs);
        }
        catch (UsbDeviceDisconnectedException)
        {
            DisconnectAfterReboot();
            response = new FastbootResponse { State = FastbootResponseState.Success };
        }

        if (!response.IsSuccess && !Transport.IsConnected)
        {
            DisconnectAfterReboot();
            response = new FastbootResponse { State = FastbootResponseState.Success };
        }

        if (response.IsSuccess && string.Equals(target, "fastboot", StringComparison.OrdinalIgnoreCase))
        {
            InvalidateVariableCache();
        }

        return response;
    }

    private int ResolveRebootTimeoutMs(TimeSpan? timeout)
    {
        if (timeout is null)
        {
            return _timeoutMs;
        }

        var totalMilliseconds = timeout.Value.TotalMilliseconds;
        if (totalMilliseconds > int.MaxValue)
        {
            throw new ArgumentOutOfRangeException(nameof(timeout), "Reboot timeout must be positive and fit in milliseconds.");
        }

        var timeoutMs = (int)totalMilliseconds;
        if (timeoutMs <= 0)
        {
            throw new ArgumentOutOfRangeException(nameof(timeout), "Reboot timeout must be positive and fit in milliseconds.");
        }

        return timeoutMs;
    }

    /// <summary>
    /// Records that a reboot reset the link, so this session and the settled device holding it are not used again.
    /// <para>记录一次重启已复位链路，使本会话及持有它的已稳定设备不再被复用。</para>
    /// </summary>
    private void DisconnectAfterReboot()
    {
        _pendingBytes.Clear();
        try
        {
            Transport.Disconnect();
        }
        catch (Exception)
        {
        }
    }

    /// <summary>
    /// Continues boot, exiting fastboot mode.
    /// <para>继续启动，退出 fastboot 模式。</para>
    /// </summary>
    /// <returns>The parsed continue response. <para>解析后的 continue 响应。</para></returns>
    public FastbootResponse ContinueBoot()
        => ExecuteCommand(FastbootConstants.CommandContinue);

    /// <summary>
    /// Sets the active A/B slot.
    /// <para>设置活跃的 A/B 槽位。</para>
    /// </summary>
    /// <param name="slot">Slot identifier to activate (for example <c>a</c> or <c>b</c>); one leading underscore is stripped so a raw <c>current-slot</c> value such as <c>_a</c> becomes the single-letter wire form AOSP accepts. <para>要激活的槽位标识（如 <c>a</c> 或 <c>b</c>）；会去除一个前导下划线，使原始 <c>current-slot</c> 值（如 <c>_a</c>）变成 AOSP 接受的单字母线协议形式。</para></param>
    /// <returns>The parsed set-active response. <para>解析后的 set-active 响应。</para></returns>
    public FastbootResponse SetActiveSlot(string slot)
    {
        using var exchange = EnterExchange();
        var normalized = slot.StartsWith('_') ? slot[1..] : slot;
        var response = ExecuteCommand(FastbootConstants.CommandSetActive + normalized);
        if (response.IsSuccess)
        {
            InvalidateVariableCache();
        }

        return response;
    }

}