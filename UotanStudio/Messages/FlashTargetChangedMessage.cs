namespace UotanStudio.Messages;

internal sealed record FlashTargetChangedMessage(string? Vendor, bool Conflict);