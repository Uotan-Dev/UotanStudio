using UotanStudio.Core;

namespace UotanStudio.WindowsImage.Cbs;

/// <summary>Describes one offline CBS component installation request. <para>描述一个离线 CBS 组件安装请求。</para></summary>
public sealed record CbsComponentInstallRequest
{
    /// <summary>Gets the offline Windows root. <para>获取离线 Windows 根目录。</para></summary>
    public required string ImageRoot { get; init; }
    /// <summary>Gets the package root containing manifest files. <para>获取包含清单文件的包根目录。</para></summary>
    public required string PackageRoot { get; init; }
    /// <summary>Gets the manifest path relative to the package root. <para>获取相对包根目录的清单路径。</para></summary>
    public required string ManifestPath { get; init; }
}

/// <summary>Installs parsed CBS file entries into an offline directory. <para>将解析后的 CBS 文件条目安装到离线目录。</para></summary>
public sealed class CbsComponentInstaller
{
    private const int BufferSize = 1024 * 1024;
    private const long MaximumFileBytes = 512L * 1024 * 1024;

    /// <summary>Installs one manifest's files with atomic copies. <para>以原子复制方式安装一个清单的文件。</para></summary>
    public async Task InstallAsync(CbsComponentInstallRequest request, CancellationToken cancellationToken = default)
    {
        ArgumentNullException.ThrowIfNull(request);
        var imageRoot = Path.GetFullPath(request.ImageRoot);
        var packageRoot = Path.GetFullPath(request.PackageRoot);
        if (!Directory.Exists(imageRoot) || !Directory.Exists(packageRoot)) { throw new DirectoryNotFoundException("The CBS image or package root does not exist."); }
        var manifestPath = ResolveInside(packageRoot, request.ManifestPath);
        await using var manifestStream = File.OpenRead(manifestPath);
        var parsed = CbsManifestParser.Parse(manifestStream);
        foreach (var file in parsed.Files)
        {
            cancellationToken.ThrowIfCancellationRequested();
            var source = ResolveInside(packageRoot, file.SourceName ?? file.Name);
            var destination = ResolveInside(imageRoot, file.DestinationPath is { Length: > 0 } path ? Path.Combine(path, file.Name) : file.Name);
            var sourceInfo = new FileInfo(source);
            if (!sourceInfo.Exists || sourceInfo.Length > MaximumFileBytes) { throw new InvalidDataException("A CBS source file is missing or exceeds the size limit."); }
            Directory.CreateDirectory(Path.GetDirectoryName(destination)!);
            var temporary = destination + ".tmp-" + Guid.NewGuid().ToString("N");
            try
            {
                await using (var inputFile = new FileStream(source, FileMode.Open, FileAccess.Read, FileShare.Read, BufferSize, FileOptions.Asynchronous | FileOptions.SequentialScan))
                await using (var output = new FileStream(temporary, FileMode.CreateNew, FileAccess.Write, FileShare.None, BufferSize, FileOptions.Asynchronous | FileOptions.SequentialScan))
                {
                    await inputFile.CopyToAsync(output, BufferSize, cancellationToken).ConfigureAwait(false);
                    await output.FlushAsync(cancellationToken).ConfigureAwait(false);
                }
                File.Move(temporary, destination, overwrite: true);
            }
            finally { File.Delete(temporary); }
        }
    }

    private static string ResolveInside(string root, string relative)
    {
        var target = Path.GetFullPath(relative.Replace(Path.AltDirectorySeparatorChar, Path.DirectorySeparatorChar), root);
        var prefix = Path.TrimEndingDirectorySeparator(root) + Path.DirectorySeparatorChar;
        if (!target.StartsWith(prefix, OperatingSystem.IsWindows() ? StringComparison.OrdinalIgnoreCase : StringComparison.Ordinal)) { throw new InvalidDataException("The CBS path escapes its root."); }
        return target;
    }
}