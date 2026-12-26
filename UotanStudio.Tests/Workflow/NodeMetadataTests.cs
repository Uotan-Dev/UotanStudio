using System.Xml.Linq;
using UotanStudio.Locale;
using UotanStudio.Workflow.Nodes;
using UotanStudio.Workflow.Registry;
using UotanStudio.Workflow.Templates;
using Xunit;

namespace UotanStudio.Tests.Workflow;

public class NodeMetadataTests
{
    private static readonly string[] MetadataKeys =
    [
        "Node_Desc_Firmware_Container_Unpack",
        "Node_Desc_Firmware_Container_Pack",
        "Node_Desc_Validation_Data_Hash",
        "Node_Desc_Validation_Signature_Verify",
        "Node_Desc_Flow_Condition_Branch",
        "Node_Desc_Flow_Collection_Loop",
        "Node_Desc_Flow_Execution_Parallel",
        "Node_Desc_File_Artifact_Publish",
        "Node_Desc_Resource_Project_Image",
        "Node_Desc_Resource_Asset_Read",
        "Node_Risk_None",
        "Node_Risk_Caution",
        "Node_Flow_Execution_Retry",
        "Node_Data_Record_Collect",
        "Node_Desc_Flow_Execution_Retry",
        "Node_Desc_Data_Record_Collect",
        "Node_Data_Bytes_Transform",
        "Node_Data_Cipher",
        "Node_Data_Codec",
        "Node_Data_List_Op",
        "Node_Flow_Execution",
    ];

    [Theory]
    [InlineData("Container.Open", "Node_Risk_Caution")]
    [InlineData("Container.Close", "Node_Risk_Caution")]
    [InlineData("Validation.Data.Hash", "Node_Risk_None")]
    [InlineData("Validation.Signature.Verify", "Node_Risk_None")]
    [InlineData("Flow.Condition.Branch", "Node_Risk_None")]
    [InlineData("Flow.Collection.Loop", "Node_Risk_None")]
    [InlineData("Flow.Execution.Parallel", "Node_Risk_None")]
    [InlineData("File.Artifact.Publish", "Node_Risk_Caution")]
    [InlineData("Resource.Project.Image", "Node_Risk_None")]
    [InlineData("Resource.Asset", "Node_Risk_None")]
    public void Descriptors_CriticalTypeKeys_DeclareDescriptionAndRiskKeys(string typeKey, string expectedRiskKey)
    {
        var descriptor = Assert.Single(NodeFactoryRegistrar.Descriptors,
            item => string.Equals(item.TypeKey, typeKey, StringComparison.Ordinal));
        var descriptionKey = "Node_Desc_" + descriptor.TypeKey.Replace('.', '_');

        Assert.Equal("Node_Desc_" + typeKey.Replace('.', '_'), descriptionKey);
        Assert.Contains(descriptionKey, LocaleKeySets.Node);
        Assert.Contains(expectedRiskKey, LocaleKeySets.Node);

        var caution = descriptor.Capabilities.HasFlag(NodeCapability.ProducesArtifact)
            || descriptor.Capabilities.HasFlag(NodeCapability.PublishesFile)
            || descriptor.Capabilities.HasFlag(NodeCapability.StagedWrite);

        switch (expectedRiskKey)
        {
            case "Node_Risk_Caution":
                Assert.True(caution);
                break;
            default:
                Assert.False(caution);
                break;
        }
    }

    [Fact]
    public void NodeMetadataKeys_AreAppendedInMatchingOrder()
    {
        var englishNames = ReadResxNames("Node.resx");
        var chineseNames = ReadResxNames("Node.zh-CN.resx");

        Assert.Equal(englishNames, chineseNames);
        Assert.Equal(englishNames, LocaleKeySets.Node);
        Assert.Equal(MetadataKeys, englishNames.TakeLast(MetadataKeys.Length));
        Assert.Equal(MetadataKeys, LocaleKeySets.Node.TakeLast(MetadataKeys.Length));
    }

    [Theory]
    [InlineData("Node_Desc_Firmware_Container_Unpack")]
    [InlineData("Node_Desc_Firmware_Container_Pack")]
    [InlineData("Node_Desc_Validation_Data_Hash")]
    [InlineData("Node_Desc_Validation_Signature_Verify")]
    [InlineData("Node_Desc_Flow_Condition_Branch")]
    [InlineData("Node_Desc_Flow_Collection_Loop")]
    [InlineData("Node_Desc_Flow_Execution_Parallel")]
    [InlineData("Node_Desc_File_Artifact_Publish")]
    [InlineData("Node_Desc_Resource_Project_Image")]
    [InlineData("Node_Desc_Resource_Asset_Read")]
    [InlineData("Node_Risk_None")]
    [InlineData("Node_Risk_Caution")]
    [InlineData("Node_Flow_Execution_Retry")]
    [InlineData("Node_Data_Record_Collect")]
    [InlineData("Node_Desc_Flow_Execution_Retry")]
    [InlineData("Node_Desc_Data_Record_Collect")]
    public void NodeMetadataKey_IsDefinedInBothDictionaries(string key)
    {
        Assert.Contains(key, LocaleKeySets.Node);
        Assert.False(string.IsNullOrWhiteSpace(ReadResxValue("Node.resx", key)));
        Assert.False(string.IsNullOrWhiteSpace(ReadResxValue("Node.zh-CN.resx", key)));
    }

    [Theory]
    [InlineData("Node_Risk_None", "Safe", "安全只读")]
    [InlineData("Node_Risk_Caution", "Writes or stages local files", "写出或暂存本地文件")]
    [InlineData("Node_Flow_Execution_Retry", "Retry", "重试")]
    [InlineData("Node_Data_Record_Collect", "Collect record", "汇总记录")]
    public void NodePolicyLabel_HasExpectedEnglishAndChineseText(string key, string english, string chinese)
    {
        Assert.Equal(english, ReadResxValue("Node.resx", key));
        Assert.Equal(chinese, ReadResxValue("Node.zh-CN.resx", key));
    }

    [Theory]
    [InlineData("Flow.Execution.Retry", "Body", "Completed")]
    [InlineData("Data.Record.Collect", "Record", "Count")]
    [InlineData("Data.List.Op", "List", "Count")]
    public void BridgeNode_IsRegisteredWithExpectedOutputs(string typeKey, string firstOutput, string secondOutput)
    {
        var descriptor = Assert.Single(NodeFactoryRegistrar.Descriptors,
            item => string.Equals(item.TypeKey, typeKey, StringComparison.Ordinal));
        var node = descriptor.Factory();

        Assert.Equal(typeKey, node.TypeKey);
        Assert.Contains(node.Output, port => port.Title == firstOutput);
        Assert.Contains(node.Output, port => port.Title == secondOutput);
    }

    [Fact]
    public void RetryNode_UsesLoopFlowKindAndCountInput()
    {
        var descriptor = Assert.Single(NodeFactoryRegistrar.Descriptors,
            item => item.TypeKey == "Flow.Execution.Retry");
        var node = descriptor.Factory();

        Assert.Equal(NodeFlowKind.Loop, node.FlowKind);
        Assert.Contains(node.Input, port => port.Title == "Count" && port.PortType == NodePortType.Number);
        var body = Assert.Single(node.Output, port => port.Title == "Body");
        Assert.Equal(NodeFlowRole.Body, body.FlowRole);
    }

    [Fact]
    public void EffectfulNodes_ExposeFailedFlowBranch()
    {
        var descriptor = Assert.Single(NodeFactoryRegistrar.Descriptors,
            item => item.TypeKey == "File.Bytes.Write");
        var node = descriptor.Factory();

        var failed = Assert.Single(node.Output, port => port.PortType == NodePortType.Flow
            && port.FlowRole == NodeFlowRole.Failed);
        Assert.Equal("Failed", failed.Title);
        Assert.Contains(node.Output, port => port.Title == "Completed" && port.PortType == NodePortType.Flow);
    }

    [Fact]
    public void WorkflowTemplates_ExposeUsableTemplates()
    {
        var expected = new[]
        {
            "image-repack"
        };

        Assert.Equal(expected, WorkflowTemplates.All.Select(template => template.Key));
        Assert.All(WorkflowTemplates.All, template =>
        {
            Assert.False(string.IsNullOrWhiteSpace(template.Name));
            Assert.NotEmpty(template.Steps);
        });
        Assert.False(WorkflowTemplates.TryGet("missing-template", out _));
    }

    private static string[] ReadResxNames(string module)
    {
        var path = Path.Combine(FindRepositoryRoot(), "UotanStudio", "Locale", module);
        var document = XDocument.Load(path);
        return document.Root!.Elements("data")
            .Select(element => element.Attribute("name")?.Value ?? string.Empty)
            .ToArray();
    }

    private static string ReadResxValue(string module, string key)
    {
        var path = Path.Combine(FindRepositoryRoot(), "UotanStudio", "Locale", module);
        var document = XDocument.Load(path);
        var values = document.Root!.Elements("data")
            .Where(element => string.Equals(element.Attribute("name")?.Value, key, StringComparison.Ordinal))
            .Select(element => element.Element("value")?.Value ?? string.Empty)
            .ToArray();
        return Assert.Single(values);
    }

    private static string FindRepositoryRoot()
    {
        for (var directory = new DirectoryInfo(AppContext.BaseDirectory); directory is not null; directory = directory.Parent)
        {
            if (File.Exists(Path.Combine(directory.FullName, "UotanStudio.slnx")))
            {
                return directory.FullName;
            }
        }

        throw new InvalidOperationException("The test host is not running from a UotanStudio checkout.");
    }
}