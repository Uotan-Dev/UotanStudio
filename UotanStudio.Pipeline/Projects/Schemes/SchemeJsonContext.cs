using System.Text.Json.Serialization;

namespace UotanStudio.Pipeline.Projects.Schemes;

[JsonSerializable(typeof(SchemePackage))]
[JsonSerializable(typeof(SchemeStage))]
[JsonSerializable(typeof(List<SchemeStage>))]
[JsonSerializable(typeof(List<SchemeInputDefinition>))]
[JsonSerializable(typeof(List<SchemeAsset>))]
[JsonSourceGenerationOptions(
    WriteIndented = true,
    UseStringEnumConverter = true,
    DefaultIgnoreCondition = JsonIgnoreCondition.WhenWritingNull)]
internal partial class SchemeJsonContext : JsonSerializerContext;