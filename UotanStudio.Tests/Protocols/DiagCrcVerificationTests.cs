using UotanStudio.Comm.Protocols.Edl.Streaming;
using Xunit;

namespace UotanStudio.Tests.Protocols;

/// <summary>
/// Pins the DIAG HDLC CRC boundary: a fake frame carrying a valid CRC is accepted only when
/// <c>verifyCrc</c> is true, and a corrupted CRC trailer is rejected instead of silently
/// delivered to the session.
/// <para>钉住 DIAG HDLC 的 CRC 边界：携带有效 CRC 的伪帧仅在 <c>verifyCrc</c> 为真时被接受，
/// 损坏的 CRC 尾部被拒绝而不是静默交给会话。</para>
/// </summary>
public sealed class DiagCrcVerificationTests
{
    [Fact]
    public void TryDecode_ValidFakeFrame_VerifyingCrc_AcceptsPayload()
    {
        byte[] payload = [0x4C, 0x0D, 0x00, 0x01, 0x02];
        var frame = DiagHdlcCodec.Encode(payload, withCrc: true);

        var decoded = DiagHdlcCodec.TryDecode(frame, withCrc: true, verifyCrc: true, out var result);

        Assert.True(decoded);
        Assert.Equal(payload, result);
    }

    [Fact]
    public void TryDecode_FakeFrameWithCorruptedCrc_VerifyingCrc_Rejects()
    {
        byte[] payload = [0x4C, 0x0D, 0x00, 0x01, 0x02];
        var frame = DiagHdlcCodec.Encode(payload, withCrc: true);
        var crcIndex = frame.Length - 2;
        Assert.Equal(DiagHdlcCodec.FrameFlag, frame[^1]);
        frame[crcIndex] ^= 0xFF;

        var decoded = DiagHdlcCodec.TryDecode(frame, withCrc: true, verifyCrc: true, out var result);

        Assert.False(decoded);
        Assert.Null(result);
    }

    [Fact]
    public void TryDecode_CorruptedCrc_WithoutVerification_StillYieldsPayload()
    {
        byte[] payload = [0x4C, 0x0D, 0x00, 0x01, 0x02];
        var frame = DiagHdlcCodec.Encode(payload, withCrc: true);
        frame[^2] ^= 0xFF;

        var decoded = DiagHdlcCodec.TryDecode(frame, withCrc: true, verifyCrc: false, out var result);

        Assert.True(decoded);
        Assert.Equal(payload, result);
    }
}