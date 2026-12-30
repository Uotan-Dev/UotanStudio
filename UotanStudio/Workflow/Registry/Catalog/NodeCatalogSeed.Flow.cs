using UotanStudio.Workflow.Nodes;
using static UotanStudio.Workflow.Registry.NodeCapability;

namespace UotanStudio.Workflow.Registry;

internal static partial class NodeCatalogSeed
{
    private static NodeDescriptor[] Flow() =>
    [
        Control(StartNodeViewModel.StartTypeKey, StartNodeViewModel.CreateStartNode),
        Patch("Flow.Applicability.Gate", "Patching", ControlFlow),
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

}