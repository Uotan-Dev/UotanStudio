using DiscUtils.Registry;
using UotanStudio.Core.IO;
using UotanStudio.WindowsImage.Boot;

namespace UotanStudio.WindowsImage.Drivers;

/// <summary>Injects planned driver files and optional service entries into an offline Windows directory. <para>将计划驱动文件和可选服务项注入离线 Windows 目录。</para></summary>
public sealed class ManagedDriverInjector : IDriverInjector
{
    private const int BufferSize = 1024 * 1024;

    /// <inheritdoc />
    public void Validate(DriverInjectionRequest request)
    {
        ArgumentNullException.ThrowIfNull(request);
        if (string.IsNullOrWhiteSpace(request.ImageRoot) || !Directory.Exists(request.ImageRoot)) { throw new DirectoryNotFoundException("The offline Windows image root does not exist."); }
        _ = DriverInjectionPlanner.Create(request);
    }

    /// <inheritdoc />
    public async Task InjectAsync(DriverInjectionRequest request, CancellationToken cancellationToken = default)
    {
        Validate(request);
        var plan = DriverInjectionPlanner.Create(request);
        var imageRoot = Path.GetFullPath(request.ImageRoot);
        foreach (var copy in plan.Copies)
        {
            cancellationToken.ThrowIfCancellationRequested();
            var destination = ResolveInsideRoot(imageRoot, copy.DestinationRelativePath);
            var parent = Path.GetDirectoryName(destination) ?? throw new InvalidDataException("The DriverStore destination has no parent directory.");
            Directory.CreateDirectory(parent);
            var temporary = destination + ".tmp-" + Guid.NewGuid().ToString("N");
            try
            {
                await CopyAtomicAsync(copy.SourcePath, temporary, cancellationToken).ConfigureAwait(false);
                cancellationToken.ThrowIfCancellationRequested();
                AtomicPublish.Publish(temporary, destination);
            }
            finally { File.Delete(temporary); }
        }

        if (!string.IsNullOrWhiteSpace(request.SystemHivePath) && plan.Services.Count > 0)
        {
            var hivePath = ResolveInsideRoot(imageRoot, request.SystemHivePath);
            using var hive = OfflineRegistryHive.Open(hivePath, writable: true);
            foreach (var service in plan.Services)
            {
                cancellationToken.ThrowIfCancellationRequested();
                using var key = hive.Root.CreateSubKey(Path.Combine("ControlSet001", "Services", service.Name));
                if (TryParseDword(service.StartType, out var start)) key.SetValue("Start", start, RegistryValueType.Dword);
                if (TryParseDword(service.ServiceType, out var type)) key.SetValue("Type", type, RegistryValueType.Dword);
                if (TryParseDword(service.ErrorControl, out var errorControl)) key.SetValue("ErrorControl", errorControl, RegistryValueType.Dword);
                if (!string.IsNullOrWhiteSpace(service.ServiceBinary)) key.SetValue("ImagePath", service.ServiceBinary, RegistryValueType.ExpandString);
            }
        }
    }

    private static bool TryParseDword(string? value, out int result)
    {
        result = 0;
        if (string.IsNullOrWhiteSpace(value)) return false;
        var text = value.Trim();
        return text.StartsWith("0x", StringComparison.OrdinalIgnoreCase)
            ? int.TryParse(text[2..], System.Globalization.NumberStyles.HexNumber, System.Globalization.CultureInfo.InvariantCulture, out result)
            : int.TryParse(text, out result);
    }

    private static string ResolveInsideRoot(string root, string relative)
    {
        var normalized = relative.Replace(Path.DirectorySeparatorChar, '/').Replace(Path.AltDirectorySeparatorChar, '/');
        var target = Path.GetFullPath(normalized, root);
        var prefix = Path.TrimEndingDirectorySeparator(root) + Path.DirectorySeparatorChar;
        if (!target.StartsWith(prefix, OperatingSystem.IsWindows() ? StringComparison.OrdinalIgnoreCase : StringComparison.Ordinal)) { throw new InvalidDataException("The DriverStore destination escapes the image root."); }
        return target;
    }

    private static async Task CopyAtomicAsync(string source, string temporary, CancellationToken cancellationToken)
    {
        await using var input = new FileStream(source, FileMode.Open, FileAccess.Read, FileShare.Read, BufferSize, FileOptions.Asynchronous | FileOptions.SequentialScan);
        await using var output = new FileStream(temporary, FileMode.CreateNew, FileAccess.Write, FileShare.None, BufferSize, FileOptions.Asynchronous | FileOptions.SequentialScan);
        await input.CopyToAsync(output, BufferSize, cancellationToken).ConfigureAwait(false);
        await output.FlushAsync(cancellationToken).ConfigureAwait(false);
    }
}