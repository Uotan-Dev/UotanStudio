using System.Runtime.CompilerServices;
using System.Text;
using UotanStudio.Firmware.Formats.Dex.Models;

namespace UotanStudio.Firmware.Formats.Dex.Decompile;

/// <summary>Entry point of the lightweight DEX decompiler; renders a parsed <c>DexFile</c> as Java-style source text.
/// <para>轻量 DEX 反编译器入口；把已解析的 <c>DexFile</c> 渲染为 Java 风格源码文本。</para></summary>
/// <example>
/// <code>
/// string source = LightweightDecompiler.DecompileAll(dex);
/// </code>
/// </example>
public static class LightweightDecompiler
{
    private static readonly ConditionalWeakTable<DexFile, CachedIndex> Indexes = [];

    /// <summary>
    /// Decompiles every class in the DEX file.
    /// <para>反编译 DEX 中的全部类。</para>
    /// </summary>
    /// <param name="dex">Parsed DEX file. <para>已解析的 DEX 文件。</para></param>
    /// <param name="options">Emission options; <see langword="null"/> uses <c>DecompileOptions.Default</c>.
    /// <para>输出选项；为 <see langword="null"/> 时使用 <c>DecompileOptions.Default</c>。</para></param>
    /// <returns>Whole-file source: a leading comment with the DEX version and element counts, followed by every rendered class. A class whose rendering throws a managed exception is replaced by a single <c>// decompiler: class &lt;name&gt; failed: &lt;type&gt;: &lt;message&gt;</c> line and the remaining classes are still rendered; <see cref="OutOfMemoryException"/> is not caught, and a stack overflow terminates the process before any handler can run.
    /// <para>完整文件源码：以包含 DEX 版本与条目计数的注释开头，随后依次渲染全部类。渲染时抛出托管异常的类会被替换为一行 <c>// decompiler: class &lt;name&gt; failed: &lt;type&gt;: &lt;message&gt;</c>，其余类继续渲染；<see cref="OutOfMemoryException"/> 不被捕获，栈溢出会在任何处理程序运行前终止进程。</para></returns>
    /// <exception cref="ArgumentNullException"><paramref name="dex"/> is null.
    /// <para><paramref name="dex"/> 为 null。</para></exception>
    public static string DecompileAll(DexFile dex, DecompileOptions? options = null)
    {
        ArgumentNullException.ThrowIfNull(dex);
        options ??= DecompileOptions.Default;
        var resolver = new MethodResolver(dex);
        var sb = new StringBuilder(4096);
        AppendHeader(sb, dex);
        foreach (var cls in dex.Classes)
        {
            sb.AppendLine();
            AppendClassBlock(sb, dex, cls, resolver, options);
        }

        return sb.ToString();
    }

    /// <summary>
    /// Streams every class of the DEX file to a text writer with the same bytes the string overload returns:
    /// the leading version/count comment, then one class per block. Before each class the cancellation token is
    /// checked; content already written when cancellation is requested stays in the writer.
    /// <para>把 DEX 中的全部类流式写入文本写出器，字节与字符串重载完全一致：先是版本/计数注释，随后每类一段。
    /// 每个类渲染前检查取消令牌；取消时已写入写出器的内容保留。</para>
    /// </summary>
    /// <param name="dex">Parsed DEX file. <para>已解析的 DEX 文件。</para></param>
    /// <param name="writer">Destination text writer; it is neither flushed nor disposed by this method.
    /// <para>目标文本写出器；本方法既不刷新也不释放它。</para></param>
    /// <param name="options">Emission options; <see langword="null"/> uses <c>DecompileOptions.Default</c>.
    /// <para>输出选项；为 <see langword="null"/> 时使用 <c>DecompileOptions.Default</c>。</para></param>
    /// <param name="cancellationToken">Cancels between classes; a canceled token before the first class leaves the writer untouched.
    /// <para>在类之间取消；渲染第一个类之前即已取消时写出器保持不变。</para></param>
    /// <exception cref="ArgumentNullException"><paramref name="dex"/> or <paramref name="writer"/> is null.
    /// <para><paramref name="dex"/> 或 <paramref name="writer"/> 为 null。</para></exception>
    /// <exception cref="OperationCanceledException"><paramref name="cancellationToken"/> was canceled.
    /// <para><paramref name="cancellationToken"/> 已取消。</para></exception>
    /// <remarks>
    /// A class whose rendering throws a managed exception is replaced by a single degradation line and the
    /// remaining classes are still written; <see cref="OutOfMemoryException"/> is not caught, and a stack overflow
    /// terminates the process before any handler can run.
    /// <para>渲染时抛出托管异常的类会被替换为一行降级说明，其余类继续写出；<see cref="OutOfMemoryException"/> 不被捕获，
    /// 栈溢出会在任何处理程序运行前终止进程。</para>
    /// </remarks>
    public static void DecompileAll(
        DexFile dex, TextWriter writer, DecompileOptions? options = null, CancellationToken cancellationToken = default)
    {
        ArgumentNullException.ThrowIfNull(dex);
        ArgumentNullException.ThrowIfNull(writer);
        options ??= DecompileOptions.Default;
        cancellationToken.ThrowIfCancellationRequested();

        var resolver = new MethodResolver(dex);
        var header = new StringBuilder(160);
        AppendHeader(header, dex);
        writer.Write(header);

        var classBuffer = new StringBuilder(4096);
        foreach (var cls in dex.Classes)
        {
            cancellationToken.ThrowIfCancellationRequested();
            writer.WriteLine();
            classBuffer.Clear();
            AppendClassBlock(classBuffer, dex, cls, resolver, options);
            writer.Write(classBuffer);
        }
    }

    /// <summary>
    /// Appends the whole-file header comment shared by the string and streaming overloads.
    /// <para>追加字符串与流式重载共用的整文件头部注释。</para>
    /// </summary>
    /// <param name="sb">Destination builder; the header is appended at its current position.
    /// <para>目标构建器；头部注释追加到其当前位置。</para></param>
    /// <param name="dex">DEX file whose version and table counts are reported.
    /// <para>报告版本与表计数的 DEX 文件。</para></param>
    private static void AppendHeader(StringBuilder sb, DexFile dex)
    {
        sb.Append("// Decompiled by UotanStudio lightweight DEX decompiler\n")
          .Append("// DEX v").Append(dex.Header.Version)
          .Append(" | classes: ").Append(dex.Classes.Count)
          .Append(" | methods: ").Append(dex.Methods.Count)
          .AppendLine();
    }

    /// <summary>
    /// Appends one class to the buffer; a class whose rendering throws is replaced by the one-line
    /// degradation note so the remaining classes still render.
    /// <para>把单个类追加到缓冲区；渲染抛出时以一行降级说明替换该类，其余类继续渲染。</para>
    /// </summary>
    /// <param name="sb">Destination builder; the class text is appended at its current position.
    /// <para>目标构建器；类文本追加到其当前位置。</para></param>
    /// <param name="dex">DEX file owning the class. <para>拥有该类的 DEX 文件。</para></param>
    /// <param name="cls">Class to render. <para>待渲染的类。</para></param>
    /// <param name="resolver">Whole-DEX overload resolver shared by every class of the file.
    /// <para>该文件所有类共享的全 DEX 重载解析器。</para></param>
    /// <param name="options">Emission options. <para>输出选项。</para></param>
    private static void AppendClassBlock(StringBuilder sb, DexFile dex, ClassDefinition cls, MethodResolver resolver, DecompileOptions options)
    {
        var start = sb.Length;
        try
        {
            JavaCodegen.AppendClass(sb, dex, cls, resolver, options);
        }
        catch (Exception ex) when (ex is not OutOfMemoryException)
        {
            sb.Length = start;
            AppendClassFailure(sb, dex, cls, ex);
        }
    }

    /// <summary>
    /// Appends the one-line degradation note for a class whose rendering threw.
    /// <para>为渲染失败的类追加一行降级说明。</para>
    /// </summary>
    /// <param name="sb">Destination builder the note is appended to. <para>接收说明的目标构建器。</para></param>
    /// <param name="dex">DEX file owning the failed class, used to format its name. <para>拥有失败类的 DEX 文件，用于格式化类名。</para></param>
    /// <param name="cls">Class whose rendering threw. <para>渲染抛出的类。</para></param>
    /// <param name="ex">Caught managed exception rendered as its type name and message. <para>已捕获的托管异常，按其类型名与消息渲染。</para></param>
    private static void AppendClassFailure(StringBuilder sb, DexFile dex, ClassDefinition cls, Exception ex)
    {
        sb.Append("// decompiler: class ")
          .Append(dex.FormatType(cls.TypeIndex))
          .Append(" failed: ")
          .Append(ex.GetType().Name)
          .Append(": ")
          .Append(ex.Message.ReplaceLineEndings(" "))
          .AppendLine();
    }

    /// <summary>
    /// Decompiles a single class.
    /// <para>反编译单个类。</para>
    /// </summary>
    /// <param name="dex">Parsed DEX file owning the class. <para>拥有该类的已解析 DEX 文件。</para></param>
    /// <param name="cls">Class definition to render. <para>待渲染的类定义。</para></param>
    /// <param name="options">Emission options; <see langword="null"/> uses <c>DecompileOptions.Default</c>.
    /// <para>输出选项；为 <see langword="null"/> 时使用 <c>DecompileOptions.Default</c>。</para></param>
    /// <returns>Rendered source of the class, built with the whole-DEX overload index cached for the file.
    /// <para>使用按文件缓存的整份 DEX 重载索引生成的类源码。</para></returns>
    /// <exception cref="ArgumentNullException"><paramref name="dex"/> or <paramref name="cls"/> is null.
    /// <para><paramref name="dex"/> 或 <paramref name="cls"/> 为 null。</para></exception>
    public static string DecompileClass(DexFile dex, ClassDefinition cls, DecompileOptions? options = null)
    {
        ArgumentNullException.ThrowIfNull(dex);
        ArgumentNullException.ThrowIfNull(cls);
        using var writer = new StringWriter();
        DecompileClass(dex, cls, writer, options, CancellationToken.None);
        return writer.ToString();
    }

    /// <summary>
    /// Streams one class to a text writer with the same bytes the string overload returns; the whole-DEX overload
    /// index cached for the file is reused, so concurrent callers rendering different classes of one DEX share
    /// one resolver.
    /// <para>把单个类流式写入文本写出器，字节与字符串重载完全一致；复用按文件缓存的整份 DEX 重载索引，
    /// 使同一 DEX 上并发渲染不同类的调用方共享一个解析器。</para>
    /// </summary>
    /// <param name="dex">Parsed DEX file owning the class. <para>拥有该类的已解析 DEX 文件。</para></param>
    /// <param name="cls">Class definition to render. <para>待渲染的类定义。</para></param>
    /// <param name="writer">Destination text writer; it is neither flushed nor disposed by this method.
    /// <para>目标文本写出器；本方法既不刷新也不释放它。</para></param>
    /// <param name="options">Emission options; <see langword="null"/> uses <c>DecompileOptions.Default</c>.
    /// <para>输出选项；为 <see langword="null"/> 时使用 <c>DecompileOptions.Default</c>。</para></param>
    /// <param name="cancellationToken">Checked before rendering; a canceled token leaves the writer untouched.
    /// <para>渲染前检查；令牌已取消时写出器保持不变。</para></param>
    /// <exception cref="ArgumentNullException"><paramref name="dex"/>, <paramref name="cls"/> or <paramref name="writer"/> is null.
    /// <para><paramref name="dex"/>、<paramref name="cls"/> 或 <paramref name="writer"/> 为 null。</para></exception>
    /// <exception cref="OperationCanceledException"><paramref name="cancellationToken"/> was canceled.
    /// <para><paramref name="cancellationToken"/> 已取消。</para></exception>
    public static void DecompileClass(
        DexFile dex, ClassDefinition cls, TextWriter writer,
        DecompileOptions? options = null, CancellationToken cancellationToken = default)
    {
        ArgumentNullException.ThrowIfNull(dex);
        ArgumentNullException.ThrowIfNull(cls);
        ArgumentNullException.ThrowIfNull(writer);
        options ??= DecompileOptions.Default;
        cancellationToken.ThrowIfCancellationRequested();
        writer.Write(JavaCodegen.RenderClass(dex, cls, CachedResolver(dex), options));
    }

    /// <summary>Decompiles a single method.<para>反编译单个方法。</para></summary>
    /// <param name="dex">Parsed DEX file owning the method.<para>拥有该方法的已解析 DEX 文件。</para></param>
    /// <param name="method">Encoded method to render.<para>待渲染的已编码方法。</para></param>
    /// <param name="cls">Declaring class, or <see langword="null"/> when unknown; supplying it enables class-scoped context such as the owner name.
    /// <para>声明类；未知时为 <see langword="null"/>，提供后可启用含属主名在内的类级上下文。</para></param>
    /// <param name="options">Emission options; <see langword="null"/> uses <c>DecompileOptions.Default</c>.
    /// <para>输出选项；为 <see langword="null"/> 时使用 <c>DecompileOptions.Default</c>。</para></param>
    /// <returns>Rendered source of the method, built with the whole-DEX overload index cached for the file.
    /// <para>使用按文件缓存的整份 DEX 重载索引生成的方法源码。</para></returns>
    /// <exception cref="ArgumentNullException"><paramref name="dex"/> or <paramref name="method"/> is null.
    /// <para><paramref name="dex"/> 或 <paramref name="method"/> 为 null。</para></exception>
    public static string DecompileMethod(DexFile dex, EncodedMethod method, ClassDefinition? cls = null, DecompileOptions? options = null)
    {
        ArgumentNullException.ThrowIfNull(dex);
        ArgumentNullException.ThrowIfNull(method);
        options ??= DecompileOptions.Default;
        return JavaCodegen.RenderMethod(dex, method, cls, CachedResolver(dex), options);
    }

    private static MethodResolver CachedResolver(DexFile dex)
    {
        var version = new IndexVersion(dex.Classes.Count, dex.Methods.Count, dex.Protos.Count, dex.Types.Count, dex.Strings.Count);
        return Indexes.GetValue(dex, _ => new CachedIndex(new MethodResolver(dex), version)).Resolver(dex, version);
    }

    private readonly record struct IndexVersion(int Classes, int Methods, int Protos, int Types, int Strings);

    private sealed class CachedIndex(MethodResolver resolver, IndexVersion version)
    {
        private readonly Lock _gate = new();
        private MethodResolver _resolver = resolver;
        private IndexVersion _version = version;

        public MethodResolver Resolver(DexFile dex, IndexVersion version)
        {
            lock (_gate)
            {
                if (_version != version)
                {
                    _resolver = new MethodResolver(dex);
                    _version = version;
                }
                return _resolver;
            }
        }
    }
}