using System.Text;
using UotanStudio.Firmware.Formats.Dex.Models;

namespace UotanStudio.Firmware.Formats.Dex.Decompile;

/// <summary>Immutable facts about one encoded method used while decompiling its register stream.
/// <para>反编译方法寄存器流时使用的、关于单个已编码方法的不可变事实。</para></summary>
internal sealed class MethodContext
{
    /// <summary>Dex file that owns the method. <para>方法所属的已解析 DEX 文件。</para></summary>
    /// <value>Required; used to decode names, types and identifiers.
    /// <para>必填；用于解码名称、类型与标识。</para></value>
    public required DexFile Dex { get; init; }

    /// <summary>Encoded method holding the access flags and code item.
    /// <para>承载访问标志与代码项的已编码方法。</para></summary>
    /// <value>Required; <see cref="RegistersSize"/> and <see cref="InsSize"/> derive from its code item.
    /// <para>必填；<see cref="RegistersSize"/> 与 <see cref="InsSize"/> 取自其代码项。</para></value>
    public required EncodedMethod Method { get; init; }

    /// <summary>Class definition that declares the method. <para>声明该方法的类定义。</para></summary>
    /// <value>Nullable; <see langword="null"/> when the declaring class is unknown to the caller.
    /// <para>可空；调用方无法确定声明类时为 <see langword="null"/>。</para></value>
    public ClassDefinition? Class { get; init; }

    /// <summary>Method identifier record selected by the method index.
    /// <para>按方法索引取出的方法标识记录。</para></summary>
    /// <value>Required; carries the name, prototype and class indices.
    /// <para>必填；包含名称、原型与类索引。</para></value>
    public required MethodId MethodId { get; init; }

    /// <summary>Prototype record describing the parameter and return types.
    /// <para>描述参数与返回类型的原型记录。</para></summary>
    /// <value><see langword="null"/> when the prototype index does not resolve.
    /// <para>原型索引无法解析时为 <see langword="null"/>。</para></value>
    public ProtoDefinition? Proto { get; init; }

    /// <summary>Decoded method name. <para>解码后的方法名。</para></summary>
    /// <value>Required; <c>&lt;init&gt;</c> marks a constructor.
    /// <para>必填；<c>&lt;init&gt;</c> 表示构造器。</para></value>
    public required string MethodName { get; init; }

    /// <summary>Human-readable return type of the method. <para>方法返回类型的可读形式。</para></summary>
    /// <value>Required; <c>?</c> when the prototype does not resolve.
    /// <para>必填；原型无法解析时为 <c>?</c>。</para></value>
    public required string ReturnType { get; init; }

    /// <summary>Human-readable parameter types in declaration order.
    /// <para>按声明顺序排列的参数可读类型。</para></summary>
    /// <value>Required; empty when the prototype does not resolve.
    /// <para>必填；原型无法解析时为空数组。</para></value>
    public required string[] ParameterTypes { get; init; }

    /// <summary>Total register count declared by the code item. <para>代码项声明的寄存器总数。</para></summary>
    /// <value><c>0</c> when the method has no code item; the boundary between locals and arguments.
    /// <para>方法无代码项时为 <c>0</c>；是局部寄存器与参数寄存器的分界。</para></value>
    public int RegistersSize { get; init; }

    /// <summary>Number of incoming argument registers. <para>入参寄存器的数量。</para></summary>
    /// <value><c>0</c> when the method has no code item; instance methods reserve the lowest argument slot for <c>this</c>.
    /// <para>方法无代码项时为 <c>0</c>；实例方法会占用最低的参数槽位作为 <c>this</c>。</para></value>
    public int InsSize { get; init; }

    /// <summary>Whether the method carries the static access flag. <para>方法是否带有 static 访问标志。</para></summary>
    /// <value>Static methods have no <c>this</c> register. <para>static 方法没有 <c>this</c> 寄存器。</para></value>
    public bool IsStatic { get; init; }

    /// <summary>Whether the method is an instance constructor. <para>方法是否为实例构造器。</para></summary>
    /// <value>True when the decoded name equals <c>&lt;init&gt;</c>. <para>解码名称等于 <c>&lt;init&gt;</c> 时为 true。</para></value>
    public bool IsConstructor { get; init; }

    /// <summary>Human-readable name of the declaring class. <para>声明类的可读名称。</para></summary>
    /// <value><see langword="null"/> when <see cref="Class"/> is <see langword="null"/>.
    /// <para><see cref="Class"/> 为 <see langword="null"/> 时本值也为 <see langword="null"/>。</para></value>
    public string? ClassName { get; init; }

    private string[]? _localNames;
    private string[]? _argumentNames;

    /// <summary>
    /// Returns the readable name for a register, reusing per-method name tables instead of formatting
    /// a fresh string for every instruction operand. Names outside the tables fall back to formatting,
    /// which covers out-of-range registers from corrupted code items.
    /// <para>返回寄存器的可读名称，复用按方法构建的名称表，而不是为每条指令操作数格式化新串；
    /// 表外编号回退为格式化，以覆盖损坏代码项带来的越界寄存器。</para>
    /// </summary>
    /// <param name="reg">Raw Dalvik register number. <para>原始 Dalvik 寄存器编号。</para></param>
    /// <param name="argStart">First argument slot, <c>RegistersSize - InsSize</c>.
    /// <para>首个参数槽位，即 <c>RegistersSize - InsSize</c>。</para></param>
    /// <returns><c>this</c> for the lowest argument slot of an instance method, <c>pN</c> for other
    /// argument slots, otherwise <c>vN</c>.
    /// <para>实例方法最低参数槽位返回 <c>this</c>，其余参数槽位返回 <c>pN</c>，否则返回 <c>vN</c>。</para></returns>
    internal string GetRegisterName(int reg, int argStart)
    {
        if (reg >= argStart)
        {
            var j = reg - argStart;
            if (!IsStatic && j == 0)
            {
                return "this";
            }
            var arguments = _argumentNames ??= BuildNames(InsSize, 'p');
            return (uint)j < (uint)arguments.Length ? arguments[j] : $"p{j}";
        }

        var locals = _localNames ??= argStart <= 0 ? [] : BuildNames(argStart, 'v');
        return (uint)reg < (uint)locals.Length ? locals[reg] : $"v{reg}";
    }

    private static string[] BuildNames(int count, char prefix)
    {
        var names = new string[count];
        for (var i = 0; i < count; i++)
        {
            names[i] = $"{prefix}{i}";
        }
        return names;
    }

    /// <summary>
    /// Builds a method context from the model.
    /// <para>从模型构造方法上下文。</para>
    /// </summary>
    /// <param name="dex">Dex file used to resolve the method, prototype, names and types.
    /// <para>用于解析方法、原型、名称与类型的 DEX 文件。</para></param>
    /// <param name="method">Encoded method to describe. <para>待描述方法的已编码形式。</para></param>
    /// <param name="cls">Declaring class, or <see langword="null"/> when unknown.
    /// <para>声明类；未知时为 <see langword="null"/>。</para></param>
    /// <returns>A context with names, types and register geometry decoded from the model.
    /// <para>已从模型解码出名称、类型与寄存器几何信息的上下文。</para></returns>
    /// <exception cref="ArgumentNullException"><paramref name="dex"/> or <paramref name="method"/> is null.
    /// <para><paramref name="dex"/> 或 <paramref name="method"/> 为 null。</para></exception>
    /// <exception cref="DexException">The method index is out of range in the dex.
    /// <para>方法索引超出 DEX 范围。</para></exception>
    public static MethodContext Create(DexFile dex, EncodedMethod method, ClassDefinition? cls)
    {
        ArgumentNullException.ThrowIfNull(dex);
        ArgumentNullException.ThrowIfNull(method);

        var methodId = dex.GetMethod(method.MethodIndex)
            ?? throw new DexException($"Method index {method.MethodIndex} is out of range.");
        var proto = dex.GetProto(methodId.ProtoIndex);

        string[] parameterTypes;
        if (proto is null)
        {
            parameterTypes = [];
        }
        else
        {
            var indices = proto.ParameterTypeIndices;
            parameterTypes = new string[indices.Length];
            for (var i = 0; i < indices.Length; i++)
            {
                parameterTypes[i] = dex.FormatType(indices[i]);
            }
        }

        var name = dex.GetString(methodId.NameIndex);
        return new MethodContext
        {
            Dex = dex,
            Method = method,
            Class = cls,
            MethodId = methodId,
            Proto = proto,
            MethodName = name,
            ReturnType = proto is null ? "?" : dex.FormatType(proto.ReturnTypeIndex),
            ParameterTypes = parameterTypes,
            RegistersSize = method.Code?.RegistersSize ?? 0,
            InsSize = method.Code?.InsSize ?? 0,
            IsStatic = (method.AccessFlags & AccessFlags.Static) != 0,
            IsConstructor = name == "<init>",
            ClassName = cls is null ? null : dex.FormatType(cls.TypeIndex)
        };
    }
}

/// <summary>Per-instruction result of the linear register analysis.
/// <para>线性寄存器分析的逐指令结果。</para></summary>
internal sealed class LinearItem
{
    /// <summary>Instruction this item describes. <para>本条目对应的指令。</para></summary>
    /// <value>Read-only; assigned by the constructor. <para>只读；由构造函数赋值。</para></value>
    public Instruction Insn { get; }

    /// <summary>Java statement produced for this instruction.
    /// <para>为本指令生成的 Java 语句。</para></summary>
    /// <value>Writable hint for the code emitter; <see langword="null"/> when the instruction emits no statement.
    /// <para>供代码生成使用的可写提示；指令不产生语句时为 <see langword="null"/>。</para></value>
    public JavaStmt? Stmt { get; set; }

    /// <summary>Condition reconstructed for an if-test instruction.
    /// <para>为 if 判断指令重建的条件表达式。</para></summary>
    /// <value><see langword="null"/> unless the instruction is an if-test.
    /// <para>非 if 判断指令时为 <see langword="null"/>。</para></value>
    public JavaExpr? IfCondition { get; set; }

    /// <summary>Selector expression reconstructed for a switch instruction.
    /// <para>为 switch 指令重建的选择子表达式。</para></summary>
    /// <value><see langword="null"/> unless the instruction is a packed- or sparse-switch.
    /// <para>非 packed/sparse-switch 指令时为 <see langword="null"/>。</para></value>
    public JavaExpr? SwitchValue { get; set; }

    /// <summary>
    /// Creates a linear analysis item.
    /// <para>创建线性分析条目。</para>
    /// </summary>
    /// <param name="insn">Instruction the item carries. <para>条目所携带的指令。</para></param>
    public LinearItem(Instruction insn) => Insn = insn;
}

/// <summary>Linear pass over one method: per-instruction items plus the shared method context.
/// <para>对单个方法的线性遍历：逐指令条目与共享的方法上下文。</para></summary>
internal sealed class LinearAnalysis
{
    /// <summary>Analysed items in original instruction order.
    /// <para>按原始指令顺序排列的分析条目。</para></summary>
    /// <value>One <see cref="LinearItem"/> per instruction; grows during the analysis pass.
    /// <para>每条指令对应一个 <see cref="LinearItem"/>；分析过程中会追加。</para></value>
    public List<LinearItem> Items { get; } = [];

    /// <summary>Number of register writes degraded because the expression exceeded the complexity budget.
    /// <para>因表达式超出复杂度预算而被降级的寄存器写入次数。</para></summary>
    /// <value>Zero when every expression stayed within budget; otherwise the number of register hits that
    /// were replaced by an unknown-register expression.
    /// <para>所有表达式都在预算内时为零；否则为被替换为未知寄存器表达式的寄存器写入次数。</para></value>
    public int TruncatedExpressions { get; set; }

    /// <summary>Method the items belong to. <para>这些条目所属的方法上下文。</para></summary>
    /// <value>Read-only; assigned by the constructor. <para>只读；由构造函数赋值。</para></value>
    public MethodContext Context { get; }

    /// <summary>
    /// Creates a linear analysis result.
    /// <para>创建线性分析结果。</para>
    /// </summary>
    /// <param name="context">Method context shared by all items. <para>所有条目共享的方法上下文。</para></param>
    public LinearAnalysis(MethodContext context) => Context = context;
}

/// <summary>Symbolic pass that maps Dalvik registers to Java expressions, statements, if conditions and switch selectors.
/// <para>对寄存器做符号执行的遍历，把 Dalvik 寄存器映射为 Java 表达式、语句、if 条件与 switch 选择子。</para></summary>
internal static class RegisterAnalyzer
{
    /// <summary>Analyzes a method's instruction stream.<para>分析方法的指令流。</para></summary>
    /// <param name="ctx">Method context supplying names and register geometry.
    /// <para>提供名称与寄存器几何信息的方法上下文。</para></param>
    /// <param name="instructions">Decoded instructions in execution order.
    /// <para>按执行顺序解码的指令。</para></param>
    /// <param name="resolver">Overload resolver used to insert argument casts; <see langword="null"/> skips overload resolution.
    /// <para>用于插入实参转型的重载解析器；为 <see langword="null"/> 时不做重载解析。</para></param>
    /// <param name="options">Emission options; <see langword="null"/> uses <c>DecompileOptions.Default</c>.
    /// <para>输出选项；为 <see langword="null"/> 时使用 <c>DecompileOptions.Default</c>。</para></param>
    /// <param name="cfg">Optional control-flow graph. When supplied, block entry register states are
    /// computed to a fixed point and joined at merge points by reference equality; <see langword="null"/>
    /// keeps the linear pass. A failed or over-budget block analysis falls back to the linear pass.
    /// <para>可选的控制流图。提供时按不动点计算块入口寄存器状态，并在汇合点按引用相等取交集；
    /// 为 <see langword="null"/> 时保持线性遍历。分块分析失败或超出预算时回退到线性遍历。</para></param>
    /// <returns>Linear analysis whose items mirror the input order, one per instruction.
    /// <para>结果条目顺序与输入一致，每条指令一项。</para></returns>
    /// <exception cref="ArgumentNullException"><paramref name="ctx"/> or <paramref name="instructions"/> is null.
    /// <para><paramref name="ctx"/> 或 <paramref name="instructions"/> 为 null。</para></exception>
    public static LinearAnalysis Analyze(
        MethodContext ctx, List<Instruction> instructions, MethodResolver? resolver = null,
        DecompileOptions? options = null, Cfg? cfg = null)
    {
        ArgumentNullException.ThrowIfNull(ctx);
        ArgumentNullException.ThrowIfNull(instructions);
        options ??= DecompileOptions.Default;

        var payloads = BuildPayloadMap(instructions);
        var handlerNames = BuildHandlerNames(ctx, instructions);
        if (cfg is { HasInstructions: true, Entry: not null })
        {
            try
            {
                if (AnalyzeBlocks(ctx, instructions, cfg, resolver, options, payloads, handlerNames) is { } blockAnalysis)
                {
                    return blockAnalysis;
                }
            }
            catch (Exception ex) when (ex is not OutOfMemoryException)
            {
            }
        }

        return AnalyzeLinear(ctx, instructions, resolver, options, payloads, handlerNames);
    }

    private static Dictionary<int, Instruction> BuildPayloadMap(IReadOnlyList<Instruction> instructions)
    {
        var payloads = new Dictionary<int, Instruction>();
        foreach (var insn in instructions)
        {
            if (insn.Mnemonic.EndsWith("-payload", StringComparison.Ordinal))
            {
                payloads[insn.Offset] = insn;
            }
        }

        return payloads;
    }

    private static Dictionary<int, string> BuildHandlerNames(MethodContext ctx, IReadOnlyList<Instruction> instructions)
    {
        if (ctx.Method.Code is not { Tries.Count: > 0 } code)
        {
            return [];
        }

        var regions = CfgBuilder.ResolveExceptionRegions(code, ctx.Dex, instructions, out _);
        return ExceptionHandlerNames.Build(regions);
    }

    private static LinearAnalysis AnalyzeLinear(
        MethodContext ctx, List<Instruction> instructions, MethodResolver? resolver,
        DecompileOptions options, IReadOnlyDictionary<int, Instruction> payloads, Dictionary<int, string> handlerNames)
    {
        var analysis = new LinearAnalysis(ctx);
        var state = NewState(ctx, payloads, handlerNames, regs: null);
        SeedParameters(state, ctx);
        foreach (var insn in instructions)
        {
            analysis.Items.Add(Process(insn, ctx, state, resolver, options));
        }

        FlushPendingResult(state);
        analysis.TruncatedExpressions = state.TruncatedExpressions;
        return analysis;
    }

    /// <summary>
    /// Runs the block-scoped symbolic pass to a fixed point and materializes one item per instruction.
    /// <para>把按块作用域符号遍历运行到不动点，并为每条指令生成一个条目。</para>
    /// </summary>
    /// <param name="ctx">Method context supplying names and register geometry.
    /// <para>提供名称与寄存器几何信息的方法上下文。</para></param>
    /// <param name="instructions">Decoded instructions in stream order.
    /// <para>按指令流顺序排列的已解码指令。</para></param>
    /// <param name="cfg">Control-flow graph built from the same instructions.
    /// <para>由同一批指令构建的控制流图。</para></param>
    /// <param name="resolver">Optional overload resolver. <para>可选的重载解析器。</para></param>
    /// <param name="options">Emission options. <para>输出选项。</para></param>
    /// <param name="payloads">Payload pseudo instructions keyed by offset.
    /// <para>按偏移索引的负载伪指令。</para></param>
    /// <param name="handlerNames">Handler variable names for exception regions.
    /// <para>异常区域的处理程序变量名。</para></param>
    /// <returns>The block analysis, or <see langword="null"/> when the iteration budget is exhausted and
    /// the caller must fall back to the linear pass.
    /// <para>分块分析结果；迭代预算耗尽、调用方必须回退到线性遍历时为 <see langword="null"/>。</para></returns>
    private static LinearAnalysis? AnalyzeBlocks(
        MethodContext ctx, List<Instruction> instructions, Cfg cfg, MethodResolver? resolver,
        DecompileOptions options, IReadOnlyDictionary<int, Instruction> payloads, Dictionary<int, string> handlerNames)
    {
        var indexByInstruction = new Dictionary<Instruction, int>(instructions.Count);
        for (var i = 0; i < instructions.Count; i++)
        {
            indexByInstruction[instructions[i]] = i;
        }

        var items = new LinearItem?[instructions.Count];
        var truncations = new Dictionary<BasicBlock, int>();

        var seedState = NewState(ctx, payloads, handlerNames, regs: null);
        SeedParameters(seedState, ctx);
        var entries = new Dictionary<BasicBlock, Dictionary<int, JavaExpr>> { [cfg.Entry!] = new(seedState.Regs) };
        var pending = new Queue<BasicBlock>();
        pending.Enqueue(cfg.Entry!);
        var queued = new HashSet<BasicBlock> { cfg.Entry! };
        var processCount = 0;
        var limit = Math.Max(32, Math.Min(200_000, cfg.Blocks.Count * 4));

        while (pending.Count > 0)
        {
            var block = pending.Dequeue();
            queued.Remove(block);
            if (!entries.TryGetValue(block, out var entry))
            {
                continue;
            }

            if (++processCount > limit)
            {
                return null;
            }

            var state = NewState(ctx, payloads, handlerNames, entry);
            foreach (var insn in block.Instructions)
            {
                items[indexByInstruction[insn]] = Process(insn, ctx, state, resolver, options);
            }

            FlushPendingResult(state);
            truncations[block] = state.TruncatedExpressions;
            foreach (var successor in block.Successors)
            {
                if (Propagate(successor, state.Regs, entries) && queued.Add(successor))
                {
                    pending.Enqueue(successor);
                }
            }
        }

        foreach (var block in cfg.Blocks)
        {
            if (truncations.ContainsKey(block))
            {
                continue;
            }

            var state = NewState(ctx, payloads, handlerNames, regs: null);
            foreach (var insn in block.Instructions)
            {
                items[indexByInstruction[insn]] = Process(insn, ctx, state, resolver, options);
            }

            FlushPendingResult(state);
            truncations[block] = state.TruncatedExpressions;
        }

        var analysis = new LinearAnalysis(ctx);
        for (var i = 0; i < items.Length; i++)
        {
            analysis.Items.Add(items[i] ?? new LinearItem(instructions[i]));
        }

        var truncated = 0;
        foreach (var count in truncations.Values)
        {
            truncated += count;
        }

        analysis.TruncatedExpressions = truncated;
        return analysis;
    }

    private static State NewState(
        MethodContext ctx, IReadOnlyDictionary<int, Instruction> payloads,
        Dictionary<int, string> handlerNames, IReadOnlyDictionary<int, JavaExpr>? regs)
    {
        var state = new State(ctx, payloads) { HandlerNames = handlerNames };
        if (regs is not null)
        {
            foreach (var pair in regs)
            {
                state.Regs[pair.Key] = pair.Value;
            }
        }

        return state;
    }

    /// <summary>
    /// Propagates a block's output register state into one successor and joins it by reference equality:
    /// a register survives only when both incoming states hold the same expression object.
    /// <para>把块输出寄存器状态传播到单个后继并按引用相等汇合：仅当两个入状态持有同一表达式对象时
    /// 保留该寄存器。</para>
    /// </summary>
    /// <param name="successor">Successor block receiving the state. <para>接收状态的后继块。</para></param>
    /// <param name="output">Register state produced by the current block. <para>当前块产出的寄存器状态。</para></param>
    /// <param name="entries">Known block entry states. <para>已知的块入口状态。</para></param>
    /// <returns><see langword="true"/> when the successor's entry state changed.
    /// <para>后继块入口状态发生变化时为 <see langword="true"/>。</para></returns>
    private static bool Propagate(
        BasicBlock successor, Dictionary<int, JavaExpr> output,
        Dictionary<BasicBlock, Dictionary<int, JavaExpr>> entries)
    {
        if (!entries.TryGetValue(successor, out var existing))
        {
            entries[successor] = new Dictionary<int, JavaExpr>(output);
            return true;
        }

        List<int>? drops = null;
        foreach (var pair in existing)
        {
            if (!output.TryGetValue(pair.Key, out var value) || !ReferenceEquals(value, pair.Value))
            {
                (drops ??= []).Add(pair.Key);
            }
        }

        if (drops is null)
        {
            return false;
        }

        foreach (var register in drops)
        {
            existing.Remove(register);
        }

        return true;
    }

    /// <summary>
    /// Produces a readable name for a register (arguments p0..pn / this, others v0..vn).
    /// <para>按寄存器编号生成可读名称（参数 p0..pn / this，其余 v0..vn）。</para>
    /// </summary>
    /// <param name="ctx">Method context supplying the register geometry and static flag.
    /// <para>提供寄存器几何与 static 标志的方法上下文。</para></param>
    /// <param name="reg">Raw Dalvik register number; values at or above <c>RegistersSize - InsSize</c> are argument slots.
    /// <para>原始 Dalvik 寄存器编号；不小于 <c>RegistersSize - InsSize</c> 的为参数槽位。</para></param>
    /// <returns><c>this</c> for the lowest argument slot of an instance method, <c>pN</c> for other argument slots, otherwise <c>vN</c>.
    /// <para>实例方法最低参数槽位返回 <c>this</c>，其余参数槽位返回 <c>pN</c>，否则返回 <c>vN</c>。</para></returns>
    public static string RegisterName(MethodContext ctx, int reg)
    {
        var argStart = ctx.RegistersSize - ctx.InsSize;
        return ctx.GetRegisterName(reg, argStart);
    }

    /// <summary>
    /// Seeds every argument register with a typed local expression so later instructions can recognise
    /// <c>this</c>, superclass calls and constructor chains instead of reading unknown registers.
    /// <para>为每个参数寄存器预置带类型的局部表达式，使后续指令能识别 <c>this</c>、父类调用与构造器链，
    /// 而不是读到未知寄存器。</para>
    /// </summary>
    /// <param name="state">Register state receiving the seeded expressions.
    /// <para>接收预置表达式的寄存器状态。</para></param>
    /// <param name="ctx">Method context supplying the argument geometry, class name and parameter types.
    /// <para>提供参数几何、类名与参数类型的方法上下文。</para></param>
    /// <remarks>The lowest argument slot of an instance method becomes <c>this</c> typed with the declaring
    /// class; remaining slots follow the prototype in order, and <c>long</c>/<c>double</c> consume two
    /// registers. Corrupted code items with more argument registers than declared registers stop at the
    /// register boundary instead of overrunning the table.
    /// <para>实例方法最低的参数槽位成为带声明类类型的 <c>this</c>；其余槽位按原型顺序分配，
    /// <c>long</c>/<c>double</c> 占用两个寄存器。参数寄存器多于声明寄存器数量的损坏代码项会在寄存器
    /// 边界停止，不会越界写入表。</para></remarks>
    private static void SeedParameters(State state, MethodContext ctx)
    {
        var argStart = ctx.RegistersSize - ctx.InsSize;
        var register = Math.Max(argStart, 0);
        if (!ctx.IsStatic && argStart >= 0)
        {
            state.Regs[register] = new LocalExpr(RegisterName(ctx, register), ctx.ClassName);
            register++;
        }

        var index = 0;
        while (index < ctx.ParameterTypes.Length && register < ctx.RegistersSize)
        {
            var type = ctx.ParameterTypes[index++];
            state.Regs[register] = new LocalExpr(RegisterName(ctx, register), type);
            register++;
            if (type is "long" or "double")
            {
                if (register < ctx.RegistersSize)
                {
                    state.Regs[register] = new LocalExpr(RegisterName(ctx, register), type);
                }

                register++;
            }
        }
    }

    /// <summary>
    /// Emits a parked invoke result as a bare expression statement when the next instruction did not
    /// consume it, so a call with an unused return value still appears exactly once.
    /// <para>当后续指令没有消费暂存的调用结果时，把它作为独立的表达式语句输出，使返回值未被使用的调用
    /// 仍然恰好出现一次。</para>
    /// </summary>
    /// <param name="state">Register state holding the parked result and its originating item.
    /// <para>保存暂存结果及其来源条目的寄存器状态。</para></param>
    private static void FlushPendingResult(State state)
    {
        if (state.PendingResult is null)
        {
            return;
        }

        var item = state.PendingItem;
        if (item is not null && item.Stmt is null)
        {
            item.Stmt = new ExprStmt(state.PendingResult) { Offset = item.Insn.Offset };
        }

        state.PendingResult = null;
        state.PendingItem = null;
    }

    /// <summary>
    /// Infers a static type hint (readable form) for an expression; null when unknown.
    /// <para>推断表达式的静态类型提示（可读形式）；无法推断为 null。</para>
    /// </summary>
    /// <param name="expr">Expression to classify; <see langword="null"/> yields no hint.
    /// <para>待判定的表达式；为 <see langword="null"/> 时无提示。</para></param>
    /// <returns>Readable type name — literals collapse to <c>int</c> or <c>long</c>, arrays to element type plus <c>[]</c>, unary/ternary forms delegate to their operands — or <see langword="null"/> when the hint cannot be recovered.
    /// <para>可读类型名——字面量归为 <c>int</c> 或 <c>long</c>，数组为元素类型加 <c>[]</c>，一元与三元形式递归取操作数——无法恢复时返回 <see langword="null"/>。</para></returns>
    public static string? InferType(JavaExpr? expr) => expr switch
    {
        null => null,
        LiteralExpr l => l.TypeHint ?? (l.Value is < int.MinValue or > int.MaxValue ? "long" : "int"),
        StringExpr => "java.lang.String",
        ClassLiteralExpr => "java.lang.Class",
        NullExpr => null,
        LocalExpr l => l.Type,
        FieldExpr f => f.Type,
        MethodCallExpr m => m.ReturnType,
        NewInstanceExpr n => n.Type,
        NewArrayExpr n => n.ElementType + "[]",
        CastExpr c => c.Type,
        ArrayAccessExpr a => a.Type,
        InstanceOfExpr => "boolean",
        UnaryExpr u => InferType(u.Inner),
        BinaryExpr b => InferType(b.Left) ?? InferType(b.Right),
        TernaryExpr t => InferType(t.Then) ?? InferType(t.Else),
        _ => null
    };

    private sealed class State
    {
        public State(MethodContext context, IReadOnlyDictionary<int, Instruction> payloads)
        {
            Context = context;
            Payloads = payloads;
        }

        public MethodContext Context { get; }
        public IReadOnlyDictionary<int, Instruction> Payloads { get; }
        public Dictionary<int, JavaExpr> Regs { get; } = [];
        public Dictionary<int, string> HandlerNames { get; set; } = [];
        public JavaExpr? PendingResult;
        public LinearItem? PendingItem;
        public NewInstanceExpr? PendingNew;
        public int TruncatedExpressions;
    }

    private static LinearItem Process(Instruction insn, MethodContext ctx, State state, MethodResolver? resolver, DecompileOptions options)
    {
        var item = new LinearItem(insn);
        var mnemonic = insn.Mnemonic;

        if (mnemonic is not "move-result" and not "move-result-wide" and not "move-result-object")
        {
            FlushPendingResult(state);
        }

        if (mnemonic is "const/4" or "const/16" or "const" or "const/high16"
            or "const-wide/16" or "const-wide/32" or "const-wide" or "const-wide/high16")
        {
            return ProcessConstFamily(insn, state, options, item);
        }

        if (mnemonic is "const-string" or "const-string/jumbo")
        {
            return ProcessConstString(insn, state, options, item);
        }

        if (mnemonic == "const-class")
        {
            return ProcessConstClass(insn, state, options, item);
        }

        if (mnemonic is "move-result" or "move-result-wide" or "move-result-object")
        {
            return ProcessMoveResult(insn, state, item);
        }

        if (mnemonic == "move-exception")
        {
            return ProcessMoveException(insn, ctx, state, item);
        }

        if (mnemonic == "move" || mnemonic == "move/from16" || mnemonic == "move/16"
            || mnemonic == "move-wide" || mnemonic == "move-wide/from16" || mnemonic == "move-wide/16"
            || mnemonic == "move-object" || mnemonic == "move-object/from16" || mnemonic == "move-object/16")
        {
            return ProcessMove(insn, ctx, state, item);
        }

        if (mnemonic.StartsWith("iget", StringComparison.Ordinal) || mnemonic.StartsWith("sget", StringComparison.Ordinal))
        {
            return ProcessFieldGet(insn, ctx, state, options, item);
        }

        if (mnemonic.StartsWith("iput", StringComparison.Ordinal) || mnemonic.StartsWith("sput", StringComparison.Ordinal))
        {
            return ProcessFieldPut(insn, ctx, state, item);
        }

        if (mnemonic.StartsWith("aget", StringComparison.Ordinal))
        {
            return ProcessArrayGet(insn, ctx, state, options, item);
        }

        if (mnemonic.StartsWith("aput", StringComparison.Ordinal))
        {
            return ProcessArrayPut(insn, ctx, state, options, item);
        }

        if (mnemonic == "array-length")
        {
            return ProcessArrayLength(insn, ctx, state, options, item);
        }

        if (mnemonic == "new-instance")
        {
            return ProcessNewInstance(insn, state, options, item);
        }

        if (mnemonic == "new-array")
        {
            return ProcessNewArray(insn, ctx, state, options, item);
        }

        if (mnemonic is "filled-new-array" or "filled-new-array/range")
        {
            return ProcessFilledNewArray(insn, ctx, state, options, item);
        }

        if (mnemonic == "fill-array-data")
        {
            return ProcessFillArrayData(insn, ctx, state, options, item);
        }

        if (mnemonic.StartsWith("invoke-", StringComparison.Ordinal)
            && !mnemonic.Contains("polymorphic", StringComparison.Ordinal)
            && !mnemonic.Contains("custom", StringComparison.Ordinal)
            && !mnemonic.Contains("object-init", StringComparison.Ordinal))
        {
            return ProcessInvoke(insn, ctx, state, resolver, item);
        }

        if (mnemonic == "return-void")
        {
            return ProcessReturnVoid(insn, item);
        }

        if (mnemonic is "return" or "return-wide" or "return-object")
        {
            return ProcessReturn(insn, ctx, state, item);
        }

        if (mnemonic == "throw")
        {
            return ProcessThrow(insn, ctx, state, item);
        }

        if (mnemonic.StartsWith("if-", StringComparison.Ordinal))
        {
            return ProcessIf(insn, ctx, state, item);
        }

        if (mnemonic is "packed-switch" or "sparse-switch")
        {
            return ProcessSwitch(insn, ctx, state, item);
        }

        var operatorSymbol = ArithOp(mnemonic);
        if (operatorSymbol is not null)
        {
            return ProcessArith(insn, ctx, state, operatorSymbol, options, item);
        }

        if (mnemonic is "rsub-int" or "rsub-int/lit8")
        {
            return ProcessReverseSubtract(insn, ctx, state, options, item);
        }

        if (mnemonic is "neg-int" or "neg-long" or "neg-float" or "neg-double" or "not-int" or "not-long")
        {
            return ProcessUnary(insn, ctx, state, options, item);
        }

        if (mnemonic.Contains("-to-", StringComparison.Ordinal))
        {
            return ProcessNumericCast(insn, ctx, state, options, item);
        }

        if (mnemonic is "cmp-long" or "cmpl-float" or "cmpg-float" or "cmpl-double" or "cmpg-double")
        {
            return ProcessCompare(insn, ctx, state, options, item);
        }

        if (mnemonic == "check-cast")
        {
            return ProcessCheckCast(insn, ctx, state, options, item);
        }

        if (mnemonic == "instance-of")
        {
            return ProcessInstanceOf(insn, ctx, state, options, item);
        }

        if (mnemonic == "goto" || mnemonic == "goto/16" || mnemonic == "goto/32" || mnemonic == "nop")
        {
            return item;
        }

        item.Stmt = new RawCommentStmt(FormatRaw(insn)) { Offset = insn.Offset };
        return item;
    }

    /// <summary>Stores a const or const-wide literal into its destination register.
    /// <para>把 const 或 const-wide 字面量存入目标寄存器。</para></summary>
    private static LinearItem ProcessConstFamily(Instruction insn, State state, DecompileOptions options, LinearItem item)
    {
        var operands = insn.Operands;
        var dest = IntAt(operands, 0);
        var literal = LiteralAt(operands, 1);
        if (dest is int targetRegister && literal is not null)
        {
            var typeHint = insn.Mnemonic.StartsWith("const-wide", StringComparison.Ordinal) ? "long" : "int";
            SetReg(state, targetRegister, new LiteralExpr(literal.Value, typeHint));
        }

        item.Stmt = GuideComment(insn, options);
        return item;
    }

    /// <summary>Stores a const-string literal into its destination register.
    /// <para>把 const-string 字符串常量存入目标寄存器。</para></summary>
    private static LinearItem ProcessConstString(Instruction insn, State state, DecompileOptions options, LinearItem item)
    {
        var operands = insn.Operands;
        var dest = IntAt(operands, 0);
        var stringValue = operands.Count > 1 ? operands[1] as string : null;
        if (dest is int targetRegister)
        {
            SetReg(state, targetRegister, new StringExpr(stringValue ?? string.Empty));
        }

        item.Stmt = GuideComment(insn, options);
        return item;
    }

    /// <summary>Stores a const-class class literal into its destination register.
    /// <para>把 const-class 的类字面量存入目标寄存器。</para></summary>
    private static LinearItem ProcessConstClass(Instruction insn, State state, DecompileOptions options, LinearItem item)
    {
        var operands = insn.Operands;
        var dest = IntAt(operands, 0);
        var typeRef = TypeRefAt(operands, 1);
        if (dest is int targetRegister && typeRef is not null)
        {
            SetReg(state, targetRegister, new ClassLiteralExpr(DexFile.FormatDescriptor(typeRef.Descriptor)));
        }

        item.Stmt = GuideComment(insn, options);
        return item;
    }

    /// <summary>Consumes the pending invoke result into a typed temporary declaration bound to the
    /// destination register of a move-result instruction.
    /// <para>把待用的调用结果消费为绑定到 move-result 目标寄存器的带类型临时变量声明。</para></summary>
    /// <remarks>Only a reconstructed method call becomes a declaration; a parked array expression such as
    /// the pending <c>new-array</c> value is bound without a statement, preserving its previous form.
    /// <para>只有重建的方法调用会生成声明；<c>new-array</c> 这类暂存数组表达式只绑定寄存器而不产生语句，
    /// 保持原有形态。</para></remarks>
    private static LinearItem ProcessMoveResult(Instruction insn, State state, LinearItem item)
    {
        var dest = IntAt(insn.Operands, 0);
        if (dest is int targetRegister && state.PendingResult is not null)
        {
            if (state.PendingResult is MethodCallExpr call)
            {
                var name = RegisterName(state.Context, targetRegister);
                item.Stmt = new DeclStmt(call.ReturnType, name, call) { Offset = insn.Offset };
                SetReg(state, targetRegister, new LocalExpr(name, call.ReturnType));
            }
            else
            {
                SetReg(state, targetRegister, state.PendingResult);
            }

            if (insn.Mnemonic == "move-result-wide")
            {
                state.Regs.Remove(targetRegister + 1);
            }

            state.PendingResult = null;
            state.PendingItem = null;
        }

        return item;
    }

    /// <summary>Binds the caught throwable to the destination register of move-exception, reusing the catch parameter name shared with the structured output.
    /// <para>把捕获的异常对象绑定到 move-exception 的目标寄存器，并复用与结构化输出共享的 catch 参数名。</para></summary>
    /// <remarks>A handler target resolved by the exception table binds the register to the shared <c>eN</c> parameter and emits no statement, so no raw comment reaches the output. A move-exception outside any resolved handler keeps its register name and the previous comment form.
    /// <para>由异常表解析出的处理目标会把寄存器绑定到共享的 <c>eN</c> 参数且不产生语句，因此原始注释不会进入输出。落在任何已解析处理程序之外的 move-exception 保留寄存器名与原注释形态。</para></remarks>
    /// <param name="insn">move-exception instruction. <para>move-exception 指令。</para></param>
    /// <param name="ctx">Method context supplying register names. <para>提供寄存器名的方法上下文。</para></param>
    /// <param name="state">Register state receiving the throwable binding. <para>接收异常对象绑定的寄存器状态。</para></param>
    /// <param name="item">Analysis item for the instruction. <para>该指令的分析条目。</para></param>
    private static LinearItem ProcessMoveException(Instruction insn, MethodContext ctx, State state, LinearItem item)
    {
        var dest = IntAt(insn.Operands, 0);
        if (dest is int targetRegister)
        {
            if (state.HandlerNames.TryGetValue(insn.Offset, out var handlerName))
            {
                SetReg(state, targetRegister, new LocalExpr(handlerName, "java.lang.Throwable"));
                return item;
            }

            SetReg(state, targetRegister, new LocalExpr(RegisterName(ctx, targetRegister), "java.lang.Throwable"));
        }

        item.Stmt = new RawCommentStmt(FormatRaw(insn)) { Offset = insn.Offset };
        return item;
    }

    /// <summary>Copies a source register into the destination register for the move families.
    /// <para>对 move 族指令把源寄存器复制到目标寄存器。</para></summary>
    private static LinearItem ProcessMove(Instruction insn, MethodContext ctx, State state, LinearItem item)
    {
        var operands = insn.Operands;
        var dest = IntAt(operands, 0);
        var source = IntAt(operands, 1);
        if (dest is int targetRegister && source is int sourceRegister)
        {
            var value = RegValue(state, ctx, sourceRegister);
            SetReg(state, targetRegister, value);
            if (insn.Mnemonic.StartsWith("move-wide", StringComparison.Ordinal))
            {
                state.Regs.Remove(targetRegister + 1);
            }

            item.Stmt = new AssignStmt(new LocalExpr(RegisterName(ctx, targetRegister)), value) { Offset = insn.Offset };
        }

        return item;
    }

    /// <summary>Reads an instance or static field into the destination register for the iget/sget families.
    /// <para>对 iget/sget 族指令把实例或静态字段读入目标寄存器。</para></summary>
    private static LinearItem ProcessFieldGet(Instruction insn, MethodContext ctx, State state, DecompileOptions options, LinearItem item)
    {
        var mnemonic = insn.Mnemonic;
        var operands = insn.Operands;
        var isStatic = mnemonic.StartsWith("sget", StringComparison.Ordinal);
        var fieldRef = FieldRefAt(operands, isStatic ? 1 : 2);
        if (fieldRef is null)
        {
            item.Stmt = new RawCommentStmt(FormatRaw(insn)) { Offset = insn.Offset };
            return item;
        }

        var dest = IntAt(operands, 0);
        var objectRegister = isStatic ? null : IntAt(operands, 1);
        if (dest is int targetRegister)
        {
            var receiver = isStatic ? null : RegValue(state, ctx, objectRegister ?? 0);
            SetReg(state, targetRegister, new FieldExpr(receiver, fieldRef.OwnerClass, fieldRef.Name, fieldRef.Type, isStatic));
        }

        item.Stmt = GuideComment(insn, options);
        return item;
    }

    /// <summary>Stores a register value into an instance or static field for the iput/sput families.
    /// <para>对 iput/sput 族指令把寄存器值存入实例或静态字段。</para></summary>
    private static LinearItem ProcessFieldPut(Instruction insn, MethodContext ctx, State state, LinearItem item)
    {
        var mnemonic = insn.Mnemonic;
        var operands = insn.Operands;
        var isStatic = mnemonic.StartsWith("sput", StringComparison.Ordinal);
        var fieldRef = FieldRefAt(operands, isStatic ? 1 : 2);
        if (fieldRef is null)
        {
            item.Stmt = new RawCommentStmt(FormatRaw(insn)) { Offset = insn.Offset };
            return item;
        }

        var value = IntAt(operands, 0);
        var objectRegister = isStatic ? null : IntAt(operands, 1);
        if (value is int valueRegister)
        {
            var target = new FieldExpr(isStatic ? null : RegValue(state, ctx, objectRegister ?? 0), fieldRef.OwnerClass, fieldRef.Name, fieldRef.Type, isStatic);
            item.Stmt = new AssignStmt(target, WithLiteralType(RegValue(state, ctx, valueRegister), fieldRef.Type)) { Offset = insn.Offset };
        }

        return item;
    }

    /// <summary>Reads an array element into the destination register for the aget family.
    /// <para>对 aget 族指令把数组元素读入目标寄存器。</para></summary>
    private static LinearItem ProcessArrayGet(Instruction insn, MethodContext ctx, State state, DecompileOptions options, LinearItem item)
    {
        var operands = insn.Operands;
        var dest = IntAt(operands, 0);
        var array = IntAt(operands, 1);
        var index = IntAt(operands, 2);
        if (dest is int targetRegister && array is int arrayRegister && index is int indexRegister)
        {
            SetReg(state, targetRegister, new ArrayAccessExpr(ElementTypeOf(insn.Mnemonic), RegValue(state, ctx, arrayRegister), RegValue(state, ctx, indexRegister)));
        }

        item.Stmt = GuideComment(insn, options);
        return item;
    }

    /// <summary>Stores a register value into an array element for the aput family.
    /// <para>对 aput 族指令把寄存器值存入数组元素。</para></summary>
    private static LinearItem ProcessArrayPut(Instruction insn, MethodContext ctx, State state, DecompileOptions options, LinearItem item)
    {
        var operands = insn.Operands;
        var value = IntAt(operands, 0);
        var array = IntAt(operands, 1);
        var index = IntAt(operands, 2);
        if (value is int valueRegister && array is int arrayRegister && index is int indexRegister)
        {
            var arrayValue = RegValue(state, ctx, arrayRegister);
            var elementType = ArrayElementType(arrayValue, insn.Mnemonic);
            var valueExpr = WithLiteralType(RegValue(state, ctx, valueRegister), elementType);
            var indexValue = RegValue(state, ctx, indexRegister);
            if (arrayValue is NewArrayExpr created
                && indexValue is LiteralExpr { Value: >= 0 and <= 65536 } indexLiteral
                && !ContainsArrayAccessOrSelf(valueExpr, created)
                && created.TrySetElement((int)indexLiteral.Value, valueExpr))
            {
                item.Stmt = GuideComment(insn, options);
                return item;
            }

            var targetArray = arrayValue is NewArrayExpr ? new LocalExpr(RegisterName(ctx, arrayRegister)) : arrayValue;
            item.Stmt = new AssignStmt(
                new ArrayAccessExpr(elementType, targetArray, indexValue),
                valueExpr)
            { Offset = insn.Offset };
        }

        return item;
    }

    /// <summary>Records the array length access of array-length into the destination register.
    /// <para>把 array-length 的数组长度访问记录到目标寄存器。</para></summary>
    private static LinearItem ProcessArrayLength(Instruction insn, MethodContext ctx, State state, DecompileOptions options, LinearItem item)
    {
        var operands = insn.Operands;
        var dest = IntAt(operands, 0);
        var array = IntAt(operands, 1);
        if (dest is int targetRegister && array is int arrayRegister)
        {
            SetReg(state, targetRegister, new FieldExpr(RegValue(state, ctx, arrayRegister), string.Empty, "length", "int", isStatic: false));
        }

        item.Stmt = GuideComment(insn, options);
        return item;
    }

    /// <summary>Records a new-instance object and marks it as the pending constructor receiver.
    /// <para>记录 new-instance 对象并标记为待用的构造器接收者。</para></summary>
    private static LinearItem ProcessNewInstance(Instruction insn, State state, DecompileOptions options, LinearItem item)
    {
        var operands = insn.Operands;
        var dest = IntAt(operands, 0);
        var typeRef = TypeRefAt(operands, 1);
        if (dest is int targetRegister && typeRef is not null)
        {
            var created = new NewInstanceExpr(DexFile.FormatDescriptor(typeRef.Descriptor));
            SetReg(state, targetRegister, created);
            state.PendingNew = created;
        }

        item.Stmt = GuideComment(insn, options);
        return item;
    }

    /// <summary>Records a new-array construction into its destination register using the size register.
    /// <para>用长度寄存器把 new-array 构造记录到目标寄存器。</para></summary>
    private static LinearItem ProcessNewArray(Instruction insn, MethodContext ctx, State state, DecompileOptions options, LinearItem item)
    {
        var operands = insn.Operands;
        var dest = IntAt(operands, 0);
        var size = IntAt(operands, 1);
        var typeRef = TypeRefAt(operands, 2);
        if (dest is int targetRegister && size is int sizeRegister && typeRef is not null)
        {
            var elementType = ElementTypeOfFormatted(DexFile.FormatDescriptor(typeRef.Descriptor));
            SetReg(state, targetRegister, new NewArrayExpr(elementType, RegValue(state, ctx, sizeRegister)));
        }

        item.Stmt = GuideComment(insn, options);
        return item;
    }

    /// <summary>Builds a filled-new-array initializer list and parks it as the pending result.
    /// <para>构建 filled-new-array 的初始化列表并暂存为待用结果。</para></summary>
    private static LinearItem ProcessFilledNewArray(Instruction insn, MethodContext ctx, State state, DecompileOptions options, LinearItem item)
    {
        var operands = insn.Operands;
        var registers = RegsAt(operands, 0);
        var typeRef = TypeRefAt(operands, 1);
        if (registers is not null && typeRef is not null)
        {
            var formatted = DexFile.FormatDescriptor(typeRef.Descriptor);
            var elementType = ElementTypeOfFormatted(formatted);
            var created = new NewArrayExpr(elementType, size: null);
            foreach (var register in registers)
            {
                created.Initializers.Add(WithLiteralType(RegValue(state, ctx, register), elementType));
            }

            state.PendingResult = created;
        }

        item.Stmt = GuideComment(insn, options);
        return item;
    }

    /// <summary>
    /// Rebuilds fill-array-data into an initializer list decoded from the payload at its branch target;
    /// a missing, truncated or unsupported payload stays a raw smali comment.
    /// <para>根据分支目标处的负载把 fill-array-data 重建为初始化列表；负载缺失、截断或不受支持时保留原始
    /// smali 注释。</para>
    /// </summary>
    /// <param name="insn">fill-array-data instruction carrying the array register and payload target.
    /// <para>携带数组寄存器与负载目标的 fill-array-data 指令。</para></param>
    /// <param name="ctx">Method context used for register naming. <para>用于寄存器命名的方法上下文。</para></param>
    /// <param name="state">Register state and payload lookup table. <para>寄存器状态与负载查找表。</para></param>
    /// <param name="options">Emission options controlling the guide comment. <para>控制指导注释的输出选项。</para></param>
    /// <param name="item">Item receiving the reconstructed or fallback statement.
    /// <para>接收重建结果或回退语句的条目。</para></param>
    /// <returns>The same item with its statement assigned. <para>已赋语句的同一条目。</para></returns>
    private static LinearItem ProcessFillArrayData(Instruction insn, MethodContext ctx, State state, DecompileOptions options, LinearItem item)
    {
        var operands = insn.Operands;
        var dest = IntAt(operands, 0);
        var payloadRef = operands.Count > 1 ? operands[1] as BranchTargetOperand : null;
        if (dest is int arrayRegister
            && payloadRef is not null
            && state.Regs.TryGetValue(arrayRegister, out var arrayValue)
            && arrayValue is NewArrayExpr array
            && state.Payloads.TryGetValue(payloadRef.Offset, out var payload)
            && TryBuildArrayInitializers(payload, array.ElementType, out var initializers))
        {
            var filled = new NewArrayExpr(array.ElementType, size: null);
            filled.Initializers.AddRange(initializers);
            SetReg(state, arrayRegister, filled);
            item.Stmt = GuideComment(insn, options);
            return item;
        }

        item.Stmt = new RawCommentStmt(FormatRaw(insn)) { Offset = insn.Offset };
        return item;
    }

    /// <summary>Rebuilds an invoke instruction into a method or constructor call; non-void results are
    /// parked until a following move-result binds them to a temporary variable.
    /// <para>把 invoke 指令重建为方法或构造器调用；非 void 结果会暂存，直到后续 move-result 将其绑定为
    /// 临时变量。</para></summary>
    private static LinearItem ProcessInvoke(Instruction insn, MethodContext ctx, State state, MethodResolver? resolver, LinearItem item)
    {
        var operands = insn.Operands;
        var argRegisters = RegsAt(operands, 0);
        var methodRef = MethodRefAt(operands, 1);
        if (argRegisters is null || methodRef is null)
        {
            item.Stmt = new RawCommentStmt(FormatRaw(insn)) { Offset = insn.Offset };
            return item;
        }

        var mnemonic = insn.Mnemonic;
        var isStatic = mnemonic.Contains("static", StringComparison.Ordinal);
        var isSuper = mnemonic.Contains("super", StringComparison.Ordinal);
        var isInit = methodRef.Name == "<init>";
        var receiver = argRegisters.Length > 0 ? RegValue(state, ctx, argRegisters[0]) : null;
        var argStart = isStatic ? 0 : 1;

        if (isInit)
        {
            if (receiver is NewInstanceExpr pending && ReferenceEquals(state.PendingNew, pending))
            {
                pending.Args = ResolveArgs(argRegisters, argStart, methodRef, state, ctx, resolver);
                state.PendingNew = null;
            }
            else if (receiver is LocalExpr { Name: "this" })
            {
                var isThisCall = ctx.ClassName == methodRef.OwnerClass;
                item.Stmt = new ExprStmt(new ConstructorCallExpr(isThisCall, ResolveArgs(argRegisters, argStart, methodRef, state, ctx, resolver)))
                {
                    Offset = insn.Offset
                };
            }
            else
            {
                item.Stmt = new RawCommentStmt(FormatRaw(insn)) { Offset = insn.Offset };
            }

            return item;
        }

        var call = new MethodCallExpr(
            isStatic ? null : receiver,
            methodRef.OwnerClass,
            methodRef.Name,
            methodRef.ReturnType,
            ResolveArgs(argRegisters, argStart, methodRef, state, ctx, resolver),
            isStatic,
            isSuperCall: isSuper && receiver is LocalExpr { Name: "this" });
        if (methodRef.ReturnType != "void")
        {
            state.PendingResult = call;
            state.PendingItem = item;
        }
        else
        {
            item.Stmt = new ExprStmt(call) { Offset = insn.Offset };
        }

        return item;
    }

    /// <summary>Emits a return statement without a value for return-void.
    /// <para>为 return-void 生成不带值的 return 语句。</para></summary>
    private static LinearItem ProcessReturnVoid(Instruction insn, LinearItem item)
    {
        item.Stmt = new ReturnStmt(null) { Offset = insn.Offset };
        return item;
    }

    /// <summary>Emits a return statement carrying the source register for the return families.
    /// <para>对 return 族指令生成携带源寄存器的 return 语句。</para></summary>
    private static LinearItem ProcessReturn(Instruction insn, MethodContext ctx, State state, LinearItem item)
    {
        var source = IntAt(insn.Operands, 0);
        var value = source is int sourceRegister
            ? WithLiteralType(RegValue(state, ctx, sourceRegister), ctx.ReturnType)
            : null;
        item.Stmt = new ReturnStmt(value) { Offset = insn.Offset };
        return item;
    }

    /// <summary>Emits a throw statement for the exception object register.
    /// <para>为异常对象寄存器生成 throw 语句。</para></summary>
    private static LinearItem ProcessThrow(Instruction insn, MethodContext ctx, State state, LinearItem item)
    {
        var source = IntAt(insn.Operands, 0);
        item.Stmt = new ThrowStmt(source is int sourceRegister ? RegValue(state, ctx, sourceRegister) : new UnknownExpr("?")) { Offset = insn.Offset };
        return item;
    }

    /// <summary>Rebuilds the comparison condition of an if or if-eqz style branch.
    /// <para>为 if 或 if-eqz 风格分支重建比较条件。</para></summary>
    private static LinearItem ProcessIf(Instruction insn, MethodContext ctx, State state, LinearItem item)
    {
        var mnemonic = insn.Mnemonic;
        var operands = insn.Operands;
        if (mnemonic.EndsWith("z", StringComparison.Ordinal))
        {
            var test = IntAt(operands, 0);
            if (test is int testRegister)
            {
                item.IfCondition = new BinaryExpr(IfOpZ(mnemonic), RegValue(state, ctx, testRegister), new LiteralExpr(0));
            }
        }
        else
        {
            var left = IntAt(operands, 0);
            var right = IntAt(operands, 1);
            if (left is int leftRegister && right is int rightRegister)
            {
                item.IfCondition = new BinaryExpr(IfOp(mnemonic), RegValue(state, ctx, leftRegister), RegValue(state, ctx, rightRegister));
            }
        }

        return item;
    }

    /// <summary>Records the selector register value of a packed- or sparse-switch.
    /// <para>记录 packed/sparse-switch 的选择子寄存器值。</para></summary>
    private static LinearItem ProcessSwitch(Instruction insn, MethodContext ctx, State state, LinearItem item)
    {
        var selector = IntAt(insn.Operands, 0);
        if (selector is int selectorRegister)
        {
            item.SwitchValue = RegValue(state, ctx, selectorRegister);
        }

        return item;
    }

    /// <summary>Rebuilds an arithmetic or bitwise operation, including its literal and two-address forms.
    /// <para>重建算术或位运算，包括其字面量与双地址形式。</para></summary>
    private static LinearItem ProcessArith(Instruction insn, MethodContext ctx, State state, string operatorSymbol, DecompileOptions options, LinearItem item)
    {
        var mnemonic = insn.Mnemonic;
        var operands = insn.Operands;
        var dest = IntAt(operands, 0);
        var first = IntAt(operands, 1);
        JavaExpr left;
        JavaExpr right;
        if (mnemonic.Contains("/lit8", StringComparison.Ordinal) || mnemonic.Contains("/lit16", StringComparison.Ordinal))
        {
            var literal = LiteralAt(operands, 2);
            left = first is int sourceRegister ? RegValue(state, ctx, sourceRegister) : new UnknownExpr("?");
            right = literal is not null ? new LiteralExpr(literal.Value) : new UnknownExpr("?");
        }
        else if (mnemonic.Contains("/2addr", StringComparison.Ordinal))
        {
            left = dest is int leftRegister ? RegValue(state, ctx, leftRegister) : new UnknownExpr("?");
            right = first is int sourceRegister ? RegValue(state, ctx, sourceRegister) : new UnknownExpr("?");
        }
        else
        {
            var second = IntAt(operands, 2);
            left = first is int sourceRegister ? RegValue(state, ctx, sourceRegister) : new UnknownExpr("?");
            right = second is int secondRegister ? RegValue(state, ctx, secondRegister) : new UnknownExpr("?");
        }

        if (dest is int destRegister)
        {
            var literalType = mnemonic.Contains("-float", StringComparison.Ordinal) ? "float"
                : mnemonic.Contains("-double", StringComparison.Ordinal) ? "double"
                : null;
            left = WithLiteralType(left, literalType);
            right = WithLiteralType(right, literalType);
            SetReg(state, destRegister, new BinaryExpr(operatorSymbol, left, right));
        }

        item.Stmt = GuideComment(insn, options);
        return item;
    }

    /// <summary>Rebuilds rsub-int where the literal is the left operand.
    /// <para>重建字面量作为左操作数的 rsub-int。</para></summary>
    private static LinearItem ProcessReverseSubtract(Instruction insn, MethodContext ctx, State state, DecompileOptions options, LinearItem item)
    {
        var operands = insn.Operands;
        var dest = IntAt(operands, 0);
        var source = IntAt(operands, 1);
        var literal = LiteralAt(operands, 2);
        if (dest is int targetRegister && literal is not null)
        {
            SetReg(state, targetRegister, new BinaryExpr("-", new LiteralExpr(literal.Value), source is int sourceRegister ? RegValue(state, ctx, sourceRegister) : new UnknownExpr("?")));
        }

        item.Stmt = GuideComment(insn, options);
        return item;
    }

    /// <summary>Rebuilds a negation or bitwise-not operation.
    /// <para>重建取负或按位取反运算。</para></summary>
    private static LinearItem ProcessUnary(Instruction insn, MethodContext ctx, State state, DecompileOptions options, LinearItem item)
    {
        var operands = insn.Operands;
        var dest = IntAt(operands, 0);
        var source = IntAt(operands, 1);
        if (dest is int targetRegister && source is int sourceRegister)
        {
            var operatorSymbol = insn.Mnemonic.StartsWith("not", StringComparison.Ordinal) ? "~" : "-";
            var operandType = insn.Mnemonic.EndsWith("-float", StringComparison.Ordinal) ? "float"
                : insn.Mnemonic.EndsWith("-double", StringComparison.Ordinal) ? "double"
                : null;
            SetReg(state, targetRegister, new UnaryExpr(operatorSymbol, WithLiteralType(RegValue(state, ctx, sourceRegister), operandType)));
        }

        item.Stmt = GuideComment(insn, options);
        return item;
    }

    /// <summary>Rebuilds a numeric conversion such as int-to-long as a cast.
    /// <para>把 int-to-long 之类的数值转换重建为转型。</para></summary>
    private static LinearItem ProcessNumericCast(Instruction insn, MethodContext ctx, State state, DecompileOptions options, LinearItem item)
    {
        var mnemonic = insn.Mnemonic;
        var operands = insn.Operands;
        var dest = IntAt(operands, 0);
        var source = IntAt(operands, 1);
        if (dest is int targetRegister && source is int sourceRegister)
        {
            var targetType = mnemonic[(mnemonic.IndexOf("-to-", StringComparison.Ordinal) + 4)..];
            SetReg(state, targetRegister, new CastExpr(targetType, RegValue(state, ctx, sourceRegister)));
        }

        item.Stmt = GuideComment(insn, options);
        return item;
    }

    /// <summary>Rebuilds a cmp-style comparison as a static boxed compare call.
    /// <para>把 cmp 风格的比较重建为静态的装箱 compare 调用。</para></summary>
    private static LinearItem ProcessCompare(Instruction insn, MethodContext ctx, State state, DecompileOptions options, LinearItem item)
    {
        var mnemonic = insn.Mnemonic;
        var operands = insn.Operands;
        var dest = IntAt(operands, 0);
        var first = IntAt(operands, 1);
        var second = IntAt(operands, 2);
        if (dest is int targetRegister && first is int firstRegister && second is int secondRegister)
        {
            var owner = mnemonic.Contains("long", StringComparison.Ordinal) ? "java.lang.Long"
                : mnemonic.Contains("float", StringComparison.Ordinal) ? "java.lang.Float"
                : "java.lang.Double";
            var argumentType = mnemonic.Contains("float", StringComparison.Ordinal) ? "float"
                : mnemonic.Contains("double", StringComparison.Ordinal) ? "double"
                : "long";
            var compare = new MethodCallExpr(null, owner, "compare", "int",
                [
                    WithLiteralType(RegValue(state, ctx, firstRegister), argumentType),
                    WithLiteralType(RegValue(state, ctx, secondRegister), argumentType)
                ], isStatic: true);
            SetReg(state, targetRegister, compare);
        }

        item.Stmt = GuideComment(insn, options);
        return item;
    }

    /// <summary>Wraps the destination register value in a cast for check-cast.
    /// <para>对 check-cast 把目标寄存器的值包上一层转型。</para></summary>
    private static LinearItem ProcessCheckCast(Instruction insn, MethodContext ctx, State state, DecompileOptions options, LinearItem item)
    {
        var operands = insn.Operands;
        var dest = IntAt(operands, 0);
        var typeRef = TypeRefAt(operands, 1);
        if (dest is int targetRegister && typeRef is not null)
        {
            SetReg(state, targetRegister, new CastExpr(DexFile.FormatDescriptor(typeRef.Descriptor), RegValue(state, ctx, targetRegister)));
        }

        item.Stmt = GuideComment(insn, options);
        return item;
    }

    /// <summary>Records an instanceof test into the destination register.
    /// <para>把 instanceof 判定结果记录到目标寄存器。</para></summary>
    private static LinearItem ProcessInstanceOf(Instruction insn, MethodContext ctx, State state, DecompileOptions options, LinearItem item)
    {
        var operands = insn.Operands;
        var dest = IntAt(operands, 0);
        var source = IntAt(operands, 1);
        var typeRef = TypeRefAt(operands, 2);
        if (dest is int targetRegister && source is int sourceRegister && typeRef is not null)
        {
            SetReg(state, targetRegister, new InstanceOfExpr(RegValue(state, ctx, sourceRegister), DexFile.FormatDescriptor(typeRef.Descriptor)));
        }

        item.Stmt = GuideComment(insn, options);
        return item;
    }

    /// <summary>
    /// Resolves call arguments, applying explicit casts per the overload resolution result.
    /// <para>解析调用实参：按重载解析结果对实参施加显式转型。</para>
    /// </summary>
    private static List<JavaExpr> ResolveArgs(int[] regs, int argStart, MethodRefOperand methodRef, State state, MethodContext ctx, MethodResolver? resolver)
    {
        var raw = new List<JavaExpr>(regs.Length - argStart);
        for (var i = argStart; i < regs.Length; i++)
        {
            var parameterIndex = raw.Count;
            var parameterType = parameterIndex < methodRef.Parameters.Length ? methodRef.Parameters[parameterIndex] : null;
            raw.Add(WithLiteralType(RegValue(state, ctx, regs[i]), parameterType));
        }

        if (resolver is null || raw.Count == 0) return raw;

        var inferred = new string?[raw.Count];
        for (var i = 0; i < raw.Count; i++)
        {
            inferred[i] = InferType(raw[i]);
        }

        var resolved = resolver.Resolve(methodRef, inferred);
        if (resolved is null || !resolved.Changed) return raw;

        var args = new List<JavaExpr>(raw.Count);
        for (var i = 0; i < raw.Count; i++)
        {
            var arg = raw[i];
            if (i < resolved.NeedsCast.Length && resolved.NeedsCast[i] && i < resolved.Candidate.Parameters.Length)
            {
                args.Add(new CastExpr(resolved.Candidate.Parameters[i], arg));
            }
            else
            {
                args.Add(arg);
            }
        }

        return args;
    }

    private static void SetReg(State state, int reg, JavaExpr value)
    {
        if (value.NodeCount > JavaExpr.NodeCountLimit || value.Depth > JavaExpr.DepthLimit)
        {
            state.TruncatedExpressions++;
            value = new UnknownExpr(RegisterName(state.Context, reg));
        }

        state.Regs[reg] = value;
        state.Regs.Remove(reg + 1);
    }

    private static JavaExpr RegValue(State state, MethodContext ctx, int reg)
        => state.Regs.TryGetValue(reg, out var value) ? value : new UnknownExpr(RegisterName(ctx, reg));

    private static int? IntAt(IReadOnlyList<object?> ops, int i)
    {
        if (ops.Count <= i) return null;
        return ops[i] switch
        {
            int v => v,
            byte b => b,
            ushort u => u,
            _ => null
        };
    }

    private static LiteralOperand? LiteralAt(IReadOnlyList<object?> ops, int i) => ops.Count > i ? ops[i] as LiteralOperand : null;

    private static FieldRefOperand? FieldRefAt(IReadOnlyList<object?> ops, int i) => ops.Count > i ? ops[i] as FieldRefOperand : null;

    private static MethodRefOperand? MethodRefAt(IReadOnlyList<object?> ops, int i) => ops.Count > i ? ops[i] as MethodRefOperand : null;

    private static TypeRefOperand? TypeRefAt(IReadOnlyList<object?> ops, int i) => ops.Count > i ? ops[i] as TypeRefOperand : null;

    private static int[]? RegsAt(IReadOnlyList<object?> ops, int i) => ops.Count > i ? ops[i] as int[] : null;

    private static string ElementTypeOf(string m) => m switch
    {
        "aget" or "aput" => "int",
        "aget-wide" or "aput-wide" => "long",
        "aget-object" or "aput-object" => "java.lang.Object",
        "aget-boolean" or "aput-boolean" => "boolean",
        "aget-byte" or "aput-byte" => "byte",
        "aget-char" or "aput-char" => "char",
        "aget-short" or "aput-short" => "short",
        _ => "int"
    };

    /// <summary>Strips one array suffix from a readable type name.
    /// <para>从可读类型名中去掉一个数组后缀。</para></summary>
    /// <param name="formatted">Readable type name, possibly ending in <c>[]</c>.
    /// <para>可读类型名，可能以 <c>[]</c> 结尾。</para></param>
    /// <returns>The element type name. <para>元素类型名。</para></returns>
    private static string ElementTypeOfFormatted(string formatted)
        => formatted.EndsWith("[]", StringComparison.Ordinal) ? formatted[..^2] : formatted;

    /// <summary>
    /// Decodes a <c>fill-array-data</c> payload into Java literal initializers for the given element type.
    /// <para>按给定元素类型把 <c>fill-array-data</c> 负载解码为 Java 字面量初始化器。</para>
    /// </summary>
    /// <param name="payloadInstruction">Payload pseudo instruction at the branch target.
    /// <para>分支目标处的负载伪指令。</para></param>
    /// <param name="elementType">Readable element type of the target array.
    /// <para>目标数组的可读元素类型。</para></param>
    /// <param name="initializers">Decoded initializer expressions when decoding succeeds.
    /// <para>解码成功时的初始化表达式。</para></param>
    /// <returns><see langword="true"/> when the payload was decoded; otherwise <see langword="false"/>.
    /// <para>负载成功解码时返回 <see langword="true"/>；否则返回 <see langword="false"/>。</para></returns>
    private static bool TryBuildArrayInitializers(Instruction payloadInstruction, string elementType, out List<JavaExpr> initializers)
    {
        initializers = [];
        PayloadOperand? data = null;
        foreach (var operand in payloadInstruction.Operands)
        {
            if (operand is PayloadOperand { Kind: "fill-array-data" } candidate)
            {
                data = candidate;
                break;
            }
        }

        if (data is null)
        {
            return false;
        }

        var width = (int)data.FirstKey;
        if (width is not (1 or 2 or 4 or 8))
        {
            return false;
        }

        var units = data.Values;
        var totalBytes = (long)units.Length * 2;
        var count = data.ElementCount is uint declared ? declared : (uint)(totalBytes / width);
        if ((long)count * width > totalBytes || count > 1_048_576)
        {
            return false;
        }

        var result = new List<JavaExpr>((int)count);
        for (var i = 0; i < (int)count; i++)
        {
            ulong raw = 0;
            for (var b = 0; b < width; b++)
            {
                var byteIndex = (long)i * width + b;
                var unit = units[(int)(byteIndex / 2)];
                var shift = (int)(byteIndex % 2) * 8;
                raw |= (ulong)((unit >> shift) & 0xFF) << (b * 8);
            }

            result.Add(ElementLiteral(elementType, raw));
        }

        initializers = result;
        return true;
    }

    /// <summary>Creates one literal expression for a decoded array element.
    /// <para>为已解码的数组元素创建一个字面量表达式。</para></summary>
    /// <param name="elementType">Readable element type. <para>可读元素类型。</para></param>
    /// <param name="raw">Element bytes assembled little-endian. <para>按小端拼装后的元素字节。</para></param>
    /// <returns>The element literal rendered in the element's Java type context.
    /// <para>按元素 Java 类型语境渲染的字面量。</para></returns>
    private static JavaExpr ElementLiteral(string elementType, ulong raw) => elementType switch
    {
        "boolean" => new LiteralExpr(raw != 0 ? 1 : 0, "boolean"),
        "char" => new LiteralExpr((long)(raw & 0xFFFF), "char"),
        "float" => new LiteralExpr(unchecked((long)(uint)raw), "float"),
        "double" => new LiteralExpr(unchecked((long)raw), "double"),
        "long" => new LiteralExpr(unchecked((long)raw), "long"),
        "byte" => new LiteralExpr(unchecked((sbyte)(byte)raw)),
        "short" => new LiteralExpr(unchecked((short)(ushort)raw)),
        _ => new LiteralExpr(unchecked((int)(uint)raw))
    };

    /// <summary>
    /// Returns the element type of an array expression when the register carries a reconstructed array
    /// construction, otherwise the mnemonic-derived hint.
    /// <para>当寄存器携带已重建的数组构造时返回其元素类型，否则返回由助记符推导的提示类型。</para>
    /// </summary>
    /// <param name="array">Expression producing the array. <para>产生数组的表达式。</para></param>
    /// <param name="mnemonic">Array-access instruction mnemonic used as the fallback hint.
    /// <para>作为回退提示的数组访问指令助记符。</para></param>
    /// <returns>The element type used to render element literals.
    /// <para>用于渲染元素字面量的元素类型。</para></returns>
    private static string ArrayElementType(JavaExpr array, string mnemonic)
        => array is NewArrayExpr created ? created.ElementType : ElementTypeOf(mnemonic);

    /// <summary>
    /// Re-labels an integer literal for a readable type context so the same register value can render as
    /// a <c>float</c>, <c>double</c>, <c>char</c> or <c>boolean</c> depending on its use.
    /// <para>按可读类型语境重新标注整数字面量，使同一寄存器值可依用途渲染为 <c>float</c>、<c>double</c>、
    /// <c>char</c> 或 <c>boolean</c>。</para>
    /// </summary>
    /// <param name="value">Expression read from the register. <para>从寄存器读出的表达式。</para></param>
    /// <param name="type">Readable type constraint, or <see langword="null"/> to keep the expression.
    /// <para>可读类型约束；为 <see langword="null"/> 时保持表达式不变。</para></param>
    /// <returns>A typed literal for literal expressions; every other expression is returned unchanged.
    /// <para>字面量表达式返回带类型的字面量；其他表达式原样返回。</para></returns>
    private static JavaExpr WithLiteralType(JavaExpr value, string? type)
    {
        if (type is null || value is not LiteralExpr literal)
        {
            return value;
        }

        return new LiteralExpr(literal.Value, type);
    }

    /// <summary>
    /// Determines whether an expression graph can refer back to a freshly created array, either directly,
    /// through an element access or through another array construction. Folding such a value into the
    /// array's initializer list would create a rendering cycle.
    /// <para>判断表达式图是否可能直接、经元素访问或经另一个数组构造指回新建数组。把这样的值折入数组
    /// 初始化列表会产生渲染环。</para>
    /// </summary>
    /// <param name="expr">Candidate element expression. <para>候选元素表达式。</para></param>
    /// <param name="array">Array construction receiving the element. <para>接收该元素的数组构造。</para></param>
    /// <returns><see langword="true"/> when folding must be refused; otherwise <see langword="false"/>.
    /// <para>必须拒绝折叠时返回 <see langword="true"/>；否则返回 <see langword="false"/>。</para></returns>
    private static bool ContainsArrayAccessOrSelf(JavaExpr expr, JavaExpr array)
        => ContainsArrayAccessOrSelf(expr, array, new HashSet<JavaExpr>());

    private static bool ContainsArrayAccessOrSelf(JavaExpr expr, JavaExpr array, HashSet<JavaExpr> visited)
    {
        if (ReferenceEquals(expr, array))
        {
            return true;
        }

        if (!visited.Add(expr))
        {
            return false;
        }

        switch (expr)
        {
            case ArrayAccessExpr:
            case NewArrayExpr:
                return true;
            case CastExpr cast:
                return ContainsArrayAccessOrSelf(cast.Inner, array, visited);
            case UnaryExpr unary:
                return ContainsArrayAccessOrSelf(unary.Inner, array, visited);
            case InstanceOfExpr instanceOf:
                return ContainsArrayAccessOrSelf(instanceOf.Inner, array, visited);
            case BinaryExpr binary:
                return ContainsArrayAccessOrSelf(binary.Left, array, visited)
                    || ContainsArrayAccessOrSelf(binary.Right, array, visited);
            case TernaryExpr ternary:
                return ContainsArrayAccessOrSelf(ternary.Cond, array, visited)
                    || ContainsArrayAccessOrSelf(ternary.Then, array, visited)
                    || ContainsArrayAccessOrSelf(ternary.Else, array, visited);
            case FieldExpr field:
                return field.Target is not null && ContainsArrayAccessOrSelf(field.Target, array, visited);
            case MethodCallExpr call:
                return ContainsChild(call.Target, array, visited) || ContainsAny(call.Args, array, visited);
            case ConstructorCallExpr constructorCall:
                return ContainsAny(constructorCall.Args, array, visited);
            case NewInstanceExpr instance:
                return instance.Args is not null && ContainsAny(instance.Args, array, visited);
            default:
                return false;
        }
    }

    private static bool ContainsChild(JavaExpr? child, JavaExpr array, HashSet<JavaExpr> visited)
        => child is not null && ContainsArrayAccessOrSelf(child, array, visited);

    private static bool ContainsAny(IReadOnlyList<JavaExpr> children, JavaExpr array, HashSet<JavaExpr> visited)
    {
        foreach (var child in children)
        {
            if (ContainsArrayAccessOrSelf(child, array, visited))
            {
                return true;
            }
        }

        return false;
    }

    private static string IfOp(string m) => m switch
    {
        "if-eq" => "==",
        "if-ne" => "!=",
        "if-lt" => "<",
        "if-ge" => ">=",
        "if-gt" => ">",
        "if-le" => "<=",
        _ => "=="
    };

    private static string IfOpZ(string m) => m switch
    {
        "if-eqz" => "==",
        "if-nez" => "!=",
        "if-ltz" => "<",
        "if-gez" => ">=",
        "if-gtz" => ">",
        "if-lez" => "<=",
        _ => "=="
    };

    private static string? ArithOp(string m)
    {
        var baseName = m.Contains('/', StringComparison.Ordinal) ? m[..m.IndexOf('/')] : m;
        var dash = baseName.IndexOf('-');
        if (dash <= 0) return null;
        var name = baseName[..dash];
        return name switch
        {
            "add" => "+",
            "sub" => "-",
            "mul" => "*",
            "div" => "/",
            "rem" => "%",
            "and" => "&",
            "or" => "|",
            "xor" => "^",
            "shl" => "<<",
            "shr" => ">>",
            "ushr" => ">>>",
            _ => null
        };
    }

    private static JavaStmt? GuideComment(Instruction insn, DecompileOptions options)
        => options.Mode == DecompileOutputMode.BytecodeGuide
            ? new RawCommentStmt(FormatRaw(insn)) { Offset = insn.Offset }
            : null;

    /// <summary>
    /// Renders an instruction as Smali-style text (for comments).
    /// <para>把指令渲染为 Smali 风格文本（用于注释）。</para>
    /// </summary>
    private static string FormatRaw(Instruction insn)
    {
        var sb = new StringBuilder();
        sb.Append(insn.Mnemonic);
        if (insn.Operands.Count == 0) return sb.ToString();

        sb.Append(' ');
        var ops = insn.Operands;
        if (ops[0] is int[] regs)
        {
            sb.Append('{');
            for (var i = 0; i < regs.Length; i++)
            {
                if (i > 0) sb.Append(", ");
                sb.Append('v').Append(regs[i]);
            }

            sb.Append('}');
            for (var i = 1; i < ops.Count; i++)
            {
                sb.Append(", ");
                AppendRaw(sb, ops[i]);
            }

            return sb.ToString();
        }

        for (var i = 0; i < ops.Count; i++)
        {
            if (i > 0) sb.Append(", ");
            AppendRaw(sb, ops[i]);
        }

        return sb.ToString();
    }

    private static void AppendRaw(StringBuilder sb, object? operand)
    {
        switch (operand)
        {
            case null:
                sb.Append("<null>");
                break;
            case BranchTargetOperand target:
                sb.Append(":label_").Append(target.Offset.ToString("X4"));
                break;
            case LiteralOperand literal:
                sb.Append('#').Append(literal.Value.ToString(System.Globalization.CultureInfo.InvariantCulture));
                break;
            case TypeRefOperand type:
                sb.Append(type.Descriptor);
                break;
            case FieldRefOperand field:
                sb.Append(field.OwnerClass).Append("->").Append(field.Name).Append(':').Append(field.Type);
                break;
            case MethodRefOperand method:
                sb.Append(method.OwnerClass).Append("->").Append(method.Name).Append('(');
                for (var i = 0; i < method.Parameters.Length; i++)
                {
                    if (i > 0) sb.Append(", ");
                    sb.Append(method.Parameters[i]);
                }

                sb.Append(')').Append(method.ReturnType);
                break;
            case PayloadOperand payload:
                sb.Append(payload.Kind).Append('(');
                for (var i = 0; i < payload.Values.Length; i++)
                {
                    if (i > 0) sb.Append(", ");
                    sb.Append(payload.Values[i].ToString(System.Globalization.CultureInfo.InvariantCulture));
                }

                sb.Append(')');
                break;
            case int reg:
                sb.Append('v').Append(reg);
                break;
            case byte reg:
                sb.Append('v').Append(reg);
                break;
            case ushort reg:
                sb.Append('v').Append(reg);
                break;
            case string value:
                sb.Append('"').Append(value).Append('"');
                break;
            default:
                sb.Append(Convert.ToString(operand, System.Globalization.CultureInfo.InvariantCulture) ?? "?");
                break;
        }
    }
}