using UotanStudio.ViewModels.Delivery;

namespace UotanStudio.Views.Delivery.Components;

internal sealed record PackImageFileInfo(string FilePath, long? SizeBytes, string Format)
{
    internal static PackImageFileInfo Read(string path)
    {
        long? size = null;
        try
        {
            size = new FileInfo(path).Length;
        }
        catch (IOException) { }
        catch (UnauthorizedAccessException) { }
        var format = DeliveryImage.DetectSourceFormat(path);
        return new PackImageFileInfo(path, size, format);
    }

    internal static string FormatSize(decimal bytes)
    {
        ReadOnlySpan<string> units = ["B", "KB", "MB", "GB", "TB", "PB", "EB"];
        var unit = 0;
        while (bytes >= 1024 && unit < units.Length - 1) { bytes /= 1024; unit++; }
        return $"{bytes:0.##} {units[unit]}";
    }
}