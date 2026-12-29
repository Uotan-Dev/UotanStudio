using System.Buffers.Binary;
using UotanStudio.Comm.Protocols.Dfu;
using Xunit;

namespace UotanStudio.Tests.Protocols;

public sealed class DfuModelsTests
{
    [Fact]
    public void ParseStatus_SixBytePayload_DecodesFieldsAndPollTimeout()
    {
        byte[] payload = [(byte)DfuStatus.ErrVerify, 0x56, 0x34, 0x12, (byte)DfuState.DownloadIdle, 0x09];

        var status = DfuStatusResponse.Parse(payload);

        Assert.Equal(DfuStatus.ErrVerify, status.Status);
        Assert.Equal(0x123456, status.PollTimeoutMilliseconds);
        Assert.Equal(DfuState.DownloadIdle, status.State);
        Assert.Equal(0x09, status.StringIndex);
        Assert.False(status.IsOk);
    }

    [Fact]
    public void WriteTo_SixByteStatus_RoundTripsTheWireLayout()
    {
        var original = new DfuStatusResponse(DfuStatus.ErrErase, 0x030201, DfuState.DownloadBusy, 0x2A);
        var destination = new byte[6];

        original.WriteTo(destination);

        Assert.Equal(new byte[] { 0x04, 0x01, 0x02, 0x03, 0x04, 0x2A }, destination);
        Assert.Equal(original, DfuStatusResponse.Parse(destination));
        Assert.Throws<ArgumentException>(() => original.WriteTo(new byte[5]));
    }

    [Fact]
    public void ParseStatus_WrongLength_ReturnsFalseAndParseThrows()
    {
        Assert.False(DfuStatusResponse.TryParse(new byte[5], out _));
        Assert.False(DfuStatusResponse.TryParse(new byte[7], out _));
        var exception = Assert.Throws<DfuProtocolException>(() => DfuStatusResponse.Parse(new byte[5]));
        Assert.Contains("6", exception.Message, StringComparison.Ordinal);
    }

    [Fact]
    public void Describe_EveryStatusAndState_ReturnsNonEmptyText()
    {
        for (var code = 0; code <= 15; code++)
        {
            var text = DfuDescriptions.Describe((DfuStatus)code);
            Assert.False(string.IsNullOrWhiteSpace(text));
            Assert.DoesNotContain("Unrecognized", text, StringComparison.Ordinal);
        }

        for (var code = 0; code <= 10; code++)
        {
            var text = DfuDescriptions.Describe((DfuState)code);
            Assert.False(string.IsNullOrWhiteSpace(text));
            Assert.DoesNotContain("unknown", text, StringComparison.Ordinal);
        }

        Assert.Contains("0x20", DfuDescriptions.Describe((DfuStatus)0x20), StringComparison.Ordinal);
        Assert.Contains("0x20", DfuDescriptions.Describe((DfuState)0x20), StringComparison.Ordinal);
    }

    [Fact]
    public void ProtocolException_FromStatusReport_CarriesStatusStateAndDescription()
    {
        var response = new DfuStatusResponse(DfuStatus.ErrErase, 25, DfuState.Error, 0);

        var exception = new DfuProtocolException(response);

        Assert.Equal(DfuStatus.ErrErase, exception.Status);
        Assert.Equal(DfuState.Error, exception.State);
        Assert.Equal(25, exception.PollTimeoutMilliseconds);
        Assert.Contains("ErrErase", exception.Message, StringComparison.Ordinal);
        Assert.Contains("dfuERROR", exception.Message, StringComparison.Ordinal);
        Assert.IsAssignableFrom<IOException>(exception);
    }

    [Fact]
    public void FunctionalDescriptor_NineByteDfuSe_ReportsCapabilitiesVersionAndTransferSize()
    {
        byte[] descriptor = [9, 0x21, 0x0F, 0x02, 0x01, 0x00, 0x10, 0x1A, 0x01];

        var parsed = DfuFunctionalDescriptor.Parse(descriptor);

        Assert.Equal(9, parsed.Length);
        Assert.Equal(0x0F, parsed.Attributes);
        Assert.Equal(0x0102, parsed.DetachTimeoutMilliseconds);
        Assert.Equal(0x1000, parsed.TransferSize);
        Assert.Equal<ushort?>(0x011A, parsed.BcdDfuVersion);
        Assert.True(parsed.CanDownload);
        Assert.True(parsed.CanUpload);
        Assert.True(parsed.ManifestationTolerant);
        Assert.True(parsed.WillDetach);
        Assert.True(parsed.IsDfuSe);
    }

    [Fact]
    public void FunctionalDescriptor_SevenByteDfu10_OmitsVersionAndReportsAttributes()
    {
        byte[] descriptor = [7, 0x21, 0x01, 0xE8, 0x03, 0x00, 0x08];

        var parsed = DfuFunctionalDescriptor.Parse(descriptor);

        Assert.Equal(7, parsed.Length);
        Assert.Null(parsed.BcdDfuVersion);
        Assert.False(parsed.IsDfuSe);
        Assert.True(parsed.CanDownload);
        Assert.False(parsed.CanUpload);
        Assert.False(parsed.ManifestationTolerant);
        Assert.False(parsed.WillDetach);
        Assert.Equal(0x0800, parsed.TransferSize);
    }

    [Fact]
    public void FunctionalDescriptor_TruncatedOrWrongType_IsRejected()
    {
        Assert.False(DfuFunctionalDescriptor.TryParse(new byte[] { 7, 0x22, 0x01, 0, 0, 0, 0 }, out _));
        Assert.False(DfuFunctionalDescriptor.TryParse(new byte[] { 9, 0x21, 0x01, 0, 0, 0, 0 }, out _));
        Assert.False(DfuFunctionalDescriptor.TryParse(new byte[] { 6, 0x21, 0x01, 0, 0, 0, 0 }, out _));
        Assert.False(DfuFunctionalDescriptor.TryParse(new byte[] { 8, 0x21, 0x01, 0, 0, 0, 0, 0 }, out _));
        Assert.False(DfuFunctionalDescriptor.TryParse(new byte[] { 9, 0x21, 0x01 }, out _));
        Assert.Throws<DfuProtocolException>(() => DfuFunctionalDescriptor.Parse(new byte[] { 9, 0x21, 0x01 }));
    }

    [Fact]
    public void Suffix_ValidCrc_ParsesFieldsAndStripsPayload()
    {
        byte[] payload = [1, 2, 3, 4, 5, 6, 7, 8, 9, 10, 11, 12, 13, 14, 15, 16, 17, 18, 19];
        var file = BuildFirmwareWithSuffix(payload);

        Assert.True(DfuSuffix.TryRead(file, out var suffix));
        var parsedSuffix = Assert.IsType<DfuSuffix>(suffix);
        Assert.Equal(0x0200, parsedSuffix.DeviceVersion);
        Assert.Equal(0xDF11, parsedSuffix.ProductId);
        Assert.Equal(0x0483, parsedSuffix.VendorId);
        Assert.Equal(0x011A, parsedSuffix.DfuVersion);
        Assert.Equal(16, parsedSuffix.Length);

        var image = DfuFirmwareImage.Parse(file);

        Assert.Equal(payload, image.Payload.ToArray());
        Assert.NotNull(image.Suffix);
        Assert.Equal(DfuPrefixKind.None, image.PrefixKind);
        Assert.Equal(0, image.PrefixLength);
        Assert.Null(image.LmdfuAddress);
    }

    [Fact]
    public void Suffix_StandardCrc32Vector_ParsesHardcodedSuffixWithoutComputeCrc()
    {
        byte[] file =
        [
            0x31, 0x32, 0x33, 0x34, 0x35, 0x36, 0x37, 0x38, 0x39,
            0x00, 0x02, 0x11, 0xDF, 0x83, 0x04, 0x1A, 0x01,
            0x55, 0x46, 0x44, 0x10, 0x78, 0x64, 0x3A, 0xEF
        ];

        Assert.Equal(0xEF3A6478u, DfuSuffix.ComputeCrc(file));
        Assert.True(DfuSuffix.TryRead(file, out var suffix));
        var parsed = Assert.IsType<DfuSuffix>(suffix);
        Assert.Equal(0x0200, parsed.DeviceVersion);
        Assert.Equal(0xDF11, parsed.ProductId);
        Assert.Equal(0x0483, parsed.VendorId);
        Assert.Equal(0x011A, parsed.DfuVersion);
        Assert.Equal(16, parsed.Length);
        Assert.Equal(0xEF3A6478u, parsed.Crc);

        var image = DfuFirmwareImage.Parse(file);

        Assert.Equal("123456789"u8.ToArray(), image.Payload.ToArray());
        Assert.NotNull(image.Suffix);
    }

    [Fact]
    public void Suffix_CorruptCrc_IsRejectedAndParseThrows()
    {
        byte[] payload = [1, 2, 3, 4, 5];
        var file = BuildFirmwareWithSuffix(payload);
        file[0] ^= 0xFF;

        Assert.False(DfuSuffix.TryRead(file, out var suffix));
        Assert.Null(suffix);
        var exception = Assert.Throws<InvalidDataException>(() => DfuFirmwareImage.Parse(file));
        Assert.Contains("CRC", exception.Message, StringComparison.Ordinal);
    }

    [Fact]
    public void FirmwareImage_SuffixPolicies_EnforcePresenceAndAbsence()
    {
        byte[] bare = [0x10, 0x20, 0x30, 0x40];
        var withSuffix = BuildFirmwareWithSuffix(bare);

        var optionalBare = DfuFirmwareImage.Parse(bare, DfuSuffixPolicy.Optional);
        Assert.Equal(bare, optionalBare.Payload.ToArray());
        Assert.Null(optionalBare.Suffix);

        Assert.Throws<InvalidDataException>(() => DfuFirmwareImage.Parse(bare, DfuSuffixPolicy.Required));
        Assert.Null(DfuFirmwareImage.Parse(bare, DfuSuffixPolicy.Forbidden).Suffix);

        var required = DfuFirmwareImage.Parse(withSuffix, DfuSuffixPolicy.Required);
        Assert.Equal(bare, required.Payload.ToArray());
        Assert.NotNull(required.Suffix);
        Assert.Throws<InvalidDataException>(() => DfuFirmwareImage.Parse(withSuffix, DfuSuffixPolicy.Forbidden));
    }

    [Fact]
    public void FirmwareImage_DetectPrefix_RecognizesLmdfuAndLpcPrefixes()
    {
        byte[] payload = [0xAA, 0xBB, 0xCC, 0xDD];
        var lmdfu = new byte[8 + payload.Length];
        lmdfu[0] = 0x01;
        lmdfu[1] = 0x00;
        BinaryPrimitives.WriteUInt16LittleEndian(lmdfu.AsSpan(2), 2);
        BinaryPrimitives.WriteUInt32LittleEndian(lmdfu.AsSpan(4), (uint)payload.Length);
        payload.CopyTo(lmdfu, 8);

        var lmdfuImage = DfuFirmwareImage.Parse(lmdfu, DfuSuffixPolicy.Optional, detectPrefix: true);

        Assert.Equal(DfuPrefixKind.Lmdfu, lmdfuImage.PrefixKind);
        Assert.Equal(8, lmdfuImage.PrefixLength);
        Assert.Equal(2048u, lmdfuImage.LmdfuAddress);
        Assert.Equal(payload, lmdfuImage.Payload.ToArray());

        var lpc = new byte[16 + payload.Length];
        lpc[0] = 0x1A;
        lpc[1] = 0x3F;
        payload.CopyTo(lpc, 16);

        var lpcImage = DfuFirmwareImage.Parse(lpc, DfuSuffixPolicy.Optional, detectPrefix: true);

        Assert.Equal(DfuPrefixKind.LpcDfuUnencrypted, lpcImage.PrefixKind);
        Assert.Equal(16, lpcImage.PrefixLength);
        Assert.Equal(payload, lpcImage.Payload.ToArray());

        var undetected = DfuFirmwareImage.Parse(lmdfu, DfuSuffixPolicy.Optional, detectPrefix: false);
        Assert.Equal(DfuPrefixKind.None, undetected.PrefixKind);
        Assert.Equal(lmdfu, undetected.Payload.ToArray());
    }

    [Fact]
    public void FirmwareImage_LmdfuLengthMismatch_LeavesWholeInputAsPayload()
    {
        byte[] payload = [0xAA, 0xBB, 0xCC, 0xDD];
        var lmdfu = new byte[8 + payload.Length];
        lmdfu[0] = 0x01;
        lmdfu[1] = 0x00;
        BinaryPrimitives.WriteUInt16LittleEndian(lmdfu.AsSpan(2), 2);
        BinaryPrimitives.WriteUInt32LittleEndian(lmdfu.AsSpan(4), (uint)payload.Length + 1);
        payload.CopyTo(lmdfu, 8);

        var image = DfuFirmwareImage.Parse(lmdfu, DfuSuffixPolicy.Optional, detectPrefix: true);

        Assert.Equal(DfuPrefixKind.None, image.PrefixKind);
        Assert.Equal(0, image.PrefixLength);
        Assert.Null(image.LmdfuAddress);
        Assert.Equal(lmdfu, image.Payload.ToArray());
    }

    [Fact]
    public void FirmwareImage_EmptyPayloadOrNullInput_IsRejected()
    {
        Assert.Throws<ArgumentNullException>(() => DfuFirmwareImage.Parse(null!));
        Assert.Throws<InvalidDataException>(() => DfuFirmwareImage.Parse([]));
        var suffixOnly = BuildFirmwareWithSuffix([]);
        Assert.Throws<InvalidDataException>(() => DfuFirmwareImage.Parse(suffixOnly));
    }

    [Fact]
    public void CommandFrames_StandardWireForms_MatchDfuUtilAndLegacyBuildersStayCompatible()
    {
        Assert.Equal(new byte[] { 0x21, 0x34, 0x12, 0x00, 0x08 }, DfuSeCommandFrames.SetAddress(0x08001234));
        Assert.Equal(new byte[] { 0x41, 0x00, 0x02, 0x00, 0x08 }, DfuSeCommandFrames.ErasePage(0x08000200));
        Assert.Equal(new byte[] { 0x41 }, DfuSeCommandFrames.MassErase());
        Assert.Equal(new byte[] { 0x92 }, DfuSeCommandFrames.ReadUnprotect());
        Assert.Equal(new byte[] { 0x41, 0xFF, 0xFF, 0xFF, 0xFF }, DfuSeCommandFrames.LegacyMassErase());
        Assert.Equal(new byte[] { 0x41, 0x00, 0x00, 0x00, 0x00 }, DfuSeCommandFrames.LegacyReadUnprotect());
    }

    private static byte[] BuildFirmwareWithSuffix(byte[] payload)
    {
        var file = new byte[payload.Length + 16];
        payload.CopyTo(file, 0);
        var tail = file.AsSpan(payload.Length);
        BinaryPrimitives.WriteUInt16LittleEndian(tail, 0x0200);
        BinaryPrimitives.WriteUInt16LittleEndian(tail[2..], 0xDF11);
        BinaryPrimitives.WriteUInt16LittleEndian(tail[4..], 0x0483);
        BinaryPrimitives.WriteUInt16LittleEndian(tail[6..], 0x011A);
        tail[8] = (byte)'U';
        tail[9] = (byte)'F';
        tail[10] = (byte)'D';
        tail[11] = 16;
        BinaryPrimitives.WriteUInt32LittleEndian(tail[12..], DfuSuffix.ComputeCrc(file));
        return file;
    }
}