using UotanStudio.Comm.Protocols.Ftdi;
using Xunit;

namespace UotanStudio.Tests.Usb;

/// <summary>
/// Verifies the FTDI configuration-area codec against a complete area captured from a real FT2232H, so
/// the byte layout is pinned to hardware rather than to the implementation that reads it back.
/// <para>以从真实 FT2232H 读到的完整配置区验证 FTDI 配置区编解码器，使字节布局被真机而非读回它的实现所锁定。</para>
/// </summary>
public sealed class FtdiEepromCodecTests
{
    /// <summary>
    /// The area captured from an FT2232H: vendor 0x0403, product 0x6010, release 0x0700, bus powered at
    /// 100 mA, manufacturer FTDI, product USB &lt;-&gt; Serial Converter, serial FT2232HL, channel A on D2XX,
    /// channel B on VCP, the 93C56 chip code at 0x18 and a valid checksum.
    /// <para>从 FT2232H 读到的配置区：厂商 0x0403、产品 0x6010、版本 0x0700、总线供电 100 毫安、厂商 FTDI、
    /// 产品 USB &lt;-&gt; Serial Converter、序列号 FT2232HL、A 通道 D2XX、B 通道 VCP、0x18 处为 93C56 容量代码，
    /// 且校验和有效。</para>
    /// </summary>
    private static readonly byte[] _ft2232hArea =
    [
        0x00,0x08,0x03,0x04,0x10,0x60,0x00,0x07,0x80,0x32,0x08,0x00,0x00,0x00,0x9A,0x0A,
        0xA4,0x32,0xD6,0x12,0x00,0x00,0x00,0x00,0x56,0x00,0x00,0x00,0x00,0x00,0x00,0x00,
        0x00,0x00,0x00,0x00,0x00,0x00,0x00,0x00,0x00,0x00,0x00,0x00,0x00,0x00,0x00,0x00,
        0x00,0x00,0x00,0x00,0x00,0x00,0x00,0x00,0x00,0x00,0x00,0x00,0x00,0x00,0x00,0x00,
        0x00,0x00,0x00,0x00,0x00,0x00,0x00,0x00,0x00,0x00,0x00,0x00,0x00,0x00,0x00,0x00,
        0x00,0x00,0x00,0x00,0x00,0x00,0x02,0x03,0x00,0x00,0x00,0x00,0x00,0x00,0x00,0x00,
        0x00,0x00,0x00,0x00,0x00,0x00,0x00,0x00,0x00,0x00,0x00,0x00,0x00,0x00,0x00,0x00,
        0x00,0x00,0x00,0x00,0x00,0x00,0x00,0x00,0x00,0x00,0x00,0x00,0x00,0x00,0x00,0x00,
        0x00,0x00,0x00,0x00,0x00,0x00,0x00,0x00,0x00,0x00,0x00,0x00,0x00,0x00,0x00,0x00,
        0x00,0x00,0x00,0x00,0x00,0x00,0x00,0x00,0x00,0x00,0x0A,0x03,0x46,0x00,0x54,0x00,
        0x44,0x00,0x49,0x00,0x32,0x03,0x55,0x00,0x53,0x00,0x42,0x00,0x20,0x00,0x3C,0x00,
        0x2D,0x00,0x3E,0x00,0x20,0x00,0x53,0x00,0x65,0x00,0x72,0x00,0x69,0x00,0x61,0x00,
        0x6C,0x00,0x20,0x00,0x43,0x00,0x6F,0x00,0x6E,0x00,0x76,0x00,0x65,0x00,0x72,0x00,
        0x74,0x00,0x65,0x00,0x72,0x00,0x12,0x03,0x46,0x00,0x54,0x00,0x32,0x00,0x32,0x00,
        0x33,0x00,0x32,0x00,0x48,0x00,0x4C,0x00,0x00,0x00,0x00,0x00,0x00,0x00,0x00,0x00,
        0x00,0x00,0x00,0x00,0x00,0x00,0x00,0x00,0x00,0x00,0x00,0x00,0x00,0x00,0x4B,0x07,
    ];

    private static FtdiChipInfo Info => FtdiChipInfo.For(FtdiChipFamily.Ft2232H);

    [Fact]
    public void Decode_CapturedFt2232hArea_ReadsTheReportedDescriptors()
    {
        var configuration = FtdiEepromCodec.Decode(_ft2232hArea, Info);

        Assert.Equal(0x0403, configuration.VendorId);
        Assert.Equal(0x6010, configuration.ProductId);
        Assert.Equal(0x0700, configuration.BcdDevice);
        Assert.Equal(100, configuration.MaxPowerMilliamps);
        Assert.False(configuration.SelfPowered);
        Assert.False(configuration.RemoteWakeup);
        Assert.True(configuration.UseSerialNumber);
        Assert.Equal("FTDI", configuration.Manufacturer);
        Assert.Equal("USB <-> Serial Converter", configuration.Product);
        Assert.Equal("FT2232HL", configuration.SerialNumber);
    }

    [Fact]
    public void Decode_CapturedFt2232hArea_ReadsChannelDriversFromTheDriverBits()
    {
        var configuration = FtdiEepromCodec.Decode(_ft2232hArea, Info);

        Assert.Equal(2, configuration.Channels.Count);
        Assert.Equal(FtdiChannelDriver.D2xx, configuration.Channels[0].Driver);
        Assert.Equal(FtdiChannelDriver.VirtualComPort, configuration.Channels[1].Driver);
        Assert.All(configuration.Channels, channel => Assert.Equal(FtdiChannelMode.Uart, channel.Mode));
    }

    [Fact]
    public void Decode_CapturedFt2232hArea_ExposesFourPinGroups()
    {
        var configuration = FtdiEepromCodec.Decode(_ft2232hArea, Info);

        Assert.Equal(4, configuration.PinGroups.Count);
        Assert.All(configuration.PinGroups, group => Assert.Equal(FtdiPinDrive.Ma4, group.Drive));
    }

    [Fact]
    public void Decode_CapturedFt2232hArea_ReportsAValidChecksum()
        => Assert.True(FtdiEepromCodec.IsChecksumValid(_ft2232hArea));

    [Fact]
    public void Decode_AreaShorterThanTheHeader_IsRefusedBeforeAnyFieldIsClaimed()
    {
        var exception = Assert.Throws<FtdiException>(
            () => FtdiEepromCodec.Decode(_ft2232hArea.AsSpan(0, 8), Info));

        Assert.Equal("Ftdi.Eeprom.TooShort", exception.Code);
    }

    [Fact]
    public void Encode_UnchangedConfiguration_ReproducesTheCapturedBytes()
    {
        var configuration = FtdiEepromCodec.Decode(_ft2232hArea, Info);

        var encoded = FtdiEepromCodec.Encode(_ft2232hArea, configuration, Info);

        Assert.Equal(_ft2232hArea, encoded);
    }

    [Fact]
    public void ApplyChecksum_EncodedArea_MatchesWhatTheChipComputes()
    {
        var area = new byte[0x100];
        FtdiEepromCodec.ApplyChecksum(area);

        Assert.True(FtdiEepromCodec.IsChecksumValid(area));
    }

    [Fact]
    public void IsChecksumValid_CorruptedArea_ReportsMismatch()
    {
        var area = new byte[0x100];
        FtdiEepromCodec.ApplyChecksum(area);
        area[0x02] ^= 0xFF;

        Assert.False(FtdiEepromCodec.IsChecksumValid(area));
    }

    [Fact]
    public void Encode_EditedSerialNumber_RewritesTheStringAndItsLengthField()
    {
        var configuration = FtdiEepromCodec.Decode(_ft2232hArea, Info) with { SerialNumber = "ACME0001" };

        var encoded = FtdiEepromCodec.Encode(_ft2232hArea, configuration, Info);
        var reread = FtdiEepromCodec.Decode(encoded, Info);

        Assert.Equal("ACME0001", reread.SerialNumber);
        Assert.Equal((8 * 2) + 2, encoded[FtdiEepromCodec.SerialLengthField]);
    }

    [Fact]
    public void Encode_EditedPowerFlags_KeepsTheAlwaysSetAttributeBit()
    {
        var configuration = FtdiEepromCodec.Decode(_ft2232hArea, Info) with
        {
            SelfPowered = true,
            RemoteWakeup = true
        };

        var encoded = FtdiEepromCodec.Encode(_ft2232hArea, configuration, Info);

        Assert.Equal(0xE0, encoded[FtdiEepromCodec.AttributesOffset]);
    }

    [Fact]
    public void Encode_EditedChannelDriver_RewritesOnlyThatNibble()
    {
        var configuration = FtdiEepromCodec.Decode(_ft2232hArea, Info);
        var channels = configuration.Channels.ToArray();
        channels[0] = channels[0] with { Driver = FtdiChannelDriver.VirtualComPort };

        var encoded = FtdiEepromCodec.Encode(_ft2232hArea, configuration with { Channels = channels }, Info);

        Assert.Equal(0x08, encoded[0x00]);
        Assert.Equal(_ft2232hArea[0x01], encoded[0x01]);
    }
}