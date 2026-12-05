using UotanStudio.Comm.Protocols.Common.Evidence;
using UotanStudio.Comm.Protocols.Edl;
using Xunit;

namespace UotanStudio.Tests.Protocols;

public sealed class EdlStageEvidenceTests
{
    [Theory]
    [InlineData((int)EdlStage.Sahara, "sahara")]
    [InlineData((int)EdlStage.Firehose, "firehose")]
    [InlineData((int)EdlStage.FlashBundle, "flash-bundle")]
    public void PhasePrefix_EachStage_HasAStablePrefix(int stageValue, string expected)
        => Assert.Equal(expected, EdlStageEvidence.PhasePrefix((EdlStage)stageValue));

    [Fact]
    public void ForStage_ThreeStages_ProduceDistinctTaggedEvidence()
    {
        var sahara = EdlStageEvidence.ForStage(EdlStage.Sahara, "hello", CommandOutcomeKind.Completed);
        var firehose = EdlStageEvidence.ForStage(EdlStage.Firehose, "configure", CommandOutcomeKind.Completed);
        var flash = EdlStageEvidence.ForStage(EdlStage.FlashBundle, "program", CommandOutcomeKind.Completed);

        Assert.Equal(new[] { "sahara:hello", "firehose:configure", "flash-bundle:program" },
            new[] { sahara.Phase, firehose.Phase, flash.Phase });
        Assert.All(new[] { sahara, firehose, flash }, evidence =>
        {
            Assert.Equal("edl", evidence.Protocol);
            Assert.Equal(CommandOutcomeKind.Completed, evidence.Outcome);
        });
    }

    [Fact]
    public void ForStage_OversizedDetail_IsStillBoundedBySharedHelper()
    {
        var detail = new string('D', ProtocolEvidenceHelpers.MaxDetailCharacters * 2);

        var evidence = EdlStageEvidence.ForStage(EdlStage.Firehose, "log",
            CommandOutcomeKind.Completed, detail);

        Assert.Equal(ProtocolEvidenceHelpers.MaxDetailCharacters, evidence.Detail!.Length);
        Assert.EndsWith("...[truncated]", evidence.Detail, StringComparison.Ordinal);
    }

    [Fact]
    public void ForOperation_StageEvidence_IsAttachedAndCommandSummaryRedacted()
    {
        var operation = EdlStageEvidence.ForOperation("edl-flash-1", "usb:1-2", EdlStage.FlashBundle,
            "program", CommandOutcomeKind.Completed, sessionId: "session-9",
            commandSummary: "flash --password hunter2 rawprogram0.xml",
            riskLevel: DangerousOperationLevel.WritePartition);

        Assert.Equal("edl", operation.Protocol);
        Assert.Equal(DangerousOperationLevel.WritePartition, operation.RiskLevel);
        Assert.Equal("session-9", operation.SessionId);
        Assert.Equal("flash *** *** rawprogram0.xml", operation.CommandSummary);
        var evidence = Assert.Single(operation.ProtocolEvidence);
        Assert.Equal("flash-bundle:program", evidence.Phase);
        Assert.Equal(CommandOutcomeKind.Completed, evidence.Outcome);
    }
}