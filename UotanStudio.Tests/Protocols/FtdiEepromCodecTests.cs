using UotanStudio.Comm.Protocols.Ftdi;
using Xunit;

namespace UotanStudio.Tests.Protocols;

/// <summary>Checks chip-specific EEPROM bit assignments. <para>验证各型号的 EEPROM 位定义。</para></summary>
public sealed class FtdiEepromCodecTests
{
    [Theory]
    [InlineData((byte)0xE8, FtdiChannelMode.Ft1284, FtdiChannelDriver.D2xx)]
    [InlineData((byte)0xF0, FtdiChannelMode.Uart, FtdiChannelDriver.VirtualComPort)]
    [InlineData((byte)0xF8, FtdiChannelMode.Ft1284, FtdiChannelDriver.VirtualComPort)]
    public void Decode_Ft232HChannelByte_SeparatesModeAndDriver(byte raw, FtdiChannelMode mode,
        FtdiChannelDriver driver)
    {
        var original = new byte[256];
        original[0] = raw;
        original[1] = 0x80;

        var configuration = FtdiEepromCodec.Decode(original, FtdiChipInfo.For(FtdiChipFamily.Ft232H));

        var channel = Assert.Single(configuration.Channels);
        Assert.Equal(mode, channel.Mode);
        Assert.Equal(driver, channel.Driver);
        Assert.False(configuration.SuspendOnDbus7);
    }

    [Theory]
    [InlineData((byte)0xF0, FtdiChannelMode.Ft1284, FtdiChannelDriver.D2xx, (byte)0xE8)]
    [InlineData((byte)0xE8, FtdiChannelMode.Uart, FtdiChannelDriver.VirtualComPort, (byte)0xF0)]
    [InlineData((byte)0xE0, FtdiChannelMode.Ft1284, FtdiChannelDriver.VirtualComPort, (byte)0xF8)]
    [InlineData((byte)0xF8, FtdiChannelMode.Uart, FtdiChannelDriver.D2xx, (byte)0xE0)]
    public void Encode_Ft232HChannelEdit_PreservesUnownedBits(byte raw, FtdiChannelMode mode,
        FtdiChannelDriver driver, byte expected)
    {
        var original = new byte[256];
        original[0] = raw;
        original[1] = 0x87;
        var configuration = new FtdiEepromConfiguration
        {
            Channels = [new FtdiChannelConfig { Mode = mode, Driver = driver }]
        };

        var encoded = FtdiEepromCodec.Encode(original, configuration, FtdiChipInfo.For(FtdiChipFamily.Ft232H));

        Assert.Equal(expected, encoded[0]);
        Assert.Equal(0x87, encoded[1]);
        Assert.Equal(raw, original[0]);
    }

    [Theory]
    [InlineData((byte)0x69, true, (byte)0xE9)]
    [InlineData((byte)0xE9, false, (byte)0x69)]
    public void Encode_Ft2232HSuspendEdit_PreservesBothChannelSettings(byte raw, bool enabled, byte expected)
    {
        var info = FtdiChipInfo.For(FtdiChipFamily.Ft2232H);
        var original = new byte[256];
        original[0] = 0x94;
        original[1] = raw;
        var configuration = FtdiEepromCodec.Decode(original, info);

        var encoded = FtdiEepromCodec.Encode(original, configuration with { SuspendOnDbus7 = enabled }, info);

        Assert.Equal(!enabled, configuration.SuspendOnDbus7);
        Assert.Equal(FtdiChannelMode.Fifo, configuration.Channels[1].Mode);
        Assert.Equal(FtdiChannelDriver.VirtualComPort, configuration.Channels[1].Driver);
        Assert.Equal(0x94, encoded[0]);
        Assert.Equal(expected, encoded[1]);
        Assert.Equal(raw, original[1]);
    }

    [Fact]
    public void Encode_Ft2232HWithoutChannelEdits_StillSetsSuspendBit()
    {
        var original = new byte[128];
        original[1] = 0x1C;
        var configuration = new FtdiEepromConfiguration { SuspendOnDbus7 = true };

        var encoded = FtdiEepromCodec.Encode(original, configuration, FtdiChipInfo.For(FtdiChipFamily.Ft2232H));

        Assert.Equal(0x9C, encoded[1]);
    }

    [Theory]
    [InlineData(FtdiChipFamily.Ft2232H, FtdiChannelMode.Ft1284, false, "Ftdi.Eeprom.UnsupportedMode")]
    [InlineData(FtdiChipFamily.Ft232H, FtdiChannelMode.Uart, true, "Ftdi.Eeprom.UnsupportedSuspend")]
    public void BuildImage_UnsupportedChipOption_RejectsWithoutModifyingOriginal(FtdiChipFamily family,
        FtdiChannelMode mode, bool suspend, string expectedCode)
    {
        var original = new byte[256];
        original[1] = 0x44;
        var snapshot = original.ToArray();
        var configuration = new FtdiEepromConfiguration
        {
            Channels = [new FtdiChannelConfig { Mode = mode }],
            SuspendOnDbus7 = suspend
        };
        var service = new FtdiEepromService();

        var exception = Assert.Throws<FtdiException>(() =>
            service.BuildImage(original, configuration, FtdiChipInfo.For(family)));

        Assert.Equal(expectedCode, exception.Code);
        Assert.Equal(snapshot, original);
    }
}