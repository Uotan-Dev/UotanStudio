using UotanStudio.Pipeline.Delivery;
using UotanStudio.ViewModels.Delivery;
using Xunit;

namespace UotanStudio.Tests.Delivery;

public sealed class DeliveryInteractionTests : IDisposable
{
    private readonly string _root = Path.Combine(Path.GetTempPath(), "delivery-interaction-" + Guid.NewGuid().ToString("N"));
    public DeliveryInteractionTests() => Directory.CreateDirectory(_root);
    public void Dispose() => Directory.Delete(_root, true);

    [Theory]
    [InlineData("first\nsecond")]
    [InlineData("first\rsecond")]
    [InlineData("first\u2028second")]
    [InlineData("first\vsecond")]
    [InlineData("first\fsecond")]
    [InlineData("first\u0085second")]
    [InlineData("first\u2029second")]
    public void Status_Multiline_RoutesToNoticeWithoutInlineText(string message)
    {
        var model = new DeliveryViewModel();
        var notices = new List<string>();
        model.NoticeRequested += (_, value) => notices.Add(value);

        model.Status = message;

        Assert.Equal(message, Assert.Single(notices));
        Assert.Empty(model.ProgressText);
    }

    [Fact]
    public void ReportProgress_SparseDiagnostic_UsesLocalizedStageWithoutEnglishDetail()
    {
        var model = new DeliveryViewModel();

        model.ReportProgress(new DeliveryProgress(99, "Converting Sparse", Stage: "Delivery_ProgressSparse",
            Detail: "RAW 100 MiB → Sparse 10 MiB (saved 90%)"));

        Assert.Equal(UotanStudio.Services.LanguageService.Instance.GetString("Delivery_ProgressSparse"), model.Status);
        Assert.Equal(99, model.Progress);
    }

    [Fact]
    public void ReportProgress_MultilineDetail_CanBeClearedByNoticeHandler()
    {
        var model = new DeliveryViewModel();
        var notices = new List<string>();
        model.NoticeRequested += (_, message) =>
        {
            notices.Add(message);
            model.Status = string.Empty;
        };

        model.ReportProgress(new DeliveryProgress(25, "Copying images", Stage: "Delivery_ProgressCopy", Detail: "first\nsecond"));

        Assert.Contains("first\nsecond", Assert.Single(notices));
        Assert.Empty(model.ProgressText);
        Assert.Equal(25, model.Progress);
    }
    [Fact]
    public void ProgressText_RunningWithStatistics_UsesOneLineWithoutPercentage()
    {
        var model = new DeliveryViewModel
        {
            IsRunning = true,
            Progress = 42,
            Status = "正在校验输出",
            ProgressStats = "12 MB/s · 剩余 00:30"
        };

        Assert.Equal("正在校验输出 · 12 MB/s · 剩余 00:30", model.ProgressText);
        Assert.DoesNotContain("%", model.ProgressText);
        Assert.Equal(42, model.Progress);
    }

    [Fact]
    public void ProgressStats_Changed_NotifiesCombinedProgressText()
    {
        var model = new DeliveryViewModel { Status = "Verifying output" };
        var changed = new List<string?>();
        model.PropertyChanged += (_, e) => changed.Add(e.PropertyName);

        model.ProgressStats = "12 MB/s";

        Assert.Contains(nameof(model.ProgressText), changed);
        Assert.Equal("Verifying output · 12 MB/s", model.ProgressText);
        model.ResetProgressStatistics();
        Assert.Equal("Verifying output", model.ProgressText);
    }

    [Theory]
    [InlineData("first\nsecond")]
    [InlineData("first\rsecond")]
    [InlineData("first\vsecond")]
    [InlineData("first\fsecond")]
    [InlineData("first\u0085second")]
    [InlineData("first\u2028second")]
    [InlineData("first\u2029second")]
    public void ProgressStats_Multiline_RoutesToNoticeWithoutInlineDetails(string message)
    {
        var model = new DeliveryViewModel { Status = "Verifying output" };
        var notices = new List<string>();
        model.NoticeRequested += (_, value) => notices.Add(value);

        model.ProgressStats = message;

        Assert.Equal(message, Assert.Single(notices));
        Assert.Equal("Verifying output", model.ProgressText);
    }
    private DeliveryFile Input(string name, int size = 8192)
    {
        var path = Path.Combine(_root, name + ".img");
        File.WriteAllBytes(path, Enumerable.Range(0, size).Select(i => (byte)(i * 37)).ToArray());
        return new() { SourcePath = path, FileName = name + ".img", Partition = name, SourceLength = size };
    }

    [Fact]
    public void DeselectRemovesRowFromBothLists()
    {
        var vm = new DeliveryViewModel();
        var boot = Input("boot");
        var vendor = Input("vendor");
        vm.SelectSources([boot, vendor]);
        Assert.Equal(2, vm.Output.Count);
        vm.SelectSources([boot]);
        Assert.Single(vm.Output);
        Assert.Equal("boot", vm.Output[0].PartitionName);

        vm.SetMode(true, super: true);
        Assert.True(vm.EditingContainer);
        var system = Input("system");
        vm.SelectSources([boot, system]);
        Assert.Contains(vm.Container, i => i.PartitionName == "system");
        vm.SelectSources([system]);
        Assert.DoesNotContain(vm.Container, i => i.PartitionName == "boot");
        Assert.Contains(vm.Container, i => i.PartitionName == "system");
    }

    [Fact]
    public void OutputRowsPreserveExplicitAlternativeSelection()
    {
        var vm = new DeliveryViewModel();
        var boot = Input("boot") with { Partition = "init_boot", Optional = true, Default = true };
        var alt = Input("boot_ksu") with { Partition = "init_boot", Optional = true };
        var system = Input("system");
        vm.SelectSources([boot]);
        Assert.True(vm.Output[0].IsOptional);
        vm.SelectSources([boot, alt]);
        var rows = vm.Output.Where(i => i.PartitionName == "init_boot").ToArray();
        Assert.Equal(2, rows.Length);
        Assert.All(rows, r => Assert.True(r.IsOptional));
        Assert.Equal(1, rows.Count(r => r.IsDefault));

        vm.SelectSources([system]);
        Assert.Contains(vm.Output, i => i.PartitionName == "system" && !i.IsOptional);
    }

    [Fact]
    public void VabSplitAddsZeroSizeCompanionOnce()
    {
        var wind = Input("wind");
        var options = new DeliverySuperOptions { AutoZero = true, DeviceType = "VAB" };
        var partitions = DeliverySuperBuilder.ExpandPartitions([wind], options);
        Assert.Equal(wind.SourcePath, Assert.Single(partitions, i => i.Partition == "wind_a").SourcePath);
        Assert.Empty(Assert.Single(partitions, i => i.Partition == "wind_b").SourcePath);
        var expanded = DeliverySuperBuilder.ExpandPartitions([.. partitions, Input("vendor")], options);
        Assert.Single(expanded, i => i.Partition == "wind_b");
        Assert.Contains(expanded, i => i.Partition == "vendor_a");
    }

    [Fact]
    public void ResetPlanMaterializesAutoZeroCompanions()
    {
        var vm = new DeliveryViewModel();
        var plan = new DeliveryPlan
        {
            OrganizeDirectory = true,
            PackSuper = true,
            Container = [Input("wind_a"), Input("vendor_a")],
            Super = new() { AutoZero = true, DeviceType = "VAB" }
        };
        vm.SetMode(true, super: true);
        vm.Reset(plan);
        Assert.True(vm.AutoZero);
        Assert.Contains(vm.Container, i => i.PartitionName == "wind_b" && i.SizeBytes == 0 && i.IsAutoZero);
        Assert.Contains(vm.Container, i => i.PartitionName == "vendor_b" && i.SizeBytes == 0 && i.IsAutoZero);
    }

    [Fact]
    public void AOnlyKeepsOriginalPartitionName()
    {
        var partitions = DeliverySuperBuilder.ExpandPartitions([Input("wind")], new() { AutoZero = false, DeviceType = "AOnly" });
        Assert.Equal("wind", Assert.Single(partitions).Partition);
    }

    [Fact]
    public void FindProjectsWithSettingsListsOnlyConfiguredProjects()
    {
        var with = Path.Combine(_root, "alpha");
        var without = Path.Combine(_root, "beta");
        Directory.CreateDirectory(Path.Combine(with, ".uotan"));
        Directory.CreateDirectory(without);
        File.WriteAllText(Path.Combine(with, ".uotan", "source-super.json"), "{}");
        var found = DeliverySourceSettings.FindProjectsWithSettings(_root);
        var names = found.Select(f => Path.GetFileName(f.ProjectRoot)).ToArray();
        Assert.Contains("alpha", names);
        Assert.DoesNotContain("beta", names);
        Assert.Empty(DeliverySourceSettings.FindProjectsWithSettings(Path.Combine(_root, "empty-missing")));
    }

    [Fact]
    public void EmptyBSourcePassesValidationOnlyWithAutoZero()
    {
        var empty = Input("my_bigball_b", 0);
        var plan = new DeliveryPlan
        {
            OrganizeDirectory = false,
            PackSuper = true,
            ContainerConfirmed = true,
            Container = [empty],
            Super = new() { AutoZero = true, DeviceType = "VAB", DeviceSize = 8 * 1024 * 1024 }
        };
        DeliveryValidation.Validate(plan, cancellationToken: TestContext.Current.CancellationToken);
        Assert.Throws<InvalidDataException>(() => DeliveryValidation.Validate(plan with { Super = plan.Super with { AutoZero = false } }, cancellationToken: TestContext.Current.CancellationToken));
        Assert.Throws<InvalidDataException>(() => DeliveryValidation.Validate(plan with { Container = [Input("my_bigball_a", 0)] }, cancellationToken: TestContext.Current.CancellationToken));
    }

    [Fact]
    public void AutoZeroMaterializesReadOnlyBSlotCompanion()
    {
        var vm = new DeliveryViewModel { AutoZero = true };
        vm.SetMode(true, super: true);
        vm.SelectSources([Input("my_bigball_a")]);
        var companion = Assert.Single(vm.Container, i => i.PartitionName == "my_bigball_b");
        Assert.True(companion.IsAutoZero);
        Assert.Null(companion.FilePath);
        Assert.Equal(0L, companion.SizeBytes);
        Assert.False(companion.IsZeroSize);
        Assert.Equal(2, vm.Container.Count);
    }

    [Fact]
    public void AutoZeroMatchesSelectedEmptyImageByFileName()
    {
        var vm = new DeliveryViewModel { AutoZero = true };
        vm.SetMode(true, super: true);
        var big = Input("my_bigball_a");
        var empty = Input("my_bigball_b", 0);
        vm.SelectSources([big, empty]);
        var row = Assert.Single(vm.Container, i => i.PartitionName == "my_bigball_b");
        Assert.Equal(empty.SourcePath, row.FilePath);
        Assert.True(row.IsAutoZero);
        Assert.Equal(2, vm.Container.Count);
        vm.SelectSources([big]);
        var generated = Assert.Single(vm.Container, i => i.PartitionName == "my_bigball_b");
        Assert.Null(generated.FilePath);
        Assert.True(generated.IsAutoZero);
    }

    [Fact]
    public void AutoZeroWithSuperRenamesSuffixlessRowsAndMaterializesCompanion()
    {
        var vm = new DeliveryViewModel { AutoZero = true };
        vm.SetMode(true, super: true);
        var odm = Input("odm");
        vm.SelectSources([odm]);
        var row = Assert.Single(vm.Container, i => i.PartitionName == "odm_a");
        Assert.Equal(odm.SourcePath, row.FilePath);
        var companion = Assert.Single(vm.Container, i => i.PartitionName == "odm_b");
        Assert.Null(companion.FilePath);
        Assert.Equal(0L, companion.SizeBytes);
        Assert.True(companion.IsAutoZero);
    }

    [Fact]
    public void AutoZeroWithSuperKeepsSuffixlessRowWhenTargetExists()
    {
        var vm = new DeliveryViewModel { AutoZero = true };
        vm.SetMode(true, super: true);
        var existingA = Input("odm_a");
        var odm = Input("odm");
        vm.SelectSources([existingA, odm]);
        var row = Assert.Single(vm.Container, i => i.PartitionName == "odm");
        Assert.Equal(odm.SourcePath, row.FilePath);
        Assert.Single(vm.Container, i => i.PartitionName == "odm_a");
        Assert.Single(vm.Container, i => i.PartitionName == "odm_b");
        Assert.Equal(3, vm.Container.Count);
    }

    [Theory]
    [InlineData(false, true)]
    [InlineData(true, false)]
    public void AutoZeroOrSuperOffLeavesSuffixlessRowsUntouched(bool autoZero, bool superPacked)
    {
        var vm = new DeliveryViewModel { AutoZero = autoZero };
        vm.SetMode(true, super: superPacked);
        var odm = Input("odm");
        vm.SelectSources([odm]);
        var target = vm.EditingContainer ? vm.Container : vm.Output;
        var row = Assert.Single(target, i => i.PartitionName == "odm");
        Assert.Equal(odm.SourcePath, row.FilePath);
        Assert.DoesNotContain(vm.Container.Concat(vm.Output), i => i.PartitionName == "odm_b");
    }

    [Fact]
    public void TogglingAutoZeroClearsTheCompositionList()
    {
        var vm = new DeliveryViewModel { AutoZero = true };
        vm.SetMode(true, super: true);
        var big = Input("my_bigball_a");
        var empty = Input("my_bigball_b", 0);
        vm.SelectSources([big, empty]);
        Assert.Contains(vm.Container, i => i.PartitionName == "my_bigball_a");
        vm.AutoZero = false;
        Assert.Empty(vm.Container);
        vm.AutoZero = true;
        Assert.Empty(vm.Container);
    }

    [Fact]
    public void PartitionNameEditRejectsInvalidAndDuplicateNames()
    {
        var vm = new DeliveryViewModel { AutoZero = false };
        vm.SetMode(true, super: true);
        var first = Input("boot");
        var second = Input("vendor");
        vm.SelectSources([first, second]);
        var vendorRow = Assert.Single(vm.Container, i => i.PartitionName == "vendor");
        vendorRow.PartitionName = "boot";
        Assert.Equal("vendor", vendorRow.PartitionName);
        Assert.Equal(UotanStudio.Services.LanguageService.Instance.GetString("Delivery_InvalidPartition"), vm.Status);
        Assert.NotEqual("Delivery_InvalidPartition", vm.Status);
        vendorRow.PartitionName = "bad name!";
        Assert.Equal("vendor", vendorRow.PartitionName);
        Assert.Equal(UotanStudio.Services.LanguageService.Instance.GetString("Delivery_InvalidPartition"), vm.Status);
        Assert.NotEqual("Delivery_InvalidPartition", vm.Status);
        vendorRow.PartitionName = "vendor_b";
        Assert.Equal("vendor_b", vendorRow.PartitionName);
        Assert.Equal(2, vm.Container.Count);
    }
}