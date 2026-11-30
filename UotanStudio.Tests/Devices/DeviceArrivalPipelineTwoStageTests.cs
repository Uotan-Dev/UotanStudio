using UotanStudio.Services.Devices;
using Xunit;

namespace UotanStudio.Tests.Devices;

public class DeviceArrivalPipelineTwoStageTests
{
    private sealed class ManualClock : TimeProvider
    {
        private long _timestamp;

        public override long TimestampFrequency => TimeSpan.TicksPerSecond;

        public override long GetTimestamp() => Interlocked.Read(ref _timestamp);

        public override DateTimeOffset GetUtcNow()
            => DateTimeOffset.UnixEpoch.AddTicks(Interlocked.Read(ref _timestamp));

        public override ITimer CreateTimer(TimerCallback callback, object? state, TimeSpan dueTime, TimeSpan period)
            => new InertTimer();

        public void Advance(TimeSpan delta) => Interlocked.Add(ref _timestamp, delta.Ticks);

        private sealed class InertTimer : ITimer
        {
            public bool Change(TimeSpan dueTime, TimeSpan period) => true;

            public void Dispose()
            {
            }

            public ValueTask DisposeAsync() => ValueTask.CompletedTask;
        }
    }

    [Fact]
    public void Budget_HandshakeIs500MsWithSmallerWorkSlice()
    {
        Assert.Equal(TimeSpan.FromMilliseconds(500), DeviceArrivalPipeline.HandshakeBudget);
        Assert.Equal(TimeSpan.FromMilliseconds(400), DeviceArrivalPipeline.HandshakeWorkSlice);
        Assert.True(DeviceArrivalPipeline.HandshakeWorkSlice < DeviceArrivalPipeline.HandshakeBudget);
        Assert.True(DeviceArrivalPipeline.OperationBudget > DeviceArrivalPipeline.HandshakeBudget);
    }

    [Fact]
    public async Task Submit_StaleObservedEvent_ReportsOverBudgetWithoutStartingHandshake()
    {
        var clock = new ManualClock();
        var handshakeCalls = 0;
        using var pipeline = new DeviceArrivalPipeline(_ =>
        {
            Interlocked.Increment(ref handshakeCalls);
            return new DeviceArrivalWork(_ => Task.CompletedTask);
        }, timeProvider: clock);
        var observed = clock.GetTimestamp();
        clock.Advance(TimeSpan.FromMilliseconds(700));

        var result = await pipeline.Submit(new DeviceArrival("stale", DeviceProtocolKind.Mtk, 1, true,
            ObservedTimestamp: observed));

        Assert.Equal(0, Volatile.Read(ref handshakeCalls));
        Assert.Equal(ArrivalStageState.OverBudget, result.HandshakeState);
        Assert.False(result.HandshakeCompleted);
        Assert.Contains("budget exhausted", result.OverLimitReason, StringComparison.Ordinal);
        Assert.True(result.HandshakeMilliseconds >= 500);
    }

    [Fact]
    public async Task Submit_ObservedBeforeSubmit_MeasuresFromEventTimestamp()
    {
        var clock = new ManualClock();
        var observed = clock.GetTimestamp();
        clock.Advance(TimeSpan.FromMilliseconds(120));
        using var pipeline = new DeviceArrivalPipeline(_ => new DeviceArrivalWork(token =>
        {
            clock.Advance(TimeSpan.FromMilliseconds(80));
            return Task.CompletedTask;
        }), timeProvider: clock);

        var result = await pipeline.Submit(new DeviceArrival("measured", DeviceProtocolKind.Mtk, 1, true,
            ObservedTimestamp: observed));

        Assert.Equal(ArrivalStageState.Ready, result.HandshakeState);
        Assert.Equal(200, result.HandshakeMilliseconds);
        Assert.Equal(string.Empty, result.OverLimitReason);
    }

    [Fact]
    public async Task Submit_HandshakeOverrunsBudget_ReportsMeasuredOverLimit()
    {
        var clock = new ManualClock();
        using var pipeline = new DeviceArrivalPipeline(_ => new DeviceArrivalWork(token =>
        {
            clock.Advance(TimeSpan.FromMilliseconds(520));
            return Task.CompletedTask;
        }), timeProvider: clock);

        var result = await pipeline.Submit(new DeviceArrival("slow", DeviceProtocolKind.Edl, 1, true));

        Assert.Equal(ArrivalStageState.OverBudget, result.HandshakeState);
        Assert.False(result.HandshakeCompleted);
        Assert.True(result.HandshakeMilliseconds > 500);
        Assert.Contains("hard budget", result.OverLimitReason, StringComparison.Ordinal);
    }

    [Fact]
    public async Task Submit_WorkSliceCancellation_ReportsMeasuredOverLimit()
    {
        var clock = new ManualClock();
        using var pipeline = new DeviceArrivalPipeline(_ => new DeviceArrivalWork(_ =>
        {
            clock.Advance(TimeSpan.FromMilliseconds(410));
            return Task.FromException(new OperationCanceledException());
        }), timeProvider: clock);

        var result = await pipeline.Submit(new DeviceArrival("cancelled", DeviceProtocolKind.Mtk, 1, true));

        Assert.Equal(ArrivalStageState.OverBudget, result.HandshakeState);
        Assert.Contains("work slice expired", result.OverLimitReason, StringComparison.Ordinal);
    }

    [Fact]
    public async Task Submit_OperationReady_CompletesDetachedAndReportsSeparately()
    {
        var operationStarted = new TaskCompletionSource(TaskCreationOptions.RunContinuationsAsynchronously);
        var releaseOperation = new TaskCompletionSource(TaskCreationOptions.RunContinuationsAsynchronously);
        var handshakeResults = new List<DeviceArrivalResult>();
        var operationResults = new List<DeviceArrivalResult>();
        using var pipeline = new DeviceArrivalPipeline(
            _ => new DeviceArrivalWork(
                _ => Task.CompletedTask,
                async token =>
                {
                    operationStarted.TrySetResult();
                    await releaseOperation.Task.WaitAsync(token);
                }),
            result =>
            {
                lock (handshakeResults)
                {
                    handshakeResults.Add(result);
                }

                return Task.CompletedTask;
            },
            null,
            result =>
            {
                lock (operationResults)
                {
                    operationResults.Add(result);
                }

                return Task.CompletedTask;
            });

        var handshake = await pipeline.Submit(new DeviceArrival("two-stage", DeviceProtocolKind.Edl, 1, true));
        await operationStarted.Task.WaitAsync(TestContext.Current.CancellationToken);

        Assert.Equal(ArrivalStageState.Ready, handshake.HandshakeState);
        Assert.Equal(ArrivalStageState.Pending, handshake.OperationState);
        Assert.Single(handshakeResults);
        Assert.Empty(operationResults);

        releaseOperation.TrySetResult();
        await WaitUntilAsync(() => operationResults.Count == 1);

        var operation = operationResults[0];
        Assert.Equal(ArrivalStageState.Ready, operation.OperationState);
        Assert.True(operation.DetailsCompleted);
        Assert.Equal(handshake.HandshakeState, operation.HandshakeState);
        Assert.Equal(handshake.ProfileId, operation.ProfileId);
    }

    [Fact]
    public async Task Submit_DisposeCancelsOperationStage_ReportsCancelled()
    {
        DeviceArrivalResult? operationResult = null;
        var operationStarted = new TaskCompletionSource(TaskCreationOptions.RunContinuationsAsynchronously);
        using var pipeline = new DeviceArrivalPipeline(
            _ => new DeviceArrivalWork(
                _ => Task.CompletedTask,
                async token =>
                {
                    operationStarted.TrySetResult();
                    await Task.Delay(Timeout.InfiniteTimeSpan, token);
                }),
            null,
            null,
            result =>
            {
                operationResult = result;
                return Task.CompletedTask;
            });

        _ = await pipeline.Submit(new DeviceArrival("op-timeout", DeviceProtocolKind.Mtk, 1, true));
        await operationStarted.Task.WaitAsync(TestContext.Current.CancellationToken);

        pipeline.Dispose();
        await WaitUntilAsync(() => operationResult is not null);

        Assert.Equal(ArrivalStageState.Ready, operationResult!.HandshakeState);
        Assert.Equal(ArrivalStageState.Cancelled, operationResult.OperationState);
    }

    [Fact]
    public async Task Submit_HigherQualitySignal_PreemptsHandshakeAndKeepsDedup()
    {
        var firstStarted = new TaskCompletionSource(TaskCreationOptions.RunContinuationsAsynchronously);
        var secondStarted = new TaskCompletionSource(TaskCreationOptions.RunContinuationsAsynchronously);
        using var pipeline = new DeviceArrivalPipeline(_ =>
        {
            if (!firstStarted.Task.IsCompleted)
            {
                return new DeviceArrivalWork(async token =>
                {
                    firstStarted.TrySetResult();
                    await Task.Delay(Timeout.InfiniteTimeSpan, token);
                });
            }

            return new DeviceArrivalWork(_ =>
            {
                secondStarted.TrySetResult();
                return Task.CompletedTask;
            });
        });

        var first = pipeline.Submit(new DeviceArrival("dedup", DeviceProtocolKind.Mtk, 1, true));
        await firstStarted.Task.WaitAsync(TestContext.Current.CancellationToken);
        var duplicate = pipeline.Submit(new DeviceArrival("dedup", DeviceProtocolKind.Mtk, 1, true));
        Assert.Same(first, duplicate);

        var second = pipeline.Submit(new DeviceArrival("dedup", DeviceProtocolKind.Mtk, 3, true));
        await secondStarted.Task.WaitAsync(TestContext.Current.CancellationToken);

        var firstResult = await first;
        Assert.Equal(ArrivalStageState.Cancelled, firstResult.HandshakeState);
        Assert.Contains("superseded", firstResult.Reason, StringComparison.Ordinal);
        Assert.Equal(ArrivalStageState.Ready, (await second).HandshakeState);
    }

    [Fact]
    public void Profiles_MinimalEvidenceIsReadyAndNearMissIsNot()
    {
        var cases = new (IProtocolHandshakeProfile Profile, ProtocolHandshakeEvidence Ready,
            ProtocolHandshakeEvidence NearMiss)[]
        {
            (ProtocolHandshakeProfiles.AdbDirect,
                new ProtocolHandshakeEvidence(CnxnCompleted: true, IdentitySignatures: 1, PeerReady: true),
                new ProtocolHandshakeEvidence(CnxnCompleted: true, IdentitySignatures: 2, PeerReady: true)),
            (ProtocolHandshakeProfiles.AdbServer,
                new ProtocolHandshakeEvidence(TransportOkay: true),
                new ProtocolHandshakeEvidence(TransportOkay: false)),
            (ProtocolHandshakeProfiles.HdcDirect,
                new ProtocolHandshakeEvidence(HdcState4: true, ChannelClose: true),
                new ProtocolHandshakeEvidence(HdcState4: true, ChannelClose: false)),
            (ProtocolHandshakeProfiles.HdcServer,
                new ProtocolHandshakeEvidence(ValidGreeting: true),
                new ProtocolHandshakeEvidence(ValidGreeting: false)),
            (ProtocolHandshakeProfiles.Edl,
                new ProtocolHandshakeEvidence(Classified: true, LeaseHeld: true, CachedHello: true),
                new ProtocolHandshakeEvidence(Classified: true, LeaseHeld: true, CachedHello: false)),
            (ProtocolHandshakeProfiles.MtkVcom,
                new ProtocolHandshakeEvidence(PortExclusive: true, InverseSync: true),
                new ProtocolHandshakeEvidence(PortExclusive: true, InverseSync: false)),
            (ProtocolHandshakeProfiles.UnisocCom,
                new ProtocolHandshakeEvidence(StageKnown: true, FirstPacketAck: true),
                new ProtocolHandshakeEvidence(StageKnown: true, FirstPacketAck: false)),
            (ProtocolHandshakeProfiles.Rkdl,
                new ProtocolHandshakeEvidence(Classified: true, PidBcdUsbResolved: true),
                new ProtocolHandshakeEvidence(Classified: true, PidBcdUsbResolved: false)),
        };

        foreach (var (profile, ready, nearMiss) in cases)
        {
            Assert.True(profile.IsMinimallyReady(ready), profile.ProfileId);
            Assert.False(profile.IsMinimallyReady(nearMiss), profile.ProfileId);
        }

        var fastboot = ProtocolHandshakeProfiles.Fastboot;
        Assert.True(fastboot.IsMinimallyReady(new ProtocolHandshakeEvidence(InterfaceClaimed: true)));
        Assert.True(fastboot.IsMinimallyReady(new ProtocolHandshakeEvidence(Fb01Observed: true)));
        Assert.True(fastboot.IsMinimallyReady(new ProtocolHandshakeEvidence(UdpInit: true)));
        Assert.False(fastboot.IsMinimallyReady(new ProtocolHandshakeEvidence()));
    }

    [Fact]
    public void Profiles_DeferHeavyWorkToOperationReady()
    {
        foreach (var profile in ProtocolHandshakeProfiles.All)
        {
            Assert.Contains(profile.DeferredOperations, item => string.Equals(item, "key generation", StringComparison.Ordinal));
            Assert.Contains(profile.DeferredOperations, item => string.Equals(item, "authorization prompt", StringComparison.Ordinal));
            Assert.Contains(profile.DeferredOperations, item => string.Equals(item, "re-enumeration", StringComparison.Ordinal));
        }

        Assert.Contains(ProtocolHandshakeProfiles.Edl.DeferredOperations, item => string.Equals(item, "FDL1", StringComparison.Ordinal));
        Assert.Contains(ProtocolHandshakeProfiles.UnisocCom.DeferredOperations, item => string.Equals(item, "FDL2", StringComparison.Ordinal));
        Assert.Contains(ProtocolHandshakeProfiles.MtkVcom.DeferredOperations, item => string.Equals(item, "identity query", StringComparison.Ordinal));
    }

    [Fact]
    public void Resolve_MapsAllSevenProtocolFamilies()
    {
        Assert.Same(ProtocolHandshakeProfiles.AdbDirect,
            ProtocolHandshakeProfiles.Resolve(DeviceProtocolKind.Adb, HandshakeRoute.Direct));
        Assert.Same(ProtocolHandshakeProfiles.AdbServer,
            ProtocolHandshakeProfiles.Resolve(DeviceProtocolKind.Adb, HandshakeRoute.Server));
        Assert.Same(ProtocolHandshakeProfiles.HdcDirect,
            ProtocolHandshakeProfiles.Resolve(DeviceProtocolKind.Hdc, HandshakeRoute.Direct));
        Assert.Same(ProtocolHandshakeProfiles.HdcServer,
            ProtocolHandshakeProfiles.Resolve(DeviceProtocolKind.Hdc, HandshakeRoute.Server));
        Assert.Same(ProtocolHandshakeProfiles.Edl,
            ProtocolHandshakeProfiles.Resolve(DeviceProtocolKind.Edl, HandshakeRoute.Direct));
        Assert.Same(ProtocolHandshakeProfiles.MtkVcom,
            ProtocolHandshakeProfiles.Resolve(DeviceProtocolKind.Mtk, HandshakeRoute.Direct));
        Assert.Same(ProtocolHandshakeProfiles.UnisocCom,
            ProtocolHandshakeProfiles.Resolve(DeviceProtocolKind.Unisoc, HandshakeRoute.Direct));
        Assert.Same(ProtocolHandshakeProfiles.Rkdl,
            ProtocolHandshakeProfiles.Resolve(DeviceProtocolKind.Rkdl, HandshakeRoute.Direct));
        Assert.Same(ProtocolHandshakeProfiles.Fastboot,
            ProtocolHandshakeProfiles.Resolve(DeviceProtocolKind.Fastboot, HandshakeRoute.Direct));
        Assert.Null(ProtocolHandshakeProfiles.Resolve(DeviceProtocolKind.Sunxi, HandshakeRoute.Direct));
    }

    private static async Task WaitUntilAsync(Func<bool> predicate)
    {
        using var timeout = CancellationTokenSource.CreateLinkedTokenSource(TestContext.Current.CancellationToken);
        timeout.CancelAfter(TimeSpan.FromSeconds(5));
        while (!predicate())
        {
            await Task.Delay(10, timeout.Token);
        }
    }
}