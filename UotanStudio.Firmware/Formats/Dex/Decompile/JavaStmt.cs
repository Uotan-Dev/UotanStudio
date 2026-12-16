using System.Text;

namespace UotanStudio.Firmware.Formats.Dex.Decompile;

/// <summary>
/// Base class for every statement node in the decompiled Java tree; subclasses render one statement via <see cref="WriteTo"/>.
/// <para>反编译 Java 语法树中所有语句节点的基类；子类通过 <see cref="WriteTo"/> 渲染一条语句。</para>
/// </summary>
internal abstract class JavaStmt
{
    /// <summary>
    /// Bytecode address this statement was produced from, used to correlate output with the original method.
    /// <para>该语句对应的字节码地址，用于将输出与原方法关联。</para>
    /// </summary>
    /// <value>Zero-based offset into the method bytecode; <c>-1</c> when no source offset is mapped.
    /// <para>方法字节码中从零开始的偏移；未映射来源偏移时为 <c>-1</c>。</para></value>
    public int Offset { get; set; } = -1;

    /// <summary>
    /// Writes the statement into the builder at the given indentation level.
    /// <para>按指定缩进层级写入字符串构建器。</para>
    /// </summary>
    /// <param name="sb">
    /// Builder the rendered Java text is appended to. The statement is written without a trailing newline; the caller appends line breaks between statements.
    /// <para>承接渲染后 Java 文本的构建器。写入的语句不带结尾换行，由调用方在语句之间追加换行。</para>
    /// </param>
    /// <param name="indent">Indentation level counted in four-space blocks. <para>以四个空格为一级的缩进层级。</para></param>
    /// <param name="options">Decompiler formatting options forwarded unchanged to nested statements. <para>反编译格式化选项，原样传递给嵌套语句。</para></param>
    public abstract void WriteTo(StringBuilder sb, int indent, DecompileOptions options);

    /// <summary>
    /// Writes indentation whitespace.
    /// <para>写入缩进空白。</para>
    /// </summary>
    protected static void WriteIndent(StringBuilder sb, int indent)
    {
        for (var i = 0; i < indent; i++) sb.Append("    ");
    }

    /// <summary>
    /// Writes a condition expression: binary expressions omit their outer parentheses (conditional contexts such as if/while provide the parentheses themselves).
    /// <para>写入条件表达式：二元表达式省略最外层括号（if/while 等条件上下文自带括号）。</para>
    /// </summary>
    protected static void WriteCondition(StringBuilder sb, JavaExpr cond)
    {
        if (cond is BinaryExpr binary)
        {
            binary.Left.WriteTo(sb);
            sb.Append(' ').Append(binary.Op).Append(' ');
            binary.Right.WriteTo(sb);
        }
        else
        {
            cond.WriteTo(sb);
        }
    }
}

/// <summary>
/// Simple assignment statement rendered as <c>Target = Value;</c>.
/// <para>简单赋值语句，渲染为 <c>Target = Value;</c>。</para>
/// </summary>
internal sealed class AssignStmt : JavaStmt
{
    /// <summary>
    /// Assignment target expression written left of the <c>=</c> operator.
    /// <para>写入 <c>=</c> 运算符左侧的赋值目标表达式。</para>
    /// </summary>
    /// <value>Always the expression supplied at construction time.
    /// <para>始终为构造时传入的表达式。</para></value>
    public JavaExpr Target { get; }

    /// <summary>
    /// Assigned expression written right of the <c>=</c> operator.
    /// <para>写入 <c>=</c> 运算符右侧的被赋值表达式。</para>
    /// </summary>
    /// <value>Always the expression supplied at construction time.
    /// <para>始终为构造时传入的表达式。</para></value>
    public JavaExpr Value { get; }

    /// <summary>
    /// Creates an assignment statement.
    /// <para>创建赋值语句。</para>
    /// </summary>
    /// <param name="target">Assignment target expression. <para>赋值目标表达式。</para></param>
    /// <param name="value">Assigned expression. <para>被赋值的表达式。</para></param>
    public AssignStmt(JavaExpr target, JavaExpr value)
    {
        Target = target;
        Value = value;
    }

    /// <summary>
    /// Writes the Java representation to the output.
    /// <para>向输出写入 Java 表示。</para>
    /// </summary>
    /// <param name="sb">Builder appended to with the indented <c>Target = Value;</c> text and no trailing newline. <para>承接缩进的 <c>Target = Value;</c> 文本且不追加结尾换行的构建器。</para></param>
    /// <param name="indent">Indentation level counted in four-space blocks. <para>以四个空格为一级的缩进层级。</para></param>
    /// <param name="options">Formatting options this override does not read; the target and value render through their own expression writers. <para>本重写不读取的格式化选项；目标与被赋值表达式由各自的表达式渲染器写出。</para></param>
    public override void WriteTo(StringBuilder sb, int indent, DecompileOptions options)
    {
        WriteIndent(sb, indent);
        Target.WriteTo(sb);
        sb.Append(" = ");
        Value.WriteTo(sb);
        sb.Append(';');
    }
}

/// <summary>
/// Typed local variable declaration that initializes a decompiled temporary from an expression, rendered
/// as <c>Type name = Value;</c>.
/// <para>用表达式初始化反编译临时变量的带类型局部变量声明，渲染为 <c>Type name = Value;</c>。</para>
/// </summary>
internal sealed class DeclStmt : JavaStmt
{
    /// <summary>
    /// Declared type written before the variable name.
    /// <para>写在变量名之前的声明类型。</para>
    /// </summary>
    /// <value>Readable Java type name supplied by the caller; it is written verbatim without validation.
    /// <para>由调用方提供的可读 Java 类型名；原样写出且不做校验。</para></value>
    public string Type { get; }

    /// <summary>
    /// Name of the declared variable, usually the register name of the move-result destination.
    /// <para>被声明变量的名称，通常是 move-result 目标寄存器的名称。</para>
    /// </summary>
    /// <value>Written verbatim after <see cref="Type"/>; it is not escaped or sanitized.
    /// <para>原样写在 <see cref="Type"/> 之后；不做转义或清洗。</para></value>
    public string Name { get; }

    /// <summary>
    /// Initializer expression assigned to the declared variable.
    /// <para>赋给被声明变量的初始化表达式。</para>
    /// </summary>
    /// <value>Rendered through its own <see cref="JavaExpr.WriteTo"/>; never <see langword="null"/>.
    /// <para>通过自身的 <see cref="JavaExpr.WriteTo"/> 渲染；从不为 <see langword="null"/>。</para></value>
    public JavaExpr Value { get; }

    /// <summary>
    /// Creates a typed local variable declaration.
    /// <para>创建带类型的局部变量声明。</para>
    /// </summary>
    /// <param name="type">Declared type of the variable. <para>变量的声明类型。</para></param>
    /// <param name="name">Variable name. <para>变量名。</para></param>
    /// <param name="value">Initializer expression. <para>初始化表达式。</para></param>
    public DeclStmt(string type, string name, JavaExpr value)
    {
        Type = type;
        Name = name;
        Value = value;
    }

    /// <summary>
    /// Writes the Java representation to the output.
    /// <para>向输出写入 Java 表示。</para>
    /// </summary>
    /// <param name="sb">Builder appended to with the indented <c>Type name = Value;</c> text and no trailing newline. <para>承接缩进的 <c>Type name = Value;</c> 文本且不追加结尾换行的构建器。</para></param>
    /// <param name="indent">Indentation level counted in four-space blocks. <para>以四个空格为一级的缩进层级。</para></param>
    /// <param name="options">Formatting options this override does not read; the initializer renders through its own expression writer. <para>本重写不读取的格式化选项；初始化表达式由其自身的渲染器写出。</para></param>
    public override void WriteTo(StringBuilder sb, int indent, DecompileOptions options)
    {
        WriteIndent(sb, indent);
        sb.Append(Type).Append(' ').Append(Name).Append(" = ");
        Value.WriteTo(sb);
        sb.Append(';');
    }
}

/// <summary>
/// Expression statement rendering a bare expression followed by a semicolon, typically a call.
/// <para>表达式语句，将一个独立表达式与分号一起渲染，通常为方法调用。</para>
/// </summary>
internal sealed class ExprStmt : JavaStmt
{
    /// <summary>
    /// Expression written as the statement body.
    /// <para>作为语句体写入的表达式。</para>
    /// </summary>
    /// <value>Always the expression supplied at construction time.
    /// <para>始终为构造时传入的表达式。</para></value>
    public JavaExpr Expr { get; }

    /// <summary>
    /// Creates an expression statement.
    /// <para>创建表达式语句。</para>
    /// </summary>
    /// <param name="expr">Expression to render followed by <c>;</c>. <para>渲染后接 <c>;</c> 的表达式。</para></param>
    public ExprStmt(JavaExpr expr) => Expr = expr;

    /// <summary>
    /// Writes the Java representation to the output.
    /// <para>向输出写入 Java 表示。</para>
    /// </summary>
    /// <param name="sb">Builder appended to with the indented expression and its trailing <c>;</c>, and no final newline. <para>承接缩进后的表达式与结尾 <c>;</c> 的构建器，不追加结尾换行。</para></param>
    /// <param name="indent">Indentation level counted in four-space blocks. <para>以四个空格为一级的缩进层级。</para></param>
    /// <param name="options">Formatting options this override does not read; the expression renders through its own writer. <para>本重写不读取的格式化选项；表达式由其自身的渲染器写出。</para></param>
    public override void WriteTo(StringBuilder sb, int indent, DecompileOptions options)
    {
        WriteIndent(sb, indent);
        Expr.WriteTo(sb);
        sb.Append(';');
    }
}

/// <summary>
/// Return statement rendered as <c>return Value;</c>, or bare <c>return;</c> when no value is present.
/// <para>返回语句，渲染为 <c>return Value;</c>；无值时渲染为 <c>return;</c>。</para>
/// </summary>
internal sealed class ReturnStmt : JavaStmt
{
    /// <summary>
    /// Returned expression, or <see langword="null"/> for a void return.
    /// <para>被返回的表达式；void 返回时为 <see langword="null"/>。</para>
    /// </summary>
    /// <value><see langword="null"/> renders <c>return;</c>; any expression renders <c>return expr;</c>.
    /// <para>为 <see langword="null"/> 时渲染 <c>return;</c>；有表达式时渲染 <c>return expr;</c>。</para></value>
    public JavaExpr? Value { get; }

    /// <summary>
    /// Creates a return statement.
    /// <para>创建返回语句。</para>
    /// </summary>
    /// <param name="value">Returned expression, or <see langword="null"/> for a void return. <para>被返回的表达式；void 返回时传 <see langword="null"/>。</para></param>
    public ReturnStmt(JavaExpr? value) => Value = value;

    /// <summary>
    /// Writes the Java representation to the output.
    /// <para>向输出写入 Java 表示。</para>
    /// </summary>
    /// <param name="sb">Builder appended to with <c>return;</c>, or <c>return expr;</c> when a value is present; no trailing newline is written. <para>写入 <c>return;</c>，带值时写入 <c>return expr;</c> 的构建器；不追加结尾换行。</para></param>
    /// <param name="indent">Indentation level counted in four-space blocks. <para>以四个空格为一级的缩进层级。</para></param>
    /// <param name="options">Formatting options this override does not read; the returned expression renders through its own writer. <para>本重写不读取的格式化选项；被返回表达式由其自身的渲染器写出。</para></param>
    public override void WriteTo(StringBuilder sb, int indent, DecompileOptions options)
    {
        WriteIndent(sb, indent);
        sb.Append("return");
        if (Value is not null)
        {
            sb.Append(' ');
            Value.WriteTo(sb);
        }
        sb.Append(';');
    }
}

/// <summary>
/// Throw statement rendered as <c>throw Value;</c>.
/// <para>抛出语句，渲染为 <c>throw Value;</c>。</para>
/// </summary>
internal sealed class ThrowStmt : JavaStmt
{
    /// <summary>
    /// Exception expression written after <c>throw</c>.
    /// <para>写入 <c>throw</c> 之后的异常表达式。</para>
    /// </summary>
    /// <value>Always the expression supplied at construction time.
    /// <para>始终为构造时传入的表达式。</para></value>
    public JavaExpr Value { get; }

    /// <summary>
    /// Creates a throw statement.
    /// <para>创建抛出语句。</para>
    /// </summary>
    /// <param name="value">Thrown exception expression. <para>被抛出的异常表达式。</para></param>
    public ThrowStmt(JavaExpr value) => Value = value;

    /// <summary>
    /// Writes the Java representation to the output.
    /// <para>向输出写入 Java 表示。</para>
    /// </summary>
    /// <param name="sb">Builder appended to with <c>throw expr;</c> and no trailing newline. <para>写入 <c>throw expr;</c> 且不追加结尾换行的构建器。</para></param>
    /// <param name="indent">Indentation level counted in four-space blocks. <para>以四个空格为一级的缩进层级。</para></param>
    /// <param name="options">Formatting options this override does not read; the exception expression renders through its own writer. <para>本重写不读取的格式化选项；异常表达式由其自身的渲染器写出。</para></param>
    public override void WriteTo(StringBuilder sb, int indent, DecompileOptions options)
    {
        WriteIndent(sb, indent);
        sb.Append("throw ");
        Value.WriteTo(sb);
        sb.Append(';');
    }
}

/// <summary>
/// Line comment statement rendered as <c>// Text</c> without a terminating newline.
/// <para>行注释语句，渲染为 <c>// Text</c>，不带结尾换行。</para>
/// </summary>
internal sealed class RawCommentStmt : JavaStmt
{
    /// <summary>
    /// Comment body written after the <c>//</c> marker.
    /// <para>写入 <c>//</c> 标记之后的注释正文。</para>
    /// </summary>
    /// <value>The text as supplied at construction time; an empty string renders a bare <c>//</c>.
    /// <para>构造时传入的文本；空字符串渲染为单独的 <c>//</c>。</para></value>
    public string Text { get; }

    /// <summary>
    /// Creates a comment statement.
    /// <para>创建注释语句。</para>
    /// </summary>
    /// <param name="text">Comment body appended after <c>// </c>. <para>追加在 <c>// </c> 之后的注释正文。</para></param>
    public RawCommentStmt(string text) => Text = text;

    /// <summary>
    /// Writes the Java representation to the output.
    /// <para>向输出写入 Java 表示。</para>
    /// </summary>
    /// <param name="sb">Builder appended to with <c>// Text</c>; the comment text is written verbatim, so embedded newlines would break the enclosing line, and no newline or semicolon is added. <para>写入 <c>// Text</c> 的构建器；注释文本原样输出，因此其中包含换行会破坏所在行，且不追加分号与换行。</para></param>
    /// <param name="indent">Indentation level counted in four-space blocks. <para>以四个空格为一级的缩进层级。</para></param>
    /// <param name="options">Formatting options this override does not read. <para>本重写不读取的格式化选项。</para></param>
    public override void WriteTo(StringBuilder sb, int indent, DecompileOptions options)
    {
        WriteIndent(sb, indent);
        sb.Append("// ").Append(Text);
    }
}

/// <summary>
/// Curly-brace block rendering each contained statement one indentation level deeper.
/// <para>花括号代码块，将其中每条语句按更深一级缩进渲染。</para>
/// </summary>
internal sealed class BlockStmt : JavaStmt
{
    /// <summary>
    /// Statements enclosed by the block, rendered in list order.
    /// <para>代码块包含的语句，按列表顺序渲染。</para>
    /// </summary>
    /// <value>A mutable list starting empty; an empty list renders only the opening and closing braces with no statements between them.
    /// <para>初始为空的可变列表；为空时仅输出开闭花括号，两者之间没有语句。</para></value>
    public List<JavaStmt> Statements { get; } = [];

    /// <summary>
    /// Writes the Java representation to the output.
    /// <para>向输出写入 Java 表示。</para>
    /// </summary>
    /// <param name="sb">Builder appended to with <c>{</c>, one platform newline per rendered line, the nested statements and the indented closing <c>}</c>; an empty <see cref="Statements"/> list yields the two braces with a newline between them. <para>写入 <c>{</c>、每行一个平台换行符、嵌套语句以及缩进的右 <c>}</c> 的构建器；<see cref="Statements"/> 为空时仅输出两个花括号及其间的换行。</para></param>
    /// <param name="indent">Indentation level of the braces, counted in four-space blocks; each statement is written one level deeper. <para>花括号的缩进层级，以四个空格为一级；每条语句按更深一级写出。</para></param>
    /// <param name="options">Formatting options forwarded unchanged to every nested statement. <para>原样传递给每条嵌套语句的格式化选项。</para></param>
    public override void WriteTo(StringBuilder sb, int indent, DecompileOptions options)
    {
        WriteIndent(sb, indent);
        sb.AppendLine("{");
        foreach (var stmt in Statements)
        {
            stmt.WriteTo(sb, indent + 1, options);
            sb.AppendLine();
        }
        WriteIndent(sb, indent);
        sb.Append('}');
    }
}

/// <summary>
/// Conditional statement rendered as <c>if (Cond) { Then }</c>, with an <c>else</c> arm only when <see cref="Else"/> is non-empty.
/// <para>条件语句，渲染为 <c>if (Cond) { Then }</c>；仅当 <see cref="Else"/> 非空时才输出 <c>else</c> 分支。</para>
/// </summary>
internal sealed class IfStmt : JavaStmt
{
    /// <summary>
    /// Condition tested before the then-branch runs, written between <c>if (</c> and <c>)</c>.
    /// <para>then 分支执行前测试的条件，写入 <c>if (</c> 与 <c>)</c> 之间。</para>
    /// </summary>
    /// <value>Always the expression supplied at construction time; a binary expression loses its outer parentheses here.
    /// <para>始终为构造时传入的表达式；二元表达式在此处省略最外层括号。</para></value>
    public JavaExpr Cond { get; }

    /// <summary>
    /// Statements executed when the condition holds, rendered one indentation level deeper.
    /// <para>条件成立时执行的语句，按更深一级缩进渲染。</para>
    /// </summary>
    /// <value>A mutable list starting empty.
    /// <para>初始为空的可变列表。</para></value>
    public List<JavaStmt> Then { get; } = [];

    /// <summary>
    /// Statements of the else-arm.
    /// <para>else 分支的语句。</para>
    /// </summary>
    /// <value>A mutable list starting empty; an empty list omits the <c>else</c> arm, and a lone <see cref="IfStmt"/> renders as <c>else if</c>.
    /// <para>初始为空的可变列表；为空时省略 <c>else</c> 分支，仅含一条 <see cref="IfStmt"/> 时渲染为 <c>else if</c>。</para></value>
    public List<JavaStmt> Else { get; } = [];

    /// <summary>
    /// Creates an if statement.
    /// <para>创建 if 语句。</para>
    /// </summary>
    /// <param name="cond">Condition expression tested by the statement. <para>语句测试的条件表达式。</para></param>
    public IfStmt(JavaExpr cond) => Cond = cond;

    /// <summary>
    /// Writes the Java representation to the output.
    /// <para>向输出写入 Java 表示。</para>
    /// </summary>
    /// <param name="sb">Builder appended to with <c>if (cond) {</c>, one platform newline per rendered line, the then-branch statements, and <c>}</c> or the <c>else</c> arms; a single nested <see cref="IfStmt"/> in <see cref="Else"/> is written inline as <c>else if</c>. <para>写入 <c>if (cond) {</c>、每行一个平台换行符、then 分支语句以及 <c>}</c> 或 <c>else</c> 分支的构建器；<see cref="Else"/> 中仅有一条嵌套 <see cref="IfStmt"/> 时按 <c>else if</c> 内联写出。</para></param>
    /// <param name="indent">Indentation level of the <c>if</c> keyword and the braces, counted in four-space blocks; branch statements are written one level deeper. <para><c>if</c> 关键字与花括号的缩进层级，以四个空格为一级；分支语句按更深一级写出。</para></param>
    /// <param name="options">Formatting options forwarded unchanged to the branch statements; the inlined <c>else if</c> body also receives them. <para>原样传递给分支语句的格式化选项；内联的 <c>else if</c> 分支体同样会收到。</para></param>
    public override void WriteTo(StringBuilder sb, int indent, DecompileOptions options)
    {
        WriteIndent(sb, indent);
        sb.Append("if (");
        WriteCondition(sb, Cond);
        sb.AppendLine(") {");
        foreach (var stmt in Then)
        {
            stmt.WriteTo(sb, indent + 1, options);
            sb.AppendLine();
        }
        WriteIndent(sb, indent);
        if (Else.Count == 0)
        {
            sb.Append('}');
        }
        else if (Else.Count == 1 && Else[0] is IfStmt nestedIf)
        {
            sb.Append("} else ");


            sb.Append("if (");
            WriteCondition(sb, nestedIf.Cond);
            sb.AppendLine(") {");
            foreach (var stmt in nestedIf.Then)
            {
                stmt.WriteTo(sb, indent + 1, options);
                sb.AppendLine();
            }
            WriteIndent(sb, indent);
            if (nestedIf.Else.Count > 0)
            {
                sb.Append("} else {");
                sb.AppendLine();
                foreach (var stmt in nestedIf.Else)
                {
                    stmt.WriteTo(sb, indent + 1, options);
                    sb.AppendLine();
                }
                WriteIndent(sb, indent);
            }
            sb.Append('}');
        }
        else
        {
            sb.Append("} else {");
            sb.AppendLine();
            foreach (var stmt in Else)
            {
                stmt.WriteTo(sb, indent + 1, options);
                sb.AppendLine();
            }
            WriteIndent(sb, indent);
            sb.Append('}');
        }
    }
}

/// <summary>
/// Pre-test loop rendered as <c>while (Cond) { Body }</c>.
/// <para>先判断的循环，渲染为 <c>while (Cond) { Body }</c>。</para>
/// </summary>
internal sealed class WhileStmt : JavaStmt
{
    /// <summary>
    /// Condition re-evaluated before each iteration, written between <c>while (</c> and <c>)</c>.
    /// <para>每次迭代前重新判断的条件，写入 <c>while (</c> 与 <c>)</c> 之间。</para>
    /// </summary>
    /// <value>Always the expression supplied at construction time; a binary expression loses its outer parentheses here.
    /// <para>始终为构造时传入的表达式；二元表达式在此处省略最外层括号。</para></value>
    public JavaExpr Cond { get; }

    /// <summary>
    /// Loop body statements, rendered one indentation level deeper.
    /// <para>循环体语句，按更深一级缩进渲染。</para>
    /// </summary>
    /// <value>A mutable list starting empty.
    /// <para>初始为空的可变列表。</para></value>
    public List<JavaStmt> Body { get; } = [];

    /// <summary>
    /// Creates a while statement.
    /// <para>创建 while 语句。</para>
    /// </summary>
    /// <param name="cond">Condition expression tested before each iteration. <para>每次迭代前测试的条件表达式。</para></param>
    public WhileStmt(JavaExpr cond) => Cond = cond;

    /// <summary>
    /// Writes the Java representation to the output.
    /// <para>向输出写入 Java 表示。</para>
    /// </summary>
    /// <param name="sb">Builder appended to with <c>while (cond) {</c>, one platform newline per rendered line, the body statements and the indented closing <c>}</c>; an empty <see cref="Body"/> yields the two braces with a newline between them. <para>写入 <c>while (cond) {</c>、每行一个平台换行符、循环体语句以及缩进的右 <c>}</c> 的构建器；<see cref="Body"/> 为空时仅输出两个花括号及其间的换行。</para></param>
    /// <param name="indent">Indentation level of the <c>while</c> keyword and the braces, counted in four-space blocks; body statements are written one level deeper. <para><c>while</c> 关键字与花括号的缩进层级，以四个空格为一级；循环体语句按更深一级写出。</para></param>
    /// <param name="options">Formatting options forwarded unchanged to every body statement. <para>原样传递给每条循环体语句的格式化选项。</para></param>
    public override void WriteTo(StringBuilder sb, int indent, DecompileOptions options)
    {
        WriteIndent(sb, indent);
        sb.Append("while (");
        WriteCondition(sb, Cond);
        sb.AppendLine(") {");
        foreach (var stmt in Body)
        {
            stmt.WriteTo(sb, indent + 1, options);
            sb.AppendLine();
        }
        WriteIndent(sb, indent);
        sb.Append('}');
    }
}

/// <summary>
/// Post-test loop rendered as <c>do { Body } while (Cond);</c>, so the body always runs once.
/// <para>后判断的循环，渲染为 <c>do { Body } while (Cond);</c>，循环体至少执行一次。</para>
/// </summary>
internal sealed class DoWhileStmt : JavaStmt
{
    /// <summary>
    /// Condition evaluated after each iteration, written between <c>while (</c> and <c>)</c>.
    /// <para>每次迭代后求值的条件，写入 <c>while (</c> 与 <c>)</c> 之间。</para>
    /// </summary>
    /// <value>Always the expression supplied at construction time; a binary expression loses its outer parentheses here.
    /// <para>始终为构造时传入的表达式；二元表达式在此处省略最外层括号。</para></value>
    public JavaExpr Cond { get; }

    /// <summary>
    /// Loop body statements executed before the first condition test, rendered one indentation level deeper.
    /// <para>在首次条件判断前执行的循环体语句，按更深一级缩进渲染。</para>
    /// </summary>
    /// <value>A mutable list starting empty.
    /// <para>初始为空的可变列表。</para></value>
    public List<JavaStmt> Body { get; } = [];

    /// <summary>
    /// Creates a do-while statement.
    /// <para>创建 do-while 语句。</para>
    /// </summary>
    /// <param name="cond">Condition expression tested after each iteration. <para>每次迭代后测试的条件表达式。</para></param>
    public DoWhileStmt(JavaExpr cond) => Cond = cond;

    /// <summary>
    /// Writes the Java representation to the output.
    /// <para>向输出写入 Java 表示。</para>
    /// </summary>
    /// <param name="sb">Builder appended to with <c>do {</c>, one platform newline per rendered line, the body statements and the indented <c>} while (cond);</c> tail. <para>写入 <c>do {</c>、每行一个平台换行符、循环体语句以及缩进的 <c>} while (cond);</c> 结尾的构建器。</para></param>
    /// <param name="indent">Indentation level of the <c>do</c> keyword and the closing brace, counted in four-space blocks; body statements are written one level deeper. <para><c>do</c> 关键字与右花括号的缩进层级，以四个空格为一级；循环体语句按更深一级写出。</para></param>
    /// <param name="options">Formatting options forwarded unchanged to every body statement. <para>原样传递给每条循环体语句的格式化选项。</para></param>
    public override void WriteTo(StringBuilder sb, int indent, DecompileOptions options)
    {
        WriteIndent(sb, indent);
        sb.AppendLine("do {");
        foreach (var stmt in Body)
        {
            stmt.WriteTo(sb, indent + 1, options);
            sb.AppendLine();
        }
        WriteIndent(sb, indent);
        sb.Append("} while (");
        WriteCondition(sb, Cond);
        sb.Append(");");
    }
}

/// <summary>
/// Endless loop rendered as <c>while (true) { Body }</c>.
/// <para>无限循环，渲染为 <c>while (true) { Body }</c>。</para>
/// </summary>
internal sealed class InfiniteLoopStmt : JavaStmt
{
    /// <summary>
    /// Loop body statements, rendered one indentation level deeper.
    /// <para>循环体语句，按更深一级缩进渲染。</para>
    /// </summary>
    /// <value>A mutable list starting empty; exit relies on <see cref="BreakStmt"/> or <see cref="ThrowStmt"/> inside the body.
    /// <para>初始为空的可变列表；退出依赖体内的 <see cref="BreakStmt"/> 或 <see cref="ThrowStmt"/>。</para></value>
    public List<JavaStmt> Body { get; } = [];

    /// <summary>
    /// Writes the Java representation to the output.
    /// <para>向输出写入 Java 表示。</para>
    /// </summary>
    /// <param name="sb">Builder appended to with the literal <c>while (true) {</c>, one platform newline per rendered line, the body statements and the indented closing <c>}</c>; no condition expression is evaluated or printed. <para>写入固定的 <c>while (true) {</c>、每行一个平台换行符、循环体语句以及缩进的右 <c>}</c> 的构建器；不会求值或输出任何条件表达式。</para></param>
    /// <param name="indent">Indentation level of the header and the braces, counted in four-space blocks; body statements are written one level deeper. <para>循环头部与花括号的缩进层级，以四个空格为一级；循环体语句按更深一级写出。</para></param>
    /// <param name="options">Formatting options forwarded unchanged to every body statement. <para>原样传递给每条循环体语句的格式化选项。</para></param>
    public override void WriteTo(StringBuilder sb, int indent, DecompileOptions options)
    {
        WriteIndent(sb, indent);
        sb.AppendLine("while (true) {");
        foreach (var stmt in Body)
        {
            stmt.WriteTo(sb, indent + 1, options);
            sb.AppendLine();
        }
        WriteIndent(sb, indent);
        sb.Append('}');
    }
}

/// <summary>
/// One rendered switch arm: one or more case labels sharing a statement body, optionally falling through into the next arm.
/// <para>一个已渲染的 switch 分支：一个或多个共享语句体的 case 标签，可选择贯穿到下一个分支。</para>
/// </summary>
internal sealed class SwitchCase
{
    /// <summary>
    /// Case labels sharing this arm's body, rendered in list order.
    /// <para>共享本分支语句体的 case 标签，按列表顺序渲染。</para>
    /// </summary>
    /// <value>A mutable list starting empty; every label except the last is written as a bare <c>case N:</c> and the last one opens the braced body.
    /// <para>初始为空的可变列表；除最后一个之外的标签写为单独的 <c>case N:</c>，最后一个打开花括号语句体。</para></value>
    public List<long> Labels { get; } = [];

    /// <summary>
    /// Statements of the arm.
    /// <para>该分支的语句。</para>
    /// </summary>
    /// <value>A mutable list starting empty; written two indentation levels deeper than the switch.
    /// <para>初始为空的可变列表；比 switch 深两级缩进写出。</para></value>
    public List<JavaStmt> Body { get; } = [];

    /// <summary>
    /// Whether the arm deliberately falls through into the next arm instead of ending with <c>break;</c>.
    /// <para>该分支是否故意贯穿到下一个分支，而不是以 <c>break;</c> 结束。</para>
    /// </summary>
    /// <value><see langword="true"/> when the arm has no terminating <c>break;</c>; the switch writer then omits it so execution continues in the next arm.
    /// <para>分支没有终止 <c>break;</c> 时为 <see langword="true"/>；switch 写出端会省略 <c>break;</c>，让执行继续进入下一个分支。</para></value>
    public bool FallsThrough { get; set; }
}

/// <summary>
/// Switch statement rendered as <c>switch (Value) { case …: default: … }</c>; each arm wraps its statements in braces and ends with an explicit <c>break;</c> unless it falls through.
/// <para>switch 语句，渲染为 <c>switch (Value) { case …: default: … }</c>；每个分支用花括号包裹其语句并以显式 <c>break;</c> 结束，除非它贯穿到下一个分支。</para>
/// </summary>
internal sealed class SwitchStmt : JavaStmt
{
    /// <summary>
    /// Selector expression compared against the case keys, written between <c>switch (</c> and <c>)</c>.
    /// <para>与各 case 键值比较的选择器表达式，写入 <c>switch (</c> 与 <c>)</c> 之间。</para>
    /// </summary>
    /// <value>Always the expression supplied at construction time; it is rendered in full expression form, without the paren-stripping applied to loop and branch conditions.
    /// <para>始终为构造时传入的表达式；按完整表达式形式渲染，不会像循环与分支条件那样省略外层括号。</para></value>
    public JavaExpr Value { get; }

    /// <summary>
    /// Match arms in emission order, each carrying one or more case labels and a shared statement body.
    /// <para>按输出顺序排列的匹配分支，每项携带一个或多个 case 标签以及共享的语句体。</para>
    /// </summary>
    /// <value>A mutable list starting empty; keys render in the invariant culture, and each body is written two indentation levels deeper than the switch.
    /// <para>初始为空的可变列表；键按固定区域设置渲染，每个分支体比 switch 深两级缩进。</para></value>
    public List<SwitchCase> Cases { get; } = [];

    /// <summary>
    /// Statements of the default arm.
    /// <para>default 分支的语句。</para>
    /// </summary>
    /// <value>A mutable list starting empty; an empty list omits the <c>default:</c> arm entirely.
    /// <para>初始为空的可变列表；为空时完全不输出 <c>default:</c> 分支。</para></value>
    public List<JavaStmt> DefaultBody { get; } = [];

    /// <summary>
    /// Creates a switch statement.
    /// <para>创建 switch 语句。</para>
    /// </summary>
    /// <param name="value">Selector expression tested against the case keys. <para>与各 case 键值比较的选择器表达式。</para></param>
    public SwitchStmt(JavaExpr value) => Value = value;

    /// <summary>
    /// Writes the Java representation to the output.
    /// <para>向输出写入 Java 表示。</para>
    /// </summary>
    /// <param name="sb">Builder appended to with <c>switch (value) {</c>, one platform newline per rendered line, every label of an arm as <c>case &lt;key&gt;:</c> with the last one opening <c>{</c>, the shared statements, a <c>break;</c> unless the arm falls through, the <see cref="DefaultBody"/> arm only when it is non-empty, and the indented closing <c>}</c>. <para>写入 <c>switch (value) {</c>、每行一个平台换行符、每个分支的全部标签（最后一个打开 <c>{</c>）、共享语句、分支不贯穿时的 <c>break;</c>、仅在非空时输出的 <see cref="DefaultBody"/> 分支，以及缩进的右 <c>}</c> 的构建器。</para></param>
    /// <param name="indent">Indentation level of the <c>switch</c> keyword and the outer braces, counted in four-space blocks; case labels are written one level deeper and case statements two levels deeper. <para><c>switch</c> 关键字与外层花括号的缩进层级，以四个空格为一级；case 标签深一级，case 语句深两级。</para></param>
    /// <param name="options">Formatting options forwarded unchanged to the case and default statements. <para>原样传递给 case 与 default 语句的格式化选项。</para></param>
    public override void WriteTo(StringBuilder sb, int indent, DecompileOptions options)
    {
        WriteIndent(sb, indent);
        sb.Append("switch (");
        Value.WriteTo(sb);
        sb.AppendLine(") {");
        foreach (var arm in Cases)
        {
            for (var i = 0; i < arm.Labels.Count; i++)
            {
                WriteIndent(sb, indent + 1);
                sb.Append("case ").Append(arm.Labels[i].ToString(System.Globalization.CultureInfo.InvariantCulture));
                sb.AppendLine(i == arm.Labels.Count - 1 ? ": {" : ":");
            }

            foreach (var stmt in arm.Body)
            {
                stmt.WriteTo(sb, indent + 2, options);
                sb.AppendLine();
            }

            if (!arm.FallsThrough)
            {
                WriteIndent(sb, indent + 1);
                sb.AppendLine("break;");
            }

            WriteIndent(sb, indent + 1);
            sb.AppendLine("}");
        }

        if (DefaultBody.Count > 0)
        {
            WriteIndent(sb, indent + 1);
            sb.AppendLine("default: {");
            foreach (var stmt in DefaultBody)
            {
                stmt.WriteTo(sb, indent + 2, options);
                sb.AppendLine();
            }
            WriteIndent(sb, indent + 1);
            sb.AppendLine("}");
        }

        WriteIndent(sb, indent);
        sb.Append('}');
    }
}

/// <summary>
/// One catch arm of a <see cref="TryStmt"/>, rendered as <c>catch (Type name) { Body }</c>.
/// <para><see cref="TryStmt"/> 的一个捕获分支，渲染为 <c>catch (Type name) { Body }</c>。</para>
/// </summary>
internal sealed class CatchStmt : JavaStmt
{
    /// <summary>
    /// Exception class name written between the parentheses.
    /// <para>写在括号内的异常类名。</para>
    /// </summary>
    /// <value>Readable Java type name supplied by the structurer, written verbatim; the catch-all arm uses <c>java.lang.Throwable</c>.
    /// <para>由结构化器提供的可读 Java 类型名，原样写出；捕获所有异常的分支使用 <c>java.lang.Throwable</c>。</para></value>
    public string Type { get; }

    /// <summary>
    /// Parameter name bound by the caught exception.
    /// <para>被捕获异常绑定的参数名。</para>
    /// </summary>
    /// <value>The same name the register analysis assigned to the handler's <c>move-exception</c> destination.
    /// <para>与寄存器分析为处理程序 <c>move-exception</c> 目标分配的名称相同。</para></value>
    public string Name { get; }

    /// <summary>
    /// Statements executed when this arm catches the exception, rendered one indentation level deeper.
    /// <para>本分支捕获到异常时执行的语句，按更深一级缩进渲染。</para>
    /// </summary>
    /// <value>A mutable list starting empty; an empty list renders an empty arm.
    /// <para>初始为空的可变列表；为空时渲染空的捕获分支。</para></value>
    public List<JavaStmt> Body { get; } = [];

    /// <summary>
    /// Creates a catch arm.
    /// <para>创建捕获分支。</para>
    /// </summary>
    /// <param name="type">Readable exception type name. <para>可读的异常类型名。</para></param>
    /// <param name="name">Catch parameter name. <para>catch 参数名。</para></param>
    public CatchStmt(string type, string name)
    {
        Type = type;
        Name = name;
    }

    /// <summary>
    /// Writes the Java representation to the output.
    /// <para>向输出写入 Java 表示。</para>
    /// </summary>
    /// <param name="sb">Builder appended to with <c>catch (type name) {</c>, one platform newline per rendered line, the body statements and the indented closing <c>}</c>. <para>写入 <c>catch (type name) {</c>、每行一个平台换行符、分支体语句与缩进的右 <c>}</c> 的构建器。</para></param>
    /// <param name="indent">Indentation level of the <c>catch</c> keyword and braces, counted in four-space blocks; body statements are written one level deeper. <para><c>catch</c> 关键字与花括号的缩进层级，以四个空格为一级；分支体语句按更深一级写出。</para></param>
    /// <param name="options">Formatting options forwarded unchanged to the body statements. <para>原样传递给分支体语句的格式化选项。</para></param>
    public override void WriteTo(StringBuilder sb, int indent, DecompileOptions options)
    {
        WriteIndent(sb, indent);
        sb.Append("catch (").Append(Type).Append(' ').Append(Name).AppendLine(") {");
        foreach (var stmt in Body)
        {
            stmt.WriteTo(sb, indent + 1, options);
            sb.AppendLine();
        }
        WriteIndent(sb, indent);
        sb.Append('}');
    }
}

/// <summary>
/// Exception-handling statement rendered as <c>try { Body }</c> followed by its catch arms and an optional <c>finally</c> block.
/// <para>异常处理语句，渲染为 <c>try { Body }</c> 后接各捕获分支与可选的 <c>finally</c> 块。</para>
/// </summary>
internal sealed class TryStmt : JavaStmt
{
    /// <summary>
    /// Protected statements, rendered one indentation level deeper.
    /// <para>受保护的语句，按更深一级缩进渲染。</para>
    /// </summary>
    /// <value>A mutable list starting empty; an empty list renders an empty protected block.
    /// <para>初始为空的可变列表；为空时渲染空的受保护块。</para></value>
    public List<JavaStmt> Body { get; } = [];

    /// <summary>
    /// Catch arms in exception-table order.
    /// <para>按异常表顺序排列的捕获分支。</para>
    /// </summary>
    /// <value>A mutable list starting empty; each arm is written after the closing brace of the protected block.
    /// <para>初始为空的可变列表；每个分支写在受保护块右花括号之后。</para></value>
    public List<CatchStmt> Catches { get; } = [];

    /// <summary>
    /// Statements of the clean-up block.
    /// <para>清理块的语句。</para>
    /// </summary>
    /// <value>A mutable list starting empty; rendered only when <see cref="HasFinally"/> is set, which lets an empty clean-up block stay visible.
    /// <para>初始为空的可变列表；仅当 <see cref="HasFinally"/> 置位时渲染，从而让空的清理块仍然可见。</para></value>
    public List<JavaStmt> FinallyBody { get; } = [];

    /// <summary>
    /// Whether the statement carries a <c>finally</c> block, including an empty one.
    /// <para>语句是否带有 <c>finally</c> 块（含空块）。</para>
    /// </summary>
    /// <value>Set by the structurer when a catch-all arm only rethrows the caught exception.
    /// <para>当捕获所有异常的分支仅重新抛出所捕获异常时由结构化器置位。</para></value>
    public bool HasFinally { get; set; }

    /// <summary>
    /// Writes the Java representation to the output.
    /// <para>向输出写入 Java 表示。</para>
    /// </summary>
    /// <param name="sb">Builder appended to with <c>try {</c>, the protected statements, the indented closing <c>}</c>, each <see cref="Catches"/> arm and the <c>finally</c> block when <see cref="HasFinally"/> is set; no trailing newline is written. <para>写入 <c>try {</c>、受保护语句、缩进的右 <c>}</c>、各 <see cref="Catches"/> 分支，以及 <see cref="HasFinally"/> 置位时的 <c>finally</c> 块；不追加结尾换行。</para></param>
    /// <param name="indent">Indentation level of the <c>try</c>/<c>catch</c>/<c>finally</c> keywords and braces, counted in four-space blocks; nested statements are written one level deeper. <para><c>try</c>/<c>catch</c>/<c>finally</c> 关键字与花括号的缩进层级，以四个空格为一级；嵌套语句按更深一级写出。</para></param>
    /// <param name="options">Formatting options forwarded unchanged to every nested statement. <para>原样传递给每条嵌套语句的格式化选项。</para></param>
    public override void WriteTo(StringBuilder sb, int indent, DecompileOptions options)
    {
        WriteIndent(sb, indent);
        sb.AppendLine("try {");
        foreach (var stmt in Body)
        {
            stmt.WriteTo(sb, indent + 1, options);
            sb.AppendLine();
        }
        WriteIndent(sb, indent);
        sb.Append('}');
        foreach (var catchStmt in Catches)
        {
            sb.AppendLine();
            catchStmt.WriteTo(sb, indent, options);
        }
        if (HasFinally)
        {
            sb.AppendLine();
            WriteIndent(sb, indent);
            sb.AppendLine("finally {");
            foreach (var stmt in FinallyBody)
            {
                stmt.WriteTo(sb, indent + 1, options);
                sb.AppendLine();
            }
            WriteIndent(sb, indent);
            sb.Append('}');
        }
    }
}

/// <summary>
/// Loop continuation rendered as <c>continue;</c>, jumping back to the enclosing loop header.
/// <para>循环继续语句，渲染为 <c>continue;</c>，跳回外层循环头部。</para>
/// </summary>
internal sealed class ContinueStmt : JavaStmt
{
    /// <summary>
    /// Writes the Java representation to the output.
    /// <para>向输出写入 Java 表示。</para>
    /// </summary>
    /// <param name="sb">Builder appended to with the fixed <c>continue;</c> text and no trailing newline. <para>写入固定的 <c>continue;</c> 文本且不追加结尾换行的构建器。</para></param>
    /// <param name="indent">Indentation level counted in four-space blocks. <para>以四个空格为一级的缩进层级。</para></param>
    /// <param name="options">Formatting options this override does not read. <para>本重写不读取的格式化选项。</para></param>
    public override void WriteTo(StringBuilder sb, int indent, DecompileOptions options)
    {
        WriteIndent(sb, indent);
        sb.Append("continue;");
    }
}

/// <summary>
/// Loop or switch exit rendered as <c>break;</c>, marking the end of an innermost enclosing body.
/// <para>循环或 switch 的退出语句，渲染为 <c>break;</c>，标记最内层代码块的结束。</para>
/// </summary>
internal sealed class BreakStmt : JavaStmt
{
    /// <summary>
    /// Writes the Java representation to the output.
    /// <para>向输出写入 Java 表示。</para>
    /// </summary>
    /// <param name="sb">Builder appended to with the fixed <c>break;</c> text and no trailing newline. <para>写入固定的 <c>break;</c> 文本且不追加结尾换行的构建器。</para></param>
    /// <param name="indent">Indentation level counted in four-space blocks. <para>以四个空格为一级的缩进层级。</para></param>
    /// <param name="options">Formatting options this override does not read. <para>本重写不读取的格式化选项。</para></param>
    public override void WriteTo(StringBuilder sb, int indent, DecompileOptions options)
    {
        WriteIndent(sb, indent);
        sb.Append("break;");
    }
}

/// <summary>
/// Guidance comment rendered as <c>// goto Label</c>, marking a bytecode branch the decompiler did not turn into structured control flow.
/// <para>指导注释，渲染为 <c>// goto Label</c>，标记反编译器未能还原为结构化控制流的字节码分支。</para>
/// </summary>
internal sealed class GotoCommentStmt : JavaStmt
{
    /// <summary>
    /// Bytecode target address named after the <c>goto</c> marker.
    /// <para>写在 <c>goto</c> 标记之后的字节码目标地址。</para>
    /// </summary>
    /// <value>The label text as supplied at construction time; the control-flow structurer generates it from the target basic block's start offset.
    /// <para>构造时传入的标签文本；控制流结构化器按目标基本块的起始偏移生成该文本。</para></value>
    public string Label { get; }

    /// <summary>
    /// Creates a goto guidance comment.
    /// <para>创建 goto 指导注释。</para>
    /// </summary>
    /// <param name="label">Text appended after <c>// goto </c> naming the branch target. <para>追加在 <c>// goto </c> 之后、标明分支目标的文本。</para></param>
    public GotoCommentStmt(string label) => Label = label;

    /// <summary>
    /// Writes the Java representation to the output.
    /// <para>向输出写入 Java 表示。</para>
    /// </summary>
    /// <param name="sb">Builder appended to with <c>// goto </c> followed by <see cref="Label"/> verbatim; the comment has no semicolon and no trailing newline. <para>写入 <c>// goto </c> 并原样接上 <see cref="Label"/> 的构建器；该注释不带分号与结尾换行。</para></param>
    /// <param name="indent">Indentation level counted in four-space blocks. <para>以四个空格为一级的缩进层级。</para></param>
    /// <param name="options">Formatting options this override does not read. <para>本重写不读取的格式化选项。</para></param>
    public override void WriteTo(StringBuilder sb, int indent, DecompileOptions options)
    {
        WriteIndent(sb, indent);
        sb.Append("// goto ").Append(Label);
    }
}