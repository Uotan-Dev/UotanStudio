using CommunityToolkit.Mvvm.ComponentModel;
using CommunityToolkit.Mvvm.Input;
using Dock.Model.Controls;
using Dock.Model.Mvvm.Controls;
using UotanStudio.Core.IO;
using UotanStudio.Services;
using UotanStudio.Services.Workspace;

namespace UotanStudio.ViewModels.Editors;

/// <summary>
/// Hex editor view model: hosts binary-file hex viewing/editing (on the custom-rendered
/// <c>HexViewer</c> control), holding the raw byte array (edits mutate it in place), size
/// statistics and dirty state; saving writes the byte array back to the file.
/// <para>Hex 编辑器视图模型：承载二进制文件的十六进制查看/编辑（基于自绘制
/// <c>HexViewer</c> 控件），维护原始字节数组（编辑就地写回）、大小统计与脏状态，
/// 保存时把字节数组写回原文件。</para>
/// </summary>
public partial class HexEditorViewModel : Document, ITool, ICommandSaveableDocument, ISearchableDocument, IHexSearchMatchLocator
{
    /// <summary>
    /// Upper bound for a file kept in the in-memory byte array; larger files are reported as load failures.
    /// <para>内存字节数组保存的文件大小上限；更大的文件按加载失败上报。</para>
    /// </summary>
    private const long MaximumFileBytes = 256L * 1024 * 1024;

    /// <summary>
    /// The localized title of the save button.
    /// <para>保存按钮的本地化标题。</para>
    /// </summary>
    public static string SaveLabel => LanguageService.Instance.GetString("Dock_Hex_Save");

    /// <summary>
    /// The localized title of the busy/loading label.
    /// <para>加载中提示文案的本地化标题。</para>
    /// </summary>
    public static string BusyLabel => LanguageService.Instance.GetString("Dock_Hex_Busy");

    /// <summary>
    /// Whether the background load is running (drives the busy indicator animation).
    /// <para>是否正在后台加载（联动忙碌指示动画）。</para>
    /// </summary>
    [ObservableProperty] private bool _isBusy;

    /// <summary>
    /// The file path of the document.
    /// <para>文档对应的文件路径。</para>
    /// </summary>
    [ObservableProperty]
    [NotifyPropertyChangedFor(nameof(FilePathDisplay))]
    private string? _filePath;

    /// <summary>
    /// Localized file path display text (top path bar).
    /// <para>本地化后的文件路径显示文本（顶部路径栏）。</para>
    /// </summary>
    public string FilePathDisplay =>
        string.IsNullOrEmpty(FilePath)
            ? string.Empty
            : string.Format(LanguageService.Instance.GetString("Dock_File_PathFormat"), FilePath);

    /// <summary>
    /// The load/save error text; empty means no error.
    /// <para>加载/保存错误文本；为空表示无错误。</para>
    /// </summary>
    [ObservableProperty] private string _compileError = string.Empty;

    /// <summary>
    /// Document dirty state (set by the HexViewer edit event, cleared on save).
    /// <para>文档已修改状态（HexViewer 编辑事件置位，保存后清除）。</para>
    /// </summary>
    [ObservableProperty] private bool _isDirty;

    partial void OnIsDirtyChanged(bool value) => IsModified = value;

    /// <summary>
    /// The localized file-size display text (status bar).
    /// <para>文件大小显示文本（状态栏）。</para>
    /// </summary>
    [ObservableProperty] private string _sizeDisplay = string.Empty;

    /// <summary>
    /// The raw byte array (HexViewer binding source; edits mutate it in place; save writes it out).
    /// <para>原始字节数组（HexViewer 绑定源；编辑就地写回，保存时整体写盘）。</para>
    /// </summary>
    [ObservableProperty] private byte[]? _rawBytes;

    partial void OnRawBytesChanged(byte[]? value) => InvalidateSearchSnapshot();

    private byte[]? _searchSource;
    private HexSearchSnapshot? _searchSnapshot;

    internal event Action<int, int>? SearchMatchLocated;

    /// <summary>
    /// Encoding name used for text-column decoding/input (default ASCII; shares the options list
    /// with the properties-panel dropdown).
    /// <para>文本列解码/输入使用的编码名称（默认 ASCII，与属性面板下拉框共用集合）。</para>
    /// </summary>
    [ObservableProperty] private string _encodingName = "ASCII";

    /// <summary>
    /// Applies a user-chosen text-column encoding (display/input only; never changes saved bytes).
    /// <para>应用用户选择的文本列编码（仅影响显示与输入，不改变保存的字节内容）。</para>
    /// </summary>
    public void ApplyEncoding(string encodingName)
    {
        if (string.IsNullOrEmpty(encodingName)) return;
        EncodingName = encodingName;
    }

    /// <summary>
    /// Save command: writes the byte array back to the file.
    /// <para>保存命令：把字节数组写回原文件。</para>
    /// </summary>
    public IAsyncRelayCommand SaveCommand { get; }

    /// <summary>
    /// Creates the Hex editor view model and initializes the save command.
    /// <para>创建 Hex 编辑器视图模型并初始化保存命令。</para>
    /// </summary>
    public HexEditorViewModel()
    {
        SaveCommand = new AsyncRelayCommand(SaveAsync);
    }

    /// <summary>
    /// Asynchronously loads a binary file: reads the byte array and records size statistics; files above the
    /// in-memory limit report a load failure instead of being read.
    /// <para>异步加载二进制文件：读取字节数组并记录大小统计；超过内存上限的文件按加载失败上报而不读取。</para>
    /// </summary>
    /// <param name="path">二进制文件路径。<para>Binary file path.</para></param>
    public async Task LoadAsync(string path)
    {
        if (string.IsNullOrWhiteSpace(path))
        {
            return;
        }

        FilePath = path;
        Title = Path.GetFileName(path);

        IsBusy = true;
        try
        {
            var info = new FileInfo(path);
            if (!info.Exists)
            {
                CompileError = LanguageService.Instance.GetString("UserError_PathNotFound", path);
                return;
            }

            await using var stream = new FileStream(
                path,
                FileMode.Open,
                FileAccess.Read,
                FileShare.Read,
                bufferSize: 64 * 1024,
                FileOptions.Asynchronous | FileOptions.SequentialScan);
            if (stream.Length > MaximumFileBytes)
            {
                RawBytes = null;
                CompileError = UserError.Describe(
                    new InvalidDataException(
                        $"Hex editor limit exceeded: {stream.Length} bytes > {MaximumFileBytes} bytes."),
                    "UserError_LoadFailed");
                return;
            }

            var bytes = new byte[stream.Length];
            await stream.ReadExactlyAsync(bytes).ConfigureAwait(true);
            RawBytes = bytes;
            SizeDisplay = string.Format(
                LanguageService.Instance.GetString("Dock_File_SizeFormat"), info.Length);
            CompileError = string.Empty;
            IsDirty = false;
        }
        catch (Exception ex)
        {
            RawBytes = null;
            CompileError = UserError.Describe(ex, "UserError_LoadFailed");
        }
        finally
        {
            IsBusy = false;
        }
    }

    /// <summary>
    /// Marks the document dirty after an in-place hex edit and invalidates the cached search text.
    /// <para>HexViewer 就地编辑后置脏，并作废已缓存的搜索文本。</para>
    /// </summary>
    public void MarkModifiedByHexEdit()
    {
        IsDirty = true;
        InvalidateSearchSnapshot();
    }

    private HexSearchSnapshot? EnsureSearchSnapshot()
    {
        if (RawBytes is null)
        {
            _searchSource = null;
            _searchSnapshot = null;
            return null;
        }

        if (_searchSnapshot is not null && ReferenceEquals(_searchSource, RawBytes))
        {
            return _searchSnapshot;
        }

        _searchSource = RawBytes;
        _searchSnapshot = HexSearchText.Build(RawBytes);
        return _searchSnapshot;
    }

    private void InvalidateSearchSnapshot()
    {
        _searchSource = null;
        _searchSnapshot = null;
        OnPropertyChanged(nameof(ISearchableDocument.SearchText));
    }

    /// <inheritdoc/>
    string? ISearchableDocument.SearchText => EnsureSearchSnapshot()?.Text;

    /// <inheritdoc/>
    string? ISearchableDocument.FilePath => FilePath;

    /// <inheritdoc/>
    AvaloniaEdit.TextEditor? ISearchableDocument.Editor => null;

    /// <inheritdoc/>
    bool ISearchableDocument.SupportsSearchReplacement => false;

    /// <inheritdoc/>
    void ISearchableDocument.ApplySearchText(string text) =>
        throw new NotSupportedException("Hex bytes are read-only for text replacement.");

    /// <inheritdoc/>
    bool IHexSearchMatchLocator.TryRevealSearchMatch(int offset, int length)
    {
        if (EnsureSearchSnapshot() is not { } snapshot)
        {
            return false;
        }

        SearchMatchLocated?.Invoke(HexSearchText.ByteOffset(snapshot, offset), length);
        return true;
    }

    /// <summary>
    /// Saves: writes the current byte array (including HexViewer in-place edits) back to the file.
    /// <para>保存：把当前字节数组（含 HexViewer 就地编辑）写回原文件。</para>
    /// </summary>
    public async Task SaveAsync()
    {
        if (RawBytes is null || string.IsNullOrWhiteSpace(FilePath))
        {
            return;
        }

        if (IsBusy) return;
        var path = FilePath;
        var temporary = path + ".save-" + Guid.NewGuid().ToString("N");
        IsBusy = true;
        try
        {
            await File.WriteAllBytesAsync(temporary, RawBytes).ConfigureAwait(true);
            AtomicPublish.Publish(temporary, path);
            IsDirty = false;
            CompileError = string.Empty;
            LogService.Instance.Write(LogLevel.Info, "HexEditor", $"Saved {FilePath}");
        }
        catch (Exception ex)
        {
            CompileError = UserError.Describe(ex, "UserError_SaveFailed");
        }
        finally
        {
            IsBusy = false;
            if (File.Exists(temporary)) File.Delete(temporary);
        }
    }

    /// <summary>
    /// Releases the state held by this document (called when the document is closed).
    /// <para>释放文档持有的状态（文档关闭时调用）。</para>
    /// </summary>
    public void Cleanup()
    {
        InvalidateSearchSnapshot();
        RawBytes = null;
        EncodingName = "ASCII";
        SizeDisplay = string.Empty;
        CompileError = string.Empty;
        IsDirty = false;
        FilePath = null;
    }
}