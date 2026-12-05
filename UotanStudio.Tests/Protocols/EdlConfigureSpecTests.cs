using UotanStudio.Comm.Protocols.Edl;
using Xunit;

namespace UotanStudio.Tests.Protocols;

public sealed class EdlConfigureSpecTests
{
    private const string Header = "<?xml version=\"1.0\" encoding=\"UTF-8\" ?>\n<data>\n";
    private const string Footer = "</data>\n";

    [Fact]
    public void BuildConfigure_DefaultSpec_MatchesMutableConfigurationWireFormat()
    {
        var expected = FirehoseXmlBuilder.BuildConfigure(new FirehoseConfiguration());

        var actual = FirehoseXmlBuilder.BuildConfigure(new FirehoseConfigureCommandSpec());

        Assert.Equal(expected, actual);
    }

    [Fact]
    public void BuildConfigure_FullSpec_EmitsGoldenVector()
    {
        var spec = new FirehoseConfigureCommandSpec(
            MemoryName: "eMMC",
            Verbose: 1,
            AlwaysValidate: 1,
            MaxDigestTableSizeInBytes: 16384,
            MaxPayloadSizeToTarget: 262144,
            ZlpAwareHost: false,
            SkipStorageInit: 2,
            SkipWrite: 3,
            SkipSettingMinClocks: 4,
            SkipSettingMaxClocks: 5,
            TargetName: "a&b",
            Slot: 1,
            StorageSlot: 2,
            NandPagesPerBlock: 64);

        var xml = FirehoseXmlBuilder.BuildConfigure(spec);

        const string golden = Header
            + "<configure MemoryName=\"eMMC\" Verbose=\"1\" AlwaysValidate=\"1\""
            + " MaxDigestTableSizeInBytes=\"16384\" MaxPayloadSizeToTargetInBytes=\"262144\""
            + " ZlpAwareHost=\"0\" SkipStorageInit=\"2\" SkipWrite=\"3\""
            + " SkipSettingMinClocks=\"4\" SkipSettingMaxClocks=\"5\""
            + " TargetName=\"a&amp;b\" slot=\"1\" StorageSlot=\"2\" />\n"
            + Footer;
        Assert.Equal(golden, xml);
    }

    [Fact]
    public void BuildConfigure_NandSpec_EmitsPagesPerBlock()
    {
        var xml = FirehoseXmlBuilder.BuildConfigure(new FirehoseConfigureCommandSpec(
            MemoryName: "nand", NandPagesPerBlock: 128));

        Assert.Contains(" MemoryName=\"nand\"", xml, StringComparison.Ordinal);
        Assert.Contains(" PAGES_PER_BLOCK=\"128\"", xml, StringComparison.Ordinal);
    }

    [Fact]
    public void BuildConfigure_ZeroOptionalFields_OmitsThem()
    {
        var xml = FirehoseXmlBuilder.BuildConfigure(new FirehoseConfigureCommandSpec());

        Assert.DoesNotContain("SkipStorageInit", xml, StringComparison.Ordinal);
        Assert.DoesNotContain("SkipWrite", xml, StringComparison.Ordinal);
        Assert.DoesNotContain("SkipSettingMinClocks", xml, StringComparison.Ordinal);
        Assert.DoesNotContain("SkipSettingMaxClocks", xml, StringComparison.Ordinal);
        Assert.DoesNotContain("TargetName", xml, StringComparison.Ordinal);
        Assert.DoesNotContain("slot=", xml, StringComparison.Ordinal);
        Assert.DoesNotContain("StorageSlot", xml, StringComparison.Ordinal);
        Assert.DoesNotContain("PAGES_PER_BLOCK", xml, StringComparison.Ordinal);
    }
}