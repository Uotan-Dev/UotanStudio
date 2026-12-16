using UotanStudio.Firmware.Formats.Dex.Models;

namespace UotanStudio.Firmware.Formats.Dex.Decompile;

/// <summary>
/// Recovers structured Java control flow (if, while, do-while, switch) from a DEX method's
/// control-flow graph.
/// <para>从 DEX 方法的控制流图还原结构化 Java 控制流（if、while、do-while、switch）。</para>
/// </summary>
internal static class ControlFlowStructuring
{
    /// <summary>Upper bound on the nesting depth of the recursive region emitters.
    /// <para>递归区域发射器的嵌套深度上界。</para></summary>
    /// <remarks>This is a deterministic safety net, not a structural limit: hand-written Java nests well below a hundred levels and obfuscated control flow only rarely passes a few hundred, so 512 sits above every real output while truncating pathological graphs at a fixed depth. The decision reads the depth counter alone and never probes the running stack, so the same method body truncates at the same depth regardless of the caller's thread stack size. One <c>EmitThenRegion</c> to <c>TryEmitIf</c> round trip costs roughly 0.5 KiB of stack in a Debug build (estimated from the overflow trace of the 256 MiB harness stack), so 512 levels stay near 256 KiB and leave most of a default 1 MiB thread stack to the outer decompilation stages.
    /// <para>该值是确定性的安全网而非结构上限：手写 Java 的嵌套远低于一百层，混淆控制流也很少超过几百层，因此 512 高于任何真实输出，同时把病态控制流截断在固定深度。判定只读取深度计数、从不探测运行中的栈，因此同一方法体在任何线程栈大小下都在同一深度截断。一次 <c>EmitThenRegion</c> 到 <c>TryEmitIf</c> 的往返在 Debug 构建下约占 0.5 KiB 栈（由 256 MiB harness 栈的溢出回溯估算），512 层约 256 KiB，仍为默认 1 MiB 线程栈的外层反编译阶段留出大部分余量。</para></remarks>
    internal const int MaxRegionDepth = 512;
    /// <summary>Structures the method into a complete statement list.
    /// <para>结构化方法的完整语句列表。</para></summary>
    /// <param name="analysis">Linear register analysis whose per-offset items supply the statements, branch conditions and switch values.
    /// <para>线性寄存器分析结果，其按偏移索引的条目提供语句、分支条件与 switch 值。</para></param>
    /// <param name="cfg">Control-flow graph of the method body.<para>方法体的控制流图。</para></param>
    /// <param name="options">Output settings for the decompilation stages.
    /// <para>反编译各阶段的输出设置。</para></param>
    /// <returns>Statements reachable from the graph entry in emission order; an empty list when <paramref name="cfg"/> has no entry block. Blocks that cannot be structured are emitted as their plain statements plus a raw comment describing the unresolved branch. Each block's <see cref="BasicBlock.Visited"/> flag is cleared before traversal, so the result depends only on the graph shape.
    /// <para>按输出顺序返回从图入口可达的语句；<paramref name="cfg"/> 没有入口块时返回空列表。无法结构化的块 会输出其普通语句，并附带一条描述未解析分支的原始注释。带异常表且区间可映射到块的方法会输出 <see cref="TryStmt"/>，其捕获分支来自异常表的处理程序。遍历前会清除每个块的 <see cref="BasicBlock.Visited"/> 标志，因此结果只取决于图结构。</para></returns>
    /// <exception cref="ArgumentNullException"><paramref name="analysis"/>, <paramref name="cfg"/> or <paramref name="options"/> is <see langword="null"/>.
    /// <para><paramref name="analysis"/>、<paramref name="cfg"/> 或 <paramref name="options"/> 为 <see langword="null"/>。</para></exception>
    public static List<JavaStmt> Structure(LinearAnalysis analysis, Cfg cfg, DecompileOptions options)
    {
        ArgumentNullException.ThrowIfNull(analysis);
        ArgumentNullException.ThrowIfNull(cfg);
        ArgumentNullException.ThrowIfNull(options);

        var structurer = new Structurer(analysis, cfg, options);
        return structurer.Run();
    }

    private sealed class LoopContext
    {
        public required BasicBlock Header { get; init; }
        public required BasicBlock? Exit { get; init; }
    }

    private sealed class Structurer
    {
        private readonly LinearAnalysis _analysis;
        private readonly Cfg _cfg;
        private readonly DecompileOptions _options;
        private readonly Dictionary<int, LinearItem> _itemsByOffset = [];
        private readonly List<JavaStmt> _result = [];
        private readonly HashSet<BasicBlock> _inFlight = [];
        private readonly Dictionary<int, string> _handlerNames;
        private readonly HashSet<int> _activeTryStarts = [];
        private int _depth;
        private int _boundaryEnd = -1;
        private BasicBlock? _suppressGotoTo;

        public Structurer(LinearAnalysis analysis, Cfg cfg, DecompileOptions options)
        {
            _analysis = analysis;
            _cfg = cfg;
            _options = options;
            _handlerNames = ExceptionHandlerNames.Build(cfg.ExceptionRegions);
            foreach (var item in analysis.Items)
            {
                _itemsByOffset[item.Insn.Offset] = item;
            }
        }

        public List<JavaStmt> Run()
        {
            foreach (var block in _cfg.Blocks)
            {
                block.Visited = false;
            }

            if (_cfg.Entry is not null)
            {
                _result.AddRange(EmitBlock(_cfg.Entry, loop: null));
            }

            return _result;
        }

        private List<JavaStmt> EmitBlock(BasicBlock block, LoopContext? loop)
        {
            var emitted = new List<JavaStmt>();


            if (block.Visited || (loop is not null && ReferenceEquals(block, loop.Exit)))
            {
                return emitted;
            }

            if (_boundaryEnd >= 0 && block.StartOffset >= _boundaryEnd)
            {
                return emitted;
            }

            if (TryEmitTry(block, loop, emitted))
            {
                return emitted;
            }

            block.Visited = true;

            switch (block.Kind)
            {
                case BlockKind.Sequential:
                    emitted.AddRange(Stmts(block));


                    if (block.Fallthrough is not null)
                    {
                        emitted.AddRange(EmitBlock(block.Fallthrough, loop));
                    }

                    break;

                case BlockKind.Return:
                case BlockKind.Throw:
                    emitted.AddRange(Stmts(block));
                    break;

                case BlockKind.Conditional:
                    if (TryEmitWhile(block, loop, emitted) || TryEmitDoWhile(block, loop, emitted) || TryEmitIf(block, loop, emitted))
                    {
                        break;
                    }


                    emitted.AddRange(Stmts(block));
                    if (GetCondition(block) is { } cond)
                    {
                        emitted.Add(new RawCommentStmt($"if ({cond}) goto {LabelOf(block.BranchTarget)}") { Offset = block.StartOffset });
                    }

                    if (block.BranchTarget is not null)
                    {
                        emitted.AddRange(EmitBlock(block.BranchTarget, loop));
                    }

                    if (block.Fallthrough is not null)
                    {
                        emitted.AddRange(EmitBlock(block.Fallthrough, loop));
                    }

                    break;

                case BlockKind.UnconditionalGoto:
                    if (IsSuppressedGoto(block))
                    {
                        emitted.AddRange(Stmts(block));
                    }
                    else if (loop is not null && ReferenceEquals(block.GotoTarget, loop.Header))
                    {
                        emitted.AddRange(Stmts(block));
                        emitted.Add(new ContinueStmt { Offset = block.StartOffset });
                    }
                    else if (loop is not null && ReferenceEquals(block.GotoTarget, loop.Exit))
                    {
                        emitted.AddRange(Stmts(block));
                        emitted.Add(new BreakStmt { Offset = block.StartOffset });
                    }
                    else
                    {
                        emitted.AddRange(Stmts(block));
                        emitted.Add(new GotoCommentStmt(LabelOf(block.GotoTarget)) { Offset = block.StartOffset });
                    }

                    break;

                case BlockKind.Switch:
                    if (!TryEmitSwitch(block, loop, emitted))
                    {
                        emitted.AddRange(Stmts(block));
                        emitted.Add(new RawCommentStmt("switch <unstructured>") { Offset = block.StartOffset });
                    }

                    break;
            }

            return emitted;
        }

        /// <summary>
        /// Tries a while loop: a conditional block whose body region contains a back-edge goto to itself.
        /// <para>尝试 while 循环：条件块 + 体区域含回边 goto 到本块。</para>
        /// </summary>
        private bool TryEmitWhile(BasicBlock block, LoopContext? loop, List<JavaStmt> emitted)
        {
            if (block.Fallthrough is null || block.BranchTarget is null) return false;
            if (ReferenceEquals(block.BranchTarget, block.Fallthrough)) return false;
            if (!RegionBackEdgesTo(block.Fallthrough, block)) return false;

            var exit = block.BranchTarget;
            var body = new List<JavaStmt>();
            EmitLoopBody(block.Fallthrough, exit, loopHeader: block, body);

            emitted.AddRange(Stmts(block));
            var whileStmt = new WhileStmt(Negate(GetCondition(block))) { Offset = block.StartOffset };
            whileStmt.Body.AddRange(body);
            emitted.Add(whileStmt);


            if (!exit.Visited)
            {
                emitted.AddRange(EmitBlock(exit, loop));
            }

            return true;
        }

        /// <summary>
        /// Tries a do-while loop: the conditional latch at the tail of a sequential chain branches back to the chain head.
        /// <para>尝试 do-while 循环：顺序体链尾的条件块回边到链首。</para>
        /// </summary>
        private bool TryEmitDoWhile(BasicBlock block, LoopContext? loop, List<JavaStmt> emitted)
        {
            if (block.Kind != BlockKind.Conditional) return false;
            if (block.Fallthrough is null || block.Fallthrough == block.BranchTarget) return false;

            var start = block.Fallthrough;
            var latch = start;
            while (latch is not null && latch.Kind == BlockKind.Sequential)
            {
                latch = latch.Fallthrough;
            }

            if (latch is null || latch.Kind != BlockKind.Conditional) return false;
            if (!ReferenceEquals(latch.BranchTarget, start) && !ReferenceEquals(latch.BranchTarget, block.Fallthrough))
            {
                return false;
            }

            var exit = latch.Fallthrough;
            var body = new List<JavaStmt>();
            EmitLoopBody(start, exit, loopHeader: start, body);


            var doWhile = new DoWhileStmt(GetCondition(latch) ?? new UnknownExpr("?")) { Offset = block.StartOffset };
            doWhile.Body.AddRange(body);
            emitted.Add(doWhile);

            if (exit is not null && !exit.Visited)
            {
                emitted.AddRange(EmitBlock(exit, loop));
            }

            return true;
        }

        /// <summary>
        /// Tries if / if-else: a conditional block with forward targets (including the explicit-merge pattern).
        /// <para>尝试 if / if-else：条件块 + 前向目标（含显式 merge 模式）。</para>
        /// </summary>
        private bool TryEmitIf(BasicBlock block, LoopContext? loop, List<JavaStmt> emitted)
        {
            var target = block.BranchTarget;
            var fallthrough = block.Fallthrough;
            if (target is null || fallthrough is null) return false;
            if (ReferenceEquals(target, fallthrough)) return false;
            if (target.StartOffset < block.StartOffset && !IsLoopBackTarget(target, loop))
            {
                return false;
            }

            var cond = GetCondition(block);
            if (cond is null) return false;

            if (TryEmitShortCircuitIf(block, cond, loop, emitted))
            {
                return true;
            }

            var ifStmt = new IfStmt(cond) { Offset = block.StartOffset };


            var chainBlocks = new List<BasicBlock>();
            var chainCur = fallthrough;
            var merge = (BasicBlock?)null;
            var chainEnds = false;
            var chainVisited = new HashSet<BasicBlock>();
            while (chainCur is not null && !chainCur.Visited && chainVisited.Add(chainCur))
            {
                if (chainCur.Kind == BlockKind.UnconditionalGoto)
                {


                    chainBlocks.Add(chainCur);
                    merge = chainCur.GotoTarget;
                    chainEnds = true;
                    break;
                }

                if (chainCur.Kind is BlockKind.Return or BlockKind.Throw)
                {
                    chainBlocks.Add(chainCur);
                    chainEnds = true;
                    break;
                }

                if (chainCur.Kind != BlockKind.Sequential)
                {
                    break;
                }

                chainBlocks.Add(chainCur);
                chainCur = chainCur.Fallthrough;
            }

            if (chainEnds)
            {
                var thenBody = new List<JavaStmt>();
                EmitThenRegion(target, merge, thenBody, loop);
                ifStmt.Then.AddRange(thenBody);

                foreach (var chainBlock in chainBlocks)
                {
                    ifStmt.Else.AddRange(Stmts(chainBlock));
                }

                emitted.Add(ifStmt);
                if (merge is not null && !merge.Visited)
                {
                    emitted.AddRange(EmitBlock(merge, loop));
                }

                return true;
            }


            if (TargetJoins(target, fallthrough))
            {
                var thenBody = new List<JavaStmt>();
                EmitThenRegion(target, fallthrough, thenBody, loop);
                ifStmt.Then.AddRange(thenBody);
                emitted.Add(ifStmt);
                emitted.AddRange(EmitBlock(fallthrough, loop));
                return true;
            }

            return false;
        }

        /// <summary>
        /// Folds two adjacent comparisons that branch to the same target into one <c>&amp;&amp;</c> or <c>||</c> condition.
        /// <para>把相邻且跳转到同一目标的两个比较折叠为一个 <c>&amp;&amp;</c> 或 <c>||</c> 条件。</para>
        /// </summary>
        /// <param name="block">First comparison block. <para>第一个比较块。</para></param>
        /// <param name="firstCondition">Branch-taken condition of the first comparison. <para>第一个比较的跳转命中条件。</para></param>
        /// <param name="loop">Enclosing loop context, or <see langword="null"/>. <para>外层循环上下文；无则为 <see langword="null"/>。</para></param>
        /// <param name="emitted">Statement list receiving the folded if statement and the merge continuation. <para>接收折叠后 if 语句与汇合后续语句的列表。</para></param>
        /// <returns><see langword="true"/> when both comparisons share one target and a single merge block, so a folded condition was emitted; <see langword="false"/> leaves the caller's normal if reconstruction untouched.
        /// <para>两个比较共享同一目标与唯一汇合块、已输出折叠条件时为 <see langword="true"/>；为 <see langword="false"/> 时保持调用方原有的 if 还原路径。</para></returns>
        /// <remarks>When the shared target is the merge block, both comparisons guard the same body and the fold reads as <c>if (notFirst &amp;&amp; notSecond) { body }</c>; otherwise the target is the body taken by either comparison and the fold reads as <c>if (first || second) { body } else { other }</c>.
        /// <para>共享目标是汇合块时，两个比较守护同一语句体，折叠为 <c>if (notFirst &amp;&amp; notSecond) { body }</c>；否则目标是任一比较成立的语句体，折叠为 <c>if (first || second) { body } else { other }</c>。</para></remarks>
        private bool TryEmitShortCircuitIf(BasicBlock block, JavaExpr firstCondition, LoopContext? loop, List<JavaStmt> emitted)
        {
            var target = block.BranchTarget;
            var second = block.Fallthrough;
            if (target is null || second is null || second.Visited)
            {
                return false;
            }

            if (second.Kind != BlockKind.Conditional || !ReferenceEquals(second.BranchTarget, target))
            {
                return false;
            }

            var bodyEntry = second.Fallthrough;
            if (bodyEntry is null || ReferenceEquals(bodyEntry, target) || ReferenceEquals(bodyEntry, second))
            {
                return false;
            }

            var secondCondition = GetCondition(second);
            if (secondCondition is null)
            {
                return false;
            }

            var merge = FindMerge(bodyEntry, target);
            if (merge is null)
            {
                return false;
            }

            IfStmt ifStmt;
            if (ReferenceEquals(target, merge))
            {
                ifStmt = new IfStmt(new BinaryExpr("&&", Negate(firstCondition), Negate(secondCondition))) { Offset = block.StartOffset };
                EmitThenRegion(bodyEntry, merge, ifStmt.Then, loop);
            }
            else
            {
                if (!ReferenceEquals(FindMerge(target, merge), merge))
                {
                    return false;
                }

                ifStmt = new IfStmt(new BinaryExpr("||", firstCondition, secondCondition)) { Offset = block.StartOffset };
                EmitThenRegion(target, merge, ifStmt.Then, loop);
                EmitThenRegion(bodyEntry, merge, ifStmt.Else, loop);
            }

            second.Visited = true;
            emitted.Add(ifStmt);
            if (!merge.Visited)
            {
                emitted.AddRange(EmitBlock(merge, loop));
            }

            return true;
        }

        /// <summary>
        /// Follows a linear chain of sequential blocks to the merge block it reaches.
        /// <para>沿顺序块链走到其到达的汇合块。</para>
        /// </summary>
        /// <param name="start">Block to walk from. <para>起始块。</para></param>
        /// <param name="preferred">Block that ends the walk as soon as it is reached, or <see langword="null"/> to only follow the terminating goto. <para>一旦到达即结束遍历的块；为 <see langword="null"/> 时只跟随终止 goto。</para></param>
        /// <returns><paramref name="preferred"/> when the chain reaches it, the terminating goto target otherwise, or <see langword="null"/> for a return, throw, branch or a cycle. <para>链到达 <paramref name="preferred"/> 时返回它，否则返回终止 goto 目标；以 return、throw、分支或环结束时为 <see langword="null"/>。</para></returns>
        private static BasicBlock? FindMerge(BasicBlock start, BasicBlock? preferred)
        {
            var cur = start;
            var visited = new HashSet<BasicBlock>();
            while (cur is not null && visited.Add(cur))
            {
                if (preferred is not null && ReferenceEquals(cur, preferred))
                {
                    return preferred;
                }

                switch (cur.Kind)
                {
                    case BlockKind.UnconditionalGoto:
                        return cur.GotoTarget;
                    case BlockKind.Sequential:
                        cur = cur.Fallthrough;
                        continue;
                    default:
                        return null;
                }
            }

            return null;
        }

        /// <summary>
        /// Emits a statement sequence inside a loop body: handles back edges (latches), breaks (goto/condition → exit) and inner ifs.
        /// <para>在循环体内发射语句序列：处理回边（latch）、break（goto/条件 → 出口）与内部 if。</para>
        /// </summary>
        private void EmitLoopBody(BasicBlock start, BasicBlock? exit, BasicBlock loopHeader, List<JavaStmt> body)
        {
            if (!TryEnterRegion(start, body))
            {
                return;
            }

            try
            {
                var cur = start;
                var visited = new HashSet<BasicBlock>();
                var loop = new LoopContext { Header = loopHeader, Exit = exit };
                while (cur is not null && !ReferenceEquals(cur, exit) && !cur.Visited && visited.Add(cur))
                {
                    if (TryEmitTry(cur, loop, body))
                    {
                        return;
                    }

                    if (ReferenceEquals(cur.GotoTarget, loopHeader))
                    {
                        body.AddRange(Stmts(cur));
                        body.Add(new ContinueStmt { Offset = cur.StartOffset });
                        return;
                    }

                    if (ReferenceEquals(cur.GotoTarget, exit))
                    {
                        body.AddRange(Stmts(cur));
                        body.Add(new BreakStmt { Offset = cur.StartOffset });
                        return;
                    }

                    if (cur.Kind == BlockKind.Conditional && ReferenceEquals(cur.BranchTarget, exit))
                    {
                        body.AddRange(Stmts(cur));
                        if (GetCondition(cur) is { } cond)
                        {
                            var brk = new IfStmt(cond) { Offset = cur.StartOffset };
                            brk.Then.Add(new BreakStmt());
                            body.Add(brk);
                        }

                        cur = cur.Fallthrough;
                        continue;
                    }

                    if (cur.Kind == BlockKind.Conditional && ReferenceEquals(cur.BranchTarget, loopHeader))
                    {
                        body.AddRange(Stmts(cur));
                        if (GetCondition(cur) is { } continueCondition)
                        {
                            var continueStmt = new IfStmt(continueCondition) { Offset = cur.StartOffset };
                            continueStmt.Then.Add(new ContinueStmt());
                            body.Add(continueStmt);
                        }

                        cur = cur.Fallthrough;
                        continue;
                    }

                    if (cur.Kind == BlockKind.Conditional)
                    {
                        var nested = new List<JavaStmt>();
                        if (TryEmitIf(cur, new LoopContext { Header = loopHeader, Exit = exit }, nested))
                        {
                            body.AddRange(nested);
                        }
                        else
                        {
                            body.AddRange(Stmts(cur));
                            if (GetCondition(cur) is { } cond)
                            {
                                body.Add(new RawCommentStmt($"if ({cond}) goto {LabelOf(cur.BranchTarget)}") { Offset = cur.StartOffset });
                            }
                        }

                        cur = cur.Fallthrough;
                        continue;
                    }

                    if (cur.Kind == BlockKind.UnconditionalGoto)
                    {
                        body.AddRange(Stmts(cur));
                        if (!IsSuppressedGoto(cur))
                        {
                            body.Add(new GotoCommentStmt(LabelOf(cur.GotoTarget)) { Offset = cur.StartOffset });
                        }

                        return;
                    }

                    body.AddRange(Stmts(cur));
                    cur = cur.Fallthrough;
                }
            }
            finally
            {
                ExitRegion(start);
            }
        }

        /// <summary>
        /// Emits a then region: walks from the target block until the merge block (or a return/throw/goto).
        /// <para>发射 then 区域：从目标块走到 merge 块（或 return/throw/goto 结束）。</para>
        /// </summary>
        private void EmitThenRegion(BasicBlock target, BasicBlock? merge, List<JavaStmt> sink, LoopContext? loop)
        {
            if (!TryEnterRegion(target, sink))
            {
                return;
            }

            try
            {
                var cur = target;
                var visited = new HashSet<BasicBlock>();
                while (cur is not null && !ReferenceEquals(cur, merge) && !cur.Visited && visited.Add(cur))
                {
                    if (TryEmitTry(cur, loop, sink))
                    {
                        return;
                    }

                    switch (cur.Kind)
                    {
                        case BlockKind.Return:
                        case BlockKind.Throw:
                            sink.AddRange(Stmts(cur));
                            return;
                        case BlockKind.UnconditionalGoto:
                            sink.AddRange(Stmts(cur));
                            if (!ReferenceEquals(cur.GotoTarget, merge) && !IsSuppressedGoto(cur))
                            {
                                sink.Add(new GotoCommentStmt(LabelOf(cur.GotoTarget)) { Offset = cur.StartOffset });
                            }

                            return;
                        case BlockKind.Conditional:
                            var nested = new List<JavaStmt>();
                            if (TryEmitIf(cur, loop, nested))
                            {
                                sink.AddRange(nested);
                            }
                            else
                            {
                                sink.AddRange(Stmts(cur));
                                if (GetCondition(cur) is { } cond)
                                {
                                    sink.Add(new RawCommentStmt($"if ({cond}) goto {LabelOf(cur.BranchTarget)}") { Offset = cur.StartOffset });
                                }
                            }

                            cur = cur.Fallthrough;
                            continue;
                        case BlockKind.Switch:
                            if (!TryEmitSwitch(cur, loop, sink))
                            {
                                sink.AddRange(Stmts(cur));
                            }

                            cur = cur.Fallthrough;
                            continue;
                        default:
                            sink.AddRange(Stmts(cur));
                            cur = cur.Fallthrough;
                            continue;
                    }
                }
            }
            finally
            {
                ExitRegion(target);
            }
        }

        /// <summary>
        /// Registers a region entry for the duration of one <see cref="EmitThenRegion"/> or <see cref="EmitLoopBody"/> call.
        /// <para>在一次 <see cref="EmitThenRegion"/> 或 <see cref="EmitLoopBody"/> 调用期间登记区域入口。</para>
        /// </summary>
        /// <param name="entry">Block the region walk starts at. <para>区域遍历的起始块。</para></param>
        /// <param name="sink">Statement list receiving the deterministic truncation comment when the region is refused.
        /// <para>区域被拒绝时接收确定性截断注释的语句列表。</para></param>
        /// <returns><see langword="true"/> when the caller owns the region and must call <see cref="ExitRegion"/>; <see langword="false"/> when the region was refused because it is already in flight or exceeds <see cref="MaxRegionDepth"/>, in which case a <c>// decompiler:</c> comment has been added to <paramref name="sink"/>.
        /// <para>调用方拥有该区域且必须调用 <see cref="ExitRegion"/> 时为 <see langword="true"/>；区域因已在途或超出 <see cref="MaxRegionDepth"/> 而拒绝时为 <see langword="false"/>，此时已向 <paramref name="sink"/> 添加 <c>// decompiler:</c> 注释。</para></returns>
        private bool TryEnterRegion(BasicBlock entry, List<JavaStmt> sink)
        {
            if (_inFlight.Contains(entry) || _depth >= MaxRegionDepth)
            {
                sink.Add(new RawCommentStmt($"decompiler: control-flow recursion truncated at 0x{entry.StartOffset:X4}") { Offset = entry.StartOffset });
                return false;
            }

            _inFlight.Add(entry);
            _depth++;
            return true;
        }

        /// <summary>
        /// Releases a region entry registered by <see cref="TryEnterRegion"/>.
        /// <para>释放由 <see cref="TryEnterRegion"/> 登记的区域入口。</para>
        /// </summary>
        /// <param name="entry">Block passed to the matching <see cref="TryEnterRegion"/> call.
        /// <para>传给对应 <see cref="TryEnterRegion"/> 调用的块。</para></param>
        private void ExitRegion(BasicBlock entry)
        {
            _inFlight.Remove(entry);
            _depth--;
        }

        /// <summary>
        /// Emits a try statement when the block starts an exception region: the protected range becomes the try body and every handler arm becomes a catch or finally block.
        /// <para>当块是某个异常区域的起点时输出 try 语句：受保护区间成为 try 体，每个处理分支成为 catch 或 finally 块。</para>
        /// </summary>
        /// <param name="block">Block about to be emitted. <para>即将输出的块。</para></param>
        /// <param name="loop">Enclosing loop context, or <see langword="null"/>. <para>外层循环上下文；无则为 <see langword="null"/>。</para></param>
        /// <param name="sink">Statement list receiving the try statement and the statements after its end. <para>接收 try 语句及其结束后语句的列表。</para></param>
        /// <returns><see langword="true"/> when the block started a region and the statement was emitted; <see langword="false"/> when the block starts no region or the region was refused because it is already active or the nesting budget is exhausted, in which case a <c>// decompiler:</c> comment has been added and the caller emits the block normally.
        /// <para>块是区域起点且语句已输出时为 <see langword="true"/>；块不是任何区域的起点，或区域因已在处理中或嵌套预算耗尽而拒绝时为 <see langword="false"/>，此时已添加 <c>// decompiler:</c> 注释并由调用方按常规输出该块。</para></returns>
        private bool TryEmitTry(BasicBlock block, LoopContext? loop, List<JavaStmt> sink)
        {
            var region = FindRegionStartingAt(block);
            if (region is null)
            {
                return false;
            }

            if (_activeTryStarts.Contains(region.StartOffset))
            {
                return false;
            }

            if (_depth >= MaxRegionDepth)
            {
                sink.Add(new RawCommentStmt($"decompiler: try region truncated at 0x{region.StartOffset:X4}") { Offset = region.StartOffset });
                return false;
            }

            _activeTryStarts.Add(region.StartOffset);
            _depth++;
            try
            {
                var tryStmt = new TryStmt { Offset = region.StartOffset };
                var savedBoundary = _boundaryEnd;
                var savedSuppress = _suppressGotoTo;
                _boundaryEnd = region.EndOffset;
                _suppressGotoTo = region.EndBlock;
                try
                {
                    tryStmt.Body.AddRange(EmitBlock(block, loop));
                }
                finally
                {
                    _boundaryEnd = savedBoundary;
                    _suppressGotoTo = savedSuppress;
                }

                foreach (var arm in region.Handlers)
                {
                    var armBody = new List<JavaStmt>();
                    if (arm.TargetBlock is { } handlerBlock && !handlerBlock.Visited)
                    {
                        savedBoundary = _boundaryEnd;
                        savedSuppress = _suppressGotoTo;
                        _boundaryEnd = -1;
                        _suppressGotoTo = region.EndBlock;
                        try
                        {
                            armBody.AddRange(EmitBlock(handlerBlock, loop));
                        }
                        finally
                        {
                            _boundaryEnd = savedBoundary;
                            _suppressGotoTo = savedSuppress;
                        }
                    }

                    var name = HandlerNameOf(arm);
                    if (arm.IsCatchAll && IsRethrowOf(armBody, name))
                    {
                        tryStmt.HasFinally = true;
                        for (var i = 0; i < armBody.Count - 1; i++)
                        {
                            tryStmt.FinallyBody.Add(armBody[i]);
                        }

                        continue;
                    }

                    var catchStmt = new CatchStmt(CatchTypeOf(arm), name) { Offset = arm.TargetOffset };
                    catchStmt.Body.AddRange(armBody);
                    tryStmt.Catches.Add(catchStmt);
                }

                sink.Add(tryStmt);

                if (region.EndBlock is { } endBlock && !endBlock.Visited)
                {
                    sink.AddRange(EmitBlock(endBlock, loop));
                }

                return true;
            }
            finally
            {
                _depth--;
                _activeTryStarts.Remove(region.StartOffset);
            }
        }

        /// <summary>Finds the exception region whose protected range starts at the block.
        /// <para>查找受保护区间起始于该块的异常区域。</para></summary>
        /// <param name="block">Candidate region entry block. <para>候选区域入口块。</para></param>
        /// <returns>The first region in ascending start order whose <see cref="ExceptionRegion.StartBlock"/> is the block, or <see langword="null"/>.
        /// <para>按起始升序第一个 <see cref="ExceptionRegion.StartBlock"/> 为该块的区域；没有则为 <see langword="null"/>。</para></returns>
        private ExceptionRegion? FindRegionStartingAt(BasicBlock block)
        {
            foreach (var region in _cfg.ExceptionRegions)
            {
                if (ReferenceEquals(region.StartBlock, block))
                {
                    return region;
                }
            }

            return null;
        }

        /// <summary>Returns the catch parameter name assigned to a handler arm.
        /// <para>返回分配给处理分支的 catch 参数名。</para></summary>
        /// <param name="arm">Handler arm whose target offset selects the shared name. <para>按其目标偏移选择共享名称的处理分支。</para></param>
        /// <returns>The shared <c>eN</c> name, or a hexadecimal fallback for an arm the register analysis could not name.
        /// <para>共享的 <c>eN</c> 名称；寄存器分析无法命名的分支返回十六进制回退名。</para></returns>
        private string HandlerNameOf(ExceptionHandlerArm arm)
            => _handlerNames.TryGetValue(arm.TargetOffset, out var name) ? name : $"e{arm.TargetOffset:X4}";

        /// <summary>Formats the catch type of a handler arm for the rendered signature.
        /// <para>为渲染签名格式化处理分支的捕获类型。</para></summary>
        /// <param name="arm">Handler arm to format. <para>待格式化的处理分支。</para></param>
        /// <returns>The readable class name of a typed arm, or <c>java.lang.Throwable</c> for the catch-all arm.
        /// <para>带类型分支的可读类名；捕获所有异常的分支返回 <c>java.lang.Throwable</c>。</para></returns>
        private static string CatchTypeOf(ExceptionHandlerArm arm)
            => arm.TypeDescriptor is null ? "java.lang.Throwable" : DexFile.FormatDescriptor(arm.TypeDescriptor);

        /// <summary>Detects a catch-all arm whose body only rethrows the caught exception, which renders as a clean-up block.
        /// <para>检测仅重新抛出所捕获异常的捕获所有分支，该形态渲染为清理块。</para></summary>
        /// <param name="body">Statements emitted for the arm. <para>为该分支输出的语句。</para></param>
        /// <param name="name">Parameter name bound to the caught exception. <para>绑定被捕获异常的参数名。</para></param>
        /// <returns><see langword="true"/> when the last statement throws exactly that parameter. <para>最后一条语句恰好抛出该参数时为 <see langword="true"/>。</para></returns>
        private static bool IsRethrowOf(List<JavaStmt> body, string name)
            => body.Count > 0 && body[^1] is ThrowStmt { Value: LocalExpr local } && local.Name == name;

        /// <summary>Whether a goto's target is currently swallowed by an enclosing try or catch block.
        /// <para>判断某个 goto 的目标是否正被外层 try 或 catch 块吸收。</para></summary>
        /// <param name="block">Goto block to test. <para>待判定的 goto 块。</para></param>
        /// <returns><see langword="true"/> when the target equals the currently swallowed block. <para>目标等于当前被吸收的块时为 <see langword="true"/>。</para></returns>
        private bool IsSuppressedGoto(BasicBlock block)
            => _suppressGotoTo is not null && ReferenceEquals(block.GotoTarget, _suppressGotoTo);

        /// <summary>
        /// Tries a switch: emits a switch statement when all cases converge on one exit, otherwise degrades to an if-else chain.
        /// <para>尝试 switch：全部 case 汇聚到同一出口时输出 switch 语句，否则退化为 if-else 链。</para>
        /// </summary>
        private bool TryEmitSwitch(BasicBlock block, LoopContext? loop, List<JavaStmt> emitted)
        {
            if (!TryGetSwitchKeys(block, out var keys) || keys.Count != block.SwitchTargets.Count)
            {
                return false;
            }

            var targets = block.SwitchTargets;
            var caseTargetSet = new HashSet<BasicBlock>(targets);

            var commonExit = (BasicBlock?)null;
            var structured = true;
            foreach (var target in targets)
            {
                var exit = ProbeCaseExit(target, caseTargetSet);
                if (exit is null)
                {
                    structured = false;
                    break;
                }

                commonExit ??= exit;
                if (!ReferenceEquals(commonExit, exit))
                {
                    structured = false;
                    break;
                }
            }

            var switchValue = block.SwitchTargets.Count > 0 || keys.Count > 0 ? SwitchValueOf(block) : null;
            if (switchValue is null)
            {
                emitted.AddRange(Stmts(block));
                return false;
            }

            if (structured && commonExit is not null && block.Fallthrough is not null)
            {
                emitted.Add(EmitStructuredSwitch(block, switchValue, keys, targets, caseTargetSet, commonExit, loop));
                if (!commonExit.Visited)
                {
                    emitted.AddRange(EmitBlock(commonExit, loop));
                }

                return true;
            }

            IfStmt? chainRoot = null;
            for (var i = keys.Count - 1; i >= 0; i--)
            {
                var caseBody = new List<JavaStmt>();
                EmitThenRegion(targets[i], commonExit, caseBody, loop);
                var link = new IfStmt(new BinaryExpr("==", switchValue, new LiteralExpr(keys[i]))) { Offset = block.StartOffset };
                link.Then.AddRange(caseBody);
                if (chainRoot is not null)
                {
                    link.Else.Add(chainRoot);
                }

                chainRoot = link;
            }

            if (chainRoot is not null)
            {
                emitted.Add(chainRoot);
            }

            if (block.Fallthrough is not null && !block.Fallthrough.Visited)
            {
                emitted.AddRange(EmitBlock(block.Fallthrough, loop));
            }

            return true;
        }

        /// <summary>
        /// Builds the structured switch arms: keys sharing one target share one body, a case body that runs into the next case target falls through without a generated break, and the switch fallthrough block becomes the default arm.
        /// <para>构建结构化的 switch 分支：指向同一目标的键共享同一语句体，落入下一个 case 目标的语句体省略自动 break，switch 的直落块成为 default 分支。</para>
        /// </summary>
        /// <param name="block">Switch terminator block. <para>switch 终止块。</para></param>
        /// <param name="switchValue">Selector expression of the switch. <para>switch 的选择子表达式。</para></param>
        /// <param name="keys">Case keys in payload order. <para>按载荷顺序排列的 case 键。</para></param>
        /// <param name="targets">Case targets in payload order, parallel to <paramref name="keys"/>. <para>与 <paramref name="keys"/> 平行的 case 目标。</para></param>
        /// <param name="caseTargetSet">Every case target, used to detect a body that runs into the next case. <para>全部 case 目标，用于检测语句体落入下一个 case 的情形。</para></param>
        /// <param name="commonExit">Block every case converges on. <para>全部 case 汇聚到的块。</para></param>
        /// <param name="loop">Enclosing loop context, or <see langword="null"/>. <para>外层循环上下文；无则为 <see langword="null"/>。</para></param>
        /// <returns>The switch statement with its arms and default body filled. <para>已填充分支与 default 体的 switch 语句。</para></returns>
        private SwitchStmt EmitStructuredSwitch(BasicBlock block, JavaExpr switchValue, List<long> keys, List<BasicBlock> targets, HashSet<BasicBlock> caseTargetSet, BasicBlock commonExit, LoopContext? loop)
        {
            var switchStmt = new SwitchStmt(switchValue) { Offset = block.StartOffset };
            var labelsByTarget = new Dictionary<BasicBlock, List<long>>();
            var orderedTargets = new List<BasicBlock>();
            for (var i = 0; i < keys.Count && i < targets.Count; i++)
            {
                var target = targets[i];
                if (!labelsByTarget.TryGetValue(target, out var labels))
                {
                    labels = [];
                    labelsByTarget[target] = labels;
                    orderedTargets.Add(target);
                }

                labels.Add(keys[i]);
            }

            orderedTargets.Sort((left, right) => left.StartOffset.CompareTo(right.StartOffset));
            for (var i = 0; i < orderedTargets.Count; i++)
            {
                var target = orderedTargets[i];
                var boundary = FindCaseBoundary(target, caseTargetSet, commonExit);
                var fallsThrough = boundary is not null
                    && i + 1 < orderedTargets.Count
                    && ReferenceEquals(boundary, orderedTargets[i + 1]);
                var caseBody = new List<JavaStmt>();
                EmitThenRegion(target, fallsThrough ? boundary : commonExit, caseBody, loop);
                var labels = labelsByTarget[target];
                if (caseBody.Count == 0 && fallsThrough)
                {
                    labelsByTarget[orderedTargets[i + 1]].InsertRange(0, labels);
                    continue;
                }

                var arm = new SwitchCase { FallsThrough = fallsThrough };
                arm.Labels.AddRange(labels);
                arm.Body.AddRange(caseBody);
                switchStmt.Cases.Add(arm);
            }

            var defaultTarget = block.Fallthrough;
            if (defaultTarget is not null
                && !ReferenceEquals(defaultTarget, commonExit)
                && !caseTargetSet.Contains(defaultTarget))
            {
                EmitThenRegion(defaultTarget, commonExit, switchStmt.DefaultBody, loop);
            }

            return switchStmt;
        }

        /// <summary>
        /// Finds the next case target a case body runs into, or <see langword="null"/> when the body ends with a terminator instead.
        /// <para>查找 case 体顺序落入的下一个 case 目标；语句体以终止指令结束时返回 <see langword="null"/>。</para>
        /// </summary>
        /// <param name="start">Case target to walk from. <para>起始 case 目标。</para></param>
        /// <param name="caseTargetSet">Every case target of the switch. <para>该 switch 的全部 case 目标。</para></param>
        /// <param name="exit">Common exit that ends the walk. <para>结束遍历的公共出口。</para></param>
        /// <returns>The next case target reached by sequential fallthrough, or <see langword="null"/>. <para>顺序直落到达的下一个 case 目标；没有则为 <see langword="null"/>。</para></returns>
        private static BasicBlock? FindCaseBoundary(BasicBlock start, HashSet<BasicBlock> caseTargetSet, BasicBlock exit)
        {
            var cur = start;
            var visited = new HashSet<BasicBlock>();
            while (cur is not null && !ReferenceEquals(cur, exit) && visited.Add(cur))
            {
                if (!ReferenceEquals(cur, start) && caseTargetSet.Contains(cur))
                {
                    return cur;
                }

                if (cur.Kind != BlockKind.Sequential)
                {
                    return null;
                }

                cur = cur.Fallthrough;
            }

            return null;
        }

        /// <summary>
        /// Probes a case's exit block: returns the block when the whole case body converges on one goto target, otherwise null.
        /// <para>探测单个 case 的出口块：case 体全部以 goto 汇到同一块时返回该块，否则 null。</para>
        /// </summary>
        private BasicBlock? ProbeCaseExit(BasicBlock start, HashSet<BasicBlock> caseTargetSet)
        {
            var cur = start;
            var visited = new HashSet<BasicBlock>();
            while (cur is not null && !cur.Visited && visited.Add(cur))
            {
                switch (cur.Kind)
                {
                    case BlockKind.UnconditionalGoto:
                        return cur.GotoTarget;
                    case BlockKind.Return:
                    case BlockKind.Throw:
                        return cur;
                    case BlockKind.Sequential:
                        cur = cur.Fallthrough;
                        continue;
                    default:
                        return null;
                }
            }

            return null;
        }

        /// <summary>
        /// Extracts the switch key sequence (packed expands first_key; sparse reads the key table).
        /// <para>提取 switch 的键序列（packed 由 first_key 展开，sparse 直接取键表）。</para>
        /// </summary>
        private bool TryGetSwitchKeys(BasicBlock block, out List<long> keys)
        {
            keys = [];
            if (block.Instructions.Count == 0) return false;

            var switchInsn = block.Instructions[^1];
            foreach (var operand in switchInsn.Operands)
            {
                if (operand is not BranchTargetOperand payloadRef) continue;
                if (!_itemsByOffset.TryGetValue(payloadRef.Offset, out var payloadItem)) continue;

                foreach (var payloadOperand in payloadItem.Insn.Operands)
                {
                    if (payloadOperand is not PayloadOperand p) continue;
                    if (switchInsn.Mnemonic == "packed-switch" && p.Kind == "packed-switch")
                    {
                        for (var i = 0; i < p.Values.Length; i++)
                        {
                            keys.Add(p.FirstKey + i);
                        }

                        return true;
                    }

                    if (switchInsn.Mnemonic == "sparse-switch" && p.Kind == "sparse-switch")
                    {
                        foreach (var key in p.Values)
                        {
                            keys.Add(key);
                        }

                        return true;
                    }
                }
            }

            return false;
        }

        private JavaExpr? SwitchValueOf(BasicBlock block)
        {
            if (block.Instructions.Count == 0) return null;
            var item = _itemsByOffset.GetValueOrDefault(block.Instructions[^1].Offset);
            return item?.SwitchValue;
        }

        private JavaExpr? GetCondition(BasicBlock block)
        {
            if (block.Instructions.Count == 0) return null;
            var item = _itemsByOffset.GetValueOrDefault(block.Instructions[^1].Offset);
            return item?.IfCondition;
        }

        /// <summary>
        /// All non-null statements of a block (in instruction order).
        /// <para>块内全部非空语句（按指令顺序）。</para>
        /// </summary>
        private List<JavaStmt> Stmts(BasicBlock block)
        {
            var stmts = new List<JavaStmt>(block.Instructions.Count);
            foreach (var insn in block.Instructions)
            {
                if (_itemsByOffset.TryGetValue(insn.Offset, out var item) && item.Stmt is not null)
                {
                    stmts.Add(item.Stmt);
                }
            }

            return stmts;
        }

        /// <summary>
        /// Detects whether the fallthrough region contains a back-edge goto to header.
        /// <para>检测 fallthrough 区域是否存在回边 goto 到 header。</para>
        /// </summary>
        private static bool RegionBackEdgesTo(BasicBlock start, BasicBlock header)
        {
            var cur = start;
            var visited = new HashSet<BasicBlock>();
            while (cur is not null && visited.Add(cur))
            {
                if (ReferenceEquals(cur.GotoTarget, header)) return true;
                cur = cur.Kind == BlockKind.Sequential || cur.Kind == BlockKind.Conditional ? cur.Fallthrough : null;
            }

            return false;
        }

        private static bool TargetJoins(BasicBlock target, BasicBlock fallthrough)
            => (target.Kind == BlockKind.UnconditionalGoto && ReferenceEquals(target.GotoTarget, fallthrough))
               || (target.Kind == BlockKind.Sequential && ReferenceEquals(target.Fallthrough, fallthrough));

        private static bool IsLoopBackTarget(BasicBlock target, LoopContext? loop)
            => loop is not null && ReferenceEquals(target, loop.Header);

        private static string LabelOf(BasicBlock? block) => block is null ? ":?" : $":label_{block.StartOffset:X4}";

        private static JavaExpr Negate(JavaExpr? cond)
        {
            if (cond is BinaryExpr binary)
            {
                return binary.Op switch
                {
                    "&&" => new BinaryExpr("||", Negate(binary.Left), Negate(binary.Right)),
                    "||" => new BinaryExpr("&&", Negate(binary.Left), Negate(binary.Right)),
                    _ => new BinaryExpr(Swap(binary.Op), binary.Left, binary.Right)
                };
            }

            if (cond is UnaryExpr { Op: "!" } negation)
            {
                return negation.Inner;
            }

            return new UnaryExpr("!", cond ?? new UnknownExpr("?"));
        }

        private static string Swap(string op) => op switch
        {
            "==" => "!=",
            "!=" => "==",
            "<" => ">=",
            "<=" => ">",
            ">" => "<=",
            ">=" => "<",
            _ => op
        };
    }
}