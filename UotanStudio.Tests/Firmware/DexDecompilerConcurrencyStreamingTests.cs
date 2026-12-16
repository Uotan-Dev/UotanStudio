using System.Text;
using UotanStudio.Firmware.Formats.Dex;
using UotanStudio.Firmware.Formats.Dex.Decompile;
using UotanStudio.Firmware.Formats.Dex.Smali;
using UotanStudio.Hash.Digests;
using Xunit;

namespace UotanStudio.Tests.Firmware;

/// <summary>
/// Decompiler concurrency and streaming tests: eight threads rendering one DEX match the sequential output,
/// the <see cref="TextWriter"/> overloads reproduce the string overloads byte for byte (locked by SHA-256),
/// and cancellation is observed before rendering and between classes.
/// <para>反编译器并发与流式测试：单份 DEX 上八线程渲染结果与串行一致，<see cref="TextWriter"/> 重载逐字节复现字符串重载
/// （以 SHA-256 锁定），取消在渲染前与类之间生效。</para>
/// </summary>
public sealed class DexDecompilerConcurrencyStreamingTests
{
    private const int ThreadCount = 8;

    [Fact]
    public async Task DecompileClass_SameDexEightThreads_MatchesSequentialOutput()
    {
        var bytes = SmaliAssembler.Assemble(CreateSource(8)).ToArray();
        var baselineDex = DexFile.Load(bytes);
        var parallelDex = DexFile.Load(bytes);
        var baseline = new string[baselineDex.Classes.Count];
        for (var i = 0; i < baseline.Length; i++)
        {
            baseline[i] = LightweightDecompiler.DecompileClass(baselineDex, baselineDex.Classes[i]);
        }

        const int rounds = 4;
        var results = new string[ThreadCount][];
        var tasks = new Task[ThreadCount];
        for (var t = 0; t < ThreadCount; t++)
        {
            var index = t;
            tasks[t] = Task.Factory.StartNew(
                () =>
                {
                    var texts = new string[parallelDex.Classes.Count];
                    for (var round = 0; round < rounds; round++)
                    {
                        for (var i = 0; i < parallelDex.Classes.Count; i++)
                        {
                            texts[i] = LightweightDecompiler.DecompileClass(parallelDex, parallelDex.Classes[i]);
                        }
                    }

                    results[index] = texts;
                },
                CancellationToken.None,
                TaskCreationOptions.LongRunning,
                TaskScheduler.Default);
        }

        await Task.WhenAll(tasks);

        foreach (var texts in results)
        {
            Assert.Equal(baseline, texts);
        }
    }

    [Fact]
    public void DecompileAll_StreamingWriter_MatchesStringOverloadBytes()
    {
        var dex = SmaliAssembler.Assemble(CreateSource(4));
        var expected = LightweightDecompiler.DecompileAll(dex);
        using var writer = new StringWriter();

        LightweightDecompiler.DecompileAll(dex, writer, cancellationToken: TestContext.Current.CancellationToken);

        var actual = writer.ToString();
        Assert.Equal(expected, actual);
        Assert.Equal(Utf8Sha256(expected), Utf8Sha256(actual));

        var guidedOptions = new DecompileOptions { Mode = DecompileOutputMode.BytecodeGuide };
        var guidedExpected = LightweightDecompiler.DecompileAll(dex, guidedOptions);
        using var guidedWriter = new StringWriter();
        LightweightDecompiler.DecompileAll(dex, guidedWriter, guidedOptions, TestContext.Current.CancellationToken);
        Assert.Equal(guidedExpected, guidedWriter.ToString());
    }

    [Fact]
    public void DecompileClass_StreamingWriter_MatchesStringOverloadForEveryClass()
    {
        var dex = SmaliAssembler.Assemble(CreateSource(4));
        foreach (var cls in dex.Classes)
        {
            var expected = LightweightDecompiler.DecompileClass(dex, cls);
            using var writer = new StringWriter();
            LightweightDecompiler.DecompileClass(dex, cls, writer, cancellationToken: TestContext.Current.CancellationToken);
            var actual = writer.ToString();
            Assert.Equal(expected, actual);
            Assert.Equal(Utf8Sha256(expected), Utf8Sha256(actual));
        }
    }

    [Fact]
    public void DecompileAll_PreCancelledToken_ThrowsWithoutWriting()
    {
        var dex = SmaliAssembler.Assemble(CreateSource(2));
        using var source = new CancellationTokenSource();
        source.Cancel();
        using var writer = new StringWriter();

        Assert.Throws<OperationCanceledException>(
            () => LightweightDecompiler.DecompileAll(dex, writer, cancellationToken: source.Token));
        Assert.Empty(writer.ToString());
    }

    [Fact]
    public void DecompileClass_PreCancelledToken_ThrowsWithoutWriting()
    {
        var dex = SmaliAssembler.Assemble(CreateSource(2));
        using var source = new CancellationTokenSource();
        source.Cancel();
        using var writer = new StringWriter();

        Assert.Throws<OperationCanceledException>(
            () => LightweightDecompiler.DecompileClass(dex, dex.Classes[0], writer, cancellationToken: source.Token));
        Assert.Empty(writer.ToString());
    }

    [Fact]
    public void DecompileAll_CancelledMidStream_KeepsWrittenPrefix()
    {
        var dex = SmaliAssembler.Assemble(CreateSource(4));
        var expected = LightweightDecompiler.DecompileAll(dex);
        using var source = new CancellationTokenSource();
        using var writer = new CancelAfterFirstClassWriter(source);

        Assert.Throws<OperationCanceledException>(
            () => LightweightDecompiler.DecompileAll(dex, writer, cancellationToken: source.Token));

        var partial = writer.ToString();
        Assert.True(partial.Length > 0);
        Assert.True(partial.Length < expected.Length);
        Assert.StartsWith(partial, expected, StringComparison.Ordinal);
    }

    private static string Utf8Sha256(string text) =>
        Convert.ToHexString(Sha256.ComputeHash(Encoding.UTF8.GetBytes(text)));

    private static string CreateSource(int callerCount)
    {
        var source = new StringBuilder();
        source.AppendLine(".class public Lcom/example/Base;");
        source.AppendLine(".super Ljava/lang/Object;");
        source.AppendLine(".method public static foo(Ljava/lang/Object;)V");
        source.AppendLine("    .registers 1");
        source.AppendLine("    return-void");
        source.AppendLine(".end method");
        source.AppendLine(".class public Lcom/example/Target;");
        source.AppendLine(".super Lcom/example/Base;");
        source.AppendLine(".method public static foo(Ljava/lang/String;)V");
        source.AppendLine("    .registers 1");
        source.AppendLine("    return-void");
        source.AppendLine(".end method");
        for (var i = 0; i < callerCount; i++)
        {
            source.AppendLine($".class public Lcom/example/Caller{i};");
            source.AppendLine(".super Ljava/lang/Object;");
            source.AppendLine(".method public static call()V");
            source.AppendLine("    .registers 2");
            source.AppendLine("    const-string v0, \"x\"");
            source.AppendLine("    invoke-static {v0}, Lcom/example/Target;->foo(Ljava/lang/Object;)V");
            source.AppendLine("    const-string v1, \"y\"");
            source.AppendLine("    invoke-static {v1}, Lcom/example/Target;->foo(Ljava/lang/Object;)V");
            source.AppendLine("    return-void");
            source.AppendLine(".end method");
        }

        return source.ToString();
    }

    private sealed class CancelAfterFirstClassWriter(CancellationTokenSource source) : StringWriter
    {
        private int _lines;

        public override void WriteLine()
        {
            base.WriteLine();
            _lines++;
            if (_lines == 2)
            {
                source.Cancel();
            }
        }
    }
}