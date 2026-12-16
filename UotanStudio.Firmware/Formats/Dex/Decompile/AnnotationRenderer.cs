using System.Text;
using UotanStudio.Firmware.Formats.Dex.Models;

namespace UotanStudio.Firmware.Formats.Dex.Decompile;

/// <summary>
/// Renders DEX annotations as readable Java-style annotation lines and builds Java expressions for
/// encoded values used by static field initializers.
/// <para>把 DEX 注解渲染为可读的 Java 风格注解行，并为静态字段初值使用的编码值构建 Java 表达式。</para>
/// </summary>
internal static class AnnotationRenderer
{
    private const string OverrideDescriptor = "Ldalvik/annotation/Override;";
    private const string JavaOverrideDescriptor = "Ljava/lang/Override;";
    private const string SuppressWarningsDescriptor = "Ljava/lang/SuppressWarnings;";
    private const string DeprecatedDescriptor = "Ljava/lang/Deprecated;";
    private const string ThrowsDescriptor = "Ldalvik/annotation/Throws;";
    private const string SignatureDescriptor = "Ldalvik/annotation/Signature;";
    private const string InnerClassDescriptor = "Ldalvik/annotation/InnerClass;";
    private const string EnclosingClassDescriptor = "Ldalvik/annotation/EnclosingClass;";
    private const string EnclosingMethodDescriptor = "Ldalvik/annotation/EnclosingMethod;";
    private const string MemberClassesDescriptor = "Ldalvik/annotation/MemberClasses;";

    /// <summary>Returns the annotation set applied to a class. <para>返回应用于类的注解集。</para></summary>
    /// <param name="cls">Class definition to inspect. <para>要检查的类定义。</para></param>
    /// <returns>The class annotation set, or <see langword="null"/> when the class has none.
    /// <para>类注解集；类没有注解时为 <see langword="null"/>。</para></returns>
    internal static AnnotationSet? ClassAnnotations(ClassDefinition cls) => cls.Annotations?.ClassAnnotations;

    /// <summary>Returns the annotation set attached to one field. <para>返回附加到单个字段的注解集。</para></summary>
    /// <param name="cls">Declaring class definition. <para>声明类定义。</para></param>
    /// <param name="fieldIndex">Field identifier index. <para>字段标识符索引。</para></param>
    /// <returns>The matching set, or <see langword="null"/> when the field has no annotations.
    /// <para>匹配的集合；字段没有注解时为 <see langword="null"/>。</para></returns>
    internal static AnnotationSet? FieldAnnotations(ClassDefinition cls, int fieldIndex)
    {
        if (cls.Annotations is null)
        {
            return null;
        }

        foreach (var row in cls.Annotations.FieldAnnotations)
        {
            if (row.FieldIndex == fieldIndex)
            {
                return row.Annotations;
            }
        }

        return null;
    }

    /// <summary>Returns the annotation set attached to one method. <para>返回附加到单个方法的注解集。</para></summary>
    /// <param name="cls">Declaring class definition. <para>声明类定义。</para></param>
    /// <param name="methodIndex">Method identifier index. <para>方法标识符索引。</para></param>
    /// <returns>The matching set, or <see langword="null"/> when the method has no annotations.
    /// <para>匹配的集合；方法没有注解时为 <see langword="null"/>。</para></returns>
    internal static AnnotationSet? MethodAnnotations(ClassDefinition cls, int methodIndex)
    {
        if (cls.Annotations is null)
        {
            return null;
        }

        foreach (var row in cls.Annotations.MethodAnnotations)
        {
            if (row.MethodIndex == methodIndex)
            {
                return row.Annotations;
            }
        }

        return null;
    }

    /// <summary>Returns the per-parameter annotation sets of one method.
    /// <para>返回单个方法按参数组织的注解集。</para></summary>
    /// <param name="cls">Declaring class definition. <para>声明类定义。</para></param>
    /// <param name="methodIndex">Method identifier index. <para>方法标识符索引。</para></param>
    /// <returns>The parameter annotation list, or <see langword="null"/> when the method has none.
    /// <para>参数注解列表；方法没有参数注解时为 <see langword="null"/>。</para></returns>
    internal static AnnotationSetRefList? ParameterAnnotations(ClassDefinition cls, int methodIndex)
    {
        if (cls.Annotations is null)
        {
            return null;
        }

        foreach (var row in cls.Annotations.ParameterAnnotations)
        {
            if (row.MethodIndex == methodIndex)
            {
                return row.Parameters;
            }
        }

        return null;
    }

    /// <summary>Appends each annotation of a set as its own indented line.
    /// <para>把集合中的每个注解各作为一行按缩进追加。</para></summary>
    /// <param name="sb">Builder receiving the annotation lines. <para>接收注解行的构建器。</para></param>
    /// <param name="dex">DEX model used for string, type and field lookups.
    /// <para>用于字符串、类型与字段查找的 DEX 模型。</para></param>
    /// <param name="set">Annotation set to render; <see langword="null"/> or empty emits nothing.
    /// <para>要渲染的注解集；为 <see langword="null"/> 或空时不输出内容。</para></param>
    /// <param name="indent">Indentation level counted in four-space blocks.
    /// <para>以四个空格为一级的缩进层级。</para></param>
    internal static void AppendLines(StringBuilder sb, DexFile dex, AnnotationSet? set, int indent)
    {
        if (set is null || set.IsEmpty)
        {
            return;
        }

        foreach (var item in set.Annotations)
        {
            for (var i = 0; i < indent; i++)
            {
                sb.Append("    ");
            }

            sb.Append(RenderAnnotation(dex, item)).AppendLine();
        }
    }

    /// <summary>Renders the annotations of a set inline for a parameter list.
    /// <para>把注解集中的注解内联渲染，用于参数列表。</para></summary>
    /// <param name="dex">DEX model used for lookups. <para>用于查找的 DEX 模型。</para></param>
    /// <param name="set">Annotation set, or <see langword="null"/>. <para>注解集，或 <see langword="null"/>。</para></param>
    /// <returns>Space-separated inline annotations, or <see langword="null"/> when none can be rendered.
    /// <para>以空格分隔的内联注解；没有可渲染的注解时为 <see langword="null"/>。</para></returns>
    internal static string? RenderInline(DexFile dex, AnnotationSet? set)
    {
        if (set is null || set.IsEmpty)
        {
            return null;
        }

        var parts = new List<string>(set.Annotations.Count);
        foreach (var item in set.Annotations)
        {
            var text = RenderCore(dex, item);
            if (text is not null)
            {
                parts.Add(text);
            }
        }

        return parts.Count == 0 ? null : string.Join(' ', parts);
    }

    /// <summary>Renders one annotation, falling back to a deterministic comment when a value cannot be
    /// represented. <para>渲染单个注解；值无法表示时回退为确定性注释。</para></summary>
    /// <param name="dex">DEX model used for lookups. <para>用于查找的 DEX 模型。</para></param>
    /// <param name="item">Annotation to render. <para>要渲染的注解。</para></param>
    /// <returns>An <c>@Type(...)</c> line, or a <c>// decompiler:</c> comment line.
    /// <para><c>@Type(...)</c> 行，或 <c>// decompiler:</c> 注释行。</para></returns>
    internal static string RenderAnnotation(DexFile dex, AnnotationItem item)
        => RenderCore(dex, item) ?? Fallback(dex, item);

    private static string Fallback(DexFile dex, AnnotationItem item)
        => "// decompiler: annotation @" + dex.FormatType(item.TypeIndex) + " omitted (unsupported value)";

    private static string? RenderCore(DexFile dex, AnnotationItem item)
    {
        var descriptor = dex.GetType(item.TypeIndex) ?? string.Empty;
        switch (descriptor)
        {
            case OverrideDescriptor:
            case JavaOverrideDescriptor:
                return "@Override";
            case SuppressWarningsDescriptor:
                {
                    var values = ElementText(dex, item, "value");
                    return values is null ? "@SuppressWarnings" : "@SuppressWarnings(" + values + ")";
                }
            case DeprecatedDescriptor:
                {
                    var elements = RenderElementList(dex, item);
                    if (elements is null)
                    {
                        return null;
                    }

                    return elements.Length == 0 ? "@Deprecated" : "@Deprecated(" + elements + ")";
                }
            case ThrowsDescriptor:
                {
                    var values = ElementText(dex, item, "value");
                    return values is null ? "@Throws" : "@Throws(" + values + ")";
                }
            case SignatureDescriptor:
                {
                    var values = ElementText(dex, item, "value");
                    return values is null ? "@Signature" : "@Signature(" + values + ")";
                }
            case InnerClassDescriptor:
                {
                    var name = ElementText(dex, item, "name");
                    var accessFlags = ElementText(dex, item, "accessFlags");
                    if (name is null || accessFlags is null)
                    {
                        return null;
                    }

                    return "@InnerClass(name = " + name + ", accessFlags = " + accessFlags + ")";
                }
            case EnclosingClassDescriptor:
                {
                    var value = ElementText(dex, item, "value");
                    return value is null ? null : "@EnclosingClass(" + value + ")";
                }
            case EnclosingMethodDescriptor:
                {
                    var value = ElementText(dex, item, "value");
                    return value is null ? null : "@EnclosingMethod(" + value + ")";
                }
            case MemberClassesDescriptor:
                {
                    var value = ElementText(dex, item, "value");
                    return value is null ? null : "@MemberClasses(" + value + ")";
                }
            default:
                return RenderGeneric(dex, item);
        }
    }

    private static string? RenderGeneric(DexFile dex, AnnotationItem item)
    {
        var typeName = dex.FormatType(item.TypeIndex);
        if (item.Elements.Count == 0)
        {
            return "@" + typeName;
        }

        var elements = RenderElementList(dex, item);
        return elements is null ? null : "@" + typeName + "(" + elements + ")";
    }

    private static string? RenderElementList(DexFile dex, AnnotationItem item)
    {
        var parts = new List<string>(item.Elements.Count);
        foreach (var element in item.Elements)
        {
            var name = dex.GetString(element.NameIndex) ?? "?";
            var value = RenderValueString(dex, element.Value);
            if (value is null)
            {
                return null;
            }

            parts.Add(name + " = " + value);
        }

        return string.Join(", ", parts);
    }

    private static string? ElementText(DexFile dex, AnnotationItem item, string name)
    {
        foreach (var element in item.Elements)
        {
            if (dex.GetString(element.NameIndex) == name)
            {
                return RenderValueString(dex, element.Value);
            }
        }

        return null;
    }

    private static string? RenderValueString(DexFile dex, EncodedValue value)
    {
        if (value.Type == EncodedValueType.Array)
        {
            var items = value.AsArray();
            if (items is null)
            {
                return null;
            }

            var parts = new List<string>(items.Length);
            foreach (var item in items)
            {
                var text = RenderValueString(dex, item);
                if (text is null)
                {
                    return null;
                }

                parts.Add(text);
            }

            return "{ " + string.Join(", ", parts) + " }";
        }

        return ValueExpression(dex, value, declaredType: null)?.ToString();
    }

    /// <summary>Builds a Java expression for an encoded value, or <see langword="null"/> when the value
    /// kind cannot be represented. <para>为编码值构建 Java 表达式；值类型无法表示时返回
    /// <see langword="null"/>。</para></summary>
    /// <param name="dex">DEX model used for lookups. <para>用于查找的 DEX 模型。</para></param>
    /// <param name="value">Encoded value to convert. <para>要转换的编码值。</para></param>
    /// <param name="declaredType">Readable declared type of the target, used to pick array element types.
    /// <para>目标的可读声明类型，用于确定数组元素类型。</para></param>
    /// <returns>The expression node, or <see langword="null"/> for unsupported value kinds.
    /// <para>表达式节点；不受支持的值类型返回 <see langword="null"/>。</para></returns>
    internal static JavaExpr? ValueExpression(DexFile dex, EncodedValue value, string? declaredType)
    {
        switch (value.Type)
        {
            case EncodedValueType.Boolean:
                return new LiteralExpr(value.AsBoolean() ? 1 : 0, "boolean");
            case EncodedValueType.Byte:
            case EncodedValueType.Short:
            case EncodedValueType.Int:
                return new LiteralExpr(value.AsInt());
            case EncodedValueType.Char:
                return new LiteralExpr(value.AsInt(), "char");
            case EncodedValueType.Long:
                return new LiteralExpr(value.AsLong(), "long");
            case EncodedValueType.Float when value.Value is float single:
                return new LiteralExpr(unchecked((long)(uint)BitConverter.SingleToInt32Bits(single)), "float");
            case EncodedValueType.Double when value.Value is double number:
                return new LiteralExpr(BitConverter.DoubleToInt64Bits(number), "double");
            case EncodedValueType.String:
                return new StringExpr(dex.GetString(value.AsIndex()) ?? string.Empty);
            case EncodedValueType.Type when dex.GetType(value.AsIndex()) is not null:
                return new ClassLiteralExpr(dex.FormatType(value.AsIndex()));
            case EncodedValueType.Null:
                return NullExpr.Instance;
            case EncodedValueType.Enum:
            case EncodedValueType.Field:
                return FieldExpression(dex, value.AsIndex());
            case EncodedValueType.Method:
                {
                    var reference = MethodReference(dex, value.AsIndex());
                    return reference is null ? null : new RawExpr(reference);
                }
            case EncodedValueType.Annotation when value.Value is AnnotationItem annotation:
                {
                    var text = RenderCore(dex, annotation);
                    return text is null ? null : new RawExpr(text);
                }
            case EncodedValueType.Array:
                return BuildArray(dex, value, RemoveArraySuffix(declaredType ?? "java.lang.Object[]"));
            default:
                return null;
        }
    }

    private static JavaExpr? BuildArray(DexFile dex, EncodedValue value, string elementType)
    {
        var items = value.AsArray();
        if (items is null)
        {
            return null;
        }

        var array = new NewArrayExpr(elementType, size: null);
        foreach (var item in items)
        {
            var element = item.Type == EncodedValueType.Array
                ? BuildArray(dex, item, RemoveArraySuffix(elementType))
                : ValueExpression(dex, item, declaredType: null);
            if (element is null)
            {
                return null;
            }

            array.Initializers.Add(element);
        }

        return array;
    }

    private static JavaExpr? FieldExpression(DexFile dex, int fieldIndex)
    {
        var field = dex.GetField(fieldIndex);
        if (field is null)
        {
            return null;
        }

        return new FieldExpr(null, dex.FormatType(field.ClassIndex), dex.GetString(field.NameIndex), dex.FormatType(field.TypeIndex), isStatic: true);
    }

    private static string? MethodReference(DexFile dex, int methodIndex)
    {
        var method = dex.GetMethod(methodIndex);
        if (method is null)
        {
            return null;
        }

        return dex.FormatType(method.ClassIndex) + "::" + dex.GetString(method.NameIndex);
    }

    private static string RemoveArraySuffix(string type)
        => type.EndsWith("[]", StringComparison.Ordinal) ? type[..^2] : type;
}

/// <summary>
/// Expression node that emits pre-rendered text verbatim, used for readable constructs that have no
/// dedicated Java expression node such as method references and nested annotations.
/// <para>原样输出预渲染文本的表达式节点，用于方法引用与嵌套注解等没有专用 Java 表达式节点的可读构造。</para>
/// </summary>
internal sealed class RawExpr : JavaExpr
{
    /// <summary>Pre-rendered text emitted by <see cref="WriteTo"/>.
    /// <para>由 <see cref="WriteTo"/> 输出的预渲染文本。</para></summary>
    public string Text { get; }

    /// <summary>Creates a raw text expression. <para>创建原始文本表达式。</para></summary>
    /// <param name="text">Text to emit verbatim. <para>要原样输出的文本。</para></param>
    public RawExpr(string text) => Text = text;

    /// <summary>Writes the stored text. <para>写出已存文本。</para></summary>
    /// <param name="sb">Builder receiving the text. <para>接收文本的构建器。</para></param>
    public override void WriteTo(StringBuilder sb) => sb.Append(Text);
}