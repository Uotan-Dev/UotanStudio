using UotanStudio.Comm.Protocols.Edl;
using UotanStudio.Comm.Protocols.Edl.Programmer;
using UotanStudio.Services.Devices;

namespace UotanStudio.Services.Flash;

internal sealed record EdlProgrammerDirectoryResult
{
    internal required EdlProgrammerMatchDecision Decision { get; init; }

    internal EdlProgrammerDescriptor? Descriptor { get; init; }

    internal bool IsUploadEligible { get; init; }

    internal int CandidateCount { get; init; }

    internal int SkippedCount { get; init; }

    internal IReadOnlyList<EdlProgrammerCandidateReason> CandidateReasons { get; init; } = [];
}

internal static class EdlProgrammerDirectoryService
{
    /// <summary>
    /// Scans the user-selected programmer folder and reports its catalog row statistics; it never
    /// touches a device and performs no matching.
    /// <para>扫描用户选定的 programmer 目录并返回其目录条目统计；不接触设备，也不做任何匹配。</para>
    /// </summary>
    /// <param name="directoryPath">The user-selected programmer folder. <para>用户选定的 programmer 目录。</para></param>
    /// <param name="ct">Cancellation token. <para>取消令牌。</para></param>
    /// <returns>The admitted-row and skipped-file statistics. <para>入册条目与被跳过文件的统计。</para></returns>
    /// <exception cref="ArgumentException">Thrown when <paramref name="directoryPath"/> is null or blank. <para><paramref name="directoryPath"/> 为 null 或仅空白。</para></exception>
    /// <exception cref="DirectoryNotFoundException">The folder does not exist; thrown before any file is opened. <para>目录不存在；该异常在任何文件被打开之前抛出。</para></exception>
    internal static EdlProgrammerDirectoryResult ScanAsync(string directoryPath, CancellationToken ct)
    {
        ArgumentException.ThrowIfNullOrWhiteSpace(directoryPath);
        var scan = EdlProgrammerFolderScanner.Scan(directoryPath, ct);
        var catalog = EdlProgrammerCatalog.FromDescriptors(scan.Descriptors);
        return new EdlProgrammerDirectoryResult
        {
            Decision = EdlProgrammerMatchDecision.NeedsExplicitSelection,
            CandidateCount = catalog.Descriptors.Count,
            SkippedCount = scan.Skipped.Count
        };
    }

    /// <summary>
    /// Positively matches the selected folder against the Sahara identity the target reported; only
    /// a unique match returns a descriptor.
    /// <para>按目标已上报的 Sahara 身份在选定目录中做正匹配；仅唯一匹配返回描述符。</para>
    /// </summary>
    /// <param name="device">The target EDL endpoint. <para>目标 EDL 端点。</para></param>
    /// <param name="directoryPath">The user-selected programmer folder. <para>用户选定的 programmer 目录。</para></param>
    /// <param name="ct">Cancellation token. <para>取消令牌。</para></param>
    /// <returns>The matching verdict with per-candidate reasons; a non-unique match carries no descriptor. <para>匹配结论，含逐候选原因；非唯一匹配不携带描述符。</para></returns>
    /// <exception cref="ArgumentNullException">Thrown when <paramref name="device"/> is <see langword="null"/>. <para><paramref name="device"/> 为 <see langword="null"/>。</para></exception>
    /// <exception cref="ArgumentException">Thrown when <paramref name="directoryPath"/> is null or blank. <para><paramref name="directoryPath"/> 为 null 或仅空白。</para></exception>
    /// <exception cref="DirectoryNotFoundException">The folder does not exist; thrown before any file is opened. <para>目录不存在；该异常在任何文件被打开之前抛出。</para></exception>
    internal static EdlProgrammerDirectoryResult MatchAsync(DetectedDevice device, string directoryPath,
        CancellationToken ct)
    {
        ArgumentNullException.ThrowIfNull(device);
        var identity = App.DeviceMonitor.GetEdlDetails(device)?.Identity;
        return MatchCore(directoryPath, identity, ct);
    }

    /// <summary>
    /// The matching core that touches no device monitor: the folder scan and the identity match
    /// need nothing but an already reported identity.
    /// <para>不接触设备监听的匹配核心：目录扫描与身份匹配只需要一个已上报的身份。</para>
    /// </summary>
    /// <param name="directoryPath">The user-selected programmer folder. <para>用户选定的 programmer 目录。</para></param>
    /// <param name="identity">The Sahara identity the target reported, or <see langword="null"/> when it reported none. <para>目标已上报的 Sahara 身份，未上报时为 <see langword="null"/>。</para></param>
    /// <param name="ct">Cancellation token. <para>取消令牌。</para></param>
    /// <returns>The matching verdict with per-candidate reasons; a non-unique match carries no descriptor. <para>匹配结论，含逐候选原因；非唯一匹配不携带描述符。</para></returns>
    /// <exception cref="ArgumentException">Thrown when <paramref name="directoryPath"/> is null or blank. <para><paramref name="directoryPath"/> 为 null 或仅空白。</para></exception>
    /// <exception cref="DirectoryNotFoundException">The folder does not exist; thrown before any file is opened. <para>目录不存在；该异常在任何文件被打开之前抛出。</para></exception>
    internal static EdlProgrammerDirectoryResult MatchCore(string directoryPath, SaharaDeviceIdentity? identity,
        CancellationToken ct)
    {
        ArgumentException.ThrowIfNullOrWhiteSpace(directoryPath);
        var scan = EdlProgrammerFolderScanner.Scan(directoryPath, ct);
        var catalog = EdlProgrammerCatalog.FromDescriptors(scan.Descriptors);
        var selection = EdlRuleProgrammerSelector.Instance.Select(identity, catalog, ct);
        return new EdlProgrammerDirectoryResult
        {
            Decision = selection.Decision,
            Descriptor = selection.IsUploadEligible ? selection.Descriptor : null,
            IsUploadEligible = selection.IsUploadEligible,
            CandidateCount = catalog.Descriptors.Count,
            SkippedCount = scan.Skipped.Count,
            CandidateReasons = selection.PerCandidateReasons
        };
    }
}