using UotanStudio.Workflow.Nodes;
using UotanStudio.Workflow.Registry;
using Xunit;

namespace UotanStudio.Tests.Workflow;

/// <summary>
/// Freezes the consolidated node surface: one type key per decision, a dispatch selector that spans every absorbed
/// operation, and the ports each absorbed operation relies on.
/// <para>冻结收敛后的节点面：每个决策只有一个类型键、分派选择器覆盖全部被吸收的操作、以及每个被吸收操作依赖的端口。</para>
/// </summary>
public class ConsolidatedNodeTests
{
    private static FlowNodeViewModel Create(string typeKey)
    {
        var descriptor = Assert.Single(NodeFactoryRegistrar.Descriptors,
            item => string.Equals(item.TypeKey, typeKey, StringComparison.Ordinal));
        var node = descriptor.Factory();
        Assert.Equal(typeKey, node.TypeKey);
        return node;
    }

    /// <summary>The consolidated device and container nodes replaced their per-protocol predecessors.
    /// <para>收敛后的设备与容器节点取代了按协议划分的前身。</para></summary>
    [Theory]
    [InlineData("Device.Read")]
    [InlineData("Device.Write")]
    [InlineData("Device.Power")]
    [InlineData("Container.Open")]
    [InlineData("Container.Close")]
    public void ConsolidatedDeviceAndContainerKey_IsRegistered(string typeKey)
    {
        Assert.Contains(NodeFactoryRegistrar.Descriptors,
            item => string.Equals(item.TypeKey, typeKey, StringComparison.Ordinal));
    }

    /// <summary>Per-protocol and per-container keys are unregistered, so the toolbox shows one node per decision.
    /// <para>按协议与按容器拆分的键已不再注册，因此工具箱按每个决策只显示一个节点。</para></summary>
    [Theory]
    [InlineData("Device.Property.Read")]
    [InlineData("Device.Table.Read")]
    [InlineData("Device.Partition.Read")]
    [InlineData("Device.File.Pull")]
    [InlineData("Device.Hdc.Property")]
    [InlineData("Device.Edl.ReadPartition")]
    [InlineData("Device.Rkdl.ReadPartition")]
    [InlineData("Device.Partition.Flash")]
    [InlineData("Device.File.Push")]
    [InlineData("Device.Edl.Flash")]
    [InlineData("Device.Rkdl.Flash")]
    [InlineData("Device.Power.Reboot")]
    [InlineData("Device.Slot.Query")]
    [InlineData("Device.Slot.Switch")]
    [InlineData("Device.Wait.ForDevice")]
    [InlineData("Device.Hdc.Disconnect")]
    [InlineData("Device.Hdc.Remount")]
    [InlineData("Device.Hdc.Forward")]
    [InlineData("Device.Mtk.Wait")]
    [InlineData("Device.Rkdl.Wait")]
    [InlineData("Firmware.Container.Unpack")]
    [InlineData("Firmware.Container.Pack")]
    [InlineData("Image.Super.Pack")]
    [InlineData("Image.Super.Unpack")]
    [InlineData("Image.Text.Edit")]
    [InlineData("Image.Xattr.Edit")]
    public void AbsorbedDeviceOrContainerKey_IsUnregistered(string typeKey)
    {
        Assert.DoesNotContain(NodeFactoryRegistrar.Descriptors,
            item => string.Equals(item.TypeKey, typeKey, StringComparison.Ordinal));
    }

    /// <summary>Every absorbed data-domain key is gone from the catalog and replaced by one consolidated key.
    /// <para>被吸收的数据域键已从目录消失，并由一个收敛键取代。</para></summary>
    /// <param name="absorbed">A type key that must no longer be registered.<para>不应再被注册的类型键。</para></param>
    [Theory]
    [InlineData("Data.Compression.Compress")]
    [InlineData("Data.Compression.Decompress")]
    [InlineData("Data.Cipher.Encrypt")]
    [InlineData("Data.Cipher.Decrypt")]
    [InlineData("Data.Bytes.Concat")]
    [InlineData("Data.Bytes.Slice")]
    [InlineData("Data.Bytes.Swap")]
    [InlineData("Data.List.FromText")]
    [InlineData("Data.List.ElementAt")]
    [InlineData("Data.List.Count")]
    [InlineData("Data.List.Map")]
    [InlineData("Data.List.FromDirectory")]
    [InlineData("Flow.Execution.Delay")]
    [InlineData("Flow.Execution.Terminate")]
    public void AbsorbedTypeKey_IsNoLongerRegistered(string absorbed)
    {
        Assert.DoesNotContain(NodeFactoryRegistrar.Descriptors,
            item => string.Equals(item.TypeKey, absorbed, StringComparison.Ordinal));
    }

    /// <summary>The codec node offers every registered compression format and both directions.
    /// <para>编解码节点提供全部已注册压缩格式与两个方向。</para></summary>
    [Fact]
    public void CodecNode_ExposesBothDirectionsAndEveryRegisteredFormat()
    {
        var node = Create(DataCodecNodeViewModel.CodecTypeKey);

        var direction = Assert.Single(node.Input, port => port.Title == "Direction");
        Assert.Equal(["Compress", "Decompress"], direction.Choices.Select(choice => choice.Value));
        var algorithm = Assert.Single(node.Input, port => port.Title == "Algorithm");
        Assert.Contains("lzop", algorithm.Choices.Select(choice => choice.Value));
        Assert.Contains(node.Output, port => port.Title == "Compressed");
        Assert.Contains(node.Output, port => port.Title == "Data");
    }

    /// <summary>The byte-transform node spans concat, slice and swap, and hides the operands of the other operations.
    /// <para>字节变换节点覆盖拼接、切片与字节序转换，并隐藏其他操作的端口。</para></summary>
    [Fact]
    public void BytesTransformNode_SpanningOperationsHideForeignPorts()
    {
        var node = Create(DataBytesTransformNodeViewModel.BytesTransformTypeKey);

        var operation = Assert.Single(node.Input, port => port.Title == "Operation");
        Assert.Equal(["Concat", "Slice", "Swap"], operation.Choices.Select(choice => choice.Value));
        Assert.Contains(node.Input, port => port.Title == "Data A" && port.IsVisibleWhen is not null);
        Assert.Contains(node.Input, port => port.Title == "Offset" && port.IsVisibleWhen is not null);
        Assert.Contains(node.Output, port => port.Title == "Combined");
        Assert.Contains(node.Output, port => port.Title == "Slice");
        Assert.Contains(node.Output, port => port.Title == "Swapped");
    }

    /// <summary>The list node spans all five list operations behind one selector.
    /// <para>列表节点用一个选择器覆盖全部五个列表操作。</para></summary>
    [Fact]
    public void ListNode_SpansEveryListOperation()
    {
        var node = Create(DataListOpNodeViewModel.ListOpTypeKey);

        var operation = Assert.Single(node.Input, port => port.Title == "Operation");
        Assert.Equal(["FromText", "ElementAt", "Count", "Map", "FromDirectory"],
            operation.Choices.Select(choice => choice.Value));
        Assert.Contains(node.Input, port => port.Title == "Text");
        Assert.Contains(node.Input, port => port.Title == "Directory");
        Assert.Contains(node.Output, port => port.Title == "List");
        Assert.Contains(node.Output, port => port.Title == "Count");
    }

    /// <summary>The image text node separates reading from writing and offers no second name for the write path.
    /// <para>镜像文本节点把读取与写入分开，且不再为写入路径提供第二个名称。</para></summary>
    [Fact]
    public void ImageTextNode_OffersOneReadAndOneWriteOperation()
    {
        var node = Create("Image.Text");

        var operation = Assert.Single(node.Input, port => port.Title == "Operation");
        Assert.Equal(["Read", "Write"], operation.Choices.Select(choice => choice.Value));
        Assert.Contains(node.Input, port => port.Title == "Text" && port.IsVisibleWhen is not null);
        Assert.Contains(node.Output, port => port.Title == "Changed");
        Assert.Contains(node.Output, port => port.Title == "Text");
    }

    /// <summary>The consolidated execution node keeps both the delay duration and the termination reason.
    /// <para>收敛执行节点同时保留延迟时长与终止原因。</para></summary>
    [Fact]
    public void ExecutionNode_KeepsDelayAndTerminatePorts()
    {
        var node = Create("Flow.Execution");

        var operation = Assert.Single(node.Input, port => port.Title == "Operation");
        Assert.Equal(["Delay", "Terminate"], operation.Choices.Select(choice => choice.Value));
        Assert.Contains(node.Input, port => port.Title == "Milliseconds" && port.IsVisibleWhen is not null);
        Assert.Contains(node.Input, port => port.Title == "Reason" && port.IsVisibleWhen is not null);
    }
}