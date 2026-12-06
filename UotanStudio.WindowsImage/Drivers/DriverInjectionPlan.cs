namespace UotanStudio.WindowsImage.Drivers;

/// <summary>Describes one planned DriverStore file copy. <para>描述一个计划中的 DriverStore 文件复制。</para></summary>
public sealed record DriverStoreCopy(string SourcePath, string DestinationRelativePath);

/// <summary>Describes one validated driver injection plan. <para>描述一个已校验的驱动注入计划。</para></summary>
public sealed record DriverInjectionPlan
{
    /// <summary>Gets the parsed packages. <para>获取已解析的驱动包。</para></summary>
    public required IReadOnlyList<InfDriverPackage> Packages { get; init; }
    /// <summary>Gets planned DriverStore copies. <para>获取计划的 DriverStore 复制项。</para></summary>
    public required IReadOnlyList<DriverStoreCopy> Copies { get; init; }
    /// <summary>Gets the service definitions. <para>获取服务定义。</para></summary>
    public required IReadOnlyList<InfServiceDefinition> Services { get; init; }
}

/// <summary>Builds safe offline DriverStore plans without modifying an image. <para>构建安全的离线 DriverStore 计划且不修改映像。</para></summary>
public static class DriverInjectionPlanner
{
    private const int MaximumPackages = 256;
    private const int MaximumFilesPerPackage = 4096;
    private const long MaximumPackageBytes = 2L * 1024 * 1024 * 1024;

    /// <summary>Creates a plan from INF package paths. <para>根据 INF 包路径创建计划。</para></summary>
    /// <param name="request">The injection request. <para>驱动注入请求。</para></param>
    /// <returns>A validated plan. <para>已校验的计划。</para></returns>
    public static DriverInjectionPlan Create(DriverInjectionRequest request)
    {
        ArgumentNullException.ThrowIfNull(request);
        if (request.DriverPackages.Count == 0 || request.DriverPackages.Count > MaximumPackages) { throw new InvalidDataException("The driver package count is outside the supported range."); }
        var packages = new List<InfDriverPackage>(request.DriverPackages.Count);
        var copies = new List<DriverStoreCopy>();
        var services = new List<InfServiceDefinition>();
        foreach (var path in request.DriverPackages)
        {
            var info = new FileInfo(path);
            if (!info.Exists || info.Length > MaximumPackageBytes) { throw new InvalidDataException("A driver package is missing or exceeds the package size limit."); }
            var package = InfDriverPackage.Parse(path);
            if (package.CopyFiles.Count > MaximumFilesPerPackage) { throw new InvalidDataException("A driver package has too many CopyFiles entries."); }
            var root = info.DirectoryName ?? throw new InvalidDataException("The driver package has no parent directory.");
            var directory = package.GetDriverStoreDirectoryName();
            packages.Add(package);
            services.AddRange(package.Services);
            foreach (var file in package.CopyFiles)
            {
                var source = Path.GetFullPath(Path.Combine(root, file));
                var rootPrefix = Path.TrimEndingDirectorySeparator(Path.GetFullPath(root)) + Path.DirectorySeparatorChar;
                if (!source.StartsWith(rootPrefix, OperatingSystem.IsWindows() ? StringComparison.OrdinalIgnoreCase : StringComparison.Ordinal)) { throw new InvalidDataException("A driver CopyFiles path escapes its package directory."); }
                if (!File.Exists(source)) { throw new FileNotFoundException("A driver CopyFiles source is missing.", source); }
                copies.Add(new DriverStoreCopy(source, $"Windows/System32/DriverStore/FileRepository/{directory}/{Path.GetFileName(file)}"));
            }
        }
        return new DriverInjectionPlan { Packages = packages, Copies = copies, Services = services };
    }
}
