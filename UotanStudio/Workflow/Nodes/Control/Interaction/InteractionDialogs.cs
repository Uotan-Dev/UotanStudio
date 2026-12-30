using UotanStudio.Pipeline.Projects.Interactions;
using UotanStudio.Services;
using UotanStudio.Workflow.Execution;
using UotanStudio.Workflow.Registry;

namespace UotanStudio.Workflow.Nodes;

internal static class InteractionDialogs
{
    private static readonly NodeInputDeclaration Flow = new("Flow", NodePortType.Flow);
    private static readonly NodeInputDeclaration Title = new("Title", NodePortType.Text, string.Empty);
    private static readonly NodeInputDeclaration Message = new("Message", NodePortType.Text, string.Empty, Multiline: true);
    private static readonly NodeInputDeclaration Buttons = new("Buttons", NodePortType.Text, string.Empty, Multiline: true,
        IsConfiguration: true, HintResourceKey: "Node_Hint_UI_DialogButtons");
    private static readonly NodeInputDeclaration Timeout = new("Timeout Seconds", NodePortType.Number, 0d,
        HintResourceKey: "Node_Hint_UI_Timeout");
    private static readonly NodeInputDeclaration Severity = new("Severity", NodePortType.Text, "Warning",
        Choices: ["Info", "Warning", "Error"], IsConfiguration: true);

    internal static readonly InteractionNodeDescriptor[] Descriptors =
    [
        new("UI.Dialog", DeclareDialog, ExecuteDialogAsync, ValidateDialog),
        new("UI.Alert", DeclareAlert, ExecuteAlertAsync, ValidateAlert)
    ];

    private static void DeclareDialog(InteractionNodeViewModel node)
    {
        node.In(Flow);
        node.In(Title);
        node.In(Message);
        node.In(Buttons);
        node.In(Timeout);
        node.Out("Completed", NodePortType.Flow, NodeFlowRole.Completed);
        node.Out("Button", NodePortType.Text);
        node.Out("Closed", NodePortType.Boolean);
        node.Out("TimedOut", NodePortType.Boolean);
    }

    private static void DeclareAlert(InteractionNodeViewModel node)
    {
        node.In(Flow);
        node.In(Severity);
        node.In(Title);
        node.In(Message);
        node.Out("Completed", NodePortType.Flow, NodeFlowRole.Completed);
        node.Out("Acknowledged", NodePortType.Boolean);
    }

    private static string? ValidateDialog(InteractionNodeViewModel node)
    {
        try
        {
            _ = InteractionNodeRules.ParseButtons(InteractionNodeRules.InitialText(node, "Buttons"));
        }
        catch (InvalidDataException)
        {
            return LanguageService.Instance.GetString("Node_UI_Error_InvalidButtons");
        }
        return null;
    }

    private static string? ValidateAlert(InteractionNodeViewModel node)
    {
        var severity = InteractionNodeRules.InitialText(node, "Severity");
        return severity is "Info" or "Warning" or "Error"
            ? null
            : LanguageService.Instance.GetString("Node_UI_Error_InvalidAlertSeverity");
    }

    private static async Task ExecuteDialogAsync(InteractionNodeViewModel node, INodeExecutionContext context)
    {
        var buttons = InteractionNodeRules.ParseButtons(node.Text("Buttons"));
        var request = new WorkflowDialogRequest
        {
            Title = InteractionNodeRules.Title(node.Text("Title"), "Node_UI_Dialog"),
            Message = InteractionNodeRules.Message(node.ReadInput("Message")),
            Buttons = buttons,
            Timeout = InteractionNodeRules.Timeout(node.ReadInput("Timeout Seconds"))
        };
        using (context.BeginUserInteractionWait())
        {
            var result = await context.Interactions.ShowDialogAsync(request, context.CancellationToken).ConfigureAwait(false);
            if (result.Outcome == WorkflowDialogOutcome.Button && !buttons.Any(button => string.Equals(button.Id, result.ButtonId, StringComparison.Ordinal)))
            {
                throw new InvalidDataException("The interaction host returned an unknown dialog button.");
            }
            if (result.Outcome != WorkflowDialogOutcome.Button && result.ButtonId.Length != 0)
            {
                throw new InvalidDataException("The interaction host returned a button ID for a non-button outcome.");
            }
            node.WriteOutput("Button", result.Outcome == WorkflowDialogOutcome.Button ? result.ButtonId : string.Empty);
            node.WriteOutput("Closed", result.Outcome == WorkflowDialogOutcome.Closed);
            node.WriteOutput("TimedOut", result.Outcome == WorkflowDialogOutcome.TimedOut);
        }
    }

    private static async Task ExecuteAlertAsync(InteractionNodeViewModel node, INodeExecutionContext context)
    {
        var request = new WorkflowAlertRequest
        {
            Severity = InteractionNodeRules.Severity(node.Text("Severity")),
            Title = InteractionNodeRules.Title(node.Text("Title"), "Node_UI_Alert"),
            Message = InteractionNodeRules.Message(node.ReadInput("Message"))
        };
        using (context.BeginUserInteractionWait())
        {
            var acknowledged = await context.Interactions.ShowAlertAsync(request, context.CancellationToken).ConfigureAwait(false);
            node.WriteOutput("Acknowledged", acknowledged);
        }
    }
}