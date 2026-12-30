using UotanStudio.Comm.Devices.Operations;
using UotanStudio.Comm.Protocols.Edl;
using UotanStudio.Services.Flash;
using UotanStudio.ViewModels.Flash;
using Xunit;

namespace UotanStudio.Tests.Views;

public sealed class FlashProgressTests
{
    [Fact]
    public void BusyProgress_ProgrammerUploadThenRunningRow_SwitchesToRowByteCounters()
    {
        var model = new FlashViewModel { IsBusy = true };
        var row = new FlashPartitionEntry { Name = "system" };
        model.SetRowsQueued([row]);
        row.TransferBytes = 1000;
        row.TransferredBytes = 200;
        row.Percent = 20;
        row.State = FlashRowState.Running;

        model.ReportBusyTransfer(500, 1000);
        Assert.True(model.HasBusyStats);
        Assert.Contains("500 B", model.BusyStatsText);

        model.UpdateBusyProgress();

        Assert.True(model.HasBusyStats);
        Assert.Contains("200 B", model.BusyStatsText);
        Assert.Contains("1000 B", model.BusyStatsText);
    }

    [Fact]
    public void BusyProgress_ManualTransferWithoutRunningRow_KeepsByteMeter()
    {
        var model = new FlashViewModel { IsBusy = true };
        model.ReportBusyTransfer(500, 1000);
        model.UpdateBusyProgress();
        Assert.Contains("500 B", model.BusyStatsText);

        model.ReportBusyTransfer(750, 1000);
        model.UpdateBusyProgress();
        Assert.Contains("750 B", model.BusyStatsText);
        Assert.Contains("1000 B", model.BusyStatsText);
    }

    [Fact]
    public void FlashProgress_OptionalByteCounters_AreExposed()
    {
        var progress = new FlashProgress("system", 50, "state", 512, 1024);
        Assert.Equal("system", progress.Partition);
        Assert.Equal(50, progress.Percent);
        Assert.Equal(512, progress.BytesCompleted);
        Assert.Equal(1024, progress.TotalBytes);

        var legacy = new FlashProgress(null, 0, "state");
        Assert.Null(legacy.BytesCompleted);
        Assert.Null(legacy.TotalBytes);
    }

    [Fact]
    public void EdlChunkProgress_VerificationFlag_DefaultsFalseAndIsInitSettable()
    {
        var program = new EdlProgramChunkProgress("system", "system.img", 0, 10, 100);
        Assert.False(program.IsVerification);
        var verify = program with { IsVerification = true };
        Assert.True(verify.IsVerification);
        Assert.Equal(10, verify.BytesWritten);
    }

    [Fact]
    public void EdlMaintenanceProgress_OptionalByteCounters_PreservePositionalValues()
    {
        var progress = new EdlMaintenanceProgress("lun0", 25, "reading")
        {
            BytesCompleted = 256,
            TotalBytes = 1024
        };
        Assert.Equal("lun0", progress.Partition);
        Assert.Equal(25, progress.Percent);
        Assert.Equal("reading", progress.Status);
        Assert.Equal(256, progress.BytesCompleted);
        Assert.Equal(1024, progress.TotalBytes);
    }

    [Fact]
    public async Task ProgressReportingStream_AsyncRead_ReportsCumulativeBytes()
    {
        using var inner = new MemoryStream([1, 2, 3, 4]);
        var reports = new List<long>();
        await using var stream = new ProgressReportingStream(inner, reports.Add);
        var buffer = new byte[2];
        Assert.Equal(2, await stream.ReadAsync(buffer, TestContext.Current.CancellationToken));
        Assert.Equal([2L], reports);
        Assert.Equal(2, await stream.ReadAsync(buffer, TestContext.Current.CancellationToken));
        Assert.Equal([2L, 4L], reports);
    }
}