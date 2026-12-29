using System.Buffers;
using System.Text;
using System.Text.Json;
using UotanStudio.Pipeline.Projects;
using UotanStudio.Scripting;

namespace UotanStudio.Services.Plugins.Scripting;

internal sealed class PluginScriptHost : IScriptHost
{
    private readonly VisualPluginPackage? _package;
    private readonly IScriptHost? _inner;
    private readonly string[] _operations;

    internal PluginScriptHost(VisualPluginPackage? package, IScriptHost? inner)
    {
        _package = package;
        _inner = inner;
        var operations = new HashSet<string>(StringComparer.Ordinal);
        if (package is not null)
        {
            operations.Add("plugin.describe");
        }
        if (inner is not null)
        {
            operations.UnionWith(inner.Operations);
        }
        _operations = [.. operations.OrderBy(name => name, StringComparer.Ordinal)];
    }

    public IReadOnlyCollection<string> Operations => _operations;

    public string Invoke(string operation, string argumentsJson, CancellationToken cancellationToken)
    {
        cancellationToken.ThrowIfCancellationRequested();
        if (string.Equals(operation, "plugin.describe", StringComparison.Ordinal) && _package is not null)
        {
            return DescribePackage(_package);
        }
        if (_inner is not null && _inner.Operations.Contains(operation))
        {
            return _inner.Invoke(operation, argumentsJson, cancellationToken);
        }
        throw new InvalidOperationException($"Host operation '{operation}' is not available.");
    }

    private static string DescribePackage(VisualPluginPackage package)
    {
        var buffer = new ArrayBufferWriter<byte>();
        using (var writer = new Utf8JsonWriter(buffer))
        {
            writer.WriteStartObject();
            writer.WriteString("id", package.Manifest.Id);
            writer.WriteString("version", package.Manifest.Version);
            writer.WriteString("name", package.Manifest.Name);
            writer.WriteNumber("formatVersion", package.FormatVersion);
            writer.WriteNumber("assetCount", package.Assets.Count);
            writer.WriteEndObject();
        }
        return Encoding.UTF8.GetString(buffer.WrittenSpan);
    }
}