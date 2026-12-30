using System.Text.RegularExpressions;

namespace UotanStudio.Pipeline.Projects;

/// <summary>
/// Structural validation for untrusted visual-plugin JSON.
/// <para>针对不可信视觉插件 JSON 的结构性校验。</para>
/// </summary>
public static partial class VisualPluginValidation
{
    /// <summary>
    /// Maximum accepted JSON package size.
    /// <para>允许的 JSON 插件包最大体积。</para>
    /// </summary>
    public const long MaximumFileSize = 8 * 1024 * 1024;

    /// <summary>
    /// Maximum number of graph nodes.
    /// <para>图节点数量上限。</para>
    /// </summary>
    public const int MaximumNodeCount = 1024;

    /// <summary>
    /// Maximum number of graph connections.
    /// <para>图连接数量上限。</para>
    /// </summary>
    public const int MaximumConnectionCount = 4096;

    /// <summary>
    /// Maximum total number of declared graph and public ports.
    /// <para>声明的图端口与公共端口总数上限。</para>
    /// </summary>
    public const int MaximumPortCount = 16384;

    /// <summary>Validates a package without consulting host node registrations.
    /// <para>校验插件包的结构，不查询宿主节点注册信息。</para></summary>
    /// <param name="package">Package parsed from untrusted JSON.
    /// <para>由不可信 JSON 解析得到的插件包。</para></param>
    /// <returns>An empty list when every structural check passes; otherwise one message per problem found. A fatal structural problem ends validation early.
    /// <para>所有结构检查均通过时返回空列表；否则每发现一个问题返回一条消息。致命的结构问题会提前结束校验。</para></returns>
    /// <exception cref="ArgumentNullException"><paramref name="package"/> is <see langword="null"/>.
    /// <para><paramref name="package"/> 为 <see langword="null"/>。</para></exception>
    public static IReadOnlyList<string> Validate(VisualPluginPackage package)
    {
        ArgumentNullException.ThrowIfNull(package);
        return ValidateCore(package);
    }

    /// <summary>Identifies retired non-local workflow domains, including older node names.
    /// <para>识别已移除的非本地工作流类型域，包括旧节点名称。</para></summary>
    /// <param name="typeKey">Stored node key.<para>保存的节点类型键。</para></param>
    /// <returns>True for a device or network node.<para>设备或网络节点返回真。</para></returns>
    public static bool IsNonLocalNode(string? typeKey) =>
        typeKey?.StartsWith("Device.", StringComparison.OrdinalIgnoreCase) == true
        || typeKey?.StartsWith("Network.", StringComparison.OrdinalIgnoreCase) == true;

    private static IReadOnlyList<string> ValidateCore(VisualPluginPackage package)
    {
        ArgumentNullException.ThrowIfNull(package);
        var errors = new List<string>();
        if (package.Manifest is null || package.Graph is null)
        {
            return ["Plugin manifest and graph must not be null."];
        }
        if (!Enum.IsDefined(package.Kind))
        {
            errors.Add("Unknown visual-plugin package kind.");
        }
        if (package.FormatVersion != VisualPluginPackage.CurrentFormatVersion)
        {
            errors.Add($"Unsupported visual-plugin format version {package.FormatVersion}; expected {VisualPluginPackage.CurrentFormatVersion}.");
        }

        if (package.Assets is null || package.Assets.Count > VisualPluginBundle.MaximumAssetCount)
        {
            return ["Patch resource collection is null or exceeds the resource count limit."];
        }
        var assetIds = new HashSet<string>(StringComparer.Ordinal);
        long assetBytes = 0;
        foreach (var asset in package.Assets)
        {
            if (asset is null || asset.Id is null || !PortIdPattern().IsMatch(asset.Id)
                || !assetIds.Add(asset.Id) || string.IsNullOrWhiteSpace(asset.Name) || asset.Name.Length > 255
                || asset.Length is < 0 or > VisualPluginBundle.MaximumAssetSize
                || asset.Sha256 is null || asset.Sha256.Length != 64 || !asset.Sha256.All(Uri.IsHexDigit))
            {
                errors.Add("Patch resource has an invalid identity, name, length or SHA-256.");
                continue;
            }
            assetBytes += asset.Length;
        }
        if (assetBytes > VisualPluginBundle.MaximumTotalAssetSize)
        {
            errors.Add("Patch resources exceed the total size limit.");
        }

        var manifest = package.Manifest;
        if (manifest.Dependencies is null || manifest.Conflicts is null
            || manifest.Dependencies.Count > 256 || manifest.Conflicts.Count > 256)
        {
            return ["Package dependency/conflict lists must not be null or exceed 256 entries."];
        }
        var dependencyIds = new HashSet<string>(StringComparer.OrdinalIgnoreCase);
        foreach (var dependency in manifest.Dependencies)
        {
            if (dependency is null || dependency.Id is null || !PluginIdPattern().IsMatch(dependency.Id)
                || !dependencyIds.Add(dependency.Id) || string.Equals(dependency.Id, manifest.Id, StringComparison.OrdinalIgnoreCase))
            {
                errors.Add("Package dependency id is invalid, duplicated or self-referential.");
                continue;
            }
            if (dependency.MinimumVersion is not null && !VisualPluginDependency.TryParseVersion(dependency.MinimumVersion, out _)
                || dependency.MaximumVersionExclusive is not null && !VisualPluginDependency.TryParseVersion(dependency.MaximumVersionExclusive, out _))
            {
                errors.Add("Dependency bounds must use canonical major.minor.patch numeric versions.");
            }
            else if (dependency.MinimumVersion is not null && dependency.MaximumVersionExclusive is not null
                     && Version.Parse(dependency.MinimumVersion) >= Version.Parse(dependency.MaximumVersionExclusive))
            {
                errors.Add("Dependency version range must have an inclusive minimum below its exclusive maximum.");
            }
        }
        var conflictIds = new HashSet<string>(StringComparer.OrdinalIgnoreCase);
        foreach (var conflict in manifest.Conflicts)
        {
            if (conflict is null || !PluginIdPattern().IsMatch(conflict) || !conflictIds.Add(conflict)
                || string.Equals(conflict, manifest.Id, StringComparison.OrdinalIgnoreCase) || dependencyIds.Contains(conflict))
            {
                errors.Add("Package conflict id is invalid, duplicated, self-referential or also required.");
            }
        }
        if (manifest.RequiredNodeTypes is null || manifest.Platforms is null || manifest.Capabilities is null
            || manifest.RequiredNodeTypes.Any(string.IsNullOrWhiteSpace)
            || manifest.Platforms.Any(string.IsNullOrWhiteSpace)
            || manifest.Capabilities.Any(string.IsNullOrWhiteSpace))
        {
            return ["Plugin dependency, platform and capability lists must contain nonempty values and must not be null."];
        }
        if (manifest.Id is null || !PluginIdPattern().IsMatch(manifest.Id))
            errors.Add("Plugin id must use lowercase ASCII letters, digits, dots, underscores, or hyphens.");
        if (string.IsNullOrWhiteSpace(manifest.Name) || manifest.Name.Length > 128)
            errors.Add("Plugin name must contain between 1 and 128 characters.");
        if (string.IsNullOrWhiteSpace(manifest.Version) || manifest.Version.Length > 64)
            errors.Add("Plugin version must contain between 1 and 64 characters.");
        if (manifest.NodeApiVersion < 1)
            errors.Add($"Invalid node API version {manifest.NodeApiVersion}; the host supports node API versions 1 through {VisualPluginManifest.CurrentNodeApiVersion}.");
        else if (manifest.NodeApiVersion > VisualPluginManifest.CurrentNodeApiVersion)
            errors.Add($"Unsupported node API version {manifest.NodeApiVersion}; the host supports node API versions 1 through {VisualPluginManifest.CurrentNodeApiVersion}.");

        if (manifest.Permissions is null || manifest.Permissions.Count > 16
            || manifest.Permissions.Any(string.IsNullOrWhiteSpace)
            || manifest.Permissions.Any(name => !PluginPermissions.TryParse(name, out _))
            || manifest.Permissions.Distinct(StringComparer.OrdinalIgnoreCase).Count() != manifest.Permissions.Count)
        {
            errors.Add("Plugin permissions must name known capabilities without duplicates.");
        }
        if (manifest.Publisher is { } publisher)
        {
            if (publisher.Id is null || !PluginIdPattern().IsMatch(publisher.Id)
                || string.IsNullOrWhiteSpace(publisher.Name) || publisher.Name.Length > 128
                || !PluginSignature.IsValidFingerprint(publisher.Fingerprint)
                || !PluginSignature.IsValidPublicKey(publisher.PublicKey))
            {
                errors.Add("Plugin publisher identity, fingerprint or public key is invalid.");
            }
        }
        if (manifest.Signature is { } signature)
        {
            if (manifest.Publisher is null)
            {
                errors.Add("A signed plugin must declare its publisher identity.");
            }
            else if (string.IsNullOrEmpty(signature.Value) || !PluginSignatureAlgorithms.IsKnown(signature.Algorithm))
            {
                errors.Add("Plugin signature algorithm or value is invalid.");
            }
            else
            {
                var verification = PluginSignature.Verify(package);
                if (!verification.IsValid)
                {
                    errors.Add(verification.Error ?? "Plugin signature does not match its payload.");
                }
            }
        }

        var graph = package.Graph;
        if (graph.FormatVersion != WorkflowSnapshot.CurrentFormatVersion)
        {
            errors.Add($"Unsupported embedded workflow version {graph.FormatVersion}.");
        }
        if (graph.Nodes is null || graph.Connections is null
            || graph.Nodes.Any(node => node is null || node.InputPorts is null || node.OutputPorts is null)
            || graph.Connections.Any(connection => connection is null))
        {
            return ["Plugin graph collections and their elements must not be null."];
        }
        if (graph.Nodes.Count > MaximumNodeCount)
            errors.Add($"Plugin graph exceeds {MaximumNodeCount} nodes.");
        if (graph.Connections.Count > MaximumConnectionCount)
            errors.Add($"Plugin graph exceeds {MaximumConnectionCount} connections.");
        if (errors.Count > 0)
        {
            return errors;
        }

        var nodesById = new Dictionary<string, NodeDto>(StringComparer.Ordinal);
        long portCount = 0;
        foreach (var node in graph.Nodes)
        {
            if (string.IsNullOrWhiteSpace(node.InstanceId))
            {
                errors.Add("Every graph node must have an instance id.");
                continue;
            }
            if (!nodesById.TryAdd(node.InstanceId, node))
                errors.Add($"Duplicate graph node id '{node.InstanceId}'.");
            if (string.IsNullOrWhiteSpace(node.TypeKey))
                errors.Add($"Graph node '{node.InstanceId}' has no type key.");
            ValidateNodePorts(node.InstanceId, node.InputPorts, "input", errors);
            ValidateNodePorts(node.InstanceId, node.OutputPorts, "output", errors);
            portCount += node.InputPorts.Count + node.OutputPorts.Count;
        }
        if (portCount > MaximumPortCount)
            errors.Add($"Plugin graph exceeds {MaximumPortCount} declared ports.");

        foreach (var connection in graph.Connections)
        {
            ValidateEndpoint(connection.SourceInstanceId, connection.SourcePortId,
                connection.SourceConnectorTitle, "source", true, nodesById, errors);
            ValidateEndpoint(connection.TargetInstanceId, connection.TargetPortId,
                connection.TargetConnectorTitle, "target", false, nodesById, errors);
        }

        if (manifest.RequiredNodeTypes.Any(IsNonLocalNode) || graph.Nodes.Any(node => IsNonLocalNode(node.TypeKey))
            || manifest.Capabilities.Any(name => name.Trim().ToUpperInvariant() is "REQUIRESDEVICE" or "MUTATESDEVICE" or "READSDEVICE" or "REQUIRESNETWORK")
            || manifest.Permissions?.Any(name => PluginPermissions.TryParse(name, out var permission)
                && permission != PluginPermission.FileWrite) == true)
        {
            errors.Add("Only local workflow nodes are supported. Device and network nodes have been removed.");
        }
        var declaredTypes = manifest.RequiredNodeTypes.ToHashSet(StringComparer.OrdinalIgnoreCase);
        foreach (var typeKey in graph.Nodes.Select(node => node.TypeKey).Where(typeKey => !string.IsNullOrWhiteSpace(typeKey)))
        {
            if (!declaredTypes.Contains(typeKey))
                errors.Add($"Required node type '{typeKey}' is not declared by the manifest.");
        }

        return errors;
    }

    private static void ValidateNodePorts(string nodeId, IReadOnlyList<NodePortDto> ports, string direction,
        ICollection<string> errors)
    {
        var ids = new HashSet<string>(StringComparer.Ordinal);
        foreach (var port in ports)
        {
            if (port is null)
            {
                errors.Add($"Graph node '{nodeId}' has a null {direction} port.");
                continue;
            }
            if (port.Id is null || !PortIdPattern().IsMatch(port.Id) || !ids.Add(port.Id))
                errors.Add($"Graph node '{nodeId}' {direction} port id '{port.Id}' is invalid or duplicated.");
            if (string.IsNullOrWhiteSpace(port.Title) || port.Title.Length > 128)
                errors.Add($"Graph node '{nodeId}' {direction} port '{port.Id}' has an invalid title.");
            if (!IsKnownPortType(port.PortType))
                errors.Add($"Graph node '{nodeId}' {direction} port '{port.Id}' has unknown type '{port.PortType}'.");
            if (port.MaxConnections < 0)
                errors.Add($"Graph node '{nodeId}' {direction} port '{port.Id}' has a negative connection limit.");
        }
    }

    private static void ValidateEndpoint(string? nodeId, string? portId, string title, string role, bool output,
        IReadOnlyDictionary<string, NodeDto> nodesById, ICollection<string> errors)
    {
        if (string.IsNullOrWhiteSpace(nodeId) || !nodesById.TryGetValue(nodeId, out var node))
        {
            errors.Add($"Connection {role} node '{nodeId}' does not exist.");
            return;
        }
        if (string.IsNullOrWhiteSpace(portId) && string.IsNullOrWhiteSpace(title))
            errors.Add($"Connection {role} port has neither a stable id nor a legacy title.");
        var ports = output ? node.OutputPorts : node.InputPorts;
        if (!string.IsNullOrWhiteSpace(portId) && ports.Count > 0
            && !ports.Any(port => port is not null && string.Equals(port.Id, portId, StringComparison.Ordinal)))
        {
            errors.Add($"Connection {role} port '{portId}' does not exist on node '{nodeId}'.");
        }
    }

    internal static bool IsValidPluginId(string? id) => id is not null && PluginIdPattern().IsMatch(id);

    private static bool IsKnownPortType(string value) => value is
        "Any" or "Flow" or "Path" or "Data" or "Text" or "Number" or "Boolean" or "PatchWorkspace" or "PatchAsset"
        or "ImageEdits" or "Record" or "List" or "Artifact" or "Document"
        or "FilePath" or "DirectoryPath" or "ImagePath" or "FileList" or "DirectoryList" or "ImageList"
        or "TextList" or "NumberList" or "ByteValue" or "Component";

    [GeneratedRegex("^[a-z0-9][a-z0-9._-]{2,127}$", RegexOptions.CultureInvariant)]
    private static partial Regex PluginIdPattern();

    [GeneratedRegex("^[A-Za-z0-9][A-Za-z0-9._-]{0,127}$", RegexOptions.CultureInvariant)]
    private static partial Regex PortIdPattern();
}