using System.Text;
using System.Text.RegularExpressions;
using UotanStudio.Core.Text;
using UotanStudio.FileSystem.Rebuilding;

namespace UotanStudio.FileSystem.Metadata;

/// <summary>Infers file object contexts for edited or newly added entries through the shared file_contexts
/// engine without inventing process domains or executable entrypoint types.
/// <para>通过共享 file_contexts 引擎为编辑或新增条目推断文件对象上下文，不虚构进程域或可执行入口类型。</para></summary>
internal sealed class SelinuxFileLabelInference
{
    private readonly Dictionary<string, PreservedInodeEntry> originals;
    private readonly Dictionary<(string Parent, int Kind), PreservedInodeEntry[]> siblings;
    private readonly List<SelinuxFileContexts> policies = [];
    private readonly string? mount;
    private readonly bool systemAsRoot;
    private readonly bool labeled;
    private readonly bool nulTerminated;

    internal SelinuxFileLabelInference(string root, Dictionary<string, PreservedInodeEntry> originals,
        Dictionary<string, string> projection, string? partition, Dictionary<string, string>? imagePaths = null,
        string? format = null)
    {
        this.originals = originals;
        siblings = originals.Where(p => p.Key.Length != 0).GroupBy(p => (Parent(p.Key), p.Value.Mode & 0xF000))
            .ToDictionary(g => g.Key, g => g.Select(p => p.Value).ToArray());
        labeled = originals.Values.Any(e => e.Xattrs?.ContainsKey("security.selinux") == true);
        nulTerminated = !string.Equals(format, "EROFS", StringComparison.OrdinalIgnoreCase)
            && !string.Equals(format, "F2FS", StringComparison.OrdinalIgnoreCase);
        if (partition?.EndsWith("_a", StringComparison.Ordinal) == true || partition?.EndsWith("_b", StringComparison.Ordinal) == true)
            partition = partition[..^2];
        mount = partition switch
        {
            "system" or "vendor" or "product" or "system_ext" or "odm" or "oem"
                or "vendor_dlkm" or "odm_dlkm" or "system_dlkm" => "/" + partition,
            "userdata" => "/data",
            "root" or "ramdisk" => "",
            _ => null
        };
        systemAsRoot = partition == "system" && originals.ContainsKey("system") && !originals.ContainsKey("bin");
        if (mount is null) return;
        var originalPaths = imagePaths?.ToDictionary(p => p.Value, p => p.Key, StringComparer.Ordinal);
        long budget = 8 * 1024 * 1024;
        foreach (var hostPath in projection.Keys.Order(StringComparer.Ordinal))
        {
            var path = originalPaths?.GetValueOrDefault(hostPath, hostPath) ?? hostPath;
            var name = FileSystemEditPlan.Name(path);
            if (!(path == "file_contexts" || (path.StartsWith("etc/selinux/", StringComparison.Ordinal)
                || path.StartsWith("system/etc/selinux/", StringComparison.Ordinal))
                && (name == "file_contexts" || name.EndsWith("_file_contexts", StringComparison.Ordinal)))) continue;
            if (!projection[hostPath].StartsWith("file:", StringComparison.Ordinal)) continue;
            var fullPath = Path.Combine(root, hostPath.Replace('/', Path.DirectorySeparatorChar));
            var length = new FileInfo(fullPath).Length;
            budget -= length;
            if (budget < 0) throw new FileSystemCorruptedException("SELinux text policies exceed the 8 MiB limit.");
            policies.Add(SelinuxFileContexts.Open(fullPath));
        }
    }

    internal byte[]? Infer(string path, bool directory, bool executable = false)
    {
        var kind = directory ? 0x4000 : 0x8000;
        var runtimePath = (systemAsRoot ? "" : mount) + "/" + path;
        string? policyLabel = null;
        foreach (var policy in policies)
        {
            var result = policy.Lookup(runtimePath, kind);
            switch (result.Status)
            {
                case SelinuxLookupStatus.Found:
                    if (policyLabel is null)
                    {
                        policyLabel = result.Label;
                    }
                    else if (!string.Equals(policyLabel, result.Label, StringComparison.Ordinal))
                    {
                        throw new FileSystemCorruptedException($"Conflicting SELinux policy sources for {runtimePath}.");
                    }
                    break;
                case SelinuxLookupStatus.Excluded:
                    throw new InvalidDataException($"SELinux policy explicitly excludes labeling {runtimePath}.");
                case SelinuxLookupStatus.NoMatch:
                    break;
                default:
                    throw new FileSystemCorruptedException(
                        $"SELinux file context lookup failed for {runtimePath}: {result.Diagnostic ?? result.Status.ToString()}.");
            }
        }
        if (policyLabel is not null)
        {
            return Encode(policyLabel);
        }
        var parent = Parent(path);
        if (siblings.TryGetValue((parent, kind), out var donors))
        {
            var extension = Path.GetExtension(path);
            var compatible = executable ? donors.Where(e => (e.Mode & 0x49) != 0) : donors.AsEnumerable();
            var label = Consensus(compatible.Where(e => Path.GetExtension(e.Path) == extension)) ?? Consensus(compatible);
            if (label is not null) return Encode(label);
        }
        while (true)
        {
            if (originals.TryGetValue(parent, out var entry) && SafeLabel(entry) is { } label) return Encode(label);
            if (parent.Length == 0) break;
            parent = Parent(parent);
        }
        if (labeled) throw new InvalidDataException($"No unambiguous SELinux file context for {path}; add a firmware file_contexts rule.");
        return null;
    }

    private static string? Consensus(IEnumerable<PreservedInodeEntry> entries)
    {
        var labels = entries.Select(SafeLabel).Where(l => l is not null).Distinct(StringComparer.Ordinal).Take(2).ToArray();
        return labels.Length == 1 ? labels[0] : null;
    }

    private static string? SafeLabel(PreservedInodeEntry entry)
    {
        if (entry.Xattrs?.TryGetValue("security.selinux", out var raw) != true || raw is null) return null;
        var label = Encoding.UTF8.GetStringTrimNul(raw);
        if (!IsObjectContext(label)) return null;
        var type = label.Split(':')[2];
        return type.EndsWith("_exec", StringComparison.Ordinal) || type.EndsWith("_exec_t", StringComparison.Ordinal)
            || type is "unlabeled" or "unlabeled_t" ? null : label;
    }

    private static bool IsObjectContext(string label) => Regex.IsMatch(label,
        @"\A[A-Za-z0-9_]+:object_r:[A-Za-z0-9_]+:s[0-9]+(?:[,:\-A-Za-z0-9_.]*)\z",
        RegexOptions.CultureInvariant, TimeSpan.FromMilliseconds(100));

    private byte[] Encode(string label)
    {
        var bytes = Encoding.UTF8.GetBytes(label);
        if (!nulTerminated)
        {
            return bytes;
        }

        var terminated = new byte[bytes.Length + 1];
        bytes.CopyTo(terminated, 0);
        return terminated;
    }

    private static string Parent(string path) => path.LastIndexOf('/') is var i && i >= 0 ? path[..i] : "";
}