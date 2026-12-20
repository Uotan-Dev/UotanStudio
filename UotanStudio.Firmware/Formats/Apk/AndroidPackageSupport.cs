using System.Buffers;
using System.IO.Compression;
using System.Text.Json;
using UotanStudio.Compress.Formats.Zip;
using UotanStudio.Core.IO;
using UotanStudio.Firmware.Shared.AndroidMeta;

namespace UotanStudio.Firmware.Formats.Apk;

internal static class AndroidPackageLimits
{
    internal const int MaximumEntries = 200_000;
    internal const long MaximumArchiveBytes = 32L * 1024 * 1024 * 1024;
    internal const long MaximumEntryBytes = 32L * 1024 * 1024 * 1024;
    internal const long MaximumTotalBytes = 64L * 1024 * 1024 * 1024;
    internal const int MaximumJsonBytes = 4 * 1024 * 1024;
    internal const int MaximumIconBytes = 16 * 1024 * 1024;
    internal const int CopyBufferBytes = 81920;
    internal const string ApkFormatName = "Android Package (APK)";
    internal const string XapkFormatName = "Android Package Set (XAPK)";
    internal const string ApksFormatName = "Android App Bundle Set (APKS)";
    internal const string AabFormatName = "Android App Bundle (AAB)";
    internal const int MaximumAabManifestBytes = 32 * 1024 * 1024;
    internal const int MaximumAabResourceTableBytes = 256 * 1024 * 1024;

    internal static ZipContainerOptions ReadOptions => new(MaximumEntries, MaximumEntryBytes, MaximumTotalBytes);
}

internal static class AndroidPackageEntries
{
    internal static bool IsDirectory(ZipArchiveEntry entry) => entry.FullName.EndsWith('/');

    internal static bool IsApk(ZipArchiveEntry entry) => !IsDirectory(entry) && entry.FullName.EndsWith(".apk", StringComparison.OrdinalIgnoreCase);

    internal static bool IsRootLevel(string name) => name.Length > 0 && name.IndexOf('/') < 0;

    internal static bool IsInInstantOrStandalone(string name) =>
        name.StartsWith("instant/", StringComparison.OrdinalIgnoreCase)
        || name.StartsWith("standalones/", StringComparison.OrdinalIgnoreCase)
        || name.StartsWith("standalone/", StringComparison.OrdinalIgnoreCase);

    internal static ZipArchiveEntry? FindRootEntry(ZipArchive archive, string name)
    {
        foreach (var entry in archive.Entries)
        {
            if (!IsDirectory(entry) && IsRootLevel(entry.FullName) && string.Equals(entry.FullName, name, StringComparison.OrdinalIgnoreCase))
            {
                return entry;
            }
        }
        return null;
    }

    internal static ZipArchiveEntry? FindEntry(ZipArchive archive, string? path)
    {
        if (string.IsNullOrWhiteSpace(path))
        {
            return null;
        }

        var normalized = path.Replace('\\', '/');
        while (normalized.StartsWith("./", StringComparison.Ordinal))
        {
            normalized = normalized[2..];
        }
        if (normalized.StartsWith('/'))
        {
            normalized = normalized[1..];
        }
        foreach (var entry in archive.Entries)
        {
            if (!IsDirectory(entry) && string.Equals(entry.FullName, normalized, StringComparison.OrdinalIgnoreCase))
            {
                return entry;
            }
        }
        return null;
    }

    internal static byte[] ReadEntryBytes(ZipArchiveEntry entry, int maximumBytes, CancellationToken cancellationToken)
    {
        if (entry.Length < 0 || entry.Length > maximumBytes)
        {
            throw new InvalidDataException($"Android package entry '{entry.FullName}' exceeds the {maximumBytes}-byte limit.");
        }
        cancellationToken.ThrowIfCancellationRequested();
        using var stream = entry.Open();
        return AndroidMetadataReader.Read(stream, maximumBytes, entry.Length);
    }

    internal static void ExtractToFile(ZipArchiveEntry entry, string targetPath, CancellationToken cancellationToken)
    {
        using var output = new FileStream(targetPath, FileMode.Create, FileAccess.Write, FileShare.None, AndroidPackageLimits.CopyBufferBytes, FileOptions.SequentialScan);
        CopyEntryTo(entry, output, cancellationToken);
    }

    internal static void CopyEntryTo(ZipArchiveEntry entry, Stream output, CancellationToken cancellationToken)
    {
        var length = entry.Length;
        if (length < 0 || length > AndroidPackageLimits.MaximumEntryBytes)
        {
            throw new InvalidDataException($"APK entry '{entry.FullName}' declares {length} bytes, above the {AndroidPackageLimits.MaximumEntryBytes}-byte limit.");
        }
        cancellationToken.ThrowIfCancellationRequested();
        using var input = entry.Open();
        var buffer = ArrayPool<byte>.Shared.Rent(AndroidPackageLimits.CopyBufferBytes);
        try
        {
            long copied = 0;
            int read;
            while ((read = input.Read(buffer, 0, buffer.Length)) > 0)
            {
                cancellationToken.ThrowIfCancellationRequested();
                copied += read;
                if (copied > length)
                {
                    throw new InvalidDataException($"APK entry '{entry.FullName}' produces more bytes than its declared length.");
                }
                output.Write(buffer, 0, read);
            }
            if (copied != length)
            {
                throw new InvalidDataException($"APK entry '{entry.FullName}' is truncated: declared {length} bytes, read {copied}.");
            }
        }
        finally
        {
            ArrayPool<byte>.Shared.Return(buffer);
        }
    }
}

internal sealed class XapkJsonMetadata
{
    internal string? PackageName { get; set; }
    internal string? ApplicationName { get; set; }
    internal string? VersionName { get; set; }
    internal long VersionCode { get; set; }
    internal long MinSdkVersion { get; set; }
    internal long TargetSdkVersion { get; set; }
    internal string? IconPath { get; set; }
    internal List<string> Permissions { get; } = [];
    internal List<string> Arches { get; } = [];
    internal List<(string Id, string File)> SplitApks { get; } = [];
}

internal static class XapkJsonReader
{
    internal static XapkJsonMetadata? ReadManifest(ZipArchive archive, CancellationToken cancellationToken)
        => Read(archive, "manifest.json", info: false, cancellationToken);

    internal static XapkJsonMetadata? ReadInfo(ZipArchive archive, CancellationToken cancellationToken)
        => Read(archive, "info.json", info: true, cancellationToken);

    internal static XapkJsonMetadata? ReadSai(ZipArchive archive, CancellationToken cancellationToken)
    {
        var v2 = ReadSaiFile(archive, "meta.sai_v2.json", cancellationToken);
        var v1 = ReadSaiFile(archive, "meta.sai_v1.json", cancellationToken);
        if (v2 is null)
        {
            return v1;
        }
        if (v1 is null)
        {
            return v2;
        }
        return new XapkJsonMetadata
        {
            PackageName = FirstNonEmpty(v2.PackageName, v1.PackageName),
            ApplicationName = FirstNonEmpty(v2.ApplicationName, v1.ApplicationName),
            VersionName = FirstNonEmpty(v2.VersionName, v1.VersionName),
            VersionCode = v2.VersionCode != 0 ? v2.VersionCode : v1.VersionCode,
            MinSdkVersion = v2.MinSdkVersion != 0 ? v2.MinSdkVersion : v1.MinSdkVersion,
            TargetSdkVersion = v2.TargetSdkVersion != 0 ? v2.TargetSdkVersion : v1.TargetSdkVersion,
        };
    }

    private static XapkJsonMetadata? ReadSaiFile(ZipArchive archive, string name, CancellationToken cancellationToken)
    {
        var entry = AndroidPackageEntries.FindRootEntry(archive, name);
        if (entry is null)
        {
            return null;
        }
        try
        {
            if (entry.Length < 0 || entry.Length > AndroidPackageLimits.MaximumJsonBytes)
            {
                return null;
            }
            var bytes = AndroidPackageEntries.ReadEntryBytes(entry, AndroidPackageLimits.MaximumJsonBytes, cancellationToken);
            using var document = JsonDocument.Parse(bytes, new JsonDocumentOptions { MaxDepth = 64 });
            if (document.RootElement.ValueKind != JsonValueKind.Object)
            {
                return null;
            }
            var root = document.RootElement;
            return new XapkJsonMetadata
            {
                PackageName = ReadText(root, "package"),
                ApplicationName = ReadText(root, "label"),
                VersionName = ReadText(root, "version_name"),
                VersionCode = ReadLong(root, "version_code"),
                MinSdkVersion = ReadLong(root, "min_sdk"),
                TargetSdkVersion = ReadLong(root, "target_sdk"),
            };
        }
        catch (Exception ex) when (ex is InvalidDataException or IOException or JsonException or NotSupportedException or ArgumentException or OverflowException)
        {
            return null;
        }
    }

    private static string? FirstNonEmpty(string? first, string? second)
        => !string.IsNullOrEmpty(first) ? first : !string.IsNullOrEmpty(second) ? second : null;

    private static XapkJsonMetadata? Read(ZipArchive archive, string name, bool info, CancellationToken cancellationToken)
    {
        var entry = AndroidPackageEntries.FindRootEntry(archive, name);
        if (entry is null)
        {
            return null;
        }
        try
        {
            if (entry.Length < 0 || entry.Length > AndroidPackageLimits.MaximumJsonBytes)
            {
                return null;
            }
            var bytes = AndroidPackageEntries.ReadEntryBytes(entry, AndroidPackageLimits.MaximumJsonBytes, cancellationToken);
            using var document = JsonDocument.Parse(bytes, new JsonDocumentOptions { MaxDepth = 64 });
            if (document.RootElement.ValueKind != JsonValueKind.Object)
            {
                return null;
            }
            var root = document.RootElement;
            var metadata = new XapkJsonMetadata();
            if (info)
            {
                metadata.PackageName = ReadText(root, "pname");
                metadata.ApplicationName = ReadText(root, "label") ?? ReadText(root, "app_name");
                metadata.VersionName = ReadText(root, "versionname") ?? ReadText(root, "release_version");
                metadata.VersionCode = ReadLong(root, "versioncode");
                ReadStringArray(root, "arches", metadata.Arches);
            }
            else
            {
                metadata.PackageName = ReadText(root, "package_name");
                metadata.ApplicationName = ReadText(root, "name");
                metadata.VersionName = ReadText(root, "version_name");
                metadata.VersionCode = ReadLong(root, "version_code");
                metadata.MinSdkVersion = ReadLong(root, "min_sdk_version");
                metadata.TargetSdkVersion = ReadLong(root, "target_sdk_version");
                metadata.IconPath = ReadText(root, "icon");
                ReadStringArray(root, "permissions", metadata.Permissions);
                ReadSplitApks(root, metadata.SplitApks);
            }
            return metadata;
        }
        catch (Exception ex) when (ex is InvalidDataException or IOException or JsonException or NotSupportedException or ArgumentException or OverflowException)
        {
            return null;
        }
    }

    private static string? ReadText(JsonElement parent, string name)
    {
        if (!parent.TryGetProperty(name, out var value))
        {
            return null;
        }
        return value.ValueKind switch
        {
            JsonValueKind.String => value.GetString(),
            JsonValueKind.Number => value.GetRawText(),
            _ => null
        };
    }

    private static long ReadLong(JsonElement parent, string name)
    {
        if (!parent.TryGetProperty(name, out var value))
        {
            return 0;
        }
        if (value.ValueKind == JsonValueKind.Number)
        {
            return value.TryGetInt64(out var number) ? number : 0;
        }
        if (value.ValueKind == JsonValueKind.String)
        {
            return ParseLong(value.GetString());
        }
        return 0;
    }

    private static long ParseLong(string? text)
    {
        if (string.IsNullOrWhiteSpace(text))
        {
            return 0;
        }
        text = text.Trim();
        if (text.StartsWith("0x", StringComparison.OrdinalIgnoreCase))
        {
            return long.TryParse(text.AsSpan(2), System.Globalization.NumberStyles.HexNumber, System.Globalization.CultureInfo.InvariantCulture, out var hex) ? hex : 0;
        }
        return long.TryParse(text, System.Globalization.NumberStyles.Integer, System.Globalization.CultureInfo.InvariantCulture, out var dec) ? dec : 0;
    }

    private static void ReadStringArray(JsonElement parent, string name, List<string> target)
    {
        if (!parent.TryGetProperty(name, out var value) || value.ValueKind != JsonValueKind.Array)
        {
            return;
        }
        var count = 0;
        foreach (var item in value.EnumerateArray())
        {
            if (++count > 10_000)
            {
                break;
            }
            if (item.ValueKind != JsonValueKind.String)
            {
                continue;
            }
            var text = item.GetString();
            if (!string.IsNullOrWhiteSpace(text) && text.Length <= 4096)
            {
                target.Add(text);
            }
        }
    }

    private static void ReadSplitApks(JsonElement parent, List<(string Id, string File)> target)
    {
        if (!parent.TryGetProperty("split_apks", out var value) || value.ValueKind != JsonValueKind.Array)
        {
            return;
        }
        var count = 0;
        foreach (var item in value.EnumerateArray())
        {
            if (++count > 10_000)
            {
                break;
            }
            if (item.ValueKind != JsonValueKind.Object)
            {
                continue;
            }
            var file = ReadText(item, "file");
            var id = ReadText(item, "id");
            if (!string.IsNullOrWhiteSpace(file) && file.Length <= 2048)
            {
                target.Add((id ?? string.Empty, file));
            }
        }
    }
}