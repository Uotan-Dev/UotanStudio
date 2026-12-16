using UotanStudio.Firmware.Formats.Dex;
using UotanStudio.Firmware.Formats.Dex.Decompile;
using UotanStudio.Firmware.Formats.Dex.Models;
using Xunit;

namespace UotanStudio.Tests.Firmware;

/// <summary>
/// 异常区域模型测试：程序化构造 CodeItem 的 try/catch 表，断言指令边界校验、
/// 区间字节偏移、处理分支顺序与 catch-all，以及异常表端点成为 leader 后的块映射。
/// <para>Exception region model tests: programmatically built code items assert boundary validation, byte
/// ranges, handler arm order and catch-all resolution, and the block links produced by exception-table leaders.</para>
/// </summary>
public class DexExceptionRegionTests
{
    [Fact]
    public void Build_WithTypedHandler_ExposesByteRangeAndDescriptor()
    {
        var dex = BuildDex();
        var code = BuildCode([0x000E, 0x000E]);
        var handler = new CatchHandler();
        handler.Entries.Add(new CatchHandlerEntry { TypeIndex = 3, Address = 1 });
        code.Handlers.Add(handler);
        code.Tries.Add(new TryBlock { StartAddress = 0, InsnCount = 1, HandlerIndex = 0 });

        var cfg = CfgBuilder.Build(code, dex);

        var region = Assert.Single(cfg.ExceptionRegions);
        Assert.Equal(0, region.StartOffset);
        Assert.Equal(2, region.EndOffset);
        var arm = Assert.Single(region.Handlers);
        Assert.Equal("Ljava/io/IOException;", arm.TypeDescriptor);
        Assert.Equal(2, arm.TargetOffset);
        Assert.False(arm.IsCatchAll);
        Assert.False(region.HasCatchAll);
        Assert.Equal(-1, region.CatchAllTargetOffset);
        Assert.Equal(0, cfg.SkippedExceptionRegionCount);
        Assert.Equal(0, region.StartBlock?.StartOffset);
        Assert.Equal(2, region.EndBlock?.StartOffset);
        Assert.Equal(2, arm.TargetBlock?.StartOffset);
    }

    [Fact]
    public void Build_WithCatchAll_AppendsCatchAllAfterTypedArms()
    {
        var dex = BuildDex();
        var code = BuildCode([0x000E, 0x000E, 0x000E, 0x000E, 0x000E, 0x000E]);
        var handler = new CatchHandler();
        handler.Entries.Add(new CatchHandlerEntry { TypeIndex = 3, Address = 4 });
        handler.Entries.Add(new CatchHandlerEntry { TypeIndex = 4, Address = 5 });
        handler.CatchAllAddress = 2;
        code.Handlers.Add(handler);
        code.Tries.Add(new TryBlock { StartAddress = 2, InsnCount = 2, HandlerIndex = 0 });

        var cfg = CfgBuilder.Build(code, dex);

        var region = Assert.Single(cfg.ExceptionRegions);
        Assert.Equal(4, region.StartOffset);
        Assert.Equal(8, region.EndOffset);
        Assert.Equal(3, region.Handlers.Count);
        Assert.Equal("Ljava/io/IOException;", region.Handlers[0].TypeDescriptor);
        Assert.Equal(8, region.Handlers[0].TargetOffset);
        Assert.False(region.Handlers[0].IsCatchAll);
        Assert.Equal("Ljava/lang/RuntimeException;", region.Handlers[1].TypeDescriptor);
        Assert.Equal(10, region.Handlers[1].TargetOffset);
        Assert.Null(region.Handlers[2].TypeDescriptor);
        Assert.Equal(4, region.Handlers[2].TargetOffset);
        Assert.True(region.Handlers[2].IsCatchAll);
        Assert.True(region.HasCatchAll);
        Assert.Equal(4, region.CatchAllTargetOffset);
    }

    [Fact]
    public void Build_WithTriesOutOfOrder_SortsByStartOffsetAndKeepsFileOrderForTies()
    {
        var dex = BuildDex();
        var code = BuildCode([0x000E, 0x000E, 0x000E, 0x000E, 0x000E, 0x000E, 0x000E, 0x000E]);
        var ioHandler = new CatchHandler();
        ioHandler.Entries.Add(new CatchHandlerEntry { TypeIndex = 3, Address = 2 });
        var baseHandler = new CatchHandler();
        baseHandler.Entries.Add(new CatchHandlerEntry { TypeIndex = 5, Address = 3 });
        code.Handlers.Add(ioHandler);
        code.Handlers.Add(baseHandler);
        code.Tries.Add(new TryBlock { StartAddress = 4, InsnCount = 1, HandlerIndex = 0 });
        code.Tries.Add(new TryBlock { StartAddress = 0, InsnCount = 1, HandlerIndex = 1 });
        code.Tries.Add(new TryBlock { StartAddress = 4, InsnCount = 2, HandlerIndex = 1 });

        var cfg = CfgBuilder.Build(code, dex);

        Assert.Equal(3, cfg.ExceptionRegions.Count);
        Assert.Equal(0, cfg.ExceptionRegions[0].StartOffset);
        Assert.Equal("Ljava/lang/Exception;", cfg.ExceptionRegions[0].Handlers[0].TypeDescriptor);
        Assert.Equal(8, cfg.ExceptionRegions[1].StartOffset);
        Assert.Equal("Ljava/io/IOException;", cfg.ExceptionRegions[1].Handlers[0].TypeDescriptor);
        Assert.Equal(8, cfg.ExceptionRegions[2].StartOffset);
        Assert.Equal(12, cfg.ExceptionRegions[2].EndOffset);
        Assert.Equal("Ljava/lang/Exception;", cfg.ExceptionRegions[2].Handlers[0].TypeDescriptor);
        Assert.Equal(0, cfg.SkippedExceptionRegionCount);
    }

    [Fact]
    public void Build_WithUnresolvableHandlerIndexes_SkipsRangesAndCountsThem()
    {
        var dex = BuildDex();
        var code = BuildCode([0x000E, 0x000E]);
        var handler = new CatchHandler();
        handler.Entries.Add(new CatchHandlerEntry { TypeIndex = 5, Address = 0 });
        code.Handlers.Add(handler);
        code.Tries.Add(new TryBlock { StartAddress = 0, InsnCount = 1, HandlerIndex = -1 });
        code.Tries.Add(new TryBlock { StartAddress = 0, InsnCount = 1, HandlerIndex = 5 });
        code.Tries.Add(new TryBlock { StartAddress = 1, InsnCount = 1, HandlerIndex = 0 });

        var cfg = CfgBuilder.Build(code, dex);

        var region = Assert.Single(cfg.ExceptionRegions);
        Assert.Equal(2, region.StartOffset);
        Assert.Equal(4, region.EndOffset);
        Assert.Equal(2, cfg.SkippedExceptionRegionCount);
    }

    [Fact]
    public void Build_WithMisalignedOrInvalidEndpoints_SkipsRangesAndCountsThem()
    {
        var dex = BuildDex();
        var code = BuildCode([0x0013, 0x0000, 0x000E, 0x000E]);
        var badTarget = new CatchHandler();
        badTarget.Entries.Add(new CatchHandlerEntry { TypeIndex = 3, Address = 1 });
        var goodTarget = new CatchHandler();
        goodTarget.Entries.Add(new CatchHandlerEntry { TypeIndex = 3, Address = 0 });
        code.Handlers.Add(badTarget);
        code.Handlers.Add(goodTarget);
        code.Tries.Add(new TryBlock { StartAddress = 0, InsnCount = 1, HandlerIndex = 0 });
        code.Tries.Add(new TryBlock { StartAddress = 1, InsnCount = 1, HandlerIndex = 1 });
        code.Tries.Add(new TryBlock { StartAddress = 4, InsnCount = 4, HandlerIndex = 1 });

        var cfg = CfgBuilder.Build(code, dex);

        Assert.Empty(cfg.ExceptionRegions);
        Assert.Equal(3, cfg.SkippedExceptionRegionCount);
    }

    [Fact]
    public void Build_WithoutExceptionTable_ExposesEmptyRegions()
    {
        var dex = BuildDex();
        var code = BuildCode([0x000E]);

        var cfg = CfgBuilder.Build(code, dex);

        Assert.Empty(cfg.ExceptionRegions);
        Assert.Equal(0, cfg.SkippedExceptionRegionCount);
        Assert.Single(cfg.Blocks);
    }

    [Fact]
    public void Build_WithExceptionTable_AddsRegionEndpointLeaders()
    {
        var dex = BuildDex();
        ushort[] raw = [0x0000, 0x0000, 0x000E];
        var baselineCode = BuildCode(raw);
        var annotatedCode = BuildCode(raw);
        var handler = new CatchHandler();
        handler.Entries.Add(new CatchHandlerEntry { TypeIndex = 5, Address = 1 });
        annotatedCode.Handlers.Add(handler);
        annotatedCode.Tries.Add(new TryBlock { StartAddress = 0, InsnCount = 1, HandlerIndex = 0 });

        var baseline = CfgBuilder.Build(baselineCode, dex);
        var annotated = CfgBuilder.Build(annotatedCode, dex);

        Assert.Single(baseline.Blocks);
        Assert.Equal(2, annotated.Blocks.Count);
        Assert.Equal(0, annotated.Blocks[0].StartOffset);
        Assert.Equal(2, annotated.Blocks[1].StartOffset);
        var region = Assert.Single(annotated.ExceptionRegions);
        Assert.Equal(0, region.StartBlock?.StartOffset);
        Assert.Equal(2, region.EndBlock?.StartOffset);
        Assert.Equal(2, region.Handlers[0].TargetBlock?.StartOffset);
    }

    private static CodeItem BuildCode(ushort[] rawInsns) => new()
    {
        RegistersSize = 2,
        InsSize = 0,
        OutsSize = 0,
        RawInsns = rawInsns
    };

    private static DexFile BuildDex()
    {
        var dex = new DexFile("035");
        dex.Strings.AddRange([
            "Lcom/example/Try;",
            "Ljava/lang/Object;",
            "run",
            "()V",
            "V",
            "Ljava/io/IOException;",
            "Ljava/lang/RuntimeException;",
            "Ljava/lang/Exception;"
        ]);
        dex.Types.AddRange([
            "Lcom/example/Try;",
            "Ljava/lang/Object;",
            "V",
            "Ljava/io/IOException;",
            "Ljava/lang/RuntimeException;",
            "Ljava/lang/Exception;"
        ]);
        dex.Protos.Add(new ProtoDefinition { ShortyIndex = 4, ReturnTypeIndex = 2 });
        dex.Methods.Add(new MethodId { ClassIndex = 0, ProtoIndex = 0, NameIndex = 2 });
        return dex;
    }
}