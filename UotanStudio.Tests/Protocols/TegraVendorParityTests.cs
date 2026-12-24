using System.Buffers.Binary;
using UotanStudio.Comm.Protocols.Tegra;
using Xunit;

namespace UotanStudio.Tests.Protocols;

public sealed class TegraVendorParityTests
{
    [Theory]
    [InlineData(TegraChip.Tegra20, 0x74, -1, 0, 0x04, -1, -1, 0x14, 0x24, 0x28, 0x2C, 0x30, 0x34, 0x64)]
    [InlineData(TegraChip.Tegra30, 0x74, -1, 0, 0x04, -1, -1, 0x14, 0x24, 0x28, 0x2C, 0x30, 0x34, 0x64)]
    [InlineData(TegraChip.Tegra114, 0x274, 0x04, 256, 0x104, 0x104, 0x214, 0x204, 0x224, 0x228, 0x22C, 0x230,
        0x234, 0x264)]
    [InlineData(TegraChip.Tegra124, 0x284, 0x04, 256, 0x104, 0x114, 0x224, 0x214, 0x234, 0x238, 0x23C, 0x240,
        0x244, 0x274)]
    public void HeaderLayout_EachGeneration_MatchesTheVendorStructOffsets(
        TegraChip chip,
        int headerLength,
        int modulusOffset,
        int modulusLength,
        int cmacOffset,
        int rsaSignatureOffset,
        int ecidOffset,
        int signedDataOffset,
        int opcodeOffset,
        int lengthSecureOffset,
        int payloadLengthOffset,
        int rcmVersionOffset,
        int argsOffset,
        int paddingOffset)
    {
        var layout = TegraRcmHeaderLayout.For(chip);

        Assert.Equal(headerLength, layout.HeaderLength);
        Assert.Equal(modulusOffset, layout.ModulusOffset);
        Assert.Equal(modulusLength, layout.ModulusLength);
        Assert.Equal(cmacOffset, layout.CmacOffset);
        Assert.Equal(rsaSignatureOffset, layout.RsaSignatureOffset);
        Assert.Equal(ecidOffset, layout.EcidOffset);
        Assert.Equal(signedDataOffset, layout.SignedDataOffset);
        Assert.Equal(opcodeOffset, layout.OpcodeOffset);
        Assert.Equal(lengthSecureOffset, layout.LengthSecureOffset);
        Assert.Equal(payloadLengthOffset, layout.PayloadLengthOffset);
        Assert.Equal(rcmVersionOffset, layout.RcmVersionOffset);
        Assert.Equal(argsOffset, layout.ArgsOffset);
        Assert.Equal(paddingOffset, layout.PaddingOffset);
    }

    [Theory]
    [InlineData(TegraRcmOpcode.None, 0x0u)]
    [InlineData(TegraRcmOpcode.Sync, 0x1u)]
    [InlineData(TegraRcmOpcode.DownloadMiniloader, 0x4u)]
    [InlineData(TegraRcmOpcode.QueryBootRomVersion, 0x5u)]
    [InlineData(TegraRcmOpcode.QueryRcmVersion, 0x6u)]
    [InlineData(TegraRcmOpcode.QueryBootDeviceVersion, 0x7u)]
    public void RcmOpcodes_WireValue_MatchesTheVendorHeader(TegraRcmOpcode opcode, uint expected)
    {
        Assert.Equal(expected, (uint)opcode);
    }

    [Theory]
    [InlineData(TegraOperatingMode.PreProduction, 0x1u)]
    [InlineData(TegraOperatingMode.Developer, 0x3u)]
    [InlineData(TegraOperatingMode.OdmSecure, 0x4u)]
    [InlineData(TegraOperatingMode.OdmOpen, 0x5u)]
    [InlineData(TegraOperatingMode.OdmSecurePkc, 0x6u)]
    public void OperatingModes_WireValue_MatchesTheVendorHeader(TegraOperatingMode mode, uint expected)
    {
        Assert.Equal(expected, (uint)mode);
    }

    [Theory]
    [InlineData(TegraChip.Tegra20, 0x4000_8000u)]
    [InlineData(TegraChip.Tegra30, 0x4000_a000u)]
    [InlineData(TegraChip.Tegra114, 0x4000_e000u)]
    [InlineData(TegraChip.Tegra124, 0x4000_e000u)]
    public void MiniloaderEntryAddress_EachGeneration_MatchesTheVendorMiniloaderHeader(
        TegraChip chip,
        uint expected)
    {
        Assert.Equal(expected, TegraConstants.GetDefaultMiniloaderEntryAddress(chip));
    }

    [Fact]
    public void MiniloaderEntryAddressConstants_MatchTheVendorMiniloaderHeaders()
    {
        Assert.Equal(0x4000_8000u, TegraConstants.Tegra20MiniloaderEntryAddress);
        Assert.Equal(0x4000_a000u, TegraConstants.Tegra30MiniloaderEntryAddress);
        Assert.Equal(0x4000_e000u, TegraConstants.Tegra114MiniloaderEntryAddress);
        Assert.Equal(0x4000_e000u, TegraConstants.Tegra124MiniloaderEntryAddress);
        Assert.Throws<ArgumentOutOfRangeException>(() =>
            TegraConstants.GetDefaultMiniloaderEntryAddress(TegraChip.Unknown));
    }

    [Theory]
    [InlineData("2b7e151628aed2a6abf7158809cf4f3c", "", "bb1d6929e95937287fa37d129b756746")]
    [InlineData("2b7e151628aed2a6abf7158809cf4f3c",
        "6bc1bee22e409f96e93d7e117393172a", "070a16b46b4d4144f79bdd9dd04a287c")]
    [InlineData("2b7e151628aed2a6abf7158809cf4f3c",
        "6bc1bee22e409f96e93d7e117393172aae2d8a571e03ac9c9eb76fac45af8e5130c81c46a35ce411",
        "dfa66747de9ae63030ca32611497c827")]
    [InlineData("2b7e151628aed2a6abf7158809cf4f3c",
        "6bc1bee22e409f96e93d7e117393172aae2d8a571e03ac9c9eb76fac45af8e5130c81c46a35ce411e5fbc1191a0a52eff69f2445df4f9b17ad2b417be66c3710",
        "51f0bebf7e3b9d92fc49741779363cfe")]
    public void AesCmac_Rfc4493Vectors_MatchTheStandard(string keyHex, string messageHex, string expectedHex)
    {
        var result = new byte[TegraConstants.AesBlockSize];

        TegraAesCmac.Compute(Convert.FromHexString(keyHex), Convert.FromHexString(messageHex), result);

        Assert.Equal(expectedHex, Convert.ToHexString(result).ToLowerInvariant());
    }

    [Theory]
    [InlineData(TegraChip.Tegra20, "a5e119fb4b1f96a46f0d37cae721f423")]
    [InlineData(TegraChip.Tegra30, "a5e119fb4b1f96a46f0d37cae721f423")]
    [InlineData(TegraChip.Tegra114, "5debbe2a7c219c1df8818e4b3ea9a731")]
    [InlineData(TegraChip.Tegra124, "01eb8a48e95c04388a2c2b877c76a8fe")]
    public void CreateFrame_QueryRcmVersion_ZeroKeyCmacMatchesTheVendorVector(TegraChip chip, string expectedCmac)
    {
        var message = TegraRcmMessage.Create(chip, TegraRcmOpcode.QueryRcmVersion);

        Assert.Equal(expectedCmac, Convert.ToHexString(message.CmacHash).ToLowerInvariant());
        Assert.Equal(1028u, message.LengthInsecure);
    }

    [Theory]
    [InlineData(TegraChip.Tegra20, 0x4000_8000u, "061a3d67fa992dd268a2cea2d079060b")]
    [InlineData(TegraChip.Tegra114, 0x4000_e000u, "470a8d6a7a6414046e3492a8a0288a3a")]
    [InlineData(TegraChip.Tegra124, 0x4000_e000u, "597bbe3162d3c871e0e0b31595d61a40")]
    public void CreateFrame_MiniloaderDownload_ZeroKeyCmacMatchesTheVendorVector(
        TegraChip chip,
        uint entry,
        string expectedCmac)
    {
        var args = new byte[sizeof(uint)];
        BinaryPrimitives.WriteUInt32LittleEndian(args, entry);
        var payload = new byte[32];
        for (var index = 0; index < payload.Length; index++)
        {
            payload[index] = (byte)index;
        }

        var message = TegraRcmMessage.Create(chip, TegraRcmOpcode.DownloadMiniloader, args, payload);

        Assert.Equal(expectedCmac, Convert.ToHexString(message.CmacHash).ToLowerInvariant());
        Assert.Equal(1028u, message.LengthInsecure);
    }
}