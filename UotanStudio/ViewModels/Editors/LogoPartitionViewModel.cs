using System.Collections.ObjectModel;
using System.ComponentModel;
using Avalonia.Media.Imaging;
using Avalonia.Platform.Storage;
using CommunityToolkit.Mvvm.ComponentModel;
using CommunityToolkit.Mvvm.Input;
using CommunityToolkit.Mvvm.Messaging;
using Dock.Model.Mvvm.Controls;
using UotanStudio.Core.Magic;
using UotanStudio.Firmware.Formats.LogoPartition;
using UotanStudio.Messages;
using UotanStudio.Paths;
using UotanStudio.Services;
using UotanStudio.UiAbstractions;

namespace UotanStudio.ViewModels.Editors;

/// <summary>
/// One embedded image row in the logo partition tool.
/// <para>Logo 分区工具中的一条内嵌图片行。</para>
/// </summary>
public sealed partial class LogoPartitionEntryItem : ObservableObject
{
    /// <summary>Creates a display row from a validated container entry.
    /// <para>由经过校验的容器条目创建展示行。</para></summary>
    /// <param name="entry">Parsed entry. <para>已解析的条目。</para></param>
    public LogoPartitionEntryItem(LogoPartitionEntry entry) => Entry = entry;

    /// <summary>Whether the row is checked for batch extraction.
    /// <para>该行是否被勾选用于提取。</para></summary>
    [ObservableProperty] private bool _isSelected;

    /// <summary>Parsed entry backing this row. <para>本行对应的已解析条目。</para></summary>
    public LogoPartitionEntry Entry { get; }

    /// <summary>Display name. <para>显示名称。</para></summary>
    public string Name => Entry.Name;

    /// <summary>Stored dimensions text. <para>存储尺寸的展示文本。</para></summary>
    public string Dimensions => Entry.Width > 0 && Entry.Height > 0
        ? $"{Entry.Width} x {Entry.Height}"
        : "—";

    /// <summary>Pixel encoding text. <para>像素编码文本。</para></summary>
    public string Encoding => Entry.Encoding.ToString();

    /// <summary>Human-readable payload size text in B/KB/MB.
    /// <para>换算为 B/KB/MB 的可读负载大小文本。</para></summary>
    public string SizeText => ProgressMeter.FormatSize(Entry.DataSize);

    /// <summary>Raw payload byte count without unit suffix.
    /// <para>不带单位的原始负载字节数文本。</para></summary>
    public string BytesText => $"{Entry.DataSize:N0}";
}

/// <summary>
/// Read-only logo partition workbench: opens a logo/splash container, lists its embedded images with a
/// preview, and extracts entries to a chosen directory.
/// <para>只读 Logo 分区工作台：打开 Logo/splash 容器、列出内嵌图片并预览，把条目提取到指定目录。</para>
/// </summary>
public partial class LogoPartitionViewModel : Document
{
    private readonly List<string> _temporaryFiles = [];
    private LogoPartitionImage? _image;
    private bool _updatingSelection;

    /// <summary>The localized loading status. <para>本地化的加载状态文案。</para></summary>
    public static string LoadingLabel => LanguageService.Instance.GetString("Dock_Logo_Loading");

    /// <summary>The localized empty-list hint. <para>本地化的空列表提示。</para></summary>
    public static string EmptyLabel => LanguageService.Instance.GetString("Dock_Logo_Empty");

    /// <summary>The localized failure hint. <para>本地化的失败提示。</para></summary>
    public static string FailedLabel => LanguageService.Instance.GetString("Dock_Logo_ExtractFailed");

    /// <summary>The localized folder-picker title. <para>本地化的目录选择器标题。</para></summary>
    public static string PickFolderLabel => LanguageService.Instance.GetString("Dock_Logo_PickFolder");

    /// <summary>Absolute path of the opened partition. <para>已打开分区的绝对路径。</para></summary>
    [ObservableProperty] private string? _filePath;

    /// <summary>Human-readable container format name. <para>可读的容器格式名。</para></summary>
    [ObservableProperty]
    [NotifyPropertyChangedFor(nameof(SubtitleText))]
    private string _formatName = string.Empty;

    /// <summary>Description produced by the compiled magic engine. <para>编译型魔数引擎给出的类型描述。</para></summary>
    [ObservableProperty]
    [NotifyPropertyChangedFor(nameof(SubtitleText))]
    private string _magicDescription = string.Empty;

    /// <summary>Status text shown in place of the preview. <para>替代预览显示的状态文案。</para></summary>
    [ObservableProperty] private string _statusText = string.Empty;

    /// <summary>Error message shown in the top error banner. <para>显示在顶部错误栏的错误文本。</para></summary>
    [ObservableProperty] private string _errorMessage = string.Empty;

    /// <summary>Whether a load or extraction is running. <para>是否正在加载或提取。</para></summary>
    [ObservableProperty] private bool _isBusy;

    /// <summary>Decoded preview of the selected entry. <para>当前选中条目的解码预览。</para></summary>
    [ObservableProperty] private Bitmap? _preview;

    /// <summary>Selected embedded image row. <para>当前选中的内嵌图片行。</para></summary>
    [ObservableProperty] private LogoPartitionEntryItem? _selectedEntry;

    /// <summary>Embedded image rows in container order. <para>按容器顺序排列的内嵌图片行。</para></summary>
    public ObservableCollection<LogoPartitionEntryItem> Entries { get; } = [];

    /// <summary>Whether all embedded image rows are checked.
    /// <para>是否已勾选全部内嵌图片行。</para></summary>
    public bool IsAllSelected
    {
        get => Entries.Count > 0 && Entries.All(static item => item.IsSelected);
        set
        {
            if (_updatingSelection)
            {
                return;
            }

            _updatingSelection = true;
            try
            {
                foreach (var item in Entries)
                {
                    item.IsSelected = value;
                }
            }
            finally
            {
                _updatingSelection = false;
            }

            OnPropertyChanged();
        }
    }

    /// <summary>Whether a decoded preview is available. <para>是否已有解码预览。</para></summary>
    public bool HasPreview => Preview is not null;

    /// <summary>Combined header subtitle showing the format name and, when identified, the magic description.
    /// <para>合并后的顶部副标题：显示格式名，并在魔数已识别时附加魔数描述。</para></summary>
    public string SubtitleText
    {
        get
        {
            var unknown = LanguageService.Instance.GetString("Dock_Logo_MagicUnknown");
            var hasMagic = !string.IsNullOrWhiteSpace(MagicDescription)
                && !string.Equals(MagicDescription, unknown, StringComparison.Ordinal);
            if (string.IsNullOrWhiteSpace(FormatName))
            {
                return hasMagic ? MagicDescription : string.Empty;
            }

            return hasMagic ? $"{FormatName}, {MagicDescription}" : FormatName;
        }
    }

    /// <summary>Parsed container metadata, or null before the first successful load.
    /// <para>已解析的容器元数据；首次成功加载前为 null。</para></summary>
    public LogoPartitionImage? Image => _image;

    /// <summary>
    /// Loads the container at <paramref name="path"/> and reads its entry table and magic description.
    /// Failures are reported as status text instead of throwing.
    /// <para>载入 <paramref name="path"/> 指向的容器并读取条目表与魔数描述；
    /// 失败以状态文案上报而不抛异常。</para>
    /// </summary>
    /// <param name="path">Absolute or relative path of the partition. <para>分区的绝对或相对路径。</para></param>
    /// <param name="cancellationToken">Cancels the load. <para>取消加载。</para></param>
    public async Task LoadAsync(string path, CancellationToken cancellationToken = default)
    {
        FilePath = Path.GetFullPath(path);
        IsBusy = true;
        ErrorMessage = string.Empty;
        ErrorMessage = string.Empty;
        StatusText = LoadingLabel;
        ReplacePreview(null);
        ClearEntries();

        try
        {
            var image = await Task.Run(() => LogoPartitionFormat.Read(FilePath, cancellationToken))
                .ConfigureAwait(true);
            _image = image;
            FormatName = image.FormatName;
            MagicDescription = IdentifyMagic(FilePath);

            foreach (var entry in image.Entries)
            {
                var item = new LogoPartitionEntryItem(entry);
                item.PropertyChanged += OnEntryPropertyChanged;
                Entries.Add(item);
            }

            OnPropertyChanged(nameof(IsAllSelected));
            StatusText = Entries.Count == 0 ? EmptyLabel : string.Empty;
            if (Entries.Count > 0)
            {
                SelectedEntry = Entries[0];
            }
        }
        catch (OperationCanceledException)
        {
            ErrorMessage = string.Empty;
            StatusText = LoadingLabel;
        }
        catch (Exception exception) when (exception is IOException or InvalidDataException
            or UnauthorizedAccessException or ArgumentException or OverflowException)
        {
            ErrorMessage = exception.Message;
            StatusText = string.Empty;
            LogService.Instance.Write(LogLevel.Debug, "LogoPartition",
                $"Failed to open logo partition '{FilePath}': {exception.Message}");
        }
        finally
        {
            IsBusy = false;
        }
    }

    /// <summary>Extracts the checked embedded images. <para>提取勾选的内嵌图片。</para></summary>
    [RelayCommand]
    private Task ExtractSelectedAsync() => ExtractCoreAsync(all: false);

    /// <summary>Extracts every embedded image. <para>提取全部内嵌图片。</para></summary>
    [RelayCommand]
    private Task ExtractAllAsync() => ExtractCoreAsync(all: true);

    /// <summary>The localized image-picker title. <para>本地化的图片选择器标题。</para></summary>
    public static string PickImageLabel => LanguageService.Instance.GetString("Dock_Logo_PickImage");

    /// <summary>Replaces the selected image with a user-picked image file.
    /// <para>用用户选择的图片文件替换当前选中的内嵌图片。</para></summary>
    [RelayCommand]
    private Task ReplaceSelectedAsync() => UpdateImageCoreAsync(replace: true);

    /// <summary>Appends a user-picked image file as a new entry.
    /// <para>把用户选择的图片文件作为新条目追加到分区。</para></summary>
    [RelayCommand]
    private Task AddImageAsync() => UpdateImageCoreAsync(replace: false);

    private async Task UpdateImageCoreAsync(bool replace)
    {
        if (IsBusy || string.IsNullOrWhiteSpace(FilePath) || _image is null)
        {
            return;
        }

        var selected = SelectedEntry;
        if (replace && selected is null)
        {
            StatusText = LanguageService.Instance.GetString("Dock_Logo_SelectEntryFirst");
            return;
        }

        var topLevel = TopLevelExtensions.GetTopLevel();
        if (topLevel is null)
        {
            return;
        }

        var files = await topLevel.StorageProvider.OpenFilePickerAsync(new FilePickerOpenOptions
        {
            Title = PickImageLabel,
            AllowMultiple = false,
            FileTypeFilter = [FilePickerFileTypes.All]
        }).ConfigureAwait(true);
        if (files.Count == 0)
        {
            return;
        }

        var source = files[0].Path.LocalPath;
        if (string.IsNullOrWhiteSpace(source))
        {
            return;
        }

        IsBusy = true;
        StatusText = LoadingLabel;
        try
        {
            var path = FilePath;
            var index = selected?.Entry.Index ?? -1;
            await Task.Run(() =>
            {
                if (replace)
                {
                    LogoPartitionWriter.ReplaceEntry(path, index, source);
                }
                else
                {
                    LogoPartitionWriter.AddEntry(path, source);
                }
            }, CancellationToken.None).ConfigureAwait(true);

            await LoadAsync(path).ConfigureAwait(true);
            StatusText = LanguageService.Instance.GetString("Dock_Logo_ReplaceDone");
            LogService.Instance.Write(LogLevel.Info, "LogoPartition",
                $"Updated logo image in '{path}' ({(replace ? "replace" : "add")}).");
        }
        catch (Exception exception) when (exception is IOException or InvalidDataException
            or UnauthorizedAccessException or ArgumentException or OverflowException)
        {
            StatusText = LanguageService.Instance.GetString("Dock_Logo_ReplaceFailed");
            LogService.Instance.Write(LogLevel.Debug, "LogoPartition",
                $"Logo image update failed: {exception.Message}");
        }
        finally
        {
            IsBusy = false;
        }
    }

    private async Task ExtractCoreAsync(bool all)
    {
        if (IsBusy || string.IsNullOrWhiteSpace(FilePath) || _image is null)
        {
            return;
        }

        HashSet<string>? filter = null;
        if (!all)
        {
            filter = Entries
                .Where(static item => item.IsSelected)
                .Select(static item => item.Entry.FileName)
                .ToHashSet(StringComparer.OrdinalIgnoreCase);
            if (filter.Count == 0)
            {
                return;
            }
        }

        var topLevel = TopLevelExtensions.GetTopLevel();
        if (topLevel is not { StorageProvider.CanPickFolder: true })
        {
            return;
        }

        var folders = await topLevel.StorageProvider.OpenFolderPickerAsync(new FolderPickerOpenOptions
        {
            Title = PickFolderLabel,
            AllowMultiple = false
        }).ConfigureAwait(true);
        if (folders.Count == 0)
        {
            return;
        }

        var target = folders[0].Path.LocalPath;
        if (string.IsNullOrWhiteSpace(target))
        {
            return;
        }

        IsBusy = true;
        ErrorMessage = string.Empty;
        try
        {
            var names = await Task.Run(() => LogoPartitionFormat.Extract(FilePath, target,
                    filter, overwrite: true))
                .ConfigureAwait(true);
            StatusText = string.Format(
                LanguageService.Instance.GetString("Dock_Logo_ExtractDone"), names.Count);
            LogService.Instance.Write(LogLevel.Info, "LogoPartition",
                $"Extracted {names.Count} logo image(s) from '{FilePath}' to '{target}'.");
        }
        catch (Exception exception) when (exception is IOException or InvalidDataException
            or UnauthorizedAccessException or ArgumentException or OverflowException)
        {
            ErrorMessage = FailedLabel;
            LogService.Instance.Write(LogLevel.Debug, "LogoPartition",
                $"Logo extraction failed: {exception.Message}");
        }
        finally
        {
            IsBusy = false;
        }
    }

    /// <summary>Opens the selected embedded image in the image viewer through a temporary file.
    /// <para>经临时文件在图片查看器中打开选中的内嵌图片。</para></summary>
    [RelayCommand]
    private void OpenSelectedImage()
    {
        if (SelectedEntry is null || string.IsNullOrWhiteSpace(FilePath) || _image is null)
        {
            return;
        }

        try
        {
            var directory = Path.Combine(PathRoots.TempRoot, "UotanStudio-Logo-" + Guid.NewGuid().ToString("N"));
            Directory.CreateDirectory(directory);
            var target = Path.Combine(directory, SelectedEntry.Entry.FileName);
            using (var input = File.OpenRead(FilePath))
            {
                var bytes = LogoPartitionFormat.ReadEntryImage(input, _image, SelectedEntry.Entry);
                File.WriteAllBytes(target, bytes);
            }

            _temporaryFiles.Add(target);
            WeakReferenceMessenger.Default.Send(new OpenDocumentRequestMessage(target, EditorOpenMode.Image));
        }
        catch (Exception exception) when (exception is IOException or InvalidDataException
            or UnauthorizedAccessException or ArgumentException or OverflowException)
        {
            LogService.Instance.Write(LogLevel.Debug, "LogoPartition",
                $"Failed to open logo entry: {exception.Message}");
        }
    }

    /// <summary>Releases the decoded bitmap and any temporary preview files.
    /// <para>释放解码位图与所有临时预览文件。</para></summary>
    public void Cleanup()
    {
        ReplacePreview(null);
        foreach (var file in _temporaryFiles)
        {
            try
            {
                File.Delete(file);
                var directory = Path.GetDirectoryName(file);
                if (directory is not null && Directory.Exists(directory))
                {
                    Directory.Delete(directory, recursive: false);
                }
            }
            catch (Exception exception) when (exception is IOException or UnauthorizedAccessException)
            {
            }
        }

        _temporaryFiles.Clear();
    }

    partial void OnPreviewChanged(Bitmap? value) => OnPropertyChanged(nameof(HasPreview));

    partial void OnSelectedEntryChanged(LogoPartitionEntryItem? value)
    {
        if (value is not null)
        {
            _ = RefreshPreviewAsync(value, CancellationToken.None);
        }
    }

    private async Task RefreshPreviewAsync(LogoPartitionEntryItem item, CancellationToken cancellationToken)
    {
        if (_image is null || string.IsNullOrWhiteSpace(FilePath))
        {
            return;
        }

        ErrorMessage = string.Empty;
        StatusText = LoadingLabel;
        try
        {
            var bytes = await Task.Run(() =>
            {
                using var input = File.OpenRead(FilePath);
                return LogoPartitionFormat.ReadEntryImage(input, _image, item.Entry, cancellationToken);
            }).ConfigureAwait(true);
            ReplacePreview(bytes);
            StatusText = string.Empty;
        }
        catch (Exception exception) when (exception is IOException or InvalidDataException
            or UnauthorizedAccessException or ArgumentException or OverflowException)
        {
            ReplacePreview(null);
            ErrorMessage = exception.Message;
            StatusText = string.Empty;
        }
    }

    private void ReplacePreview(byte[]? bytes)
    {
        var previous = Preview;
        Bitmap? next = null;
        if (bytes is { Length: > 0 })
        {
            try
            {
                using var stream = new MemoryStream(bytes, writable: false);
                next = new Bitmap(stream);
            }
            catch (Exception)
            {
                next = null;
            }
        }

        Preview = next;
        previous?.Dispose();
    }

    private void ClearEntries()
    {
        foreach (var item in Entries)
        {
            item.PropertyChanged -= OnEntryPropertyChanged;
        }

        Entries.Clear();
        OnPropertyChanged(nameof(IsAllSelected));
    }

    private void OnEntryPropertyChanged(object? sender, PropertyChangedEventArgs e)
    {
        if (!_updatingSelection && e.PropertyName == nameof(LogoPartitionEntryItem.IsSelected))
        {
            OnPropertyChanged(nameof(IsAllSelected));
        }
    }

    private static string IdentifyMagic(string path)
    {
        try
        {
            return FileMagic.IdentifyFile(path)?.Description
                ?? LanguageService.Instance.GetString("Dock_Logo_MagicUnknown");
        }
        catch (Exception exception) when (exception is IOException or UnauthorizedAccessException)
        {
            return LanguageService.Instance.GetString("Dock_Logo_MagicUnknown");
        }
    }
}