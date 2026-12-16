using UotanStudio.Firmware.Formats.Dex;
using UotanStudio.Firmware.Formats.Dex.Decompile;
using UotanStudio.Firmware.Formats.Dex.Models;
using Xunit;

namespace UotanStudio.Tests.Firmware;

/// <summary>
/// B 行为回归测试：invoke-super 的 super 限定、非 void 调用结果的临时变量绑定与构造器链渲染。
/// <para>B behavior regression tests: the super qualifier for invoke-super, temporary-variable binding
/// of non-void invoke results, and constructor-chain rendering.</para>
/// </summary>
public class DexSemanticsTests
{
    /// <summary>
    /// 覆盖失败模式：invoke-super {p0} 的接收者寄存器未预置，被当作未知值渲染成 this.run()，
    /// 父类调用因此退化成当前类的自调用。修复后必须以 super. 限定且不出现 this. 形式。
    /// <para>Covers an invoke-super {p0} whose receiver register was not seeded, so it rendered as
    /// the unknown value this.run() and the parent call degraded into a self call. Afterwards the
    /// callee must be qualified with super. and never with this.</para>
    /// </summary>
    [Fact]
    public void InvokeSuper_OverrideMethod_RendersSuperQualifiedCall()
    {
        var dex = BuildSuperCallDex();

        var output = LightweightDecompiler.DecompileAll(dex);

        Assert.Contains("super.run();", output);
        Assert.DoesNotContain("this.run(", output);
    }

    /// <summary>
    /// 覆盖失败模式：invoke 先单独输出一次调用语句，move-result 又把同一调用表达式绑定到寄存器，
    /// 后续 return 再渲染一次，导致同一调用文本出现两遍且结果没有临时变量。修复后调用只出现一次，
    /// 并以声明返回类型绑定到 move-result 目标的寄存器名。
    /// <para>Covers an invoke that emitted its own call statement, then move-result bound the same
    /// call expression to a register and a later return rendered it again, so the call text appeared
    /// twice without a temporary variable. Afterwards the call appears once and is bound to the
    /// move-result register name using the declared return type.</para>
    /// </summary>
    [Fact]
    public void InvokeResult_MoveResult_BindsCallOnceToTemporary()
    {
        var dex = BuildCallWithResultDex();

        var output = LightweightDecompiler.DecompileAll(dex);

        Assert.Equal(1, CountOccurrences(output, "this.foo("));
        Assert.Contains("int v0 = this.foo();", output);
        Assert.Contains("return v0;", output);
    }

    /// <summary>
    /// 覆盖失败模式：父类构造器调用因接收者未预置而只留下 // invoke-direct 原始注释。
    /// 修复后必须渲染为无参的 super(); 且不再出现 invoke-direct 注释。
    /// <para>Covers a superclass constructor call that only produced a raw // invoke-direct
    /// comment because the receiver was not seeded. Afterwards it must render as a no-argument
    /// super(); with no invoke-direct comment left behind.</para>
    /// </summary>
    [Fact]
    public void ConstructorChain_SuperDelegation_RendersSuperCall()
    {
        var dex = BuildSuperConstructorDex();

        var output = LightweightDecompiler.DecompileAll(dex);

        Assert.Contains("super();", output);
        Assert.DoesNotContain("// invoke-direct", output);
    }

    /// <summary>
    /// 覆盖失败模式：同类构造器互调（OwnerClass 与当前类相同）同样被降级为 // invoke-direct 注释。
    /// 修复后必须渲染为 this();，从而与 super(); 区分开。
    /// <para>Covers a same-class constructor delegation (OwnerClass equal to the current class) that
    /// was likewise degraded to a raw // invoke-direct comment. Afterwards it must render as
    /// this(); so it stays distinguishable from super();.</para>
    /// </summary>
    [Fact]
    public void ConstructorChain_ThisDelegation_RendersThisCall()
    {
        var dex = BuildThisConstructorDex();

        var output = LightweightDecompiler.DecompileAll(dex);

        Assert.Contains("this();", output);
        Assert.DoesNotContain("// invoke-direct", output);
    }

    /// <summary>构造 Lcom/example/Child; extends Lcom/example/Base;，其 run() 以 invoke-super 调父类 run()。</summary>
    private static DexFile BuildSuperCallDex()
    {
        var dex = new DexFile("035");
        dex.Strings.AddRange([
            "Lcom/example/Child;",
            "Lcom/example/Base;",
            "Ljava/lang/Object;",
            "run",
            "()V",
            "V"
        ]);
        dex.Types.AddRange([
            "Lcom/example/Child;",
            "Lcom/example/Base;",
            "Ljava/lang/Object;",
            "V"
        ]);
        dex.Protos.Add(new ProtoDefinition { ShortyIndex = 5, ReturnTypeIndex = 3 });
        dex.Methods.Add(new MethodId { ClassIndex = 1, ProtoIndex = 0, NameIndex = 3 });
        dex.Methods.Add(new MethodId { ClassIndex = 0, ProtoIndex = 0, NameIndex = 3 });

        var baseClass = new ClassDefinition { TypeIndex = 1, AccessFlags = AccessFlags.Public, SuperclassIndex = 2 };
        baseClass.VirtualMethods.Add(new EncodedMethod
        {
            MethodIndex = 0,
            AccessFlags = AccessFlags.Public,
            Code = new CodeItem { RegistersSize = 1, InsSize = 1, OutsSize = 0, RawInsns = [0x000E] }
        });
        dex.Classes.Add(baseClass);

        var child = new ClassDefinition { TypeIndex = 0, AccessFlags = AccessFlags.Public, SuperclassIndex = 1 };
        child.VirtualMethods.Add(new EncodedMethod
        {
            MethodIndex = 1,
            AccessFlags = AccessFlags.Public,
            Code = new CodeItem { RegistersSize = 1, InsSize = 1, OutsSize = 1, RawInsns = [0x106F, 0x0000, 0x0000, 0x000E] }
        });
        dex.Classes.Add(child);
        return dex;
    }

    /// <summary>构造 run()I：invoke-virtual {p0}, Child-&gt;foo()I；move-result v0；return v0。</summary>
    private static DexFile BuildCallWithResultDex()
    {
        var dex = new DexFile("035");
        dex.Strings.AddRange([
            "Lcom/example/Child;",
            "Ljava/lang/Object;",
            "foo",
            "run",
            "()I",
            "I",
            "V"
        ]);
        dex.Types.AddRange([
            "Lcom/example/Child;",
            "Ljava/lang/Object;",
            "I",
            "V"
        ]);
        dex.Protos.Add(new ProtoDefinition { ShortyIndex = 5, ReturnTypeIndex = 2 });
        dex.Methods.Add(new MethodId { ClassIndex = 0, ProtoIndex = 0, NameIndex = 2 });
        dex.Methods.Add(new MethodId { ClassIndex = 0, ProtoIndex = 0, NameIndex = 3 });

        var child = new ClassDefinition { TypeIndex = 0, AccessFlags = AccessFlags.Public, SuperclassIndex = 1 };
        child.DirectMethods.Add(new EncodedMethod
        {
            MethodIndex = 1,
            AccessFlags = AccessFlags.Public,
            Code = new CodeItem { RegistersSize = 2, InsSize = 1, OutsSize = 1, RawInsns = [0x106E, 0x0000, 0x0001, 0x000A, 0x000F] }
        });
        dex.Classes.Add(child);
        return dex;
    }

    /// <summary>构造 Child extends Base，Child 构造器以 invoke-direct 调 Base.&lt;init&gt;()V。</summary>
    private static DexFile BuildSuperConstructorDex()
    {
        var dex = new DexFile("035");
        dex.Strings.AddRange([
            "Lcom/example/Child;",
            "Lcom/example/Base;",
            "Ljava/lang/Object;",
            "<init>",
            "()V",
            "V"
        ]);
        dex.Types.AddRange([
            "Lcom/example/Child;",
            "Lcom/example/Base;",
            "Ljava/lang/Object;",
            "V"
        ]);
        dex.Protos.Add(new ProtoDefinition { ShortyIndex = 5, ReturnTypeIndex = 3 });
        dex.Methods.Add(new MethodId { ClassIndex = 1, ProtoIndex = 0, NameIndex = 3 });
        dex.Methods.Add(new MethodId { ClassIndex = 0, ProtoIndex = 0, NameIndex = 3 });

        var baseClass = new ClassDefinition { TypeIndex = 1, AccessFlags = AccessFlags.Public, SuperclassIndex = 2 };
        baseClass.DirectMethods.Add(new EncodedMethod
        {
            MethodIndex = 0,
            AccessFlags = AccessFlags.Public,
            Code = new CodeItem { RegistersSize = 1, InsSize = 1, OutsSize = 0, RawInsns = [0x000E] }
        });
        dex.Classes.Add(baseClass);

        var child = new ClassDefinition { TypeIndex = 0, AccessFlags = AccessFlags.Public, SuperclassIndex = 1 };
        child.DirectMethods.Add(new EncodedMethod
        {
            MethodIndex = 1,
            AccessFlags = AccessFlags.Public,
            Code = new CodeItem { RegistersSize = 1, InsSize = 1, OutsSize = 1, RawInsns = [0x1070, 0x0000, 0x0000, 0x000E] }
        });
        dex.Classes.Add(child);
        return dex;
    }

    /// <summary>构造同类两个构造器：&lt;init&gt;()V 与 &lt;init&gt;(I)V；后者以 this() 委托前者。</summary>
    private static DexFile BuildThisConstructorDex()
    {
        var dex = new DexFile("035");
        dex.Strings.AddRange([
            "Lcom/example/Child;",
            "Ljava/lang/Object;",
            "<init>",
            "()V",
            "(I)V",
            "V",
            "I"
        ]);
        dex.Types.AddRange([
            "Lcom/example/Child;",
            "Ljava/lang/Object;",
            "V",
            "I"
        ]);
        dex.Protos.Add(new ProtoDefinition { ShortyIndex = 5, ReturnTypeIndex = 2 });
        dex.Protos.Add(new ProtoDefinition { ShortyIndex = 5, ReturnTypeIndex = 2, ParameterTypeIndices = [3] });
        dex.Methods.Add(new MethodId { ClassIndex = 0, ProtoIndex = 0, NameIndex = 2 });
        dex.Methods.Add(new MethodId { ClassIndex = 0, ProtoIndex = 1, NameIndex = 2 });

        var child = new ClassDefinition { TypeIndex = 0, AccessFlags = AccessFlags.Public, SuperclassIndex = 1 };
        child.DirectMethods.Add(new EncodedMethod
        {
            MethodIndex = 0,
            AccessFlags = AccessFlags.Public,
            Code = new CodeItem { RegistersSize = 1, InsSize = 1, OutsSize = 0, RawInsns = [0x000E] }
        });
        child.DirectMethods.Add(new EncodedMethod
        {
            MethodIndex = 1,
            AccessFlags = AccessFlags.Public,
            Code = new CodeItem { RegistersSize = 2, InsSize = 2, OutsSize = 1, RawInsns = [0x1070, 0x0000, 0x0000, 0x000E] }
        });
        dex.Classes.Add(child);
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