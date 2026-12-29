using UotanStudio.Comm.Contracts;
using UotanStudio.Comm.Knowledge.Ports;
using UotanStudio.Comm.Protocols.Bootrom;
using UotanStudio.Comm.Protocols.Mtk.Discovery;
using Xunit;




namespace UotanStudio.Tests.Devices;

/// <summary>
/// Table-driven coverage for the two port tables the review flagged as unasserted — the Rockchip mass-storage
/// exclusion table and the MediaTek OEM rebranding table — plus the boundary cases of the shared classifier, where
/// two rules can match the same pair and only one may win.
/// <para>为评审指出缺少断言的两张端口表——瑞芯微大容量存储排除表与联发科 OEM 换牌表——补充表驱动用例，并覆盖共享分类器
/// 的边界情形：两条规则可能同时匹配同一组合时，只允许一条获胜。</para>
/// </summary>
public sealed class ClassifierBoundaryTests
{
    [Theory]
    [InlineData(0x071B, 0x3203)]
    [InlineData(0x071B, 0x3205)]
    [InlineData(0x0BB4, 0x2910)]
    [InlineData(0x2207, 0x0000)]
    [InlineData(0x2207, 0x0010)]
    public void IsMscExcluded_EveryDocumentedPair_IsExcludedAndClassifiesAsNothing(ushort vendorId,
        ushort productId)
    {
        Assert.True(RkdlConstants.IsMscExcluded(vendorId, productId));
        Assert.Null(UsbProtocolClassifier.Classify(vendorId, productId, null, null, null));
        Assert.Null(UsbProtocolClassifier.ClassifyPath($"\\\\?\\USB#VID_{vendorId:X4}&PID_{productId:X4}#x#{{g}}"));
    }

    [Theory]
    [InlineData(0x071B, 0x1033)]
    [InlineData(0x071B, 0x3102)]
    [InlineData(0x2207, 0x0001)]
    [InlineData(0x2207, 0x0011)]
    [InlineData(0x2207, 0x330A)]
    public void IsMscExcluded_NeighbourOfAnExcludedPair_IsNotExcluded(ushort vendorId, ushort productId)
    {
        Assert.False(RkdlConstants.IsMscExcluded(vendorId, productId));
    }

    [Fact]
    public void MscExclusionTable_IsExactlyTheFiveDocumentedPairs()
    {
        Assert.Equal(
            [(0x071B, 0x3203), (0x071B, 0x3205), (0x0BB4, 0x2910), (0x2207, 0x0000), (0x2207, 0x0010)],
            RkdlConstants.MscExcludedDevices);
    }

    [Theory]
    [InlineData(0x1004, 0x6000, MtkUsbMode.Preloader)]
    [InlineData(0x22D9, 0x0006, MtkUsbMode.Preloader)]
    [InlineData(0x0FCE, 0xF200, MtkUsbMode.BootRom)]
    [InlineData(0x0FCE, 0xD1E9, MtkUsbMode.BootRom)]
    [InlineData(0x0FCE, 0xD1E2, MtkUsbMode.BootRom)]
    [InlineData(0x0FCE, 0xD1EC, MtkUsbMode.BootRom)]
    [InlineData(0x0FCE, 0xD1DD, MtkUsbMode.BootRom)]
    public void Classify_OemRebrandingPort_ResolvesItsStageWithoutDescriptorEvidence(ushort vendorId,
        ushort productId, MtkUsbMode expected)
    {
        var classification = MtkModeClassifier.Classify(NewDevice(vendorId, productId));

        Assert.Equal(expected, classification.Mode);
        Assert.False(string.IsNullOrWhiteSpace(classification.Reason));
        Assert.Contains($"0x{vendorId:X4}:0x{productId:X4}", classification.Reason, StringComparison.Ordinal);
    }

    [Theory]
    [InlineData(0x1004, 0x1234)]
    [InlineData(0x22D9, 0x0007)]
    [InlineData(0x0FCE, 0x1234)]
    [InlineData(0x0E8D, 0x9999)]
    [InlineData(0x1234, 0x5678)]
    public void Classify_UndocumentedPort_StaysUnknown(ushort vendorId, ushort productId)
    {
        var classification = MtkModeClassifier.Classify(NewDevice(vendorId, productId));

        Assert.Equal(MtkUsbMode.Unknown, classification.Mode);
        Assert.False(string.IsNullOrWhiteSpace(classification.Reason));
    }

    [Fact]
    public void Classify_SonyProductClaimedByBothProtocols_StaysASonyEdlPort()
    {
        Assert.Equal("edl", UsbProtocolClassifier.Classify(0x0FCE, 0x9DDE, null, null, null));
        Assert.Equal(MtkUsbMode.Unknown, MtkModeClassifier.Classify(NewDevice(0x0FCE, 0x9DDE)).Mode);
        Assert.Equal("mtk", UsbProtocolClassifier.Classify(0x0FCE, 0xD1DD, null, null, null));
    }

    [Theory]
    [InlineData(0x0955, 0x7820, "tegra")]
    [InlineData(0x0955, 0x0020, "tegra")]
    [InlineData(0x0955, 0x7830, "tegra")]
    [InlineData(0x0955, 0x7821, null)]
    [InlineData(0x0955, 0x1234, null)]
    [InlineData(0x18D1, 0xD00D, null)]
    public void Classify_NvidiaPidMatchesOnlyOnTheLowByte(ushort vendorId, ushort productId, string? expected)
    {
        Assert.Equal(expected, UsbProtocolClassifier.Classify(vendorId, productId, null, null, null));
    }

    [Fact]
    public void Classify_ProductIdIsOptionalAndNeverInventsAVendorMatch()
    {
        Assert.Null(UsbProtocolClassifier.Classify(0x0E8D, null, null, null, null));
        Assert.Null(UsbProtocolClassifier.Classify(0x1F3A, null, null, null, null));
        Assert.Null(UsbProtocolClassifier.Classify(0x05C6, null, null, null, null));
    }

    [Theory]
    [InlineData(0, "diag")]
    [InlineData(5, "adb")]
    public void Classify_Qualcomm90DbObservedInterface_UsesExactFunctionRoute(byte interfaceNumber,
        string expected)
    {
        Assert.Equal(expected, UsbProtocolClassifier.Classify(0x05C6, 0x90DB, 0xff, 0xff, 0x30, interfaceNumber));
    }

    [Fact]
    public void Classify_Qualcomm90DbUnknownInterface_DoesNotGuessProtocol()
    {
        Assert.Null(UsbProtocolClassifier.Classify(0x05C6, 0x90DB, 0xff, 0xff, 0x30, 1));
        Assert.Equal("diag", UsbProtocolClassifier.ClassifyPath(@"\\?\USB#VID_05C6&PID_90DB#MI_00#{g}"));
        Assert.Equal("adb", UsbProtocolClassifier.ClassifyPath(@"\\?\USB#VID_05C6&PID_90DB#MI_05#{g}"));
        Assert.Null(UsbProtocolClassifier.ClassifyPath(@"\\?\USB#VID_05C6&PID_90DB#MI_01#{g}"));
    }

    [Theory]
    [InlineData(0xff, 0x50, 1, "hdc")]
    [InlineData(0xff, 0x42, 1, "adb")]
    [InlineData(0xff, 0x42, 3, "fastboot")]
    [InlineData(0xDC, 0x02, 1, "adb")]
    public void ClassifyInterface_KnownTriple_AnswersDebugBridgeProtocol(byte interfaceClass,
        byte interfaceSubClass, byte interfaceProtocol, string expected)
    {
        Assert.Equal(expected, UsbProtocolClassifier.ClassifyInterface(interfaceClass, interfaceSubClass,
            interfaceProtocol));
    }

    [Theory]
    [InlineData(0xff, 0x50, 0)]
    [InlineData(0xff, 0x42, 2)]
    [InlineData(0x08, 0x06, 0x50)]
    [InlineData(0xDC, 0x02, 2)]
    [InlineData(0xDC, 0x03, 1)]
    public void ClassifyInterface_UnknownTriple_AnswersNull(byte interfaceClass, byte interfaceSubClass,
        byte interfaceProtocol)
    {
        Assert.Null(UsbProtocolClassifier.ClassifyInterface(interfaceClass, interfaceSubClass, interfaceProtocol));
    }

    [Fact]
    public void ClassifyInterface_AbsentDescriptorBytes_AnswerNull()
    {
        Assert.Null(UsbProtocolClassifier.ClassifyInterface(null, null, null));
        Assert.Null(UsbProtocolClassifier.ClassifyInterface(0xff, null, 1));
    }

    [Fact]
    public void Classify_InterfaceTripleOnlyUsedWhenNoBootPairMatches()
    {
        var device = NewDevice(0x1234, 0x5678, new UsbInterfaceInfo
        {
            InterfaceNumber = 0,
            Class = 0xff,
            SubClass = 0x42,
            Protocol = 0x01,
        });

        Assert.Equal("adb", UsbProtocolClassifier.Classify(device));
    }

    [Fact]
    public void Classify_AdbDebugCableInterface_ReportsAdb()
    {
        var device = NewDevice(0x18D1, 0x4EE7, new UsbInterfaceInfo
        {
            InterfaceNumber = 0,
            Class = 0xDC,
            SubClass = 0x02,
            Protocol = 0x01,
        });

        Assert.Equal("adb", UsbProtocolClassifier.Classify(device));
    }

    [Fact]
    public void ClassifyPath_SegmentsAreReadCaseInsensitivelyAndWithoutTheSuffix()
    {
        Assert.Equal("mtk", UsbProtocolClassifier.ClassifyPath("\\\\?\\usb#vid_0e8d&pid_2000#k#{g}"));
        Assert.Equal("rkdl", UsbProtocolClassifier.ClassifyPath("\\\\?\\USB#VID_2207&PID_330A#k#{g}"));
        Assert.Null(UsbProtocolClassifier.ClassifyPath("\\\\?\\USB#VID_0E8D#k#{g}"));
        Assert.Null(UsbProtocolClassifier.ClassifyPath("\\\\?\\USB#VID_0E8D&PID_20#k#{g}"));
    }

    [Theory]
    [InlineData(true)]
    [InlineData(false)]
    public void Classify_DfuAndAdbInterfaces_PrefersAdbRegardlessOfOrder(bool dfuFirst)
    {
        var dfu = new UsbInterfaceInfo
        {
            InterfaceNumber = 0,
            Class = 0xFE,
            SubClass = 0x01,
            Protocol = 0x02,
        };
        var adb = new UsbInterfaceInfo
        {
            InterfaceNumber = 1,
            Class = 0xFF,
            SubClass = 0x42,
            Protocol = 0x01,
        };
        var device = dfuFirst
            ? NewDevice(0x1234, 0x5678, dfu, adb)
            : NewDevice(0x1234, 0x5678, adb, dfu);

        Assert.Equal("adb", UsbProtocolClassifier.Classify(device));
    }

    [Fact]
    public void Classify_OnlyDfuInterface_ReportsDfu()
    {
        var device = NewDevice(0x1234, 0x5678, new UsbInterfaceInfo
        {
            InterfaceNumber = 0,
            Class = 0xFE,
            SubClass = 0x01,
            Protocol = 0x02,
        });

        Assert.Equal("dfu", UsbProtocolClassifier.Classify(device));
    }

    [Fact]
    public void Classify_KnownBootromWithDfuInterface_PrefersBootrom()
    {
        var device = NewDevice(0x12D1, 0x3609, new UsbInterfaceInfo
        {
            InterfaceNumber = 0,
            Class = 0xFE,
            SubClass = 0x01,
            Protocol = 0x02,
        });

        Assert.Equal("hisi", UsbProtocolClassifier.Classify(device));
    }

    [Fact]
    public void Classify_KnownFastbootProfileWithDfuInterface_PrefersFastboot()
    {
        var device = NewDevice(0x12D1, 0x1100, new UsbInterfaceInfo
        {
            InterfaceNumber = 0,
            Class = 0xFE,
            SubClass = 0x01,
            Protocol = 0x02,
        });

        Assert.Equal("fastboot", UsbProtocolClassifier.Classify(device));
    }

    private static UsbDeviceInfo NewDevice(ushort vendorId, ushort productId, params UsbInterfaceInfo[] interfaces)
        => new()
        {
            DeviceKey = $"0x{vendorId:X4}:0x{productId:X4}",
            VendorId = vendorId,
            ProductId = productId,
            InterfaceMetadataObserved = interfaces.Length > 0,
            Interfaces = [.. interfaces],
        };
}