using UotanStudio.Comm.Protocols.Bootrom;
using UotanStudio.Comm.Transports.Abstractions;
using UotanStudio.Comm.Transports.Usb.Abstractions;
using UotanStudio.Tests.TestInfrastructure;
using Xunit;

namespace UotanStudio.Tests.Protocols;

public sealed class RockProtocolRegressionTests
{
    [Theory]
    [InlineData(false)]
    [InlineData(true)]
    public void ResetDevice_MatchingSuccessAfterOptionalStaleTag_AcceptsOnlyMatchingReply(bool staleFirst)
    {
        var transport = new ScriptedCommTransport
        {
            OnWrite = cbw => staleFirst ? [Reply(cbw, corruptOffset: 4), Reply(cbw)] : [Reply(cbw)]
        };
        using var session = new RkdlSession(transport);

        Assert.Equal(0, session.ResetDevice());

        var command = Assert.Single(transport.Writes);
        Assert.Equal(31, command.Length);
        Assert.Equal(0xFF, command[15]);
        Assert.Equal(0, command[16]);
        Assert.Equal(staleFirst ? 2 : 1, transport.ReadCount);
    }

    [Theory]
    [InlineData(0)]
    [InlineData(4)]
    public void ResetDevice_BadSignatureOrTagWithoutRecovery_RejectsReply(int corruptOffset)
    {
        var transport = new ScriptedCommTransport { OnWrite = cbw => [Reply(cbw, corruptOffset)] };
        using var session = new RkdlSession(transport);

        var error = Assert.Throws<RkdlException>(() => session.ResetDevice());

        Assert.Equal(RkdlError.TransferFailed, error.ErrorCode);
        Assert.Single(transport.Writes);
        Assert.True(transport.IsConnected);
    }

    [Theory]
    [InlineData(0)]
    [InlineData(3)]
    public void ResetDevice_ConnectedWithoutCompleteReply_RejectsAfterRecovery(int length)
    {
        var transport = new ScriptedCommTransport();
        for (var i = 0; i < 4; i++)
        {
            transport.Enqueue(new byte[length]);
        }
        using var session = new RkdlSession(transport);

        var error = Assert.Throws<RkdlException>(() => session.ResetDevice());

        Assert.Equal(RkdlError.TransferFailed, error.ErrorCode);
        Assert.Equal(4, transport.ReadCount);
        Assert.True(transport.IsConnected);
    }

    [Fact]
    public void ResetDevice_MatchingFailure_ReportsDeviceErrorWithoutRetry()
    {
        var transport = new ScriptedCommTransport { OnWrite = cbw => [Reply(cbw, status: 1)] };
        using var session = new RkdlSession(transport);

        var error = Assert.Throws<RkdlException>(() => session.ResetDevice());

        Assert.Equal(RkdlError.DeviceReset, error.ErrorCode);
        Assert.Equal(1, transport.ReadCount);
    }

    [Theory]
    [InlineData(false)]
    [InlineData(true)]
    public void ResetDevice_DefaultDisconnectBeforeReply_AcceptsReenumeration(bool throws)
    {
        var transport = new DisconnectTransport(throws);
        using var session = new RkdlSession(transport);

        Assert.Equal(0, session.ResetDevice());

        Assert.False(transport.IsConnected);
        Assert.Equal(1, transport.ReadCount);
    }

    [Fact]
    public void ResetDevice_PreviouslyDisconnectedTransport_DoesNotInferReset()
    {
        var transport = new ScriptedCommTransport();
        transport.Disconnect();
        using var session = new RkdlSession(transport);

        var error = Assert.Throws<RkdlException>(() => session.ResetDevice());

        Assert.Equal(RkdlError.TransferFailed, error.ErrorCode);
    }

    [Fact]
    public void ResetDevice_ExplicitSubCodeDisconnect_RequiresConfirmation()
    {
        using var session = new RkdlSession(new DisconnectTransport(throwOnDisconnect: true));

        Assert.Throws<UsbDeviceDisconnectedException>(() => session.ResetDevice(RkdlResetSubCode.PowerOff));
    }

    [Fact]
    public void ResetDevice_DisconnectAfterShortReply_DoesNotMaskRecoveryFailure()
    {
        var transport = new DisconnectTransport(throwOnDisconnect: true, shortFirst: true);
        using var session = new RkdlSession(transport);

        Assert.Throws<UsbDeviceDisconnectedException>(() => session.ResetDevice());
        Assert.Equal(2, transport.ReadCount);
    }

    private static byte[] Reply(byte[] cbw, int corruptOffset = -1, byte status = 0)
    {
        var csw = new byte[13];
        "USBS"u8.CopyTo(csw);
        cbw.AsSpan(4, 4).CopyTo(csw.AsSpan(4));
        csw[12] = status;
        if (corruptOffset >= 0)
        {
            csw[corruptOffset] ^= 1;
        }

        return csw;
    }

    private sealed class DisconnectTransport(bool throwOnDisconnect, bool shortFirst = false) : ICommTransport
    {
        public bool IsConnected { get; private set; } = true;
        public int ReadCount { get; private set; }

        public int Read(byte[] buffer, int offset, int length, int timeoutMs)
        {
            if (++ReadCount == 1 && shortFirst)
            {
                buffer[offset] = 0x55;
                return 1;
            }

            Disconnect();
            return throwOnDisconnect ? throw new UsbDeviceDisconnectedException("Device removed") : 0;
        }

        public long Write(byte[] data, int offset, int length, int timeoutMs) => length;
        public void Disconnect() => IsConnected = false;
        public void Dispose() => Disconnect();
        public void Connect() => throw new NotSupportedException();
        public void Reset() => throw new NotSupportedException();
        public Stream GetStream() => throw new NotSupportedException();
        public Task<int> ReadAsync(byte[] buffer, int offset, int length, int timeoutMs, CancellationToken cancellationToken = default)
            => throw new NotSupportedException();
        public Task<long> WriteAsync(byte[] data, int offset, int length, int timeoutMs, CancellationToken cancellationToken = default)
            => throw new NotSupportedException();
    }
}