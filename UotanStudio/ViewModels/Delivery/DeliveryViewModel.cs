using System.Collections.ObjectModel;
using System.ComponentModel;
using CommunityToolkit.Mvvm.ComponentModel;
using UotanStudio.Pipeline.Delivery;
using UotanStudio.Services;
using UotanStudio.Services.Delivery;
using UotanStudio.Services.Firmware;

namespace UotanStudio.ViewModels.Delivery;

/// <summary>A source-backed partition or a generated container in the delivery editor.</summary>
internal sealed partial class DeliveryImage : ObservableObject
{
    internal DeliveryImage(DeliveryFile file)
    {
        FilePath = file.SourcePath.Length == 0 ? null : file.SourcePath;
        FileName = file.FileName;
        PartitionName = file.Partition;
        GroupName = file.SourceGroup;
        SizeBytes = file.SourceLength;
        IsOptional = file.Optional;
        IsDefault = file.Default;
        Generated = file.Generated;
        IncludeInSuper = file.IncludeInSuper;
        Fastbootd = file.Fastbootd;
        IsAutoZero = file.AutoZero;
        SourceFormat = FilePath is null ? "generated" : DetectSourceFormat(FilePath);
    }

    private const int MaxSourceDisplayLength = 16;

    public string? FilePath { get; }
    public string GroupName { get; }
    public bool Generated { get; }
    public bool IsZeroSize => FilePath is null && !Generated && !IsAutoZero;
    internal IReadOnlySet<string>? SourceDynamicPartitions { get; set; }
    [ObservableProperty] private bool _showSuperChoice;
    public string Name => FileName.Length > 0 ? FileName : PartitionName;
    public string Description => Generated ? LanguageService.Instance.GetString("Delivery_PendingImage") :
        $"{FilePath ?? "0 B"} · {SourceFormat.ToUpperInvariant()} · {(IsReadOnly ? "read-only" : "read-write")}";
    public string SourceFormat { get; }
    public bool IsReadOnly => !string.Equals(SourceFormat, "ext4", StringComparison.OrdinalIgnoreCase);
    public string SourceDisplay => IsAutoZero
        ? LanguageService.Instance.GetString("Delivery_AutoAdded")
        : string.IsNullOrEmpty(GroupName) ? string.Empty : TruncateMiddle(GroupName, MaxSourceDisplayLength);
    public string SourceToolTip => IsAutoZero
        ? LanguageService.Instance.GetString("Delivery_AutoAdded")
        : GroupName;
    public string DisplaySize => Generated ? LanguageService.Instance.GetString("Delivery_PendingImage") : SizeBytes is { } size ? ProgressMeter.FormatSize(size) : IsZeroSize ? "0 B" : "—";
    internal void RefreshLanguage()
    {
        OnPropertyChanged(nameof(Description));
        OnPropertyChanged(nameof(DisplaySize));
        OnPropertyChanged(nameof(SourceDisplay));
        OnPropertyChanged(nameof(SourceToolTip));
    }

    private static string TruncateMiddle(string value, int maxLength)
    {
        if (value.Length <= maxLength) return value;
        var keep = maxLength - 1;
        var head = (keep + 1) / 2;
        var tail = keep / 2;
        return string.Concat(value.AsSpan(0, head), "…", value.AsSpan(value.Length - tail));
    }

    /// <summary>
    /// Probes the source format and returns its established label: entries are still persisted and shown
    /// <para>探测源镜像格式并取既有标签：条目仍按标签持久化与显示，格式判定来自
    /// <see cref="ImageInputService.ProbeFormat"/>。</para>
    /// by label, while the decision itself comes from <see cref="ImageInputService.ProbeFormat"/>.</summary>
    internal static string DetectSourceFormat(string path)
    {
        try { return ImageInputService.GetFormatLabel(ImageInputService.ProbeFormat(path)); }
        catch { return ImageInputService.GetFormatLabel(ImageFormatKind.Unknown); }
    }
    [ObservableProperty, NotifyPropertyChangedFor(nameof(Name))] private string _fileName = "";
    [ObservableProperty, NotifyPropertyChangedFor(nameof(Name))] private string _partitionName = "";

    internal string PreviousPartitionName { get; private set; } = "";
    partial void OnPartitionNameChanging(string value) => PreviousPartitionName = PartitionName;
    [ObservableProperty] private bool _isOptional;
    [ObservableProperty] private bool _isDefault;
    [ObservableProperty] private bool _fastbootd;
    [ObservableProperty] private bool _includeInSuper;
    [ObservableProperty, NotifyPropertyChangedFor(nameof(Name)), NotifyPropertyChangedFor(nameof(Description)),
     NotifyPropertyChangedFor(nameof(SourceDisplay)), NotifyPropertyChangedFor(nameof(SourceToolTip))]
    private bool _isAutoZero;
    [ObservableProperty, NotifyPropertyChangedFor(nameof(DisplaySize))] private long? _sizeBytes;

    internal DeliveryFile Snapshot() => new()
    {
        SourcePath = FilePath ?? "",
        FileName = FileName,
        Partition = PartitionName,
        SourceGroup = GroupName,
        SourceLength = SizeBytes,
        IncludeInSuper = IncludeInSuper,
        Optional = IsOptional,
        Default = IsDefault,
        Generated = Generated,
        Fastbootd = Fastbootd,
        AutoZero = IsAutoZero
    };
}

/// <summary>Owns delivery membership and stage transitions, independent of visual enabled states.</summary>
internal sealed partial class DeliveryViewModel : ObservableObject
{
    internal ObservableCollection<DeliveryImage> Container { get; } = [];
    internal ObservableCollection<DeliveryImage> Output { get; } = [];
    private HashSet<string> _previousSelection = new(PathComparer);
    private readonly Dictionary<string, DeliveryImage> _known = new(PathComparer);
    private bool _updating;

    internal bool AutoZeroPartitionsRestoreGuard { get; set; }
    [ObservableProperty] private bool _packSuper;
    [ObservableProperty] private bool _packPayload;
    [ObservableProperty] private bool _organizeDirectory = true;
    [ObservableProperty] private bool _confirmed;
    [ObservableProperty] private bool _isRunning;
    [ObservableProperty] private double _progress;
    [ObservableProperty] private string _status = "";
    [ObservableProperty] private bool _autoZero;

    partial void OnAutoZeroChanged(bool value)
    {

        if (AutoZeroPartitionsRestoreGuard)
        {
            AutoZeroPartitionsRestoreGuard = false;
            RefreshAutoZero();
            return;
        }
        if (Container.Count == 0 && !Confirmed)
        {
            RefreshAutoZero();
            return;
        }
        Confirmed = false;
        ClearImages();
        RefreshAutoZero();
        Changed?.Invoke(this, EventArgs.Empty);
    }
    internal event EventHandler? Changed;
    internal bool EditingContainer => (PackSuper || PackPayload) && !Confirmed;
    internal static StringComparer PathComparer => OperatingSystem.IsWindows() ? StringComparer.OrdinalIgnoreCase : StringComparer.Ordinal;

    internal DeliveryViewModel()
    {
        Container.CollectionChanged += (_, _) => Changed?.Invoke(this, EventArgs.Empty);
        Output.CollectionChanged += (_, _) => Changed?.Invoke(this, EventArgs.Empty);
    }

    internal bool SetMode(bool directory, bool super, bool payload = false)
    {
        var changed = PackSuper != super || PackPayload != payload || OrganizeDirectory != directory;
        if (changed)
        {
            Confirmed = false;
            ClearImages();
        }
        PackSuper = super; PackPayload = payload;
        foreach (var item in Container) item.ShowSuperChoice = payload;
        OrganizeDirectory = directory;
        if (!Confirmed) foreach (var item in Output.Where(i => i.Generated).ToArray()) Output.Remove(item);
        Changed?.Invoke(this, EventArgs.Empty);
        return changed;
    }

    internal void SelectSources(IReadOnlyList<DeliveryFile> selected)
    {
        if (IsRunning) return;
        var paths = selected.Select(f => f.SourcePath).ToHashSet(PathComparer);
        var target = EditingContainer ? Container : Output;
        foreach (var path in _previousSelection.Except(paths, PathComparer).ToArray())
        {
            var row = target.FirstOrDefault(i => i.FilePath is { } p && PathComparer.Equals(p, path));
            if (row is not null) target.Remove(row);
        }
        foreach (var file in selected)
        {
            var existing = Container.Concat(Output).FirstOrDefault(i => i.FilePath is { } path && PathComparer.Equals(path, file.SourcePath));
            if (existing is not null)
            {
                if (existing.SizeBytes != file.SourceLength)
                {
                    existing.SizeBytes = file.SourceLength;
                    if (Container.Contains(existing)) Confirmed = false;
                }
                continue;
            }
            if (_previousSelection.Contains(file.SourcePath)) continue;
            if (!_known.TryGetValue(file.SourcePath, out var row))
            {
                row = Observe(new DeliveryImage(file));
                _known.Add(file.SourcePath, row);
            }
            row.SizeBytes = file.SourceLength;
            row.ShowSuperChoice = PackPayload;
            target.Add(row);
        }
        _previousSelection = paths;
        RefreshAutoZero();
        Changed?.Invoke(this, EventArgs.Empty);
    }

    internal void Confirm(DeliveryPlan plan)
    {
        if ((!PackSuper && !PackPayload) || Container.Count == 0) throw new InvalidDataException(LanguageService.Instance.GetString("Delivery_AddPartitionsFirst"));
        if (plan.PackPayload) DeliveryPayloadBuilder.Validate(plan);
        if (plan.PackSuper)
        {
            _ = DeliverySuperBuilder.ExpandPartitions([.. Container.Select(i => i.Snapshot())], plan.Super);

            if (!plan.Super.Empty) DeliverySuperCapacity.Validate([.. Container.Select(i => i.SizeBytes ?? 0)], plan.Super);
        }
        foreach (var row in Output.Where(i => i.Generated).ToArray()) Output.Remove(row);

        if (plan.PackSuper && plan.Super.Empty)
            Output.Insert(0, Observe(new DeliveryImage(new DeliveryFile
            {
                Generated = true,
                FileName = "super_empty.img",
                Partition = "super_empty"
            })));
        else
            Output.Insert(0, Observe(new DeliveryImage(new DeliveryFile
            {
                Generated = true,
                FileName = DeliveryOutputService.ContainerFileName(plan),
                Partition = plan.PackPayload ? "payload" : "super"
            })));
        Confirmed = true;
        Changed?.Invoke(this, EventArgs.Empty);
    }

    internal void ReturnToContainer()
    {
        Confirmed = false;
        Changed?.Invoke(this, EventArgs.Empty);
    }

    internal void AddZero(string partition)
    {
        if (!DeliveryValidation.IsPartition(partition) || Container.Any(i => i.PartitionName == partition))
            throw new InvalidDataException(LanguageService.Instance.GetString("Delivery_InvalidPartition"));
        Container.Add(Observe(new DeliveryImage(new DeliveryFile { Partition = partition, SourceLength = 0 })));
    }

    internal static bool HasSlotSuffix(string partitionName) =>
        partitionName.Length > 2
        && (partitionName.EndsWith("_a", StringComparison.Ordinal) || partitionName.EndsWith("_b", StringComparison.Ordinal));

    /// <summary>
    /// Strips <c>_a</c>/<c>_b</c> slot suffixes from the given Payload rows, automatically dropping
    /// a zero-size duplicate when one exists and returning any remaining duplicate partition names.
    /// <para>去除指定 Payload 行分区名中的 <c>_a</c>/<c>_b</c> 槽位后缀；若出现重名则自动移除大小为 0 的一项，并返回其余重名分区名。</para>
    /// </summary>
    internal IReadOnlyList<string> StripPayloadSlotSuffixes(IReadOnlyList<DeliveryImage> targetRows)
    {
        var duplicates = new List<string>();
        foreach (var row in targetRows)
        {
            if (!Container.Contains(row) || !HasSlotSuffix(row.PartitionName)) continue;
            var stripped = row.PartitionName[..^2];
            if (!DeliveryValidation.IsPartition(stripped, PackPayload)) continue;

            var existing = Container.FirstOrDefault(i => !ReferenceEquals(i, row) && i.PartitionName == stripped);
            if (existing is not null)
            {
                if (row.SizeBytes == 0)
                {
                    Remove(row);
                    continue;
                }
                if (existing.SizeBytes == 0)
                {
                    Remove(existing);
                }
                else if (!duplicates.Contains(stripped, StringComparer.Ordinal))
                {
                    duplicates.Add(stripped);
                }
            }

            _updating = true;
            try
            {
                row.PartitionName = stripped;
                if (row.SourceDynamicPartitions is { } partitions)
                    row.Fastbootd = DeliveryDynamicPartitions.Contains(partitions, stripped);
            }
            finally { _updating = false; }
        }
        Changed?.Invoke(this, EventArgs.Empty);
        return duplicates;
    }

    internal void Remove(DeliveryImage image)
    {
        Container.Remove(image);
        Output.Remove(image);
        if (image.FilePath is { } path) _previousSelection.Remove(path);
        RefreshAutoZero();
        Changed?.Invoke(this, EventArgs.Empty);
    }

    /// <summary><para>按自动零分区开关物化 VAB B 槽伴随条目；关闭时移除自动生成条目，文件驱动的 0 字节 _b 行派生只读状态。</para>
    /// Materializes VAB B-slot zero-size companions per the auto-zero toggle; removes generated rows when off and derives read-only state for file-backed empty _b rows.</summary>
    internal void RefreshAutoZero()
    {
        if (IsRunning) return;
        if (PackPayload) return;
        var autoZero = AutoZero;
        foreach (var row in Container.Where(i => i.IsAutoZero && i.FilePath is null).ToArray()) Container.Remove(row);

        if (autoZero && PackSuper)
            foreach (var row in Container.Where(i => i.FilePath is not null && !i.PartitionName.EndsWith("_a", StringComparison.Ordinal) && !i.PartitionName.EndsWith("_b", StringComparison.Ordinal)).ToArray())
            {
                var target = row.PartitionName + "_a";
                if (Container.Any(i => i.PartitionName == target)) continue;
                _updating = true;
                try { row.PartitionName = target; }
                finally { _updating = false; }
            }
        if (autoZero)
            foreach (var source in Container.Where(i => i.PartitionName.EndsWith("_a", StringComparison.Ordinal)).ToArray())
            {
                var name = source.PartitionName[..^2] + "_b";
                if (Container.Any(i => i.PartitionName == name)) continue;
                Container.Insert(Math.Min(Container.IndexOf(source) + 1, Container.Count),
                    Observe(new DeliveryImage(new DeliveryFile { Partition = name, SourceLength = 0, AutoZero = true })));
            }
        foreach (var row in Container.Where(i => i.FilePath is not null && i.PartitionName.EndsWith("_b", StringComparison.Ordinal)))
            row.IsAutoZero = autoZero && row.SizeBytes == 0;
        Changed?.Invoke(this, EventArgs.Empty);
    }

    internal void Reset(DeliveryPlan? plan = null)
    {
        ResetProgressStatistics();
        ClearImages();
        if (plan is not null)
        {
            foreach (var file in plan.Container) Container.Add(Observe(new DeliveryImage(file)));
            foreach (var file in plan.Files) Output.Add(Observe(new DeliveryImage(file.Generated && (file.Partition == "payload" || file.Partition == "super")
                ? file with { FileName = DeliveryOutputService.ContainerFileName(plan) } : file)));
            foreach (var item in Container.Concat(Output).Where(i => i.FilePath is not null)) _known.TryAdd(item.FilePath!, item);
            PackSuper = plan.PackSuper; PackPayload = plan.PackPayload;
            foreach (var item in Container) item.ShowSuperChoice = PackPayload;
            OrganizeDirectory = plan.OrganizeDirectory; Confirmed = plan.ContainerConfirmed && !plan.IsSuperEmptyOnly;

            AutoZeroPartitionsRestoreGuard = true;
            AutoZero = plan.Super.AutoZero;
        }
        else
        {
            PackPayload = false; PackSuper = false; OrganizeDirectory = true; Confirmed = false;

            AutoZeroPartitionsRestoreGuard = true;
            AutoZero = false;
        }
        if (plan is not null) RefreshAutoZero();
        Status = ""; Progress = 0;
        Changed?.Invoke(this, EventArgs.Empty);
    }

    private void ClearImages()
    {
        foreach (var item in _known.Values.Concat(Container).Concat(Output).Distinct()) item.PropertyChanged -= OnItemChanged;
        _known.Clear();
        _previousSelection.Clear();
        Container.Clear(); Output.Clear();
    }

    private DeliveryImage Observe(DeliveryImage image) { image.PropertyChanged += OnItemChanged; return image; }
    internal void ApplySourcePartitions(string sourcePath, IReadOnlySet<string>? partitions)
    {
        foreach (var row in Container.Concat(Output).Where(row => row.FilePath is { } path && PathComparer.Equals(path, sourcePath)))
        {
            row.SourceDynamicPartitions = partitions;
            if (partitions is not null) row.Fastbootd = DeliveryDynamicPartitions.Contains(partitions, row.PartitionName);
        }
    }

    private void OnItemChanged(object? sender, PropertyChangedEventArgs e)
    {
        if (_updating) return;
        if (e.PropertyName == nameof(DeliveryImage.PartitionName))
        {
            if (sender is DeliveryImage { SourceDynamicPartitions: { } partitions } changed)
                changed.Fastbootd = DeliveryDynamicPartitions.Contains(partitions, changed.PartitionName);

            if (sender is DeliveryImage changedRow && changedRow.PartitionName != changedRow.PreviousPartitionName
                && (!DeliveryValidation.IsPartition(changedRow.PartitionName, PackPayload)
                    || Container.Concat(Output).Any(i => i != changedRow && i.PartitionName == changedRow.PartitionName
                        && !(Output.Contains(i) && Output.Contains(changedRow)
                            && DeliveryPackageBuilder.SameDatSet(i.FileName, changedRow.FileName)))))
            {
                _updating = true;
                try
                {
                    changedRow.PartitionName = changedRow.PreviousPartitionName;
                    Status = LanguageService.Instance.GetString("Delivery_InvalidPartition");
                }
                finally { _updating = false; }
            }
            RefreshAutoZero();
        }
        if (sender is DeliveryImage { IsDefault: true } row && e.PropertyName == nameof(DeliveryImage.IsDefault))
        {
            _updating = true;
            try
            {
                foreach (var other in Output.Where(i => i != row && i.PartitionName == row.PartitionName
                && !DeliveryPackageBuilder.SameDatSet(i.FileName, row.FileName))) other.IsDefault = false;
            }
            finally { _updating = false; }
        }
        Changed?.Invoke(this, EventArgs.Empty);
    }
}