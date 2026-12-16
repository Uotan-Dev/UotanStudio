using System.Text;

namespace UotanStudio.Firmware.Formats.DeviceTree;

/// <summary>Severity classes attached to diagnostics produced by the DTS preprocessor.
/// <para>DTS 预处理器产生的诊断信息所附的严重级别。</para></summary>
public enum DtsPreprocessSeverity
{
    /// <summary>Recoverable problem that does not stop preprocessing.
    /// <para>不会停止预处理的可恢复问题。</para></summary>
    Warning,

    /// <summary>Invalid directive, unresolved include, or expression error; preprocessing continues where it can.
    /// <para>无效指令、无法解析的包含或表达式错误；预处理会在可行处继续。</para></summary>
    Error,

    /// <summary>Preprocessing of the current input stopped because a safety limit was reached.
    /// <para>因触及安全上限而停止处理当前输入。</para></summary>
    Fatal
}

/// <summary>One diagnostic reported by the DTS preprocessor, carrying its source position and severity.
/// <para>DTS 预处理器报告的单条诊断信息，包含源码位置与严重级别。</para></summary>
public sealed class DtsPreprocessDiagnostic
{
    /// <summary>Creates a diagnostic with the given source position, severity, and message.
    /// <para>按给定源码位置、严重级别与消息创建诊断信息。</para></summary>
    /// <param name="file">Source file display name, or <c>&lt;input&gt;</c> for in-memory text; must not be <see langword="null"/>.
    /// <para>源文件显示名，内存文本为 <c>&lt;input&gt;</c>；不得为 <see langword="null"/>。</para></param>
    /// <param name="line">1-based source line the diagnostic points at.
    /// <para>诊断指向的从 1 开始的源码行号。</para></param>
    /// <param name="column">1-based source column the diagnostic points at.
    /// <para>诊断指向的从 1 开始的源码列号。</para></param>
    /// <param name="severity">Diagnostic classification.
    /// <para>诊断分类。</para></param>
    /// <param name="message">Human-readable description; must not be <see langword="null"/>.
    /// <para>人类可读的描述；不得为 <see langword="null"/>。</para></param>
    /// <exception cref="ArgumentNullException"><paramref name="file"/> or <paramref name="message"/> is <see langword="null"/>.
    /// <para><paramref name="file"/> 或 <paramref name="message"/> 为 <see langword="null"/>。</para></exception>
    public DtsPreprocessDiagnostic(string file, int line, int column, DtsPreprocessSeverity severity, string message)
    {
        File = file ?? throw new ArgumentNullException(nameof(file));
        Line = line;
        Column = column;
        Severity = severity;
        Message = message ?? throw new ArgumentNullException(nameof(message));
    }

    /// <summary>Source file the diagnostic points at.
    /// <para>诊断指向的源文件。</para></summary>
    /// <value>Canonical full path for file-based input, or <c>&lt;input&gt;</c> when the text came without a path.
    /// <para>基于文件的输入为规范全路径；文本未提供路径时为 <c>&lt;input&gt;</c>。</para></value>
    public string File { get; }

    /// <summary>1-based source line the diagnostic points at.
    /// <para>诊断指向的从 1 开始的源码行号。</para></summary>
    public int Line { get; }

    /// <summary>1-based source column the diagnostic points at.
    /// <para>诊断指向的从 1 开始的源码列号。</para></summary>
    public int Column { get; }

    /// <summary>Classification of the diagnostic.
    /// <para>诊断信息的分类。</para></summary>
    public DtsPreprocessSeverity Severity { get; }

    /// <summary>Human-readable description of the problem.
    /// <para>对问题的人类可读描述。</para></summary>
    public string Message { get; }

    /// <summary>Renders the diagnostic as <c>file:line:column: severity: message</c>.
    /// <para>将诊断信息渲染为 <c>file:line:column: severity: message</c>。</para></summary>
    /// <returns>One line carrying the source position, severity, and message.
    /// <para>包含源码位置、严重级别与消息的单行文本。</para></returns>
    public override string ToString() => $"{File}:{Line}:{Column}: {Severity}: {Message}";
}

/// <summary>Knobs controlling one run of <see cref="DtsPreprocessor"/>.
/// <para>控制 <see cref="DtsPreprocessor"/> 单次运行的开关集合。</para></summary>
/// <remarks>The instance is read when preprocessing starts; mutating it while a run is active is not supported.
/// <para>实例在预处理开始时读取；运行期间修改它不受支持。</para></remarks>
public sealed class DtsPreprocessOptions
{
    /// <summary>Directories searched for includes after the including file's own directory, in order.
    /// <para>在包含文件自身目录之后按顺序搜索的 include 目录。</para></summary>
    /// <value>Mutable list, empty by default; relative entries resolve against the process working directory.
    /// <para>可变列表，默认为空；相对条目按进程工作目录解析。</para></value>
    public List<string> IncludePaths { get; } = new();

    /// <summary>Macros defined before preprocessing starts, mirroring <c>-DNAME=VALUE</c>.
    /// <para>预处理开始前即定义的宏，对应 <c>-DNAME=VALUE</c>。</para></summary>
    /// <value>Mutable dictionary keyed case-sensitively; an empty value defines an object-like macro with an empty body.
    /// <para>键区分大小写的可变字典；空值定义空体的对象宏。</para></value>
    public Dictionary<string, string> Defines { get; } = new(StringComparer.Ordinal);

    /// <summary>Directory used as the include base when <see cref="DtsPreprocessor.Preprocess"/> receives text without a source path.
    /// <para>当 <see cref="DtsPreprocessor.Preprocess"/> 收到不带源路径的文本时用作包含基准的目录。</para></summary>
    /// <value><see langword="null"/> by default, which falls back to the process working directory; a source path passed to the preprocessor always wins over this value.
    /// <para>默认 <see langword="null"/>，此时回退到进程工作目录；传给预处理器的源路径总是优先于该值。</para></value>
    public string? BaseDirectory { get; set; }

    /// <summary>Maximum nesting depth of <c>#include</c> and <c>/include/</c> directives.
    /// <para><c>#include</c> 与 <c>/include/</c> 指令的最大嵌套深度。</para></summary>
    /// <value>Positive depth, default <c>64</c>; exceeding it raises a <see cref="DtsPreprocessSeverity.Error"/> diagnostic and the include is skipped.
    /// <para>正数深度，默认 <c>64</c>；超过时产生 <see cref="DtsPreprocessSeverity.Error"/> 诊断并跳过该包含。</para></value>
    public int MaxIncludeDepth { get; set; } = 64;

    /// <summary>Maximum number of included files processed within one run.
    /// <para>单次运行中处理的最大包含文件数量。</para></summary>
    /// <value>Positive count, default <c>1024</c>; exceeding it stops preprocessing with a <see cref="DtsPreprocessSeverity.Fatal"/> diagnostic.
    /// <para>正数，默认 <c>1024</c>；超过时以 <see cref="DtsPreprocessSeverity.Fatal"/> 诊断停止预处理。</para></value>
    public int MaxIncludeCount { get; set; } = 1024;

    /// <summary>Maximum character length of a single source or included file.
    /// <para>单个源文件或包含文件的最大字符长度。</para></summary>
    /// <value>Positive length, default 8 MiB; oversized files are rejected with a diagnostic instead of being processed.
    /// <para>正数长度，默认 8 MiB；超限文件以诊断拒绝，不再处理。</para></value>
    public int MaxFileCharacters { get; set; } = 8 * 1024 * 1024;

    /// <summary>Maximum character length of the expanded output.
    /// <para>展开后输出的最大字符长度。</para></summary>
    /// <value>Positive length, default 16 MiB; exceeding it stops preprocessing with a <see cref="DtsPreprocessSeverity.Fatal"/> diagnostic.
    /// <para>正数长度，默认 16 MiB；超过时以 <see cref="DtsPreprocessSeverity.Fatal"/> 诊断停止预处理。</para></value>
    public int MaxTotalCharacters { get; set; } = 16 * 1024 * 1024;

    /// <summary>Maximum number of macro replacements performed within one run.
    /// <para>单次运行中执行的最大宏替换次数。</para></summary>
    /// <value>Positive count, default 1,000,000; exceeding it stops expansion with an <see cref="DtsPreprocessSeverity.Error"/> diagnostic.
    /// <para>正数，默认 1,000,000；超过时以 <see cref="DtsPreprocessSeverity.Error"/> 诊断停止展开。</para></value>
    public int MaxMacroExpansions { get; set; } = 1_000_000;
}

/// <summary>Outcome of one preprocessing run: the expanded text, diagnostics, and files that were included.
/// <para>一次预处理运行的结果：展开后的文本、诊断信息与被包含的文件。</para></summary>
public sealed class DtsPreprocessResult
{
    /// <summary>Bundles a preprocessing outcome.
    /// <para>封装一次预处理结果。</para></summary>
    /// <param name="text">Expanded text; must not be <see langword="null"/>.
    /// <para>展开后的文本；不得为 <see langword="null"/>。</para></param>
    /// <param name="diagnostics">Diagnostics collected in order; <see langword="null"/> is replaced by an empty list.
    /// <para>按顺序收集的诊断信息；为 <see langword="null"/> 时以空列表替代。</para></param>
    /// <param name="includedFiles">Canonical paths included in order; <see langword="null"/> is replaced by an empty list.
    /// <para>按顺序包含的规范路径；为 <see langword="null"/> 时以空列表替代。</para></param>
    /// <exception cref="ArgumentNullException"><paramref name="text"/> is <see langword="null"/>.
    /// <para><paramref name="text"/> 为 <see langword="null"/>。</para></exception>
    public DtsPreprocessResult(string text, IReadOnlyList<DtsPreprocessDiagnostic>? diagnostics, IReadOnlyList<string>? includedFiles)
    {
        Text = text ?? throw new ArgumentNullException(nameof(text));
        Diagnostics = diagnostics ?? Array.Empty<DtsPreprocessDiagnostic>();
        IncludedFiles = includedFiles ?? Array.Empty<string>();
    }

    /// <summary>Text produced by preprocessing, suitable for <see cref="DtsFormat.Parse(string)"/>.
    /// <para>预处理产生的文本，可直接交给 <see cref="DtsFormat.Parse(string)"/>。</para></summary>
    /// <value>Directives removed, includes expanded, macros expanded, and lines always separated by <c>\n</c>; empty when the input file could not be read.
    /// <para>指令已剔除、包含已展开、宏已展开，行始终以 <c>\n</c> 分隔；输入文件无法读取时为空。</para></value>
    public string Text { get; }

    /// <summary>Diagnostics collected during preprocessing, in the order encountered.
    /// <para>预处理期间收集的诊断信息，按遇到顺序排列。</para></summary>
    public IReadOnlyList<DtsPreprocessDiagnostic> Diagnostics { get; }

    /// <summary>Canonical paths of files pulled in through includes, in inclusion order.
    /// <para>通过包含引入的文件规范路径，按包含顺序排列。</para></summary>
    /// <value>Excludes the root input; each file appears once per inclusion that was actually processed.
    /// <para>不含根输入；每个文件按实际处理的包含各出现一次。</para></value>
    public IReadOnlyList<string> IncludedFiles { get; }

    /// <summary>Whether preprocessing produced no diagnostic at all.
    /// <para>预处理是否完全未产生诊断信息。</para></summary>
    /// <value><see langword="true"/> when <see cref="Diagnostics"/> is empty; even one warning makes it <see langword="false"/>.
    /// <para><see cref="Diagnostics"/> 为空时为 <see langword="true"/>；仅一条警告也会使其为 <see langword="false"/>。</para></value>
    public bool IsSuccess => Diagnostics.Count == 0;

    /// <summary>Whether any diagnostic has <see cref="DtsPreprocessSeverity.Error"/> or <see cref="DtsPreprocessSeverity.Fatal"/> severity.
    /// <para>是否存在 <see cref="DtsPreprocessSeverity.Error"/> 或 <see cref="DtsPreprocessSeverity.Fatal"/> 级别的诊断。</para></summary>
    /// <value><see langword="true"/> when preprocessing should not be treated as successful, even though <see cref="Text"/> may still be usable.
    /// <para>即使 <see cref="Text"/> 仍可能可用，也不应视为预处理成功时为 <see langword="true"/>。</para></value>
    public bool HasErrors
    {
        get
        {
            foreach (var diagnostic in Diagnostics)
            {
                if (diagnostic.Severity != DtsPreprocessSeverity.Warning)
                {
                    return true;
                }
            }

            return false;
        }
    }

    /// <summary>Whether preprocessing stopped early because a fatal limit was reached.
    /// <para>是否因触及致命上限而提前停止预处理。</para></summary>
    /// <value><see langword="true"/> when any diagnostic has <see cref="DtsPreprocessSeverity.Fatal"/> severity.
    /// <para>任一诊断为 <see cref="DtsPreprocessSeverity.Fatal"/> 级别时为 <see langword="true"/>。</para></value>
    public bool HasFatal
    {
        get
        {
            foreach (var diagnostic in Diagnostics)
            {
                if (diagnostic.Severity == DtsPreprocessSeverity.Fatal)
                {
                    return true;
                }
            }

            return false;
        }
    }
}

/// <summary>Expands the DTS subset of C preprocessing: includes, macros, and conditional compilation.
/// <para>展开 DTS 所需的 C 预处理子集：包含、宏与条件编译。</para></summary>
/// <remarks>
/// <para>Supported directives: <c>#include</c>, <c>#define</c>, <c>#undef</c>, <c>#if</c>, <c>#ifdef</c>, <c>#ifndef</c>, <c>#elif</c>, <c>#else</c>, <c>#endif</c>, <c>#error</c>, <c>#warning</c>, and <c>#pragma once</c>; dtc-style <c>/include/ "file"</c> is expanded with the same search rules. Quoted includes search the including file's directory first and then <see cref="DtsPreprocessOptions.IncludePaths"/>; angle-bracket includes search the configured paths first and finally fall back to the including file's directory, which differs from a C preprocessor. Unknown <c>#</c> directives are passed through verbatim because DTS property names such as <c>#address-cells</c> start with <c>#</c>. Stringification (<c>#</c>) and token pasting (<c>##</c>) are not implemented, macro invocations must not span logical lines, and conditional groups must be balanced within one file.</para>
/// <para>支持的指令：<c>#include</c>、<c>#define</c>、<c>#undef</c>、<c>#if</c>、<c>#ifdef</c>、<c>#ifndef</c>、<c>#elif</c>、<c>#else</c>、<c>#endif</c>、<c>#error</c>、<c>#warning</c> 与 <c>#pragma once</c>；dtc 风格的 <c>/include/ "file"</c> 用同一套搜索规则展开。引号包含先搜索包含文件所在目录，再搜索 <see cref="DtsPreprocessOptions.IncludePaths"/>；尖括号包含先搜索配置路径，最后回退到包含文件所在目录，这一点与 C 预处理器不同。未知的 <c>#</c> 指令原样透传，因为 <c>#address-cells</c> 这类 DTS 属性名以 <c>#</c> 开头。未实现字符串化（<c>#</c>）与记号拼接（<c>##</c>），宏调用不得跨逻辑行，条件组必须在单个文件内配平。</para>
/// </remarks>
public sealed class DtsPreprocessor
{
    private readonly DtsPreprocessOptions _options;

    /// <summary>Creates a preprocessor using default <see cref="DtsPreprocessOptions"/> values.
    /// <para>使用默认 <see cref="DtsPreprocessOptions"/> 值创建预处理器。</para></summary>
    public DtsPreprocessor()
    {
        _options = new DtsPreprocessOptions();
    }

    /// <summary>Creates a preprocessor bound to the supplied options.
    /// <para>创建绑定到给定选项的预处理器。</para></summary>
    /// <param name="options">Options read when a run starts; must not be <see langword="null"/>.
    /// <para>运行开始时读取的选项；不得为 <see langword="null"/>。</para></param>
    /// <exception cref="ArgumentNullException"><paramref name="options"/> is <see langword="null"/>.
    /// <para><paramref name="options"/> 为 <see langword="null"/>。</para></exception>
    public DtsPreprocessor(DtsPreprocessOptions options)
    {
        _options = options ?? throw new ArgumentNullException(nameof(options));
    }

    /// <summary>Preprocesses DTS source text and returns the expanded text plus every diagnostic.
    /// <para>预处理 DTS 源文本，返回展开后的文本与全部诊断信息。</para></summary>
    /// <param name="text">Source text that may contain directives; must not be <see langword="null"/>.
    /// <para>可能包含指令的源文本；不得为 <see langword="null"/>。</para></param>
    /// <param name="sourceFilePath">Path of the file the text belongs to, or <see langword="null"/> for in-memory text; when supplied, its directory is the include base and it participates in include cycle detection.
    /// <para>文本所属文件的路径；内存文本为 <see langword="null"/>；提供时其所在目录作为包含基准，并参与包含环检测。</para></param>
    /// <returns>The expanded text and the diagnostics collected; never <see langword="null"/>.
    /// <para>展开后的文本与收集到的诊断信息；永不为 <see langword="null"/>。</para></returns>
    /// <exception cref="ArgumentNullException"><paramref name="text"/> is <see langword="null"/>.
    /// <para><paramref name="text"/> 为 <see langword="null"/>。</para></exception>
    public DtsPreprocessResult Preprocess(string text, string? sourceFilePath = null)
    {
        if (text == null)
        {
            throw new ArgumentNullException(nameof(text));
        }

        return new Session(_options).Run(text, sourceFilePath);
    }

    /// <summary>Reads a file and preprocesses its contents, using the file's own directory as the include base.
    /// <para>读取文件并预处理其内容，以文件自身所在目录作为包含基准。</para></summary>
    /// <param name="path">Path of the source file; must not be <see langword="null"/> or whitespace.
    /// <para>源文件路径；不得为 <see langword="null"/> 或空白。</para></param>
    /// <returns>Preprocessing result; unreadable or missing files yield a fatal diagnostic instead of an exception.
    /// <para>预处理结果；无法读取或不存在的文件返回致命诊断而非异常。</para></returns>
    /// <exception cref="ArgumentException"><paramref name="path"/> is <see langword="null"/>, empty, or whitespace.
    /// <para><paramref name="path"/> 为 <see langword="null"/>、空或空白。</para></exception>
    public DtsPreprocessResult PreprocessFile(string path)
    {
        if (string.IsNullOrWhiteSpace(path))
        {
            throw new ArgumentException("A source file path is required.", nameof(path));
        }

        var canonicalPath = TryGetFullPath(path);
        if (canonicalPath is null)
        {
            return CreateFailure(path, "the source file path is not valid");
        }

        if (!File.Exists(canonicalPath))
        {
            return CreateFailure(canonicalPath, "the source file does not exist");
        }

        try
        {
            var byteLimit = (long)Math.Max(1, _options.MaxFileCharacters) * 4;
            if (new FileInfo(canonicalPath).Length > byteLimit)
            {
                return CreateFailure(canonicalPath, $"the source file exceeds the {byteLimit.ToString(System.Globalization.CultureInfo.InvariantCulture)}-byte preprocessing limit");
            }

            return Preprocess(File.ReadAllText(canonicalPath), canonicalPath);
        }
        catch (Exception ex) when (ex is IOException or UnauthorizedAccessException or NotSupportedException or ArgumentException)
        {
            return CreateFailure(canonicalPath, $"cannot read the source file: {ex.Message}");
        }
    }

    private static DtsPreprocessResult CreateFailure(string file, string message)
        => new(string.Empty, new[] { new DtsPreprocessDiagnostic(file, 1, 1, DtsPreprocessSeverity.Fatal, message) }, Array.Empty<string>());

    private static string? TryGetFullPath(string path)
    {
        try
        {
            return Path.GetFullPath(path);
        }
        catch (Exception ex) when (ex is ArgumentException or NotSupportedException or PathTooLongException or IOException)
        {
            return null;
        }
    }

    private sealed class Session
    {
        private const int MaxDiagnostics = 1000;

        private readonly DtsMacroExpander _expander;
        private readonly List<DtsPreprocessDiagnostic> _diagnostics = new();
        private readonly List<string> _includedFiles = new();
        private readonly List<string> _activeIncludeChain = new();
        private readonly HashSet<string> _onceFiles = new(StringComparer.OrdinalIgnoreCase);
        private readonly List<string> _includeDirectories = new();
        private readonly StringBuilder _output = new();
        private readonly string? _baseDirectory;
        private readonly int _maxIncludeDepth;
        private readonly int _maxIncludeCount;
        private readonly int _maxFileCharacters;
        private readonly int _maxTotalCharacters;
        private string _rootFile = "<input>";
        private int _outputLength;
        private int _includeCount;
        private bool _aborted;
        private bool _diagnosticsLimited;

        public Session(DtsPreprocessOptions options)
        {
            _maxIncludeDepth = Math.Max(1, options.MaxIncludeDepth);
            _maxIncludeCount = Math.Max(1, options.MaxIncludeCount);
            _maxFileCharacters = Math.Max(1, options.MaxFileCharacters);
            _maxTotalCharacters = Math.Max(1, options.MaxTotalCharacters);
            _expander = new DtsMacroExpander(AddDiagnostic, Math.Max(1, options.MaxMacroExpansions), _maxTotalCharacters);

            var workingDirectory = TryGetFullPath(Directory.GetCurrentDirectory());
            if (options.BaseDirectory is { Length: > 0 } baseDirectory)
            {
                _baseDirectory = TryGetFullPath(baseDirectory);
            }

            foreach (var includePath in options.IncludePaths)
            {
                if (string.IsNullOrWhiteSpace(includePath))
                {
                    continue;
                }

                var candidate = Path.IsPathRooted(includePath)
                    ? includePath
                    : Path.Combine(workingDirectory ?? Directory.GetCurrentDirectory(), includePath);
                var normalized = TryGetFullPath(candidate);
                if (normalized is null)
                {
                    continue;
                }

                if (!_includeDirectories.Exists(existing => string.Equals(existing, normalized, StringComparison.OrdinalIgnoreCase)))
                {
                    _includeDirectories.Add(normalized);
                }
            }

            foreach (var pair in options.Defines)
            {
                if (string.IsNullOrWhiteSpace(pair.Key))
                {
                    AddDiagnostic("<options>", 1, 1, DtsPreprocessSeverity.Warning, "an empty macro name in Defines was ignored");
                    continue;
                }

                _expander.Define(pair.Key, pair.Value ?? string.Empty, "<options>", 1);
            }
        }

        public DtsPreprocessResult Run(string text, string? sourceFilePath)
        {
            string? canonicalPath = null;
            if (sourceFilePath is not null)
            {
                canonicalPath = TryGetFullPath(sourceFilePath);
                if (canonicalPath is null)
                {
                    AddDiagnostic(sourceFilePath, 1, 1, DtsPreprocessSeverity.Fatal, "the source file path is not valid");
                    return CreateResult();
                }
            }

            _rootFile = canonicalPath ?? "<input>";
            if (text.Length > _maxFileCharacters)
            {
                AddDiagnostic(_rootFile, 1, 1, DtsPreprocessSeverity.Fatal, $"the input exceeds the {_maxFileCharacters} character preprocessing limit");
                return CreateResult();
            }

            var rootDirectory = canonicalPath is not null
                ? Path.GetDirectoryName(canonicalPath)
                : _baseDirectory;
            rootDirectory ??= TryGetFullPath(Directory.GetCurrentDirectory());

            try
            {
                if (canonicalPath is not null)
                {
                    _activeIncludeChain.Add(canonicalPath);
                }

                ProcessFile(text, canonicalPath, rootDirectory, 0);
            }
            catch (Exception ex)
            {
                AddDiagnostic(_rootFile, 1, 1, DtsPreprocessSeverity.Fatal, $"preprocessing failed: {ex.GetType().Name}: {ex.Message}");
            }

            return CreateResult();
        }

        private DtsPreprocessResult CreateResult()
            => new(_output.ToString(), new List<DtsPreprocessDiagnostic>(_diagnostics), new List<string>(_includedFiles));

        private void ProcessFile(string text, string? canonicalPath, string? fileDirectory, int depth)
        {
            if (_aborted)
            {
                return;
            }

            if (depth > _maxIncludeDepth)
            {
                AddDiagnostic(canonicalPath ?? _rootFile, 1, 1, DtsPreprocessSeverity.Error, $"include nesting exceeds the maximum depth of {_maxIncludeDepth}: {DescribeIncludeChain(canonicalPath)}");
                return;
            }

            var file = canonicalPath ?? _rootFile;
            var lines = SplitLogicalLines(text, file);
            var state = new FileState();
            var commentStartLine = 0;
            var lastLine = 1;
            foreach (var logicalLine in lines)
            {
                if (_aborted)
                {
                    break;
                }

                lastLine = logicalLine.Line;
                var wasInComment = state.InBlockComment;
                if (TryGetDirectiveStart(logicalLine.Text, wasInComment, out var hashIndex))
                {
                    state.InBlockComment = false;
                    if (!TryProcessDirective(logicalLine.Text, hashIndex, logicalLine.Line, file, fileDirectory, depth, state))
                    {
                        ProcessTextLine(logicalLine.Text, logicalLine.Line, file, fileDirectory, depth, state);
                    }
                    else
                    {
                        state.InBlockComment = DtsPreprocessText.UpdateBlockCommentState(logicalLine.Text, wasInComment);
                    }
                }
                else
                {
                    ProcessTextLine(logicalLine.Text, logicalLine.Line, file, fileDirectory, depth, state);
                }

                if (!wasInComment && state.InBlockComment)
                {
                    commentStartLine = logicalLine.Line;
                }
                else if (wasInComment && !state.InBlockComment)
                {
                    commentStartLine = 0;
                }
            }

            if (state.InBlockComment)
            {
                AddDiagnostic(file, commentStartLine > 0 ? commentStartLine : lastLine, 1, DtsPreprocessSeverity.Error, "unterminated /* comment");
            }

            while (state.Conditions.Count > 0)
            {
                var frame = state.Conditions.Pop();
                AddDiagnostic(file, frame.Line, 1, DtsPreprocessSeverity.Error, $"unterminated #{frame.Directive}");
            }
        }

        private static bool TryGetDirectiveStart(string line, bool inBlockComment, out int hashIndex)
        {
            hashIndex = -1;
            var index = 0;
            var inComment = inBlockComment;
            while (index < line.Length)
            {
                if (inComment)
                {
                    var close = line.IndexOf("*/", index, StringComparison.Ordinal);
                    if (close < 0)
                    {
                        return false;
                    }

                    index = close + 2;
                    inComment = false;
                    continue;
                }

                var ch = line[index];
                if (ch is ' ' or '\t' or '\r')
                {
                    index++;
                    continue;
                }

                if (ch == '/' && index + 1 < line.Length && line[index + 1] == '*')
                {
                    inComment = true;
                    index += 2;
                    continue;
                }

                if (ch == '/' && index + 1 < line.Length && line[index + 1] == '/')
                {
                    return false;
                }

                if (ch == '#')
                {
                    hashIndex = index;
                    return true;
                }

                return false;
            }

            return false;
        }

        private bool TryProcessDirective(string line, int hashIndex, int lineNumber, string file, string? fileDirectory, int depth, FileState state)
        {
            var index = hashIndex + 1;
            while (index < line.Length && (line[index] == ' ' || line[index] == '\t'))
            {
                index++;
            }

            var nameStart = index;
            while (index < line.Length && (char.IsLetterOrDigit(line[index]) || line[index] == '_'))
            {
                index++;
            }

            var name = line[nameStart..index];
            if (name.Length == 0)
            {
                return true;
            }

            var argument = index < line.Length ? line[index..] : string.Empty;
            switch (name)
            {
                case "define":
                    if (state.Active)
                    {
                        _expander.DefineFromDirective(DtsPreprocessText.StripComments(argument), file, lineNumber);
                    }

                    return true;
                case "undef":
                    if (state.Active)
                    {
                        var macroName = DtsPreprocessText.StripComments(argument).Trim();
                        if (macroName.Length == 0)
                        {
                            AddDiagnostic(file, lineNumber, 1, DtsPreprocessSeverity.Error, "macro name expected after #undef");
                        }
                        else
                        {
                            _expander.Remove(macroName);
                        }
                    }

                    return true;
                case "include":
                    if (state.Active)
                    {
                        ProcessIncludeDirective(DtsPreprocessText.StripComments(argument), lineNumber, file, fileDirectory, depth);
                    }

                    return true;
                case "if":
                case "ifdef":
                case "ifndef":
                    {
                        var parentActive = state.Active;
                        var condition = false;
                        if (parentActive)
                        {
                            condition = name switch
                            {
                                "ifdef" => IsDefinedIdentifier(argument, lineNumber, file, "#ifdef"),
                                "ifndef" => !IsDefinedIdentifier(argument, lineNumber, file, "#ifndef"),
                                _ => _expander.EvaluateCondition(DtsPreprocessText.StripComments(argument), file, lineNumber)
                            };
                        }

                        state.Conditions.Push(new ConditionFrame(parentActive, condition, name, lineNumber));
                        state.Active = condition;
                        return true;
                    }
                case "elif":
                    {
                        if (!state.Conditions.TryPeek(out var frame))
                        {
                            AddDiagnostic(file, lineNumber, 1, DtsPreprocessSeverity.Error, "#elif without a matching #if");
                            return true;
                        }

                        if (frame.ElseSeen)
                        {
                            AddDiagnostic(file, lineNumber, 1, DtsPreprocessSeverity.Error, "#elif after #else");
                            state.Active = false;
                            return true;
                        }

                        var condition = frame.ParentActive && !frame.AnyTaken
                            && _expander.EvaluateCondition(DtsPreprocessText.StripComments(argument), file, lineNumber);
                        if (condition)
                        {
                            frame.AnyTaken = true;
                        }

                        state.Active = condition;
                        return true;
                    }
                case "else":
                    {
                        if (!state.Conditions.TryPeek(out var frame))
                        {
                            AddDiagnostic(file, lineNumber, 1, DtsPreprocessSeverity.Error, "#else without a matching #if");
                            return true;
                        }

                        if (frame.ElseSeen)
                        {
                            AddDiagnostic(file, lineNumber, 1, DtsPreprocessSeverity.Error, "#else after #else");
                        }

                        frame.ElseSeen = true;
                        state.Active = frame.ParentActive && !frame.AnyTaken;
                        frame.AnyTaken = true;
                        return true;
                    }
                case "endif":
                    {
                        if (!state.Conditions.TryPop(out var frame))
                        {
                            AddDiagnostic(file, lineNumber, 1, DtsPreprocessSeverity.Error, "#endif without a matching #if");
                            return true;
                        }

                        state.Active = frame.ParentActive;
                        return true;
                    }
                case "error":
                    if (state.Active)
                    {
                        var message = DtsPreprocessText.StripComments(argument).Trim();
                        AddDiagnostic(file, lineNumber, 1, DtsPreprocessSeverity.Error, message.Length == 0 ? "#error" : message);
                    }

                    return true;
                case "warning":
                    if (state.Active)
                    {
                        var message = DtsPreprocessText.StripComments(argument).Trim();
                        AddDiagnostic(file, lineNumber, 1, DtsPreprocessSeverity.Warning, message.Length == 0 ? "#warning" : message);
                    }

                    return true;
                case "pragma":
                    if (state.Active)
                    {
                        ProcessPragma(DtsPreprocessText.StripComments(argument));
                    }

                    return true;
                case "line":
                    // Line markers carry no DTS meaning; consuming them keeps them out of the parsed text.
                    return true;
                default:
                    return false;
            }
        }

        private bool IsDefinedIdentifier(string argument, int lineNumber, string file, string directive)
        {
            var identifier = ReadSingleIdentifier(argument, lineNumber, file, directive);
            return identifier is not null && _expander.IsDefined(identifier);
        }

        private string? ReadSingleIdentifier(string argument, int lineNumber, string file, string directive)
        {
            var text = DtsPreprocessText.StripComments(argument).Trim();
            if (text.Length == 0)
            {
                AddDiagnostic(file, lineNumber, 1, DtsPreprocessSeverity.Error, $"{directive} requires a macro name");
                return null;
            }

            var end = 0;
            while (end < text.Length && DtsPreprocessText.IsIdentifierPart(text[end], cIdentifiers: false))
            {
                end++;
            }

            if (end == 0 || !DtsPreprocessText.IsIdentifierStart(text[0]))
            {
                AddDiagnostic(file, lineNumber, 1, DtsPreprocessSeverity.Error, $"{directive} requires a macro name");
                return null;
            }

            if (text[end..].Trim().Length > 0)
            {
                AddDiagnostic(file, lineNumber, 1, DtsPreprocessSeverity.Warning, $"extra tokens after the macro name in {directive} were ignored");
            }

            return text[..end];
        }

        private void ProcessPragma(string argument)
        {
            var text = argument.Trim();
            var end = 0;
            while (end < text.Length && !DtsPreprocessText.IsWhitespace(text[end]))
            {
                end++;
            }

            if (!string.Equals(text[..end], "once", StringComparison.Ordinal))
            {
                return;
            }

            var currentFile = _activeIncludeChain.Count > 0 ? _activeIncludeChain[^1] : null;
            if (currentFile is not null)
            {
                _onceFiles.Add(currentFile);
            }
        }

        private void ProcessIncludeDirective(string argument, int lineNumber, string file, string? fileDirectory, int depth)
        {
            var expanded = _expander.ExpandDirectiveArgument(argument, file, lineNumber);
            if (!TryReadIncludeOperand(expanded, out var operand, out var quoted))
            {
                AddDiagnostic(file, lineNumber, 1, DtsPreprocessSeverity.Error, "#include expects a quoted file name or an angle-bracketed file name");
                return;
            }

            var resolved = ResolveIncludePath(operand, quoted, fileDirectory, out var tried);
            if (resolved is null)
            {
                AddDiagnostic(file, lineNumber, 1, DtsPreprocessSeverity.Error, $"cannot find include file '{operand}'; tried: {string.Join(", ", tried)}");
                return;
            }

            ProcessIncludedFile(resolved, depth, file, lineNumber);
        }

        private static bool TryReadIncludeOperand(string text, out string operand, out bool quoted)
        {
            operand = string.Empty;
            quoted = true;
            var trimmed = text.Trim();
            if (trimmed.Length == 0)
            {
                return false;
            }

            if (trimmed[0] == '"')
            {
                var end = 1;
                while (end < trimmed.Length && trimmed[end] != '"')
                {
                    if (trimmed[end] == '\\' && end + 1 < trimmed.Length)
                    {
                        end++;
                    }

                    end++;
                }

                if (end >= trimmed.Length)
                {
                    return false;
                }

                operand = trimmed[1..end];
                quoted = true;
                return operand.Length > 0;
            }

            if (trimmed[0] == '<')
            {
                var end = trimmed.IndexOf('>', 1);
                if (end < 0)
                {
                    return false;
                }

                operand = trimmed[1..end];
                quoted = false;
                return operand.Length > 0;
            }

            var separator = trimmed.IndexOfAny([' ', '\t']);
            operand = separator < 0 ? trimmed : trimmed[..separator];
            quoted = true;
            return operand.Length > 0;
        }

        private string? ResolveIncludePath(string operand, bool quoted, string? currentDirectory, out List<string> tried)
        {
            tried = new List<string>();
            var candidates = new List<string>();
            if (Path.IsPathRooted(operand))
            {
                candidates.Add(operand);
            }
            else if (quoted)
            {
                if (!string.IsNullOrEmpty(currentDirectory))
                {
                    candidates.Add(Path.Combine(currentDirectory, operand));
                }

                foreach (var directory in _includeDirectories)
                {
                    candidates.Add(Path.Combine(directory, operand));
                }
            }
            else
            {
                foreach (var directory in _includeDirectories)
                {
                    candidates.Add(Path.Combine(directory, operand));
                }

                if (!string.IsNullOrEmpty(currentDirectory))
                {
                    candidates.Add(Path.Combine(currentDirectory, operand));
                }
            }

            var seen = new HashSet<string>(StringComparer.OrdinalIgnoreCase);
            foreach (var candidate in candidates)
            {
                var fullPath = TryGetFullPath(candidate);
                if (fullPath is null || !seen.Add(fullPath))
                {
                    continue;
                }

                tried.Add(fullPath);
                if (File.Exists(fullPath))
                {
                    return fullPath;
                }
            }

            return null;
        }

        private void ProcessIncludedFile(string fullPath, int parentDepth, string includedFromFile, int includedFromLine)
        {
            if (_aborted)
            {
                return;
            }

            if (_onceFiles.Contains(fullPath))
            {
                return;
            }

            var depth = parentDepth + 1;
            if (depth > _maxIncludeDepth)
            {
                AddDiagnostic(includedFromFile, includedFromLine, 1, DtsPreprocessSeverity.Error, $"include nesting exceeds the maximum depth of {_maxIncludeDepth}: {DescribeIncludeChain(fullPath)}");
                return;
            }

            if (_activeIncludeChain.Exists(active => string.Equals(active, fullPath, StringComparison.OrdinalIgnoreCase)))
            {
                AddDiagnostic(includedFromFile, includedFromLine, 1, DtsPreprocessSeverity.Error, $"circular include detected: {DescribeIncludeChain(fullPath)}");
                return;
            }

            if (_includeCount >= _maxIncludeCount)
            {
                AddDiagnostic(includedFromFile, includedFromLine, 1, DtsPreprocessSeverity.Fatal, $"include count exceeds the maximum of {_maxIncludeCount}");
                return;
            }

            string text;
            try
            {
                var byteLimit = (long)_maxFileCharacters * 4;
                if (new FileInfo(fullPath).Length > byteLimit)
                {
                    AddDiagnostic(includedFromFile, includedFromLine, 1, DtsPreprocessSeverity.Error, $"included file '{fullPath}' exceeds the {byteLimit} byte preprocessing limit");
                    return;
                }

                text = File.ReadAllText(fullPath);
            }
            catch (Exception ex) when (ex is IOException or UnauthorizedAccessException or NotSupportedException or ArgumentException)
            {
                AddDiagnostic(includedFromFile, includedFromLine, 1, DtsPreprocessSeverity.Error, $"cannot read include file '{fullPath}': {ex.Message}");
                return;
            }

            _includeCount++;
            _includedFiles.Add(fullPath);
            _activeIncludeChain.Add(fullPath);
            try
            {
                ProcessFile(text, fullPath, Path.GetDirectoryName(fullPath), depth);
            }
            finally
            {
                _activeIncludeChain.RemoveAt(_activeIncludeChain.Count - 1);
            }
        }

        private string DescribeIncludeChain(string? next)
        {
            var chain = new StringBuilder();
            foreach (var entry in _activeIncludeChain)
            {
                if (chain.Length > 0)
                {
                    chain.Append(" -> ");
                }

                chain.Append(entry);
            }

            if (next is not null)
            {
                if (chain.Length > 0)
                {
                    chain.Append(" -> ");
                }

                chain.Append(next);
            }

            return chain.ToString();
        }

        private void ProcessTextLine(string line, int lineNumber, string file, string? fileDirectory, int depth, FileState state)
        {
            if (_aborted)
            {
                return;
            }

            var startInComment = state.InBlockComment;
            var expanded = _expander.Expand(line, startInComment, file, lineNumber, out var endInComment);
            state.InBlockComment = endInComment;
            if (!state.Active)
            {
                return;
            }

            if (expanded.IndexOf("/include/", StringComparison.Ordinal) < 0)
            {
                AppendOutputLine(expanded);
                return;
            }

            var matches = FindDtcIncludes(expanded, startInComment, file, lineNumber);
            if (matches.Count == 0)
            {
                AppendOutputLine(expanded);
                return;
            }

            var cursor = 0;
            foreach (var match in matches)
            {
                if (match.Start < cursor)
                {
                    continue;
                }

                var prefix = expanded[cursor..match.Start];
                if (prefix.Trim().Length > 0)
                {
                    AppendOutputLine(prefix);
                }

                var resolved = ResolveIncludePath(match.Operand, match.Quoted, fileDirectory, out var tried);
                if (resolved is null)
                {
                    AddDiagnostic(file, lineNumber, 1, DtsPreprocessSeverity.Error, $"cannot find include file '{match.Operand}'; tried: {string.Join(", ", tried)}");
                }
                else
                {
                    ProcessIncludedFile(resolved, depth, file, lineNumber);
                }

                cursor = match.End;
            }

            if (cursor < expanded.Length)
            {
                var tail = expanded[cursor..];
                if (tail.Trim().Length > 0)
                {
                    AppendOutputLine(tail);
                }
            }
        }

        private List<DtcIncludeMatch> FindDtcIncludes(string text, bool startInComment, string file, int lineNumber)
        {
            var matches = new List<DtcIncludeMatch>();
            var index = 0;
            var inComment = startInComment;
            while (index < text.Length)
            {
                if (inComment)
                {
                    var close = text.IndexOf("*/", index, StringComparison.Ordinal);
                    if (close < 0)
                    {
                        break;
                    }

                    index = close + 2;
                    inComment = false;
                    continue;
                }

                var ch = text[index];
                if (ch is '"' or '\'')
                {
                    index = DtsPreprocessText.SkipQuoted(text, index, ch);
                    continue;
                }

                if (ch == '/' && index + 1 < text.Length && text[index + 1] == '*')
                {
                    inComment = true;
                    index += 2;
                    continue;
                }

                if (ch == '/' && index + 1 < text.Length && text[index + 1] == '/')
                {
                    break;
                }

                if (ch == '/' && index + 9 <= text.Length
                    && string.CompareOrdinal(text, index, "/include/", 0, 9) == 0
                    && (index == 0 || !DtsPreprocessText.IsIdentifierPart(text[index - 1], cIdentifiers: false)))
                {
                    if (TryReadDtcIncludeOperand(text, index + 9, out var operand, out var quoted, out var end))
                    {
                        var after = end;
                        while (after < text.Length && (text[after] == ' ' || text[after] == '\t'))
                        {
                            after++;
                        }

                        if (after < text.Length && text[after] == ';')
                        {
                            after++;
                        }

                        matches.Add(new DtcIncludeMatch(index, after, operand, quoted));
                        index = after;
                        continue;
                    }

                    AddDiagnostic(file, lineNumber, 1, DtsPreprocessSeverity.Error, "malformed /include/ directive: expected a quoted file name");
                    index += 9;
                    continue;
                }

                index++;
            }

            return matches;
        }

        private static bool TryReadDtcIncludeOperand(string text, int start, out string operand, out bool quoted, out int end)
        {
            operand = string.Empty;
            quoted = true;
            end = start;
            var index = start;
            while (index < text.Length && (text[index] == ' ' || text[index] == '\t'))
            {
                index++;
            }

            if (index >= text.Length)
            {
                return false;
            }

            if (text[index] == '"')
            {
                var close = DtsPreprocessText.SkipQuoted(text, index, '"');
                if (close <= index + 1 || close > text.Length || text[close - 1] != '"')
                {
                    return false;
                }

                operand = text[(index + 1)..(close - 1)];
                quoted = true;
                end = close;
                return operand.Length > 0;
            }

            if (text[index] == '<')
            {
                var close = text.IndexOf('>', index + 1);
                if (close < 0)
                {
                    return false;
                }

                operand = text[(index + 1)..close];
                quoted = false;
                end = close + 1;
                return operand.Length > 0;
            }

            return false;
        }

        private void AppendOutputLine(string line)
        {
            if (_aborted)
            {
                return;
            }

            if (line.Length > 0 && line[^1] == '\r')
            {
                line = line[..^1];
            }

            _output.Append(line);
            _output.Append('\n');
            _outputLength += line.Length + 1;
            if (_outputLength > _maxTotalCharacters)
            {
                AddDiagnostic(_rootFile, 1, 1, DtsPreprocessSeverity.Fatal, $"the expanded output exceeds the {_maxTotalCharacters} character preprocessing limit");
            }
        }

        private List<LogicalLine> SplitLogicalLines(string text, string file)
        {
            var result = new List<LogicalLine>();
            var physicalLines = text.Split('\n');
            var index = 0;
            while (index < physicalLines.Length)
            {
                var startLine = index + 1;
                var builder = new StringBuilder();
                builder.Append(TrimCarriageReturn(physicalLines[index]));
                while (true)
                {
                    var current = builder.ToString();
                    var end = current.Length;
                    while (end > 0 && (current[end - 1] == ' ' || current[end - 1] == '\t'))
                    {
                        end--;
                    }

                    if (end == 0 || current[end - 1] != '\\')
                    {
                        break;
                    }

                    builder.Length = end - 1;
                    index++;
                    if (index >= physicalLines.Length)
                    {
                        AddDiagnostic(file, startLine, 1, DtsPreprocessSeverity.Warning, "a backslash at the end of the file is not a line continuation");
                        break;
                    }

                    builder.Append(TrimCarriageReturn(physicalLines[index]));
                }

                if (index == physicalLines.Length - 1 && builder.Length == 0 && text.EndsWith('\n'))
                {
                    index++;
                    break;
                }

                result.Add(new LogicalLine(builder.ToString(), startLine));
                index++;
            }

            return result;
        }

        private static string TrimCarriageReturn(string line)
            => line.Length > 0 && line[^1] == '\r' ? line[..^1] : line;

        private void AddDiagnostic(string file, int line, int column, DtsPreprocessSeverity severity, string message)
        {
            if (_diagnosticsLimited)
            {
                return;
            }

            if (_diagnostics.Count >= MaxDiagnostics)
            {
                _diagnosticsLimited = true;
                _diagnostics.Add(new DtsPreprocessDiagnostic(file, Math.Max(1, line), Math.Max(1, column), DtsPreprocessSeverity.Fatal, "too many preprocessing diagnostics; further messages were suppressed"));
                _aborted = true;
                return;
            }

            _diagnostics.Add(new DtsPreprocessDiagnostic(file, Math.Max(1, line), Math.Max(1, column), severity, message));
            if (severity == DtsPreprocessSeverity.Fatal)
            {
                _aborted = true;
            }
        }

        private readonly record struct LogicalLine(string Text, int Line);

        private readonly record struct DtcIncludeMatch(int Start, int End, string Operand, bool Quoted);

        private sealed class ConditionFrame
        {
            public ConditionFrame(bool parentActive, bool anyTaken, string directive, int line)
            {
                ParentActive = parentActive;
                AnyTaken = anyTaken;
                Directive = directive;
                Line = line;
            }

            public bool ParentActive { get; }

            public bool AnyTaken { get; set; }

            public bool ElseSeen { get; set; }

            public string Directive { get; }

            public int Line { get; }
        }

        private sealed class FileState
        {
            public bool Active { get; set; } = true;

            public Stack<ConditionFrame> Conditions { get; } = new();

            public bool InBlockComment { get; set; }
        }
    }
}