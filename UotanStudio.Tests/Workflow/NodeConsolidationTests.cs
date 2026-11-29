using System.Xml.Linq;
using UotanStudio.Workflow.Nodes;
using UotanStudio.Workflow.Registry;
using Xunit;

namespace UotanStudio.Tests.Workflow;

public class NodeConsolidationTests
{
    [Theory]
    [InlineData("Device.File.Push", "Node_Device_File_Push", "Node_Desc_Device_File_Push", DeviceRequiredState.Adb | DeviceRequiredState.Hdc)]
    [InlineData("Device.File.Pull", "Node_Device_File_Pull", "Node_Desc_Device_File_Pull", DeviceRequiredState.Adb | DeviceRequiredState.Hdc)]
    [InlineData("Device.Shell", "Node_Device_Shell", "Node_Desc_Device_Shell", DeviceRequiredState.Adb | DeviceRequiredState.Hdc)]
    [InlineData("Device.Command", "Node_Device_Command", "Node_Desc_Device_Command", DeviceRequiredState.Adb | DeviceRequiredState.Fastboot | DeviceRequiredState.Hdc)]
    public void GenericDeviceSpecs_DeclareLabelsAndModeRestriction(string typeKey, string nameKey, string descriptionKey,
        DeviceRequiredState expected)
    {
        var specs = DeviceFileTransferNodeViewModel.Specs.Concat(DeviceShellNodeViewModel.Specs);
        var spec = Assert.Single(specs, candidate => candidate.TypeKey == typeKey);
        Assert.Equal(nameKey, spec.NameResourceKey);
        Assert.Equal(descriptionKey, spec.DescriptionResourceKey);
        Assert.Equal(expected, spec.RequiredStates);

        var descriptor = spec.ToCatalogDescriptor();
        Assert.Equal(nameKey, descriptor.NameResourceKey);
        Assert.Equal(descriptionKey, descriptor.DescriptionResourceKey);
        Assert.Equal(expected, descriptor.RequiredDeviceState);
    }

    [Fact]
    public void DeviceCommand_ExposesOperationAndTargetPorts()
    {
        var node = DeviceShellNodeViewModel.CreateCommandNode();
        Assert.Contains(node.Input, port => port.Title == "Operation" && port.PortType == NodePortType.Text);
        Assert.Equal("Shell", node.Input.Single(port => port.Title == "Operation").InitialValue);
        Assert.Contains(node.Input, port => port.Title == "Target" && port.PortType == NodePortType.Text);
        Assert.Contains(node.Output, port => port.Title == "Value" && port.PortType == NodePortType.Text);
    }

    [Theory]
    [InlineData("Device.Adb.Push")]
    [InlineData("Device.Adb.Pull")]
    [InlineData("Device.Hdc.Push")]
    [InlineData("Device.Hdc.Pull")]
    [InlineData("Device.Hdc.Shell")]
    [InlineData("Device.Hdc.Wait")]
    [InlineData("Device.Fastboot.GetVariable")]
    [InlineData("Device.Hdc.Install")]
    [InlineData("Device.Hdc.Uninstall")]
    [InlineData("Device.Shell.Command")]
    public void RetiredDeviceKeys_AreNotRegistered(string typeKey)
        => Assert.DoesNotContain(typeKey, NodeFactoryRegistrar.BuiltInTypeKeys);

    [Theory]
    [InlineData("Node_Device_File_Push", "Send File to Device", "发送文件到设备")]
    [InlineData("Node_Device_File_Pull", "Pull File from Device", "从设备拉取文件")]
    [InlineData("Node_Device_Shell", "Device Shell", "设备 shell")]
    [InlineData("Node_Device_Command", "Execute Command", "执行命令")]
    public void GenericDeviceLabels_HaveRequiredBilingualText(string key, string english, string chinese)
    {
        Assert.Equal(english, ReadValue("Node.resx", key));
        Assert.Equal(chinese, ReadValue("Node.zh-CN.resx", key));
    }

    [Fact]
    public void PartitionTableLabel_UsesRequiredChineseText()
        => Assert.Equal("获取分区表", ReadValue("Node.zh-CN.resx", "Node_Device_Table_Read"));

    private static string ReadValue(string module, string key)
    {
        var path = Path.Combine(FindRepositoryRoot(), "UotanStudio", "Locale", module);
        var values = XDocument.Load(path).Root!.Elements("data")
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
        throw new InvalidOperationException("Test host is not running from a UotanStudio checkout.");
    }
}