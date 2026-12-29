using UotanStudio.Core;

namespace UotanStudio.Services.Compare;

internal sealed record ComparisonMetadata(
    string FormatName,
    string Summary,
    IReadOnlyDictionary<string, string> Metadata,
    IReadOnlyList<string> Entries,
    IReadOnlyList<FirmwareComponent> Components)
{
    internal static ComparisonMetadata Unrecognized { get; } =
        new(string.Empty, string.Empty, new Dictionary<string, string>(), [], []);
}