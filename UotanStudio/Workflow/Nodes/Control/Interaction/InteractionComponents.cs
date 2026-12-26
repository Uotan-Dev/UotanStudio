using System.Globalization;
using UotanStudio.Pipeline.Projects.Interactions;
using UotanStudio.Workflow.Execution;
using UotanStudio.Workflow.Registry;

namespace UotanStudio.Workflow.Nodes;

internal static class InteractionComponents
{
    private static readonly NodeInputDeclaration ContentKind = new("Kind", NodePortType.Text, "Text")
    {
        Choices = ["Text", "Divider", "Image"],
        IsConfiguration = true
    };

    private static readonly NodeInputDeclaration LayoutKind = new("Kind", NodePortType.Text, "Row")
    {
        Choices = ["Row", "Column", "Group", "Pages"],
        IsConfiguration = true
    };

    internal static InteractionElementDescriptor Content() => new()
    {
        TypeKey = "UI.Content.Create",
        DeclarePorts = node =>
        {
            node.In(ContentKind);
            node.In(new NodeInputDeclaration("Text", NodePortType.Text, string.Empty)
            {
                Multiline = true,
                VisibleWhen = NodePortVisibility.MayEqualAny(ContentKind, "Text")
            });
            node.In(new NodeInputDeclaration("Path", NodePortType.Path, string.Empty)
            {
                VisibleWhen = NodePortVisibility.MayEqualAny(ContentKind, "Image")
            });
            node.Out(new NodeOutputDeclaration("Component", NodePortType.UiComponent));
        },
        Execute = ExecuteContentAsync
    };

    internal static InteractionElementDescriptor Collect() => new()
    {
        TypeKey = "UI.Field.Collect",
        DeclarePorts = node =>
        {
            node.In(new NodeInputDeclaration("Template", NodePortType.UiComponent) { Required = true });
            node.In(new NodeInputDeclaration("Duplicate", NodePortType.Number, 1d));
            node.Out(new NodeOutputDeclaration("Component", NodePortType.UiComponent));
        },
        Execute = ExecuteCollectAsync
    };

    internal static InteractionElementDescriptor Items() => new()
    {
        TypeKey = "UI.Items.Create",
        DeclarePorts = node =>
        {
            node.In(new NodeInputDeclaration("Source Field", NodePortType.Text, string.Empty) { Required = true });
            node.In(new NodeInputDeclaration("Content", NodePortType.UiComponent) { Required = true });
            node.Out(new NodeOutputDeclaration("Component", NodePortType.UiComponent));
        },
        Execute = ExecuteItemsAsync
    };

    internal static InteractionElementDescriptor Layout() => new()
    {
        TypeKey = "UI.Layout.Create",
        DeclarePorts = node =>
        {
            node.In(LayoutKind);
            node.In(new NodeInputDeclaration("Label", NodePortType.Text, string.Empty));
            node.In(new NodeInputDeclaration("First", NodePortType.UiComponent));
            node.In(new NodeInputDeclaration("Second", NodePortType.UiComponent));
            node.Out(new NodeOutputDeclaration("Component", NodePortType.UiComponent));
        },
        Execute = ExecuteLayoutAsync
    };

    private static Task ExecuteCollectAsync(InteractionNodeViewModel node, INodeExecutionContext context)
    {
        _ = context;
        var template = node.ReadInput("Template") as InteractionElement
            ?? throw new InvalidDataException("The collect node needs a template component.");
        var duplicate = (int)Math.Clamp(Math.Truncate(Convert.ToDouble(node.ReadInput("Duplicate"), CultureInfo.InvariantCulture)), 1d, 256d);
        List<InteractionElement> children = [];
        for (var index = 0; index < duplicate; index++)
        {
            children.Add(index == 0 ? template : WithSuffix(template, index.ToString(CultureInfo.InvariantCulture)));
        }
        node.WriteOutput("Component", new InteractionElement
        {
            Id = node.InstanceId,
            Kind = InteractionElementKind.Column,
            Children = [.. children]
        });
        return Task.CompletedTask;
    }

    private static Task ExecuteItemsAsync(InteractionNodeViewModel node, INodeExecutionContext context)
    {
        _ = context;
        var content = node.ReadInput("Content") as InteractionElement
            ?? throw new InvalidDataException("The items node needs a content component.");
        node.WriteOutput("Component", new InteractionElement
        {
            Id = node.InstanceId,
            Kind = InteractionElementKind.Items,
            Label = node.Text("Source Field"),
            Children = [content]
        });
        return Task.CompletedTask;
    }

    /// <summary>Clones an element tree while appending a stable occurrence suffix to every derived id.
    /// <para>克隆元素树，并为每个派生 id 追加稳定的出现序号后缀。</para>
    /// </summary>
    /// <param name="element">The element to clone. <para>要克隆的元素。</para></param>
    /// <param name="suffix">Occurrence suffix appended to ids. <para>追加到 id 的出现序号后缀。</para></param>
    /// <returns>The cloned element with suffixed ids. <para>带后缀 id 的克隆元素。</para></returns>
    private static InteractionElement WithSuffix(InteractionElement element, string suffix) => element with
    {
        Id = element.Id + "#" + suffix,
        Children = [.. element.Children.Select(child => WithSuffix(child, suffix))]
    };

    private static Task ExecuteLayoutAsync(InteractionNodeViewModel node, INodeExecutionContext context)
    {
        _ = context;
        object?[] inputs = [node.ReadInput("First"), node.ReadInput("Second")];
        var children = inputs.OfType<InteractionElement>().ToArray();
        node.WriteOutput("Component", new InteractionElement
        {
            Id = node.InstanceId,
            Kind = InteractionElements.ParseKind(node.Text("Kind")),
            Label = node.Text("Label"),
            Children = children
        });
        return Task.CompletedTask;
    }

    private static Task ExecuteContentAsync(InteractionNodeViewModel node, INodeExecutionContext context)
    {
        context.CancellationToken.ThrowIfCancellationRequested();
        var kind = InteractionElements.ParseKind(node.Text("Kind"));
        if (kind == InteractionElementKind.Image)
        {
            if (node.ReadInput("Path") is not byte[] data)
            {
                throw new InvalidDataException("Interaction images require direct image bytes. File paths and file artifacts are not supported.");
            }
            if (data.Length is <= 0 or > 8 * 1024 * 1024)
            {
                throw new InvalidDataException("An interaction image must be between 1 byte and 8 MiB.");
            }
            node.WriteOutput("Component", new InteractionElement { Id = node.InstanceId, Kind = kind, ImageData = data });
        }
        else
        {
            node.WriteOutput("Component", new InteractionElement { Id = node.InstanceId, Kind = kind, Label = node.Text("Text") });
        }
        return Task.CompletedTask;
    }
}