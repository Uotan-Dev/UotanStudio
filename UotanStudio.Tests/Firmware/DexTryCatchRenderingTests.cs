using UotanStudio.Firmware.Formats.Dex;
using UotanStudio.Firmware.Formats.Dex.Decompile;
using UotanStudio.Firmware.Formats.Dex.Models;
using Xunit;

namespace UotanStudio.Tests.Firmware;

/// <summary>
/// try/catch 渲染测试：程序化构造带异常表的方法，断言 try 语句、catch 参数绑定、
/// catch-all 的 finally/Throwable 两种形态，以及 move-exception 不再输出原始注释。
/// <para>Try/catch rendering tests: programmatically built methods with an exception table assert the try
/// statement, catch parameter binding, both catch-all forms and the removal of the move-exception comment.</para>
/// </summary>
public class DexTryCatchRenderingTests
{
    [Fact]
    public void TryCatch_WithTypedHandler_RendersTryAndCatch()
    {
        var (dex, code) = BuildDex([0x0027, 0x000D, 0x000E]);
        var handler = new CatchHandler();
        handler.Entries.Add(new CatchHandlerEntry { TypeIndex = 3, Address = 1 });
        code.Handlers.Add(handler);
        code.Tries.Add(new TryBlock { StartAddress = 0, InsnCount = 1, HandlerIndex = 0 });

        var output = LightweightDecompiler.DecompileAll(dex);

        Assert.Contains("try {", output);
        Assert.Contains("throw v0;", output);
        Assert.Contains("catch (java.io.IOException e0) {", output);
        Assert.Contains("return;", output);
        Assert.DoesNotContain("move-exception", output);
    }

    [Fact]
    public void CatchAll_ThatRethrowsCaughtException_RendersFinally()
    {
        var (dex, code) = BuildDex([0x0027, 0x000D, 0x0027]);
        var handler = new CatchHandler { CatchAllAddress = 1 };
        code.Handlers.Add(handler);
        code.Tries.Add(new TryBlock { StartAddress = 0, InsnCount = 1, HandlerIndex = 0 });

        var output = LightweightDecompiler.DecompileAll(dex);

        Assert.Contains("try {", output);
        Assert.Contains("finally {", output);
        Assert.DoesNotContain("catch (java.lang.Throwable", output);
    }

    [Fact]
    public void CatchAll_WithoutRethrow_RendersThrowableCatch()
    {
        var (dex, code) = BuildDex([0x0027, 0x000D, 0x000E]);
        var handler = new CatchHandler { CatchAllAddress = 1 };
        code.Handlers.Add(handler);
        code.Tries.Add(new TryBlock { StartAddress = 0, InsnCount = 1, HandlerIndex = 0 });

        var output = LightweightDecompiler.DecompileAll(dex);

        Assert.Contains("catch (java.lang.Throwable e0) {", output);
        Assert.DoesNotContain("finally {", output);
    }

    [Fact]
    public void TryCatch_WithUnresolvableRange_KeepsRawMoveExceptionComment()
    {
        var (dex, code) = BuildDex([0x0013, 0x0000, 0x000D, 0x000E]);
        var handler = new CatchHandler();
        handler.Entries.Add(new CatchHandlerEntry { TypeIndex = 3, Address = 2 });
        code.Handlers.Add(handler);
        code.Tries.Add(new TryBlock { StartAddress = 0, InsnCount = 1, HandlerIndex = 0 });

        var output = LightweightDecompiler.DecompileAll(dex);

        Assert.DoesNotContain("try {", output);
        Assert.Contains("move-exception", output);
    }

    private static (DexFile Dex, CodeItem Code) BuildDex(ushort[] rawInsns)
    {
        var dex = new DexFile("035");
        dex.Strings.AddRange([
            "Lcom/example/Try;",
            "Ljava/lang/Object;",
            "run",
            "()V",
            "V",
            "Ljava/io/IOException;"
        ]);
        dex.Types.AddRange([
            "Lcom/example/Try;",
            "Ljava/lang/Object;",
            "V",
            "Ljava/io/IOException;"
        ]);
        dex.Protos.Add(new ProtoDefinition { ShortyIndex = 3, ReturnTypeIndex = 2 });
        dex.Methods.Add(new MethodId { ClassIndex = 0, ProtoIndex = 0, NameIndex = 2 });

        var code = new CodeItem { RegistersSize = 1, InsSize = 0, OutsSize = 0, RawInsns = rawInsns };
        var cls = new ClassDefinition { TypeIndex = 0, SuperclassIndex = 1 };
        cls.DirectMethods.Add(new EncodedMethod { MethodIndex = 0, Code = code });
        dex.Classes.Add(cls);
        return (dex, code);
    }
}