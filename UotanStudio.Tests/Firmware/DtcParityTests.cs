using System.Text;
using UotanStudio.Firmware.Formats.DeviceTree;
using UotanStudio.Tests.Architecture;
using Xunit;

namespace UotanStudio.Tests.Firmware;

/// <summary>
/// Byte-for-byte and text-for-text checks over the golden fixture corpus stored in <c>TestData/DeviceTree</c>.
/// Each fixture case carries the source <c>input.dts</c>, the baseline <c>official.dtb</c>, and the baseline
/// <c>official.dts</c> produced by decompiling that blob.
/// <para>对 <c>TestData/DeviceTree</c> 下的 golden 夹具做字节级与文本级校验。
/// 每个用例包含源文件 <c>input.dts</c>、基准 <c>official.dtb</c> 与反编译该数据块得到的基准 <c>official.dts</c>。</para>
/// </summary>
public class DtcParityTests
{
    private const string FixtureRoot = "DeviceTree";

    /// <summary>
    /// Compiles every fixture source with the in-repo DTS front end and requires the produced blob to
    /// equal the baseline bytes. Failure messages name the first differing offset.
    /// <para>用仓库内 DTS 前端编译每个夹具源文件，要求产出的数据块与基准数据块字节完全相同；
    /// 失败信息给出首个不同偏移。</para>
    /// </summary>
    /// <param name="caseName">Fixture directory name under <c>TestData/DeviceTree</c>.
    /// <para><c>TestData/DeviceTree</c> 下的夹具目录名。</para></param>
    [Theory]
    [MemberData(nameof(FixtureCases))]
    public void Dts_Corpus_CompilesToBaselineDtbBytes(string caseName)
    {
        var parse = DtsFormat.Parse(ReadFixtureText(caseName, "input.dts"));
        Assert.True(parse.IsSuccess, $"{caseName}: input.dts does not parse: {string.Join("; ", parse.Errors)}");
        Assert.NotNull(parse.Tree);

        var expected = File.ReadAllBytes(FixturePath(caseName, "official.dtb"));
        var actual = DtbFormat.Write(parse.Tree!);

        Assert.True(actual.AsSpan().SequenceEqual(expected), DescribeByteDifference(caseName, expected, actual));
    }

    /// <summary>
    /// Decompiles every baseline fixture blob with the in-repo DTB front end and requires the generated
    /// text to equal the baseline decompilation line by line. Failure messages name the first differing line
    /// and both texts.
    /// <para>用仓库内 DTB 前端反编译每个基准数据块，要求生成的文本与基准反编译结果逐行相同；
    /// 失败信息给出首个不同行号与两边的文本。</para>
    /// </summary>
    /// <param name="caseName">Fixture directory name under <c>TestData/DeviceTree</c>.
    /// <para><c>TestData/DeviceTree</c> 下的夹具目录名。</para></param>
    [Theory]
    [MemberData(nameof(FixtureCases))]
    public void Dtb_Corpus_DecompilesToBaselineDtsText(string caseName)
    {
        var expected = NormalizeLineBreaks(ReadFixtureText(caseName, "official.dts"));
        var tree = DtbFormat.Read(File.ReadAllBytes(FixturePath(caseName, "official.dtb")));
        var actual = NormalizeLineBreaks(DtsFormat.Write(tree));

        Assert.True(string.Equals(expected, actual, StringComparison.Ordinal), DescribeLineDifference(caseName, expected, actual));
    }

    /// <summary>
    /// Re-serializes every baseline fixture blob after decoding it and requires the second encoding to
    /// keep the exact original bytes, which catches any information the decoder drops.
    /// <para>解码每个基准数据块后重新序列化，要求第二次编码保持原始字节，用于发现解码器丢失的信息。</para>
    /// </summary>
    /// <param name="caseName">Fixture directory name under <c>TestData/DeviceTree</c>.
    /// <para><c>TestData/DeviceTree</c> 下的夹具目录名。</para></param>
    [Theory]
    [MemberData(nameof(FixtureCases))]
    public void Dtb_Corpus_DecodedAndRewritten_IsByteIdentical(string caseName)
    {
        var expected = File.ReadAllBytes(FixturePath(caseName, "official.dtb"));
        var rewritten = DtbFormat.Write(DtbFormat.Read(expected));

        Assert.True(rewritten.AsSpan().SequenceEqual(expected), DescribeByteDifference(caseName + " (rewrite)", expected, rewritten));
    }

    /// <summary>
    /// Enumerates the fixture directories that carry a complete source/blob/text triple.
    /// <para>枚举同时具备源文件、基准数据块与基准文本的夹具目录。</para>
    /// </summary>
    /// <returns>One theory row per complete fixture case, ordered by case name.
    /// <para>每个完整夹具一行 theory 数据，按用例名排序。</para></returns>
    public static TheoryData<string> FixtureCases()
    {
        var cases = new TheoryData<string>();
        foreach (var directory in Directory.EnumerateDirectories(FixtureDirectoryRoot()).OrderBy(path => path, StringComparer.Ordinal))
        {
            var caseName = Path.GetFileName(directory);
            if (string.IsNullOrEmpty(caseName))
            {
                continue;
            }

            if (File.Exists(Path.Combine(directory, "input.dts"))
                && File.Exists(Path.Combine(directory, "official.dtb"))
                && File.Exists(Path.Combine(directory, "official.dts")))
            {
                cases.Add(caseName);
            }
        }

        return cases;
    }

    private static string FixtureDirectoryRoot() =>
        Path.Combine(RepositoryLayout.LocateRoot(), "UotanStudio.Tests", "TestData", FixtureRoot);

    private static string FixturePath(string caseName, string fileName) =>
        Path.Combine(FixtureDirectoryRoot(), caseName, fileName);

    private static string ReadFixtureText(string caseName, string fileName) =>
        File.ReadAllText(FixturePath(caseName, fileName));

    private static string NormalizeLineBreaks(string text) =>
        text.Replace("\r\n", "\n", StringComparison.Ordinal).Replace('\r', '\n');

    private static string DescribeByteDifference(string caseName, byte[] expected, byte[] actual)
    {
        var shared = Math.Min(expected.Length, actual.Length);
        for (var offset = 0; offset < shared; offset++)
        {
            if (expected[offset] != actual[offset])
            {
                return $"{caseName}: first differing byte at offset {offset} (0x{offset:X4}): expected 0x{expected[offset]:X2} [{HexWindow(expected, offset)}], actual 0x{actual[offset]:X2} [{HexWindow(actual, offset)}]; expected length {expected.Length}, actual length {actual.Length}.";
            }
        }

        return $"{caseName}: blobs share the first {shared} bytes but differ in length: expected {expected.Length}, actual {actual.Length}.";
    }

    private static string DescribeLineDifference(string caseName, string expected, string actual)
    {
        var expectedLines = expected.Split('\n');
        var actualLines = actual.Split('\n');
        var shared = Math.Min(expectedLines.Length, actualLines.Length);
        for (var line = 0; line < shared; line++)
        {
            if (!string.Equals(expectedLines[line], actualLines[line], StringComparison.Ordinal))
            {
                return $"{caseName}: first differing line {line + 1}: expected [{Clip(expectedLines[line])}], actual [{Clip(actualLines[line])}]; expected {expectedLines.Length} lines, actual {actualLines.Length} lines.";
            }
        }

        return $"{caseName}: texts share the first {shared} lines but differ in line count: expected {expectedLines.Length}, actual {actualLines.Length}.";
    }

    private static string HexWindow(byte[] data, int offset)
    {
        var start = Math.Max(0, offset - 4);
        var end = Math.Min(data.Length, offset + 5);
        var builder = new StringBuilder();
        for (var index = start; index < end; index++)
        {
            if (index > start)
            {
                builder.Append(' ');
            }

            if (index == offset)
            {
                builder.Append('_');
            }

            builder.Append(data[index].ToString("X2"));
        }

        return builder.ToString();
    }

    private static string Clip(string line) =>
        line.Length <= 120 ? line : line[..120] + "...";
}