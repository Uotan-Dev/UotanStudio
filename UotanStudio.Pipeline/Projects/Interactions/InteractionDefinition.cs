namespace UotanStudio.Pipeline.Projects.Interactions;

/// <summary>
/// Visual emphasis requested for a workflow button drawn on a panel or dialog.
/// <para>面板或对话框上绘制的工作流按钮所请求的视觉强调级别。</para>
/// </summary>
public enum WorkflowButtonStyle
{
    /// <summary>Neutral button without special emphasis. <para>无特殊强调的中性按钮。</para></summary>
    Default,
    /// <summary>Recommended primary action. <para>推荐的主要操作。</para></summary>
    Primary,
    /// <summary>Destructive or irreversible action. <para>破坏性或不可撤销的操作。</para></summary>
    Danger,
}

/// <summary>
/// How a modal workflow dialog ended.
/// <para>模态工作流对话框结束的方式。</para>
/// </summary>
public enum WorkflowDialogOutcome
{
    /// <summary>The user pressed one of the dialog buttons. <para>用户按下了对话框的某个按钮。</para></summary>
    Button,
    /// <summary>The user dismissed the dialog without pressing a button. <para>用户未按按钮即关闭了对话框。</para></summary>
    Closed,
    /// <summary>The dialog timeout elapsed before the user responded. <para>用户响应前对话框超时。</para></summary>
    TimedOut,
}

/// <summary>
/// Severity of a modal workflow alert.
/// <para>模态工作流警告的严重级别。</para>
/// </summary>
public enum WorkflowAlertSeverity
{
    /// <summary>Informational message. <para>提示信息。</para></summary>
    Info,
    /// <summary>Warning message. <para>警告信息。</para></summary>
    Warning,
    /// <summary>Error message. <para>错误信息。</para></summary>
    Error,
}

/// <summary>
/// What ended one wait on a display panel.
/// <para>一次显示面板等待结束的原因。</para>
/// </summary>
public enum WorkflowPanelEventKind
{
    /// <summary>A panel button was clicked. <para>面板按钮被点击。</para></summary>
    Button,
    /// <summary>The panel was closed. <para>面板已关闭。</para></summary>
    Closed,
    /// <summary>The wait timeout elapsed. <para>等待超时。</para></summary>
    TimedOut,
}

/// <summary>
/// Request to present a complete non-modal display panel in one call; the title, rows and optional timeout fully describe the surface.
/// <para>一次性呈现完整非模态显示面板的请求；标题、行与可选超时完整描述该界面。</para>
/// </summary>
public sealed record WorkflowPanelRequest
{
    /// <summary>
    /// Window title shown by the host; empty uses the host default.
    /// <para>宿主显示的窗口标题；为空时使用宿主默认值。</para>
    /// </summary>
    /// <value>The title, at most 1,024 characters. <para>标题，至多 1,024 个字符。</para></value>
    public string Title { get; init; } = string.Empty;

    /// <summary>
    /// Rows in display order; at most 256 rows with unique identifiers.
    /// <para>按显示顺序排列的行；至多 256 行且标识符互不重复。</para>
    /// </summary>
    /// <value>The panel rows. <para>面板行集合。</para></value>
    public IReadOnlyList<WorkflowPanelUpdate> Rows { get; init; } = [];

    /// <summary>
    /// Optional wait limit after the panel is shown; expiry ends the wait with a timeout event.
    /// <para>面板显示后的可选等待时限；到期后以超时事件结束等待。</para>
    /// </summary>
    /// <value>The duration, or <see langword="null"/> to wait until the user responds.
    /// <para>时长；为 <see langword="null"/> 时等待用户响应。</para></value>
    public TimeSpan? Timeout { get; init; }
}

/// <summary>
/// One row mutation applied to an open display panel; the row identifier keeps later updates attached to the same row.
/// <para>应用到已打开显示面板的一次行变更；行标识符使后续更新作用于同一行。</para>
/// </summary>
public abstract record WorkflowPanelUpdate
{
    /// <summary>
    /// Stable identifier of the row within one panel; non-empty, at most 128 characters without whitespace.
    /// <para>行在单个面板内的稳定标识符；非空、至多 128 个字符且不含空白。</para>
    /// </summary>
    /// <value>The row identifier. <para>行标识符。</para></value>
    public required string RowId { get; init; }
}

/// <summary>
/// Adds or replaces a labeled text row.
/// <para>添加或替换带标签的文本行。</para>
/// </summary>
public sealed record WorkflowPanelTextUpdate : WorkflowPanelUpdate
{
    /// <summary>
    /// Optional label shown beside the value; empty shows the value alone.
    /// <para>显示在取值旁边的可选标签；为空时单独显示取值。</para>
    /// </summary>
    /// <value>The label, at most 1,024 characters. <para>标签，至多 1,024 个字符。</para></value>
    public string Label { get; init; } = string.Empty;

    /// <summary>
    /// Display text already bounded and formatted by the workflow node.
    /// <para>已由工作流节点限定长度并格式化的显示文本。</para>
    /// </summary>
    /// <value>The text, at most 4,096 characters. <para>文本，至多 4,096 个字符。</para></value>
    public string Text { get; init; } = string.Empty;
}

/// <summary>
/// Adds or replaces a labeled progress row.
/// <para>添加或替换带标签的进度行。</para>
/// </summary>
public sealed record WorkflowPanelProgressUpdate : WorkflowPanelUpdate
{
    /// <summary>
    /// Optional label shown above the bar; empty shows the message alone.
    /// <para>显示在进度条上方的可选标签；为空时仅显示消息。</para>
    /// </summary>
    /// <value>The label, at most 1,024 characters. <para>标签，至多 1,024 个字符。</para></value>
    public string Label { get; init; } = string.Empty;

    /// <summary>
    /// Optional status message shown with the bar.
    /// <para>随进度条显示的可选状态消息。</para>
    /// </summary>
    /// <value>The message, at most 16,384 characters. <para>消息，至多 16,384 个字符。</para></value>
    public string Message { get; init; } = string.Empty;

    /// <summary>
    /// Completed fraction in the inclusive range 0 to 1, or <see langword="null"/> for an indeterminate bar.
    /// <para>完成比例，取值闭区间 0 到 1；为 <see langword="null"/> 时显示不确定进度条。</para>
    /// </summary>
    /// <value>The fraction, or <see langword="null"/> for indeterminate progress.
    /// <para>完成比例；不确定进度时为 <see langword="null"/>。</para></value>
    public double? Progress { get; init; }
}

/// <summary>
/// Adds or replaces a custom button row; clicking the button publishes its row identifier as a panel event.
/// <para>添加或替换自定义按钮行；点击按钮会以其行标识符发布面板事件。</para>
/// </summary>
public sealed record WorkflowPanelButtonUpdate : WorkflowPanelUpdate
{
    /// <summary>
    /// Caption displayed on the button.
    /// <para>显示在按钮上的文本。</para>
    /// </summary>
    /// <value>The caption, at most 1,024 characters. <para>文本，至多 1,024 个字符。</para></value>
    public string Label { get; init; } = string.Empty;

    /// <summary>
    /// Requested visual emphasis.
    /// <para>请求的视觉强调级别。</para>
    /// </summary>
    /// <value>The button style. <para>按钮样式。</para></value>
    public WorkflowButtonStyle Style { get; init; }

    /// <summary>
    /// Whether the button accepts clicks.
    /// <para>按钮是否接受点击。</para>
    /// </summary>
    /// <value><see langword="true"/> when the button is clickable. <para>按钮可点击时为 <see langword="true"/>。</para></value>
    public bool Enabled { get; init; } = true;
}

/// <summary>
/// Adds or replaces a horizontal separator row.
/// <para>添加或替换水平分隔行。</para>
/// </summary>
public sealed record WorkflowPanelDividerUpdate : WorkflowPanelUpdate;

/// <summary>
/// One event delivered by a display panel wait.
/// <para>显示面板等待交付的一次事件。</para>
/// </summary>
public sealed record WorkflowPanelEvent
{
    /// <summary>
    /// What ended the wait.
    /// <para>等待结束的原因。</para>
    /// </summary>
    /// <value>The event kind. <para>事件种类。</para></value>
    public WorkflowPanelEventKind Kind { get; init; }

    /// <summary>
    /// Row identifier of the clicked button; empty for close and timeout events.
    /// <para>被点击按钮的行标识符；关闭与超时事件为空。</para>
    /// </summary>
    /// <value>The button row identifier, at most 128 characters. <para>按钮行标识符，至多 128 个字符。</para></value>
    public string ButtonId { get; init; } = string.Empty;
}

/// <summary>
/// One custom button presented by a modal workflow dialog.
/// <para>模态工作流对话框呈现的一个自定义按钮。</para>
/// </summary>
public sealed record WorkflowDialogButton
{
    /// <summary>
    /// Stable identifier returned when the button is pressed.
    /// <para>按钮被按下时返回的稳定标识符。</para>
    /// </summary>
    /// <value>The identifier, non-empty and at most 128 characters without whitespace.
    /// <para>标识符，非空、至多 128 个字符且不含空白。</para></value>
    public required string Id { get; init; }

    /// <summary>
    /// Caption displayed on the button.
    /// <para>显示在按钮上的文本。</para>
    /// </summary>
    /// <value>The caption, at most 256 characters. <para>文本，至多 256 个字符。</para></value>
    public required string Label { get; init; }

    /// <summary>
    /// Requested visual emphasis.
    /// <para>请求的视觉强调级别。</para>
    /// </summary>
    /// <value>The button style. <para>按钮样式。</para></value>
    public WorkflowButtonStyle Style { get; init; }
}

/// <summary>
/// Request to present one modal dialog with custom buttons.
/// <para>呈现一个带自定义按钮的模态对话框的请求。</para>
/// </summary>
public sealed record WorkflowDialogRequest
{
    /// <summary>
    /// Dialog title; empty uses the host default.
    /// <para>对话框标题；为空时使用宿主默认值。</para>
    /// </summary>
    /// <value>The title, at most 1,024 characters. <para>标题，至多 1,024 个字符。</para></value>
    public string Title { get; init; } = string.Empty;

    /// <summary>
    /// Message body shown above the buttons.
    /// <para>显示在按钮上方的消息正文。</para>
    /// </summary>
    /// <value>The message, at most 16,384 characters. <para>消息，至多 16,384 个字符。</para></value>
    public string Message { get; init; } = string.Empty;

    /// <summary>
    /// Buttons the user may press, in display order; one to eight buttons with distinct identifiers.
    /// <para>用户可按下的按钮，按显示顺序排列；一至八个且标识符互不重复。</para>
    /// </summary>
    /// <value>The buttons, empty only when the caller relies on the host rejecting the request.
    /// <para>按钮集合；仅当调用方依赖宿主拒绝请求时为空。</para></value>
    public IReadOnlyList<WorkflowDialogButton> Buttons { get; init; } = [];

    /// <summary>
    /// Optional wait limit; expiry ends the request with <see cref="WorkflowDialogOutcome.TimedOut"/>.
    /// <para>可选的等待时限；到期后请求以 <see cref="WorkflowDialogOutcome.TimedOut"/> 结束。</para>
    /// </summary>
    /// <value>The duration, or <see langword="null"/> to wait until the user responds.
    /// <para>时长；为 <see langword="null"/> 时等待用户响应。</para></value>
    public TimeSpan? Timeout { get; init; }
}

/// <summary>
/// Terminal state of one modal dialog request.
/// <para>单次模态对话框请求的终态。</para>
/// </summary>
public sealed record WorkflowDialogResult
{
    /// <summary>
    /// How the dialog ended.
    /// <para>对话框结束的方式。</para>
    /// </summary>
    /// <value>The terminal outcome. <para>终态。</para></value>
    public WorkflowDialogOutcome Outcome { get; init; }

    /// <summary>
    /// Identifier of the pressed button; empty unless <see cref="Outcome"/> is <see cref="WorkflowDialogOutcome.Button"/>.
    /// <para>被按下按钮的标识符；仅当 <see cref="Outcome"/> 为 <see cref="WorkflowDialogOutcome.Button"/> 时非空。</para>
    /// </summary>
    /// <value>The button identifier, or an empty string. <para>按钮标识符或空字符串。</para></value>
    public string ButtonId { get; init; } = string.Empty;
}

/// <summary>
/// Request to present one modal warning, error or information alert.
/// <para>呈现一个模态警告、错误或提示的请求。</para>
/// </summary>
public sealed record WorkflowAlertRequest
{
    /// <summary>
    /// Severity deciding the alert presentation.
    /// <para>决定警告呈现方式的严重级别。</para>
    /// </summary>
    /// <value>The severity. <para>严重级别。</para></value>
    public WorkflowAlertSeverity Severity { get; init; }

    /// <summary>
    /// Alert title; empty uses the host default.
    /// <para>警告标题；为空时使用宿主默认值。</para>
    /// </summary>
    /// <value>The title, at most 1,024 characters. <para>标题，至多 1,024 个字符。</para></value>
    public string Title { get; init; } = string.Empty;

    /// <summary>
    /// Message body shown below the title.
    /// <para>显示在标题下方的消息正文。</para>
    /// </summary>
    /// <value>The message, at most 16,384 characters. <para>消息，至多 16,384 个字符。</para></value>
    public string Message { get; init; } = string.Empty;
}

/// <summary>
/// Request to open a non-modal workflow progress display.
/// <para>打开非模态工作流进度显示的请求。</para>
/// </summary>
public sealed record WorkflowProgressRequest
{
    /// <summary>
    /// Display title; empty uses the host default.
    /// <para>显示标题；为空时使用宿主默认值。</para>
    /// </summary>
    /// <value>The title, at most 1,024 characters. <para>标题，至多 1,024 个字符。</para></value>
    public string Title { get; init; } = string.Empty;

    /// <summary>
    /// Initial status message.
    /// <para>初始状态消息。</para>
    /// </summary>
    /// <value>The message, at most 16,384 characters. <para>消息，至多 16,384 个字符。</para></value>
    public string Message { get; init; } = string.Empty;

    /// <summary>
    /// Completed fraction in the inclusive range 0 to 1, or <see langword="null"/> for an indeterminate bar.
    /// <para>完成比例，取值闭区间 0 到 1；为 <see langword="null"/> 时显示不确定进度条。</para>
    /// </summary>
    /// <value>The fraction, or <see langword="null"/> for indeterminate progress.
    /// <para>完成比例；不确定进度时为 <see langword="null"/>。</para></value>
    public double? Progress { get; init; }
}