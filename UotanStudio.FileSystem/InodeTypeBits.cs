namespace UotanStudio.FileSystem;

internal static class InodeTypeBits
{
    internal const ushort FormatMask = 0xF000;

    internal const ushort Fifo = 0x1000;

    internal const ushort CharDevice = 0x2000;

    internal const ushort Directory = 0x4000;

    internal const ushort BlockDevice = 0x6000;

    internal const ushort RegularFile = 0x8000;

    internal const ushort SymbolicLink = 0xA000;

    internal const ushort Socket = 0xC000;
}