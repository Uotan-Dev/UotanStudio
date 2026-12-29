using UotanStudio.Comm.Contracts;
using UotanStudio.Comm.Protocols.Mtk;
using UotanStudio.Comm.Protocols.Mtk.Discovery;
using UotanStudio.Comm.Protocols.Mtk.Upload;
using UotanStudio.Tests.TestInfrastructure;
using Xunit;

namespace UotanStudio.Tests.Protocols;

public sealed class MtkCommandModeAdoptionTests
{
    [Fact]
    public async Task AdoptCommandModeAsync_CommandModeTarget_QueriesIdentityWithoutHandshakeBytes()
    {
        var token = TestContext.Current.CancellationToken;
        var transport = new ScriptedCommTransport { OnWrite = CommandModeResponses };
        using var session = new MtkSession(transport);

        var identity = await session.AdoptCommandModeAsync(token);

        Assert.Equal(0x1234, identity.HardwareCode);
        Assert.Equal(0x0001, identity.HardwareSubCode);
        Assert.Equal(0x0002, identity.HardwareVersion);
        Assert.Equal(0x0003, identity.SoftwareVersion);
        Assert.Equal(0x00000010u, identity.TargetConfiguration);
        Assert.Equal((byte)1, identity.BlVersion);
        Assert.Equal((byte)2, identity.BromVersion);
        Assert.Null(identity.Meid);
        Assert.Null(identity.Socid);
        Assert.Same(identity, session.DeviceInfo);
        Assert.Equal(MtkSessionState.Bootloader, session.State);
        Assert.Equal(MtkDaUploadStage.ChipInfoRequested, session.UploadStage);
        byte[] expected = [0xFD, 0xFC, 0xD8, 0xFE, 0xFF];
        Assert.Equal(expected, transport.Writes.Select(bytes => Assert.Single(bytes)).ToArray());
        var writes = transport.Writes.Count;
        await Assert.ThrowsAsync<InvalidOperationException>(() => session.AdoptCommandModeAsync(token));
        Assert.Equal(writes, transport.Writes.Count);
        Assert.Equal(MtkSessionState.Bootloader, session.State);
    }

    [Fact]
    public async Task AdoptCommandModeAsync_RejectedConfigurationStatus_FaultsTheSession()
    {
        var token = TestContext.Current.CancellationToken;
        var transport = new ScriptedCommTransport
        {
            OnWrite = bytes => bytes[0] switch
            {
                0xFD => [[0xFD, 0x12, 0x34, 0, 0]],
                0xFC => [[0xFC, 0, 1, 0, 2, 0, 3, 0, 0]],
                0xD8 => [[0xD8, 0, 0, 0, 0, 1, 0]],
                _ => throw new InvalidOperationException("Unexpected boot command.")
            }
        };
        using var session = new MtkSession(transport);

        var error = await Assert.ThrowsAsync<MtkProtocolException>(() => session.AdoptCommandModeAsync(token));

        Assert.Equal(0x0100u, error.Status);
        Assert.Equal(MtkProtocolFailureKind.Unspecified, error.FailureKind);
        Assert.Equal(MtkSessionState.Faulted, session.State);
        Assert.Null(session.DeviceInfo);
        Assert.NotNull(session.LastUploadResult);
        Assert.Equal(MtkDaUploadStage.ChipInfoRequested, session.LastUploadResult.Reached);
        byte[] expected = [0xFD, 0xFC, 0xD8];
        Assert.Equal(expected, transport.Writes.Select(bytes => Assert.Single(bytes)).ToArray());
        var writes = transport.Writes.Count;
        await Assert.ThrowsAsync<InvalidOperationException>(() => session.AdoptCommandModeAsync(token));
        Assert.Equal(writes, transport.Writes.Count);
    }

    [Fact]
    public async Task RequestRelaxedBootHandshake_CreatedSession_PrependsWakeUpBeforeComplementedHandshake()
    {
        var token = TestContext.Current.CancellationToken;
        var transport = new ScriptedCommTransport { OnWrite = RelaxedSuccessResponses() };
        using var session = new MtkSession(transport);

        session.RequestRelaxedBootHandshake();
        var identity = await session.InitializeAsync(token);

        Assert.Equal(0x1234, identity.HardwareCode);
        Assert.Equal(MtkSessionState.Bootloader, session.State);
        byte[] expected = [0xA0, 0xA0, 0x0A, 0x50, 0x05, 0xFD, 0xFC, 0xD8, 0xFE, 0xFF];
        Assert.Equal(expected, transport.Writes.Select(bytes => Assert.Single(bytes)).ToArray());
        Assert.Throws<InvalidOperationException>(() => session.RequestRelaxedBootHandshake());
    }

    [Theory]
    [InlineData(true)]
    [InlineData(false)]
    public async Task OpenUsbAsync_RelaxedHandshakeOption_ControlsWakeUpPrefix(bool relaxed)
    {
        var token = TestContext.Current.CancellationToken;
        var transport = new ScriptedCommTransport
        {
            OnWrite = RelaxedSuccessResponses(wakeUpEchoes: relaxed ? 1 : 0)
        };
        var device = new UsbDeviceInfo
        {
            DeviceKey = "usb-brom",
            DevicePath = "usb://brom",
            VendorId = 0x0E8D,
            ProductId = 0x0003,
            SerialNumber = "serial-brom"
        };

        using var session = await MtkSession.OpenUsbAsync(transport, device,
            new MtkOpenOptions { RelaxedHandshake = relaxed }, token);

        Assert.Equal(MtkSessionState.Bootloader, session.State);
        Assert.False(new MtkOpenOptions().RelaxedHandshake);
        byte[] expected = relaxed
            ? [0xA0, 0xA0, 0x0A, 0x50, 0x05, 0xFD, 0xFC, 0xD8, 0xFE, 0xFF]
            : [0xA0, 0x0A, 0x50, 0x05, 0xFD, 0xFC, 0xD8, 0xFE, 0xFF];
        Assert.Equal(expected, transport.Writes.Select(bytes => Assert.Single(bytes)).ToArray());
    }

    private static Func<byte[], IEnumerable<byte[]>> RelaxedSuccessResponses(int wakeUpEchoes = 1)
    {
        var wakeUps = wakeUpEchoes;
        return bytes => bytes[0] switch
        {
            0xA0 when wakeUps-- > 0 => [[0xA0]],
            0xA0 => [[0x5F]],
            0x0A => [[0xF5]],
            0x50 => [[0xAF]],
            0x05 => [[0xFA]],
            0xFD => [[0xFD, 0x12, 0x34, 0, 0]],
            0xFC => [[0xFC, 0, 1, 0, 2, 0, 3, 0, 0]],
            0xD8 => [[0xD8, 0, 0, 0, 0x10, 0, 0]],
            0xFE => [[1]],
            0xFF => [[2]],
            _ => throw new InvalidOperationException("Unexpected boot command.")
        };
    }

    private static IEnumerable<byte[]> CommandModeResponses(byte[] bytes) => bytes[0] switch
    {
        0xFD => [[0xFD, 0x12, 0x34, 0, 0]],
        0xFC => [[0xFC, 0, 1, 0, 2, 0, 3, 0, 0]],
        0xD8 => [[0xD8, 0, 0, 0, 0x10, 0, 0]],
        0xFE => [[1]],
        0xFF => [[2]],
        _ => throw new InvalidOperationException("Unexpected boot command.")
    };
}