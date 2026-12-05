using System.Text.RegularExpressions;
using Xunit;

namespace UotanStudio.Tests.Architecture;

/// <summary>
/// Guards the static boundaries of the Comm refactor: only Comm owns device I/O, only Comm's own code opens a
/// device transport, and the canonical protocol identity is <c>ProtocolId</c> instead of a second source of bare
/// protocol-token literals at routing and session boundaries.
/// <para>冻结 Comm 重构的静态边界：设备 I/O 只由 Comm 持有，只有 Comm 自身代码能打开设备传输，路由与会话边界的
/// 规范协议身份是 <c>ProtocolId</c> 而非裸协议标记字面量的第二事实来源。</para>
/// </summary>
/// <remarks>
/// Every gate is deliberately conservative: it scans line-oriented text as the other architecture gates do, ignores
/// comments, and whitelists known non-device sockets (the AGC callback, the loopback MCP server and AirPlay
/// presentation listeners). Each pattern also has a synthetic unit test so a future edit cannot silently stop matching.
/// <para>每道门都刻意保守：与其它架构门一样按行扫描文本、忽略注释，并对已知的非设备 socket（AGC 回调、回环 MCP
/// server 与 AirPlay 呈现监听器）设白名单。每个模式都有合成用例，防止后续改动使匹配静默失效。</para>
/// </remarks>
public sealed partial class CommBoundaryGuardTests
{
    private const string HostProjectDirectory = "UotanStudio";
    private const string McpProjectDirectory = "UotanStudio.Mcp";
    private const string MirroringProjectDirectory = "UotanStudio.Mirroring";
    private const string CommProjectDirectory = "UotanStudio.Comm";

    private static readonly string[] HostOwnedProjectDirectories =
    [
        HostProjectDirectory,
        McpProjectDirectory,
        MirroringProjectDirectory,
    ];

    private static readonly IReadOnlyDictionary<string, string> NonDeviceSocketOwners =
        new Dictionary<string, string>(StringComparer.Ordinal)
        {
            ["UotanStudio/Services/Harmony/AgcSessionService.cs"] =
                "One-shot loopback HTTP callback for DevEco browser login; not a device transport.",
            ["UotanStudio.Mcp/Http/McpHttpServerHost.cs"] =
                "Loopback-only MCP server endpoint; not a device transport.",
            ["UotanStudio.Mirroring/AirPlay/AirPlayReceiverClient.cs"] =
                "AirPlay presentation UDP socket; scrcpy/AirPlay belong to Mirroring, not Comm.",
            ["UotanStudio.Mirroring/AirPlay/Mdns/AirPlayMdnsAdvertiser.cs"] =
                "AirPlay mDNS advertisement socket; a presentation service, not a device transport.",
            ["UotanStudio.Mirroring/AirPlay/Rtsp/AirPlayRtspServer.cs"] =
                "AirPlay RTSP listener for screen mirroring; not a device transport.",
        };

    private static readonly HashSet<string> CommSessionFactoriesFile =
        new(StringComparer.Ordinal) { "UotanStudio.Comm/Devices/Services/Sessions/DefaultDeviceSessionFactories.cs" };

    [Fact]
    public void HostProjects_NoRawDeviceTransportConstruction()
    {
        var offenders = new List<string>();
        foreach (var directory in HostOwnedProjectDirectories)
        {
            foreach (var (path, content) in RepositoryLayout.SourceFiles(directory))
            {
                if (NonDeviceSocketOwners.ContainsKey(path))
                {
                    continue;
                }

                foreach (var line in CodeLines(content))
                {
                    if (RawDeviceTransportPattern().IsMatch(line))
                    {
                        offenders.Add($"{path}: {line.Trim()}");
                    }
                }
            }
        }

        Assert.True(offenders.Count == 0,
            "Host/MCP/Mirroring must not construct USB, serial or device socket transports directly:\n"
            + string.Join("\n", offenders));
    }

    [Fact]
    public void Comm_RequireProtocol_GuardsUseProtocolIdentity()
    {
        var offenders = new List<string>();
        foreach (var (path, content) in RepositoryLayout.SourceFiles(CommProjectDirectory))
        {
            if (!CommSessionFactoriesFile.Contains(path))
            {
                continue;
            }

            foreach (var line in CodeLines(content))
            {
                if (BareProtocolGuardPattern().IsMatch(line))
                {
                    offenders.Add($"{path}: {line.Trim()}");
                }
            }
        }

        Assert.True(offenders.Count == 0,
            "Session-factory protocol guards must use ProtocolId members, not bare string tokens:\n"
            + string.Join("\n", offenders));
    }

    [Fact]
    public void Comm_NoIProtocolFactoryResurrection()
    {
        var offenders = new List<string>();
        foreach (var (path, content) in RepositoryLayout.SourceFiles(CommProjectDirectory))
        {
            foreach (var line in CodeLines(content))
            {
                if (ProtocolFactoryPattern().IsMatch(line))
                {
                    offenders.Add($"{path}: {line.Trim()}");
                }
            }
        }

        Assert.True(offenders.Count == 0,
            "IProtocolFactory was removed; protocol selection belongs to BootPortTable and IDeviceSessionFactory:\n"
            + string.Join("\n", offenders));
    }

    [Fact]
    public void RawDeviceTransportPattern_Synthetic_MatchesOnlyTransportConstruction()
    {
        Assert.Matches(RawDeviceTransportPattern(), "var serial = new SerialPort(portName);");
        Assert.Matches(RawDeviceTransportPattern(), "using var socket = new Socket(AddressFamily.InterNetwork, SocketType.Stream, ProtocolType.Tcp);");
        Assert.Matches(RawDeviceTransportPattern(), "var transport = new UsbDeviceTransport(usb);");
        Assert.DoesNotMatch(RawDeviceTransportPattern(), "catch (SocketException ex)");
        Assert.DoesNotContain(CodeLines("// var serial = new SerialPort(portName);"), line => RawDeviceTransportPattern().IsMatch(line));
    }

    [Fact]
    public void BareProtocolGuardPattern_Synthetic_MatchesOnlyStringGuardCalls()
    {
        Assert.Matches(BareProtocolGuardPattern(), "LeasedTransport.RequireProtocol(endpoint, \"mtk\");");
        Assert.DoesNotMatch(BareProtocolGuardPattern(), "LeasedTransport.RequireProtocol(endpoint, ProtocolId.Mtk);");
        Assert.DoesNotContain(CodeLines("// LeasedTransport.RequireProtocol(endpoint, \"mtk\");"), line => BareProtocolGuardPattern().IsMatch(line));
    }

    [Fact]
    public void ProtocolFactoryPattern_Synthetic_MatchesTypeName()
    {
        Assert.Matches(ProtocolFactoryPattern(), "internal interface IProtocolFactory");
        Assert.DoesNotContain(CodeLines("// IProtocolFactory was removed"), line => ProtocolFactoryPattern().IsMatch(line));
    }

    private static IEnumerable<string> CodeLines(string content)
    {
        foreach (var line in content.Split('\n'))
        {
            if (line.TrimStart().StartsWith("//", StringComparison.Ordinal))
            {
                continue;
            }

            yield return line;
        }
    }

    [GeneratedRegex(@"\bnew\s+(?:SerialPort|TcpClient|UdpClient|Socket|TcpListener|SerialTransport|UsbDeviceTransport)\s*\(", RegexOptions.CultureInvariant)]
    private static partial Regex RawDeviceTransportPattern();

    [GeneratedRegex(@"\bRequireProtocol\s*\([^,)]+,\s*""", RegexOptions.CultureInvariant)]
    private static partial Regex BareProtocolGuardPattern();

    [GeneratedRegex(@"\bIProtocolFactory\b", RegexOptions.CultureInvariant)]
    private static partial Regex ProtocolFactoryPattern();
}