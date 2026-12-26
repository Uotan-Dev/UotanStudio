using UotanStudio.Pipeline.Projects;
using UotanStudio.Services;
using UotanStudio.Workflow.Execution;
using UotanStudio.Workflow.Nodes;
using Xunit;

namespace UotanStudio.Tests.Workflow;

public sealed class FirmwareValueTests : IDisposable
{
    private readonly DirectoryInfo _directory = Directory.CreateTempSubdirectory();
    private string OutputPath => Path.Combine(_directory.FullName, "output.img");

    public void Dispose() => _directory.Delete(recursive: true);

    [Theory]
    [InlineData("Firmware")]
    [InlineData("Public Key")]
    [InlineData("Private Key")]
    public async Task ExecuteAsync_DirectBytePort_RejectsPathsArtifactsAndStreams(string title)
    {
        var token = TestContext.Current.CancellationToken;
        var path = Path.Combine(_directory.FullName, "input.img");
        await using var file = new FileStream(path, FileMode.CreateNew, FileAccess.ReadWrite, FileShare.None);
        file.Write("AVB0"u8);
        file.Position = 0;
        await using var artifact = new FileStreamArtifact(path);

        foreach (var input in new object[] { path, new FileArtifact(path), artifact, file })
        {
            FlowNodeViewModel node = title switch
            {
                "Private Key" => VBMetaSignNodeViewModel.CreateSignNode(),
                _ => VBMetaVerifyNodeViewModel.CreateVerifyNode()
            };
            if (title == "Private Key")
            {
                SetInput(node, "VBMeta", path);
                SetInput(node, "Output Path", OutputPath);
            }
            else if (title == "Public Key")
            {
                SetInput(node, "Firmware", "AVB0"u8.ToArray());
            }
            var port = Assert.Single(node.Input, port => port.Title == title);
            Assert.Equal(NodePortType.ByteValue, port.SemanticType);
            port.Data = input;

            var error = await Assert.ThrowsAsync<InvalidOperationException>(() => node.ExecuteAsync(CreateContext(token)));

            Assert.Contains(title, error.Message, StringComparison.Ordinal);
            Assert.Equal(0, file.Position);
            Assert.False(File.Exists(OutputPath));
        }
    }

    private static void SetInput(FlowNodeViewModel node, string title, object value) =>
        Assert.Single(node.Input, port => port.Title == title).Data = value;

    private static ExecutionContextImpl CreateContext(CancellationToken token) => new(new SilentLog(), token, _ => { });

    private sealed class SilentLog : IUnifiedLog
    {
        public bool IsEnabled(LogLevel level) => false;
        public void SetMinimumLevel(LogLevel level) { }
        public void Write(LogLevel level, string source, string message) { }
        public void Write(LogLevel level, string source, string format, params object[] args) { }
    }
}