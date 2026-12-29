namespace UotanStudio.FileSystem.Metadata;

internal sealed class SelinuxFileContextsOptions
{
    internal bool Validate { get; init; }

    internal bool BaseOnly { get; init; }

    internal string? Subset { get; init; }
}