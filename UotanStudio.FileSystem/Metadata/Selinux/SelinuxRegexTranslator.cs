using System.Globalization;
using System.Text;

namespace UotanStudio.FileSystem.Metadata;

/// <summary>
/// Raised when a file-contexts pattern uses syntax whose byte-mode meaning the translator cannot preserve.
/// <para>当 file_contexts 模式使用了翻译器无法保持其字节模式语义的语法时引发。</para>
/// </summary>
internal sealed class SelinuxRegexTranslationException : Exception
{
    /// <summary>Initializes a new exception. <para>初始化新异常。</para></summary>
    /// <param name="message">Failure description. <para>失败描述。</para></param>
    internal SelinuxRegexTranslationException(string message) : base(message)
    {
    }
}

/// <summary>
/// Translates one byte-mode file-contexts pattern into a .NET regular expression whose Latin-1 subject preserves
/// byte semantics. The anchored form applies the <c>^pattern$</c> wrapper and interprets the pattern in singleline
/// byte mode (no UTF, no caseless, no multiline, no UCP), so every literal, class, shorthand and anchor is lowered
/// to explicit byte semantics here and the produced expression is compiled without any .NET regex option that could
/// change those semantics.
/// <para>把一条字节模式 file_contexts 模式翻译为 .NET 正则，其 Latin-1 主体保持字节语义。锚定形式套用
/// <c>^pattern$</c> 包装并以单行字节模式解释模式（无 UTF、无忽略大小写、无多行、无 UCP），因此这里把每个字面量、
/// 字符类、简写与锚点都降为显式字节语义，产物编译时不使用任何会改变这些语义的 .NET 正则选项。</para>
/// </summary>
internal static class SelinuxRegexTranslator
{
    /// <summary>
    /// Translates a raw rule pattern after applying the <c>^</c> and <c>$</c> wrapper, so alternation
    /// precedence and option changes interact with the wrapper as specified.
    /// <para>先套用 <c>^</c> 与 <c>$</c> 包装再翻译原始规则模式，使交替优先级与选项变更和包装的交互符合上述语义。</para>
    /// </summary>
    /// <param name="regex">Raw pattern from a policy file. <para>策略文件中的原始模式。</para></param>
    /// <returns>.NET pattern source. <para>.NET 模式源码。</para></returns>
    /// <exception cref="SelinuxRegexTranslationException">The pattern uses syntax without a byte-mode equivalent.
    /// <para>模式使用了没有字节模式等价物的语法。</para></exception>
    internal static string TranslateAnchored(string regex)
    {
        return Translate("^" + regex + "$");
    }

    /// <summary>
    /// Translates a byte-mode pattern into .NET syntax.
    /// <para>把一条字节模式翻译为 .NET 语法。</para>
    /// </summary>
    /// <param name="pattern">Byte-mode pattern; characters above U+00FF are rejected.
    /// <para>字节模式；超过 U+00FF 的字符会被拒绝。</para></param>
    /// <returns>.NET pattern source. <para>.NET 模式源码。</para></returns>
    /// <exception cref="SelinuxRegexTranslationException">The pattern uses unsupported syntax or is malformed.
    /// <para>模式使用了不支持的语法或格式错误。</para></exception>
    internal static string Translate(string pattern)
    {
        return new Parser(pattern).Parse();
    }

    private sealed class State
    {
        internal bool IgnoreCase;
        internal bool Multiline;
        internal bool DotAll;
        internal bool Extended;
        internal bool ExtendedMore;
        internal bool NoAutoCapture;
        internal bool Ungreedy;

        internal State Clone()
        {
            return (State)MemberwiseClone();
        }

        internal void CopyFrom(State other)
        {
            IgnoreCase = other.IgnoreCase;
            Multiline = other.Multiline;
            DotAll = other.DotAll;
            Extended = other.Extended;
            ExtendedMore = other.ExtendedMore;
            NoAutoCapture = other.NoAutoCapture;
            Ungreedy = other.Ungreedy;
        }
    }

    private sealed class Parser
    {
        private const string AsciiWordClass = "[\u0030-\u0039\u0041-\u005A\u005F\u0061-\u007A]";
        private readonly string pattern;
        private readonly List<GroupInfo> groups = [];
        private readonly Dictionary<string, GroupInfo> namedGroups = new(StringComparer.Ordinal);
        private int position;
        private int unnamedGroups;

        internal Parser(string pattern)
        {
            for (var index = 0; index < pattern.Length; index++)
            {
                if (pattern[index] > 0xFF)
                {
                    throw new SelinuxRegexTranslationException($"Pattern character U+{(int)pattern[index]:X4} is outside the byte alphabet.");
                }
            }
            this.pattern = pattern;
        }

        internal string Parse()
        {
            var state = new State { DotAll = true };
            var body = ParseAlternation(state, inGroup: false);
            if (position != pattern.Length)
            {
                throw Error("unmatched closing parenthesis");
            }
            return body;
        }

        private string ParseAlternation(State state, bool inGroup)
        {
            var builder = new StringBuilder();
            while (true)
            {
                builder.Append(ParseSequence(state, inGroup));
                if (position < pattern.Length && pattern[position] == '|')
                {
                    position++;
                    builder.Append('|');
                    continue;
                }
                return builder.ToString();
            }
        }

        private string ParseSequence(State state, bool inGroup)
        {
            var builder = new StringBuilder();
            while (position < pattern.Length)
            {
                var current = pattern[position];
                if (current == ')' || current == '|')
                {
                    break;
                }
                if (state.Extended)
                {
                    if (IsAsciiSpace(current))
                    {
                        position++;
                        continue;
                    }
                    if (current == '#')
                    {
                        while (position < pattern.Length && pattern[position] != '\n')
                        {
                            position++;
                        }
                        continue;
                    }
                }
                var (atom, quantifiable) = ParseAtom(state);
                SkipExtended(state);
                if (IsQuantifierStart())
                {
                    if (!quantifiable)
                    {
                        throw Error("quantifier does not follow a repeatable item");
                    }
                    atom = ApplyQuantifier(atom, state);
                }
                builder.Append(atom);
            }
            if (!inGroup && position < pattern.Length && pattern[position] == ')')
            {
                throw Error("unmatched closing parenthesis");
            }
            return builder.ToString();
        }

        private (string Atom, bool Quantifiable) ParseAtom(State state)
        {
            var current = pattern[position];
            switch (current)
            {
                case '*':
                case '+':
                case '?':
                    throw Error("quantifier does not follow a repeatable item");
                case '(':
                    return ParseGroup(state);
                case '[':
                    return (ParseClass(state), true);
                case '.':
                    position++;
                    return (EmitByteClass(state.DotAll ? AllBytes() : AllButNewline()), true);
                case '^':
                    position++;
                    return (state.Multiline ? "(?:(?<=\\u000A)|\\A)" : "\\A", false);
                case '$':
                    position++;
                    return (state.Multiline ? "(?=\\u000A|\\z)" : "\\Z", false);
                case '\\':
                    {
                        position++;
                        var kind = position < pattern.Length ? pattern[position] : '\0';
                        var escaped = ParseEscape(state);
                        var quantifiable = kind is not ('A' or 'z' or 'Z' or 'G' or 'b' or 'B');
                        return (escaped, quantifiable);
                    }
                case '{':
                    if (MatchesBraceQuantifierSyntax())
                    {
                        throw Error("quantifier does not follow a repeatable item");
                    }
                    position++;
                    return (Literal('{', state), true);
                default:
                    position++;
                    return (Literal(current, state), true);
            }
        }

        private (string Atom, bool Quantifiable) ParseGroup(State state)
        {
            position++;
            if (position >= pattern.Length)
            {
                throw Error("missing closing parenthesis");
            }
            if (pattern[position] != '?')
            {
                var capture = !state.NoAutoCapture;
                var prefix = CapturePrefix(capture, null);
                var inner = state.Clone();
                var body = ParseAlternation(inner, inGroup: true);
                Expect(')');
                return (prefix + body + ")", true);
            }
            position++;
            if (position >= pattern.Length)
            {
                throw Error("missing closing parenthesis");
            }
            var kind = pattern[position];
            switch (kind)
            {
                case ':':
                    {
                        position++;
                        var inner = state.Clone();
                        var body = ParseAlternation(inner, inGroup: true);
                        Expect(')');
                        return ("(?:" + body + ")", true);
                    }
                case '#':
                    {
                        position++;
                        while (position < pattern.Length && pattern[position] != ')')
                        {
                            position++;
                        }
                        Expect(')');
                        return (string.Empty, false);
                    }
                case '=':
                case '!':
                    {
                        position++;
                        var inner = state.Clone();
                        var body = ParseAlternation(inner, inGroup: true);
                        Expect(')');
                        return ("(?" + kind + body + ")", true);
                    }
                case '>':
                    {
                        position++;
                        var inner = state.Clone();
                        var body = ParseAlternation(inner, inGroup: true);
                        Expect(')');
                        return ("(?:" + body + ")", true);
                    }
                case '<':
                    {
                        if (position + 1 < pattern.Length && (pattern[position + 1] == '=' || pattern[position + 1] == '!'))
                        {
                            var lookbehind = pattern[position + 1];
                            position += 2;
                            var inner = state.Clone();
                            var body = ParseAlternation(inner, inGroup: true);
                            Expect(')');
                            return ("(?<" + lookbehind + body + ")", true);
                        }
                        position++;
                        var name = ReadName('>');
                        return ParseNamedGroup(state, name);
                    }
                case '\'':
                    {
                        position++;
                        var name = ReadName('\'');
                        return ParseNamedGroup(state, name);
                    }
                case 'P':
                    {
                        position++;
                        if (position >= pattern.Length)
                        {
                            throw Error("missing closing parenthesis");
                        }
                        if (pattern[position] == '<')
                        {
                            position++;
                            var name = ReadName('>');
                            return ParseNamedGroup(state, name);
                        }
                        if (pattern[position] == '=')
                        {
                            position++;
                            var name = ReadName(')');
                            return (ResolveNamedBackReference(name), false);
                        }
                        throw Error("subroutine calls are not supported");
                    }
                case '(':
                    throw Error("conditional groups are not supported");
                case '|':
                    throw Error("branch reset groups are not supported");
                case 'R':
                case '0':
                case '1':
                case '2':
                case '3':
                case '4':
                case '5':
                case '6':
                case '7':
                case '8':
                case '9':
                case '&':
                    throw Error("recursion and subroutine calls are not supported");
                case 'C':
                    throw Error("callouts are not supported");
                default:
                    return ParseOptionGroup(state);
            }
        }

        private (string Atom, bool Quantifiable) ParseNamedGroup(State state, string name)
        {
            var groupNumber = groups.Count + 1;
            if (namedGroups.ContainsKey(name))
            {
                throw Error($"duplicate named group '{name}'");
            }
            var group = new GroupInfo(name, groupNumber, 0);
            groups.Add(group);
            namedGroups.Add(name, group);
            var inner = state.Clone();
            var body = ParseAlternation(inner, inGroup: true);
            Expect(')');
            return ("(?<" + name + ">" + body + ")", true);
        }

        private string CapturePrefix(bool capture, string? name)
        {
            var groupNumber = groups.Count + 1;
            if (name is not null)
            {
                var named = new GroupInfo(name, groupNumber, 0);
                groups.Add(named);
                namedGroups.Add(name, named);
                return "(?<" + name + ">";
            }
            if (!capture)
            {
                return "(?:";
            }
            unnamedGroups++;
            groups.Add(new GroupInfo(null, groupNumber, unnamedGroups));
            return "(";
        }

        private (string Atom, bool Quantifiable) ParseOptionGroup(State state)
        {
            var updated = state.Clone();
            var clearing = false;
            var xCount = 0;
            while (position < pattern.Length)
            {
                var flag = pattern[position];
                if (flag == '-')
                {
                    clearing = true;
                    position++;
                    continue;
                }
                if (flag == ':' || flag == ')')
                {
                    break;
                }
                switch (flag)
                {
                    case 'i':
                        updated.IgnoreCase = !clearing;
                        break;
                    case 'm':
                        updated.Multiline = !clearing;
                        break;
                    case 's':
                        updated.DotAll = !clearing;
                        break;
                    case 'x':
                        if (clearing)
                        {
                            updated.Extended = false;
                            updated.ExtendedMore = false;
                        }
                        else
                        {
                            xCount++;
                            updated.Extended = true;
                            if (xCount >= 2)
                            {
                                updated.ExtendedMore = true;
                            }
                        }
                        break;
                    case 'n':
                        updated.NoAutoCapture = !clearing;
                        break;
                    case 'U':
                        updated.Ungreedy = !clearing;
                        break;
                    case 'r':
                        break;
                    case 'a':
                        break;
                    case 'J':
                        break;
                    case 'X':
                        throw Error("PCRE2 extra mode (?X) is not supported");
                    default:
                        throw Error($"unsupported group option '{flag}'");
                }
                position++;
            }
            if (position >= pattern.Length)
            {
                throw Error("missing closing parenthesis");
            }
            if (pattern[position] == ':')
            {
                position++;
                var body = ParseAlternation(updated, inGroup: true);
                Expect(')');
                return ("(?:" + body + ")", true);
            }
            position++;
            state.CopyFrom(updated);
            return (string.Empty, false);
        }

        private string ParseClass(State state)
        {
            position++;
            var negated = false;
            if (position < pattern.Length && pattern[position] == '^')
            {
                negated = true;
                position++;
            }
            var bytes = new bool[256];
            var properties = new List<string>();
            var first = true;
            while (true)
            {
                if (position >= pattern.Length)
                {
                    throw Error("missing terminating ] for character class");
                }
                if (state.ExtendedMore && IsAsciiSpace(pattern[position]))
                {
                    position++;
                    continue;
                }
                var current = pattern[position];
                if (current == ']' && !first)
                {
                    position++;
                    break;
                }
                first = false;
                if (current == '[' && position + 1 < pattern.Length && pattern[position + 1] == ':')
                {
                    var posix = ParsePosixClass();
                    Merge(bytes, posix);
                    continue;
                }
                if (current == '\\' && position + 1 < pattern.Length && pattern[position + 1] == 'Q')
                {
                    position += 2;
                    while (position < pattern.Length)
                    {
                        if (pattern[position] == '\\' && position + 1 < pattern.Length && pattern[position + 1] == 'E')
                        {
                            position += 2;
                            break;
                        }
                        bytes[pattern[position++]] = true;
                    }
                    continue;
                }
                var item = ParseClassItem();
                if (item.IsSet)
                {
                    Merge(bytes, item.Set!);
                    continue;
                }
                if (item.Property is not null)
                {
                    properties.Add(item.Property);
                    continue;
                }
                if (position + 1 < pattern.Length && pattern[position] == '-' && pattern[position + 1] != ']')
                {
                    position++;
                    var end = ParseClassItem();
                    if (end.IsSet || end.Property is not null)
                    {
                        throw Error("invalid range in character class");
                    }
                    if (end.Value < item.Value)
                    {
                        throw Error("range out of order in character class");
                    }
                    for (var value = item.Value; value <= end.Value; value++)
                    {
                        bytes[value] = true;
                    }
                }
                else
                {
                    bytes[item.Value] = true;
                }
            }
            if (properties.Count == 0)
            {
                var set = state.IgnoreCase ? FoldSet(bytes) : bytes;
                if (negated)
                {
                    set = Complement(set);
                }
                return EmitByteClass(set);
            }
            var builder = new StringBuilder();
            if (state.IgnoreCase)
            {
                builder.Append("(?i:");
            }
            builder.Append('[');
            if (negated)
            {
                builder.Append('^');
            }
            AppendRawRanges(builder, bytes);
            foreach (var property in properties)
            {
                builder.Append(property);
            }
            builder.Append(']');
            if (state.IgnoreCase)
            {
                builder.Append(')');
            }
            return builder.ToString();
        }

        private ClassItem ParseClassItem()
        {
            if (pattern[position] != '\\')
            {
                return ClassItem.Single(pattern[position++]);
            }
            position++;
            if (position >= pattern.Length)
            {
                throw Error("\\ at end of pattern");
            }
            var kind = pattern[position++];
            switch (kind)
            {
                case 'd':
                    return ClassItem.FromSet(DigitSet());
                case 'D':
                    return ClassItem.FromSet(Complement(DigitSet()));
                case 'w':
                    return ClassItem.FromSet(WordSet());
                case 'W':
                    return ClassItem.FromSet(Complement(WordSet()));
                case 's':
                    return ClassItem.FromSet(SpaceSet());
                case 'S':
                    return ClassItem.FromSet(Complement(SpaceSet()));
                case 'h':
                    return ClassItem.FromSet(HorizontalSet());
                case 'H':
                    return ClassItem.FromSet(Complement(HorizontalSet()));
                case 'v':
                    return ClassItem.FromSet(VerticalSet());
                case 'V':
                    return ClassItem.FromSet(Complement(VerticalSet()));
                case 'b':
                    return ClassItem.Single(0x08);
                case 'a':
                    return ClassItem.Single(0x07);
                case 'e':
                    return ClassItem.Single(0x1B);
                case 'f':
                    return ClassItem.Single(0x0C);
                case 'n':
                    return ClassItem.Single(0x0A);
                case 'r':
                    return ClassItem.Single(0x0D);
                case 't':
                    return ClassItem.Single(0x09);
                case 'c':
                    return ClassItem.Single(ParseControl());
                case 'x':
                    return ClassItem.Single(ParseHexEscape());
                case 'o':
                    return ClassItem.Single(ParseOctalBraces());
                case 'p':
                case 'P':
                    return ParseClassProperty(kind == 'P');
                case '0':
                case '1':
                case '2':
                case '3':
                case '4':
                case '5':
                case '6':
                case '7':
                    return ClassItem.Single(ParseOctalDigits(kind));
                case '8':
                case '9':
                    return ClassItem.Single(kind);
                default:
                    if (char.IsAsciiLetter(kind) || kind == '_')
                    {
                        throw Error($"unsupported escape \\{kind} in character class");
                    }
                    return ClassItem.Single(kind);
            }
        }

        private ClassItem ParseClassProperty(bool negated)
        {
            var (name, innerNegated) = ReadPropertyName();
            negated ^= innerNegated;
            var special = PropertySpecialSet(name);
            if (special is not null)
            {
                return ClassItem.FromSet(negated ? Complement(special) : special);
            }
            var resolved = ResolvePropertyName(name);
            return ClassItem.FromProperty((negated ? "\\P{" : "\\p{") + resolved + "}");
        }

        private bool[] ParsePosixClass()
        {
            position += 2;
            var negated = false;
            if (position < pattern.Length && pattern[position] == '^')
            {
                negated = true;
                position++;
            }
            var start = position;
            while (position < pattern.Length && char.IsAsciiLetterLower(pattern[position]))
            {
                position++;
            }
            var name = pattern[start..position];
            if (position + 1 >= pattern.Length || pattern[position] != ':' || pattern[position + 1] != ']')
            {
                throw Error("POSIX character class must be terminated by :]");
            }
            position += 2;
            var set = PosixSet(name) ?? throw Error($"unknown POSIX character class '{name}'");
            return negated ? Complement(set) : set;
        }

        private string ParseEscape(State state)
        {
            if (position >= pattern.Length)
            {
                throw Error("\\ at end of pattern");
            }
            var kind = pattern[position++];
            switch (kind)
            {
                case 'd':
                    return EmitByteClass(DigitSet());
                case 'D':
                    return EmitByteClass(Complement(DigitSet()));
                case 'w':
                    return EmitByteClass(WordSet());
                case 'W':
                    return EmitByteClass(Complement(WordSet()));
                case 's':
                    return EmitByteClass(SpaceSet());
                case 'S':
                    return EmitByteClass(Complement(SpaceSet()));
                case 'h':
                    return EmitByteClass(HorizontalSet());
                case 'H':
                    return EmitByteClass(Complement(HorizontalSet()));
                case 'v':
                    return EmitByteClass(VerticalSet());
                case 'V':
                    return EmitByteClass(Complement(VerticalSet()));
                case 'b':
                    return "(?:(?<!" + AsciiWordClass + ")(?=" + AsciiWordClass + ")|(?<=" + AsciiWordClass + ")(?!" + AsciiWordClass + "))";
                case 'B':
                    return "(?:(?<=" + AsciiWordClass + ")(?=" + AsciiWordClass + ")|(?<!" + AsciiWordClass + ")(?!" + AsciiWordClass + "))";
                case 'A':
                    return "\\A";
                case 'z':
                    return "\\z";
                case 'Z':
                    return "\\Z";
                case 'G':
                    return "\\A";
                case 'Q':
                    return ParseQuoted(state);
                case 'E':
                    return Literal('E', state);
                case 'a':
                    return Literal((char)0x07, state);
                case 'e':
                    return Literal((char)0x1B, state);
                case 'f':
                    return Literal((char)0x0C, state);
                case 'n':
                    return Literal((char)0x0A, state);
                case 'r':
                    return Literal((char)0x0D, state);
                case 't':
                    return Literal((char)0x09, state);
                case 'c':
                    return Literal((char)ParseControl(), state);
                case 'x':
                    return Literal((char)ParseHexEscape(), state);
                case 'o':
                    return Literal((char)ParseOctalBraces(), state);
                case 'N':
                    if (position < pattern.Length && pattern[position] == '{')
                    {
                        throw Error("\\N{U+...} is not supported");
                    }
                    return EmitByteClass(AllButNewline());
                case 'R':
                    return "(?:\\u000D\\u000A|[\\u000A\\u000B\\u000C\\u000D\\u0085])";
                case 'C':
                    return EmitByteClass(AllBytes());
                case 'X':
                case 'K':
                    throw Error($"unsupported PCRE2 escape \\{kind}");
                case 'p':
                case 'P':
                    return ParseProperty(state, kind == 'P');
                case 'k':
                    return ParseNamedBackReference();
                case 'g':
                    return ParseGReference();
                case '0':
                    return Literal((char)ParseOctalDigits('0'), state);
                case '1':
                case '2':
                case '3':
                case '4':
                case '5':
                case '6':
                case '7':
                case '8':
                case '9':
                    return ParseNumericEscape(kind, state);
                default:
                    if (char.IsAsciiLetter(kind) || kind == '_')
                    {
                        throw Error($"unsupported PCRE2 escape \\{kind}");
                    }
                    return Literal(kind, state);
            }
        }

        private string ParseNumericEscape(char first, State state)
        {
            var start = position - 1;
            while (position < pattern.Length && char.IsAsciiDigit(pattern[position]))
            {
                position++;
            }
            var digits = pattern[start..position];
            if (int.TryParse(digits, NumberStyles.None, CultureInfo.InvariantCulture, out var number) && number <= groups.Count)
            {
                return ResolveNumericBackReference(number);
            }
            if (digits.Length == 1)
            {
                throw Error($"reference to non-existent subpattern {digits}");
            }
            position = start + 1;
            if (first is >= '1' and <= '7')
            {
                return Literal((char)ParseOctalDigits(first), state);
            }
            throw Error($"reference to non-existent subpattern {digits}");
        }

        private string ParseNamedBackReference()
        {
            if (position >= pattern.Length || (pattern[position] != '<' && pattern[position] != '\'' && pattern[position] != '{'))
            {
                throw Error("invalid \\k back reference");
            }
            var open = pattern[position++];
            var close = open switch { '<' => '>', '\'' => '\'', _ => '}' };
            var content = ReadName(close);
            if (int.TryParse(content, NumberStyles.None, CultureInfo.InvariantCulture, out var number))
            {
                return ResolveNumericBackReference(number);
            }
            return ResolveNamedBackReference(content);
        }

        private string ParseGReference()
        {
            if (position >= pattern.Length || pattern[position] != '{')
            {
                throw Error("subroutine calls are not supported");
            }
            position++;
            var content = ReadName('}');
            if (content.StartsWith('-'))
            {
                if (!int.TryParse(content[1..], NumberStyles.None, CultureInfo.InvariantCulture, out var relative))
                {
                    throw Error("invalid relative back reference");
                }
                return ResolveNumericBackReference(groups.Count + 1 - relative);
            }
            if (int.TryParse(content, NumberStyles.None, CultureInfo.InvariantCulture, out var number))
            {
                return ResolveNumericBackReference(number);
            }
            return ResolveNamedBackReference(content);
        }

        private string ResolveNumericBackReference(int number)
        {
            if (number < 1 || number > groups.Count)
            {
                throw Error($"reference to non-existent subpattern {number}");
            }
            var group = groups[number - 1];
            return group.Name is not null ? "\\k<" + group.Name + ">" : "\\" + group.DotNetNumber.ToString(CultureInfo.InvariantCulture);
        }

        private string ResolveNamedBackReference(string name)
        {
            return namedGroups.TryGetValue(name, out var group)
                ? "\\k<" + group.Name + ">"
                : throw Error($"reference to non-existent named group '{name}'");
        }

        private string ParseQuoted(State state)
        {
            var builder = new StringBuilder();
            while (position < pattern.Length)
            {
                if (pattern[position] == '\\' && position + 1 < pattern.Length && pattern[position + 1] == 'E')
                {
                    position += 2;
                    break;
                }
                builder.Append(Literal(pattern[position++], state));
            }
            return builder.ToString();
        }

        private string ParseProperty(State state, bool negated)
        {
            var (name, innerNegated) = ReadPropertyName();
            negated ^= innerNegated;
            var special = PropertySpecialSet(name);
            if (special is not null)
            {
                var set = state.IgnoreCase ? FoldSet(special) : special;
                return EmitByteClass(negated ? Complement(set) : set);
            }
            var resolved = ResolvePropertyName(name);
            var expression = (negated ? "\\P{" : "\\p{") + resolved + "}";
            return state.IgnoreCase ? "(?i:" + expression + ")" : expression;
        }

        private (string Name, bool Negated) ReadPropertyName()
        {
            if (position >= pattern.Length || pattern[position] != '{')
            {
                throw Error("\\p and \\P require a braced property name");
            }
            position++;
            var negated = false;
            if (position < pattern.Length && pattern[position] == '^')
            {
                negated = true;
                position++;
            }
            var start = position;
            while (position < pattern.Length && pattern[position] != '}')
            {
                position++;
            }
            if (position >= pattern.Length)
            {
                throw Error("missing } after property name");
            }
            var name = pattern[start..position];
            position++;
            return (name, negated);
        }

        private static readonly HashSet<string> CategoryNames = new(StringComparer.Ordinal)
        {
            "L", "Lu", "Ll", "Lt", "Lm", "Lo", "M", "Mn", "Mc", "Me", "N", "Nd", "Nl", "No",
            "P", "Pc", "Pd", "Ps", "Pe", "Pi", "Pf", "Po", "S", "Sm", "Sc", "Sk", "So",
            "Z", "Zs", "Zl", "Zp", "C", "Cc", "Cf", "Cs", "Co", "Cn",
        };

        private static readonly Dictionary<string, string> LongCategoryNames = new(StringComparer.Ordinal)
        {
            ["Letter"] = "L",
            ["UppercaseLetter"] = "Lu",
            ["LowercaseLetter"] = "Ll",
            ["TitlecaseLetter"] = "Lt",
            ["ModifierLetter"] = "Lm",
            ["OtherLetter"] = "Lo",
            ["Mark"] = "M",
            ["NonspacingMark"] = "Mn",
            ["SpacingMark"] = "Mc",
            ["EnclosingMark"] = "Me",
            ["Number"] = "N",
            ["DecimalDigitNumber"] = "Nd",
            ["LetterNumber"] = "Nl",
            ["OtherNumber"] = "No",
            ["Punctuation"] = "P",
            ["ConnectorPunctuation"] = "Pc",
            ["DashPunctuation"] = "Pd",
            ["OpenPunctuation"] = "Ps",
            ["ClosePunctuation"] = "Pe",
            ["InitialQuotePunctuation"] = "Pi",
            ["FinalQuotePunctuation"] = "Pf",
            ["OtherPunctuation"] = "Po",
            ["Symbol"] = "S",
            ["MathSymbol"] = "Sm",
            ["CurrencySymbol"] = "Sc",
            ["ModifierSymbol"] = "Sk",
            ["OtherSymbol"] = "So",
            ["Separator"] = "Z",
            ["SpaceSeparator"] = "Zs",
            ["LineSeparator"] = "Zl",
            ["ParagraphSeparator"] = "Zp",
            ["Other"] = "C",
            ["Control"] = "Cc",
            ["Format"] = "Cf",
            ["Surrogate"] = "Cs",
            ["PrivateUse"] = "Co",
            ["OtherNotAssigned"] = "Cn",
        };

        private static string ResolvePropertyName(string name)
        {
            if (LongCategoryNames.TryGetValue(name, out var shortName))
            {
                return shortName;
            }
            if (name.Length == 0)
            {
                throw new SelinuxRegexTranslationException("empty property name.");
            }
            foreach (var value in name)
            {
                if (!char.IsAsciiLetterOrDigit(value) && value != '_')
                {
                    throw new SelinuxRegexTranslationException($"unsupported property '\\p{{{name}}}'");
                }
            }
            if (CategoryNames.Contains(name) || name.StartsWith("Is", StringComparison.Ordinal))
            {
                return name;
            }
            return "Is" + name;
        }

        private static bool[]? PropertySpecialSet(string name)
        {
            return name switch
            {
                "Xan" => PosixSet("alnum"),
                "Xps" or "Xsp" => SpaceSet(),
                "Xwd" => WordSet(),
                "Any" or "Assigned" => AllBytes(),
                "Unassigned" => new bool[256],
                "ASCII" => Ranges((0x00, 0x7F)),
                "XDigit" => PosixSet("xdigit"),
                _ => null,
            };
        }

        private string ReadName(char terminator)
        {
            var start = position;
            while (position < pattern.Length && pattern[position] != terminator)
            {
                position++;
            }
            if (position >= pattern.Length)
            {
                throw Error("missing closing delimiter for group or reference name");
            }
            var name = pattern[start..position];
            position++;
            if (name.Length == 0)
            {
                throw Error("empty group or reference name");
            }
            return name;
        }

        private int ParseControl()
        {
            if (position >= pattern.Length)
            {
                throw Error("\\c at end of pattern");
            }
            var value = pattern[position++];
            if (value >= 'a' && value <= 'z')
            {
                value = (char)(value - 32);
            }
            if (value < 0x20 || value > 0x7E)
            {
                throw Error("invalid \\c control escape");
            }
            return value ^ 0x40;
        }

        private int ParseHexEscape()
        {
            if (position < pattern.Length && pattern[position] == '{')
            {
                position++;
                var start = position;
                var value = 0;
                while (position < pattern.Length && pattern[position] != '}')
                {
                    var digit = HexValue(pattern[position]);
                    if (digit < 0)
                    {
                        throw Error("invalid hexadecimal escape");
                    }
                    value = checked(value * 16 + digit);
                    position++;
                }
                if (position >= pattern.Length || position == start)
                {
                    throw Error("invalid hexadecimal escape");
                }
                position++;
                if (value > 0xFF)
                {
                    throw Error("character code in \\x{} is greater than 255 in byte mode");
                }
                return value;
            }
            var count = 0;
            var result = 0;
            while (position < pattern.Length && count < 2)
            {
                var digit = HexValue(pattern[position]);
                if (digit < 0)
                {
                    break;
                }
                result = result * 16 + digit;
                position++;
                count++;
            }
            if (count == 0)
            {
                throw Error("\\x is not followed by hexadecimal digits");
            }
            return result;
        }

        private int ParseOctalBraces()
        {
            if (position >= pattern.Length || pattern[position] != '{')
            {
                throw Error("\\o requires a braced octal value");
            }
            position++;
            var start = position;
            var value = 0;
            while (position < pattern.Length && pattern[position] != '}')
            {
                var digit = pattern[position] - '0';
                if (digit < 0 || digit > 7)
                {
                    throw Error("invalid octal escape");
                }
                value = checked(value * 8 + digit);
                position++;
            }
            if (position >= pattern.Length || position == start)
            {
                throw Error("invalid octal escape");
            }
            position++;
            if (value > 0xFF)
            {
                throw Error("character code in \\o{} is greater than 255 in byte mode");
            }
            return value;
        }

        private int ParseOctalDigits(char first)
        {
            var value = first - '0';
            var count = 1;
            while (position < pattern.Length && count < 3 && pattern[position] >= '0' && pattern[position] <= '7')
            {
                value = value * 8 + (pattern[position] - '0');
                position++;
                count++;
            }
            if (value > 0xFF)
            {
                throw Error("octal character code is greater than 255 in byte mode");
            }
            return value;
        }

        private string ApplyQuantifier(string atom, State state)
        {
            var current = pattern[position];
            var quantifier = current is '*' or '+' or '?' ? current.ToString() : ParseBraceQuantifier();
            if (current is '*' or '+' or '?')
            {
                position++;
            }
            var lazy = false;
            var possessive = false;
            if (position < pattern.Length)
            {
                if (pattern[position] == '?')
                {
                    lazy = true;
                    position++;
                }
                else if (pattern[position] == '+')
                {
                    possessive = true;
                    position++;
                }
            }
            if (IsLookaround(atom))
            {
                return QuantifierMinimum(quantifier) == 0 ? "(?:)" : atom;
            }
            if (possessive)
            {
                return "(?:" + atom + quantifier + ")";
            }
            return atom + quantifier + (lazy ^ state.Ungreedy ? "?" : string.Empty);
        }

        private static bool IsLookaround(string atom)
        {
            return atom.StartsWith("(?=", StringComparison.Ordinal) || atom.StartsWith("(?!", StringComparison.Ordinal)
                || atom.StartsWith("(?<=", StringComparison.Ordinal) || atom.StartsWith("(?<!", StringComparison.Ordinal);
        }

        private static int QuantifierMinimum(string quantifier)
        {
            if (quantifier is "*" or "?" or "{0}" || quantifier.StartsWith("{0,", StringComparison.Ordinal))
            {
                return 0;
            }
            if (quantifier == "+")
            {
                return 1;
            }
            if (quantifier.StartsWith('{'))
            {
                var end = quantifier.IndexOfAny([',', '}']);
                if (end > 1 && int.TryParse(quantifier[1..end], NumberStyles.None, CultureInfo.InvariantCulture, out var minimum))
                {
                    return minimum;
                }
            }
            return 1;
        }

        private string ParseBraceQuantifier()
        {
            var cursor = position + 1;
            var minimumStart = cursor;
            while (cursor < pattern.Length && char.IsAsciiDigit(pattern[cursor]))
            {
                cursor++;
            }
            var minimumText = pattern[minimumStart..cursor];
            var hasComma = cursor < pattern.Length && pattern[cursor] == ',';
            var maximumText = string.Empty;
            if (hasComma)
            {
                cursor++;
                var maximumStart = cursor;
                while (cursor < pattern.Length && char.IsAsciiDigit(pattern[cursor]))
                {
                    cursor++;
                }
                maximumText = pattern[maximumStart..cursor];
            }
            var minimum = minimumText.Length == 0 ? 0 : ParseQuantifierNumber(minimumText);
            int? maximum = maximumText.Length == 0 ? null : ParseQuantifierNumber(maximumText);
            if (maximum is not null && maximum < minimum)
            {
                throw Error("numbers out of order in {} quantifier");
            }
            position = cursor + 1;
            var builder = new StringBuilder();
            builder.Append('{').Append(minimum.ToString(CultureInfo.InvariantCulture));
            if (hasComma)
            {
                builder.Append(',');
                if (maximum is not null)
                {
                    builder.Append(maximum.Value.ToString(CultureInfo.InvariantCulture));
                }
            }
            builder.Append('}');
            return builder.ToString();
        }

        private int ParseQuantifierNumber(string text)
        {
            if (!int.TryParse(text, NumberStyles.None, CultureInfo.InvariantCulture, out var value) || value > 65535)
            {
                throw Error("number too big in {} quantifier");
            }
            return value;
        }

        private bool MatchesBraceQuantifierSyntax()
        {
            if (position >= pattern.Length || pattern[position] != '{')
            {
                return false;
            }
            var cursor = position + 1;
            var digits = 0;
            while (cursor < pattern.Length && char.IsAsciiDigit(pattern[cursor]))
            {
                cursor++;
                digits++;
            }
            if (cursor < pattern.Length && pattern[cursor] == '}')
            {
                return digits > 0;
            }
            if (cursor >= pattern.Length || pattern[cursor] != ',')
            {
                return false;
            }
            cursor++;
            var maximumDigits = 0;
            while (cursor < pattern.Length && char.IsAsciiDigit(pattern[cursor]))
            {
                cursor++;
                maximumDigits++;
            }
            return cursor < pattern.Length && pattern[cursor] == '}' && digits + maximumDigits > 0;
        }

        private bool IsQuantifierStart()
        {
            if (position >= pattern.Length)
            {
                return false;
            }
            var current = pattern[position];
            return current is '*' or '+' or '?' || current == '{' && MatchesBraceQuantifierSyntax();
        }

        private void SkipExtended(State state)
        {
            if (!state.Extended)
            {
                return;
            }
            while (position < pattern.Length)
            {
                if (IsAsciiSpace(pattern[position]))
                {
                    position++;
                    continue;
                }
                if (pattern[position] == '#')
                {
                    while (position < pattern.Length && pattern[position] != '\n')
                    {
                        position++;
                    }
                    continue;
                }
                break;
            }
        }

        private void Expect(char expected)
        {
            if (position >= pattern.Length || pattern[position] != expected)
            {
                throw Error("missing closing parenthesis");
            }
            position++;
        }

        private SelinuxRegexTranslationException Error(string message)
        {
            return new SelinuxRegexTranslationException($"{message} at offset {position} in pattern '{pattern}'.");
        }

        private static bool IsAsciiSpace(char value)
        {
            return value is ' ' or '\t' or '\n' or '\u000B' or '\f' or '\r';
        }

        private static string Literal(char value, State state)
        {
            return state.IgnoreCase ? EmitByteClass(FoldSingle(value)) : EscapeCode(value);
        }

        private static int HexValue(char value)
        {
            if (value >= '0' && value <= '9')
            {
                return value - '0';
            }
            if (value >= 'a' && value <= 'f')
            {
                return value - 'a' + 10;
            }
            if (value >= 'A' && value <= 'F')
            {
                return value - 'A' + 10;
            }
            return -1;
        }
    }

    private readonly record struct GroupInfo(string? Name, int PcreNumber, int DotNetNumber);

    private readonly record struct ClassItem(int Value, bool IsSet, bool[]? Set, string? Property)
    {
        internal static ClassItem Single(int value) => new(value, false, null, null);
        internal static ClassItem FromSet(bool[] set) => new(0, true, set, null);
        internal static ClassItem FromProperty(string property) => new(0, false, null, property);
    }

    private static bool[] FoldSingle(char value)
    {
        var set = new bool[256];
        set[value] = true;
        return FoldSet(set);
    }

    private static bool[] FoldSet(bool[] source)
    {
        var result = (bool[])source.Clone();
        for (var value = 0; value < 256; value++)
        {
            if (!source[value])
            {
                continue;
            }
            if (value >= 'a' && value <= 'z')
            {
                result[value - 32] = true;
            }
            else if (value >= 'A' && value <= 'Z')
            {
                result[value + 32] = true;
            }
        }
        return result;
    }

    private static string EscapeCode(char value)
    {
        return "\\u" + ((int)value).ToString("X4", CultureInfo.InvariantCulture);
    }

    private static string EmitByteClass(bool[] set)
    {
        var builder = new StringBuilder(32);
        var any = false;
        var index = 0;
        while (index < 256)
        {
            if (!set[index])
            {
                index++;
                continue;
            }
            var start = index;
            while (index < 256 && set[index])
            {
                index++;
            }
            if (!any)
            {
                builder.Append('[');
                any = true;
            }
            builder.Append(EscapeCode((char)start));
            if (index - 1 > start)
            {
                builder.Append('-');
                builder.Append(EscapeCode((char)(index - 1)));
            }
        }
        if (!any)
        {
            return "(?!)";
        }
        builder.Append(']');
        return builder.ToString();
    }

    private static void AppendRawRanges(StringBuilder builder, bool[] set)
    {
        var index = 0;
        while (index < 256)
        {
            if (!set[index])
            {
                index++;
                continue;
            }
            var start = index;
            while (index < 256 && set[index])
            {
                index++;
            }
            builder.Append(EscapeCode((char)start));
            if (index - 1 > start)
            {
                builder.Append('-');
                builder.Append(EscapeCode((char)(index - 1)));
            }
        }
    }

    private static bool[] AllBytes()
    {
        var set = new bool[256];
        Array.Fill(set, true);
        return set;
    }

    private static bool[] AllButNewline()
    {
        var set = AllBytes();
        set[0x0A] = false;
        return set;
    }

    private static bool[] DigitSet() => Ranges((0x30, 0x39));
    private static bool[] WordSet() => Ranges((0x30, 0x39), (0x41, 0x5A), (0x5F, 0x5F), (0x61, 0x7A));
    private static bool[] SpaceSet() => Ranges((0x09, 0x0D), (0x20, 0x20));
    private static bool[] HorizontalSet() => Ranges((0x09, 0x09), (0x20, 0x20), (0xA0, 0xA0));
    private static bool[] VerticalSet() => Ranges((0x0A, 0x0D), (0x85, 0x85));

    private static bool[]? PosixSet(string name)
    {
        return name switch
        {
            "alnum" => Ranges((0x30, 0x39), (0x41, 0x5A), (0x61, 0x7A)),
            "alpha" => Ranges((0x41, 0x5A), (0x61, 0x7A)),
            "ascii" => Ranges((0x00, 0x7F)),
            "blank" => Ranges((0x09, 0x09), (0x20, 0x20)),
            "cntrl" => Ranges((0x00, 0x1F), (0x7F, 0x7F)),
            "digit" => Ranges((0x30, 0x39)),
            "graph" => Ranges((0x21, 0x7E)),
            "lower" => Ranges((0x61, 0x7A)),
            "print" => Ranges((0x20, 0x7E)),
            "punct" => Ranges((0x21, 0x2F), (0x3A, 0x40), (0x5B, 0x60), (0x7B, 0x7E)),
            "space" => Ranges((0x09, 0x0D), (0x20, 0x20)),
            "upper" => Ranges((0x41, 0x5A)),
            "word" => Ranges((0x30, 0x39), (0x41, 0x5A), (0x5F, 0x5F), (0x61, 0x7A)),
            "xdigit" => Ranges((0x30, 0x39), (0x41, 0x46), (0x61, 0x66)),
            _ => null,
        };
    }

    private static bool[] Ranges(params (int Low, int High)[] ranges)
    {
        var set = new bool[256];
        foreach (var (low, high) in ranges)
        {
            for (var value = low; value <= high; value++)
            {
                set[value] = true;
            }
        }
        return set;
    }

    private static void Merge(bool[] target, bool[] source)
    {
        for (var index = 0; index < 256; index++)
        {
            target[index] |= source[index];
        }
    }

    private static bool[] Complement(bool[] source)
    {
        var result = new bool[256];
        for (var index = 0; index < 256; index++)
        {
            result[index] = !source[index];
        }
        return result;
    }
}