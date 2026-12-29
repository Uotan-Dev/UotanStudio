namespace UotanStudio.FileSystem.Ext4;

internal static class Ext4Xattr
{
    internal const uint Magic = 0xEA020000;

    internal const int ExternalHeaderSize = 32;

    internal const int EntryHeaderSize = 16;

    internal const int MaxValueSize = 64 * 1024;

    internal const int ChecksumOffset = 16;
}