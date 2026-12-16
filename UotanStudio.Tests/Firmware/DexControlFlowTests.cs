using UotanStudio.Firmware.Formats.Dex;
using UotanStudio.Firmware.Formats.Dex.Decompile;
using UotanStudio.Firmware.Formats.Dex.Models;
using Xunit;

namespace UotanStudio.Tests.Firmware;

/// <summary>
/// C3 行为回归测试：switch 的 default 臂与 case 合并、相邻条件的 &amp;&amp;/|| 折叠，以及循环体内的 continue。
/// <para>C3 behavior regression tests: switch default arms and case merging, &amp;&amp;/|| folding of
/// adjacent conditions, and continue inside loop bodies.</para>
/// </summary>
public class DexControlFlowTests
{
    /// <summary>
    /// 覆盖失败模式：非 case 目标的 fallthrough 块被丢弃，switch 没有 default 臂。
    /// 修复后 default 块必须渲染为 default: { 并包含其语句。
    /// <para>Covers the fallthrough block that is not a case target being dropped, so the switch has
    /// no default arm. Afterwards the default block must render as default: { and keep its
    /// statements.</para>
    /// </summary>
    [Fact]
    public void Switch_DefaultFallthrough_RendersDefaultArm()
    {
        var dex = BuildSwitchDex(mergeCaseTargets: false);

        var output = LightweightDecompiler.DecompileAll(dex);

        Assert.Contains("default: {", output);
        Assert.Contains("com.example.A.m3();", output);
        Assert.Contains("case 0:", output);
        Assert.Contains("case 1:", output);
        Assert.Equal(2, CountOccurrences(output, "break;"));
    }

    /// <summary>
    /// 覆盖失败模式：两个 case 键指向同一目标块时，body 被重复渲染成两份。
    /// 修复后两个 case 标签共享同一段语句，body 只出现一次。
    /// <para>Covers two case keys targeting the same block and rendering the body twice. Afterwards
    /// both case labels share one statement block and the body appears once.</para>
    /// </summary>
    [Fact]
    public void Switch_DuplicateTargets_MergesCaseLabelsAndBody()
    {
        var dex = BuildSwitchDex(mergeCaseTargets: true);

        var output = LightweightDecompiler.DecompileAll(dex);

        Assert.Equal(1, CountOccurrences(output, "com.example.A.m1();"));
        Assert.Matches(@"case 0:\s*\r?\n\s*case 1: \{", output);
        Assert.Contains("default: {", output);
        Assert.Contains("com.example.A.m3();", output);
        Assert.Equal(1, CountOccurrences(output, "break;"));
    }

    /// <summary>
    /// 覆盖失败模式：连续两个跳往同一出口的 if 判断无法结构化，只剩原始 goto 注释。
    /// 修复后两个条件折叠为一个 &amp;&amp; 条件，并保留受保护的调用语句。
    /// <para>Covers two consecutive if tests branching to the same exit, which failed to structure and
    /// left raw goto comments. Afterwards both conditions fold into one &amp;&amp; condition while the
    /// guarded call is preserved.</para>
    /// </summary>
    [Fact]
    public void AndCondition_AdjacentIfs_FoldsIntoLogicalAnd()
    {
        var dex = BuildConditionalDex([0x0038, 0x0008, 0x0138, 0x0006, 0x0071, 0x0000, 0x0000, 0x0128, 0x000E]);

        var output = LightweightDecompiler.DecompileAll(dex);

        Assert.Contains("if ((v0 != 0) && (v1 != 0)) {", output);
        Assert.Equal(1, CountOccurrences(output, "com.example.A.m1();"));
        Assert.DoesNotContain("// if (", output);
    }

    /// <summary>
    /// 覆盖失败模式：两个条件分别跳往循环体入口、失败路径 goto 出口时无法折叠，条件体被拆成
    /// 原始 goto 注释。修复后两个条件折叠为一个 || 条件。
    /// <para>Covers two conditions where one branches into the loop body and the other gotos the exit,
    /// which failed to fold and left raw goto comments. Afterwards both conditions fold into one ||
    /// condition.</para>
    /// </summary>
    [Fact]
    public void OrCondition_AdjacentIfs_FoldsIntoLogicalOr()
    {
        var dex = BuildConditionalDex([0x0038, 0x0008, 0x0138, 0x0006, 0x0071, 0x0001, 0x0000, 0x0528, 0x0071, 0x0000, 0x0000, 0x0128, 0x000E]);

        var output = LightweightDecompiler.DecompileAll(dex);

        Assert.Contains("if ((v0 == 0) || (v1 == 0)) {", output);
        Assert.Contains("com.example.A.m2();", output);
        Assert.Equal(1, CountOccurrences(output, "com.example.A.m1();"));
        Assert.DoesNotContain("// if (", output);
    }

    /// <summary>
    /// 覆盖失败模式：循环体内跳到 header 的非收尾 goto 被当作块结束，后续语句与 continue 一起丢失。
    /// 修复后该分支必须输出 continue;，并且循环体其余语句仍然保留。
    /// <para>Covers a non-latch goto to the loop header inside the body treated as the end of the
    /// region, dropping both the continue and the remaining statements. Afterwards the branch must
    /// emit continue; and keep the rest of the loop body.</para>
    /// </summary>
    [Fact]
    public void Continue_LoopBodyGotoHeader_RendersContinueAndKeepsRest()
    {
        var dex = BuildConditionalDex([0x0038, 0x0008, 0x0138, 0xFFFE, 0x0071, 0x0000, 0x0000, 0xF928, 0x000E]);

        var output = LightweightDecompiler.DecompileAll(dex);

        Assert.Contains("if (v1 == 0) {", output);
        Assert.Contains("while (v0 != 0)", output);
        Assert.Equal(1, CountOccurrences(output, "com.example.A.m1();"));
        Assert.Equal(2, CountOccurrences(output, "continue;"));
    }

    /// <summary>
    /// 构造 static run(int) 方法：packed-switch p0，default 块在前、两个 case 块各自 goto 公共出口；
    /// mergeCaseTargets 为 true 时两个 case 键指向同一目标块。
    /// </summary>
    private static DexFile BuildSwitchDex(bool mergeCaseTargets)
    {
        var dex = new DexFile("035");
        dex.Strings.AddRange([
            "Lcom/example/Main;",
            "Ljava/lang/Object;",
            "Lcom/example/A;",
            "m1",
            "m2",
            "m3",
            "run",
            "()V",
            "(I)V",
            "I",
            "V"
        ]);
        dex.Types.AddRange(["Lcom/example/Main;", "Ljava/lang/Object;", "Lcom/example/A;", "I", "V"]);
        dex.Protos.Add(new ProtoDefinition { ShortyIndex = 10, ReturnTypeIndex = 4 });
        dex.Protos.Add(new ProtoDefinition { ShortyIndex = 10, ReturnTypeIndex = 4, ParameterTypeIndices = [3] });
        dex.Methods.Add(new MethodId { ClassIndex = 2, ProtoIndex = 0, NameIndex = 3 });
        dex.Methods.Add(new MethodId { ClassIndex = 2, ProtoIndex = 0, NameIndex = 4 });
        dex.Methods.Add(new MethodId { ClassIndex = 2, ProtoIndex = 0, NameIndex = 5 });
        dex.Methods.Add(new MethodId { ClassIndex = 0, ProtoIndex = 1, NameIndex = 6 });

        List<ushort> insns = [0x002B, mergeCaseTargets ? (ushort)0x000C : (ushort)0x0010, 0x0000];
        insns.AddRange([0x0071, 0x0002, 0x0000]);
        insns.Add(mergeCaseTargets ? (ushort)0x0528 : (ushort)0x0928);
        insns.AddRange([0x0071, 0x0000, 0x0000]);
        insns.Add(mergeCaseTargets ? (ushort)0x0128 : (ushort)0x0528);
        if (!mergeCaseTargets)
        {
            insns.AddRange([0x0071, 0x0001, 0x0000]);
            insns.Add(0x0128);
        }
        insns.Add(0x000E);
        var firstTarget = (ushort)0x0007;
        var secondTarget = mergeCaseTargets ? (ushort)0x0007 : (ushort)0x000B;
        insns.AddRange([0x0100, 0x0002, 0x0000, 0x0000, firstTarget, 0x0000, secondTarget, 0x0000]);

        var cls = new ClassDefinition { TypeIndex = 0, AccessFlags = AccessFlags.Public, SuperclassIndex = 1 };
        cls.DirectMethods.Add(new EncodedMethod
        {
            MethodIndex = 3,
            AccessFlags = AccessFlags.Public | AccessFlags.Static,
            Code = new CodeItem { RegistersSize = 1, InsSize = 1, OutsSize = 0, RawInsns = [.. insns] }
        });
        dex.Classes.Add(cls);
        return dex;
    }

    /// <summary>
    /// 覆盖失败模式：case 0 的 body 顺序落入 case 1 的目标块时，前者仍被错误地补上 break;，
    /// 把本应贯穿执行的代码截断。修复后贯穿臂不输出 break;，且整段 switch 只有一个 break;。
    /// <para>Covers case 0 falling through into the case 1 target while still receiving a break;,
    /// which cuts off the intended fallthrough. Afterwards the falling arm emits no break; and the
    /// whole switch carries exactly one break;.</para>
    /// </summary>
    [Fact]
    public void Switch_CaseFallthrough_OmitsBreakForFallingArm()
    {
        var dex = BuildFallthroughDex();

        var output = LightweightDecompiler.DecompileAll(dex);

        Assert.Contains("case 0: {", output);
        Assert.Contains("case 1: {", output);
        Assert.Contains("v2 = 0;", output);
        Assert.Contains("v3 = 0;", output);
        Assert.Equal(1, CountOccurrences(output, "break;"));
        Assert.DoesNotContain("// switch <unstructured>", output);
        Assert.True(
            output.IndexOf("v2 = 0;", StringComparison.Ordinal) <
            output.IndexOf("case 1: {", StringComparison.Ordinal));
    }

    /// <summary>构造 case 0 顺序落进 case 1 的 packed-switch：不可达 goto 强制 case 1 成为块首。</summary>
    private static DexFile BuildFallthroughDex()
    {
        var dex = new DexFile("035");
        dex.Strings.AddRange(["Lcom/example/Main;", "Ljava/lang/Object;", "run", "()V", "V"]);
        dex.Types.AddRange(["Lcom/example/Main;", "Ljava/lang/Object;", "V"]);
        dex.Protos.Add(new ProtoDefinition { ShortyIndex = 4, ReturnTypeIndex = 2 });
        dex.Methods.Add(new MethodId { ClassIndex = 0, ProtoIndex = 0, NameIndex = 2 });

        var cls = new ClassDefinition { TypeIndex = 0, AccessFlags = AccessFlags.Public, SuperclassIndex = 1 };
        cls.DirectMethods.Add(new EncodedMethod
        {
            MethodIndex = 0,
            AccessFlags = AccessFlags.Public | AccessFlags.Static,
            Code = new CodeItem
            {
                RegistersSize = 4,
                InsSize = 0,
                OutsSize = 0,
                RawInsns =
                [
                    0x0012, 0x002B, 0x000B, 0x0000,
                    0x0101, 0x0428, 0x0201, 0x0301, 0x0128, 0x000E, 0xFD28, 0x0000,
                    0x0100, 0x0002, 0x0000, 0x0000, 0x0005, 0x0000, 0x0006, 0x0000
                ]
            }
        });
        dex.Classes.Add(cls);
        return dex;
    }

    /// <summary>构造 static run() 方法，方法体由调用 A.m1() 与条件/循环指令组成。</summary>
    private static DexFile BuildConditionalDex(ushort[] rawInsns)
    {
        var dex = new DexFile("035");
        dex.Strings.AddRange(["Lcom/example/Main;", "Ljava/lang/Object;", "Lcom/example/A;", "m1", "m2", "run", "()V", "V"]);
        dex.Types.AddRange(["Lcom/example/Main;", "Ljava/lang/Object;", "Lcom/example/A;", "V"]);
        dex.Protos.Add(new ProtoDefinition { ShortyIndex = 6, ReturnTypeIndex = 3 });
        dex.Methods.Add(new MethodId { ClassIndex = 2, ProtoIndex = 0, NameIndex = 3 });
        dex.Methods.Add(new MethodId { ClassIndex = 2, ProtoIndex = 0, NameIndex = 4 });
        dex.Methods.Add(new MethodId { ClassIndex = 0, ProtoIndex = 0, NameIndex = 5 });

        var cls = new ClassDefinition { TypeIndex = 0, AccessFlags = AccessFlags.Public, SuperclassIndex = 1 };
        cls.DirectMethods.Add(new EncodedMethod
        {
            MethodIndex = 2,
            AccessFlags = AccessFlags.Public | AccessFlags.Static,
            Code = new CodeItem { RegistersSize = 3, InsSize = 0, OutsSize = 0, RawInsns = rawInsns }
        });
        dex.Classes.Add(cls);
        return dex;
    }

    /// <summary>统计子串在文本中出现的次数。</summary>
    private static int CountOccurrences(string text, string value)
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
}