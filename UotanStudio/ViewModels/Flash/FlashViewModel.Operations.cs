using System.Buffers.Binary;
using System.ComponentModel;
using System.Globalization;
using System.Text;
using System.Text.RegularExpressions;
using Avalonia.Controls;
using Avalonia.Interactivity;
using Avalonia.Platform.Storage;
using CommunityToolkit.Mvvm.Messaging;
using UotanStudio.Comm.Devices.Operations;
using UotanStudio.Comm.Protocols.Edl;
using UotanStudio.Comm.Protocols.Edl.FlashBundle;
using UotanStudio.Comm.Protocols.Edl.Programmer;
using UotanStudio.Comm.Protocols.Mtk;
using UotanStudio.Comm.Protocols.Mtk.Profile;
using UotanStudio.Comm.Protocols.SpacemiT;
using UotanStudio.Firmware.Application.Containers;
using UotanStudio.Firmware.Formats.Gpt;
using UotanStudio.Firmware.Formats.Mtk;
using UotanStudio.Messages;
using UotanStudio.Paths;
using UotanStudio.Services;
using UotanStudio.Services.Devices;
using UotanStudio.Services.Flash;
using UotanStudio.Services.PatchPackages;
using UotanStudio.Services.Ui;
using UotanStudio.UiAbstractions;
using UotanStudio.ViewModels.Shell.Devices;

namespace UotanStudio.ViewModels.Flash;

public sealed partial class FlashViewModel
{
    /// <summary>
    /// Maximum partition-table lines written to the log; anything beyond it is summarised so a
    /// several-hundred-partition table never floods the log.
    /// <para>写入日志的分区表最大行数；超出部分只给出余量提示，避免一张几百分区的表淹没日志。</para>
    /// </summary>
    private const int MaxPartitionTableLines = 64;

    /// <summary>
    /// Extensions a plain image folder may carry as flashable partitions; everything else in the folder (scripts,
    /// manifests, checksums, programmers) is metadata rather than a partition image.
    /// <para>纯镜像目录中可作为分区镜像的扩展名；目录内的其他文件（脚本、清单、校验值、programmer）属于元数据，
    /// 不是分区镜像。</para>
    /// </summary>
    private static readonly string[] PartitionImageExtensions =
        [".img", ".img.zst", ".zst", ".iso", ".bin", ".mbn", ".elf", ".melf", ".simg", ".raw", ".dat", ".hex"];

    /// <summary>
    /// Extensions the <c>loader</c> row offers beyond plain images: the Sahara programmer forms plus the
    /// multi-image manifest that spreads one programmer across several Sahara image identifiers.
    /// <para><c>loader</c> 行在普通镜像之外提供的扩展名：Sahara programmer 的各个形态，以及把同一个 programmer
    /// 分散到多个 Sahara 镜像标识上的多镜像清单。</para>
    /// </summary>
    private static readonly string[] LoaderRowPatterns =
        ["*.elf", "*.mbn", "*.melf", "*.bin", "*.xml"];

    /// <summary>
    /// Builds the picker entry of the <c>loader</c> row, which admits the programmer forms and a Qualcomm
    /// multi-image manifest directly instead of leaving both behind an "all files" choice.
    /// <para>构造 <c>loader</c> 行的选择器条目：直接接纳 programmer 各形态与高通多镜像清单，而不是把它们
    /// 留在“全部文件”选项之后。</para>
    /// </summary>
    /// <returns>The picker entry listing the loader-row formats.
    /// <para>列出 loader 行格式的选择器条目。</para></returns>
    private FilePickerFileType CreateLoaderRowFileType() => new(_localizer.GetString("Flash_LoaderFileType"))
    {
        Patterns = [.. LoaderRowPatterns]
    };

    /// <summary>
    /// Describes the size column of a <c>loader</c> row: a manifest states how many images it carries instead of
    /// its own byte count, because the manifest file's size says nothing about what will be uploaded.
    /// <para>描述 <c>loader</c> 行的大小列：清单说明它携带多少个镜像，而不是自身的字节数，因为清单文件的大小
    /// 并不能说明将要上传的内容。</para>
    /// </summary>
    /// <param name="path">The file the row now carries. <para>该行当前携带的文件。</para></param>
    /// <param name="length">Its size in bytes. <para>其字节数。</para></param>
    /// <returns>The size text for the row. <para>该行的大小文本。</para></returns>
    private string DescribeLoaderRowSize(string path, long length)
    {
        if (!SaharaProgrammerManifest.IsManifestPath(path))
        {
            return FormatByteSize(length);
        }

        try
        {
            var images = SaharaProgrammerManifest.Read(path);
            return string.Format(CultureInfo.InvariantCulture, _localizer.GetString("Flash_LoaderManifestSize"),
                images.Count);
        }
        catch (Exception exception) when (exception is IOException or InvalidDataException or ArgumentException
            or UnauthorizedAccessException or System.Xml.XmlException)
        {
            return FormatByteSize(length);
        }
    }

    private bool _busy;
    private bool _confirming;
    private string _loadedPath = string.Empty;
    private string? _requiredCodeName;
    private bool _requiresFastbootd;
    private string? _payloadPath;
    private string? _remotePayloadUrl;
    private static readonly HttpClient RemoteHttpClient = new();
    private string? _superPath;
    private string? _vendorPath;
    private string? _genericVendorPath;
    private readonly Dictionary<string, string> _vendorEntries = new(StringComparer.OrdinalIgnoreCase);
    private string? _oppoPath;
    private readonly Dictionary<string, (string Entry, string OutputName)> _oppoEntries = new(StringComparer.OrdinalIgnoreCase);
    private string? _rootPackagePath;
    private readonly Dictionary<FlashPartitionEntry, RawProgramEntry> _edlEntries = [];
    /// <summary>
    /// Directory of the XML package this session generated from a device table, or <see langword="null"/> when the page
    /// holds an ordinary package. Only that directory's manifest is rewritten when a row's file changes.
    /// <para>本次会话从设备分区表生成的 XML 包目录；页面持有普通包时为 <see langword="null"/>。只有该目录的清单会在行内
    /// 文件变化时被改写。</para>
    /// </summary>
    private string? _generatedTablePackagePath;
    private string? _edlProgrammer;
    private string? _edlProgrammerOverride;
    private bool _isCustomProgrammer;
    private EdlInferredProgrammerManifest? _inferredProgrammer;
    private EdlProgrammerImageSet? _inferredImageSet;

    /// <summary>
    /// The programmer the EDL path would upload right now: the custom file when the picker is on the custom row,
    /// otherwise the package candidate. Internal so a test can prove which file a loader row configured.
    /// <para>EDL 路径此刻会使用的 programmer：选择框处于自选档时是自选文件，否则是包内候选。设为 internal 以便测试
    /// 证实 loader 行配置了哪个文件。</para>
    /// </summary>
    internal string? EffectiveEdlProgrammer => _isCustomProgrammer ? _edlProgrammerOverride : _edlProgrammer;

    /// <summary>
    /// The in-memory inferred programmer image set of the loaded package, or null when the picker is on the
    /// custom row or the package carries no inferred mapping. It takes precedence over the package programmer
    /// candidate because a lone Firehose image cannot answer the other identifiers a multi-image target requests.
    /// <para>已加载包在内存推断出的 programmer 镜像集合；选择框处于自选档或包没有推断映射时为 null。它优先于包内
    /// programmer 候选，因为单只 Firehose 镜像无法应答多镜像目标请求的其他标识。</para>
    /// </summary>
    internal EdlProgrammerImageSet? EffectiveEdlProgrammerImages => _isCustomProgrammer ? null : _inferredImageSet;

    private bool _flatBinPackage;
    private bool _edlBundleReady;
    private CancellationTokenSource? _flashCancellation;
    private IReadOnlyList<FlashPartitionEntry> _overallRows = [];
    private MtkScatterPackageResolution? _mtkResolution;
    private readonly Dictionary<FlashPartitionEntry, int> _mtkRows = [];
    /// <summary>
    /// Maps a scatter row to its manifest entry, covering both flashable rows and erase-only rows;
    /// the erase button builds GPT-named steps straight from it.
    /// <para>scatter 行到其清单条目的映射，既含可刷写行也含仅可擦除行；擦除按钮据此直接构造 GPT 命名步骤。</para>
    /// </summary>
    private readonly Dictionary<FlashPartitionEntry, MtkScatterPartition> _mtkPartitions = [];
    private string? _mtkLoaderPath;
    private IReadOnlyList<MtkLoaderEntryInfo> _mtkLoaderEntries = [];
    /// <summary>
    /// Pick-time ceiling for a custom EDL programmer file, mirroring the folder scan's 256 MiB bound.
    /// <para>自选 EDL programmer 文件的选择期上限，与目录扫描的 256 MiB 上限保持同一量级。</para>
    /// </summary>
    private const long MaximumProgrammerFileBytes = 256L * 1024 * 1024;
    private MtkEmiParameters? _mtkEmi;
    private string? _mtkKeyDirectory;
    private string? _mtkAuthFile;

    private DeviceViewModel? _deviceViewModel;

    /// <summary>
    /// Picker index of the automatic storage target: the session keeps its own media order, asking for UFS first,
    /// falling back to eMMC when the programmer refuses UFS, and honouring a third medium only when the refusal
    /// names one. This is the default because an EDL package is built for UFS while its target may turn out to own
    /// eMMC, and pinning either medium would make the other fail.
    /// <para>自动存储介质目标的索引：会话沿用自身的介质顺序，先请求 UFS，被 programmer 拒绝时回退到 eMMC，
    /// 只有在拒绝语指明第三种介质时才采纳它。这是默认项，因为 EDL 包按 UFS 构建而目标可能实际为 eMMC，
    /// 锁定其中任一介质都会让另一种失败。</para>
    /// </summary>
    private const int DefaultEdlStorageTargetIndex = 0;

    /// <summary>
    /// Locale keys of the storage-target picker in display order. The position is the contract shared with
    /// <see cref="StoragePolicyForSelection"/>, so a medium is only ever appended, never reordered: a swapped
    /// label would declare one medium while the page reads another.
    /// <para>存储介质目标选择框按显示顺序排列的语言资源键。位置是与 <see cref="StoragePolicyForSelection"/>
    /// 共享的契约，因此只允许在末尾追加介质、绝不重排：标签互换会让页面读到与声明不符的介质。</para>
    /// </summary>
    internal static readonly string[] EdlStorageTargetResourceKeys =
    [
        "Flash_Auto",
        "Flash_EdlStorageTargetUfs",
        "Flash_EdlStorageTargetEmmc",
        "Flash_EdlStorageTargetSpinor",
        "Flash_EdlStorageTargetNand",
        "Flash_EdlStorageTargetNvme"
    ];

    private readonly LocalizedOptionSet _edlStorageTypeOptions = new(EdlStorageTargetResourceKeys);
    private readonly LocalizedOptionSet _edlSectorSizeOptions = LocalizedOptionSet.FromOptions(
        LocalizedOption.FromResource("Flash_Auto"),
        LocalizedOption.FromText("512"),
        LocalizedOption.FromText("2048"),
        LocalizedOption.FromText("4096"));
    private readonly LocalizedOptionSet _edlSlotOptions = LocalizedOptionSet.FromOptions(
        LocalizedOption.FromResource("Flash_Auto"),
        LocalizedOption.FromText("1"),
        LocalizedOption.FromText("2"));
    private readonly LocalizedOptionSet _mtkProtocolOptions = new(
        "Flash_MtkProtocolXFlash", "Flash_MtkProtocolLegacy", "Flash_MtkProtocolXml");
    private readonly LocalizedOptionSet _mtkStageOptions = new(
        "Flash_MtkStageAuto", "Flash_MtkStageBootRom", "Flash_MtkStagePreloader", "Flash_MtkStageDa");
    private readonly LocalizedOptionSet _mtkRpmbModeOptions = new(
        "Flash_MtkRpmbModeFrames", "Flash_MtkRpmbModeByteRange", "Flash_MtkRpmbModeFullArea");

    /// <summary><para>区域转储的输出目录；未选择时读写动作在本地被拒绝，绝不回落到工作目录。</para>
    /// Output directory for region dumps; while it is unset the read actions refuse locally instead of
    /// falling back to a working directory.</summary>

    private DetectedDevice? SelectedDevice => _deviceViewModel?.SelectedDevice?.Device;

    /// <summary>
    /// The EDL physical region (LUN) selected on the page; the primary region 0 when none is picked.
    /// <para>取界面选择的 EDL 物理区域（LUN）；未选择时使用主区域 0。</para>
    /// </summary>
    private int SelectedEdlLun => Field<ComboBox>("EdlLunBox").SelectedItem is int lun ? lun : 0;

    internal void OnClearLogClick(object? sender, RoutedEventArgs e) => ClearLog();

    internal void OnAddPartitionClick(object? sender, RoutedEventArgs e)
    {
        if (_busy || _confirming)
        {
            return;
        }

        Partitions.Add(new FlashPartitionEntry
        {
            Step = new FlashStep("flash", string.Empty),
            Name = string.Empty,
            Command = "flash"
        });
    }

    internal async void OnDeletePartitionsClick(object? sender, RoutedEventArgs e)
    {
        if (_busy || _confirming || SelectedCount == 0 ||
            TopLevel.GetTopLevel(Surface) is not Window owner)
        {
            return;
        }

        var selected = Partitions.Where(entry => entry.IsSelected).ToArray();
        _confirming = true;
        bool confirmed;
        try
        {
            confirmed = await DialogService.ConfirmAsync(owner,
                _localizer.GetString("Flash_DeletePartitions"),
                string.Format(_localizer.GetString("Flash_DeletePartitionsConfirm"), selected.Length));
        }
        finally
        {
            _confirming = false;
        }

        if (!confirmed || _busy || selected.Any(entry => !entry.IsSelected || !Partitions.Contains(entry)))
        {
            return;
        }

        foreach (var entry in selected)
        {
            Partitions.Remove(entry);
        }
    }

    internal async void OnChooseFileClick(object? sender, RoutedEventArgs e)
    {
        if (_busy || _confirming || TopLevel.GetTopLevel(Surface) is not { } topLevel)
        {
            return;
        }

        var files = await topLevel.StorageProvider.OpenFilePickerAsync(new FilePickerOpenOptions
        {
            Title = _localizer.GetString("Flash_ChooseFile"),
            AllowMultiple = false,
            FileTypeFilter =
            [
                FilePickerFileTypes.All,
                new FilePickerFileType(_localizer.GetString("Flash_PacFileType"))
                {
                    Patterns = ["*.pac"]
                },
                new FilePickerFileType(_localizer.GetString("Flash_RkConfigFileType"))
                {
                    Patterns = ["*.cfg"]
                },
                new FilePickerFileType("Fastboot TXT (*.txt)")
                {
                    Patterns = ["*fastboot*.txt", "*flashall*.txt"]
                }
            ]
        });
        if (!_busy && !_confirming && files.Count == 1 && files[0].TryGetLocalPath() is { } path)
        {
            PackagePath = path;
            await LoadPackageAsync(path);
        }
    }

    internal async void OnChooseFolderClick(object? sender, RoutedEventArgs e)
    {
        if (_busy || _confirming || TopLevel.GetTopLevel(Surface) is not { } topLevel)
        {
            return;
        }

        var folders = await topLevel.StorageProvider.OpenFolderPickerAsync(new FolderPickerOpenOptions
        {
            Title = _localizer.GetString("Flash_ChooseFolder"),
            AllowMultiple = false
        });
        if (!_busy && !_confirming && folders.Count == 1 && folders[0].TryGetLocalPath() is { } path)
        {
            PackagePath = path;
            await LoadPackageAsync(path);
        }
    }

    internal async void OnGetPackageClick(object? sender, RoutedEventArgs e)
    {
        if (_busy || _confirming)
        {
            return;
        }

        var text = PackagePath?.Trim();
        if (Uri.TryCreate(text, UriKind.Absolute, out var uri) && uri.Scheme is "http" or "https")
        {
            await LoadPackageAsync(text);
        }
        else
        {
            ExternalLinkService.TryOpen("https://xiaomirom.com/series/");
        }
    }

    /// <summary>
    /// Loads a package, folder or URL into the page; internal so a test can assert the side log a folder produces.
    /// <para>把刷机包、文件夹或链接加载到页面；设为 internal 以便测试断言文件夹产生的侧边日志。</para>
    /// </summary>
    /// <param name="path">Picked path or URL. <para>所选路径或链接。</para></param>
    internal async Task LoadPackageAsync(string path)
    {
        if (_busy || _confirming || string.Equals(path, _loadedPath, StringComparison.Ordinal))
        {
            return;
        }

        if (File.Exists(path) && RockchipConfigFile.LooksLike(path))
        {
            await ImportRkConfigAsync(path).ConfigureAwait(true);
            return;
        }

        using var cancellation = new CancellationTokenSource();
        _flashCancellation = cancellation;
        SetBusy(true);
        _loadedPath = path;
        _generatedTablePackagePath = null;
        _requiredCodeName = null;
        _requiresFastbootd = false;
        _edlEntries.Clear();
        ResetEdlProgrammer();
        _edlProgrammerOverride = null;
        _flatBinPackage = false;
        _edlBundleReady = false;
        _sunxiPackage = false;
        ClearAmlogicPlan();
        _mtkResolution = null;
        _mtkRows.Clear();
        _mtkPartitions.Clear();
        _spacemiTPackage = null;
        UpdateModeVisibility();
        _payloadPath = null;
        _remotePayloadUrl = null;
        _superPath = null;
        _vendorPath = null;
        _vendorEntries.Clear();
        _genericVendorPath = null;
        _oppoPath = null;
        _oppoEntries.Clear();
        SetControlEnabled("ExtractSelectedButton", false);
        SetControlEnabled("BuildWiredPackageButton", false);
        Partitions.Clear();
        var remotePayload = Uri.TryCreate(path, UriKind.Absolute, out var uri) &&
            uri.Scheme is "http" or "https";
        try
        {
            if (!remotePayload && !Directory.Exists(path) && !File.Exists(path))
            {
                AppendLog(_localizer.GetString("Flash_FolderOnly"));
                _loadedPath = string.Empty;
                return;
            }
            if (remotePayload)
            {
                var partitions = await new FlashRemotePayloadService(RemoteHttpClient)
                    .ListAsync(path, cancellation.Token);
                if (path != _loadedPath) return;
                _remotePayloadUrl = path;
                var remoteRows = new List<FlashPartitionEntry>(partitions.Count);
                foreach (var (name, size) in partitions)
                {
                    remoteRows.Add(new FlashPartitionEntry
                    {
                        Name = name,
                        Size = FormatByteSize(size)
                    });
                }
                Partitions.Apply(0, remoteRows);
                SetControlEnabled("ExtractSelectedButton", partitions.Count > 0);
                AppendLog($"{partitions.Count} {_localizer.GetString("Flash_ImagesLoaded")}");
                return;
            }

            if (File.Exists(path) &&
                await IsUnisocPackageFileAsync(path, cancellation.Token).ConfigureAwait(true))
            {
                await ApplyUnisocPackageAsync(path, cancellation.Token).ConfigureAwait(true);
                return;
            }

            if (File.Exists(path) &&
                await IsAmlogicPackageFileAsync(path, cancellation.Token).ConfigureAwait(true))
            {
                await ApplyAmlogicPackageAsync(path, cancellation.Token).ConfigureAwait(true);
                return;
            }

            if (File.Exists(path) && IsRockchipFirmwareFile(path))
            {
                await ApplyGenericVendorAsync(path, cancellation.Token).ConfigureAwait(true);
                return;
            }

            if (File.Exists(path) && (path.EndsWith(".img", StringComparison.OrdinalIgnoreCase) ||
                                      path.EndsWith(".img.zst", StringComparison.OrdinalIgnoreCase)))
            {
                if (path.EndsWith(".img", StringComparison.OrdinalIgnoreCase) &&
                    await IsSunxiImageFileAsync(path, cancellation.Token).ConfigureAwait(true))
                {
                    await ApplySunxiPackageAsync(path, cancellation.Token).ConfigureAwait(true);
                    return;
                }

                if (Path.GetFileName(path).Equals("super_empty.img", StringComparison.OrdinalIgnoreCase) ||
                    Path.GetFileName(path).Equals("super_empty.img.zst", StringComparison.OrdinalIgnoreCase))
                {
                    if (!path.EndsWith(".img", StringComparison.OrdinalIgnoreCase))
                        throw new InvalidDataException(
                            _localizer.GetString("Flash_CompressedSuperEmptyUnsupported"));
                    _ = FlashSuperEmptyService.Prepare(path);
                    Partitions.Add(new FlashPartitionEntry
                    {
                        Step = new FlashStep("wipe_super", "super_empty", path, new FileInfo(path).Length),
                        Name = "super_empty",
                        Command = "wipe_super",
                        FilePath = path,
                        FileName = Path.GetFileName(path)
                    });
                    return;
                }
                if (path.EndsWith(".img", StringComparison.OrdinalIgnoreCase) &&
                    await Task.Run(() =>
                    {
                        Firmware.Application.Formats.FirmwareFormatRegistry.RegisterAll();
                        return Core.FormatDetector.Detect(path) is Firmware.Formats.Lp.LpFormatHandler;
                    }))
                {
                    var partitions = await FlashSuperService.ListAsync(path, cancellation.Token);
                    _superPath = path;
                    var superRows = new List<FlashPartitionEntry>(partitions.Count);
                    foreach (var (partitionName, size) in partitions)
                    {
                        superRows.Add(new FlashPartitionEntry
                        {
                            Name = partitionName,
                            Size = FormatByteSize(size)
                        });
                    }
                    Partitions.Apply(0, superRows);
                    SetControlEnabled("ExtractSelectedButton", partitions.Count > 0);
                    AppendLog($"{partitions.Count} {_localizer.GetString("Flash_ImagesLoaded")}");
                    return;
                }

                var name = Path.GetFileNameWithoutExtension(path);
                if (path.EndsWith(".img.zst", StringComparison.OrdinalIgnoreCase))
                {
                    name = Path.GetFileNameWithoutExtension(name);
                }
                var length = new FileInfo(path).Length;

                Partitions.Add(new FlashPartitionEntry
                {
                    Name = name,
                    Command = "flash",
                    FilePath = path,
                    FileName = Path.GetFileName(path),
                    Size = FormatByteSize(length)
                });
                return;
            }

            var extension = Path.GetExtension(path).ToLowerInvariant();
            if (File.Exists(path) && extension is ".ofp" or ".ops" or ".ozip")
            {
                await ApplyOppoContainerAsync(path, cancellation.Token);
                return;
            }

            if (File.Exists(path) && extension is ".nb0" or ".ntpi")
            {
                await ApplyVendorContainerAsync(path, cancellation.Token);
                return;
            }

            if (File.Exists(path) && extension is not (".xml" or ".txt" or ".sh" or ".bat") &&
                await TryLoadGenericVendorAsync(path, cancellation.Token).ConfigureAwait(true))
            {
                return;
            }

            if (File.Exists(path) && extension is ".xml" or ".txt" && LooksLikeScatter(path))
            {
                ApplyMtkScatterFile(path);
                return;
            }

            if (File.Exists(path) && extension is ".bat" or ".sh")
            {
                var lines = await File.ReadAllLinesAsync(path);
                var scriptRows = ParseScript(path, lines);
                Partitions.Apply(0, scriptRows);
                AppendLog($"{Partitions.Count} {_localizer.GetString("Flash_ImagesLoaded")}");
                return;
            }

            if (File.Exists(path) && extension is ".txt")
            {
                var lines = await File.ReadAllLinesAsync(path);
                var txtRows = ParseManifestText(path, lines, out _requiredCodeName, out _requiresFastbootd);
                Partitions.Apply(0, txtRows);
                AppendLog($"{Partitions.Count} {_localizer.GetString("Flash_ImagesLoaded")}");
                return;
            }

            if (File.Exists(path) && FlashPayloadService.LooksLikePayload(path))
            {
                var partitions = await FlashPayloadService.ListAsync(path, cancellation.Token);
                if (path != _loadedPath) return;
                _payloadPath = path;
                var payloadRows = new List<FlashPartitionEntry>(partitions.Count);
                foreach (var (name, size) in partitions)
                {
                    payloadRows.Add(new FlashPartitionEntry
                    {
                        Name = name,
                        Size = FormatByteSize(size)
                    });
                }
                Partitions.Apply(0, payloadRows);
                SetControlEnabled("ExtractSelectedButton", partitions.Count > 0);
                SetControlEnabled("BuildWiredPackageButton", partitions.Count > 0);
                AppendLog($"{partitions.Count} {_localizer.GetString("Flash_ImagesLoaded")}");
                if (GenerateFlashPlan)
                {
                    var parent = Path.GetDirectoryName(Path.GetFullPath(path));
                    if (parent is { Length: > 0 })
                    {
                        var plan = await FlashPayloadService.BuildPackageAsync(path,
                            [.. partitions.Select(entry => entry.Name)], parent, cancellation.Token);
                        AppendLog(string.Format(CultureInfo.InvariantCulture,
                            _localizer.GetString("Flash_FlashPlanGenerated"), plan));
                    }
                }

                return;
            }

            if (Directory.Exists(path))
            {
                AppendLog(string.Format(CultureInfo.InvariantCulture,
                    _localizer.GetString("Flash_FolderPath"), path));
                var txtFiles = Directory.EnumerateFiles(path, "*.txt", SearchOption.TopDirectoryOnly)
                    .Where(file => Path.GetFileName(file).Contains("fastboot", StringComparison.OrdinalIgnoreCase) ||
                                   Path.GetFileName(file).Contains("flashall", StringComparison.OrdinalIgnoreCase))
                    .Where(file => !LooksLikeScatter(file))
                    .Order(StringComparer.OrdinalIgnoreCase)
                    .ToArray();
                if (txtFiles.Length > 0)
                {
                    var txtRows = new List<FlashPartitionEntry>();
                    foreach (var txtFile in txtFiles)
                    {
                        var parsed = ParseManifestText(txtFile, await File.ReadAllLinesAsync(txtFile, cancellation.Token),
                            out var codeName, out var requiresFastbootd);
                        _requiredCodeName ??= codeName;
                        _requiresFastbootd |= requiresFastbootd;
                        txtRows.AddRange(parsed);
                    }
                    Partitions.Apply(0, txtRows.OrderBy(row => row.TxtMode).ThenBy(row => row.Name, StringComparer.OrdinalIgnoreCase).ToArray());
                    AppendFolderLoadResult(path, Partitions.Count);
                    return;
                }
                var (folderKind, folderDocument) = ClassifyFolder(path);
                switch (folderKind)
                {
                    case FlashFolderKind.AfterSales when FlashAfterSalesPackage.Read(path) is { } afterSales:
                        ApplyAfterSalesPackage(afterSales);
                        return;
                    case FlashFolderKind.SpacemiT when FlashSpacemiTPackage.Read(path) is { } spacemiT:
                        ApplySpacemiTPackage(spacemiT);
                        return;
                    case FlashFolderKind.FlatEdl when ApplyFlatEdlDirectory(path):
                        return;
                    case FlashFolderKind.MtkScatter when folderDocument is { } scatter:
                        ApplyMtkScatterFile(scatter);
                        return;
                    case FlashFolderKind.VendorContainer when folderDocument is { } container:
                        await ApplyVendorContainerAsync(container, cancellation.Token);
                        return;
                    case FlashFolderKind.OppoContainer when folderDocument is { } archive:
                        await ApplyOppoContainerAsync(archive, cancellation.Token);
                        return;
                    case FlashFolderKind.Script when folderDocument is { } script:
                        var scriptLines = await File.ReadAllLinesAsync(script, cancellation.Token);
                        var scriptRows = ParseScript(script, scriptLines);
                        Partitions.Apply(0, scriptRows);
                        AppendFolderLoadResult(path, Partitions.Count);
                        return;
                }

                if (await TryApplyInferredGptFolderPackageAsync(path, cancellation.Token).ConfigureAwait(true))
                {
                    return;
                }

                var dirRows = ParseDirectory(path);
                Partitions.Apply(0, dirRows);
                AppendFolderLoadResult(path, Partitions.Count);
                return;
            }

            if (File.Exists(path))
            {
                AppendLog(string.Format(CultureInfo.InvariantCulture,
                    _localizer.GetString("Flash_UnsupportedPackage"), Path.GetFileName(path)));
                _loadedPath = string.Empty;
            }
        }
        catch (OperationCanceledException)
        {
            AppendLog(_localizer.GetString("Flash_Canceled"));
            _loadedPath = string.Empty;
            _flatBinPackage = false;
            _edlBundleReady = false;
            _sunxiPackage = false;
            _edlEntries.Clear();
            ResetEdlProgrammer();
            _edlProgrammerOverride = null;
            _mtkResolution = null;
            _mtkRows.Clear();
            _mtkPartitions.Clear();
            Partitions.Clear();
            UpdateEdlButton();
        }
        catch (Exception ex)
        {
            AppendError(ex);
            _loadedPath = string.Empty;
            _flatBinPackage = false;
            _edlBundleReady = false;
            _sunxiPackage = false;
            _edlEntries.Clear();
            ResetEdlProgrammer();
            _edlProgrammerOverride = null;
            _mtkResolution = null;
            _mtkRows.Clear();
            _mtkPartitions.Clear();
            Partitions.Clear();
            UpdateEdlButton();
        }
        finally
        {
            SetBusy(false);
            UpdateEdlButton();
            ApplyImageSectionExpansion();
        }
    }

    /// <summary>
    /// Recognises a folder that carries Qualcomm partition-table backups instead of manifests, generates the
    /// per-LUN XML package into the folder itself with the partition rows bound to the images present, and loads
    /// the folder through the flat EDL pipeline; a folder without both markers stays on the plain image parser.
    /// <para>识别携带高通分区表备份而非清单的目录，把每 LUN 的 XML 包生成到该目录内并将分区条目绑定到现有
    /// 镜像，然后走平铺 EDL 管道加载；缺少两个标记的目录仍走纯镜像解析。</para>
    /// </summary>
    /// <param name="folder">The picked folder. <para>所选目录。</para></param>
    /// <param name="cancellationToken">Cancels the generation. <para>取消生成。</para></param>
    /// <returns><see langword="true"/> when an inferred package was generated and loaded.
    /// <para>推断生成并加载了包时为 <see langword="true"/>。</para></returns>
    private async Task<bool> TryApplyInferredGptFolderPackageAsync(string folder, CancellationToken cancellationToken)
    {
        if (!EdlGptFolderXmlInference.HasInferableLayout(folder))
        {
            return false;
        }

        EdlGptXmlPackageSet? packageSet;
        try
        {
            packageSet = await EdlGptFolderXmlInference.TryBuildAsync(folder, cancellationToken)
                .ConfigureAwait(true);
        }
        catch (Exception failure) when (failure is InvalidDataException or IOException
            or InvalidOperationException or ArgumentException)
        {
            AppendError(failure);
            return false;
        }

        if (packageSet is null || packageSet.Packages.Count == 0)
        {
            return false;
        }

        if (!ApplyFlatEdlDirectory(folder))
        {
            return false;
        }

        _generatedTablePackagePath = folder;
        AppendLog(string.Format(CultureInfo.InvariantCulture,
            _localizer.GetString("Flash_GptXmlInferred"),
            string.Join('/', packageSet.Packages.Select(package => package.Layout.Lun))));
        return true;
    }

    /// <summary>
    /// Opens the image-operations section once a package that supports extraction or wired packaging is loaded while no
    /// device is selected; it never closes the section, so a user's own choice survives package changes.
    /// <para>在未选中设备时，载入支持提取或线刷打包的刷机包后展开镜像操作分类；它从不收起该分类，使用户自己的选择在换包后仍然保留。</para>
    /// </summary>
    private void ApplyImageSectionExpansion()
    {
        if (_surface is null || SelectedDevice is not null)
        {
            return;
        }

        if (_payloadPath is null && _remotePayloadUrl is null && _superPath is null &&
            _vendorPath is null && _oppoPath is null && _genericVendorPath is null)
        {
            return;
        }

        Field<Expander>("ImageExpander").IsExpanded = true;
    }

    /// <summary>
    /// Applies an after-sales package folder: marks the page as an EDL bundle, fills the programmer picker and lists
    /// every partition image of the IMAGES tree with the RADIO images merged in.
    /// <para>应用售后包目录：把页面标为 EDL 完整包，填充 programmer 选择，并按 IMAGES 树列出全部分区镜像，
    /// 同时合入 RADIO 镜像。</para>
    /// </summary>
    /// <param name="package">The package contents read from the folder.
    /// <para>从目录读出的包内容。</para></param>
    private void ApplyAfterSalesPackage(AfterSalesPackageContents package)
    {
        _flatBinPackage = true;
        ProgrammerCandidates = package.Programmers;
        _edlProgrammer = package.Programmer;
        _isCustomProgrammer = false;
        UpdateEdlProgrammerPickOptions();
        _edlBundleReady = package.Programs.Count > 0 &&
            (package.Programmers.Count > 0 || package.InferredProgrammer is not null);
        var rows = new List<FlashPartitionEntry>(package.Images.Count);
        var positions = new Dictionary<FlashPartitionEntry, long>(package.Images.Count);
        foreach (var image in package.Images)
        {
            var row = new FlashPartitionEntry
            {
                Name = image.Partition,
                Command = "flash",
                FilePath = image.FilePath,
                FileName = Path.GetFileName(image.FilePath),
                Size = FormatByteSize(image.Length),
                StorageMedium = image.Program is { } edlProgram
                    ? $"LUN {edlProgram.PhysicalPartitionNumber}"
                    : string.Empty,
                Offset = image.Program is { } offsetProgram ? DescribeProgramOffset(offsetProgram) : string.Empty
            };
            rows.Add(row);
            if (image.Program is { } program)
            {
                _edlEntries.Add(row, program);
                positions[row] = ParseStartSectorOrder(program.StartSector);
            }
        }

        OrderFolderRows(rows, positions);
        Partitions.Apply(0, rows);
        if (package.Programmers.Count > 1)
        {
            AppendLog($"{_localizer.GetString("Flash_EdlProgrammerChoice")}: {package.Programmers.Count}");
        }

        SetInferredProgrammer(package.InferredProgrammer);
        var merged = package.MergedRadioImages > 0
            ? $" · {_localizer.GetString("Flash_AfterSalesMerged")} {package.MergedRadioImages}"
            : string.Empty;
        AppendLog($"{package.Images.Count} {_localizer.GetString("Flash_ImagesLoaded")} · " +
            $"{_localizer.GetString("Flash_AfterSalesPackage")}{merged}");
        UpdateEdlButton();
    }

    /// <summary>
    /// Lists an Oppo/Realme container archive (<c>.ofp</c>/<c>.ops</c>/<c>.ozip</c>) as rows that the extract
    /// action and the flash preparation can resolve later.
    /// <para>把欧加/realme 容器包（<c>.ofp</c>/<c>.ops</c>/<c>.ozip</c>）列成行，供后续提取动作与刷写准备解析。</para>
    /// </summary>
    /// <param name="path">Container archive path. <para>容器包路径。</para></param>
    /// <param name="cancellationToken">Token cancelling the listing. <para>取消列举的令牌。</para></param>
    private async Task ApplyOppoContainerAsync(string path, CancellationToken cancellationToken)
    {
        var entries = await FlashOppoContainerService.ListAsync(path, cancellationToken);
        _oppoPath = path;
        var oppoRows = new List<FlashPartitionEntry>(entries.Count);
        foreach (var (name, archiveEntry, outputName, size) in entries)
        {
            _oppoEntries.Add(name, (archiveEntry, outputName));
            oppoRows.Add(new FlashPartitionEntry
            {
                Name = name,
                Size = FormatByteSize(size)
            });
        }
        Partitions.Apply(0, oppoRows);
        SetControlEnabled("ExtractSelectedButton", entries.Count > 0);
        AppendLog($"{entries.Count} {_localizer.GetString("Flash_ImagesLoaded")}");
    }

    /// <summary>
    /// Applies a SpacemiT (titan flasher) package folder: keeps its script for the shared boot-chain and flash actions
    /// and lists two kinds of rows — the script's own steps first, then the layout tables' entries. The step rows are
    /// the boot chain that only loads images into RAM (<c>stage</c>) and the storage-phase OEM writes such as the K3
    /// <c>oem ec:flash</c>; each names the file it stages, carries the command it runs and the physical place the
    /// payload lands (<c>MEMORY</c> for a stage, <c>EC</c> for the EC write), takes no file and cannot be selected —
    /// no action runs a step individually. Partition rows carry the <c>flash</c> command and the medium derived from
    /// the layout tables; an entry the package gives no image for shows the file-cell picker and flashes the file the
    /// user picks there, so the flash action honours the rows the user selected through <c>OnlyPartitions</c>. The
    /// package is chosen through the page's ordinary folder picker; no SpacemiT section exists.
    /// <para>应用 SpacemiT（titan 烧录器）包目录：把其脚本交给通用的引导链与烧录动作，并列出两类行——先是脚本自身的
    /// 步骤，再是各布局表的条目。步骤行是只把镜像载入内存的引导链（<c>stage</c>）与存储段落的 OEM 写入（如 K3 的
    /// <c>oem ec:flash</c>）；每行以暂存文件为名，携带所执行的命令与负载的物理落点（stage 为 <c>MEMORY</c>，EC 写入为
    /// <c>EC</c>），不接受文件、也不可勾选——没有任何动作会单独执行步骤。分区行携带 <c>flash</c> 命令与按布局表推导的
    /// 介质；包内未给镜像的条目显示文件列选择提示并烧写用户在那里选择的文件，使烧录动作通过 <c>OnlyPartitions</c>
    /// 尊重用户勾选的行。包由页面通用的目录选择入口选取。</para>
    /// </summary>
    /// <param name="contents">Package contents read from the folder. <para>从目录读出的包内容。</para></param>
    private void ApplySpacemiTPackage(SpacemiTPackageContents contents)
    {
        var package = contents.Package;
        _spacemiTPackage = package;
        var rows = new List<FlashPartitionEntry>(contents.ScriptSteps.Count + contents.Partitions.Count);
        foreach (var step in contents.ScriptSteps)
        {
            rows.Add(new FlashPartitionEntry
            {
                Name = step.FileReference.Length > 0 ? Path.GetFileName(step.FileReference) : string.Empty,
                Command = step.Command,
                FilePath = step.FilePath ?? string.Empty,
                FileName = step.FilePath is { } stepPath ? Path.GetFileName(stepPath)
                    : Path.GetFileName(step.FileReference),
                AcceptsFile = false,
                Size = step.FileLength > 0 ? FormatByteSize(step.FileLength) : string.Empty,
                StorageMedium = step.StorageMedium,
                IsScriptStep = true,
                IsSelected = false
            });
        }

        foreach (var partition in contents.Partitions)
        {
            var reference = partition.ImageReference;
            var hasImage = reference.Length > 0 && !IsRegexImageReference(reference);
            var isRegex = IsRegexImageReference(reference);
            var size = partition.SizeBytes > 0
                ? FormatByteSize(partition.SizeBytes)
                : hasImage && partition.FileLength > 0 ? FormatByteSize(partition.FileLength) : string.Empty;
            rows.Add(new FlashPartitionEntry
            {
                Name = partition.Partition,
                Command = isRegex ? string.Empty : "flash",
                FilePath = partition.FilePath ?? string.Empty,
                FileName = hasImage ? Path.GetFileName(reference) : string.Empty,
                AcceptsFile = !isRegex,
                Size = size,
                SizeBytes = partition.SizeBytes,
                Offset = partition.OffsetBytes >= 0
                    ? partition.OffsetBytes == 0 ? "0" : FormatByteSize(partition.OffsetBytes)
                    : string.Empty,
                StorageMedium = partition.StorageMedium,
                IsSelected = false
            });
        }

        Partitions.Apply(0, rows);
        AppendLog(string.Format(_localizer.GetString("Flash_SpacemiTPackageLoaded"),
            Path.GetFileName(package.RootPath), package.Script.Version,
            package.Script.Actions.Count, contents.Partitions.Count));
    }

    /// <summary>
    /// Whether a package image reference is a vendor regex marker (<c>/…/</c>) that names no concrete file.
    /// <para>判断包内镜像引用是否为不指向具体文件的厂商正则标记（<c>/…/</c>）。</para>
    /// </summary>
    /// <param name="reference">Image reference text. <para>镜像引用文本。</para></param>
    private static bool IsRegexImageReference(string reference)
        => reference.Length > 1 && reference[0] == '/' && reference[^1] == '/';

    /// <summary>
    /// The package layout a picked folder has, inferred from the marker files it carries rather than from its
    /// name, so one action serves every vendor layout.
    /// <para>所选目录属于哪种包布局，按目录内的标记文件而非目录名推断，使同一个按钮服务所有厂商布局。</para>
    /// </summary>
    internal enum FlashFolderKind
    {
        /// <summary>Plain image files without a manifest. <para>没有清单的纯镜像文件。</para></summary>
        Images,

        /// <summary>Qualcomm flat package with rawprogram manifests. <para>带 rawprogram 清单的高通平铺包。</para></summary>
        FlatEdl,

        /// <summary>MediaTek scatter package. <para>联发科 scatter 包。</para></summary>
        MtkScatter,

        /// <summary>Archive container (<c>.nb0</c>/<c>.ntpi</c>). <para>归档容器包（<c>.nb0</c>/<c>.ntpi</c>）。</para></summary>
        VendorContainer,

        /// <summary>Oppo/Realme archive (<c>.ofp</c>/<c>.ops</c>/<c>.ozip</c>). <para>欧加归档包。</para></summary>
        OppoContainer,

        /// <summary>Fastboot flash script. <para>Fastboot 刷写脚本。</para></summary>
        Script,

        /// <summary>Oppo/Realme after-sales EDL package. <para>欧加售后 EDL 包。</para></summary>
        AfterSales,

        /// <summary>SpacemiT titan flasher package. <para>SpacemiT titan 烧录包。</para></summary>
        SpacemiT
    }

    /// <summary>
    /// Decides which parser a folder needs by looking at the marker files it carries, in the order that keeps a
    /// full vendor package ahead of the loose scripts and images shipped inside it.
    /// <para>按目录内的标记文件判断该走哪条解析分支，顺序保证完整厂商包优先于其内部附带的散装脚本与镜像。</para>
    /// </summary>
    /// <param name="folder">Picked folder. <para>所选目录。</para></param>
    /// <returns>The layout kind and the document it anchors on, when it has one.
    /// <para>布局种类；该种类需要锚定文件时一并返回。</para></returns>
    internal static (FlashFolderKind Kind, string? Document) ClassifyFolder(string folder)
    {
        if (!Directory.Exists(folder))
        {
            return (FlashFolderKind.Images, null);
        }

        if (FlashAfterSalesPackage.HasStructure(folder))
        {
            return (FlashFolderKind.AfterSales, null);
        }

        if (FlashSpacemiTPackage.HasStructure(folder))
        {
            return (FlashFolderKind.SpacemiT, null);
        }

        if (FindScatterDocument(folder) is { } scatter)
        {
            return (FlashFolderKind.MtkScatter, scatter);
        }

        if (FindSingleFolderFile(folder, ".nb0", ".ntpi") is { } container)
        {
            return (FlashFolderKind.VendorContainer, container);
        }

        if (FlashManifestSelection.Enumerate(folder).Length > 0 ||
            Directory.Exists(Path.Combine(folder, "images")) &&
            FlashManifestSelection.Enumerate(Path.Combine(folder, "images")).Length > 0)
        {
            return (FlashFolderKind.FlatEdl, null);
        }

        if (FindSingleFolderFile(folder, ".ofp", ".ops", ".ozip") is { } archive)
        {
            return (FlashFolderKind.OppoContainer, archive);
        }

        var script = Directory.EnumerateFiles(folder, "*", SearchOption.TopDirectoryOnly)
            .Where(path => Path.GetExtension(path).ToLowerInvariant() is ".bat" or ".sh")
            .Where(path => Path.GetFileNameWithoutExtension(path)
                .StartsWith("flash", StringComparison.OrdinalIgnoreCase))
            .Order(StringComparer.OrdinalIgnoreCase)
            .FirstOrDefault();
        if (script is not null)
        {
            return (FlashFolderKind.Script, script);
        }

        return (FlashFolderKind.Images, null);
    }

    /// <summary>
    /// Roles a vendor package uses for the directory that holds the scatter document and its images.
    /// <para>厂商包用来存放 scatter 文档及其镜像的目录名。</para>
    /// </summary>
    private static readonly string[] ScatterImageDirectories = ["images", "IMAGES"];

    /// <summary>
    /// Finds the scatter document a folder is anchored on. The package root is searched first so a flattened
    /// package keeps winning, then the <c>images</c>/<c>IMAGES</c> child directory that Xiaomi and several other
    /// vendor packages use, because a MediaTek package normally keeps the scatter next to the images it lists.
    /// <para>查找目录所锚定的 scatter 文档。优先搜索包根，使扁平的包仍按原顺序胜出；随后搜索小米等厂商包
    /// 使用的 <c>images</c>/<c>IMAGES</c> 子目录，因为联发科包通常把 scatter 与它列出的镜像放在一起。</para>
    /// </summary>
    /// <param name="folder">Picked package folder. <para>所选包目录。</para></param>
    /// <returns>The scatter path when one parses as a MediaTek scatter, otherwise <see langword="null"/>.
    /// <para>一个能解析为联发科 scatter 的文档路径；否则为 <see langword="null"/>。</para></returns>
    private static string? FindScatterDocument(string folder)
    {
        foreach (var directory in EnumerateScatterDirectories(folder))
        {
            var candidate = Directory.EnumerateFiles(directory, "*", SearchOption.TopDirectoryOnly)
                .Where(path => Path.GetExtension(path) is ".txt" or ".xml")
                .Where(path => Path.GetFileName(path).Contains("scatter", StringComparison.OrdinalIgnoreCase))
                .Order(StringComparer.OrdinalIgnoreCase)
                .FirstOrDefault(LooksLikeScatter);
            if (candidate is not null)
            {
                return candidate;
            }
        }

        return null;
    }

    /// <summary>
    /// Enumerates the package root and its image child directories that exist, in recognition order.
    /// <para>按识别顺序枚举存在的包根目录及其镜像子目录。</para>
    /// </summary>
    /// <param name="folder">Picked package folder. <para>所选包目录。</para></param>
    /// <returns>The package root followed by its existing image child directories, in recognition order.
    /// <para>包根目录，随后是按识别顺序排列的已存在镜像子目录。</para></returns>
    private static IEnumerable<string> EnumerateScatterDirectories(string folder)
    {
        yield return folder;
        var children = Directory.EnumerateDirectories(folder, "*", SearchOption.TopDirectoryOnly)
            .Select(path => (Path: path, Name: Path.GetFileName(path)))
            .Where(child => child.Name.Length > 0 && !string.IsNullOrEmpty(child.Path))
            .Where(child => Array.Exists(ScatterImageDirectories,
                name => string.Equals(name, child.Name, StringComparison.OrdinalIgnoreCase)))
            .OrderBy(child => ScatterDirectoryRank(child.Name))
            .ThenBy(child => child.Path, StringComparer.OrdinalIgnoreCase);
        foreach (var child in children)
        {
            yield return child.Path;
        }
    }

    /// <summary>
    /// Ranks a resolved child directory by its declared recognition position, so <c>images</c> is searched
    /// before <c>IMAGES</c> when a filesystem keeps both names as distinct directories.
    /// <para>按声明的识别位置为已解析出的子目录排序，使文件系统把两个名字视为不同目录时，
    /// 先搜索 <c>images</c> 再搜索 <c>IMAGES</c>。</para>
    /// </summary>
    /// <param name="name">The on-disk directory name. <para>磁盘上的目录名。</para></param>
    /// <returns>The zero-based declaration rank, or the candidate count when the name is not recognised.
    /// <para>从零开始的声明序号；名字未识别时为候选数量。</para></returns>
    private static int ScatterDirectoryRank(string name)
    {
        for (var index = 0; index < ScatterImageDirectories.Length; index++)
        {
            if (string.Equals(ScatterImageDirectories[index], name, StringComparison.OrdinalIgnoreCase))
            {
                return index;
            }
        }

        return ScatterImageDirectories.Length;
    }

    /// <summary>
    /// Returns the only file in the folder with one of the given extensions, or <see langword="null"/> when the
    /// folder holds none or several so an ambiguous container never wins over explicit images.
    /// <para>返回目录内唯一一个具有给定扩展名的文件；没有或存在多个时返回 <see langword="null"/>，
    /// 避免含义不明的容器压过明确的镜像。</para>
    /// </summary>
    private static string? FindSingleFolderFile(string folder, params ReadOnlySpan<string> extensions)
    {
        string? single = null;
        var count = 0;
        foreach (var path in Directory.EnumerateFiles(folder, "*", SearchOption.TopDirectoryOnly))
        {
            var extension = Path.GetExtension(path);
            foreach (var candidate in extensions)
            {
                if (!extension.Equals(candidate, StringComparison.OrdinalIgnoreCase))
                {
                    continue;
                }

                count++;
                if (count > 1)
                {
                    return null;
                }

                single = path;
                break;
            }
        }

        return single;
    }

    /// <summary>
    /// Writes a folder load result to the side log: the image count when rows were produced, otherwise an explicit
    /// message carrying the full folder path so an unrecognized folder is still identifiable in the log.
    /// <para>把文件夹加载结果写入侧边日志：有行时写镜像数量，否则写一条携带完整文件夹路径的明确提示，
    /// 使未识别的文件夹仍能在日志中定位。</para>
    /// </summary>
    /// <param name="folder">Picked folder path. <para>所选文件夹路径。</para></param>
    /// <param name="count">Rows produced from the folder. <para>从该文件夹解析出的行数。</para></param>
    private void AppendFolderLoadResult(string folder, int count)
    {
        if (count > 0)
        {
            AppendLog($"{count} {_localizer.GetString("Flash_ImagesLoaded")}");
            return;
        }

        AppendLog(string.Format(CultureInfo.InvariantCulture,
            _localizer.GetString("Flash_FolderUnrecognized"), folder));
    }

    /// <summary>
    /// Applies a flat Qualcomm directory whose primary rawprogram manifests describe the images.
    /// <para>应用由主 rawprogram 清单描述的高通平铺目录。</para>
    /// </summary>
    /// <param name="folder">Package folder. <para>包目录。</para></param>
    /// <returns><see langword="true"/> when at least one image row was produced; a manifest-only folder that
    /// resolves no existing image falls back to the plain directory parser.
    /// <para>至少产生一行镜像时为 <see langword="true"/>；清单存在但解析不到任何现有镜像的目录回退到纯目录解析。</para></returns>
    private bool ApplyFlatEdlDirectory(string folder)
    {
        var bin = FlashBinPackage.Read(folder);
        if (bin.Images.Count == 0)
        {
            return false;
        }

        _flatBinPackage = true;
        ProgrammerCandidates = bin.Programmers;
        _edlProgrammer = bin.Programmer;
        _isCustomProgrammer = false;
        UpdateEdlProgrammerPickOptions();
        var rows = new List<FlashPartitionEntry>(bin.Images.Count);
        var positions = new Dictionary<FlashPartitionEntry, long>(bin.Images.Count);
        foreach (var image in bin.Images)
        {
            var row = new FlashPartitionEntry
            {
                Name = image.Partition,
                Command = "flash",
                FilePath = image.FilePath,
                FileName = Path.GetFileName(image.FilePath),
                Size = FormatByteSize(image.Length),
                StorageMedium = $"LUN {image.Program.PhysicalPartitionNumber}",
                Offset = DescribeProgramOffset(image.Program),
                IsSelected = false
            };
            rows.Add(row);
            positions[row] = ParseStartSectorOrder(image.Program.StartSector);
            _edlEntries.Add(row, image.Program);
        }

        OrderFolderRows(rows, positions);
        Partitions.Apply(0, rows);
        _edlBundleReady = bin.Programs.Count > 0 &&
            (bin.Programmers.Count > 0 || bin.InferredProgrammer is not null);
        if (bin.Programmers.Count > 1)
        {
            AppendLog($"{_localizer.GetString("Flash_EdlProgrammerChoice")}: {bin.Programmers.Count}");
        }

        SetInferredProgrammer(bin.InferredProgrammer);
        UpdateEdlButton();
        AppendLog($"{Partitions.Count} {_localizer.GetString("Flash_ImagesLoaded")}");
        return true;
    }

    /// <summary>
    /// Writes the inferred multi-image programmer mapping to the side log so a folder without a vendor manifest
    /// still shows what the name conventions recovered.
    /// <para>把推断出的多镜像 programmer 映射写入侧边日志，使没有厂商清单的目录仍能看到命名约定恢复出的内容。</para>
    /// </summary>
    /// <param name="inferred">The inferred mapping, or <see langword="null"/> when nothing was inferred.
    /// <para>推断出的映射；未推断出内容时为 <see langword="null"/>。</para></param>
    /// <summary>
    /// Keeps the inferred multi-image programmer mapping of the loaded package and validates it into an uploadable
    /// image set; a mapping that fails the programmer bounds stays a log note instead of a flash input.
    /// <para>保存已加载包推断出的多镜像 programmer 映射并校验为可上传镜像集合；未通过 programmer 限额的映射只留
    /// 日志，不进入刷写输入。</para>
    /// </summary>
    /// <param name="inferred">The inferred mapping, or null when the package carries its own manifest.
    /// <para>推断映射；包内自带清单时为 null。</para></param>
    private void SetInferredProgrammer(EdlInferredProgrammerManifest? inferred)
    {
        _inferredProgrammer = inferred;
        _inferredImageSet = null;
        if (inferred is null)
        {
            return;
        }

        try
        {
            _inferredImageSet = EdlProgrammerImageSet.FromImages(inferred.Directory, inferred.Images);
        }
        catch (Exception error) when (error is InvalidDataException or IOException or ArgumentException)
        {
            AppendLog($"{_localizer.GetString("Flash_EdlProgrammerInferredFailed")}: {error.Message}");
            return;
        }

        AppendLog(string.Format(CultureInfo.InvariantCulture,
            _localizer.GetString("Flash_EdlProgrammerInferred"), inferred.Images.Count));
    }

    /// <summary>
    /// Applies a MediaTek scatter package, listing its download targets and the erase-only partitions so the
    /// list order follows the storage's linear addresses instead of the scattered SYS indexes.
    /// <para>应用联发科 scatter 包：列出下载目标与仅擦除分区，使列表顺序按存储线性地址排列而不是 scatter 的
    /// SYS 索引。</para>
    /// </summary>
    /// <param name="path">Scatter file path. <para>scatter 文件路径。</para></param>
    private void ApplyMtkScatterFile(string path)
    {
        var resolution = MtkScatterPackage.Resolve(path, MtkScatterPackage.Read(path));
        _mtkResolution = resolution;
        var knownNames = new HashSet<string>(StringComparer.Ordinal);
        var rows = new List<FlashPartitionEntry>(resolution.Rows.Count);
        var positions = new Dictionary<FlashPartitionEntry, long>(resolution.Rows.Count);
        for (var index = 0; index < resolution.Rows.Count; index++)
        {
            var (partition, imagePath, length) = resolution.Rows[index];
            var row = new FlashPartitionEntry
            {
                Name = partition.Name,
                Command = "flash",
                FilePath = imagePath,
                FileName = Path.GetFileName(imagePath),
                Size = FormatByteSize(length),
                StorageMedium = resolution.StorageLabel,
                Offset = DescribeAddressOffset(partition.LinearStartAddress)
            };
            rows.Add(row);
            positions[row] = AddressOrder(partition.LinearStartAddress);
            _mtkRows[row] = index;
            _mtkPartitions[row] = partition;
            knownNames.Add(partition.Name);
        }

        var eraseOnlyRows = 0;
        foreach (var partition in MtkScatterPackage.ListEraseTargets(resolution.Storage))
        {
            if (!knownNames.Add(partition.Name))
            {
                continue;
            }

            var row = new FlashPartitionEntry
            {
                Name = partition.Name,
                Command = "erase",
                Size = FormatByteSize(partition.Size),
                StorageMedium = resolution.StorageLabel,
                Offset = DescribeAddressOffset(partition.LinearStartAddress)
            };
            rows.Add(row);
            positions[row] = AddressOrder(partition.LinearStartAddress);
            eraseOnlyRows++;
            _mtkPartitions[row] = partition;
        }

        OrderFolderRows(rows, positions);
        Partitions.Apply(0, rows);
        UpdateEdlButton();
        AppendLog($"{resolution.Rows.Count + eraseOnlyRows} {_localizer.GetString("Flash_ImagesLoaded")} · {resolution.StorageLabel}");
    }

    /// <summary>
    /// Lists an <c>.nb0</c>/<c>.ntpi</c> archive as rows that the extract action and the flash preparation
    /// resolve later.
    /// <para>把 <c>.nb0</c>/<c>.ntpi</c> 归档列成行，供后续提取动作与刷写准备解析。</para>
    /// </summary>
    /// <param name="path">Archive path. <para>归档路径。</para></param>
    /// <param name="cancellationToken">Token cancelling the listing. <para>取消列举的令牌。</para></param>
    private async Task ApplyVendorContainerAsync(string path, CancellationToken cancellationToken)
    {
        var entries = await FlashVendorContainerService.ListAsync(path, cancellationToken);
        _vendorPath = path;
        var rows = new List<FlashPartitionEntry>(entries.Count);
        foreach (var (name, archiveEntry, size) in entries)
        {
            _vendorEntries.Add(name, archiveEntry);
            rows.Add(new FlashPartitionEntry
            {
                Name = name,
                Size = FormatByteSize(size)
            });
        }

        Partitions.Apply(0, rows);
        SetControlEnabled("ExtractSelectedButton", entries.Count > 0);
        AppendLog($"{entries.Count} {_localizer.GetString("Flash_ImagesLoaded")}");
    }

    /// <summary>
    /// Whether the file is a Rockchip RKFW/RKAF container; detected through the registered handler so a package
    /// that does not use the <c>.img</c> name is still recognised before the single-image fallback runs.
    /// <para>文件是否为瑞芯微 RKFW/RKAF 容器；经已注册处理器识别，使不以 <c>.img</c> 命名的包
    /// 也能在单镜像兜底之前被识别。</para>
    /// </summary>
    /// <param name="path">Candidate file. <para>候选文件。</para></param>
    /// <returns><see langword="true"/> when the registry routes the file to the Rockchip container handler.
    /// <para>注册表把文件路由到瑞芯微容器处理器时为 <see langword="true"/>。</para></returns>
    internal static bool IsRockchipFirmwareFile(string path)
    {
        Firmware.Application.Formats.FirmwareFormatRegistry.RegisterAll();
        return Core.FormatDetector.Detect(path)?.FormatName == RockchipFirmwareFormatName;
    }

    /// <summary>Format name published by the Rockchip RKFW/RKAF handler; the handler type itself is internal to
    /// the firmware library, so detection is keyed on this stable public label.
    /// <para>瑞芯微 RKFW/RKAF 处理器公布的格式名；处理器类型是固件库内部类型，因此以这个稳定的公开标签识别。</para></summary>
    private const string RockchipFirmwareFormatName = "Rockchip RKAF/RKFW Firmware";

    /// <summary>
    /// Lists a recognised vendor bundle as extractable rows. Shared by the RKFW branch and the generic fallback so
    /// every registered vendor container reaches the page instead of the “unsupported package” log.
    /// <para>把已识别的厂商整包列为可提取行。RKFW 分支与通用回退共用，使每个已注册厂商容器都能进入页面，
    /// 而不是落入“不支持的刷机包类型”日志。</para>
    /// </summary>
    /// <param name="path">Container path. <para>容器路径。</para></param>
    /// <param name="cancellationToken">Cancels the structure analysis. <para>取消结构分析。</para></param>
    /// <returns><see langword="true"/> when rows were published. <para>已发布行时为 <see langword="true"/>。</para></returns>
    private async Task<bool> TryLoadGenericVendorAsync(string path, CancellationToken cancellationToken)
    {
        ContainerStructure structure;
        try
        {
            structure = await Task.Run(() => ContainerStructureAnalyzer.Analyze(path), cancellationToken)
                .ConfigureAwait(true);
        }
        catch (OperationCanceledException)
        {
            throw;
        }
        catch (Exception exception)
        {
            AppendError(exception);
            return false;
        }

        if (structure.Kind is not (ContainerKind.Vendor or ContainerKind.UpdateBin) || structure.Entries.Count == 0)
        {
            return false;
        }

        ApplyGenericVendor(structure, path);
        return true;
    }

    /// <summary>
    /// Applies an explicitly recognised vendor container, logging the standard unsupported-package message when it
    /// declares no selectable entry instead of silently producing a wrong single-image row.
    /// <para>应用显式识别的厂商容器；未声明可选条目时记录标准的“不支持的包”提示，而不是静默生成错误的单镜像行。</para>
    /// </summary>
    /// <param name="path">Container path. <para>容器路径。</para></param>
    /// <param name="cancellationToken">Cancels the structure analysis. <para>取消结构分析。</para></param>
    private async Task ApplyGenericVendorAsync(string path, CancellationToken cancellationToken)
    {
        var structure = await Task.Run(() => ContainerStructureAnalyzer.Analyze(path), cancellationToken)
            .ConfigureAwait(true);
        if (structure.Kind is not (ContainerKind.Vendor or ContainerKind.UpdateBin) || structure.Entries.Count == 0)
        {
            AppendLog(string.Format(CultureInfo.InvariantCulture,
                _localizer.GetString("Flash_UnsupportedPackage"), Path.GetFileName(path)));
            _loadedPath = string.Empty;
            return;
        }

        ApplyGenericVendor(structure, path);
    }

    /// <summary>Publishes the generic vendor rows and remembers the container for extraction.
    /// <para>发布通用厂商行并记住用于提取的容器。</para></summary>
    /// <param name="structure">Analyzed container structure. <para>已分析的容器结构。</para></param>
    /// <param name="path">Container path. <para>容器路径。</para></param>
    private void ApplyGenericVendor(ContainerStructure structure, string path)
    {
        _genericVendorPath = path;
        var rows = new List<FlashPartitionEntry>(structure.Entries.Count);
        foreach (var entry in structure.Entries)
        {
            rows.Add(new FlashPartitionEntry
            {
                Name = entry.Name,
                Command = "extract",
                Size = entry.SizeBytes > 0 ? FormatByteSize(entry.SizeBytes) : string.Empty
            });
        }

        Partitions.Apply(0, rows);
        SetControlEnabled("ExtractSelectedButton", rows.Count > 0);
        AppendLog($"{rows.Count} {_localizer.GetString("Flash_ImagesLoaded")}");
        UpdateEdlButton();
    }

    /// <summary>Maps extracted entry names to their published file paths.
    /// <para>把已提取条目名映射到发布后的文件路径。</para></summary>
    /// <param name="result">Extraction result. <para>提取结果。</para></param>
    /// <returns>Entry name to absolute path. <para>条目名到绝对路径的映射。</para></returns>
    private static Dictionary<string, string> BuildExtractionMap(ContainerExtractionResult result)
    {
        var map = new Dictionary<string, string>(StringComparer.OrdinalIgnoreCase);
        var count = Math.Min(result.Entries.Count, result.OutputPaths.Count);
        for (var index = 0; index < count; index++)
        {
            map[result.Entries[index]] = result.OutputPaths[index];
        }

        return map;
    }

    /// <summary>
    /// Sorts folder-derived rows with the storage medium as the primary key and the partition's physical position as
    /// the secondary key inside that medium, so a LUN 1 partition never interleaves with LUN 0; slot siblings stay
    /// adjacent only when they share a medium, because a cross-medium pair must not break the per-medium address order.
    /// <para>以存储介质为主键、介质内的物理位置为次键对目录解析出的行排序，使 LUN 1 的分区不会与 LUN 0 交错；
    /// 槽位兄弟项只在同一介质内相邻，因为跨介质的一对不能破坏按介质划分的地址顺序。</para>
    /// </summary>
    /// <param name="rows">Rows to reorder in place. <para>就地重排的行。</para></param>
    /// <param name="positions">Numeric storage position per row; missing rows sort after known ones.
    /// <para>每行在存储上的数值位置；缺失的行排在已知位置之后。</para></param>
    private static void OrderFolderRows(List<FlashPartitionEntry> rows,
        IReadOnlyDictionary<FlashPartitionEntry, long> positions)
    {
        if (rows.Count < 2)
        {
            return;
        }

        var items = new List<(FlashPartitionEntry Row, int Index, (int Kind, long Number, string Text) Medium,
            string Base, int Slot, long Position)>(rows.Count);
        for (var index = 0; index < rows.Count; index++)
        {
            var row = rows[index];
            var baseName = StripSlotSuffix(row.Name, out var slot);
            items.Add((row, index, MediumOrderKey(row.StorageMedium), baseName, slot,
                positions.TryGetValue(row, out var position) ? position : long.MaxValue));
        }

        var groupPositions = items
            .GroupBy(item => (item.Medium, item.Base))
            .ToDictionary(group => group.Key, group => group.Min(item => item.Position));
        var ordered = items
            .OrderBy(item => item.Medium)
            .ThenBy(item => groupPositions[(item.Medium, item.Base)])
            .ThenBy(item => item.Base, StringComparer.OrdinalIgnoreCase)
            .ThenBy(item => item.Slot)
            .ThenBy(item => item.Index)
            .Select(item => item.Row)
            .ToArray();
        rows.Clear();
        rows.AddRange(ordered);
    }

    /// <summary>
    /// Splits a trailing <c>_a</c>/<c>_b</c> slot suffix from a partition name and reports the slot rank so
    /// slot siblings share one grouping key.
    /// <para>从分区名中拆出尾部 <c>_a</c>/<c>_b</c> 槽位后缀并给出槽位次序，使同一槽位组的兄弟项共享分组键。</para>
    /// </summary>
    /// <param name="name">Partition name. <para>分区名。</para></param>
    /// <param name="slot">0 without a suffix, 1 for <c>_a</c> and 2 for <c>_b</c>.
    /// <para>无后缀为 0，<c>_a</c> 为 1，<c>_b</c> 为 2。</para></param>
    /// <returns>The name without its slot suffix. <para>去掉槽位后缀的名称。</para></returns>
    private static string StripSlotSuffix(string name, out int slot)
    {
        if (name.Length > 2 && name[^2] == '_' && name[^1] is 'a' or 'b' or 'A' or 'B')
        {
            slot = char.ToLowerInvariant(name[^1]) == 'b' ? 2 : 1;
            return name[..^2];
        }

        slot = 0;
        return name;
    }

    /// <summary>
    /// Turns a medium label into a comparable key: numeric <c>LUN n</c> labels order by number first, other
    /// labels follow in ordinal order.
    /// <para>把介质标签转成可比较的键：数值型 <c>LUN n</c> 按编号优先排序，其余标签按字典序排在后面。</para>
    /// </summary>
    private static (int Kind, long Number, string Text) MediumOrderKey(string medium)
    {
        var text = medium.Trim();
        if (text.Length > 4 && text.StartsWith("LUN ", StringComparison.OrdinalIgnoreCase) &&
            long.TryParse(text.AsSpan(4), NumberStyles.Integer, CultureInfo.InvariantCulture, out var lun))
        {
            return (0, lun, string.Empty);
        }

        if (long.TryParse(text, NumberStyles.Integer, CultureInfo.InvariantCulture, out var numeric))
        {
            return (0, numeric, string.Empty);
        }

        return (1, 0, text.ToUpperInvariant());
    }

    /// <summary>
    /// Parses a rawprogram <c>start_sector</c> into a comparable position: decimal, <c>0x</c> hexadecimal, and
    /// <c>NUM_DISK_SECTORS-</c> relative addresses are understood, while unknown text sorts last. Relative addresses
    /// keep their order by placing a larger distance from the disk end earlier, as it does on the storage.
    /// <para>把 rawprogram 的 <c>start_sector</c> 解析为可比较的位置：支持十进制、<c>0x</c> 十六进制与
    /// <c>NUM_DISK_SECTORS-</c> 相对地址，无法识别的文本排在最后。相对地址保持彼此先后：距磁盘末尾越远越靠前，
    /// 与存储上的实际位置一致。</para>
    /// </summary>
    private static long ParseStartSectorOrder(string startSector)
    {
        const string relativePrefix = "NUM_DISK_SECTORS-";
        var text = startSector.Trim().TrimEnd('.');
        if (text.StartsWith(relativePrefix, StringComparison.OrdinalIgnoreCase))
        {
            var fromEnd = text[relativePrefix.Length..].Trim();
            return long.TryParse(fromEnd, NumberStyles.Integer, CultureInfo.InvariantCulture, out var offset) &&
                offset >= 0 && offset < long.MaxValue - 1
                ? long.MaxValue - 1 - offset
                : long.MaxValue - 1;
        }

        if (text.StartsWith("0x", StringComparison.OrdinalIgnoreCase))
        {
            return long.TryParse(text.AsSpan(2), NumberStyles.HexNumber, CultureInfo.InvariantCulture, out var hex)
                ? hex : long.MaxValue;
        }

        return long.TryParse(text, NumberStyles.Integer, CultureInfo.InvariantCulture, out var value)
            ? value : long.MaxValue;
    }

    /// <summary>
    /// Renders the manifest offset the way the rest of the page renders offsets, falling back to the literal
    /// <c>start_sector</c> text when the sector size or the address cannot be resolved.
    /// <para>按页面统一方式显示清单偏移；扇区大小或地址无法解析时回退为字面 <c>start_sector</c> 文本。</para>
    /// </summary>
    private static string DescribeProgramOffset(RawProgramEntry program)
    {
        var sector = ParseStartSectorOrder(program.StartSector);
        if (sector >= long.MaxValue - 1 || program.SectorSizeInBytes <= 0)
        {
            return program.StartSector.Trim();
        }

        return sector > long.MaxValue / program.SectorSizeInBytes
            ? program.StartSector.Trim()
            : FormatByteSize(sector * program.SectorSizeInBytes);
    }

    /// <summary>
    /// Renders a scatter linear address as a byte offset.
    /// <para>把 scatter 线性地址显示为字节偏移。</para>
    /// </summary>
    private static string DescribeAddressOffset(ulong address)
        => address == 0 || address > (ulong)long.MaxValue ? string.Empty : FormatByteSize((long)address);

    /// <summary>
    /// Maps a scatter linear address onto the row's ordering position.
    /// <para>把 scatter 线性地址映射为行的排序位置。</para>
    /// </summary>
    private static long AddressOrder(ulong address)
        => address > (ulong)long.MaxValue ? long.MaxValue : (long)address;

    internal async void OnPackagePathLostFocus(object? sender, RoutedEventArgs e)
        => await LoadPackageAsync(PackagePath);

    internal async void OnExtractSelectedClick(object? sender, RoutedEventArgs e)
    {
        if (_busy || _confirming || _payloadPath is null && _remotePayloadUrl is null &&
            _superPath is null && _vendorPath is null && _oppoPath is null ||
            _superPath is null && _vendorPath is null && _oppoPath is null && _genericVendorPath is null ||
            TopLevel.GetTopLevel(Surface) is not { } topLevel) return;
        var selected = Partitions.Where(entry => entry.IsSelected).ToArray();
        if (selected.Length == 0) return;
        var folders = await topLevel.StorageProvider.OpenFolderPickerAsync(new FolderPickerOpenOptions
        {
            Title = _localizer.GetString("Flash_ExtractSelected"),
            AllowMultiple = false
        });
        if (_busy || _confirming || !string.Equals(PackagePath, _loadedPath, StringComparison.Ordinal) ||
            selected.Any(entry => !entry.IsSelected || !Partitions.Contains(entry)) ||
            folders.Count != 1 || folders[0].TryGetLocalPath() is not { } parent) return;
        using var cancellation = new CancellationTokenSource();
        _flashCancellation = cancellation;
        SetBusy(true);
        SetControlEnabled("ExtractSelectedButton", false);
        try
        {
            var names = selected.Select(entry => entry.Name).ToArray();
            Dictionary<string, string>? genericPaths = null;
            string output;
            if (_genericVendorPath is { } genericVendor)
            {
                var extracted = await Task.Run(() => ContainerEntryExtractor.ExtractAsync(
                    genericVendor, names, outputDirectory: parent, cancellationToken: cancellation.Token),
                    cancellation.Token).ConfigureAwait(true);
                genericPaths = BuildExtractionMap(extracted);
                output = parent;
            }
            else
            {
                output = _payloadPath is { } payload
                    ? await FlashPayloadService.ExtractAsync(payload, names, parent, cancellation.Token)
                    : _remotePayloadUrl is { } remote
                        ? await new FlashRemotePayloadService(RemoteHttpClient)
                            .ExtractAsync(remote, names, parent, cancellation.Token)
                    : _superPath is { } super
                        ? await FlashSuperService.ExtractAsync(super, names, parent, cancellation.Token)
                        : _vendorPath is { } vendor
                            ? await FlashVendorContainerService.ExtractAsync(vendor,
                                [.. names.Select(name => _vendorEntries[name])], parent, cancellation.Token)
                            : await FlashOppoContainerService.ExtractAsync(_oppoPath!,
                                [.. names.Select(name => _oppoEntries[name].Entry)], parent, cancellation.Token);
            }

            foreach (var entry in selected)
            {
                string path;
                if (genericPaths is not null)
                {
                    if (!genericPaths.TryGetValue(entry.Name, out path!) || !File.Exists(path))
                    {
                        throw new InvalidDataException(string.Format(CultureInfo.InvariantCulture,
                            _localizer.GetString("Flash_MissingExtractedImage"), entry.Name));
                    }
                }
                else
                {
                    var filename = _vendorPath is not null ? _vendorEntries[entry.Name]
                        : _oppoPath is not null ? _oppoEntries[entry.Name].OutputName
                        : entry.Name + ".img";
                    path = Path.Combine(output, filename);
                }

                entry.FilePath = path;
                entry.FileName = Path.GetFileName(path);
                entry.Size = FormatByteSize(new FileInfo(path).Length);
            }
            AppendLog(string.Format(_localizer.GetString("Flash_ExtractOutputPath"), output));
        }
        catch (OperationCanceledException) { AppendLog(_localizer.GetString("Flash_Canceled")); }
        catch (Exception ex) { AppendError(ex); }
        finally
        {
            SetBusy(false);
            _flashCancellation = null;
            SetControlEnabled("ExtractSelectedButton", true);
        }
    }

    internal async void OnBuildWiredPackageClick(object? sender, RoutedEventArgs e)
    {
        if (_busy || _confirming || _payloadPath is not { } payload || TopLevel.GetTopLevel(Surface) is not { } topLevel) return;
        var folders = await topLevel.StorageProvider.OpenFolderPickerAsync(new FolderPickerOpenOptions
        {
            Title = _localizer.GetString("Flash_BuildWiredPackage"),
            AllowMultiple = false
        });
        if (_busy || _confirming || !string.Equals(PackagePath, _loadedPath, StringComparison.Ordinal) ||
            _payloadPath != payload || folders.Count != 1 || folders[0].TryGetLocalPath() is not { } parent) return;
        using var cancellation = new CancellationTokenSource();
        _flashCancellation = cancellation;
        SetBusy(true);
        SetControlEnabled("BuildWiredPackageButton", false);
        try
        {
            var output = await FlashPayloadService.BuildPackageAsync(payload,
                [.. Partitions.Select(entry => entry.Name)], parent, cancellation.Token);
            AppendLog(string.Format(_localizer.GetString("Flash_WiredPackageOutputPath"), output));
        }
        catch (OperationCanceledException) { AppendLog(_localizer.GetString("Flash_Canceled")); }
        catch (Exception ex) { AppendError(ex); }
        finally
        {
            SetBusy(false);
            _flashCancellation = null;
            SetControlEnabled("BuildWiredPackageButton", _payloadPath is not null);
        }
    }

    /// <summary>
    /// Image operations section: it works on the loaded package rather than on the device, so the section stays present
    /// for every endpoint and its actions report whether the page currently offers them.
    /// <para>镜像操作分类：它作用于已加载的刷机包而不是设备，因此对任何端点都保持呈现，由动作自身表明页面当前是否提供它。</para>
    /// </summary>
    private void RegisterImageControlGates()
    {
        RegisterGate("ImageExpander", FlashControlGate.SectionHeader("ImageExpander"));
        RegisterGate("ImagePane", FlashControlGate.SharedAny("ImagePane", busyDisabled: true));
        RegisterGate("ExtractSelectedButton",
            FlashControlGate.SharedAny("ExtractSelectedButton", busyDisabled: true));
        RegisterGate("BuildWiredPackageButton",
            FlashControlGate.SharedAny("BuildWiredPackageButton", busyDisabled: true));
    }

    /// <summary>
    /// Applies the root options to the side pane: the panel is shown by the root check box itself, and the
    /// custom-package entries and the version list report their own availability inside it.
    /// <para>把 Root 选项应用到侧边栏：面板由 Root 复选框本身决定显隐，组内自定义包入口与版本列表各自表明可用性。</para>
    /// </summary>
    internal void UpdateRootControlsState()
    {
        var addRoot = Field<CheckBox>("AddRootBox").IsChecked == true;
        var sourceBox = Field<ComboBox>("RootFileSourceBox");
        var pathBox = Field<TextBox>("RootPackagePathBox");

        var customFile = sourceBox.SelectedIndex == RootCustomFileIndex;
        pathBox.IsEnabled = addRoot && customFile;
        SetControlEnabled("ChooseRootPackageButton", addRoot && customFile);
        var versionBox = Field<ComboBox>("RootVersionBox");
        versionBox.IsEnabled = addRoot && !customFile && _rootListCts is null;
        if (!addRoot)
        {
            CancelRootOperations();
            _rootLoadedSource = null;
            return;
        }

        if (!customFile) EnsureRootReleasesLoaded();
    }

    internal void OnRootFileSourceChanged(object? sender, SelectionChangedEventArgs e)
    {
        var custom = Field<ComboBox>("RootFileSourceBox").SelectedIndex == RootCustomFileIndex;
        if (!custom)
        {
            Field<TextBox>("RootPackagePathBox").Text = string.Empty;
        }

        ResetRootReleases();
        UpdateRootControlsState();
    }

    internal void OnReadbackSelectedClick(object? sender, RoutedEventArgs e)
    {
        if (SelectedDevice?.Protocol == DeviceProtocolKind.Mtk || _mtkResolution is not null)
        {
            OnMtkReadbackClick(sender, e);
        }
        else if (SelectedDevice?.Protocol == DeviceProtocolKind.Edl || _edlEntries.Count > 0)
        {
            OnEdlReadbackClick(sender, e);
        }
        else if (SelectedDevice?.Protocol == DeviceProtocolKind.Fastboot && IsSpacemiTSelected)
        {
            _ = RunSpacemiTReadbackAsync();
        }
        else if (SelectedDevice?.Protocol == DeviceProtocolKind.Sunxi)
        {
            _ = RunSunxiReadbackAsync();
        }
        else if (SelectedDevice?.Protocol == DeviceProtocolKind.Unisoc)
        {
            _ = RunUnisocReadbackAsync();
        }
        else
        {
            AppendLog(_localizer.GetString("Flash_ProtocolMismatch"));
        }
    }

    /// <summary>
    /// Reads the selected SpacemiT partitions back into a user-chosen directory: each selected row is pulled from the
    /// U-Boot fastboot gadget with the device's <c>oem read</c> + <c>upload</c> protocol and written to one PC file.
    /// A row whose package layout declares a partition size bounds the read at that size, because the U-Boot gadget
    /// answers a partition missing from the device GPT by reading the whole storage instead of failing. The folder
    /// picker, file naming, per-row progress, cancellation and failure handling follow the other read-back
    /// actions on this page; the fastboot session is leased by the device monitor for the whole run.
    /// <para>把所选进迭时空分区回读到用户目录：每个勾选行用设备端 <c>oem read</c> + <c>upload</c> 协议从 U-Boot
    /// fastboot gadget 拉取并写入一个 PC 文件。包布局声明了分区大小的行按该大小限定回读长度，因为 gadget 对设备 GPT
    /// 中不存在的分区的应答是读整盘而不是报错。目录选择、文件命名、逐行进度、取消与失败处理都沿用本页其它回读动作；
    /// fastboot 会话由设备监视器在整个运行期间租用。</para>
    /// </summary>
    private async Task RunSpacemiTReadbackAsync()
    {
        if (_busy || _confirming ||
            SelectedDevice is not { Protocol: DeviceProtocolKind.Fastboot } device ||
            !IsSpacemiTSelected ||
            TopLevel.GetTopLevel(Surface) is not Window owner)
        {
            return;
        }

        var selected = Partitions.Where(row => row.IsSelected && row.Name.Length > 0 && !row.IsScriptStep).ToArray();
        if (selected.Length == 0)
        {
            return;
        }

        var language = _localizer;
        var folders = await owner.StorageProvider.OpenFolderPickerAsync(new FolderPickerOpenOptions
        {
            Title = language.GetString("Flash_ReadbackSelected"),
            AllowMultiple = false
        }).ConfigureAwait(true);
        if (_busy || _confirming || folders.Count != 1 ||
            folders[0].TryGetLocalPath() is not { } destination)
        {
            return;
        }

        using var cancellation = new CancellationTokenSource();
        _flashCancellation = cancellation;
        SetBusy(true);
        SetRowsQueued(selected);
        try
        {
            await App.DeviceMonitor.RunSpacemiTReadbackAsync(device, async (session, token) =>
            {
                foreach (var row in selected)
                {
                    token.ThrowIfCancellationRequested();
                    SetRowRunning(row, "Flash_Status_Flashing");
                    var totalBytes = row.SizeBytes;
                    row.TransferBytes = totalBytes;
                    var progress = new Progress<long>(done =>
                    {
                        row.TransferredBytes = done;
                        if (totalBytes > 0)
                        {
                            var percent = (int)Math.Clamp(done * 100d / totalBytes, 0d, 100d);
                            if (row.IsIndeterminate)
                            {
                                row.IsIndeterminate = false;
                            }

                            if (percent == row.Percent)
                            {
                                return;
                            }

                            row.Percent = percent;
                            UpdateOverall();
                            return;
                        }

                        if (row.IsIndeterminate)
                        {
                            return;
                        }

                        row.IsIndeterminate = true;
                        UpdateOverall();
                    });
                    var outputPath = Path.Combine(destination,
                        row.FileName.Length > 0 ? row.FileName : $"{row.Name}.img");
                    using (var output = new FileStream(outputPath, FileMode.Create, FileAccess.Write, FileShare.None))
                    {
                        await Task.Run(
                            () => SpacemiTPartitionReader.Read(session, row.Name, output,
                                totalBytes > 0 ? totalBytes : null, progress, token),
                            token).ConfigureAwait(true);
                    }

                    AppendLog(string.Format(CultureInfo.InvariantCulture,
                        language.GetString("Flash_SpacemiTReadbackDone"), row.Name, outputPath));
                    SetRowFinished(row, success: true);
                }
            }, cancellation.Token).ConfigureAwait(true);
        }
        catch (OperationCanceledException)
        {
            MarkUnfinishedSkipped();
            AppendLog(language.GetString("Flash_Canceled"));
        }
        catch (Exception ex)
        {
            AppendError(ex);
            foreach (var row in selected.Where(row => row.State == FlashRowState.Running))
            {
                SetRowFinished(row, success: false);
            }
        }
        finally
        {
            MarkUnfinishedSkipped();
            UpdateOverall();
            SetBusy(false);
            _flashCancellation = null;
            UpdateEdlButton();
        }
    }

    /// <summary>
    /// Reboots an RKDL device through one DEVICE_RESET transaction after an explicit confirmation;
    /// the device re-enumerates, so the device list has to be refreshed before the next command.
    /// <para>经显式确认后通过一次 DEVICE_RESET 事务重启 RKDL 设备；设备会重新枚举，下一条命令前需要刷新
    /// 设备列表。</para>
    /// </summary>
    /// <param name="device">Target RKDL endpoint.<para>目标 RKDL 端点。</para></param>
    private async Task RunRkResetAsync(DetectedDevice device)
    {
        if (TopLevel.GetTopLevel(Surface) is not Window owner) return;
        var language = _localizer;
        _confirming = true;
        bool confirmed;
        try
        {
            confirmed = await DialogService.ConfirmAsync(owner,
                language.GetString("Device_RebootSystem"),
                device.DisplayName).ConfigureAwait(true);
        }
        finally
        {
            _confirming = false;
        }

        if (!confirmed) return;
        using var cancellation = new CancellationTokenSource();
        _flashCancellation = cancellation;
        SetBusy(true);
        try
        {
            await App.DeviceMonitor.RebootAsync(device, "system", cancellation.Token).ConfigureAwait(true);
            AppendLog(string.Format(language.GetString("Flash_OkResult"), "reboot"));
        }
        catch (OperationCanceledException) { AppendLog(language.GetString("Flash_Canceled")); }
        catch (Exception ex) { AppendError(ex); }
        finally
        {
            SetBusy(false);
            _flashCancellation = null;
            UpdateEdlButton();
        }
    }

    /// <summary>
    /// Loads a boot loader for the selected device: EDL sends the programmer the Qualcomm section names so the bootrom
    /// leaves Sahara and comes back up in Firehose, MTK uses the <c>loader</c> row when the grid carries one and
    /// otherwise picks a preloader (DA) package, and Rockchip validates the loader row, applies it, downloads it to
    /// the device and waits for the loader-stage re-enumeration.
    /// <para>为所选设备加载引导：EDL 发送高通分类指定的 programmer，使 bootrom 离开 Sahara 并以 Firehose 重新应答；
    /// MTK 在条目列表带 <c>loader</c> 行时使用该行，否则改为选择 preloader（DA）包；瑞芯微校验 loader 行、应用后下载到
    /// 设备，并等待 loader 阶段的重枚举。</para>
    /// </summary>
    /// <remarks>
    /// The EDL branch never opens a picker of its own: the Qualcomm section owns the programmer choice, and the
    /// load-boot button stays closed until that choice names a file. The picker fallbacks below belong to MTK alone.
    /// <para>EDL 分支绝不自行打开选择框：programmer 由高通分类负责，且在该选择给出文件之前发送引导按钮保持关闭。
    /// 下面的选择器回退只属于 MTK。</para>
    /// </remarks>
    internal async void OnLoadBootClick(object? sender, RoutedEventArgs e)
    {
        if (SelectedDevice is not { } device)
        {
            AppendLog(_localizer.GetString("Flash_LoadBootNoDevice"));
            return;
        }

        switch (device.Protocol)
        {
            case DeviceProtocolKind.Edl:
                await SendEdlProgrammerAsync(device).ConfigureAwait(true);
                break;
            case DeviceProtocolKind.Mtk:
                if (!await TryLoadBootFromLoaderRowAsync().ConfigureAwait(true))
                {
                    OnChooseMtkDaClick(sender, e);
                }

                break;
            case DeviceProtocolKind.Rkdl:
                await ChooseRkLoaderAsync();
                break;
            case DeviceProtocolKind.Fastboot when IsSpacemiTSelected:
                await SendSpacemiTBootChainAsync();
                break;
            default:
                AppendLog(_localizer.GetString("Flash_LoadBootUnsupported"));
                break;
        }
    }

    /// <summary>
    /// Sends the programmer the Qualcomm section names to the selected endpoint: the bootrom receives it over Sahara,
    /// leaves that state and comes back up running Firehose, which is what every later EDL action talks to.
    /// <para>把高通分类指定的 programmer 发送到所选端点：bootrom 经 Sahara 接收它，离开该状态并以 Firehose 重新应答，
    /// 后续每个 EDL 动作都与该状态通信。</para>
    /// </summary>
    /// <remarks>
    /// The image set the package inferred wins over the single file, because a multi-image programmer only uploads
    /// correctly as its whole set. A custom file replaces the set, which is why the two are read together through
    /// <see cref="EffectiveEdlProgrammerImages"/> and <see cref="EffectiveEdlProgrammer"/>; an already configured session
    /// answers with its Firehose instance instead of uploading a second time.
    /// <para>包内推断出的多镜像集合优先于单文件，因为多镜像 programmer 只有整组上传才正确。自选文件替换该集合，因此两者一起经
    /// <see cref="EffectiveEdlProgrammerImages"/> 与 <see cref="EffectiveEdlProgrammer"/> 读取；已配置的会话直接返回其
    /// Firehose 实例，不会重复上传。</para>
    /// </remarks>
    /// <param name="device">The selected EDL endpoint. <para>所选 EDL 端点。</para></param>
    private async Task SendEdlProgrammerAsync(DetectedDevice device)
    {
        if (_busy || _confirming)
        {
            return;
        }

        var language = _localizer;
        if (!EdlProgrammerReady)
        {
            AppendLog(language.GetString("Flash_LoadBootNoProgrammer"));
            return;
        }

        if (!TryBuildEdlInitialization(out var initialization))
        {
            return;
        }

        using var cancellation = new CancellationTokenSource();
        _flashCancellation = cancellation;
        SetBusy(true);
        try
        {
            AppendLog(string.Format(CultureInfo.InvariantCulture, language.GetString("Flash_EdlLoaderUploading"),
                Path.GetFileName(EffectiveEdlProgrammer ?? string.Empty), EffectiveEdlProgrammerBytes()));

            await App.DeviceMonitor.RunEdlAsync(device, async session =>
            {
                await EdlMaintenanceOperations.InitializeSessionAsync(session, EffectiveEdlProgrammer,
                    initialization, EffectiveEdlProgrammerImages, cancellation.Token).ConfigureAwait(true);
                return true;
            }, cancellation.Token).ConfigureAwait(true);

            AppendLog(string.Format(CultureInfo.InvariantCulture, language.GetString("Flash_LoadBootEdlDone"),
                Path.GetFileName(EffectiveEdlProgrammer ?? string.Empty)));
        }
        catch (OperationCanceledException)
        {
            AppendLog(language.GetString("Flash_Canceled"));
        }
        catch (Exception ex)
        {
            AppendError(ex);
        }
        finally
        {
            _flashCancellation = null;
            SetBusy(false);
            UpdateEdlButton();
        }
    }

    /// <summary>
    /// Size of the programmer the Qualcomm section names, in bytes, for the upload log line; a multi-image set reports
    /// the sum of its images, and an unreadable file reports zero rather than failing the action before it starts.
    /// <para>高通分类指定的 programmer 字节数，用于上传日志；多镜像集合报告其镜像之和，不可读的文件报告零而不是在动作开始前失败。</para>
    /// </summary>
    /// <returns>The programmer size in bytes, or zero. <para>programmer 字节数；不可读时为 0。</para></returns>
    private long EffectiveEdlProgrammerBytes()
    {
        if (EffectiveEdlProgrammerImages is { } set)
        {
            return set.Images.Sum(image => image.LengthBytes);
        }

        try
        {
            return EffectiveEdlProgrammer is { Length: > 0 } path && File.Exists(path)
                ? new FileInfo(path).Length
                : 0;
        }
        catch (IOException)
        {
            return 0;
        }
        catch (UnauthorizedAccessException)
        {
            return 0;
        }
    }

    /// <summary>
    /// Loads the loader row from the entries grid as the Rockchip boot: the row whose command is <c>loader</c>
    /// supplies the file, which is validated, applied and transferred to the device, and the page waits for the
    /// loader-stage re-enumeration.
    /// <para>把条目列表中命令为 <c>loader</c> 的行加载为瑞芯微引导：由该行提供文件，页面检查、应用并传输到设备，
    /// 并等待 loader 阶段的重枚举。</para>
    /// </summary>
    private async Task ChooseRkLoaderAsync()
    {
        if (_busy || _confirming) return;
        if (SelectedDevice is not { Protocol: DeviceProtocolKind.Rkdl } device)
        {
            AppendLog(_localizer.GetString("Flash_DeviceNotConnected"));
            return;
        }

        var row = Partitions.FirstOrDefault(entry =>
            entry.Command == LoaderCommand && entry.FilePath.Length > 0);
        if (row is not { } loaderRow)
        {
            AppendLog(_localizer.GetString("Flash_LoadBootNoLoaderRow"));
            return;
        }

        AppendLog(string.Format(CultureInfo.InvariantCulture,
            _localizer.GetString("Flash_LoadBootRkApplying"), loaderRow.FilePath));
        using var cancellation = new CancellationTokenSource();
        _flashCancellation = cancellation;
        SetBusy(true);
        try
        {
            var valid = await ValidateRkLoaderFileAsync(loaderRow.FilePath, cancellation.Token).ConfigureAwait(true);
            UpdateSpecialFileRowStatus(loaderRow, valid);
            if (!valid)
            {
                return;
            }

            ApplyRkLoaderPath(loaderRow.FilePath);
            await DownloadRkLoaderAsync(device, cancellation.Token).ConfigureAwait(true);
        }
        catch (OperationCanceledException) { AppendLog(_localizer.GetString("Flash_Canceled")); }
        catch (Exception ex) { AppendError(ex); }
        finally
        {
            SetBusy(false);
            _flashCancellation = null;
            UpdateEdlButton();
        }
    }

    internal async void OnChooseRootPackageClick(object? sender, RoutedEventArgs e)
    {
        if (_busy || _confirming || TopLevel.GetTopLevel(Surface) is not { } topLevel) return;
        var files = await topLevel.StorageProvider.OpenFilePickerAsync(new FilePickerOpenOptions
        {
            Title = _localizer.GetString("Flash_ChooseRootPackage"),
            AllowMultiple = false,
            FileTypeFilter = [FilePickerFileTypes.All]
        });
        if (_busy || _confirming || files.Count != 1 || files[0].TryGetLocalPath() is not { } path) return;
        using var cancellation = new CancellationTokenSource();
        _flashCancellation = cancellation;
        SetBusy(true);
        _rootPackagePath = null;
        try
        {
            var validation = await RootPatchPackageService.Shared.ValidateAsync(path, cancellationToken: cancellation.Token);
            if (!validation.IsSupported || validation.Detection is null ||
                !FlashRootImage.IsSupportedPackage(validation.Detection))
            {
                throw new InvalidDataException(
                    _localizer.GetString("Flash_RootPackageUnsupported"));
            }
            _rootPackagePath = validation.Path;
            Field<TextBox>("RootPackagePathBox").Text = path;
            Field<ComboBox>("RootFileSourceBox").SelectedIndex = 5;
            SetControlEnabled("AddRootBox", true);
            Field<CheckBox>("AddRootBox").IsChecked = true;
            ToolTip.SetTip(Field<Button>("ChooseRootPackageButton"), path);
            AppendLog(string.Format(CultureInfo.InvariantCulture,
                _localizer.GetString("Flash_Log_FileChosen"), Path.GetFileName(path)));
        }
        catch (OperationCanceledException) { AppendLog(_localizer.GetString("Flash_Canceled")); }
        catch (Exception ex) { AppendError(ex); }
        finally { SetBusy(false); _flashCancellation = null; UpdateRootControlsState(); }
    }

    /// <remarks>
    /// One pick runs one check: the re-check a property change would start is suppressed while the row fields
    /// are written, and a special row is then checked once here.
    /// <para>一次选择只检查一次：写入路径期间抑制属性变化触发的重查，之后由本方法为特殊行检查一次。</para>
    /// A loader row is held to the same strictness as the load-boot entry: the file is parsed with the grammar
    /// the selected device imposes and only an accepted one is applied, so a damaged file never reaches the
    /// flash gating.
    /// <para>与「加载引导」入口同一严格度：按所选设备解析通过才指向新文件，坏文件不进入刷写门控。</para>
    /// </remarks>
    internal async void OnChoosePartitionImageClick(object? sender, RoutedEventArgs e)
    {
        if (_busy || _confirming || sender is not Control { DataContext: FlashPartitionEntry entry } ||
            !(entry.AcceptsFile || entry.Command is LoaderCommand or ParameterCommand) ||
            TopLevel.GetTopLevel(Surface) is not { } topLevel)
        {
            return;
        }

        var unisocRow = _unisocPackage && Partitions.Contains(entry);

        var files = await topLevel.StorageProvider.OpenFilePickerAsync(new FilePickerOpenOptions
        {
            Title = _localizer.GetString(entry.Command == LoaderCommand
                ? "Flash_EdlChooseLoaderFile"
                : "Flash_ChooseFile"),
            AllowMultiple = false,
            FileTypeFilter = entry.Command == LoaderCommand
                ? [CreateLoaderRowFileType(), FilePickerFileTypes.All]
                : [FilePickerFileTypes.All]
        });
        if (_busy || _confirming || !Partitions.Contains(entry) ||
            files.Count != 1 || files[0].TryGetLocalPath() is not { } path || !File.Exists(path))
        {
            return;
        }

        var special = entry.Command is LoaderCommand or ParameterCommand;
        _suppressSpecialFileRowCheck = special;
        try
        {
            entry.FilePath = path;
            entry.FileName = Path.GetFileName(path);
            if (unisocRow)
            {
                _unisocExternalRows.Add(entry);
            }
            var length = new FileInfo(path).Length;
            entry.Size = entry.Command == LoaderCommand
                ? DescribeLoaderRowSize(path, length)
                : FormatByteSize(length);
            if (entry.Step is { } step)
            {
                entry.Step = step with { ImagePath = path, ImageLength = length };
            }
        }
        finally
        {
            _suppressSpecialFileRowCheck = false;
        }

        if (unisocRow)
        {
            UpdateSpecialFileRowStatus(entry);
            return;
        }

        if (!special)
        {
            await SyncPickedFileIntoGeneratedPackageAsync(entry, path).ConfigureAwait(true);
        }

        if (entry.Command != LoaderCommand)
        {
            UpdateSpecialFileRowStatus(entry);
            return;
        }

        SpecialFileRowCheck = UpdateLoaderRowStatusAsync(entry);
        await SpecialFileRowCheck.ConfigureAwait(true);
    }

    private DeviceInfo? _observedDeviceInfo;

    private void UpdateObservedDeviceInfo()
    {
        var current = _deviceViewModel?.SelectedDevice;
        if (ReferenceEquals(_observedDeviceInfo, current))
        {
            return;
        }

        if (_observedDeviceInfo is not null)
        {
            _observedDeviceInfo.PropertyChanged -= OnDeviceInfoPropertyChanged;
        }

        _observedDeviceInfo = current;
        if (_observedDeviceInfo is not null)
        {
            _observedDeviceInfo.PropertyChanged += OnDeviceInfoPropertyChanged;
        }
    }

    private void OnDeviceInfoPropertyChanged(object? sender, PropertyChangedEventArgs e)
    {
        if (e.PropertyName is nameof(DeviceInfo.IsUserspace) or nameof(DeviceInfo.State)
            or nameof(DeviceInfo.IsFastbootd) or nameof(DeviceInfo.EdlProtocol))
        {
            UpdateEdlButton();
        }
    }

    private DetectedDevice? _lastObservedDevice;

    /// <summary>
    /// Collapses every side section so switching to the page always presents a fully collapsed sidebar; sections
    /// expand again only through the user's own toggles, a device switch or a package load.
    /// <para>收起全部侧边分类，使切入页面时侧边栏总是全部折叠；此后只有用户自己的切换、设备更换或刷机包载入才会再展开分类。</para>
    /// </summary>
    internal void CollapseAllSections()
    {
        if (_surface is null) return;
        Field<Expander>("EdlExpander").IsExpanded = false;
        Field<Expander>("MtkExpander").IsExpanded = false;
        Field<Expander>("RkExpander").IsExpanded = false;
        Field<Expander>("SunxiExpander").IsExpanded = false;
        Field<Expander>("AmlogicExpander").IsExpanded = false;
        Field<Expander>("UnisocExpander").IsExpanded = false;
        Field<Expander>("ImageExpander").IsExpanded = false;
    }

    /// <summary>
    /// Expands the side section the selected device's protocol owns and leaves every other section as the user left it,
    /// so selecting a device never hides the sections that do not match it; a page without a device keeps the persisted
    /// expansion untouched.
    /// <para>展开所选设备协议对应的侧边分类，并保持其他分类为用户留下的状态，使选中设备不会隐藏不匹配的分类；
    /// 没有设备的页面保持已持久化的展开状态不变。</para>
    /// </summary>
    /// <param name="protocol">Protocol of the selected device; <see langword="null"/> means nothing is selected.
    /// <para>所选设备的协议；<see langword="null"/> 表示未选中设备。</para></param>
    internal void ExpandDeviceProtocolSection(DeviceProtocolKind? protocol)
    {
        if (_surface is null) return;
        if (protocol is DeviceProtocolKind.Edl)
        {
            Field<Expander>("EdlExpander").IsExpanded = true;
        }
        else if (protocol is DeviceProtocolKind.Mtk)
        {
            Field<Expander>("MtkExpander").IsExpanded = true;
        }
        else if (protocol is DeviceProtocolKind.Rkdl)
        {
            Field<Expander>("RkExpander").IsExpanded = true;
        }
        else if (protocol is DeviceProtocolKind.Sunxi)
        {
            Field<Expander>("SunxiExpander").IsExpanded = true;
        }
        else if (protocol is DeviceProtocolKind.Unisoc)
        {
            Field<Expander>("UnisocExpander").IsExpanded = true;
        }
        else if (protocol is DeviceProtocolKind.Amlogic)
        {
            Field<Expander>("AmlogicExpander").IsExpanded = true;
        }
    }

    private void OnGlobalDeviceChanged(object? sender, PropertyChangedEventArgs e)
    {
        if (e.PropertyName == nameof(DeviceViewModel.SelectedDevice))
        {
            var currentDevice = SelectedDevice;
            if (!ReferenceEquals(_lastObservedDevice, currentDevice) ||
                _lastObservedDevice?.Protocol != currentDevice?.Protocol)
            {
                _lastObservedDevice = currentDevice;
                ExpandDeviceProtocolSection(currentDevice?.Protocol);
                ResetRkStorageOptions();
                RestoreDeviceStatus(currentDevice?.Key);
                RefreshSunxiDeviceStatus();
                RefreshUnisocDeviceStatus();
                RefreshAmlogicDeviceStatus();
                RefreshTegraDeviceStatus();
            }

            UpdateObservedDeviceInfo();
            UpdateEdlButton();
            RefreshAdbSuGate();
        }
    }

    private void UpdateEdlButton()
    {
        UpdateModeVisibility();
        RefreshDeviceUiGate();
    }

    /// <summary>
    /// Clears the package programmer candidates and picker; an ambiguous state keeps no implicit default.
    /// <para>清空包内 programmer 候选与选择控件；歧义状态不保留任何隐式默认值。</para>
    /// </summary>
    private void ResetEdlProgrammer()
    {
        _edlProgrammer = null;
        ProgrammerCandidates = [];
        _isCustomProgrammer = false;
        _edlProgrammerOverride = null;
        _inferredProgrammer = null;
        _inferredImageSet = null;
        UpdateEdlProgrammerPickOptions();
    }

    /// <summary>
    /// Builds the EDL startup requirements from the page; outputs null when no compatibility switch, signature
    /// file or storage target is requested and every timeout keeps its default.
    /// <para>按界面选择构造 EDL 启动要求：未请求任何兼容开关、签名文件或存储介质目标且超时保持默认时输出 null。</para>
    /// </summary>
    /// <param name="initialization">The startup requirements, or <see langword="null"/> when the session needs
    /// none. <para>启动要求；会话无需任何要求时为 <see langword="null"/>。</para></param>
    /// <returns><see langword="false"/> when the selected signature file could not be read and the caller must
    /// abort instead of starting without it.
    /// <para>所选签名文件无法读取、调用方必须中止而不是在不带签名的情况下启动时为 <see langword="false"/>。</para></returns>
    private bool TryBuildEdlInitialization(out EdlInitializationOptions? initialization)
    {
        initialization = null;
        if (!TryLoadEdlSignature(out var signature))
        {
            return false;
        }

        WarnIfProgrammerRequiresSignature(signature is { Length: > 0 });
        var qudRecovery = Field<CheckBox>("EdlQudRecoveryBox").IsChecked == true;
        var pendingCompletion = Field<CheckBox>("EdlPendingCompletionBox").IsChecked == true;
        var streamDload = Field<CheckBox>("EdlAllowStreamDloadBox").IsChecked == true;
        var skipResponse = Field<CheckBox>("EdlSkipResponseBox").IsChecked == true;
        var storagePolicy = StoragePolicyForSelection(Field<ComboBox>("EdlStorageTypeBox").SelectedIndex);
        initialization = qudRecovery || pendingCompletion || streamDload || skipResponse || signature is { Length: > 0 }
            || storagePolicy is not null
            ? new EdlInitializationOptions
            {
                QudHelloRecoveryEnabled = qudRecovery,
                AllowSingleFirehosePendingCompletion = pendingCompletion,
                AllowStreamDload = streamDload,
                SkipResponseOnReadWrite = skipResponse,
                VendorAuthSignature = signature,
                StoragePolicy = storagePolicy
            }
            : null;
        return true;
    }

    /// <summary>
    /// Maps the storage-target picker selection to the policy the session configures with.
    /// <para>把存储介质目标选择框的选中项映射为会话配置时使用的策略。</para>
    /// </summary>
    /// <param name="selectedIndex">Selected picker index; negative while the picker is not attached.
    /// <para>选择框的选中索引；未附加界面时为负值。</para></param>
    /// <returns>The declared medium and its single permitted fallback, or <see langword="null"/> when the
    /// selection leaves the session default in place. The returned policy is what keeps the page from silently
    /// programming a medium the user did not choose.
    /// <para>声明的介质及其唯一允许的回退介质；选择沿用会话默认时为 <see langword="null"/>。返回的策略使页面
    /// 无法在未声明的隐情下刷写用户未选择的介质。</para></returns>
    internal static FirehoseStoragePolicy? StoragePolicyForSelection(int selectedIndex) => selectedIndex switch
    {
        0 => null,
        1 => new FirehoseStoragePolicy(FirehoseStorageType.Ufs),
        2 => new FirehoseStoragePolicy(FirehoseStorageType.Emmc),
        3 => new FirehoseStoragePolicy(FirehoseStorageType.Spinor),
        4 => new FirehoseStoragePolicy(FirehoseStorageType.Nand),
        5 => new FirehoseStoragePolicy(FirehoseStorageType.Nvme),
        _ => null
    };


    /// <summary>
    /// Advances the session to the configured Firehose state with the selected programmer and startup
    /// requirements, reused by the single-operation erase and read-back paths; an already configured session
    /// without startup requirements is reused as-is.
    /// <para>用当前所选 programmer 与启动要求把会话推进到 Firehose 配置态，供擦除、回读等单项操作复用；
    /// 已配置且无启动要求时直接复用现有配置。</para>
    /// </summary>
    private async Task<FirehoseProtocol> ConfigureEdlAsync(EdlSession session,
        EdlInitializationOptions? initialization, CancellationToken cancellationToken)
    {
        ArgumentNullException.ThrowIfNull(session);
        if (initialization is null && session.IsConfigured && session.Firehose is { } existing)
        {
            return existing;
        }

        var imageSet = EffectiveEdlProgrammerImages;
        if (imageSet is not null)
        {
            await EdlMaintenanceOperations.InitializeSessionAsync(session, null, initialization, imageSet,
                cancellationToken).ConfigureAwait(true);
        }
        else
        {
            await EdlMaintenanceOperations.InitializeSessionAsync(session, EffectiveEdlProgrammer, initialization, null,
                cancellationToken).ConfigureAwait(true);
        }
        return session.Firehose ?? throw new InvalidOperationException(
            "The EDL session has no Firehose protocol instance. EDL 会话缺少 Firehose 实例。");
    }

    internal void UpdateEdlProgrammerPickOptions()
    {
        if (_surface is null) return;
        var pickBox = Field<ComboBox>("EdlProgrammerPickBox");
        var customText = _localizer.GetString("Flash_EdlCustomFile");
        var items = ProgrammerCandidates.Select(Path.GetFileName).Concat([customText]).ToArray();
        var previousCustom = _isCustomProgrammer;
        var previousEdl = _edlProgrammer;
        pickBox.ItemsSource = items;

        if (previousCustom)
        {
            pickBox.SelectedIndex = items.Length - 1;
        }
        else if (previousEdl is not null)
        {
            var idx = -1;
            for (var i = 0; i < ProgrammerCandidates.Count; i++)
            {
                if (string.Equals(ProgrammerCandidates[i], previousEdl, StringComparison.OrdinalIgnoreCase))
                {
                    idx = i;
                    break;
                }
            }
            pickBox.SelectedIndex = idx;
        }
        else
        {
            pickBox.SelectedIndex = -1;
        }

        UpdateEdlProgrammerUiState();
    }

    internal void UpdateEdlProgrammerUiState()
    {
        if (_surface is null) return;
        var pathBox = Field<TextBox>("EdlProgrammerPathBox");
        var chooseButton = Field<Button>("EdlChooseProgrammerButton");
        if (_isCustomProgrammer)
        {
            pathBox.Text = _edlProgrammerOverride ?? string.Empty;
            ToolTip.SetTip(pathBox, _edlProgrammerOverride ?? string.Empty);
            SetControlEnabled("EdlProgrammerPathBox", true);
            SetControlEnabled("EdlChooseProgrammerButton", true);
        }
        else
        {
            pathBox.Text = _edlProgrammer ?? string.Empty;
            ToolTip.SetTip(pathBox, _edlProgrammer ?? string.Empty);
            SetControlEnabled("EdlProgrammerPathBox", false);
            SetControlEnabled("EdlChooseProgrammerButton", false);
        }
    }

    /// <summary>
    /// Qualcomm EDL section: its controls answer only on an EDL endpoint, so the pane carries the section's own condition
    /// and reports itself unusable for every other device while staying present.
    /// <para>高通 EDL 分类：其控件只在 EDL 端点上应答，因此由该面板持有本分类自身的条件，并在其他设备下仅表明自身不可用而保持呈现。</para>
    /// </summary>
    private void RegisterEdlControlGates()
    {
        RegisterGate("EdlExpander", FlashControlGate.SectionHeader("EdlExpander"));
        RegisterGate("EdlPane", FlashControlGate.Section("EdlPane", FlashDeviceMode.Edl, busyDisabled: true));
        RegisterGate("EdlChooseProgrammerButton",
            FlashControlGate.Section("EdlChooseProgrammerButton", FlashDeviceMode.Edl));
        RegisterGate("EdlSignaturePathBox",
            FlashControlGate.Section("EdlSignaturePathBox", FlashDeviceMode.Edl));
        RegisterGate("EdlChooseSignatureButton",
            FlashControlGate.Section("EdlChooseSignatureButton", FlashDeviceMode.Edl));
        RegisterGate("EdlClearSignatureButton",
            FlashControlGate.Section("EdlClearSignatureButton", FlashDeviceMode.Edl));
        RegisterGate("EdlSetBootableButton",
            FlashControlGate.Section("EdlSetBootableButton", FlashDeviceMode.Edl));
        RegisterGate("EdlPartitionDigestButton",
            FlashControlGate.Section("EdlPartitionDigestButton", FlashDeviceMode.Edl));
        RegisterGate("EdlBootImageBox",
            FlashControlGate.Section("EdlBootImageBox", FlashDeviceMode.Edl));
        RegisterGate("EdlBootImageButton",
            FlashControlGate.Section("EdlBootImageButton", FlashDeviceMode.Edl));
        RegisterGate("EdlRebootTargetBox",
            FlashControlGate.Section("EdlRebootTargetBox", FlashDeviceMode.Edl));
        RegisterGate("EdlRebootTargetButton",
            FlashControlGate.Section("EdlRebootTargetButton", FlashDeviceMode.Edl));
        RegisterGate("EdlReadLunButton", FlashControlGate.Section("EdlReadLunButton", FlashDeviceMode.Edl));
        RegisterGate("EdlResetButton", FlashControlGate.Section("EdlResetButton", FlashDeviceMode.Edl));
        UpdateEdlRebootTargetOptions();
    }

    /// <summary>
    /// Picks a programmer file overriding the package-supplied one for later EDL work.
    /// <para>选择用于覆盖包内 programmer 的引导文件；覆盖只影响后续 EDL 刷写与回读。</para>
    /// </summary>
    /// <remarks>
    /// An oversized candidate is refused at pick time with the same bounded ceiling as the programmer folder
    /// scan, instead of reaching session initialization.
    /// <para>超大的候选在选择时即按与 programmer 目录扫描同一量级的有界上限拒绝，不进入会话初始化。</para>
    /// The picked file must take effect at once: the picker is moved to the custom row, otherwise
    /// <c>EffectiveEdlProgrammer</c> keeps reading the package candidate.
    /// <para>选中的文件必须立刻生效：把候选框切到自选档，否则 <c>EffectiveEdlProgrammer</c> 仍读取包内候选。</para>
    /// A multi-image manifest is admitted here as well, because a programmer spread over several Sahara image
    /// identifiers has to be selectable from the same entry that selects a single image.
    /// <para>多镜像清单在此同样被接纳，因为分散在多个 Sahara 镜像标识上的 programmer 必须能从这个选择入口
    /// 选中，而不是只能选单镜像。</para>
    /// </remarks>
    internal async void OnEdlChooseProgrammerClick(object? sender, RoutedEventArgs e)
    {
        if (_busy || _confirming || TopLevel.GetTopLevel(Surface) is not { } topLevel) return;
        var files = await topLevel.StorageProvider.OpenFilePickerAsync(new FilePickerOpenOptions
        {
            Title = _localizer.GetString("Flash_EdlChooseCustomProgrammer"),
            AllowMultiple = false,
            FileTypeFilter = [CreateLoaderRowFileType(), FilePickerFileTypes.All]
        });
        if (_busy || _confirming || files.Count != 1 || files[0].TryGetLocalPath() is not { } path) return;
        var length = File.Exists(path) ? new FileInfo(path).Length : 0;
        if (SaharaProgrammerManifest.IsManifestPath(path))
        {
            if (!await ValidateEdlProgrammerManifestAsync(path).ConfigureAwait(true))
            {
                return;
            }
        }
        else if (length is 0 or > MaximumProgrammerFileBytes)
        {
            AppendLog(string.Format(CultureInfo.InvariantCulture,
                _localizer.GetString("Flash_EdlProgrammerTooLarge"), Path.GetFileName(path)));
            return;
        }

        _edlProgrammerOverride = path;
        if (_edlProgrammerOverride is not null)
        {
            _isCustomProgrammer = true;
            _edlProgrammer = null;
            Field<ComboBox>("EdlProgrammerPickBox").SelectedIndex = ProgrammerCandidates.Count;
        }

        UpdateEdlProgrammerUiState();
        if (_edlProgrammerOverride is { } selected)
        {
            AppendLog(string.Format(CultureInfo.InvariantCulture,
                _localizer.GetString("Flash_Log_ProgrammerChosen"), Path.GetFileName(selected)));
        }
        UpdateEdlButton();
    }

    /// <summary>
    /// Validates a picked multi-image programmer manifest before it becomes the custom programmer, so a manifest
    /// with an unresolvable reference is refused at pick time instead of failing at session initialization.
    /// <para>在成为自选 programmer 之前校验选中的多镜像清单，使引用解析不出的清单在选择时即被拒绝，而不是在
    /// 会话初始化时才失败。</para>
    /// </summary>
    /// <param name="path">The picked manifest path. <para>选中的清单路径。</para></param>
    /// <returns><see langword="true"/> when the manifest resolved every referenced image and its total stays inside
    /// the programmer ceiling.<para>清单解析出全部被引用镜像且总体积未超过 programmer 上限时为
    /// <see langword="true"/>。</para></returns>
    private async Task<bool> ValidateEdlProgrammerManifestAsync(string path)
    {
        try
        {
            var images = await Task.Run(() => SaharaProgrammerManifest.Read(path)).ConfigureAwait(true);
            var total = images.Sum(image => image.LengthBytes);
            if (total > MaximumProgrammerFileBytes)
            {
                AppendLog(string.Format(CultureInfo.InvariantCulture,
                    _localizer.GetString("Flash_EdlProgrammerTooLarge"), Path.GetFileName(path)));
                return false;
            }

            AppendLog(string.Format(CultureInfo.InvariantCulture,
                _localizer.GetString("Flash_EdlLoaderManifest"), images.Count,
                string.Join(", ", images.Select(image => image.ImageId.ToString("X", CultureInfo.InvariantCulture)))));
            return true;
        }
        catch (Exception exception) when (exception is IOException or InvalidDataException or ArgumentException
            or UnauthorizedAccessException or System.Xml.XmlException)
        {
            AppendLog(string.Format(CultureInfo.InvariantCulture,
                _localizer.GetString("Flash_EdlLoaderManifestInvalid"), exception.Message));
            return false;
        }
    }

    internal void OnEdlProgrammerPickChanged(object? source, SelectionChangedEventArgs e)
    {
        var index = Field<ComboBox>("EdlProgrammerPickBox").SelectedIndex;
        if (index >= 0 && index < ProgrammerCandidates.Count)
        {
            _isCustomProgrammer = false;
            _edlProgrammer = ProgrammerCandidates[index];
        }
        else if (index >= 0 && index == ProgrammerCandidates.Count)
        {
            _isCustomProgrammer = true;
            _edlProgrammer = null;
        }
        else
        {
            _isCustomProgrammer = false;
            _edlProgrammer = null;
        }
        UpdateEdlProgrammerUiState();
        UpdateEdlButton();
    }

    internal async void OnRkEnterMaskromClick(object? sender, RoutedEventArgs e)
    {
        if (_busy || _confirming) return;
        if (SelectedDevice is not { Protocol: DeviceProtocolKind.Rkdl } device)
        {
            AppendLog(_localizer.GetString("Flash_DeviceNotConnected"));
            return;
        }

        using var cancellation = new CancellationTokenSource();
        _flashCancellation = cancellation;
        SetBusy(true);
        try
        {
            AppendLog(_localizer.GetString("Flash_RkEnterMaskrom"));
            await App.DeviceMonitor.RunRkdlAsync(device, async session =>
            {
                await RockchipOperations.RebootMaskRomAsync(session, cancellation.Token).ConfigureAwait(true);
                return true;
            }, cancellation.Token).ConfigureAwait(true);
            AppendLog(_localizer.GetString("Flash_OperationSucceeded"));
        }
        catch (OperationCanceledException) { AppendLog(_localizer.GetString("Flash_Canceled")); }
        catch (Exception ex)
        {
            AppendError(ex);
        }
        finally
        {
            SetBusy(false);
            _flashCancellation = null;
            UpdateEdlButton();
        }
    }

    internal async void OnRkExportConfigClick(object? sender, RoutedEventArgs e)
    {
        if (_busy || _confirming || TopLevel.GetTopLevel(Surface) is not { } topLevel) return;
        var file = await topLevel.StorageProvider.SaveFilePickerAsync(new FilePickerSaveOptions
        {
            Title = _localizer.GetString("Flash_RkExportConfig"),
            DefaultExtension = "cfg",
            SuggestedFileName = "config.cfg",
            FileTypeChoices = [
                new FilePickerFileType("Rockchip Config (*.cfg)") { Patterns = ["*.cfg", "*.txt"] },
                FilePickerFileTypes.All
            ]
        });
        if (file is null || file.TryGetLocalPath() is not { } savePath) return;

        try
        {
            SaveRkConfig(savePath);
            AppendLog($"{_localizer.GetString("Flash_RkExportConfig")} -> {Path.GetFileName(savePath)}");
        }
        catch (Exception ex)
        {
            AppendError(ex);
        }
    }

    private const string MtkStageBootRom = "brom";
    private const string MtkStagePreloader = "preloader";
    private const string MtkStageDa = "da";
    private const string MtkStageLogging = "logging";

    /// <summary>
    /// Reads the EDL protocol stage discovery actually observed; this page never probes a device itself, so an
    /// unobserved endpoint stays <see cref="EdlProtocolState.Unknown"/> and no action that needs protocol readiness is
    /// mistaken for ready.
    /// <para>取发现层实际观测到的 EDL 协议阶段；本页不自行探测设备，未观测时按 <see cref="EdlProtocolState.Unknown"/>
    /// 处理，因此任何需要协议就绪的动作都不会被误判为已就绪。</para>
    /// </summary>
    /// <value>
    /// The observed stage. <para>已观测到的阶段。</para>
    /// </value>
    private EdlProtocolState EdlStage => SelectedDevice is { Protocol: DeviceProtocolKind.Edl } device
        ? device.EdlProtocol
        : EdlProtocolState.Unknown;

    /// <summary>
    /// Reads the Sahara HELLO mode the latest EDL probe collected; this page only consumes that cache and never
    /// contacts a device to obtain a mode. The setter exists so UI tests can drive the same decision without
    /// hardware.
    /// <para>取发现层最近一次 EDL 探测附带采集到的 Sahara HELLO 模式；本页面只读该缓存，从不为获取模式而联系
    /// 设备。可替换是为了让界面测试能在没有真机的情况下驱动同一判断。</para>
    /// </summary>
    /// <value>
    /// The observed mode, or <see langword="null"/> when no probe result exists for the endpoint.
    /// <para>已观测到的模式；该端点没有探测结果时为 <see langword="null"/>。</para>
    /// </value>
    internal Func<DetectedDevice?, SaharaMode?> ObservedSaharaMode { get; set; } = device =>
        device is null ? null : App.DeviceMonitor.GetEdlDetails(device)?.Sahara?.Mode;

    /// <summary>
    /// The Firehose programmer candidates a package carries; UI tests use it to drive the candidate
    /// picker's visibility without reading a real package. Writing it does not recompute visibility,
    /// so the caller triggers the update itself.
    /// <para>包内多个 Firehose programmer 候选；界面测试用它驱动候选选择框的显隐，而不必真的读一个包。
    /// 写入后不会自动重算可见性，调用方需自行触发一次界面更新。</para>
    /// </summary>
    /// <value>
    /// The candidate file paths, empty when the package carries none.
    /// <para>候选文件路径；包内没有候选时为空。</para>
    /// </value>
    internal IReadOnlyList<string> ProgrammerCandidates
    {
        get;
        set => field = value ?? [];
    } = [];

    /// <summary>
    /// Resolves the current MediaTek boot stage: an explicit declaration in the stage combo outranks the state string
    /// discovery reported, and while the declaration stays on "follow detection" the discovery value is used verbatim,
    /// including the empty string discovery could not decide.
    /// <para>取当前的联发科启动阶段：阶段选择框里的显式声明优先于发现层给出的状态字符串；声明停留在“按检测”档时
    /// 完全跟随发现层，包括发现层无法判定的空串。</para>
    /// </summary>
    /// <value>
    /// A stage token, or an empty string when neither discovery nor the user decided one.
    /// <para>阶段标记；发现层与用户都未给出时为空串。</para>
    /// </value>
    private string MtkStage
    {
        get
        {
            var declared = Field<ComboBox>("MtkStageBox").SelectedIndex switch
            {
                1 => MtkStageBootRom,
                2 => MtkStagePreloader,
                3 => MtkStageDa,
                _ => string.Empty,
            };
            return declared.Length > 0 ? declared : SelectedDevice?.State ?? string.Empty;
        }
    }

    /// <summary>
    /// Whether the selected device's observed protocol stage can still accept a boot loader; the load-boot
    /// entry stays usable only while the device is in such a stage, so a Rockchip device already running the
    /// loader (usbplug) leaves it disabled because the boot download cannot run a second time.
    /// <para>所选设备所处的协议阶段是否仍可接受引导；只有处于该阶段时加载引导入口才保持可用，因此已运行
    /// loader（usbplug）的瑞芯微设备将其禁用，因为引导下载无法再次执行。</para>
    /// </summary>
    internal bool CanLoadBoot => SelectedDevice is not { } device ||
        IsSpacemiTSelected ||
        FlashDeviceUiPolicy.IsLoaderStageLoadable(device.Protocol, EdlStage, MtkStage, RkStage);

    /// <summary>
    /// Whether the Qualcomm section already names a programmer the load-boot action can send: a candidate picked in the
    /// dropdown, or a custom row whose path box carries a file that still exists. A custom row with no file chosen has
    /// nothing to send, so the action stays closed instead of opening a picker of its own, which is what the page used
    /// to do. A path whose file has since disappeared is no better: the upload would start Sahara without an image.
    /// <para>高通分类是否已经写明加载引导动作可发送的 programmer：下拉框选中的候选，或自选行且地址栏已带仍存在的文件。
    /// 自选行尚未选文件时没有可发送的内容，因此该动作保持关闭，而不是像以往那样自己弹出选择框；文件已不存在的地址同样不可发，
    /// 否则上传会在没有镜像的情况下启动 Sahara。</para>
    /// </summary>
    internal bool EdlProgrammerReady => IsEdlProgrammerPathReady(EffectiveEdlProgrammer);

    /// <summary>
    /// Whether one programmer address names a readable file: an empty path box and a path whose file was moved away
    /// both leave the Sahara upload without an image, so neither counts as a programmer the action can send.
    /// <para>一个 programmer 地址是否指向可读文件：地址栏为空或文件已被移走都会让 Sahara 上传没有镜像，因此两者都不算
    /// 该动作可发送的 programmer。</para>
    /// </summary>
    /// <param name="path">Programmer path the page shows. <para>页面显示的 programmer 路径。</para></param>
    /// <returns><see langword="true"/> when the path names an existing file.<para>路径指向存在的文件时为 <see langword="true"/>。</para></returns>
    internal static bool IsEdlProgrammerPathReady(string? path) =>
        path is { Length: > 0 } && File.Exists(path);

    /// <summary>
    /// Whether the load-boot action has everything it needs: a protocol stage that can still take a loader, and on an
    /// EDL endpoint the programmer its branch sends.
    /// <para>加载引导动作是否已具备全部条件：仍能接受 loader 的协议阶段，以及在 EDL 端点上其分支要发送的 programmer。</para>
    /// </summary>
    internal bool CanSendBootLoader => CanLoadBoot &&
        (SelectedDevice?.Protocol is not DeviceProtocolKind.Edl || EdlProgrammerReady);

    /// <summary>
    /// Recomputes the enables derived from the selected device and the protocol stage; sections keep their own expansion
    /// and stay present, so a device only closes the controls it cannot serve.
    /// <para>按所选设备与协议阶段重算派生启用值；各分类保持自身展开状态并保持呈现，设备只关闭它无法提供的控件。</para>
    /// </summary>
    private void UpdateModeVisibility()
    {
        var protocol = SelectedDevice?.Protocol;
        var isEdl = protocol is DeviceProtocolKind.Edl;
        var isMtk = protocol is DeviceProtocolKind.Mtk;
        var isMtkUsb = isMtk && SelectedDevice is { Transport: DeviceTransportKind.Usb };

        var edlFirehose = isEdl && EdlStage == EdlProtocolState.Firehose;
        var edlSaharaCommandMode = isEdl && EdlStage is not (EdlProtocolState.Firehose or EdlProtocolState.Streaming);

        SetControlEnabled("EdlSetBootableButton", !_busy && edlFirehose);
        SetControlEnabled("EdlPartitionDigestButton", !_busy && edlFirehose);
        SetControlEnabled("ReadPartitionTableButton", !_busy && (!isEdl || edlFirehose));
        var mtkStage = MtkStage;

        UpdateRootControlsState();
        SetControlEnabled("LoadBootButton", !_busy && CanSendBootLoader);
        SetControlEnabled("FlashSelectedButton", !_busy && (
            protocol == DeviceProtocolKind.Edl
                ? HasSelectedEdlEntries()
                : HasSelectedPartitions));
        SetControlEnabled("ReadbackSelectedButton", !_busy && (
            (protocol == DeviceProtocolKind.Edl && edlFirehose && HasSelectedEdlEntries()) ||
            (protocol == DeviceProtocolKind.Mtk && _mtkResolution is not null && Partitions.Any(p => p.IsSelected)) ||
            (IsSpacemiTSelected && HasSelectedPartitions)));
        var mtkProtocolReady = !_busy && protocol is DeviceProtocolKind.Mtk && mtkStage != MtkStageLogging;
        SetControlEnabled("MtkXmlPropertyBox", mtkProtocolReady);
        SetControlEnabled("MtkXmlPropertyQueryButton", mtkProtocolReady);
        UpdateEdlProgrammerUiState();
    }

    /// <summary>
    /// Returns whether any readable EDL entry is selected.
    /// <para>判断是否选中了可回读的 EDL 条目。</para>
    /// </summary>
    private bool HasSelectedEdlEntries()
        => Partitions.Any(row => row.IsSelected && IsWritableEntry(row));

    /// <remarks>
    /// While busy only the controls whose own gate turns them off during an operation are closed; page scrolling,
    /// the package bar, the partition table and the log stay usable.
    /// <para>忙碌期间只关闭自身门控声明了“运行期间关闭”的控件；页面滚动、刷机包栏、分区表与日志保持可用。</para>
    /// The cancel button is not in that set: its enabled state tracks the main entry area's busy state and is usable
    /// only while busy with a registered cancellation source.
    /// <para>取消按钮不在该集合内，其状态完全由这条写入决定：忙碌且已登记取消源时才可用。</para>
    /// When the run ends, the state-derived enables are recomputed so a package or selection that changed
    /// during the run is reflected immediately.
    /// <para>退出忙碌后按当前页面状态重算派生启用值（加载引导、回读、选项与 Root 面板），
    /// 使本次运行期间改变的包与选中状态立即反映到界面上。</para>
    /// </remarks>
    private void SetBusy(bool value)
    {
        _busy = value;
        IsBusy = value;
        ResetBusyProgress();
        foreach (var (_, gate) in _controlGates.Where(entry => entry.Value.BusyDisabled))
        {
            SetControlEnabled(gate.Name, !value);
        }

        SetControlEnabled("CancelFlashButton", value && _flashCancellation is not null);
        if (!value)
        {
            UpdateModeVisibility();
            FlushPendingLog();
        }
    }

    private void OnModelPropertyChanged(object? sender, PropertyChangedEventArgs e)
    {
        if (e.PropertyName is nameof(FlashViewModel.SelectedCount) or nameof(FlashViewModel.HasSelectedPartitions))
        {
            UpdateEdlButton();
        }
    }

    internal void SetRowsQueued(IReadOnlyList<FlashPartitionEntry> rows)
    {
        _overallRows = [.. rows];
        var language = _localizer;
        foreach (var row in rows)
        {
            row.State = FlashRowState.Queued;
            row.Percent = 0;
            row.IsIndeterminate = false;
            row.TransferBytes = 0;
            row.TransferredBytes = 0;
            row.StatusText = language.GetString("Flash_Status_Queued");
        }

        UpdateOverall();
    }

    private void SetRowRunning(FlashPartitionEntry row, string textKey)
    {
        row.State = FlashRowState.Running;
        row.Percent = 0;
        row.IsIndeterminate = false;
        row.TransferredBytes = 0;
        row.StatusText = _localizer.GetString(textKey);
    }

    private void SetRowFinished(FlashPartitionEntry row, bool success)
    {
        var language = _localizer;
        row.State = success ? FlashRowState.Succeeded : FlashRowState.Failed;
        row.StatusText = language.GetString(success ? "Flash_Status_Succeeded" : "Flash_Status_Failed");
        row.IsIndeterminate = false;
        if (success)
        {
            row.Percent = 100;
        }

        UpdateOverall();
    }

    private void MarkUnfinishedSkipped()
    {
        var language = _localizer;
        foreach (var row in _overallRows.Where(row => row.State is FlashRowState.Queued or FlashRowState.Running))
        {
            row.State = FlashRowState.Skipped;
            row.StatusText = language.GetString("Flash_Status_Skipped");
        }
    }

    private void UpdateOverall()
    {
        var rows = _overallRows;
        if (rows.Count == 0)
        {
            OverallPercent = 0;
            OverallText = string.Empty;
            IsOverallIndeterminate = _overallScrolls;
            UpdateBusyProgress();
            return;
        }

        var finished = 0;
        var indeterminate = false;
        double share = 0;
        foreach (var row in rows)
        {
            switch (row.State)
            {
                case FlashRowState.Succeeded:
                case FlashRowState.Failed:
                case FlashRowState.Skipped:
                    finished++;
                    share += 1;
                    break;
                case FlashRowState.Running:
                    if (row.IsIndeterminate)
                    {
                        indeterminate = true;
                        break;
                    }

                    share += Math.Clamp((double)row.Percent / 100d, 0d, 1d);
                    break;
            }
        }

        OverallPercent = share / rows.Count * 100d;
        IsOverallIndeterminate = indeterminate;
        OverallText = string.Format(_localizer.GetString("Flash_OverallProgress"), finished, rows.Count);
        UpdateBusyProgress();
    }


    /// <summary>
    /// Formats a GPT partition table into lines, keeping at most <paramref name="maxLines"/> rows and
    /// appending a remainder note beyond that. The caller supplies the formats from the resource
    /// dictionary, so the result follows the current interface language.
    /// <para>把 GPT 分区表格式化为若干行；超过 <paramref name="maxLines"/> 时只保留前若干行并追加一条
    /// 余量提示。格式由调用方从资源字典给出，因此结果随当前界面语言变化。</para>
    /// </summary>
    /// <param name="partitions">The validated GPT partition list. <para>已校验的 GPT 分区列表。</para></param>
    /// <param name="maxLines">Maximum line count; must be positive. <para>最大行数，必须为正。</para></param>
    /// <param name="rowFormat">Per-row format (name, first sector, sector count). <para>单行格式（名称、起始扇区、扇区数）。</para></param>
    /// <param name="moreFormat">Remainder-note format (unlisted count). <para>余量提示格式（未列出的分区数）。</para></param>
    /// <returns>The log lines in order. <para>按顺序排列的日志行。</para></returns>
    /// <exception cref="ArgumentNullException"><paramref name="partitions"/> 为 null。
    /// <para><paramref name="partitions"/> is null.</para></exception>
    /// <exception cref="ArgumentOutOfRangeException"><paramref name="maxLines"/> 非正。
    /// <para><paramref name="maxLines"/> is not positive.</para></exception>
    internal static List<string> FormatPartitionTable(IReadOnlyList<GptPartition> partitions, int maxLines,
        string rowFormat, string moreFormat)
    {
        ArgumentNullException.ThrowIfNull(partitions);
        ArgumentOutOfRangeException.ThrowIfNegativeOrZero(maxLines);
        ArgumentNullException.ThrowIfNull(rowFormat);
        ArgumentNullException.ThrowIfNull(moreFormat);
        var lines = new List<string>(Math.Min(partitions.Count, maxLines + 1));
        for (var index = 0; index < partitions.Count; index++)
        {
            if (index == maxLines)
            {
                lines.Add(string.Format(System.Globalization.CultureInfo.InvariantCulture, moreFormat,
                    partitions.Count - index));
                break;
            }

            var partition = partitions[index];
            lines.Add(string.Format(System.Globalization.CultureInfo.InvariantCulture, rowFormat,
                partition.Name, partition.FirstLba, partition.LastLba - partition.FirstLba + 1));
        }

        return lines;
    }

    private void AppendPartitionTable(IReadOnlyList<GptPartition> partitions)
    {
        var language = _localizer;
        foreach (var line in FormatPartitionTable(partitions, MaxPartitionTableLines,
                     language.GetString("Flash_PartitionTableRow"),
                     language.GetString("Flash_PartitionTableMore")))
        {
            AppendLog(line);
        }
    }

    internal async void OnReadInfoClick(object? sender, RoutedEventArgs e)
    {
        if (SelectedDevice is { Protocol: DeviceProtocolKind.Sunxi } sunxi && !_busy && !_confirming)
        {
            await RefreshSunxiDeviceTableAsync(sunxi);
            return;
        }

        if (SelectedDevice is { Protocol: DeviceProtocolKind.Unisoc } unisoc && !_busy && !_confirming)
        {
            await RefreshUnisocDeviceTableAsync(unisoc);
            return;
        }

        if (SelectedDevice is { Protocol: DeviceProtocolKind.Amlogic } amlogic && !_busy && !_confirming)
        {
            await RefreshAmlogicDeviceTableAsync(amlogic);
            return;
        }

        if (SelectedDevice is { Protocol: DeviceProtocolKind.Tegra } && !_busy && !_confirming)
        {
            RefreshTegraDeviceStatus();
            return;
        }

        if (SelectedDevice is { Protocol: DeviceProtocolKind.Mtk, Transport: DeviceTransportKind.Usb })
        {
            await RunMtkDeviceInfoAsync();
            return;
        }

        if (SelectedDevice is { Protocol: DeviceProtocolKind.Rkdl } rkdl && !_busy && !_confirming)
        {
            using var rkCancellation = new CancellationTokenSource();
            _flashCancellation = rkCancellation;
            SetBusy(true);
            try
            {
                await RunRkReadInfoAsync(rkdl, rkCancellation.Token);
            }
            catch (OperationCanceledException) { AppendLog(_localizer.GetString("Flash_Canceled")); }
            catch (Exception ex) { AppendError(ex); }
            finally
            {
                SetBusy(false);
                _flashCancellation = null;
                UpdateEdlButton();
            }

            return;
        }

        if (SelectedDevice is { Protocol: DeviceProtocolKind.Edl } && !_busy && !_confirming)
        {
            await RunEdlDeviceInfoAsync(sender, e);
            return;
        }

        if (SelectedDevice is not { Protocol: DeviceProtocolKind.Fastboot } device || _busy || _confirming)
        {
            AppendLog(_localizer.GetString(SelectedDevice is null
                ? "Flash_DeviceNotSelected"
                : "Flash_ProtocolMismatch"));
            return;
        }
        using var cancellation = new CancellationTokenSource();
        _flashCancellation = cancellation;
        var statusEpoch = BeginDeviceStatusRefresh();
        SetBusy(true);
        try
        {
            var info = await FastbootDeviceInfoService.ReadFactsAsync(device, cancellation.Token);
            AppendLog($"{_localizer.GetString("Flash_ReadInfo")}: {device.DisplayName}");
            PublishFastbootDeviceStatus(info, device.Key, statusEpoch);
        }
        catch (OperationCanceledException) { AppendLog(_localizer.GetString("Flash_Canceled")); }
        catch (Exception ex) { AppendError(ex); }
        finally
        {
            SetBusy(false);
            _flashCancellation = null;
        }
    }

    /// <summary>
    /// Reads the selected endpoint's partition table into the main partition list: on fastboot the device's own
    /// <c>partition-size</c> keys replace what the page held, on EDL the GPT of the region the LUN box names does, and
    /// on Rockchip the loader walks every medium it can serve, so the grid describes the device rather than a package or
    /// folder layout. A loaded SpacemiT package is kept, because its rows drive the boot-chain and storage actions and
    /// the read cannot render that package's script steps.
    /// <para>把所选端点的分区表读入主分区列表：fastboot 上是设备自身的 <c>partition-size</c> 键、EDL 上是 LUN 框所指区域的
    /// GPT，瑞芯微上由 loader 遍历它能服务的每个介质，使列表描述设备而不是刷机包或文件夹的布局。已加载的进迭时空包会保留，
    /// 因为其条目驱动引导链与存储动作，而该读取无法呈现这个包的脚本步骤。</para>
    /// </summary>
    /// <remarks>
    /// Fastboot enumerates its table over the same variable dump the information read uses; EDL reads its GPT through the
    /// same session path the named read-back uses, so the page's own table read is the only entry either protocol needs.
    /// Rockchip reads its partition layout through the loader sweep that already backs the device's own table, so it uses
    /// the same shared entry instead of a second button in the section.
    /// A fastboot read that produced no table leaves the grid untouched instead of emptying it, because an endpoint that
    /// refuses the variable dump has not proven the device carries no partitions.
    /// <para>fastboot 通过与信息读取相同的变量转储枚举分区表；EDL 经具名回读所用的同一条会话路径读取 GPT，因此两种协议都只需
    /// 页面这个入口；瑞芯微经已有的 loader 遍历读取设备自身表，因此同样使用这个通用入口而不是分类里第二个按钮。fastboot 上
    /// 没有读到分区表的读取不会清空列表而是原样保留，因为拒绝变量转储的端点并未证明设备没有分区。</para>
    /// </remarks>
    /// <param name="sender">The read button. <para>读取按钮。</para></param>
    /// <param name="e">The routed click event. <para>点击路由事件。</para></param>
    internal async void OnReadPartitionTableClick(object? sender, RoutedEventArgs e)
    {
        if (_busy || _confirming)
        {
            return;
        }

        if (SelectedDevice is { Protocol: DeviceProtocolKind.Sunxi } sunxi)
        {
            await RunSunxiPartitionTableAsync(sunxi);
            return;
        }

        if (SelectedDevice is { Protocol: DeviceProtocolKind.Unisoc } unisoc)
        {
            await RunUnisocPartitionTableAsync(unisoc);
            return;
        }

        if (SelectedDevice is { Protocol: DeviceProtocolKind.Edl } edl)
        {
            await ReadEdlPartitionTableAsync(edl);
            return;
        }

        if (SelectedDevice is { Protocol: DeviceProtocolKind.Rkdl } rkdl)
        {
            await RunRkPartitionTableAsync(rkdl);
            return;
        }

        if (SelectedDevice is not { Protocol: DeviceProtocolKind.Fastboot } device)
        {
            AppendLog(_localizer.GetString(SelectedDevice is null
                ? "Flash_DeviceNotSelected"
                : "Flash_ProtocolMismatch"));
            return;
        }

        var language = _localizer;
        using var cancellation = new CancellationTokenSource();
        _flashCancellation = cancellation;
        SetBusy(true);
        try
        {
            var info = await FastbootDeviceInfoService.ReadAsync(device,
                Field<CheckBox>("ShowAllPartitionsBox").IsChecked == true, cancellation.Token);
            AppendLog($"{language.GetString("Flash_ReadPartitionTable")}: {device.DisplayName}");
            if (!info.PartitionTableAvailable)
            {
                AppendLog(language.GetString("Flash_PartitionTableUnavailable"));
                return;
            }

            if (!ShouldReplacePartitionRows(info, IsSpacemiTSelected && HasSpacemiTPackage))
            {
                AppendLog(language.GetString("Flash_PartitionTableKeptPackage"));
                return;
            }

            ResetLoadedPackageState();
            var rows = new List<FlashPartitionEntry>(info.Partitions.Count);
            foreach (var (name, size) in info.Partitions)
            {
                rows.Add(new FlashPartitionEntry
                {
                    Name = name,
                    Size = FormatByteSize(size)
                });
            }

            Partitions.Apply(0, rows);
            AppendLog($"{rows.Count} {language.GetString("Flash_PartitionsLoaded")}");
        }
        catch (OperationCanceledException) { AppendLog(language.GetString("Flash_Canceled")); }
        catch (Exception ex) { AppendError(ex); }
        finally
        {
            SetBusy(false);
            _flashCancellation = null;
        }
    }

    /// <summary>
    /// Whether a partition-table read replaces the grid: only a read that actually enumerated the device's table and
    /// was not asked to leave a loaded SpacemiT package alone does so.
    /// <para>分区表读取是否替换列表：只有确实枚举到设备分区表、且没有要求保留已加载进迭时空包的读取才会替换。</para>
    /// </summary>
    /// <param name="info">The read result. <para>读取结果。</para></param>
    /// <param name="spacemiTPackageLoaded">Whether a SpacemiT package owns the rows the read must keep.
    /// <para>进迭时空包是否拥有必须保留的条目。</para></param>
    /// <returns><see langword="true"/> when the grid is replaced. <para>要替换列表时为 <see langword="true"/>。</para></returns>
    internal static bool ShouldReplacePartitionRows(FastbootDeviceInfo info, bool spacemiTPackageLoaded)
    {
        ArgumentNullException.ThrowIfNull(info);
        return info.PartitionTableAvailable && !spacemiTPackageLoaded;
    }

    /// <summary>
    /// Enumerates the LUNs the target reports, reads every readable region's GPT into the main partition list and writes
    /// one XML package per readable LUN; the read runs over the same session path the named read-back uses, so a device
    /// that only carries a programmer is brought to Firehose first.
    /// <para>枚举目标上报的 LUN，把每个可读区域的 GPT 读入主分区列表，并为每个可读 LUN 生成一份 XML 包；读取走具名回读
    /// 所用的同一条会话路径，只带 Programmer 的设备会先进入 Firehose。</para>
    /// </summary>
    /// <param name="device">The selected EDL endpoint. <para>所选 EDL 端点。</para></param>
    /// <remarks>
    /// The LUN box decides which region the operator's entry-array overrides describe, never which regions are read: a
    /// skipped LUN does not end the enumeration, and the log names both the readable and the skipped numbers so a target
    /// that keeps partitions on several regions is reported as it really is.
    /// <para>LUN 框只决定操作者的条目数组覆盖描述哪个区域，绝不决定读哪些区域：被跳过的 LUN 不会结束枚举，日志同时给出
    /// 可读与跳过的编号，使把分区分散在多个区域的目标被如实呈现。</para>
    /// </remarks>
    private async Task ReadEdlPartitionTableAsync(DetectedDevice device)
    {
        var language = _localizer;
        if (!TryBuildEdlInitialization(out var initialization) ||
            !TryReadEdlGptEntryOverrides(out var gptEntryLba, out var gptEntryCount, out var gptEntrySize))
        {
            return;
        }

        var selectedLun = SelectedEdlLun;
        using var cancellation = new CancellationTokenSource();
        _flashCancellation = cancellation;
        SetBusy(true);
        try
        {
            EdlGptXmlPackageSet? packageSet = null;
            EdlLunScan? scan = null;
            await App.DeviceMonitor.RunEdlAsync(device, async edl =>
            {
                var firehose = await ConfigureEdlAsync(edl, initialization, cancellation.Token)
                    .ConfigureAwait(true);
                scan = await EdlGptPartitionService.ScanLunSnapshotsAsync(firehose, gptEntryLba, gptEntryCount,
                    gptEntrySize, cancellation.Token, selectedLun).ConfigureAwait(true);
                if (scan is null)
                {
                    throw new InvalidOperationException(
                        "The LUN enumeration stopped before it finished; the target no longer answers. " +
                        "LUN 枚举在完成前停止，目标已不再应答。");
                }

                if (scan.IsEmpty)
                {
                    throw new InvalidOperationException(
                        $"No LUN 0..{EdlGptPartitionService.MaxScannedLun} reported a readable GPT. " +
                        $"LUN 0..{EdlGptPartitionService.MaxScannedLun} 均未能读出 GPT。");
                }

                packageSet = await EdlGptXmlPackageWriter.WriteAsync(firehose, scan.Snapshots,
                    EdlGptXmlPackageDirectory.Create(device.Key), cancellation.Token).ConfigureAwait(true);
                return true;
            }, cancellation.Token);
            if (scan is null || packageSet is null || packageSet.Packages.Count == 0)
            {
                return;
            }

            PublishDetectedEdlLuns(scan);
            LoadEdlXmlPackage(packageSet.Packages[0]);
            AppendLog($"{language.GetString("Flash_ReadPartitionTable")}: {device.DisplayName} · " +
                DescribeLunScan(scan, language) + $" · {packageSet.DirectoryPath}");
        }
        catch (OperationCanceledException) { AppendLog(language.GetString("Flash_Canceled")); }
        catch (Exception ex) { AppendError(ex); }
        finally
        {
            SetBusy(false);
            _flashCancellation = null;
        }
    }

    /// <summary>
    /// Lists the readable and the skipped LUN numbers of one enumeration through the resource dictionary, so a run states
    /// both what the page now describes and which regions the target refused to report.
    /// <para>经资源字典列出一次枚举的可读与跳过 LUN 编号，使运行同时说明页面现在描述哪些区域、以及目标拒绝上报哪些区域。</para>
    /// </summary>
    /// <param name="scan">The completed enumeration. <para>已完成的枚举。</para></param>
    /// <param name="language">The active localizer. <para>当前本地化器。</para></param>
    /// <returns>The localized media-list text. <para>本地化的介质列表文本。</para></returns>
    internal static string DescribeLunScan(EdlLunScan scan, ILocalizer language)
    {
        ArgumentNullException.ThrowIfNull(scan);
        ArgumentNullException.ThrowIfNull(language);
        var readable = scan.Snapshots.Count > 0
            ? string.Join(',', scan.Snapshots.Select(snapshot => snapshot.Geometry.PhysicalPartitionNumber))
            : FormattableString.Invariant($"0..{EdlGptPartitionService.MaxScannedLun}");
        var text = string.Format(CultureInfo.CurrentCulture, language.GetString("Flash_EdlLunScan"), readable);
        if (scan.Skipped.Count == 0)
        {
            return text;
        }

        var skipped = string.Join(' ', scan.Skipped.Select(item => string.Format(CultureInfo.CurrentCulture,
            language.GetString("Flash_EdlLunSkipped"), item.Lun)));
        return $"{text} · {skipped}";
    }

    /// <summary>
    /// Replaces the LUN picker's entries with the readable LUNs one enumeration found, keeping the current pick when the
    /// target still reports it and falling back to the first readable one otherwise, so the box names a region that
    /// really answered instead of a fixed window.
    /// <para>用一次枚举找到的可读 LUN 替换 LUN 下拉框的条目：目标仍上报当前选择时保留它，否则退回首个可读区域，
    /// 使下拉框给出真正应答过的区域而不是固定窗口。</para>
    /// </summary>
    /// <param name="scan">The completed enumeration. <para>已完成的枚举。</para></param>
    private void PublishDetectedEdlLuns(EdlLunScan scan)
    {
        ArgumentNullException.ThrowIfNull(scan);
        if (scan.Snapshots.Count == 0)
        {
            return;
        }

        var luns = scan.Snapshots.Select(snapshot => snapshot.Geometry.PhysicalPartitionNumber).ToArray();
        var box = Field<ComboBox>("EdlLunBox");
        var previous = SelectedEdlLun;
        box.ItemsSource = luns;
        box.SelectedItem = luns.Contains(previous) ? previous : luns[0];
    }

    /// <summary>
    /// Loads one generated XML package as the page's flash package: whatever the previously loaded package or folder
    /// produced is dropped, the grid is rebuilt from the generated rawprogram manifest, and the package path names the
    /// directory that holds the manifests and the two GPT blobs.
    /// <para>把生成好的 XML 包作为页面的刷写包加载：先前加载的包或文件夹产生的内容全部丢弃，列表按生成的 rawprogram 清单
    /// 重建，包路径指向存放清单与两份 GPT 镜像的目录。</para>
    /// </summary>
    /// <param name="package">The generated package. <para>生成好的包。</para></param>
    /// <remarks>
    /// Rows whose image is not on disk yet show an empty file cell so the row's own picker can supply it; a picked file is
    /// written back into the manifest, which is what the flash run reads. The rows describe the device table, so none of
    /// them starts selected.
    /// <para>镜像尚不在磁盘上的行把文件列留空，由该行自己的选择器补上；选中的文件会被写回清单，而刷写运行的正是该清单。
    /// 这些行描述的是设备分区表，因此都不预先勾选。</para>
    /// </remarks>
    private void LoadEdlXmlPackage(EdlGptXmlPackage package)
    {
        ArgumentNullException.ThrowIfNull(package);
        ResetLoadedPackageState();
        var programs = RawProgramParser.ParseAll(
            FlashManifestSelection.Enumerate(package.DirectoryPath), package.DirectoryPath);
        _flatBinPackage = true;
        _generatedTablePackagePath = package.DirectoryPath;
        var rows = new List<FlashPartitionEntry>(programs.Count);
        foreach (var program in programs)
        {
            var label = program.Label.Trim();
            if (label.Length == 0)
            {
                label = Path.GetFileNameWithoutExtension(program.Filename);
            }

            if (label.Length == 0)
            {
                continue;
            }

            var sectors = program.NumPartitionSectors > 0
                ? program.NumPartitionSectors
                : program.SourceFile.Length > 0 && File.Exists(program.SourceFile) &&
                    program.SectorSizeInBytes > 0
                    ? (new FileInfo(program.SourceFile).Length + program.SectorSizeInBytes - 1) /
                        program.SectorSizeInBytes
                    : 0;
            var sectorSize = program.SectorSizeInBytes > 0 ? program.SectorSizeInBytes : package.Layout.SectorSize;
            var sizeBytes = sectors > 0 ? checked(sectors * sectorSize) : 0;
            var hasImage = program.SourceFile.Length > 0 && File.Exists(program.SourceFile);
            var row = new FlashPartitionEntry
            {
                Name = label,
                Command = "flash",
                FileName = hasImage ? Path.GetFileName(program.SourceFile) : string.Empty,
                FilePath = hasImage ? program.SourceFile : string.Empty,
                Size = FormatByteSize(sizeBytes),
                SizeBytes = sizeBytes,
                StorageMedium = FormattableString.Invariant($"LUN {program.PhysicalPartitionNumber}"),
                Offset = DescribeProgramOffset(program),
                IsSelected = false
            };
            rows.Add(row);
            _edlEntries.Add(row, program);
        }

        Partitions.Apply(0, rows);
        _overallRows = [];
        _overallScrolls = false;
        UpdateOverall();
        PackagePath = package.DirectoryPath;
        _loadedPath = package.DirectoryPath;
        UpdateEdlButton();
        AppendLog($"{rows.Count} {_localizer.GetString("Flash_PartitionsLoaded")}");
    }

    /// <summary>
    /// Writes a file the user picked for one row back into the generated rawprogram manifest, so the flash run programs
    /// the file the page shows. Only the package this session generated is rewritten; a vendor manifest is never touched.
    /// <para>把用户为某行所选的文件写回生成的 rawprogram 清单，使刷写运行编程页面显示的文件。只改写本次会话生成的包，
    /// 绝不改动厂商清单。</para>
    /// </summary>
    /// <param name="entry">The row whose file was chosen. <para>刚选好文件的行。</para></param>
    /// <param name="filePath">Full path of the chosen file. <para>所选文件的完整路径。</para></param>
    private async Task SyncPickedFileIntoGeneratedPackageAsync(FlashPartitionEntry entry, string filePath)
    {
        if (_generatedTablePackagePath is not { Length: > 0 } folder ||
            !string.Equals(_loadedPath, folder, StringComparison.Ordinal) ||
            !_edlEntries.TryGetValue(entry, out var program))
        {
            return;
        }

        var fileName = EdlGptXmlPackageWriter.PackageRelativeFileName(folder, filePath);
        if (Path.IsPathRooted(fileName))
        {
            var extension = Path.GetExtension(filePath);
            fileName = EdlGptXmlPackageWriter.SafeFileStem(entry.Name, "image") + extension;
            var destination = Path.Combine(folder, fileName);
            await using (var source = File.OpenRead(filePath))
            await using (var target = new FileStream(destination, FileMode.Create, FileAccess.Write,
                             FileShare.None))
            {
                await source.CopyToAsync(target, CancellationToken.None).ConfigureAwait(true);
            }

            AppendLog(string.Format(CultureInfo.InvariantCulture,
                _localizer.GetString("Flash_EdlPackageImageCopied"), fileName));
        }

        program.Filename = fileName;
        program.SourceFile = Path.Combine(folder, fileName);
        var manifestName = File.Exists(Path.Combine(folder,
                FormattableString.Invariant($"rawprogram{program.PhysicalPartitionNumber}.xml")))
            ? FormattableString.Invariant($"rawprogram{program.PhysicalPartitionNumber}.xml")
            : EdlGptXmlPackageWriter.RawProgramFileName;
        if (!await EdlGptXmlPackageWriter.UpdateRawProgramFileNameAsync(
                Path.Combine(folder, manifestName),
                program.Label.Length > 0 ? program.Label : entry.Name,
                program.PhysicalPartitionNumber, fileName, CancellationToken.None).ConfigureAwait(true))
        {
            AppendLog($"{entry.Name}: {EdlGptXmlPackageWriter.RawProgramFileName}");
        }
    }

    /// <summary>
    /// Drops everything the page derived from a loaded package so the partition grid can describe the device's own
    /// table: rows, the package path, the EDL and MTK resolutions, the EDL manifest entries and the vendor container
    /// entries all go, and the two package-only actions close until another package provides them.
    /// <para>清除页面从已加载包派生出的一切，使分区列表可以描述设备自身的分区表：条目、包路径、EDL 与 MTK 解析结果、
    /// EDL 清单条目以及厂商容器条目全部清除，两个仅由包提供的操作在另一个包提供之前保持关闭。</para>
    /// </summary>
    private void ResetLoadedPackageState()
    {
        Partitions.Clear();
        _loadedPath = string.Empty;
        _generatedTablePackagePath = null;
        _requiredCodeName = null;
        _requiresFastbootd = false;
        _payloadPath = null;
        _remotePayloadUrl = null;
        _superPath = null;
        _vendorPath = null;
        _vendorEntries.Clear();
        _genericVendorPath = null;
        _oppoPath = null;
        _oppoEntries.Clear();
        _mtkResolution = null;
        _mtkRows.Clear();
        _mtkPartitions.Clear();
        _edlEntries.Clear();
        _flatBinPackage = false;
        _edlBundleReady = false;
        _sunxiPackage = false;
        ClearAmlogicPlan();
        UpdateModeVisibility();
        SetControlEnabled("ExtractSelectedButton", false);
        SetControlEnabled("BuildWiredPackageButton", false);
        PackagePath = string.Empty;
    }

    private async Task RunMtkDeviceInfoAsync()
    {
        var language = _localizer;
        var deviceKey = SelectedDevice?.Key;
        var epoch = BeginDeviceStatusRefresh();
        List<FlashDeviceStatusEntry> rows = [];
        var ran = false;
        await RunWithReadyMtkOperationAsync(async (session, token) =>
        {
            ran = true;
            if (SelectedMtkProtocol != MtkDaProtocol.XFlash)
            {
                AppendLog(language.GetString("Flash_MtkSpeedFamilyUnsupported"));
                return;
            }

            if (session.DeviceInfo is { } identity)
            {
                if (identity.BlVersion is { } blVersion)
                {
                    rows.Add(MtkStatusRow(language, "Flash_MtkBlVersion", $"0x{blVersion:X2}"));
                }

                if (identity.BromVersion is { } bromVersion)
                {
                    rows.Add(MtkStatusRow(language, "Flash_MtkBromVersion", $"0x{bromVersion:X2}"));
                }

                if (identity.Meid is { Length: > 0 } meid)
                {
                    rows.Add(MtkStatusRow(language, "Flash_MtkMeid", Convert.ToHexString(meid)));
                }

                if (identity.Socid is { Length: > 0 } socid)
                {
                    rows.Add(MtkStatusRow(language, "Flash_MtkSocid", Convert.ToHexString(socid)));
                }
            }

            async Task QueryAsync(string key, Func<CancellationToken, Task<string>> format,
                CancellationToken queryToken)
            {
                try
                {
                    rows.Add(MtkStatusRow(language, key, await format(queryToken).ConfigureAwait(true)));
                }
                catch (Exception failure)
                {
                    AppendLog(failure.Message);
                }
            }

            var ram = await session.GetXFlashRamInfoAsync(token).ConfigureAwait(true);
            rows.Add(MtkStatusRow(language, "Flash_MtkRamInfo", ram.ToString()));
            var randomId = await session.GetXFlashRandomIdAsync(token).ConfigureAwait(true);
            rows.Add(MtkStatusRow(language, "Flash_MtkRandomId", Convert.ToHexString(randomId)));
            var life = await session.GetXFlashStorageLifeCycleCheckAsync(token).ConfigureAwait(true);
            rows.Add(MtkStatusRow(language, "Flash_MtkStorageLife", $"0x{life:X8}"));
            var expire = await session.GetXFlashExpireDateAsync(token).ConfigureAwait(true);
            rows.Add(MtkStatusRow(language, "Flash_MtkExpireDate", Convert.ToHexString(expire)));
            var category = await session.GetXFlashPartitionTableCategoryAsync(token).ConfigureAwait(true);
            rows.Add(MtkStatusRow(language, "Flash_MtkPartitionCategory", category.ToString()));
            await QueryAsync("Flash_MtkDaVersion",
                async queryToken => await session.GetXFlashDownloadAgentVersionAsync(queryToken).ConfigureAwait(true),
                token).ConfigureAwait(true);
            await QueryAsync("Flash_MtkExpireData",
                async queryToken => Convert.ToHexString(
                    await session.GetXFlashExpireDataAsync(queryToken).ConfigureAwait(true)),
                token).ConfigureAwait(true);
            await QueryAsync("Flash_MtkOtpLockStatus",
                async queryToken => Convert.ToHexString(
                    await session.GetXFlashOtpLockStatusAsync(queryToken).ConfigureAwait(true)),
                token).ConfigureAwait(true);
            await QueryAsync("Flash_MtkBatteryVoltage",
                async queryToken => Convert.ToHexString(
                    await session.GetXFlashBatteryVoltageAsync(queryToken).ConfigureAwait(true)),
                token).ConfigureAwait(true);
            await QueryAsync("Flash_MtkDramType",
                async queryToken => Convert.ToHexString(
                    await session.GetXFlashDramTypeAsync(queryToken).ConfigureAwait(true)),
                token).ConfigureAwait(true);
            await QueryAsync("Flash_MtkErrorDetail",
                async queryToken => Convert.ToHexString(
                    await session.GetXFlashErrorDetailAsync(queryToken).ConfigureAwait(true)),
                token).ConfigureAwait(true);
        }).ConfigureAwait(true);

        if (ran && deviceKey is { Length: > 0 } key && SelectedDevice?.Key == key &&
            epoch == _rkStatusRefreshEpoch)
        {
            ReplaceDeviceStatus(key, rows);
        }
    }

    private static FlashDeviceStatusEntry MtkStatusRow(ILocalizer language, string nameKey, string value) => new()
    {
        Key = FlashDeviceStatusRowKeys.MtkInfo,
        Name = language.GetString(nameKey),
        Value = value,
    };

    /// <summary>
    /// Dispatches the flash request to the protocol that owns it: MediaTek runs its own plan, an EDL target (or a
    /// package loaded while no device is picked) runs the EDL bundle, an AMLogic target runs the package write its own
    /// section owns, and every other transport flashes the selected rows so a fastboot device can take an after-sales
    /// package partition by partition.
    /// <para>把刷写请求分发给所属协议：联发科走自己的计划；EDL 目标（或未选设备时加载的包）走 EDL 完整包；晶晨目标走其
    /// 分类拥有的整包写入；其他传输按勾选逐行刷写，使 fastboot 设备可以逐个分区刷入售后包。</para>
    /// </summary>
    internal async void OnFlashSelectedClick(object? sender, RoutedEventArgs e)
    {
        if (SelectedDevice is { Protocol: DeviceProtocolKind.Fastboot } && IsSpacemiTSelected && HasSpacemiTPackage)
        {
            await FlashSpacemiTPackageAsync();
        }
        else if (SelectedDevice?.Protocol == DeviceProtocolKind.Mtk || _mtkResolution is not null)
        {
            OnMtkFlashClick(sender, e);
        }
        else if (SelectedDevice is null && (_flatBinPackage || _edlEntries.Count > 0))
        {
            OnFlashEdlBundleClick(sender, e);
        }
        else if (SelectedDevice?.Protocol == DeviceProtocolKind.Edl)
        {
            if (_oppoPath is not null && !_flatBinPackage)
            {
                if (EffectiveEdlProgrammer is null && EffectiveEdlProgrammerImages is null)
                {
                    AppendLog(_localizer.GetString("Flash_ModeMismatch"));
                    return;
                }

                if (!await ConfirmEdlVendorFlashAsync())
                {
                    return;
                }

                await RunSelectedAsync(erase: false);
            }
            else if (_genericVendorPath is not null && !_flatBinPackage)
            {
                AppendLog(_localizer.GetString("Flash_VendorExtractOnly"));
            }
            else
            {
                OnFlashEdlBundleClick(sender, e);
            }
        }
        else if (SelectedDevice?.Protocol == DeviceProtocolKind.Sunxi)
        {
            await RunSunxiFlashAsync();
        }
        else if (SelectedDevice?.Protocol == DeviceProtocolKind.Unisoc)
        {
            await RunUnisocFlashAsync();
        }
        else if (SelectedDevice?.Protocol == DeviceProtocolKind.Amlogic)
        {
            await RunAmlogicFlashAsync();
        }
        else
        {
            await RunSelectedAsync(erase: false);
        }
    }

    internal async void OnFlashEdlBundleClick(object? sender, RoutedEventArgs e)
        => await OnFlashEdlBundleClickCoreAsync();

    private async Task OnFlashEdlBundleClickCoreAsync()
    {
        if (_busy || _confirming || (EffectiveEdlProgrammer is null && EffectiveEdlProgrammerImages is null) ||
            !_flatBinPackage ||
            SelectedDevice is not { Protocol: DeviceProtocolKind.Edl } device ||
            TopLevel.GetTopLevel(Surface) is not Window owner ||
            !string.Equals(PackagePath, _loadedPath, StringComparison.Ordinal)) return;
        await RunEdlBundleAsync(device, owner);
    }

    /// <summary>
    /// Asks for confirmation before writing vendor partition images over EDL, because these rows come from an
    /// extracted vendor package rather than from a signed bundle manifest.
    /// <para>在 EDL 上写入厂商分区镜像之前请求确认，因为这些行来自解出的厂商包而不是已签名的完整包清单。</para>
    /// </summary>
    /// <returns><see langword="true"/> when the user confirmed. <para>用户确认时为 <see langword="true"/>。</para></returns>
    private async Task<bool> ConfirmEdlVendorFlashAsync()
    {
        if (TopLevel.GetTopLevel(Surface) is not Window owner)
        {
            return false;
        }

        _confirming = true;
        try
        {
            return await DialogService.ConfirmAsync(owner,
                _localizer.GetString("Flash_EdlVendorConfirmTitle"),
                _localizer.GetString("Flash_EdlVendorConfirmBody"));
        }
        finally
        {
            _confirming = false;
        }
    }

    /// Runs a full EDL bundle flash over the confirmed USB EDL device, re-scanning that device first and
    /// sharing every option, tuning value, progress report and cancellation with the rest of the page.
    /// <para>在已确认的 USB EDL 设备上执行完整 EDL 包刷写：先复扫该设备，并与页面其余部分共用全部选项、
    /// 调优参数、进度与取消。</para>
    /// </summary>
    /// <param name="device">The confirmed USB EDL device.<para>已确认的 USB EDL 设备。</para></param>
    /// <param name="owner">The window owning the confirmation dialogs. <para>持有确认对话框的窗口。</para></param>
    private async Task RunEdlBundleAsync(DetectedDevice? device, Window owner)
    {
        var language = _localizer;
        var programmerImages = EffectiveEdlProgrammerImages;
        var programmerPath = EffectiveEdlProgrammer;
        if (!_flatBinPackage || (programmerPath is null && programmerImages is null)) return;
        if (PackagePath != _loadedPath) return;
        if (SelectedDevice is not DetectedDevice current || current.Key != device!.Key ||
                 (await Task.Run(App.DeviceMonitor.Scan)).All(found =>
                     found.Key != device.Key || found.Protocol != DeviceProtocolKind.Edl))
        {
            return;
        }

        if (!TryReadEdlBundleTuning(out var bundleTuning)) return;
        if (!TryBuildEdlInitialization(out var initialization)) return;
        using var cancellation = new CancellationTokenSource();
        _flashCancellation = cancellation;
        SetBusy(true);
        SetControlEnabled("FlashSelectedButton", false);
        SetControlEnabled("PackagePathBox", false);
        FlashPartitionEntry? bundleActiveRow = null;
        try
        {
            var selectedEdlLabels = Partitions
                .Where(row => row.IsSelected && _edlEntries.ContainsKey(row))
                .Select(row => _edlEntries[row].Label)
                .Where(label => label.Length > 0)
                .Distinct(StringComparer.OrdinalIgnoreCase)
                .ToArray();
            var bundleLabels = selectedEdlLabels.Length > 0 && selectedEdlLabels.Length < _edlEntries.Count
                ? selectedEdlLabels
                : null;
            var bundleRows = Partitions
                .Where(row => _edlEntries.TryGetValue(row, out var entry) &&
                    (bundleLabels is null || (entry.Label.Length > 0 &&
                        bundleLabels.Contains(entry.Label, StringComparer.OrdinalIgnoreCase))))
                .ToArray();
            if (bundleRows.Length > 0)
            {
                SetRowsQueued(bundleRows);
            }

            var rowsByName = new Dictionary<string, FlashPartitionEntry>(StringComparer.OrdinalIgnoreCase);
            foreach (var row in bundleRows)
            {
                var entry = _edlEntries[row];
                var displayName = entry.Label.Length > 0 ? entry.Label : entry.Filename;
                if (displayName.Length > 0)
                {
                    rowsByName.TryAdd(displayName, row);
                }
            }

            var progress = new Progress<FlashBundleProgress>(update =>
            {
                if (update.Phase is FlashBundlePhase.Programming or FlashBundlePhase.Erasing or FlashBundlePhase.Patching)
                {
                    var matched = MatchBundleRow(rowsByName, update.Message);
                    if (matched is not null && !ReferenceEquals(matched, bundleActiveRow))
                    {
                        if (bundleActiveRow is { State: FlashRowState.Running })
                        {
                            SetRowFinished(bundleActiveRow, success: true);
                        }

                        bundleActiveRow = matched;
                        SetRowRunning(matched, "Flash_Status_Flashing");
                    }

                    if (bundleActiveRow is { State: FlashRowState.Running } running && update.Total > 0 &&
                        running.Percent == 0)
                    {
                        running.Percent = (int)Math.Clamp(update.Current * 100d / update.Total, 0d, 100d);
                        UpdateOverall();
                    }
                }

                if (update.Phase is not FlashBundlePhase.Parsing)
                {
                    AppendLog(update.Message);
                }
            });
            var progressThrottle = new PartitionProgressThrottle();
            var chunkProgress = new Progress<EdlProgramChunkProgress>(update =>
            {
                if (update.EntryKey is not { } key || !rowsByName.TryGetValue(key, out var chunkRow))
                {
                    return;
                }

                if (!ReferenceEquals(chunkRow, bundleActiveRow))
                {
                    if (bundleActiveRow is { State: FlashRowState.Running })
                    {
                        SetRowFinished(bundleActiveRow, success: true);
                    }

                    bundleActiveRow = chunkRow;
                    SetRowRunning(chunkRow, "Flash_Status_Flashing");
                }

                if (chunkRow is { State: FlashRowState.Running } chunkRunning && update.TotalBytes > 0)
                {
                    var percent = (int)Math.Clamp(update.BytesWritten * 100d / update.TotalBytes, 0d, 100d);
                    chunkRunning.Percent = percent;
                    chunkRunning.TransferBytes = update.TotalBytes;
                    chunkRunning.TransferredBytes = update.BytesWritten;
                    UpdateOverall();
                    if (progressThrottle.ShouldReport(update.EntryKey, percent, "Flash_Status_Flashing",
                            Environment.TickCount64))
                    {
                        WeakReferenceMessenger.Default.Send(new FlashProgressMessage(update.EntryKey, percent,
                            _localizer.GetString("Flash_Status_Flashing"), update.EntryKey, update.BytesWritten,
                            update.TotalBytes));
                    }
                }
            });
            var programmerProgress = new Progress<SaharaImageProgressEventArgs>(update =>
            {
                if (update.ImageBytes is not { } imageBytes || imageBytes <= 0)
                {
                    return;
                }

                var percent = (int)Math.Clamp(update.BytesUploaded * 100d / imageBytes, 0d, 100d);
                if (progressThrottle.ShouldReport(null, percent, "Flash_EdlLoaderUploading", Environment.TickCount64))
                {
                    WeakReferenceMessenger.Default.Send(new FlashProgressMessage(null, percent,
                        string.Format(CultureInfo.InvariantCulture,
                            _localizer.GetString("Flash_EdlLoaderUploading"), update.ImageId, update.BytesUploaded),
                        null, update.BytesUploaded, imageBytes));
                }
            });
            var warnings = await App.DeviceMonitor.FlashEdlBundleAsync(device!, _loadedPath, programmerPath ?? string.Empty,
                cancellation.Token, Field<CheckBox>("ContinueOnFailureBox").IsChecked == true,
                Field<CheckBox>("SkipAbsentSourcesBox").IsChecked == true, bundleLabels, progress,
                verify: false, skipUfsProvision: false, bundleTuning,
                initialization, chunkProgress, programmerProgress, programmerImages);
            if (bundleActiveRow is { State: FlashRowState.Running })
            {
                SetRowFinished(bundleActiveRow, success: true);
            }

            foreach (var row in _overallRows.Where(row =>
                         row.State is FlashRowState.Queued or FlashRowState.Running))
            {
                SetRowFinished(row, success: true);
            }

            AppendLog(string.Format(_localizer.GetString("Flash_OkResult"),
                _localizer.GetString("Flash_FlashEdlBundle")));
            foreach (var warning in warnings)
            {
                AppendLog($"{_localizer.GetString("Flash_WarningPrefix")}: {warning}");
            }
        }
        catch (OperationCanceledException)
        {
            if (bundleActiveRow is { State: FlashRowState.Running })
            {
                SetRowFinished(bundleActiveRow, success: false);
            }

            MarkUnfinishedSkipped();
            UpdateOverall();
            AppendLog(_localizer.GetString("Flash_Canceled"));
        }
        catch (Exception ex)
        {
            if (bundleActiveRow is { State: FlashRowState.Running })
            {
                SetRowFinished(bundleActiveRow, success: false);
            }

            MarkUnfinishedSkipped();
            UpdateOverall();
            AppendError(ex);
        }
        finally
        {
            _flashCancellation = null;
            SetBusy(false);
            SetControlEnabled("FlashSelectedButton", true);
            UpdateEdlButton();
            SetControlEnabled("PackagePathBox", true);
        }
    }

    /// <summary>
    /// Reads the three bundle tuning controls and reports the validation outcome; the leading-wipe
    /// input must be a non-negative integer and the failure reason is written to the log.
    /// <para>读取整包三项调优控件并给出校验结论；前导清零输入必须是非负整数，失败原因写入日志。</para>
    /// </summary>
    /// <param name="tuning"><para>校验通过时输出的调优参数，否则输出未校验的默认值。</para>
    /// The tuning values on success, or unvalidated defaults on failure.</param>
    /// <returns>True when the input is valid. <para>输入合法时为 true。</para></returns>
    internal bool TryReadEdlBundleTuning(out EdlBundleTuning tuning)
    {
        tuning = new EdlBundleTuning();
        if (!long.TryParse(Field<TextBox>("EdlWipeFirstBox").Text, out var wipeFirstSectors) || wipeFirstSectors < 0)
        {
            AppendLog(_localizer.GetString("Flash_EdlWipeFirstInvalid"));
            return false;
        }

        long? maxPayload = null;
        long? pagesPerBlock = null;
        if (!string.IsNullOrWhiteSpace(Field<TextBox>("EdlMaxPayloadBox").Text))
        {
            if (!long.TryParse(Field<TextBox>("EdlMaxPayloadBox").Text, out var parsedMaxPayload) ||
                parsedMaxPayload is < 512 or > 16777216 || parsedMaxPayload % 512 != 0)
            {
                AppendLog(_localizer.GetString("Flash_EdlMaxPayloadInvalid"));
                return false;
            }

            maxPayload = parsedMaxPayload;
        }

        if (!string.IsNullOrWhiteSpace(Field<TextBox>("EdlPagesPerBlockBox").Text))
        {
            if (!long.TryParse(Field<TextBox>("EdlPagesPerBlockBox").Text, out var parsedPagesPerBlock) ||
                parsedPagesPerBlock is < 0 or > 65535)
            {
                AppendLog(_localizer.GetString("Flash_EdlPagesPerBlockInvalid"));
                return false;
            }

            pagesPerBlock = parsedPagesPerBlock == 0 ? null : parsedPagesPerBlock;
        }

        tuning = new EdlBundleTuning
        {
            OverrideSectorSize = Field<ComboBox>("EdlSectorSizeBox").SelectedIndex switch
            {
                1 => 512L,
                2 => 2048L,
                3 => 4096L,
                _ => null
            },
            Slot = Field<ComboBox>("EdlSlotBox").SelectedIndex > 0 ? Field<ComboBox>("EdlSlotBox").SelectedIndex : null,
            WipeFirstSectors = wipeFirstSectors,
            MaxProgramChunkBytes = maxPayload,
            NandPagesPerBlock = pagesPerBlock,
            ConfirmManifestWipe = Field<CheckBox>("EdlWipeConfirmBox").IsChecked == true,
            AllowEntireStorageWipe = Field<CheckBox>("EdlWipeEntireBox").IsChecked == true
        };
        return true;
    }

    /// <summary>
    /// Reads the expert-surface partition-entry array dimension overrides: with the switch off no box is read and
    /// all three values are null, and with it on a blank or 0 also outputs null so the headers report their own
    /// dimensions. The LBA must be a whole number of at least 2, the entry count must be between 1 and 65536, and
    /// the entry size must be a power of two from 128 through 4096; any invalid field logs its own localized
    /// diagnostic and returns false.
    /// <para>读取 expert 面的分区条目数组维度覆盖项：开关关闭时不读取任何文本框并输出三个 null；开启后空白或 0
    /// 同样输出 null，也就是沿用头部自报值。LBA 必须是不小于 2 的整数，条目数量必须是 1 至 65536，条目大小必须是
    /// 128 至 4096 之间 2 的幂；任一项不合法就记录对应的本地化提示并返回 false。</para>
    /// </summary>
    /// <param name="partitionEntryLba"><para>覆盖后的条目数组起始 LBA；沿用头部自报值时为 null。</para>
    /// The overridden entry-array LBA, or null when the header value is kept.</param>
    /// <param name="partitionEntryCount"><para>覆盖后的分区条目数量；沿用头部自报值时为 null。</para>
    /// The overridden partition-entry count, or null when the header value is kept.</param>
    /// <param name="partitionEntrySize"><para>覆盖后的分区条目大小；沿用头部自报值时为 null。</para>
    /// The overridden partition-entry size, or null when the header value is kept.</param>
    /// <returns>True when every supplied dimension is valid. <para>输入合法时为 true。</para></returns>
    internal bool TryReadEdlGptEntryOverrides(out ulong? partitionEntryLba, out uint? partitionEntryCount,
        out uint? partitionEntrySize)
    {
        partitionEntryLba = null;
        partitionEntryCount = null;
        partitionEntrySize = null;

        if (!TryReadEdlExpertNumber(Field<TextBox>("EdlGptEntryLbaBox").Text, out var requestedLba) || requestedLba is < 0 or 1)
        {
            AppendLog(_localizer.GetString("Flash_EdlGptEntryLbaInvalid"));
            return false;
        }

        partitionEntryLba = requestedLba == 0 ? null : (ulong?)requestedLba;

        if (!TryReadEdlExpertNumber(Field<TextBox>("EdlGptEntryCountBox").Text, out var requestedCount)
            || requestedCount is < 0 or > 65536)
        {
            AppendLog(_localizer.GetString("Flash_EdlGptEntryCountInvalid"));
            return false;
        }

        partitionEntryCount = requestedCount == 0 ? null : (uint?)requestedCount;

        if (!TryReadEdlExpertNumber(Field<TextBox>("EdlGptEntrySizeBox").Text, out var requestedSize)
            || (requestedSize != 0 && (requestedSize is < 128 or > 4096
                || (requestedSize & (requestedSize - 1)) != 0)))
        {
            AppendLog(_localizer.GetString("Flash_EdlGptEntrySizeInvalid"));
            return false;
        }

        partitionEntrySize = requestedSize == 0 ? null : (uint?)requestedSize;
        return true;
    }

    /// <summary>
    /// Parses an expert override box: blank parses as 0, which requests no override, and a non-number returns false
    /// so the caller rejects it with the diagnostic for its own field.
    /// <para>把 expert 覆盖框的文本解析为整数：空白解析为 0，也就是不覆盖；非数字返回 false，由调用方按各自字段的
    /// 本地化提示拒绝。</para>
    /// </summary>
    /// <param name="text">The box text. <para>文本框内容。</para></param>
    /// <param name="value">The parsed value, or 0 when the box is blank. <para>解析结果；空白时为 0。</para></param>
    /// <returns>True when the text is blank or an integer. <para>空白或可解析为整数时为 true。</para></returns>
    private static bool TryReadEdlExpertNumber(string? text, out long value)
    {
        if (string.IsNullOrWhiteSpace(text))
        {
            value = 0;
            return true;
        }

        return long.TryParse(text, out value);
    }

    private static FlashPartitionEntry? MatchBundleRow(
        IReadOnlyDictionary<string, FlashPartitionEntry> rowsByName, string message)
    {
        FlashPartitionEntry? matched = null;
        var matchedLength = 0;
        foreach (var (name, row) in rowsByName)
        {
            if (name.Length > matchedLength && message.Contains(name, StringComparison.OrdinalIgnoreCase))
            {
                matched = row;
                matchedLength = name.Length;
            }
        }

        return matched;
    }

    internal async void OnEraseSelectedClick(object? sender, RoutedEventArgs e)
    {
        if (SelectedDevice?.Protocol == DeviceProtocolKind.Mtk || _mtkResolution is not null)
        {
            OnMtkEraseClick(sender, e);
        }
        else if (SelectedDevice?.Protocol == DeviceProtocolKind.Edl || _edlEntries.Count > 0)
        {
            OnEdlEraseClick(sender, e);
        }
        else if (SelectedDevice is { Protocol: DeviceProtocolKind.Rkdl } rkdlDevice)
        {
            await RunRkEraseSelectedAsync(rkdlDevice);
        }
        else if (SelectedDevice is { Protocol: DeviceProtocolKind.Unisoc })
        {
            await RunUnisocEraseAsync();
        }
        else
        {
            await RunSelectedAsync(erase: true);
        }
    }

    /// <summary>
    /// Erases the selected partitions on an RKDL device: addresses come from the loaded Rockchip parameter table, so
    /// a maskrom device is first moved into loader mode with the loader the configuration names.
    /// <para>在 RKDL 设备上擦除所选分区：地址取自已加载的 Rockchip parameter 分区表，因此 maskrom 设备会先用
    /// 配置指定的 loader 进入 loader 模式。</para>
    /// </summary>
    /// <param name="device">Target RKDL endpoint.<para>目标 RKDL 端点。</para></param>
    private async Task RunRkEraseSelectedAsync(DetectedDevice device)
    {
        if (_busy || _confirming) return;
        if (!string.Equals(PackagePath, _loadedPath, StringComparison.Ordinal))
        {
            AppendLog(_localizer.GetString("Flash_PackageChanged"));
            return;
        }

        var selected = Partitions.Where(entry => entry.IsSelected &&
            IsWritableEntry(entry) &&
            entry.EffectiveCommand is not ("set_active" or "reboot" or "wipe_super")).ToArray();
        if (selected.Length == 0) return;
        var language = _localizer;
        var parameterPath = RkParameterTablePath();
        if (parameterPath is null)
        {
            AppendLog(language.GetString("Flash_RkParameterMissing"));
            return;
        }

        if (TopLevel.GetTopLevel(Surface) is not Window owner) return;
        var description = $"{device.DisplayName}: {string.Join(", ", selected.Select(entry => entry.Name))}";
        _confirming = true;
        bool confirmed;
        try
        {
            confirmed = await DialogService.ConfirmAsync(owner,
                language.GetString("Flash_EraseSelected"), description).ConfigureAwait(true);
        }
        finally
        {
            _confirming = false;
        }

        if (!confirmed || selected.Any(entry => !entry.IsSelected || !Partitions.Contains(entry))) return;
        if (SelectedDevice is not DetectedDevice current || current.Key != device.Key ||
            (await Task.Run(App.DeviceMonitor.Scan)).All(found => found.Key != device.Key ||
                found.Protocol != device.Protocol))
        {
            AppendLog(language.GetString("Flash_DeviceChanged"));
            return;
        }

        using var cancellation = new CancellationTokenSource();
        _flashCancellation = cancellation;
        SetBusy(true);
        SetControlEnabled("EraseSelectedButton", false);
        var target = new DeviceInfo(device);
        try
        {
            foreach (var entry in selected)
            {
                if (cancellation.IsCancellationRequested)
                {
                    AppendLog(language.GetString("Flash_Canceled"));
                    break;
                }

                SetRowRunning(entry, "Flash_Status_Erasing");
                var result = await FlashService.EraseRkdlAsync(target, entry.Name, parameterPath,
                    EffectiveRkLoaderPath, cancellation.Token).ConfigureAwait(true);
                AppendLog(result.Summary);
                SetRowFinished(entry, result.Success);
                if (!result.Success)
                {
                    break;
                }
            }
        }
        catch (OperationCanceledException) { AppendLog(language.GetString("Flash_Canceled")); }
        catch (Exception ex) { AppendError(ex); }
        finally
        {
            SetBusy(false);
            _flashCancellation = null;
            SetControlEnabled("EraseSelectedButton", true);
            UpdateEdlButton();
        }
    }

    internal void OnSlotResetCurrentClick(object? sender, RoutedEventArgs e)
        => RunSwitchSlotActionAsync(SlotAction.ResetCurrent);

    internal void OnSlotSetAClick(object? sender, RoutedEventArgs e)
        => RunSwitchSlotActionAsync(SlotAction.SetA);

    internal void OnSlotSetBClick(object? sender, RoutedEventArgs e)
        => RunSwitchSlotActionAsync(SlotAction.SetB);

    private enum SlotAction { ResetCurrent, SetA, SetB }

    private async void RunSwitchSlotActionAsync(SlotAction action)
    {
        if (_busy || _confirming || SelectedDevice is not { } device ||
            TopLevel.GetTopLevel(Surface) is not Window owner) return;
        var language = _localizer;
        _confirming = true;
        bool confirmed;
        try { confirmed = await DialogService.ConfirmAsync(owner, language.GetString("Flash_SwitchSlot"), device.DisplayName); }
        finally { _confirming = false; }
        if (!confirmed) return;

        if (device.Protocol == DeviceProtocolKind.Fastboot)
        {
            if (SelectedDevice is not DetectedDevice current || current.Key != device.Key)
            {
                AppendLog(language.GetString("Flash_DeviceChanged"));
                return;
            }

            bool stillPresent;
            try
            {
                stillPresent = (await Task.Run(App.DeviceMonitor.Scan)).Any(found =>
                    found.Key == device.Key && found.Protocol == DeviceProtocolKind.Fastboot);
            }
            catch (Exception ex)
            {
                AppendError(ex);
                return;
            }

            if (!stillPresent)
            {
                AppendLog(language.GetString("Flash_DeviceChanged"));
                return;
            }

            using var cancellation = new CancellationTokenSource();
            _flashCancellation = cancellation;
            SetBusy(true);
            SetControlEnabled("SwitchSlotButton", false);
            try
            {
                var slot = action switch
                {
                    SlotAction.ResetCurrent => await FastbootSlotService.ResetCurrentAsync(device, cancellation.Token),
                    SlotAction.SetA => await FastbootSlotService.SetActiveSlotAsync(device, "a", cancellation.Token),
                    SlotAction.SetB => await FastbootSlotService.SetActiveSlotAsync(device, "b", cancellation.Token),
                    _ => await FastbootSlotService.SetOtherAsync(device, cancellation.Token)
                };
                AppendLog($"{language.GetString("Flash_ActiveSlot")}: {slot}");
            }
            catch (OperationCanceledException) { AppendLog(language.GetString("Flash_Canceled")); }
            catch (Exception ex) { AppendError(ex); }
            finally
            {
                SetBusy(false);
                _flashCancellation = null;
                SetControlEnabled("SwitchSlotButton", true);
            }
        }
        else if (device.Protocol == DeviceProtocolKind.Edl)
        {
            var targetSlot = action switch
            {
                SlotAction.SetA => "a",
                SlotAction.SetB => "b",
                _ => "a"
            };
            await RunEdlPowerRequestAsync("Flash_SwitchSlot", "Flash_EdlSetActiveSlotConfirm",
                "Flash_EdlSetActiveSlotDone",
                (session, cancellationToken) => EdlMaintenanceOperations.SetActiveSlotAsync(session, targetSlot,
                    cancellationToken));
        }
        else
        {
            AppendLog(language.GetString("Flash_ModeMismatch"));
        }
    }

    /// <summary>
    /// Asks for confirmation and then cancels the running flash operation; the dialog opens only while an
    /// operation with a registered cancellation source is still running, and the token source is cancelled
    /// only when it is still the one the dialog was opened against.
    /// <para>先请求确认再取消正在执行的烧录操作；只有仍存在已登记取消源的操作才会弹出对话框，且确认后
    /// 仍指向同一取消源时才真正取消。</para>
    /// </summary>
    /// <param name="sender">Event source. <para>事件来源。</para></param>
    /// <param name="e">Event arguments. <para>事件参数。</para></param>
    internal async void OnCancelFlashClick(object? sender, RoutedEventArgs e)
    {
        if (_confirming || _flashCancellation is not { } cancellation ||
            TopLevel.GetTopLevel(Surface) is not Window owner)
        {
            return;
        }

        var language = _localizer;
        _confirming = true;
        bool confirmed;
        try
        {
            confirmed = await DialogService.ConfirmAsync(owner,
                language.GetString("Flash_Cancel"),
                language.GetString("Flash_CancelConfirm")).ConfigureAwait(true);
        }
        finally
        {
            _confirming = false;
        }

        if (confirmed && ReferenceEquals(_flashCancellation, cancellation))
        {
            await cancellation.CancelAsync().ConfigureAwait(true);
        }
    }

    /// <summary>
    /// Whether the run that is about to start reads none of the option check boxes: an erase ignores every option, and
    /// the ADB, EDL, MTK, Rockchip, Allwinner and AMLogic flash paths each write their own row plan without consulting
    /// them. The option check boxes stay selectable on every connected device, so only a path with options to honour
    /// reports the mismatch when one is ticked.
    /// <para>即将执行的操作是否完全不读取任何选项复选框：擦除忽略全部选项，ADB、EDL、联发科、瑞芯微、全志与晶晨的烧录路径
    /// 各自写入自己的行计划而不查询它们。选项复选框在任何已连接设备上都可勾选，因此只有真正能作用于选项的路径才在勾选时
    /// 报告不匹配。</para>
    /// </summary>
    /// <param name="protocol">Protocol of the selected device. <para>所选设备的协议。</para></param>
    /// <param name="erase">Whether the run erases instead of flashing. <para>本次操作是否为擦除而非烧录。</para></param>
    /// <returns><see langword="true"/> when ticking any option cannot change this run.
    /// <para>勾选任何选项都无法改变本次操作时为 <see langword="true"/>。</para></returns>
    private static bool IsOptionlessRun(DeviceProtocolKind protocol, bool erase) =>
        erase || protocol is DeviceProtocolKind.Adb or DeviceProtocolKind.Edl or DeviceProtocolKind.Mtk or
            DeviceProtocolKind.Rkdl or DeviceProtocolKind.Sunxi or DeviceProtocolKind.Unisoc or
            DeviceProtocolKind.Amlogic;

    /// <remarks>
    /// A Rockchip flash needs an addressing source, never a loader: rows resolve through the parameter table,
    /// or through their own row address when the forced-address switch is set; whether the device already runs a
    /// loader is decided by its own answers.
    /// <para>瑞芯微刷写只需要一个寻址来源，不需要 loader：分区行按 parameter 分区表寻址，勾选“强制按地址写”时
    /// 按行地址写入，设备是否已运行 loader 由它自己的应答决定。</para>
    /// </remarks>
    private async Task RunSelectedAsync(bool erase)
    {
        if (_busy || _confirming || SelectedDevice is not DetectedDevice device) return;
        if (!string.Equals(PackagePath, _loadedPath, StringComparison.Ordinal))
        {
            AppendLog(_localizer.GetString("Flash_PackageChanged"));
            return;
        }
        var selected = Partitions.Where(entry => entry.IsSelected &&
            IsWritableEntry(entry) &&
            (!erase || entry.Name != "reboot" && entry.EffectiveCommand is not ("set_active" or "reboot" or "wipe_super")))
            .OrderBy(entry => entry.TxtMode)
            .ToArray();
        if (selected.Length == 0) return;
        var rkForceAddress = device.Protocol == DeviceProtocolKind.Rkdl && RkForceAddress;
        var rkParameterPath = device.Protocol == DeviceProtocolKind.Rkdl && !rkForceAddress
            ? RkParameterTablePath()
            : null;
        if (!FlashModeAllowed(device.Protocol, _flatBinPackage,
                EffectiveEdlProgrammer is not null || EffectiveEdlProgrammerImages is not null,
                rkParameterPath is not null || rkForceAddress, _oppoPath is not null) ||
            device.Protocol == DeviceProtocolKind.Adb && !await FlashSuService.HasSuAsync(device, CancellationToken.None))
        {
            AppendLog(_localizer.GetString(device.Protocol == DeviceProtocolKind.Rkdl && rkParameterPath is null
                ? "Flash_RkParameterMissing"
                : "Flash_ModeMismatch"));
            return;
        }
        var plainOptions = erase || Field<CheckBox>("DeleteCowBox").IsChecked == true || Field<CheckBox>("EraseDataBox").IsChecked == true ||
            Field<CheckBox>("RebootAfterBox").IsChecked == true || Field<CheckBox>("DisableVBMetaBox").IsChecked == true || Field<CheckBox>("AddRootBox").IsChecked == true;
        if (device.Protocol != DeviceProtocolKind.Fastboot && plainOptions && !IsOptionlessRun(device.Protocol, erase))
        {
            AppendLog(_localizer.GetString("Flash_ModeMismatch"));
            return;
        }
        var canExtract = _payloadPath is not null || _remotePayloadUrl is not null ||
            _superPath is not null || _vendorPath is not null || _oppoPath is not null ||
            _genericVendorPath is not null;
        if (!erase && selected.Any(entry => entry.EffectiveCommand is "flash" or "wipe_super" &&
            !File.Exists(entry.FilePath) && (!canExtract || entry.FilePath.Length != 0)))
        {
            AppendLog(_localizer.GetString("Flash_FileMissing"));
            return;
        }
        if (TopLevel.GetTopLevel(Surface) is not Window owner) return;
        var language = _localizer;
        var deleteCow = !erase && Field<CheckBox>("DeleteCowBox").IsChecked == true;
        var eraseData = !erase && Field<CheckBox>("EraseDataBox").IsChecked == true;
        var rebootAfter = !erase && Field<CheckBox>("RebootAfterBox").IsChecked == true;
        var disableVBMeta = !erase && Field<CheckBox>("DisableVBMetaBox").IsChecked == true;
        var addRoot = !erase && Field<CheckBox>("AddRootBox").IsChecked == true;
        if (disableVBMeta && !selected.Any(entry => entry.EffectiveCommand == "flash" &&
            entry.Name.StartsWith("vbmeta", StringComparison.OrdinalIgnoreCase)))
        {
            AppendLog(language.GetString("Flash_VBMetaMissing"));
            return;
        }
        var rootEntry = addRoot
            ? FindRootPartitionEntry(selected, Field<ComboBox>("RootPartitionBox").SelectedItem as string)
            : null;
        if (addRoot && rootEntry is null)
        {
            AppendLog(language.GetString("Flash_RootPartitionNotSelected"));
            return;
        }

        if (selected.Any(entry => entry.EffectiveCommand == "reboot") && (eraseData || rebootAfter))
        {
            AppendLog(language.GetString("Flash_RebootConflict"));
            return;
        }
        if (!TryBuildEdlInitialization(out var initialization))
        {
            return;
        }

        if (!TryReadEdlGptEntryOverrides(out var gptEntryLba, out var gptEntryCount, out var gptEntrySize))
        {
            return;
        }

        var description = $"{device.DisplayName}: {string.Join(", ", selected.Select(entry => entry.Name))}";
        if (rkForceAddress) description += Environment.NewLine + language.GetString("Flash_RkForceAddress");
        if (deleteCow) description += Environment.NewLine + language.GetString("Flash_DeleteCow");
        if (eraseData) description += Environment.NewLine + language.GetString("Flash_EraseData");
        if (rebootAfter) description += Environment.NewLine + language.GetString("Flash_RebootAfter");
        if (disableVBMeta) description += Environment.NewLine + language.GetString("Flash_DisableVBMeta");
        if (addRoot && rootEntry is { } rootTarget)
        {
            description += Environment.NewLine + language.GetString("Flash_AddRoot") + ": " + rootTarget.Name;
            if (_rootPackagePath is { } chosenPackage)
            {
                description += " <- " + Path.GetFileName(chosenPackage);
            }
        }
        if (erase)
        {
            _confirming = true;
            bool confirmed;
            try
            {
                confirmed = await DialogService.ConfirmAsync(owner, language.GetString("Flash_EraseSelected"), description);
            }
            finally { _confirming = false; }
            if (!confirmed)
            {
                return;
            }
        }

        if (selected.Any(entry => !entry.IsSelected || !Partitions.Contains(entry))) return;
        if (!string.Equals(PackagePath, _loadedPath, StringComparison.Ordinal))
        {
            AppendLog(language.GetString("Flash_PackageChanged"));
            return;
        }
        if (SelectedDevice is not DetectedDevice current || current.Key != device.Key ||
            (await Task.Run(App.DeviceMonitor.Scan)).All(found => found.Key != device.Key || found.Protocol != device.Protocol))
        {
            AppendLog(language.GetString("Flash_DeviceChanged"));
            return;
        }

        using var cancellation = new CancellationTokenSource();
        _flashCancellation = cancellation;
        SetBusy(true);
        SetControlEnabled("FlashSelectedButton", false);
        SetControlEnabled("EraseSelectedButton", false);
        SetControlEnabled("SwitchSlotButton", false);
        SetControlEnabled("PackagePathBox", false);
        SetControlEnabled("ChooseFileButton", false);
        SetControlEnabled("ChooseFolderButton", false);
        SetControlEnabled("PartitionGrid", false);
        List<string> staged = [];
        string? extractionRoot = null;
        try
        {
            var rowsByName = new Dictionary<string, FlashPartitionEntry>(StringComparer.OrdinalIgnoreCase);
            foreach (var row in selected)
            {
                rowsByName.TryAdd(row.Name, row);
            }

            var statusLog = new PartitionStatusLog();
            var progress = new Progress<FlashProgress>(update =>
            {
                if (update.Partition is { } name && rowsByName.TryGetValue(name, out var row) &&
                    row.State == FlashRowState.Running)
                {
                    row.Percent = update.Percent;
                    UpdateOverall();
                }

                if (!statusLog.TryAccept(update.Partition, update.Status))
                {
                    return;
                }

                AppendLog(string.Format(CultureInfo.InvariantCulture,
                    _localizer.GetString("Flash_Log_PartitionStatus"), update.Partition, update.Status));
            });
            SetRowsQueued(selected);
            if (device.Protocol is DeviceProtocolKind.Edl or DeviceProtocolKind.Adb)
            {
                var adbRootMode = device.Protocol == DeviceProtocolKind.Adb
                    ? await FlashSuService.ProbeRootModeAsync(device, cancellation.Token)
                    : AdbRootMode.None;
                if (device.Protocol == DeviceProtocolKind.Adb && adbRootMode == AdbRootMode.None)
                {
                    AppendLog(language.GetString("Flash_ModeMismatch"));
                    return;
                }
                if (device.Protocol == DeviceProtocolKind.Edl)
                {
                    var edlSources = await StageEdlCompressedRowsAsync(selected, staged, language,
                        cancellation.Token).ConfigureAwait(true);
                    await App.DeviceMonitor.RunEdlAsync(device, async edl =>
                    {
                        FirehoseGptSnapshot? deviceGpt = null;
                        var chunkThrottle = new PartitionProgressThrottle();
                        foreach (var row in selected)
                        {
                            cancellation.Token.ThrowIfCancellationRequested();
                            var manifestEntry = _edlEntries.TryGetValue(row, out var mapped) ? mapped : null;
                            if (manifestEntry is not null && (!File.Exists(row.FilePath) ||
                                !Path.GetFullPath(manifestEntry.SourceFile).Equals(
                                    Path.GetFullPath(row.FilePath), StringComparison.OrdinalIgnoreCase)))
                            {
                                throw new InvalidDataException(string.Format(
                                    language.GetString("Flash_EdlImageMismatch"), row.Name));
                            }

                            SetRowRunning(row, "Flash_Status_Flashing");
                            FlashResult result;
                            if (manifestEntry is { } entry)
                            {
                                var imageSet = EffectiveEdlProgrammerImages;
                                result = imageSet is not null
                                    ? await FlashService.Default.FlashEdlPartitionAsync(
                                        edl, CloneEntryWithStagedSource(entry, edlSources.GetValueOrDefault(row)),
                                        Path.GetDirectoryName(row.FilePath)!, imageSet, progress, cancellation.Token,
                                        verify: false, initialization)
                                    : await FlashService.Default.FlashEdlPartitionAsync(
                                        edl, CloneEntryWithStagedSource(entry, edlSources.GetValueOrDefault(row)),
                                        Path.GetDirectoryName(row.FilePath)!,
                                        EffectiveEdlProgrammer, progress, cancellation.Token, verify: false,
                                        initialization);
                            }
                            else
                            {
                                var firehose = await ConfigureEdlAsync(edl, initialization,
                                    cancellation.Token).ConfigureAwait(true);
                                var snapshot = deviceGpt ??= await firehose.ReadGptWithPartitionEntryOverridesAsync(
                                    SelectedEdlLun, gptEntryLba, gptEntryCount, gptEntrySize,
                                    cancellation.Token).ConfigureAwait(true);
                                result = await ProgramEdlGptRowAsync(firehose, snapshot, row.Name,
                                    edlSources.GetValueOrDefault(row, row.FilePath), language,
                                    cancellation.Token, chunk =>
                                    {
                                        if (chunk.TotalBytes > 0)
                                        {
                                            row.TransferBytes = chunk.TotalBytes;
                                            row.TransferredBytes = chunk.BytesWritten;
                                        }

                                        var percent = chunk.TotalBytes > 0
                                            ? (int)Math.Clamp(chunk.BytesWritten * 100 / chunk.TotalBytes, 0, 99)
                                            : 0;
                                        if (chunkThrottle.ShouldReport(row.Name, percent,
                                                language.GetString("Flash_Status_Flashing"),
                                                Environment.TickCount64))
                                        {
                                            ((IProgress<FlashProgress>)progress).Report(new FlashProgress(
                                                row.Name, percent, language.GetString("Flash_Status_Flashing")));
                                        }
                                    }).ConfigureAwait(true);
                            }

                            AppendLog(result.Summary);
                            SetRowFinished(row, result.Success);
                            if (!result.Success) break;
                        }
                        return true;
                    }, cancellation.Token);
                }
                else
                {
                    foreach (var row in selected)
                    {
                        cancellation.Token.ThrowIfCancellationRequested();
                        SetRowRunning(row, "Flash_Status_Flashing");
                        var result = await FlashSuService.FlashAsync(device, row.Name, row.FilePath,
                            adbRootMode, cancellation.Token);
                        AppendLog(result);
                        SetRowFinished(row, success: true);
                    }
                }
                return;
            }
            var target = new DeviceInfo(device);
            var hasTxtRows = selected.Any(entry => entry.IsTxtRow);
            var deviceIsFastbootd = false;
            if (hasTxtRows)
            {
                var userspace = await FlashService.Default.GetDevicePropertyAsync(target, "is-userspace", cancellation.Token);
                deviceIsFastbootd = userspace.Success && userspace.Summary.Equals("is-userspace=yes", StringComparison.OrdinalIgnoreCase);
                if (deviceIsFastbootd)
                {
                    selected = selected.Where(entry => !entry.IsTxtRow || entry.TxtMode == FlashTxtMode.Fastbootd).ToArray();
                }
            }
            if (selected.Length == 0)
            {
                AppendLog(language.GetString("Flash_ModeMismatch"));
                return;
            }
            if (_requiredCodeName is { } required)
            {
                var product = await FlashService.Default.GetDevicePropertyAsync(target, "product", cancellation.Token);
                if (!product.Success ||
                    !string.Equals(product.Summary, $"product={required}", StringComparison.OrdinalIgnoreCase))
                {
                    AppendLog(language.GetString("Flash_ProductMismatch"));
                    return;
                }
            }
            if (_requiresFastbootd && !hasTxtRows)
            {
                var userspace = await FlashService.Default.GetDevicePropertyAsync(target, "is-userspace", cancellation.Token);
                if (!userspace.Success || !userspace.Summary.Equals("is-userspace=yes", StringComparison.OrdinalIgnoreCase))
                {
                    AppendLog(language.GetString("Flash_RequiresFastbootd"));
                    return;
                }
            }
            Dictionary<FlashPartitionEntry, string> prepared = [];
            Dictionary<FlashPartitionEntry, PreparedSuperEmpty> preparedSuper = [];
            if (!erase)
            {
                foreach (var entry in selected.Where(entry => entry.EffectiveCommand == "wipe_super"))
                    preparedSuper[entry] = FlashSuperEmptyService.Prepare(entry.FilePath);
                var missingImages = selected.Where(entry => entry.EffectiveCommand == "flash" &&
                    entry.FilePath.Length == 0).ToArray();
                if (missingImages.Length > 0)
                {
                    extractionRoot = Path.Combine(PathRoots.TempRoot, "uotan-flash-" + Guid.NewGuid().ToString("N"));
                    Directory.CreateDirectory(extractionRoot);
                    var names = missingImages.Select(entry => entry.Name).ToArray();
                    Dictionary<string, string>? genericPaths = null;
                    string output;
                    if (_genericVendorPath is { } genericVendor)
                    {
                        var extracted = await Task.Run(() => ContainerEntryExtractor.ExtractAsync(
                            genericVendor, names, outputDirectory: extractionRoot,
                            cancellationToken: cancellation.Token), cancellation.Token).ConfigureAwait(true);
                        genericPaths = BuildExtractionMap(extracted);
                        output = extractionRoot;
                    }
                    else
                    {
                        output = _payloadPath is { } payload
                            ? await FlashPayloadService.ExtractAsync(payload, names, extractionRoot, cancellation.Token)
                            : _remotePayloadUrl is { } remote
                                ? await new FlashRemotePayloadService(RemoteHttpClient)
                                    .ExtractAsync(remote, names, extractionRoot, cancellation.Token)
                            : _superPath is { } super
                                ? await FlashSuperService.ExtractAsync(super, names, extractionRoot, cancellation.Token)
                            : _vendorPath is { } vendor
                                ? await FlashVendorContainerService.ExtractAsync(vendor,
                                    [.. names.Select(name => _vendorEntries[name])], extractionRoot, cancellation.Token)
                            : await FlashOppoContainerService.ExtractAsync(_oppoPath!,
                                [.. names.Select(name => _oppoEntries[name].Entry)], extractionRoot, cancellation.Token);
                    }
                    foreach (var entry in missingImages)
                    {
                        string image;
                        if (genericPaths is not null)
                        {
                            if (!genericPaths.TryGetValue(entry.Name, out image!) || !File.Exists(image))
                            {
                                throw new InvalidDataException(string.Format(
                                    language.GetString("Flash_MissingExtractedImage"), entry.Name));
                            }
                        }
                        else
                        {
                            var filename = _vendorPath is not null ? _vendorEntries[entry.Name]
                                : _oppoPath is not null ? _oppoEntries[entry.Name].OutputName
                                : entry.Name + ".img";
                            image = Path.Combine(output, filename);
                            if (!File.Exists(image))
                            {
                                throw new InvalidDataException(string.Format(
                                    language.GetString("Flash_MissingExtractedImage"), filename));
                            }
                        }
                        prepared[entry] = image;
                    }
                }
                foreach (var entry in selected.Where(entry => entry.EffectiveCommand == "flash" &&
                    prepared.GetValueOrDefault(entry, entry.FilePath).EndsWith(".zst", StringComparison.OrdinalIgnoreCase)))
                {
                    cancellation.Token.ThrowIfCancellationRequested();
                    AppendLog($"{entry.FileName}: {language.GetString("Flash_Decompressing")}");
                    var path = await FlashCompressedImage.PrepareAsync(
                        prepared.GetValueOrDefault(entry, entry.FilePath), cancellation.Token);
                    staged.Add(path);
                    prepared[entry] = path;
                }
                if (disableVBMeta)
                {
                    foreach (var entry in selected.Where(entry => entry.EffectiveCommand == "flash" &&
                        entry.Name.StartsWith("vbmeta", StringComparison.OrdinalIgnoreCase)))
                    {
                        var source = prepared.GetValueOrDefault(entry, entry.FilePath);
                        var output = await FlashVBMetaImage.PrepareAsync(source, cancellation.Token);
                        staged.Add(output);
                        prepared[entry] = output;
                    }
                }
                if (addRoot && rootEntry is { } patchedEntry)
                {
                    var rootPackage = await ResolveRootPackageAsync(cancellation.Token);
                    var superKey = _rootLoadedSource?.DefaultSuperKey() ?? RootPatchSources.KernelPatchDefaultSuperKey;
                    var output = await FlashRootImage.PrepareAsync(rootPackage,
                        prepared.GetValueOrDefault(patchedEntry, patchedEntry.FilePath), superKey, cancellation.Token);
                    staged.Add(output);
                    prepared[patchedEntry] = output;
                }
            }
            if (deleteCow)
            {
                var count = await FastbootStepService.DeleteCowAsync(device, cancellation.Token);
                AppendLog($"{language.GetString("Flash_DeleteCow")}: {count}");
            }
            var succeeded = true;
            var switchedToFastbootd = deviceIsFastbootd;
            foreach (var entry in selected)
            {
                if (entry.IsTxtRow && entry.TxtMode == FlashTxtMode.Fastbootd && !switchedToFastbootd)
                {
                    AppendLog(language.GetString("Flash_RequiresFastbootd"));
                    await FastbootStepService.RebootAsync(device, "fastboot", cancellation.Token);
                    await Task.Delay(TimeSpan.FromSeconds(2), cancellation.Token);
                    switchedToFastbootd = true;
                }
                if (cancellation.IsCancellationRequested)
                {
                    AppendLog(language.GetString("Flash_Canceled"));
                    succeeded = false;
                    break;
                }
                var command = erase ? "erase" : entry.EffectiveCommand;
                if (command is "flash" or "wipe_super" &&
                    !File.Exists(prepared.GetValueOrDefault(entry, entry.FilePath)))
                {
                    AppendLog($"{entry.FileName}: {language.GetString("Flash_FileMissing")}");
                    entry.State = FlashRowState.Failed;
                    entry.StatusText = language.GetString("Flash_Status_Failed");
                    succeeded = false;
                    break;
                }

                AppendLog(string.Format(language.GetString("Flash_Log_CommandFile"), command, entry.Name,
                    entry.FileName));
                if (command is "flash" or "wipe_super" && entry.TransferBytes <= 0)
                {
                    var stagedSource = prepared.GetValueOrDefault(entry, entry.FilePath);
                    entry.TransferBytes = File.Exists(stagedSource) ? new FileInfo(stagedSource).Length : 0;
                }

                SetRowRunning(entry, erase ? "Flash_Status_Erasing" : "Flash_Status_Flashing");
                if (command == "wipe_super")
                {
                    await FlashSuperEmptyService.WipeAsync(device, preparedSuper[entry], cancellation.Token);
                    AppendLog(string.Format(language.GetString("Flash_OkResult"), command));
                    SetRowFinished(entry, success: true);
                }
                else if (command is "flash" or "erase")
                {
                    var result = command == "erase"
                        ? await FlashService.Default.ErasePartitionAsync(target, entry.Name, progress, cancellation.Token)
                        : device.Protocol == DeviceProtocolKind.Rkdl
                            ? rkForceAddress
                                ? await FlashService.FlashRkdlLbaAsync(target, entry.Name, RkRowAddress(entry),
                                    prepared.GetValueOrDefault(entry, entry.FilePath), RkRowStorageId(entry),
                                    progress, cancellation.Token)
                                : await FlashService.FlashRkdlAsync(target, entry.Name,
                                    prepared.GetValueOrDefault(entry, entry.FilePath), EffectiveRkLoaderPath,
                                    progress, cancellation.Token, parameterPath: rkParameterPath)
                            : await FlashService.Default.FlashImageAsync(target, entry.Name,
                                prepared.GetValueOrDefault(entry, entry.FilePath), progress, cancellation.Token);
                    AppendLog(result.Summary);
                    SetRowFinished(entry, result.Success);
                    if (!result.Success)
                    {
                        succeeded = false;
                        break;
                    }
                }
                else if (entry.Step is { } step)
                {
                    await FastbootStepService.ExecuteAsync(device, step, cancellation.Token);
                    AppendLog(string.Format(language.GetString("Flash_OkResult"), command));
                    SetRowFinished(entry, success: true);
                }
                else
                {
                    AppendLog($"{entry.Name}: {string.Format(language.GetString("Flash_CommandNotRunnable"), command)}");
                    SetRowFinished(entry, success: false);
                    succeeded = false;
                    break;
                }
            }
            if (succeeded && !cancellation.IsCancellationRequested && eraseData)
            {
                foreach (var partition in new[] { "metadata", "userdata" })
                {
                    var result = await FlashService.Default.ErasePartitionAsync(target, partition, progress, cancellation.Token);
                    AppendLog(result.Summary);
                    if (!result.Success)
                    {
                        succeeded = false;
                        break;
                    }
                }
            }
            if (succeeded && !cancellation.IsCancellationRequested && rebootAfter)
            {
                await FastbootStepService.ExecuteAsync(device, new FlashStep("reboot", ""), cancellation.Token);
                AppendLog(string.Format(language.GetString("Flash_OkResult"),
                    language.GetString("Flash_RebootAfter")));
            }
        }
        catch (OperationCanceledException) { AppendLog(language.GetString("Flash_Canceled")); }
        catch (Exception ex) { AppendError(ex); }
        finally
        {
            foreach (var path in staged)
            {
                try { File.Delete(path); } catch (IOException) { }
            }
            if (extractionRoot is not null)
            {
                try { Directory.Delete(extractionRoot, recursive: true); } catch (IOException) { }
            }
            MarkUnfinishedSkipped();
            UpdateOverall();
            SetBusy(false);
            _flashCancellation = null;
            SetControlEnabled("FlashSelectedButton", true);
            SetControlEnabled("EraseSelectedButton", true);
            SetControlEnabled("SwitchSlotButton", true);
            SetControlEnabled("PackagePathBox", true);
            SetControlEnabled("ChooseFileButton", true);
            SetControlEnabled("ChooseFolderButton", true);
            SetControlEnabled("PartitionGrid", true);
        }
    }

    /// <summary>
    /// Stages decompressed copies of every selected EDL row whose image is a compressed <c>.zst</c> file so the
    /// EDL paths never program compressed bytes into a partition; every staged file is registered in
    /// <paramref name="staged"/> for the shared cleanup.
    /// <para>为所选 EDL 行中镜像为 <c>.zst</c> 压缩文件的行暂存解压副本，使 EDL 路径不会把压缩字节写进分区；
    /// 每个暂存文件都登记进 <paramref name="staged"/> 以便统一清理。</para>
    /// </summary>
    /// <param name="rows">The selected rows about to flash over EDL. <para>即将经 EDL 刷写的所选行。</para></param>
    /// <param name="staged">Cleanup list receiving every staged decompressed file.
    /// <para>接收全部暂存解压文件的清理列表。</para></param>
    /// <param name="language">Localizer supplying the progress text. <para>提供进度文本的本地化器。</para></param>
    /// <param name="cancellationToken">Token cancelling the staging. <para>取消暂存的令牌。</para></param>
    /// <returns>The row-to-source mapping; rows without a compressed image keep their original file.
    /// <para>行到源路径的映射；没有压缩镜像的行沿用原文件。</para></returns>
    private async Task<Dictionary<FlashPartitionEntry, string>> StageEdlCompressedRowsAsync(
        IReadOnlyList<FlashPartitionEntry> rows, List<string> staged, ILocalizer language,
        CancellationToken cancellationToken)
    {
        Dictionary<FlashPartitionEntry, string> sources = [];
        foreach (var row in rows.Where(row => File.Exists(row.FilePath) &&
            row.FilePath.EndsWith(".zst", StringComparison.OrdinalIgnoreCase)))
        {
            cancellationToken.ThrowIfCancellationRequested();
            AppendLog($"{row.FileName}: {language.GetString("Flash_Decompressing")}");
            var path = await FlashCompressedImage.PrepareAsync(row.FilePath, cancellationToken).ConfigureAwait(true);
            staged.Add(path);
            sources[row] = path;
        }

        return sources;
    }

    /// <summary>
    /// Returns a copy of the manifest entry whose source file points at the staged decompressed image, leaving the
    /// entry stored in <c>_edlEntries</c> untouched; rows without a staged image keep the original entry.
    /// <para>返回源文件指向暂存解压镜像的清单条目副本，不改动 <c>_edlEntries</c> 中的原条目；没有暂存镜像的行
    /// 沿用原条目。</para>
    /// </summary>
    /// <param name="entry">The parsed manifest entry. <para>解析出的清单条目。</para></param>
    /// <param name="stagedSource">The staged decompressed path, or <see langword="null"/> when the row was not staged.
    /// <para>暂存解压路径；该行未暂存时为 <see langword="null"/>。</para></param>
    /// <returns>The entry to program from. <para>用于编程的条目。</para></returns>
    private static RawProgramEntry CloneEntryWithStagedSource(RawProgramEntry entry, string? stagedSource)
    {
        if (stagedSource is null)
        {
            return entry;
        }

        return new RawProgramEntry
        {
            SectorSizeInBytes = entry.SectorSizeInBytes,
            NumPartitionSectors = entry.NumPartitionSectors,
            Filename = entry.Filename,
            PhysicalPartitionNumber = entry.PhysicalPartitionNumber,
            StartSector = entry.StartSector,
            FileSectorOffset = entry.FileSectorOffset,
            Label = entry.Label,
            IsSparse = entry.IsSparse,
            UnsparseFileSize = entry.UnsparseFileSize,
            PagesPerBlock = entry.PagesPerBlock,
            LastSector = entry.LastSector,
            Slot = entry.Slot,
            SourceFile = stagedSource,
            Digest = entry.Digest,
            DigestSignature = entry.DigestSignature,
            SignatureSize = entry.SignatureSize
        };
    }

    /// <summary>
    /// Programs one manifest-free EDL row against the device GPT: Android sparse images go through the sparse
    /// transfer path and everything else through the raw file path, so a compressed or sparse layout can never be
    /// written as raw sectors.
    /// <para>把无清单的 EDL 行按设备 GPT 写入：Android sparse 镜像走 sparse 传输路径，其余走原始文件路径，
    /// 使压缩或 sparse 布局都不会被当成原始扇区写入。</para>
    /// </summary>
    /// <param name="firehose">The configured Firehose protocol instance.
    /// <para>已配置的 Firehose 协议实例。</para></param>
    /// <param name="snapshot">The validated device GPT observation. <para>已校验的设备 GPT 观测。</para></param>
    /// <param name="partitionName">Exact GPT partition name. <para>精确的 GPT 分区名。</para></param>
    /// <param name="source">The (possibly staged) source image path. <para>（可能已暂存的）源镜像路径。</para></param>
    /// <param name="language">Localizer supplying the result text. <para>提供结果文本的本地化器。</para></param>
    /// <param name="cancellationToken">Token cancelling the write. <para>取消写入的令牌。</para></param>
    /// <returns>The flash result of the single row. <para>该行的刷写结果。</para></returns>
    private static async Task<FlashResult> ProgramEdlGptRowAsync(FirehoseProtocol firehose,
        FirehoseGptSnapshot snapshot, string partitionName, string source, ILocalizer language,
        CancellationToken cancellationToken, Action<EdlProgramChunkProgress>? chunkProgress = null)
    {
        if (IsAndroidSparseImageFile(source))
        {
            var sectorSize = snapshot.Geometry.SectorSize;
            var partition = snapshot.Table.FindPartition(partitionName);
            var maximumSectors = partition.ByteLength / sectorSize;
            using var stream = File.OpenRead(source);
            var response = await firehose.ProgramSparseAsync(stream,
                partition.FirstLba.ToString(CultureInfo.InvariantCulture), partitionName,
                snapshot.Geometry.PhysicalPartitionNumber, maximumSectors,
                cancellationToken).ConfigureAwait(true);
            if (!response.IsAck)
            {
                return new FlashResult
                {
                    Success = false,
                    Summary = $"{partitionName}: {EdlFailureText.Describe(response)}"
                };
            }

            return new FlashResult
            {
                Success = true,
                Summary = string.Format(language.GetString("Flash_EdlGptProgrammed"),
                    partitionName, partition.ByteLength, 0L)
            };
        }

        var written = await firehose.ProgramRawPartitionFromFileAsync(snapshot, partitionName, source,
            verify: false, cancellationToken: cancellationToken, chunkProgress: chunkProgress)
            .ConfigureAwait(true);
        return new FlashResult
        {
            Success = true,
            Summary = string.Format(language.GetString("Flash_EdlGptProgrammed"),
                partitionName, written.AcknowledgedBytes, written.VerifiedBytes)
        };
    }

    /// <summary>
    /// Reports whether a file starts with the Android sparse image magic, read from the first four bytes.
    /// <para>通过前四字节判断文件是否以 Android sparse 镜像魔数开头。</para>
    /// </summary>
    /// <param name="path">Image file to probe. <para>要探测的镜像文件。</para></param>
    /// <returns><see langword="true"/> when the file carries the sparse header magic.
    /// <para>文件带 sparse 头魔数时为 <see langword="true"/>。</para></returns>
    private static bool IsAndroidSparseImageFile(string path)
    {
        using var stream = File.OpenRead(path);
        Span<byte> header = stackalloc byte[4];
        return stream.Read(header) == 4 && BinaryPrimitives.ReadUInt32LittleEndian(header) ==
            UotanStudio.Firmware.Formats.Sparse.SparseFormat.SparseHeaderMagic;
    }

    private static bool LooksLikeScatter(string path)
    {
        using var stream = File.OpenRead(path);
        if (stream.Length is <= 0 or > MtkScatterPackage.MaxScatterBytes)
        {
            return false;
        }

        var buffer = new byte[64 * 1024];
        var read = stream.Read(buffer, 0, buffer.Length);
        return Encoding.ASCII.GetString(buffer, 0, read).Contains("MTK_PLATFORM", StringComparison.OrdinalIgnoreCase);
    }

    internal async void OnChooseMtkDaClick(object? sender, RoutedEventArgs e)
    {
        if (_busy || _confirming || TopLevel.GetTopLevel(Surface) is not { } topLevel) return;
        var files = await topLevel.StorageProvider.OpenFilePickerAsync(new FilePickerOpenOptions
        {
            Title = _localizer.GetString("Flash_MtkDaFile"),
            AllowMultiple = false,
            FileTypeFilter = [FilePickerFileTypes.All]
        });
        if (_busy || _confirming || files.Count != 1 || files[0].TryGetLocalPath() is not { } path) return;
        using var cancellation = new CancellationTokenSource();
        _flashCancellation = cancellation;
        SetBusy(true);
        Field<ComboBox>("MtkEntryIndexBox").ItemsSource = null;
        Field<ComboBox>("MtkEntryIndexBox").SelectedIndex = -1;
        _mtkLoaderEntries = [];
        _mtkLoaderPath = null;
        try
        {
            if (!await ApplyMtkLoaderFileAsync(path, cancellation.Token).ConfigureAwait(true))
            {
                throw new InvalidDataException(
                    _localizer.GetString("Flash_MtkLoaderNoEntries"));
            }

            AppendLog(string.Format(CultureInfo.InvariantCulture,
                _localizer.GetString("Flash_Log_FileChosen"), Path.GetFileName(path)));
        }
        catch (OperationCanceledException) { AppendLog(_localizer.GetString("Flash_Canceled")); }
        catch (Exception ex) { AppendError(ex); }
        finally
        {
            SetBusy(false);
            _flashCancellation = null;
            UpdateEdlButton();
        }
    }


    internal async void OnChooseMtkEmiClick(object? sender, RoutedEventArgs e)
    {
        if (_busy || _confirming || TopLevel.GetTopLevel(Surface) is not { } topLevel) return;
        var files = await topLevel.StorageProvider.OpenFilePickerAsync(new FilePickerOpenOptions
        {
            Title = _localizer.GetString("Flash_MtkEmiFile"),
            AllowMultiple = false,
            FileTypeFilter = [FilePickerFileTypes.All]
        });
        if (_busy || _confirming || files.Count != 1 || files[0].TryGetLocalPath() is not { } path) return;
        using var cancellation = new CancellationTokenSource();
        _flashCancellation = cancellation;
        SetBusy(true);
        _mtkEmi = null;
        try
        {
            _mtkEmi = ReadEmi(path);
            Field<TextBlock>("MtkEmiPathText").Text = Path.GetFileName(path);
            ToolTip.SetTip(Field<TextBlock>("MtkEmiPathText"), path);
            AppendLog(string.Format(CultureInfo.InvariantCulture,
                _localizer.GetString("Flash_Log_FileChosen"), Path.GetFileName(path)));
        }
        catch (OperationCanceledException) { AppendLog(_localizer.GetString("Flash_Canceled")); }
        catch (Exception ex) { AppendError(ex); }
        finally { SetBusy(false); _flashCancellation = null; }
    }

    /// <summary>
    /// Picks the boot resource directory; the explicit authentication file wins over this directory, which is only consulted when no
    /// authentication file was chosen.
    /// <para>选择启动资源目录；显式认证文件优先，未选择认证文件时才回退到此目录。</para>
    /// </summary>
    internal async void OnChooseMtkKeyDirClick(object? sender, RoutedEventArgs e)
    {
        if (_busy || _confirming || TopLevel.GetTopLevel(Surface) is not { } topLevel) return;
        var folders = await topLevel.StorageProvider.OpenFolderPickerAsync(new FolderPickerOpenOptions
        {
            Title = _localizer.GetString("Flash_MtkKeyDir"),
            AllowMultiple = false
        });
        if (_busy || _confirming || folders.Count != 1 || folders[0].TryGetLocalPath() is not { } path) return;
        _mtkKeyDirectory = Directory.Exists(path) ? path : null;
        Field<TextBlock>("MtkKeyDirText").Text = _mtkKeyDirectory is { } directory
            ? Path.GetFileName(directory.TrimEnd(Path.DirectorySeparatorChar, Path.AltDirectorySeparatorChar))
            : string.Empty;
        ToolTip.SetTip(Field<TextBlock>("MtkKeyDirText"), _mtkKeyDirectory ?? string.Empty);
        AppendLog(_mtkKeyDirectory is null
            ? _localizer.GetString("Flash_MtkKeyDir")
            : $"{_localizer.GetString("Flash_MtkKeyDir")}: {_mtkKeyDirectory}");
    }

    internal async void OnChooseMtkAuthFileClick(object? sender, RoutedEventArgs e)
    {
        if (_busy || _confirming || TopLevel.GetTopLevel(Surface) is not { } topLevel) return;
        var files = await topLevel.StorageProvider.OpenFilePickerAsync(new FilePickerOpenOptions
        {
            Title = _localizer.GetString("Flash_MtkAuthFile"),
            AllowMultiple = false,
            FileTypeFilter = [FilePickerFileTypes.All]
        });
        if (_busy || _confirming || files.Count != 1 || files[0].TryGetLocalPath() is not { } path) return;
        _mtkAuthFile = File.Exists(path) ? path : null;
        Field<TextBlock>("MtkAuthFileText").Text = _mtkAuthFile is { } file ? Path.GetFileName(file) : string.Empty;
        ToolTip.SetTip(Field<TextBlock>("MtkAuthFileText"), _mtkAuthFile ?? string.Empty);
        AppendLog(_mtkAuthFile is null
            ? _localizer.GetString("Flash_MtkAuthFile")
            : $"{_localizer.GetString("Flash_MtkAuthFile")}: {_mtkAuthFile}");
    }

    private static MtkEmiParameters ReadEmi(string path)
    {
        using (var stream = File.OpenRead(path))
        {
            try
            {
                return MtkEmiReader.ReadPreloader(stream, 0, MtkEmiPayloadLayout.BootloaderInfo);
            }
            catch (InvalidDataException)
            {
            }
        }

        using var retry = File.OpenRead(path);
        return MtkEmiReader.ReadPreloader(retry, 0, MtkEmiPayloadLayout.BinaryParameters);
    }



    /// <summary>
    /// Erases the selected EDL partitions over the sector range declared by the manifest;
    /// <c>NUM_DISK_SECTORS</c> relative addresses are forwarded as-is for the target to evaluate.
    /// Erasure is irreversible, so the user must confirm first, and every NAK is reported as a
    /// failure rather than treated as success.
    /// <para>按清单声明的扇区范围擦除所选 EDL 分区；<c>NUM_DISK_SECTORS</c> 相对地址原样下发、由目标端
    /// 求值。擦除不可恢复，执行前需用户确认，且每条 NAK 都按失败上报而不是当作成功。</para>
    /// </summary>
    internal async void OnEdlEraseClick(object? sender, RoutedEventArgs e)
    {
        if (_busy || _confirming || SelectedDevice is not { Protocol: DeviceProtocolKind.Edl } device ||
            TopLevel.GetTopLevel(Surface) is not Window owner) return;
        var selected = Partitions
            .Where(row => row.IsSelected && IsWritableEntry(row))
            .ToArray();
        if (selected.Length == 0) return;
        if (!TryBuildEdlInitialization(out var initialization)) return;
        if (!TryReadEdlGptEntryOverrides(out var gptEntryLba, out var gptEntryCount, out var gptEntrySize)) return;
        var language = _localizer;
        _confirming = true;
        bool confirmed;
        try
        {
            confirmed = await DialogService.ConfirmAsync(owner, language.GetString("Flash_EdlErase"),
                $"{language.GetString("Flash_EdlEraseConfirm")}{Environment.NewLine}{device.DisplayName} · {string.Join(", ", selected.Select(row => row.Name))}");
        }
        finally { _confirming = false; }
        if (!confirmed || selected.Any(row => !row.IsSelected || !Partitions.Contains(row))) return;

        using var cancellation = new CancellationTokenSource();
        _flashCancellation = cancellation;
        SetBusy(true);
        SetRowsQueued(selected);
        try
        {
            await App.DeviceMonitor.RunEdlAsync(device, async edl =>
            {
                await ConfigureEdlAsync(edl, initialization, cancellation.Token).ConfigureAwait(true);
                FirehoseGptSnapshot? deviceGpt = null;
                foreach (var row in selected)
                {
                    cancellation.Token.ThrowIfCancellationRequested();
                    var entry = _edlEntries.TryGetValue(row, out var manifestEntry)
                        ? manifestEntry
                        : EdlGptPartitionService.ResolveEntry(
                            deviceGpt ??= await EdlMaintenanceOperations.ReadGptWithEntryOverridesAsync(edl,
                                SelectedEdlLun, gptEntryLba, gptEntryCount, gptEntrySize, cancellation.Token)
                                .ConfigureAwait(true),
                            row.Name);
                    var displayName = entry.Label.Length > 0 ? entry.Label : entry.Filename;
                    if (entry.NumPartitionSectors <= 0)
                    {
                        throw new InvalidDataException(string.Format(
                            language.GetString("Flash_EdlEraseRangeUnknown"), displayName));
                    }

                    SetRowRunning(row, "Flash_Status_Erasing");
                    var outcome = await EdlMaintenanceOperations.EraseRangesAsync(edl,
                        [new EdlEraseRange(displayName, entry.StartSector, entry.NumPartitionSectors,
                            entry.PhysicalPartitionNumber)], progress: null, cancellation.Token).ConfigureAwait(true);
                    if (!outcome.Success)
                    {
                        throw new InvalidOperationException(string.Format(
                            language.GetString("Flash_EdlEraseFailed"), displayName, outcome.Summary));
                    }

                    AppendLog(displayName);
                    SetRowFinished(row, success: true);
                }

                return true;
            }, cancellation.Token);
        }
        catch (OperationCanceledException) { AppendLog(language.GetString("Flash_Canceled")); }
        catch (Exception ex)
        {
            AppendError(ex);
            foreach (var row in selected.Where(row => row.State == FlashRowState.Running))
            {
                SetRowFinished(row, success: false);
            }
        }
        finally
        {
            MarkUnfinishedSkipped();
            UpdateOverall();
            SetBusy(false);
            _flashCancellation = null;
            UpdateEdlButton();
        }
    }


    /// <summary>
    /// Resets the selected EDL device over firehose; the user must confirm before the command is sent.
    /// <para>经 firehose 复位所选 EDL 设备；执行前需用户确认。</para>
    /// </summary>
    internal async void OnEdlResetClick(object? sender, RoutedEventArgs e)
        => await RunEdlPowerRequestAsync("Flash_EdlReset", "Flash_EdlResetConfirm", "Flash_EdlResetDone",
            (session, cancellationToken) => EdlMaintenanceOperations.PowerAsync(session, RebootOption.Reset,
                cancellationToken));

    /// <summary>
    /// Normalises the slot text to a lowercase identifier that may be sent: the two slot lineages emit
    /// either <c>slot="a"</c> or <c>slot="1"</c>, so both a/b and 0/1 are accepted here and the value the
    /// user wrote is forwarded unchanged, with no conversion.
    /// <para>把槽位文本归一化为可发送的小写标识：两种设备谱系分别以 <c>slot="a"</c> 与
    /// <c>slot="1"</c> 的形式下发，因此这里同时接受 a/b 与 0/1，并按用户所写的值原样发送，不做任何换算。</para>
    /// </summary>
    /// <param name="text">The raw box text. <para>输入框原文。</para></param>
    /// <returns>The normalised slot, or <see langword="null"/>. <para>归一化后的槽位，或
    /// <see langword="null"/>。</para></returns>
    internal static string? NormalizeEdlSlot(string? text) =>
        text?.Trim().ToLowerInvariant() is { Length: 1 } slot && "ab01".Contains(slot, StringComparison.Ordinal)
            ? slot
            : null;


    /// <summary>
    /// Routes every region-level read or erase through one session template: build the initialization,
    /// mark the page busy, create a cancellation source, then run the body on the already-configured
    /// EDL session. These entries consume the session the discovery layer provides and never start
    /// an extra handshake of their own.
    /// <para>把区域级读写与擦除动作接到同一套会话样板上：解析初始化、置忙、建取消源，并在已配置好的
    /// EDL 会话上执行调用体。这些入口只消费发现层已有的会话，不自行发起额外握手。</para>
    /// </summary>
    /// <param name="body">The operation to run, returning the summary line to log.
    /// <para>要执行的操作，返回写入日志的摘要行。</para></param>
    private async Task RunEdlRegionOperationAsync(
        Func<EdlSession, IProgress<FlashProgress>, CancellationToken, Task<string>> body)
    {
        if (_busy || _confirming || SelectedDevice is not { Protocol: DeviceProtocolKind.Edl } device ||
            !TryBuildEdlInitialization(out var initialization))
        {
            return;
        }

        var language = _localizer;
        using var cancellation = new CancellationTokenSource();
        _flashCancellation = cancellation;
        SetBusy(true);
        try
        {
            var progress = new Progress<FlashProgress>(update => AppendLog(update.Status));
            var summary = await App.DeviceMonitor.RunEdlAsync(device, async edl =>
            {
                await EdlMaintenanceOperations.InitializeSessionAsync(edl, EffectiveEdlProgrammer, initialization,
                    EffectiveEdlProgrammerImages, cancellation.Token).ConfigureAwait(true);
                return await body(edl, progress, cancellation.Token).ConfigureAwait(true);
            }, cancellation.Token).ConfigureAwait(true);
            AppendLog(summary);
        }
        catch (OperationCanceledException) { AppendLog(language.GetString("Flash_Canceled")); }
        catch (Exception ex) { AppendError(ex); }
        finally
        {
            _flashCancellation = null;
            SetBusy(false);
            UpdateEdlButton();
        }
    }

    /// <summary>
    /// Confirms a region action that submits a command to a device: the dialog body names the target too, so an
    /// intent formed for a previous device cannot land on the current lease.
    /// <para>确认一个会向设备提交命令的区域动作：对话框正文同时点名目标设备，避免把上一台设备的
    /// 意图落到当前租约上。</para>
    /// </summary>
    /// <param name="titleKey">The localized action title key. <para>本地化动作标题的键。</para></param>
    /// <returns><see langword="true"/> when the user confirmed.
    /// <para>用户确认时为 <see langword="true"/>。</para></returns>
    private async Task<bool> ConfirmEdlRegionWriteAsync(string titleKey)
    {
        if (_confirming || TopLevel.GetTopLevel(Surface) is not Window owner || SelectedDevice is not { } device)
        {
            return false;
        }

        var language = _localizer;
        _confirming = true;
        bool confirmed;
        try
        {
            confirmed = await DialogService.ConfirmAsync(owner, language.GetString(titleKey),
                $"{language.GetString("Flash_EdlRegionConfirmBody")}{Environment.NewLine}{device.DisplayName}");
        }
        finally { _confirming = false; }

        return confirmed;
    }

    /// <summary>
    /// The session template for service calls that open their own session: the EDL storage-control service loads
    /// the programmer and initializes the session itself, while the page only supplies validated input plus the
    /// busy/cancellation state.
    /// <para>走设备监视器会话的服务级调用样板：EDL 存储控制服务自己打开会话并加载 programmer，
    /// 页面只提供已校验的输入与忙碌/取消状态。</para>
    /// </summary>
    /// <param name="body">The service call returning the summary line. <para>返回摘要行的服务调用。</para></param>
    private async Task RunEdlStorageServiceCallAsync(Func<CancellationToken, Task<string>> body)
    {
        if (_busy || _confirming) return;
        var language = _localizer;
        using var cancellation = new CancellationTokenSource();
        _flashCancellation = cancellation;
        SetBusy(true);
        try
        {
            AppendLog(await body(cancellation.Token).ConfigureAwait(true));
        }
        catch (OperationCanceledException) { AppendLog(language.GetString("Flash_Canceled")); }
        catch (Exception ex) { AppendError(ex); }
        finally
        {
            _flashCancellation = null;
            SetBusy(false);
            UpdateEdlButton();
        }
    }


    /// <summary>
    /// Reads the connected EDL target's information through whichever protocol stages it currently reaches,
    /// formats every row, and publishes them to the pane and the log.
    /// <para>通过目标当前抵达的协议阶段读取已连接 EDL 设备的信息，格式化每一行，并送入面板与日志。</para>
    /// </summary>
    /// <remarks>
    /// Sahara stops before the loader runs, so it reports the HELLO facts, the chip identity the bootrom already
    /// answered, and the transport; Firehose adds the negotiated capabilities, the storage geometry and the
    /// active A/B slot. The read never uploads a programmer, never writes storage and never changes the boot
    /// slot, so it stays safe on a device the user has not decided to flash yet.
    /// <para>Sahara 阶段在加载器运行之前结束，因此报告 HELLO 信息、bootrom 已应答的芯片身份与传输方式；
    /// Firehose 阶段再补充协商能力、存储几何信息与活动 A/B 槽位。本次读取从不上传 programmer、不写存储、
    /// 不修改启动槽位，因此在用户尚未决定刷写的设备上仍然安全。</para>
    /// </remarks>
    /// <param name="sender">The read button. <para>读取按钮。</para></param>
    /// <param name="e">The routed click event. <para>点击路由事件。</para></param>
    private async Task RunEdlDeviceInfoAsync(object? sender, RoutedEventArgs e)
    {
        if (SelectedDevice is not { Protocol: DeviceProtocolKind.Edl } device) return;
        var language = _localizer;
        await RunEdlInfoReadAsync(device, language);
    }

    private async Task RunEdlInfoReadAsync(DetectedDevice device, ILocalizer language)
    {
        using var cancellation = new CancellationTokenSource();
        _flashCancellation = cancellation;
        var statusEpoch = BeginDeviceStatusRefresh();
        SetBusy(true);
        try
        {
            var snapshot = await App.DeviceMonitor.RunEdlAsync(device, async session =>
            {
                var sahara = await EdlInfoCollector.CollectSaharaAsync(session, cancellation.Token);
                if (session.IsConfigured)
                {
                    var firehose = await EdlInfoCollector.CollectFirehoseAsync(session, SelectedEdlLun,
                        cancellationToken: cancellation.Token).ConfigureAwait(true);
                    return EdlInfoCollector.Merge(sahara, firehose);
                }

                return sahara;
            }, cancellation.Token).ConfigureAwait(true);

            var rows = EdlInfoFormatter.Format(snapshot);
            PublishEdlInfoRows(rows, language, device.Key, statusEpoch);
            AppendLog(rows.Count == 0
                ? language.GetString("Flash_EdlInfoEmpty")
                : string.Format(language.GetString("Flash_EdlInfoDone"), rows.Count));
        }
        catch (OperationCanceledException) { AppendLog(language.GetString("Flash_Canceled")); }
        catch (Exception ex) { AppendError(ex); }
        finally
        {
            _flashCancellation = null;
            SetBusy(false);
            UpdateEdlButton();
        }
    }

    private void PublishEdlInfoRows(IReadOnlyList<EdlInfoRow> rows, ILocalizer language, string deviceKey,
        int statusEpoch)
    {
        if (statusEpoch != _rkStatusRefreshEpoch)
        {
            return;
        }

        ReplaceDeviceStatus(deviceKey, BuildEdlStatusRows(rows, language));
    }

    /// <summary>
    /// Projects the rows of one EDL device-information read onto the device status table; the mapping is its own method
    /// so the read itself stays free of presentation detail.
    /// <para>把一次 EDL 设备信息读取的行投影到设备状态表；映射单独成方法，使读取本身不含呈现细节。</para>
    /// </summary>
    /// <param name="rows">Rows the formatter produced. <para>格式化器产生的行。</para></param>
    /// <param name="language">The active localizer. <para>当前本地化器。</para></param>
    /// <returns>Status rows in the order the read reported them. <para>按读取上报顺序排列的状态行。</para></returns>
    internal static List<FlashDeviceStatusEntry> BuildEdlStatusRows(IReadOnlyList<EdlInfoRow> rows, ILocalizer language)
    {
        ArgumentNullException.ThrowIfNull(rows);
        ArgumentNullException.ThrowIfNull(language);
        var statusRows = new List<FlashDeviceStatusEntry>(rows.Count);
        foreach (var row in rows)
        {
            statusRows.Add(new FlashDeviceStatusEntry
            {
                Key = FlashDeviceStatusRowKeys.EdlInfo,
                Name = language.GetString(row.Key),
                Value = row.Value
            });
        }

        return statusRows;
    }

    /// <summary>
    /// Dumps the pane-selected LUN into <c>lun-N.bin</c> inside the chosen directory; the summary names the
    /// transferred byte count and the per-region SHA-256.
    /// <para>把界面选中的 LUN 整区转储到已选目录下的 <c>lun-N.bin</c>；摘要写明字节数与逐区 SHA-256。</para>
    /// </summary>
    /// <param name="sender">The read button. <para>读取按钮。</para></param>
    /// <param name="e">The routed click event. <para>点击路由事件。</para></param>
    internal async void OnEdlReadLunClick(object? sender, RoutedEventArgs e)
    {
        if (_busy || _confirming || TopLevel.GetTopLevel(Surface) is not Window owner) return;
        var language = _localizer;
        _confirming = true;
        IReadOnlyList<IStorageFolder> folders;
        try
        {
            folders = await owner.StorageProvider.OpenFolderPickerAsync(new FolderPickerOpenOptions
            {
                Title = language.GetString("Flash_EdlRegionDirChoose"),
                AllowMultiple = false
            });
        }
        finally { _confirming = false; }
        if (folders.Count == 0 || folders[0].TryGetLocalPath() is not { Length: > 0 } directory) return;
        if (!await ConfirmEdlRegionWriteAsync("Flash_EdlReadLun")) return;
        var lun = SelectedEdlLun;
        var destination = Path.Combine(directory, $"lun-{lun}.bin");
        await RunEdlRegionOperationAsync(async (session, _, token) =>
        {
            var result = await EdlMaintenanceOperations.ReadLunRegionToFileAsync(session, lun, destination,
                progress: null, token).ConfigureAwait(true);
            return string.Format(System.Globalization.CultureInfo.CurrentCulture,
                language.GetString("Flash_EdlReadLunResult"),
                Path.GetFileName(destination),
                result.BytesTransferred.ToString(System.Globalization.CultureInfo.InvariantCulture),
                result.Sha256Hex);
        });
    }

    /// <summary>
    /// Points the boot medium at the stated physical partition number; the range is validated by the service
    /// and the dialog only names the target about to be submitted.
    /// <para>把启动介质指向给定的物理分区号；取值范围由服务层校验，对话框只描述将要提交的目标。</para>
    /// </summary>
    /// <param name="sender">The set button. <para>设置按钮。</para></param>
    /// <param name="e">The routed click event. <para>点击路由事件。</para></param>
    internal async void OnEdlSetBootableClick(object? sender, RoutedEventArgs e)
    {
        if (SelectedDevice is not { Protocol: DeviceProtocolKind.Edl } device ||
            !int.TryParse(Field<TextBox>("EdlBootableValueBox").Text?.Trim(), System.Globalization.NumberStyles.Integer,
                System.Globalization.CultureInfo.InvariantCulture, out var value) || value is < 0 or > 255 ||
            !TryBuildEdlInitialization(out var initialization))
        {
            AppendLog(_localizer.GetString("Flash_EdlBootableValueInvalid"));
            return;
        }

        if (!await ConfirmEdlRegionWriteAsync("Flash_EdlSetBootable")) return;
        await RunEdlStorageServiceCallAsync(async token =>
        {
            var result = await EdlStorageControlService.SetBootableStorageDriveAsync(
                new DeviceInfo(device), value, token, EffectiveEdlProgrammer, initialization,
                EffectiveEdlProgrammerImages).ConfigureAwait(true);
            return result.Summary;
        });
    }

    /// <summary>
    /// One entry of the reboot-target selector: the target mode plus the localised label shown for it.
    /// <para>重启目标选择器的一项：目标模式与为其显示的本地化标签。</para>
    /// </summary>
    /// <param name="Target">The target mode this entry selects. <para>本项选中的目标模式。</para></param>
    /// <param name="Label">The localised label shown in the pane. <para>面板中显示的本地化标签。</para></param>
    internal sealed record EdlRebootTargetOption(EdlRebootTarget Target, string Label)
    {
        /// <summary>Returns the label, so the combo box renders text without a display template.
        /// <para>返回标签，使下拉框无需显示模板即可呈现文本。</para></summary>
        /// <returns>The localised label. <para>本地化标签。</para></returns>
        public override string ToString() => Label;
    }

    /// <summary>
    /// Fills the reboot-target selector with the modes this build can reach.
    /// <para>用本构建可达的模式填充重启目标选择器。</para>
    /// </summary>
    private void UpdateEdlRebootTargetOptions()
    {
        var box = Field<ComboBox>("EdlRebootTargetBox");
        var previous = box.SelectedItem is EdlRebootTargetOption option ? option.Target : EdlRebootTarget.System;
        EdlRebootTargetOption[] items =
        [
            new EdlRebootTargetOption(EdlRebootTarget.System, _localizer.GetString("Flash_EdlRebootSystem")),
            new EdlRebootTargetOption(EdlRebootTarget.Recovery, _localizer.GetString("Flash_EdlRebootRecovery")),
            new EdlRebootTargetOption(EdlRebootTarget.Fastbootd, _localizer.GetString("Flash_EdlRebootFastbootd")),
            new EdlRebootTargetOption(EdlRebootTarget.Edl, _localizer.GetString("Flash_EdlRebootEdl")),
            new EdlRebootTargetOption(EdlRebootTarget.PowerOff, _localizer.GetString("Flash_EdlRebootPowerOff")),
        ];
        box.ItemsSource = items;
        box.SelectedItem = items.FirstOrDefault(item => item.Target == previous) ?? items[0];
    }
    /// <summary>
    /// Reboots the connected EDL target into the mode selected in the pane. System, power-off and EDL are a
    /// bare power command; recovery and fastbootd write a bootloader control block to the misc partition
    /// first and then reset, because the power command alone cannot name a target mode.
    /// <para>把已连接的 EDL 设备重启到面板中选择的模式。系统、关机与 EDL 只需一条 power 命令；
    /// recovery 与 fastbootd 先把引导控制块写入 misc 分区再复位，因为 power 命令本身无法指定目标模式。</para>
    /// </summary>
    /// <remarks>
    /// The misc image comes from the pane's control-image box, so a caller who supplies none is refused
    /// instead of receiving a plain reset that would silently boot the system.
    /// <para>misc 镜像取自面板的控制镜像输入框，因此未提供镜像的调用方会被拒绝，而不是得到一次静默启动系统的
    /// 普通复位。</para>
    /// </remarks>
    /// <param name="sender">The reboot-target button. <para>重启目标按钮。</para></param>
    /// <param name="e">The routed click event. <para>点击路由事件。</para></param>
    internal async void OnEdlRebootTargetClick(object? sender, RoutedEventArgs e)
    {
        if (SelectedDevice is not { Protocol: DeviceProtocolKind.Edl } || _busy || _confirming) return;
        var language = _localizer;
        if (Field<ComboBox>("EdlRebootTargetBox").SelectedItem is not EdlRebootTargetOption option)
        {
            AppendLog(language.GetString("Flash_EdlRebootTarget"));
            return;
        }

        var plan = EdlModeSwitchPlanner.Plan(option.Target);
        if (plan.BootloaderControlImage is not null)
        {
            await RunEdlPowerWithBootImageAsync(plan, language);
            return;
        }

        await RunEdlPowerRequestAsync("Flash_EdlRebootTarget", "Flash_EdlRebootTargetConfirm",
            "Flash_EdlRebootTargetDone",
            (session, cancellationToken) => EdlMaintenanceOperations.PowerAsync(session,
                EdlModeSwitchPlanner.ToRebootOption(option.Target), cancellationToken));
    }

    /// <summary>
    /// Picks the bootloader control image that recovery and fastbootd require, so the reboot-target action
    /// has a real image instead of refusing for lack of one.
    /// <para>选择 recovery 与 fastbootd 所需的引导控制镜像，使重启目标动作拥有真实镜像而不是因缺少镜像而拒绝。</para>
    /// </summary>
    /// <param name="sender">The pick button. <para>选择按钮。</para></param>
    /// <param name="e">The routed click event. <para>点击路由事件。</para></param>
    internal async void OnEdlBootImageClick(object? sender, RoutedEventArgs e)
    {
        if (_busy || _confirming || TopLevel.GetTopLevel(Surface) is not { } topLevel) return;
        var files = await topLevel.StorageProvider.OpenFilePickerAsync(new FilePickerOpenOptions
        {
            Title = _localizer.GetString("Flash_EdlBootImageChoose"),
            AllowMultiple = false,
            FileTypeFilter = [FilePickerFileTypes.All]
        });
        if (files.Count != 1 || files[0].TryGetLocalPath() is not { Length: > 0 } path) return;
        Field<TextBox>("EdlBootImageBox").Text = path;
        AppendLog(string.Format(CultureInfo.InvariantCulture,
            _localizer.GetString("Flash_Log_FileChosen"), Path.GetFileName(path)));
    }
    /// <summary>
    /// Writes the bootloader control block the selected target needs and then resets, so recovery and
    /// fastbootd become reachable instead of being refused.
    /// <para>写入所选目标所需的引导控制块再复位，使 recovery 与 fastbootd 可达而不是被拒绝。</para>
    /// </summary>
    /// <param name="plan">The plan naming the control image. <para>指明控制镜像的计划。</para></param>
    /// <param name="language">The active localizer. <para>当前本地化器。</para></param>
    private async Task RunEdlPowerWithBootImageAsync(EdlModeSwitchPlan plan, ILocalizer language)
    {
        var imagePath = Field<TextBox>("EdlBootImageBox").Text?.Trim() ?? string.Empty;
        if (imagePath.Length == 0 || !File.Exists(imagePath))
        {
            AppendLog(string.Format(language.GetString("Flash_EdlRebootTargetMissingMisc"),
                plan.BootloaderControlImage ?? string.Empty));
            return;
        }

        var image = await File.ReadAllBytesAsync(imagePath);
        if (!await ConfirmEdlRegionWriteAsync("Flash_EdlRebootTarget")) return;
        if (SelectedDevice is not { Protocol: DeviceProtocolKind.Edl } device) return;
        if (!TryBuildEdlInitialization(out var initialization)) return;

        using var cancellation = new CancellationTokenSource();
        _flashCancellation = cancellation;
        SetBusy(true);
        try
        {
            await App.DeviceMonitor.RunEdlAsync(device, async session =>
            {
                await EdlMaintenanceOperations.InitializeSessionAsync(session, EffectiveEdlProgrammer, initialization,
                    EffectiveEdlProgrammerImages, cancellation.Token).ConfigureAwait(true);
                var written = await EdlMaintenanceOperations.WriteBootloaderControlAndResetAsync(session, image,
                    SelectedEdlLun, cancellation.Token).ConfigureAwait(true);
                AppendLog(string.Format(language.GetString("Flash_EdlBootImageWritten"),
                    written.Lun, written.StartSector, written.SectorCount));
                if (!written.ResetAcknowledged)
                {
                    throw new InvalidOperationException(string.Format(
                        language.GetString("Flash_EdlPowerNotAcknowledged"), written.PowerStatus));
                }

                return true;
            }, cancellation.Token);
            AppendLog(language.GetString("Flash_EdlRebootTargetDone"));
        }
        catch (OperationCanceledException) { AppendLog(language.GetString("Flash_Canceled")); }
        catch (Exception ex) { AppendError(ex); }
        finally
        {
            _flashCancellation = null;
            SetBusy(false);
            UpdateEdlButton();
        }
    }

    /// <summary>
    /// Reads one partition's SHA-256: a read-only command whose only input is the partition name, with the
    /// extent resolved from the device's own partition table.
    /// <para>读取指定分区的 SHA-256：只读命令，输入只有分区名，区间由设备自身分区表解析。</para>
    /// </summary>
    /// <param name="sender">The digest button. <para>摘要按钮。</para></param>
    /// <param name="e">The routed click event. <para>点击路由事件。</para></param>
    internal async void OnEdlPartitionDigestClick(object? sender, RoutedEventArgs e)
    {
        if (SelectedDevice is not { Protocol: DeviceProtocolKind.Edl } device) return;
        var partition = Field<TextBox>("EdlDigestPartitionBox").Text?.Trim() ?? string.Empty;
        if (partition.Length == 0 || !TryBuildEdlInitialization(out var initialization))
        {
            AppendLog(_localizer.GetString("Flash_EdlDigestPartitionMissing"));
            return;
        }

        await RunEdlStorageServiceCallAsync(async token =>
        {
            var digest = await EdlStorageControlService.GetPartitionSha256Async(
                new DeviceInfo(device), partition, SelectedEdlLun, token, EffectiveEdlProgrammer,
                initialization, EffectiveEdlProgrammerImages).ConfigureAwait(true);
            return $"{digest.Partition} [{digest.StartSector} x{digest.SectorCount}] lun {digest.Lun}: {digest.Sha256Hex}";
        });
    }


    /// <summary>
    /// Runs one power or slot request on the configured EDL session after confirmation; a request the
    /// target did not acknowledge is thrown as a failure with the outcome text, and session
    /// retirement stays the protocol layer's concern.
    /// <para>在确认之后于已配置的 EDL 会话上执行一次电源或槽位请求；未被 ACK 的请求以结果文本作为失败抛出，
    /// 会话 retirement 由协议层负责。</para>
    /// </summary>
    private async Task RunEdlPowerRequestAsync(string titleKey, string confirmKey, string doneKey,
        Func<EdlSession, CancellationToken, Task<EdlMaintenanceOutcome>> request)
    {
        if (_busy || _confirming || SelectedDevice is not { Protocol: DeviceProtocolKind.Edl } ||
            TopLevel.GetTopLevel(Surface) is not Window owner) return;
        var language = _localizer;
        _confirming = true;
        bool confirmed;
        try
        {
            confirmed = await DialogService.ConfirmAsync(owner, language.GetString(titleKey),
                language.GetString(confirmKey));
        }
        finally { _confirming = false; }
        if (!confirmed || SelectedDevice is not { Protocol: DeviceProtocolKind.Edl } current) return;
        if (!TryBuildEdlInitialization(out var initialization)) return;

        using var cancellation = new CancellationTokenSource();
        _flashCancellation = cancellation;
        SetBusy(true);
        try
        {
            await App.DeviceMonitor.RunEdlAsync(current, async edl =>
            {
                await EdlMaintenanceOperations.InitializeSessionAsync(edl, EffectiveEdlProgrammer, initialization,
                    EffectiveEdlProgrammerImages, cancellation.Token).ConfigureAwait(true);
                var outcome = await request(edl, cancellation.Token).ConfigureAwait(true);
                if (!outcome.Success)
                {
                    throw new InvalidOperationException(string.Format(
                        language.GetString("Flash_EdlPowerNotAcknowledged"), outcome.Summary));
                }

                return true;
            }, cancellation.Token);
            AppendLog(language.GetString(doneKey));
        }
        catch (OperationCanceledException) { AppendLog(language.GetString("Flash_Canceled")); }
        catch (Exception ex) { AppendError(ex); }
        finally
        {
            _flashCancellation = null;
            SetBusy(false);
            UpdateEdlButton();
        }
    }

    /// <summary>
    /// Reads the selected EDL partitions back into a user directory; with XML generation enabled,
    /// a rawprogram manifest is written from the results and the generalized option rewrites
    /// entries abutting the disk end as relative <c>NUM_DISK_SECTORS-</c> start sectors.
    /// A row taken from a manifest keeps the manifest's own address; any other row is resolved by
    /// name on the selected LUN first and then on every other LUN the enumeration found readable,
    /// because one target keeps partitions on several regions.
    /// <para>回读所选 EDL 分区到用户目录；勾选生成 XML 时按回读结果写出 rawprogram 清单，
    /// 通用化选项把与磁盘末尾相邻的条目改写为 <c>NUM_DISK_SECTORS-</c> 相对起始扇区。
    /// 来自清单的行沿用清单自身的地址；其余行先按所选 LUN 查名，查不到再到枚举出的每个可读 LUN 查找，
    /// 因为同一目标会把分区分散在多个区域。</para>
    /// </summary>
    internal async void OnEdlReadbackClick(object? sender, RoutedEventArgs e)
    {
        if (_busy || _confirming ||
            SelectedDevice is not { Protocol: DeviceProtocolKind.Edl } device ||
            TopLevel.GetTopLevel(Surface) is not { } topLevel) return;
        var selected = Partitions
            .Where(row => row.IsSelected && IsWritableEntry(row))
            .ToArray();
        if (selected.Length == 0) return;
        if (!TryBuildEdlInitialization(out var initialization)) return;
        if (!TryReadEdlGptEntryOverrides(out var gptEntryLba, out var gptEntryCount, out var gptEntrySize)) return;
        var folders = await topLevel.StorageProvider.OpenFolderPickerAsync(new FolderPickerOpenOptions
        {
            Title = _localizer.GetString("Flash_EdlReadbackSelected"),
            AllowMultiple = false
        });
        if (_busy || _confirming || folders.Count != 1 || folders[0].TryGetLocalPath() is not { } destination) return;
        var generateXml = Field<CheckBox>("EdlGenerateXmlBox").IsChecked == true;
        var generalized = generateXml && Field<CheckBox>("EdlGeneralizedXmlBox").IsChecked == true;
        using var cancellation = new CancellationTokenSource();
        _flashCancellation = cancellation;
        FlashPartitionEntry? readbackRow = null;
        SetBusy(true);
        try
        {
            List<EdlReadbackManifestEntry> manifest = [];
            var sectorSize = 0L;
            SetRowsQueued(selected);
            var readbackProgress = new Progress<BackupProgress>(update =>
            {
                if (readbackRow is null || update.TotalBytes <= 0)
                {
                    return;
                }

                readbackRow.TransferBytes = update.TotalBytes;
                readbackRow.TransferredBytes = update.Bytes;
                readbackRow.Percent = Math.Clamp(update.Percent, 0, 100);
                UpdateOverall();
            });
            var stoppingProgress = new Progress<EdlQuiesceProgress>(update =>
                ReportSafeStopping(update.DrainedBytes, update.TotalBytes));
            await App.DeviceMonitor.RunEdlAsync(device, async edl =>
            {
                var firehose = await ConfigureEdlAsync(edl, initialization, cancellation.Token).ConfigureAwait(true);
                var selectedLun = SelectedEdlLun;
                var scan = await EdlGptPartitionService.ScanLunSnapshotsAsync(firehose, gptEntryLba,
                    gptEntryCount, gptEntrySize, cancellation.Token, selectedLun).ConfigureAwait(true);
                if (scan is null)
                {
                    throw new InvalidOperationException(
                        "The LUN enumeration stopped before it finished; the target no longer answers. " +
                        "LUN 枚举在完成前停止，目标已不再应答。");
                }

                if (scan.IsEmpty)
                {
                    throw new InvalidOperationException(
                        $"No LUN 0..{EdlGptPartitionService.MaxScannedLun} reported a readable GPT. " +
                        $"LUN 0..{EdlGptPartitionService.MaxScannedLun} 均未能读出 GPT。");
                }

                PublishDetectedEdlLuns(scan);
                AppendLog($"{_localizer.GetString("Flash_EdlReadbackSelected")} · " +
                    DescribeLunScan(scan, _localizer));
                var snapshots = new Dictionary<int, FirehoseGptSnapshot>();
                foreach (var snapshot in scan.Snapshots)
                {
                    snapshots[snapshot.Geometry.PhysicalPartitionNumber] = snapshot;
                }

                var unreadable = scan.Skipped.Select(skipped => skipped.Lun).ToHashSet();

                async ValueTask<FirehoseGptSnapshot> SnapshotHoldingAsync(string partitionName)
                {
                    FirehoseGptSnapshot? primary = null;
                    if (!unreadable.Contains(selectedLun))
                    {
                        primary = await ReadSnapshotAsync(selectedLun, gptEntryLba, gptEntryCount, gptEntrySize)
                            .ConfigureAwait(true);
                        if (Carries(primary, partitionName))
                        {
                            return primary;
                        }
                    }

                    for (var candidate = 0; candidate < EdlGptPartitionService.ScannedLunCount; candidate++)
                    {
                        if (candidate == selectedLun || unreadable.Contains(candidate))
                        {
                            continue;
                        }

                        cancellation.Token.ThrowIfCancellationRequested();
                        FirehoseGptSnapshot scanned;
                        try
                        {
                            scanned = await ReadSnapshotAsync(candidate, null, null, null).ConfigureAwait(true);
                        }
                        catch (Exception failure) when (failure is not OperationCanceledException
                            and not ObjectDisposedException)
                        {
                            continue;
                        }

                        if (Carries(scanned, partitionName))
                        {
                            return scanned;
                        }
                    }

                    return primary ?? scan.Snapshots[0];
                }

                async ValueTask<FirehoseGptSnapshot> ReadSnapshotAsync(int region, ulong? entryLba,
                    uint? entryCount, uint? entrySize)
                {
                    if (snapshots.TryGetValue(region, out var cached))
                    {
                        return cached;
                    }

                    var snapshot = await firehose.ReadGptWithPartitionEntryOverridesAsync(region, entryLba,
                        entryCount, entrySize, cancellationToken: cancellation.Token).ConfigureAwait(true);
                    snapshots[region] = snapshot;
                    return snapshot;
                }

                static bool Carries(FirehoseGptSnapshot snapshot, string partitionName)
                    => snapshot.Table.Partitions.Any(partition =>
                        string.Equals(partition.Name, partitionName, StringComparison.Ordinal));

                foreach (var row in selected)
                {
                    cancellation.Token.ThrowIfCancellationRequested();
                    ClearSafeStopping();
                    readbackRow = row;
                    SetRowRunning(row, "Flash_Status_Flashing");
                    RawProgramEntry entry;
                    if (_edlEntries.TryGetValue(row, out var manifestEntry))
                    {
                        entry = manifestEntry;
                    }
                    else
                    {
                        var holder = await SnapshotHoldingAsync(row.Name).ConfigureAwait(true);
                        entry = EdlGptPartitionService.ResolveEntry(holder, row.Name);
                        row.StorageMedium = $"LUN {entry.PhysicalPartitionNumber}";
                        if (entry.PhysicalPartitionNumber != selectedLun)
                        {
                            AppendLog($"{row.Name} · LUN {entry.PhysicalPartitionNumber}");
                        }
                    }

                    var displayName = string.IsNullOrEmpty(entry.Label) ? entry.Filename : entry.Label;
                    var outputPath = Path.Combine(destination,
                        entry.Filename.Length > 0 ? entry.Filename : $"{displayName}.img");
                    var result = await BackupService.BackupEdlPartitionAsync(
                        edl, entry, outputPath, readbackProgress, stoppingProgress, cancellation.Token).ConfigureAwait(true);
                    AppendLog(result.Summary);
                    SetRowFinished(row, result.Success);
                    if (!result.Success) return false;
                    if (!generateXml) continue;
                    var geometry = await firehose.GetStorageGeometryAsync(
                        entry.PhysicalPartitionNumber, cancellation.Token).ConfigureAwait(true);
                    sectorSize = entry.SectorSizeInBytes > 0 ? entry.SectorSizeInBytes : geometry.SectorSize;
                    manifest.Add(new EdlReadbackManifestEntry
                    {
                        PartitionName = displayName,
                        StartSector = FlashService.ParseStartSectorValue(entry.StartSector, geometry.SectorCount),
                        SectorCount = entry.NumPartitionSectors,
                        PhysicalPartitionNumber = entry.PhysicalPartitionNumber,
                        NumDiskSectors = geometry.SectorCount,
                        FileName = Path.GetFileName(outputPath)
                    });
                }

                return true;
            }, cancellation.Token);
            if (generateXml && manifest.Count > 0)
            {
                var manifestPath = Path.Combine(destination, "rawprogram_readback.xml");
                await EdlReadbackManifestWriter.WriteAsync(
                    manifestPath, manifest, sectorSize, numDiskSectors: 0, generalized,
                    cancellation.Token).ConfigureAwait(true);
                AppendLog(string.Format(CultureInfo.InvariantCulture,
                    _localizer.GetString("Flash_Log_ManifestWritten"), Path.GetFileName(manifestPath)));
            }
        }
        catch (OperationCanceledException) { MarkUnfinishedSkipped(); }
        catch (Exception ex)
        {
            AppendError(ex);
            if (readbackRow is { } failedRow && failedRow.State is FlashRowState.Queued or FlashRowState.Running)
            {
                SetRowFinished(failedRow, success: false);
            }
        }
        finally
        {
            MarkUnfinishedSkipped();
            ClearSafeStopping();
            _flashCancellation = null;
            SetBusy(false);
            UpdateOverall();
            UpdateEdlButton();
        }
    }

    /// <summary>
    /// <para>对已准备好的 MTK 计划做二次确认并执行：确认框给出操作数与总量，进度按步骤回写到对应行，
    /// 结束后统一补完未标记的行并写入结果摘要。刷写与擦除共用该流程，仅标题资源键不同。</para>
    /// Confirms and executes a prepared MTK plan: the dialog reports the operation count and total
    /// size, progress is written back to each row by step, and the run finishes every unmarked row
    /// and writes one result summary. Flashing and erasing share this flow and differ only in the
    /// title resource key.
    /// </summary>
    /// <param name="preparation">The prepared one-shot plan. <para>已准备好的一次性计划。</para></param>
    /// <param name="rows">Rows whose progress tracks the plan's steps. <para>进度对应计划各步骤的行。</para></param>
    /// <param name="owner">Window owning the confirmation dialog. <para>持有确认对话框的窗口。</para></param>
    /// <param name="token">Cancellation for the execution. <para>执行阶段的取消令牌。</para></param>
    /// <param name="titleKey">Resource key for the confirmation title. <para>确认标题的资源键。</para></param>
    private async Task ExecuteMtkPlanAsync(IMtkFlashPlanPreview preparation, IReadOnlyList<FlashPartitionEntry> rows,
        Window owner, CancellationToken token, string titleKey)
    {
        var language = _localizer;
        _confirming = true;
        bool go;
        try
        {
            go = await DialogService.ConfirmAsync(owner, language.GetString(titleKey),
                string.Format(language.GetString("Flash_MtkPlanPreview"), preparation.OperationCount,
                    preparation.TotalBytes / 1024d / 1024d));
        }
        finally { _confirming = false; }
        if (!go)
        {
            AppendLog(language.GetString("Flash_Canceled"));
            return;
        }

        var progress = new Progress<MtkFlashPlanProgress>(update =>
        {
            if (update.StepIndex < 0 || update.StepIndex >= rows.Count)
            {
                return;
            }

            var row = rows[update.StepIndex];
            row.State = FlashRowState.Running;
            row.Percent = update.TotalBytes > 0
                ? (int)Math.Clamp(update.ProcessedBytes * 100 / update.TotalBytes, 0, 100)
                : 0;
            if (update.TotalBytes > 0)
            {
                row.TransferBytes = update.TotalBytes;
                row.TransferredBytes = update.ProcessedBytes;
            }
            row.StatusText = update.Phase switch
            {
                MtkFlashPhase.Writing => language.GetString("Flash_Status_Flashing"),
                MtkFlashPhase.Erasing => language.GetString("Flash_Status_Erasing"),
                MtkFlashPhase.Verifying => language.GetString("Flash_Status_Verifying"),
                MtkFlashPhase.OperationCompleted => language.GetString("Flash_Status_Succeeded"),
                _ => row.StatusText
            };
            if (update.Phase == MtkFlashPhase.OperationCompleted)
            {
                row.State = FlashRowState.Succeeded;
                row.Percent = 100;
            }

            UpdateOverall();
        });
        var result = await preparation.ExecuteAsync(progress, 120000, token);
        foreach (var row in rows.Where(row => row.State != FlashRowState.Succeeded))
        {
            SetRowFinished(row, success: true);
        }

        AppendLog(string.Format(language.GetString("Flash_MtkResultSummary"),
                result.CompletedOperations, result.WrittenBytes / 1024d / 1024d) +
            (result.VerifiedBytes > 0
                ? string.Format(language.GetString("Flash_MtkResultVerified"),
                    result.VerifiedBytes / 1024d / 1024d)
                : string.Empty));
    }

    /// <summary>
    /// Erases the selected scatter partitions: it covers both flashable rows that carry an image and
    /// policy-eligible rows without one; the range is the manifest-declared capacity and the live GPT
    /// re-checks it. Erasure is irreversible, so the user must confirm first.
    /// <para>擦除所选 scatter 分区：既覆盖有镜像的可刷写行，也覆盖无镜像但策略允许的行；范围取清单声明
    /// 的容量并由实机 GPT 复核。擦除不可恢复，执行前需用户确认。</para>
    /// </summary>
    internal async void OnMtkEraseClick(object? sender, RoutedEventArgs e)
    {
        if (_busy || _confirming || _mtkResolution is not { } resolution ||
            TopLevel.GetTopLevel(Surface) is not Window owner ||
            !string.Equals(PackagePath, _loadedPath, StringComparison.Ordinal)) return;
        var selected = Partitions
            .Where(row => row.IsSelected && _mtkPartitions.ContainsKey(row)).ToArray();
        if (selected.Length == 0) return;
        var language = _localizer;
        if (!TryReadMtkSelection(out var usbDevice, out var autoMatch))
        {
            return;
        }

        if (selected.Length > 256)
        {
            AppendLog(language.GetString("Flash_MtkTooManySteps"));
            return;
        }

        var kind = SelectedMtkStorageKind;
        if (BuildMtkFamilyPlan(erase: true, selected, verify: false) is not { } plan)
        {
            return;
        }

        _confirming = true;
        bool confirmed;
        try
        {
            confirmed = await DialogService.ConfirmAsync(owner, language.GetString("Flash_MtkErase"),
                $"{language.GetString("Flash_MtkEraseConfirm")}{Environment.NewLine}" +
                $"{resolution.StorageLabel} · {string.Join(", ", selected.Select(row => row.Name))}");
        }
        finally { _confirming = false; }
        if (!confirmed ||
            selected.Any(row => !row.IsSelected || !Partitions.Contains(row)) ||
            !string.Equals(PackagePath, _loadedPath, StringComparison.Ordinal)) return;

        using var cancellation = new CancellationTokenSource();
        _flashCancellation = cancellation;
        SetBusy(true);
        SetControlEnabled("FlashSelectedButton", false);
        SetControlEnabled("PartitionGrid", false);
        SetControlEnabled("PackagePathBox", false);
        SetControlEnabled("ChooseFileButton", false);
        SetControlEnabled("ChooseFolderButton", false);
        SetRowsQueued(selected);
        IMtkFlashPlanPreview? preparation = null;
        try
        {
            var physicalPartition = plan.PhysicalPartition;
            var matched = await BuildMtkAutoStartupAsync(kind, cancellation.Token);
            await App.DeviceMonitor.RunMtkAsync(usbDevice!, async session =>
            {
                preparation = plan.Family switch
                {
                    MtkDaProtocol.Legacy => await MtkFlashService.PrepareLegacyOnSessionAsync(session,
                        matched, plan.LegacyRegion, plan.LegacySteps, cancellation.Token),
                    MtkDaProtocol.Xml => await MtkFlashService.PrepareXmlOnSessionAsync(session,
                        matched, plan.XmlRegion!, plan.XmlSteps, cancellation.Token),
                    _ => await MtkFlashService.PrepareOnSessionAsync(session, plan.Family,
                        matched, physicalPartition, plan.XFlashEraseSteps, cancellation.Token)
                };
                await ExecuteMtkPlanAsync(preparation, selected, owner, cancellation.Token, "Flash_MtkErase");
                return true;
            }, cancellation.Token);
        }
        catch (OperationCanceledException)
        {
            AppendLog(language.GetString("Flash_Canceled"));
        }
        catch (Exception ex)
        {
            AppendError(ex);
            foreach (var row in selected.Where(row => row.State == FlashRowState.Running))
            {
                SetRowFinished(row, success: false);
            }
        }
        finally
        {
            if (preparation is not null)
            {
                try { preparation.Dispose(); }
                catch (Exception ex) { AppendError(ex); }
            }

            MarkUnfinishedSkipped();
            UpdateOverall();
            SetBusy(false);
            _flashCancellation = null;
            SetControlEnabled("FlashSelectedButton", true);
            SetControlEnabled("PartitionGrid", true);
            SetControlEnabled("PackagePathBox", true);
            SetControlEnabled("ChooseFileButton", true);
            SetControlEnabled("ChooseFolderButton", true);
            UpdateEdlButton();
        }
    }

    /// <summary>
    /// MediaTek section: its controls answer only on a MediaTek endpoint, so the pane carries the section's own condition
    /// and reports itself unusable for every other device while staying present.
    /// <para>联发科分类：其控件只在联发科端点上应答，因此由该面板持有本分类自身的条件，并在其他设备下仅表明自身不可用而保持呈现。</para>
    /// </summary>
    private void RegisterMtkControlGates()
    {
        RegisterGate("MtkExpander", FlashControlGate.SectionHeader("MtkExpander"));
        RegisterGate("MtkPane", FlashControlGate.Section("MtkPane", FlashDeviceMode.Mtk, busyDisabled: true));
        RegisterGate("ChooseMtkDaButton", FlashControlGate.Section("ChooseMtkDaButton", FlashDeviceMode.Mtk));
        RegisterGate("ChooseMtkEmiButton", FlashControlGate.Section("ChooseMtkEmiButton", FlashDeviceMode.Mtk));
        RegisterGate("ChooseMtkKeyDirButton",
            FlashControlGate.Section("ChooseMtkKeyDirButton", FlashDeviceMode.Mtk));
        RegisterGate("ChooseMtkAuthFileButton",
            FlashControlGate.Section("ChooseMtkAuthFileButton", FlashDeviceMode.Mtk));
        RegisterGate("MtkXmlPropertyQueryButton",
            FlashControlGate.Section("MtkXmlPropertyQueryButton", FlashDeviceMode.Mtk));
    }

    internal async void OnMtkFlashClick(object? sender, RoutedEventArgs e)
    {
        if (_busy || _confirming || _mtkResolution is not { } resolution ||
            TopLevel.GetTopLevel(Surface) is not Window owner ||
            !string.Equals(PackagePath, _loadedPath, StringComparison.Ordinal)) return;
        var selected = Partitions
            .Where(row => row.IsSelected && _mtkRows.ContainsKey(row)).ToArray();
        if (selected.Length == 0) return;
        var language = _localizer;
        if (!TryReadMtkSelection(out var usbDevice, out var autoMatch))
        {
            return;
        }

        if (selected.Length > 256)
        {
            AppendLog(language.GetString("Flash_MtkTooManySteps"));
            return;
        }

        var kind = SelectedMtkStorageKind;
        if (BuildMtkFamilyPlan(erase: false, selected, verify: false) is not { } plan)
        {
            return;
        }

        var target = usbDevice!.DisplayName;
        _confirming = true;
        bool confirmed;
        try
        {
            confirmed = await DialogService.ConfirmAsync(owner, language.GetString("Flash_MtkFlash"),
                $"{resolution.StorageLabel} · {target} · {string.Join(", ", selected.Select(row => row.Name))}");
        }
        finally { _confirming = false; }
        if (!confirmed ||
            selected.Any(row => !row.IsSelected || !Partitions.Contains(row)) ||
            !string.Equals(PackagePath, _loadedPath, StringComparison.Ordinal)) return;

        using var cancellation = new CancellationTokenSource();
        _flashCancellation = cancellation;
        SetBusy(true);
        SetControlEnabled("FlashSelectedButton", false);
        SetControlEnabled("PartitionGrid", false);
        SetControlEnabled("PackagePathBox", false);
        SetControlEnabled("ChooseFileButton", false);
        SetControlEnabled("ChooseFolderButton", false);
        SetRowsQueued(selected);
        IMtkFlashPlanPreview? preparation = null;
        try
        {
            var physicalPartition = plan.PhysicalPartition;
            var matched = await BuildMtkAutoStartupAsync(kind, cancellation.Token);
            await App.DeviceMonitor.RunMtkAsync(usbDevice!, async session =>
            {
                preparation = plan.Family switch
                {
                    MtkDaProtocol.Legacy => await MtkFlashService.PrepareLegacyOnSessionAsync(session,
                        matched, plan.LegacyRegion, plan.LegacySteps, cancellation.Token),
                    MtkDaProtocol.Xml => await MtkFlashService.PrepareXmlOnSessionAsync(session,
                        matched, plan.XmlRegion!, plan.XmlSteps, cancellation.Token),
                    _ => await MtkFlashService.PrepareScatterOnSessionAsync(session,
                        plan.Family, matched, physicalPartition, resolution.Storage, plan.ScatterSteps,
                        cancellation.Token)
                };
                await ExecuteMtkPlanAsync(preparation, selected, owner, cancellation.Token, "Flash_MtkFlash");
                return true;
            }, cancellation.Token);
        }
        catch (OperationCanceledException)
        {
            AppendLog(language.GetString("Flash_Canceled"));
        }
        catch (Exception ex)
        {
            AppendError(ex);
            foreach (var row in selected.Where(row => row.State == FlashRowState.Running))
            {
                SetRowFinished(row, success: false);
            }
        }
        finally
        {
            if (preparation is not null)
            {
                try { preparation.Dispose(); }
                catch (Exception ex) { AppendError(ex); }
            }

            MarkUnfinishedSkipped();
            UpdateOverall();
            SetBusy(false);
            _flashCancellation = null;
            SetControlEnabled("FlashSelectedButton", true);
            SetControlEnabled("PartitionGrid", true);
            SetControlEnabled("PackagePathBox", true);
            SetControlEnabled("ChooseFileButton", true);
            SetControlEnabled("ChooseFolderButton", true);
            UpdateEdlButton();
        }
    }

    /// <summary>
    /// <para>读取 MTK 面板当前选择并按顺序校验；失败时把本地化原因写入日志并返回 false。
    /// 家族与存储类型的不可能组合排在最前，因为用户不必为一个所选代理永远无法服务的请求去找加载器；
    /// XML 家族不使用 EMI 参数，通过校验时只写一条本地化提示，不做静默丢弃。</para>
    /// Reads the current MTK pane selection and validates it in order; on failure the localized
    /// reason is written to the log and <see langword="false"/> is returned. An impossible family and
    /// storage combination is reported first, because the user should not have to hunt for a loader for a
    /// request the chosen agent can never serve. The XML family uses no EMI parameters, so a
    /// passing selection only writes one localized note instead of dropping them quietly.
    /// </summary>
    /// <param name="usbDevice">The selected USB MTK device, or null. <para>所选 USB MTK 设备，或为 null。</para></param>
    /// <param name="autoMatch">Whether the loader entry is matched from the reported identity.
    /// <para>是否按上报身份匹配加载器条目。</para></param>
    /// <returns><see langword="true"/> when the selection is usable. <para>选择可用时为 true。</para></returns>
    internal bool TryReadMtkSelection(out DetectedDevice? usbDevice, out bool autoMatch)
    {
        var language = _localizer;
        usbDevice = SelectedDevice is { Protocol: DeviceProtocolKind.Mtk, Transport: DeviceTransportKind.Usb }
            ? SelectedDevice
            : null;
        autoMatch = Field<CheckBox>("MtkAutoMatchBox").IsChecked == true;

        string? failure = null;
        if (SelectedMtkProtocol == MtkDaProtocol.Legacy && SelectedMtkStorageKind != MtkXFlashStorageKind.Emmc)
        {
            failure = "Flash_MtkLegacyStorageUnsupported";
        }

        if (failure is null && usbDevice is null)
        {
            failure = "Flash_MtkUsbDeviceRequired";
        }

        if (failure is null && _mtkLoaderPath is not { })
        {
            failure = "Flash_MtkDaRequired";
        }

        if (failure is null && !autoMatch &&
            (_mtkLoaderEntries.Count == 0 || Field<ComboBox>("MtkEntryIndexBox").SelectedIndex < 0))
        {
            failure = "Flash_MtkEntryRequired";
        }

        if (failure is null && !autoMatch)
        {
            failure = "Flash_MtkUsbAutoMatchRequired";
        }

        if (failure is null)
        {
            if (SelectedMtkProtocol == MtkDaProtocol.Xml && _mtkEmi is not null)
            {
                AppendLog(language.GetString("Flash_MtkXmlEmiIgnored"));
            }

            return true;
        }

        AppendLog(language.GetString(failure));
        return false;
    }

    /// <summary>
    /// The download-agent family is taken from the selector and never probed: XFlash for current chips, Legacy
    /// for legacy chips and XML for the region-named v6 agent.
    /// <para>下载代理家族由选择框决定，不做探测：XFlash 用于新芯片，Legacy 用于旧芯片，XML 用于按区域名
    /// 寻址的 v6 代理。</para>
    /// </summary>
    /// <value>The explicitly selected protocol. <para>显式选定的协议。</para></value>
    private MtkDaProtocol SelectedMtkProtocol => Field<ComboBox>("MtkProtocolBox").SelectedIndex switch
    {
        1 => MtkDaProtocol.Legacy,
        2 => MtkDaProtocol.Xml,
        _ => MtkDaProtocol.XFlash
    };

    /// <summary>
    /// The storage family behind the storage selection; only eMMC and UFS are offered, NOR and NAND are
    /// outside this pane.
    /// <para>存储类型选择框对应的存储族；只有 eMMC 与 UFS 两种，NOR/NAND 不在此面板之内。</para>
    /// </summary>
    /// <value>The selected storage family. <para>所选存储族。</para></value>
    private MtkXFlashStorageKind SelectedMtkStorageKind => Field<ComboBox>("MtkStorageKindBox").SelectedIndex switch
    {
        1 => MtkXFlashStorageKind.Ufs,
        2 => MtkXFlashStorageKind.Nor,
        3 => MtkXFlashStorageKind.Nand,
        _ => MtkXFlashStorageKind.Emmc
    };

    /// <summary>
    /// <para>XML 代理的 DRAM 资源走它自己的主机文件通道，不接受 XFlash 的 EMI 参数，因此家族为 XML 时
    /// 主机必须丢弃面板上残留的 EMI 选择，否则 Comm 会在启动中途拒绝该配置。</para>
    /// The XML agent takes its DRAM resources over its own host-file channel and rejects XFlash EMI
    /// parameters, so the host must drop a leftover EMI selection for the XML family; otherwise Comm
    /// refuses the startup configuration halfway through.
    /// </summary>
    /// <param name="family">The selected download-agent family. <para>所选下载代理家族。</para></param>
    /// <returns><see langword="true"/> when the family consumes EMI parameters.
    /// <para>家族使用 EMI 参数时为 true。</para></returns>
    internal static bool FamilyUsesEmiParameters(MtkDaProtocol family) => family != MtkDaProtocol.Xml;

    /// <summary>
    /// <para>电源请求的家族守卫：XML 代理只定义启动模式重启，没有关机请求，因此关机必须在接触设备之前
    /// 以本地化文案拒绝，返回拒绝用的资源键；家族可以服务该请求时返回 null。</para>
    /// The family guard for a power request: the XML agent defines boot-mode reboot only, so a power-off
    /// must be refused with a localized message before any device contact, returning the refusal resource
    /// key; <see langword="null"/> is returned when the family serves the request.
    /// </summary>
    /// <param name="family">The selected download-agent family. <para>所选下载代理家族。</para></param>
    /// <param name="mode">The requested power or boot transition. <para>请求的电源或启动模式切换。</para></param>
    /// <returns>The refusal resource key, or <see langword="null"/>. <para>拒绝用的资源键，或为 null。</para></returns>
    internal static string? MtkPowerRequestRefusalKey(MtkDaProtocol family, MtkXFlashShutdownMode mode)
        => family == MtkDaProtocol.Xml && mode == MtkXFlashShutdownMode.PowerOff
            ? "Flash_MtkXmlPowerOffUnsupported"
            : null;

    /// <summary>
    /// <para>把面板选择的下载代理家族落成一份不接触设备的执行选择：按家族构造步骤数组与区域标识，
    /// XFlash 用清单索引寻址，Legacy 与 XML 用 GPT 分区名寻址各自的区域。刷写与擦除共用该入口，
    /// 只在步骤种类上不同；构造失败时把原因写入日志并返回 null，绝不回退到其他家族。</para>
    /// Materializes the download-agent family chosen on the pane into one device-free execution selection:
    /// the step arrays and region identifiers are built per family, with XFlash addressed through manifest
    /// index tokens and Legacy and XML through GPT partition names in their own regions. Flashing and
    /// erasing share this entry and differ only in the step kind; a build failure writes the reason to the
    /// log and returns <see langword="null"/> and never falls back to another family.
    /// </summary>
    /// <param name="erase">Whether the selection erases instead of writing. <para>选择是擦除而非写入。</para></param>
    /// <param name="selected">The rows the caller has selected. <para>调用方所选的行。</para></param>
    /// <param name="verify">Whether written extents require readback. <para>写入范围是否要求回读。</para></param>
    /// <returns>The family selection, or <see langword="null"/> after the failure was logged.
    /// <para>家族选择；失败并已写日志时为 null。</para></returns>
    internal MtkFamilyPlan? BuildMtkFamilyPlan(bool erase, IReadOnlyList<FlashPartitionEntry> selected, bool verify)
    {
        var family = SelectedMtkProtocol;
        var kind = SelectedMtkStorageKind;
        if (_mtkResolution is not { } resolution)
        {
            AppendLog(_localizer.GetString("Flash_MtkLoadScatterHint"));
            return null;
        }

        try
        {
            MtkScatterFlashStep[] scatterSteps = [];
            MtkPartitionFlashStep[] xFlashEraseSteps = [];
            MtkLegacyPartitionFlashStep[] legacySteps = [];
            MtkXmlPartitionFlashStep[] xmlSteps = [];
            switch (family)
            {
                case MtkDaProtocol.Legacy:
                    legacySteps = [.. selected.Select(row => erase
                        ? MtkScatterPackage.CreateLegacyEraseStep(_mtkPartitions[row])
                        : MtkScatterPackage.CreateLegacyStep(resolution, _mtkRows[row], verify))];
                    break;
                case MtkDaProtocol.Xml:
                    xmlSteps = [.. selected.Select(row => erase
                        ? MtkScatterPackage.CreateXmlEraseStep(resolution, _mtkPartitions[row])
                        : MtkScatterPackage.CreateXmlStep(resolution, _mtkRows[row], verify))];
                    break;
                default:
                    if (erase)
                    {
                        xFlashEraseSteps = [.. selected.Select(row =>
                            MtkScatterPackage.CreateEraseStep(_mtkPartitions[row]))];
                    }
                    else
                    {
                        scatterSteps = [.. selected.Select(row =>
                            MtkScatterPackage.CreateStep(resolution, _mtkRows[row], verify))];
                    }

                    break;
            }

            return new MtkFamilyPlan
            {
                Family = family,
                PhysicalPartition = MtkScatterPackage.GetPhysicalPartition(kind),
                LegacyRegion = family == MtkDaProtocol.Legacy
                    ? MtkScatterPackage.GetLegacyPhysicalPartition(kind)
                    : (byte)0,
                XmlRegion = family == MtkDaProtocol.Xml ? MtkScatterPackage.GetXmlRegionName(kind) : null,
                ScatterSteps = scatterSteps,
                XFlashEraseSteps = xFlashEraseSteps,
                LegacySteps = legacySteps,
                XmlSteps = xmlSteps
            };
        }
        catch (Exception ex)
        {
            AppendError(ex);
            return null;
        }
    }

    /// <summary>
    /// The immutable result of the pane's family selection: only the step array matching the selected
    /// family is populated and the region identifiers are filled per family as well, so the forwarding
    /// switch afterwards reads this one record instead of deriving the same choices again.
    /// <para>面板家族选择的不可变结果：三种步骤数组中只有与所选家族对应的一组非空，区域标识同样按家族填充，
    /// 因此后续的转发切换只需读取这一份数据，不必重复推导。</para>
    /// </summary>
    internal sealed record MtkFamilyPlan
    {
        /// <summary>Gets the family the selector resolved to. <para>选择框解析出的家族。</para></summary>
        public required MtkDaProtocol Family { get; init; }

        /// <summary>Gets the XFlash physical user region. <para>XFlash 物理用户区。</para></summary>
        public required uint PhysicalPartition { get; init; }

        /// <summary>Gets the Legacy region identifier, zero for the other families.
        /// <para>Legacy 区域标识符；其他家族为 0。</para></summary>
        public required byte LegacyRegion { get; init; }

        /// <summary>Gets the XML region token, null for the other families.
        /// <para>XML 区域标记；其他家族为 null。</para></summary>
        public required string? XmlRegion { get; init; }

        /// <summary>Gets the scatter-indexed XFlash write steps. <para>按索引寻址的 XFlash 写入步骤。</para></summary>
        public required IReadOnlyList<MtkScatterFlashStep> ScatterSteps { get; init; }

        /// <summary>Gets the GPT-named XFlash erase steps. <para>按 GPT 分区名寻址的 XFlash 擦除步骤。</para></summary>
        public required IReadOnlyList<MtkPartitionFlashStep> XFlashEraseSteps { get; init; }

        /// <summary>Gets the Legacy named steps. <para>Legacy 命名步骤。</para></summary>
        public required IReadOnlyList<MtkLegacyPartitionFlashStep> LegacySteps { get; init; }

        /// <summary>Gets the XML named steps. <para>XML 命名步骤。</para></summary>
        public required IReadOnlyList<MtkXmlPartitionFlashStep> XmlSteps { get; init; }
    }

    /// <summary>
    /// Completes the startup settings for the selected family: Legacy uses the host operating system and
    /// default packet sizes without a DA1 response assertion, and XML uses the XML stage's default runtime
    /// policy without a preset property envelope. The XML family takes no EMI parameters, so they are cleared
    /// here instead of being rejected halfway through startup.
    /// <para>为所选家族补齐启动设置：Legacy 用主机操作系统与默认包长且不预设 DA1 响应断言，XML 用 XML 阶段默认的
    /// 运行时策略且不预设属性信封名；XML 家族不接受 EMI 参数，因此这里把它清空，避免启动中途被拒绝。</para>
    /// </summary>
    /// <param name="startup">The identity-matched startup to extend. <para>待补充的身份匹配启动配置。</para></param>
    /// <returns>The startup configuration for the selected family. <para>所选家族的启动配置。</para></returns>
    private MtkAutoStartup ApplyMtkFamily(MtkAutoStartup startup)
    {
        var family = SelectedMtkProtocol;
        var emi = FamilyUsesEmiParameters(family) ? startup.EmiParameters : null;
        return family switch
        {
            MtkDaProtocol.Legacy => startup with { Legacy = BuildLegacyOptions(), EmiParameters = emi },
            MtkDaProtocol.Xml => startup with { Xml = BuildXmlStartupOptions(), EmiParameters = emi },
            _ => startup with { EmiParameters = emi }
        };
    }

    private MtkLegacyOptions BuildLegacyOptions()
    {
        var language = _localizer;
        if (!ushort.TryParse(Field<TextBox>("MtkLegacyNorSelectBox").Text?.Trim(), System.Globalization.NumberStyles.HexNumber,
                System.Globalization.CultureInfo.InvariantCulture, out var norSelect)
            || !byte.TryParse(Field<TextBox>("MtkLegacyNandChipSelectBox").Text?.Trim(), System.Globalization.NumberStyles.HexNumber,
                System.Globalization.CultureInfo.InvariantCulture, out var nandChipSelect)
            || !uint.TryParse(Field<TextBox>("MtkLegacyNandTimingBox").Text?.Trim(), System.Globalization.NumberStyles.HexNumber,
                System.Globalization.CultureInfo.InvariantCulture, out var nandTiming)
            || !byte.TryParse(Field<TextBox>("MtkLegacyBmtFlagBox").Text?.Trim(), System.Globalization.NumberStyles.HexNumber,
                System.Globalization.CultureInfo.InvariantCulture, out var bmtFlag)
            || !uint.TryParse(Field<TextBox>("MtkLegacyBmtPoolBox").Text?.Trim(), System.Globalization.NumberStyles.Integer,
                System.Globalization.CultureInfo.InvariantCulture, out var bmtPool)
            || !int.TryParse(Field<TextBox>("MtkLegacyAgentPacketBox").Text?.Trim(), System.Globalization.NumberStyles.Integer,
                System.Globalization.CultureInfo.InvariantCulture, out var agentPacket)
            || !int.TryParse(Field<TextBox>("MtkLegacyStoragePacketBox").Text?.Trim(), System.Globalization.NumberStyles.Integer,
                System.Globalization.CultureInfo.InvariantCulture, out var storagePacket)
            || agentPacket is < 1 or > 16 * 1024 * 1024
            || storagePacket is < 1 or > 16 * 1024 * 1024)
        {
            throw new InvalidOperationException(language.GetString("Flash_MtkLegacyParamsInvalid"));
        }

        var profiles = Enum.GetValues<MtkLegacyCompletionProfile>();
        return new MtkLegacyOptions
        {
            HostOs = MtkHostOs,
            StageOneResponseHex = null,
            NorChipSelect = norSelect,
            NandChipSelect = nandChipSelect,
            NandAccessTiming = nandTiming,
            NandBmtFlag = bmtFlag,
            NandBmtPoolBytes = bmtPool,
            AgentPacketLength = agentPacket,
            StoragePacketLength = storagePacket,
            CompletionProfile = profiles[Math.Clamp(Field<ComboBox>("MtkLegacyCompletionBox").SelectedIndex, 0, profiles.Length - 1)],
            NandSize64Bit = Field<CheckBox>("MtkLegacyNand64BitBox").IsChecked == true,
            ForceCharging = Field<CheckBox>("MtkLegacyForceChargeBox").IsChecked == true,
        };
    }

    private static MtkXmlBootstrapOptions BuildXmlStartupOptions() => new()
    {
        Runtime = new MtkXmlRuntimeOptions
        {
            Checksum = MtkXmlChecksumLevel.None,
            HostOs = MtkHostOs,
            InitializeDram = true
        },
        SlaEnvelopeName = null,
        HostInfo = string.Empty
    };

    private static MtkXmlHostOs MtkHostOs => OperatingSystem.IsWindows()
        ? MtkXmlHostOs.Windows
        : MtkXmlHostOs.Linux;

    /// <summary>
    /// <para>按面板的 DA 文件与密钥目录构造身份匹配启动配置；密钥目录提供 DAA 资源。</para>
    /// Builds the identity-matched startup configuration from the pane's DA file and key directory;
    /// the key directory supplies the DAA resources.
    /// </summary>
    /// <param name="kind">The storage family the agent must serve. <para>代理需服务的存储族。</para></param>
    /// <param name="token">Cancellation for loading the loader profile. <para>加载加载器配置的取消令牌。</para></param>
    /// <returns>The startup configuration. <para>启动配置。</para></returns>
    private async Task<MtkAutoStartup> BuildMtkAutoStartupAsync(MtkXFlashStorageKind kind, CancellationToken token)
    {
        var profile = await MtkLoaderProfile.FromFileAsync(_mtkLoaderPath!, token);
        return ApplyMtkFamily(new MtkAutoStartup
        {
            Profile = profile,
            StorageKind = kind,
            EmiParameters = _mtkEmi,
            BootResourceProvider = BuildMtkBootResourceProvider()
        });
    }

    /// <summary>
    /// Builds the DAA boot resource provider: the explicit auth file wins, otherwise the key directory is used.
    /// <para>构造 DAA 启动资源提供方：显式认证文件优先，否则回退到密钥目录。</para>
    /// </summary>
    /// <returns>The provider, or null when nothing was selected.
    /// <para>资源提供方；未选择任何内容时为 null。</para></returns>
    private IMtkBootResourceProvider? BuildMtkBootResourceProvider()
        => _mtkAuthFile is { } authFile
            ? new MtkFileBootResourceProvider(authenticationPath: authFile)
            : _mtkKeyDirectory is { } directory
                ? new MtkDirectoryKeyStore(directory)
                : null;

    /// <summary>
    /// Reads the selected scatter partitions into a user-chosen directory; it shares this pane's
    /// connection selection with flashing and shows byte progress per row.
    /// <para>把所选 scatter 分区回读到用户目录；与刷写共用本面板的连接选择，并逐行显示字节进度。</para>
    /// </summary>
    internal async void OnMtkReadbackClick(object? sender, RoutedEventArgs e)
    {
        if (_busy || _confirming || _mtkResolution is not { } resolution ||
            TopLevel.GetTopLevel(Surface) is not Window owner) return;
        var selected = Partitions
            .Where(row => row.IsSelected && _mtkRows.ContainsKey(row))
            .ToArray();
        if (selected.Length == 0) return;
        if (!TryReadMtkSelection(out var usbDevice, out var autoMatch))
        {
            return;
        }

        var language = _localizer;
        var folders = await owner.StorageProvider.OpenFolderPickerAsync(new FolderPickerOpenOptions
        {
            Title = language.GetString("Flash_MtkReadback"),
            AllowMultiple = false
        });
        if (_busy || _confirming || folders.Count != 1 || folders[0].TryGetLocalPath() is not { } destination) return;

        _confirming = true;
        bool confirmed;
        try
        {
            confirmed = await DialogService.ConfirmAsync(owner, language.GetString("Flash_MtkReadback"),
                $"{resolution.StorageLabel} · {string.Join(", ", selected.Select(row => row.Name))}");
        }
        finally { _confirming = false; }
        if (!confirmed || selected.Any(row => !row.IsSelected || !Partitions.Contains(row)) ||
            !string.Equals(PackagePath, _loadedPath, StringComparison.Ordinal)) return;

        var kind = SelectedMtkStorageKind;
        var physicalPartition = MtkScatterPackage.GetPhysicalPartition(kind);
        using var cancellation = new CancellationTokenSource();
        _flashCancellation = cancellation;
        SetBusy(true);
        SetControlEnabled("PartitionGrid", false);
        SetControlEnabled("PackagePathBox", false);
        SetRowsQueued(selected);
        try
        {
            async Task ReadBackAsync(MtkSession session, CancellationToken token)
            {
                var family = SelectedMtkProtocol;
                var legacySnapshot = family == MtkDaProtocol.Legacy
                    ? await session.ReadLegacyGptAsync(MtkScatterPackage.GetLegacyPhysicalPartition(kind), token)
                    : null;
                var xmlSnapshot = family == MtkDaProtocol.Xml
                    ? await session.ReadXmlGptAsync(MtkScatterPackage.GetXmlRegionName(kind), cancellationToken: token)
                    : null;
                var xFlashSnapshot = family == MtkDaProtocol.XFlash
                    ? await session.ReadXFlashGptAsync(physicalPartition, token)
                    : null;
                var table = legacySnapshot?.Table ?? xmlSnapshot?.Table ?? xFlashSnapshot!.Table;
                foreach (var row in selected)
                {
                    token.ThrowIfCancellationRequested();
                    var partition = table.FindPartition(row.Name);
                    SetRowRunning(row, "Flash_Status_Flashing");
                    row.TransferBytes = partition.ByteLength;
                    var progress = new Progress<long>(value =>
                    {
                        row.TransferredBytes = value;
                        row.Percent = partition.ByteLength > 0
                            ? (int)Math.Clamp(value * 100L / partition.ByteLength, 0L, 100L)
                            : 0;
                        UpdateOverall();
                    });
                    var outputPath = Path.Combine(destination,
                        row.FileName.Length > 0 ? row.FileName : $"{row.Name}.img");
                    if (legacySnapshot is not null)
                    {
                        await session.ReadLegacyPartitionToFileAsync(legacySnapshot, row.Name, outputPath,
                            progress, token);
                    }
                    else if (xmlSnapshot is not null)
                    {
                        await session.ReadXmlPartitionToFileAsync(xmlSnapshot, row.Name, outputPath,
                            progress, token);
                    }
                    else
                    {
                        await session.ReadXFlashPartitionToFileAsync(xFlashSnapshot!, row.Name, outputPath,
                            progress, token);
                    }
                    AppendLog(outputPath);
                    SetRowFinished(row, success: true);
                }
            }

            var matched = await BuildMtkAutoStartupAsync(kind, cancellation.Token);
            await App.DeviceMonitor.RunMtkAsync(usbDevice!, async session =>
            {
                var ready = await MtkBootstrap.MatchAsync(session, SelectedMtkProtocol, matched,
                    cancellation.Token);
                await ReadBackAsync(ready, cancellation.Token);
                return true;
            }, cancellation.Token);
        }
        catch (OperationCanceledException) { AppendLog(language.GetString("Flash_Canceled")); }
        catch (Exception ex)
        {
            AppendError(ex);
            foreach (var row in selected.Where(row => row.State == FlashRowState.Running))
            {
                SetRowFinished(row, success: false);
            }
        }
        finally
        {
            MarkUnfinishedSkipped();
            UpdateOverall();
            SetBusy(false);
            _flashCancellation = null;
            SetControlEnabled("FlashSelectedButton", true);
            SetControlEnabled("PartitionGrid", true);
            SetControlEnabled("PackagePathBox", true);
            UpdateEdlButton();
        }
    }

    /// <summary>
    /// Picks the output directory for a read-only walk; returns null when nothing was chosen or the page became busy,
    /// so the caller can exit quietly.
    /// <para>为只读走查选择输出目录；未选或忙碌时返回 null，调用方据此安静退出。</para>
    /// </summary>
    /// <param name="titleKey">The localized picker title key. <para>本地化选择框标题的键。</para></param>
    /// <returns>The chosen directory, or <see langword="null"/>.
    /// <para>所选目录；未选时为 <see langword="null"/>。</para></returns>
    private async Task<string?> PickMtkDumpDirectoryAsync(string titleKey)
    {
        if (_busy || _confirming || TopLevel.GetTopLevel(Surface) is not Window owner) return null;
        var folders = await owner.StorageProvider.OpenFolderPickerAsync(new FolderPickerOpenOptions
        {
            Title = _localizer.GetString(titleKey),
            AllowMultiple = false
        }).ConfigureAwait(true);
        return _busy || _confirming || folders.Count != 1 || folders[0].TryGetLocalPath() is not { Length: > 0 } path
            ? null
            : path;
    }

    /// <summary>
    /// Boots the agent to the state the secure-boot operations need from the pane selection and runs the
    /// given operation on that session after matching the pane's download agent.
    /// <para>按面板选择把代理带到能执行安全配置操作的状态，再在该会话上运行给定操作。</para>
    /// </summary>
    private async Task RunWithReadyMtkSessionAsync(Func<MtkSession, CancellationToken, Task> operation,
        CancellationToken token)
    {
        if (!TryReadMtkSelection(out var usbDevice, out var autoMatch))
        {
            return;
        }

        var kind = SelectedMtkStorageKind;
        var matched = await BuildMtkAutoStartupAsync(kind, token).ConfigureAwait(true);
        await App.DeviceMonitor.RunMtkAsync(usbDevice!, async session =>
        {
            var ready = await MtkBootstrap.MatchAsync(session, SelectedMtkProtocol, matched, token)
                .ConfigureAwait(true);
            await operation(ready, token).ConfigureAwait(true);
            return true;
        }, token).ConfigureAwait(true);
    }

    /// <summary>
    /// Parses only the shape of a memory window: the address accepts hexadecimal with an optional 0x prefix and the
    /// length a positive decimal integer.
    /// <para>解析内存窗口的形状：地址接受可选 0x 前缀的十六进制，长度接受十进制正整数。</para>
    /// </summary>
    /// <param name="addressText">The address text. <para>地址文本。</para></param>
    /// <param name="lengthText">The length text. <para>长度文本。</para></param>
    /// <param name="address">The parsed address. <para>解析出的地址。</para></param>
    /// <param name="lengthBytes">The parsed byte count. <para>解析出的字节数。</para></param>
    /// <returns>True when the shape parses. <para>形状可解析时为真。</para></returns>
    internal static bool TryReadMemoryWindow(string? addressText, string? lengthText, out uint address,
        out int lengthBytes)
    {
        if (addressText?.Trim() is not { Length: > 0 } text || lengthText?.Trim() is not { Length: > 0 } length)
        {
            address = 0;
            lengthBytes = 0;
            return false;
        }

        if (text.StartsWith("0x", StringComparison.OrdinalIgnoreCase))
        {
            text = text[2..];
        }

        var addressParsed = uint.TryParse(text, System.Globalization.NumberStyles.HexNumber,
            System.Globalization.CultureInfo.InvariantCulture, out var parsedAddress);
        var lengthParsed = int.TryParse(length, System.Globalization.NumberStyles.None,
            System.Globalization.CultureInfo.InvariantCulture, out var parsedLength);
        if (!addressParsed || !lengthParsed || parsedLength <= 0)
        {
            address = 0;
            lengthBytes = 0;
            return false;
        }

        address = parsedAddress;
        lengthBytes = parsedLength;
        return true;
    }

    /// <summary>
    /// Lays the captured bytes out as a hex window with an address and an ASCII column for the log pane.
    /// <para>把读到的字节排成带地址与 ASCII 列的十六进制窗口，供日志面板显示。</para>
    /// </summary>
    /// <param name="startAddress">The window start address. <para>窗口起始地址。</para></param>
    /// <param name="bytes">The bytes read. <para>读到的字节。</para></param>
    /// <returns>One line per sixteen bytes. <para>每行十六字节的文本。</para></returns>
    internal static string FormatMemoryWindow(uint startAddress, ReadOnlyMemory<byte> bytes)
    {
        var builder = new StringBuilder();
        for (var row = 0; row < bytes.Length; row += 16)
        {
            var width = Math.Min(16, bytes.Length - row);
            _ = builder.Append($"0x{startAddress + row:X8} ");
            for (var column = 0; column < 16; column++)
            {
                _ = builder.Append(column < width ? $"{bytes.Span[row + column]:X2} " : "   ");
            }

            for (var column = 0; column < width; column++)
            {
                var value = bytes.Span[row + column];
                _ = builder.Append(value is >= (byte)'!' and <= (byte)'~' or (byte)' ' ? (char)value : '.');
            }

            _ = builder.AppendLine();
        }

        return builder.ToString().TrimEnd();
    }

    internal static bool TryReadPreloaderAddress(string? text, out uint value)
    {
        var trimmed = text?.Trim();
        if (trimmed is not null && trimmed.StartsWith("0x", StringComparison.OrdinalIgnoreCase))
        {
            trimmed = trimmed[2..];
        }

        return uint.TryParse(trimmed, System.Globalization.NumberStyles.HexNumber,
            System.Globalization.CultureInfo.InvariantCulture, out value);
    }

    private static bool TryReadPreloaderCount(string? text, out int value)
    {
        if (TryReadPreloaderAddress(text, out var hex))
        {
            value = checked((int)hex);
            return true;
        }

        return int.TryParse(text?.Trim(), System.Globalization.NumberStyles.None,
            System.Globalization.CultureInfo.InvariantCulture, out value);
    }

    internal async void OnMtkSetSpeedClick(object? sender, RoutedEventArgs e)
    {
        var language = _localizer;
        await RunWithReadyMtkOperationAsync(async (session, token) =>
        {
            var applied = SelectedMtkProtocol switch
            {
                MtkDaProtocol.Legacy => (await session.SetLegacyTransferSpeedAsync(
                    MtkLegacyTransferSpeed, token).ConfigureAwait(true)).ToString(),
                MtkDaProtocol.XFlash => (await session.SetXFlashUsbSpeedAsync(token).ConfigureAwait(true)).ToString(),
                _ => null
            };
            AppendLog(applied is null
                ? language.GetString("Flash_MtkSpeedFamilyUnsupported")
                : string.Format(language.GetString("Flash_MtkSpeedApplied"), applied));
        });
    }

    private async Task RunWithReadyMtkOperationAsync(Func<MtkSession, CancellationToken, Task> operation)
    {
        if (_busy || _confirming || TopLevel.GetTopLevel(Surface) is not Window owner) return;
        var language = _localizer;
        using var cancellation = new CancellationTokenSource();
        _flashCancellation = cancellation;
        SetBusy(true);
        try
        {
            await RunWithReadyMtkSessionAsync(operation, cancellation.Token).ConfigureAwait(true);
        }
        catch (OperationCanceledException) { AppendLog(language.GetString("Flash_Canceled")); }
        catch (Exception ex) { AppendError(ex); }
        finally
        {
            _flashCancellation = null;
            SetBusy(false);
            UpdateEdlButton();
        }
    }

    internal void OnMtkRebootClick(object? sender, RoutedEventArgs e)
        => RunMtkShutdownAsync(MtkXFlashShutdownMode.NormalBoot,
            "Flash_MtkReboot", "Flash_MtkRebootConfirm", "Flash_MtkRebootDone");

    /// <summary>
    /// Transfer speed the Legacy family applies when the speed action runs, in baud.
    /// <para>测速动作在 Legacy 家族上应用的传输速率（波特）。</para>
    /// </summary>
    private const int MtkLegacyTransferSpeed = 921600;

    /// <summary>
    /// The shared shell for secure-boot operations: an optional user confirmation, the busy and
    /// cancellation state, and a recomputed control state once the operation ends.
    /// <para>安全配置操作的统一外壳：可选的用户确认、忙碌与取消状态、以及结束后按面板状态重算可用性。</para>
    /// </summary>
    private async Task RunMtkSecurityOperationAsync(string titleKey, string? confirmKey,
            Func<MtkSession, CancellationToken, Task> operation)
    {
        if (_busy || _confirming || TopLevel.GetTopLevel(Surface) is not Window owner) return;
        var language = _localizer;
        if (confirmKey is not null)
        {
            _confirming = true;
            bool confirmed;
            try
            {
                confirmed = await DialogService.ConfirmAsync(owner, language.GetString(titleKey),
                    language.GetString(confirmKey));
            }
            finally { _confirming = false; }
            if (!confirmed) return;
        }

        using var cancellation = new CancellationTokenSource();
        _flashCancellation = cancellation;
        SetBusy(true);
        try
        {
            await RunWithReadyMtkSessionAsync(operation, cancellation.Token).ConfigureAwait(true);
        }
        catch (OperationCanceledException) { AppendLog(language.GetString("Flash_Canceled")); }
        catch (Exception ex) { AppendError(ex); }
        finally
        {
            _flashCancellation = null;
            SetBusy(false);
            UpdateEdlButton();
        }
    }

    /// <summary>
    /// Reads one XML system property by exact key on a ready XML agent: the path is provided only by the
    /// XML family, so any other family is refused locally before device contact; the query is read-only,
    /// and the result together with its envelope name and version is logged without any authorization
    /// interpretation.
    /// <para>在已就绪的 XML 代理上按精确键名读取一条系统属性：该通路只由 XML 家族提供，其他家族在接触设备前
    /// 本地拒绝；查询是只读的，结果连同信封名与版本一起写进日志，不做任何授权解释。</para>
    /// </summary>
    internal async void OnMtkXmlPropertyQueryClick(object? sender, RoutedEventArgs e)
    {
        var name = Field<TextBox>("MtkXmlPropertyBox").Text?.Trim();
        if (string.IsNullOrWhiteSpace(name))
        {
            AppendLog(_localizer.GetString("Flash_MtkXmlPropertyRequired"));
            return;
        }

        var language = _localizer;
        if (SelectedMtkProtocol != MtkDaProtocol.Xml)
        {
            AppendLog(language.GetString("Flash_MtkXmlPropertyFamilyRequired"));
            return;
        }

        await RunMtkSecurityOperationAsync("Flash_MtkXmlPropertyQuery", null, async (session, token) =>
        {
            var property = await session.QueryXmlSystemPropertyAsync(name, cancellationToken: token)
                .ConfigureAwait(true);
            AppendLog(string.Format(language.GetString("Flash_MtkXmlPropertyResult"),
                property.Key, property.Value, property.EnvelopeName, property.Version ?? "-"));
        });
    }

    /// <summary>
    /// <para>先按面板选择启动到存储就绪的代理，再向代理请求关机或启动模式切换；执行前需用户确认。</para>
    /// Boots a storage-ready agent from the pane selection and then requests a power-off or a boot-mode
    /// transition from that agent; the user must confirm before anything is sent.
    /// </summary>
    /// <param name="mode">The authorized power/boot request. <para>经授权的电源/启动请求。</para></param>
    /// <param name="titleKey">Confirmation title resource key. <para>确认标题的资源键。</para></param>
    /// <param name="confirmKey">Confirmation text resource key. <para>确认正文的资源键。</para></param>
    /// <param name="doneKey">Success message resource key. <para>成功消息的资源键。</para></param>
    private async void RunMtkShutdownAsync(MtkXFlashShutdownMode mode, string titleKey, string confirmKey,
        string doneKey)
    {
        if (_busy || _confirming || TopLevel.GetTopLevel(Surface) is not Window owner ||
            !TryReadMtkSelection(out var usbDevice, out var autoMatch))
        {
            return;
        }

        var language = _localizer;
        var kind = SelectedMtkStorageKind;
        if (MtkPowerRequestRefusalKey(SelectedMtkProtocol, mode) is { } refusal)
        {
            AppendLog(language.GetString(refusal));
            return;
        }

        _confirming = true;
        bool confirmed;
        try
        {
            confirmed = await DialogService.ConfirmAsync(owner,
                language.GetString(titleKey), language.GetString(confirmKey));
        }
        finally { _confirming = false; }
        if (!confirmed) return;

        using var cancellation = new CancellationTokenSource();
        _flashCancellation = cancellation;
        SetBusy(true);
        try
        {
            var matched = await BuildMtkAutoStartupAsync(kind, cancellation.Token);
            await App.DeviceMonitor.RunMtkAsync(usbDevice!, async session =>
            {
                var ready = await MtkBootstrap.MatchAsync(session, SelectedMtkProtocol, matched,
                    cancellation.Token);
                await MtkMaintenanceOperations.ShutdownAsync(ready, SelectedMtkProtocol, mode,
                    cancellation.Token).ConfigureAwait(true);
                return true;
            }, cancellation.Token);

            AppendLog(language.GetString(doneKey));
        }
        catch (OperationCanceledException) { AppendLog(language.GetString("Flash_Canceled")); }
        catch (Exception ex) { AppendError(ex); }
        finally
        {
            SetBusy(false);
            _flashCancellation = null;
            UpdateEdlButton();
        }
    }

    internal Task<FlashResult> FlashImageAsync(DeviceTarget target, string partition, string imagePath,
        IProgress<FlashProgress>? progress, CancellationToken cancellationToken)
        => _flashService.FlashImageAsync(target, partition, imagePath, progress, cancellationToken);

    /// <summary>
    /// Whether the selected mode can serve this package: fastboot always can, a Rockchip target needs a resolved
    /// addressing source (a parameter table or the forced-address switch), and a flat-bin package needs a programmer on
    /// EDL or a rooted ADB shell.
    /// <para>所选模式能否服务该刷机包：fastboot 总是可以；瑞芯微目标需要已解析的寻址来源（分区表或“强制按地址写”）；
    /// 扁平 bin 包在 EDL 上需要 programmer，在 ADB 上需要 root shell。</para>
    /// </summary>
    /// <param name="mode">Protocol of the selected device.<para>所选设备的协议。</para></param>
    /// <param name="flatBin">Whether the package is a flat bin bundle.<para>刷机包是否为扁平 bin 包。</para></param>
    /// <param name="hasProgrammer">Whether an EDL programmer is selected.<para>是否已选择 EDL programmer。</para></param>
    /// <param name="rkTargetResolved">Whether the Rockchip rows carry an addressing source.<para>瑞芯微行是否带有寻址来源。</para></param>
    /// <param name="vendorPartitionRows">Whether the rows come from an extracted vendor container, which EDL can
    /// write by partition name after reading the device table.<para>行是否来自已解出的厂商容器；EDL 读取设备分区表后可
    /// 按分区名写入。</para></param>
    /// <returns><see langword="true"/> when the mode can flash this package.<para>该模式可刷写此包时为 <see langword="true"/>。</para></returns>
    internal static bool FlashModeAllowed(DeviceProtocolKind mode, bool flatBin,
        bool hasProgrammer, bool rkTargetResolved, bool vendorPartitionRows = false)
        => mode == DeviceProtocolKind.Fastboot ||
            mode == DeviceProtocolKind.Rkdl && rkTargetResolved ||
            mode == DeviceProtocolKind.Adb && flatBin ||
            mode == DeviceProtocolKind.Edl && hasProgrammer && (flatBin || vendorPartitionRows);

    internal static string FormatByteSize(long size)
    {
        if (size <= 0) return string.Empty;
        if (size >= 1024L * 1024 * 1024 * 1024)
            return $"{size / 1024d / 1024d / 1024d / 1024d:F2} TB";
        if (size >= 1024L * 1024 * 1024)
            return $"{size / 1024d / 1024d / 1024d:F2} GB";
        if (size >= 1024L * 1024)
            return $"{size / 1024d / 1024d:F1} MB";
        if (size >= 1024)
            return $"{size / 1024d:F1} KB";
        return $"{size} B";
    }

    internal static string FormatByteSize(ulong size)
        => size <= (ulong)long.MaxValue
            ? FormatByteSize((long)size)
            : $"{size / 1024d / 1024d / 1024d / 1024d:F2} TB";

    internal static List<FlashPartitionEntry> ParseScript(string path, string[] lines)
    {
        var scriptDir = Path.GetDirectoryName(path) ?? string.Empty;
        var regex = new Regex(
            @"(?:@\s*)?fastboot\s+(?:(?:%\*|\$\*)\s+)?(flash|erase|set_active|reboot|wipe-super|create-logical-partition|delete-logical-partition|create|delete)(?:\s+([^\s]+))?(?:\s+(.*?))?(?=\s*(?:\||&|;|>|$))",
            RegexOptions.IgnoreCase);

        var scriptRows = new List<FlashPartitionEntry>();
        foreach (var line in lines)
        {
            var match = regex.Match(line);
            if (!match.Success)
            {
                continue;
            }

            var command = match.Groups[1].Value.ToLowerInvariant();
            var partitionOrArg = match.Groups[2].Value.Trim();
            var relativeFilePath = match.Groups[3].Value.Trim();

            var fullPath = string.Empty;
            var fileName = string.Empty;
            var sizeStr = string.Empty;
            var partName = partitionOrArg;

            if (command == "set_active")
            {
                partName = partitionOrArg;
            }
            else if (command == "reboot")
            {
                partName = string.Empty;
            }
            else if (command == "wipe-super")
            {
                command = "wipe_super";
                partName = "super_empty";
                if (string.IsNullOrEmpty(relativeFilePath))
                {
                    relativeFilePath = partitionOrArg;
                }
            }
            else if (command == "create-logical-partition")
            {
                command = "create";
            }
            else if (command == "delete-logical-partition")
            {
                command = "delete";
            }

            if (!string.IsNullOrEmpty(relativeFilePath) && command != "set_active" && command != "reboot")
            {
                var normalizedPath = relativeFilePath
                    .Replace("%~dp0", "")
                    .Replace("`dirname $0`", "")
                    .Replace("$(dirname $0)", "")
                    .Replace("\"", "")
                    .Replace("'", "")
                    .Trim();

                if (normalizedPath.StartsWith("./", StringComparison.Ordinal) ||
                    normalizedPath.StartsWith(".\\", StringComparison.Ordinal))
                {
                    normalizedPath = normalizedPath[2..];
                }

                if (normalizedPath.Length >= 2 && normalizedPath[1] == ':')
                {
                    fullPath = normalizedPath;
                }
                else
                {
                    normalizedPath = normalizedPath.TrimStart('/', '\\');
                    fullPath = Path.Combine(scriptDir, normalizedPath.Replace('/', Path.DirectorySeparatorChar).Replace('\\', Path.DirectorySeparatorChar));
                }
                fileName = Path.GetFileName(fullPath);

                if (partName.Replace(" ", "").Equals("super", StringComparison.OrdinalIgnoreCase) && !File.Exists(fullPath))
                {
                    var zstPath = Path.ChangeExtension(fullPath, ".zst");
                    if (File.Exists(zstPath))
                    {
                        fullPath = zstPath;
                        fileName = Path.GetFileName(zstPath);
                    }
                }

                if (File.Exists(fullPath))
                {
                    sizeStr = FormatByteSize(new FileInfo(fullPath).Length);
                }
            }

            var cleanName = partName.Replace(" ", "");
            var fileLength = File.Exists(fullPath) ? new FileInfo(fullPath).Length : 0;
            var isSuperEmpty = cleanName.Equals("super_empty", StringComparison.OrdinalIgnoreCase);
            var stepCommand = isSuperEmpty ? "wipe_super" : command;
            var step = new FlashStep(stepCommand, cleanName, fullPath, fileLength);

            scriptRows.Add(new FlashPartitionEntry
            {
                Step = step,
                Name = cleanName.Length > 0 ? cleanName : command,
                Command = command,
                AcceptsFile = FlashPartitionEntry.CommandTakesFile(command),
                Size = sizeStr,
                FileName = fileName,
                FilePath = fullPath,
                IsSelected = false
            });
        }

        return scriptRows;
    }

    internal static List<FlashPartitionEntry> ParseManifestText(string path, string[] lines, out string? codeName, out bool requiresFastbootd)
    {
        var scriptDir = Path.GetDirectoryName(path) ?? string.Empty;
        var txtRows = new List<FlashPartitionEntry>();
        var txtMode = Path.GetFileNameWithoutExtension(path).Contains("fastbootd", StringComparison.OrdinalIgnoreCase)
            ? FlashTxtMode.Fastbootd
            : FlashTxtMode.Fastboot;
        codeName = null;
        requiresFastbootd = false;

        foreach (var line in lines)
        {
            var trimmedLine = line.Trim();
            if (string.IsNullOrWhiteSpace(trimmedLine)) continue;
            if (trimmedLine.StartsWith('#')) continue;

            if (trimmedLine.StartsWith("codename:", StringComparison.OrdinalIgnoreCase))
            {
                codeName = trimmedLine["codename:".Length..].Trim();
                continue;
            }
            if (trimmedLine.StartsWith("mode:", StringComparison.OrdinalIgnoreCase))
            {
                txtMode = trimmedLine["mode:".Length..].Trim().Equals("fastbootd", StringComparison.OrdinalIgnoreCase)
                    ? FlashTxtMode.Fastbootd
                    : FlashTxtMode.Fastboot;
                requiresFastbootd |= txtMode == FlashTxtMode.Fastbootd;
                continue;
            }

            var parts = trimmedLine.Split((char[]?)null, StringSplitOptions.RemoveEmptyEntries);
            if (parts.Length == 0) continue;

            var partName = parts[0];
            var command = "flash";
            var relativeFilePath = string.Empty;
            var fullPath = string.Empty;
            var fileName = string.Empty;
            var sizeStr = string.Empty;

            if (parts.Length == 1)
            {
                relativeFilePath = Path.Combine("images", $"{partName}.img");
                fileName = $"{partName}.img";
            }
            else if (parts.Length >= 2)
            {
                var arg = parts[1];
                if (arg.Equals("delete", StringComparison.OrdinalIgnoreCase))
                {
                    command = "delete";
                }
                else if (arg.Equals("create", StringComparison.OrdinalIgnoreCase))
                {
                    command = "create";
                }
                else
                {
                    relativeFilePath = arg;
                }
            }

            if (!string.IsNullOrEmpty(relativeFilePath))
            {
                var normalizedPath = relativeFilePath
                    .Replace("\"", "")
                    .Replace("'", "")
                    .Trim();

                if (normalizedPath.StartsWith("./", StringComparison.Ordinal) ||
                    normalizedPath.StartsWith(".\\", StringComparison.Ordinal))
                {
                    normalizedPath = normalizedPath[2..];
                }

                if (normalizedPath.Length >= 2 && normalizedPath[1] == ':')
                {
                    fullPath = normalizedPath;
                }
                else
                {
                    normalizedPath = normalizedPath.TrimStart('/', '\\');
                    fullPath = Path.Combine(scriptDir, normalizedPath.Replace('/', Path.DirectorySeparatorChar).Replace('\\', Path.DirectorySeparatorChar));
                }
                fileName = Path.GetFileName(fullPath);

                if (!File.Exists(fullPath))
                {
                    var zstPath = Path.ChangeExtension(fullPath, ".zst");
                    if (File.Exists(zstPath))
                    {
                        fullPath = zstPath;
                        fileName = Path.GetFileName(zstPath);
                    }
                }

                if (File.Exists(fullPath))
                {
                    sizeStr = FormatByteSize(new FileInfo(fullPath).Length);
                }
            }

            var cleanName = partName.Replace(" ", "");
            var fileLength = File.Exists(fullPath) ? new FileInfo(fullPath).Length : 0;
            var isSuperEmpty = cleanName.Equals("super_empty", StringComparison.OrdinalIgnoreCase);
            var stepCommand = isSuperEmpty ? "wipe_super" : command.Replace(" ", "");
            var step = new FlashStep(stepCommand, cleanName, fullPath, fileLength);

            txtRows.Add(new FlashPartitionEntry
            {
                Step = step,
                TxtMode = txtMode,
                IsTxtRow = true,
                Name = cleanName,
                Size = sizeStr,
                StorageMedium = txtMode == FlashTxtMode.Fastbootd ? "fastbootd" : "fastboot",
                Offset = string.Empty,
                Command = command.Replace(" ", ""),
                AcceptsFile = FlashPartitionEntry.CommandTakesFile(command),
                FileName = fileName,
                FilePath = fullPath,
                IsSelected = false
            });
        }

        return txtRows;
    }

    /// <summary>
    /// Lists a folder's partition images, using the rawprogram manifests shipped with them to restore the storage
    /// medium and start offset of every file a manifest references, and dropping the scripts, manifests, checksums
    /// and programmer files so they never masquerade as partitions.
    /// <para>列出目录内的分区镜像，并用随附的 rawprogram 清单还原清单引用文件所在的存储介质与起始偏移；同时
    /// 剔除脚本、清单、校验值与 programmer 文件，避免它们被当成分区。</para>
    /// </summary>
    /// <param name="path">Picked folder; its <c>images</c> subdirectory is used when the root has no <c>.img</c>.
    /// <para>所选目录；根目录没有 <c>.img</c> 时使用其 <c>images</c> 子目录。</para></param>
    /// <returns>The ordered image rows. <para>排好序的镜像行。</para></returns>
    internal static List<FlashPartitionEntry> ParseDirectory(string path)
    {
        var targetDir = path;
        var imagesSubdir = Path.Combine(path, "images");
        if (Directory.Exists(imagesSubdir) &&
            Directory.EnumerateFiles(imagesSubdir, "*", SearchOption.TopDirectoryOnly).Any() &&
            !Directory.EnumerateFiles(path, "*.img", SearchOption.TopDirectoryOnly).Any())
        {
            targetDir = imagesSubdir;
        }

        var programs = ReadDirectoryPrograms(path, targetDir);
        var programBySource = new Dictionary<string, RawProgramEntry>(StringComparer.OrdinalIgnoreCase);
        foreach (var program in programs)
        {
            if (program.SourceFile.Length > 0)
            {
                programBySource.TryAdd(Path.GetFullPath(program.SourceFile), program);
            }
        }

        var dirRows = new List<FlashPartitionEntry>();
        var positions = new Dictionary<FlashPartitionEntry, long>();
        foreach (var file in Directory.EnumerateFiles(targetDir, "*", SearchOption.TopDirectoryOnly))
        {
            var fileInfo = new FileInfo(file);
            var fileName = fileInfo.Name;
            if (!IsPartitionImageFile(fileName))
            {
                continue;
            }

            var partName = PartitionNameFromImageFile(fileName);
            if (partName.Length == 0)
            {
                continue;
            }

            var isSuperEmpty = partName.Equals("super_empty", StringComparison.OrdinalIgnoreCase);
            var command = isSuperEmpty ? "wipe_super" : "flash";
            var program = programBySource.GetValueOrDefault(Path.GetFullPath(file));
            var row = new FlashPartitionEntry
            {
                Step = new FlashStep(command, partName, file, fileInfo.Length),
                Name = partName,
                Size = FormatByteSize(fileInfo.Length),
                Command = command,
                FileName = fileName,
                FilePath = file,
                StorageMedium = program is null ? string.Empty : $"LUN {program.PhysicalPartitionNumber}",
                Offset = program is null ? string.Empty : DescribeProgramOffset(program),
                IsSelected = false
            };
            dirRows.Add(row);
            positions[row] = program is null ? long.MaxValue : ParseStartSectorOrder(program.StartSector);
        }

        OrderFolderRows(dirRows, positions);
        return dirRows;
    }

    /// <summary>
    /// Parses the rawprogram manifests that describe the folder's images, looking in both the picked folder and
    /// the image directory so manifests next to an <c>images</c> subdirectory still contribute their metadata.
    /// <para>解析描述目录镜像的 rawprogram 清单，同时查看所选目录与镜像目录，使位于 <c>images</c> 子目录旁边的
    /// 清单也能贡献元数据。</para>
    /// </summary>
    private static List<RawProgramEntry> ReadDirectoryPrograms(string folder, string imageDirectory)
    {
        var programs = new List<RawProgramEntry>();
        foreach (var directory in new[] { folder, imageDirectory }.Distinct(StringComparer.OrdinalIgnoreCase))
        {
            if (!Directory.Exists(directory))
            {
                continue;
            }

            var manifests = FlashManifestSelection.Enumerate(directory);
            if (manifests.Length > 0)
            {
                programs.AddRange(RawProgramParser.ParseAll(manifests, directory));
            }
        }

        return programs;
    }

    /// <summary>
    /// Whether a file name can hold a partition image rather than package metadata.
    /// <para>判断文件名是否可能承载分区镜像而不是包元数据。</para>
    /// </summary>
    private static bool IsPartitionImageFile(string fileName)
    {
        if (fileName.StartsWith("gpt_", StringComparison.OrdinalIgnoreCase) ||
            fileName.StartsWith("ALIGN_TO_", StringComparison.OrdinalIgnoreCase) ||
            fileName.Contains("firehose", StringComparison.OrdinalIgnoreCase))
        {
            return false;
        }

        return PartitionImageExtensions.Contains(Path.GetExtension(fileName), StringComparer.OrdinalIgnoreCase);
    }

    /// <summary>
    /// Derives the partition name of an image file, including the double extension of zstd-compressed images.
    /// <para>从镜像文件名推导分区名，包含 zstd 压缩镜像的双重扩展名。</para>
    /// </summary>
    private static string PartitionNameFromImageFile(string fileName)
    {
        var name = fileName.EndsWith(".img.zst", StringComparison.OrdinalIgnoreCase)
            ? fileName[..^".img.zst".Length]
            : Path.GetFileNameWithoutExtension(fileName);
        return name.Replace(" ", string.Empty);
    }
}