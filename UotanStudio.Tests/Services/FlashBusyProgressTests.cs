using UotanStudio.Services.Flash;
using UotanStudio.ViewModels.Flash;
using Xunit;

namespace UotanStudio.Tests.Services;

/// <summary>
/// Verifies that the flash page's busy overlay shows a transfer speed from exact byte samples, including large
/// partitions whose integer percentage barely moves, and that queued rows never inherit stale transfer state.
/// <para>验证烧录页忙碌遮罩能从精确字节样本显示速度（包括整数百分比几乎不动的大分区），且排队行不会继承上一次
/// 操作的残留传输状态。</para>
/// </summary>
public sealed class FlashBusyProgressTests
{
    [Fact]
    public void UpdateBusyProgress_WithExactRowBytes_ShowsSpeedForLargePartition()
    {
        var clock = new ManualClock();
        var model = new FlashViewModel(FlashService.Default, clock: clock) { IsBusy = true };
        var row = new FlashPartitionEntry { Name = "userdata" };
        model.SetRowsQueued([row]);
        row.State = FlashRowState.Running;
        row.TransferBytes = 64L * 1024 * 1024 * 1024;
        row.TransferredBytes = 4 * 1024 * 1024;
        model.UpdateBusyProgress();

        clock.Advance(TimeSpan.FromSeconds(1));
        row.TransferredBytes = 8 * 1024 * 1024;
        model.UpdateBusyProgress();

        Assert.True(model.HasBusyStats);
        Assert.Contains("Speed", model.BusyStatsText, StringComparison.Ordinal);
        Assert.Contains("4 MB/s", model.BusyStatsText, StringComparison.Ordinal);
        Assert.Equal(0, row.Percent);
    }

    [Fact]
    public void UpdateBusyProgress_WithPercentOnly_StillDerivesSpeedFromFraction()
    {
        var clock = new ManualClock();
        var model = new FlashViewModel(FlashService.Default, clock: clock) { IsBusy = true };
        var row = new FlashPartitionEntry { Name = "boot" };
        model.SetRowsQueued([row]);
        row.State = FlashRowState.Running;
        row.TransferBytes = 10 * 1024 * 1024;
        row.Percent = 10;
        model.UpdateBusyProgress();

        clock.Advance(TimeSpan.FromSeconds(1));
        row.Percent = 20;
        model.UpdateBusyProgress();

        Assert.True(model.HasBusyStats);
        Assert.Contains("1 MB/s", model.BusyStatsText, StringComparison.Ordinal);
    }

    [Fact]
    public void SetRowsQueued_ClearsStaleTransferState_FromPreviousOperation()
    {
        var clock = new ManualClock();
        var model = new FlashViewModel(FlashService.Default, clock: clock) { IsBusy = true };
        var row = new FlashPartitionEntry
        {
            Name = "system",
            State = FlashRowState.Succeeded,
            Percent = 50,
            TransferBytes = 4096,
            TransferredBytes = 2048
        };

        model.SetRowsQueued([row]);

        Assert.Equal(FlashRowState.Queued, row.State);
        Assert.Equal(0, row.Percent);
        Assert.Equal(0, row.TransferBytes);
        Assert.Equal(0, row.TransferredBytes);

        row.State = FlashRowState.Running;
        row.TransferBytes = 1024;
        row.TransferredBytes = 512;
        row.Percent = 50;
        model.UpdateBusyProgress();

        Assert.True(model.HasBusyStats);
        Assert.Contains("512 B / 1 KB", model.BusyStatsText, StringComparison.Ordinal);
    }

    [Fact]
    public void ReportBusyTransfer_WithKnownTotal_ShowsProcessedAndTotalSizes()
    {
        var clock = new ManualClock();
        var model = new FlashViewModel(FlashService.Default, clock: clock) { IsBusy = true };

        model.ReportBusyTransfer(1024, 4096);

        Assert.True(model.HasBusyStats);
        Assert.Contains("1 KB", model.BusyStatsText, StringComparison.Ordinal);
        Assert.Contains("4 KB", model.BusyStatsText, StringComparison.Ordinal);
    }

    [Fact]
    public void ReportBusyTransfer_AfterAdvancingClock_ShowsSpeed()
    {
        var clock = new ManualClock();
        var model = new FlashViewModel(FlashService.Default, clock: clock) { IsBusy = true };

        model.ReportBusyTransfer(1024, 10 * 1024 * 1024);
        clock.Advance(TimeSpan.FromSeconds(1));
        model.ReportBusyTransfer(2 * 1024 * 1024, 10 * 1024 * 1024);

        Assert.True(model.HasBusyStats);
        Assert.Contains("2 MB/s", model.BusyStatsText, StringComparison.Ordinal);
    }

    [Fact]
    public void ResetBusyProgress_AfterAReport_ClearsTheStatistics()
    {
        var clock = new ManualClock();
        var model = new FlashViewModel(FlashService.Default, clock: clock) { IsBusy = true };
        model.ReportBusyTransfer(1024, 4096);

        model.ResetBusyProgress();

        Assert.False(model.HasBusyStats);
        Assert.Equal(string.Empty, model.BusyStatsText);
    }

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
}