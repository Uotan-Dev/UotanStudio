using UotanStudio.Firmware.Formats.Dex;
using UotanStudio.Firmware.Formats.Dex.Decompile;
using UotanStudio.Firmware.Formats.Dex.Models;
using Xunit;

namespace UotanStudio.Tests.Firmware;

/// <summary>
/// B3-B5 行为回归测试：浮点与布尔字面量的类型语境、数组构造、静态字段初值与转型接收者的括号。
/// <para>B3-B5 behavior regression tests: type context for floating-point and boolean literals,
/// array construction, static field initializers and parentheses around cast receivers.</para>
/// </summary>
public class DexLiteralArrayTests
{
    /// <summary>
    /// 覆盖失败模式：const/high16 的 16 位立即数按整数渲染，0x40000000 输出 1073741824 而不是 float 位模式。
    /// 修复后返回类型为 float 的方法必须渲染最短往返十进制加 f 后缀。
    /// <para>Covers a const/high16 16-bit immediate rendered as an integer, emitting 1073741824
    /// instead of its float bit pattern. Afterwards a method returning float must render the
    /// shortest round-trip decimal with the f suffix.</para>
    /// </summary>
    [Fact]
    public void FloatReturn_ConstHigh16_RendersSingleSuffix()
    {
        var dex = BuildFloatDex();

        var output = LightweightDecompiler.DecompileAll(dex);

        Assert.Contains("return 2.0f;", output);
        Assert.DoesNotContain("1073741824", output);
    }

    /// <summary>
    /// 覆盖失败模式：boolean 返回语境下 const/4 的 1/0 仍渲染为数字。修复后必须渲染 true/false，
    /// 而 int 返回语境保持数字，避免把类型语境扩大到所有整数常量。
    /// <para>Covers const/4 1/0 still rendered as numbers in a boolean return context. Afterwards
    /// they must render as true/false while an int return context keeps the numbers, preventing the
    /// type context from leaking to every integer constant.</para>
    /// </summary>
    [Fact]
    public void BooleanReturn_Const4_RendersTrueFalseAndKeepsIntNumbers()
    {
        var dex = BuildBooleanDex();

        var output = LightweightDecompiler.DecompileAll(dex);

        Assert.Contains("return true;", output);
        Assert.Contains("return false;", output);
        Assert.Contains("return 1;", output);
    }

    /// <summary>
    /// 覆盖失败模式：new-array 的长度错误地取自目标寄存器（或整个表达式因类型操作数取错而未生成），
    /// 输出 return v0。修复后长度必须取 operands[1] 的寄存器表达式，并内联为 new int[3]。
    /// <para>Covers new-array taking its length from the destination register (or dropping the
    /// expression because the type operand was read from the wrong slot), which rendered return v0.
    /// Afterwards the length must come from the operands[1] register expression and inline as
    /// new int[3].</para>
    /// </summary>
    [Fact]
    public void NewArray_SizeOperand_RendersElementTypeAndLength()
    {
        var dex = BuildNewArrayDex();

        var output = LightweightDecompiler.DecompileAll(dex);

        Assert.Contains("return new int[3];", output);
    }

    /// <summary>
    /// 覆盖失败模式：filled-new-array 渲染为 Java 不合法的 new int[2] { 1, 2 }。修复后必须使用
    /// 空方括号加初始化列表，即 new int[] { 1, 2 }。
    /// <para>Covers filled-new-array rendered as the invalid Java new int[2] { 1, 2 }. Afterwards it
    /// must use empty brackets plus an initializer list, new int[] { 1, 2 }.</para>
    /// </summary>
    [Fact]
    public void FilledNewArray_Registers_RendersInlineInitializer()
    {
        var dex = BuildFilledArrayDex();

        var output = LightweightDecompiler.DecompileAll(dex);

        Assert.Contains("return new int[] { 1, 2 };", output);
    }

    /// <summary>
    /// 覆盖失败模式：静态字段只输出声明，ClassDefinition.StaticValues 中的初值被丢弃。
    /// 修复后 int 静态初值必须渲染为 public static int count = 5;。
    /// <para>Covers a static field emitted as a declaration only, dropping the initializer stored in
    /// ClassDefinition.StaticValues. Afterwards the int static value must render as
    /// public static int count = 5;.</para>
    /// </summary>
    [Fact]
    public void StaticField_IntStaticValue_RendersInitializer()
    {
        var dex = BuildStaticFieldDex();

        var output = LightweightDecompiler.DecompileAll(dex);

        Assert.Contains("public static int count = 5;", output);
    }

    /// <summary>
    /// 覆盖失败模式：CastExpr 作为调用接收者时缺少外层括号，渲染成 (Child) v0.foo()，
    /// 语义变成对转型结果调用 foo。修复后必须输出 ((Child) v0).foo()。
    /// <para>Covers a CastExpr used as a call receiver without outer parentheses, rendering
    /// (Child) v0.foo() and turning the call into a member access on the cast result. Afterwards it
    /// must render ((Child) v0).foo().</para>
    /// </summary>
    [Fact]
    public void CastReceiver_TypeCast_RendersParenthesizedTarget()
    {
        var dex = BuildCastReceiverDex();

        var output = LightweightDecompiler.DecompileAll(dex);

        Assert.Contains("((com.example.Child) v0).foo();", output);
    }

    /// <summary>构造 float run()：const/high16 v0,#0x40000000；return v0。</summary>
    private static DexFile BuildFloatDex()
    {
        var dex = new DexFile("035");
        dex.Strings.AddRange(["Lcom/example/Main;", "Ljava/lang/Object;", "run", "()F", "F"]);
        dex.Types.AddRange(["Lcom/example/Main;", "Ljava/lang/Object;", "F"]);
        dex.Protos.Add(new ProtoDefinition { ShortyIndex = 4, ReturnTypeIndex = 2 });
        dex.Methods.Add(new MethodId { ClassIndex = 0, ProtoIndex = 0, NameIndex = 2 });

        var cls = new ClassDefinition { TypeIndex = 0, AccessFlags = AccessFlags.Public, SuperclassIndex = 1 };
        cls.DirectMethods.Add(new EncodedMethod
        {
            MethodIndex = 0,
            AccessFlags = AccessFlags.Public,
            Code = new CodeItem { RegistersSize = 1, InsSize = 0, OutsSize = 0, RawInsns = [0x0015, 0x4000, 0x000F] }
        });
        dex.Classes.Add(cls);
        return dex;
    }

    /// <summary>构造 boolean yes()/no() 与 int one()：const/4 常量分别为 1、0、1。</summary>
    private static DexFile BuildBooleanDex()
    {
        var dex = new DexFile("035");
        dex.Strings.AddRange([
            "Lcom/example/Main;",
            "Ljava/lang/Object;",
            "yes",
            "no",
            "one",
            "()Z",
            "Z",
            "()I",
            "I"
        ]);
        dex.Types.AddRange(["Lcom/example/Main;", "Ljava/lang/Object;", "Z", "I"]);
        dex.Protos.Add(new ProtoDefinition { ShortyIndex = 6, ReturnTypeIndex = 2 });
        dex.Protos.Add(new ProtoDefinition { ShortyIndex = 8, ReturnTypeIndex = 3 });
        dex.Methods.Add(new MethodId { ClassIndex = 0, ProtoIndex = 0, NameIndex = 2 });
        dex.Methods.Add(new MethodId { ClassIndex = 0, ProtoIndex = 0, NameIndex = 3 });
        dex.Methods.Add(new MethodId { ClassIndex = 0, ProtoIndex = 1, NameIndex = 4 });

        var cls = new ClassDefinition { TypeIndex = 0, AccessFlags = AccessFlags.Public, SuperclassIndex = 1 };
        cls.DirectMethods.Add(new EncodedMethod
        {
            MethodIndex = 0,
            AccessFlags = AccessFlags.Public,
            Code = new CodeItem { RegistersSize = 1, InsSize = 0, OutsSize = 0, RawInsns = [0x1012, 0x000F] }
        });
        cls.DirectMethods.Add(new EncodedMethod
        {
            MethodIndex = 1,
            AccessFlags = AccessFlags.Public,
            Code = new CodeItem { RegistersSize = 1, InsSize = 0, OutsSize = 0, RawInsns = [0x0012, 0x000F] }
        });
        cls.DirectMethods.Add(new EncodedMethod
        {
            MethodIndex = 2,
            AccessFlags = AccessFlags.Public,
            Code = new CodeItem { RegistersSize = 1, InsSize = 0, OutsSize = 0, RawInsns = [0x1012, 0x000F] }
        });
        dex.Classes.Add(cls);
        return dex;
    }

    /// <summary>构造 int[] run()：const/4 v1,#3；new-array v0,v1,[I；move-result-object v0；return-object v0。</summary>
    private static DexFile BuildNewArrayDex()
    {
        var dex = new DexFile("035");
        dex.Strings.AddRange(["Lcom/example/Main;", "Ljava/lang/Object;", "run", "()[I", "[I", "I"]);
        dex.Types.AddRange(["Lcom/example/Main;", "Ljava/lang/Object;", "[I", "I"]);
        dex.Protos.Add(new ProtoDefinition { ShortyIndex = 3, ReturnTypeIndex = 2 });
        dex.Methods.Add(new MethodId { ClassIndex = 0, ProtoIndex = 0, NameIndex = 2 });

        var cls = new ClassDefinition { TypeIndex = 0, AccessFlags = AccessFlags.Public, SuperclassIndex = 1 };
        cls.DirectMethods.Add(new EncodedMethod
        {
            MethodIndex = 0,
            AccessFlags = AccessFlags.Public | AccessFlags.Static,
            Code = new CodeItem { RegistersSize = 2, InsSize = 0, OutsSize = 0, RawInsns = [0x3112, 0x1023, 0x0002, 0x000C, 0x0011] }
        });
        dex.Classes.Add(cls);
        return dex;
    }

    /// <summary>构造 int[] run()：常量 1/2；filled-new-array {v0,v1},[I；move-result-object v0；return-object v0。</summary>
    private static DexFile BuildFilledArrayDex()
    {
        var dex = new DexFile("035");
        dex.Strings.AddRange(["Lcom/example/Main;", "Ljava/lang/Object;", "run", "()[I", "[I", "I"]);
        dex.Types.AddRange(["Lcom/example/Main;", "Ljava/lang/Object;", "[I", "I"]);
        dex.Protos.Add(new ProtoDefinition { ShortyIndex = 3, ReturnTypeIndex = 2 });
        dex.Methods.Add(new MethodId { ClassIndex = 0, ProtoIndex = 0, NameIndex = 2 });

        var cls = new ClassDefinition { TypeIndex = 0, AccessFlags = AccessFlags.Public, SuperclassIndex = 1 };
        cls.DirectMethods.Add(new EncodedMethod
        {
            MethodIndex = 0,
            AccessFlags = AccessFlags.Public | AccessFlags.Static,
            Code = new CodeItem { RegistersSize = 2, InsSize = 0, OutsSize = 0, RawInsns = [0x1012, 0x2112, 0x2024, 0x0002, 0x0010, 0x000C, 0x0011] }
        });
        dex.Classes.Add(cls);
        return dex;
    }

    /// <summary>构造带静态字段 count:I 且 StaticValues 为 int 5 的类。</summary>
    private static DexFile BuildStaticFieldDex()
    {
        var dex = new DexFile("035");
        dex.Strings.AddRange(["Lcom/example/Main;", "Ljava/lang/Object;", "count", "I"]);
        dex.Types.AddRange(["Lcom/example/Main;", "Ljava/lang/Object;", "I"]);
        dex.Fields.Add(new FieldId { ClassIndex = 0, TypeIndex = 2, NameIndex = 2 });

        var cls = new ClassDefinition { TypeIndex = 0, AccessFlags = AccessFlags.Public, SuperclassIndex = 1 };
        cls.StaticFields.Add(new EncodedField { FieldIndex = 0, AccessFlags = AccessFlags.Public | AccessFlags.Static });
        cls.StaticValues = [EncodedValue.Int(5)];
        dex.Classes.Add(cls);
        return dex;
    }

    /// <summary>构造 run()：check-cast v0,Child；invoke-virtual {v0},Child-&gt;foo()V；return-void。</summary>
    private static DexFile BuildCastReceiverDex()
    {
        var dex = new DexFile("035");
        dex.Strings.AddRange([
            "Lcom/example/Main;",
            "Ljava/lang/Object;",
            "Lcom/example/Child;",
            "run",
            "foo",
            "()V",
            "V"
        ]);
        dex.Types.AddRange(["Lcom/example/Main;", "Ljava/lang/Object;", "Lcom/example/Child;", "V"]);
        dex.Protos.Add(new ProtoDefinition { ShortyIndex = 6, ReturnTypeIndex = 3 });
        dex.Methods.Add(new MethodId { ClassIndex = 2, ProtoIndex = 0, NameIndex = 4 });
        dex.Methods.Add(new MethodId { ClassIndex = 0, ProtoIndex = 0, NameIndex = 3 });

        var cls = new ClassDefinition { TypeIndex = 0, AccessFlags = AccessFlags.Public, SuperclassIndex = 1 };
        cls.DirectMethods.Add(new EncodedMethod
        {
            MethodIndex = 1,
            AccessFlags = AccessFlags.Public,
            Code = new CodeItem { RegistersSize = 2, InsSize = 1, OutsSize = 1, RawInsns = [0x001F, 0x0002, 0x106E, 0x0000, 0x0000, 0x000E] }
        });
        dex.Classes.Add(cls);
        return dex;
    }
}