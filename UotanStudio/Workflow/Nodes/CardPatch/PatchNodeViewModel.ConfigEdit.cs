using System.Globalization;
using UotanStudio.Firmware.Shared.Patching;

namespace UotanStudio.Workflow.Nodes;

public sealed partial class PatchNodeViewModel
{
    /// <summary>
    /// Dispatches the unified configuration editor by its Format and Operation inputs. The format selects the addressing
    /// model and the underlying patch API, so one node edits every supported configuration file without a per-file node
    /// type; <c>auto</c> detects the format from the text and fails with an explicit message when nothing is recognised.
    /// <para>按 Format 与 Operation 输入分派统一配置编辑器。格式决定寻址模型与底层补丁 API，因此单个节点即可编辑全部
    /// 受支持的配置文件，无需为每种文件单独设节点类型；<c>auto</c> 从文本探测格式，无法识别时以明确报错要求手动指定。</para>
    /// </summary>
    private void ExecuteConfigEdit(CancellationToken token)
    {
        var format = ConfigFormatOf();
        var operation = Text("Operation").Trim();
        switch (format)
        {
            case "xml":
                ExecuteXmlConfig(operation);
                return;
            case "json":
                ExecuteJsonConfig(token, operation);
                return;
            case "ini":
                ExecuteIniConfig(token, operation);
                return;
            case "prop":
                ExecutePropertyConfig(operation);
                return;
            case "fstab":
                ExecuteFstabConfig(token, operation);
                return;
            case "initrc":
                ExecuteInitRcConfig(token, operation);
                return;
            case "text":
                ExecuteTextConfig(token, operation);
                return;
            default:
                throw new InvalidDataException($"Unsupported configuration format '{format}'.");
        }
    }

    /// <summary>
    /// Resolves the effective format, detecting it from the configuration text while <c>Format</c> stays on <c>auto</c>.
    /// <para>解析生效格式；<c>Format</c> 停留在 <c>auto</c> 时从配置文本探测。</para>
    /// </summary>
    /// <returns>The resolved lower-case format name. <para>解析出的全小写格式名称。</para></returns>
    /// <exception cref="InvalidDataException">
    /// Thrown when <c>auto</c> cannot recognise the text, so the user has to name the format explicitly.
    /// <para><c>auto</c> 无法识别文本时抛出，此时用户必须显式指定格式。</para>
    /// </exception>
    private string ConfigFormatOf()
    {
        var configured = PatchConfigFormat.Normalize(Text("Format"));
        if (configured != PatchConfigFormat.Auto)
        {
            return configured;
        }
        return PatchConfigFormat.Detect(Text("Text"))
            ?? throw new InvalidDataException(TextLocalized("Node_Patch_ConfigFormatUndetected"));
    }

    private void ExecuteJsonConfig(CancellationToken token, string operation)
    {
        RequireConfigOperation("json", operation, "Query", "Set", "Delete");
        var text = Text("Text");
        var target = Text("Target");
        if (IsConfigOperation(operation, "Query"))
        {
            var value = JsonPatch.Read(text, target, token);
            WriteOutput("Value", value ?? string.Empty);
            WriteOutput("Exists", value is not null);
            return;
        }
        SetResult(JsonPatch.Apply(text, target, Text("Value"), IsConfigOperation(operation, "Delete"),
            Boolean("Check Old Value"), Text("Expected Old Value"), Boolean("Allow Create"), token));
    }

    private void ExecuteIniConfig(CancellationToken token, string operation)
    {
        RequireConfigOperation("ini", operation, "Query", "Set", "Delete");
        var text = Text("Text");
        var section = Text("Section");
        var key = Text("Key");
        if (IsConfigOperation(operation, "Query"))
        {
            var value = IniPatch.Read(text, section, key, token);
            WriteOutput("Value", value ?? string.Empty);
            WriteOutput("Exists", value is not null);
            return;
        }
        SetResult(IniPatch.Apply(text, section, key, Text("Value"), IsConfigOperation(operation, "Delete"),
            Boolean("Check Old Value"), Text("Expected Old Value"), Boolean("Allow Create"), token));
    }

    private void ExecutePropertyConfig(string operation)
    {
        RequireConfigOperation("prop", operation, "Query", "Set", "Delete");
        var text = Text("Text");
        var key = Text("Key");
        if (IsConfigOperation(operation, "Query"))
        {
            var value = AndroidPropertyPatch.Read(text, key);
            WriteOutput("Value", value ?? string.Empty);
            WriteOutput("Exists", value is not null);
            return;
        }
        SetResult(AndroidPropertyPatch.Apply(text, key, Text("Value"), IsConfigOperation(operation, "Delete"),
            Boolean("Check Old Value"), Text("Expected Old Value"), Boolean("Allow Create")));
    }

    private void ExecuteXmlConfig(string operation)
    {
        RequireConfigOperation("xml", operation, "Query", "Set", "SetValue", "SetAttribute", "AppendElement", "Delete");
        var text = Text("Text");
        var xpath = Text("XPath");
        var namespaces = Text("Namespaces");
        if (IsConfigOperation(operation, "Query"))
        {
            var values = XmlPatch.Query(text, xpath, namespaces, Count());
            WriteOutput("Values", values);
            WriteOutput("Value", values.Count == 1 ? values[0] : null);
            WriteOutput("Count", values.Count);
            return;
        }
        SetResult(XmlPatch.Apply(text, xpath, namespaces, XmlOperationOf(operation), Text("Value"),
            Text("Attribute Name"), Count(), Boolean("Check Old Value"), Text("Expected Old Value")));
    }

    /// <summary>
    /// Maps the unified operation onto the XML operation it performs.
    /// <para>把统一操作映射为它实际执行的 XML 操作。</para>
    /// </summary>
    /// <param name="operation">The validated unified operation. <para>已校验的统一操作。</para></param>
    /// <returns>The matching XML operation. <para>匹配的 XML 操作。</para></returns>
    private static XmlPatchOperation XmlOperationOf(string operation) => operation switch
    {
        var value when IsConfigOperation(value, "Set") || IsConfigOperation(value, "SetValue") => XmlPatchOperation.SetValue,
        var value when IsConfigOperation(value, "SetAttribute") => XmlPatchOperation.SetAttribute,
        var value when IsConfigOperation(value, "AppendElement") => XmlPatchOperation.AppendElement,
        _ => XmlPatchOperation.Delete
    };

    private void ExecuteFstabConfig(CancellationToken token, string operation)
    {
        RequireConfigOperation("fstab", operation, "Query", "Add", "Set", "SetValue", "SetFlag", "DeleteFlag", "DeleteEntry");
        var text = Text("Text");
        var mountPoint = Text("Mount Point");
        var fileSystem = Text("File System Type");
        if (IsConfigOperation(operation, "Query"))
        {
            var values = FstabPatch.Read(text, mountPoint, fileSystem, FstabFieldOf(), Count(), token);
            WriteOutput("Values", values);
            WriteOutput("Value", values.Count == 1 ? values[0] : null);
            WriteOutput("Count", values.Count);
            return;
        }
        if (IsConfigOperation(operation, "Add"))
        {
            SetResult(FstabPatch.Add(text, Text("Block Device"), mountPoint, fileSystem,
                Text("Mount Options"), Text("Fs Mgr Flags"), token));
            return;
        }
        SetResult(FstabPatch.Apply(text, mountPoint, fileSystem, FstabFieldOf(), FstabOperationOf(operation),
            Text("Value"), Text("Flag Name"), Boolean("Check Old Value"), Text("Expected Old Value"), Count(), token));
    }

    private FstabField FstabFieldOf()
    {
        var value = TextOfPort("Field");
        return Enum.TryParse<FstabField>(value, out var field) && Enum.IsDefined(field)
            ? field
            : throw new InvalidDataException($"Unsupported fstab field '{value}'.");
    }

    /// <summary>
    /// Maps the unified operation onto the fstab operation it performs.
    /// <para>把统一操作映射为它实际执行的 fstab 操作。</para>
    /// </summary>
    /// <param name="operation">The validated unified operation. <para>已校验的统一操作。</para></param>
    /// <returns>The matching fstab operation. <para>匹配的 fstab 操作。</para></returns>
    private static FstabOperation FstabOperationOf(string operation) => operation switch
    {
        var value when IsConfigOperation(value, "Set") || IsConfigOperation(value, "SetValue") => FstabOperation.SetValue,
        var value when IsConfigOperation(value, "SetFlag") => FstabOperation.SetFlag,
        var value when IsConfigOperation(value, "DeleteFlag") => FstabOperation.DeleteFlag,
        _ => FstabOperation.DeleteEntry
    };

    private void ExecuteInitRcConfig(CancellationToken token, string operation)
    {
        RequireConfigOperation("initrc", operation,
            "Query", "Replace", "Delete", "EditArgument", "EditHeader", "AddSection", "AddCommand", "AddStatement", "FindReferences");
        if (IsConfigOperation(operation, "FindReferences"))
        {
            ExecuteInitRcFindReferences(token);
            return;
        }
        var text = Text("Text");
        if (IsConfigOperation(operation, "AddSection"))
        {
            SetResult(InitRcPatch.AddSection(text, Text("Section Text"), token));
            return;
        }
        var kind = InitRcSectionOf();
        var selector = Text("Selector");
        var sections = InitRcSectionCount();
        if (IsConfigOperation(operation, "Query"))
        {
            var values = InitRcPatch.Read(text, kind, selector, Text("Directive"), sections, Count(), token);
            WriteOutput("Values", values);
            WriteOutput("Value", values.Count == 1 ? values[0] : null);
            WriteOutput("Count", values.Count);
            return;
        }
        if (IsConfigOperation(operation, "AddCommand") || IsConfigOperation(operation, "AddStatement"))
        {
            SetResult(InitRcPatch.Add(text, kind, selector, Text("Statement"), IdentityArgumentCount(), sections, token,
                InitRcPlacementOf(), Text("Anchor Statement")));
            return;
        }
        if (IsConfigOperation(operation, "EditHeader"))
        {
            SetResult(InitRcPatch.ReplaceHeader(text, kind, selector, Text("Value"),
                Boolean("Check Old Value"), Text("Expected Old Value"), token));
            return;
        }
        if (IsConfigOperation(operation, "EditArgument"))
        {
            SetResult(InitRcPatch.EditArgument(text, kind, selector, Text("Directive"), ArgumentIndexOf(),
                Text("Value"), Boolean("Check Old Value"), Text("Expected Old Value"), sections, Count(), token));
            return;
        }
        SetResult(InitRcPatch.Apply(text, kind, selector, Text("Directive"),
            IsConfigOperation(operation, "Delete") ? InitRcOperation.Delete : InitRcOperation.Replace,
            Text("Value"), Boolean("Check Old Value"), Text("Expected Old Value"), sections, Count(), token));
    }

    private InitRcSection InitRcSectionOf()
    {
        var value = TextOfPort("Section Kind");
        return Enum.TryParse<InitRcSection>(value, out var kind) && Enum.IsDefined(kind)
            ? kind
            : throw new InvalidDataException($"Unsupported init.rc section kind '{value}'.");
    }

    private InitRcInsertion InitRcPlacementOf()
    {
        var value = TextOfPort("Placement");
        return Enum.TryParse<InitRcInsertion>(value, out var placement) && Enum.IsDefined(placement)
            ? placement
            : throw new InvalidDataException($"Unsupported init.rc insertion placement '{value}'.");
    }

    private int InitRcSectionCount()
    {
        var value = NumberOfPort("Expected Sections");
        return value is < 0 or > 100_000
            ? throw new InvalidDataException("Expected section count must be an integer between zero and 100000.")
            : value;
    }

    private int IdentityArgumentCount()
    {
        var value = NumberOfPort("Identity Arguments");
        return value is < 0 or > 1023
            ? throw new InvalidDataException("Identity argument count must be an integer between zero and 1023.")
            : value;
    }

    private int ArgumentIndexOf()
    {
        var value = NumberOfPort("Argument Index");
        return value is < 0 or > 1022
            ? throw new InvalidDataException("Argument index must be an integer between zero and 1022.")
            : value;
    }

    private void ExecuteTextConfig(CancellationToken token, string operation)
    {
        RequireConfigOperation("text", operation, "Replace", "Set", "Delete", "InsertBefore", "InsertAfter");
        var textOperation = operation switch
        {
            var value when IsConfigOperation(value, "Replace") || IsConfigOperation(value, "Set") => TextPatchOperation.Replace,
            var value when IsConfigOperation(value, "Delete") => TextPatchOperation.Delete,
            var value when IsConfigOperation(value, "InsertBefore") => TextPatchOperation.InsertBefore,
            _ => TextPatchOperation.InsertAfter
        };
        SetResult(TextPatch.Apply(Text("Text"), Text("Find"), Text("Replacement"), textOperation,
            Boolean("Regex"), Count(), token));
    }

    private static bool IsConfigOperation(string operation, string expected)
        => string.Equals(operation, expected, StringComparison.OrdinalIgnoreCase);

    /// <summary>
    /// Rejects an operation the selected format does not implement, so a mismatched pairing fails with the format named
    /// instead of silently performing a different edit.
    /// <para>拒绝所选格式未实现的操作，使不匹配的组合以指明格式的报错失败，而不是静默执行另一项修改。</para>
    /// </summary>
    /// <param name="format">The resolved format name. <para>解析出的格式名称。</para></param>
    /// <param name="operation">The requested operation. <para>请求的操作。</para></param>
    /// <param name="supported">Operations the format implements. <para>该格式实现的操作。</para></param>
    private static void RequireConfigOperation(string format, string operation, params ReadOnlySpan<string> supported)
    {
        foreach (var candidate in supported)
        {
            if (IsConfigOperation(operation, candidate))
            {
                return;
            }
        }

        throw new InvalidDataException($"Unsupported {format} configuration operation '{operation}'.");
    }

    private string TextOfPort(string title)
        => Convert.ToString(ReadInput(title), CultureInfo.InvariantCulture) ?? string.Empty;

    private int NumberOfPort(string title)
    {
        var value = Convert.ToDouble(ReadInput(title), CultureInfo.InvariantCulture);
        return !double.IsFinite(value) || value != Math.Truncate(value)
            ? throw new InvalidDataException($"'{title}' must be an integer.")
            : (int)value;
    }
}