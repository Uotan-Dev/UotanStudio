using UotanStudio.Firmware.Formats.Dex;
using UotanStudio.Firmware.Formats.Dex.Decompile;
using UotanStudio.Firmware.Formats.Dex.Models;
using Xunit;

namespace UotanStudio.Tests.Firmware;

/// <summary>
/// C3 控制流补全测试：程序化构造 packed-switch 与相邻条件块，断言 default 分支、
/// case 标签合并与穿透、&&/|| 折叠以及 continue。
/// <para>C3 control-flow completion tests: programmatically built packed-switch and adjacent comparison
/// blocks assert the default arm, grouped and falling-through case labels, &amp;&amp;/|| folding and continue.</para>
/// </summary>
public class DexControlFlowC3Tests
{
    [Fact]
    public void Switch_WithFallthroughDefault_FillsDefaultArm()
    {
        var output = Decompile([
            0x0012, 0x002B, 0x000B, 0x0000,
            0x0101, 0x0528,
            0x0201, 0x0328,
            0x0301, 0x0128,
            0x000E, 0x0000,
            0x0100, 0x0002, 0x0000, 0x0000, 0x0005, 0x0000, 0x0007, 0x0000
        ], 4);

        Assert.Contains("switch (0) {", output);
        Assert.Contains("case 0: {", output);
        Assert.Contains("case 1: {", output);
        Assert.Contains("default: {", output);
        Assert.Contains("v1 = 0;", output);
        Assert.DoesNotContain("// switch <unstructured>", output);
    }

    [Fact]
    public void Switch_WithSharedTarget_MergesCaseLabels()
    {
        var output = Decompile([
            0x0012, 0x002B, 0x000B, 0x0000,
            0x0101, 0x0528,
            0x0201, 0x0328,
            0x0301, 0x0128,
            0x000E, 0x0000,
            0x0100, 0x0002, 0x0000, 0x0000, 0x0005, 0x0000, 0x0005, 0x0000
        ], 4);

        Assert.Contains("case 0:", output);
        Assert.DoesNotContain("case 0: {", output);
        Assert.Contains("case 1: {", output);
        Assert.Contains("v2 = 0;", output);
    }

    [Fact]
    public void Switch_WithCaseFallingThrough_OmitsBreakBeforeNextCase()
    {
        var output = Decompile([
            0x0012, 0x002B, 0x000B, 0x0000,
            0x0101, 0x0428,
            0x0201,
            0x0301, 0x0128,
            0x000E,
            0xFD28,
            0x0000,
            0x0100, 0x0002, 0x0000, 0x0000, 0x0005, 0x0000, 0x0006, 0x0000
        ], 4);

        Assert.Contains("case 0: {", output);
        Assert.Contains("case 1: {", output);
        Assert.Contains("v2 = 0;", output);
        Assert.Contains("v3 = 0;", output);
        Assert.Equal(1, CountOf(output, "break;"));
    }

    [Fact]
    public void If_WithAdjacentComparisons_FoldsIntoAnd()
    {
        var output = Decompile([0x0038, 0x0005, 0x0138, 0x0003, 0x0201, 0x000E], 3);

        Assert.Contains("if ((v0 != 0) && (v1 != 0)) {", output);
        Assert.Contains("v2 = v0;", output);
    }

    [Fact]
    public void If_WithSharedThenTarget_FoldsIntoOr()
    {
        var output = Decompile([0x0039, 0x0005, 0x0139, 0x0003, 0x0328, 0x0201, 0x0128, 0x000E], 3);

        Assert.Contains("if ((v0 != 0) || (v1 != 0)) {", output);
        Assert.Contains("v2 = v0;", output);
    }

    [Fact]
    public void While_WithMidBodyGotoToHeader_EmitsContinue()
    {
        var output = Decompile([0x0038, 0x0006, 0x0138, 0xFFFE, 0x0201, 0xFB28, 0x000E], 3);

        Assert.Contains("while (v0 != 0) {", output);
        Assert.Contains("if (v1 == 0) {", output);
        Assert.Contains("continue;", output);
        Assert.Contains("v2 = v0;", output);
        Assert.Equal(2, CountOf(output, "continue;"));
    }

    private static int CountOf(string text, string value)
    {
        var count = 0;
        var index = 0;
        while ((index = text.IndexOf(value, index, StringComparison.Ordinal)) >= 0)
        {
            count++;
            index += value.Length;
        }

        return count;
    }

    private static string Decompile(ushort[] rawInsns, int registers)
    {
        var dex = new DexFile("035");
        dex.Strings.AddRange(["Lcom/example/C3;", "Ljava/lang/Object;", "run", "()V", "V"]);
        dex.Types.AddRange(["Lcom/example/C3;", "Ljava/lang/Object;", "V"]);
        dex.Protos.Add(new ProtoDefinition { ShortyIndex = 4, ReturnTypeIndex = 2 });
        dex.Methods.Add(new MethodId { ClassIndex = 0, ProtoIndex = 0, NameIndex = 2 });

        var code = new CodeItem { RegistersSize = (ushort)registers, InsSize = 0, OutsSize = 0, RawInsns = rawInsns };
        var cls = new ClassDefinition { TypeIndex = 0, SuperclassIndex = 1 };
        cls.DirectMethods.Add(new EncodedMethod { MethodIndex = 0, Code = code });
        dex.Classes.Add(cls);
        return LightweightDecompiler.DecompileAll(dex);
    }
}