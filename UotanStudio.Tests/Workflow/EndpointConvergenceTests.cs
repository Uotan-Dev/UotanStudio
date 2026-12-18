using UotanStudio.Services;
using UotanStudio.Workflow.Nodes;
using UotanStudio.Workflow.Registry;
using Xunit;

namespace UotanStudio.Tests.Workflow;

/// <summary>
/// Freezes the converged endpoint surface: two visible endpoint classes, flow-only flow connections, and the canvas
/// input policy that hides scalar configuration while keeping resources and genuine upstream data inputs.
/// <para>冻结收敛后的端点面：可见端点只分两类、流程只与流程相连，以及隐藏标量配置但保留资源与真实上游数据输入的画布输入策略。</para>
/// </summary>
public class EndpointConvergenceTests
{
    private static FlowNodeViewModel Create(string typeKey)
    {
        var descriptor = Assert.Single(NodeFactoryRegistrar.Descriptors,
            item => string.Equals(item.TypeKey, typeKey, StringComparison.Ordinal));
        var node = descriptor.Factory();
        Assert.Equal(typeKey, node.TypeKey);
        return node;
    }

    private static string[] Refresh(FlowNodeViewModel node)
    {
        var before = node.Input.ToArray();
        node.RefreshCanvasInputs();
        Assert.Equal(before, node.Input);
        return node.CanvasInputs.Select(port => port.Title).ToArray();
    }

    private static NodePortType[] NonFlowTypes()
        => [.. Enum.GetValues<NodePortType>().Where(type => type != NodePortType.Flow)];

    [Fact]
    public void CanConnect_FlowWithFlow_ReturnsTrue()
    {
        Assert.True(NodeDataUtil.CanConnect(NodePortType.Flow, NodePortType.Flow));
    }

    [Fact]
    public void CanConnect_FlowWithNonFlow_ReturnsFalse()
    {
        foreach (var other in NonFlowTypes())
        {
            Assert.False(NodeDataUtil.CanConnect(NodePortType.Flow, other));
            Assert.False(NodeDataUtil.CanConnect(other, NodePortType.Flow));
        }
    }

    [Fact]
    public void CanConnect_NonFlowPairs_AlwaysReturnTrue()
    {
        foreach (var source in NonFlowTypes())
        {
            foreach (var target in NonFlowTypes())
            {
                Assert.True(NodeDataUtil.CanConnect(source, target), $"{source} -> {target}");
            }
        }
    }

    [Fact]
    public void LocalizedPortTypeDisplay_FlowAndValue_UseOnlyTwoLocalizedLabels()
    {
        var flow = new NodeConnectorViewModel { PortType = NodePortType.Flow };
        Assert.Equal(LanguageService.Instance.GetString("Node_PortType_Flow"), flow.LocalizedPortTypeDisplay);
        foreach (var portType in NonFlowTypes())
        {
            var port = new NodeConnectorViewModel { PortType = portType };
            Assert.Equal(LanguageService.Instance.GetString("Node_PortType_Value"), port.LocalizedPortTypeDisplay);
        }
    }

    [Fact]
    public void ListNode_HidesConfigurationScalars_AndKeepsResourcePortsByVisibilityRule()
    {
        var node = Create(DataListOpNodeViewModel.ListOpTypeKey);
        Assert.Empty(Refresh(node));
        Assert.Contains(node.Input, port => port.Title == "List" && port.PortType == NodePortType.List);
        Assert.Contains(node.Input, port => port.Title == "Directory" && port.PortType == NodePortType.Path);

        var operation = Assert.Single(node.Input, port => port.Title == "Operation");
        operation.InitialValue = "ElementAt";
        Assert.Equal(["List"], Refresh(node));

        operation.InitialValue = "FromDirectory";
        Assert.Equal(["Directory"], Refresh(node));
    }

    [Fact]
    public void BytesTransformNode_ShowsResourceOperandsOnly()
    {
        var node = Create(DataBytesTransformNodeViewModel.BytesTransformTypeKey);
        Assert.Equal(["Data A", "Data B"], Refresh(node));

        var operation = Assert.Single(node.Input, port => port.Title == "Operation");
        operation.InitialValue = "Slice";
        Assert.Equal(["Data"], Refresh(node));
    }

    [Fact]
    public void BranchNode_KeepsConditionAndFlowVisible()
    {
        var node = Create("Flow.Condition.Branch");
        Assert.Equal(["Condition", "Flow"], Refresh(node));
    }

    [Fact]
    public void GateNode_KeepsFlowAndApplicabilityFactsVisible()
    {
        var node = Create("Flow.Applicability.Gate");
        Assert.Equal(["Compatible", "Desired State Matches", "Flow", "Original State Matches"],
            Refresh(node).OrderBy(title => title, StringComparer.Ordinal));
    }

    [Fact]
    public void DeviceCommandNode_KeepsCommandAndHidesConfigurationScalars()
    {
        var node = Create("Device.Cmd");
        var visible = Refresh(node);
        Assert.Contains("Command", visible);
        Assert.Contains("Device", visible);
        Assert.Contains("Flow", visible);
        Assert.DoesNotContain("Protocol", visible);
        Assert.DoesNotContain("Operation", visible);
        Assert.DoesNotContain("Verify", visible);
        Assert.DoesNotContain("Baud Rate", visible);
    }

    [Fact]
    public void ProgressReportNode_KeepsProgressAndStatusAsDataPorts()
    {
        var node = Create("Feedback.Progress.Report");
        Assert.Equal(["Flow", "Progress", "Status"],
            Refresh(node).OrderBy(title => title, StringComparer.Ordinal));
    }

    [Fact]
    public void TextPublishNode_KeepsTextContentAndHidesEncoding()
    {
        var node = Create("File.Text.Publish");
        var visible = Refresh(node);
        Assert.Contains("Text", visible);
        Assert.Contains("Output Path", visible);
        Assert.Contains("Flow", visible);
        Assert.DoesNotContain("Encoding", visible);
    }

    [Fact]
    public void ConfigurationPort_StaysHiddenEvenWhenConnected()
    {
        var node = Create(DataCipherNodeViewModel.CipherTypeKey);
        var key = Assert.Single(node.Input, port => port.Title == "Key");
        Assert.True(key.IsConfiguration);
        key.SourceDescription = "Source → Key";
        var visible = Refresh(node);
        Assert.Contains("Data", visible);
        Assert.DoesNotContain("Key", visible);
        Assert.DoesNotContain("Direction", visible);
        Assert.DoesNotContain("Algorithm", visible);
        Assert.Contains(key, node.Input);
    }

    [Fact]
    public void HiddenScalarConfiguration_BecomesVisibleWhenConnected()
    {
        var node = Create("Config.Edit");
        var format = Assert.Single(node.Input, port => port.Title == "Format");
        var visible = Refresh(node);
        Assert.Contains("Text", visible);
        Assert.Contains("Flow", visible);
        Assert.DoesNotContain("Format", visible);
        Assert.DoesNotContain("Operation", visible);

        format.SourceDescription = "Source → Format";
        visible = Refresh(node);
        Assert.Contains("Format", visible);
        Assert.DoesNotContain("Operation", visible);
    }

    [Fact]
    public void InteractionFormNode_KeepsUiComponentVisible_WhileScalarFieldsStayHidden()
    {
        var node = Create("UI.Form.Create");
        var content = Assert.Single(node.Input, port => port.Title == "Content");
        Assert.Equal(NodePortType.UiComponent, content.PortType);
        Assert.Contains("Content", Refresh(node));
        Assert.Contains(content, node.Input);
    }

    [Fact]
    public void InteractionDialogNode_KeepsUiFormVisible()
    {
        var node = Create("UI.Dialog");
        var form = Assert.Single(node.Input, port => port.PortType == NodePortType.UiForm);
        Assert.Equal(["Flow", "Form"], Refresh(node));
    }

    [Fact]
    public void RecordPorts_StayVisibleWhileScalarKindsAreHidden()
    {
        var node = Create("UI.Field.Create");
        Assert.Equal(["Enabled When", "Required When", "Visible When"],
            Refresh(node).OrderBy(title => title, StringComparer.Ordinal));
        Assert.Contains(node.Input, port => port.Title == "Kind" && port.IsConfiguration);
        Assert.DoesNotContain(node.CanvasInputs, port => port.Title == "Kind");
        Assert.DoesNotContain(node.CanvasInputs, port => port.Title == "Field ID");
    }
}