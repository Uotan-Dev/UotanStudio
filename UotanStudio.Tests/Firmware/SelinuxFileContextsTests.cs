using System.Globalization;
using System.Text;
using UotanStudio.FileSystem.Metadata;
using UotanStudio.Tests.TestInfrastructure;
using Xunit;

namespace UotanStudio.Tests.Firmware;

public sealed class SelinuxFileContextsTests : IDisposable
{
    private const string NativeCorpus = """
/system(/.*)? u:object_r:system_file:s0
/system/bin(/.*)? u:object_r:system_bin_file:s0
/system/bin/sh -- u:object_r:shell_exec:s0
/system/bin/foo -d u:object_r:foo_dir:s0
/system/bin/[0-9]+ -- u:object_r:digit_file:s0
/system/etc/[a-z]+\.conf -- u:object_r:conf_file:s0
/system/lib(64)?/.*\.so -- u:object_r:system_lib_file:s0
/vendor/bin/hw/.* -d u:object_r:hw_dir:s0
/vendor/bin/hw/.* -c u:object_r:hw_char:s0
/vendor/bin/hw/.* -b u:object_r:hw_block:s0
/vendor/bin/hw/.* -s u:object_r:hw_socket:s0
/vendor/bin/hw/.* -p u:object_r:hw_fifo:s0
/vendor/bin/hw/.* -l u:object_r:hw_symlink:s0
/vendor/bin/hw/.* -- u:object_r:hw_regular:s0
/product(/.*)? u:object_r:product_file:s0
/data/.* u:object_r:data_file:s0
/data/.* u:object_r:data_override:s0
/tmp(/.*)? <<none>>
/tmp/keep(/.*)? u:object_r:keep_file:s0
/alternation/foo|bar u:object_r:alt_quirk:s0
/group/(vendor|system)/bin/.* u:object_r:grouped:s0
/dot/\.hidden(/.*)? u:object_r:hidden:s0
/plus/a+b -- u:object_r:plus_file:s0
/star/ab*c -- u:object_r:star_file:s0
/opt/(ab)?cd -- u:object_r:opt_optional:s0
/case/System(/.*)? u:object_r:case_sensitive:s0
/igroup/(?i)CaseFile -- u:object_r:ignored_case:s0
/quote/\Qa+b\E -- u:object_r:quoted:s0
/percent/[^/]+/end -- u:object_r:neg_class:s0
/hex/\x41B -- u:object_r:hex_ab:s0
/oct/\101B -- u:object_r:oct_ab:s0
/nested/(a(b|c)d)+ -- u:object_r:nested:s0
/class/[a-c-e] -- u:object_r:class_dash:s0
/class/[]a] -- u:object_r:class_bracket:s0
/class/[^\]]+ -- u:object_r:class_not_bracket:s0
/lazy/a.*?b -- u:object_r:lazy:s0
/poss/a++b -- u:object_r:possessive:s0
/poss2/a*+b -- u:object_r:possessive2:s0
/brace/a{ -- u:object_r:brace_literal:s0
/brace2/a{,2} -- u:object_r:brace_upto2:s0
/brace3/a{1,2} -- u:object_r:brace_1_2:s0
/back/(ab)\1 -- u:object_r:backref:s0
/backref/(a)(b)\2\1 -- u:object_r:backref2:s0
/look/(?=foo)foo.* -- u:object_r:lookahead:s0
/lookb/(?<=x)y -- u:object_r:lookbehind:s0
/atomic/(?>a+)b -- u:object_r:atomic:s0
/empty/(a|)b -- u:object_r:empty_alt:s0
/posix/[[:digit:]]+ -- u:object_r:posix_digit:s0
/posix/[[:alpha:]]+ -- u:object_r:posix_alpha:s0
/posix/[^[:digit:]]+ -- u:object_r:posix_not_digit:s0
/boundary/\bword\b -- u:object_r:word_boundary:s0
/esc/\d+\w+ -- u:object_r:esc_shorthand:s0
/sp/a\sb -- u:object_r:with_space:s0
/notnl/a\Nb -- u:object_r:not_newline:s0
/prop/\p{L}+ -- u:object_r:letters:s0
/propn/\p{^L}+ -- u:object_r:non_letters:s0
/stem/one/two/.* u:object_r:stem_rule:s0
/single u:object_r:single_exact:s0
/dup/same -- u:object_r:dup_first:s0
/dup/same -d u:object_r:dup_dir:s0
/dup/same -- u:object_r:dup_last:s0
/exact/stem/exact -- u:object_r:first_exact:s0
/exact/stem/exact -- u:object_r:second_exact:s0
/bytes/.. -- u:object_r:two_bytes:s0
/bytes/. -- u:object_r:one_byte:s0
/starline(/.*)? u:object_r:starline:s0
""";

    private const string NativeTable = """
0|/system|FOUND|u:object_r:system_file:s0
0|/system/|FOUND|u:object_r:system_file:s0
0|/system//bin/|FOUND|u:object_r:system_bin_file:s0
0|/system/bin|FOUND|u:object_r:system_bin_file:s0
0|/system/bin/sh|FOUND|u:object_r:shell_exec:s0
33188|/system/bin/sh|FOUND|u:object_r:shell_exec:s0
33261|/system/bin/sh|FOUND|u:object_r:shell_exec:s0
0|/system/bin/foo|FOUND|u:object_r:foo_dir:s0
16877|/system/bin/foo|FOUND|u:object_r:foo_dir:s0
33188|/system/bin/foo|FOUND|u:object_r:system_bin_file:s0
0|/system/bin/123|FOUND|u:object_r:digit_file:s0
33188|/system/bin/123|FOUND|u:object_r:digit_file:s0
0|/system/bin/12a|FOUND|u:object_r:system_bin_file:s0
0|/system/etc/a.conf|FOUND|u:object_r:conf_file:s0
0|/system/etc/A.conf|FOUND|u:object_r:system_file:s0
0|/system/etc/ab.conf|FOUND|u:object_r:conf_file:s0
0|/system/etc/a.conf.bak|FOUND|u:object_r:system_file:s0
0|/system/lib/a.so|FOUND|u:object_r:system_lib_file:s0
0|/system/lib64/a.so|FOUND|u:object_r:system_lib_file:s0
0|/system/lib/a.so.1|FOUND|u:object_r:system_file:s0
0|/system/lib64/a.so.1|FOUND|u:object_r:system_file:s0
0|/vendor/bin/hw/foo|FOUND|u:object_r:hw_regular:s0
16877|/vendor/bin/hw/foo|FOUND|u:object_r:hw_dir:s0
86016|/vendor/bin/hw/foo|ENOENT|
81920|/vendor/bin/hw/foo|FOUND|u:object_r:hw_dir:s0
49152|/vendor/bin/hw/foo|FOUND|u:object_r:hw_socket:s0
4096|/vendor/bin/hw/foo|FOUND|u:object_r:hw_fifo:s0
40960|/vendor/bin/hw/foo|FOUND|u:object_r:hw_symlink:s0
0|/vendor/bin/hw/foo|FOUND|u:object_r:hw_regular:s0
0|/product|FOUND|u:object_r:product_file:s0
0|/product/etc/x|FOUND|u:object_r:product_file:s0
0|/data/x|FOUND|u:object_r:data_override:s0
0|/data|ENOENT|
0|/tmp|ENOENT|
0|/tmp/x|ENOENT|
0|/tmp/keep|FOUND|u:object_r:keep_file:s0
0|/tmp/keep/x|FOUND|u:object_r:keep_file:s0
0|/alternation/foo|FOUND|u:object_r:alt_quirk:s0
0|/alternation/foobar|FOUND|u:object_r:alt_quirk:s0
0|/alternation/xbar|FOUND|u:object_r:alt_quirk:s0
0|bar|ENOENT|
0|/alternation/foo/extra|FOUND|u:object_r:alt_quirk:s0
0|/group/vendor/bin/x|FOUND|u:object_r:grouped:s0
0|/group/system/bin/x|FOUND|u:object_r:grouped:s0
0|/group/other/bin/x|ENOENT|
0|/dot/.hidden/file|FOUND|u:object_r:hidden:s0
0|/dot/.hidden|FOUND|u:object_r:hidden:s0
0|/dot/xhidden/file|ENOENT|
0|/plus/aab|FOUND|u:object_r:plus_file:s0
0|/plus/ab|FOUND|u:object_r:plus_file:s0
0|/plus/a+b|ENOENT|
0|/star/abc|FOUND|u:object_r:star_file:s0
0|/star/ac|FOUND|u:object_r:star_file:s0
0|/star/abbbc|FOUND|u:object_r:star_file:s0
0|/opt/cd|FOUND|u:object_r:opt_optional:s0
0|/opt/abcd|FOUND|u:object_r:opt_optional:s0
0|/opt/aabcd|ENOENT|
0|/case/System/x|FOUND|u:object_r:case_sensitive:s0
0|/case/system/x|ENOENT|
0|/igroup/CaseFile|FOUND|u:object_r:ignored_case:s0
0|/igroup/casefile|FOUND|u:object_r:ignored_case:s0
0|/igroup/CASEFILE|FOUND|u:object_r:ignored_case:s0
0|/igroup/CaseFilex|ENOENT|
0|/igroup/XCaseFile|ENOENT|
0|/quote/a+b|FOUND|u:object_r:quoted:s0
0|/quote/aab|ENOENT|
0|/percent/abc/end|FOUND|u:object_r:neg_class:s0
0|/percent/a/b/end|ENOENT|
0|/percent//end|ENOENT|
0|/hex/AB|FOUND|u:object_r:hex_ab:s0
0|/hex/aB|ENOENT|
0|/oct/AB|FOUND|u:object_r:oct_ab:s0
0|/oct/\101B|ENOENT|
0|/nested/ad|ENOENT|
0|/nested/abd|FOUND|u:object_r:nested:s0
0|/nested/abdbd|ENOENT|
0|/nested/acdacd|FOUND|u:object_r:nested:s0
0|/class/b|FOUND|u:object_r:class_not_bracket:s0
0|/class/-|FOUND|u:object_r:class_not_bracket:s0
0|/class/e|FOUND|u:object_r:class_not_bracket:s0
0|/class/d|FOUND|u:object_r:class_not_bracket:s0
0|/class/]|FOUND|u:object_r:class_bracket:s0
0|/class/a|FOUND|u:object_r:class_not_bracket:s0
0|/class/x|FOUND|u:object_r:class_not_bracket:s0
0|/class/xyz|FOUND|u:object_r:class_not_bracket:s0
0|/lazy/axxb|FOUND|u:object_r:lazy:s0
0|/lazy/axx|ENOENT|
0|/poss/aaab|FOUND|u:object_r:possessive:s0
0|/poss/aab|FOUND|u:object_r:possessive:s0
0|/poss/ab|FOUND|u:object_r:possessive:s0
0|/poss2/aaab|FOUND|u:object_r:possessive2:s0
0|/brace/a{|FOUND|u:object_r:brace_literal:s0
0|/brace/a|ENOENT|
0|/brace2/a|FOUND|u:object_r:brace_upto2:s0
0|/brace2/aa|FOUND|u:object_r:brace_upto2:s0
0|/brace2/aaa|ENOENT|
0|/brace2/a{,2}|ENOENT|
0|/brace3/a|FOUND|u:object_r:brace_1_2:s0
0|/brace3/aa|FOUND|u:object_r:brace_1_2:s0
0|/brace3/aaa|ENOENT|
0|/back/abab|FOUND|u:object_r:backref:s0
0|/back/ab|ENOENT|
0|/backref/abba|FOUND|u:object_r:backref2:s0
0|/backref/abab|ENOENT|
0|/look/foobar|FOUND|u:object_r:lookahead:s0
0|/look/xfoo|ENOENT|
0|/lookb/xy|ENOENT|
0|/lookb/xz|ENOENT|
0|/lookb/y|ENOENT|
0|/atomic/aaab|FOUND|u:object_r:atomic:s0
0|/atomic/aab|FOUND|u:object_r:atomic:s0
0|/atomic/b|ENOENT|
0|/empty/b|FOUND|u:object_r:empty_alt:s0
0|/empty/ab|FOUND|u:object_r:empty_alt:s0
0|/empty/xb|ENOENT|
0|/posix/123|FOUND|u:object_r:posix_digit:s0
0|/posix/abc|FOUND|u:object_r:posix_not_digit:s0
0|/posix/12a|ENOENT|
0|/posix/é|FOUND|u:object_r:posix_not_digit:s0
0|/boundary/word|FOUND|u:object_r:word_boundary:s0
0|/boundary/xword|ENOENT|
0|/boundary/wordx|ENOENT|
0|/esc/12ab|FOUND|u:object_r:esc_shorthand:s0
0|/esc/ab12|ENOENT|
0|/esc/12|FOUND|u:object_r:esc_shorthand:s0
0|/sp/a b|FOUND|u:object_r:with_space:s0
0|/sp/ab|ENOENT|
0|/notnl/axb|FOUND|u:object_r:not_newline:s0
0|/prop/abc|FOUND|u:object_r:letters:s0
0|/prop/12|ENOENT|
0|/prop/é|ENOENT|
0|/propn/12|FOUND|u:object_r:non_letters:s0
0|/propn/abc|ENOENT|
0|/stem/one/two/x|FOUND|u:object_r:stem_rule:s0
0|/stem/one/two|ENOENT|
0|/stem/one|ENOENT|
0|/single|FOUND|u:object_r:single_exact:s0
0|/single/|FOUND|u:object_r:single_exact:s0
0|/dup/same|FOUND|u:object_r:dup_last:s0
16877|/dup/same|FOUND|u:object_r:dup_dir:s0
0|/exact/stem/exact|FOUND|u:object_r:second_exact:s0
0|/bytes/a|FOUND|u:object_r:one_byte:s0
0|/bytes/é|FOUND|u:object_r:two_bytes:s0
0|/bytes/ab|FOUND|u:object_r:two_bytes:s0
0|/bytes/abc|ENOENT|
0|/starline|FOUND|u:object_r:starline:s0
0|/starline/x|FOUND|u:object_r:starline:s0
0|system/bin/sh|ENOENT|
0|//system//bin//sh|FOUND|u:object_r:shell_exec:s0
0|/system/bin/sh/|FOUND|u:object_r:shell_exec:s0
0|/system/../etc/x|FOUND|u:object_r:system_file:s0
0||EINVAL|
0|/system/bin/sh/..|FOUND|u:object_r:system_bin_file:s0
0|/System/bin/sh|ENOENT|
0|/system/bin/SH|FOUND|u:object_r:system_bin_file:s0
""";

    private const string MultiFirst = """
/system(/.*)? u:object_r:a_system:s0
/vendor/bin/.* -d u:object_r:a_vendor_dir:s0
/shared(/.*)? u:object_r:a_shared:s0
/regex/only(/.*)? u:object_r:a_regex:s0
""";

    private const string MultiSecond = """
/vendor/bin/.* u:object_r:b_vendor_any:s0
/shared/exact -- u:object_r:b_shared_exact:s0
/system/bin/sh -- u:object_r:b_shell:s0
/regex/only/later -- u:object_r:b_regex_later:s0
/exact/earlier -- u:object_r:b_exact_earlier:s0
""";

    private const string MultiThird = """
/exact/earlier -- u:object_r:c_exact_later:s0
""";

    private const string MultiTable = """
0|/system|FOUND|u:object_r:a_system:s0
0|/system/bin/sh|FOUND|u:object_r:b_shell:s0
0|/system/bin/other|FOUND|u:object_r:a_system:s0
0|/system/bin/sh/|FOUND|u:object_r:b_shell:s0
0|/vendor/bin/x|FOUND|u:object_r:b_vendor_any:s0
16877|/vendor/bin/x|FOUND|u:object_r:b_vendor_any:s0
33188|/vendor/bin/x|FOUND|u:object_r:b_vendor_any:s0
0|/vendor/bin/x/y|FOUND|u:object_r:b_vendor_any:s0
0|/shared/a|FOUND|u:object_r:a_shared:s0
0|/shared/exact|FOUND|u:object_r:b_shared_exact:s0
33188|/shared/exact|FOUND|u:object_r:b_shared_exact:s0
16877|/shared/exact|FOUND|u:object_r:a_shared:s0
0|/shared/exact/sub|FOUND|u:object_r:a_shared:s0
0|/regex/only/a|FOUND|u:object_r:a_regex:s0
0|/regex/only/later|FOUND|u:object_r:b_regex_later:s0
0|/regex/only/later/x|FOUND|u:object_r:a_regex:s0
0|/exact/earlier|FOUND|u:object_r:c_exact_later:s0
0|/exact/earlier/|FOUND|u:object_r:c_exact_later:s0
0|/unmatched|ENOENT|
""";

    private readonly TempDirectory temp = new();

    public void Dispose()
    {
        temp.Dispose();
    }

    private string WritePolicy(string name, params string[] lines)
    {
        return temp.Write(name, string.Join("\n", lines.Select(line => line.Replace("\r\n", "\n"))) + "\n");
    }

    private static void WriteCString(BinaryWriter writer, string value)
    {
        var bytes = Encoding.Latin1.GetBytes(value);
        writer.Write((uint)(bytes.Length + 1));
        writer.Write(bytes);
        writer.Write((byte)0);
    }

    private static void WritePascalString(BinaryWriter writer, string value)
    {
        var bytes = Encoding.Latin1.GetBytes(value);
        writer.Write((uint)bytes.Length);
        writer.Write(bytes);
    }

    private static byte[] BuildBinary(string[] stems,
        (string Context, string Regex, uint Mode, int StemId, uint MetaChars, uint PrefixLength, byte[] Pcre)[] rules,
        uint version = 5, string regexVersion = "10.49 2026-09-28", string arch = "8-8-el")
    {
        using var stream = new MemoryStream();
        using var writer = new BinaryWriter(stream, Encoding.Latin1, leaveOpen: true);
        writer.Write(0xf97cff8au);
        writer.Write(version);
        if (version >= 2)
        {
            WritePascalString(writer, regexVersion);
            if (version >= 5)
            {
                WritePascalString(writer, arch);
            }
        }
        writer.Write((uint)stems.Length);
        foreach (var stem in stems)
        {
            writer.Write((uint)stem.Length);
            writer.Write(Encoding.Latin1.GetBytes(stem));
            writer.Write((byte)0);
        }
        writer.Write((uint)rules.Length);
        foreach (var rule in rules)
        {
            WriteCString(writer, rule.Context);
            WriteCString(writer, rule.Regex);
            writer.Write(rule.Mode);
            writer.Write(rule.StemId);
            writer.Write(rule.MetaChars);
            if (version >= 4)
            {
                writer.Write(rule.PrefixLength);
            }
            writer.Write((uint)rule.Pcre.Length);
            writer.Write(rule.Pcre);
        }
        return stream.ToArray();
    }

    [Fact]
    public void Lookup_MatchesNativeMultiFilePrecedenceTable()
    {
        var first = temp.Write("multi_a", MultiFirst.Replace("\r\n", "\n") + "\n");
        var second = temp.Write("multi_b", MultiSecond.Replace("\r\n", "\n") + "\n");
        var third = temp.Write("multi_c", MultiThird.Replace("\r\n", "\n") + "\n");
        var engine = SelinuxFileContexts.Open([first, second, third]);
        var rows = MultiTable.Replace("\r\n", "\n").Split('\n', StringSplitOptions.RemoveEmptyEntries);
        var failures = new List<string>();
        foreach (var row in rows)
        {
            var parts = row.Split('|');
            var mode = int.Parse(parts[0], CultureInfo.InvariantCulture);
            var path = parts[1];
            var expected = parts[2];
            var expectedLabel = parts[3];
            var result = engine.Lookup(path, mode);
            if (expected == "FOUND")
            {
                if (result.Status != SelinuxLookupStatus.Found || result.Label != expectedLabel)
                {
                    failures.Add($"{mode}|{path}: expected FOUND {expectedLabel}, got {result.Status} {result.Label}");
                }
            }
            else if (result.Errno != SelinuxLookupResult.Enoent || result.IsFound)
            {
                failures.Add($"{mode}|{path}: expected ENOENT, got {result.Status} errno={result.Errno}");
            }
        }
        Assert.Equal(19, rows.Length);
        Assert.Equal(string.Empty, string.Join(" | ", failures));
    }

    [Fact]
    public void Lookup_MatchesNativeLibselinuxDifferentialTable()
    {
        var policy = temp.Write("parity_file_contexts", NativeCorpus.Replace("\r\n", "\n") + "\n");
        var engine = SelinuxFileContexts.Open(policy);
        var rows = NativeTable.Replace("\r\n", "\n").Split('\n', StringSplitOptions.RemoveEmptyEntries);
        var failures = new List<string>();
        foreach (var row in rows)
        {
            var parts = row.Split('|');
            var mode = int.Parse(parts[0], CultureInfo.InvariantCulture);
            var path = parts[1];
            var expected = parts[2];
            var expectedLabel = parts[3];
            var result = engine.Lookup(path, mode);
            switch (expected)
            {
                case "FOUND":
                    if (result.Status != SelinuxLookupStatus.Found || result.Label != expectedLabel || result.Errno != 0)
                    {
                        failures.Add($"{mode}|{path}: expected FOUND {expectedLabel}, got {result.Status} errno={result.Errno} label={result.Label}");
                    }
                    break;
                case "ENOENT":
                    if (result.Errno != SelinuxLookupResult.Enoent || result.IsFound || result.Status == SelinuxLookupStatus.InvalidKey)
                    {
                        failures.Add($"{mode}|{path}: expected ENOENT, got {result.Status} errno={result.Errno} label={result.Label}");
                    }
                    break;
                default:
                    if (result.Status != SelinuxLookupStatus.InvalidKey || result.Errno != SelinuxLookupResult.Einval)
                    {
                        failures.Add($"{mode}|{path}: expected EINVAL, got {result.Status} errno={result.Errno} label={result.Label}");
                    }
                    break;
            }
        }
        Assert.Equal(155, rows.Length);
        Assert.Equal(string.Empty, string.Join(" | ", failures));
    }

    [Fact]
    public void Open_LoadsTextPolicyAndResolvesTypes()
    {
        var policy = WritePolicy("plat_file_contexts",
            "/system(/.*)? u:object_r:system_file:s0",
            "/vendor(/.*)? u:object_r:vendor_file:s0",
            "/system/bin/sh -- u:object_r:shell_exec:s0",
            "/vendor/bin/.* -d u:object_r:vendor_dir:s0");
        var engine = SelinuxFileContexts.Open(policy);
        Assert.Equal(4, engine.RuleCount);
        Assert.True(engine.TryLookup("/system/bin/sh", 0x81ED, out var label));
        Assert.Equal("u:object_r:shell_exec:s0", label);
        Assert.True(engine.TryLookup("/system/bin/sh", 0x8000, out label));
        Assert.Equal("u:object_r:shell_exec:s0", label);
        Assert.True(engine.TryLookup("/system/bin/sh", 0x4000, out label));
        Assert.Equal("u:object_r:system_file:s0", label);
        Assert.True(engine.TryLookup("/vendor/bin/x", 0x41ED, out label));
        Assert.Equal("u:object_r:vendor_dir:s0", label);
        Assert.True(engine.TryLookup("/vendor/bin/x", 0x8000, out label));
        Assert.Equal("u:object_r:vendor_file:s0", label);
        Assert.True(engine.TryLookup("/vendor/bin/x", 0, out label));
        Assert.Equal("u:object_r:vendor_dir:s0", label);
    }

    [Fact]
    public void Lookup_ExactRulesBeatRegexRulesAcrossFiles()
    {
        var first = WritePolicy("first",
            "/exact/path -- u:object_r:exact_first:s0",
            "/system/bin/.* -- u:object_r:regex_first:s0");
        var second = WritePolicy("second",
            "/system/bin/.* -- u:object_r:regex_second:s0",
            "/exact/path -- u:object_r:exact_second:s0");
        var engine = SelinuxFileContexts.Open([first, second]);
        Assert.Equal("u:object_r:exact_second:s0", engine.Lookup("/exact/path", 0).Label);
        Assert.Equal("u:object_r:regex_second:s0", engine.Lookup("/system/bin/tool", 0).Label);
        var exactOnly = WritePolicy("exact_only", "/exact/only -- u:object_r:exact_only:s0");
        var withLaterRegex = SelinuxFileContexts.Open([exactOnly, second]);
        Assert.Equal("u:object_r:exact_only:s0", withLaterRegex.Lookup("/exact/only", 0).Label);
    }

    [Fact]
    public void Open_ValidateRejectsDuplicatesAndAllowsModeDistinctRules()
    {
        var duplicate = WritePolicy("duplicate",
            "/dup/path -- u:object_r:first:s0",
            "/dup/path -- u:object_r:second:s0");
        Assert.Throws<InvalidDataException>(() => SelinuxFileContexts.Open(duplicate, new SelinuxFileContextsOptions { Validate = true }));
        var modeDistinct = WritePolicy("mode_distinct",
            "/dup/path -- u:object_r:regular:s0",
            "/dup/path -d u:object_r:directory:s0");
        var engine = SelinuxFileContexts.Open(modeDistinct, new SelinuxFileContextsOptions { Validate = true });
        Assert.Equal("u:object_r:directory:s0", engine.Lookup("/dup/path", 0).Label);
        Assert.Equal("u:object_r:regular:s0", engine.Lookup("/dup/path", 0x8000).Label);
        Assert.Equal("u:object_r:directory:s0", engine.Lookup("/dup/path", 0x4000).Label);
        var anyAndTyped = WritePolicy("any_and_typed",
            "/dup/path u:object_r:any:s0",
            "/dup/path -- u:object_r:regular:s0");
        Assert.Throws<InvalidDataException>(() => SelinuxFileContexts.Open(anyAndTyped, new SelinuxFileContextsOptions { Validate = true }));
        var first = WritePolicy("dup_first", "/dup/cross -- u:object_r:first:s0");
        var second = WritePolicy("dup_second", "/dup/cross -- u:object_r:second:s0");
        Assert.Throws<InvalidDataException>(() => SelinuxFileContexts.Open([first, second], new SelinuxFileContextsOptions { Validate = true }));
        var unvalidated = SelinuxFileContexts.Open([first, second]);
        Assert.Equal("u:object_r:second:s0", unvalidated.Lookup("/dup/cross", 0).Label);
        var sameRegex = WritePolicy("same_regex",
            "/dup/same -- u:object_r:first:s0",
            "/dup/same -d u:object_r:dir:s0",
            "/dup/same -- u:object_r:last:s0");
        var sameEngine = SelinuxFileContexts.Open(sameRegex);
        Assert.Equal("u:object_r:last:s0", sameEngine.Lookup("/dup/same", 0).Label);
        Assert.Equal("u:object_r:dir:s0", sameEngine.Lookup("/dup/same", 0x4000).Label);
    }

    [Fact]
    public void Open_SelectsNewestCompanionWithTiesToBinaryAndFallsBackOnFailure()
    {
        var textPath = WritePolicy("select_policy", "/sel(/.*)? u:object_r:text_label:s0");
        var binary = BuildBinary(["/sel"], [("u:object_r:bin_label:s0", "/sel(/.*)?", 0u, -1, 1u, 4u, Array.Empty<byte>())]);
        var binaryPath = temp.WriteBytes("select_policy.bin", binary);
        var baseline = new DateTime(2026, 1, 1, 0, 0, 0, DateTimeKind.Utc);
        File.SetLastWriteTimeUtc(textPath, baseline);
        File.SetLastWriteTimeUtc(binaryPath, baseline.AddMinutes(1));
        var newerBinary = SelinuxFileContexts.Open(textPath);
        Assert.Equal("u:object_r:bin_label:s0", newerBinary.Lookup("/sel/x", 0).Label);
        File.SetLastWriteTimeUtc(textPath, baseline.AddMinutes(2));
        var newerText = SelinuxFileContexts.Open(textPath);
        Assert.Equal("u:object_r:text_label:s0", newerText.Lookup("/sel/x", 0).Label);
        File.SetLastWriteTimeUtc(textPath, baseline);
        File.SetLastWriteTimeUtc(binaryPath, baseline);
        var tied = SelinuxFileContexts.Open(textPath);
        Assert.Equal("u:object_r:bin_label:s0", tied.Lookup("/sel/x", 0).Label);
        var brokenBinary = BuildBinary(["/sel"], [("u:object_r:bin_label:s0", "/sel(/.*)?", 0u, -1, 1u, 4u, Array.Empty<byte>())], version: 6);
        temp.WriteBytes("select_policy.bin", brokenBinary);
        File.SetLastWriteTimeUtc(textPath, baseline);
        File.SetLastWriteTimeUtc(binaryPath, baseline.AddMinutes(5));
        var fallbackToText = SelinuxFileContexts.Open(textPath);
        Assert.Equal("u:object_r:text_label:s0", fallbackToText.Lookup("/sel/x", 0).Label);
        temp.WriteBytes("select_policy.bin", binary);
        File.SetLastWriteTimeUtc(binaryPath, baseline);
        File.WriteAllText(textPath, "broken\n", new UTF8Encoding(false));
        File.SetLastWriteTimeUtc(textPath, baseline.AddMinutes(5));
        var fallbackToBinary = SelinuxFileContexts.Open(textPath);
        Assert.Equal("u:object_r:bin_label:s0", fallbackToBinary.Lookup("/sel/x", 0).Label);
    }

    [Fact]
    public void Lookup_NormalizesKeysAndRejectsInvalidKeys()
    {
        var policy = WritePolicy("normalize",
            "/system(/.*)? u:object_r:system_file:s0",
            "/system/bin(/.*)? u:object_r:system_bin_file:s0",
            "/system/bin/sh -- u:object_r:shell_exec:s0",
            "/single u:object_r:single:s0");
        var engine = SelinuxFileContexts.Open(policy);
        Assert.Equal("u:object_r:shell_exec:s0", engine.Lookup("//system//bin//sh", 0).Label);
        Assert.Equal("u:object_r:shell_exec:s0", engine.Lookup("/system/bin/sh/", 0).Label);
        Assert.Equal("u:object_r:system_file:s0", engine.Lookup("/system/../etc", 0).Label);
        Assert.Equal("u:object_r:system_file:s0", engine.Lookup("/system", 0).Label);
        Assert.Equal("u:object_r:single:s0", engine.Lookup("/single/", 0).Label);
        Assert.Equal(SelinuxLookupStatus.NoMatch, engine.Lookup("system/bin/sh", 0).Status);
        Assert.Equal(SelinuxLookupStatus.NoMatch, engine.Lookup("/System/bin/sh", 0).Status);
        Assert.Equal("u:object_r:system_bin_file:s0", engine.Lookup("/system/bin/SH", 0).Label);
        var empty = engine.Lookup(string.Empty, 0);
        Assert.Equal(SelinuxLookupStatus.InvalidKey, empty.Status);
        Assert.Equal(SelinuxLookupResult.Einval, empty.Errno);
        string? nullKey = null;
        Assert.Equal(SelinuxLookupStatus.InvalidKey, engine.Lookup(nullKey!, 0).Status);
        Assert.Equal(SelinuxLookupResult.Einval, engine.Lookup(nullKey!, 0).Errno);
        Assert.Equal(SelinuxLookupStatus.NoMatch, engine.Lookup("/no/such/path", 0).Status);
        Assert.Equal(SelinuxLookupResult.Enoent, engine.Lookup("/no/such/path", 0).Errno);
    }

    [Fact]
    public void Lookup_DistinguishesExplicitNoneFromMiss()
    {
        var policy = WritePolicy("none_policy",
            "/tmp(/.*)? <<none>>",
            "/tmp/keep(/.*)? u:object_r:keep_file:s0",
            "/override(/.*)? u:object_r:before:s0",
            "/override/secret(/.*)? <<none>>");
        var engine = SelinuxFileContexts.Open(policy);
        var excluded = engine.Lookup("/tmp/other", 0);
        Assert.Equal(SelinuxLookupStatus.Excluded, excluded.Status);
        Assert.Equal(SelinuxLookupResult.Enoent, excluded.Errno);
        Assert.Null(excluded.Label);
        Assert.False(engine.TryLookup("/tmp/other", 0, out var label));
        Assert.Equal(string.Empty, label);
        Assert.Equal(SelinuxLookupStatus.Excluded, engine.LookupDetailed("/override/secret/x", 0, out label).Status);
        Assert.Equal(string.Empty, label);
        Assert.Equal(SelinuxLookupStatus.NoMatch, engine.Lookup("/missing", 0).Status);
        Assert.Equal(SelinuxLookupResult.Enoent, engine.Lookup("/missing", 0).Errno);
        Assert.Equal(SelinuxLookupStatus.Found, engine.Lookup("/tmp/keep/x", 0).Status);
        Assert.Equal("u:object_r:keep_file:s0", engine.Lookup("/tmp/keep/x", 0).Label);
        var found = engine.LookupDetailed("/tmp/keep/x", 0, out var detailedLabel);
        Assert.Equal(SelinuxLookupStatus.Found, found.Status);
        Assert.Equal("u:object_r:keep_file:s0", detailedLabel);
        Assert.Equal(SelinuxLookupStatus.InvalidKey, engine.LookupDetailed(string.Empty, 0, out detailedLabel).Status);
        Assert.Equal(string.Empty, detailedLabel);
    }

    [Fact]
    public void Open_HonorsTypePrefixesAndModeMasking()
    {
        var policy = WritePolicy("types",
            "/typed(/.*)? -b u:object_r:block:s0",
            "/typed(/.*)? -c u:object_r:char:s0",
            "/typed(/.*)? -d u:object_r:dir:s0",
            "/typed(/.*)? -p u:object_r:fifo:s0",
            "/typed(/.*)? -l u:object_r:link:s0",
            "/typed(/.*)? -s u:object_r:socket:s0",
            "/typed(/.*)? -- u:object_r:regular:s0");
        var engine = SelinuxFileContexts.Open(policy);
        Assert.Equal("u:object_r:block:s0", engine.Lookup("/typed/x", 0x61B0).Label);
        Assert.Equal("u:object_r:char:s0", engine.Lookup("/typed/x", 0x21B0).Label);
        Assert.Equal("u:object_r:dir:s0", engine.Lookup("/typed/x", 0x41ED).Label);
        Assert.Equal("u:object_r:fifo:s0", engine.Lookup("/typed/x", 0x11B0).Label);
        Assert.Equal("u:object_r:link:s0", engine.Lookup("/typed/x", 0xA1FF).Label);
        Assert.Equal("u:object_r:socket:s0", engine.Lookup("/typed/x", 0xC1B0).Label);
        Assert.Equal("u:object_r:regular:s0", engine.Lookup("/typed/x", 0x81A4).Label);
        Assert.Equal("u:object_r:regular:s0", engine.Lookup("/typed/x", 0).Label);
    }

    [Fact]
    public void Open_HonorsSidecarsAndBaseOnly()
    {
        var main = WritePolicy("main_policy", "/main(/.*)? u:object_r:main:s0");
        temp.Write("main_policy.local", "/main/special -- u:object_r:local:s0\n");
        temp.Write("main_policy.homedirs", "/main/home/.* u:object_r:home:s0\n");
        var withSidecars = SelinuxFileContexts.Open(main);
        Assert.Equal("u:object_r:local:s0", withSidecars.Lookup("/main/special", 0x8000).Label);
        Assert.Equal("u:object_r:home:s0", withSidecars.Lookup("/main/home/user", 0).Label);
        Assert.Equal("u:object_r:main:s0", withSidecars.Lookup("/main/other", 0).Label);
        var baseOnly = SelinuxFileContexts.Open(main, new SelinuxFileContextsOptions { BaseOnly = true });
        Assert.Equal("u:object_r:main:s0", baseOnly.Lookup("/main/special", 0x8000).Label);
        Assert.Equal("u:object_r:main:s0", baseOnly.Lookup("/main/home/user", 0).Label);
    }

    [Fact]
    public void Open_HonorsSubsetFilter()
    {
        var policy = WritePolicy("subset_policy",
            "/system/bin/.* u:object_r:system_bin:s0",
            "/vendor/bin/.* u:object_r:vendor_bin:s0",
            "/complex/(a|b) u:object_r:complex:s0");
        var subset = SelinuxFileContexts.Open(policy, new SelinuxFileContextsOptions { Subset = "/system" });
        Assert.Equal("u:object_r:system_bin:s0", subset.Lookup("/system/bin/x", 0).Label);
        Assert.Equal(SelinuxLookupStatus.NoMatch, subset.Lookup("/vendor/bin/x", 0).Status);
        Assert.Equal(SelinuxLookupStatus.NoMatch, subset.Lookup("/complex/a", 0).Status);
        Assert.Equal(1, subset.RuleCount);
    }

    [Fact]
    public void Open_LoadsBinaryFileContextsAndSkipsPrecompiledPatterns()
    {
        var binary = BuildBinary(["/blob"],
        [
            ("u:object_r:blob_file:s0", "/blob(/.*)?", 0u, -1, 1u, 5u, new byte[] { 1, 2, 3, 4, 5 }),
            ("u:object_r:blob_dir:s0", "/blob/dir/.*", 0x4000u, 0, 1u, 5u, Array.Empty<byte>()),
            ("u:object_r:blob_exact:s0", "/blob/exact", 0x8000u, -1, 0u, 11u, Array.Empty<byte>()),
            ("<<none>>", "/blob/none", 0u, -1, 0u, 10u, Array.Empty<byte>()),
        ]);
        var path = temp.WriteBytes("binary_policy.bin", binary);
        var engine = SelinuxFileContexts.Open(path);
        Assert.Equal(4, engine.RuleCount);
        Assert.Equal("u:object_r:blob_file:s0", engine.Lookup("/blob/a", 0).Label);
        Assert.Equal("u:object_r:blob_file:s0", engine.Lookup("/blob", 0).Label);
        Assert.Equal("u:object_r:blob_dir:s0", engine.Lookup("/blob/dir/x", 0x4000).Label);
        Assert.Equal("u:object_r:blob_file:s0", engine.Lookup("/blob/dir/x", 0x8000).Label);
        Assert.Equal("u:object_r:blob_exact:s0", engine.Lookup("/blob/exact", 0x8000).Label);
        Assert.Equal("u:object_r:blob_file:s0", engine.Lookup("/blob/exact", 0x4000).Label);
        Assert.Equal(SelinuxLookupStatus.Excluded, engine.Lookup("/blob/none", 0).Status);
    }

    [Fact]
    public void Open_LoadsBinaryWithoutBinSuffixAndIgnoresRegexVersionAndArch()
    {
        var binary = BuildBinary(["/v3"], [("u:object_r:v3_file:s0", "/v3(/.*)?", 0u, -1, 1u, 3u, Array.Empty<byte>())],
            version: 3, regexVersion: "0.0 other-date", arch: "ignored");
        var path = temp.WriteBytes("v3_policy", binary);
        var engine = SelinuxFileContexts.Open(path);
        Assert.Equal("u:object_r:v3_file:s0", engine.Lookup("/v3/x", 0).Label);
    }

    [Fact]
    public void Open_RejectsMalformedBinaryAndUnknownVersions()
    {
        var future = temp.WriteBytes("future.bin", BuildBinary(["/x"], [("u:object_r:x:s0", "/x", 0u, -1, 0u, 2u, Array.Empty<byte>())], version: 6));
        Assert.Throws<InvalidDataException>(() => SelinuxFileContexts.Open(future));
        var empty = temp.WriteBytes("empty.bin", BuildBinary([], [], version: 5));
        Assert.Throws<InvalidDataException>(() => SelinuxFileContexts.Open(empty));
        var truncated = temp.WriteBytes("truncated.bin", BuildBinary(["/x"], [("u:object_r:x:s0", "/x", 0u, -1, 0u, 2u, Array.Empty<byte>())])[..40]);
        Assert.Throws<InvalidDataException>(() => SelinuxFileContexts.Open(truncated));
        var invalidStem = BuildBinary([string.Empty], [("u:object_r:x:s0", "/x", 0u, -1, 0u, 2u, Array.Empty<byte>())]);
        Assert.Throws<InvalidDataException>(() => SelinuxFileContexts.Open(temp.WriteBytes("invalid_stem.bin", invalidStem)));
    }

    [Fact]
    public void Open_IgnoresCommentsWhitespaceAndExtraTokens()
    {
        var path = WritePolicy("quirks",
            "# comment",
            "",
            "   # indented comment",
            "   /spaced u:object_r:spaced:s0   ",
            "/crlf u:object_r:crlf:s0\r",
            "/extra -- u:object_r:extra:s0 ignored-\u00e9",
            "/nul u:object_r:nul:s0\0garbage");
        var engine = SelinuxFileContexts.Open(path);
        Assert.Equal("u:object_r:spaced:s0", engine.Lookup("/spaced", 0).Label);
        Assert.Equal("u:object_r:crlf:s0", engine.Lookup("/crlf", 0).Label);
        Assert.Equal("u:object_r:extra:s0", engine.Lookup("/extra", 0).Label);
        Assert.Equal("u:object_r:nul:s0", engine.Lookup("/nul", 0).Label);
        var noNewline = temp.Write("no_newline", "/nonl u:object_r:nonl:s0");
        Assert.Equal("u:object_r:nonl:s0", SelinuxFileContexts.Open(noNewline).Lookup("/nonl", 0).Label);
        var twoToken = WritePolicy("two_token", "/two u:object_r:two:s0", "/dash -d");
        var twoEngine = SelinuxFileContexts.Open(twoToken);
        Assert.Equal("u:object_r:two:s0", twoEngine.Lookup("/two", 0).Label);
        Assert.Equal("-d", twoEngine.Lookup("/dash", 0).Label);
    }

    [Theory]
    [InlineData("/onlypattern")]
    [InlineData("/x -q u:object_r:x:s0")]
    [InlineData("/x d u:object_r:x:s0")]
    [InlineData("/x - u:object_r:x:s0")]
    [InlineData("/caf\u00e9 u:object_r:x:s0")]
    [InlineData("/x u:object_r:caf\u00e9:s0")]
    [InlineData("/x -- u:object_r:caf\u00e9:s0")]
    public void Open_RejectsMalformedTextLines(string line)
    {
        var path = temp.Write("malformed", line + "\n");
        Assert.Throws<InvalidDataException>(() => SelinuxFileContexts.Open(path));
    }

    [Fact]
    public void Open_AcceptsEmptyPolicyWithNoRules()
    {
        var empty = temp.Write("empty", string.Empty);
        var engine = SelinuxFileContexts.Open(empty);
        Assert.Equal(0, engine.RuleCount);
        Assert.Equal(SelinuxLookupStatus.NoMatch, engine.Lookup("/anything", 0).Status);
        var commentsOnly = WritePolicy("comments_only", "# only a comment", "   ");
        Assert.Equal(0, SelinuxFileContexts.Open(commentsOnly).RuleCount);
    }

    [Fact]
    public void Open_RejectsInvalidArgumentsAndMissingFiles()
    {
        Assert.Throws<ArgumentNullException>(() => SelinuxFileContexts.Open((string)null!));
        Assert.Throws<ArgumentNullException>(() => SelinuxFileContexts.Open((IReadOnlyList<string>)null!));
        Assert.Throws<ArgumentException>(() => SelinuxFileContexts.Open(Array.Empty<string>()));
        Assert.Throws<ArgumentException>(() => SelinuxFileContexts.Open(new[] { " " }));
        Assert.Throws<ArgumentException>(() => SelinuxFileContexts.Open(new string[] { WritePolicy("valid_path", "/a u:object_r:a:s0"), string.Empty }));
        Assert.Throws<FileNotFoundException>(() => SelinuxFileContexts.Open(Path.Combine(temp.Path, "missing_file_contexts")));
    }

    [Fact]
    public void Lookup_UsesPcre2DotAllAndDollarBeforeFinalNewline()
    {
        var policy = WritePolicy("newlines",
            "/nl/abc u:object_r:nl_abc:s0",
            "/dot/a.b u:object_r:dot_any:s0",
            "/ml/(?m)a$ u:object_r:ml_a:s0");
        var engine = SelinuxFileContexts.Open(policy);
        Assert.Equal("u:object_r:nl_abc:s0", engine.Lookup("/nl/abc", 0).Label);
        Assert.Equal("u:object_r:nl_abc:s0", engine.Lookup("/nl/abc\n", 0).Label);
        Assert.Equal(SelinuxLookupStatus.NoMatch, engine.Lookup("/nl/abc\nx", 0).Status);
        Assert.Equal("u:object_r:dot_any:s0", engine.Lookup("/dot/a\nb", 0).Label);
        Assert.Equal("u:object_r:ml_a:s0", engine.Lookup("/ml/a", 0).Label);
        Assert.Equal("u:object_r:ml_a:s0", engine.Lookup("/ml/a\nb", 0).Label);
    }

    [Fact]
    public void Lookup_RawByteOverloadMatchesBytesWithoutUtf8RoundTrip()
    {
        var policy = WritePolicy("raw_bytes",
            "/raw/. -- u:object_r:raw_file:s0",
            "/raw2/. -- u:object_r:raw2_file:s0",
            "/case/(?i)\\xE9 -- u:object_r:case_e9:s0",
            "/h/a\\hb -- u:object_r:h_file:s0",
            "/v/a\\vb -- u:object_r:v_file:s0",
            "/aflag/(?a)abc -- u:object_r:aflag:s0");
        var engine = SelinuxFileContexts.Open(policy);
        Assert.Equal("u:object_r:raw_file:s0", engine.Lookup(new byte[] { (byte)'/', (byte)'r', (byte)'a', (byte)'w', (byte)'/', 0xFF }, 0).Label);
        Assert.Equal(SelinuxLookupStatus.NoMatch, engine.Lookup("/raw/\u00FF", 0).Status);
        Assert.Equal(SelinuxLookupStatus.NoMatch, engine.Lookup("/raw2/\u00E9", 0).Status);
        Assert.Equal("u:object_r:raw2_file:s0", engine.Lookup(new byte[] { (byte)'/', (byte)'r', (byte)'a', (byte)'w', (byte)'2', (byte)'/', 0xC3 }, 0).Label);
        Assert.Equal("u:object_r:case_e9:s0", engine.Lookup(new byte[] { (byte)'/', (byte)'c', (byte)'a', (byte)'s', (byte)'e', (byte)'/', 0xE9 }, 0).Label);
        Assert.Equal(SelinuxLookupStatus.NoMatch, engine.Lookup(new byte[] { (byte)'/', (byte)'c', (byte)'a', (byte)'s', (byte)'e', (byte)'/', 0xC9 }, 0).Status);
        Assert.Equal("u:object_r:h_file:s0", engine.Lookup(new byte[] { (byte)'/', (byte)'h', (byte)'/', (byte)'a', 0xA0, (byte)'b' }, 0).Label);
        Assert.Equal(SelinuxLookupStatus.NoMatch, engine.Lookup(new byte[] { (byte)'/', (byte)'h', (byte)'/', (byte)'a', 0x85, (byte)'b' }, 0).Status);
        Assert.Equal("u:object_r:v_file:s0", engine.Lookup(new byte[] { (byte)'/', (byte)'v', (byte)'/', (byte)'a', 0x85, (byte)'b' }, 0).Label);
        Assert.Equal("u:object_r:aflag:s0", engine.Lookup("/aflag/abc", 0).Label);
    }

    [Theory]
    [InlineData(@"/dot/.*", "/dot/", false)]
    [InlineData(@"/dot.*", "/dot", true)]
    [InlineData(@"/dot/.*", "/dot/x", true)]
    [InlineData(@"/a.b", "/a/b", true)]
    [InlineData(@"/a.b", "/a\nb", true)]
    [InlineData(@"/esc/\d+\w+", "/esc/12ab", true)]
    [InlineData(@"/esc/\d+\w+", "/esc/ab12", false)]
    [InlineData(@"/w/\w+", "/w/abc_1", true)]
    [InlineData(@"/w/\w+", "/w/\u00e9", false)]
    [InlineData(@"/p/[[:alpha:]]+", "/p/abc", true)]
    [InlineData(@"/p/[[:alpha:]]+", "/p/123", false)]
    [InlineData(@"/p/[[:digit:]]+", "/p/12", true)]
    [InlineData(@"/p/[[:digit:]]+", "/p/\u0661\u0662", false)]
    [InlineData(@"/ci/(?i)AbC", "/ci/abc", true)]
    [InlineData(@"/ci/(?i)AbC", "/ci/abd", false)]
    [InlineData(@"/neg/[^a]", "/neg/A", true)]
    [InlineData(@"/neg/[^a]", "/neg/a", false)]
    [InlineData(@"/ci2/(?i)[^a]", "/ci2/A", false)]
    [InlineData(@"/ci2/(?i)[^a]", "/ci2/b", true)]
    [InlineData(@"/q/\Qa+b\E", "/q/a+b", true)]
    [InlineData(@"/q/\Qa+b\E", "/q/aab", false)]
    [InlineData(@"/oct/\101", "/oct/A", true)]
    [InlineData(@"/hex/\x41", "/hex/A", true)]
    [InlineData(@"/br/a{,2}", "/br/aa", true)]
    [InlineData(@"/br/a{,2}", "/br/aaa", false)]
    [InlineData(@"/br2/a{", "/br2/a{", true)]
    [InlineData(@"/br2/a{", "/br2/a", false)]
    [InlineData(@"/br3/a{1,x}", "/br3/a{1,x}", true)]
    [InlineData(@"/br3/a{1,x}", "/br3/a", false)]
    [InlineData(@"/alt/foo|bar", "/alt/foobar", true)]
    [InlineData(@"/alt/foo|bar", "/alt/xbar", true)]
    [InlineData(@"/grp/(foo|bar)/x", "/grp/bar/x", true)]
    [InlineData(@"/grp/(foo|bar)/x", "/grp/baz/x", false)]
    [InlineData(@"/look/(?=foo)foo.*", "/look/foobar", true)]
    [InlineData(@"/look/(?=bar)foo.*", "/look/foobar", false)]
    [InlineData(@"/back/(ab)\1", "/back/abab", true)]
    [InlineData(@"/back/(ab)\1", "/back/ab", false)]
    [InlineData(@"/atom/(?>a+)b", "/atom/aaab", true)]
    [InlineData(@"/word/\bword\b", "/word/word", true)]
    [InlineData(@"/word/\bword\b", "/word/xword", false)]
    [InlineData(@"/sp/a\sb", "/sp/a b", true)]
    [InlineData(@"/sp/a\sb", "/sp/ab", false)]
    [InlineData(@"/prop/\p{L}+", "/prop/abc", true)]
    [InlineData(@"/prop/\p{L}+", "/prop/12", false)]
    [InlineData(@"/propn/\p{^L}+", "/propn/12", true)]
    [InlineData(@"/poss/a++b", "/poss/aaab", true)]
    [InlineData(@"/lazy/a.*?b", "/lazy/axxb", true)]
    [InlineData(@"/empty/(a|)b", "/empty/b", true)]
    [InlineData(@"/empty/(a|)b", "/empty/ab", true)]
    [InlineData(@"/empty/(a|)b", "/empty/xb", false)]
    [InlineData(@"/nl/abc$", "/nl/abc", true)]
    [InlineData(@"/la/(?=a)*a", "/la/a", true)]
    [InlineData(@"/la/(?=b)*a", "/la/a", true)]
    [InlineData(@"/la/(?=a)+a", "/la/a", true)]
    [InlineData(@"/la/(?=b)+a", "/la/a", false)]
    [InlineData(@"/la/(?=a){2}a", "/la/a", true)]
    [InlineData(@"/lb/(?<=a)*a", "/lb/ba", false)]
    [InlineData(@"/dollar/a$b", "/dollar/a$b", false)]
    [InlineData(@"/caret/a^b", "/caret/a^b", false)]
    [InlineData(@"/esc/a\/b", "/esc/a/b", true)]
    [InlineData(@"/class/[]a]", "/class/]", true)]
    [InlineData(@"/class/[^]a]", "/class/]", false)]
    [InlineData(@"/class/[-a]", "/class/-", true)]
    [InlineData(@"/class/[a-]", "/class/-", true)]
    [InlineData(@"/case/AbC", "/case/abc", false)]
    public void Lookup_MatchesPcre2ByteConstructs(string regex, string path, bool expected)
    {
        var policy = temp.Write("construct_" + Guid.NewGuid().ToString("N"), regex + " u:object_r:test_label:s0\n");
        var engine = SelinuxFileContexts.Open(policy);
        var result = engine.Lookup(path, 0);
        Assert.Equal(expected, result.IsFound);
        if (expected)
        {
            Assert.Equal("u:object_r:test_label:s0", result.Label);
        }
        else
        {
            Assert.Equal(SelinuxLookupStatus.NoMatch, result.Status);
        }
    }

    public static TheoryData<string> InvalidRegexPatterns => new()
    {
        @"/bad/\8",
        @"/bad/\1",
        @"/bad/\x",
        @"/bad/\x{100}",
        @"/bad/\400",
        @"/bad/[z-a]",
        @"/bad/[a-\d]",
        @"/bad/a**",
        @"/bad/a{2,1}",
        @"/bad/a{65536}",
        @"{2}",
        @"/bad/^+a",
        @"/bad/a$*",
        @"/bad/\b+word",
        @"/bad/\A*a",
        @"/bad/a*?+b",
        @"/bad/a{1,2}{2}",
        @"/bad/(?R)",
        @"/bad/(?|a)",
        @"/bad/\K",
        @"/bad/[[:bogus:]]",
        @"/bad/(abc",
        @"/bad/[abc",
        @"/bad/(?=a",
    };

    [Theory]
    [MemberData(nameof(InvalidRegexPatterns))]
    public void Open_RejectsInvalidOrUnsupportedRegexes_WhenValidating(string regex)
    {
        var path = temp.Write("bad_regex_" + Guid.NewGuid().ToString("N"), regex + " u:object_r:x:s0\n");
        Assert.Throws<InvalidDataException>(() => SelinuxFileContexts.Open(path, new SelinuxFileContextsOptions { Validate = true }));
    }

    [Theory]
    [MemberData(nameof(InvalidRegexPatterns))]
    public void Lookup_ReportsEinvalForInvalidRegexes_WithoutValidation(string regex)
    {
        var path = temp.Write("bad_regex_" + Guid.NewGuid().ToString("N"), regex + " u:object_r:x:s0\n");
        var engine = SelinuxFileContexts.Open(path);
        var result = engine.Lookup("/bad/x", 0);
        Assert.Equal(SelinuxLookupStatus.Error, result.Status);
        Assert.Equal(SelinuxLookupResult.Einval, result.Errno);
        Assert.Null(result.Label);
        Assert.False(engine.TryLookup("/bad/x", 0, out var label));
        Assert.Equal(string.Empty, label);
    }

    [Fact]
    public void Lookup_SkipsInvalidRegexWhenStemDoesNotMatch()
    {
        var path = WritePolicy("invalid_regex_stem", "/bad/[ u:object_r:bad:s0");
        var engine = SelinuxFileContexts.Open(path);
        var other = engine.Lookup("/other/x", 0);
        Assert.Equal(SelinuxLookupStatus.NoMatch, other.Status);
        Assert.Equal(SelinuxLookupResult.Enoent, other.Errno);
        var bad = engine.Lookup("/bad/x", 0);
        Assert.Equal(SelinuxLookupStatus.Error, bad.Status);
        Assert.Equal(SelinuxLookupResult.Einval, bad.Errno);
        Assert.Contains("invalid regex", bad.Diagnostic, StringComparison.Ordinal);
    }
}