using UotanStudio.Comm.Protocols.Common.Evidence;
using UotanStudio.Comm.Protocols.Mtk;
using Xunit;

namespace UotanStudio.Tests.Protocols;

public sealed class MtkFlashPlanCrossCuttingTests
{
    [Fact]
    public async Task RunBoundedExchangeAsync_SuccessfulExchange_RecordsCompletedEvidence()
    {
        ProtocolEvidence? recorded = null;
        var entered = false;

        await MtkFlashPlanCrossCutting.RunBoundedExchangeAsync(
            "xflash-plan-test", 1000,
            token =>
            {
                entered = !token.IsCancellationRequested;
                return Task.CompletedTask;
            },
            CancellationToken.None, null,
            evidence => recorded = evidence);

        Assert.True(entered);
        Assert.NotNull(recorded);
        Assert.Equal("mtk", recorded.Protocol);
        Assert.Equal("xflash-plan-test", recorded.Phase);
        Assert.Equal(CommandOutcomeKind.Completed, recorded.Outcome);
        Assert.True(recorded.ElapsedMs >= 0);
    }

    [Fact]
    public async Task RunBoundedExchangeAsync_CallerCancelled_RecordsCancelledAndRethrows()
    {
        using var source = new CancellationTokenSource();
        source.Cancel();
        ProtocolEvidence? recorded = null;
        var observedCancellation = false;

        await Assert.ThrowsAsync<OperationCanceledException>(() => MtkFlashPlanCrossCutting.RunBoundedExchangeAsync(
            "legacy-plan-test", 1000,
            token =>
            {
                observedCancellation = token.IsCancellationRequested;
                return Task.CompletedTask;
            },
            source.Token, null,
            evidence => recorded = evidence));

        Assert.True(observedCancellation);
        Assert.NotNull(recorded);
        Assert.Equal(CommandOutcomeKind.Cancelled, recorded.Outcome);
    }

    [Fact]
    public async Task RunBoundedExchangeAsync_DeadlineExpired_RecordsTimeoutAndInvokesExpiryHook()
    {
        ProtocolEvidence? recorded = null;
        var expired = false;

        await Assert.ThrowsAsync<TimeoutException>(() => MtkFlashPlanCrossCutting.RunBoundedExchangeAsync(
            "xml-plan-test", 1,
            async token =>
            {
                await Task.Delay(Timeout.InfiniteTimeSpan, token);
            },
            CancellationToken.None, () => expired = true,
            evidence => recorded = evidence));

        Assert.True(expired);
        Assert.NotNull(recorded);
        Assert.Equal(CommandOutcomeKind.Timeout, recorded.Outcome);
        Assert.Equal("xml-plan-test", recorded.Phase);
    }

    [Fact]
    public async Task RunBoundedExchangeAsync_ExchangeFailed_RecordsRejectedWithBoundedDetail()
    {
        ProtocolEvidence? recorded = null;
        var failure = new InvalidDataException(new string('x', 2000));

        await Assert.ThrowsAsync<InvalidDataException>(() => MtkFlashPlanCrossCutting.RunBoundedExchangeAsync(
            "legacy-plan-test", 1000,
            _ => Task.FromException(failure),
            CancellationToken.None, null,
            evidence => recorded = evidence));

        Assert.NotNull(recorded);
        Assert.Equal(CommandOutcomeKind.Rejected, recorded.Outcome);
        Assert.NotNull(recorded.Detail);
        Assert.True(recorded.Detail.Length <= 256);
        Assert.Contains("[truncated]", recorded.Detail, StringComparison.Ordinal);
    }

    [Fact]
    public void ValidateEraseTimeout_OutsideSupportedRange_Throws()
    {
        Assert.Throws<ArgumentOutOfRangeException>(() => MtkFlashPlanCrossCutting.ValidateEraseTimeout(0));
        Assert.Throws<ArgumentOutOfRangeException>(() =>
            MtkFlashPlanCrossCutting.ValidateEraseTimeout(MtkFlashPlanCrossCutting.MaxEraseTimeoutMs + 1));
    }

    [Fact]
    public void OperationGate_TerminalEvidence_IsRecordedOnlyOnce()
    {
        var records = new List<ProtocolEvidence>();
        var recordedGate = new MtkFlashPlanOperationGate(CancellationToken.None,
            (phase, outcome, elapsedMs, detail) => records.Add(
                MtkFlashPlanCrossCutting.CreateEvidence(phase, outcome, elapsedMs, detail)));

        recordedGate.RecordTerminal("xflash-plan", CommandOutcomeKind.Completed);
        recordedGate.RecordTerminal("xflash-plan", CommandOutcomeKind.Rejected);

        var evidence = Assert.Single(records);
        Assert.Equal(CommandOutcomeKind.Completed, evidence.Outcome);
    }

    [Fact]
    public void OperationGate_CancelledToken_ThrowsIfCancelled()
    {
        using var source = new CancellationTokenSource();
        source.Cancel();
        var gate = MtkFlashPlanCrossCutting.CreateOperationGate(source.Token);

        Assert.Throws<OperationCanceledException>(() => gate.ThrowIfCancelled());
    }
}