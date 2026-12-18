using System.Buffers.Binary;
using System.Text;
using System.Text.RegularExpressions;

namespace UotanStudio.FileSystem.Metadata;

/// <summary>
/// Shared file-contexts lookup engine. It parses text and compiled binary <c>file_contexts</c> files, applies
/// stem filtering, type-prefix checks, exact-before-regex ordering and last-match-wins lookup, and distinguishes
/// <c>ENOENT</c> from <c>EINVAL</c> in its lookup results.
/// <para>共享 file_contexts 查找引擎。它解析文本与已编译二进制 <c>file_contexts</c>，执行 stem 过滤、类型前缀判定、
/// 精确规则优先与后匹配覆盖，并在查找结果中区分 <c>ENOENT</c> 与 <c>EINVAL</c>。</para>
/// </summary>
internal sealed class SelinuxFileContexts
{
    private const uint CompiledMagic = 0xf97cff8au;
    private const uint MaxCompiledVersion = 5;
    private const long MaxFileBytes = 64L * 1024 * 1024;
    private const int MaxLineLength = 1024 * 1024;
    private const int MaxRuleCount = 1_000_000;
    private static readonly TimeSpan MatchTimeout = TimeSpan.FromSeconds(1);
    private readonly Rule[] rules;
    private readonly Dictionary<string, int> stemIndex;

    private SelinuxFileContexts(Rule[] rules, Dictionary<string, int> stemIndex)
    {
        this.rules = rules;
        this.stemIndex = stemIndex;
    }

    /// <summary>Gets the number of loaded specifications after sorting.
    /// <para>获取排序后已载入的规则数量。</para></summary>
    internal int RuleCount => rules.Length;

    /// <summary>
    /// Loads file contexts from one path, together with its optional <c>.bin</c>, <c>.homedirs</c> and
    /// <c>.local</c> companions.
    /// <para>从一个路径加载 file_contexts，连同其可选的 <c>.bin</c>、<c>.homedirs</c> 与 <c>.local</c> 伴随文件。</para>
    /// </summary>
    /// <param name="path">Base path; a newer or existing <c>path.bin</c> beside it takes precedence.
    /// <para>基础路径；旁边存在且更新或仅存在的 <c>path.bin</c> 优先。</para></param>
    /// <returns>The loaded engine. <para>加载完成的引擎。</para></returns>
    /// <exception cref="FileNotFoundException">Neither the path nor its <c>.bin</c> companion exists.
    /// <para>路径与其 <c>.bin</c> 伴随文件均不存在。</para></exception>
    /// <exception cref="InvalidDataException">A parsed file is malformed or contains an unsupported pattern.
    /// <para>被解析的文件格式错误或含有不支持的模式。</para></exception>
    internal static SelinuxFileContexts Open(string path)
    {
        ArgumentNullException.ThrowIfNull(path);
        return Open([path], null);
    }

    /// <summary>
    /// Loads file contexts from one path with explicit load options.
    /// <para>使用显式加载选项从一个路径加载 file_contexts。</para>
    /// </summary>
    /// <param name="path">Base path; a newer or existing <c>path.bin</c> beside it takes precedence.
    /// <para>基础路径；旁边存在且更新或仅存在的 <c>path.bin</c> 优先。</para></param>
    /// <param name="options">Load options, or <see langword="null"/> for defaults.
    /// <para>加载选项；为 <see langword="null"/> 时采用默认值。</para></param>
    /// <returns>The loaded engine. <para>加载完成的引擎。</para></returns>
    /// <exception cref="FileNotFoundException">The path and its <c>.bin</c> companion do not exist.
    /// <para>路径与其 <c>.bin</c> 伴随文件均不存在。</para></exception>
    /// <exception cref="InvalidDataException">A parsed file is malformed, or validation rejected a duplicate or unsupported pattern.
    /// <para>被解析文件格式错误，或校验拒绝了重复/不支持的模式。</para></exception>
    internal static SelinuxFileContexts Open(string path, SelinuxFileContextsOptions? options)
    {
        ArgumentNullException.ThrowIfNull(path);
        return Open([path], options);
    }

    /// <summary>
    /// Loads file contexts from multiple paths in load order; later files win for both exact and regular rules.
    /// <para>按加载顺序加载多个路径的 file_contexts；后加载文件的精确规则与正则规则都优先。</para>
    /// </summary>
    /// <param name="paths">Base paths in load order. <para>按加载顺序排列的基础路径。</para></param>
    /// <returns>The loaded engine. <para>加载完成的引擎。</para></returns>
    /// <exception cref="ArgumentException">The list is empty or contains a null or blank path.
    /// <para>列表为空或包含 null/空白路径。</para></exception>
    /// <exception cref="FileNotFoundException">A main path and its <c>.bin</c> companion do not exist.
    /// <para>某个主路径与其 <c>.bin</c> 伴随文件均不存在。</para></exception>
    /// <exception cref="InvalidDataException">A parsed file is malformed, or validation rejected a duplicate or unsupported pattern.
    /// <para>被解析文件格式错误，或校验拒绝了重复/不支持的模式。</para></exception>
    internal static SelinuxFileContexts Open(IReadOnlyList<string> paths)
    {
        return Open(paths, null);
    }

    /// <summary>
    /// Loads file contexts from multiple paths with explicit load options.
    /// <para>使用显式加载选项从多个路径加载 file_contexts。</para>
    /// </summary>
    /// <param name="paths">Base paths in load order. <para>按加载顺序排列的基础路径。</para></param>
    /// <param name="options">Load options, or <see langword="null"/> for defaults.
    /// <para>加载选项；为 <see langword="null"/> 时采用默认值。</para></param>
    /// <returns>The loaded engine. <para>加载完成的引擎。</para></returns>
    /// <exception cref="ArgumentException">The list is empty or contains a null or blank path.
    /// <para>列表为空或包含 null/空白路径。</para></exception>
    /// <exception cref="FileNotFoundException">A main path and its <c>.bin</c> companion do not exist.
    /// <para>某个主路径与其 <c>.bin</c> 伴随文件均不存在。</para></exception>
    /// <exception cref="InvalidDataException">A parsed file is malformed, or validation rejected a duplicate or unsupported pattern.
    /// <para>被解析文件格式错误，或校验拒绝了重复/不支持的模式。</para></exception>
    internal static SelinuxFileContexts Open(IReadOnlyList<string> paths, SelinuxFileContextsOptions? options)
    {
        ArgumentNullException.ThrowIfNull(paths);
        if (paths.Count == 0)
        {
            throw new ArgumentException("At least one file contexts path is required.", nameof(paths));
        }
        options ??= new SelinuxFileContextsOptions();
        var loader = new Loader(options);
        foreach (var path in paths)
        {
            if (string.IsNullOrWhiteSpace(path))
            {
                throw new ArgumentException("File contexts paths must be non-empty.", nameof(paths));
            }
            loader.ProcessFile(path, suffix: null, required: true);
            if (options.Validate)
            {
                loader.CheckDuplicates(path);
            }
        }
        if (!options.BaseOnly)
        {
            loader.ProcessFile(paths[0], "homedirs", required: false);
            loader.ProcessFile(paths[0], "local", required: false);
        }
        return loader.Build();
    }

    /// <summary>
    /// Looks up a path and mode, distinguishing an explicit <c>&lt;&lt;none&gt;&gt;</c> exclusion from a plain miss.
    /// <para>按路径与模式查找，并把显式 <c>&lt;&lt;none&gt;&gt;</c> 排除与普通未命中区分开。</para>
    /// </summary>
    /// <param name="path">Full path; encoded as UTF-8 bytes before matching.
    /// <para>完整路径；匹配前按 UTF-8 字节处理。</para></param>
    /// <param name="mode">POSIX mode bits or zero; only <c>S_IFMT</c> bits are compared.
    /// <para>POSIX 模式位或零；仅比较 <c>S_IFMT</c> 位。</para></param>
    /// <returns>The lookup result. <para>查找结果。</para></returns>
    internal SelinuxLookupResult Lookup(string path, int mode)
    {
        if (path is null)
        {
            return SelinuxLookupResult.InvalidKey();
        }
        return Lookup(Encoding.UTF8.GetBytes(path), mode);
    }

    /// <summary>
    /// Looks up a raw path byte sequence and mode against the byte subject directly.
    /// <para>按原始路径字节序列与模式查找，直接匹配字节主体。</para>
    /// </summary>
    /// <param name="path">Raw path bytes. <para>原始路径字节。</para></param>
    /// <param name="mode">POSIX mode bits or zero. <para>POSIX 模式位或零。</para></param>
    /// <returns>The lookup result. <para>查找结果。</para></returns>
    internal SelinuxLookupResult Lookup(ReadOnlySpan<byte> path, int mode)
    {
        var normalized = NormalizeKey(path);
        if (normalized is null)
        {
            return SelinuxLookupResult.InvalidKey();
        }
        var key = Encoding.Latin1.GetString(normalized);
        var fileStem = FindFileStem(normalized);
        var requestedMode = mode & 0xF000;
        for (var index = rules.Length - 1; index >= 0; index--)
        {
            var rule = rules[index];
            if (rule.StemId != -1 && rule.StemId != fileStem)
            {
                continue;
            }
            if (requestedMode != 0 && rule.Mode != 0 && rule.Mode != requestedMode)
            {
                continue;
            }
            var pattern = rule.Pattern;
            if (pattern is null)
            {
                return SelinuxLookupResult.Error(rule.CompileError ?? "Invalid regex.", SelinuxLookupResult.Einval);
            }
            bool matched;
            try
            {
                matched = pattern.IsMatch(key);
            }
            catch (RegexMatchTimeoutException error)
            {
                return SelinuxLookupResult.Error(error.Message);
            }
            if (!matched)
            {
                continue;
            }
            if (string.Equals(rule.Context, "<<none>>", StringComparison.Ordinal))
            {
                return SelinuxLookupResult.Excluded();
            }
            return SelinuxLookupResult.Found(rule.Context);
        }
        return SelinuxLookupResult.NoMatch();
    }

    /// <summary>
    /// Detailed lookup for callers that need the <c>&lt;&lt;none&gt;&gt;</c> distinction; the label is non-empty only
    /// for <see cref="SelinuxLookupStatus.Found"/>.
    /// <para>需要区分 <c>&lt;&lt;none&gt;&gt;</c> 的调用方使用的详细查找；仅 <see cref="SelinuxLookupStatus.Found"/>
    /// 时标签非空。</para>
    /// </summary>
    /// <param name="path">Full path. <para>完整路径。</para></param>
    /// <param name="mode">POSIX mode bits or zero. <para>POSIX 模式位或零。</para></param>
    /// <param name="label">Found label, or the empty string when no label is assigned.
    /// <para>命中的标签；未分配标签时为空字符串。</para></param>
    /// <returns>The detailed lookup result. <para>详细查找结果。</para></returns>
    internal SelinuxLookupResult LookupDetailed(string path, ushort mode, out string label)
    {
        var result = Lookup(path, (int)mode);
        label = result.Label ?? string.Empty;
        return result;
    }

    /// <summary>Looks up a path with a POSIX mode and returns whether a label was assigned.
    /// <para>按路径与 POSIX 模式查找，返回是否分配了标签。</para></summary>
    /// <param name="path">Full path. <para>完整路径。</para></param>
    /// <param name="mode">POSIX mode bits or zero. <para>POSIX 模式位或零。</para></param>
    /// <param name="label">Found label when the method returns <see langword="true"/>; otherwise empty.
    /// <para>返回 <see langword="true"/> 时为命中的标签；否则为空字符串。</para></param>
    /// <returns><see langword="true"/> only when a rule produced a context.
    /// <para>仅当某条规则产生了上下文时为 <see langword="true"/>。</para></returns>
    internal bool TryLookup(string path, ushort mode, out string label)
    {
        return TryLookup(path, (int)mode, out label);
    }

    /// <summary>Looks up a path with an integer mode and returns whether a label was assigned.
    /// <para>按路径与整数模式查找，返回是否分配了标签。</para></summary>
    /// <param name="path">Full path. <para>完整路径。</para></param>
    /// <param name="mode">POSIX mode bits or zero. <para>POSIX 模式位或零。</para></param>
    /// <param name="label">Found label when the method returns <see langword="true"/>; otherwise empty.
    /// <para>返回 <see langword="true"/> 时为命中的标签；否则为空字符串。</para></param>
    /// <returns><see langword="true"/> only when a rule produced a context.
    /// <para>仅当某条规则产生了上下文时为 <see langword="true"/>。</para></returns>
    internal bool TryLookup(string path, int mode, out string label)
    {
        var result = Lookup(path, mode);
        label = result.Label ?? string.Empty;
        return result.IsFound;
    }

    private static byte[]? NormalizeKey(ReadOnlySpan<byte> key)
    {
        if (key.Length == 0)
        {
            return null;
        }
        var buffer = new byte[key.Length];
        var length = 0;
        foreach (var value in key)
        {
            if (value == (byte)'/' && length > 0 && buffer[length - 1] == (byte)'/')
            {
                continue;
            }
            buffer[length++] = value;
        }
        if (length > 1 && buffer[length - 1] == (byte)'/')
        {
            length--;
        }
        return buffer[..length];
    }

    private int FindFileStem(ReadOnlySpan<byte> key)
    {
        if (key.Length <= 1)
        {
            return -1;
        }
        var slash = key[1..].IndexOf((byte)'/');
        if (slash < 0)
        {
            return -1;
        }
        var stem = Encoding.Latin1.GetString(key[..(slash + 1)]);
        return stemIndex.TryGetValue(stem, out var id) ? id : -1;
    }

    private sealed class Rule
    {
        internal required string RegexText { get; init; }
        internal required string Context { get; init; }
        internal required int Mode { get; set; }
        internal required int StemId { get; init; }
        internal required bool HasMetaChars { get; set; }
        internal required string SourcePath { get; init; }
        internal required int LineNumber { get; init; }
        internal Regex? Pattern { get; set; }
        internal string? CompileError { get; set; }
    }

    private sealed class Loader
    {
        private readonly SelinuxFileContextsOptions options;
        private readonly List<Rule> rules = [];
        private readonly Dictionary<string, int> stemIndex = new(StringComparer.Ordinal);

        internal Loader(SelinuxFileContextsOptions options)
        {
            this.options = options;
        }

        internal void ProcessFile(string path, string? suffix, bool required)
        {
            Exception? firstError = null;
            for (var pass = 0; pass < 2; pass++)
            {
                var selected = SelectCandidate(path, suffix, oldest: pass > 0);
                if (selected is null)
                {
                    if (pass == 0)
                    {
                        if (required)
                        {
                            throw new FileNotFoundException($"File contexts file was not found: {PrimaryName(path, suffix)}.", PrimaryName(path, suffix));
                        }
                        return;
                    }
                    throw new InvalidDataException($"File contexts file disappeared while loading: {PrimaryName(path, suffix)}.", firstError);
                }
                try
                {
                    var bytes = ReadBounded(selected);
                    var binary = bytes.Length >= sizeof(uint) && BinaryPrimitives.ReadUInt32LittleEndian(bytes.AsSpan(0, sizeof(uint))) == CompiledMagic;
                    if (binary)
                    {
                        LoadBinary(bytes, selected);
                    }
                    else
                    {
                        LoadText(bytes, selected);
                    }
                    return;
                }
                catch (Exception error) when (error is InvalidDataException or IOException or UnauthorizedAccessException)
                {
                    if (pass == 0)
                    {
                        firstError = error;
                        continue;
                    }
                    throw new InvalidDataException($"Failed to load file contexts from {selected}: {error.Message}", error);
                }
            }
        }

        internal void CheckDuplicates(string path)
        {
            var modesByRegex = new Dictionary<string, List<int>>(StringComparer.Ordinal);
            foreach (var rule in rules)
            {
                if (!modesByRegex.TryGetValue(rule.RegexText, out var modes))
                {
                    modes = [];
                    modesByRegex.Add(rule.RegexText, modes);
                }
                foreach (var existing in modes)
                {
                    if (existing == 0 || rule.Mode == 0 || existing == rule.Mode)
                    {
                        throw new InvalidDataException($"{path}: Multiple specifications for {rule.RegexText} (line {rule.LineNumber}).");
                    }
                }
                modes.Add(rule.Mode);
            }
        }

        internal SelinuxFileContexts Build()
        {
            var count = rules.Count;
            var sorted = new Rule[count];
            var front = 0;
            var back = count - 1;
            foreach (var rule in rules)
            {
                if (rule.HasMetaChars)
                {
                    sorted[front++] = rule;
                }
                else
                {
                    sorted[back--] = rule;
                }
            }
            Array.Reverse(sorted, front, count - front);
            var cache = new Dictionary<string, CompileOutcome>(StringComparer.Ordinal);
            foreach (var rule in sorted)
            {
                if (!cache.TryGetValue(rule.RegexText, out var outcome))
                {
                    outcome = TryCompile(rule.RegexText);
                    cache.Add(rule.RegexText, outcome);
                }
                if (outcome.Pattern is not null)
                {
                    rule.Pattern = outcome.Pattern;
                    continue;
                }
                var location = rule.LineNumber > 0 ? $"line {rule.LineNumber}" : "binary entry";
                var message = $"{rule.SourcePath}: {location} has invalid regex {rule.RegexText}: {outcome.Error}";
                if (options.Validate)
                {
                    throw new InvalidDataException(message);
                }
                rule.CompileError = message;
            }
            return new SelinuxFileContexts(sorted, stemIndex);
        }

        private static CompileOutcome TryCompile(string regexText)
        {
            try
            {
                return new CompileOutcome(CompilePattern(regexText), null);
            }
            catch (Exception error) when (error is SelinuxRegexTranslationException or ArgumentException)
            {
                return new CompileOutcome(null, error.Message);
            }
        }

        private readonly record struct CompileOutcome(Regex? Pattern, string? Error);

        private static Regex CompilePattern(string regexText)
        {
            var translated = SelinuxRegexTranslator.TranslateAnchored(regexText);
            var options = RegexOptions.CultureInvariant;
            try
            {
                return new Regex(translated, options | RegexOptions.NonBacktracking, MatchTimeout);
            }
            catch (NotSupportedException)
            {
                return new Regex(translated, options, MatchTimeout);
            }
        }

        private void LoadText(byte[] data, string path)
        {
            var lineNumber = 0;
            var index = 0;
            while (index < data.Length)
            {
                var newline = Array.IndexOf(data, (byte)'\n', index);
                var contentEnd = newline < 0 ? data.Length : newline;
                var length = contentEnd - index;
                if (length > MaxLineLength)
                {
                    throw new InvalidDataException($"{path}: line {lineNumber + 1} exceeds the {MaxLineLength} byte line limit.");
                }
                lineNumber++;
                ProcessTextLine(data.AsSpan(index, length), path, lineNumber);
                if (newline < 0)
                {
                    break;
                }
                index = newline + 1;
            }
        }

        private void ProcessTextLine(ReadOnlySpan<byte> line, string path, int lineNumber)
        {
            var nul = line.IndexOf((byte)0);
            if (nul >= 0)
            {
                line = line[..nul];
            }
            var position = 0;
            while (position < line.Length && IsSpace(line[position]))
            {
                position++;
            }
            if (position >= line.Length || line[position] == (byte)'#')
            {
                return;
            }
            var tokens = new string[3];
            var count = 0;
            while (count < tokens.Length)
            {
                if (position >= line.Length)
                {
                    break;
                }
                while (position < line.Length && IsSpace(line[position]))
                {
                    position++;
                }
                if (position >= line.Length)
                {
                    break;
                }
                var start = position;
                while (position < line.Length && !IsSpace(line[position]))
                {
                    if (line[position] > 0x7F)
                    {
                        throw new InvalidDataException($"{path}: line {lineNumber} error due to: Non-ASCII characters found");
                    }
                    position++;
                }
                tokens[count++] = Encoding.Latin1.GetString(line[start..position]);
            }
            if (count == 0)
            {
                return;
            }
            if (count < 2)
            {
                throw new InvalidDataException($"{path}: line {lineNumber} is missing fields");
            }
            var regex = tokens[0];
            var type = count == 3 ? tokens[1] : null;
            var context = count == 3 ? tokens[2] : tokens[1];
            var stemLength = GetStemFromSpec(regex);
            if (stemLength > 0 && options.Subset is { } subset
                && (subset.Length < stemLength || !regex.AsSpan(0, stemLength).SequenceEqual(subset.AsSpan(0, stemLength))))
            {
                return;
            }
            if (rules.Count >= MaxRuleCount)
            {
                throw new InvalidDataException($"{path}: rule count exceeds the {MaxRuleCount} entry limit.");
            }
            var rule = new Rule
            {
                RegexText = regex,
                Context = context,
                Mode = 0,
                StemId = FindOrAddStemFromSpec(regex),
                HasMetaChars = false,
                SourcePath = path,
                LineNumber = lineNumber,
            };
            rules.Add(rule);
            if (type is not null)
            {
                rule.Mode = ParseMode(type, path, lineNumber);
            }
            rule.HasMetaChars = SpecHasMetaChars(regex);
        }

        private void LoadBinary(byte[] data, string path)
        {
            var reader = new PolicyReader(data);
            var magic = reader.ReadUInt32();
            if (magic != CompiledMagic)
            {
                throw new InvalidDataException($"{path}: invalid compiled file_contexts magic.");
            }
            var version = reader.ReadUInt32();
            if (version > MaxCompiledVersion)
            {
                throw new InvalidDataException($"{path}: compiled file_contexts version {version} is newer than supported version {MaxCompiledVersion}.");
            }
            if (version >= 2)
            {
                var versionLength = reader.ReadUInt32();
                reader.Skip(versionLength);
                if (version >= 5)
                {
                    var architectureLength = reader.ReadUInt32();
                    reader.Skip(architectureLength);
                }
            }
            var stemMapLength = reader.ReadUInt32();
            if (stemMapLength > MaxRuleCount)
            {
                throw new InvalidDataException($"{path}: compiled file_contexts stem map exceeds the {MaxRuleCount} entry limit.");
            }
            var stemMap = new int[stemMapLength];
            for (uint index = 0; index < stemMapLength; index++)
            {
                var stemLength = reader.ReadUInt32();
                if (stemLength == 0 || stemLength == uint.MaxValue)
                {
                    throw new InvalidDataException($"{path}: invalid compiled file_contexts stem length.");
                }
                var stemBytes = reader.ReadBytes(stemLength + 1);
                if (stemBytes[(int)stemLength] != 0)
                {
                    throw new InvalidDataException($"{path}: compiled file_contexts stem is not NUL-terminated.");
                }
                var stem = Encoding.Latin1.GetString(stemBytes[..(int)stemLength]);
                if (!stemIndex.TryGetValue(stem, out var id))
                {
                    id = stemIndex.Count;
                    stemIndex.Add(stem, id);
                }
                stemMap[index] = id;
            }
            var regexCount = reader.ReadUInt32();
            if (regexCount == 0)
            {
                throw new InvalidDataException($"{path}: compiled file_contexts contain no rules.");
            }
            if (regexCount > MaxRuleCount || rules.Count + regexCount > MaxRuleCount)
            {
                throw new InvalidDataException($"{path}: rule count exceeds the {MaxRuleCount} entry limit.");
            }
            for (uint index = 0; index < regexCount; index++)
            {
                var contextLength = reader.ReadUInt32();
                if (contextLength == 0)
                {
                    throw new InvalidDataException($"{path}: empty context entry in compiled file_contexts.");
                }
                var contextBytes = reader.ReadBytes(contextLength);
                if (contextBytes[^1] != 0)
                {
                    throw new InvalidDataException($"{path}: context entry is not NUL-terminated.");
                }
                var context = DecodeCString(contextBytes);
                var regexLength = reader.ReadUInt32();
                if (regexLength == 0)
                {
                    throw new InvalidDataException($"{path}: empty regex entry in compiled file_contexts.");
                }
                var regexBytes = reader.ReadBytes(regexLength);
                if (regexBytes[^1] != 0)
                {
                    throw new InvalidDataException($"{path}: regex entry is not NUL-terminated.");
                }
                var regex = Encoding.Latin1.GetString(CStringBytes(regexBytes));
                var mode = (int)reader.ReadUInt32();
                var stemIdValue = reader.ReadInt32();
                var stemId = stemIdValue < 0 || stemIdValue >= (int)stemMapLength ? -1 : stemMap[stemIdValue];
                var metaChars = reader.ReadUInt32();
                var hasMetaChars = (metaChars & 0xFF) != 0;
                if (version >= 4)
                {
                    _ = reader.ReadUInt32();
                }
                reader.Skip(reader.ReadUInt32());
                rules.Add(new Rule
                {
                    RegexText = regex,
                    Context = context,
                    Mode = mode,
                    StemId = stemId,
                    HasMetaChars = hasMetaChars,
                    SourcePath = path,
                    LineNumber = 0,
                });
            }
        }

        private static int ParseMode(string type, string path, int lineNumber)
        {
            if (type.Length != 2 || type[0] != '-')
            {
                throw new InvalidDataException($"{path}: line {lineNumber} has invalid file type {type}");
            }
            return type[1] switch
            {
                'b' => 0x6000,
                'c' => 0x2000,
                'd' => 0x4000,
                'p' => 0x1000,
                'l' => 0xA000,
                's' => 0xC000,
                '-' => 0x8000,
                _ => throw new InvalidDataException($"{path}: line {lineNumber} has invalid file type {type}"),
            };
        }

        private int FindOrAddStemFromSpec(string regex)
        {
            var stemLength = GetStemFromSpec(regex);
            if (stemLength == 0)
            {
                return -1;
            }
            var stem = regex[..stemLength];
            if (!stemIndex.TryGetValue(stem, out var id))
            {
                id = stemIndex.Count;
                stemIndex.Add(stem, id);
            }
            return id;
        }

        private static int GetStemFromSpec(string regex)
        {
            if (regex.Length <= 1)
            {
                return 0;
            }
            var slash = regex.IndexOf('/', 1);
            if (slash < 0)
            {
                return 0;
            }
            for (var index = 0; index < slash; index++)
            {
                if (".^$?*+|[({".Contains(regex[index], StringComparison.Ordinal))
                {
                    return 0;
                }
            }
            return slash;
        }

        private static bool SpecHasMetaChars(string regex)
        {
            for (var index = 0; index < regex.Length; index++)
            {
                var value = regex[index];
                if (value is '.' or '^' or '$' or '?' or '*' or '+' or '|' or '[' or '(' or '{')
                {
                    return true;
                }
                if (value == '\\')
                {
                    index++;
                }
            }
            return false;
        }

        private static string? SelectCandidate(string path, string? suffix, bool oldest)
        {
            var primary = suffix is null ? path : $"{path}.{suffix}";
            var candidates = new[] { primary, primary + ".bin" };
            string? chosen = null;
            var chosenSeconds = 0L;
            foreach (var candidate in candidates)
            {
                if (!File.Exists(candidate))
                {
                    continue;
                }
                long seconds;
                try
                {
                    seconds = new DateTimeOffset(File.GetLastWriteTimeUtc(candidate)).ToUnixTimeSeconds();
                }
                catch (Exception error) when (error is IOException or UnauthorizedAccessException)
                {
                    continue;
                }
                if (chosen is null || (!oldest && seconds >= chosenSeconds) || (oldest && seconds < chosenSeconds))
                {
                    chosen = candidate;
                    chosenSeconds = seconds;
                }
            }
            return chosen;
        }

        private static byte[] ReadBounded(string path)
        {
            var info = new FileInfo(path);
            if (!info.Exists)
            {
                throw new FileNotFoundException($"File contexts file was not found: {path}.", path);
            }
            if (info.Length > MaxFileBytes)
            {
                throw new InvalidDataException($"File contexts file {path} exceeds the {MaxFileBytes} byte limit.");
            }
            var bytes = File.ReadAllBytes(path);
            if (bytes.Length > MaxFileBytes)
            {
                throw new InvalidDataException($"File contexts file {path} exceeds the {MaxFileBytes} byte limit.");
            }
            return bytes;
        }

        private static string PrimaryName(string path, string? suffix)
        {
            return suffix is null ? path : $"{path}.{suffix}";
        }

        private static bool IsSpace(byte value)
        {
            return value is (byte)' ' or (byte)'\t' or (byte)'\n' or 0x0B or 0x0C or (byte)'\r';
        }

        private static string DecodeCString(ReadOnlySpan<byte> bytes)
        {
            return Encoding.UTF8.GetString(CStringBytes(bytes));
        }

        private static ReadOnlySpan<byte> CStringBytes(ReadOnlySpan<byte> bytes)
        {
            var nul = bytes.IndexOf((byte)0);
            return nul >= 0 ? bytes[..nul] : bytes;
        }
    }

    private ref struct PolicyReader
    {
        private readonly ReadOnlySpan<byte> data;
        private int position;

        internal PolicyReader(byte[] data)
        {
            this.data = data;
            position = 0;
        }

        internal uint ReadUInt32()
        {
            if (position + sizeof(uint) > data.Length)
            {
                throw new InvalidDataException("Compiled file_contexts is truncated.");
            }
            var value = BinaryPrimitives.ReadUInt32LittleEndian(data.Slice(position, sizeof(uint)));
            position += sizeof(uint);
            return value;
        }

        internal int ReadInt32()
        {
            return (int)ReadUInt32();
        }

        internal ReadOnlySpan<byte> ReadBytes(uint length)
        {
            if (length > (uint)(data.Length - position))
            {
                throw new InvalidDataException("Compiled file_contexts is truncated.");
            }
            var result = data.Slice(position, (int)length);
            position += (int)length;
            return result;
        }

        internal void Skip(uint length)
        {
            _ = ReadBytes(length);
        }
    }
}