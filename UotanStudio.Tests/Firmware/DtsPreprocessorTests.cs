using UotanStudio.Firmware.Formats.DeviceTree;
using Xunit;

namespace UotanStudio.Tests.Firmware;

/// <summary>
/// DTS preprocessor conformance: include search order, quoted and nested includes, object and
/// function macros, conditional compilation, string-literal protection, circular include reporting,
/// dtc-style <c>/include/</c>, expansion limits, and diagnostic source positions.
/// <para>DTS 预处理器一致性：包含搜索顺序、引号与嵌套包含、对象宏与函数宏、条件编译、字符串内不展开、
/// 循环包含报错、dtc 风格 <c>/include/</c>、展开上限与诊断源码位置。</para>
/// </summary>
public class DtsPreprocessorTests
{
    [Fact]
    public void Preprocess_IncludeSearchOrder_QuotedPrefersLocalAndAnglePrefersConfigured()
    {
        using var temporary = new TemporaryDirectory();
        var local = temporary.Write("shared.dtsi", "origin = \"local\";\n");
        var configured = temporary.Write("include/shared.dtsi", "origin = \"configured\";\n");
        var quotedMain = temporary.Write("main.dts", "/dts-v1/;\n/ {\n#include \"shared.dtsi\"\n};\n");
        var angleMain = temporary.Write("angle.dts", "/dts-v1/;\n/ {\n#include <shared.dtsi>\n};\n");
        var options = new DtsPreprocessOptions();
        options.IncludePaths.Add(Path.Combine(temporary.Root, "include"));

        var quoted = new DtsPreprocessor(options).Preprocess(File.ReadAllText(quotedMain), quotedMain);
        var angle = new DtsPreprocessor(options).Preprocess(File.ReadAllText(angleMain), angleMain);

        Assert.False(quoted.HasErrors, Describe(quoted));
        Assert.Equal("local", ParseOk(quoted).Root.FindProperty("origin")!.GetString());
        AssertIncludedFiles(quoted.IncludedFiles, local);
        Assert.False(angle.HasErrors, Describe(angle));
        Assert.Equal("configured", ParseOk(angle).Root.FindProperty("origin")!.GetString());
        AssertIncludedFiles(angle.IncludedFiles, configured);
    }

    [Fact]
    public void Preprocess_QuotedInclude_ResolvesAgainstIncludingFileDirectory()
    {
        using var temporary = new TemporaryDirectory();
        var board = temporary.Write("sub/board.dtsi", "compatible = \"acme,board\";\n");
        var main = temporary.Write("main.dts", "/dts-v1/;\n/ {\n#include \"sub/board.dtsi\"\n};\n");

        var result = new DtsPreprocessor().Preprocess(File.ReadAllText(main), main);

        Assert.False(result.HasErrors, Describe(result));
        Assert.Equal("acme,board", ParseOk(result).Root.FindProperty("compatible")!.GetString());
        AssertIncludedFiles(result.IncludedFiles, board);
    }

    [Fact]
    public void Preprocess_NestedIncludes_ExpandInInclusionOrder()
    {
        using var temporary = new TemporaryDirectory();
        var leaf = temporary.Write("sub/leaf.dtsi", "leaf-prop;\n");
        var middle = temporary.Write("sub/middle.dtsi", "#include \"leaf.dtsi\"\nmiddle-prop;\n");
        var main = temporary.Write("main.dts", "/dts-v1/;\n/ {\n#include \"sub/middle.dtsi\"\nroot-prop;\n};\n");

        var result = new DtsPreprocessor().Preprocess(File.ReadAllText(main), main);

        Assert.False(result.HasErrors, Describe(result));
        var root = ParseOk(result).Root;
        Assert.NotNull(root.FindProperty("leaf-prop"));
        Assert.NotNull(root.FindProperty("middle-prop"));
        Assert.NotNull(root.FindProperty("root-prop"));
        AssertIncludedFiles(result.IncludedFiles, middle, leaf);
    }

    [Fact]
    public void Preprocess_ObjectAndFunctionMacros_ExpandPropertyNamesAndValues()
    {
        using var temporary = new TemporaryDirectory();
        var main = temporary.Write("main.dts", string.Join("\n",
        [
            "#define COMPAT \"acme,uart\"",
            "#define REG(base, size) <base size>",
            "#define PROP status",
            "/dts-v1/;",
            "/ {",
            "    compatible = COMPAT;",
            "    reg = REG(0x1000, 0x100);",
            "    PROP = \"okay\";",
            "    #address-cells = <1>;",
            "};",
            "",
        ]));

        var result = new DtsPreprocessor().Preprocess(File.ReadAllText(main), main);

        Assert.False(result.HasErrors, Describe(result));
        var root = ParseOk(result).Root;
        Assert.Equal("acme,uart", root.FindProperty("compatible")!.GetString());
        Assert.Equal([0x1000u, 0x100u], root.FindProperty("reg")!.GetCells());
        Assert.Equal("okay", root.FindProperty("status")!.GetString());
        Assert.Equal([1u], root.FindProperty("#address-cells")!.GetCells());
    }

    [Fact]
    public void Preprocess_ConditionalCompilation_SelectsActiveBranch()
    {
        using var temporary = new TemporaryDirectory();
        var main = temporary.Write("main.dts", string.Join("\n",
        [
            "#define FEATURE 1",
            "/dts-v1/;",
            "/ {",
            "#if defined(FEATURE) && FEATURE > 0",
            "    enabled-prop;",
            "#else",
            "    disabled-prop;",
            "#endif",
            "#ifdef FEATURE",
            "    defined-prop;",
            "#endif",
            "#ifndef MISSING",
            "    missing-prop;",
            "#endif",
            "#if 0",
            "    zero-prop;",
            "#elif 1",
            "    elif-prop;",
            "#endif",
            "};",
            "",
        ]));

        var result = new DtsPreprocessor().Preprocess(File.ReadAllText(main), main);

        Assert.False(result.HasErrors, Describe(result));
        var root = ParseOk(result).Root;
        Assert.NotNull(root.FindProperty("enabled-prop"));
        Assert.Null(root.FindProperty("disabled-prop"));
        Assert.NotNull(root.FindProperty("defined-prop"));
        Assert.NotNull(root.FindProperty("missing-prop"));
        Assert.Null(root.FindProperty("zero-prop"));
        Assert.NotNull(root.FindProperty("elif-prop"));
    }

    [Fact]
    public void Preprocess_MacroNameInsideStringLiteral_IsNotExpanded()
    {
        using var temporary = new TemporaryDirectory();
        var main = temporary.Write("main.dts", string.Join("\n",
        [
            "#define WIDTH 0x40",
            "/dts-v1/;",
            "/ {",
            "    label = \"WIDTH\";",
            "    width = <WIDTH>;",
            "};",
            "",
        ]));

        var result = new DtsPreprocessor().Preprocess(File.ReadAllText(main), main);

        Assert.False(result.HasErrors, Describe(result));
        var root = ParseOk(result).Root;
        Assert.Equal("WIDTH", root.FindProperty("label")!.GetString());
        Assert.Equal([0x40u], root.FindProperty("width")!.GetCells());
    }

    [Fact]
    public void Preprocess_CircularInclude_ReportsErrorWithoutRepeatingFiles()
    {
        using var temporary = new TemporaryDirectory();
        var first = temporary.Write("first.dtsi", "#include \"second.dtsi\"\nfirst-prop;\n");
        var second = temporary.Write("second.dtsi", "#include \"first.dtsi\"\nsecond-prop;\n");
        var main = temporary.Write("main.dts", "/dts-v1/;\n/ {\n#include \"first.dtsi\"\n};\n");

        var result = new DtsPreprocessor().Preprocess(File.ReadAllText(main), main);

        Assert.True(result.HasErrors);
        Assert.Contains(result.Diagnostics, diagnostic => diagnostic.Severity == DtsPreprocessSeverity.Error
            && diagnostic.Message.Contains("circular include", StringComparison.Ordinal));
        AssertIncludedFiles(result.IncludedFiles, first, second);
        var root = ParseOk(result).Root;
        Assert.NotNull(root.FindProperty("first-prop"));
        Assert.NotNull(root.FindProperty("second-prop"));
    }

    [Fact]
    public void Preprocess_DtcStyleIncludeDirective_ExpandsLikeHashInclude()
    {
        using var temporary = new TemporaryDirectory();
        var legacy = temporary.Write("legacy.dtsi", "legacy-prop = <0x2a>;\n");
        var main = temporary.Write("main.dts", "/dts-v1/;\n/ {\n/include/ \"legacy.dtsi\"\n};\n");

        var result = new DtsPreprocessor().Preprocess(File.ReadAllText(main), main);

        Assert.False(result.HasErrors, Describe(result));
        Assert.Equal([0x2au], ParseOk(result).Root.FindProperty("legacy-prop")!.GetCells());
        AssertIncludedFiles(result.IncludedFiles, legacy);
    }

    [Fact]
    public void Preprocess_IncludeDepthLimit_ReportsErrorDiagnostic()
    {
        using var temporary = new TemporaryDirectory();
        temporary.Write("deep.dtsi", "#include \"deeper.dtsi\"\ndeep-prop;\n");
        temporary.Write("deeper.dtsi", "deeper-prop;\n");
        var main = temporary.Write("main.dts", "/dts-v1/;\n/ {\n#include \"deep.dtsi\"\n};\n");
        var options = new DtsPreprocessOptions { MaxIncludeDepth = 1 };

        var result = new DtsPreprocessor(options).Preprocess(File.ReadAllText(main), main);

        Assert.True(result.HasErrors);
        Assert.Contains(result.Diagnostics, diagnostic => diagnostic.Severity == DtsPreprocessSeverity.Error
            && diagnostic.Message.Contains("maximum depth", StringComparison.Ordinal));
        var root = ParseOk(result).Root;
        Assert.NotNull(root.FindProperty("deep-prop"));
        Assert.Null(root.FindProperty("deeper-prop"));
    }

    [Fact]
    public void Preprocess_IncludeCountLimit_ReportsFatalDiagnostic()
    {
        using var temporary = new TemporaryDirectory();
        temporary.Write("one.dtsi", "one-prop;\n");
        temporary.Write("two.dtsi", "two-prop;\n");
        var main = temporary.Write("main.dts", "/dts-v1/;\n/ {\n#include \"one.dtsi\"\n#include \"two.dtsi\"\n};\n");
        var options = new DtsPreprocessOptions { MaxIncludeCount = 1 };

        var result = new DtsPreprocessor(options).Preprocess(File.ReadAllText(main), main);

        Assert.True(result.HasFatal);
        Assert.Contains(result.Diagnostics, diagnostic => diagnostic.Severity == DtsPreprocessSeverity.Fatal
            && diagnostic.Message.Contains("include count", StringComparison.Ordinal));
    }

    [Fact]
    public void Preprocess_ExpandedOutputLimit_ReportsFatalDiagnostic()
    {
        using var temporary = new TemporaryDirectory();
        var main = temporary.Write("main.dts", "/dts-v1/;\n/ {\n    long-prop = \"0123456789abcdef0123456789abcdef\";\n};\n");
        var options = new DtsPreprocessOptions { MaxTotalCharacters = 32 };

        var result = new DtsPreprocessor(options).Preprocess(File.ReadAllText(main), main);

        Assert.True(result.HasFatal);
        Assert.Contains(result.Diagnostics, diagnostic => diagnostic.Severity == DtsPreprocessSeverity.Fatal
            && diagnostic.Message.Contains("expanded output", StringComparison.Ordinal));
    }

    [Fact]
    public void Preprocess_WarningDirective_CarriesIncludedFileAndLine()
    {
        using var temporary = new TemporaryDirectory();
        var fragment = temporary.Write("fragment.dtsi", "#define DUMMY 1\n#warning \"deprecated fragment\"\nfragment-prop;\n");
        var main = temporary.Write("main.dts", "/dts-v1/;\n/ {\n#include \"fragment.dtsi\"\n};\n");

        var result = new DtsPreprocessor().Preprocess(File.ReadAllText(main), main);

        var diagnostic = Assert.Single(result.Diagnostics);
        Assert.Equal(DtsPreprocessSeverity.Warning, diagnostic.Severity);
        Assert.Equal(2, diagnostic.Line);
        Assert.True(string.Equals(Path.GetFullPath(fragment), Path.GetFullPath(diagnostic.File), StringComparison.OrdinalIgnoreCase),
            $"diagnostic file: expected {Path.GetFullPath(fragment)}, actual {Path.GetFullPath(diagnostic.File)}");
        Assert.Contains("deprecated fragment", diagnostic.Message, StringComparison.Ordinal);
        Assert.False(result.IsSuccess);
        Assert.False(result.HasErrors);
    }

    [Fact]
    public void Preprocess_ErrorDirective_ReportsInputMarkerAndMessage()
    {
        using var temporary = new TemporaryDirectory();
        var main = temporary.Write("main.dts", "/dts-v1/;\n/ {\n#error \"unexpected board\"\n};\n");

        var result = new DtsPreprocessor().Preprocess(File.ReadAllText(main), main);

        var diagnostic = Assert.Single(result.Diagnostics);
        Assert.Equal(DtsPreprocessSeverity.Error, diagnostic.Severity);
        Assert.Equal(3, diagnostic.Line);
        Assert.EndsWith("main.dts", diagnostic.File, StringComparison.OrdinalIgnoreCase);
        Assert.Contains("unexpected board", diagnostic.Message, StringComparison.Ordinal);
        Assert.True(result.HasErrors);
    }

    [Fact]
    public void PreprocessFile_MissingSource_ReturnsFatalDiagnosticInsteadOfThrowing()
    {
        var missing = Path.Combine(Path.GetTempPath(), "uotan-dts-missing-" + Guid.NewGuid().ToString("N") + ".dts");

        var result = new DtsPreprocessor().PreprocessFile(missing);

        Assert.True(result.HasFatal);
        Assert.Empty(result.Text);
        var diagnostic = Assert.Single(result.Diagnostics);
        Assert.Equal(DtsPreprocessSeverity.Fatal, diagnostic.Severity);
        Assert.Equal(1, diagnostic.Line);
    }

    [Fact]
    public void ParseFile_WithAngleIncludeAndMacros_ReturnsExpandedTree()
    {
        using var temporary = new TemporaryDirectory();
        temporary.Write("include/board.dtsi", "#define SOC \"acme,soc\"\ncompatible = SOC;\n");
        var main = temporary.Write("main.dts", "/dts-v1/;\n/ {\n#include <board.dtsi>\n};\n");
        var options = new DtsPreprocessOptions();
        options.IncludePaths.Add(Path.Combine(temporary.Root, "include"));

        var parsed = DtsFormat.ParseFile(main, options);

        Assert.True(parsed.IsSuccess, string.Join("; ", parsed.Errors));
        Assert.NotNull(parsed.Tree);
        Assert.Equal("acme,soc", parsed.Tree!.Root.FindProperty("compatible")!.GetString());
    }

    [Fact]
    public void ParseWithOptions_InMemoryConditional_SelectsActiveBranch()
    {
        var options = new DtsPreprocessOptions();
        options.Defines["FEATURE"] = "1";
        var text = "/dts-v1/;\n/ {\n#ifdef FEATURE\n    enabled-prop = <FEATURE>;\n#else\n    disabled-prop;\n#endif\n};\n";

        var parsed = DtsFormat.ParseWithOptions(text, sourceFilePath: null, options);

        Assert.True(parsed.IsSuccess, string.Join("; ", parsed.Errors));
        Assert.NotNull(parsed.Tree);
        Assert.Equal([1u], parsed.Tree!.Root.FindProperty("enabled-prop")!.GetCells());
        Assert.Null(parsed.Tree.Root.FindProperty("disabled-prop"));
    }

    private static DeviceTree ParseOk(DtsPreprocessResult result)
    {
        var parsed = DtsFormat.Parse(result.Text);
        Assert.True(parsed.IsSuccess, string.Join("; ", parsed.Errors));
        Assert.NotNull(parsed.Tree);
        return parsed.Tree!;
    }

    private static string Describe(DtsPreprocessResult result) =>
        string.Join("; ", result.Diagnostics.Select(diagnostic => diagnostic.ToString()));

    private static void AssertIncludedFiles(IReadOnlyList<string> actual, params string[] expected)
    {
        Assert.Equal(expected.Length, actual.Count);
        for (var index = 0; index < expected.Length; index++)
        {
            Assert.True(string.Equals(Path.GetFullPath(expected[index]), Path.GetFullPath(actual[index]), StringComparison.OrdinalIgnoreCase),
                $"included file {index}: expected {Path.GetFullPath(expected[index])}, actual {Path.GetFullPath(actual[index])}");
        }
    }

    private sealed class TemporaryDirectory : IDisposable
    {
        internal TemporaryDirectory()
        {
            Root = Path.Combine(Path.GetTempPath(), "uotan-dts-preprocess-" + Guid.NewGuid().ToString("N"));
            Directory.CreateDirectory(Root);
        }

        internal string Root { get; }

        internal string Write(string relativePath, string content)
        {
            var path = Path.Combine(Root, relativePath.Replace('/', Path.DirectorySeparatorChar));
            Directory.CreateDirectory(Path.GetDirectoryName(path)!);
            File.WriteAllText(path, content);
            return path;
        }

        public void Dispose()
        {
            if (Directory.Exists(Root))
            {
                Directory.Delete(Root, recursive: true);
            }
        }
    }
}