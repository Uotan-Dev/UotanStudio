using UotanStudio.WindowsImage;
using UotanStudio.WindowsImage.Iso;
using UotanStudio.WindowsImage.Wim;

namespace UotanStudio.ViewModels.Editors;

public partial class FirmwareInfoViewModel
{
    private async Task<bool> TryLoadWindowsImageAsync(string path, CancellationToken cancellationToken)
    {
        var kind = WindowsImageProbe.Detect(path);
        if (kind is WindowsImageKind.Unknown)
        {
            return false;
        }

        if (kind is WindowsImageKind.Iso)
        {
            await using var input = File.OpenRead(path);
            await using var fileSystem = WindowsImageFileSystem.Open(input, leaveOpen: true);
            var entries = new List<string>();
            await foreach (var entry in fileSystem.EnumerateAsync("/", recursive: false, cancellationToken))
            {
                entries.Add(entry.Path);
            }

            FormatName = "Windows ISO/UDF";
            IsRecognized = true;
            _rawMetadata = new Dictionary<string, string>
            {
                ["FileName"] = Path.GetFileName(path),
                ["FileSize"] = new FileInfo(path).Length.ToString(System.Globalization.CultureInfo.InvariantCulture),
                ["Container"] = "ISO9660/UDF",
                ["RootEntries"] = entries.Count.ToString(System.Globalization.CultureInfo.InvariantCulture),
            };
            RefreshMetadata();
            Entries.Clear();
            foreach (var entry in entries) { Entries.Add(entry); }
            HasEntries = Entries.Count > 0;
            RebuildTabs();
            return true;
        }

        if (kind is WindowsImageKind.Wim or WindowsImageKind.Esd)
        {
            await using var container = WimContainer.Open(path);
            var images = new List<WimImageInfo>();
            await foreach (var image in container.EnumerateImagesAsync(cancellationToken)) { images.Add(image); }
            FormatName = kind == WindowsImageKind.Esd ? "Windows ESD" : "Windows WIM";
            IsRecognized = true;
            _rawMetadata = new Dictionary<string, string>
            {
                ["FileName"] = Path.GetFileName(path),
                ["FileSize"] = new FileInfo(path).Length.ToString(System.Globalization.CultureInfo.InvariantCulture),
                ["Container"] = kind.ToString().ToUpperInvariant(),
                ["ImageCount"] = images.Count.ToString(System.Globalization.CultureInfo.InvariantCulture),
                ["BootIndex"] = container.BootImage.ToString(System.Globalization.CultureInfo.InvariantCulture),
            };
            RefreshMetadata();
            Entries.Clear();
            foreach (var image in images)
            {
                var title = image.DisplayName ?? image.Name ?? image.Description ?? "Windows image";
                var edition = string.IsNullOrWhiteSpace(image.EditionId) ? string.Empty : $" ({image.EditionId})";
                var size = image.Size is { } bytes ? $" - {FormatSize(bytes)}" : string.Empty;
                Entries.Add($"[{image.Index}] {title}{edition}{size}");
            }
            HasEntries = Entries.Count > 0;
            RebuildTabs();
            return true;
        }

        return false;
    }
}
