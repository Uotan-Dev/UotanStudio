using System.Text.Json.Serialization;

namespace UotanStudio.Mcp.Resources;

internal sealed record ResourceSchemeDescriptor(string UriTemplate, string Purpose);

internal sealed record SandboxOverviewDocument(
    string Server,
    string? Root,
    bool Unrestricted,
    int MaximumContainerEntries,
    int MaximumFilesystemEntries,
    int MaximumMetadataEntries,
    IReadOnlyList<ResourceSchemeDescriptor> Resources);

internal sealed record ContainerEntryRecord(
    string Name,
    string Format,
    long SizeBytes,
    bool FromPayload);

internal sealed record ContainerEntriesDocument(
    string Uri,
    string Path,
    string Kind,
    int TotalEntries,
    int ReturnedEntries,
    bool Truncated,
    IReadOnlyList<ContainerEntryRecord> Entries);

internal sealed record FirmwareComponentRecord(string Name, long SizeBytes);

internal sealed record ImageMetadataDocument(
    string Uri,
    string Path,
    string Format,
    string Summary,
    int TotalEntries,
    int ReturnedEntries,
    bool Truncated,
    IReadOnlyList<string> Entries,
    IReadOnlyDictionary<string, string> Metadata,
    IReadOnlyList<FirmwareComponentRecord> Components);

internal sealed record FilesystemEntryRecord(
    string Path,
    long Size,
    string Kind,
    ulong Inode,
    string? Target);

internal sealed record FilesystemEntriesDocument(
    string Uri,
    string Path,
    string Filesystem,
    int TotalEntries,
    int ReturnedEntries,
    bool Truncated,
    IReadOnlyList<FilesystemEntryRecord> Entries);

[JsonSourceGenerationOptions(
    PropertyNamingPolicy = JsonKnownNamingPolicy.CamelCase,
    DefaultIgnoreCondition = JsonIgnoreCondition.WhenWritingNull)]
[JsonSerializable(typeof(SandboxOverviewDocument))]
[JsonSerializable(typeof(ContainerEntriesDocument))]
[JsonSerializable(typeof(ImageMetadataDocument))]
[JsonSerializable(typeof(FilesystemEntriesDocument))]
[JsonSerializable(typeof(Dictionary<string, string>))]
[JsonSerializable(typeof(List<string>))]
[JsonSerializable(typeof(List<FilesystemEntryRecord>))]
[JsonSerializable(typeof(List<ContainerEntryRecord>))]
[JsonSerializable(typeof(List<FirmwareComponentRecord>))]
[JsonSerializable(typeof(List<ResourceSchemeDescriptor>))]
internal sealed partial class McpResourceJsonContext : JsonSerializerContext;