namespace UotanStudio.Firmware.Formats.Dex.Models;

internal sealed record LiteralOperand(long Value);

internal sealed record TypeRefOperand(string Descriptor);

internal sealed record FieldRefOperand(string OwnerClass, string Name, string Type);

internal sealed record MethodRefOperand(string OwnerClass, string Name, string ReturnType, string[] Parameters);

internal sealed record ProtoRefOperand(string ReturnType, string[] Parameters);

internal sealed record MethodHandleRefOperand(int Index);

internal sealed record CallSiteRefOperand(int Index);

internal sealed record BranchTargetOperand(int Offset);

internal sealed record PayloadOperand(string Kind, long FirstKey, int[] Values)
{
    /// <summary>Gets the array element count independently of code-unit padding.
    /// <para>获取独立于代码单元填充的数组元素数量。</para></summary>
    /// <value>The array payload's unsigned count, or null for non-array payloads.
    /// <para>数组负载中的无符号数量，非数组负载为 null。</para></value>
    public uint? ElementCount { get; init; }
}

/// <summary>
/// One decoded Dalvik instruction, including the pseudo entries the decoder produces for payloads and for
/// malformed opcodes.
/// <para>一条已解码的 Dalvik 指令，同时包含解码器为有效负载和异常操作码生成的伪条目。</para>
/// </summary>
public sealed class Instruction
{
    /// <summary>
    /// Position of the instruction inside its method body.
    /// <para>该指令在其方法体内的位置。</para></summary>
    /// <value>Byte offset from the first code unit, equal to the code-unit index multiplied by <c>2</c>. Branch
    /// targets are stored in the same unit and can be compared directly; try and handler addresses are code units
    /// that consumers double first. <para>相对首个代码单元的字节偏移，等于代码单元下标乘以 <c>2</c>。跳转目标以同一单位保存，
    /// 可直接比对；try 与处理程序地址以代码单元计，使用方需先乘以二换算。</para></value>
    public int Offset { get; init; }

    /// <summary>
    /// Opcode byte of the instruction.
    /// <para>指令的操作码字节。</para></summary>
    /// <value>The low byte of the first little-endian code unit; <c>0</c> for a payload pseudo entry, which is identified by
    /// <see cref="Mnemonic"/> instead. <para>首个小端代码单元的低字节；有效负载伪条目为 <c>0</c>，其身份由 <see cref="Mnemonic"/> 标识。</para></value>
    public byte OpCode { get; init; }

    /// <summary>
    /// Name the disassembly and decompilation print for this instruction.
    /// <para>反汇编与反编译为该指令输出的名称。</para></summary>
    /// <value>The opcode table mnemonic; <c>truncated-</c> plus the mnemonic when the stream ends before the
    /// format is complete; <c>unknown-0xNN</c> for an opcode with no table entry; a <c>-payload</c> suffixed
    /// name for a payload pseudo entry. Empty when the caller built the entry without one.
    /// <para>取自操作码表的助记符；流尾不足以读完该格式时为 <c>truncated-</c> 加上助记符；无表项的操作码为
    /// <c>unknown-0xNN</c>；有效负载伪条目为带 <c>-payload</c> 后缀的名称；调用方未提供时为空字符串。</para></value>
    public string Mnemonic { get; init; } = string.Empty;

    /// <summary>
    /// Operand list of the instruction in the order the smali writer prints it.
    /// <para>按 smali 输出顺序排列的操作数列表。</para></summary>
    /// <value>Register operands are boxed <see cref="int"/> values; the vector-register formats put their register
    /// numbers in a list in the first slot, which the smali writer reads back as an
    /// <see cref="IReadOnlyList{T}"/> of <see cref="int"/> and renders as <c>{v0, v1}</c>; constants, references and
    /// targets use the operand records of this namespace. An unresolvable field, method or proto reference stays a
    /// bare index, and a <see langword="null"/> slot is printed as <c>&lt;null&gt;</c>. Empty for <c>nop</c>-style
    /// formats and for truncated entries.
    /// <para>寄存器操作数是装箱的 <see cref="int"/>；向量寄存器格式把寄存器编号列表放在首位，smali 输出端把它读回为
    /// <see cref="int"/> 的 <see cref="IReadOnlyList{T}"/> 并渲染为 <c>{v0, v1}</c>；常量、引用与跳转目标使用本命名空间的
    /// 记录操作数。无法解析的字段、方法或 proto 引用保留为裸索引，<see langword="null"/> 槽位打印为 <c>&lt;null&gt;</c>。
    /// <c>nop</c> 类格式与被截断的条目为空列表。</para></value>
    public IReadOnlyList<object?> Operands { get; init; } = [];

    /// <summary>
    /// Width of the decoded entry.
    /// <para>已解码条目的宽度。</para></summary>
    /// <value>Length in 16-bit code units, so the byte width is twice the value; a payload entry spans its
    /// header plus data, and a truncated entry reports only the units still present in the stream.
    /// <para>以 16 位代码单元计的长度，字节宽度为其两倍；有效负载条目跨越其头部与数据，
    /// 被截断的条目仅报告流中仍存在单元数。</para></value>
    public int Size { get; init; }
}