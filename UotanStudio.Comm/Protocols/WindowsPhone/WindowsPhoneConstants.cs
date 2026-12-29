namespace UotanStudio.Comm.Protocols.WindowsPhone;

internal static class WindowsPhoneConstants
{
    internal const string ProtocolToken = "windowsphone";

    internal const string JsonRpcVersion = "2.0";

    internal const string MessageVersionProperty = "MessageVersion";

    internal const int MessageVersion = 0;

    internal const string SubscriptionIdProperty = "SubscriptionId";

    internal const int ReadBufferBytes = 0x10000;

    internal const int MaximumResponseBytes = 0x100000;

    internal const int MaximumResponseReads = MaximumResponseBytes / ReadBufferBytes;

    internal const int TransferTimeoutMs = 5000;

    internal const int MaximumByteArrayLength = 65536;

    internal const int MacAddressLength = 6;

    internal const int PublicIdLength = 20;

    internal const int MaximumErrorTextLength = 200;
}