using System.Globalization;

namespace UotanStudio.Firmware.Formats.Dex.Decompile;

/// <summary>
/// One arm of a try range's encoded catch handler: a typed catch arm or the catch-all arm.
/// <para>try 区间编码捕获处理程序中的一个分支：带类型的捕获分支或捕获所有异常的分支。</para>
/// </summary>
/// <param name="TypeDescriptor">Exception class descriptor as stored in <c>type_ids</c>, or <see langword="null"/> for the catch-all arm.
/// <para>存储在 <c>type_ids</c> 中的异常类描述符；捕获所有异常的分支为 <see langword="null"/>。</para></param>
/// <param name="TargetOffset">First byte of the handler bytecode, relative to the method's first instruction.
/// <para>处理代码首字节相对方法首条指令的偏移。</para></param>
/// <param name="IsCatchAll">Whether this arm catches every exception not matched by the preceding typed arms.
/// <para>该分支是否捕获前面带类型分支未匹配的所有异常。</para></param>
internal sealed record ExceptionHandlerArm(string? TypeDescriptor, int TargetOffset, bool IsCatchAll)
{
    /// <summary>Basic block the handler bytecode starts at, assigned after the graph is partitioned.
    /// <para>处理代码起始的基本块，在图切分完成后赋值。</para></summary>
    /// <value>The block whose <see cref="BasicBlock.StartOffset"/> equals <see cref="TargetOffset"/>; <see langword="null"/> until the graph is built.
    /// <para><see cref="BasicBlock.StartOffset"/> 等于 <see cref="TargetOffset"/> 的块；建图完成前为 <see langword="null"/>。</para></value>
    public BasicBlock? TargetBlock { get; internal set; }
}

/// <summary>
/// One resolved <c>try_item</c>: the protected instruction range in byte offsets and the arms of its handler set.
/// <para>一条已解析的 <c>try_item</c>：以字节偏移表示的受保护指令区间，以及其处理程序集合的各个分支。</para>
/// </summary>
internal sealed class ExceptionRegion
{
    /// <summary>Creates a region from resolved byte offsets and handler arms in file order.
    /// <para>按字节偏移与文件顺序的处理分支创建区域。</para></summary>
    /// <param name="startOffset">Inclusive start of the protected range in bytes, counted from the method's first instruction.
    /// <para>受保护区间的含首字节偏移，相对方法首条指令计算。</para></param>
    /// <param name="endOffset">Exclusive end of the protected range in bytes; never below <paramref name="startOffset"/>.
    /// <para>受保护区间的排他末字节偏移；不小于 <paramref name="startOffset"/>。</para></param>
    /// <param name="handlers">Handler arms in stored order: typed arms first, then the catch-all arm when present.
    /// <para>按存储顺序排列的处理分支：带类型分支在前，存在捕获所有异常的分支时排在其后。</para></param>
    public ExceptionRegion(int startOffset, int endOffset, IReadOnlyList<ExceptionHandlerArm> handlers)
    {
        StartOffset = startOffset;
        EndOffset = endOffset;
        Handlers = handlers;
        foreach (var arm in handlers)
        {
            if (!arm.IsCatchAll)
            {
                continue;
            }

            HasCatchAll = true;
            CatchAllTargetOffset = arm.TargetOffset;
        }
    }

    /// <summary>Inclusive start of the protected range in bytes.
    /// <para>受保护区间的含首字节偏移。</para></summary>
    public int StartOffset { get; }

    /// <summary>Exclusive end of the protected range in bytes.
    /// <para>受保护区间的排他末字节偏移。</para></summary>
    public int EndOffset { get; }

    /// <summary>Handler arms in stored order: typed arms first, catch-all arm last.
    /// <para>按存储顺序排列的处理分支：带类型分支在前，捕获所有异常的分支在最后。</para></summary>
    public IReadOnlyList<ExceptionHandlerArm> Handlers { get; }

    /// <summary>Whether the handler set carries a catch-all arm.
    /// <para>处理程序集合是否带有捕获所有异常的分支。</para></summary>
    public bool HasCatchAll { get; }

    /// <summary>Handler bytecode start of the catch-all arm in bytes, or <c>-1</c> when there is none.
    /// <para>捕获所有异常分支的处理代码首字节偏移；不存在时为 <c>-1</c>。</para></summary>
    public int CatchAllTargetOffset { get; } = -1;

    /// <summary>Basic block the protected range starts at, assigned after the graph is partitioned.
    /// <para>受保护区间起始的基本块，在图切分完成后赋值。</para></summary>
    /// <value>The block whose <see cref="BasicBlock.StartOffset"/> equals <see cref="StartOffset"/>; <see langword="null"/> until the graph is built.
    /// <para><see cref="BasicBlock.StartOffset"/> 等于 <see cref="StartOffset"/> 的块；建图完成前为 <see langword="null"/>。</para></value>
    public BasicBlock? StartBlock { get; internal set; }

    /// <summary>Basic block the protected range ends at, assigned after the graph is partitioned.
    /// <para>受保护区间结束处的基本块，在图切分完成后赋值。</para></summary>
    /// <value>The block whose <see cref="BasicBlock.StartOffset"/> equals <see cref="EndOffset"/>; <see langword="null"/> when the range ends with the instruction stream or ends inside a block.
    /// <para><see cref="BasicBlock.StartOffset"/> 等于 <see cref="EndOffset"/> 的块；区间以指令流末尾结束或结束在块内部时为 <see langword="null"/>。</para></value>
    public BasicBlock? EndBlock { get; internal set; }
}

/// <summary>
/// Assigns the catch parameter names shared by the register analysis and the structured output.
/// <para>分配寄存器分析与结构化输出共用的 catch 参数名。</para>
/// </summary>
internal static class ExceptionHandlerNames
{
    /// <summary>Maps every unique handler target offset to a deterministic parameter name.
    /// <para>把每个唯一的处理程序目标偏移映射到确定性的参数名。</para></summary>
    /// <param name="regions">Resolved regions in the order produced by <see cref="CfgBuilder"/>.
    /// <para><see cref="CfgBuilder"/> 产出的、已排序的异常区域。</para></param>
    /// <returns>Target-offset to name map; the first arm reached in region order keeps the lowest name, and arms sharing one handler target share that name.
    /// <para>目标偏移到名称的映射；按区域顺序最先遇到的分支取得最小名称，共享同一处理目标的分支共用该名称。</para></returns>
    public static Dictionary<int, string> Build(IReadOnlyList<ExceptionRegion> regions)
    {
        var names = new Dictionary<int, string>();
        foreach (var region in regions)
        {
            foreach (var arm in region.Handlers)
            {
                if (names.ContainsKey(arm.TargetOffset))
                {
                    continue;
                }

                names[arm.TargetOffset] = "e" + names.Count.ToString(CultureInfo.InvariantCulture);
            }
        }

        return names;
    }
}