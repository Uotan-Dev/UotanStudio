using System.Text.Json;
using UotanStudio.Scripting;
using Xunit;

namespace UotanStudio.Tests.Scripting;

public sealed class StructuredScriptRuntimeTests
{
    [Fact]
    public async Task RunAsync_JsonInputAndHostBridge_ReturnsStructuredJsonAndLogs()
    {
        const string source = """
            function main(input) {
                const info = uotan.invoke("plugin.describe", {});
                uotan.log.info("ready");
                return { sum: input.values[0] + input.values[1], id: info.id, text: input.text };
            }
            """;
        var host = new RecordingHost();

        var result = await ScriptRunner.RunAsync(source,
            "{\"values\":[2,3],\"text\":\"镜像\"}", host, cancellationToken: TestContext.Current.CancellationToken);

        Assert.True(result.Success, result.Error);
        using var output = JsonDocument.Parse(result.Output!);
        Assert.Equal(5, output.RootElement.GetProperty("sum").GetInt32());
        Assert.Equal("demo.plugin", output.RootElement.GetProperty("id").GetString());
        Assert.Equal("镜像", output.RootElement.GetProperty("text").GetString());
        Assert.Equal("plugin.describe", host.LastOperation);
        Assert.Equal("{}", host.LastArguments);
        var entry = Assert.Single(result.Logs);
        Assert.Equal(ScriptLogLevel.Info, entry.Level);
        Assert.Equal("ready", entry.Message);
    }

    [Fact]
    public async Task RunAsync_ClrInteropGlobals_AreNotExposed()
    {
        const string source = """
            function main() {
                return { system: typeof System, process: typeof process, require: typeof require };
            }
            """;

        var result = await ScriptRunner.RunAsync(source, cancellationToken: TestContext.Current.CancellationToken);

        Assert.True(result.Success, result.Error);
        using var output = JsonDocument.Parse(result.Output!);
        Assert.All(output.RootElement.EnumerateObject(), property => Assert.Equal("undefined", property.Value.GetString()));
    }

    [Fact]
    public async Task RunAsync_UndefinedResult_ProducesNullJson()
    {
        var result = await ScriptRunner.RunAsync("function main() {}", cancellationToken: TestContext.Current.CancellationToken);

        Assert.True(result.Success, result.Error);
        Assert.Equal("null", result.Output);
    }

    [Fact]
    public async Task RunAsync_UnlistedHostOperation_FailsClosed()
    {
        const string source = "function main() { return uotan.invoke('device.flash', {}); }";

        var result = await ScriptRunner.RunAsync(source, cancellationToken: TestContext.Current.CancellationToken);

        Assert.False(result.Success);
        Assert.Contains("not available", result.Error, StringComparison.OrdinalIgnoreCase);
    }

    [Fact]
    public async Task RunAsync_InvalidSerializedOutput_FailsInsteadOfCoercing()
    {
        const string source = "function main() { JSON.stringify = function () { return 'not json'; }; return 1; }";

        var result = await ScriptRunner.RunAsync(source, cancellationToken: TestContext.Current.CancellationToken);

        Assert.False(result.Success);
        Assert.Contains("JSON", result.Error, StringComparison.OrdinalIgnoreCase);
    }

    [Fact]
    public async Task RunAsync_ResultOverLimit_FailsWithoutTruncation()
    {
        var limits = ScriptLimits.Default with { MaxResultLength = 32 };

        var result = await ScriptRunner.RunAsync("function main() { return 'x'.repeat(200); }", limits: limits,
            cancellationToken: TestContext.Current.CancellationToken);

        Assert.False(result.Success);
        Assert.Null(result.Output);
        Assert.Contains("result exceeds", result.Error, StringComparison.OrdinalIgnoreCase);
    }

    [Fact]
    public async Task RunAsync_AstNodeOverLimit_FailsBeforeExecution()
    {
        var limits = ScriptLimits.Default with { MaxNodeCount = 5 };
        const string source = "function main() { const a = 1; const b = 2; const c = 3; return a + b + c; }";

        var result = await ScriptRunner.RunAsync(source, limits: limits, cancellationToken: TestContext.Current.CancellationToken);

        Assert.False(result.Success);
        Assert.Contains("abstract syntax tree", result.Error, StringComparison.OrdinalIgnoreCase);
    }

    [Fact]
    public async Task RunAsync_InfiniteLoop_IsStoppedByTimeout()
    {
        var limits = ScriptLimits.Default with { Timeout = TimeSpan.FromMilliseconds(100), MaxStatements = 1_000_000 };

        var result = await ScriptRunner.RunAsync("function main() { while (true) {} }", limits: limits,
            cancellationToken: TestContext.Current.CancellationToken);

        Assert.False(result.Success);
    }

    private sealed class RecordingHost : IScriptHost
    {
        public IReadOnlyCollection<string> Operations => ["plugin.describe"];
        public string? LastOperation { get; private set; }
        public string? LastArguments { get; private set; }

        public string Invoke(string operation, string argumentsJson, CancellationToken cancellationToken)
        {
            LastOperation = operation;
            LastArguments = argumentsJson;
            return "{\"id\":\"demo.plugin\",\"version\":\"1.0.0\"}";
        }
    }
}