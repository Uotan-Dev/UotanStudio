using UotanStudio.Pipeline.Projects.Interactions;
using UotanStudio.Workflow.Execution;
using UotanStudio.Workflow.Registry;

namespace UotanStudio.Workflow.Nodes;

internal static class InteractionProgressNodes
{
    private static readonly NodeInputDeclaration Flow = new("Flow", NodePortType.Flow);
    private static readonly NodeInputDeclaration UI = new("UI", NodePortType.Component, Required: true,
        HintResourceKey: "Node_Hint_UI_Progress");
    private static readonly NodeInputDeclaration Title = new("Title", NodePortType.Text, string.Empty);
    private static readonly NodeInputDeclaration Message = new("Message", NodePortType.Text, string.Empty, Multiline: true);
    private static readonly NodeInputDeclaration Progress = new("Progress", NodePortType.Number, 0d);
    private static readonly NodeInputDeclaration Indeterminate = new("Indeterminate", NodePortType.Boolean, false);

    internal static readonly InteractionNodeDescriptor[] Descriptors =
    [
        new("UI.Progress.Open", DeclareOpen, ExecuteOpenAsync),
        new("UI.Progress.Update", DeclareUpdate, ExecuteUpdateAsync),
        new("UI.Progress.Close", DeclareClose, ExecuteCloseAsync)
    ];

    private static void DeclareOpen(InteractionNodeViewModel node)
    {
        node.In(Flow);
        node.In(Title);
        node.In(Message);
        node.In(Progress with { VisibleWhen = NodePortVisibility.NotEquals(Indeterminate, "True") });
        node.In(Indeterminate);
        node.Out("Completed", NodePortType.Flow, NodeFlowRole.Completed);
        node.Out("UI", NodePortType.Component);
    }

    private static void DeclareUpdate(InteractionNodeViewModel node)
    {
        node.In(Flow);
        node.In(UI);
        node.In(Message);
        node.In(Progress with { VisibleWhen = NodePortVisibility.NotEquals(Indeterminate, "True") });
        node.In(Indeterminate);
        node.Out("Completed", NodePortType.Flow, NodeFlowRole.Completed);
        node.Out("UI", NodePortType.Component);
    }

    private static void DeclareClose(InteractionNodeViewModel node)
    {
        node.In(Flow);
        node.In(UI);
        node.Out("Completed", NodePortType.Flow, NodeFlowRole.Completed);
        node.Out("UI", NodePortType.Component);
    }

    private static async Task ExecuteOpenAsync(InteractionNodeViewModel node, INodeExecutionContext context)
    {
        var request = new WorkflowProgressRequest
        {
            Title = InteractionNodeRules.Title(node.Text("Title"), "Node_UI_Progress"),
            Message = InteractionNodeRules.Message(node.ReadInput("Message")),
            Progress = InteractionNodeRules.Progress(node.ReadInput("Progress"), node.Bool("Indeterminate"))
        };
        var progress = await context.Interactions.OpenProgressAsync(request, context.CancellationToken).ConfigureAwait(false);
        var handle = new InteractionProgressHandle(progress);
        try
        {
            context.RegisterResource(handle);
        }
        catch
        {
            await handle.DisposeAsync().ConfigureAwait(false);
            throw;
        }
        node.WriteOutput("UI", handle);
    }

    private static async Task ExecuteUpdateAsync(InteractionNodeViewModel node, INodeExecutionContext context)
    {
        var progress = ProgressHandle(node);
        var message = InteractionNodeRules.Message(node.ReadInput("Message"));
        var value = InteractionNodeRules.Progress(node.ReadInput("Progress"), node.Bool("Indeterminate"));
        await progress.UpdateAsync(message, value, context.CancellationToken).ConfigureAwait(false);
        if (value is { } reported)
        {
            context.ReportProgress(reported);
        }
        node.WriteOutput("UI", progress);
    }

    private static async Task ExecuteCloseAsync(InteractionNodeViewModel node, INodeExecutionContext context)
    {
        _ = context;
        var progress = ProgressHandle(node);
        await progress.CloseAsync().ConfigureAwait(false);
        node.WriteOutput("UI", progress);
    }

    private static InteractionProgressHandle ProgressHandle(InteractionNodeViewModel node) =>
        node.Require<InteractionProgressHandle>("UI", "The UI input requires an open progress display.");
}