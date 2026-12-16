using UotanStudio.Firmware.Formats.Dex.Models;

namespace UotanStudio.Firmware.Formats.Dex.Decompile;

/// <summary>
/// Basic-block control-flow graph of one DEX method body.
/// <para>单个 DEX 方法体的基本块控制流图。</para>
/// </summary>
internal sealed class Cfg
{
    /// <summary>Blocks of the method body.
    /// <para>方法体的全部基本块。</para></summary>
    /// <value>Ordered by ascending start offset, with the entry block first; empty for a body with no
    /// instructions. <para>按起始偏移升序排列，入口块在最前；方法体没有指令时为空。</para></value>
    public List<BasicBlock> Blocks { get; } = [];

    /// <summary>Block where execution starts.
    /// <para>执行起始块。</para></summary>
    /// <value>The first element of <see cref="Blocks"/>, or <see langword="null"/> when the graph has
    /// no blocks. <para><see cref="Blocks"/> 的首个元素；图中没有块时为
    /// <see langword="null"/>。</para></value>
    public BasicBlock? Entry { get; set; }

    /// <summary>Blocks indexed by their first instruction offset.
    /// <para>按首个指令偏移索引的块。</para></summary>
    /// <value>Key is the block start offset in bytes within the code item; every entry matches the
    /// <see cref="BasicBlock.StartOffset"/> of the mapped block.
    /// <para>键为块在代码项内以字节计算的起始偏移；每项的键都等于所映射块的
    /// <see cref="BasicBlock.StartOffset"/>。</para></value>
    public Dictionary<int, BasicBlock> ByStartOffset { get; } = [];

    /// <summary>Whether the body carries any block.
    /// <para>方法体是否包含任何块。</para></summary>
    /// <value><see langword="true"/> when <see cref="Blocks"/> is not empty.
    /// <para><see cref="Blocks"/> 非空时为 <see langword="true"/>。</para></value>
    public bool HasInstructions => Blocks.Count > 0;

    private readonly List<ExceptionRegion> _exceptionRegions = [];
    private IReadOnlyList<ExceptionRegion>? _exceptionRegionsView;

    /// <summary>Exception regions resolved from the code item's exception table, ordered by ascending <see cref="ExceptionRegion.StartOffset"/>.
    /// <para>由代码项异常表解析出的异常区域，按 <see cref="ExceptionRegion.StartOffset"/> 升序排列。</para></summary>
    /// <value>Read-only view over the resolved regions; ranges whose handler index or offsets cannot be resolved are omitted and counted by <see cref="SkippedExceptionRegionCount"/>. Ties on the start offset keep the file order of the exception table.
    /// <para>已解析区域的只读视图；处理程序下标或偏移无法解析的区间会被省略并计入 <see cref="SkippedExceptionRegionCount"/>。起始偏移相同的区间保持异常表的文件顺序。</para></value>
    public IReadOnlyList<ExceptionRegion> ExceptionRegions => _exceptionRegionsView ??= _exceptionRegions.AsReadOnly();

    /// <summary>Number of <c>try_item</c> ranges that could not be resolved and were therefore skipped.
    /// <para>无法解析、因此被跳过的 <c>try_item</c> 区间数量。</para></summary>
    /// <value>Zero for a method without an exception table; incremented for a negative or out-of-range handler index and for offsets that overflow or run backwards.
    /// <para>没有异常表的方法为 0；处理程序下标为负或越界，以及偏移溢出或倒序时递增。</para></value>
    public int SkippedExceptionRegionCount { get; private set; }

    /// <summary>Replaces the resolved exception regions and the skipped count.
    /// <para>替换已解析的异常区域与被跳过计数。</para></summary>
    /// <param name="regions">Regions in ascending start-offset order. <para>按起始偏移升序排列的区域。</para></param>
    /// <param name="skippedCount">Number of ranges that could not be resolved. <para>无法解析的区间数量。</para></param>
    internal void SetExceptionRegions(List<ExceptionRegion> regions, int skippedCount)
    {
        _exceptionRegions.Clear();
        _exceptionRegions.AddRange(regions);
        _exceptionRegionsView = null;
        SkippedExceptionRegionCount = skippedCount;
    }
}

/// <summary>
/// Splits decoded DEX instructions into basic blocks and wires their successors.
/// <para>把解码后的 DEX 指令切分为基本块并连接后继关系。</para>
/// </summary>
internal static class CfgBuilder
{
    /// <summary>Builds a control-flow graph from a code item (decoding instructions on demand).
    /// <para>从代码项构建控制流图（未解码的指令按需解码）。</para></summary>
    /// <param name="code">Code item holding either decoded instructions or raw instruction bytes.
    /// <para>持有已解码指令或原始指令字节的代码项。</para></param>
    /// <param name="dex">DEX model used to decode <paramref name="code"/> when its instruction list is empty.
    /// <para>当 <paramref name="code"/> 的指令列表为空时用于解码的 DEX 模型。</para></param>
    /// <returns>A graph whose blocks run from offset <c>0</c> to the last instruction, with leaders taken from branch targets, switch case targets and the instruction after each terminator. A code item with no instructions yields an empty graph whose <see cref="Cfg.Entry"/> is <see langword="null"/>. Targets that fall outside a block boundary are left as <see langword="null"/> references on the block. Exception-table endpoints and handler targets also become leaders, so a method carrying an exception table is partitioned at those offsets; ranges whose endpoints or handler targets do not land on instruction boundaries are dropped and counted instead.
    /// <para>返回的图中块从偏移 <c>0</c> 一直排列到最后一条指令，leader 取自分支目标、switch 分支目标以及 每条终止指令的后继指令。没有指令的代码项产生空图，其 <see cref="Cfg.Entry"/> 为 <see langword="null"/>。落在块边界之外的目标在块上保留为 <see langword="null"/> 引用。异常表的起止偏移与处理目标同时作为 leader，因此带异常表的方法会在这些偏移处切块；端点或处理目标不在指令边界上的区间被丢弃并计入 <see cref="Cfg.SkippedExceptionRegionCount"/>，不抛异常，可解析的区间挂到 <see cref="Cfg.ExceptionRegions"/>。</para></returns>
    /// <exception cref="ArgumentNullException"><paramref name="code"/> or <paramref name="dex"/> is <see langword="null"/>.
    /// <para><paramref name="code"/> 或 <paramref name="dex"/> 为 <see langword="null"/>。</para></exception>
    public static Cfg Build(CodeItem code, DexFile dex)
    {
        ArgumentNullException.ThrowIfNull(code);
        ArgumentNullException.ThrowIfNull(dex);

        var instructions = code.Instructions.Count > 0
            ? code.Instructions
            : InstructionDecoder.Decode(code.RawInsns, dex);
        return Build(code, dex, instructions);
    }

    /// <summary>Builds a control-flow graph from a code item and instructions the caller already decoded, so one
    /// decode pass serves both register analysis and CFG construction.
    /// <para>从代码项与调用方已解码的指令构建控制流图，使一次解码同时服务寄存器分析与 CFG 构建。</para></summary>
    /// <param name="code">Code item whose instruction offsets, exception table and raw bytes describe the body.
    /// <para>其指令偏移、异常表与原始字节描述方法体的代码项。</para></param>
    /// <param name="dex">DEX model supplying the handler type descriptors. <para>提供处理程序类型描述符的 DEX 模型。</para></param>
    /// <param name="instructions">Decoded form of <paramref name="code"/>; its offsets form the accepted instruction
    /// boundaries. When this is the empty list the graph has no blocks and no regions. <para><paramref name="code"/>
    /// 的已解码形式；其偏移构成可接受的指令边界。为空列表时图没有块也没有区域。</para></param>
    /// <returns>The same graph the two-argument overload returns for the same instruction stream.
    /// <para>同一指令流下与双参数重载返回相同的图。</para></returns>
    /// <exception cref="ArgumentNullException"><paramref name="code"/>, <paramref name="dex"/> or <paramref name="instructions"/> is null.
    /// <para><paramref name="code"/>、<paramref name="dex"/> 或 <paramref name="instructions"/> 为 null。</para></exception>
    public static Cfg Build(CodeItem code, DexFile dex, IReadOnlyList<Instruction> instructions)
    {
        ArgumentNullException.ThrowIfNull(code);
        ArgumentNullException.ThrowIfNull(dex);
        ArgumentNullException.ThrowIfNull(instructions);

        var cfg = new Cfg();
        var regions = ResolveExceptionRegions(code, dex, instructions, out var skippedRegions);
        cfg.SetExceptionRegions(regions, skippedRegions);
        if (instructions.Count == 0) return cfg;


        SortedSet<int> leaders = [0];
        foreach (var region in cfg.ExceptionRegions)
        {
            leaders.Add(region.StartOffset);
            leaders.Add(region.EndOffset);
            foreach (var arm in region.Handlers)
            {
                leaders.Add(arm.TargetOffset);
            }
        }
        var offsetToIndex = new Dictionary<int, int>(instructions.Count);
        for (var i = 0; i < instructions.Count; i++)
        {
            offsetToIndex[instructions[i].Offset] = i;
        }

        for (var i = 0; i < instructions.Count; i++)
        {
            var insn = instructions[i];
            var isTerminator = false;
            foreach (var operand in insn.Operands)
            {
                switch (operand)
                {
                    case BranchTargetOperand target:
                        leaders.Add(target.Offset);
                        break;
                    case PayloadOperand payload when insn.Mnemonic is "packed-switch" or "sparse-switch":


                        CollectSwitchCaseTargets(leaders, instructions, insn, payload, offsetToIndex);
                        break;
                }
            }

            if (IsTerminator(insn.Mnemonic))
            {
                isTerminator = true;
            }

            if (isTerminator && i + 1 < instructions.Count)
            {
                leaders.Add(instructions[i + 1].Offset);
            }
        }


        var blockByStart = new Dictionary<int, BasicBlock>();
        var id = 0;
        BasicBlock? current = null;
        foreach (var insn in instructions)
        {
            if (leaders.Contains(insn.Offset))
            {
                current = new BasicBlock { Id = id++, StartOffset = insn.Offset };
                cfg.Blocks.Add(current);
                blockByStart[insn.Offset] = current;
                cfg.ByStartOffset[insn.Offset] = current;
            }

            current!.EndOffset = insn.Offset + insn.Size * 2;
            current.Instructions.Add(insn);
        }


        for (var i = 0; i < cfg.Blocks.Count; i++)
        {
            var block = cfg.Blocks[i];
            var terminator = block.Instructions[^1];
            var next = i + 1 < cfg.Blocks.Count ? cfg.Blocks[i + 1] : null;

            if (terminator.Mnemonic.StartsWith("if-", StringComparison.Ordinal))
            {
                block.Kind = BlockKind.Conditional;
                block.BranchTarget = FindBranchTarget(block, terminator, blockByStart);
                block.Fallthrough = next;
                AddSuccessor(block, block.BranchTarget);
                AddSuccessor(block, next);
            }
            else if (terminator.Mnemonic.StartsWith("goto", StringComparison.Ordinal))
            {
                block.Kind = BlockKind.UnconditionalGoto;
                block.GotoTarget = FindBranchTarget(block, terminator, blockByStart);
                AddSuccessor(block, block.GotoTarget);
            }
            else if (terminator.Mnemonic.StartsWith("return", StringComparison.Ordinal))
            {
                block.Kind = BlockKind.Return;
            }
            else if (terminator.Mnemonic == "throw")
            {
                block.Kind = BlockKind.Throw;
            }
            else if (terminator.Mnemonic is "packed-switch" or "sparse-switch")
            {
                block.Kind = BlockKind.Switch;
                CollectSwitchTargets(block, terminator, instructions, blockByStart);
                block.Fallthrough = next;
                foreach (var target in block.SwitchTargets)
                {
                    AddSuccessor(block, target);
                }

                AddSuccessor(block, next);
            }
            else
            {
                block.Kind = BlockKind.Sequential;
                block.Fallthrough = next;
                AddSuccessor(block, next);
            }
        }

        MapExceptionRegionBlocks(cfg, blockByStart);
        cfg.Entry = cfg.Blocks[0];
        return cfg;
    }

    /// <summary>
    /// Determines whether a mnemonic terminates a block.
    /// <para>判断助记符是否为块终止指令。</para>
    /// </summary>
    private static bool IsTerminator(string mnemonic) => mnemonic.StartsWith("if-", StringComparison.Ordinal)
        || mnemonic.StartsWith("goto", StringComparison.Ordinal)
        || mnemonic.StartsWith("return", StringComparison.Ordinal)
        || mnemonic == "throw"
        || mnemonic is "packed-switch" or "sparse-switch";

    private static BasicBlock? FindBranchTarget(BasicBlock block, Instruction terminator, Dictionary<int, BasicBlock> blockByStart)
    {
        foreach (var operand in terminator.Operands)
        {
            if (operand is BranchTargetOperand target && blockByStart.TryGetValue(target.Offset, out var targetBlock))
            {
                return targetBlock;
            }
        }

        return null;
    }

    private static void CollectSwitchTargets(BasicBlock block, Instruction terminator, IReadOnlyList<Instruction> instructions, Dictionary<int, BasicBlock> blockByStart)
    {


        foreach (var operand in terminator.Operands)
        {
            if (operand is not BranchTargetOperand payloadRef) continue;

            foreach (var payload in instructions)
            {
                if (payload.Offset != payloadRef.Offset || payload.Operands.Count == 0) continue;

                var payloadUnit = terminator.Offset / 2;
                foreach (var payloadOperand in payload.Operands)
                {
                    if (payloadOperand is not PayloadOperand p) continue;
                    if (p.Kind == "packed-switch" && terminator.Mnemonic == "packed-switch")
                    {
                        foreach (var rel in p.Values)
                        {
                            if (blockByStart.TryGetValue((payloadUnit + rel) * 2, out var target))
                            {
                                block.SwitchTargets.Add(target);
                            }
                        }
                    }
                    else if (p.Kind == "targets")
                    {
                        foreach (var rel in p.Values)
                        {
                            if (blockByStart.TryGetValue((payloadUnit + rel) * 2, out var target))
                            {
                                block.SwitchTargets.Add(target);
                            }
                        }
                    }
                }

                break;
            }
        }
    }

    private static void CollectSwitchCaseTargets(SortedSet<int> leaders, IReadOnlyList<Instruction> instructions, Instruction insn, PayloadOperand payload, Dictionary<int, int> offsetToIndex)
    {


        var payloadOffset = -1;
        foreach (var operand in insn.Operands)
        {
            if (operand is BranchTargetOperand target)
            {
                payloadOffset = target.Offset;
                break;
            }
        }

        if (payloadOffset < 0) return;
        if (!offsetToIndex.TryGetValue(payloadOffset, out var payloadIndex) || payloadIndex >= instructions.Count)
        {
            return;
        }

        var payloadInsn = instructions[payloadIndex];
        var payloadUnit = insn.Offset / 2;
        foreach (var payloadOperand in payloadInsn.Operands)
        {
            if (payloadOperand is not PayloadOperand p) continue;
            if (p.Kind is "packed-switch" or "targets")
            {
                foreach (var rel in p.Values)
                {
                    leaders.Add((payloadUnit + rel) * 2);
                }
            }
        }
    }

    private static void AddSuccessor(BasicBlock block, BasicBlock? successor)
    {
        if (successor is null || block.Successors.Contains(successor)) return;
        block.Successors.Add(successor);
        successor.Predecessors.Add(block);
    }
    /// <summary>Resolves the code item's exception table into deterministic regions with instruction-boundary validation.
    /// <para>把代码项的异常表解析为带指令边界校验的确定性异常区域。</para></summary>
    /// <remarks>A range is dropped and counted when its handler index is negative or out of range, when its start is not an instruction boundary, when its end is neither an instruction boundary nor the end of the instruction stream, when it is empty, or when any handler target is not an instruction boundary.
    /// <para>以下区间会被丢弃并计数：处理程序下标为负或越界、起点不在指令边界、终点既不在指令边界也不是指令流末尾、区间为空，或任一处理目标不在指令边界。</para></remarks>
    /// <param name="code">Code item whose <see cref="CodeItem.Tries"/> are resolved. <para>待解析 <see cref="CodeItem.Tries"/> 的代码项。</para></param>
    /// <param name="dex">DEX model supplying the handler type descriptors. <para>提供处理程序类型描述符的 DEX 模型。</para></param>
    /// <param name="instructions">Decoded instructions whose offsets form the accepted boundaries. <para>其偏移构成可接受边界的已解码指令。</para></param>
    /// <param name="skippedCount">Number of ranges dropped by the validation. <para>被校验丢弃的区间数量。</para></param>
    /// <returns>Regions sorted by ascending <see cref="ExceptionRegion.StartOffset"/>; ties keep exception-table order. An empty list when the method has no exception table or every range was dropped.
    /// <para>按 <see cref="ExceptionRegion.StartOffset"/> 升序排列的区域；起始偏移相同的区间保持异常表顺序。方法没有异常表或全部区间被丢弃时为空列表。</para></returns>
    internal static List<ExceptionRegion> ResolveExceptionRegions(CodeItem code, DexFile dex, IReadOnlyList<Instruction> instructions, out int skippedCount)
    {
        skippedCount = 0;
        var regions = new List<ExceptionRegion>(code.Tries.Count);
        if (code.Tries.Count == 0)
        {
            return regions;
        }

        var boundaries = new HashSet<int>(instructions.Count);
        var codeEnd = 0;
        foreach (var instruction in instructions)
        {
            boundaries.Add(instruction.Offset);
            codeEnd = Math.Max(codeEnd, instruction.Offset + instruction.Size * 2);
        }

        var resolved = new List<KeyValuePair<int, ExceptionRegion>>(code.Tries.Count);
        for (var i = 0; i < code.Tries.Count; i++)
        {
            var region = ResolveExceptionRegion(code.Tries[i], code, dex, boundaries, codeEnd);
            if (region is null)
            {
                skippedCount++;
                continue;
            }

            resolved.Add(new KeyValuePair<int, ExceptionRegion>(i, region));
        }

        resolved.Sort((left, right) =>
        {
            var byOffset = left.Value.StartOffset.CompareTo(right.Value.StartOffset);
            return byOffset != 0 ? byOffset : left.Key.CompareTo(right.Key);
        });

        foreach (var pair in resolved)
        {
            regions.Add(pair.Value);
        }

        return regions;
    }

    /// <summary>Resolves one <c>try_item</c> and its handler set, or returns <see langword="null"/> when the entry cannot be resolved.
    /// <para>解析单条 <c>try_item</c> 及其处理程序集合；条目无法解析时返回 <see langword="null"/>。</para></summary>
    /// <param name="tryBlock">Range read from the exception table. <para>从异常表读出的区间。</para></param>
    /// <param name="code">Code item owning the range and its handler list. <para>拥有该区间及其处理程序列表的代码项。</para></param>
    /// <param name="dex">DEX model supplying the handler type descriptors. <para>提供处理程序类型描述符的 DEX 模型。</para></param>
    /// <param name="boundaries">Instruction start offsets accepted as range endpoints and handler targets. <para>可作为区间端点与处理目标的指令起始偏移。</para></param>
    /// <param name="codeEnd">Exclusive end offset of the instruction stream, accepted as a range end. <para>指令流的排他末偏移，可作为区间终点。</para></param>
    /// <returns>The resolved region, or <see langword="null"/> for a negative or out-of-range handler index, an empty range, and endpoints or handler targets that are not instruction boundaries.
    /// <para>解析出的区域；处理程序下标为负或越界、区间为空，或端点/处理目标不在指令边界时为 <see langword="null"/>。</para></returns>
    private static ExceptionRegion? ResolveExceptionRegion(TryBlock tryBlock, CodeItem code, DexFile dex, HashSet<int> boundaries, int codeEnd)
    {
        if (tryBlock.HandlerIndex < 0 || tryBlock.HandlerIndex >= code.Handlers.Count)
        {
            return null;
        }

        if (!TryDoubleOffset(tryBlock.StartAddress, out var start)
            || !TryDoubleOffset(tryBlock.EndAddress, out var end)
            || end <= start
            || !boundaries.Contains(start))
        {
            return null;
        }

        if (end != codeEnd && !boundaries.Contains(end))
        {
            return null;
        }

        var handler = code.Handlers[tryBlock.HandlerIndex];
        var arms = new List<ExceptionHandlerArm>(handler.Entries.Count + (handler.HasCatchAll ? 1 : 0));
        foreach (var entry in handler.Entries)
        {
            if (!TryDoubleOffset(entry.Address, out var target) || !boundaries.Contains(target))
            {
                return null;
            }

            arms.Add(new ExceptionHandlerArm(dex.GetType(entry.TypeIndex), target, false));
        }

        if (handler.HasCatchAll)
        {
            if (!TryDoubleOffset(handler.CatchAllAddress, out var catchAll) || !boundaries.Contains(catchAll))
            {
                return null;
            }

            arms.Add(new ExceptionHandlerArm(null, catchAll, true));
        }

        return arms.Count == 0 ? null : new ExceptionRegion(start, end, arms);
    }

    /// <summary>Attaches the built partition to every resolved region and handler arm.
    /// <para>把已构建的切分结果附加到每个已解析区域与处理分支。</para></summary>
    /// <param name="cfg">Graph whose regions receive the block links. <para>接收块链接的图。</para></param>
    /// <param name="blockByStart">Partition produced by this build, keyed by block start offset. <para>本次构建产生的切分，按块起始偏移索引。</para></param>
    private static void MapExceptionRegionBlocks(Cfg cfg, Dictionary<int, BasicBlock> blockByStart)
    {
        foreach (var region in cfg.ExceptionRegions)
        {
            if (blockByStart.TryGetValue(region.StartOffset, out var startBlock))
            {
                region.StartBlock = startBlock;
            }

            if (blockByStart.TryGetValue(region.EndOffset, out var endBlock))
            {
                region.EndBlock = endBlock;
            }

            foreach (var arm in region.Handlers)
            {
                if (blockByStart.TryGetValue(arm.TargetOffset, out var handlerBlock))
                {
                    arm.TargetBlock = handlerBlock;
                }
            }
        }
    }

    /// <summary>Converts a code-unit offset to a non-negative byte offset without overflowing.
    /// <para>把代码单元偏移转换为不溢出的非负字节偏移。</para></summary>
    /// <param name="codeUnits">Offset or width in 16-bit code units. <para>以 16 位代码单元计的偏移或宽度。</para></param>
    /// <param name="byteOffset">Twice the input when it fits in a non-negative <see cref="int"/>; otherwise <c>0</c>.
    /// <para>输入的两倍（当结果落在非负 <see cref="int"/> 范围内）；否则为 <c>0</c>。</para></param>
    /// <returns><see langword="true"/> when the doubled value fits in a non-negative <see cref="int"/>.
    /// <para>两倍后的值落在非负 <see cref="int"/> 范围内时为 <see langword="true"/>。</para></returns>
    private static bool TryDoubleOffset(int codeUnits, out int byteOffset)
    {
        var value = (long)codeUnits * 2;
        if (value < 0 || value > int.MaxValue)
        {
            byteOffset = 0;
            return false;
        }

        byteOffset = (int)value;
        return true;
    }
}