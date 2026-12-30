using UotanStudio.Pipeline.Projects.Interactions;
using UotanStudio.Services.Interactions;
using UotanStudio.Workflow.Execution;
using UotanStudio.Workflow.Registry;

namespace UotanStudio.Workflow.Nodes;

internal static class InteractionPanels
{
    private static readonly NodeInputDeclaration Flow = new("Flow", NodePortType.Flow);
    private static readonly NodeInputDeclaration UI = new("UI", NodePortType.Component, Required: true,
        HintResourceKey: "Node_Hint_UI_Panel");
    private static readonly NodeInputDeclaration RowId = new("Row ID", NodePortType.Text, string.Empty,
        IsConfiguration: true, HintResourceKey: "Node_Hint_UI_RowId");
    private static readonly NodeInputDeclaration Title = new("Title", NodePortType.Text, string.Empty);
    private static readonly NodeInputDeclaration Label = new("Label", NodePortType.Text, string.Empty);
    private static readonly NodeInputDeclaration ValueText = new("Value", NodePortType.Text, string.Empty);
    private static readonly NodeInputDeclaration ValueAny = new("Value", NodePortType.Any);
    private static readonly NodeInputDeclaration Message = new("Message", NodePortType.Text, string.Empty);
    private static readonly NodeInputDeclaration Progress = new("Progress", NodePortType.Number, 0d);
    private static readonly NodeInputDeclaration Indeterminate = new("Indeterminate", NodePortType.Boolean, false);
    private static readonly NodeInputDeclaration ButtonId = new("Button ID", NodePortType.Text, string.Empty,
        IsConfiguration: true, HintResourceKey: "Node_Hint_UI_ButtonId");
    private static readonly NodeInputDeclaration Style = new("Style", NodePortType.Text, "Default",
        Choices: ["Default", "Primary", "Danger"], IsConfiguration: true);
    private static readonly NodeInputDeclaration Enabled = new("Enabled", NodePortType.Boolean, true);
    private static readonly NodeInputDeclaration Timeout = new("Timeout Seconds", NodePortType.Number, 0d,
        HintResourceKey: "Node_Hint_UI_Timeout");

    internal static readonly InteractionNodeDescriptor[] Descriptors =
    [
        new("UI.Panel.Create", DeclareCreate, ExecuteCreateAsync),
        new("UI.Panel.Text", DeclareText, ExecuteTextAsync, ValidateRowId),
        new("UI.Panel.Value", DeclareValue, ExecuteValueAsync, ValidateRowId),
        new("UI.Panel.Progress", DeclareProgress, ExecuteProgressAsync, ValidateRowId),
        new("UI.Panel.Button", DeclareButton, ExecuteButtonAsync, ValidateButtonId),
        new("UI.Panel.Divider", DeclareDivider, ExecuteDividerAsync, ValidateRowId),
        new("UI.Panel.Show", DeclareShow, ExecuteShowAsync)
    ];

    private static void DeclareCreate(InteractionNodeViewModel node)
    {
        node.In(Flow);
        node.In(Title);
        node.Out("Completed", NodePortType.Flow, NodeFlowRole.Completed);
        node.Out("UI", NodePortType.Component);
    }

    private static void DeclareText(InteractionNodeViewModel node)
    {
        node.In(Flow);
        node.In(UI);
        node.In(RowId);
        node.In(Label);
        node.In(ValueText);
        node.Out("Completed", NodePortType.Flow, NodeFlowRole.Completed);
        node.Out("UI", NodePortType.Component);
    }

    private static void DeclareValue(InteractionNodeViewModel node)
    {
        node.In(Flow);
        node.In(UI);
        node.In(RowId);
        node.In(Label);
        node.In(ValueAny);
        node.Out("Completed", NodePortType.Flow, NodeFlowRole.Completed);
        node.Out("UI", NodePortType.Component);
    }

    private static void DeclareProgress(InteractionNodeViewModel node)
    {
        node.In(Flow);
        node.In(UI);
        node.In(RowId);
        node.In(Label);
        node.In(Message);
        node.In(Progress with { VisibleWhen = NodePortVisibility.NotEquals(Indeterminate, "True") });
        node.In(Indeterminate);
        node.Out("Completed", NodePortType.Flow, NodeFlowRole.Completed);
        node.Out("UI", NodePortType.Component);
    }

    private static void DeclareButton(InteractionNodeViewModel node)
    {
        node.In(Flow);
        node.In(UI);
        node.In(ButtonId);
        node.In(Label);
        node.In(Style);
        node.In(Enabled);
        node.Out("Completed", NodePortType.Flow, NodeFlowRole.Completed);
        node.Out("UI", NodePortType.Component);
    }

    private static void DeclareDivider(InteractionNodeViewModel node)
    {
        node.In(Flow);
        node.In(UI);
        node.In(RowId);
        node.Out("Completed", NodePortType.Flow, NodeFlowRole.Completed);
        node.Out("UI", NodePortType.Component);
    }

    private static void DeclareShow(InteractionNodeViewModel node)
    {
        node.In(Flow);
        node.In(UI);
        node.In(Timeout);
        node.Out("Completed", NodePortType.Flow, NodeFlowRole.Completed);
        node.Out("Button", NodePortType.Text);
        node.Out("Closed", NodePortType.Boolean);
        node.Out("TimedOut", NodePortType.Boolean);
    }

    private static string? ValidateRowId(InteractionNodeViewModel node) =>
        InteractionNodeRules.ValidateRowId(InteractionNodeRules.InitialText(node, "Row ID"));

    private static string? ValidateButtonId(InteractionNodeViewModel node) =>
        InteractionNodeRules.ValidateButtonId(InteractionNodeRules.InitialText(node, "Button ID"));

    private static Task ExecuteCreateAsync(InteractionNodeViewModel node, INodeExecutionContext context)
    {
        _ = context;
        var title = InteractionNodeRules.Title(node.Text("Title"), "Node_UI_Panel_Show");
        node.WriteOutput("UI", WorkflowPanelComposition.Create(title));
        return Task.CompletedTask;
    }

    private static Task ExecuteTextAsync(InteractionNodeViewModel node, INodeExecutionContext context)
    {
        _ = context;
        var update = new WorkflowPanelTextUpdate
        {
            RowId = InteractionNodeRules.RowId(node, node.Text("Row ID")),
            Label = InteractionNodeRules.Label(node.ReadInput("Label"), string.Empty),
            Text = InteractionNodeRules.Text(node.ReadInput("Value"))
        };
        node.WriteOutput("UI", Composition(node).WithRow(update));
        return Task.CompletedTask;
    }

    private static Task ExecuteValueAsync(InteractionNodeViewModel node, INodeExecutionContext context)
    {
        _ = context;
        var update = new WorkflowPanelTextUpdate
        {
            RowId = InteractionNodeRules.RowId(node, node.Text("Row ID")),
            Label = InteractionNodeRules.Label(node.ReadInput("Label"), string.Empty),
            Text = InteractionNodeRules.FormatValue(node.ReadInput("Value"))
        };
        node.WriteOutput("UI", Composition(node).WithRow(update));
        return Task.CompletedTask;
    }

    private static Task ExecuteProgressAsync(InteractionNodeViewModel node, INodeExecutionContext context)
    {
        _ = context;
        var update = new WorkflowPanelProgressUpdate
        {
            RowId = InteractionNodeRules.RowId(node, node.Text("Row ID")),
            Label = InteractionNodeRules.Label(node.ReadInput("Label"), string.Empty),
            Message = InteractionNodeRules.Message(node.ReadInput("Message")),
            Progress = InteractionNodeRules.Progress(node.ReadInput("Progress"), node.Bool("Indeterminate"))
        };
        node.WriteOutput("UI", Composition(node).WithRow(update));
        return Task.CompletedTask;
    }

    private static Task ExecuteButtonAsync(InteractionNodeViewModel node, INodeExecutionContext context)
    {
        _ = context;
        var buttonId = InteractionNodeRules.ButtonId(node.Text("Button ID"));
        var update = new WorkflowPanelButtonUpdate
        {
            RowId = buttonId,
            Label = InteractionNodeRules.Label(node.ReadInput("Label"), buttonId),
            Style = InteractionNodeRules.Style(node.Text("Style")),
            Enabled = node.Bool("Enabled", true)
        };
        node.WriteOutput("UI", Composition(node).WithRow(update));
        return Task.CompletedTask;
    }

    private static Task ExecuteDividerAsync(InteractionNodeViewModel node, INodeExecutionContext context)
    {
        _ = context;
        var update = new WorkflowPanelDividerUpdate
        {
            RowId = InteractionNodeRules.RowId(node, node.Text("Row ID"))
        };
        node.WriteOutput("UI", Composition(node).WithRow(update));
        return Task.CompletedTask;
    }

    private static async Task ExecuteShowAsync(InteractionNodeViewModel node, INodeExecutionContext context)
    {
        var composition = Composition(node);
        var request = new WorkflowPanelRequest
        {
            Title = composition.Title,
            Rows = composition.Rows,
            Timeout = InteractionNodeRules.Timeout(node.ReadInput("Timeout Seconds"))
        };
        WorkflowInteractionLimits.ValidatePanelRequest(request);
        using (context.BeginUserInteractionWait())
        {
            var result = await context.Interactions.ShowPanelAsync(request, context.CancellationToken).ConfigureAwait(false);
            WorkflowInteractionLimits.ValidatePanelEvent(result);
            node.WriteOutput("Button", result.Kind == WorkflowPanelEventKind.Button ? result.ButtonId : string.Empty);
            node.WriteOutput("Closed", result.Kind == WorkflowPanelEventKind.Closed);
            node.WriteOutput("TimedOut", result.Kind == WorkflowPanelEventKind.TimedOut);
        }
    }

    private static WorkflowPanelComposition Composition(InteractionNodeViewModel node) =>
        node.Require<WorkflowPanelComposition>("UI", "The UI input requires a panel composition.");
}