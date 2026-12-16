using System.Globalization;
using System.Text;

namespace UotanStudio.Firmware.Formats.DeviceTree;

internal enum DtsTokenKind
{
    Whitespace,
    Comment,
    String,
    Character,
    Identifier,
    Number,
    Punctuation
}

internal sealed class DtsToken
{
    public DtsToken(DtsTokenKind kind, string text, HashSet<string>? hideSet)
    {
        Kind = kind;
        Text = text;
        HideSet = hideSet;
    }

    public DtsTokenKind Kind { get; }

    public string Text { get; }

    public HashSet<string>? HideSet { get; }
}

internal sealed class DtsMacroDefinition
{
    private readonly string _body;
    private List<DtsToken>? _dtsBodyTokens;
    private List<DtsToken>? _cBodyTokens;

    public DtsMacroDefinition(string name, bool isFunctionLike, List<string> parameters, bool isVariadic, string body)
    {
        Name = name;
        IsFunctionLike = isFunctionLike;
        Parameters = parameters;
        IsVariadic = isVariadic;
        _body = body;
        ParameterIndex = new Dictionary<string, int>(StringComparer.Ordinal);
        for (var i = 0; i < parameters.Count; i++)
        {
            ParameterIndex[parameters[i]] = i;
        }
    }

    public string Name { get; }

    public bool IsFunctionLike { get; }

    public List<string> Parameters { get; }

    public Dictionary<string, int> ParameterIndex { get; }

    public bool IsVariadic { get; }

    public string Body => _body;

    public List<DtsToken> GetBodyTokens(bool cIdentifiers)
    {
        if (cIdentifiers)
        {
            return _cBodyTokens ??= DtsPreprocessText.TokenizeFragment(_body, cIdentifiers: true);
        }

        return _dtsBodyTokens ??= DtsPreprocessText.TokenizeFragment(_body, cIdentifiers: false);
    }
}

internal static class DtsPreprocessText
{
    public static bool IsIdentifierStart(char ch) => ch == '_' || char.IsLetter(ch);

    public static bool IsIdentifierPart(char ch, bool cIdentifiers)
    {
        if (ch == '_' || char.IsLetterOrDigit(ch))
        {
            return true;
        }

        return !cIdentifiers && (ch == '-' || ch == '@');
    }

    public static bool IsNumberPart(char ch) => char.IsLetterOrDigit(ch) || ch == '_' || ch == '.';

    public static bool IsWhitespace(char ch) => ch is ' ' or '\t' or '\r' or '\n' or '\f' or '\v';

    public static int SkipQuoted(string text, int start, char quote)
    {
        var index = start + 1;
        while (index < text.Length)
        {
            var ch = text[index];
            if (ch == '\\')
            {
                index += 2;
                continue;
            }

            if (ch == quote)
            {
                return index + 1;
            }

            index++;
        }

        return text.Length;
    }

    public static string StripComments(string text)
    {
        var builder = new StringBuilder(text.Length);
        var index = 0;
        while (index < text.Length)
        {
            var ch = text[index];
            if (ch is '"' or '\'')
            {
                var end = SkipQuoted(text, index, ch);
                builder.Append(text, index, end - index);
                index = end;
                continue;
            }

            if (ch == '/' && index + 1 < text.Length && text[index + 1] == '*')
            {
                var close = text.IndexOf("*/", index + 2, StringComparison.Ordinal);
                if (close < 0)
                {
                    break;
                }

                builder.Append(' ');
                index = close + 2;
                continue;
            }

            if (ch == '/' && index + 1 < text.Length && text[index + 1] == '/')
            {
                break;
            }

            builder.Append(ch);
            index++;
        }

        return builder.ToString();
    }

    public static bool UpdateBlockCommentState(string text, bool inBlockComment)
    {
        var state = inBlockComment;
        var index = 0;
        while (index < text.Length)
        {
            if (state)
            {
                var close = text.IndexOf("*/", index, StringComparison.Ordinal);
                if (close < 0)
                {
                    return true;
                }

                index = close + 2;
                state = false;
                continue;
            }

            var ch = text[index];
            if (ch is '"' or '\'')
            {
                index = SkipQuoted(text, index, ch);
                continue;
            }

            if (ch == '/' && index + 1 < text.Length && text[index + 1] == '*')
            {
                state = true;
                index += 2;
                continue;
            }

            if (ch == '/' && index + 1 < text.Length && text[index + 1] == '/')
            {
                return false;
            }

            index++;
        }

        return state;
    }

    public static List<DtsToken> TokenizeFragment(string text, bool cIdentifiers)
    {
        var inBlockComment = false;
        return Tokenize(text, ref inBlockComment, cIdentifiers);
    }

    public static List<DtsToken> Tokenize(string text, ref bool inBlockComment, bool cIdentifiers)
    {
        var tokens = new List<DtsToken>();
        var index = 0;
        while (index < text.Length)
        {
            if (inBlockComment)
            {
                var close = text.IndexOf("*/", index, StringComparison.Ordinal);
                if (close < 0)
                {
                    tokens.Add(new DtsToken(DtsTokenKind.Comment, text[index..], null));
                    index = text.Length;
                    break;
                }

                tokens.Add(new DtsToken(DtsTokenKind.Comment, text[index..(close + 2)], null));
                index = close + 2;
                inBlockComment = false;
                continue;
            }

            var ch = text[index];
            if (ch == '/' && index + 1 < text.Length && text[index + 1] == '*')
            {
                var close = text.IndexOf("*/", index + 2, StringComparison.Ordinal);
                if (close < 0)
                {
                    tokens.Add(new DtsToken(DtsTokenKind.Comment, text[index..], null));
                    inBlockComment = true;
                    index = text.Length;
                    break;
                }

                tokens.Add(new DtsToken(DtsTokenKind.Comment, text[index..(close + 2)], null));
                index = close + 2;
                continue;
            }

            if (ch == '/' && index + 1 < text.Length && text[index + 1] == '/')
            {
                tokens.Add(new DtsToken(DtsTokenKind.Comment, text[index..], null));
                index = text.Length;
                break;
            }

            if (ch == '"')
            {
                var end = SkipQuoted(text, index, '"');
                tokens.Add(new DtsToken(DtsTokenKind.String, text[index..end], null));
                index = end;
                continue;
            }

            if (ch == '\'')
            {
                var end = SkipQuoted(text, index, '\'');
                tokens.Add(new DtsToken(DtsTokenKind.Character, text[index..end], null));
                index = end;
                continue;
            }

            if (IsWhitespace(ch))
            {
                var start = index;
                while (index < text.Length && IsWhitespace(text[index]))
                {
                    index++;
                }

                tokens.Add(new DtsToken(DtsTokenKind.Whitespace, text[start..index], null));
                continue;
            }

            if (IsIdentifierStart(ch))
            {
                var start = index;
                index++;
                while (index < text.Length && IsIdentifierPart(text[index], cIdentifiers))
                {
                    index++;
                }

                tokens.Add(new DtsToken(DtsTokenKind.Identifier, text[start..index], null));
                continue;
            }

            if (char.IsDigit(ch))
            {
                var start = index;
                index++;
                while (index < text.Length && IsNumberPart(text[index]))
                {
                    index++;
                }

                tokens.Add(new DtsToken(DtsTokenKind.Number, text[start..index], null));
                continue;
            }

            if (index + 1 < text.Length)
            {
                var pair = text.Substring(index, 2);
                if (pair is "<<" or ">>" or "<=" or ">=" or "==" or "!=" or "&&" or "||" or "##")
                {
                    tokens.Add(new DtsToken(DtsTokenKind.Punctuation, pair, null));
                    index += 2;
                    continue;
                }
            }

            tokens.Add(new DtsToken(DtsTokenKind.Punctuation, ch.ToString(), null));
            index++;
        }

        return tokens;
    }

    public static string Concat(List<DtsToken> tokens)
    {
        var builder = new StringBuilder();
        foreach (var token in tokens)
        {
            builder.Append(token.Text);
        }

        return builder.ToString();
    }
}

internal sealed class DtsMacroExpander
{
    private readonly Dictionary<string, DtsMacroDefinition> _macros = new(StringComparer.Ordinal);
    private readonly Action<string, int, int, DtsPreprocessSeverity, string> _report;
    private readonly long _maxExpansions;
    private readonly int _maxTokens;
    private long _expansionCount;
    private bool _budgetReported;

    public DtsMacroExpander(Action<string, int, int, DtsPreprocessSeverity, string> report, int maxExpansions, int maxTokens)
    {
        _report = report ?? throw new ArgumentNullException(nameof(report));
        _maxExpansions = Math.Max(1, maxExpansions);
        _maxTokens = Math.Max(1, maxTokens);
    }

    public bool IsDefined(string name) => _macros.ContainsKey(name);

    public void Define(string name, string body, string file, int line)
    {
        if (name.Length == 0 || !DtsPreprocessText.IsIdentifierStart(name[0]))
        {
            _report(file, line, 1, DtsPreprocessSeverity.Warning, $"macro name '{name}' is not a valid identifier and was ignored");
            return;
        }

        if (_macros.ContainsKey(name))
        {
            _report(file, line, 1, DtsPreprocessSeverity.Warning, $"macro '{name}' redefined");
        }

        _macros[name] = new DtsMacroDefinition(name, isFunctionLike: false, new List<string>(), isVariadic: false, body);
    }

    public void DefineFromDirective(string argument, string file, int line)
    {
        var text = argument.TrimStart();
        if (text.Length == 0)
        {
            _report(file, line, 1, DtsPreprocessSeverity.Error, "macro name expected after #define");
            return;
        }

        var nameLength = 0;
        while (nameLength < text.Length && DtsPreprocessText.IsIdentifierPart(text[nameLength], cIdentifiers: false))
        {
            nameLength++;
        }

        if (nameLength == 0 || !DtsPreprocessText.IsIdentifierStart(text[0]))
        {
            _report(file, line, 1, DtsPreprocessSeverity.Error, "invalid macro name in #define");
            return;
        }

        var name = text[..nameLength];
        var isFunctionLike = nameLength < text.Length && text[nameLength] == '(';
        var parameters = new List<string>();
        var isVariadic = false;
        string body;
        if (isFunctionLike)
        {
            var close = FindClosingParenthesis(text, nameLength);
            if (close < 0)
            {
                _report(file, line, 1, DtsPreprocessSeverity.Error, $"unterminated parameter list for macro '{name}'");
                return;
            }

            var parameterText = text[(nameLength + 1)..close];
            foreach (var rawParameter in parameterText.Split(','))
            {
                var parameter = rawParameter.Trim();
                if (parameter.Length == 0)
                {
                    continue;
                }

                if (parameter == "...")
                {
                    isVariadic = true;
                    continue;
                }

                if (!IsIdentifier(parameter))
                {
                    _report(file, line, 1, DtsPreprocessSeverity.Error, $"invalid parameter '{parameter}' in macro '{name}'");
                    return;
                }

                if (parameters.Contains(parameter))
                {
                    _report(file, line, 1, DtsPreprocessSeverity.Error, $"duplicate parameter '{parameter}' in macro '{name}'");
                    return;
                }

                parameters.Add(parameter);
            }

            body = text[(close + 1)..].Trim();
        }
        else
        {
            body = text[nameLength..].Trim();
        }

        if (_macros.ContainsKey(name))
        {
            _report(file, line, 1, DtsPreprocessSeverity.Warning, $"macro '{name}' redefined");
        }

        _macros[name] = new DtsMacroDefinition(name, isFunctionLike, parameters, isVariadic, body);
    }

    public void Remove(string name) => _macros.Remove(name);

    public string Expand(string text, bool startInBlockComment, string file, int line, out bool endInBlockComment, bool cIdentifiers = false)
    {
        var state = startInBlockComment;
        var tokens = DtsPreprocessText.Tokenize(text, ref state, cIdentifiers);
        endInBlockComment = state;
        if (_macros.Count == 0)
        {
            return DtsPreprocessText.Concat(tokens);
        }

        tokens = ExpandTokens(tokens, file, line, cIdentifiers);
        return DtsPreprocessText.Concat(tokens);
    }

    public string ExpandDirectiveArgument(string text, string file, int line)
    {
        var state = false;
        var tokens = DtsPreprocessText.Tokenize(text, ref state, cIdentifiers: false);
        tokens = ExpandTokens(tokens, file, line, cIdentifiers: false);
        return DtsPreprocessText.Concat(tokens);
    }

    public bool EvaluateCondition(string expression, string file, int line)
    {
        var state = false;
        var tokens = DtsPreprocessText.Tokenize(expression, ref state, cIdentifiers: true);
        tokens = ReplaceDefinedOperator(tokens, file, line);
        tokens = ExpandTokens(tokens, file, line, cIdentifiers: true);
        var code = new List<DtsToken>(tokens.Count);
        foreach (var token in tokens)
        {
            if (token.Kind is not (DtsTokenKind.Whitespace or DtsTokenKind.Comment))
            {
                code.Add(token);
            }
        }

        if (code.Count == 0)
        {
            _report(file, line, 1, DtsPreprocessSeverity.Error, "#if expression is empty");
            return false;
        }

        var evaluator = new DtsMacroExpressionEvaluator(code, file, line, _report);
        var value = evaluator.Evaluate();
        if (evaluator.HadError)
        {
            return false;
        }

        if (!evaluator.AtEnd)
        {
            _report(file, line, 1, DtsPreprocessSeverity.Error, $"unexpected token '{evaluator.CurrentText}' in #if expression");
            return false;
        }

        return value != 0;
    }

    private List<DtsToken> ExpandTokens(List<DtsToken> tokens, string file, int line, bool cIdentifiers)
    {
        var index = 0;
        while (index < tokens.Count)
        {
            if (_budgetReported)
            {
                return tokens;
            }

            var token = tokens[index];
            if (token.Kind != DtsTokenKind.Identifier)
            {
                index++;
                continue;
            }

            if (token.HideSet is not null && token.HideSet.Contains(token.Text))
            {
                index++;
                continue;
            }

            if (!_macros.TryGetValue(token.Text, out var macro))
            {
                index++;
                continue;
            }

            if (macro.IsFunctionLike)
            {
                var open = FindNextCodeToken(tokens, index + 1);
                if (open < 0 || tokens[open].Text != "(")
                {
                    index++;
                    continue;
                }

                if (!TryParseArguments(tokens, open, out var arguments, out var closeIndex))
                {
                    _report(file, line, 1, DtsPreprocessSeverity.Error, $"unterminated argument list for macro '{macro.Name}'");
                    index++;
                    continue;
                }

                NormalizeArguments(macro, arguments);
                if (!ValidateArgumentCount(macro, arguments, file, line))
                {
                    index++;
                    continue;
                }

                var expandedArguments = new List<List<DtsToken>>(arguments.Count);
                foreach (var argument in arguments)
                {
                    expandedArguments.Add(ExpandTokens(new List<DtsToken>(argument), file, line, cIdentifiers));
                }

                var replacement = Substitute(macro, arguments, expandedArguments, token, cIdentifiers);
                tokens.RemoveRange(index, closeIndex - index + 1);
                tokens.InsertRange(index, replacement);
                _expansionCount++;
                if (CheckBudget(tokens, file, line))
                {
                    return tokens;
                }

                continue;
            }

            var newHide = AddHide(token.HideSet, macro.Name);
            var bodyTokens = macro.GetBodyTokens(cIdentifiers);
            var instantiated = new List<DtsToken>(bodyTokens.Count);
            foreach (var bodyToken in bodyTokens)
            {
                instantiated.Add(new DtsToken(bodyToken.Kind, bodyToken.Text, newHide));
            }

            tokens.RemoveRange(index, 1);
            tokens.InsertRange(index, instantiated);
            _expansionCount++;
            if (CheckBudget(tokens, file, line))
            {
                return tokens;
            }
        }

        return tokens;
    }

    private List<DtsToken> Substitute(DtsMacroDefinition macro, List<List<DtsToken>> rawArguments, List<List<DtsToken>> expandedArguments, DtsToken invocation, bool cIdentifiers)
    {
        var newHide = AddHide(invocation.HideSet, macro.Name);
        var bodyTokens = macro.GetBodyTokens(cIdentifiers);
        var result = new List<DtsToken>(bodyTokens.Count);
        var variadic = new List<DtsToken>();
        if (macro.IsVariadic)
        {
            AppendVariadicArguments(variadic, macro, expandedArguments, newHide);
        }

        var pasteNext = false;
        for (var bodyIndex = 0; bodyIndex < bodyTokens.Count; bodyIndex++)
        {
            var bodyToken = bodyTokens[bodyIndex];
            if (pasteNext && bodyToken.Kind is DtsTokenKind.Whitespace or DtsTokenKind.Comment)
            {
                continue;
            }

            if (bodyToken.Kind == DtsTokenKind.Punctuation && bodyToken.Text == "##")
            {
                pasteNext = true;
                continue;
            }

            var contribution = new List<DtsToken>();
            if (bodyToken.Kind == DtsTokenKind.Punctuation && bodyToken.Text == "#" && macro.IsFunctionLike)
            {
                var operandIndex = bodyIndex + 1;
                while (operandIndex < bodyTokens.Count && bodyTokens[operandIndex].Kind is DtsTokenKind.Whitespace or DtsTokenKind.Comment)
                {
                    operandIndex++;
                }

                if (operandIndex < bodyTokens.Count
                    && bodyTokens[operandIndex].Kind == DtsTokenKind.Identifier
                    && macro.ParameterIndex.TryGetValue(bodyTokens[operandIndex].Text, out var stringifiedIndex))
                {
                    contribution.Add(new DtsToken(DtsTokenKind.String, StringifyArgument(rawArguments[stringifiedIndex]), newHide));
                    bodyIndex = operandIndex;
                }
                else
                {
                    contribution.Add(new DtsToken(DtsTokenKind.Punctuation, "#", newHide));
                }
            }
            else if (bodyToken.Kind == DtsTokenKind.Identifier
                && macro.ParameterIndex.TryGetValue(bodyToken.Text, out var parameterIndex))
            {
                var useRawArgument = pasteNext || NextNonTrivialIsPaste(bodyTokens, bodyIndex);
                foreach (var argumentToken in (useRawArgument ? rawArguments : expandedArguments)[parameterIndex])
                {
                    contribution.Add(new DtsToken(argumentToken.Kind, argumentToken.Text, UnionHide(argumentToken.HideSet, newHide)));
                }
            }
            else if (bodyToken.Kind == DtsTokenKind.Identifier && macro.IsVariadic && bodyToken.Text == "__VA_ARGS__")
            {
                if (pasteNext)
                {
                    pasteNext = false;
                    if (variadic.Count == 0)
                    {
                        RemoveTrailingComma(result);
                    }
                    else
                    {
                        result.AddRange(variadic);
                    }

                    continue;
                }

                result.AddRange(variadic);
                continue;
            }
            else
            {
                contribution.Add(new DtsToken(bodyToken.Kind, bodyToken.Text, newHide));
            }

            if (pasteNext)
            {
                pasteNext = false;
                AppendPastedToken(result, contribution, cIdentifiers, newHide);
            }

            result.AddRange(contribution);
        }

        return result;
    }

    private static bool NextNonTrivialIsPaste(List<DtsToken> bodyTokens, int bodyIndex)
    {
        for (var i = bodyIndex + 1; i < bodyTokens.Count; i++)
        {
            if (bodyTokens[i].Kind is DtsTokenKind.Whitespace or DtsTokenKind.Comment)
            {
                continue;
            }

            return bodyTokens[i].Kind == DtsTokenKind.Punctuation && bodyTokens[i].Text == "##";
        }

        return false;
    }

    private static void AppendPastedToken(List<DtsToken> result, List<DtsToken> contribution, bool cIdentifiers, HashSet<string> newHide)
    {
        var leftIndex = LastNonTrivialToken(result);
        var rightIndex = FirstNonTrivialToken(contribution);
        if (leftIndex < 0 || rightIndex < 0)
        {
            return;
        }

        var left = result[leftIndex];
        var right = contribution[rightIndex];
        var text = left.Text + right.Text;
        var hideSet = UnionHide(left.HideSet, right.HideSet ?? newHide);
        result[leftIndex] = new DtsToken(DeterminePastedKind(text, cIdentifiers, right.Kind), text, hideSet);
        if (result.Count > leftIndex + 1)
        {
            result.RemoveRange(leftIndex + 1, result.Count - leftIndex - 1);
        }

        contribution.RemoveRange(0, rightIndex + 1);
    }

    private static DtsTokenKind DeterminePastedKind(string text, bool cIdentifiers, DtsTokenKind fallback)
    {
        if (text.Length == 0)
        {
            return fallback;
        }

        if (DtsPreprocessText.IsIdentifierStart(text[0]))
        {
            var identifier = true;
            for (var i = 1; i < text.Length; i++)
            {
                if (!DtsPreprocessText.IsIdentifierPart(text[i], cIdentifiers))
                {
                    identifier = false;
                    break;
                }
            }

            if (identifier)
            {
                return DtsTokenKind.Identifier;
            }
        }

        if (char.IsDigit(text[0]))
        {
            return DtsTokenKind.Number;
        }

        return DtsTokenKind.Punctuation;
    }

    private static int LastNonTrivialToken(List<DtsToken> tokens)
    {
        for (var i = tokens.Count - 1; i >= 0; i--)
        {
            if (tokens[i].Kind is not (DtsTokenKind.Whitespace or DtsTokenKind.Comment))
            {
                return i;
            }
        }

        return -1;
    }

    private static int FirstNonTrivialToken(List<DtsToken> tokens)
    {
        for (var i = 0; i < tokens.Count; i++)
        {
            if (tokens[i].Kind is not (DtsTokenKind.Whitespace or DtsTokenKind.Comment))
            {
                return i;
            }
        }

        return -1;
    }

    private static void RemoveTrailingComma(List<DtsToken> result)
    {
        var index = LastNonTrivialToken(result);
        if (index >= 0 && result[index].Text == ",")
        {
            result.RemoveRange(index, result.Count - index);
        }
    }

    private static string StringifyArgument(List<DtsToken> tokens)
    {
        var builder = new StringBuilder();
        foreach (var token in tokens)
        {
            if (token.Kind is DtsTokenKind.Whitespace or DtsTokenKind.Comment)
            {
                if (builder.Length > 0 && builder[^1] != ' ')
                {
                    builder.Append(' ');
                }

                continue;
            }

            builder.Append(token.Text);
        }

        while (builder.Length > 0 && builder[^1] == ' ')
        {
            builder.Length--;
        }

        var escaped = new StringBuilder(builder.Length + 2);
        escaped.Append('"');
        for (var i = 0; i < builder.Length; i++)
        {
            var ch = builder[i];
            if (ch is '\\' or '"')
            {
                escaped.Append('\\');
            }

            escaped.Append(ch);
        }

        escaped.Append('"');
        return escaped.ToString();
    }

    private static void AppendVariadicArguments(List<DtsToken> result, DtsMacroDefinition macro, List<List<DtsToken>> arguments, HashSet<string> hideSet)
    {
        var first = macro.Parameters.Count;
        for (var i = first; i < arguments.Count; i++)
        {
            if (i > first)
            {
                result.Add(new DtsToken(DtsTokenKind.Punctuation, ",", hideSet));
            }

            foreach (var token in arguments[i])
            {
                result.Add(new DtsToken(token.Kind, token.Text, UnionHide(token.HideSet, hideSet)));
            }
        }
    }

    private static void NormalizeArguments(DtsMacroDefinition macro, List<List<DtsToken>> arguments)
    {
        for (var i = 0; i < arguments.Count; i++)
        {
            arguments[i] = TrimArgument(arguments[i]);
        }

        if (!macro.IsVariadic && macro.Parameters.Count == 0 && arguments.Count == 1 && arguments[0].Count == 0)
        {
            arguments.Clear();
        }
    }

    private static List<DtsToken> TrimArgument(List<DtsToken> tokens)
    {
        var start = 0;
        while (start < tokens.Count && tokens[start].Kind is DtsTokenKind.Whitespace or DtsTokenKind.Comment)
        {
            start++;
        }

        var end = tokens.Count;
        while (end > start && tokens[end - 1].Kind is DtsTokenKind.Whitespace or DtsTokenKind.Comment)
        {
            end--;
        }

        if (start == 0 && end == tokens.Count)
        {
            return tokens;
        }

        var trimmed = new List<DtsToken>(end - start);
        for (var i = start; i < end; i++)
        {
            trimmed.Add(tokens[i]);
        }

        return trimmed;
    }

    private bool ValidateArgumentCount(DtsMacroDefinition macro, List<List<DtsToken>> arguments, string file, int line)
    {
        var valid = macro.IsVariadic ? arguments.Count >= macro.Parameters.Count : arguments.Count == macro.Parameters.Count;
        if (valid)
        {
            return true;
        }

        var expected = macro.IsVariadic
            ? $"at least {macro.Parameters.Count.ToString(CultureInfo.InvariantCulture)}"
            : macro.Parameters.Count.ToString(CultureInfo.InvariantCulture);
        _report(file, line, 1, DtsPreprocessSeverity.Error, $"macro '{macro.Name}' expects {expected} argument(s) but was given {arguments.Count.ToString(CultureInfo.InvariantCulture)}");
        return false;
    }

    private static int FindNextCodeToken(List<DtsToken> tokens, int start)
    {
        for (var i = start; i < tokens.Count; i++)
        {
            if (tokens[i].Kind is not (DtsTokenKind.Whitespace or DtsTokenKind.Comment))
            {
                return i;
            }
        }

        return -1;
    }

    private static bool TryParseArguments(List<DtsToken> tokens, int openIndex, out List<List<DtsToken>> arguments, out int closeIndex)
    {
        arguments = new List<List<DtsToken>>();
        var current = new List<DtsToken>();
        var depth = 0;
        for (var i = openIndex + 1; i < tokens.Count; i++)
        {
            var token = tokens[i];
            if (token.Kind == DtsTokenKind.Punctuation)
            {
                switch (token.Text)
                {
                    case "(":
                    case "[":
                    case "{":
                        depth++;
                        current.Add(token);
                        continue;
                    case ")":
                        if (depth == 0)
                        {
                            arguments.Add(current);
                            closeIndex = i;
                            return true;
                        }

                        depth--;
                        current.Add(token);
                        continue;
                    case "]":
                    case "}":
                        if (depth > 0)
                        {
                            depth--;
                        }

                        current.Add(token);
                        continue;
                    case ",":
                        if (depth == 0)
                        {
                            arguments.Add(current);
                            current = new List<DtsToken>();
                            continue;
                        }

                        current.Add(token);
                        continue;
                }
            }

            current.Add(token);
        }

        closeIndex = -1;
        return false;
    }

    private List<DtsToken> ReplaceDefinedOperator(List<DtsToken> tokens, string file, int line)
    {
        var result = new List<DtsToken>(tokens.Count);
        var index = 0;
        while (index < tokens.Count)
        {
            var token = tokens[index];
            if (token.Kind != DtsTokenKind.Identifier || token.Text != "defined")
            {
                result.Add(token);
                index++;
                continue;
            }

            var cursor = index + 1;
            while (cursor < tokens.Count && tokens[cursor].Kind == DtsTokenKind.Whitespace)
            {
                cursor++;
            }

            string? name = null;
            if (cursor < tokens.Count && tokens[cursor].Text == "(")
            {
                cursor++;
                while (cursor < tokens.Count && tokens[cursor].Kind == DtsTokenKind.Whitespace)
                {
                    cursor++;
                }

                if (cursor < tokens.Count && tokens[cursor].Kind == DtsTokenKind.Identifier)
                {
                    name = tokens[cursor].Text;
                    cursor++;
                }

                while (cursor < tokens.Count && tokens[cursor].Kind == DtsTokenKind.Whitespace)
                {
                    cursor++;
                }

                if (name is null || cursor >= tokens.Count || tokens[cursor].Text != ")")
                {
                    _report(file, line, 1, DtsPreprocessSeverity.Error, "'defined' requires an identifier operand, optionally in parentheses");
                    result.Add(token);
                    index++;
                    continue;
                }

                cursor++;
            }
            else if (cursor < tokens.Count && tokens[cursor].Kind == DtsTokenKind.Identifier)
            {
                name = tokens[cursor].Text;
                cursor++;
            }

            if (name is null)
            {
                _report(file, line, 1, DtsPreprocessSeverity.Error, "'defined' requires an identifier operand");
                result.Add(token);
                index++;
                continue;
            }

            result.Add(new DtsToken(DtsTokenKind.Number, _macros.ContainsKey(name) ? "1" : "0", null));
            index = cursor;
        }

        return result;
    }

    private bool CheckBudget(List<DtsToken> tokens, string file, int line)
    {
        if (_expansionCount > _maxExpansions)
        {
            if (!_budgetReported)
            {
                _budgetReported = true;
                _report(file, line, 1, DtsPreprocessSeverity.Error, $"macro expansion limit of {_maxExpansions.ToString(CultureInfo.InvariantCulture)} expansions exceeded; expansion stopped");
            }

            return true;
        }

        if (tokens.Count > _maxTokens)
        {
            if (!_budgetReported)
            {
                _budgetReported = true;
                _report(file, line, 1, DtsPreprocessSeverity.Error, $"macro expansion produced more than {_maxTokens.ToString(CultureInfo.InvariantCulture)} tokens; expansion stopped");
            }

            return true;
        }

        return false;
    }

    private static HashSet<string> AddHide(HashSet<string>? hideSet, string name)
    {
        var set = hideSet is null ? new HashSet<string>(StringComparer.Ordinal) : new HashSet<string>(hideSet, StringComparer.Ordinal);
        set.Add(name);
        return set;
    }

    private static HashSet<string> UnionHide(HashSet<string>? hideSet, HashSet<string> other)
    {
        if (hideSet is null || hideSet.Count == 0)
        {
            return other;
        }

        var set = new HashSet<string>(hideSet, StringComparer.Ordinal);
        set.UnionWith(other);
        return set;
    }

    private static bool IsIdentifier(string text)
    {
        if (text.Length == 0 || !DtsPreprocessText.IsIdentifierStart(text[0]))
        {
            return false;
        }

        for (var i = 1; i < text.Length; i++)
        {
            if (!DtsPreprocessText.IsIdentifierPart(text[i], cIdentifiers: false))
            {
                return false;
            }
        }

        return true;
    }

    private static int FindClosingParenthesis(string text, int openIndex)
    {
        var depth = 0;
        var index = openIndex;
        while (index < text.Length)
        {
            var ch = text[index];
            if (ch is '"' or '\'')
            {
                index = DtsPreprocessText.SkipQuoted(text, index, ch);
                continue;
            }

            if (ch == '(')
            {
                depth++;
            }
            else if (ch == ')')
            {
                depth--;
                if (depth == 0)
                {
                    return index;
                }
            }

            index++;
        }

        return -1;
    }
}

internal sealed class DtsMacroExpressionEvaluator
{
    private readonly List<DtsToken> _tokens;
    private readonly string _file;
    private readonly int _line;
    private readonly Action<string, int, int, DtsPreprocessSeverity, string> _report;
    private int _index;

    public DtsMacroExpressionEvaluator(List<DtsToken> tokens, string file, int line, Action<string, int, int, DtsPreprocessSeverity, string> report)
    {
        _tokens = tokens;
        _file = file;
        _line = line;
        _report = report;
    }

    public bool HadError { get; private set; }

    public bool AtEnd => _index >= _tokens.Count;

    public string CurrentText => _index < _tokens.Count ? _tokens[_index].Text : "<end of input>";

    public long Evaluate() => ParseConditional();

    private long ParseConditional()
    {
        var condition = ParseBinary(0);
        if (AtEnd || _tokens[_index].Text != "?")
        {
            return condition;
        }

        _index++;
        var whenTrue = ParseConditional();
        if (AtEnd || _tokens[_index].Text != ":")
        {
            Error("expected ':' in conditional expression");
            return condition != 0 ? whenTrue : 0;
        }

        _index++;
        var whenFalse = ParseConditional();
        return condition != 0 ? whenTrue : whenFalse;
    }

    private long ParseBinary(int level)
    {
        if (level > 9)
        {
            return ParseUnary();
        }

        var left = ParseBinary(level + 1);
        while (!AtEnd)
        {
            var op = _tokens[_index].Text;
            if (OperatorLevel(op) != level)
            {
                break;
            }

            _index++;
            var right = ParseBinary(level + 1);
            left = Apply(op, left, right);
        }

        return left;
    }

    private long ParseUnary()
    {
        if (Match("+"))
        {
            return ParseUnary();
        }

        if (Match("-"))
        {
            return unchecked(-ParseUnary());
        }

        if (Match("!"))
        {
            return ParseUnary() == 0 ? 1 : 0;
        }

        if (Match("~"))
        {
            return ~ParseUnary();
        }

        return ParsePrimary();
    }

    private long ParsePrimary()
    {
        if (AtEnd)
        {
            Error("unexpected end of #if expression");
            return 0;
        }

        var token = _tokens[_index];
        switch (token.Kind)
        {
            case DtsTokenKind.Number:
                _index++;
                if (TryParseNumber(token.Text, out var number))
                {
                    return number;
                }

                Error($"invalid integer literal '{token.Text}' in #if expression");
                return 0;
            case DtsTokenKind.Character:
                _index++;
                return ParseCharacter(token.Text);
            case DtsTokenKind.Identifier:
                _index++;
                return 0;
            case DtsTokenKind.Punctuation when token.Text == "(":
                _index++;
                var value = ParseConditional();
                if (!Match(")"))
                {
                    Error("expected ')' in #if expression");
                }

                return value;
            default:
                Error($"unexpected token '{token.Text}' in #if expression");
                _index++;
                return 0;
        }
    }

    private bool Match(string text)
    {
        if (!AtEnd && _tokens[_index].Text == text)
        {
            _index++;
            return true;
        }

        return false;
    }

    private long Apply(string op, long left, long right)
    {
        switch (op)
        {
            case "||": return (left != 0 || right != 0) ? 1 : 0;
            case "&&": return (left != 0 && right != 0) ? 1 : 0;
            case "|": return left | right;
            case "^": return left ^ right;
            case "&": return left & right;
            case "==": return left == right ? 1 : 0;
            case "!=": return left != right ? 1 : 0;
            case "<": return left < right ? 1 : 0;
            case "<=": return left <= right ? 1 : 0;
            case ">": return left > right ? 1 : 0;
            case ">=": return left >= right ? 1 : 0;
            case "<<": return unchecked(left << ((int)right & 63));
            case ">>": return unchecked(left >> ((int)right & 63));
            case "+": return unchecked(left + right);
            case "-": return unchecked(left - right);
            case "*": return unchecked(left * right);
            case "/":
                if (right == 0)
                {
                    Error("division by zero in #if expression");
                    return 0;
                }

                return unchecked(left / right);
            case "%":
                if (right == 0)
                {
                    Error("division by zero in #if expression");
                    return 0;
                }

                return unchecked(left % right);
            default:
                Error($"unsupported operator '{op}' in #if expression");
                return 0;
        }
    }

    private static int OperatorLevel(string op) => op switch
    {
        "||" => 0,
        "&&" => 1,
        "|" => 2,
        "^" => 3,
        "&" => 4,
        "==" or "!=" => 5,
        "<" or "<=" or ">" or ">=" => 6,
        "<<" or ">>" => 7,
        "+" or "-" => 8,
        "*" or "/" or "%" => 9,
        _ => -1
    };

    private static bool TryParseNumber(string text, out long value)
    {
        value = 0;
        var digits = text.TrimEnd('u', 'U', 'l', 'L');
        if (digits.Length == 0)
        {
            return false;
        }

        if (digits.StartsWith("0x", StringComparison.OrdinalIgnoreCase))
        {
            if (ulong.TryParse(digits.AsSpan(2), NumberStyles.HexNumber, CultureInfo.InvariantCulture, out var hex))
            {
                value = unchecked((long)hex);
                return true;
            }

            return false;
        }

        if (digits.StartsWith("0b", StringComparison.OrdinalIgnoreCase))
        {
            ulong binary = 0;
            for (var i = 2; i < digits.Length; i++)
            {
                if (digits[i] is not ('0' or '1'))
                {
                    return false;
                }

                binary = (binary << 1) | (digits[i] == '1' ? 1UL : 0UL);
            }

            value = unchecked((long)binary);
            return true;
        }

        if (digits.Length > 1 && digits[0] == '0')
        {
            ulong octal = 0;
            for (var i = 1; i < digits.Length; i++)
            {
                if (digits[i] is < '0' or > '7')
                {
                    return false;
                }

                octal = (octal << 3) + (ulong)(digits[i] - '0');
            }

            value = unchecked((long)octal);
            return true;
        }

        if (ulong.TryParse(digits, NumberStyles.None, CultureInfo.InvariantCulture, out var parsed))
        {
            value = unchecked((long)parsed);
            return true;
        }

        return false;
    }

    private static long ParseCharacter(string text)
    {
        if (text.Length < 3)
        {
            return 0;
        }

        var body = text[1..^1];
        if (body.Length == 0)
        {
            return 0;
        }

        if (body[0] != '\\')
        {
            return body[0];
        }

        if (body.Length < 2)
        {
            return '\\';
        }

        return body[1] switch
        {
            'n' => '\n',
            't' => '\t',
            'r' => '\r',
            '0' => 0,
            '\\' => '\\',
            '\'' => '\'',
            '"' => '"',
            'a' => 7,
            'b' => 8,
            'f' => 12,
            'v' => 11,
            'x' => ParseHexEscape(body[2..]),
            _ => body[1]
        };
    }

    private static long ParseHexEscape(string text)
    {
        long value = 0;
        foreach (var ch in text)
        {
            var digit = ch switch
            {
                >= '0' and <= '9' => (long)(ch - '0'),
                >= 'a' and <= 'f' => (long)(ch - 'a' + 10),
                >= 'A' and <= 'F' => (long)(ch - 'A' + 10),
                _ => -1L
            };
            if (digit < 0)
            {
                break;
            }

            value = (value << 4) | digit;
        }

        return value;
    }

    private void Error(string message)
    {
        HadError = true;
        _report(_file, _line, 1, DtsPreprocessSeverity.Error, message);
    }
}