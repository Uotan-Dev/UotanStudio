using System.Buffers.Binary;

namespace UotanStudio.Comm.Protocols.Amlogic;

/// <summary>
/// Executes an Amlogic flash plan against a session, choosing the path the identified stage allows: the boot ROM
/// handshake, a single boot-image memory load, or the storage flow of a <c>v2_burning</c> u-boot. A request the
/// stage would wedge is refused before it reaches the wire.
/// <para>对会话执行 Amlogic 烧录计划，并按已识别阶段选择路径：boot ROM 握手、单次引导镜像内存加载，或
/// <c>v2_burning</c> u-boot 的存储流程。会让阶段卡死的请求在触线之前被拒绝。</para>
/// </summary>
/// <remarks>
/// The storage flow executes in this order: <c>disk_initial</c>, one <c>download</c> command and media-channel
/// stream per partition, <c>download get_status</c>, the SHA-1 <c>verify</c> commands, <c>save_setting</c>, then
/// <c>burn_complete</c> and the stage exit.
/// <para>存储流程按以下顺序执行：<c>disk_initial</c>、每个分区一条 <c>download</c> 命令加媒体通道流、
/// <c>download get_status</c>、SHA-1 <c>verify</c> 命令、<c>save_setting</c>，最后 <c>burn_complete</c> 与离开阶段。</para>
/// </remarks>
internal sealed class AmlogicFlasher
{
    /// <summary>Bytes between two download progress reports, so a multi-gigabyte partition does not flood the sink.
    /// <para>两次下载进度上报之间的字节数，使数 GB 的分区不会淹没接收器。</para></summary>
    private const long ProgressStep = 4 * 1024 * 1024;

    private const uint ParameterMagic = 0x3412CDAB;
    private const uint ParameterHeader = 0x200;
    private const uint CheckParameterCommand = 0xC0E0;
    private const uint RunParameterCommand = 0xC0E1;
    private const uint ParameterReadyMagic = 0x7856EFAB;
    private const int CheckParameterBytes = 100;
    private const int RunParameterBytes = 36;
    private const int CheckParameterWindow = 64;
    private const int CheckParameterAttempts = 20;
    private const int CheckParameterDelayMs = 100;

    private readonly AmlogicFlashPlan _plan;
    private readonly AmlogicFlashOptions _options;
    private readonly AmlogicSession _session;

    /// <summary>Creates a flasher for one plan, options and session. <para>为某个计划、选项与会话创建烧录器。</para></summary>
    /// <param name="plan">Plan to execute; the flasher consumes it without owning it. <para>待执行的计划；烧录器只消费而不接管所有权。</para></param>
    /// <param name="options">Run scope and confirmation. <para>运行范围与确认。</para></param>
    /// <param name="session">Open session the run drives. <para>运行所驱动的已打开会话。</para></param>
    public AmlogicFlasher(AmlogicFlashPlan plan, AmlogicFlashOptions options, AmlogicSession session)
    {
        _plan = plan ?? throw new ArgumentNullException(nameof(plan));
        _options = options ?? throw new ArgumentNullException(nameof(options));
        _session = session ?? throw new ArgumentNullException(nameof(session));
    }

    /// <summary>
    /// Runs the plan. Writing storage is refused unless the plan was armed or the options carry the confirmation
    /// phrase, and the stage decides which sequence actually runs.
    /// <para>执行计划。除非计划已置为可写或选项携带确认短语，否则拒绝写入存储；实际执行的序列由阶段决定。</para>
    /// </summary>
    /// <param name="progress">Optional progress sink. <para>可选的进度接收器。</para></param>
    /// <param name="cancellationToken">Cancels between commands and between transfer chunks.
    /// <para>在命令之间与传输分块之间取消。</para></param>
    /// <returns>A task that completes when the stage work finished. <para>阶段工作完成后完成的任务。</para></returns>
    /// <exception cref="InvalidOperationException">The options are not confirmed. <para>选项未确认。</para></exception>
    /// <exception cref="AmlogicProtocolException">The stage cannot perform the requested work.
    /// <para>阶段无法完成所请求的工作。</para></exception>
    /// <exception cref="AmlogicStageTransitionException">The device changed stage and must be re-opened.
    /// <para>设备切换了阶段，必须重新打开。</para></exception>
    public async Task ExecuteAsync(IProgress<AmlogicFlashProgress>? progress, CancellationToken cancellationToken)
    {
        _options.Validate();
        progress?.Report(new AmlogicFlashProgress("verify",
            $"Verifying the image CRC-32 0x{_plan.Crc32:X8} before any device write.", 0, 0));
        await _plan.VerifyIntegrityAsync(cancellationToken).ConfigureAwait(false);
        var stage = _session.Stage;
        progress?.Report(new AmlogicFlashProgress("identify",
            $"Device stage {stage}, version {_session.Identify?.VersionText ?? "unknown"}.", 0, 0));
        switch (stage)
        {
            case AmlogicBootStage.BootRom:
                await RunBootRomAsync(progress, cancellationToken).ConfigureAwait(false);
                break;
            case AmlogicBootStage.Spl:
                await RunSplAsync(progress, cancellationToken).ConfigureAwait(false);
                break;
            case AmlogicBootStage.V2Burning:
                await RunV2Async(progress, cancellationToken).ConfigureAwait(false);
                break;
            default:
                throw new AmlogicProtocolException(
                    "The device did not identify as a boot ROM, SPL or v2_burning stage; nothing was written.");
        }
    }

    /// <summary>
    /// Verifies the storage partitions against their SHA-1 records without writing anything.
    /// <para>按 SHA-1 记录校验存储分区，不写入任何内容。</para>
    /// </summary>
    /// <param name="progress">Optional progress sink. <para>可选的进度接收器。</para></param>
    /// <param name="cancellationToken">Cancels between commands. <para>在命令之间取消。</para></param>
    /// <returns>A task that completes when every record was checked. <para>每条记录都校验后完成的任务。</para></returns>
    /// <exception cref="AmlogicProtocolException">The stage carries no media channel, or the device reported a
    /// failed verification. <para>阶段没有媒体通道，或设备上报校验失败。</para></exception>
    public async Task VerifyAsync(IProgress<AmlogicFlashProgress>? progress, CancellationToken cancellationToken)
    {
        if (_session.Stage != AmlogicBootStage.V2Burning)
        {
            throw new AmlogicProtocolException(
                $"Verifying storage partitions requires a v2_burning u-boot; the device reported {_session.Stage}.");
        }

        var entries = SelectStorageEntries(progress);
        if (entries.Count == 0)
        {
            throw new AmlogicProtocolException("The plan carries no storage partition in the selected scope.");
        }

        foreach (var entry in entries)
        {
            await VerifyEntryAsync(entry, progress, cancellationToken).ConfigureAwait(false);
        }

        progress?.Report(new AmlogicFlashProgress("done", "Verification completed.", 0, 0));
    }

    private async Task RunBootRomAsync(IProgress<AmlogicFlashProgress>? progress, CancellationToken cancellationToken)
    {
        if (_options.Mode == AmlogicFlashMode.BootImage)
        {
            await LoadBootImageAsync(progress, cancellationToken).ConfigureAwait(false);
            return;
        }

        await using var fip = await _plan.OpenBootFipAsync(cancellationToken).ConfigureAwait(false);
        progress?.Report(new AmlogicFlashProgress("romboot",
            $"Loading the {fip.Length}-byte DDR and U-Boot FIP through the AMLC handshake.", 0, fip.Length));
        await _session.AmlcBootAsync(fip, cancellationToken).ConfigureAwait(false);
        throw new AmlogicStageTransitionException(
            "The boot ROM accepted the DDR and U-Boot FIP and handed control to the SPL, so the USB device "
            + "re-enumerates: release this endpoint, wait for the re-enumerated device and open it before the "
            + "storage flash can run.", _session.Stage);
    }

    private async Task RunSplAsync(IProgress<AmlogicFlashProgress>? progress, CancellationToken cancellationToken)
    {
        if (_options.Mode == AmlogicFlashMode.BootImage)
        {
            await LoadBootImageAsync(progress, cancellationToken).ConfigureAwait(false);
            return;
        }

        await RunSplHandoffAsync(progress, cancellationToken).ConfigureAwait(false);
    }

    private async Task RunSplHandoffAsync(IProgress<AmlogicFlashProgress>? progress, CancellationToken cancellationToken)
    {
        var platform = _plan.PlatformConfig ?? throw new AmlogicProtocolException(
            "The plan carries no platform.conf entry; the GXL SPL handoff needs its DDR and U-Boot load, run and "
            + "BL2 parameter addresses.");
        if (platform.DdrLoad is not { } ddrLoad
            || platform.DdrRun is not { } ddrRun
            || platform.UbootLoad is not { } ubootLoad
            || platform.UbootRun is not { } ubootRun
            || platform.Bl2ParaAddress is not { } parameterAddress)
        {
            throw new AmlogicProtocolException(
                "The plan's platform.conf entry does not declare DDRLoad, DDRRun, UbootLoad, UbootRun and "
                + "bl2ParaAddr, which the GXL SPL handoff addresses.");
        }

        if (ddrRun != ubootRun)
        {
            throw new AmlogicProtocolException(
                $"The plan's platform.conf declares DDRRun 0x{ddrRun:X8} and UbootRun 0x{ubootRun:X8}; the GXL "
                + "SPL handoff uses one RUN address and cannot choose between them.");
        }

        var ubootEntry = FindBootEntry("UBOOT");
        var ddrEntry = FindBootEntry("DDR");
        progress?.Report(new AmlogicFlashProgress("load",
            $"GXL SPL handoff: loading '{ddrEntry.Name}' at 0x{ddrLoad:X8}, then '{ubootEntry.Name}' at "
            + $"0x{ubootLoad:X8} with BL2 parameters at 0x{parameterAddress:X8}.", 0, 0));

        await WriteBootEntryAsync(ddrEntry, ddrLoad, progress, cancellationToken).ConfigureAwait(false);
        var ddrSum = await ComputeEntryWordSumAsync(ddrEntry, cancellationToken).ConfigureAwait(false);
        var checkParameter = BuildParameterBlock(CheckParameterCommand, ddrLoad,
            checked((uint)ddrEntry.SizeBytes), ddrSum, CheckParameterBytes);
        await WriteParameterBlockAsync(parameterAddress, checkParameter, "c0e0", progress, cancellationToken)
            .ConfigureAwait(false);
        progress?.Report(new AmlogicFlashProgress("load",
            $"Running the DDR stage loaded at 0x{ddrLoad:X8}.", 0, 0));
        await _session.RunAsync(ddrRun, cancellationToken).ConfigureAwait(false);
        await WaitForParameterReadyAsync(parameterAddress, progress, cancellationToken).ConfigureAwait(false);

        await WriteBootEntryAsync(ubootEntry, ubootLoad, progress, cancellationToken).ConfigureAwait(false);
        var runParameter = BuildParameterBlock(RunParameterCommand, ubootLoad,
            checked((uint)ubootEntry.SizeBytes), null, RunParameterBytes);
        await WriteParameterBlockAsync(parameterAddress, runParameter, "c0e1", progress, cancellationToken)
            .ConfigureAwait(false);
        progress?.Report(new AmlogicFlashProgress("romboot",
            $"Starting the loaded U-Boot through the GXL SPL c0e1 handoff at 0x{ddrRun:X8}.", 0, 0));
        await _session.RunAsync(ddrRun, cancellationToken).ConfigureAwait(false);

        throw new AmlogicStageTransitionException(
            "The GXL SPL accepted the c0e0 and c0e1 handoff parameters and started U-Boot, so the USB device "
            + "re-enumerates: release this endpoint, wait for the re-enumerated v2_burning device and open it "
            + "before the storage flash can run.", _session.Stage);
    }

    private AmlogicFlashEntry FindBootEntry(string subType)
    {
        foreach (var entry in _plan.BootEntries)
        {
            if (entry.SizeBytes > 0
                && string.Equals(entry.SubType, subType, StringComparison.OrdinalIgnoreCase))
            {
                return entry;
            }
        }

        throw new AmlogicProtocolException(
            $"The plan carries no '{subType}' boot entry with a payload; the GXL SPL handoff needs both "
            + "USB/U-Boot and USB/DDR.");
    }

    private async Task WriteBootEntryAsync(AmlogicFlashEntry entry, uint address,
        IProgress<AmlogicFlashProgress>? progress, CancellationToken cancellationToken)
    {
        progress?.Report(new AmlogicFlashProgress("load",
            $"Loading '{entry.Name}' ({entry.SizeBytes} bytes) at 0x{address:X8}.", 0, entry.SizeBytes));
        await using var payload = _plan.OpenPayload(entry);
        var relay = new ByteRelay(progress, "load", entry.Name, entry.SizeBytes);
        await _session.WriteLargeMemoryAsync(address, payload, entry.SizeBytes, relay, cancellationToken)
            .ConfigureAwait(false);
    }

    private async Task<uint> ComputeEntryWordSumAsync(AmlogicFlashEntry entry, CancellationToken cancellationToken)
    {
        if (entry.SizeBytes <= 0 || entry.SizeBytes > int.MaxValue)
        {
            throw new AmlogicProtocolException(
                $"The boot entry '{entry.Name}' carries {entry.SizeBytes} bytes, which cannot be checksummed in "
                + "one bounded buffer.");
        }

        var bytes = new byte[entry.SizeBytes];
        await using (var payload = _plan.OpenPayload(entry))
        {
            await payload.ReadExactlyAsync(bytes, cancellationToken).ConfigureAwait(false);
        }

        return AmlogicChecksums.MediaSum(bytes);
    }

    private static byte[] BuildParameterBlock(uint command, uint loadAddress, uint size, uint? checksum,
        int length)
    {
        var block = new byte[length];
        BinaryPrimitives.WriteUInt32LittleEndian(block.AsSpan(0), ParameterMagic);
        BinaryPrimitives.WriteUInt32LittleEndian(block.AsSpan(4), ParameterHeader);
        BinaryPrimitives.WriteUInt32LittleEndian(block.AsSpan(8), command);
        BinaryPrimitives.WriteUInt32LittleEndian(block.AsSpan(24), 1);
        BinaryPrimitives.WriteUInt32LittleEndian(block.AsSpan(28), loadAddress);
        BinaryPrimitives.WriteUInt32LittleEndian(block.AsSpan(32), size);
        if (checksum is { } value)
        {
            BinaryPrimitives.WriteUInt32LittleEndian(block.AsSpan(36), value);
        }

        return block;
    }

    private async Task WriteParameterBlockAsync(uint address, byte[] block, string name,
        IProgress<AmlogicFlashProgress>? progress, CancellationToken cancellationToken)
    {
        progress?.Report(new AmlogicFlashProgress("load",
            $"Writing the {block.Length}-byte {name} BL2 parameter block at 0x{address:X8}.", 0, block.Length));
        await using var stream = new MemoryStream(block, writable: false);
        await _session.WriteLargeMemoryAsync(address, stream, block.Length, null, cancellationToken)
            .ConfigureAwait(false);
    }

    private async Task WaitForParameterReadyAsync(uint address, IProgress<AmlogicFlashProgress>? progress,
        CancellationToken cancellationToken)
    {
        for (var attempt = 0; attempt < CheckParameterAttempts; attempt++)
        {
            var data = await _session.ReadMemoryAsync(address, CheckParameterWindow, cancellationToken)
                .ConfigureAwait(false);
            var magic = BinaryPrimitives.ReadUInt32LittleEndian(data);
            var result = BinaryPrimitives.ReadUInt32LittleEndian(data.AsSpan(12));
            if (magic == ParameterReadyMagic)
            {
                if (result != 0)
                {
                    var srcAddSum = BinaryPrimitives.ReadUInt32LittleEndian(data.AsSpan(36));
                    var generatedAddSum = BinaryPrimitives.ReadUInt32LittleEndian(data.AsSpan(40));
                    throw new AmlogicProtocolException(
                        $"The DDR stage rejected the c0e0 check parameter at 0x{address:X8}: runResult "
                        + $"0x{result:X8}, srcAddSum 0x{srcAddSum:X8}, generatedAddSum 0x{generatedAddSum:X8}.");
                }

                progress?.Report(new AmlogicFlashProgress("romboot",
                    $"The DDR stage acknowledged the c0e0 check parameter at 0x{address:X8} with magic "
                    + $"0x{magic:X8}.", 0, 0));
                return;
            }

            if (attempt + 1 < CheckParameterAttempts)
            {
                await Task.Delay(CheckParameterDelayMs, cancellationToken).ConfigureAwait(false);
            }
        }

        throw new AmlogicProtocolException(
            $"The DDR stage did not set the c0e0 check parameter magic at 0x{address:X8} to "
            + $"0x{ParameterReadyMagic:X8}; the SPL handoff did not run and no storage write was sent.");
    }

    private async Task RunV2Async(IProgress<AmlogicFlashProgress>? progress, CancellationToken cancellationToken)
    {
        if (_options.Mode == AmlogicFlashMode.BootImage)
        {
            await LoadBootImageAsync(progress, cancellationToken).ConfigureAwait(false);
            return;
        }

        var entries = SelectStorageEntries(progress);
        if (entries.Count == 0)
        {
            throw new AmlogicProtocolException("The plan carries no storage partition in the selected scope.");
        }

        await InitialiseStorageAsync(progress, cancellationToken).ConfigureAwait(false);
        foreach (var entry in entries)
        {
            await DownloadEntryAsync(entry, progress, cancellationToken).ConfigureAwait(false);
            if (_options.VerifyAfter)
            {
                await VerifyEntryAsync(entry, progress, cancellationToken).ConfigureAwait(false);
            }
        }

        await CompleteRunAsync(progress, cancellationToken).ConfigureAwait(false);
    }

    private async Task LoadBootImageAsync(IProgress<AmlogicFlashProgress>? progress,
        CancellationToken cancellationToken)
    {
        if (_options.BootImageLoadAddress is not { } loadAddress)
        {
            throw new InvalidOperationException(
                "A boot-image run needs BootImageLoadAddress: the load address is a per-SoC platform fact "
                + "(for example 0xD9000000 for the DDR stage of an S905W-class SoC) and is never guessed.");
        }

        var entry = SelectBootEntry();
        progress?.Report(new AmlogicFlashProgress("load",
            $"Loading boot entry '{entry.Name}' ({entry.SizeBytes} bytes) at 0x{loadAddress:X8}.", 0, entry.SizeBytes));
        await using (var payload = _plan.OpenPayload(entry))
        {
            var relay = new ByteRelay(progress, "load", entry.Name, entry.SizeBytes);
            await _session.WriteLargeMemoryAsync(loadAddress, payload, entry.SizeBytes, relay, cancellationToken)
                .ConfigureAwait(false);
        }

        if (_options.BootImageRunAddress is not { } runAddress)
        {
            progress?.Report(new AmlogicFlashProgress("done",
                $"Boot entry '{entry.Name}' is loaded at 0x{loadAddress:X8} and was not started.", 0, entry.SizeBytes));
            return;
        }

        progress?.Report(new AmlogicFlashProgress("load",
            $"Starting boot entry '{entry.Name}' at 0x{runAddress:X8}.", 0, entry.SizeBytes));
        await _session.RunAsync(runAddress, cancellationToken).ConfigureAwait(false);
        throw new AmlogicStageTransitionException(
            $"The device started the loaded image at 0x{runAddress:X8} and re-enumerates; release this endpoint "
            + "and open the device again once it answers with the next stage.", _session.Stage);
    }

    private AmlogicFlashEntry SelectBootEntry()
    {
        var selected = _options.BootImageEntry;
        if (!string.IsNullOrWhiteSpace(selected))
        {
            foreach (var entry in _plan.BootEntries)
            {
                if (string.Equals(entry.SubType, selected, StringComparison.OrdinalIgnoreCase)
                    || string.Equals(entry.Name, selected, StringComparison.OrdinalIgnoreCase))
                {
                    return entry;
                }
            }

            throw new InvalidOperationException(
                $"The plan carries no boot entry '{selected}'; it carries {_plan.BootEntries.Count} boot entries.");
        }

        return _plan.BootEntries.Count switch
        {
            1 => _plan.BootEntries[0],
            0 => throw new InvalidOperationException("The plan carries no boot entry to load."),
            _ => throw new InvalidOperationException(
                "The plan carries several boot entries; name the one to load in BootImageEntry, because the SPL "
                + "allows one large-memory load per enumeration.")
        };
    }

    private async Task InitialiseStorageAsync(IProgress<AmlogicFlashProgress>? progress,
        CancellationToken cancellationToken)
    {
        var erase = _options.EraseStorage ? "1" : "0";
        progress?.Report(new AmlogicFlashProgress("erase",
            $"disk_initial {erase} ({(_options.EraseStorage ? "erasing" : "keeping")} storage).", 0, 0));
        await _session.SendCommandAsync($"disk_initial {erase}", cancellationToken).ConfigureAwait(false);
        await RequireCommandSuccessAsync("disk_initial", cancellationToken).ConfigureAwait(false);
        await Task.Delay(AmlogicConstants.DiskInitialDelayMs, cancellationToken).ConfigureAwait(false);
    }

    private async Task DownloadEntryAsync(AmlogicFlashEntry entry, IProgress<AmlogicFlashProgress>? progress,
        CancellationToken cancellationToken)
    {
        if (entry.SizeBytes == 0)
        {
            progress?.Report(new AmlogicFlashProgress("skip",
                $"Entry '{entry.Name}' carries no payload; skipped.", 0, 0));
            return;
        }

        var isDtb = string.Equals(entry.MainType, AmlogicConstants.DtbMainType, StringComparison.OrdinalIgnoreCase);
        var media = isDtb ? AmlogicConstants.MemoryMedia : AmlogicConstants.StoreMedia;
        var target = isDtb ? AmlogicConstants.DtbTarget : entry.SubType;
        var command = $"download {media} {target} {entry.StorageFormat} "
            + $"0x{entry.SizeBytes:X}";
        progress?.Report(new AmlogicFlashProgress("download",
            $"Starting '{entry.Name}' ({entry.StorageFormat}, {entry.SizeBytes} bytes).", 0, entry.SizeBytes));
        await _session.SendCommandAsync(command, cancellationToken).ConfigureAwait(false);
        await RequireCommandSuccessAsync($"download {entry.Name}", cancellationToken).ConfigureAwait(false);

        await using (var payload = _plan.OpenPayload(entry))
        {
            var relay = new ByteRelay(progress, "download", entry.Name, entry.SizeBytes);
            await _session.MediaWriteAsync(payload, entry.SizeBytes, relay, cancellationToken).ConfigureAwait(false);
        }

        var status = await _session.BulkCommandAsync("download get_status", cancellationToken).ConfigureAwait(false);
        if (!AmlogicFrames.IsSuccess(status))
        {
            throw new AmlogicProtocolException(
                $"The device reported '{status}' for the completed download of '{entry.SubType}'.");
        }
    }

    private async Task VerifyEntryAsync(AmlogicFlashEntry entry, IProgress<AmlogicFlashProgress>? progress,
        CancellationToken cancellationToken)
    {
        var record = _plan.FindVerifyRecord(entry);
        if (record is null)
        {
            progress?.Report(new AmlogicFlashProgress("verify",
                $"Partition '{entry.SubType}' carries no SHA-1 record; not verified.", 0, 0));
            return;
        }

        var digest = await _plan.ReadVerifyTextAsync(record, cancellationToken).ConfigureAwait(false);
        progress?.Report(new AmlogicFlashProgress("verify",
            $"Verifying '{entry.SubType}': {digest}.", 0, 0));
        var status = await _session.BulkCommandAsync($"verify {digest}", cancellationToken).ConfigureAwait(false);
        if (!AmlogicFrames.IsSuccess(status))
        {
            throw new AmlogicProtocolException(
                $"The device reported '{status}' while verifying '{entry.SubType}'.");
        }
    }

    private async Task CompleteRunAsync(IProgress<AmlogicFlashProgress>? progress,
        CancellationToken cancellationToken)
    {
        progress?.Report(new AmlogicFlashProgress("complete", "Saving burn settings.", 0, 0));
        await _session.SendCommandAsync("save_setting", cancellationToken).ConfigureAwait(false);
        await RequireCommandSuccessAsync("save_setting", cancellationToken).ConfigureAwait(false);
        if (_options.CompletionAction is not { } action)
        {
            progress?.Report(new AmlogicFlashProgress("done", "Flash run completed.", 0, 0));
            return;
        }

        var flag = action == AmlogicRebootMode.PowerOff ? "0" : "1";
        progress?.Report(new AmlogicFlashProgress("complete",
            $"burn_complete {flag} ({(action == AmlogicRebootMode.PowerOff ? "power off" : "reboot")}).", 0, 0));
        try
        {
            await _session.SendCommandAsync($"burn_complete {flag}", cancellationToken).ConfigureAwait(false);
            await RequireCommandSuccessAsync("burn_complete", cancellationToken).ConfigureAwait(false);
            await _session.LeaveStageAsync(action, cancellationToken).ConfigureAwait(false);
        }
        catch (Exception exception) when (exception is TimeoutException
            || (exception is IOException and not AmlogicProtocolException))
        {
            progress?.Report(new AmlogicFlashProgress("complete",
                $"The device dropped the link while leaving the burning stage: {exception.Message}", 0, 0));
        }

        progress?.Report(new AmlogicFlashProgress("done", "Flash run completed.", 0, 0));
    }

    private async Task RequireCommandSuccessAsync(string command, CancellationToken cancellationToken)
    {
        for (var attempt = 0; attempt < AmlogicConstants.StatusAttempts; attempt++)
        {
            var status = await _session.ReadCommandStatusAsync(cancellationToken).ConfigureAwait(false);
            if (AmlogicFrames.IsSuccess(status))
            {
                return;
            }

            if (status.StartsWith("failed", StringComparison.OrdinalIgnoreCase))
            {
                throw new AmlogicProtocolException($"The device rejected '{command}': {status}.");
            }

            await Task.Delay(AmlogicConstants.StatusRetryDelayMs, cancellationToken).ConfigureAwait(false);
        }

        throw new AmlogicProtocolException(
            $"The device did not confirm '{command}' within {AmlogicConstants.StatusAttempts} status reads.");
    }

    private List<AmlogicFlashEntry> SelectStorageEntries(IProgress<AmlogicFlashProgress>? progress)
    {
        var entries = new List<AmlogicFlashEntry>();
        foreach (var entry in _plan.WritableEntries)
        {
            if (entry.Kind != AmlogicFlashEntryKind.Storage)
            {
                continue;
            }

            if (_options.Partitions.Count > 0
                && !_options.Partitions.Contains(entry.SubType, StringComparer.OrdinalIgnoreCase))
            {
                progress?.Report(new AmlogicFlashProgress("skip",
                    $"Entry '{entry.Name}' is outside the selected scope; skipped.", 0, 0));
                continue;
            }

            entries.Add(entry);
        }

        return entries;
    }

    private sealed class ByteRelay(IProgress<AmlogicFlashProgress>? sink, string stage, string target, long total)
        : IProgress<long>
    {
        private long _last;

        public void Report(long value)
        {
            if (sink is null || (value - _last < ProgressStep && value < total))
            {
                return;
            }

            _last = value;
            sink.Report(new AmlogicFlashProgress(stage,
                $"'{target}': {value} of {total} bytes.", value, total));
        }
    }
}