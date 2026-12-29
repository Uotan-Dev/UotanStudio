namespace UotanStudio.Firmware.Formats.PartitionTable;

internal static class PartitionTableSignatures
{
    internal static ReadOnlySpan<byte> AmlogicMagic => "AMLPART!"u8;
}