namespace UotanStudio.WindowsImage.Cbs;

/// <summary>Orders CBS manifests by package dependency. <para>按包依赖关系排序 CBS 清单。</para></summary>
public static class CbsComponentPlanner
{
    /// <summary>Returns manifests in dependency-first order. <para>按依赖优先顺序返回清单。</para></summary>
    /// <param name="manifests">The manifests to order. <para>待排序清单。</para></param>
    /// <returns>A dependency-first list. <para>依赖优先的列表。</para></returns>
    public static IReadOnlyList<CbsManifest> Order(IEnumerable<CbsManifest> manifests)
    {
        ArgumentNullException.ThrowIfNull(manifests);
        var items = manifests.ToDictionary(item => item.Name, StringComparer.OrdinalIgnoreCase);
        var state = new Dictionary<string, byte>(StringComparer.OrdinalIgnoreCase);
        var output = new List<CbsManifest>(items.Count);
        foreach (var item in items.Values) Visit(item);
        return output;

        void Visit(CbsManifest item)
        {
            if (state.TryGetValue(item.Name, out var marker))
            {
                if (marker == 1) { throw new InvalidDataException("The CBS component dependency graph contains a cycle."); }
                return;
            }
            state[item.Name] = 1;
            foreach (var dependency in item.Dependencies)
            {
                if (items.TryGetValue(dependency.Name, out var target)) { Visit(target); }
            }
            state[item.Name] = 2;
            output.Add(item);
        }
    }
}