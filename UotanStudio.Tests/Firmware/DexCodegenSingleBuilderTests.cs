using System.Text;
using UotanStudio.Firmware.Formats.Dex;
using UotanStudio.Firmware.Formats.Dex.Decompile;
using UotanStudio.Firmware.Formats.Dex.Smali;
using Xunit;

namespace UotanStudio.Tests.Firmware;

/// <summary>
/// Single-builder codegen tests: the internal append entry points reproduce the public string wrappers,
/// the indentation parameter shifts signature and closing brace, and the pre-decoded CFG overload matches
/// the decoding overload for the same instruction stream.
/// <para>单构建器代码生成测试：内部追加入口复现公共字符串包装、缩进参数移动签名与结束花括号，
/// 且预解码 CFG 重载对同一指令流与解码重载结果一致。</para>
/// </summary>
public sealed class DexCodegenSingleBuilderTests
{
    private const string Source = """
        .class public Lcom/example/Alpha;
        .super Ljava/lang/Object;
        .method public static calc(I)I
            .registers 2
            if-eqz p0, :done
            const/4 v0, 1
            return v0
            :done
            const/4 v0, 2
            return v0
        .end method
        .method public static empty()V
            .registers 1
            return-void
        .end method
        .class public abstract Lcom/example/Shape;
        .super Ljava/lang/Object;
        .method public abstract area()I
        .end method
        """;

    [Fact]
    public void AppendClass_MatchesRenderClassForEveryClass()
    {
        var dex = SmaliAssembler.Assemble(Source);
        var resolver = new MethodResolver(dex);
        foreach (var cls in dex.Classes)
        {
            var expected = JavaCodegen.RenderClass(dex, cls, resolver);
            var builder = new StringBuilder();
            JavaCodegen.AppendClass(builder, dex, cls, resolver);
            Assert.Equal(expected, builder.ToString());
        }
    }

    [Fact]
    public void AppendMethod_MatchesRenderMethodForEveryMethod()
    {
        var dex = SmaliAssembler.Assemble(Source);
        var resolver = new MethodResolver(dex);
        foreach (var cls in dex.Classes)
        {
            foreach (var method in cls.AllMethods)
            {
                var expected = JavaCodegen.RenderMethod(dex, method, cls, resolver);
                var builder = new StringBuilder();
                JavaCodegen.AppendMethod(builder, dex, method, cls, resolver, options: null, isInterface: false, indent: 1);
                Assert.Equal(expected, builder.ToString());
            }
        }
    }

    [Fact]
    public void AppendMethod_NestedIndent_ShiftsSignatureAndClosingBrace()
    {
        var dex = SmaliAssembler.Assemble(Source);
        var cls = dex.Classes[0];
        var method = cls.AllMethods.First(candidate => candidate.Code is not null);
        var builder = new StringBuilder();

        JavaCodegen.AppendMethod(builder, dex, method, cls, resolver: null, options: null, isInterface: false, indent: 2);

        var text = builder.ToString();
        Assert.StartsWith("        ", text, StringComparison.Ordinal);
        Assert.EndsWith("\n        }", text, StringComparison.Ordinal);
    }

    [Fact]
    public void CfgBuilder_DecodedInstructionsOverload_MatchesTwoArgumentOverload()
    {
        var dex = SmaliAssembler.Assemble(Source);
        foreach (var cls in dex.Classes)
        {
            foreach (var method in cls.AllMethods)
            {
                if (method.Code is not { } code)
                {
                    continue;
                }

                var decoded = code.Instructions.Count > 0
                    ? code.Instructions
                    : InstructionDecoder.Decode(code.RawInsns, dex);
                var expected = CfgBuilder.Build(code, dex);
                var actual = CfgBuilder.Build(code, dex, decoded);
                Assert.Equal(expected.Blocks.Count, actual.Blocks.Count);
                Assert.Equal(expected.SkippedExceptionRegionCount, actual.SkippedExceptionRegionCount);
                Assert.Equal(expected.ExceptionRegions.Count, actual.ExceptionRegions.Count);
                for (var i = 0; i < expected.Blocks.Count; i++)
                {
                    Assert.Equal(expected.Blocks[i].StartOffset, actual.Blocks[i].StartOffset);
                    Assert.Equal(expected.Blocks[i].EndOffset, actual.Blocks[i].EndOffset);
                    Assert.Equal(expected.Blocks[i].Kind, actual.Blocks[i].Kind);
                    Assert.Equal(expected.Blocks[i].Instructions.Count, actual.Blocks[i].Instructions.Count);
                }
            }
        }
    }
}