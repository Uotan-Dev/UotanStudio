using UotanStudio.Comm.Devices.Discovery;
using UotanStudio.Comm.Devices.Services.HandshakeEvidence;
using UotanStudio.Comm.Transports.Usb.Abstractions;
using UotanStudio.Comm.Transports.Usb.Backend.Windows;
using UotanStudio.Services.Devices;
using Xunit;

namespace UotanStudio.Tests.Devices;

/// <summary>
/// Characterizes the device bring-up decision surface before MTK/UNISOC fold into the unified discovery
/// lifecycle: the canonical handshake profiles and their (protocol, route) resolution, the descriptor-only
/// evidence adapter, and the pure PnP instance-id normalization the MTK serial fallback relies on.
/// <para>在 MTK/紫光折入统一发现生命周期之前，特征化设备 bring-up 决策面：标准握手判据及其 (协议, 路由) 解析、
/// 纯描述符证据适配器，以及 MTK 串口回退依赖的纯字符串 PnP 实例 ID 归一化。</para>
/// </summary>
public sealed class DeviceBringUpCharacterizationTests
{
    private const int MaxInstanceIdChars = 200;

    private const string MtkDeviceInterfacePath =
        @"\\?\usb#vid_0e8d&pid_2000#10000030#{a5dcbf10-6530-11d2-901f-00c04fb951ed}";

    private const string MtkInstanceId = @"usb\vid_0e8d&pid_2000\10000030";

    private static readonly string[] _canonicalProfileIds =
    [
        "adb.direct", "adb.server", "hdc.direct", "hdc.server", "edl", "mtk.vcom", "unisoc.com", "rkdl",
        "fastboot"
    ];

    [Fact]
    public void All_CanonicalProfiles_ExposesTheFrozenProfileIdsInOrder()
    {
        var actualIds = ProtocolHandshakeProfiles.All.Select(profile => profile.ProfileId).ToArray();

        Assert.Equal(_canonicalProfileIds.Length, ProtocolHandshakeProfiles.All.Count);
        Assert.Equal(_canonicalProfileIds.Length, actualIds.Length);
        for (var index = 0; index < _canonicalProfileIds.Length; index++)
        {
            Assert.Equal(_canonicalProfileIds[index], actualIds[index]);
        }
    }

    [Fact]
    public void Resolve_EachCanonicalProfile_ReturnsThatExactInstance()
    {
        foreach (var profile in ProtocolHandshakeProfiles.All)
        {
            Assert.Same(profile, ProtocolHandshakeProfiles.Resolve(profile.Protocol, profile.Route));
        }
    }

    [Fact]
    public void Resolve_EveryProtocolAndRoutePair_MatchesTheFrozenProfileTable()
    {
        var expected = new Dictionary<(DeviceProtocolKind Protocol, HandshakeRoute Route), string>
        {
            [(DeviceProtocolKind.Adb, HandshakeRoute.Direct)] = "adb.direct",
            [(DeviceProtocolKind.Adb, HandshakeRoute.Server)] = "adb.server",
            [(DeviceProtocolKind.Hdc, HandshakeRoute.Direct)] = "hdc.direct",
            [(DeviceProtocolKind.Hdc, HandshakeRoute.Server)] = "hdc.server",
            [(DeviceProtocolKind.Edl, HandshakeRoute.Direct)] = "edl",
            [(DeviceProtocolKind.Mtk, HandshakeRoute.Direct)] = "mtk.vcom",
            [(DeviceProtocolKind.Unisoc, HandshakeRoute.Direct)] = "unisoc.com",
            [(DeviceProtocolKind.Rkdl, HandshakeRoute.Direct)] = "rkdl",
            [(DeviceProtocolKind.Fastboot, HandshakeRoute.Direct)] = "fastboot"
        };

        foreach (var protocol in Enum.GetValues<DeviceProtocolKind>())
        {
            foreach (var route in Enum.GetValues<HandshakeRoute>())
            {
                var resolved = ProtocolHandshakeProfiles.Resolve(protocol, route);
                if (expected.TryGetValue((protocol, route), out var profileId))
                {
                    Assert.Equal(profileId, resolved?.ProfileId);
                }
                else
                {
                    Assert.Null(resolved);
                }
            }
        }
    }

    [Fact]
    public void Resolve_MtkDirect_ReturnsTheVcomProfileBecauseMtkHasOnlyTheSerialForm()
    {
        var resolved = ProtocolHandshakeProfiles.Resolve(DeviceProtocolKind.Mtk, HandshakeRoute.Direct);

        Assert.Same(ProtocolHandshakeProfiles.MtkVcom, resolved);
        Assert.Equal("mtk.vcom", resolved?.ProfileId);
        Assert.Equal(2, ProtocolHandshakeProfiles.MtkVcom.RequiredCriteria.Count);
        Assert.Equal(ProtocolHandshakeCriterion.PortExclusive,
            ProtocolHandshakeProfiles.MtkVcom.RequiredCriteria[0]);
        Assert.Equal(ProtocolHandshakeCriterion.InverseSync,
            ProtocolHandshakeProfiles.MtkVcom.RequiredCriteria[1]);
    }

    [Fact]
    public void IsMinimallyReady_MtkWithClassifiedAndLeaseHeldOnly_ReturnsFalseBecauseAWinUsbPreloaderOwnsNoVcomPort()
    {
        var winUsbBoundPreloader = new ProtocolHandshakeEvidence { Classified = true, LeaseHeld = true };
        var vcomPortHeld = new ProtocolHandshakeEvidence { PortExclusive = true, InverseSync = true };

        Assert.False(ProtocolHandshakeProfiles.MtkVcom.IsMinimallyReady(winUsbBoundPreloader));
        Assert.True(ProtocolHandshakeProfiles.MtkVcom.IsMinimallyReady(vcomPortHeld));
    }

    [Fact]
    public void Resolve_UnisocDirect_ReturnsTheComProfileBecauseUnisocHasOnlyTheSerialForm()
    {
        var resolved = ProtocolHandshakeProfiles.Resolve(DeviceProtocolKind.Unisoc, HandshakeRoute.Direct);

        Assert.Same(ProtocolHandshakeProfiles.UnisocCom, resolved);
        Assert.Equal("unisoc.com", resolved?.ProfileId);
        Assert.Equal(2, ProtocolHandshakeProfiles.UnisocCom.RequiredCriteria.Count);
        Assert.Equal(ProtocolHandshakeCriterion.StageKnown,
            ProtocolHandshakeProfiles.UnisocCom.RequiredCriteria[0]);
        Assert.Equal(ProtocolHandshakeCriterion.FirstPacketAck,
            ProtocolHandshakeProfiles.UnisocCom.RequiredCriteria[1]);
    }

    [Fact]
    public void IsMinimallyReady_UnisocWithClassifiedAndLeaseHeldOnly_ReturnsFalseBecauseTheComHandshakeIsMandatory()
    {
        var winUsbBoundDownloadPort = new ProtocolHandshakeEvidence { Classified = true, LeaseHeld = true };
        var comHandshakeCompleted = new ProtocolHandshakeEvidence { StageKnown = true, FirstPacketAck = true };

        Assert.False(ProtocolHandshakeProfiles.UnisocCom.IsMinimallyReady(winUsbBoundDownloadPort));
        Assert.True(ProtocolHandshakeProfiles.UnisocCom.IsMinimallyReady(comHandshakeCompleted));
    }

    [Fact]
    public void FromUsbDescriptor_NullDescriptors_ReturnsTheEmptySnapshot()
    {
        var facts = HandshakeEvidenceAdapters.FromUsbDescriptor(null);

        Assert.Equal(HandshakeEvidenceFacts.Empty, facts);
        Assert.False(facts.Classified);
        Assert.False(facts.PidBcdUsbResolved);
    }

    [Theory]
    [InlineData(0x0E8D, 0x2000, true)]
    [InlineData(0x05C6, 0x9008, true)]
    [InlineData(0x2207, 0x350A, true)]
    [InlineData(0x1F3A, 0xEFE8, true)]
    [InlineData(0x18D1, 0x4EE7, false)]
    [InlineData(0x1234, 0x0000, false)]
    public void FromUsbDescriptor_ClassifiedFlag_AgreesWithTheProtocolClassifier(
        int vendorId, int productId, bool expectedClassified)
    {
        var descriptors = CreateDescriptorDevice((ushort)vendorId, (ushort)productId);

        var facts = HandshakeEvidenceAdapters.FromUsbDescriptor(descriptors);

        Assert.Equal(expectedClassified, facts.Classified);
        Assert.Equal(expectedClassified, UsbProtocolClassifier.Classify(descriptors) is not null);
    }

    [Fact]
    public void FromUsbDescriptor_DebugBridgeTriple_IsClassifiedOnlyWhenTheBackendObservedIt()
    {
        var inferred = CreateDescriptorDevice(0x18D1, 0x4EE7, interfaceClass: 0xFF, interfaceSubClass: 0x42,
            interfaceProtocol: 1);
        var observed = CreateDescriptorDevice(0x18D1, 0x4EE7, interfaceClass: 0xFF, interfaceSubClass: 0x42,
            interfaceProtocol: 1, interfaceMetadataObserved: true);

        var inferredFacts = HandshakeEvidenceAdapters.FromUsbDescriptor(inferred);
        var observedFacts = HandshakeEvidenceAdapters.FromUsbDescriptor(observed);

        Assert.False(inferredFacts.Classified);
        Assert.True(observedFacts.Classified);
    }

    [Theory]
    [InlineData(0x2207, 0x350A, 0x0200, true)]
    [InlineData(0x2207, 0x350A, 0x0201, true)]
    [InlineData(0x1234, 0x0000, 0x0200, false)]
    public void FromUsbDescriptor_RockchipBootromDescriptors_ResolveThePidAndBcdUsbPair(
        int vendorId, int productId, int bcdUsb, bool expected)
    {
        var descriptors = CreateDescriptorDevice((ushort)vendorId, (ushort)productId, (ushort)bcdUsb);

        var facts = HandshakeEvidenceAdapters.FromUsbDescriptor(descriptors);

        Assert.Equal(expected, facts.PidBcdUsbResolved);
    }

    [Fact]
    public void FromUsbDescriptor_RockchipBootromWithoutBcdUsb_LeavesThePairUnresolved()
    {
        var descriptors = CreateDescriptorDevice(0x2207, 0x350A);

        var facts = HandshakeEvidenceAdapters.FromUsbDescriptor(descriptors);

        Assert.True(facts.Classified);
        Assert.False(facts.PidBcdUsbResolved);
    }

    [Fact]
    public void Union_TwoPartialSnapshots_TakesTheStrongestValueOfEveryField()
    {
        var descriptorFacts = new HandshakeEvidenceFacts { Classified = true, PidBcdUsbResolved = true };
        var sessionFacts = new HandshakeEvidenceFacts
        {
            LeaseHeld = true,
            PortExclusive = true,
            IdentitySignatures = 1
        };
        var expected = new HandshakeEvidenceFacts
        {
            Classified = true,
            LeaseHeld = true,
            PidBcdUsbResolved = true,
            PortExclusive = true,
            IdentitySignatures = 1
        };

        var merged = descriptorFacts.Union(sessionFacts);

        Assert.Equal(expected, merged);
        Assert.Equal(merged, sessionFacts.Union(descriptorFacts));
    }

    [Fact]
    public void Union_EmptySnapshot_LeavesTheObservedSnapshotUnchanged()
    {
        var observed = new HandshakeEvidenceFacts { Classified = true, ValidGreeting = true };

        Assert.Equal(observed, observed.Union(HandshakeEvidenceFacts.Empty));
        Assert.Equal(observed, HandshakeEvidenceFacts.Empty.Union(observed));
    }

    [Fact]
    public void Union_NullSnapshot_ThrowsArgumentNullException()
    {
        Assert.Throws<ArgumentNullException>(() =>
        {
            HandshakeEvidenceFacts.Empty.Union(null!);
        });
    }

    [Theory]
    [InlineData(@"\\?\usb#vid_0e8d&pid_2000#10000030#{a5dcbf10-6530-11d2-901f-00c04fb951ed}")]
    [InlineData(@"usb#vid_0e8d&pid_2000#10000030#{a5dcbf10-6530-11d2-901f-00c04fb951ed}")]
    public void TryDeriveInstanceId_UsbDeviceInterfacePath_ReturnsThePnpInstanceId(string devicePath)
    {
        var instanceId = MtkSerialPortFallback.TryDeriveInstanceId(devicePath);

        Assert.Equal(MtkInstanceId, instanceId);
    }

    [Fact]
    public void TryDeriveInstanceId_LowerCaseDeviceInterfacePath_PreservesTheCallerCasingOfThePnpIdentity()
    {
        var instanceId = MtkSerialPortFallback.TryDeriveInstanceId(MtkDeviceInterfacePath);

        Assert.Equal(@"USB\VID_0E8D&PID_2000\10000030", instanceId, ignoreCase: true);
        Assert.Equal(MtkInstanceId, instanceId);
    }

    [Theory]
    [InlineData(null)]
    [InlineData("")]
    [InlineData("   ")]
    [InlineData(@"\\?\acpi#pnp0c0f#2#00000000#{11111111-2222-3333-4444-555555555555}")]
    [InlineData("/dev/bus/usb/001/002")]
    [InlineData("USB")]
    [InlineData(@"\\?\")]
    public void TryDeriveInstanceId_PathThatIsNotAUsbDeviceInstance_ReturnsNull(string? devicePath)
    {
        Assert.Null(MtkSerialPortFallback.TryDeriveInstanceId(devicePath));
    }

    [Fact]
    public void TryDeriveInstanceId_InstanceIdAtTheLengthLimit_ReturnsThatInstanceId()
    {
        var longestPath = "USB\\" + new string('A', MaxInstanceIdChars - 4);

        var instanceId = MtkSerialPortFallback.TryDeriveInstanceId(longestPath);

        Assert.Equal(MaxInstanceIdChars, longestPath.Length);
        Assert.Equal(longestPath, instanceId);
    }

    [Fact]
    public void TryDeriveInstanceId_InstanceIdBeyondTheLengthLimit_ReturnsNull()
    {
        var overlongPath = "USB\\" + new string('A', MaxInstanceIdChars - 3);

        Assert.Equal(MaxInstanceIdChars + 1, overlongPath.Length);
        Assert.Null(MtkSerialPortFallback.TryDeriveInstanceId(overlongPath));
    }

    private static UsbDeviceInfo CreateDescriptorDevice(ushort vendorId, ushort productId, ushort? bcdUsb = null,
        byte? interfaceClass = null, byte? interfaceSubClass = null, byte? interfaceProtocol = null,
        bool interfaceMetadataObserved = false)
    {
        return new UsbDeviceInfo
        {
            VendorId = vendorId,
            ProductId = productId,
            BcdUsb = bcdUsb,
            InterfaceClass = interfaceClass,
            InterfaceSubClass = interfaceSubClass,
            InterfaceProtocol = interfaceProtocol,
            InterfaceMetadataObserved = interfaceMetadataObserved
        };
    }
}