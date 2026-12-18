using UotanStudio.Pipeline.Projects;
using UotanStudio.Workflow.Nodes;
using UotanStudio.Workflow.Registry;

namespace UotanStudio.Services.Patching;

/// <summary>Inspects actual graphs rather than trusting plugin capability declarations.<para>检查实际的节点图，而不是轻信插件的能力声明。</para></summary>
internal static class PatchWorkflowPolicy
{
    /// <summary>
    /// Inspects the whole graph as one unit.
    /// <para>把整张图作为一个整体检查。</para>
    /// </summary>
    /// <param name="nodes">Nodes of the graph.<para>图的节点。</para></param>
    /// <returns>Whether any node writes patches and whether every node is patch-safe.
    /// <para>是否存在写入补丁的节点，以及每个节点是否都补丁安全。</para></returns>
    internal static (bool HasPatches, bool Safe) Inspect(IReadOnlyList<FlowNodeViewModel> nodes)
    {
        var hasPatches = false;
        var safe = true;
        var visiting = new HashSet<string>(StringComparer.OrdinalIgnoreCase);
        foreach (var node in nodes)
        {
            if (node is CompositeNodeViewModel composite)
            {
                InspectPackage(composite.Package, visiting, ref hasPatches, ref safe, 0);
            }
            else
            {
                InspectType(node.TypeKey, visiting, ref hasPatches, ref safe, 0);
            }
        }
        return (hasPatches, safe);
    }

    private static void InspectPackage(VisualPluginPackage package, HashSet<string> visiting,
        ref bool hasPatches, ref bool safe, int depth)
    {
        if (depth >= 32 || !visiting.Add(package.NodeTypeKey))
        {
            safe = false;
            return;
        }
        foreach (var node in package.Graph.Nodes)
        {
            if (node.CompositePackage is { } embedded)
            {
                InspectPackage(embedded, visiting, ref hasPatches, ref safe, depth + 1);
            }
            else
            {
                InspectType(node.TypeKey, visiting, ref hasPatches, ref safe, depth + 1);
            }
        }
        visiting.Remove(package.NodeTypeKey);
    }

    private static void InspectType(string? type, HashSet<string> visiting,
        ref bool hasPatches, ref bool safe, int depth)
    {
        if (type is null) { safe = false; return; }
        var descriptor = NodeFactoryRegistrar.Descriptors.FirstOrDefault(candidate => candidate.TypeKey == type);
        if (NodeFactoryRegistrar.BuiltInTypeKeys.Contains(type) && descriptor is not null)
        {
            hasPatches |= descriptor.Capabilities.HasFlag(NodeCapability.PatchOperation);
            safe &= descriptor.Capabilities.HasFlag(NodeCapability.PatchSafe);
        }
        else if (NodeFactoryRegistrar.TryGetVisualPluginPackage(type, out var package))
        {
            InspectPackage(package, visiting, ref hasPatches, ref safe, depth);
        }
        else
        {
            safe = false;
        }
    }
}