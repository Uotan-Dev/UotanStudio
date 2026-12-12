using UotanStudio.Comm.Protocols.Ftdi;
using UotanStudio.Services.Devices;
using Xunit;

namespace UotanStudio.Tests.Usb;

/// <summary>
/// Verifies that a topology row or a device card claims only the FTDI chip whose identity agrees with
/// the row, and that ambiguous candidates are never silently associated.
/// <para>验证拓扑行或设备卡片只认领身份一致的那颗 FTDI 芯片，候选有歧义时绝不静默关联。</para>
/// </summary>
public sealed class FtdiDeviceMatcherTests
{
    private static readonly FtdiDeviceDescriptor First = Create("FT000001", @"USB\VID_0403&PID_6010\A");
    private static readonly FtdiDeviceDescriptor Second = Create("FT000002", @"USB\VID_0403&PID_6014\B");

    [Fact]
    public void Match_ExactSerial_ChoosesThatChip()
    {
        var result = FtdiDeviceMatcher.Match([First, Second], 0x0403, 0x6014, "FT000002", null);

        Assert.Same(Second, result);
    }

    [Fact]
    public void Match_InstanceId_ChoosesThatChip()
    {
        var result = FtdiDeviceMatcher.Match([First, Second], 0x0403, 0x6010, null,
            @"USB\VID_0403&PID_6010\A");

        Assert.Same(First, result);
    }

    [Fact]
    public void Match_WrongProductId_ClaimsNothing()
    {
        var result = FtdiDeviceMatcher.Match([First, Second], 0x0403, 0x6001, null, null);

        Assert.Null(result);
    }

    [Fact]
    public void Match_SerialNotAmongCandidates_ClaimsNothing()
    {
        var result = FtdiDeviceMatcher.Match([First, Second], 0x0403, 0x6010, "FT000002", null);

        Assert.Null(result);
    }

    [Fact]
    public void Match_AmbiguousCandidates_ClaimsNothing()
    {
        var result = FtdiDeviceMatcher.Match([First, Second], 0x0403, null, null, null);

        Assert.Null(result);
    }

    [Fact]
    public void Match_SingleAgreeingCandidate_ClaimsIt()
    {
        var result = FtdiDeviceMatcher.Match([First], 0x0403, 0x6010, null, null);

        Assert.Same(First, result);
    }

    private static FtdiDeviceDescriptor Create(string serial, string instanceId) => new()
    {
        Family = FtdiChipFamily.Ft2232H,
        VendorId = 0x0403,
        ProductId = serial == "FT000001" ? (ushort)0x6010 : (ushort)0x6014,
        SerialNumber = serial,
        Description = "FTDI bridge",
        AccessPath = FtdiAccessPath.WinUsb,
        DeviceInstanceId = instanceId
    };
}