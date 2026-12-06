namespace UotanStudio.WindowsImage.Drivers;

/// <summary>Parses a bounded Windows INF driver package. <para>解析有界 Windows INF 驱动包。</para></summary>
public sealed class InfDriverPackage
{
    private const long MaximumBytes = 4 * 1024 * 1024;
    private readonly Dictionary<string, Dictionary<string, List<string>>> _sections = new(StringComparer.OrdinalIgnoreCase);

    private InfDriverPackage(string sourcePath, Dictionary<string, Dictionary<string, List<string>>> sections)
    {
        SourcePath = sourcePath;
        _sections = sections;
    }

    /// <summary>Gets the source INF path. <para>获取源 INF 路径。</para></summary>
    public string SourcePath { get; }
    /// <summary>Gets the provider from the Version section. <para>获取 Version 节中的供应商。</para></summary>
    public string? Provider => Value("Version", "Provider");
    /// <summary>Gets the class from the Version section. <para>获取 Version 节中的类别。</para></summary>
    public string? Class => Value("Version", "Class");
    /// <summary>Gets the class GUID from the Version section. <para>获取 Version 节中的类别 GUID。</para></summary>
    public string? ClassGuid => Value("Version", "ClassGuid");

    /// <summary>Gets service definitions referenced by the package. <para>获取包引用的服务定义。</para></summary>
    public IReadOnlyList<InfServiceDefinition> Services =>
        _sections.Where(pair => pair.Key.EndsWith(".Services", StringComparison.OrdinalIgnoreCase))
            .SelectMany(pair => pair.Value.Where(entry => entry.Key.Equals("AddService", StringComparison.OrdinalIgnoreCase))
                .SelectMany(entry => entry.Value.Select(value =>
                {
                    var parts = value.Split(',').Select(part => part.Trim()).ToArray();
                    var name = parts.Length > 0 && parts[0].Length > 0 ? parts[0] : entry.Key;
                    var install = parts.Length > 2 && parts[2].Length > 0 ? parts[2] : name;
                    return new InfServiceDefinition(name, install, Value(pair.Key, install, "ServiceType"), Value(pair.Key, install, "StartType"), Value(pair.Key, install, "ErrorControl"), Value(pair.Key, install, "ServiceBinary"));
                })))
            .ToArray();

    /// <summary>Gets files declared by CopyFiles sections. <para>获取 CopyFiles 节声明的文件。</para></summary>
    public IReadOnlyList<string> CopyFiles =>
        _sections.Where(pair => pair.Key.Contains("CopyFiles", StringComparison.OrdinalIgnoreCase))
            .SelectMany(pair => pair.Value.Values.SelectMany(values => values))
            .Select(static value => value.Split(',', 2)[0].Trim())
            .Where(static value => value.Length > 0)
            .Distinct(StringComparer.OrdinalIgnoreCase)
            .ToArray();

    /// <summary>Reads and parses one INF file with a size limit. <para>按大小上限读取并解析一个 INF 文件。</para></summary>
    public static InfDriverPackage Parse(string path, long maximumBytes = MaximumBytes)
    {
        ArgumentException.ThrowIfNullOrWhiteSpace(path);
        var info = new FileInfo(path);
        if (!info.Exists) { throw new FileNotFoundException("The INF file was not found.", path); }
        if (info.Length > maximumBytes) { throw new InvalidDataException("The INF file exceeds the configured limit."); }
        var text = File.ReadAllText(path);
        var sections = new Dictionary<string, Dictionary<string, List<string>>>(StringComparer.OrdinalIgnoreCase);
        string? section = null;
        foreach (var raw in text.Split(['\r', '\n'], StringSplitOptions.RemoveEmptyEntries))
        {
            var line = raw.Trim();
            if (line.Length == 0 || line.StartsWith(';')) { continue; }
            if (line.StartsWith('[') && line.EndsWith(']'))
            {
                section = line[1..^1].Trim();
                sections.TryAdd(section, new(StringComparer.OrdinalIgnoreCase));
                continue;
            }
            if (section is null) { continue; }
            var split = line.Split('=', 2);
            var key = split[0].Trim();
            var value = split.Length == 2 ? split[1].Trim() : key;
            if (key.Length == 0) { continue; }
            if (!sections[section].TryGetValue(key, out var values)) { values = []; sections[section][key] = values; }
            values.Add(value);
        }
        return new InfDriverPackage(Path.GetFullPath(path), sections);
    }

    /// <summary>Gets a section key value. <para>获取节键值。</para></summary>
    public string? Value(string section, string key) =>
        _sections.TryGetValue(section, out var values) && values.TryGetValue(key, out var entries)
            ? entries.FirstOrDefault()
            : null;

    private string? Value(string servicesSection, string installSection, string key) =>
        Value(installSection, key);

    /// <summary>Builds a safe DriverStore-relative package directory name. <para>构造安全的 DriverStore 相对包目录名。</para></summary>
    public string GetDriverStoreDirectoryName()
    {
        var provider = string.IsNullOrWhiteSpace(Provider) ? "unknown" : Provider.Trim();
        var name = Path.GetFileNameWithoutExtension(SourcePath);
        var safe = new string((provider + "_" + name).Select(ch => char.IsLetterOrDigit(ch) || ch is '.' or '_' or '-' ? ch : '_').ToArray());
        return safe.Length > 180 ? safe[..180] : safe;
    }
}

/// <summary>Describes an INF service definition. <para>描述 INF 服务定义。</para></summary>
public sealed record InfServiceDefinition(string Name, string InstallSection, string? ServiceType, string? StartType, string? ErrorControl, string? ServiceBinary);
