using System.Globalization;
using UotanStudio.Pipeline.Projects.Interactions;
using UotanStudio.Services.Interactions;
using UotanStudio.Workflow.Execution;
using UotanStudio.Workflow.Registry;

namespace UotanStudio.Workflow.Nodes;

internal static class InteractionForms
{
    private static readonly NodeInputDeclaration DialogMode = new("Mode", NodePortType.Text, "Show")
    {
        Choices = ["Show", "Confirm"],
        IsConfiguration = true
    };

    internal static InteractionElementDescriptor Form() => new()
    {
        TypeKey = "UI.Form.Create",
        DeclarePorts = node =>
        {
            node.In(new NodeInputDeclaration("Title", NodePortType.Text, string.Empty));
            node.In(new NodeInputDeclaration("Content", NodePortType.UiComponent) { Required = true });
            node.In(new NodeInputDeclaration("Submit Label", NodePortType.Text, string.Empty));
            node.In(new NodeInputDeclaration("Cancel Label", NodePortType.Text, string.Empty));
            node.Out(new NodeOutputDeclaration("Form", NodePortType.UiForm));
        },
        Execute = ExecuteFormAsync
    };

    internal static InteractionElementDescriptor Dialog() => new()
    {
        TypeKey = "UI.Dialog",
        DeclarePorts = node =>
        {
            node.In(new NodeInputDeclaration("Flow", NodePortType.Flow));
            node.In(DialogMode);
            node.In(new NodeInputDeclaration("Form", NodePortType.UiForm)
            {
                VisibleWhen = NodePortVisibility.MayEqualAny(DialogMode, "Show")
            });
            node.In(new NodeInputDeclaration("Title", NodePortType.Text, string.Empty)
            {
                VisibleWhen = NodePortVisibility.MayEqualAny(DialogMode, "Confirm")
            });
            node.In(new NodeInputDeclaration("Message", NodePortType.Text, string.Empty)
            {
                Multiline = true,
                VisibleWhen = NodePortVisibility.MayEqualAny(DialogMode, "Confirm")
            });
            node.In(new NodeInputDeclaration("Timeout Seconds", NodePortType.Number, 0d));
            node.Out(new NodeOutputDeclaration("Submitted", NodePortType.Flow));
            node.Out(new NodeOutputDeclaration("Cancelled", NodePortType.Flow));
            node.Out(new NodeOutputDeclaration("TimedOut", NodePortType.Flow));
            node.Out(new NodeOutputDeclaration("Values", NodePortType.Record));
        },
        Execute = ExecuteDialogAsync
    };

    internal static InteractionElementDescriptor Result() => new()
    {
        TypeKey = "UI.Result.Read",
        DeclarePorts = node =>
        {
            node.In(new NodeInputDeclaration("Values", NodePortType.Record) { Required = true });
            node.In(new NodeInputDeclaration("Field ID", NodePortType.Text, string.Empty));
            node.In(new NodeInputDeclaration("Value Type", NodePortType.Text, "Text") { Choices = ["Text", "Number", "Boolean", "List"] });
            node.Out(new NodeOutputDeclaration("Text", NodePortType.Text));
            node.Out(new NodeOutputDeclaration("Number", NodePortType.Number));
            node.Out(new NodeOutputDeclaration("Boolean", NodePortType.Boolean));
            node.Out(new NodeOutputDeclaration("Selection", NodePortType.List));
        },
        Execute = ExecuteResultAsync
    };

    private static Task ExecuteFormAsync(InteractionNodeViewModel node, INodeExecutionContext context)
    {
        _ = context;
        var form = new InteractionForm
        {
            Title = node.Text("Title"),
            Content = node.Require<InteractionElement>("Content"),
            SubmitLabel = InteractionNodeViewModel.NullIfEmpty(node.Text("Submit Label")),
            CancelLabel = InteractionNodeViewModel.NullIfEmpty(node.Text("Cancel Label"))
        };
        _ = new InteractionFormState(form);
        node.WriteOutput("Form", form);
        return Task.CompletedTask;
    }

    private static async Task ExecuteDialogAsync(InteractionNodeViewModel node, INodeExecutionContext context)
    {
        var dialogForm = node.Text("Mode") != "Confirm" ? node.Require<InteractionForm>("Form") : new InteractionForm
        {
            Title = node.Text("Title"),
            Content = new InteractionElement { Id = "message", Kind = InteractionElementKind.Text, Label = node.Text("Message") }
        };
        var seconds = Convert.ToDouble(node.ReadInput("Timeout Seconds"), CultureInfo.InvariantCulture);
        if (!double.IsFinite(seconds) || seconds < 0 || seconds > 86_400)
        {
            throw new InvalidDataException("Invalid interaction timeout.");
        }
        using (context.BeginUserInteractionWait())
        {
            var result = await context.Interactions.ShowAsync(new InteractionRequest
            {
                Form = dialogForm,
                Source = node.LocalizedTitle,
                Timeout = seconds == 0 ? null : TimeSpan.FromSeconds(seconds)
            }, context.CancellationToken).ConfigureAwait(false);
            if (result.Outcome == InteractionOutcome.Submitted)
            {
                node.WriteOutput("Values", new InteractionRecord(result.Values, dialogForm));
                var runtimeFields = new InteractionFormState(dialogForm).Fields.ToDictionary(field => field.Id, StringComparer.Ordinal);
                foreach (var field in node.FieldSchema.Values)
                {
                    if (result.Values.TryGetValue(field.Id, out var fieldValue))
                    {
                        var data = field.Type switch
                        {
                            NodePortType.Boolean => (object?)fieldValue.Boolean,
                            NodePortType.Number => fieldValue.Number,
                            NodePortType.List or NodePortType.TextList => fieldValue.Selection,
                            _ => fieldValue.Text
                        };
                        var output = node.Output.Single(port => port.PortId == "field." + field.Id);
                        output.IsSensitive = runtimeFields.TryGetValue(field.Id, out var runtimeField) && runtimeField.Sensitive;
                        output.Data = data;
                    }
                }
            }
            node.WriteOutput(result.Outcome.ToString(), true);
        }
    }

    private static Task ExecuteResultAsync(InteractionNodeViewModel node, INodeExecutionContext context)
    {
        _ = context;
        var record = node.Require<InteractionRecord>("Values");
        if (!record.Values.TryGetValue(node.Text("Field ID"), out var value))
        {
            throw new InvalidDataException("The submitted result does not contain that field.");
        }
        var type = node.Text("Value Type");
        var sensitive = new InteractionFormState(record.Schema).Fields.Any(field => field.Id == node.Text("Field ID") && field.Sensitive);
        foreach (var output in node.Output.Where(port => port.PortType != NodePortType.Flow))
        {
            output.IsSensitive = sensitive;
        }
        switch (type)
        {
            case "Text" when value.Text is not null: node.WriteOutput("Text", value.Text); break;
            case "Number" when value.Number.HasValue: node.WriteOutput("Number", value.Number.Value); break;
            case "Boolean" when value.Boolean.HasValue: node.WriteOutput("Boolean", value.Boolean.Value); break;
            case "List" when value.Selection is not null: node.WriteOutput("Selection", value.Selection); break;
            default: throw new InvalidDataException("The submitted field does not have the requested type.");
        }
        node.WriteOutput("Completed", true);
        return Task.CompletedTask;
    }
}