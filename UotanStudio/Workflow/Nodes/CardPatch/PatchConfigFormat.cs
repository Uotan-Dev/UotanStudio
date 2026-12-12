namespace UotanStudio.Workflow.Nodes;

/// <summary>
/// Format vocabulary and content detection behind the unified configuration editor's <c>auto</c> format: the
/// <c>Format</c> input accepts a stable lower-case name and resolves it to one of the editors the node dispatches to.
/// <para>统一配置编辑器 <c>auto</c> 格式背后的格式词表与内容探测：<c>Format</c> 输入接受稳定的全小写名称，并解析为节点
/// 分派到的某个编辑器。</para>
/// </summary>
internal static class PatchConfigFormat
{
    /// <summary>
    /// Gets the format name that asks the node to detect the format from the configuration text.
    /// <para>获取要求节点从配置文本探测格式的名称。</para>
    /// </summary>
    /// <value>The literal <c>auto</c>. <para>字面量 <c>auto</c>。</para></value>
    internal const string Auto = "auto";

    /// <summary>
    /// Gets the generic text format name, the editor that applies anchored string edits to any configuration text.
    /// <para>获取通用文本格式名称，即对任意配置文本做锚点字符串编辑的编辑器。</para>
    /// </summary>
    /// <value>The literal <c>text</c>. <para>字面量 <c>text</c>。</para></value>
    internal const string Text = "text";

    /// <summary>
    /// Normalizes a configured format value: empty means <c>auto</c>, and the historical capitalised names of the
    /// absorbed per-format nodes map onto their current lower-case name so saved workflows keep running.
    /// <para>规范化配置的格式值：空值表示 <c>auto</c>，被吸收的各格式节点用过的历史大写名称映射到当前全小写名称，
    /// 使已保存的工作流继续运行。</para>
    /// </summary>
    /// <param name="value">The configured value. <para>配置的值。</para></param>
    /// <returns>The normalized format name. <para>规范化后的格式名称。</para></returns>
    internal static string Normalize(string value)
    {
        var normalized = value.Trim().ToLowerInvariant();
        return normalized switch
        {
            "" => Auto,
            "property" or "properties" or "androidproperty" => "prop",
            "init.rc" or "init" => "initrc",
            _ => normalized
        };
    }

    /// <summary>
    /// Detects the format from the configuration text. XML and JSON are recognised by their opening token, init.rc by
    /// its section headers, INI by a bracketed section line, fstab by a five-column entry line, and property files by a
    /// body made only of <c>key=value</c> lines.
    /// <para>从配置文本探测格式。XML 与 JSON 按起始记号识别，init.rc 按段头识别，INI 按方括号节头行识别，
    /// fstab 按五列条目行识别，property 文件按只由 <c>key=value</c> 行构成的正文识别。</para>
    /// </summary>
    /// <param name="text">The configuration text. <para>配置文本。</para></param>
    /// <returns>
    /// One of <c>xml</c>, <c>json</c>, <c>initrc</c>, <c>ini</c>, <c>fstab</c> or <c>prop</c>; <see langword="null"/>
    /// when nothing is recognised, which requires the caller to name the format explicitly.
    /// <para><c>xml</c>、<c>json</c>、<c>initrc</c>、<c>ini</c>、<c>fstab</c> 或 <c>prop</c> 之一；无法识别时为
    /// <see langword="null"/>，此时要求调用方显式指定格式。</para>
    /// </returns>
    internal static string? Detect(string text)
    {
        var trimmed = text.Trim('\uFEFF', ' ', '\t', '\r', '\n');
        if (trimmed.Length == 0)
        {
            return null;
        }
        var firstLineEnd = trimmed.IndexOf('\n');
        var firstLine = firstLineEnd < 0 ? trimmed : trimmed[..firstLineEnd];
        if (firstLine[0] == '{'
            || firstLine[0] == '[' && (firstLine.Contains(':') || firstLine.Contains('"')))
        {
            return "json";
        }
        if (firstLine[0] == '<')
        {
            return "xml";
        }
        var isIni = false;
        var isFstab = false;
        var isInitRc = false;
        var propertyLines = 0;
        var otherLines = 0;
        foreach (var rawLine in trimmed.Split('\n'))
        {
            var line = rawLine.Trim();
            if (line.Length == 0 || line[0] == '#')
            {
                continue;
            }
            if (line.StartsWith("on ", StringComparison.Ordinal)
                || line.StartsWith("service ", StringComparison.Ordinal)
                || line.StartsWith("import ", StringComparison.Ordinal))
            {
                isInitRc = true;
                continue;
            }
            if (line[0] == '[' && line[^1] == ']')
            {
                isIni = true;
                continue;
            }
            var fields = line.Split((char[]?)null, StringSplitOptions.RemoveEmptyEntries);
            if (fields.Length >= 4 && fields[1].StartsWith('/'))
            {
                isFstab = true;
            }
            if (line.IndexOf('=') > 0 && !line.Contains(' '))
            {
                propertyLines++;
            }
            else
            {
                otherLines++;
            }
        }
        if (isInitRc)
        {
            return "initrc";
        }
        if (isIni)
        {
            return "ini";
        }
        if (isFstab)
        {
            return "fstab";
        }
        return propertyLines > 0 && otherLines == 0 ? "prop" : null;
    }

    /// <summary>
    /// Caches the detection of the last evaluated node so one panel refresh, which evaluates the visibility rule of
    /// every declared port in turn, scans the configuration text only once.
    /// <para>缓存最近一次求值节点的探测结果，使一次面板刷新中逐端口求值可见性规则时只扫描配置文本一次。</para>
    /// </summary>
    internal sealed class DetectionMemo
    {
        private object? _node;
        private string? _text;
        private string? _format;

        /// <summary>
        /// Gets the detected format for the given node and configuration text, reusing the cached detection while both
        /// stay the same.
        /// <para>获取给定节点与配置文本的探测格式；两者都未变化时复用缓存的探测结果。</para>
        /// </summary>
        /// <param name="node">The node whose <c>Text</c> input is inspected. <para>被检查 <c>Text</c> 输入的节点。</para></param>
        /// <param name="text">The current configuration text. <para>当前配置文本。</para></param>
        /// <returns>The detected format, or <see langword="null"/> when nothing is recognised. <para>探测到的格式；无法识别时为 <see langword="null"/>。</para></returns>
        internal string? Resolve(object node, string text)
        {
            if (ReferenceEquals(_node, node) && ReferenceEquals(_text, text))
            {
                return _format;
            }
            _node = node;
            _text = text;
            _format = Detect(text);
            return _format;
        }
    }
}