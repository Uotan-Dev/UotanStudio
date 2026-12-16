using System.Collections.ObjectModel;
using Avalonia.Threading;
using CommunityToolkit.Mvvm.ComponentModel;
using CommunityToolkit.Mvvm.Input;
using UotanStudio.Services;
using UotanStudio.Services.Logging;
namespace UotanStudio.ViewModels.Shell;

/// <summary>
/// Global log window view model, subscribing to <see cref="LogService"/> log entry pushes and maintaining a bindable collection for the LogWindow to display.
/// Retention budgets are suspended while debug mode is enabled.
/// <para>全局日志窗口视图模型，订阅 <see cref="LogService"/> 日志条目推送并维护可绑定集合，供 LogWindow 显示。
/// 调试模式开启期间暂停保留预算。</para>
/// </summary>
public partial class LogViewModel : ViewModelBase, IDisposable
{
    /// <summary>
    /// Log entry view model, carrying a single log entry's timestamp, level, source and text, plus a level foreground brush key.
    /// <para>日志条目视图模型，承载单条日志的时间戳、级别、来源与文本，并提供级别前景色。</para>
    /// </summary>
    public sealed partial class LogEntryViewModel : ObservableObject
    {
        /// <summary>Local timestamp text (HH:mm:ss). <para>本地时间戳文本（HH:mm:ss）。</para></summary>
        [ObservableProperty] private string _timestamp = string.Empty;

        /// <summary>Full local timestamp, kept so exports and other consumers do not lose the date.
        /// <para>完整的本地时间戳，使导出及其他使用方不会丢失日期。</para></summary>
        public DateTime WrittenAt { get; }

        /// <summary>Log level. <para>日志级别。</para></summary>
        [ObservableProperty] private LogLevel _level = LogLevel.Info;

        /// <summary>Log source. <para>日志来源。</para></summary>
        [ObservableProperty] private string _source = string.Empty;

        /// <summary>Log text. <para>日志文本。</para></summary>
        [ObservableProperty] private string _message = string.Empty;

        /// <summary>Correlation scope shared by a group of entries, or null when the entry belongs to none.
        /// <para>一组条目共享的关联作用域；条目不属于任何组时为 null。</para></summary>
        public string? Scope { get; }

        /// <summary>Structured fields attached to the entry, or null when it carries none.
        /// <para>挂在条目上的结构化字段；不携带时为 null。</para></summary>
        public IReadOnlyList<LogField>? Fields { get; }

        /// <summary>
        /// Cached displayed text, invalidated when the timestamp, level, source or message changes.
        /// <para>缓存的展示文本；时间戳、级别、来源或消息变化时失效。</para>
        /// </summary>
        private string? _text;

        /// <summary>
        /// Complete displayed and searchable text.
        /// <para>用于显示和搜索的完整日志行。</para>
        /// </summary>
        public string Text => _text ??=
            ($"{Timestamp} [{Level,-5}] {Source}{LogMetadataFormat.ScopeSuffix(Scope)} - {Message}"
                + LogMetadataFormat.FieldSuffix(Fields)).ReplaceLineEndings("\n");

        partial void OnTimestampChanged(string value) => _text = null;

        partial void OnLevelChanged(LogLevel value) => _text = null;

        partial void OnSourceChanged(string value) => _text = null;

        partial void OnMessageChanged(string value) => _text = null;

        /// <summary>
        /// Creates a log entry view model.
        /// <para>创建日志条目视图模型。</para>
        /// </summary>
        /// <param name="writtenAt">Full local timestamp. <para>完整的本地时间戳。</para></param>
        /// <param name="level">Entry severity. <para>条目级别。</para></param>
        /// <param name="source">Log source. <para>日志来源。</para></param>
        /// <param name="message">Log text. <para>日志文本。</para></param>
        /// <param name="scope">Correlation scope, or null. <para>关联作用域；无则为 null。</para></param>
        /// <param name="fields">Structured fields, or null. <para>结构化字段；无则为 null。</para></param>
        public LogEntryViewModel(DateTime writtenAt, LogLevel level, string source, string message,
            string? scope = null, IReadOnlyList<LogField>? fields = null)
        {
            WrittenAt = writtenAt;
            _timestamp = writtenAt.ToString("HH:mm:ss");
            _level = level;
            _source = source;
            _message = message;
            Scope = scope;
            Fields = fields;
        }
    }

    /// <summary>
    /// Channel filter option, carrying a channel value and its localized display text; a <c>null</c> <see cref="Value"/> means "all channels".
    /// <para>通道筛选选项，承载通道值与本地化显示文本；<see cref="Value"/> 为 <c>null</c> 表示"全部通道"。</para>
    /// </summary>
    public sealed partial class LogChannelOption : ObservableObject
    {
        /// <summary>Channel value; <c>null</c> means "all channels". <para>通道值；<c>null</c> 表示"全部通道"。</para></summary>
        public LogChannel? Value { get; }

        /// <summary>Localized display text. <para>本地化显示文本。</para></summary>
        [ObservableProperty] private string _display = string.Empty;

        /// <summary>
        /// Creates a channel filter option.
        /// <para>创建通道筛选选项。</para>
        /// </summary>
        public LogChannelOption(LogChannel? value)
        {
            Value = value;
            _display = Localize(value);
        }

        /// <summary>
        /// Refreshes the localized display text after a language change.
        /// <para>语言切换后刷新本地化显示文本。</para>
        /// </summary>
        public void RefreshDisplay() => Display = Localize(Value);

        private static string Localize(LogChannel? value) =>
            value is null
                ? LanguageService.Instance.GetString("Log_Channel_All")
                : LanguageService.Instance.GetString("Log_Channel_" + value.Value);
    }

    /// <summary>
    /// Collection of entries currently displayed in the log panel (filtered by level, source, channel and message),
    /// bound by the UI.
    /// <para>当前日志面板的展示条目集合（已按级别、组件、通道与内容筛选），UI 绑定此项。</para>
    /// </summary>
    public LogEntryCollection<LogEntryViewModel> Entries { get; } = [];

    /// <summary>
    /// Every retained entry regardless of the active filters; the export path writes this list so filtering never
    /// hides entries from an exported log.
    /// <para>不受当前筛选影响的全部保留条目；导出路径写入该列表，使筛选不会让导出的日志缺少条目。</para>
    /// </summary>
    public IReadOnlyList<LogEntryViewModel> AllEntries => _allEntries;

    /// <summary>
    /// Raw buffer of all log entries (unfiltered); the oldest entries are evicted once the entry or character
    /// budget is exceeded.
    /// <para>全部日志条目的原始缓冲（未筛选）；超出条目数或字符预算时淘汰最旧条目。</para>
    /// </summary>
    private readonly List<LogEntryViewModel> _allEntries = [];

    /// <summary>
    /// Log service owning the debug-mode switch; while debug mode is on the panel keeps every entry it receives.
    /// <para>持有调试模式开关的日志服务；调试模式开启期间，面板保留收到的每一条条目。</para>
    /// </summary>
    private readonly LogService _source;

    /// <summary>
    /// Entry-count guard mirroring the store budget.
    /// <para>与服务存储预算一致的条目数护栏。</para>
    /// </summary>
    private readonly int _maxEntries;

    /// <summary>
    /// Character budget mirroring the store budget, counted over the complete displayed line.
    /// <para>与服务存储预算一致的字符预算，按完整展示行计数。</para>
    /// </summary>
    private readonly long _maxCharacters;

    /// <summary>
    /// Characters currently retained in <see cref="_allEntries"/>.
    /// <para><see cref="_allEntries"/> 当前保留的字符数。</para>
    /// </summary>
    private long _retainedCharacters;

    /// <summary>
    /// Lock guarding <see cref="_pendingEntries"/> which is enqueued from any thread.
    /// <para>待刷新日志的锁对象，保护跨线程入队的 <see cref="_pendingEntries"/>。</para>
    /// </summary>
    private readonly Lock _pendingGate = new();

    /// <summary>
    /// Backlog of entries waiting for the batch flush; producer threads only lock-append,
    /// the UI thread drains it on the flush timer.
    /// <para>待批量刷新的日志队列：入队线程只做加锁追加，UI 线程由定时器批量消费。</para>
    /// </summary>
    private readonly List<LogEntry> _pendingEntries = [];

    /// <summary>
    /// Hash set of registered source names, replacing linear Contains lookups on <see cref="Sources"/>.
    /// <para>已登记组件名的哈希集合，替代对 <see cref="Sources"/> 的线性 Contains 查找。</para>
    /// </summary>
    private readonly HashSet<string> _sourceSet = new(StringComparer.Ordinal) { string.Empty };

    /// <summary>
    /// Batch flush timer: drains the backlog on the UI thread every 100 ms.
    /// <para>批量刷新定时器：每 100ms 在 UI 线程一次性消费积压日志。</para>
    /// </summary>
    private readonly DispatcherTimer _flushTimer = new() { Interval = TimeSpan.FromMilliseconds(100) };

    /// <summary>
    /// Search input debounce (250 ms); avoids rebuilding the display collection on every keystroke.
    /// <para>搜索输入防抖定时器（250ms），避免每次按键都全量重建展示集合。</para>
    /// </summary>
    private UiDebounce? _searchDebounce;

    /// <summary>
    /// Unsubscribe delegate.
    /// <para>取消订阅委托。</para>
    /// </summary>
    private Action? _unsubscribe;

    /// <summary>
    /// Whether resources have been disposed.
    /// <para>是否已释放资源。</para>
    /// </summary>
    private bool _disposed;

    /// <summary>
    /// Whether to auto-scroll to the latest entry.
    /// <para>是否自动滚动至最新条目。</para>
    /// </summary>
    [ObservableProperty] private bool _autoScroll = true;

    /// <summary>
    /// Level filter: only logs matching this exact level are shown; <c>null</c> means all levels
    /// (the default).
    /// <para>级别筛选：仅显示与所选级别相同的日志；<c>null</c> 表示全部级别（默认）。</para>
    /// </summary>
    [ObservableProperty] private LogLevel? _levelFilter;

    /// <summary>
    /// Source filter: only logs from the selected source are shown; empty means all sources (the default).
    /// <para>组件筛选：仅显示指定来源的日志；空字符串表示全部组件（默认）。</para>
    /// </summary>
    [ObservableProperty] private string _sourceFilter = string.Empty;

    /// <summary>
    /// Case-insensitive full-line search; empty text matches all entries.
    /// <para>完整日志行搜索文本，忽略大小写；空字符串表示不限制内容。</para>
    /// </summary>
    [ObservableProperty] private string _searchText = string.Empty;

    partial void OnSearchTextChanged(string value)
    {
        (_searchDebounce ??= new UiDebounce(ReapplyFilter)).Restart();
    }

    [RelayCommand]
    private void ClearSearch() => SearchText = string.Empty;

    /// <summary>
    /// All source names seen in the log (deduplicated); the leading empty string represents
    /// "all sources", bound by the source-filter combo box.
    /// <para>当前日志中出现的全部组件名（去重），首项为空字符串表示"全部组件"，
    /// 供组件筛选下拉框绑定。</para>
    /// </summary>
    public ObservableCollection<string> Sources { get; } = [string.Empty];

    /// <summary>
    /// All log levels (leading <c>null</c> means "all levels"), bound by the level-filter combo box.
    /// <para>全部日志级别（首项 <c>null</c> 表示"全部级别"），供级别筛选下拉框绑定。</para>
    /// </summary>
    public IReadOnlyList<LogLevel?> Levels { get; } = [null, LogLevel.Trace, LogLevel.Debug, LogLevel.Info, LogLevel.Warn, LogLevel.Error, LogLevel.Fatal];

    partial void OnLevelFilterChanged(LogLevel? value) => ReapplyFilter();

    partial void OnSourceFilterChanged(string value) => ReapplyFilter();

    /// <summary>
    /// Channel filter options (five channels plus a leading "all channels" item), bound by the channel tabs in the log panel.
    /// <para>通道筛选选项集合（五个通道 + 首项"全部通道"），供日志面板通道 Tab 绑定。</para>
    /// </summary>
    public ObservableCollection<LogChannelOption> Channels { get; } =
    [
        new(null),
        new(LogChannel.General),
        new(LogChannel.Device),
        new(LogChannel.Flash),
        new(LogChannel.Firmware),
        new(LogChannel.Build),
        new(LogChannel.Diagnostics),
    ];

    /// <summary>
    /// The selected channel filter option; a <see cref="LogChannelOption.Value"/> of <c>null</c> means all channels
    /// (the default). It is combined with the level and source filters via <see cref="LogService.ChannelOf"/>.
    /// <para>选中的通道筛选选项；其 <see cref="LogChannelOption.Value"/> 为 <c>null</c> 表示全部通道（默认）。
    /// 按 <see cref="LogService.ChannelOf"/> 与级别、组件筛选叠加生效。</para>
    /// </summary>
    [ObservableProperty] private LogChannelOption? _selectedChannel;

    partial void OnSelectedChannelChanged(LogChannelOption? value) => ReapplyFilter();

    /// <summary>
    /// Constructs the log panel view model, subscribing to the unified log service and language changes and backfilling the existing log buffer.
    /// <para>构造日志面板视图模型，订阅统一日志服务与语言变更并回填已有日志缓冲。</para>
    /// </summary>
    public LogViewModel() : this(LogService.Instance)
    {
    }

    internal LogViewModel(LogService source) : this(source, source.MaxQueueSize, source.MaxQueueCharacters)
    {
    }

    internal LogViewModel(LogService source, int maxEntries, long maxCharacters)
    {
        ArgumentNullException.ThrowIfNull(source);
        _source = source;
        _maxEntries = Math.Max(1, maxEntries);
        _maxCharacters = Math.Max(1, maxCharacters);
        SelectedChannel = Channels[0];
        LanguageService.Instance.LanguageChanged += OnLanguageChanged;
        _unsubscribe = source.Subscribe(OnLogEnqueued);
        _flushTimer.Tick += (_, _) => FlushPending();
        _flushTimer.Start();
        foreach (var e in source.Entries)
        {
            TrackEntry(e);
        }

        var overflow = TrimToBudget();
        if (overflow > 0)
        {
            _allEntries.RemoveRange(0, overflow);
        }

        ReapplyFilter();
    }

    /// <summary>
    /// Log entry enqueue callback: only lock-appends to the pending backlog; the flush timer
    /// drains it on the UI thread every 100 ms, avoiding one Dispatcher.Post plus O(n) trimming
    /// per entry during log storms.
    /// <para>日志条目入队回调：仅加锁追加到待刷新队列，由 <see cref="_flushTimer"/> 每 100ms
    /// 在 UI 线程批量消费，避免日志风暴时每条一次 Dispatcher.Post 与 O(n) 裁剪。</para>
    /// </summary>
    /// <param name="sender">Event source. <para>事件源。</para></param>
    /// <param name="entry">Log entry record. <para>日志条目记录。</para></param>
    private void OnLogEnqueued(object? sender, LogEntry entry)
    {
        lock (_pendingGate)
        {
            _pendingEntries.Add(entry);
        }
    }

    /// <summary>
    /// Timed batch flush: appends the whole backlog at once and trims over-budget entries in bulk.
    /// <para>定时批量刷新：一次性把积压日志追加到集合并批量裁剪超预算条目。</para>
    /// </summary>
    internal void FlushPending()
    {
        List<LogEntry> batch;
        lock (_pendingGate)
        {
            if (_pendingEntries.Count == 0)
            {
                return;
            }
            batch = new List<LogEntry>(_pendingEntries);
            _pendingEntries.Clear();
        }

        var added = new List<LogEntryViewModel>(batch.Count);
        foreach (var entry in batch)
        {
            var vm = TrackEntry(entry);
            if (MatchesFilter(vm))
            {
                added.Add(vm);
            }
        }

        Entries.Apply(0, added);

        var overflow = TrimToBudget();
        if (overflow == 0)
        {
            return;
        }
        var removed = _allEntries.Take(overflow).ToArray();
        _allEntries.RemoveRange(0, overflow);

        var displayed = 0;
        foreach (var entry in removed)
        {
            if (displayed < Entries.Count && ReferenceEquals(Entries[displayed], entry))
            {
                displayed++;
            }
        }
        Entries.Apply(displayed, []);
    }

    /// <summary>
    /// Counts leading entries beyond the count or character budget and subtracts their text from the retained total.
    /// While debug mode is enabled the panel keeps everything, so no entry is counted for removal.
    /// <para>统计超出条目数或字符预算的头部条目，并从保留字符总数中扣除它们的文本长度。调试模式开启期间面板保留全部
    /// 条目，因此不计算任何待移除条目。</para>
    /// </summary>
    /// <returns>Number of leading entries to remove. <para>需要移除的头部条目数。</para></returns>
    private int TrimToBudget()
    {
        if (_source.IsDebugModeEnabled)
        {
            return 0;
        }

        var overflow = 0;
        while (overflow < _allEntries.Count
            && (_allEntries.Count - overflow > _maxEntries || _retainedCharacters > _maxCharacters))
        {
            _retainedCharacters -= _allEntries[overflow].Text.Length;
            overflow++;
        }

        return overflow;
    }

    /// <summary>
    /// Tracks a log entry in the raw buffer and source names without touching the display collection.
    /// <para>登记一条日志到原始缓冲与组件名集合，不触碰展示集合。</para>
    /// </summary>
    private LogEntryViewModel TrackEntry(LogEntry entry)
    {
        var vm = new LogEntryViewModel(entry.Timestamp, entry.Level, entry.Source, entry.Message,
            entry.Scope, entry.Fields);
        _allEntries.Add(vm);
        _retainedCharacters += vm.Text.Length;

        if (_sourceSet.Add(entry.Source))
        {
            Sources.Add(entry.Source);
        }

        return vm;
    }

    /// <summary>
    /// Determines whether the entry matches the current level, source, channel and message filters.
    /// <para>判断条目是否命中当前级别、组件、通道与内容筛选。</para>
    /// </summary>
    private bool MatchesFilter(LogEntryViewModel vm) =>
        (LevelFilter is null || vm.Level == LevelFilter.Value)
        && (string.IsNullOrEmpty(SourceFilter) || string.Equals(vm.Source, SourceFilter, StringComparison.Ordinal))
        && (string.IsNullOrEmpty(SearchText) || vm.Text.Contains(SearchText, StringComparison.OrdinalIgnoreCase))
        && (SelectedChannel?.Value is null || LogService.ChannelOf(vm.Source) == SelectedChannel.Value.Value);

    /// <summary>
    /// Rebuilds the display collection according to the current filters.
    /// <para>按当前筛选条件重建展示集合。</para>
    /// </summary>
    private void ReapplyFilter()
    {

        List<LogEntryViewModel> hits;
        if (LevelFilter is null && string.IsNullOrEmpty(SourceFilter) && string.IsNullOrEmpty(SearchText)
            && SelectedChannel?.Value is null)
        {
            hits = _allEntries;
        }
        else
        {
            hits = [];
            foreach (var vm in _allEntries)
            {
                if (MatchesFilter(vm))
                {
                    hits.Add(vm);
                }
            }
        }

        Entries.Replace(hits);
    }

    /// <summary>
    /// Clears the current log collection (does not affect the LogService buffer).
    /// <para>清空当前日志集合（不影响 LogService 缓冲）。</para>
    /// </summary>
    public void Clear()
    {
        lock (_pendingGate)
        {
            _pendingEntries.Clear();
        }
        _allEntries.Clear();
        _allEntries.TrimExcess();
        _retainedCharacters = 0;
        Entries.Clear();
        Sources.Clear();
        _sourceSet.Clear();
        _sourceSet.Add(string.Empty);
        Sources.Add(string.Empty);
    }

    /// <summary>
    /// Refreshes the localized channel tab text when the language changes.
    /// <para>语言变更时刷新通道 Tab 的本地化显示文本。</para>
    /// </summary>
    private void OnLanguageChanged(object? sender, EventArgs e)
    {
        foreach (var option in Channels)
        {
            option.RefreshDisplay();
        }
    }

    /// <summary>
    /// Releases resources: unsubscribes from the log service and language change events and stops the timers.
    /// <para>释放资源：取消订阅日志服务与语言变更事件并停止定时器。</para>
    /// </summary>
    public void Dispose()
    {
        if (_disposed) return;
        _unsubscribe?.Invoke();
        _unsubscribe = null;
        LanguageService.Instance.LanguageChanged -= OnLanguageChanged;
        _flushTimer.Stop();
        _searchDebounce?.Stop();
        _disposed = true;
        GC.SuppressFinalize(this);
    }

    /// <summary>
    /// Unsubscribes on finalization to prevent memory leaks.
    /// <para>析构时取消订阅，防止内存泄漏。</para>
    /// </summary>
    ~LogViewModel()
    {
        Dispose();
    }
}