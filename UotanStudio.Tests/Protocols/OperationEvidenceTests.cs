using UotanStudio.Comm.Protocols.Common.Evidence;
using Xunit;

namespace UotanStudio.Tests.Protocols;

public sealed class OperationEvidenceTests
{
    [Fact]
    public void CommandExecutionResult_EmptyEvidence_IsNotCompleted()
    {
        var result = new TestResult { Evidence = [] };

        Assert.False(result.AllPhasesCompleted);
        Assert.Equal(CommandOutcomeKind.Unknown, result.FinalOutcome);
    }

    [Fact]
    public void CommandExecutionResult_AllCompletedEvidence_ReportsCompleted()
    {
        var result = new TestResult
        {
            Evidence =
            [
                new ProtocolEvidence { Protocol = "fastboot", Phase = "download", Outcome = CommandOutcomeKind.Completed },
                new ProtocolEvidence { Protocol = "fastboot", Phase = "flash", Outcome = CommandOutcomeKind.Completed }
            ]
        };

        Assert.True(result.AllPhasesCompleted);
        Assert.Equal(CommandOutcomeKind.Completed, result.FinalOutcome);
    }

    [Fact]
    public void OperationResult_RetainsRiskAndEvidenceCorrelation()
    {
        var evidence = new OperationEvidence
        {
            EvidenceId = "op-1",
            Device = "usb|native|device",
            Protocol = "edl",
            RiskLevel = DangerousOperationLevel.RawDeviceWrite,
            PlanSha256Hex = "abc",
            HasRecoveryPoint = false
        };
        var result = new OperationResult
        {
            Evidence = evidence,
            Outcome = CommandOutcomeKind.Rejected,
            ErrorCode = "edl.flash.confirmation-required"
        };

        Assert.Equal("op-1", result.Evidence.EvidenceId);
        Assert.Equal(DangerousOperationLevel.RawDeviceWrite, result.Evidence.RiskLevel);
        Assert.False(result.Evidence.HasRecoveryPoint);
        Assert.Equal(CommandOutcomeKind.Rejected, result.Outcome);
        Assert.Equal("edl.flash.confirmation-required", result.ErrorCode);
    }

    private sealed record TestResult : CommandExecutionResult;
}