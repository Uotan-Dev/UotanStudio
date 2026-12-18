using System.Text.Json;
using UotanStudio.Services.Projects;
using UotanStudio.Workflow.Registry;
using Xunit;

namespace UotanStudio.Tests.Workflow;

public class WorkflowStageRemovalTests
{
    [Fact]
    public async Task WorkflowPersistence_RoundTrip_OmitsExecutionStage()
    {
        var descriptor = Assert.Single(NodeFactoryRegistrar.Descriptors,
            item => string.Equals(item.TypeKey, "Device.Read", StringComparison.Ordinal));
        var node = descriptor.Factory();
        node.InstanceId = "stage-free-node";
        node.CustomName = "Stage free";
        var path = Path.Combine(Path.GetTempPath(), "uotan-workflow-" + Guid.NewGuid().ToString("N") + ".uotan");
        try
        {
            Assert.True(await WorkflowPersistenceService.SaveAsync(path, [node], [], TestContext.Current.CancellationToken));
            var json = await File.ReadAllTextAsync(path, TestContext.Current.CancellationToken);
            Assert.DoesNotContain("ExecutionStage", json, StringComparison.Ordinal);
            using var document = JsonDocument.Parse(json);
            var persistedNode = Assert.Single(document.RootElement.GetProperty("Nodes").EnumerateArray());
            Assert.False(persistedNode.TryGetProperty("ExecutionStage", out _));
            var loaded = await WorkflowPersistenceService.LoadAsync(path, TestContext.Current.CancellationToken);
            Assert.NotNull(loaded);
            var restored = Assert.Single(loaded!.Nodes);
            Assert.Equal("stage-free-node", restored.InstanceId);
            Assert.Equal(node.TypeKey, restored.TypeKey);
            Assert.Equal("Stage free", restored.CustomName);
        }
        finally
        {
            File.Delete(path);
        }
    }
}