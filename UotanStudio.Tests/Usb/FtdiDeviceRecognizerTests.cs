using UotanStudio.Comm.Knowledge.Ports;
using UotanStudio.Comm.Protocols.Ftdi;
using Xunit;

namespace UotanStudio.Tests.Usb;

/// <summary>
/// Verifies that FTDI bridges are recognized as their own category, so the USB tree's protocol filter
/// keeps them instead of hiding the rows whose EEPROM this application can edit.
/// <para>验证 FTDI 桥接芯片被识别为独立类别，使 USB 树的协议过滤器保留它们，而不是隐藏本应用可编辑其 EEPROM 的行。</para>
/// </summary>
public sealed class FtdiDeviceRecognizerTests
{
    [Theory]
    [InlineData(0x6001)]
    [InlineData(0x6002)]
    [InlineData(0x6003)]
    [InlineData(0x6010)]
    [InlineData(0x6011)]
    [InlineData(0x6014)]
    [InlineData(0x6015)]
    [InlineData(0x6030)]
    [InlineData(0x6031)]
    [InlineData(0x6032)]
    [InlineData(0x6033)]
    [InlineData(0x6034)]
    [InlineData(0x6035)]
    [InlineData(0x6036)]
    [InlineData(0x6037)]
    [InlineData(0x6038)]
    [InlineData(0x6039)]
    [InlineData(0x603A)]
    [InlineData(0x6040)]
    [InlineData(0x6041)]
    [InlineData(0x6042)]
    [InlineData(0x6043)]
    [InlineData(0x6044)]
    [InlineData(0x6045)]
    [InlineData(0x6047)]
    [InlineData(0x6048)]
    [InlineData(0x6049)]
    [InlineData(0x604A)]
    [InlineData(0x604B)]
    [InlineData(0x604C)]
    [InlineData(0x604D)]
    [InlineData(0x604E)]
    [InlineData(0x604F)]
    [InlineData(0x6050)]
    public void IsEepromBridge_KnownBridgeProduct_IsRecognized(ushort productId)
        => Assert.True(FtdiDeviceRecognizer.IsEepromBridge(0x0403, productId));

    [Theory]
    [InlineData(0x0403, 0x0000)]
    [InlineData(0x0403, 0x601B)]
    [InlineData(0x0403, 0x601C)]
    [InlineData(0x0403, 0x603E)]
    [InlineData(0x0403, 0x0FEC)]
    [InlineData(0x1A86, 0x7523)]
    [InlineData(0x0000, 0x6010)]
    public void IsEepromBridge_OtherProducts_AreNotClaimed(ushort vendorId, ushort productId)
        => Assert.False(FtdiDeviceRecognizer.IsEepromBridge(vendorId, productId));

    [Theory]
    [InlineData(0x6015)]
    [InlineData(0x6031)]
    [InlineData(0x6042)]
    [InlineData(0x604F)]
    public void ClassifyFtdiBridge_CdmSerialConverterProduct_ReturnsTheBridgeBadge(ushort productId)
        => Assert.Equal(FtdiDeviceRecognizer.ProtocolBadge,
            UsbProtocolClassifier.ClassifyFtdiBridge(0x0403, productId));

    [Theory]
    [InlineData(0x601B)]
    [InlineData(0x601C)]
    [InlineData(0x603E)]
    [InlineData(0x0FEC)]
    public void ClassifyFtdiBridge_NonSerialFtdiProduct_ReturnsNull(ushort productId)
        => Assert.Null(UsbProtocolClassifier.ClassifyFtdiBridge(0x0403, productId));

    [Fact]
    public void IsEepromBridge_MissingProductId_IsNotClaimed()
        => Assert.False(FtdiDeviceRecognizer.IsEepromBridge(0x0403, null));

    [Fact]
    public void ClassifyFtdiBridge_Ft2232h_ReturnsTheBridgeBadge()
        => Assert.Equal(FtdiDeviceRecognizer.ProtocolBadge,
            UsbProtocolClassifier.ClassifyFtdiBridge(0x0403, 0x6010));

    [Fact]
    public void Classify_DeviceWithFtdiBridge_ReportsTheBridgeBadge()
    {
        var device = new UotanStudio.Comm.Contracts.UsbDeviceInfo
        {
            VendorId = 0x0403,
            ProductId = 0x6010
        };

        Assert.Equal(FtdiDeviceRecognizer.ProtocolBadge, UsbProtocolClassifier.Classify(device));
    }

    [Fact]
    public void Classify_BootromPair_KeepsTheDownloadProtocol()
        => Assert.Equal("edl", UsbProtocolClassifier.Classify(0x05C6, 0x9008, null, null, null));

    [Fact]
    public void FamilyFromDeviceType_Ft2232hCode_ResolvesTheFamily()
        => Assert.Equal(FtdiChipFamily.Ft2232H, FtdiChipInfo.FamilyFromDeviceType(6));

    [Fact]
    public void FamilyFromIds_Ft2232hRelease_ResolvesTheHighSpeedFamily()
        => Assert.Equal(FtdiChipFamily.Ft2232H, FtdiChipInfo.FamilyFromIds(0x0403, 0x6010, 0x0700));

    [Fact]
    public void FamilyFromIds_Ft2232cRelease_ResolvesTheEarlierFamily()
        => Assert.Equal(FtdiChipFamily.Ft2232C, FtdiChipInfo.FamilyFromIds(0x0403, 0x6010, 0x0500));

    [Theory]
    [InlineData(0x46, 0x80)]
    [InlineData(0x56, 0x100)]
    [InlineData(0x66, 0x200)]
    public void EepromBytesFromChipCode_DensityCode_ResolvesTheAreaSize(byte code, int expected)
        => Assert.Equal(expected, FtdiChipInfo.EepromBytesFromChipCode(code));

    [Fact]
    public void EepromBytesFromChipCode_UnknownCode_ReportsNothing()
        => Assert.Null(FtdiChipInfo.EepromBytesFromChipCode(0x00));
}