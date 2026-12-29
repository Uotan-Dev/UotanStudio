using System.Globalization;
using System.Text;
using System.Text.Json;
using UotanStudio.Pipeline.Projects;
using UotanStudio.Scripting;
using UotanStudio.Services;
using UotanStudio.Services.Plugins.Scripting;
using UotanStudio.Workflow.Execution;

namespace UotanStudio.Workflow.Nodes;

/// <summary>
/// Pure computation node that runs a bounded JavaScript program against JSON input.
/// <para>对 JSON 输入运行有界 JavaScript 程序的纯计算节点。</para>
/// </summary>
public sealed class JavaScriptNodeViewModel : FlowNodeViewModel
{
    /// <summary>Stable workflow node type key.<para>稳定的工作流节点类型键。</para></summary>
    public const string ScriptTypeKey = "Script.JavaScript";

    private const int MaximumScriptAssetBytes = 512 * 1024;
    private const string DefaultSource = """
        function main(input) {
            return input;
        }
        """;

    private static readonly Encoding StrictUtf8 = new UTF8Encoding(encoderShouldEmitUTF8Identifier: false, throwOnInvalidBytes: true);

    /// <summary>Creates a JavaScript node with its persisted source, input and output ports.
    /// <para>创建带有可持久化源码、输入与输出端口的 JavaScript 节点。</para></summary>
    public JavaScriptNodeViewModel() : base("JavaScript", NodeCategory.Data)
    {
        TypeKey = ScriptTypeKey;
        Input.Add(new NodeConnectorViewModel
        {
            Title = "Source",
            PortType = NodePortType.Text,
            InitialValue = DefaultSource,
            IsMultiline = true,
            DisplayResourceKey = "Node_Conn_Source"
        });
        Input.Add(new NodeConnectorViewModel
        {
            Title = "ScriptAsset",
            PortType = NodePortType.Text,
            InitialValue = string.Empty,
            DisplayResourceKey = "Node_Conn_ScriptAsset"
        });
        Input.Add(new NodeConnectorViewModel
        {
            Title = "InputJson",
            PortType = NodePortType.Text,
            InitialValue = "{}",
            IsMultiline = true,
            DisplayResourceKey = "Node_Conn_InputJson"
        });
        Output.Add(new NodeConnectorViewModel
        {
            Title = "Output",
            PortType = NodePortType.Any,
            DisplayResourceKey = "Node_Conn_Output"
        });
        Output.Add(new NodeConnectorViewModel
        {
            Title = "OutputJson",
            PortType = NodePortType.Text,
            DisplayResourceKey = "Node_Conn_OutputJson"
        });
    }

    /// <summary>Creates a new node instance for the built-in node catalog.
    /// <para>为内置节点目录创建新的节点实例。</para></summary>
    public static JavaScriptNodeViewModel Create() => new();

    /// <inheritdoc/>
    public override async Task ExecuteAsync(INodeExecutionContext context)
    {
        var cancellationToken = context.CancellationToken;
        var source = await ResolveSourceAsync(context, cancellationToken).ConfigureAwait(false);
        var inputJson = Convert.ToString(ReadInput("InputJson"), CultureInfo.InvariantCulture);
        if (string.IsNullOrWhiteSpace(inputJson))
        {
            inputJson = "{}";
        }
        var host = new PluginScriptHost(context.Package, context.ScriptHost);
        var result = await ScriptRunner.RunAsync(source, inputJson, host, ScriptLimits.Default, cancellationToken)
            .ConfigureAwait(false);
        foreach (var entry in result.Logs)
        {
            var level = entry.Level switch
            {
                ScriptLogLevel.Warn => LogLevel.Warn,
                ScriptLogLevel.Error => LogLevel.Error,
                _ => LogLevel.Info
            };
            context.Log.Write(level, Title, entry.Message);
        }
        if (!result.Success || result.Output is null)
        {
            throw new InvalidDataException(result.Error ?? "JavaScript node failed without an error message.");
        }
        using var document = JsonDocument.Parse(result.Output, new JsonDocumentOptions { MaxDepth = 32 });
        WriteOutput("Output", document.RootElement.Clone());
        WriteOutput("OutputJson", result.Output);
    }

    private async Task<string> ResolveSourceAsync(INodeExecutionContext context, CancellationToken cancellationToken)
    {
        var assetId = (Convert.ToString(ReadInput("ScriptAsset"), CultureInfo.InvariantCulture) ?? string.Empty).Trim();
        if (assetId.Length > 0)
        {
            var package = context.Package
                ?? throw new InvalidOperationException("A script asset requires an owning plugin package.");
            var asset = package.Assets.FirstOrDefault(candidate => string.Equals(candidate.Id, assetId, StringComparison.Ordinal))
                ?? throw new InvalidDataException($"Plugin script asset '{assetId}' was not found.");
            if (asset.Length > MaximumScriptAssetBytes)
            {
                throw new InvalidDataException($"Plugin script asset '{assetId}' exceeds {MaximumScriptAssetBytes} bytes.");
            }
            using var buffer = new MemoryStream(checked((int)asset.Length));
            await VisualPluginBundle.CopyAssetAsync(package, assetId, buffer, cancellationToken).ConfigureAwait(false);
            try
            {
                return StrictUtf8.GetString(buffer.GetBuffer(), 0, checked((int)buffer.Length));
            }
            catch (DecoderFallbackException error)
            {
                throw new InvalidDataException($"Plugin script asset '{assetId}' is not valid UTF-8.", error);
            }
        }
        var source = Convert.ToString(ReadInput("Source"), CultureInfo.InvariantCulture);
        if (string.IsNullOrWhiteSpace(source))
        {
            throw new InvalidDataException("JavaScript node requires source text or a plugin script asset id.");
        }
        return source;
    }
}