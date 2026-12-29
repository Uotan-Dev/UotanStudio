namespace UotanStudio.Messages;

internal sealed record SettingsSaveCompletedMessage(bool Succeeded, string? Error);