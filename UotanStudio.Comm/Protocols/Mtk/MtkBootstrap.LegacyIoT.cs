using UotanStudio.Comm.Protocols.Mtk.Profile;
using UotanStudio.Comm.Protocols.Mtk.Upload;
using UotanStudio.Firmware.Formats.Mtk;
using UotanStudio.Hash.Digests;

namespace UotanStudio.Comm.Protocols.Mtk;

public static partial class MtkBootstrap
{
    /// <summary>Checks the loader directory for a unique compatible Legacy IoT layout without device I/O.
    /// <para>仅检查加载器目录中是否有唯一兼容的 Legacy IoT 布局，不访问设备。</para></summary>
    /// <param name="profile">The parsed loader profile.<para>已解析的加载器配置。</para></param>
    /// <param name="device">The queried target identity.<para>已查询的目标身份。</para></param>
    /// <param name="identityMatch">The required revision policy.<para>要求的版本匹配策略。</para></param>
    /// <returns>The zero-based entry index.<para>从零开始的条目索引。</para></returns>
    /// <exception cref="NotSupportedException">The chip or loader generation is unsupported.
    /// <para>不支持此芯片或加载器代际。</para></exception>
    /// <exception cref="InvalidOperationException">No unique compatible entry exists.
    /// <para>没有唯一兼容的条目。</para></exception>
    public static int MatchLegacyIoTEntry(MtkLoaderProfile profile, MtkDeviceInfo device, MtkDaIdentityMatch identityMatch)
    {
        ArgumentNullException.ThrowIfNull(profile);
        ArgumentNullException.ThrowIfNull(device);
        if (!Enum.IsDefined(identityMatch))
        {
            throw new ArgumentOutOfRangeException(nameof(identityMatch));
        }
        if (!MtkChipCatalog.SupportsLegacyIoT(device.HardwareCode) || profile.Container.HeaderIndicatesV6)
        {
            throw new NotSupportedException($"Legacy IoT requires a supported chip and a V5 loader (HW 0x{device.HardwareCode:X4}).");
        }

        var entries = profile.Container.Entries;
        var selected = -1;
        for (var i = 0; i < entries.Count; i++)
        {
            var entry = entries[i];
            if (!MatchesIdentity(entry, device, identityMatch) || !IsLegacyIoTLayout(entry))
            {
                continue;
            }
            if (selected >= 0)
            {
                throw new InvalidOperationException($"Multiple Legacy IoT entries match hardware 0x{device.HardwareCode:X4}.");
            }
            selected = i;
        }
        return selected >= 0 ? selected
            : throw new InvalidOperationException($"No compatible Legacy IoT entry matches hardware 0x{device.HardwareCode:X4}.");
    }

    private static int[] LegacyIoTIndices(MtkDaEntry entry) => entry.HardwareCode == 0x6261
        ? [entry.EntryRegionIndex, entry.EntryRegionIndex + 1, entry.EntryRegionIndex + 2]
        : [0, entry.EntryRegionIndex, 4, 5];

    private static bool IsLegacyIoTLayout(MtkDaEntry entry)
    {
        var regions = entry.Regions;
        var start = entry.EntryRegionIndex;
        if (!MtkDaDescriptor.IsStageOneUsable(regions[start]))
        {
            return false;
        }

        if (entry.HardwareCode == 0x6261)
        {
            if (start + 2 >= regions.Count || !MtkDaDescriptor.IsStageOneUsable(regions[start + 1])
                || regions[start + 2] is not { Length: >= 0x1D4, SignatureLength: 0 })
            {
                return false;
            }
        }
        else
        {
            if (regions.Count < 6 || start is 0 or >= 4 || (start < 3 && regions[start + 1].Length != 0)
                || regions[0].SignatureLength != 0 || regions[4].SignatureLength != 0
                || regions[5] is not { Length: >= 23 and <= 255, SignatureLength: 0 }
                || regions[4].Length % regions[5].Length != 0)
            {
                return false;
            }
        }

        var indices = LegacyIoTIndices(entry);
        for (var i = 0; i < indices.Length; i++)
        {
            var current = regions[indices[i]];
            if (!MtkDaDescriptor.IsStageTwoUsable(current))
            {
                return false;
            }
            for (var j = 0; j < i; j++)
            {
                var other = regions[indices[j]];
                if (current.FileOffset < (long)other.FileOffset + other.Length
                    && other.FileOffset < (long)current.FileOffset + current.Length)
                {
                    return false;
                }
            }
        }
        return true;
    }

    /// <summary>Starts the matched Legacy IoT agent and discovers NOR storage. Startup failure disposes the session.
    /// <para>启动匹配的 Legacy IoT 代理并探测 NOR 存储。启动失败时释放会话。</para></summary>
    /// <param name="session">The created or identified session.<para>已创建或已查询身份的会话。</para></param>
    /// <param name="startup">The NOR loader profile and authorization resources.<para>NOR 加载器配置与认证资源。</para></param>
    /// <param name="confirmed">Explicit permission to upload and execute the selected agent.
    /// <para>显式授权上传并执行选定的代理。</para></param>
    /// <param name="cancellationToken">The operation cancellation token.<para>操作取消令牌。</para></param>
    /// <returns>The same session after storage discovery.<para>探测存储后的同一会话。</para></returns>
    /// <exception cref="UnauthorizedAccessException">Confirmation or required authorization material is missing.
    /// <para>缺少确认或设备要求的认证材料。</para></exception>
    public static async Task<MtkSession> MatchLegacyIoTAsync(MtkSession session, MtkAutoStartup startup,
        bool confirmed, CancellationToken cancellationToken = default)
    {
        ArgumentNullException.ThrowIfNull(session);
        ArgumentNullException.ThrowIfNull(startup);
        if (!confirmed)
        {
            throw new UnauthorizedAccessException("Legacy IoT agent upload and execution require explicit confirmation.");
        }
        ValidateStartup(startup);
        MtkSession.ValidateSlaTimeout(startup.SlaTimeoutMs);
        if (startup.StorageKind != MtkXFlashStorageKind.Nor || startup.Legacy is not null
            || startup.Xml is not null || startup.EmiParameters is not null)
        {
            throw new ArgumentException("Legacy IoT requires NOR without standard Legacy, XML or EMI options.", nameof(startup));
        }
        var order = CaptureBootResourceOrder(startup.BootResourceOrder, startup.BootResourceProvider);
        try
        {
            var device = await session.InitializeAsync(cancellationToken).ConfigureAwait(false);
            var index = MatchLegacyIoTEntry(startup.Profile, device, startup.IdentityMatch);
            var required = ResolveBootResourceOrder(order, startup.BootResourceProvider, device);
            if ((device.DownloadAgentAuthenticationRequired && !required.Contains(MtkBootResourceKind.Authentication))
                || (device.RootCertificateRequired && !required.Contains(MtkBootResourceKind.RootCertificate))
                || (device.SerialLinkAuthenticationRequired && startup.BromSlaProvider is null))
            {
                throw new UnauthorizedAccessException("The target requires additional Legacy IoT authorization resources.");
            }

            var stages = await ReadLegacyIoTStagesAsync(startup.Profile, index, cancellationToken).ConfigureAwait(false);
            if (startup.DisablePreloaderWatchdog)
            {
                await session.DisablePreloaderWatchdogForBootRomAsync(device, cancellationToken).ConfigureAwait(false);
            }
            await UploadBootResourcesAsync(session, device, startup.BootResourceProvider, required, cancellationToken)
                .ConfigureAwait(false);
            await session.InitializeLegacyIoTAsync(stages, confirmed, cancellationToken, startup.BromSlaProvider)
                .ConfigureAwait(false);
            cancellationToken.ThrowIfCancellationRequested();
            session.LegacyIoTLoaderSha256 = startup.Profile.Sha256Hex;
            session.NoteUploadStage(MtkDaUploadStage.StorageDiscovered);
            session.NoteUploadStage(MtkDaUploadStage.Completed);
            return session;
        }
        catch
        {
            session.Dispose();
            throw;
        }
    }

    internal static async Task<MtkIoTStage[]> ReadLegacyIoTStagesAsync(MtkLoaderProfile profile, int index,
        CancellationToken cancellationToken)
    {
        cancellationToken.ThrowIfCancellationRequested();
        var entry = profile.Container.Entries[index];
        if (!IsLegacyIoTLayout(entry))
        {
            throw new InvalidDataException("The selected entry has an invalid Legacy IoT stage layout.");
        }
        await using var source = new FileStream(profile.FilePath, FileMode.Open, FileAccess.Read, FileShare.Read,
            4096, FileOptions.Asynchronous);
        var digest = await Sha256.ComputeHashAsync(source, cancellationToken).ConfigureAwait(false);
        if (!string.Equals(Convert.ToHexString(digest), profile.Sha256Hex, StringComparison.Ordinal))
        {
            throw new InvalidDataException("The Legacy IoT loader changed after profile selection.");
        }

        var indices = LegacyIoTIndices(entry);
        var stages = new MtkIoTStage[indices.Length];
        for (var i = 0; i < indices.Length; i++)
        {
            cancellationToken.ThrowIfCancellationRequested();
            var region = entry.Regions[indices[i]];
            source.Position = region.FileOffset;
            var bytes = new byte[region.Length];
            await source.ReadExactlyAsync(bytes, cancellationToken).ConfigureAwait(false);
            stages[i] = new MtkIoTStage(region.LoadAddress, region.SignatureLength, bytes);
        }
        return stages;
    }
}