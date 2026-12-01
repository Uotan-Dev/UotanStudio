using System.Buffers.Binary;
using System.Reflection;
using System.Text;
using UotanStudio.Comm.Protocols.Common.Evidence;
using UotanStudio.Comm.Protocols.Mtk;
using UotanStudio.Tests.TestInfrastructure;
using Xunit;

namespace UotanStudio.Tests.Protocols;

/// <summary>
/// Verifies that the MTK XML DA treats HOST-SUPPORTED-COMMANDS as optional when the target reports
/// ERR!UNSUPPORTED: the session drains END and START, records completed evidence, and stays usable.
/// <para>验证当目标返回 ERR!UNSUPPORTED 时，MTK XML DA 将 HOST-SUPPORTED-COMMANDS 视为可选命令：
/// 会话排空 END 与 START、记录已完成证据，并保持可用状态。</para>
/// </summary>
public sealed class MtkXmlOptionalCommandTests
{
    private const string Start =
        "<?xml version=\"1.0\" encoding=\"utf-8\"?><host><version>1.0</version><command>CMD:START</command></host>";

    private const string EndOk =
        "<?xml version=\"1.0\" encoding=\"utf-8\"?><host><version>1.0</version><command>CMD:END</command><result>OK</result></host>";

    private const string EndUnsupported =
        "<?xml version=\"1.0\" encoding=\"utf-8\"?><host><version>1.0</version><command>CMD:END</command><result>ERR!UNSUPPORTED</result></host>";

    [Fact]
    public async Task HostCapabilityUnsupported_DrainsEndAndStart_DoesNotFault()
    {
        var device = new ScriptedCommTransport();
        device.Enqueue(TextFrame(Start));
        device.Enqueue(TextFrame("OK"));
        device.Enqueue(TextFrame(EndOk));
        device.Enqueue(TextFrame(Start));
        device.Enqueue(TextFrame("ERR!UNSUPPORTED"));
        device.Enqueue(TextFrame(EndUnsupported));
        device.Enqueue(TextFrame(Start));
        device.Enqueue(TextFrame("OK"));
        device.Enqueue(TextFrame(EndOk));
        device.Enqueue(TextFrame(Start));
        using var session = NewAgentStartedSession(device);
        var cancellationToken = TestContext.Current.CancellationToken;
        await session.AttachXmlAgentAsync(cancellationToken);
        await session.ConfigureXmlRuntimeAsync(RuntimeOptions(), cancellationToken: cancellationToken);

        await session.InitializeXmlHardwareAsync(cancellationToken: cancellationToken);

        Assert.Equal(MtkSessionState.XmlHardwareInitialized, session.State);
        Assert.NotEqual(MtkSessionState.Faulted, session.State);
        Assert.Contains(session.Evidence, evidence => evidence.Protocol == "mtk"
            && evidence.Phase == "xml-optional" && evidence.Outcome == CommandOutcomeKind.Completed);
        Assert.Equal(7, CountPlainAckFrames(device.Writes));
    }

    [Fact]
    public async Task RequiredCommandUnsupported_DrainsEndAndStart_ThenFaults()
    {
        var device = new ScriptedCommTransport();
        device.Enqueue(TextFrame(Start));
        device.Enqueue(TextFrame("ERR!UNSUPPORTED"));
        device.Enqueue(TextFrame(EndUnsupported));
        device.Enqueue(TextFrame(Start));
        using var session = NewAgentStartedSession(device);
        var cancellationToken = TestContext.Current.CancellationToken;
        await session.AttachXmlAgentAsync(cancellationToken);

        await Assert.ThrowsAsync<MtkProtocolException>(() => session.ConfigureXmlRuntimeAsync(
            RuntimeOptions(), cancellationToken: cancellationToken));

        Assert.Equal(MtkSessionState.Faulted, session.State);
        Assert.Equal(3, CountPlainAckFrames(device.Writes));
    }

    [Fact]
    public async Task PositiveInitialAck_OkAtZero_IsAccepted()
    {
        var device = new ScriptedCommTransport();
        device.Enqueue(TextFrame(Start));
        device.Enqueue(TextFrame("OK@0x0"));
        device.Enqueue(TextFrame(EndOk));
        device.Enqueue(TextFrame(Start));
        using var session = NewAgentStartedSession(device);
        var cancellationToken = TestContext.Current.CancellationToken;
        await session.AttachXmlAgentAsync(cancellationToken);

        await session.ConfigureXmlRuntimeAsync(RuntimeOptions(), cancellationToken: cancellationToken);

        Assert.Equal(MtkSessionState.XmlRuntimeConfigured, session.State);
        Assert.NotEqual(MtkSessionState.Faulted, session.State);
        Assert.Equal(3, CountPlainAckFrames(device.Writes));
    }

    [Fact]
    public void MtkXmlMessageParse_AcceptsUnsupportedResultTokens()
    {
        var unsupported = MtkXmlMessage.Parse(WithResult("ERR!UNSUPPORTED"));
        var error = MtkXmlMessage.Parse(WithResult("ERR"));

        Assert.Equal("ERR!UNSUPPORTED", unsupported.Result);
        Assert.Equal("ERR", error.Result);
    }

    private static MtkSession NewAgentStartedSession(ScriptedCommTransport device)
    {
        var session = new MtkSession(device, timeoutMs: 5000, handshakeTimeoutMs: 1000);
        var field = typeof(MtkSession).GetField("_state", BindingFlags.Instance | BindingFlags.NonPublic);
        Assert.NotNull(field);
        field.SetValue(session, MtkSessionState.AgentStarted);
        return session;
    }

    private static MtkXmlRuntimeOptions RuntimeOptions() => new()
    {
        Checksum = MtkXmlChecksumLevel.None,
        HostOs = MtkXmlHostOs.Windows,
        InitializeDram = false
    };

    private static string WithResult(string result) =>
        "<?xml version=\"1.0\" encoding=\"utf-8\"?><host><version>1.0</version>"
        + "<command>CMD:END</command><result>" + result + "</result></host>";

    private static int CountPlainAckFrames(IReadOnlyList<byte[]> writes)
    {
        var count = 0;
        foreach (var write in writes)
        {
            if (write.Length != 3
                || write[0] != (byte)'O' || write[1] != (byte)'K' || write[2] != 0)
            {
                continue;
            }

            count++;
        }

        return count;
    }

    private static byte[] TextFrame(string text)
    {
        var payload = Encoding.UTF8.GetBytes(text + "\0");
        var header = new byte[12];
        BinaryPrimitives.WriteUInt32LittleEndian(header, 0xFEEEEEEF);
        BinaryPrimitives.WriteUInt32LittleEndian(header.AsSpan(4), 1);
        BinaryPrimitives.WriteUInt32LittleEndian(header.AsSpan(8), (uint)payload.Length);
        var frame = new byte[header.Length + payload.Length];
        header.CopyTo(frame, 0);
        payload.CopyTo(frame, header.Length);
        return frame;
    }
}