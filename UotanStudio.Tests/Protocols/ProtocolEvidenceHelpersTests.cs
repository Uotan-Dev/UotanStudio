using UotanStudio.Comm.Protocols.Common.Evidence;
using Xunit;

namespace UotanStudio.Tests.Protocols;

public sealed class ProtocolEvidenceHelpersTests
{
    [Fact]
    public void CreateBounded_ShortTexts_RetainsThemVerbatim()
    {
        var evidence = ProtocolEvidenceHelpers.CreateBounded(
            "edl",
            "sahara-hello",
            CommandOutcomeKind.Completed,
            detail: "device acknowledged",
            rawResponseHex: "DEADBEEF");

        Assert.Equal("device acknowledged", evidence.Detail);
        Assert.Equal("DEADBEEF", evidence.RawResponseHex);
    }

    [Fact]
    public void CreateBounded_NullTexts_RemainNull()
    {
        var evidence = ProtocolEvidenceHelpers.CreateBounded("fastboot", "download", CommandOutcomeKind.Unknown);

        Assert.Null(evidence.Detail);
        Assert.Null(evidence.RawResponseHex);
    }

    [Fact]
    public void CreateBounded_OversizedFields_AreCutToTheConfiguredBounds()
    {
        var detail = new string('D', 2000);
        var hex = new string('A', 2000);

        var evidence = ProtocolEvidenceHelpers.CreateBounded(
            "edl",
            "firehose",
            CommandOutcomeKind.Completed,
            detail,
            hex,
            maxDetailCharacters: 64,
            maxRawResponseHexCharacters: 32);

        Assert.Equal(64, evidence.Detail!.Length);
        Assert.Equal(32, evidence.RawResponseHex!.Length);
        Assert.EndsWith("...[truncated]", evidence.Detail, StringComparison.Ordinal);
        Assert.EndsWith("...[truncated]", evidence.RawResponseHex, StringComparison.Ordinal);
        Assert.StartsWith(new string('D', 50), evidence.Detail, StringComparison.Ordinal);
        Assert.StartsWith(new string('A', 18), evidence.RawResponseHex, StringComparison.Ordinal);
    }

    [Theory]
    [InlineData(0)]
    [InlineData(-1)]
    public void CreateBounded_NonPositiveBound_Throws(int bound)
    {
        Assert.Throws<ArgumentOutOfRangeException>(() => ProtocolEvidenceHelpers.CreateBounded(
            "edl", "phase", CommandOutcomeKind.Unknown, maxDetailCharacters: bound));
        Assert.Throws<ArgumentOutOfRangeException>(() => ProtocolEvidenceHelpers.CreateBounded(
            "edl", "phase", CommandOutcomeKind.Unknown, maxRawResponseHexCharacters: bound));
    }

    [Fact]
    public void RedactCommandSummary_MaskedArgument_HidesTheSecret()
    {
        var summary = ProtocolEvidenceHelpers.RedactCommandSummary("flash --slot a --password hunter2 payload.bin");

        Assert.Equal("flash --slot a *** *** payload.bin", summary);
        Assert.DoesNotContain("hunter2", summary, StringComparison.Ordinal);
    }

    [Fact]
    public void RedactCommandSummary_EqualsFormArgument_HidesOnlyTheValue()
    {
        var summary = ProtocolEvidenceHelpers.RedactCommandSummary("auth --token=abc123 --verbose");

        Assert.Equal("auth --token=*** --verbose", summary);
        Assert.DoesNotContain("abc123", summary, StringComparison.Ordinal);
    }

    [Fact]
    public void RedactCommandSummary_NullInput_ReturnsNull()
        => Assert.Null(ProtocolEvidenceHelpers.RedactCommandSummary(null));

    [Fact]
    public void RedactCommandSummary_RedactsBeforeTruncation()
    {
        var command = "flash --secret topsecret --slot a payload.bin";

        var summary = ProtocolEvidenceHelpers.RedactCommandSummary(command, 26);

        Assert.Equal(26, summary!.Length);
        Assert.StartsWith("flash ***", summary, StringComparison.Ordinal);
        Assert.Contains(ProtocolEvidenceHelpers.RedactionPlaceholder, summary, StringComparison.Ordinal);
        Assert.DoesNotContain("topsecret", summary, StringComparison.Ordinal);
    }

    [Theory]
    [InlineData(0)]
    [InlineData(-5)]
    public void RedactCommandSummary_NonPositiveBound_Throws(int bound)
        => Assert.Throws<ArgumentOutOfRangeException>(() => ProtocolEvidenceHelpers.RedactCommandSummary("flash", bound));
}