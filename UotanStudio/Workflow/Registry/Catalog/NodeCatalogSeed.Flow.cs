using UotanStudio.Workflow.Nodes;
using static UotanStudio.Workflow.Registry.NodeCapability;

namespace UotanStudio.Workflow.Registry;

internal static partial class NodeCatalogSeed
{
    private static NodeDescriptor[] Flow() =>
    [
        Control(StartNodeViewModel.StartTypeKey, StartNodeViewModel.CreateStartNode),
        Patch("Flow.Applicability.Gate", "Flow", ControlFlow),
        Node("Flow.Condition.Compare", "Flow", ConditionNodes.CreateCompareNode, PatchSafe),
        Node("Flow.Condition.Boolean", "Flow", ConditionNodes.CreateBooleanNode, PatchSafe),
        Control("Flow.Condition.Branch", FlowControlNodeViewModel.CreateBranchNode),
        Control("Flow.Condition.Switch", SwitchNodeViewModel.CreateSwitchNode),
        Control("Flow.Collection.Loop", FlowControlNodeViewModel.CreateLoopNode),
        Control("Flow.Collection.ForEach", LoopNodes.CreateForEachNode),
        Control("Flow.Loop.While", LoopNodes.CreateWhileNode),
        Control("Flow.Loop.DoWhile", LoopNodes.CreateDoWhileNode),
        Control("Flow.Loop.Break", LoopNodes.CreateBreakNode),
        Control("Flow.Loop.Continue", LoopNodes.CreateContinueNode),
        Control("Flow.Execution", FlowControlNodeViewModel.CreateExecutionNode),
        Control("Flow.Execution.Parallel", FlowControlNodeViewModel.CreateParallelNode),
        Control("Flow.Execution.Retry", RetryNodeViewModel.CreateRetryNode),
        Control(EndNodeViewModel.EndTypeKey, EndNodeViewModel.CreateEndNode)
    ];

    private static NodeDescriptor Control(string typeKey, Func<FlowNodeViewModel> factory) =>
        Node(typeKey, "Flow", factory, ControlFlow | PatchSafe);

    private static IEnumerable<NodeDescriptor> Interaction()
    {
        foreach (var typeKey in InteractionNodeViewModel.TypeKeys)
        {
            var capabilities = typeKey is "UI.Dialog" or "UI.Notification.Show" || typeKey.StartsWith("UI.Progress", StringComparison.Ordinal)
                ? PatchSafe | RequiresInteraction
                : PatchSafe;
            yield return Node(typeKey, "Interaction", () => InteractionNodeViewModel.Create(typeKey), capabilities,
                ordered: typeKey == "UI.Result.Read");
        }
        yield return Node("Feedback.Progress.Report", "Interaction", OutputNodeViewModel.CreateProgressNode, PatchSafe, ordered: true);
    }
}