using System.Text.Json.Serialization;
using UotanStudio.Core;

namespace UotanStudio.Mcp.Tools;

internal sealed record CompressionAlgorithmPayload(
    string Format,
    string Name,
    IReadOnlyList<string> Aliases,
    IReadOnlyList<string> Extensions,
    bool CanCompress,
    bool CanDecompress,
    bool IsStreaming);

internal sealed record CompressionIoPayload(
    string Input,
    string Output,
    long InputBytes,
    long OutputBytes);

internal sealed record DeliveryOutputsPayload(
    IReadOnlyList<string> Planned,
    IReadOnlyList<string> Existing);

internal sealed record UsbDevicePayload(
    string Api,
    string SourceApiKind,
    int VendorId,
    int ProductId,
    string? Serial,
    string Protocol,
    int? InterfaceClass,
    int? InterfaceSubClass,
    int? InterfaceProtocol,
    string? DevicePath = null,
    string? DeviceKey = null);

internal sealed record AdbTargetPayload(string Serial, string State);

internal sealed record AdbShellPayload(string Serial, string Command, string Output);

internal sealed record AdbFileSyncPayload(
    string Serial,
    string RemotePath,
    string Local,
    long Bytes);

internal sealed record AdbRebootPayload(string Serial, string? Mode);

internal sealed record QrPairingCodePayload(string ServiceName, string Password, string Payload);

internal sealed record QrPairingResultPayload(string Route, string Address);

internal sealed record FlashPayload(string Partition, string Image);

internal sealed record PartitionPayload(string Partition);

internal sealed record FormatListEntryPayload(
    string Name,
    IReadOnlyList<string> Extensions,
    bool CanPack);

internal sealed record DetectedFormatPayload(
    string Format,
    IReadOnlyList<string> Extensions,
    bool CanPack);

internal sealed record FirmwareData(
    IReadOnlyList<string> Entries,
    IReadOnlyDictionary<string, string> Metadata,
    IReadOnlyList<FirmwareComponent> Components);

internal sealed record PathTextPayload(string Path, string Text);

internal sealed record PathXmlPayload(string Path, string Xml);

internal sealed record OutputBytesPayload(string Output, long Bytes);

internal sealed record DexInfoPayload(
    string Path,
    int Strings,
    int Types,
    int Fields,
    int Methods,
    IReadOnlyList<string> Classes);

internal sealed record ArscPackagePayload(string Name, int PackageId, int TypeCount);

internal sealed record ArscSummaryPayload(string Path, IReadOnlyList<ArscPackagePayload> Packages);

internal sealed record InputOutputPayload(string Input, string Output);

internal sealed record DexDecompileOutputPayload(
    string Input,
    string OutputDirectory,
    bool PerClass,
    int Classes,
    IReadOnlyList<string> Files,
    IReadOnlyList<string> Failed);

internal sealed record PathPayload(string Path);

internal sealed record GptPartitionEntryPayload(
    int Index,
    string Name,
    string TypeId,
    string PartitionId,
    ulong FirstLba,
    ulong LastLba,
    long ByteOffset,
    long ByteLength);

internal sealed record GptTablePayload(
    string Path,
    string DiskId,
    int BlockSize,
    ulong BlockCount,
    string MetadataSha256,
    IReadOnlyList<GptPartitionEntryPayload> Partitions);

internal sealed record DownloadFilePayload(
    string Url,
    string Output,
    long Bytes,
    string? Sha256,
    bool Verified);

internal sealed record ContainerExtractionPayload(
    string Kind,
    IReadOnlyList<string> Entries,
    IReadOnlyList<string> OutputPaths);

internal sealed record MtkChipPayload(
    string? Target,
    string State,
    string UploadStage,
    string UsbMode,
    string? UsbModeReason,
    int HardwareCode,
    int HardwareSubCode,
    int HardwareVersion,
    int SoftwareVersion,
    long TargetConfiguration,
    bool SecureBootEnabled,
    bool SerialLinkAuthenticationRequired,
    bool DownloadAgentAuthenticationRequired,
    bool RootCertificateRequired,
    int? BootLoaderVersion,
    int? BromVersion,
    string? MeidHex,
    string? SocidHex);

internal sealed record MtkPeekPayload(
    string? Target,
    long Address,
    int LengthBytes,
    string BytesHex,
    string Sha256Hex);

internal sealed record EnvPayload(
    string Name,
    string Version,
    string? Root,
    bool Unrestricted,
    bool AllowFlash,
    string OsDescription,
    string OsArchitecture,
    string ProcessArchitecture,
    string FrameworkDescription,
    int FormatHandlerCount,
    IReadOnlyList<string> WritableFormats,
    IReadOnlyList<string> CompressionFormats);

internal sealed record ArtifactRef(
    string Id,
    string Path,
    long SizeBytes,
    string Sha256,
    string? Preview);

internal sealed record McpActionSearchResult(
    string Action,
    string Domain,
    string Summary,
    bool ReadOnly,
    bool Destructive,
    bool FlashGated,
    double Score,
    string InputSchemaJson);

internal sealed record McpActionSearchPayload(
    string Query,
    string? Domain,
    int TotalMatches,
    IReadOnlyList<McpActionSearchResult> Results,
    IReadOnlyList<string> SuggestedDomains);

internal sealed record FlashPlanPayload(
    string PlanId,
    string Status,
    string Kind,
    string? Target,
    bool RequiresConfirmation,
    bool AllowFlash,
    ArtifactRef PlanArtifact,
    ArtifactRef? ReportArtifact,
    IReadOnlyList<string> Warnings);

internal sealed record FlashReportPayload(
    string PlanId,
    string Status,
    bool Success,
    string Summary,
    DateTimeOffset CreatedAt,
    DateTimeOffset? ExecutedAt,
    ArtifactRef? ReportArtifact,
    IReadOnlyList<string> Steps);

internal sealed record ArtifactEnvelopePayload(
    string Action,
    ArtifactRef Artifact,
    bool IsError);

internal sealed record FlashGatePayload(string Action, bool FlashGated, bool Allowed, string RequiredAction);

internal sealed record ArtifactContentPayload(ArtifactRef Artifact, string Content);
internal sealed record ArtifactListPayload(IReadOnlyList<ArtifactRef> Artifacts);
internal sealed record MacroInfoPayload(string Name, string Domain, string Summary, bool ReadOnly, bool Destructive, bool FlashGated, string SkillPath, IReadOnlyList<string> Steps);
internal sealed record MacroListPayload(IReadOnlyList<MacroInfoPayload> Macros);
internal sealed record MacroInvocationPayload(string Name, string SkillPath, IReadOnlyList<string> Steps, string InputJson, string Note);

[JsonSourceGenerationOptions(
    PropertyNamingPolicy = JsonKnownNamingPolicy.CamelCase,
    DefaultIgnoreCondition = JsonIgnoreCondition.WhenWritingNull)]
[JsonSerializable(typeof(ToolResult))]
[JsonSerializable(typeof(CompressionAlgorithmPayload))]
[JsonSerializable(typeof(List<CompressionAlgorithmPayload>))]
[JsonSerializable(typeof(CompressionIoPayload))]
[JsonSerializable(typeof(DeliveryOutputsPayload))]
[JsonSerializable(typeof(string[]))]
[JsonSerializable(typeof(UsbDevicePayload))]
[JsonSerializable(typeof(List<UsbDevicePayload>))]
[JsonSerializable(typeof(AdbTargetPayload))]
[JsonSerializable(typeof(List<AdbTargetPayload>))]
[JsonSerializable(typeof(AdbShellPayload))]
[JsonSerializable(typeof(AdbFileSyncPayload))]
[JsonSerializable(typeof(AdbRebootPayload))]
[JsonSerializable(typeof(QrPairingCodePayload))]
[JsonSerializable(typeof(QrPairingResultPayload))]
[JsonSerializable(typeof(FlashPayload))]
[JsonSerializable(typeof(ProjectSessionPayload))]
[JsonSerializable(typeof(PartitionPayload))]
[JsonSerializable(typeof(Dictionary<string, string>))]
[JsonSerializable(typeof(FormatListEntryPayload))]
[JsonSerializable(typeof(List<FormatListEntryPayload>))]
[JsonSerializable(typeof(DetectedFormatPayload))]
[JsonSerializable(typeof(FirmwareData))]
[JsonSerializable(typeof(PathTextPayload))]
[JsonSerializable(typeof(PathXmlPayload))]
[JsonSerializable(typeof(OutputBytesPayload))]
[JsonSerializable(typeof(DexInfoPayload))]
[JsonSerializable(typeof(ArscPackagePayload))]
[JsonSerializable(typeof(List<ArscPackagePayload>))]
[JsonSerializable(typeof(ArscSummaryPayload))]
[JsonSerializable(typeof(InputOutputPayload))]
[JsonSerializable(typeof(DexDecompileOutputPayload))]
[JsonSerializable(typeof(PathPayload))]
[JsonSerializable(typeof(GptTablePayload))]
[JsonSerializable(typeof(GptPartitionEntryPayload))]
[JsonSerializable(typeof(DownloadFilePayload))]
[JsonSerializable(typeof(ContainerExtractionPayload))]
[JsonSerializable(typeof(MtkChipPayload))]
[JsonSerializable(typeof(MtkPeekPayload))]
[JsonSerializable(typeof(OtaZipVerificationPayload))]
[JsonSerializable(typeof(OtaZipPatchPayload))]
[JsonSerializable(typeof(OtaZipRebuildPayload))]
[JsonSerializable(typeof(SuperPayloadConversionPayload))]
[JsonSerializable(typeof(PreparedToolsPayload))]
[JsonSerializable(typeof(EnvPayload))]
[JsonSerializable(typeof(ArtifactRef))]
[JsonSerializable(typeof(McpActionSearchResult))]
[JsonSerializable(typeof(List<McpActionSearchResult>))]
[JsonSerializable(typeof(McpActionSearchPayload))]
[JsonSerializable(typeof(FlashPlanPayload))]
[JsonSerializable(typeof(FlashReportPayload))]
[JsonSerializable(typeof(FlashPlanActionFactory.FlashPlanRecord))]
[JsonSerializable(typeof(FlashPlanActionFactory.FlashPlanIndex))]
[JsonSerializable(typeof(ArtifactEnvelopePayload))]
[JsonSerializable(typeof(FlashGatePayload))]
[JsonSerializable(typeof(ArtifactContentPayload))]
[JsonSerializable(typeof(ArtifactListPayload))]
[JsonSerializable(typeof(MacroInfoPayload))]
[JsonSerializable(typeof(MacroListPayload))]
[JsonSerializable(typeof(MacroInvocationPayload))]
[JsonSerializable(typeof(List<string>))]
internal sealed partial class McpToolJsonContext : JsonSerializerContext;