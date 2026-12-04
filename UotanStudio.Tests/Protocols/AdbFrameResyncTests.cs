using System.Text;
using UotanStudio.Comm.Protocols.Adb;
using UotanStudio.Tests.TestInfrastructure;
using Xunit;

namespace UotanStudio.Tests.Protocols;

public sealed class AdbFrameResyncTests
{
    [Fact(Timeout = 20000)]
    public async Task Read_AfterPayloadReadAsHeader_ResumesOnNextFrameWithoutRebuildingSession()
    {
        var cancellationToken = TestContext.Current.CancellationToken;
        var transport = new ScriptedCommTransport();
        transport.Enqueue(CnxnFrame("first"));
        using var authentication = AdbAuthentication.CreateNew();
        using var session = new AdbSession(transport, authentication);

        session.Connect();
        await WaitForBannerAsync(session, "first", cancellationToken);
        var writesBefore = transport.Writes.Count;

        transport.Enqueue(MisalignedShellV2Payload());
        transport.Enqueue(CnxnFrame("recovered"));

        await WaitForBannerAsync(session, "recovered", cancellationToken);

        Assert.True(session.IsConnected);
        Assert.Equal(0, transport.DisposeCount);
        Assert.Equal(0, transport.ResetCount);
        Assert.Equal(writesBefore, transport.Writes.Count);
    }

    [Fact(Timeout = 20000)]
    public async Task Stream_AfterPayloadReadAsHeader_KeepsDeliveringData()
    {
        var cancellationToken = TestContext.Current.CancellationToken;
        var transport = new ScriptedCommTransport();
        transport.Enqueue(CnxnFrame("first"));
        using var authentication = AdbAuthentication.CreateNew();
        using var session = new AdbSession(transport, authentication);

        session.Connect();
        await WaitForBannerAsync(session, "first", cancellationToken);
        var stream = (AdbStream)session.OpenStream("shell:getprop");
        stream.SetRemoteId(DeviceStreamId);

        transport.Enqueue(MisalignedShellV2Payload());
        transport.Enqueue(WriteFrame(stream.LocalId, "recovered-line"u8.ToArray()));

        using var deadline = CancellationTokenSource.CreateLinkedTokenSource(cancellationToken);
        deadline.CancelAfter(TimeSpan.FromSeconds(10));
        var chunk = await stream.ReadAsync(deadline.Token);

        Assert.NotNull(chunk);
        Assert.Equal("recovered-line", Encoding.UTF8.GetString(chunk!));
    }

    [Fact(Timeout = 30000)]
    public async Task Read_StreamThatNeverProducesAHeader_FaultsTheSession()
    {
        var cancellationToken = TestContext.Current.CancellationToken;
        var transport = new ScriptedCommTransport();
        transport.Enqueue(CnxnFrame("first"));
        using var authentication = AdbAuthentication.CreateNew();
        using var session = new AdbSession(transport, authentication);

        session.Connect();
        await WaitForBannerAsync(session, "first", cancellationToken);

        transport.Enqueue(NoHeaderBytes(AdbPayloadScanBudget()));
        await WaitForSessionFaultAsync(session, cancellationToken);

        Assert.False(session.IsConnected);
    }

    private static async Task WaitForBannerAsync(AdbSession session, string expected, CancellationToken cancellationToken)
    {
        var deadline = Environment.TickCount64 + 8000;
        while (Environment.TickCount64 < deadline)
        {
            if (session.PeerBanner?.Contains(expected, StringComparison.Ordinal) == true)
            {
                return;
            }

            await Task.Delay(20, cancellationToken);
        }

        Assert.Fail($"The banner '{expected}' never arrived; last banner was '{session.PeerBanner}'.");
    }

    private static async Task WaitForSessionFaultAsync(AdbSession session, CancellationToken cancellationToken)
    {
        var deadline = Environment.TickCount64 + 15000;
        while (Environment.TickCount64 < deadline)
        {
            if (!session.IsConnected)
            {
                return;
            }

            await Task.Delay(20, cancellationToken);
        }

        Assert.Fail("The session stayed connected although the endpoint never produced a valid ADB header.");
    }

    private const uint DeviceStreamId = 0x2A;

    private static byte[] WriteFrame(uint localId, byte[] payload) =>
        AdbMessaging.Serialize(new AdbMessage(AdbCommand.Wrte, DeviceStreamId, localId, payload));

    private static byte[] CnxnFrame(string name) =>
        AdbMessaging.Serialize(new AdbMessage(AdbCommand.Cnxn, AdbConstants.ProtocolVersion,
            AdbConstants.MaxPayload, Encoding.UTF8.GetBytes($"device::ro.product.name={name};features=cmd,shell_v2")));

    private static byte[] MisalignedShellV2Payload()
    {
        var payload = new byte[49];
        payload[0] = 0x01;
        payload[1] = 0xE4;
        payload[4] = 0x00;
        "2026-12-03 09:55:02 [mi_disp]"u8.CopyTo(payload.AsSpan(5));
        return payload;
    }

    private static int AdbPayloadScanBudget() => 8 * 1024;

    private static byte[] NoHeaderBytes(int length)
    {
        var junk = new byte[length];
        Array.Fill(junk, (byte)0xFF);
        return junk;
    }
}