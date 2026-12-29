namespace UotanStudio.Services;

internal sealed class UserFacingSummaryException(string message) : IOException(message);