using System.Text.RegularExpressions;
using UotanStudio.Tests.Firmware.Architecture;
using Xunit;

namespace UotanStudio.Tests.Architecture;

/// <summary>
/// Freezes the synchronous blocking boundary in <c>UotanStudio.Comm</c>: every production
/// <c>GetAwaiter().GetResult()</c> must be one of the sites in the frozen <c>Whitelist</c> below,
/// and any new site fails the gate.
/// <para>冻结 <c>UotanStudio.Comm</c> 的同步阻塞边界：生产代码中的每个
/// <c>GetAwaiter().GetResult()</c> 都必须列在本测试冻结的 <c>Whitelist</c> 中，新增站点会使门失败。</para>
/// </summary>
/// <remarks>
/// Scanning is line-oriented text over the checked-out Comm project, skipping build outputs, as in the other
/// architecture gates. Documentation comments are not code and cannot introduce a blocking wait, so they are
/// ignored. The whitelist is keyed by repository-relative path and one-based line number; removing or moving a
/// site therefore requires an explicit whitelist update in the same change, which is the intended review signal.
/// <para>与其它架构门一致，这里按行扫描检出的 Comm 工程并跳过构建产物。文档注释不是代码，不会引入阻塞等待，
/// 因此忽略。白名单以仓库相对路径和从一开始的行号为键；删除或移动站点必须在同一次改动中显式更新白名单，
/// 这正是该门希望触发的评审信号。</para>
/// </remarks>
public sealed partial class SyncBoundaryGuardTests
{
    private const string CommProjectDirectory = "UotanStudio.Comm";

    private static readonly string[] Whitelist =
    [
        "UotanStudio.Comm/Devices/Services/DeviceController/DeviceController.SpacemiTOperations.cs:242",
        "UotanStudio.Comm/Devices/Services/DeviceController/DeviceController.SpacemiTOperations.cs:306",
        "UotanStudio.Comm/Devices/Services/DeviceController/DeviceController.SpacemiTOperations.cs:322",
        "UotanStudio.Comm/Devices/Services/DeviceController/DeviceController.cs:1171",
        "UotanStudio.Comm/Devices/Services/DeviceLease.cs:321",
        "UotanStudio.Comm/Devices/Services/DeviceController/DeviceController.Operations.cs:212",
        "UotanStudio.Comm/Protocols/Adb/AdbDeviceServices.cs:78",
        "UotanStudio.Comm/Protocols/Adb/AdbServerShellChannel.cs:221",
        "UotanStudio.Comm/Protocols/Adb/AdbServerServices.cs:742",
        "UotanStudio.Comm/Protocols/Adb/AdbSession.cs:270",
        "UotanStudio.Comm/Protocols/Adb/AdbSyncClient.V2.cs:694",
        "UotanStudio.Comm/Protocols/Adb/AdbSyncClient.V2.cs:747",
        "UotanStudio.Comm/Protocols/Adb/Pairing/AdbPairingConnection.cs:67",
        "UotanStudio.Comm/Protocols/Hdc/HdcServerAppClient.cs:255",
        "UotanStudio.Comm/Protocols/Hdc/HdcServerClient.cs:54",
        "UotanStudio.Comm/Protocols/Hdc/HdcServerClient.cs:63",
        "UotanStudio.Comm/Protocols/Hdc/HdcServerClient.cs:233",
        "UotanStudio.Comm/Protocols/Hdc/HdcServerSyncClient.cs:315",
        "UotanStudio.Comm/Protocols/Hdc/HdcServerTaskChannel.cs:222",
        "UotanStudio.Comm/Protocols/Hdc/HdcShellClient.cs:139",
        "UotanStudio.Comm/Protocols/Mtk/MtkLegacyFlashPlan.cs:517",
        "UotanStudio.Comm/Routing/DebugBridgeRoute.cs:149",
        "UotanStudio.Comm/Routing/DebugBridgeRoute.cs:190",
        "UotanStudio.Comm/Routing/DebugBridgeRoute.cs:338",
        "UotanStudio.Comm/Transports/Tcp/AdbTcpTransport.cs:87",
        "UotanStudio.Comm/Transports/Tcp/AdbTlsTransport.cs:190",
        "UotanStudio.Comm/Transports/Tcp/AdbTlsTransport.cs:259",
        "UotanStudio.Comm/Transports/Tcp/AdbTlsTransport.cs:353",
        "UotanStudio.Comm/Transports/Tcp/AdbTlsTransport.cs:446",
        "UotanStudio.Comm/Transports/Usb/Backend/Linux/LinuxUsbDevice.cs:759",
        "UotanStudio.Comm/Transports/Usb/Backend/Linux/LinuxUsbDevice.cs:762",
        "UotanStudio.Comm/Transports/Usb/Backend/Linux/UdevHotplugMonitor.cs:383",
    ];

    [Fact]
    public void ProductionSources_SyncWaitSites_MatchTheFrozenWhitelist()
    {
        var root = RepositoryLayout.LocateRoot();
        var files = FirmwareContextDependencyScanner
            .ReadSourceFiles(Path.Combine(root, CommProjectDirectory))
            .Select(entry => (Path.GetRelativePath(root, entry.Path).Replace('\\', '/'), RepositoryLayout.NormalizeLineBreaks(entry.Content)))
            .OrderBy(entry => entry.Item1, StringComparer.Ordinal)
            .ToArray();

        Assert.True(files.Length > 0, "The scan read no Comm source files, so it never reached the production tree.");
        var sites = files.SelectMany(entry => ScanContent(entry.Item1, entry.Item2)).ToArray();
        Assert.Equal(Whitelist.OrderBy(entry => entry, StringComparer.Ordinal), sites.OrderBy(entry => entry, StringComparer.Ordinal));
    }

    [Fact]
    public void Whitelist_ContainsOnlyDistinctEntries()
    {
        Assert.Equal(32, Whitelist.Length);
        Assert.Equal(Whitelist.Length, Whitelist.Distinct(StringComparer.Ordinal).Count());
    }

    [Fact]
    public void ScanContent_NewSyncWait_ReportsItsOwnFileAndLine()
    {
        var offenders = ScanContent("UotanStudio.Comm/Sample.cs", string.Join('\n',
            "public void Sample()",
            "{",
            "    ExecuteAsync().GetAwaiter().GetResult();",
            "}"));

        Assert.Equal(["UotanStudio.Comm/Sample.cs:3"], offenders);
    }

    [Fact]
    public void ScanContent_DocumentationLine_IsNotCountedAsAProductionSite()
    {
        var offenders = ScanContent("UotanStudio.Comm/Sample.cs", string.Join('\n',
            "/// <summary>Avoid <c>.GetAwaiter().GetResult()</c> in production.</summary>",
            "public void Sample() { }"));

        Assert.Empty(offenders);
    }

    private static IEnumerable<string> ScanContent(string relativePath, string content)
    {
        var lineNumber = 0;
        foreach (var line in content.Split('\n'))
        {
            lineNumber++;
            if (line.TrimStart().StartsWith("///", StringComparison.Ordinal))
            {
                continue;
            }

            if (SyncWaitPattern().IsMatch(line))
            {
                yield return $"{relativePath}:{lineNumber}";
            }
        }
    }

    [GeneratedRegex(@"\.GetAwaiter\(\)\.GetResult\(\)", RegexOptions.CultureInvariant)]
    private static partial Regex SyncWaitPattern();
}