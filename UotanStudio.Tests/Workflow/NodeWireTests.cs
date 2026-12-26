using NodifyM.Avalonia.Controls;
using UotanStudio.Views.Nodes;
using UotanStudio.Workflow.Nodes;
using Xunit;

namespace UotanStudio.Tests.Workflow;

[Collection(WorkflowNodeRegistryCollection.Name)]
public sealed class NodeWireTests
{
    [Theory]
    [InlineData(NodePortType.Boolean)]
    [InlineData(NodePortType.Any)]
    [InlineData(NodePortType.Data)]
    public void For_DataPort_StaysDashedAndLighterThanFlowWhenSelected(NodePortType type)
    {
        var data = new NodeConnectorViewModel { PortType = type };
        var flow = new NodeConnectorViewModel { PortType = NodePortType.Flow };

        var normal = NodeWireStyle.For(data);
        var selected = NodeWireStyle.For(data, selected: true);
        var control = NodeWireStyle.For(flow);
        var selectedControl = NodeWireStyle.For(flow, selected: true);

        Assert.Null(control.Dashes);
        Assert.Null(selectedControl.Dashes);
        Assert.Equal<double>([4, 3], normal.Dashes);
        Assert.Equal<double>([4, 3], selected.Dashes);
        Assert.True(normal.Thickness < selected.Thickness);
        Assert.True(selected.Thickness < control.Thickness);
        Assert.True(control.Thickness < selectedControl.Thickness);
        Assert.InRange(normal.ArrowSize.Width, 1, control.ArrowSize.Width - 1);
        Assert.InRange(normal.ArrowSize.Height, 1, control.ArrowSize.Height - 1);
        Assert.Equal(normal.ArrowSize, selected.ArrowSize);
        Assert.Equal(control.ArrowSize, selectedControl.ArrowSize);
    }

    [Theory]
    [InlineData(NodePortType.Flow)]
    [InlineData(NodePortType.Text)]
    public void For_PreviewFromEitherPort_PointsTowardInputWithSameWireStyle(NodePortType type)
    {
        var output = NodeWireStyle.For(new NodeConnectorViewModel { PortType = type });
        var input = NodeWireStyle.For(new NodeConnectorViewModel { PortType = type, IsInput = true });

        Assert.Equal(ConnectionDirection.Forward, output.Direction);
        Assert.Equal(ArrowHeadEnds.End, output.ArrowEnds);
        Assert.Equal(ConnectionDirection.Backward, input.Direction);
        Assert.Equal(ArrowHeadEnds.Start, input.ArrowEnds);
        Assert.Equal(output.Thickness, input.Thickness);
        Assert.Equal(output.ArrowSize, input.ArrowSize);
        Assert.Equal<double>(output.Dashes, input.Dashes);
    }
}