using UotanStudio.Firmware.Formats.Dex;
using UotanStudio.Firmware.Formats.Dex.Decompile;
using UotanStudio.Firmware.Formats.Dex.Models;
using Xunit;

namespace UotanStudio.Tests.Firmware;

/// <summary>
/// P0 回归测试：病态控制流、按类隔离与表达式预算的降级契约。
/// <para>P0 regression tests for the degradation contract of pathological control flow,
/// per-class isolation and the expression budget.</para>
/// </summary>
public class DexRobustnessTests
{
    /// <summary>
    /// 覆盖失败模式：循环体内的条件分支回指自身，使结构器在 then 区域中再次进入同一在途块并无限递归。
    /// 修复前该路径会栈溢出；修复后 DecompileAll 与 DecompileClass 都必须返回文本，输出稳定的
    /// <c>// decompiler:</c> 降级标记，并且重复调用逐字节一致。
    /// <para>Covers a conditional inside a loop body that branches back to itself, making the
    /// structurer re-enter the same in-flight region and recurse without bound. Before the fix this
    /// path overflowed the stack; afterwards both whole-file and single-class rendering must return
    /// text with a stable <c>// decompiler:</c> marker and repeat byte-for-byte.</para>
    /// </summary>
    [Fact]
    public void PathologicalCfg_RegionReentry_DegradesWithRecursionMarker()
    {
        var dex = BuildSingleClassDex([0x1012, 0x0038, 0x0005, 0x0038, 0x0000, 0xFC28, 0x000E]);

        var whole = LightweightDecompiler.DecompileAll(dex);
        var singleClass = LightweightDecompiler.DecompileClass(dex, dex.Classes[0]);
        var repeated = LightweightDecompiler.DecompileAll(dex);

        Assert.NotEmpty(whole);
        Assert.Contains("// decompiler: control-flow recursion truncated at 0x", whole);
        Assert.Contains("// decompiler: control-flow recursion truncated at 0x", singleClass);
        Assert.Equal(whole, repeated);
    }

    /// <summary>
    /// 覆盖失败模式：两个条件块互指形成无循环头的环，结构器可能反复穿过同一分支区域。
    /// 该形态允许走原始 <c>if (...) goto</c> 回退路径，因此不强制降级标记；但必须返回文本且结果确定，
    /// 防止未来改动把这条回退路径变成新的无限递归。
    /// <para>Covers two conditionals pointing at each other and forming a cycle without a loop
    /// header. This shape may legitimately fall back to a raw <c>if (...) goto</c> comment, so no
    /// degradation marker is required; rendering must still return text deterministically, which
    /// keeps a future change from turning this fallback into fresh unbounded recursion.</para>
    /// </summary>
    [Fact]
    public void MutualConditional_CycleWithoutLoopHeader_RendersTextDeterministically()
    {
        var dex = BuildSingleClassDex([0x1012, 0x0038, 0x0003, 0x000E, 0x0038, 0xFFFD, 0x000E]);

        var output = LightweightDecompiler.DecompileAll(dex);

        Assert.NotEmpty(output);
        Assert.Contains("public class Main {", output);
        Assert.Equal(output, LightweightDecompiler.DecompileAll(dex));
    }

    /// <summary>
    /// 覆盖失败模式：一个类正常、另一个类的方法索引越界并在渲染期抛出 DexException。
    /// 修复前整次 DecompileAll 被异常终止；修复后失败类被单行 <c>// decompiler:</c> 注释整体替换，
    /// 正常类继续完整输出，且失败类的方法体不再出现。
    /// <para>Covers one healthy class and one class whose method index is out of range, so rendering
    /// throws a DexException. Before the fix the exception escaped the whole DecompileAll; afterwards
    /// the failed class is replaced by a single <c>// decompiler:</c> line while the healthy class
    /// still renders completely and no body of the failed class appears.</para>
    /// </summary>
    [Fact]
    public void ClassIsolation_FailingClass_IsReplacedAndNeighbourSurvives()
    {
        var dex = BuildTwoClassDex();

        var output = LightweightDecompiler.DecompileAll(dex);

        Assert.Contains("public class Normal {", output);
        Assert.Contains("return 5;", output);
        Assert.Contains("// decompiler: class com.example.Broken failed: DexException:", output);
        Assert.DoesNotContain("public class Broken {", output);
        Assert.True(
            output.IndexOf("return 5;", StringComparison.Ordinal) <
            output.IndexOf("// decompiler: class com.example.Broken failed:", StringComparison.Ordinal));
    }

    /// <summary>
    /// 覆盖失败模式：连续 <c>add-int/2addr v0, v0</c> 让同一子表达式在渲染时指数展开，
    /// 修复前单个方法即可产出三百多万字符并耗尽渲染预算。修复后该表达式必须被预算降级，
    /// 方法输出有界（保守阈值 2,000,000 字符）并带 <c>// decompiler:</c> 标记，且结果确定。
    /// 线性寄存器分析只遍历方法体一次，循环回边不会重复放大表达式，因此这里用最直接的自倍增形态。
    /// <para>Covers repeated <c>add-int/2addr v0, v0</c>, which makes one shared subexpression expand
    /// exponentially while rendering: before the fix a single method emitted over three million
    /// characters and exhausted the render budget. Afterwards the expression must be degraded so the
    /// method output stays bounded (conservative 2,000,000-character threshold) with a
    /// <c>// decompiler:</c> marker, and repeated calls must agree. The linear register analysis walks
    /// the body once, so a loop back edge would not multiply expressions; the direct self-doubling
    /// form is the minimal deterministic trigger.</para>
    /// </summary>
    [Fact]
    public void ExpressionBudget_SharedSubexpressionExpansion_IsTruncatedAndBounded()
    {
        var dex = BuildSingleClassDex(BuildSharedSubexpressionInsns());

        var output = LightweightDecompiler.DecompileAll(dex);

        Assert.Contains("// decompiler: expression too complex truncated (", output);
        Assert.True(output.Length < 2_000_000, $"degraded method output was {output.Length} characters.");
        Assert.Equal(output, LightweightDecompiler.DecompileAll(dex));
    }

    /// <summary>构造只有一个类 Lcom/example/Main; 与一个 run()V 方法的 DEX。</summary>
    /// <param name="rawInsns">方法体的原始 16 位代码单元。</param>
    private static DexFile BuildSingleClassDex(ushort[] rawInsns)
    {
        var dex = new DexFile("035");
        dex.Strings.AddRange([
            "Lcom/example/Main;",
            "Ljava/lang/Object;",
            "run",
            "()V",
            "V"
        ]);
        dex.Types.AddRange([
            "Lcom/example/Main;",
            "Ljava/lang/Object;",
            "V"
        ]);
        dex.Protos.Add(new ProtoDefinition { ShortyIndex = 3, ReturnTypeIndex = 2 });
        dex.Methods.Add(new MethodId { ClassIndex = 0, ProtoIndex = 0, NameIndex = 2 });

        var cls = new ClassDefinition
        {
            TypeIndex = 0,
            AccessFlags = AccessFlags.Public,
            SuperclassIndex = 1
        };
        cls.DirectMethods.Add(new EncodedMethod
        {
            MethodIndex = 0,
            AccessFlags = AccessFlags.Public,
            Code = new CodeItem { RegistersSize = 1, InsSize = 0, OutsSize = 0, RawInsns = rawInsns }
        });
        dex.Classes.Add(cls);
        return dex;
    }

    /// <summary>构造 19 次自倍增（2 的 18 次方个展开节点）后返回 v0 的方法体。</summary>
    private static ushort[] BuildSharedSubexpressionInsns()
    {
        const int DoublingCount = 19;
        var insns = new ushort[DoublingCount + 2];
        insns[0] = 0x1012;
        for (var i = 0; i < DoublingCount; i++)
        {
            insns[i + 1] = 0x00B0;
        }
        insns[^1] = 0x000F;
        return insns;
    }

    /// <summary>
    /// 构造两个类：Normal 的 run() 返回 5；Broken 的方法索引 99 不存在，渲染时抛出 DexException。
    /// </summary>
    private static DexFile BuildTwoClassDex()
    {
        var dex = new DexFile("035");
        dex.Strings.AddRange([
            "Lcom/example/Normal;",
            "Lcom/example/Broken;",
            "Ljava/lang/Object;",
            "run",
            "()V",
            "V"
        ]);
        dex.Types.AddRange([
            "Lcom/example/Normal;",
            "Lcom/example/Broken;",
            "Ljava/lang/Object;",
            "V"
        ]);
        dex.Protos.Add(new ProtoDefinition { ShortyIndex = 4, ReturnTypeIndex = 3 });
        dex.Methods.Add(new MethodId { ClassIndex = 0, ProtoIndex = 0, NameIndex = 3 });

        var normal = new ClassDefinition
        {
            TypeIndex = 0,
            AccessFlags = AccessFlags.Public,
            SuperclassIndex = 2
        };
        normal.DirectMethods.Add(new EncodedMethod
        {
            MethodIndex = 0,
            AccessFlags = AccessFlags.Public,
            Code = new CodeItem { RegistersSize = 1, InsSize = 0, OutsSize = 0, RawInsns = [0x5012, 0x000F] }
        });
        dex.Classes.Add(normal);

        var broken = new ClassDefinition
        {
            TypeIndex = 1,
            AccessFlags = AccessFlags.Public,
            SuperclassIndex = 2
        };
        broken.DirectMethods.Add(new EncodedMethod
        {
            MethodIndex = 99,
            AccessFlags = AccessFlags.Public,
            Code = new CodeItem { RegistersSize = 1, InsSize = 0, OutsSize = 0, RawInsns = [0x000E] }
        });
        dex.Classes.Add(broken);
        return dex;
    }
}