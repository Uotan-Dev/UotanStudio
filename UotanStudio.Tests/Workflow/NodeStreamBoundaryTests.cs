using UotanStudio.Pipeline.Projects;
using UotanStudio.Services;
using UotanStudio.Workflow.Execution;
using UotanStudio.Workflow.Nodes;
using Xunit;

namespace UotanStudio.Tests.Workflow;

public sealed class NodeStreamBoundaryTests : IDisposable
{
    private const long PrefixLength = 64L * 1024 * 1024;
    private readonly DirectoryInfo _directory = Directory.CreateTempSubdirectory();

    public void Dispose() => _directory.Delete(recursive: true);

    [Fact]
    public async Task ToBytes_FileAndStreamInputs_RejectsWithoutOpeningOrReading()
    {
        var token = TestContext.Current.CancellationToken;
        var path = Path.Combine(_directory.FullName, "input.bin");
        await using var writer = new FileStream(path, FileMode.CreateNew, FileAccess.ReadWrite, FileShare.None);
        writer.WriteByte(0x42);
        writer.Position = 0;
        await using var artifact = new TrackingArtifact(path);

        Assert.Throws<InvalidOperationException>(() => NodeDataUtil.ToBytes(new FileArtifact(path), token));
        Assert.Throws<InvalidOperationException>(() => NodeDataUtil.ToBytes(path, token));
        Assert.Throws<InvalidOperationException>(() => NodeDataUtil.ToBytes(artifact, token));
        Assert.Throws<InvalidOperationException>(() => NodeDataUtil.ToBytes(writer, token));
        Assert.Equal(0, artifact.OpenCount);
        Assert.Equal(0, writer.Position);
    }

    [Fact]
    public void ToBytes_DirectValues_PreservesBytesAndEncodesText()
    {
        var token = TestContext.Current.CancellationToken;
        byte[] bytes = [0, 0xFE, 0xFF];

        Assert.Equal(bytes, NodeDataUtil.ToBytes(bytes, token));
        Assert.Equal("流:值"u8.ToArray(), NodeDataUtil.ToBytes("流:值", token));
    }

    [Fact]
    public void ToBytes_PreCanceledInput_PropagatesCancellationBeforeConversion()
    {
        var token = new CancellationToken(canceled: true);

        var error = Assert.ThrowsAny<OperationCanceledException>(() => NodeDataUtil.ToBytes("text", token));

        Assert.Equal(token, error.CancellationToken);
    }

    [Fact]
    public async Task OpenRead_FileSources_ReopensOriginalFileWithIndependentCursors()
    {
        var path = Path.Combine(_directory.FullName, "input.bin");
        using (var file = File.Create(path))
        {
            file.WriteByte(0x42);
            file.WriteByte(0x43);
        }
        await using var artifact = new TrackingArtifact(path);

        foreach (var input in new object[] { path, new FileArtifact(path), artifact })
        {
            await using var first = Assert.IsType<FileStream>(NodeDataUtil.OpenRead(input));
            Assert.Equal(path, first.Name);
            Assert.Equal(0x42, first.ReadByte());
            await using var second = Assert.IsType<FileStream>(NodeDataUtil.OpenRead(input));
            Assert.Equal(path, second.Name);
            Assert.Equal(0x42, second.ReadByte());
            Assert.Equal(0x43, first.ReadByte());
        }
        Assert.Equal(2, artifact.OpenCount);
    }

    [Fact]
    public async Task OpenRead_CanceledRead_LeavesSourceAtFirstByte()
    {
        var path = Path.Combine(_directory.FullName, "input.bin");
        using (var file = File.Create(path))
        {
            file.WriteByte(0x42);
        }
        await using var artifact = new FileStreamArtifact(path);
        await using var stream = NodeDataUtil.OpenRead(artifact);
        Assert.NotNull(stream);
        using var source = CancellationTokenSource.CreateLinkedTokenSource(TestContext.Current.CancellationToken);
        await source.CancelAsync();

        var error = await Assert.ThrowsAnyAsync<OperationCanceledException>(() =>
            stream.ReadAsync(new byte[1].AsMemory(), source.Token).AsTask());

        Assert.Equal(source.Token, error.CancellationToken);
        Assert.Equal(0x42, stream.ReadByte());
    }

    [Fact]
    public async Task ExecuteAsync_LargeFileHash_IncludesFinalPartialBlock()
    {
        var path = CreateLargeFile("hash.bin", 0xA5);
        var node = DataNodeViewModel.CreateChecksumNode();
        Assert.Single(node.Input, port => port.Title == "Data").Data = path;
        Assert.Single(node.Input, port => port.Title == "Algorithm").Data = "sha256";

        await node.ExecuteAsync(CreateContext());

        var hash = Assert.Single(node.Output, port => port.Title == "Hash").Data;
        Assert.Equal("338c72bba8b66b701e772d7cd7c2beb63f487cbd6c5ccc666c33dbc9cb123ab2", hash);
    }

    [Theory]
    [InlineData(0xA5, true)]
    [InlineData(0xA4, false)]
    [InlineData(null, false)]
    public async Task ExecuteAsync_LargeFileComparison_ChecksTailAndLength(int? lastByte, bool expected)
    {
        var left = new FileArtifact(CreateLargeFile("left.bin", 0xA5));
        await using var right = new TrackingArtifact(CreateLargeFile("right.bin", lastByte));
        var node = DataNodeViewModel.CreateCompareNode();
        Assert.Single(node.Input, port => port.Title == "Data A").Data = left;
        Assert.Single(node.Input, port => port.Title == "Data B").Data = right;

        await node.ExecuteAsync(CreateContext());

        Assert.Equal(expected, Assert.Single(node.Output, port => port.Title == "Match").Data);
        Assert.Equal(1, right.OpenCount);
    }

    private string CreateLargeFile(string name, int? lastByte)
    {
        var path = Path.Combine(_directory.FullName, name);
        using var file = File.Create(path);
        file.SetLength(PrefixLength);
        if (lastByte.HasValue)
        {
            file.Position = PrefixLength;
            file.WriteByte(checked((byte)lastByte.Value));
        }
        return path;
    }

    private static ExecutionContextImpl CreateContext() =>
        new(new SilentLog(), TestContext.Current.CancellationToken, _ => { });

    private sealed class TrackingArtifact(string path) : StreamArtifact
    {
        public int OpenCount { get; private set; }
        public override long? Length => null;
        public override string DisplayName => Path.GetFileName(path);

        public override Stream OpenRead()
        {
            OpenCount++;
            return File.OpenRead(path);
        }

        public override ValueTask DisposeAsync() => ValueTask.CompletedTask;
    }

    private sealed class SilentLog : IUnifiedLog
    {
        public bool IsEnabled(LogLevel level) => false;
        public void SetMinimumLevel(LogLevel level) { }
        public void Write(LogLevel level, string source, string message) { }
        public void Write(LogLevel level, string source, string format, params object[] args) { }
    }
}