namespace UotanStudio.Services.Devices;

internal sealed record DiagInfoSnapshot(bool? NvReadable, bool? Efs2Accessible)
{
    internal string ChipPlatform { get; init; } = string.Empty;

    internal string ModemVersion { get; init; } = string.Empty;

    internal string BuildId { get; init; } = string.Empty;

    internal string Imei { get; init; } = string.Empty;

    internal string Meid { get; init; } = string.Empty;
}