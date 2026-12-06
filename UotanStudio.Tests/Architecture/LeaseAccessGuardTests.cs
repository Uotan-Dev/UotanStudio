using System.Text.RegularExpressions;
using Xunit;

namespace UotanStudio.Tests.Architecture;

/// <summary>
/// Freezes direct <c>DeviceLease.TryGetSession&lt;T&gt;</c> access outside <c>UotanStudio.Comm</c>. A settled device's
/// FIFO, strictly serial command path runs through <c>IDeviceCommandPort</c>; a caller that reaches the protocol
/// session directly runs concurrently with commands queued on the same device. Every host, MCP and mirroring
/// production call site is recorded in <c>FrozenLeaseAccessSites</c> with its justification. A new site, an edited
/// justification or a moved call fails the gate and requires an explicit review.
/// <para>冻结 <c>UotanStudio.Comm</c> 之外的 <c>DeviceLease.TryGetSession&lt;T&gt;</c> 直接访问。已稳定设备的 FIFO、
/// 严格串行命令路径经由 <c>IDeviceCommandPort</c>；直接触达协议会话的调用方会与同一设备上排队的命令并发执行。
/// 宿主、MCP 与投屏的每个生产调用点连同其理由登记在 <c>FrozenLeaseAccessSites</c> 中。新增调用点、修改理由或移动
/// 调用都会使门禁失败，必须显式评审。</para>
/// </summary>
/// <remarks>
/// Scanning is line-oriented text over the checked-out host, MCP and mirroring projects, skipping build outputs, as
/// in the other architecture gates. Documentation comments are not code and cannot introduce a session lookup, so
/// they are ignored. Keys are the repository-relative path and one-based line number, so adding or moving a site
/// requires a whitelist update in the same change.
/// <para>与其它架构门一致，这里按行扫描检出的宿主、MCP 与投屏工程并跳过构建产物。文档注释不是代码，不会引入会话
/// 查找，因此忽略。键为仓库相对路径与从一开始的行号；新增或移动站点必须在同一次改动中更新白名单。</para>
/// </remarks>
public sealed partial class LeaseAccessGuardTests
{
    private const string HostProjectDirectory = "UotanStudio";
    private const string McpProjectDirectory = "UotanStudio.Mcp";
    private const string MirroringProjectDirectory = "UotanStudio.Mirroring";

    private static readonly string[] ScannedProjectDirectories =
    [
        HostProjectDirectory,
        McpProjectDirectory,
        MirroringProjectDirectory,
    ];

    private static readonly IReadOnlyDictionary<string, string> FrozenLeaseAccessSites =
        new Dictionary<string, string>(StringComparer.Ordinal)
        {
            ["UotanStudio/Services/Devices/DeviceMonitorService.Arrivals.cs:114"] =
                "Reads handshake identity from a freshly handshaken MTK lease during arrival registration.",
            ["UotanStudio/Services/Devices/DeviceMonitorService.ControlledSessions.cs:469"] =
                "Validates the ADB session of an exclusive, short-lived lease from the host's controlled-session path.",
            ["UotanStudio/Services/Devices/DeviceMonitorService.Sessions.cs:197"] =
                "Validates the ADB session handed out by the host's own exclusive endpoint-open path.",
            ["UotanStudio/Services/Devices/DeviceMonitorService.SpacemiT.cs:75"] =
                "Leases a Fastboot endpoint for a SpacemiT readback transaction outside the ADB/HDC stream capabilities.",
            ["UotanStudio/Services/Devices/DeviceMonitorService.Sunxi.cs:98"] =
                "Leases a Sunxi endpoint for one bounded FEL/FES transaction whose protocol has no Commands/Streams surface.",
            ["UotanStudio/Services/Devices/DeviceMonitorService.Sunxi.cs:318"] =
                "Checks the FEL-mode gate on a leased Sunxi endpoint before the FES handoff reopens it.",
            ["UotanStudio/Services/Devices/DeviceMonitorService.Sunxi.cs:436"] =
                "Probes a freshly reopened Sunxi endpoint to confirm FES mode before parking the lease.",
            ["UotanStudio/Services/Devices/DeviceMonitorService.Transactions.cs:262"] =
                "Leases a Fastboot endpoint for one bounded transaction; Fastboot has no Commands/Streams surface.",
            ["UotanStudio/Services/Devices/DeviceMonitorService.Transactions.cs:545"] =
                "Validates the RKDL session of the re-enumerated Rockchip lease before the loader flash phase.",
            ["UotanStudio/Services/Devices/DeviceMonitorService.Transactions.cs:586"] =
                "Leases an RKDL endpoint for one bounded transaction outside the ADB/HDC stream capabilities.",
            ["UotanStudio/Services/Devices/DeviceMonitorService.Unisoc.cs:70"] =
                "Resolves the UNISOC session inside an Operations.RunAsync callback on a protocol with no Commands/Streams surface.",
            ["UotanStudio/Services/Devices/EdlConnectionCache.cs:155"] =
                "Checks whether a parked EDL lease is still connected for cache reuse.",
            ["UotanStudio/Services/Devices/HdcDirectConnection.cs:91"] =
                "Validates a direct-USB HDC lease before handing it to SettleLease.",
            ["UotanStudio/Services/Devices/MtkConnectionCache.cs:128"] =
                "Reads the serial port name of a parked MTK lease for cache keying.",
            ["UotanStudio/Services/Devices/MtkConnectionCache.cs:136"] =
                "Checks whether a parked MTK lease is still connected and belongs to the current holder.",
            ["UotanStudio/Services/Devices/MtkConnectionCache.cs:586"] =
                "Reads the handshake identity of a parked MTK lease for a cache hit.",
            ["UotanStudio/Services/Devices/MtkConnectionCache.cs:597"] =
                "Resolves the MTK session of a parked lease before disposing it.",
            ["UotanStudio.Mcp/Tools/HeadlessDeviceManagerGateway.cs:156"] =
                "Validates the ADB session of an exclusive lease opened for an async MCP ADB operation.",
            ["UotanStudio.Mcp/Tools/HeadlessDeviceManagerGateway.cs:196"] =
                "Validates the ADB session of an exclusive lease opened for a synchronous MCP ADB operation.",
            ["UotanStudio.Mcp/Tools/HeadlessDeviceManagerGateway.cs:424"] =
                "Leases a Fastboot endpoint for one bounded MCP transaction; Fastboot has no Commands/Streams surface.",
            ["UotanStudio.Mcp/Tools/HeadlessDeviceManagerGateway.cs:485"] =
                "Leases an EDL or MTK endpoint for one bounded MCP transaction through the generic protocol-session path.",
        };

    [Fact]
    public void ProductionSources_DirectLeaseAccess_MatchTheFrozenKeepList()
    {
        var root = RepositoryLayout.LocateRoot();
        var sites = new List<string>();
        foreach (var directory in ScannedProjectDirectories)
        {
            foreach (var (path, content) in RepositoryLayout.SourceFiles(directory))
            {
                sites.AddRange(ScanContent(path, content));
            }
        }

        sites.Sort(StringComparer.Ordinal);
        Assert.True(sites.Count > 0, "The scan read no production sources, so it never reached the guarded projects.");
        Assert.Equal(FrozenLeaseAccessSites.Keys.OrderBy(entry => entry, StringComparer.Ordinal), sites);
    }

    [Fact]
    public void FrozenKeepList_ContainsOnlyDistinctJustifiedSitesInScannedProjects()
    {
        Assert.Equal(21, FrozenLeaseAccessSites.Count);
        Assert.Equal(FrozenLeaseAccessSites.Count, FrozenLeaseAccessSites.Keys.Distinct(StringComparer.Ordinal).Count());
        foreach (var (site, justification) in FrozenLeaseAccessSites)
        {
            Assert.False(string.IsNullOrWhiteSpace(justification), site + " has no justification.");
            Assert.Contains(":", site, StringComparison.Ordinal);
            var directory = site.Split('/')[0];
            Assert.Contains(directory, ScannedProjectDirectories);
        }
    }

    [Fact]
    public void ScanContent_NewDirectLeaseAccess_ReportsItsOwnFileAndLine()
    {
        var offenders = ScanContent("UotanStudio/Services/Sample.cs", string.Join('\n',
            "if (!lease.TryGetSession<FastbootSession>(out var session))",
            "{",
            "    throw new IOException(\"Missing session.\");",
            "}"));

        Assert.Equal(["UotanStudio/Services/Sample.cs:1"], offenders);
    }

    [Fact]
    public void ScanContent_CommentsAndLookalikes_AreNotCountedAsProductionSites()
    {
        var offenders = ScanContent("UotanStudio/Services/Sample.cs", string.Join('\n',
            "/// <remarks>Avoid <c>TryGetSession&lt;T&gt;</c> here.</remarks>",
            "// lease.TryGetSession<FastbootSession>(out var session);",
            "TryGetSessionWithoutLease(out var other);",
            "session.TryGetSession = null;"));

        Assert.Empty(offenders);
    }

    private static IEnumerable<string> ScanContent(string relativePath, string content)
    {
        var lineNumber = 0;
        foreach (var line in content.Split('\n'))
        {
            lineNumber++;
            var trimmed = line.TrimStart();
            if (trimmed.StartsWith("///", StringComparison.Ordinal)
                || trimmed.StartsWith("//", StringComparison.Ordinal))
            {
                continue;
            }

            if (DirectLeaseAccessPattern().IsMatch(line))
            {
                yield return $"{relativePath}:{lineNumber}";
            }
        }
    }

    [GeneratedRegex(@"\bTryGetSession\s*<", RegexOptions.CultureInvariant)]
    private static partial Regex DirectLeaseAccessPattern();
}