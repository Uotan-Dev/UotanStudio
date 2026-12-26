using System.Globalization;
using UotanStudio.Services.Interactions;
using UotanStudio.Workflow.Execution;
using UotanStudio.Workflow.Registry;

namespace UotanStudio.Workflow.Nodes;

internal static class InteractionFeedback
{
    private static readonly NodeInputDeclaration ProgressMode = new("Mode", NodePortType.Text, "Update")
    {
        Choices = ["Open", "Update", "Close"],
        IsConfiguration = true
    };

    internal static InteractionElementDescriptor Notification() => new()
    {
        TypeKey = "UI.Notification.Show",
        DeclarePorts = node =>
        {
            node.In(new NodeInputDeclaration("Flow", NodePortType.Flow));
            node.In(new NodeInputDeclaration("Title", NodePortType.Text, string.Empty));
            node.In(new NodeInputDeclaration("Message", NodePortType.Text, string.Empty));
            node.Out(new NodeOutputDeclaration("Completed", NodePortType.Flow));
        },
        Execute = ExecuteFeedbackAsync
    };

    internal static InteractionElementDescriptor Progress() => new()
    {
        TypeKey = "UI.Progress",
        DeclarePorts = node =>
        {
            node.In(new NodeInputDeclaration("Flow", NodePortType.Flow));
            node.In(ProgressMode);
            node.In(new NodeInputDeclaration("Title", NodePortType.Text, string.Empty)
            {
                VisibleWhen = NodePortVisibility.MayEqualAny(ProgressMode, "Open")
            });
            node.In(new NodeInputDeclaration("Message", NodePortType.Text, string.Empty)
            {
                VisibleWhen = NodePortVisibility.MayEqualAny(ProgressMode, "Open", "Update")
            });
            node.In(new NodeInputDeclaration("Handle", NodePortType.Record)
            {
                VisibleWhen = NodePortVisibility.MayEqualAny(ProgressMode, "Update", "Close")
            });
            node.In(new NodeInputDeclaration("Progress", NodePortType.Number, 0d)
            {
                VisibleWhen = NodePortVisibility.MayEqualAny(ProgressMode, "Update")
            });
            node.Out(new NodeOutputDeclaration("Completed", NodePortType.Flow));
            node.Out(new NodeOutputDeclaration("Handle", NodePortType.Record));
        },
        Execute = ExecuteProgressAsync
    };

    private static async Task ExecuteFeedbackAsync(InteractionNodeViewModel node, INodeExecutionContext context)
    {
        var feedback = context.Interactions as IWorkflowFeedbackService ?? throw new NotSupportedException("The host does not support feedback.");
        await feedback.NotifyAsync(node.Text("Title"), node.Text("Message"), context.CancellationToken).ConfigureAwait(false);
        node.WriteOutput("Completed", true);
    }

    private static async Task ExecuteProgressAsync(InteractionNodeViewModel node, INodeExecutionContext context)
    {
        switch (node.Text("Mode"))
        {
            case "Update":
                await node.Require<IInteractionProgress>("Handle").UpdateAsync(node.Text("Message"),
                    Convert.ToDouble(node.ReadInput("Progress"), CultureInfo.InvariantCulture), context.CancellationToken).ConfigureAwait(false);
                break;
            case "Close":
                await node.Require<IInteractionProgress>("Handle").DisposeAsync().ConfigureAwait(false);
                break;
            default:
                var feedback = context.Interactions as IWorkflowFeedbackService
                    ?? throw new NotSupportedException("The host does not support feedback.");
                var handle = await feedback.OpenProgressAsync(node.Text("Title"), node.Text("Message"), context.CancellationToken).ConfigureAwait(false);
                try
                {
                    context.RegisterResource(handle);
                }
                catch
                {
                    await handle.DisposeAsync().ConfigureAwait(false);
                    throw;
                }
                node.WriteOutput("Handle", handle);
                break;
        }
        node.WriteOutput("Completed", true);
    }
}