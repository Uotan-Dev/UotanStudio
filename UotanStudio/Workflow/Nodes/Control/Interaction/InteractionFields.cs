using System.Globalization;
using UotanStudio.Pipeline.Projects.Interactions;
using UotanStudio.Workflow.Execution;
using UotanStudio.Workflow.Registry;

namespace UotanStudio.Workflow.Nodes;

internal static class InteractionFields
{
    private static readonly NodeInputDeclaration Kind = new("Kind", NodePortType.Text, "TextField")
    {
        Choices = ["TextField", "NumberField", "BooleanField", "ChoiceField", "MultiChoiceField",
            "FileField", "DirectoryField", "SavePathField"],
        IsConfiguration = true
    };

    /// <summary>Maps a field element kind to the port type its value is carried on.
    /// <para>把字段元素种类映射到其取值所用的端口类型。</para></summary>
    /// <param name="kind">The declared field kind. <para>声明的字段种类。</para></param>
    /// <returns>The port type for that kind's value. <para>该种类取值对应的端口类型。</para></returns>
    internal static NodePortType FieldType(InteractionElementKind kind) => kind switch
    {
        InteractionElementKind.NumberField => NodePortType.Number,
        InteractionElementKind.BooleanField => NodePortType.Boolean,
        InteractionElementKind.MultiChoiceField => NodePortType.TextList,
        InteractionElementKind.DirectoryField => NodePortType.DirectoryPath,
        InteractionElementKind.FileField or InteractionElementKind.SavePathField => NodePortType.FilePath,
        _ => NodePortType.Text
    };

    internal static InteractionElementDescriptor Field() => new()
    {
        TypeKey = "UI.Field.Create",
        DeclarePorts = node =>
        {
            node.In(Kind);
            node.In(new NodeInputDeclaration("Field ID", NodePortType.Text, Guid.NewGuid().ToString("N")) { IsConfiguration = true });
            node.In(new NodeInputDeclaration("Label", NodePortType.Text, string.Empty));
            node.In(new NodeInputDeclaration("Description", NodePortType.Text, string.Empty));
            node.In(new NodeInputDeclaration("Required", NodePortType.Boolean, false));
            node.In(new NodeInputDeclaration("Max Length", NodePortType.Number, 4096d));
            node.In(new NodeInputDeclaration("Default", NodePortType.Text, string.Empty));
            node.In(new NodeInputDeclaration("Options", NodePortType.Text, string.Empty)
            {
                Multiline = true,
                VisibleWhen = NodePortVisibility.MayEqualAny(Kind, "ChoiceField", "MultiChoiceField")
            });
            node.In(new NodeInputDeclaration("Minimum", NodePortType.Text, string.Empty)
            {
                VisibleWhen = NodePortVisibility.MayEqualAny(Kind, "NumberField")
            });
            node.In(new NodeInputDeclaration("Maximum", NodePortType.Text, string.Empty)
            {
                VisibleWhen = NodePortVisibility.MayEqualAny(Kind, "NumberField")
            });
            node.In(new NodeInputDeclaration("Sensitive", NodePortType.Boolean, false));
            node.In(new NodeInputDeclaration("Visible When", NodePortType.Record));
            node.In(new NodeInputDeclaration("Enabled When", NodePortType.Record));
            node.In(new NodeInputDeclaration("Required When", NodePortType.Record));
            node.Out(new NodeOutputDeclaration("Component", NodePortType.UiComponent));

            var kindPort = node.Input.Single(port => port.Title == "Kind");
            var defaultPort = node.Input.Single(port => port.Title == "Default");
            var sensitivePort = node.Input.Single(port => port.Title == "Sensitive");
            void SetDefaultType(InteractionElementKind kind)
            {
                var type = FieldType(kind);
                defaultPort.IsDirectoryPath = type == NodePortType.DirectoryPath;
                defaultPort.PortType = NodePortSemantics.PresentationType(type);
            }

            SetDefaultType(InteractionElements.ParseKind(KindText(kindPort)));
            kindPort.PropertyChanged += (_, args) =>
            {
                if (args.PropertyName == nameof(NodeConnectorViewModel.InitialValue)
                    && kindPort.InitialValue is string value
                    && Enum.TryParse<InteractionElementKind>(value, out var kind))
                {
                    SetDefaultType(kind);
                }
            };
            sensitivePort.PropertyChanged += (_, args) =>
            {
                if (args.PropertyName == nameof(NodeConnectorViewModel.InitialValue))
                {
                    defaultPort.IsSensitive = sensitivePort.InitialValue is true;
                }
            };
        },
        Execute = ExecuteFieldAsync
    };

    private static string KindText(NodeConnectorViewModel port) =>
        Convert.ToString(port.InitialValue, CultureInfo.InvariantCulture) ?? string.Empty;

    internal static InteractionElementDescriptor Condition() => new()
    {
        TypeKey = "UI.Condition.Equals",
        DeclarePorts = node =>
        {
            node.In(new NodeInputDeclaration("Field ID", NodePortType.Text, string.Empty));
            node.In(new NodeInputDeclaration("Expected", NodePortType.Text, string.Empty));
            node.In(new NodeInputDeclaration("Value Type", NodePortType.Text, "Text") { Choices = ["Text", "Number", "Boolean"] });
            node.Out(new NodeOutputDeclaration("Condition", NodePortType.Record));
        },
        Execute = ExecuteConditionAsync
    };

    private static Task ExecuteFieldAsync(InteractionNodeViewModel node, INodeExecutionContext context)
    {
        _ = context;
        var kind = InteractionElements.ParseKind(node.Text("Kind"));
        node.WriteOutput("Component", new InteractionElement
        {
            Id = node.Text("Field ID"),
            Kind = kind,
            Label = node.Text("Label"),
            Description = node.Text("Description"),
            Required = node.Bool("Required"),
            Sensitive = node.Bool("Sensitive"),
            MaxLength = node.ReadMaximumLength(),
            DefaultValue = InteractionNodeViewModel.Value(node.ReadInput("Default"), kind switch
            {
                InteractionElementKind.NumberField => "Number",
                InteractionElementKind.BooleanField => "Boolean",
                InteractionElementKind.MultiChoiceField => "List",
                _ => "Text"
            }),
            Options = node.Text("Options").Split('\n', StringSplitOptions.TrimEntries | StringSplitOptions.RemoveEmptyEntries),
            Minimum = node.OptionalNumber("Minimum"),
            Maximum = node.OptionalNumber("Maximum"),
            VisibleWhen = node.ReadInput("Visible When") as InteractionCondition,
            EnabledWhen = node.ReadInput("Enabled When") as InteractionCondition,
            RequiredWhen = node.ReadInput("Required When") as InteractionCondition
        });
        return Task.CompletedTask;
    }

    private static Task ExecuteConditionAsync(InteractionNodeViewModel node, INodeExecutionContext context)
    {
        _ = context;
        node.WriteOutput("Condition", new InteractionCondition
        {
            FieldId = node.Text("Field ID"),
            EqualsValue = InteractionNodeViewModel.Value(node.ReadInput("Expected"), node.Text("Value Type"))
        });
        return Task.CompletedTask;
    }
}